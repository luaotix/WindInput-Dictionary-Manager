using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Wdm.Core;

static partial class Tests
{
    static void NoteTests(string root)
    {
        const string main="data/pinyin/user.dict.yaml",phrases="data/phrases.dict.yaml";
        Save(root,main,"同行\ttong hang\t1000\n同行\ttong xing\t900\n同型\ttong xing\t800\n");
        Save(root,"data/pinyin/dicts/其他.dict.yaml","明日\tming ri\t900\n");
        Save(root,"data/schemas/pinyin/cn_dicts/base.dict.yaml","系统\txi tong\t12\n");
        Save(root,"data/schemas/english.schema.toml","[[dictionaries]]\npath='english/en.dict.yaml'\ndefault=true\n");
        Save(root,"data/schemas/english/en.dict.yaml","Hello\tHello\n");
        Save(root,phrases,"---\ncolumns: [code,text,weight,position,enabled,category,overrides_system]\nwind: {kind: phrases, escape: true}\n...\n"+
            "now\t$Y-$M-$D\t1000\t2\t1\t\t0\n");
        Save(root,"data/phrases/演示.phrases.dict.yaml","---\ncolumns: [code,text,weight,position,enabled]\nwind: {kind: phrase_lib, escape: true}\n...\n");
        var profile=Path.Combine(root,"profile");
        var store=new Storage(root,profile);
        var path=Path.Combine(profile,"notes.json");
        var data=Catalog.Load(root,root);
        Entry Get(string word,string code)=>data.Search("all",word,true,0).rows.Single(e=>e.word==word&&e.code==code);
        RowId Id(Entry row)=>new(){book=row.book,line=row.line};
        Book Sub(string origin="sub")=>data.Books.Single(b=>b.origin==origin);
        void Apply(Change change){store.Save(data,change);data=Catalog.Load(root,root);}
        void Undo()=>Apply(new Change{action="restore",backup=store.History().First().id});
        string? Read(string word,string code)=>store.ReadNotes(data).Find(Get(word,code));
        byte[] Bytes(string name)=>File.ReadAllBytes(Path.Combine(root,name));
        var original=Bytes(main);
        var row=Id(Get("同行","tong xing"));
        var empty=store.SaveNote(data,row,"","  ");
        Check(empty.ForPage(data.Search("all","",false,0)).Count==0&&!File.Exists(path),"空备注不建文件");
        var index=store.SaveNote(data,row,""," 一起走 ");
        using(var doc=JsonDocument.Parse(File.ReadAllBytes(path)))
            Check(doc.RootElement.GetProperty("notes").GetArrayLength()==1,"只保存写过备注的记录");
        Check(Read("同行","tong xing")=="一起走"&&Read("同型","tong xing")==null&&Read("同行","tong hang")==null&&
            Bytes(main).SequenceEqual(original)&&!store.History().Any(),"同词异码和同码异词分别保存，原库未写入");
        Check(data.Search("all","一起",false,0,sort:"word",notes:index).total==1&&
            data.Search("all","一起",true,0,notes:index).total==0&&
            data.Search("all","一起走",true,0,wordOnly:true,notes:index).total==0,"备注搜索独立于同词收录");
        ExpectFailure<IOException>(()=>store.SaveNote(data,row,"","覆盖"),"其他窗口修改");
        index=store.SaveNote(data,row,"一起走","");
        Check(!File.Exists(path)&&data.Search("all","一起",false,0,sort:"word",notes:index).total==0,"删除最后一条备注并更新排序缓存");
        Apply(new Change{action="move",target=Sub().id,rows=new[]{row}});
        store.SaveNote(data,Id(Get("同行","tong xing")),"","一起走");
        Undo();
        Check(Read("同行","tong xing")=="一起走","移动后首次添加备注再恢复");
        row=Id(Get("同行","tong xing"));
        store.SaveNote(data,Id(Get("系统","xi tong")),"","只读词库");
        var movement=new Change{action="move",target=Sub().id,rows=new[]{row}};
        var destination=File.ReadAllBytes(Sub().PathName);
        using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            ExpectSharingViolation(()=>store.Save(data,movement));
        Check(Bytes(main).SequenceEqual(original)&&File.ReadAllBytes(Sub().PathName).SequenceEqual(destination)&&
            Read("同行","tong xing")=="一起走","备注文件被占用时回退所有词库");
        Apply(movement);
        Check(Read("同行","tong xing")=="一起走","跨库移动备注");
        store.SaveNote(data,Id(Get("同行","tong xing")),"一起走","更新备注");
        Undo();
        Check(Read("同行","tong xing")=="更新备注","恢复移动保留最新备注");
        Apply(new Change{action="move",target=Sub().id,rows=new[]{Id(Get("同行","tong xing"))}});
        Apply(new Change{action="renameBook",target=Sub().id,name="常用"});
        Check(Read("同行","tong xing")=="更新备注","重命名用户分库");
        Apply(new Change{action="edit",rows=new[]{Id(Get("同行","tong xing"))},word="同行者",code="tong xing zhe",weight="1000"});
        Check(Read("同行者","tong xing zhe")=="更新备注","编辑正文和编码保留备注");
        Apply(new Change{action="delete",rows=new[]{Id(Get("同行者","tong xing zhe"))}});
        Check(store.ReadNotes(data).ForPage(data.Search("all","",false,0)).Count==1,"删除词条只移除对应备注");
        Undo();
        Check(Read("同行者","tong xing zhe")=="更新备注"&&Read("系统","xi tong")=="只读词库","恢复删除不影响无关备注");
        var raw=Bytes(phrases);
        store.SaveNote(data,Id(Get("$Y-$M-$D","now")),"","日期\n用于署名");
        var en=Catalog.Load(root,root,"english");
        Check(new Storage(root,profile,"english").ReadNotes(en).Find(en.Search("phrase","now",true,0).rows.Single())=="日期\n用于署名"&&
            Bytes(phrases).SequenceEqual(raw),"各方案共用短语备注，原文件不变");
        Apply(new Change{action="move",target=Sub("phraseLib").id,rows=new[]{Id(Get("$Y-$M-$D","now"))}});
        Apply(new Change{action="renameLibrary",target=Sub("phraseLib").id,name="常用短语"});
        Check(Read("$Y-$M-$D","now")=="日期\n用于署名","移动和重命名短语分库保留备注");
        Undo();
        Check(Read("$Y-$M-$D","now")=="日期\n用于署名","恢复短语分库");
        Apply(new Change{action="edit",rows=new[]{Id(Get("同行","tong hang"))},word="行业",code="hang ye",weight="1000"});
        store.SaveNote(data,Id(Get("行业","hang ye")),"","改码后首次添加");
        Undo();
        Check(Read("同行","tong hang")=="改码后首次添加","恢复编辑带回新增备注");
        var history=store.History();
        Check(store.PlanCleanup("all",0).total==history.Length&&ProfileFormat.Inspect(profile).files.ContainsKey("notes.json"),
            "个人目录识别备注，备份清理识别备注变更");
        var latest=history.First(b=>b.noteHash!=null);
        var backup=Path.Combine(store.BackupPath,latest.id,"notes.bak");
        File.AppendAllText(backup," ");
        Check(store.PlanCleanup("all",0).skipped==1,"保留校验异常的备注备份");
        ExpectFailure<InvalidDataException>(()=>store.Save(data,new Change{action="restore",backup=latest.id}),"备注备份不完整");
        File.WriteAllText(path,"{broken");
        ExpectFailure<InvalidDataException>(()=>store.SaveNote(data,Id(Get("系统","xi tong")),"","无效"),"备注文件格式异常");
        Check(File.ReadAllText(path)=="{broken","损坏的备注文件不被覆盖");
        Console.WriteLine("Sparse entry notes, isolation, search, moves, edits, renaming and recovery passed.");
    }
}
