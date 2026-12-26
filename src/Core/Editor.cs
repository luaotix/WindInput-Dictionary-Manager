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
    public string? correction {get;set;}
    public bool repair {get;set;}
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
    public string[] extraCodes { get; set; }=Array.Empty<string>();
    public int supplementLine { get; set; }
    internal int Added,Skipped;
    public string weight { get; set; }="";
    public string mode { get; set; }="set";
    public string content {get;set;}="";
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
    internal static string CodeKey(string code)=>code.Replace(" ","").ToLowerInvariant();
    private static string Key(string word,string code)=>word+"\t"+CodeKey(code);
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
    internal static void ValidateFields(string word,string weight)
    {
        if (word.Length is 0 or >10000 || word.Any(char.IsControl) || word.Contains('\\') ||
            word.StartsWith("#") || word[0]=='\uFEFF')
            throw new InvalidDataException("词条不能为空，最多 10000 字。暂不支持控制字符、反斜杠或开头的 #、BOM。");
        if (weight!="" && !int.TryParse(weight,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out _))
            throw new InvalidDataException("权重须为 32 位整数。");
    }
    internal static string FormatLine(Book book,string word,string code,string weight)
    {
        var row=book.Word==0 ? word+"\t"+code : code+"\t"+word;
        return weight=="" ? row : row+"\t"+weight;
    }
    private static string Format(Book book,string word,string code,string weight)
    {
        CodeInspection.Validate(book,code);
        ValidateFields(word,weight);
        return FormatLine(book,word,code,weight);
    }
    internal void Append(string word,string code,string weight)
    {
        Unique(word,code);
        added.Add(Format(book,word,code,weight));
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
    internal void Apply(RowId row,Change c,Document? target)
    {
        int line=row.line;
        if (!entries.TryGetValue(line,out var e)) throw new InvalidOperationException("所选词条已变化或重复，请重新选择。");
        entries.Remove(line);
        int index=(line-1)*2;
        var bom=index==0 && parts[0].StartsWith("\uFEFF",StringComparison.Ordinal) ? "\uFEFF" : "";
        string[] fields=parts[index].Substring(bom.Length).Split('\t');
        if (!book.isPhrase && fields.Length>3 && c.action is "edit" or "move")
            throw new InvalidOperationException("所选记录带有额外字段，无法无损移动或编辑。");
        switch (c.action)
        {
            case "phraseEnabled":
                // 只更新单条开关，不重新编码原文、路径、分类、权重和顺序。
                if(e.phrase==null || book.origin is not ("userPhrase" or "phraseLib") || fields.Length is not (5 or 7))
                    throw new InvalidOperationException("请选择一条可编辑的用户短语。");
                fields[4]=c.enabled?"1":"0";
                parts[index]=bom+string.Join("\t",fields);
                break;
            case "weight":
                if (fields.Length==2) Array.Resize(ref fields,3);
                fields[2]=Weight(e.weight,c);
                if(book.isPhrase)PhraseInfo.CheckWeight(fields[2]);
                parts[index]=bom+string.Join("\t",fields);
                break;
            case "edit":
                if (Key(e.word,e.code)!=Key(c.word,c.code)) Unique(c.word,c.code);
                parts[index]=bom+(book.isPhrase?PhraseInfo.Format(c,book,e):Format(book,c.word,c.code,c.weight));
                break;
            case "deleteTemp":
                goto case "delete";
            case "transferTemp":
            case "move":
                var code=e.code;
                // 预览以外的行只传修正意图，按同一快照重算。已预览行仍逐字核对。
                if(row.correction!=null||row.repair){
                    var check=e.inspection;
                    if(check?.repairable!=true||check.cleaned==null||row.correction!=null&&check.cleaned!=row.correction)
                        throw new InvalidOperationException($"「{e.word}」的修正预览已变化，请重新选择。");
                    code=check.cleaned;
                }
                if(e.phrase is PhraseInfo info){
                    if(info.overrides||info.category!="")
                        throw new InvalidOperationException("系统覆盖记录或带分类的短语不能移入五列分库。本次未保存。");
                    target!.Unique(e.word,code);
                    target.added.Add(PhraseInfo.Format(new Change{word=e.word,code=code,weight=e.weight,
                        enabled=info.enabled,position=info.position},target.book));
                }else target!.Append(e.word,code,e.weight);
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
            // 普通词条和短语分别保存、备份和恢复，不能共用一次写入。
            if (!documents.TryGetValue(id,out var doc)){
                if (documents.Count>0 && documents.Values.First().book.isPhrase!=catalog.Books[id].isPhrase)
                    throw new InvalidOperationException("请将普通词条和短语分开操作。");
                documents.Add(id,doc=new Document(catalog.Books[id]));
            }
            return doc;
        }
        if ((c.action is "edit" or "phraseEnabled") && c.rows.Length!=1 || c.action!="add" && c.rows.Length==0)
            throw new InvalidOperationException("请选择要操作的词条。");
        c.weight=c.weight.Trim();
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
                dest.Apply(new RowId{line=existing[0].line},new Change{action="delete"},null);
            }else{
                var old=existing.FirstOrDefault()??row;
                var replacement=new Change{action="phraseEnabled",word=old.word,code=old.code,weight=old.weight,
                    position=old.phrase!.position,enabled=c.enabled};
                if(existing.Length==0){
                    if(row.phrase.enabled!=c.enabled)dest.added.Add(PhraseInfo.Format(replacement,dest.book,system:true));
                }else dest.Apply(new RowId{line=old.line},replacement,null);
            }
        }
        else if(c.action=="add"){
            var dest=Get(c.target);
            var batch=catalog.CheckAddition(c,preview:false);
            if(batch.error!="")throw new InvalidDataException(batch.error);
            if(batch.count==0)throw new InvalidOperationException("目标库已收录所有同词同码的记录，本次未保存。");
            dest.added.AddRange(batch.Lines);
            c.Added=batch.count;
            c.Skipped=batch.skipped;
        }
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
                try{source.Apply(row,c,dest);}
                catch(InvalidDataException ex) when(dest!=null){
                    throw new InvalidDataException($"「{source.book.name}」第 {row.line} 行，{ex.Message}本次未保存。",ex);
                }
            }
        }
        return documents.Values.Select(d=>new Alteration(d.book,d.Content())).Where(a=>!a.After!.SequenceEqual(a.Before!)).ToList();
    }
}
