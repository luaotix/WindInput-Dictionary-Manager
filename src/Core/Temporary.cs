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

public sealed partial class Catalog
{
    // 只关联同方案、同词、同码的记录。词频表计数与临时学习次数口径不同。
    private void LoadUsage(Book book)
    {
        var path=Path.Combine(Path.GetDirectoryName(book.PathName)!,"freq.table.yaml");
        var entries=book.Entries.Where(e=>e.temp!=null).ToArray();
        if(entries.Length==0)return;
        if(File.Exists(path)){
            var index=entries.ToLookup(e=>(e.word,e.Key.ToLowerInvariant()));
            try{
                using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                Read(stream,new Book(-1,"词频","freq",path,null),(text,code,used)=>{
                    if(!TempUsage.Timestamp(used,out var time))return;
                    foreach(var item in index[(text,code.Replace(" ","").ToLowerInvariant())])
                        item.temp!.lastUsed=Math.Max(time,item.temp.lastUsed);
                });
            }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException){
                foreach(var item in entries)item.temp!.lastUsed=item.temp.created;
                Warnings.Add("词频表无法读取，临时词条按创建时间显示。");
            }
        }
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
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
