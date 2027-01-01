using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using Wdm.Core;

static partial class Tests
{
    static void Check(bool condition,string message)
    {
        if (!condition) throw new Exception(message);
    }
    static T ExpectFailure<T>(Action action,string reason) where T:Exception
    {
        try{action();}
        catch(T error) when(error.GetType()==typeof(T)&&error.Message.Contains(reason)){return error;}
        throw new Exception($"未触发预期的 {typeof(T).Name} {reason}");
    }
    static void ExpectSharingViolation(Action action)
    {
        var failure=ExpectFailure<InvalidOperationException>(action,"");
        Check(failure.InnerException is IOException io && (io.HResult&0xffff)==32,"预期文件共享冲突");
    }
    static void Save(string root,string name,string data)
    {
        string path=Path.Combine(root,name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path,data);
    }
    static void Main(string[] args)
    {
        try { Run(args); }
        catch(Exception ex)
        {
            Console.Error.WriteLine(ex.GetType().Name+" "+ex.Message);
            foreach(var frame in new StackTrace(ex.GetBaseException()).GetFrames()??Array.Empty<StackFrame>())
                Console.Error.WriteLine(frame.GetMethod()?.Name);
            Environment.ExitCode=1;
        }
    }
    static void Run(string[] args)
    {
        if(args.Length==4 && args[0]=="--isolated")
        {
            Console.OutputEncoding=new System.Text.UTF8Encoding(false);
            string path=Path.GetFullPath(args[1]),user=Path.Combine(path,"userdata");
            int pid=int.Parse(args[2]);
            if (pid<=0 || !path.EndsWith(@"checks\wind\runtime\运行环境") || !File.Exists(Path.Combine(path,"portable_mode")))
                throw new Exception("Only the isolated test environment is supported.");
            var parts=args[3].Split(':');
            var scheme=parts.Length==2?parts[0]:"pinyin";
            args[3]=parts.Last();
            var catalog=Catalog.Load(path,user,scheme);
            var store=new Storage(user,Path.Combine(path,"tmp"),scheme);
            if(args[3].StartsWith("records-")){
                var op=args[3];
                var table=catalog.Tables.Single(b=>b.group==(op=="records-freq"?"freq":"shadow"));
                var recordChange=new Change{action="addAdjustment",target=table.id,mode="delete",word="原点",code="*"};
                if(op=="records-undo")recordChange=new Change{action="restore",backup=store.History().First().id};
                else if(op!="records-add"){
                    var row=catalog.Search(table.group,table.group=="freq"?"世界":"原点",true,0).rows.Single();
                    recordChange.rows=new[]{new RowId{book=table.id,line=row.line}};
                    recordChange.action="deleteRecords";
                    if(op=="records-edit"){
                        recordChange.action="editAdjustment";
                        recordChange.mode="pin";
                        recordChange.code="yuan dian";
                        recordChange.position=2;
                    }
                }
                var saved=store.Save(catalog,recordChange,new WindEdit(path,pid));
                Check(saved.Contains("自动刷新"),saved);
                return;
            }
            if(args[3].StartsWith("codes-")){
                var phrase=scheme=="pinyin";
                var book=catalog.Books.Single(b=>b.origin==(phrase?"userPhrase":"main"));
                var codes=new Change{action="add",target=book.id,word="SpaceTome",code="spacetome",
                    extraCodes=new[]{"spa","space","spa",""},weight="2000",position=2};
                if(args[3]=="codes-more"){
                    codes.supplementLine=catalog.Search(book.id.ToString(),"spacetome",true,0).rows.First().line;
                    codes.extraCodes=new[]{"spt"};
                    codes.weight="1500";
                }
                if(args[3]=="codes-undo")codes=new Change{action="restore",backup=store.History().First().id};
                if(args[3]=="codes-undo-all")codes=new Change{action="restore",backup=store.History().Last().id};
                var saved=store.Save(catalog,codes,new WindEdit(path,pid));
                Check(saved.Contains("自动刷新"),saved);
                return;
            }
            if(args[3].StartsWith("temp-")){
                var temp=catalog.Books.Single(b=>b.group=="temp");
                var action=args[3];
                var tempChange=action=="temp-undo"?new Change{action="restore",backup=store.History().First().id}:
                    new Change{action=action=="temp-delete"?"deleteTemp":"transferTemp",
                        target=catalog.Books.Single(b=>b.origin==(action=="temp-main"?"main":"sub")).id,
                        rows=catalog.Search("temp","",false,0).rows.Take(1).Select(e=>new RowId{book=temp.id,line=e.line}).ToArray()};
                var outcome=store.Save(catalog,tempChange,new WindEdit(path,pid));
                Check(outcome.Contains("清风已自动刷新"),outcome);
                Console.WriteLine(outcome);
                return;
            }
            if(args[3] is "use-builtin" or "undo-builtin"){
                var edit=args[3]=="use-builtin"
                    ? new Change{action="useBuiltIn",target=catalog.Books.Single(b=>b.hasOverride&&b.file=="wdmsample.dict.yaml").id}
                    : new Change{action="restore",backup=store.History().First().id};
                var result=store.Save(catalog,edit,new WindEdit(path,pid));
                Check(result.Contains("自动刷新"),result);
                return;
            }
            if(args[3].StartsWith("group-")){
                IsolatedPhrases(path,pid,catalog,store,args[3].Substring(6));
                return;
            }
            if(args[3].StartsWith("book-")){
                IsolatedBooks(path,pid,catalog,store,args[3].Substring(5));
                return;
            }
            if(scheme!="pinyin"){
                var wind=new WindEdit(path,pid);
                var (wordText,expected,second)=scheme switch {
                    "wubi86"=>("中文","khyy","kh"),"english"=>("Example","Example","example"),
                    "stroke"=>("一","h","hh"),"chaizi"=>("的","baishao","baish"),
                    "chaizi_xiaohe"=>("的","bdsc","bduc"),"kf"=>("：",";","q"),
                    _=>("云","xy","xz")
                };
                var codeText=scheme=="english"?wordText:wind.Encode(wordText,scheme);
                Check(codeText==expected,scheme+" 出码错误 "+codeText);
                Check(catalog.Books.Any(b=>b.isSystem&&!b.isPhrase&&!b.editable),scheme+" 方案词库只读");
                var target=catalog.Books.Single(b=>b.origin=="main");
                var update=new Change{action=args[3],target=target.id,word=wordText,code=codeText,weight="4200"};
                if(args[3]=="restore")update.backup=store.History().First().id;
                if(args[3] is "move" or "weight" or "delete" or "edit"){
                    update.rows=catalog.Search("user",wordText,true,0).rows.Select(r=>new RowId{book=r.book,line=r.line}).ToArray();
                    update.target=catalog.Books.Single(b=>b.origin=="sub").id;
                    update.weight="5200";
                    if(args[3]=="edit")update.code=second;
                }
                var message=store.Save(catalog,update,wind);
                Check(message.Contains("自动刷新"),message);
                return;
            }
            if(args[3]=="add")Check(new WindEdit(path,pid).Encode("霜月城")=="shuang yue cheng","清风出码失败");
            var main=catalog.Books.Single(b=>b.file=="user.dict.yaml");
            var sub=catalog.Books.Single(b=>b.name=="测试");
            var word=catalog.Search(sub.id.ToString(),"星河",true,0).rows.SingleOrDefault();
            var change=new Change{action=args[3],target=main.id,word="月光",code="yue guang",weight="4200"};
            if (word!=null) change.rows=new[]{new RowId{book=sub.id,line=word.line}};
            if (args[3]=="edit")
            {
                var moon=catalog.Search(main.id.ToString(),"月光",true,0).rows.Single();
                change.rows=new[]{new RowId{book=main.id,line=moon.line}};
                change.word="月色";
                change.code="yue se";
            }
            if (args[3]=="weight")
            {
                change.rows=catalog.Search("user","",false,0).rows.Select(e=>new RowId{book=e.book,line=e.line}).ToArray();
                change.weight="5200";
            }
            if (args[3]=="restore") change.backup=store.History().First().id;
            if(args[3].StartsWith("phrase-"))
            {
                var phrases=catalog.Books.Single(b=>b.origin=="userPhrase");
                var existing=catalog.Search("phrase","wdmtest",true,0).rows.FirstOrDefault();
                change=new Change{action=args[3].Substring(7),code="wdmtest",word="清风短语测试",weight="1200",target=phrases.id,position=2};
                if(existing!=null)change.rows=new[]{new RowId{book=phrases.id,line=existing.line}};
                if(change.action=="edit"){change.word="清风短语测试二"; change.position=3;}
                if(change.action=="weight")change.weight="3700";
            }
            string status;
            try { status=store.Save(catalog,change,new WindEdit(path,pid)); }
            catch(Exception ex) { Console.WriteLine(ex.GetType().Name+" "+ex.Message);Environment.ExitCode=1;return; }
            Console.WriteLine(status);
            Check(status.Contains("自动刷新"),"未成功刷新");
            return;
        }
        if (args.Length==2)
        {
            var watch=Stopwatch.StartNew();
            var real=Catalog.Load(args[0],args[1]);
            Console.WriteLine("editable="+real.Books.Count(b=>b.editable));
            Console.WriteLine($"books={real.Books.Count}, rows={real.Books.Sum(b=>b.count)}, disabled={real.Books.Count(b=>b.enabled==false)}, warnings={real.Warnings.Count}, load={watch.ElapsedMilliseconds}ms");
            foreach (var w in real.Warnings) Console.WriteLine(w);
            foreach (var g in real.Books.GroupBy(b=>b.group)) Console.WriteLine($"{g.Key}: {g.Count()} / {g.Sum(b=>b.count)}");
            foreach(var domain in DictionaryDomain.Discover(args[0],args[1]).Select(d=>d.id).Where(id=>id!="pinyin")){
                var table=Catalog.Load(args[0],args[1],domain);
                var sample=domain=="wubi86"?"中国":"Hello";
                var encoding=new Pronunciation(args[0],null,table).Suggest(sample).code;
                Console.WriteLine($"{domain} system={table.Books.Where(b=>b.isSystem&&!b.isPhrase).Sum(b=>b.count)}, books={table.Books.Count}, warnings={table.Warnings.Count}, sample={encoding}");
                foreach(var warning in table.Warnings)Console.WriteLine(warning);
                if(domain=="wubi86")Check(encoding=="khlg"&&table.SameCode("a").total>=2,"五笔出码及重码");
            }
            Console.WriteLine($"merged copies={real.Books.Sum(b=>b.duplicateFiles.Count)}, duplicate rows excluded={real.Books.Sum(b=>(long)b.count*b.duplicateFiles.Count)}");
            foreach(var b in real.Books.Where(b=>b.isSystem && b.duplicateFiles.Count>0))
                Console.WriteLine($"{b.origin} {b.file}: {b.count} rows, {b.duplicateFiles.Count} copies merged");
            watch.Restart();
            Check(real.Search("all","你好",true,0).total>0,"missing system text");
            Console.WriteLine($"exact={watch.ElapsedMilliseconds}ms");
            foreach(var column in new[]{"weight","code"})
            {
                watch.Restart();
                var top=real.Search("all","",false,0,sort:column,descending:true);
                long first=watch.ElapsedMilliseconds;
                var next=real.Search("all","",false,1,sort:column,descending:true);
                Check(top.total==next.total && !top.rows.Intersect(next.rows).Any(),"跨页排序");
                Console.WriteLine($"{column} sort={first}ms, next={watch.ElapsedMilliseconds-first}ms");
            }
            var reading=new Pronunciation(args[0],null).Suggest("霜月城");
            Check(reading.code=="shuang yue cheng","本机拼音表");
            foreach (var src in new[]{real.Books.Where(b=>b.editable).OrderByDescending(b=>b.count).First(),real.Books.OrderByDescending(b=>b.count).First()})
            {
                watch.Restart();
                var analysis=new Relations(real,src.id,null);
                Check(analysis.managedOnly+analysis.systemOnly+analysis.both==analysis.overall.shared,"来源分项合计");
                Check(analysis.total<=src.count && analysis.overall.shared+analysis.overall.otherCode<=analysis.total,"真实词库对照");
                Console.WriteLine($"analysis rows={src.count} elapsed={watch.ElapsedMilliseconds}ms");
            }
            return;
        }
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"wdm-"+Guid.NewGuid().ToString("N").Substring(0,12));
        try
        {
            Save(root,"config.toml","[schema]\nactive=\"shuangpin\"");
            Save(root,"data/pinyin/dicts.toml","[schemas.shuangpin]\noff = [\"乙\"]");
            Save(root,"data/pinyin/dicts/乙.dict.yaml","---\ncolumns:\n  - code\n  - text\n  - weight\n...\nchong xing\t重行\t400\n");
            Save(root,"data/pinyin/dicts/甲.dict.yaml","---\ncolumns: [text, code, weight]\n...\n重行\tzhong hang\t1\n重行舟\tzhong xing zhou\n");
            Save(root,"data/pinyin/user.dict.yaml","重行\tchongxing\n");
            Save(root,"data/schemas/pinyin/cn_dicts/base.dict.yaml",string.Concat(Enumerable.Range(0,198).Select(i=>$"示例{i}\tshi li\t{i}\n")));
            var c=Catalog.Load(root,root);
            Check(c.Warnings.Count==0 && c.Books.Count==4 && c.Scheme=="pinyin","全拼双拼共用拼音词库");
            var p=c.Search("all","重行",true,0);
            Check(p.total==3 && p.sources==3 && p.rows[0].weight=="","exact");
            Check(c.Search("user","重行",false,0).total==4,"contains");
            var r=c.Search("all","CHONG XING",true,0);
            Check(r.total==2 && r.rows.Any(e=>e.weight=="400" && c.Books[e.book].enabled==false),"code / disabled");
            Check(c.Search("all","",false,1).rows[0].word=="示例96","pagination");
            Check(c.Search("all","",false,2).rows.Count==2,"last page");
            var anchorRow=c.Search("all","示例197",true,0).rows.Single();
            var identity=c.Books[anchorRow.book].identity;
            var mark=Catalog.Fingerprint(anchorRow);
            Check(c.Locate(identity,1,mark,default)==anchorRow&&c.Locate(identity,anchorRow.line,"missing",default)==null,"按内容定位，不误用旧行号");
            Check(c.Search("all","",false,0,focus:anchorRow).page==2&&
                c.Search("all","示例",false,0,focus:anchorRow).located==197&&
                c.Search("all","示例",false,0,focus:anchorRow).page==1,"原顺序及筛选后的跨页定位");
            Check(c.Search("all","示例",false,99).page==1&&c.Search("all","示例",false,99,sort:"weight").page==1&&
                c.Search("all","示例",false,0,sort:"weight",focus:anchorRow).located==197,"末页回退和缓存排序定位");
            Check(c.Search("system","重行",false,0).total==0,"scope");
            Check(c.Search("all","示例",false,1).rows.Count==98,"filtered pagination");
            Check(c.Search("all","示例",false,1,sort:"weight",descending:true).rows[0].weight=="97","全量权重排序后分页");
            Check(c.Search("all","",false,2,sort:"weight",descending:true).rows.All(x=>x.weight==""),"无权重置后");
            Check(c.Search("all","",false,0,sort:"weight").rows.First().weight=="0","零权重");
            Check(c.Search("all","",false,0,sort:"weight",from:0,to:201).total==4,"排序后跨页跳过只读记录");
            Check(c.Search("all","",false,0,sort:"code").rows[0].word=="重行","编码升序");
            int first=c.Books.Single(b=>b.name=="甲").id;
            int second=c.Books.Single(b=>b.name=="乙").id;
            var report=new Relations(c,0,null);
            Check(report.overall.shared==1 && report.overall.otherCode==0,"same takes precedence");
            Check(report.managedOnly==1 && c.Search("all","",false,0,filter:report.Filter(-1,"managedOnly")).total==1,"仅自管库");
            Check(report.peers.Single(p=>p.id==first).otherCode==1,"other reading");
            Check(c.Search("all","",false,0,filter:report.Filter(second,"same")).total==1,"same reading");
            var limited=new Relations(c,first,new[]{second});
            Check(limited.total==2 && limited.overall.otherCode==1 && limited.overall.shared==0,"limited compare");
            Check(c.Search("all","",false,0,filter:limited.Filter(-1,"only")).rows.Single().word=="重行舟","unique");
            Check(c.Search("all","重行",true,0,include:new[]{first,second}).total==2,"category filter");
            Save(root,"data/pinyin_map.txt","U+5973: nǚ,rǔ # 女\nU+513F: ér # 儿\n");
            var fallback=new Pronunciation(root,_=>throw new IOException()).Suggest("女儿");
            Check(fallback.code=="nv er" && !fallback.online && fallback.choices.Count==1,"offline fallback");
            Edits(root,c);
            PhraseEdits(Path.Combine(root,"短语测试"));
            MultiCodes(Path.Combine(root,"一词多码"));
            ProfileTests(Path.Combine(root,"位置测试"));
            TransactionTests(Path.Combine(root,"事务测试"));
            TemporaryTests(Path.Combine(root,"临时测试"));
            BackupCleanup(Path.Combine(root,"清理测试"));
            BookLibraries(Path.Combine(root,"用户分库测试"));
            NewPhrases(Path.Combine(root,"分组测试"));
            LinkedPhrases(Path.Combine(root,"关联短语测试"));
            WindEditTests(Path.Combine(root,"通信测试"));
            LinkTests(Path.Combine(root,"链接测试"));
            EncodingTests(Path.Combine(root,"编码测试"));
            ExtensionCopies(Path.Combine(root,"扩展副本"));
            OverrideTests(Path.Combine(root,"覆盖恢复"));
            NoteTests(Path.Combine(root,"条目备注"));
            DomainIsolation(Path.Combine(root,"词库方案"));
            DiscoverTables(Path.Combine(root,"自动识别"));
            var demo=Path.Combine(root,"关系测试");
            Save(demo,"data/pinyin/user.dict.yaml","甲\tjia\n乙\tyi\n丙\tbing\n丁\tding\n戊\twu\n己\tji\n庚\tgeng\n");
            Save(demo,"data/pinyin/dicts/自管.dict.yaml","甲\tjia\n乙\tYI\n丙\tbei\n");
            Save(demo,"data/schemas/pinyin/cn_dicts/base.dict.yaml","乙\ty i\n丙\tbing\n戊\tW\n"+string.Concat(Enumerable.Repeat("重叠\tchong die\n",101)));
            Save(demo,"data/schemas/pinyin/ext/内置.dict.yaml","乙\tyi\n丙\tBING\n重叠\tchong die\n");
            Save(demo,"schemas/pinyin/ext/用户.dict.yaml","甲\tjia\n庚\tgeng\n重叠\tchong die\n");
            Save(demo,"data/pinyin/temp.dict.yaml","丁\tding\n丙\tbing\n");
            var sample=Catalog.Load(demo,demo);
            var hits=sample.Search("all","重叠",true,0,wordOnly:true);
            Check(hits.rows.Count==100 && hits.sources==3 && hits.sourceIds.Count(id=>sample.Books[id].isSystem)==2,"命中来源不受分页影响");
            var buckets=new Relations(sample,0,sample.Books.Select(b=>b.id).ToArray());
            string Words(string kind)=>string.Concat(sample.Search("all","",false,0,filter:buckets.Filter(-1,kind)).rows.Select(r=>r.word));
            Check(buckets.managedOnly==2 && Words("managedOnly")=="甲庚","用户扩展和分库");
            Check(buckets.systemOnly==1 && Words("systemOnly")=="丙","系统重叠允许保留");
            Check(buckets.both==1 && Words("both")=="乙","系统与自管同时收录");
            Check(Words("managed")=="甲乙庚","自管库重叠排除仅系统库");
            Check(buckets.temporaryOnly==1 && Words("temporaryOnly")=="丁" && Words("other")=="戊" && Words("only")=="己","临时、异码与独有互斥");
            var restricted=new Relations(sample,0,sample.Books.Where(b=>b.isSystem).Select(b=>b.id).ToArray());
            Check(restricted.systemOnly==2 && restricted.both==0,"限定范围");
            Check(sample.Books.Where(b=>b.isSystem).All(b=>!b.editable),"系统只读");
            Save(root,"data/pinyin/dicts/坏.dict.yaml","---\ncolumns: [text, weight]\n...\n示例\t42");
            Check(Catalog.Load(root,root).Warnings.Count==1,"unsupported");
            Console.WriteLine("WDM catalog checks passed.");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
    }
    static void DiscoverTables(string root)
    {
        const string id="test_42";
        const string prefix="schemas/test_42/";
        const string schema="[schema]\nid='test_42'\nname='自定义'\nhidden=true\n[engine]\ntype='codetable'\n[engine.codetable]\nmax_code_length=3\nbase_sort='natural'\n[[dictionaries]]\npath='test_42/generated.dict.yaml'\ntype='rime_codetable'\n[encoder]\n[[encoder.rules]]\nlength_equal=2\nformula='AaBaBb'\n";
        Save(root,"schemas/test_42.schema.toml",schema);
        Save(root,prefix+"source.dict.yaml","源\tyuan\t300\n");
        const string generated="甲\tjq\t300\n乙\tyi\t400\n月\t;\t100\n明\t;\t600\n";
        Save(root,prefix+"generated.dict.yaml",generated);
        Save(root,"data/schemas/mix.schema.toml","[engine]\ntype='mixed'");
        Save(root,"data/schemas/broken.schema.toml","[broken");
        Save(root,"schemas/missing.schema.toml",schema.Replace("test_42","missing"));
        Save(root,"schemas/out.schema.toml",schema.Replace("id='test_42'","id='out'").Replace("test_42/generated","../secret"));
        Save(root,"secret.dict.yaml","外\twai\t1\n");
        Save(root,"schemas/duplicate.schema.toml",schema.Replace("id='test_42'","id='pinyin'"));
        Save(root,"data/pinyin/user.dict.yaml","甲\tjia\t900\n");
        var notes=new System.Collections.Generic.List<string>();
        var item=DictionaryDomain.Discover(root,root,notes).Single();
        Check(item.id==id&&item.table&&item.imported&&item.maxLength==3&&item.natural&&notes.Count==4,"自动识别、冲突和异常方案");
        var c=Catalog.Load(root,root,id);
        var source=c.Books.Single(b=>b.thirdParty);
        Check(source.count==4&&!source.editable&&c.Search("all","源",true,0).total==0,"只读加载声明的码表，排除生成源文件");
        Check(c.SameCode(";").rows.First().word=="月","符号编码按码表顺序");
        var code=new Pronunciation(root,null,c);
        Check(code.Suggest("甲乙").code=="jyi"&&code.Suggest("月").code==";"&&code.Suggest("未知").code=="","通用取码公式和查表");
        var store=new Storage(root,root,id);
        var change=new Change{action="add",target=0,word="云",code="long",weight="200"};
        try{store.Save(c,change);throw new Exception("未拦截超长编码");}catch(InvalidDataException){}
        change.code=";";
        store.Save(c,change);
        Check(Catalog.Load(root,root,id).SameCode(";").total==3 && File.ReadAllText(Path.Combine(root,prefix+"generated.dict.yaml"))==generated,"写入独立用户词库");
        Console.WriteLine("Discovered table, read-only source, custom rules and invalid manifest checks passed.");
    }
    static void DomainIsolation(string root)
    {
        Save(root,"data/schemas/wubi86.schema.toml","[engine]\ntype='codetable'\n[[dictionaries]]\npath='wubi86/main.dict.yaml'\ndefault=true\n");
        Save(root,"data/schemas/wubi86/main.dict.yaml","---\ncolumns: [code, text, weight]\n...\na\t工\t9000\na\t戈\t9100\naaaa\t工\t8000\nkhk\t中\t20\nyygy\t文\t20\n");
        Save(root,"data/schemas/english.schema.toml","[[dictionaries]]\npath='english/en.dict.yaml'\ndefault=true\n");
        Save(root,"data/schemas/english/en.dict.yaml","Hello\tHello\n");
        Save(root,"data/pinyin/user.dict.yaml","工\tgong\t80\n");
        Save(root,"data/phrases.dict.yaml","---\ncolumns: [code,text,weight,position,enabled,category,overrides_system]\nwind: {kind: phrases, escape: true}\n...\n"+
            "spa\tSpaceTools\t1800\t1\t0\t\t0\nspac\tSpaceTools\t1800\t0\t1\t\t0\na\t专用短语\t9999\t0\t1\t\t0\n");
        Catalog Load(string scheme)=>Catalog.Load(root,root,scheme);
        var w=Load("wubi86");
        var en=Load("english");
        var p=Load("pinyin");
        var wb=new Storage(root,root,"wubi86");
        var english=new Storage(root,root,"english");
        var py=new Storage(root,root);
        var englishCodes=new Pronunciation(root,null,en);
        Check(englishCodes.Suggest("OpenBook").code=="openbook"&&englishCodes.Suggest("OpenBook",false).code=="OpenBook"&&
            englishCodes.Suggest("ABC-123").code=="abc-123"&&englishCodes.Suggest(new string('X',33)).code=="","英文出码大小写及长度上限");
        Check(englishCodes.Suggest("vibe coding").code=="vibecoding"&&
            englishCodes.Suggest("Visual  Studio\u3000Code",false).code=="VisualStudioCode"&&
            englishCodes.Suggest("Wi-Fi\u3000 6.0").code=="wi-fi6.0"&&
            englishCodes.Suggest("A\u00a0B\u200bC").code=="a\u00a0b\u200bc","英文自动出码只去除半角和全角空格");
        var boundary=new string('A',16)+" \u3000"+new string('B',16);
        Check(englishCodes.Suggest(boundary).code.Length==32&&englishCodes.Suggest(boundary+"C").code==""&&
            englishCodes.Suggest("A"+new string(' ',256)+"B").code=="ab","英文按去掉空格后的编码长度判断上限");
        Check(en.InspectCode(0,"vibecoding")==null&&en.InspectCode(0,"vibe coding") is {error:false,cleaned:"vibecoding"}&&
            p.InspectCode(0,"qing feng")==null,"英文手填空格仍提示，拼音音节分隔不提示");
        var spell=new Pronunciation(root,null,w);
        Check(spell.Suggest("中文").code=="khyy" && spell.Suggest("中文工").code=="kyaa" &&
            spell.Suggest("中文中文工").code=="kyka" && spell.Suggest("工").code=="aaaa","离线五笔取码");
        Check(w.SameCode("a").total==2 && w.SameCode("a").rows[0].word=="戈" && w.Search("all","工",true,0).total==2 &&
            spell.Suggest("专用短语").code=="","短语触发码不用于出码和同码候选");
        foreach(var catalog in new[]{w,en,p}){
            var hits=catalog.Search("all","SpaceTools",true,0,sort:"code");
            Check(hits.total==2 && hits.rows[0].phrase?.enabled==false && hits.rows[1].phrase?.enabled==true &&
                catalog.Search("all","spacetoo",false,0).total==2 && catalog.Search("all","sp",false,0).total==2 &&
                catalog.Search("all","spac",true,0).rows.Single().word=="SpaceTools" &&
                catalog.Search("user","SpaceTools",true,0).total==0,"全部词库按内容和编码查找启用及停用短语");
        }
        var mixed=p.Search("all","",false,0,allEditable:true).rows.Select(r=>new RowId{book=r.book,line=r.line}).ToArray();
        Check(mixed.Length==4,"全部词库可选择普通词条和用户短语");
        foreach(var action in new[]{"weight","delete"})
            ExpectFailure<InvalidOperationException>(()=>py.Save(p,new Change{action=action,rows=mixed,weight="500"}),"分开操作");
        ExpectFailure<InvalidOperationException>(()=>py.Save(p,new Change{action="move",target=0,rows=mixed.Skip(1).ToArray()}),"分开操作");
        Check(Load("pinyin").Search("all","",false,0).total==4 && !py.History().Any(),"混选不会写入词库");
        Check(en.Search("all","HELLO",true,0,wordOnly:true).total==1 && en.Search("all","工",true,0).total==0,"英文查询隔离");
        Check(w.Books[0].pendingCreation && !Directory.Exists(Path.Combine(root,"data/wubi86")),"查阅不新建用户文件");
        Change Add(string word,string code)=>new(){action="add",target=0,word=word,code=code,weight="800"};
        ExpectFailure<InvalidDataException>(()=>wb.Save(w,Add("中文","zhong wen")),"本方案编码最多");
        ExpectFailure<InvalidOperationException>(()=>py.Save(w,Add("中文","khyy")),"词库方案已切换");
        wb.Save(w,Add("中文","khyy"));
        english.Save(en,Add("Wind","Wind"));
        Check(File.ReadAllText(Path.Combine(root,"data/wubi86/user.dict.yaml")).Contains("khyy\t中文\t800"),"五笔编码列在前");
        var backup=wb.History().Single();
        Check(english.History().Single().id!=backup.id && py.History().Length==0,"保存记录隔离");
        var undo=new Change{action="restore",backup=backup.id};
        ExpectFailure<InvalidDataException>(()=>english.Save(Load("english"),undo),"找不到所选备份");
        wb.Save(Load("wubi86"),undo);
        Check(Load("wubi86").Books[0].count==0 && Load("english").Books[0].count==1 && p.Books[0].count==1,"恢复只影响当前方案");
        wb.UpdateBookOptions("{}",@"{""locked"":[""main/user.dict.yaml""]}");
        Check(py.ReadBookOptions()=="{}" && english.ReadBookOptions()=="{}","同名文件保护分开");
        ExpectFailure<InvalidOperationException>(()=>wb.Save(Load("wubi86"),Add("中文","khyy")),"已设为只读");
        Console.WriteLine("Domain routing, code, isolation and recovery checks passed.");
    }
    static void ExtensionCopies(string root)
    {
        const string ext="pinyin/ext/animal.dict.yaml";
        const string data="苍鹭\tcang lu\t400\n白鹭\tbai lu\t300\n";
        Save(root,"data/schemas/pinyin.schema.toml","[[dictionaries]]\npath='pinyin/ext/animal.dict.yaml'\nlabel='动物'\n");
        Save(root,"data/pinyin/user.dict.yaml","苍鹭\tcang lu\t900\n");
        Save(root,"data/schemas/"+ext,data);
        Save(root,"schemas/"+ext,data);
        Save(root,"schemas/pinyin/ext/别名.dict.yaml",data);
        Save(root,"schemas/pinyin/ext/补充.dict.yaml","夜鹭\tye lu\t900\n");
        var c=Catalog.Load(root,root);
        var animal=c.Books.Single(b=>b.isSystem);
        Check(c.Books.Count==3 && c.Books.Sum(b=>b.count)==4 && animal.name=="动物 · 用户覆盖"&&animal.identicalOverride &&
            animal.duplicateFiles.Count==2 && animal.count==2 && !animal.editable,"同名同内容仍显示用户覆盖");
        Check(c.Books.Single(b=>b.origin=="localExt").file=="补充.dict.yaml","单独引入的扩展保留用户身份");
        var result=c.Search("all","白鹭",true,0,wordOnly:true);
        Check(result.total==1 && result.sources==1 && result.sourceIds.Single()==animal.id,"合并后搜索和收录来源不重复");
        Check(c.Search("all","",false,0,sort:"weight").rows.All(e=>e.book==c.Books[e.book].id),"合并后索引连续");
        var report=new Relations(c,0,null);
        Check(report.peers.Count==2 && report.systemOnly==1 && report.both==0 && report.managedOnly==0,"同一副本不会制造跨库重叠");
        Save(root,"schemas/"+ext,data.Replace("400","401"));
        c=Catalog.Load(root,root);
        var modified=c.Books.Single(b=>b.hasOverride);
        Check(modified.name=="动物 · 用户覆盖" && modified.isSystem && !modified.editable &&
            c.Search("all","苍鹭",true,0).rows.Single(r=>r.book==modified.id).weight=="401" &&
            !c.Books.Any(b=>b.name=="动物 · 内置"),"只加载覆盖文件，独立的别名文件仍保留");
        Check(c.CompareOverride(modified.id).rows.Single().kind=="weight","同大小不同权重");
        Save(root,"schemas/"+ext,data);
        c=Catalog.Load(root,root);
        Check(c.Books.Count==3 && c.Books.Single(b=>b.hasOverride).identicalOverride && c.Search("all","白鹭",true,0).total==1,"相同覆盖去重");
        Check(File.ReadAllText(Path.Combine(root,"schemas/"+ext))==data &&
            File.ReadAllText(Path.Combine(root,"data/schemas/"+ext))==data,"文件仍完整保留");
    }
    static void PhraseEdits(string root)
    {
        const string name="data/phrases.dict.yaml";
        const string data="# 测试\r\n---\r\ncolumns: [code, text, weight, position, enabled, category, overrides_system]\r\nwind: {kind: phrases, escape: true}\r\n...\r\nabc\t一\\n二\\\\三\t100\t4\t0\t分类\t0\r\ndate\t$Y\t500\t1\t1\t\t1\r\n";
        Save(root,name,data);
        Save(root,"data/phrases/datetime.phrases.toml","[[phrases]]\ncode='date'\ntext='$Y'\nplatform='windows'\n");
        var store=new Storage(root,root);
        Catalog Load()=>Catalog.Load(root,root);
        var c=Load();
        Check(c.Search("all","",false,0).total==3 && c.Search("phrase","",false,0).total==3 &&
            c.Search("all","date",true,0).sources==2 && c.Search("all","date",true,0,allEditable:true).total==1,
            "全部词库包含系统及用户短语，系统短语只读");
        var items=c.Search("phrase","",false,0).rows;
        Check(items[0].word=="一\n二\\三" && items[0].phrase?.enabled==false && items[1].phrase?.overrides==true,"转义和覆盖");
        Check(items[2].phrase?.platform=="windows" && items[2].weight=="1000" && !c.Books[1].editable,"系统默认属性");
        var change=new Change{action="weight",weight="1200",rows=new[]{new RowId{book=0,line=6}}};
        store.Save(c,change);
        Check(File.ReadAllText(Path.Combine(root,name))==data.Replace("\t100\t","\t1200\t"),"保留额外列");
        store.Save(Load(),new Change{action="restore",backup=store.History().First().id});
        Check(File.ReadAllText(Path.Combine(root,name))==data,"短语恢复");
        change.weight="10001";
        try { store.Save(Load(),change); throw new Exception("错误权重"); }catch(InvalidDataException){}
        change.action="delete";change.rows[0].book=1;change.rows[0].line=1;
        try { store.Save(Load(),change); throw new Exception("系统短语写入"); }catch(InvalidOperationException){}
    }
    static void Edits(string root,Catalog c)
    {
        string file=Path.Combine(root,"data/pinyin/dicts/甲.dict.yaml");
        string other=Path.Combine(root,"data/pinyin/dicts/乙.dict.yaml");
        int a=c.Books.Single(x=>x.name=="甲").id;
        int b=c.Books.Single(x=>x.name=="乙").id;
        int system=c.Books.Single(x=>x.group=="system").id;
        var storage=new Storage(root,root);
        Catalog Load()=>Catalog.Load(root,root);
        RowId Row(int id,int line)=>new(){book=id,line=line};
        var initial=File.ReadAllBytes(file);
        var initialB=File.ReadAllBytes(other);
        const string policy=@"{""locked"":[""sub/甲.dict.yaml""],""aliases"":{""sub/甲.dict.yaml"":""工作""}}";
        storage.UpdateBookOptions("{}",policy);
        var guarded=Load();
        guarded.Configure(storage.ReadBookOptions());
        Check(guarded.Search("all","",false,0,allEditable:true).total==2,"select matches excludes protected rows");
        Check(guarded.Search("all","",false,0,from:0,to:5).rows.All(row=>row.book!=a),"range excludes protected rows");
        var keys=new[]{a,b};
        var firstName=guarded.Search("all","",false,0,include:keys,sort:"book").rows.First().book;
        guarded.Configure(@"{""aliases"":{""sub/甲.dict.yaml"":""ZZZ"",""sub/乙.dict.yaml"":""AAA""}}");
        Check(guarded.Search("all","",false,0,include:keys,sort:"book").rows.First().book==firstName,"ignore legacy aliases when sorting");
        guarded.Configure(policy);
        Check(guarded.Books[a].locked && guarded.Books[a].canEdit && !guarded.Books[a].editable &&
            guarded.Books[a].name=="甲","protect while keeping original name");
        ExpectFailure<InvalidOperationException>(()=>storage.UpdateBookOptions("{}","{}"),"其他窗口已修改词库设置");
        ExpectFailure<InvalidOperationException>(()=>storage.Save(c,new Change{action="add",target=a,word="新词",code="xin ci",weight="1000"}),"已设为只读");
        ExpectFailure<InvalidOperationException>(()=>storage.Save(c,new Change{action="delete",rows=new[]{Row(a,4)}}),"已设为只读");
        ExpectFailure<InvalidOperationException>(()=>storage.Save(c,new Change{action="move",target=b,rows=new[]{Row(a,4)}}),"已设为只读");
        ExpectFailure<InvalidOperationException>(()=>storage.Save(c,new Change{action="move",target=a,rows=new[]{Row(b,7)}}),"已设为只读");
        ExpectFailure<InvalidOperationException>(()=>storage.Save(c,new Change{action="weight",mode="add",weight="12",rows=new[]{Row(b,7),Row(a,4)}}),"已设为只读");
        Check(File.ReadAllBytes(file).SequenceEqual(initial)&&File.ReadAllBytes(other).SequenceEqual(initialB)&&!storage.History().Any(),"no partial writes");
        storage.UpdateBookOptions(policy,"{}");
        ExpectFailure<InvalidOperationException>(()=>storage.Save(c,new Change{action="delete",rows=new[]{Row(system,1)}}),"可编辑的用户主词库或分库");
        ExpectFailure<InvalidOperationException>(()=>storage.Save(c,new Change{action="move",target=0,rows=new[]{Row(b,7)}}),"同词同码");
        ExpectFailure<InvalidOperationException>(()=>storage.Save(c,new Change{action="move",target=a,rows=new[]{Row(a,4)}}),"不能同时是来源词库");
        ExpectFailure<InvalidDataException>(()=>storage.Save(c,new Change{action="add",target=a,word="词\n条",code="ci tiao"}),"控制字符");
        var weight=new Change{action="weight",mode="add",weight="-200",rows=new[]{Row(a,4),Row(b,7)}};
        storage.Save(c,weight);
        Check(File.ReadAllText(file).Contains("zhong hang\t-199") && File.ReadAllText(other).Contains("重行\t200"),"multi weight");
        string id=storage.History().First().id;
        var restore=new Change{action="restore",backup=id};
        ExpectFailure<IOException>(()=>storage.Save(c,weight),"已被其他程序改动");
        storage.UpdateBookOptions("{}",policy);
        ExpectFailure<InvalidOperationException>(()=>storage.Save(Load(),restore),"已设为只读");
        Check(storage.History().First().id==id&&File.ReadAllText(other).Contains("重行\t200"),"preserve backup and other dictionary");
        storage.UpdateBookOptions(policy,"{}");
        storage.Save(Load(),restore);
        Check(File.ReadAllBytes(file).SequenceEqual(initial) && File.ReadAllBytes(other).SequenceEqual(initialB),"restore both");
        var move=new Change{action="move",target=b,rows=new[]{Row(a,4)}};
        // 目标先写入，来源由测试进程持有，第二次替换失败必须回退目标。
        using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
            ExpectSharingViolation(()=>storage.Save(c,move));
        Check(File.ReadAllBytes(file).SequenceEqual(initial) && File.ReadAllBytes(other).SequenceEqual(initialB),"rollback");
        storage.Save(c,move);
        Check(File.ReadAllText(other).Contains("zhong hang\t重行\t1") && !File.ReadAllText(file).Contains("zhong hang"),"different column order");
        restore.backup=storage.History().First().id;
        File.AppendAllText(other,"# external\n");
        ExpectFailure<InvalidOperationException>(()=>storage.Save(Load(),restore),"后来又发生了变化");
        Check(File.ReadAllText(other).Contains("# external"),"external data preserved");
        File.WriteAllBytes(other,initialB);
        File.WriteAllText(file,"\uFEFF---\r\ncolumns: [text, code, weight]\r\n...\r\n# note\r\n文\twen\t1\n章\tzhang\t2");
        var edit=new Change{action="edit",word="文字",code="wen zi",weight="3",rows=new[]{Row(a,5)}};
        storage.Save(Load(),edit);
        Check(File.ReadAllBytes(file).Take(3).SequenceEqual(new byte[]{239,187,191}) &&
            File.ReadAllText(file).EndsWith("# note\r\n文字\twen zi\t3\n章\tzhang\t2"),"BOM and mixed line endings");
        restore.backup=storage.History().First().id;
        var damaged=Directory.GetFiles(root,"0.bak",SearchOption.AllDirectories).Single(x=>x.Contains(restore.backup));
        File.AppendAllText(damaged,"damaged");
        ExpectFailure<InvalidDataException>(()=>storage.Save(Load(),restore),"备份内容校验失败");
        Check(File.ReadAllText(file).Contains("文字"),"damaged backup didn't overwrite original");
        File.WriteAllText(file,string.Concat(Enumerable.Range(0,205).Select(i=>$"词{i}\tci\t1\n")));
        var all=Load().Search(a.ToString(),"词",false,0,allEditable:true);
        Check(all.rows.Count==205 && all.total==205,"select all pages");
        Console.WriteLine("Edit, rollback, conflict and backup checks passed.");
    }
}
