using System;
using System.IO;
using System.Linq;
using Wdm.Core;

static partial class Tests
{
    static void OverrideTests(string root)
    {
        var install=Path.Combine(root,"install");
        var user=Path.Combine(root,"user");
        const string ext="schemas/pinyin/ext/idiom.dict.yaml";
        string original=Path.Combine(install,"data",ext),local=Path.Combine(user,ext);
        const string built="相同\txiang tong\t10\n异码\tyi ma\t100\n调权\ttiao quan\t100\n新增\txin zeng\t2\n多音\tduo yin\t6\n多音\tduo yin\t8\n";
        const string personal="相同\txiang tong\t10\n异码\tyi ma b\t90\n调权\ttiao quan\t99\n本地\tben di\t1\n多音\tduo yin\t8\n多音\tduo yin\t6\n";
        Save(install,"data/schemas/pinyin.schema.toml","[[dictionaries]]\npath='pinyin/ext/idiom.dict.yaml'\nlabel='成语'\n");
        Save(install,"data/"+ext,built);
        Save(user,ext,personal);
        Save(user,"data/pinyin/user.dict.yaml","主库\tzhu ku\t1\n");
        Save(user,"schemas/pinyin/ext/custom.dict.yaml","另库\tling ku\t1\n");
        Catalog Load()=>Catalog.Load(install,user);
        var store=new Storage(user,root);
        var overlap=Catalog.Load(install,Path.Combine(install,"data"));
        Check(!overlap.Books.Any(b=>b.hasOverride),"用户目录指向安装数据时不能移除内置原件");
        var snapshot=Load();
        var book=snapshot.Books.Single(b=>b.hasOverride);
        var action=new Change{action="useBuiltIn",target=book.id};
        void Undo()=>store.Save(Load(),new Change{action="restore",backup=store.History().First().id});
        Check(book.isSystem&&!book.editable&&!book.identicalOverride&&snapshot.Search("all","新增",true,0).total==0&&
            snapshot.Search("all","本地",true,0).total==1&&snapshot.Books.Count==3,"生效源与统计");
        var diff=snapshot.CompareOverride(book.id);
        Check(diff.total==4&&diff.counts.Count==4&&diff.unchanged==3&&diff.system==6&&diff.user==6,"覆盖差异分类");
        Check(snapshot.CompareOverride(book.id,"weight",10,"调权").rows.Single().userWeight=="99","差异筛选");
        ExpectFailure<InvalidOperationException>(()=>store.Save(snapshot,new Change{action="useBuiltIn",target=snapshot.Books.Single(b=>b.origin=="localExt").id}),"没有用户覆盖");
        File.AppendAllText(local,"# 注释\n");
        ExpectFailure<IOException>(()=>store.Save(snapshot,action),"内置词库或用户覆盖文件已变化");
        File.WriteAllText(local,personal);
        File.AppendAllText(original,"# 系统更新\n");
        ExpectFailure<IOException>(()=>store.Save(snapshot,action),"内置词库或用户覆盖文件已变化");
        File.WriteAllText(original,built);
        store.Save(snapshot,action);
        Check(!File.Exists(local)&&File.ReadAllText(original)==built&&Load().Search("all","新增",true,0).total==1,"内置恢复");
        ExpectFailure<IOException>(()=>store.Save(snapshot,action),"内置词库或用户覆盖文件已变化");
        File.WriteAllText(local,"有人\tother\t21\n");
        ExpectFailure<InvalidOperationException>(Undo,"用户覆盖文件已经变化");
        File.Delete(local);
        Undo();
        Check(File.ReadAllText(local)==personal&&File.ReadAllText(original)==built,"还原用户文件");
        Undo();Check(!File.Exists(local),"撤销还原");
        File.WriteAllText(local,built);
        var same=Load();
        Check(same.CompareOverride(book.id).identical&&same.CompareOverride(book.id).total==0,"相同文件也能查看覆盖");
        store.Save(same,action);
        Check(!File.Exists(local)&&File.ReadAllText(original)==built,"相同覆盖也能恢复");
        Undo();
        File.WriteAllText(local,string.Concat(Enumerable.Range(0,110).Select(i=>"示例"+i+"\tdemo\t1\n")));
        var page=Load().CompareOverride(book.id,"user",2);
        Check(page.total==110&&page.rows.Length==10,"差异分页");
        Save(install,"data/schemas/pinyin/cn_dicts/base.dict.yaml","基础\tji chu\t2\n");
        Save(user,"schemas/pinyin/cn_dicts/base.dict.yaml","覆盖\tfu gai\t2\n");
        Check(Load().Search("all","基础",true,0).total==0&&Load().Search("all","覆盖",true,0).total==1,"基础同路径覆盖");
        Save(install,"data/schemas/english.schema.toml","[[dictionaries]]\npath='english/en.dict.yaml'\nlabel='英文'\ndefault=true\n");
        Save(install,"data/schemas/english/en.dict.yaml","abc\tabc\t1\n");
        Save(user,"schemas/english/ext/en.dict.yaml","ext\text\t2\n");
        var en=Catalog.Load(install,user,"english");
        Check(!en.Books.Any(b=>b.hasOverride)&&en.Books.Any(b=>b.origin=="localExt"),"不同目录同名不覆盖");
        Save(user,"schemas/english/en.dict.yaml","xyz\txyz\t1\n");
        en=Catalog.Load(install,user,"english");
        Check(en.Books.Single(b=>b.hasOverride).isSystem&&en.Search("all","abc",true,0).total==0,"英文主表覆盖");
        Console.WriteLine("System dictionary override precedence, comparison, restore, history and conflict checks passed.");
    }
}
