using System;
using System.IO;
using System.Linq;
using Wdm.Core;

static partial class Tests
{
    static void LinkedPhrases(string root)
    {
        // 这些字符串只作为短语内容读写，程序路径和方案 ID 均为合成数据。
        const string plan="""$CC("演示 \"晨间\"", proc.run("C:\\Example\\Theme Manager\\WTM.exe", "--run-plan", "0abc1234", show="hidden"))""";
        const string command="""$cmd("C:\\Example\\Theme Manager\\WTM.exe" --run-plan ab09ff01) $Y-$M-$D""";
        // 清风 0.137 的 phrase.add 将 $CC 中的反斜杠原样写入文件。
        string Row(string code,string value)=>code+"\t"+(value==plan?value:value.Replace("\\","\\\\"))+"\t1000\t3\t1\t\t0\r\n";
        string start="\uFEFF---\r\ncolumns: [code,text,weight,position,enabled,category,overrides_system]\r\nwind: {kind: phrases, escape: true}\r\n...\r\n"+
            Row("testplan",plan)+"# 保留注释\r\n";
        string end=Row("testcmd",command);
        string main=Path.Combine(root,"data/phrases.dict.yaml");
        Save(root,"data/phrases.dict.yaml",start+Row("note","邻行")+end);
        Save(root,"data/phrases/演示.phrases.dict.yaml","---\ncolumns: [code,text,weight,position,enabled]\nwind: {kind: phrase_lib, escape: true}\n...\n");
        var store=new Storage(root,root);
        Catalog Load()=>Catalog.Load(root,root);
        Catalog VerifyLinks(string note){
            var snapshot=Load();
            var lines=snapshot.Search("phrase","",false,0).rows;
            Check(lines.Single(r=>r.code=="testplan").word==plan&&lines.Single(r=>r.code=="testcmd").word==command,
                "关联短语的命令、路径、引号、占位符和方案 ID");
            Check(File.ReadAllBytes(main).SequenceEqual(System.Text.Encoding.UTF8.GetBytes(start+note+end)),"关联短语原始字节");
            return snapshot;
        }
        var data=VerifyLinks(Row("note","邻行"));
        var book=data.Books.Single(b=>b.origin=="userPhrase");
        var other=data.Books.Single(b=>b.origin=="phraseLib");
        store.Save(data,new Change{action="edit",rows=Pick(data,book,"note"),word="邻行修改",code="note",weight="1000",position=3,enabled=true});
        var edit=store.History().Single().id;
        data=VerifyLinks(Row("note","邻行修改"));
        store.Save(data,new Change{action="move",target=other.id,rows=Pick(data,book,"note")});
        data=VerifyLinks("");
        Check(Pick(data,other,"note").Length==1,"邻行移入分库");
        store.Save(data,new Change{action="restore",backup=store.History().First().id});
        data=VerifyLinks(Row("note","邻行修改"));
        store.Save(data,new Change{action="restore",backup=edit});
        data=VerifyLinks(Row("note","邻行"));
        var links=Pick(data,book,"testplan").Concat(Pick(data,book,"testcmd")).ToArray();
        var toggle=new Change{action="phraseEnabled",rows=Pick(data,book,"testplan"),enabled=false};
        store.Save(data,toggle);
        var disabled=start.Replace("\t1000\t3\t1\t\t0","\t1000\t3\t0\t\t0")+Row("note","邻行")+end;
        Check(File.ReadAllBytes(main).SequenceEqual(System.Text.Encoding.UTF8.GetBytes(disabled)),"单条停用只改开关列");
        store.Save(Load(),new Change{action="restore",backup=store.History().First().id});
        data=VerifyLinks(Row("note","邻行"));
        ExpectFailure<InvalidOperationException>(()=>store.Save(data,new Change{action="phraseEnabled",rows=links}),"请选择要操作");
        store.Save(data,new Change{action="move",target=other.id,rows=links});
        var moved=Load().Books[other.id].Entries;
        Check(moved.Select(r=>r.word).SequenceEqual(new[]{plan,command})&&
            moved.All(r=>r.phrase is {enabled:true,position:3}&&r.weight=="1000"),"跨库批量移动保留两条命令原文和属性");
        store.Save(Load(),new Change{action="restore",backup=store.History().First().id});
        VerifyLinks(Row("note","邻行"));
        Console.WriteLine("Linked phrase text and bytes survive adjacent edit, move and restore.");
    }

