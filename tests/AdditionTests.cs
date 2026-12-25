using System;
using System.IO;
using System.Linq;
using Wdm.Core;

static partial class Tests
{
    static void MultiCodes(string root)
    {
        const string file="data/pinyin/user.dict.yaml";
        const string original="# 保留\r\n星河\txing he\t900\r\n其他词\txh\t80\r\n";
        Save(root,file,original);
        Save(root,"data/pinyin/dicts/乙.dict.yaml","星河\txh\t99\n");
        Save(root,"data/phrases.dict.yaml","---\ncolumns: [code,text,weight,position,enabled,category,overrides_system]\nwind: {kind: phrases, escape: true}\n...\n"+
            "old\t示例\\n内容\t2000\t3\t0\t私人\t0\nsys\t覆盖\t1000\t0\t1\t\t1\n");
        Save(root,"data/phrases/常用.phrases.dict.yaml","---\ncolumns: [code,text,weight,position,enabled]\nwind: {kind: phrase_lib, escape: true}\n...\n");
        var path=Path.Combine(root,file);
        Catalog Load()=>Catalog.Load(root,root);
        var data=Load();
        var store=new Storage(root,root);
        var add=new Change{action="add",target=0,word="星河",code="XINGHE",weight="1234",
            extraCodes=new[]{"xh","x h","xingh"," ","xhe"},supplementLine=2};
        var report=data.CheckAddition(add);
        void CommonError(Change change,string message){
            var check=data.CheckAddition(change);
            Check(check.error.Contains(message)&&!check.error.Contains("个编码")&&check.count==0&&
                !check.notes.Contains("请检查"),"公共字段不应标错编码 "+message);
            ExpectFailure<InvalidDataException>(()=>store.Save(Load(),change),message);
        }
        foreach(var word in new[]{"#词条",@"词\条"})
            CommonError(new Change{action="add",target=0,word=word,code="a",extraCodes=new[]{"b"}},"词条不能为空");
        add.weight="1.2";
        CommonError(add,"32 位整数");
        add.weight="1234";
        Check(report.count==3&&report.skipped==2&&report.notes.SequenceEqual(new[]{"已收录","其他库已收录","本次重复","可新增","","可新增"})&&
            report.existing.Single()=="xing he"&&store.History().Length==0,"检查重复、忽略空行、允许重码及其他库同词同码");
        var message=store.Save(data,add);
        var history=store.History().Single();
        Check(message.Contains("新增 3 条")&&history.title.Contains("3 条")&&history.files.Count==1&&
            File.ReadAllText(path)==original+"星河\txh\t1234\r\n星河\txingh\t1234\r\n星河\txhe\t1234\r\n","单次写入、同词不同权重及原件保护");
        ExpectFailure<InvalidOperationException>(()=>store.Save(Load(),add),"同词同码");
        Check(store.History().Length==1,"重复提交不产生备份");
        store.Save(Load(),new Change{action="restore",backup=history.id});
        Check(File.ReadAllText(path)==original,"一次撤销全部编码");
        add.extraCodes=new[]{"xh","bad\tcode"};
        ExpectFailure<InvalidDataException>(()=>store.Save(Load(),add),"第 3 个编码");
        Check(File.ReadAllText(path)==original,"部分无效整批停止");
        add.extraCodes=new[]{"xh"};
        var old=Load();
        File.AppendAllText(path,"# 外部修改");
        ExpectFailure<IOException>(()=>store.Save(old,add),"其他程序改动");
        Check(File.ReadAllText(path)==original+"# 外部修改","外部修改不覆盖");
        data=Load();
        var main=data.Books.Single(b=>b.origin=="userPhrase");
        var phrase=new Change{action="add",target=main.id,word="示例\n内容",code="old",extraCodes=new[]{"new","more"},
            position=3,enabled=false,weight="2000",supplementLine=data.Search("phrase","old",true,0).rows.Single().line};
        phrase.weight="10001";
        CommonError(phrase,"短语权重");
        phrase.weight="2000";
        phrase.position=-1;
        CommonError(phrase,"短语顺序");
        phrase.position=3;
        store.Save(data,phrase);
        var entries=Load().Search("phrase","示例\n内容",true,0).rows;
        Check(entries.Count==3&&entries.All(r=>r.phrase is {enabled:false,position:3,category:"私人"}),"多行短语补码保留属性和分类");
        phrase.supplementLine=data.Search("phrase","sys",true,0).rows.Single().line;
        phrase.word="覆盖";
        ExpectFailure<InvalidOperationException>(()=>store.Save(Load(),phrase),"不支持补充编码");
        phrase.supplementLine=0;
        phrase.target=data.Books.Single(b=>b.origin=="phraseLib").id;
        phrase.word="分库短语";
        phrase.extraCodes=new[]{"more","bad code"};
        Check(data.CheckAddition(phrase).notes.SequenceEqual(new[]{"可新增","可新增","请检查"}),"只标错异常编码行");
        ExpectFailure<InvalidDataException>(()=>store.Save(Load(),phrase),"第 3 个编码");
        phrase.extraCodes=new[]{"more","more"};
        store.Save(Load(),phrase);
        Check(Load().Search("phrase","分库短语",true,0).total==2,"短语分库批量写入");
        Console.WriteLine("Multiple codes, duplicate checks, atomic add, supplement and restore passed.");
    }
}
