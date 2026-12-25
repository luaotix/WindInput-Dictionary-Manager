using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Wdm.Core;

public sealed class TempUsage
{
    public int uses {get;}
    public long created {get;}
    public long lastUsed {get;internal set;}
    public int idle {get;internal set;}

    internal TempUsage(int count,long timestamp)
    {
        uses=count;
        created=lastUsed=timestamp;
    }
    internal static bool Timestamp(string text,out long seconds)=>
        long.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out seconds)&&seconds is >0 and <253402214400;
}

public sealed record CandidateAdjustment(string action,string position,string candidateId);

public sealed partial class Catalog
{
    // 独立于 Books，避免进入收录统计、对比、查重和普通词条写入。
    public readonly List<Book> Tables=new();
    private Book Source(int id)=>id<Books.Count?Books[id]:Tables[id-Books.Count];
    private void ScanRecords(string personal)
    {
        void Load(string key,string title,string file){
            var path=Path.Combine(personal,file);
            var table=new Book(Books.Count+Tables.Count,title,key,path,null){origin=key,domain=Scheme,pendingCreation=!File.Exists(path)};
            try{
                table.Original=table.pendingCreation?RecordHeader(key):File.ReadAllBytes(path);
                using var stream=new MemoryStream(table.Original,false);
                int skipped=Read(stream,table);
                table.canManageRecords=skipped==0&&table.StandardColumns&&Storage.LocalFolder(path,UserRoot)&&
                    (table.pendingCreation?!Directory.Exists(path):(File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.ReadOnly))==0);
                if(skipped>0)Warnings.Add($"{file} 有 {skipped} 行格式无法识别");
            }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException){
                table.Entries.Clear();
                table.Skipped=-1;
                Warnings.Add(key=="freq"?"词频表无法读取，临时词条按创建时间显示。":"候选调整文件无法读取或列定义不受支持。");
            }
            Tables.Add(table);
        }
        Load("freq","词频","freq.table.yaml");
        Load("shadow","候选调整","shadow.dict.yaml");
        // 只关联同方案、同词、同码的记录。词频表计数与临时学习次数口径不同。
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var entries=Books.Where(b=>b.group=="temp").SelectMany(b=>b.Entries).Where(e=>e.temp!=null).ToArray();
        var index=entries.ToLookup(e=>(e.word,e.Key.ToLowerInvariant()));
        foreach(var row in Tables.Where(b=>b.group=="freq").SelectMany(b=>b.Entries)){
            var time=row.temp!.lastUsed;
            row.temp.idle=(int)Math.Max(0,(now-time)/86400);
            if(entries.Length>0)foreach(var item in index[(row.word,row.Key.ToLowerInvariant())])
                item.temp!.lastUsed=Math.Max(time,item.temp.lastUsed);
        }
        foreach(var item in entries)item.temp!.idle=(int)Math.Max(0,(now-item.temp.lastUsed)/86400);
    }

    internal static void CheckTempFile(Book book)
    {
        var file=new FileInfo(book.PathName);
        if(!file.Exists||(file.Attributes&(FileAttributes.ReadOnly|FileAttributes.ReparsePoint))!=0 ||
            (file.Directory!.Attributes&FileAttributes.ReparsePoint)!=0 ||
            (file.Directory.Parent!.Attributes&FileAttributes.ReparsePoint)!=0)
            throw new IOException("临时词库不可写或目录已重定向，请检查文件位置。");
    }

    internal static void ValidateTempBackup(Book book,byte[] bytes)
    {
        using var stream=new MemoryStream(bytes,false);
        var sample=new Book(-1,book.name,"temp",book.PathName,null);
        if(Read(stream,sample)!=0||!sample.canManageTemp)
            throw new InvalidDataException("备份中的临时词库格式异常。");
    }
}