    static void BatchPhraseMove(string root)
    {
        const string main="data/phrases.dict.yaml",first="data/phrases/甲.phrases.dict.yaml",target="data/phrases/乙.phrases.dict.yaml";
        const string original=Catalog.DefaultHeader+"a\t甲行\\n换行\t30\t8\t0\t\t0\nb\t分类\t200\t0\t1\ttag\t0\n";
        const string source=Catalog.LibraryHeader+"c\t保留\\t制表符\t0\t2\t1\n";
        const string before=Catalog.LibraryHeader+"# 不改动此行\n";
        Save(root,main,original);
        Save(root,first,source);
        Save(root,target,before);
        var store=new Storage(root,root);
        Catalog Load()=>Catalog.Load(root,root);
        string Read(string name)=>File.ReadAllText(Path.Combine(root,name));
        var data=Load();
        var m=data.Books.Single(b=>b.origin=="userPhrase");
        var a=data.Books.Single(b=>b.name=="甲");
        var b=data.Books.Single(b=>b.name=="乙");
        var move=new Change{action="move",target=b.id,rows=Pick(data,m,"a").Concat(Pick(data,a,"c")).ToArray()};
        var conflict=before+"C\t保留\\t制表符\t90\t3\t1\n";
        Save(root,target,conflict);
        ExpectFailure<IOException>(()=>store.Save(data,move),"已被其他程序改动");
        ExpectFailure<InvalidOperationException>(()=>store.Save(Load(),move),"同词同码");
        Check(Read(main)==original&&Read(first)==source&&Read(target)==conflict&&!store.History().Any(),"第二条冲突时不移动第一条");
        Save(root,target,before);
        Save(root,first,source+"A\t甲行\\n换行\t1\t0\t1\n");
        var duplicate=Load();
        ExpectFailure<InvalidOperationException>(()=>store.Save(duplicate,new Change{action="move",target=b.id,
            rows=move.rows.Concat(Pick(duplicate,a,"A")).ToArray()}),"同词同码");
        Save(root,first,source);
        var readOnly=Load();
        readOnly.Books[a.id].editable=false;
        ExpectFailure<InvalidOperationException>(()=>store.Save(readOnly,move),"可编辑");
        Check(Read(main)==original&&Read(first)==source&&Read(target)==before&&!store.History().Any(),"受保护来源与批内冲突整批停止");
        using(File.Open(Path.Combine(root,first),FileMode.Open,FileAccess.Read,FileShare.Read))
            ExpectSharingViolation(()=>store.Save(data,move));
        Check(Read(main)==original&&Read(first)==source&&Read(target)==before,"最后一个来源被占用时回退目标和其他来源");
        var status=store.Save(data,move);
        var backup=store.History().First();
        Check(status.Contains("已移动 2 条短语到「乙」")&&backup.files.Count==3&&backup.title.Contains("2 条 → 乙")&&
            Read(main)==Catalog.DefaultHeader+"b\t分类\t200\t0\t1\ttag\t0\n"&&Read(first)==Catalog.LibraryHeader&&
            Read(target)==before+"a\t甲行\\n换行\t30\t8\t0\nc\t保留\\t制表符\t0\t2\t1\n","跨三个短语库保留内容、顺序和启停");
        store.Save(Load(),new Change{action="restore",backup=backup.id});
        Check(Read(main)==original&&Read(first)==source&&Read(target)==before,"一次撤销还原三个短语库");
        Console.WriteLine("Batch phrase moves, conflicts, read-only, rollback and restore passed.");
    }

    static RowId[] Pick(Catalog c,Book source,string code)=>c.Search(source.id.ToString(),code,true,0).rows
        .Select(r=>new RowId{book=source.id,line=r.line}).ToArray();

