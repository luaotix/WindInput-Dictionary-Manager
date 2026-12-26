using System;
using System.IO;
using System.Linq;
using System.Text;
using Wdm.Core;

static partial class Tests
{
    static void EncodingTests(string root)
    {
        CodeChecks(Path.Combine(root,"编码检查"));
        BundledCodeNotices(Path.Combine(root,"内置编码提示"));
        const string file="data/pinyin/user.dict.yaml";
        var path=Path.Combine(root,file);
        var store=new Storage(root,root);
        Catalog Load()=>Catalog.Load(root,root);
        Save(root,"data/pinyin/dicts/目标.dict.yaml","其他\tqi ta\t10\n");
        foreach(var bad in new[]{
            new byte[]{0xc3,0x28},
            new byte[]{0xef,0xbb,0xbf,0xff},
            Encoding.Unicode.GetBytes("\uFEFF词\tci\t1\n"),
            Encoding.UTF8.GetBytes("词\0条\tci tiao\t10\n")
        }){
            File.WriteAllBytes(path,bad);
            var damaged=Load();
            Check(!damaged.Books.Any(b=>b.origin=="main"&&b.editable)&&damaged.Warnings.Any(w=>w.Contains("user.dict.yaml"))&&
                File.ReadAllBytes(path).SequenceEqual(bad),"无效编码或空字符不得进入可写列表");
        }
        const string original="\uFEFF词\tci\t10\r\n第二行\tdi er hang\t2147483647\t附加列\r\n";
        Save(root,file,original);
        var catalog=Load();
        var main=catalog.Books.Single(b=>b.origin=="main");
        var other=catalog.Books.Single(b=>b.origin=="sub");
        RowId[] Row(int line)=>new[]{new RowId{book=main.id,line=line}};
        foreach(string field in new[]{"\uFEFFci","ci\0tiao"}){
            ExpectFailure<InvalidDataException>(()=>store.Save(catalog,new Change{action="add",target=main.id,word="词条",code=field}),"控制字符");
            ExpectFailure<InvalidDataException>(()=>store.Save(catalog,new Change{action="add",target=main.id,word=field,code="ci"}),"控制字符");
        }
        foreach(string action in new[]{"move","edit"})
            ExpectFailure<InvalidOperationException>(()=>store.Save(catalog,new Change{action=action,target=other.id,rows=Row(2),word="测试",code="ce shi"}),"额外字段");
        foreach(var (mode,value) in new[]{("add","1"),("multiply","79228162514264337593543950335"),("set","-2147483649")})
            ExpectFailure<InvalidDataException>(()=>store.Save(catalog,new Change{action="weight",mode=mode,weight=value,rows=Row(2)}),"超出 32 位");
        Check(!store.History().Any()&&File.ReadAllBytes(path).SequenceEqual(Encoding.UTF8.GetBytes(original)),"无效修改不得写入");
        store.Save(catalog,new Change{action="edit",rows=Row(1),word="字",code="zi",weight="8"});
        Check(File.ReadAllBytes(path).SequenceEqual(Encoding.UTF8.GetBytes(original.Replace("词\tci\t10","字\tzi\t8"))),"首行修改保留单个 BOM、换行及其他记录");
        store.Save(Load(),new Change{action="restore",backup=store.History().Single().id});
        Check(File.ReadAllBytes(path).SequenceEqual(Encoding.UTF8.GetBytes(original)),"恢复首行 BOM");
        Save(root,"data/phrases.dict.yaml",Catalog.DefaultHeader+"tag\t文本\0\t1\t0\t1\t\t0\n");
        Check(!Load().Books.Any(b=>b.isPhrase&&b.editable),"空字符短语不得写入");
        long yesterday=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-86400;
        Save(root,"data/pinyin/temp.dict.yaml","---\ncolumns: [text,code,weight,count,created_at]\n...\n新\tnew\t20\t1\t"+yesterday+"\n");
        File.WriteAllBytes(Path.Combine(root,"data/pinyin/freq.table.yaml"),new byte[]{0xff,0xdd,0x80});
        var usage=Load();
        Check(usage.Warnings.Any(w=>w.Contains("词频表"))&&usage.Search("temp","",false,0).rows.Single().temp?.lastUsed==yesterday,
            "损坏词频表应回退到创建时间");
        var font=Path.Combine(root,"unknown.ttc");
        File.WriteAllBytes(font,new byte[]{116,116,99,102,0,1,0,0,255,255,255,255});
        ExpectFailure<EndOfStreamException>(()=>Typography.ReadFaces(font).ToArray(),"");
        byte[] invalid=new byte[34];
        invalid[5]=1;
        Encoding.ASCII.GetBytes("name").CopyTo(invalid,12);
        invalid[23]=28;invalid[27]=6;invalid[31]=1;invalid[33]=6;
        File.WriteAllBytes(font,invalid);
        Check(!Typography.ReadFaces(font).Any(),"错误的名称表偏移不能读成可用字体");
        Console.WriteLine("Invalid text, BOM, extra fields, weight bounds, damaged frequency table and fonts passed.");
    }

