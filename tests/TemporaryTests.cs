using System;
using System.IO;
using System.Linq;
using Wdm.Core;

static partial class Tests
{
    static void TemporaryTests(string root)
    {
        RecordTests(Path.Combine(root,"其他"));
        var user=Path.Combine(root,"data");
        var store=new Storage(user,root);
        const string path="data/pinyin/temp.dict.yaml",target="data/pinyin/dicts/计划.dict.yaml";
        const string header="---\r\ncolumns: [text, code, weight, count, created_at]\r\nwind:\r\n  kind: temp\r\n...\r\n# 保留\r\n";
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string one=$"星海\txing hai\t801\t2\t{now-8*86400}\r\n",two=$"星光\txing guang\t800\t1\t{now-2*86400}\r\n";
        Save(user,path,header+one+two);
        Save(user,"data/pinyin/freq.table.yaml",$"---\ncolumns: [code, text, count, last_used]\n...\nXingHAI\t星海\t1\t{now-86400}\nxing\t星光\t3\t{now}\n");
        Save(user,target,"旧\tjiu\t90\n");
        Save(user,"data/pinyin/user.dict.yaml","星海\txinghai\t400\n");
        Save(user,"data/phrases.dict.yaml","---\ncolumns: [code,text,weight,position,enabled,category,overrides_system]\nwind: {kind: phrases, escape: true}\n...\n");
        Catalog Load()=>Catalog.Load(user,user);
        var c=Load();
        var t=c.Books.Single(b=>b.group=="temp");
        var dest=c.Books.Single(b=>b.origin=="sub");
        var main=c.Books.Single(b=>b.origin=="main");
        Check(!t.editable&&t.canManageTemp&&t.count==2,"临时库专用权限");
        var rows=c.Search("temp","",false,0,sort:"lastUsed",descending:true).rows;
        Check(rows[0].temp?.uses==2&&rows[0].temp?.idle==1&&rows[1].temp?.idle==2,"次数、最近使用与创建时间回退");
        Check(c.Search("temp","xing",false,0,maxUses:1,minIdle:2,allEditable:true).total==1&&
            c.Search(t.id.ToString(),"",false,0,sort:"idle",descending:true,from:0,to:0).rows.Single().word=="星光"&&
            c.Search("all","",false,0,allEditable:true).rows.All(r=>r.temp==null),"筛选和全选范围");
        var ids=rows.Select(e=>new RowId{book=t.id,line=e.line}).ToArray();
        Change Move(int id)=>new Change{action="transferTemp",target=id,rows=ids};
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,Move(main.id)),"同词同码");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,Move(-1)),"可编辑的用户主词库或分库");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,Move(t.id)),"可编辑的用户主词库或分库");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="delete",rows=ids}),"可编辑的用户主词库或分库");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="deleteTemp",rows=new[]{new RowId{book=main.id,line=1}}}),"可整理的临时词条");
        var phrases=c.Books.Single(b=>b.origin=="userPhrase");
        Check(phrases.isPhrase&&phrases.editable,"需要可写的短语目标");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,Move(phrases.id)),"当前方案的可写主词库或分库");
        File.WriteAllText(store.SettingsFile,"{\"locked\":[\"sub/计划.dict.yaml\"]}");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,Move(dest.id)),"已设为只读");
        File.WriteAllText(store.SettingsFile,"{}");
        Save(user,path,header+one+two+"# 并发\n");
        ExpectFailure<IOException>(()=>store.Save(c,Move(dest.id)),"temp.dict.yaml");
        Save(user,path,header+one+two);
        Check(File.ReadAllText(Path.Combine(user,target))=="旧\tjiu\t90\n"&&!store.History().Any(),"整批拒绝");
        store.Save(c,Move(dest.id));
        string Read(string name)=>File.ReadAllText(Path.Combine(user,name));
        Check(Read(path)==header&&Read(target).Contains("星海\txing hai\t801")&&Read(target).Contains("星光\txing guang\t800")&&store.History()[0].files.Count==2,"临时转移");
        void Undo()=>store.Save(Load(),new Change{action="restore",backup=store.History()[0].id});
        Undo();
        Check(Read(path)==header+one+two&&Read(target)=="旧\tjiu\t90\n","跨库撤销");
        store.Save(Load(),new Change{action="deleteTemp",rows=ids.Take(1).ToArray()});
        Check(Read(path)==header+two,"临时删除");
        Undo();
        Check(Read(path)==header+one+two,"删除撤销");
        Save(user,path,header+one+"异常\tbad\t800\tabc\t0\n");
        Check(!Load().Books[t.id].canManageTemp,"异常临时库只读");
        Console.WriteLine("Temporary usage, filters, transfers, guards, delete and restore passed.");
    }

    static void RecordTests(string root)
    {
        var user=Path.Combine(root,"user");
        var store=new Storage(user,root);
        const string freq="data/pinyin/freq.table.yaml",shadow="data/pinyin/shadow.dict.yaml";
        const string header="---\r\ncolumns: [code, text, action, position, cand_id]\r\nwind: {kind: shadow, escape: true}\r\n...\r\n# 原样保留\r\n";
        const string blocked="*\t原点\tdelete\t\t\r\n",pinned="xing he\t星河\tpin\t0\tID-123";
        const string counts="---\ncolumns: [code, text, count, last_used]\n...\nxinghe\t星河\t1\t1797857559\nyunhai\t云海\t9\t1797857500\n";
        Catalog Load()=>Catalog.Load(user,user);
        string Read(string file)=>File.ReadAllText(Path.Combine(user,file));
        void Undo()=>store.Save(Load(),new Change{action="restore",backup=store.History().First().id});
        Save(user,"data/pinyin/user.dict.yaml","星河\txing he\t100\n");
        var c=Load();
        Check(c.Tables.All(t=>t.pendingCreation&&t.canManageRecords)&&!File.Exists(Path.Combine(user,shadow))&&!File.Exists(Path.Combine(user,freq)),"浏览不得创建记录文件");
        int sid=c.Tables.Single(b=>b.group=="shadow").id,fid=c.Tables.Single(b=>b.group=="freq").id;
        var add=new Change{action="addAdjustment",target=sid,word="原点",mode="delete",code="*"};
        store.Save(c,add);
        Check(Load().Search("shadow","原点",true,0).total==1,"首次创建候选调整");
        Undo();
        Check(Load().Search("shadow","",false,0).total==0,"撤销首次调整");
        Save(user,freq,counts);
        Save(user,shadow,header+blocked+"yuan\t原点\tdelete\t\t\r\n*\t星河\tdelete\t\t\r\n"+pinned);
        var sorted=Load();
        Check(sorted.Search("shadow","",false,0,sort:"action").rows.Select(e=>e.code).SequenceEqual(new[]{"yuan","*","*","xing he"})&&
            sorted.Search("shadow","",false,0,sort:"action",descending:true).rows.Select(e=>e.code).SequenceEqual(new[]{"xing he","*","*","yuan"}),
            "按调整方式区分屏蔽此编码、屏蔽整词、置顶");
        Save(user,shadow,header+blocked+pinned);
        c=Load();
        Check(c.Search("all","星河",true,0).total==1&&c.Search("all","原点",true,0).total==0,"记录不计入普通词库");
        var freqRows=c.Search("freq","",false,0,sort:"uses",descending:true,allEditable:true).rows;
        Check(freqRows.Count==2&&freqRows[0].temp?.uses==9&&freqRows[0].word=="云海","词频排序和全选");
        var pin=c.Search("shadow","xinghe",true,0,sort:"position",from:0,to:0).rows.Single();
        var id=new RowId{book=pin.book,line=pin.line};
        Check(c.Preview(new[]{id}).Single().adjustment?.candidateId=="ID-123","候选 ID 和选区预览");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,add),"相同编码");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="deleteRecords",target=fid,rows=new[]{id}}),"不属于此文件");
        var edit=new Change{action="editAdjustment",target=sid,word="星河",code="xing he",mode="pin",rows=new[]{id}};
        ExpectFailure<InvalidDataException>(()=>store.Save(c,edit),"位置");
        edit.position=3;
        store.Save(c,edit);
        Check(Read(shadow)==header+blocked+"xing he\t星河\tpin\t2\tID-123","编辑只改指定行、保留候选 ID");
        Undo();
        var delete=new Change{action="deleteRecords",target=fid,rows=freqRows.Select(e=>new RowId{book=e.book,line=e.line}).ToArray()};
        Save(user,freq,counts+"# 修改\n");
        ExpectFailure<IOException>(()=>store.Save(c,delete),"freq.table.yaml");
        Save(user,freq,counts);
        store.Save(c,delete);
        Check(Load().Tables.Single(t=>t.id==fid).count==0&&Read(shadow)==header+blocked+pinned,"批量删除词频");
        Undo();
        Check(Read(freq)==counts,"还原词频");
        var export=Path.Combine(root,"导出.yaml");
        c.ExportRecords("shadow",export);
        Check(File.ReadAllText(export)==header+blocked+pinned,"导出与原件一致");
        ExpectFailure<IOException>(()=>c.ExportRecords("shadow",Path.Combine(user,"data/test.yaml")),"目录以外");
        var install=Directory.CreateDirectory(Path.Combine(root,"install")).FullName;
        var separate=Catalog.Load(Path.Combine(install,"."),user);
        foreach(string folder in new[]{install,user,Path.Combine(user,"data",".."),Path.Combine(install,"data")})
            ExpectFailure<IOException>(()=>separate.ExportRecords("shadow",Path.Combine(folder,"test.yaml")),"目录以外");
        var large=Path.Combine(root,"过大.yaml");
        using(var stream=File.Create(large))stream.SetLength(8*1024*1024+1);
        ExpectFailure<InvalidDataException>(()=>c.ImportFile("freq",large),"8 MiB");
        ExpectFailure<InvalidDataException>(()=>c.ImportBody("freq",File.ReadAllBytes(export)),"列数");
        store.Save(c,new Change{action="deleteRecords",target=sid,rows=new[]{id}});
        var less=Load();
        var body=less.ImportFile("shadow",export);
        Check(body==pinned,"导入跳过已有记录");
        store.Save(less,new Change{action="importRecords",target=sid,content=body});
        Check(Read(shadow)==header+blocked+pinned+"\r\n","导入沿用换行符");
        var file=new Change{action="editRecords",target=sid,content="故障行"};
        ExpectFailure<InvalidDataException>(()=>store.Save(Load(),file),"数据格式");
        file.content=Load().RecordBody("shadow").Replace("原点","起点");
        store.Save(Load(),file);
        Check(Read(shadow).StartsWith(header+"*\t起点\t"),"编辑文件保留文件头");
        store.Save(Load(),new Change{action="clearRecords",target=sid});
        Check(Read(shadow)==header,"清空保留文件头和注释");
        var path=Path.Combine(user,shadow);
        var writable=Load();
        File.SetAttributes(path,FileAttributes.ReadOnly);
        try{
            Check(!Load().Tables.Single(t=>t.id==sid).canManageRecords,"只读记录禁止写入");
            ExpectFailure<IOException>(()=>store.Save(writable,add),"不可写");
        }finally{File.SetAttributes(path,FileAttributes.Normal);}
        Save(user,shadow,header+"*\t无效\tpin\t0\t\n");
        Check(!Load().Tables.Single(t=>t.id==sid).canManageRecords,"不支持的记录只读");
        Console.WriteLine("Frequency and adjustment edits, import, export, guards and restore passed.");
    }
}
