using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace Wdm.Core;

// 分类和排序由界面维护。原始词库名始终用于文件路径与清风编辑会话。
internal sealed class BookOptions
{
    public string[] locked {get;set;}=Array.Empty<string>();
    public bool Protected(Book book)=>book.group=="user" && locked.Contains(book.identity,StringComparer.OrdinalIgnoreCase);
    internal static BookOptions Parse(string text)
    {
        if(text.Length>500000)throw new InvalidDataException("词库偏好过大。");
        var value=new JavaScriptSerializer().Deserialize<BookOptions>(text);
        if(value?.locked==null)throw new InvalidDataException("词库偏好读取失败，无法确认只读状态。");
        return value;
    }
}

public sealed partial class Catalog
{
    public Book? FindBook(string path)=>Books.Concat(Tables).FirstOrDefault(b=>string.Equals(b.PathName,path,StringComparison.OrdinalIgnoreCase));

    public void Configure(string text)
    {
        var options=BookOptions.Parse(text);
        foreach(var book in Books)book.locked=options.Protected(book);
    }
}

public sealed partial class Storage
{
    public string SettingsFile {get;}
    public string ReadBookOptions()
    {
        try{return File.ReadAllText(SettingsFile);}
        catch(FileNotFoundException){return "{}";}
        catch(DirectoryNotFoundException){return "{}";}
    }
    public void UpdateBookOptions(string previous,string text)
    {
        BookOptions.Parse(text);
        using var mutex=new Mutex(false,@"Local\WdmEdit-"+key);
        try { if(!mutex.WaitOne(0))throw new InvalidOperationException("另一个窗口正在保存，请稍后重试。"); }
        catch(AbandonedMutexException){}
        try
        {
            if(previous!=ReadBookOptions())throw new InvalidOperationException("其他窗口已修改词库设置，请刷新后重试。");
            var backup=SettingsFile+".original";
            PreferenceFile.Write(SettingsFile,text,File.Exists(backup)?null:backup);
        }
        finally {mutex.ReleaseMutex();}
    }
}