    static void BundledCodeNotices(string root)
    {
        var code=string.Join(" ",Enumerable.Repeat("qing",30));
        const string ext="schemas/pinyin/ext/示例.dict.yaml";
        string original=$"短词\tduan ci\t1\n内置长句\t{code}\t0\n";
        Save(root,"data/"+ext,original);
        Save(root,"data/schemas/pinyin/cn_dicts/base.dict.yaml",$"基础长句\t{code}\t1\n");
        Save(root,"data/pinyin/user.dict.yaml","正常\tzheng chang\t1\n");
        Catalog Load()=>Catalog.Load(root,root);
        Page Browse(Catalog data,string query="")=>data.Search("all",query,false,0,notices:CodeNotices.Empty);
        var data=Load();
        Check(Browse(data) is {total:4,pinned:0,notice:null}&&
            Browse(data,"内置长句").rows.Single().inspection?.problem.Contains("128")==true,
            "内置长编码不置顶，仍可查找并在详情核对长度");
        Save(root,ext,original);
        Check(Browse(Load()).pinned==0,"与内置原件相同的副本不重复提示");
        Save(root,ext,original+$"覆盖新增\t{code}\t2\n");
        Save(root,"data/pinyin/user.dict.yaml",$"个人长句\t{code}\t1\n");
        Save(root,"data/schemas/pinyin/ext/异常.dict.yaml",$"异常长句\t{code}\u200b\t1\n");
        data=Load();
        Check(Browse(data,"覆盖新增").pinned==1&&Browse(data,"个人长句").pinned==1&&
            Browse(data,"异常长句") is {pinned:1,notice.inspection.invisible:true}&&Browse(data,"基础长句").pinned==0,
            "用户词库、修改过的覆盖文件和含零宽字符的内置编码仍提示");
        var main=data.Books.Single(b=>b.origin=="main");
        ExpectFailure<InvalidDataException>(()=>new Storage(root,root).Save(data,
            new Change{action="add",target=main.id,word="新增长句",code=code}),"最多 128 个字符");
    }

