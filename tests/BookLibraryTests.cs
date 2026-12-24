using System;
using System.IO;
using System.Linq;
using Wdm.Core;

static partial class Tests
{
    static void IsolatedBooks(string path,int pid,Catalog catalog,Storage store,string action)
    {
        var scheme=catalog.Scheme;
        int target=catalog.Books.FirstOrDefault(b=>b.origin=="sub"&&(b.name=="样本"||b.name=="更名"))?.id??-1;
        var (word,code)=scheme switch{"english"=>("Example","Example"),"wubi86"=>("中文","khyy"),_=>("月色","yue se")};
        var change=action switch{
            "create"=>new Change{action="createBook",name="样本"},
            "rename"=>new Change{action="renameBook",target=target,name="更名"},
            "add"=>new Change{action="add",target=target,word=word,code=code,weight="3200"},
            "off"=>new Change{action="bookSettings",target=target,offSchemas=new[]{scheme=="pinyin"?"shuangpin":scheme}},
            "on"=>new Change{action="bookSettings",target=target},
            "delete"=>new Change{action="deleteBook",target=target},
            "undo"=>new Change{action="restore",backup=store.History().First().id},
            _=>throw new Exception("Unknown test")
        };
        var status=store.Save(catalog,change,new WindEdit(path,pid));
        Check(status.Contains("自动刷新"),status);
    }
    static void BookLibraries(string root)
    {
        var store=new Storage(root,root);
        void Config(string text)=>store.UpdateBookOptions(store.ReadBookOptions(),text);
        Save(root,"config.toml","[schema]\nactive=\"shuangpin\"");
        Save(root,"data/pinyin/user.dict.yaml","主词\tzhu ci\t11\n");
        Save(root,"data/schemas/pinyin/cn_dicts/base.dict.yaml","系统\t xi tong\t12\n");
        Save(root,"data/pinyin/dicts/其他.dict.yaml","其他\tqi ta\t900\n");
        Save(root,"data/pinyin/dicts.toml","label=\"保留\"\n[schemas.shuangpin]\noff = [\"其他\"]\n[schemas.future]\noff = [\"预留\"]\n");
        string FilePath(string name)=>Path.Combine(root,"data/pinyin/dicts",name+".dict.yaml");
        var registry=Path.Combine(root,"data/pinyin/dicts.toml");
        var c=Catalog.Load(root,root);
        Book Sub(string name="写作")=>c.Books.Single(b=>b.origin=="sub"&&b.name==name);
        void Reload(){c=Catalog.Load(root,root);c.Configure(store.ReadBookOptions());}
        void Apply(Change change){store.Save(c,change);Reload();}
        void Undo(string id)=>Apply(new Change{action="restore",backup=id});
        foreach(string name in new[]{"..","a/b","CON","带空格 "})
            ExpectFailure<InvalidDataException>(()=>store.Save(c,new Change{action="createBook",name=name}),"有效的分库名称");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="createBook",name="其他"}),"同名的用户分库");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="createBook",name="预留"}),"停用设置");
        foreach(var b in c.Books.Where(b=>b.origin!="sub")){
            ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="renameBook",target=b.id,name="改名"}),"仅可管理普通用户分库");
            ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="deleteBook",target=b.id}),"仅可管理普通用户分库");
            ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="bookSettings",target=b.id,offSchemas=new[]{"shuangpin"}}),"仅可管理普通用户分库");
        }
        Apply(new Change{action="createBook",name="写作"});
        Check(Sub().count==0&&Sub().editable&&Sub().enabled==true,"新建空库");
        var create=store.History().First().id;
        Apply(new Change{action="add",word="云海",code="yun hai",weight="2800",target=Sub().id});
        var raw=File.ReadAllText(FilePath("写作"));
        Check(raw.Contains("yun hai\t云海\t2800"),"首条列顺序");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="restore",backup=create}),"分库内容后来发生了变化");
        ExpectFailure<InvalidDataException>(()=>store.Save(c,new Change{action="bookSettings",target=Sub().id,offSchemas=new[]{"english"}}),"当前分库支持的方案");
        var off=new Change{action="bookSettings",target=Sub().id,offSchemas=new[]{"shuangpin"}};
        Config("{\"locked\":[\"sub/写作.dict.yaml\"]}");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,off),"分库已设为只读");
        Reload();
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="renameBook",target=Sub().id,name="创作"}),"解除只读保护");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="deleteBook",target=Sub().id}),"解除只读保护");
        Config("{\"categories\":{\"sub/写作.dict.yaml\":\"folder\"},\"order\":[\"main/user.dict.yaml\",\"sub/写作.dict.yaml\"],\"target\":\"sub/写作.dict.yaml\",\"locked\":[\"sub/其他.dict.yaml\"],\"width\":211}");
        Reload();
        Apply(off);
        Check(Sub().enabled==false&&Sub().offSchemas!.SequenceEqual(new[]{"shuangpin"})&&Sub("其他").enabled==false,"分开保存全拼双拼");
        var switchId=store.History().First().id;
        Apply(new Change{action="renameBook",target=Sub().id,name="创作"});
        var rename=store.History().First().id;
        Check(!File.Exists(FilePath("写作"))&&File.ReadAllText(FilePath("创作"))==raw.Replace("写作","创作")&&Sub("创作").enabled==false,"同步文件头和开关");
        var prefs=store.ReadBookOptions();
        Check(!prefs.Contains("写作")&&prefs.Split(new[]{"创作"},StringSplitOptions.None).Length==4&&prefs.Contains("folder")&&Sub("其他").locked,"迁移设置");
        Apply(new Change{action="deleteBook",target=Sub("创作").id});
        var delete=store.History().First().id;
        Check(!File.Exists(FilePath("创作"))&&!store.ReadBookOptions().Contains("创作"),"删除和偏好清理");
        Config(store.ReadBookOptions().Replace("211","233"));
        Undo(delete);
        Check(store.ReadBookOptions().Contains("233")&&Sub("创作").enabled==false&&Sub("创作").count==1,"恢复保留新偏好");
        Undo(rename);
        Check(File.ReadAllText(FilePath("写作"))==raw&&Sub().enabled==false&&store.ReadBookOptions().Contains("写作"),"撤销改名");
        Undo(switchId);
        Check(Sub().enabled==true&&File.ReadAllText(registry).Contains("预留"),"撤销启停");
        Apply(new Change{action="createBook",name="空库"});
        Undo(store.History().First().id);
        Check(!File.Exists(FilePath("空库")),"撤销新建");
        Undo(store.History().First().id);
        Check(Sub("空库").editable,"撤销恢复");
        var priorLayout=store.ReadBookOptions();
        Config("{\"order\":[\"sub/Foo.dict.yaml\",\"sub/其他.dict.yaml\"],\"categories\":{\"sub/foo.dict.yaml\":\"old\"},\"target\":\"sub/FOO.dict.yaml\"}");
        Apply(new Change{action="createBook",name="foo"});
        Check(!store.ReadBookOptions().ToLowerInvariant().Contains("foo")&&store.ReadBookOptions().Contains("其他"),"同名旧布局只清理目标库");
        Config("{\"order\":null,\"categories\":null}");
        Apply(new Change{action="renameBook",target=Sub("foo").id,name="Bar"});
        var renamed=store.History().First().id;
        new Storage(root.ToUpperInvariant(),root).Save(Catalog.Load(root.ToUpperInvariant(),root.ToUpperInvariant()),new Change{action="restore",backup=renamed});
        Reload();
        Check(Sub("foo").editable,"路径大小写变化后恢复");
        Config("{\"order\":{\"broken\":true}}");
        try{store.Save(c,new Change{action="deleteBook",target=Sub("foo").id});throw new Exception("无效偏好仍可操作");}
        catch(InvalidDataException e) when(e.Message.Contains("设置格式")){}
        Config(priorLayout);
        var legacy="\uFEFF# 说明\r\n---\r\nname: \"旧 # 库\"  # 备注\r\ncolumns: [text, code, weight]\r\n...\r\n地名\tdi ming\t22\r\n";
        Save(root,"data/pinyin/dicts/旧库.dict.yaml",legacy);
        Reload();
        Apply(new Change{action="renameBook",target=Sub("旧库").id,name="新库"});
        Check(File.ReadAllBytes(FilePath("新库")).SequenceEqual(System.Text.Encoding.UTF8.GetBytes(legacy.Replace("旧 # 库","新库"))),"BOM、换行和注释");
        var before=store.ReadBookOptions();
        using(var held=File.Open(store.SettingsFile,FileMode.Open,FileAccess.Read,FileShare.Read))
            ExpectSharingViolation(()=>store.Save(c,new Change{action="renameBook",target=Sub().id,name="回退"}));
        Check(File.ReadAllText(FilePath("写作"))==raw&&!File.Exists(FilePath("回退"))&&store.ReadBookOptions()==before,"偏好写入失败回退");
        Apply(new Change{action="bookSettings",target=Sub().id,offSchemas=new[]{"pinyin"}});
        var newest=store.History().First().id;
        Config("{\"locked\":[\"sub/写作.dict.yaml\"]}");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="restore",backup=newest}),"分库已设为只读");
        Config(before);
        Undo(newest);
        File.AppendAllText(registry,"\n# 外部修改");
        ExpectFailure<IOException>(()=>store.Save(c,new Change{action="deleteBook",target=Sub().id}),"dicts.toml");
        Save(root,"data/pinyin/dicts.toml","[schemas.pinyin]\noff=2");
        Reload();
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="deleteBook",target=Sub().id}),"只读或格式异常");
        Check(File.ReadAllText(FilePath("写作"))==raw,"异常配置保护");
        Console.WriteLine("User dictionaries, scheme switches, rename, preferences, guards and undo checks passed.");
    }
}
