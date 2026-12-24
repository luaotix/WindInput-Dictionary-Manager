using System;
using System.IO;
using System.Linq;
using Wdm.Core;

static partial class Tests
{
    static void TemporaryTests(string root)
    {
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
}