    static void CodeChecks(string root)
    {
        const string main="data/phrases.dict.yaml",dest="data/phrases/模糊音纠正.phrases.dict.yaml";
        const string sample=Catalog.DefaultHeader+" srsm\t算什么\t1800\t1\t1\t\t0\nwwsm\t为什么\t1800\t0\t1\t\t0\n kjsm\t看什么\t1800\t0\t1\t\t0\n";
        Save(root,main,sample);
        Save(root,dest,Catalog.LibraryHeader);
        Save(root,"data/pinyin/user.dict.yaml","正常\tqing feng\t1\n连续\tqing  feng\t1\n零宽\tz\u200bw\t1\n全角\tｋj\t1\n");
        Save(root,"data/pinyin/temp.dict.yaml","---\ncolumns: [text,code,weight,count,created_at]\n...\n临时\t tmp\t80\t1\t1797857559\n");
        Save(root,"data/pinyin/freq.table.yaml","---\ncolumns: [code,text,count,last_used]\n...\nf\u200be\t词频\t3\t1797857559\n");
        Save(root,"data/pinyin/shadow.dict.yaml","---\ncolumns: [code,text,action,position,cand_id]\n...\n*\t屏蔽\tdelete\t\t\nx\u00a0y\t调整\tpin\t0\t\n");
        var store=new Storage(root,root);
        Catalog Load()=>Catalog.Load(root,root);
        var data=Load();
        var src=data.Books.Single(b=>b.origin=="userPhrase");
        var target=data.Books.Single(b=>b.origin=="phraseLib");
        var user=data.Books.Single(b=>b.origin=="main");
        Check(data.InspectCode(user.id,"qing feng")==null&&data.InspectCode(user.id,";")==null&&
            data.InspectCode(user.id,"qing  feng") is {error:false,cleaned:"qing feng"} multi&&multi.marks.Count==2&&
            data.InspectCode(user.id,"qing \u200b feng")?.cleaned=="qing feng","拼音分隔与连续空格");
        Check(data.InspectCode(src.id," srsm") is {error:true,invisible:true,cleaned:"srsm",repairable:true}&&
            data.InspectCode(src.id,"sr#sm") is {error:true,repairable:false}&&
            data.InspectCode(src.id,"s\u200br") is {error:false,invisible:true,cleaned:"sr"},"编码诊断与修正");
        var marks=data.InspectCode(src.id,"😀\u00a0\u3000\u200b\u200c\u200d\ufeff\t\r\n\u200e\u202e")!.marks;
        Check(marks[0].start==2&&marks[0].position==2&&marks.Select(m=>m.token).SequenceEqual(
            new[]{"NBSP","全空","ZWSP","ZWNJ","ZWJ","BOM","Tab","CR","LF","LRM","U+202E"}),"不可见字符名称和位置");
        var notices=store.ReadCodeNotices();
        var ignoreFile=Path.Combine(root,CodeNotices.FileName);
        Check(!File.Exists(ignoreFile),"读取提示不创建忽略记录");
        Check(data.Search("phrase","",false,0,notices:notices) is {total:3,pinned:2,sources:1} first&&
            first.rows.Select(e=>e.word).SequenceEqual(new[]{"算什么","看什么","为什么"})&&
            data.Search("all","",false,0,notices:notices,include:new[]{user.id},sort:"code") is {total:4,pinned:3} sorted&&
            sorted.rows.Last().word=="正常"&&
            data.Search("temp","",false,0,notices:notices,maxUses:1).pinned==1&&
            data.Search("temp","",false,0,notices:notices,maxUses:0).pinned==0&&
            data.Search("freq","",false,0,notices:notices).pinned==1&&
            data.Search("shadow","",false,0,notices:notices) is {total:2,pinned:1},"各列表自动置顶、排序和条件组合");
        var prompt=data.Search("phrase","",false,0,sort:"code",notices:notices);
        var ignored=store.IgnoreCode(prompt.notice!);
        var next=data.Search("phrase","",false,0,sort:"code",notices:ignored);
        Check(next.pinned==1&&next.total==3&&next.notice!=prompt.notice&&next.rows.Contains(prompt.notice!)&&
            Load().Search("phrase","",false,0,notices:new Storage(root,root).ReadCodeNotices()).pinned==1&&
            data.Search("phrase","为什么",true,0,notices:notices) is {total:1,pinned:0,notice:null}&&
            data.Search("phrase","",false,0,from:1,to:2,notices:notices).rows.Select(e=>e.word).SequenceEqual(new[]{"看什么","为什么"}),
            "忽略不隐藏行，刷新保留，排序缓存、检索与选区一致");
        Check(!File.ReadAllText(ignoreFile).Contains(prompt.notice!.code)&&
            !File.ReadAllText(ignoreFile).Contains(prompt.notice.word)&&ProfileFormat.Inspect(root).files.ContainsKey(CodeNotices.FileName),
            "个人目录只保存忽略标识并识别为配置");
        var otherWindow=new Storage(root,root,"english");
        Check(Load().Search("phrase","",false,0,notices:otherWindow.ReadCodeNotices()).pinned==1,"跨方案共用短语忽略记录");
        otherWindow.IgnoreCode(next.notice!);
        store.IgnoreCode(data.Search("freq","",false,0).rows.Single());
        var persisted=new Storage(root,root).ReadCodeNotices();
        Check(Load().Search("phrase","",false,0,notices:persisted).pinned==0&&
            Load().Search("freq","",false,0,notices:persisted).pinned==0&&
            data.Search("phrase","",false,0,notices:notices).pinned==2,"跨窗口合并且不改动已有查询快照");
        Save(root,main,Catalog.DefaultHeader+"abc\t新增\t1000\t0\t1\t\t0\n srsm\t算什么\t2200\t2\t0\t\t0\n srsm\t其他词\t1800\t1\t1\t\t0\n");
        Save(root,dest,Catalog.LibraryHeader+" srsm\t算什么\t1800\t1\t1\n");
        var shifted=Load().Search("phrase","",false,0,notices:persisted);
        Check(shifted.pinned==2&&shifted.rows.Last().word=="算什么"&&shifted.rows.Last().weight=="2200",
            "行号、权重、顺序及启停变化保留忽略，不影响其他库和其他词");
        Save(root,main,sample.Replace(" srsm","s\u200brsm"));
        Save(root,dest,Catalog.LibraryHeader);
        Check(Load().Search("phrase","",false,0,notices:persisted) is {pinned:1,notice.code:"s\u200brsm"},"编码改变后重新提示");
        Save(root,main,sample);
        var badProfile=Directory.CreateDirectory(Path.Combine(root,"损坏配置")).FullName;
        var broken=Path.Combine(badProfile,CodeNotices.FileName);
        File.WriteAllText(broken,"{");
        ExpectFailure<InvalidDataException>(()=>new Storage(root,badProfile).IgnoreCode(prompt.notice),"已保留原文件");
        Check(File.ReadAllText(broken)=="{","损坏的忽略记录不覆盖");
        var pages=Path.Combine(root,"跨页");
        Save(pages,main,Catalog.DefaultHeader+string.Concat(Enumerable.Range(0,105).Select(i=>$"a{i}\t示例{i}\t1000\t0\t1\t\t0\n"))+
            " end\t最后一条\t1200\t0\t1\t\t0\n");
        var large=Catalog.Load(pages,pages);
        foreach(string sort in new[]{"","code"}){
            var p1=large.Search("phrase","",false,0,sort:sort,notices:notices);
            var p2=large.Search("phrase","",false,1,sort:sort,notices:notices);
            var span=large.Search("phrase","",false,0,sort:sort,notices:notices,from:98,to:102);
            Check(p1.notice==p1.rows[0]&&p1.notice.word=="最后一条"&&p2.total==106&&p2.pinned==1&&
                p1.rows.Concat(p2.rows).Distinct().Count()==106&&span.rows.SequenceEqual(p1.rows.Skip(98).Concat(p2.rows.Take(3))),
                "置顶先于分页和跨页选区 "+sort);
        }
        var rows=data.Search("phrase","",false,0).rows;
        var move=new Change{action="move",target=target.id,rows=rows.Select(r=>new RowId{book=r.book,line=r.line}).ToArray()};
        ExpectFailure<InvalidDataException>(()=>store.Save(data,move),"半角空格");
        move.rows[0].correction="wrong";
        ExpectFailure<InvalidOperationException>(()=>store.Save(data,move),"预览");
        for(int i=0;i<rows.Count;i++)move.rows[i].correction=rows[i].inspection?.cleaned;
        move.rows[2].correction=null;
        move.rows[2].repair=true;
        Save(root,dest,Catalog.LibraryHeader+"kjsm\t看什么\t800\t0\t1\n");
        ExpectFailure<InvalidOperationException>(()=>store.Save(Load(),move),"同词同码");
        Check(!store.History().Any()&&File.ReadAllText(Path.Combine(root,main))==sample,"修正冲突整批拒绝");
        Save(root,dest,Catalog.LibraryHeader);
        store.Save(Load(),move);
        var moved=Load().Search("phrase","",false,0).rows;
        Check(moved.All(e=>e.book==target.id&&e.weight=="1800"&&e.phrase!.enabled)&&moved[0].phrase!.position==1&&
            moved.Select(e=>e.code).SequenceEqual(new[]{"srsm","wwsm","kjsm"}),"修正后移动保留顺序和属性");
        store.Save(Load(),new Change{action="restore",backup=store.History().Single().id});
        Check(File.ReadAllText(Path.Combine(root,main))==sample&&File.ReadAllText(Path.Combine(root,dest))==Catalog.LibraryHeader,"原样恢复异常编码");
        Console.WriteLine("Automatic code notices, ignore, cross-page selection, explicit repair and rollback passed.");
    }
}
