using System;
using System.IO;
using System.Linq;
using System.Text;
using Wdm.Core;

static partial class Tests
{
    static void EncodingTests(string root)
    {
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
}
