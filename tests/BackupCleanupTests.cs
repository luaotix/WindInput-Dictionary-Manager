using System;
using System.IO;
using System.Linq;
using Wdm.Core;

static partial class Tests
{
    static void BackupCleanup(string root)
    {
        var profile=Path.Combine(root,"WDM");
        var user=Path.Combine(root,"清风");
        var other=Path.Combine(root,"其他用户");
        var store=new Storage(user,profile);
        var english=new Storage(user,profile,"english");
        var alternate=new Storage(other,profile);
        Save(user,"data/pinyin/user.dict.yaml","云\tyun\t1800\n");
        Save(user,"data/schemas/english.schema.toml","[[dictionaries]]\npath='english/en.dict.yaml'\ndefault=true\n");
        Save(user,"data/schemas/english/en.dict.yaml","Hello\tHello\n");
        Save(user,"data/phrases.dict.yaml","---\ncolumns: [code, text, weight, position, enabled]\n...\n");
        Save(other,"data/pinyin/user.dict.yaml","山\tshan\t2100\n");
        Save(profile,"appearance.json","{}");
        Save(profile,"WebView2/keep","cache");
        Check(store.PlanCleanup("all",0).total==0&&!Directory.Exists(store.BackupPath),"空目录只读");
        alternate.Save(Catalog.Load(other,other),new Change{action="createBook",name="另存"});
        for(int i=0;i<12;i++)store.Save(Catalog.Load(user,user),new Change{action="createBook",name="备用"+i});
        english.Save(Catalog.Load(user,user,"english"),new Change{action="createBook",name="备用"});
        store.Save(Catalog.Load(user,user),new Change{action="createLibrary",name="共享"});
        Check(store.PlanRetention("records",10).count==4&&store.PlanRetention("forever",1).count==0,"保留上限预览");
        Check(store.PlanRetention("mb",1).count==0,"小于容量上限");
        var newest=store.History().Where(b=>b.domain=="pinyin").Take(10).Select(b=>b.id).ToArray();
        var plan=store.PlanCleanup("all",10);
        Check(plan.count==2&&plan.matching==14&&plan.freed>0&&plan.bytes>plan.freed,"按方案保留");
        var phrases=store.PlanCleanup("phrases",0);
        Check(plan.matchingBytes==plan.bytes&&plan.phraseCount==1&&phrases.matchingBytes==plan.phraseBytes&&
            phrases.freed==plan.phraseBytes&&plan.phraseBytes>0,"分项容量与清理范围");
        Check(store.PlanCleanup("current",0).count==12&&store.PlanCleanup("phrases",0).count==1,"范围");
        Check(store.PlanCleanup("single",0,english.History().Single(b=>b.domain=="english").id).count==0,"单条不越界");
        ExpectFailure<InvalidOperationException>(()=>alternate.ClearBackups(plan),"没有可以清理的备份");
        ExpectFailure<ArgumentException>(()=>store.PlanCleanup("other",0),"清理范围和保留数量");
        ExpectFailure<ArgumentException>(()=>store.PlanCleanup("all",-1),"清理范围和保留数量");
        store.ClearBackups(plan);
        Check(store.History().Where(b=>b.domain=="pinyin").Select(b=>b.id).SequenceEqual(newest),"保留最近十条");
        ExpectFailure<InvalidOperationException>(()=>store.ClearBackups(plan),"备份已变化");
        var before=store.PlanCleanup("current",0);
        store.Save(Catalog.Load(user,user),new Change{action="deleteBook",target=Catalog.Load(user,user).Books.First(b=>b.origin=="sub").id});
        ExpectFailure<InvalidOperationException>(()=>store.ClearBackups(before),"备份已变化");
        var latest=store.History().First().id;
        var selected=store.PlanCleanup("single",0,latest);
        var dir=Path.Combine(store.BackupPath,latest);
        var bak=Path.Combine(dir,"0.bak");
        Check(selected.count==1&&selected.freed==Directory.GetFiles(dir).Sum(f=>new FileInfo(f).Length),"计入备份与清单");
        File.SetLastWriteTimeUtc(bak,DateTime.UtcNow.AddDays(-2));
        ExpectFailure<InvalidOperationException>(()=>store.ClearBackups(selected),"备份已变化");
        Save(dir,"私有资料.txt","不可触碰");
        Save(store.BackupPath,"手动存档/backup.json","{}");
        var all=store.PlanCleanup("all",0);
        Check(all.skipped==2&&all.phrases==1&&all.count==12,"跳过异常目录及外来文件");
        store.ClearBackups(all);
        Check(store.History().Length==1&&File.Exists(bak)&&File.Exists(Path.Combine(dir,"私有资料.txt"))&&
            File.Exists(Path.Combine(store.BackupPath,"手动存档/backup.json")),"未递归删除");
        Check(alternate.History().Length==1&&File.ReadAllText(Path.Combine(user,"data/pinyin/user.dict.yaml"))=="云\tyun\t1800\n"&&
            File.Exists(Path.Combine(profile,"appearance.json"))&&File.Exists(Path.Combine(profile,"WebView2/keep"))&&
            File.Exists(Path.Combine(user,"data/phrases/共享.phrases.dict.yaml")),"隔离用户、词库、偏好和缓存");
        var big=Path.Combine(root,"大库");
        Save(big,"data/pinyin/user.dict.yaml","千\tqian\t1800\n");
        var data=new Storage(big,profile);
        for(int i=0;i<3;i++){
            Save(big,"data/pinyin/dicts/样本.dict.yaml","#"+new string('x',600000)+"\n雪\txue\t800\n");
            var sample=Catalog.Load(big,big);
            data.Save(sample,new Change{action="deleteBook",target=sample.Books.Single(b=>b.origin=="sub").id});
        }
        var last=data.History().First().id;
        var limit=data.PlanRetention("mb",1);
        Check(limit.count==2&&limit.bytes-limit.freed<=1048576,"容量保留");
        data.ClearBackups(limit);
        Check(data.History().Single().id==last,"最近记录不删除");
        data.Save(Catalog.Load(big,big),new Change{action="restore",backup=last});
        Check(File.Exists(Path.Combine(big,"data/pinyin/dicts/样本.dict.yaml")),"清理后仍可撤销");
        data.ClearBackups(data.PlanRetention("records",1));
        Check(data.History().Length==1,"按条数自动整理");
        Save(big,"data/pinyin/dicts/样本.dict.yaml","#"+new string('x',1100000)+"\n雪\txue\t800\n");
        var large=Catalog.Load(big,big);
        data.Save(large,new Change{action="deleteBook",target=large.Books.Single(b=>b.origin=="sub").id});
        var huge=data.PlanRetention("mb",1);
        Check(huge.count==1&&huge.bytes-huge.freed>1048576,"保留单条超限原件");
        Console.WriteLine("Backup selection, size, retention, stale confirmation and directory isolation checks passed.");
    }
}
