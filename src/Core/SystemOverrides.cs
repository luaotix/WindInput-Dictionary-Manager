using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Wdm.Core;

// 只接受内置方案声明或随包扫描得到的相对路径。页面只传快照编号，不接受文件路径。
internal sealed class SystemPair
{
    internal readonly string UserPath,InstalledPath;
    internal string? UserHash;
    internal string BuiltInHash="";
    internal SystemPair(string user,string installed){UserPath=user;InstalledPath=installed;}
    internal static string Fingerprint(Stream stream)
    {
        using var sha=SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(stream));
    }
    internal static string Fingerprint(string path)
    {
        using var stream=File.OpenRead(path);
        return Fingerprint(stream);
    }
    internal void Verify()
    {
        if(BuiltInHash==""||!File.Exists(InstalledPath)||Fingerprint(InstalledPath)!=BuiltInHash ||
            (UserHash==null ? File.Exists(UserPath) : !File.Exists(UserPath)||Fingerprint(UserPath)!=UserHash))
            throw new IOException("内置词库或用户覆盖文件已变化，请刷新后重新检查。");
    }
}

public sealed record OverrideRow(string kind,string word,string userCode,string userWeight,string systemCode,string systemWeight);
public sealed class OverridePage
{
    public int system {get;internal set;}
    public int user {get;internal set;}
    public int unchanged {get;internal set;}
    public int skipped {get;internal set;}
    public int total {get;internal set;}
    public int page {get;internal set;}
    public int size=>50;
    public bool identical {get;internal set;}
    public string userPath {get;internal set;}="";
    public string systemPath {get;internal set;}="";
    public Dictionary<string,int> counts {get;internal set;}=new();
    public OverrideRow[] rows {get;internal set;}=Array.Empty<OverrideRow>();
}

public sealed partial class Catalog
{
    internal string UserRoot="",InstallRoot="",SchemaRoot="",InstalledSchemas="";
    internal readonly Dictionary<string,SystemPair> SystemFiles=new(StringComparer.OrdinalIgnoreCase);

