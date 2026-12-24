using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Wdm.Core;

public sealed class RowId
{
    public int book { get; set; }=-1;
    public int line { get; set; }
}

public sealed class Change
{
    public string action { get; set; }="";
    public RowId[] rows { get; set; }=Array.Empty<RowId>();
    public int target { get; set; }=-1;
    public string name { get; set; }="";
    public string[] offSchemas { get; set; }=Array.Empty<string>();
    public string word { get; set; }="";
    public string code { get; set; }="";
    public string weight { get; set; }="";
    public string mode { get; set; }="set";
    public string backup { get; set; }="";
    public int position { get; set; }
    public bool enabled { get; set; }=true;
}

internal sealed class Alteration
{
    internal readonly Book Book;
    internal readonly byte[]? After;
    internal byte[]? Before => Book.Original;
    // 首次离线写入时，撤销记录保留空库文件头，事务回退则还原为文件不存在。
    internal bool Creating {get;set;}
    internal byte[]? DiskBefore=>Creating?null:Before;
    internal bool Structure=>Book.origin=="phraseRegistry" || Before==null || After==null;
    internal Alteration(Book book,byte[]? after) { Book=book; After=after; }
}

// 以原文件行号定位。保留未经编辑的行、注释、BOM、换行符以及文件头。
internal sealed class Document
{
    private static readonly UTF8Encoding Utf8 = new(false,true);
    private readonly Book book;
    private readonly string[] parts;
    private readonly string newline;
    private readonly Dictionary<int,Entry> entries;
    private readonly HashSet<string> pairs;
    private readonly List<string> added=new();
    private static string Key(string word,string code)=>word+"\t"+code.Replace(" ","").ToLowerInvariant();
    public Document(Book book)
    {
        this.book=book;
        var text=Utf8.GetString(book.Original!);
        if (text.Contains('\0')) throw new InvalidDataException("仅支持 UTF-8 词库。");
        parts=Regex.Split(text,@"(\r\n|\n|\r)");
        newline=parts.Length>1 ? parts[1] : "\r\n";
        entries=book.Entries.ToDictionary(e=>e.line);
        pairs=new HashSet<string>(book.Entries.Select(e=>Key(e.word,e.code)));
    }
    private void Unique(string word,string code)
    {
        if (!pairs.Add(Key(word,code)))
            throw new InvalidOperationException($"「{book.name}」中有同词同码的「{word}」，请先处理重复项。本次未保存。");
    }
    private string Format(string word,string code,string weight)
    {
        if(book.Definition.table && code.Length>book.Definition.maxLength)
            throw new InvalidDataException($"本方案编码最多 {book.Definition.maxLength} 个字符。");
        if(book.domain=="wubi86" && !Catalog.ValidWubi(code))
            throw new InvalidDataException("五笔编码须为 1 至 4 个小写英文字母。");
        if(book.domain=="english" && code.Length>32)throw new InvalidDataException("英文编码最多 32 个字符。");
        if (word.Length is 0 or >10000 || code.Length is 0 or >128 ||
            word.Any(char.IsControl) || code.Any(char.IsControl) || word.Contains('\\') || code.Contains('\\') ||
            word.StartsWith("#") || code.StartsWith("#") || word[0]=='\uFEFF'||code[0]=='\uFEFF')
            throw new InvalidDataException("词条和编码不能为空，最多分别为 10000 和 128 字。暂不支持控制字符、反斜杠或开头的 #、BOM。");
        if (weight!="" && !int.TryParse(weight,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out _))
            throw new InvalidDataException("权重须为 32 位整数。");
        var row=book.Word==0 ? word+"\t"+code : code+"\t"+word;
        return weight=="" ? row : row+"\t"+weight;
    }
    internal void Append(string word,string code,string weight)
    {
        Unique(word,code);
        added.Add(Format(word,code,weight));
    }
    private static string Weight(string old,Change c)
    {
        if (!decimal.TryParse(c.weight,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var operand) ||
            (c.mode!="multiply" && operand!=decimal.Truncate(operand)))
            throw new InvalidDataException("请填写整数权重，倍率可使用小数。");
        int value=0;
        if (c.mode!="set" && !int.TryParse(old,out value))
            throw new InvalidOperationException("有词条未指定整数权重，请先使用统一设置。");
        decimal result;
        try{
            result=c.mode switch {
                "set"=>operand, "add"=>value+operand, "multiply"=>decimal.Round(value*operand,0,MidpointRounding.AwayFromZero),
                _=>throw new InvalidDataException("请选择权重操作。")
            };
        }catch(OverflowException){throw new InvalidDataException("计算结果超出 32 位整数范围。");}
        if (result<int.MinValue || result>int.MaxValue) throw new InvalidDataException("计算结果超出 32 位整数范围。");
        return result.ToString(CultureInfo.InvariantCulture);
    }
    internal void Apply(int line,Change c,Document? target)
    {
        if (!entries.TryGetValue(line,out var e)) throw new InvalidOperationException("所选词条已变化或重复，请重新选择。");
        entries.Remove(line);
        int index=(line-1)*2;
        var bom=index==0 && parts[0].StartsWith("\uFEFF",StringComparison.Ordinal) ? "\uFEFF" : "";
        string[] fields=parts[index].Substring(bom.Length).Split('\t');
        if (c.action=="move" && book.isPhrase!=target!.book.isPhrase)
            throw new InvalidOperationException("短语与普通词条的格式不同，不支持互相移动。");
        if (!book.isPhrase && fields.Length>3 && c.action is "edit" or "move")
            throw new InvalidOperationException("所选记录带有额外字段，无法无损移动或编辑。");
        switch (c.action)
        {
            case "weight":
                if (fields.Length==2) Array.Resize(ref fields,3);
                fields[2]=Weight(e.weight,c);
                if(book.isPhrase)PhraseInfo.CheckWeight(fields[2]);
                parts[index]=bom+string.Join("\t",fields);
                break;
            case "edit":
                if (Key(e.word,e.code)!=Key(c.word,c.code)) Unique(c.word,c.code);
                parts[index]=bom+(book.isPhrase?PhraseInfo.Format(c,book.origin=="phraseLib",e):Format(c.word,c.code,c.weight));
                break;
            case "transferTemp":
                target!.Append(e.word,e.code,e.weight);
                goto case "delete";
            case "deleteTemp":
                goto case "delete";
            case "move":
                if(e.phrase is PhraseInfo info){
                    if(info.overrides||info.category!="")
                        throw new InvalidOperationException("系统覆盖记录或带分类的短语不能移入五列分库。本次未保存。");
                    target!.Unique(e.word,e.code);
                    target.added.Add(PhraseInfo.Format(new Change{word=e.word,code=e.code,weight=e.weight,
                        enabled=info.enabled,position=info.position},target.book.origin=="phraseLib"));
                }else target!.Append(e.word,e.code,e.weight);
                goto case "delete";
            case "delete":
                parts[index]=bom;
                if (index+1<parts.Length) parts[index+1]="";
                break;
            default: throw new InvalidOperationException("未知词条操作。");
        }
    }
    private byte[] Content()
    {
        var result=string.Concat(parts);
        if (added.Count>0)
        {
            if (result.TrimStart('\uFEFF').Length!=0 && !result.EndsWith("\n") && !result.EndsWith("\r")) result+=newline;
            result+=string.Join(newline,added)+newline;
        }
        return Utf8.GetBytes(result);
    }
    internal static List<Alteration> Plan(Catalog catalog,Change c)
    {
        var documents=new Dictionary<int,Document>();
        Document Get(int id,bool tempSource=false)
        {
            if(id>=0 && id<catalog.Books.Count && catalog.Books[id].locked)
                throw new InvalidOperationException("「"+catalog.Books[id].name+"」已设为只读，请先在词库管理中解除保护。");
            if(tempSource){
                if(id<0||id>=catalog.Books.Count||!catalog.Books[id].canManageTemp)
                    throw new InvalidOperationException("请选择可整理的临时词条。");
            }
            else if (id<0 || id>=catalog.Books.Count || !catalog.Books[id].editable)
                throw new InvalidOperationException("请选择可编辑的用户主词库或分库。");
            if (!documents.TryGetValue(id,out var doc)) documents.Add(id,doc=new Document(catalog.Books[id]));
            return doc;
        }
        if (c.action=="edit" && c.rows.Length!=1 || c.action!="add" && c.rows.Length==0)
            throw new InvalidOperationException("请选择要操作的词条。");
        c.code=c.code.Trim(); c.weight=c.weight.Trim();
        if(c.action is "systemEnabled" or "systemReset"){
            if(c.rows.Length!=1)throw new InvalidOperationException("请选择一条系统短语。");
            var source=catalog.Books.ElementAtOrDefault(c.rows[0].book);
            var row=source?.Entries.SingleOrDefault(r=>r.line==c.rows[0].line);
            if(source?.origin!="systemPhrase"||row?.phrase?.windows!=true)
                throw new InvalidOperationException("请选择适用于 Windows 的系统短语。");
            Storage.Verify(source.PathName,source.Original);
            var main=catalog.Books.FirstOrDefault(b=>b.origin=="userPhrase");
            var dest=Get(main?.id??-1);
            var existing=dest.entries.Values.Where(r=>r.word==row.word&&r.code==row.code).ToArray();
            if(existing.Length>1 || existing.Length==1&&!existing[0].phrase!.overrides)
                throw new InvalidOperationException("默认库中已有同词同码的记录，请先检查。");
            if(c.action=="systemReset"){
                if(existing.Length==0)throw new InvalidOperationException("这条短语没有覆盖记录。");
                dest.Apply(existing[0].line,new Change{action="delete"},null);
            }else{
                var old=existing.FirstOrDefault()??row;
                var replacement=new Change{action="edit",word=old.word,code=old.code,weight=old.weight,
                    position=old.phrase!.position,enabled=c.enabled};
                if(existing.Length==0){
                    if(row.phrase.enabled!=c.enabled)dest.added.Add(PhraseInfo.Format(replacement,false,system:true));
                }else dest.Apply(old.line,replacement,null);
            }
        }
        else if(c.action=="add" && Get(c.target).book.isPhrase){
            var dest=Get(c.target);
            dest.Unique(c.word,c.code);
            dest.added.Add(PhraseInfo.Format(c,dest.book.origin=="phraseLib"));
        }
        else if (c.action=="add") Get(c.target).Append(c.word.Trim(),c.code,c.weight);
        else
        {
            if(c.action=="edit" && !Get(c.rows[0].book).book.isPhrase)c.word=c.word.Trim();
            var dest=c.action is "move" or "transferTemp" ? Get(c.target) : null;
            if(c.action=="transferTemp" && dest!.book.origin is not ("main" or "sub"))
                throw new InvalidOperationException("请选择当前方案的可写主词库或分库。");
            foreach(var row in c.rows)
            {
                var source=Get(row.book,c.action is "transferTemp" or "deleteTemp");
                if (source==dest) throw new InvalidOperationException("目标词库不能同时是来源词库。");
                source.Apply(row.line,c,dest);
            }
        }
        return documents.Values.Select(d=>new Alteration(d.book,d.Content())).Where(a=>!a.After!.SequenceEqual(a.Before!)).ToList();
    }
}