    static void IsolatedPhrases(string path,int pid,Catalog c,Storage store,string command)
    {
        Check(WindVersion.Supports(WindVersion.Detect(path)),"清风版本不适配");
        var main=c.Books.Single(b=>b.origin=="userPhrase");
        var group=c.Books.Single(b=>b.phraseSource?.id=="datetime");
        var library=c.Books.FirstOrDefault(b=>b.origin=="phraseLib");
        var entry=c.Search(group.id.ToString(),"",false,0).rows.First(r=>r.phrase!.windows&&r.phrase.enabled);
        var system=new[]{new RowId{book=group.id,line=entry.line}};
        var update=command switch {
            "create"=>new Change{action="createLibrary",name="示例分库"},
            "template"=>new Change{action="add",target=library!.id,code="wdmtpl",weight="1800",
                word="""$CC("样例 \"文集\"", type("C:\\new\\text\n下行\t例子"))"""},
            "templateMain"=>new Change{action="move",target=main.id,rows=Pick(c,library!,"wdmtpl")},
            "templateOff"=>new Change{action="phraseEnabled",enabled=false,rows=Pick(c,library!,"wdmtpl")},
            "templateOn"=>new Change{action="phraseEnabled",enabled=true,rows=Pick(c,main,"wdmtpl")},
            "insert"=>new Change{action="add",target=library!.id,word="测试\n多行\t内容\\",code="wdmnew",weight="5200",position=3},
            "toMain"=>new Change{action="move",target=main.id,rows=Pick(c,library!,"wdmnew")},
            "toLib"=>new Change{action="move",target=library!.id,rows=Pick(c,main,"wdmnew")},
            "batchToLib"=>new Change{action="move",target=library!.id,rows=Pick(c,main,"SpaceTome")},
            "repairMove"=>new Change{action="move",target=library!.id,rows=main.Entries
                .Where(e=>e.word is "算什么" or "为什么" or "看什么")
                .Select(e=>new RowId{book=e.book,line=e.line,correction=e.inspection?.cleaned}).ToArray()},
            "settings"=>new Change{action="phraseSettings",target=library!.id,enabled=false,offSchemas=new[]{"shuangpin"}},
            "default"=>new Change{action="phraseSettings",target=main.id,enabled=false,offSchemas=new[]{"pinyin"}},
            "disable"=>new Change{action="phraseSettings",target=group.id,enabled=false,offSchemas=new[]{"shuangpin"}},
            "systemOff"=>new Change{action="systemEnabled",enabled=false,rows=system},
            "systemReset"=>new Change{action="systemReset",rows=system},
            "rename"=>new Change{action="renameLibrary",target=library!.id,name="更名分库"},
            "delete"=>new Change{action="deleteLibrary",target=library!.id},
            "restore"=>new Change{action="restore",backup=store.History().First().id},
            _=>throw new Exception("测试请求无效")
        };
        var status=store.Save(c,update,new WindEdit(path,pid));
        Check(status.Contains("自动刷新"),status);
    }