    private void AddInstalled(string path,string label,string group,Dictionary<string,Book> seen)
    {
        string installed=Path.GetFullPath(path);
        if(!installed.StartsWith(InstalledSchemas+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("系统词库路径不在安装目录内。");
        string relative=installed.Substring(InstalledSchemas.Length+1);
        var local=Path.Combine(SchemaRoot,relative);
        if(local.StartsWith(InstalledSchemas+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){
            Add(installed,label,group,origin:group=="system"?"system":"builtIn",seen:seen);
            return;
        }
        var pair=new SystemPair(local,installed);
        SystemFiles[local]=pair;
        bool covered=File.Exists(local);
        if(covered&&!File.Exists(installed)){
            Add(local,label+" · 用户",group,origin:"localExt",seen:seen);
            return;
        }
        if(covered){
            pair.UserHash="";
            try{pair.BuiltInHash=SystemPair.Fingerprint(installed);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){
                Warnings.Add(Path.GetFileName(path)+" 的内置原件不可读，无法恢复。");
            }
        }
        string suffix=covered?" · 用户覆盖":group=="ext"?" · 内置":"";
        Add(covered?local:installed,label+suffix,group,origin:group=="system"?"system":"builtIn",seen:seen,pair:pair);
    }

    private Book OverrideBook(int id)
    {
        var book=Books.ElementAtOrDefault(id);
        if(book?.hasOverride!=true)throw new InvalidOperationException("该词库没有用户覆盖，请刷新后重试。");
        return book;
    }
    internal Book OverrideTarget(int id)=>OverrideFile(OverrideBook(id).PathName);

    internal Book OverrideFile(string path)
    {
        if(!SystemFiles.TryGetValue(path,out var pair)||Domain.imported)
            throw new InvalidOperationException("找不到对应的内置词库，无法恢复。");
        CheckOverridePath(pair);
        pair.Verify();
        var bytes=pair.UserHash==null?null:File.ReadAllBytes(path);
        if(bytes!=null && (SystemPair.Fingerprint(new MemoryStream(bytes))!=pair.UserHash||
            (File.GetAttributes(path)&FileAttributes.ReadOnly)!=0))
            throw new IOException("用户覆盖文件只读或已变化，请检查后刷新。");
        return new Book(-1,Stem(path),"override",path,null){
            origin="overrideFile",domain=Scheme,Original=bytes,Pair=pair
        };
    }

    internal void CheckOverridePath(SystemPair pair)
    {
        var relative=pair.InstalledPath.Substring(InstalledSchemas.Length+1);
        if(pair.UserPath.StartsWith(InstalledSchemas+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) ||
           DictionaryDomain.ResolveTable(SchemaRoot,relative)!=pair.UserPath ||
           DictionaryDomain.ResolveTable(InstalledSchemas,relative)!=pair.InstalledPath ||
           !Directory.Exists(Path.GetDirectoryName(pair.UserPath)) ||
           (File.GetAttributes(UserRoot)&FileAttributes.ReparsePoint)!=0 ||
           (File.GetAttributes(SchemaRoot)&FileAttributes.ReparsePoint)!=0 ||
           (File.GetAttributes(InstalledSchemas)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("词库目录已移走或包含重定向，已停止恢复。");
    }

    // 延迟到打开详情时才解析被覆盖的内置词表。结果只在当前快照保留一份，分页传输。
    private sealed class Difference
    {
        internal readonly Book Source;
        internal readonly List<OverrideRow> Rows=new();
        internal readonly int SystemCount,Skipped;
        internal int Unchanged;
        internal Difference(Book user)
        {
            Source=user;
            var pair=user.Pair!;
            var system=new Book(-1,"内置",user.group,pair.InstalledPath,null);
            using(var file=File.OpenRead(pair.InstalledPath)){
                if(SystemPair.Fingerprint(file)!=pair.BuiltInHash)throw new IOException("内置词库已变化，请刷新。");
                file.Position=0;
                Skipped=Read(file,system)+user.Skipped;
            }
            SystemCount=system.count;
            if(user.identicalOverride){Unchanged=user.count;return;}
            var left=system.Entries.ToLookup(e=>e.word,StringComparer.Ordinal);
            var right=user.Entries.ToLookup(e=>e.word,StringComparer.Ordinal);
            foreach(var word in left.Select(g=>g.Key).Union(right.Select(g=>g.Key),StringComparer.Ordinal)){
                var a=left[word].ToList();
                var b=right[word].ToList();
                // 一个词可能有多个读音或重复记录，先一对一抵消完全相同的行。
                for(int i=b.Count-1;i>=0;i--){
                    var item=b[i];
                    int index=a.FindIndex(x=>x.code==item.code&&x.weight==item.weight);
                    if(index<0)continue;
                    a.RemoveAt(index);b.RemoveAt(i);Unchanged++;
                }
                for(int i=b.Count-1;i>=0;i--){
                    var item=b[i];
                    int index=a.FindIndex(x=>x.code==item.code);
                    if(index<0)continue;
                    Rows.Add(new("weight",word,item.code,item.weight,a[index].code,a[index].weight));
                    a.RemoveAt(index);b.RemoveAt(i);
                }
                if(a.Count==1&&b.Count==1){
                    Rows.Add(new("code",word,b[0].code,b[0].weight,a[0].code,a[0].weight));
                    continue;
                }
                foreach(var item in a)Rows.Add(new("system",word,"","",item.code,item.weight));
                foreach(var item in b)Rows.Add(new("user",word,item.code,item.weight,"",""));
            }
        }
    }

    private Difference? difference;
    private readonly object compareLock=new();
    public OverridePage CompareOverride(int id,string filter="",int page=0,string query="")
    {
        var book=OverrideBook(id);
        var pair=book.Pair!;
        Difference result;
        lock(compareLock){
            if(difference?.Source!=book){
                pair.Verify();
                difference=new Difference(book);
            }
            result=difference;
        }
        var data=new OverridePage{user=book.count,system=result.SystemCount,unchanged=result.Unchanged,
            userPath=pair.UserPath,systemPath=pair.InstalledPath,identical=book.identicalOverride,skipped=result.Skipped};
        var selected=new List<OverrideRow>();
        string q=query.Trim();
        foreach(var row in result.Rows){
            data.counts.TryGetValue(row.kind,out var count);
            data.counts[row.kind]=count+1;
            if(filter!=""&&row.kind!=filter)continue;
            if(q!=""&&row.word.IndexOf(q,StringComparison.OrdinalIgnoreCase)<0&&
                row.userCode.IndexOf(q,StringComparison.OrdinalIgnoreCase)<0&&row.systemCode.IndexOf(q,StringComparison.OrdinalIgnoreCase)<0)continue;
            selected.Add(row);
        }
        data.total=selected.Count;
        data.page=Math.Max(0,Math.Min(page,(data.total-1)/data.size));
        data.rows=selected.Skip(data.page*data.size).Take(data.size).ToArray();
        return data;
    }
}
