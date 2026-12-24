using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Wdm.Core;

static partial class Tests
{
    static void TransactionTests(string root)
    {
        Save(root,"data/schemas/pinyin.schema.toml","[schema]\nid='pinyin'\nname='全拼'\n");
        Save(root,"data/phrases/demo.phrases.toml","name='示例'\n[[phrases]]\ncode='a'\ntext='甲'\n");
        const string file="data/pinyin/dicts/来源.dict.yaml",text="星图\txing tu\t80\n";
        Save(root,file,text);
        var store=new Storage(root,root);
        var catalog=Catalog.Load(root,root);
        var main=catalog.Books.Single(b=>b.origin=="main");
        var phrase=catalog.Books.Single(b=>b.origin=="userPhrase");
        Check(main.pendingCreation&&phrase.pendingCreation,"待创建词库夹具");
        var mainPath=Path.Combine(root,"data/pinyin/user.dict.yaml");
        var phrasePath=Path.Combine(root,"data/phrases.dict.yaml");
        Save(root,"Backups","阻止备份目录创建");
        foreach(var target in new[]{main,phrase}){
            try{
                store.Save(catalog,new Change{action="add",target=target.id,word="新词",code="xin",weight="100"});
                throw new Exception("备份失败前写入了待创建文件");
            }catch(InvalidOperationException error) when(error.InnerException is IOException){}
            Check(!File.Exists(mainPath)&&!File.Exists(phrasePath),"备份失败时不得创建空库");
        }
        File.Delete(Path.Combine(root,"Backups"));
        var origin=catalog.Books.Single(b=>b.origin=="sub");
        var move=new Change{action="move",target=main.id,rows=new[]{new RowId{book=origin.id,line=1}}};
        using(File.Open(Path.Combine(root,file),FileMode.Open,FileAccess.Read,FileShare.Read))
            ExpectSharingViolation(()=>store.Save(catalog,move));
        Check(store.History().Length==1&&!File.Exists(mainPath)&&File.ReadAllText(Path.Combine(root,file))==text,
            "提交失败后还原待创建主库和来源");
        store.Save(catalog,move);
        store.Save(Catalog.Load(root,root),new Change{action="restore",backup=store.History()[0].id});
        Check(File.ReadAllText(Path.Combine(root,file))==text&&Catalog.Load(root,root).Books[main.id].count==0,
            "首次离线移动、撤销及空库文件头");
        // 第二次替换前修改来源，分别验证正常回退、回退期间目标又被外部修改的情况。
        var plan=Document.Plan(Catalog.Load(root,root),move);
        var first=plan.Single(a=>a.Book.origin=="main");
        var second=plan.Single(a=>a.Book.origin=="sub");
        var external="外部\twai bu\t7\n";
        IEnumerable<Alteration> Concurrent(bool both){
            yield return first;
            Check(File.ReadAllBytes(mainPath).SequenceEqual(first.After!),"未执行第一步");
            if(both)File.WriteAllText(mainPath,external);
            File.WriteAllText(second.Book.PathName,external);
            yield return second;
        }
        ExpectFailure<IOException>(()=>store.Commit(Concurrent(false)),"已被其他程序改动");
        Check(File.ReadAllBytes(mainPath).SequenceEqual(first.Before!)&&File.ReadAllText(second.Book.PathName)==external,
            "中止后恢复目标且保留来源的并发内容");
        File.WriteAllText(second.Book.PathName,text);
        ExpectFailure<IOException>(()=>store.Commit(Concurrent(true)),"部分词库未能自动回退");
        Check(File.ReadAllText(mainPath)==external&&File.ReadAllText(second.Book.PathName)==external,"回退不覆盖外部修改");

        // 在最后一步锁住偏好文件，验证创建或删除分库及开关修改一起回退。
        var registry=Path.Combine(root,"data/pinyin/dicts.toml");
        var switches="[schemas.pinyin]\noff=['来源']\n";
        File.WriteAllText(registry,switches);
        var settings="{\"order\":[\"sub/来源.dict.yaml\",\"sub/新库.dict.yaml\"]}";
        File.WriteAllText(store.SettingsFile,settings);
        var snapshot=Catalog.Load(root,root);
        using(File.Open(store.SettingsFile,FileMode.Open,FileAccess.Read,FileShare.Read)){
            ExpectSharingViolation(()=>store.Save(snapshot,new Change{action="createBook",name="新库"}));
            ExpectSharingViolation(()=>store.Save(snapshot,new Change{action="deleteBook",target=origin.id}));
        }
        Check(!File.Exists(Path.Combine(root,"data/pinyin/dicts/新库.dict.yaml"))&&File.ReadAllText(second.Book.PathName)==external&&
            File.ReadAllText(registry)==switches&&File.ReadAllText(store.SettingsFile)==settings,"结构事务回退文件、开关和顺序");
        Check(!Directory.EnumerateFiles(root,"*.tmp*",SearchOption.AllDirectories).Any(),"事务临时文件未清理");
        Console.WriteLine("First-write, structural rollback, concurrent edits and undo passed.");
    }
}
