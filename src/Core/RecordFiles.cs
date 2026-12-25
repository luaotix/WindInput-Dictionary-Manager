using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Wdm.Core;

public sealed partial class Catalog
{
    private static readonly UTF8Encoding RecordUtf8=new(false,true);
    private byte[] RecordHeader(string key)=>RecordUtf8.GetBytes(key=="shadow"?
        "---\ncolumns: [code, text, action, position, cand_id]\nwind: {kind: shadow, escape: true}\n...\n# no comment\n":
        "---\ncolumns: [code, text, count, last_used]\nwind:\n  kind: freq\n"+
        (Scheme=="pinyin"?"  code_spacing: syllable\n":"")+"  escape: true\n...\n# no comment\n");

    internal static Book ValidateRecords(Book book,byte[] bytes)
    {
        var sample=new Book(book.id,book.name,book.group,book.PathName,null);
        using var stream=new MemoryStream(bytes,false);
        const string format="的文件头、列数及数据格式。";
        int skipped;
        try{skipped=Read(stream,sample);}
        catch(DecoderFallbackException ex){throw new InvalidDataException("请使用 UTF-8 编码的"+book.name+"文件。",ex);}
        catch(InvalidDataException ex){throw new InvalidDataException("请检查"+book.name+format,ex);}
        if(skipped!=0||!sample.StandardColumns)throw new InvalidDataException("请检查"+book.name+format);
        return sample;
    }

    internal static void CheckRecordFile(Book book)
    {
        if(!book.canManageRecords||Directory.Exists(book.PathName)||
            !book.pendingCreation&&(File.GetAttributes(book.PathName)&(FileAttributes.ReadOnly|FileAttributes.ReparsePoint))!=0)
            throw new IOException(book.name+"文件不可写，请刷新后检查格式和权限。");
    }

    internal static void AcceptEmptyTable(Book book)
    {
        var bytes=File.ReadAllBytes(book.PathName);
        var sample=ValidateRecords(book,bytes);
        if(sample.count!=0)throw new IOException("清风已写入新记录，请刷新后重试。");
        book.Original=bytes;
        book.HeaderLines=sample.HeaderLines;
        book.pendingCreation=false;
        CheckRecordFile(book);
    }

    private static string[] RecordLines(byte[] bytes)=>Regex.Split(RecordUtf8.GetString(bytes),@"(\r\n|\n|\r)");
    private static string Body(Book book,byte[] bytes)=>string.Concat(RecordLines(bytes).Skip(book.HeaderLines*2));
    private static (string,string,string) RecordKey(Entry row)=>
        (Document.CodeKey(row.code),row.word,row.adjustment?.candidateId??"");

    public string RecordBody(string scope)
    {
        var book=Tables.Single(t=>t.group==scope&&t.canManageRecords);
        return Body(book,book.Original!);
    }