    static void NewPhrases(string root)
    {
        CheckPhraseOrder(Path.Combine(root,"状态排序"));
        BatchPhraseMove(Path.Combine(root,"批量移动"));
        const string betaMinimum="0.137.0-beta.2";
        Check(WindVersion.Supports(WindVersion.Minimum),"手动维护的最低版本无效");
        foreach(string v in new[]{"","0.136.9","0.137.0-alpha.99","v0.137.0-beta.1","0.137.0-beta","0.137.0.0","0.138.foo","0.137.0-beta.02"})
            Check(!WindVersion.Supports(v,betaMinimum),"不应放行 "+v);
        foreach(string v in new[]{"v0.137.0-beta.2","0.137.0-beta.10","0.137.0-rc.1","0.137.0","0.137.1","0.138.0","0.138.0-beta.1","0.140.0+test","1.0.0"})
            Check(WindVersion.Supports(v,betaMinimum),"未通过 "+v);
        Check(!WindVersion.Supports("0.138.0-beta.9","0.138.0")&&WindVersion.Supports("0.138.0","0.138.0"),"正式版门槛");
        var install=Path.Combine(root,"安装");
        var folder=Path.Combine(root,"data","phrases");
        var mainFile=Path.Combine(root,"data","phrases.dict.yaml");
        var libsFile=Path.Combine(folder,"libs.toml");
        var groupFile=Path.Combine(folder,"index.toml");
        const string group="name='时间'\nenabled=false\noff_schemas=['pinyin']\n[[phrases]]\ncode='day'\ntext='今天'\nweight=1100\nposition=2\nplatform='windows'\n[[phrases]]\ncode='mob'\ntext='移动'\nplatform='mobile'\n";
        Save(install,"data/phrases/datetime.phrases.toml",group);
        Save(install,"data/phrases/symbols.phrases.toml",group.Replace("时间","符号"));
        Save(install,"data/schemas/pinyin.schema.toml","[schema]\nid='pinyin'\nname='全拼'\n");
        Save(install,"data/schemas/shuangpin.schema.toml","[schema]\nid='shuangpin'\nname='双拼'\n");
        Save(root,"schema_overrides/shuangpin.toml","[phrases]\nenabled=false\nexclude_categories=['private']\n");
        Save(root,"config.toml","[schema]\nactive='shuangpin'\n");
        Directory.CreateDirectory(Path.Combine(root,"data"));
        var store=new Storage(root,root);
        Catalog Load()=>Catalog.Load(install,root);
        void Apply(Change update)=>store.Save(Load(),update);
        void Undo()=>Apply(new Change{action="restore",backup=store.History().First().id});
        Book Main(Catalog c)=>c.Books.Single(b=>b.origin=="userPhrase");
        Book Group(Catalog c)=>c.Books.Single(b=>b.phraseSource?.id=="datetime");
        Book Library(Catalog c)=>c.Books.Single(b=>b.origin=="phraseLib");
        var c=Load();
        Check(Main(c).pendingCreation&&!File.Exists(mainFile)&&!Directory.Exists(folder),"空库浏览不落盘");
        Check(Group(c).enabled==false && Group(c).phraseSource?.windows==1&&c.ActiveSchema=="shuangpin"&&
            c.PhraseSchemas.Single(d=>!d.enabled).id=="shuangpin","清风方案覆盖与平台");
        Check(c.Search(Group(c).id.ToString(),"",false,0,sort:"status").rows.Select(r=>r.phrase!.issue)
            .SequenceEqual(new[]{"整组停用","其他平台"}),"系统组与平台标记");
        var system=Pick(c,Group(c),"day");
        ExpectFailure<InvalidOperationException>(()=>store.Save(c,new Change{action="phraseEnabled",rows=system,enabled=false}),"请选择可编辑");
        Apply(new Change{action="systemEnabled",rows=system,enabled=false});
        c=Load();
        Check(File.ReadAllText(mainFile).Contains("day\t今天\t1100\t2\t0\t\t1")&&
            c.Search(Group(c).id.ToString(),"day",true,0).rows.Single().phrase is {overrideEnabled:false,issue:"停用"},"生成系统覆盖");
        ExpectFailure<InvalidOperationException>(()=>store.Save(Load(),new Change{action="systemEnabled",rows=Pick(c,Group(c),"mob")}),"适用于 Windows 的系统短语");
        Apply(new Change{action="systemReset",rows=system});
        Check(Main(Load()).count==0&&File.ReadAllText(Path.Combine(install,"data/phrases/datetime.phrases.toml"))==group,"系统原稿保护");
        Apply(new Change{action="phraseSettings",target=Group(c).id,enabled=true,offSchemas=Array.Empty<string>()});
        var after=Group(Load());
        Check(after.enabled==true&&after.phraseSource!.offSchemas.Length==0,"分组默认值覆盖");
        Undo();
        Check(!File.Exists(groupFile)&&Group(Load()).enabled==false,"还原分组开关文件");
        foreach(var bad in new[]{"",".","..","../a","a\\b","CON","LPT1","b.","a:b","D:/t","*"," a"})
            ExpectFailure<InvalidDataException>(()=>store.Save(Load(),new Change{action="createLibrary",name=bad}),"有效的分库名称");
        ExpectFailure<InvalidOperationException>(()=>store.Save(Load(),new Change{action="deleteLibrary",target=Main(c).id}),"只能重命名或删除可编辑的用户分库");
        Apply(new Change{action="createLibrary",name="便笺"});
        var file=Path.Combine(folder,"便笺.phrases.dict.yaml");
        Check(File.Exists(file)&&Library(Load()).editable,"创建分库");
        Undo();Check(!File.Exists(file),"撤销新建");Undo();
        ExpectFailure<InvalidOperationException>(()=>store.Save(Load(),new Change{action="createLibrary",name="便笺"}),"已有同名的用户短语分库");
        c=Load();
        var lib=Library(c);
        Apply(new Change{action="add",target=lib.id,code="msg",word="换行\n制表\t和\\",weight="0",position=9,enabled=false});
        Check(File.ReadAllLines(file).Last()=="msg\t换行\\n制表\\t和\\\\\t0\t9\t0","五列写入");
        var atOff=Load();
        var changeEnabled=new Change{action="phraseEnabled",rows=Pick(atOff,lib,"msg"),enabled=true};
        var initialFile=File.ReadAllBytes(file);
        File.AppendAllText(file,"# 外部修改\n");
        ExpectFailure<IOException>(()=>store.Save(atOff,changeEnabled),"已被其他程序改动");
        File.WriteAllBytes(file,initialFile);
        Apply(changeEnabled);
        Check(File.ReadAllLines(file).Last()=="msg\t换行\\n制表\\t和\\\\\t0\t9\t1","分库仅启用单条");
        Undo();
        Check(File.ReadAllBytes(file).SequenceEqual(initialFile),"分库单条开关撤销");
        Apply(new Change{action="move",target=Main(c).id,rows=Pick(Load(),lib,"msg")});
        Check(File.ReadAllLines(mainFile).Last().EndsWith("\t0\t9\t0\t\t0")&&Library(Load()).count==0,"跨库保留附加信息");
        Undo();
        Check(Main(Load()).count==0&&Library(Load()).count==1,"移动同步恢复两库");
        File.AppendAllText(mainFile,"tag\t分类词\t100\t0\t1\t分类\t0\nsys\t覆盖\t100\t1\t1\t\t1\n");
        foreach(var code in new[]{"tag","sys"})ExpectFailure<InvalidOperationException>(()=>store.Save(Load(),new Change{action="move",target=lib.id,rows=Pick(Load(),Main(c),code)}),"带分类的短语不能移入");
        Save(root,"data/phrases/libs.toml","unknown='keep'\n[[lib]]\nid=''\nenabled=false\n[[lib]]\nid='便笺'\noff_schemas=['other']\nextra=42\n");
        Apply(new Change{action="phraseSettings",target=lib.id,enabled=false,offSchemas=new[]{"other","pinyin"}});
        var registry=File.ReadAllText(libsFile);
        Check(registry.Contains("keep")&&registry.Contains("42")&&Main(Load()).enabled==false&&Library(Load()).enabled==false,"设置保留未知字段");
        var contents=File.ReadAllBytes(file);
        Apply(new Change{action="renameLibrary",target=lib.id,name="日常"});
        var renamed=Library(Load());
        Check(renamed.name=="日常"&&renamed.enabled==false&&renamed.phraseSource!.offSchemas.SequenceEqual(new[]{"other","pinyin"})&&!File.Exists(file),"分库改名同步开关");
        Undo();
        Check(File.ReadAllBytes(file).SequenceEqual(contents)&&File.ReadAllText(libsFile)==registry,"撤销改名");
        Apply(new Change{action="deleteLibrary",target=lib.id});
        Check(!File.Exists(file)&&!File.ReadAllText(libsFile).Contains("便笺"),"删除分库");
        Undo();
        Check(File.ReadAllBytes(file).SequenceEqual(contents)&&File.ReadAllText(libsFile)==registry,"删除后恢复");
        c=Load();
        File.AppendAllText(file,"# 并发修改\n");
        ExpectFailure<IOException>(()=>store.Save(c,new Change{action="deleteLibrary",target=lib.id}),"便笺.phrases.dict.yaml");
        c=Load();
        File.AppendAllText(libsFile,"# 其他窗口修改\n");
        ExpectFailure<IOException>(()=>store.Save(c,new Change{action="phraseSettings",target=lib.id,enabled=true}),"libs.toml");
        Save(root,"data/phrases/datetime.phrases.toml",group.Replace("时间","定制"));
        Check(Group(Load()).name=="定制"&&Group(Load()).phraseSource!.layer=="shadow","同名分组覆盖内置");
        Save(root,"system.phrases.toml",group.Replace("时间","用户原稿"));
        c=Load();
        Check(c.Books.Any(b=>b.name=="用户原稿")&&!c.Books.Any(b=>b.name=="符号"),"自定义整体替换");
        Save(root,"data/phrases/libs.toml","[[lib]]\nid='便笺'\n[[lib]]\nid='便笺'\n");
        ExpectFailure<InvalidOperationException>(()=>store.Save(Load(),new Change{action="deleteLibrary",target=lib.id}),"libs.toml 无法安全写入");
        Console.WriteLine("Version gate, phrase groups, split libraries, scoped settings, moves and recovery checks passed.");
    }
    static void CheckPhraseOrder(string root)
    {
        Save(root,"config.toml","[schema]\nactive='pinyin'\n");
        Save(root,"data/schemas/pinyin.schema.toml","[schema]\nid='pinyin'\n[phrases]\nexclude_categories=['private']\n");
        const string header="---\ncolumns: [code,text,weight,position,enabled,category,overrides_system]\nwind: {kind: phrases, escape: true}\n...\n";
        var main=header+string.Concat(Enumerable.Range(1,103).Select(i=>$"m{i}\t常用{i}\t50\t0\t1\t\t0\n"))+
            "ma\t单条\t1\t0\t0\t\t0\nmb\t覆盖并停用\t1\t0\t0\t\t1\nmc\t覆盖\t1\t0\t1\t\t1\nmd\t受限\t1\t0\t1\tprivate\t0\n";
        Save(root,"data/phrases.dict.yaml",main);
        Save(root,"data/phrases/libs.toml","[[lib]]\nid='甲'\nenabled=false\n[[lib]]\nid='乙'\noff_schemas=['pinyin']\n");
        foreach(var id in new[]{"甲","乙"})Save(root,"data/phrases/"+id+".phrases.dict.yaml",
            "---\ncolumns: [code,text,weight,position,enabled]\nwind: {kind: phrase_lib, escape: true}\n...\n"+id+"\t分库\t30\t0\t1\n");
        var c=Catalog.Load(root,root);
        var first=c.Search("phrase","",false,0,sort:"status").rows;
        Check(first.Take(7).Select(r=>r.phrase!.issue).SequenceEqual(new[]{"停用","停用","整库停用","方案停用","分类受限","",""})&&
            first[1].phrase!.overrides&&first[5].code=="mc"&&first[6].code=="m1","短语跨库排序及覆盖优先级");
        Check(c.Search("phrase","",false,0,sort:"status",from:99,to:101).rows.Select(r=>r.code)
            .SequenceEqual(new[]{"m94","m95","m96"}),"状态排序后跨页选择");
        Check(c.Search("phrase","",false,1,sort:"status",descending:true).rows.Last().code=="mb","反向排序保留同状态原顺序");
        Check(c.Search("phrase","覆盖",false,0,sort:"status").rows.Select(r=>r.code).SequenceEqual(new[]{"mb","mc"}),"搜索结果按状态排序");
        Check(c.Search("phrase","",false,0).rows.First().code=="m1"&&File.ReadAllText(Path.Combine(root,"data","phrases.dict.yaml"))==main,
            "恢复原顺序且不修改短语");
    }
}