    public void ExportRecords(string scope,string path)
    {
        var book=Tables.Single(t=>t.group==scope&&!t.unreadable&&!t.pendingCreation);
        var full=Path.GetFullPath(path);
        if(full.StartsWith(@"\\?\")||full.StartsWith(@"\\.\"))
            throw new IOException("请使用普通文件路径导出。");
        foreach(var folder in new[]{UserRoot,InstallRoot})
            if(full.StartsWith(Path.GetFullPath(folder).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))
                throw new IOException("请导出到清风安装目录和用户数据目录以外的位置。");
        Storage.Verify(book.PathName,book.Original);
        ProfileFormat.NoLinks(Path.GetDirectoryName(full)!);
        using var file=new FileStream(full,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        file.Write(book.Original!,0,book.Original!.Length);
    }

    private const int ImportLimit=8*1024*1024;
    private static void CheckImportSize(long size)
    {
        if(size>ImportLimit)throw new InvalidDataException("导入文件不能超过 8 MiB，请保留文件头并分批导入。");
    }

    public string ImportFile(string scope,string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        long size=stream.Length;
        CheckImportSize(size);
        using var reader=new BinaryReader(stream);
        var bytes=reader.ReadBytes((int)size);
        if(bytes.Length!=size||stream.ReadByte()!=-1)throw new IOException("导入文件已变化，请重试。");
        return ImportBody(scope,bytes);
    }

    public string ImportBody(string scope,byte[] bytes)
    {
        CheckImportSize(bytes.LongLength);
        var book=Tables.Single(t=>t.group==scope&&t.canManageRecords);
        var incoming=ValidateRecords(book,bytes);
        var keys=new HashSet<(string,string,string)>(book.Entries.Select(RecordKey));
        var lines=RecordLines(bytes);
        var added=incoming.Entries.Where(e=>keys.Add(RecordKey(e))).Select(e=>lines[(e.line-1)*2]).ToArray();
        if(added.Length==0)throw new InvalidDataException("没有可导入的新记录。");
        return string.Join("\n",added);
    }

    private static string AdjustmentLine(Change change,Entry? old)
    {
        string code=change.code,word=change.word;
        if(string.IsNullOrWhiteSpace(code)||code.Length>256||code.StartsWith("#")||code.Any(char.IsControl)||
            string.IsNullOrWhiteSpace(word)||word.Length>10000||word.Contains('\0'))
            throw new InvalidDataException("请填写有效的编码和词条。");
        bool pin=change.mode=="pin";
        if(change.mode is not ("pin" or "delete")||pin&&(code=="*"||change.position<1))
            throw new InvalidDataException("置顶需要具体编码，位置从 1 开始。");
        string candidate=old!=null&&old.code==code&&old.word==word?old.adjustment!.candidateId:"";
        return string.Join("\t",PhraseInfo.Encode(code),PhraseInfo.Encode(word),change.mode,
            pin?(change.position-1).ToString():"",PhraseInfo.Encode(candidate));
    }

    internal List<Alteration> PlanRecords(Change change)
    {
        var table=Tables.SingleOrDefault(b=>b.id==change.target&&b.canManageRecords)
            ??throw new InvalidOperationException("请选择可编辑的词频或候选调整文件。");
        CheckRecordFile(table);
        var parts=RecordLines(table.Original!);
        string newline=parts[1];
        var selected=new List<Entry>();
        if(change.rows.Length>0){
            var lines=new HashSet<int>(change.rows.Select(row=>row.line));
            selected.AddRange(table.Entries.Where(entry=>lines.Contains(entry.line)));
            if(change.rows.Any(row=>row.book!=table.id)||selected.Count!=change.rows.Length)
                throw new InvalidOperationException("选中项已变化或不属于此文件，请重新选择。");
        }
        string Append(string data){
            string text=string.Concat(parts);
            return text+(text.EndsWith("\n")||text.EndsWith("\r")?"":newline)+data+newline;
        }
        string result;
        switch(change.action){
            case "deleteRecords" when selected.Count>0:
            case "clearRecords" when selected.Count==0:
                if(change.action=="clearRecords")selected.AddRange(table.Entries);
                foreach(var entry in selected){
                    int at=(entry.line-1)*2;
                    parts[at]="";
                    if(at+1<parts.Length)parts[at+1]="";
                }
                change.Added=selected.Count;
                result=string.Concat(parts);
                break;
            case "addAdjustment" when table.group=="shadow"&&selected.Count==0:
            case "editAdjustment" when table.group=="shadow"&&selected.Count==1:
                var old=selected.FirstOrDefault();
                var line=AdjustmentLine(change,old);
                if(old==null)result=Append(line);
                else {parts[(old.line-1)*2]=line;result=string.Concat(parts);}
                change.Added=1;
                break;
            case "editRecords" when selected.Count==0:
            case "importRecords" when selected.Count==0:
                string body=Regex.Replace(change.content,@"\r\n|\r|\n",newline);
                string header=string.Concat(parts.Take(table.HeaderLines*2));
                if(!header.EndsWith("\n")&&!header.EndsWith("\r"))header+=newline;
                result=change.action=="editRecords"?header+body:Append(body);
                break;
            default:throw new InvalidOperationException("请选择适用的记录和操作。");
        }
        var after=RecordUtf8.GetBytes(result);
        if(after.SequenceEqual(table.Original!))throw new InvalidOperationException("内容没有变化，无需保存。");
        var check=ValidateRecords(table,after);
        if(change.action is "editRecords" or "importRecords")
            change.Added=change.action=="importRecords"?check.count-table.count:check.count;
        if(change.action is not ("deleteRecords" or "clearRecords")){
            var keys=new HashSet<(string,string,string)>();
            foreach(var row in check.Entries)if(!keys.Add(RecordKey(row)))
                throw new InvalidOperationException($"「{row.word}」已有相同编码的记录，请先处理重复项。");
        }
        return new(){new Alteration(table,after)};
    }
}
