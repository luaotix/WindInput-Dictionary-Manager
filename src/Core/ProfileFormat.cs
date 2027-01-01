using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Wdm.Core;

// 独立于程序版本。旧版没有标记，首次升级只增加标记，不重写配置或词库备份。
public static class ProfileFormat
{
    public const int Current=1;
    public const string Manifest="wdm-profile.json";
    private const string Templates="phrase-templates.json";
    public static string TemplatePath(string profile)
    {
        var path=Path.Combine(profile,Templates);
        NoLinks(path);
        return path;
    }
    private static readonly Regex BookFile=new(@"^[0-9A-F]{24}(-[a-z0-9_.-]+)?\.json$",RegexOptions.IgnoreCase);
    private static readonly string[] Settings={"appearance.json","window.json","schemes.json","navigation.json",CodeNotices.FileName,
        Templates,EntryNotes.FileName,"palette.txt","window.txt","roots.txt"};
    public sealed class Review
    {
        public string path {get;internal set;}="";
        public int version {get;internal set;}
        public int configs {get;internal set;}
        public int backups {get;internal set;}
        public string fingerprint {get;internal set;}="";
        internal readonly Dictionary<string,string> files=new(StringComparer.OrdinalIgnoreCase);
    }

    internal static void NoLinks(string path)
    {
        for(var part=new DirectoryInfo(path);part!=null;part=part.Parent){
            try{
                if((File.GetAttributes(part.FullName)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("WDM 数据不能使用目录链接或文件链接。");
            }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
    }
    private static string Digest(string file){
        using var hash=SHA256.Create();
        using var stream=File.OpenRead(file);
        return Convert.ToBase64String(hash.ComputeHash(stream));
    }
    private static JsonDocument ReadObject(string file){
        try{
            if(new FileInfo(file).Length>32*1024*1024)throw new IOException("配置文件过大，无法核对。");
            var doc=JsonDocument.Parse(File.ReadAllText(file));
            if(doc.RootElement.ValueKind==JsonValueKind.Object)return doc;
            doc.Dispose();
        }catch(JsonException){}
        throw new InvalidDataException(Path.GetFileName(file)+" 格式异常，已保留原文件。");
    }
    public static int CheckVersion(string path){
        var file=Path.Combine(path,Manifest);
        NoLinks(file);
        try{File.GetAttributes(file);}
        catch(FileNotFoundException){return 0;}
        catch(DirectoryNotFoundException){return 0;}
        using var doc=ReadObject(file);
        var obj=doc.RootElement;
        if(!obj.TryGetProperty("product",out var app)||app.ValueKind!=JsonValueKind.String||app.GetString()!="WDM"||
           !obj.TryGetProperty("version",out var value)||value.ValueKind!=JsonValueKind.Number||!value.TryGetInt32(out var version)||version<1)
            throw new InvalidDataException("无法识别 WDM 数据格式标记，已停止写入。");
        if(version>Current)throw new InvalidDataException($"此目录使用较新的 WDM 数据格式 v{version}。请改用新版程序。");
        return version;
    }

    private static bool Recognized(string name,JsonElement obj){
        bool Has(string field,JsonValueKind kind)=>obj.TryGetProperty(field,out var item)&&item.ValueKind==kind;
        switch(name.ToLowerInvariant()){
            case "appearance.json":
                return Has("uiTheme",JsonValueKind.String)||Has("defaultWeight",JsonValueKind.Number)||
                    Has("lowercaseEnglishCode",JsonValueKind.True)||Has("lowercaseEnglishCode",JsonValueKind.False)||
                    Has("shortcuts",JsonValueKind.Object)||Has("limits",JsonValueKind.Object)||Has("startup",JsonValueKind.Object)||
                    Has("font",JsonValueKind.Object)&&obj.GetProperty("font").TryGetProperty("size",out _);
            case "schemes.json":return Has("active",JsonValueKind.String)&&Has("enabled",JsonValueKind.Array);
            case "window.json":return Has("Dpi",JsonValueKind.Number)&&Has("Width",JsonValueKind.Number)&&Has("SidebarWidth",JsonValueKind.Number);
            case "navigation.json":return obj.EnumerateObject().Any(k=>BookFile.IsMatch(k.Name+".json"));
            case CodeNotices.FileName:return Has("ignoredCodes",JsonValueKind.Array);
            case EntryNotes.FileName:return Has("notes",JsonValueKind.Array)&&Has("version",JsonValueKind.Number);
            case Templates:return Has("templates",JsonValueKind.Array)&&Has("defaults",JsonValueKind.Object)&&Has("recent",JsonValueKind.Array);
            default:return BookFile.IsMatch(name)&&obj.EnumerateObject().Any();
        }
    }
    private static void CountBackups(Review result,StringBuilder signatures){
        string root=Path.Combine(result.path,"Backups");
        if(!Directory.Exists(root))return;
        foreach(var key in Directory.EnumerateDirectories(root).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)){
            NoLinks(key);
            if(!Regex.IsMatch(Path.GetFileName(key),"^[0-9A-Fa-f]{24}$"))continue;
            foreach(var dir in Directory.EnumerateDirectories(key).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)){
                NoLinks(dir);
                var manifest=Path.Combine(dir,"backup.json");
                NoLinks(manifest);
                if(!File.Exists(manifest))continue;
                try{
                    using var doc=ReadObject(manifest);
                    var obj=doc.RootElement;
                    if(obj.TryGetProperty("id",out var id)&&id.ValueKind==JsonValueKind.String&&id.GetString()==Path.GetFileName(dir)&&
                       obj.TryGetProperty("files",out var files)&&files.ValueKind==JsonValueKind.Array&&files.GetArrayLength()>0)
                    {
                        result.backups++;
                        signatures.Append('|').Append(Path.GetFileName(key)).Append(':').Append(Digest(manifest));
                    }
                }catch(InvalidDataException){} // 单条异常备份仍由原来的备份管理逻辑跳过。
            }
        }
    }
    public static Review Inspect(string path){
        NoLinks(path);
        if(!Directory.Exists(path))throw new IOException("找不到所选的 WDM 个人数据目录。");
        var result=new Review{path=path,version=CheckVersion(path)};
        bool known=false;
        var signatures=new StringBuilder(path.ToUpperInvariant());
        foreach(var file in Directory.EnumerateFileSystemEntries(path).OrderBy(f=>f,StringComparer.OrdinalIgnoreCase)){
            NoLinks(file);
            var name=Path.GetFileName(file);
            if(name.Equals(Manifest,StringComparison.OrdinalIgnoreCase)){signatures.Append(Digest(file));continue;}
            if(!Settings.Contains(name,StringComparer.OrdinalIgnoreCase)&&!BookFile.IsMatch(name))continue;
            var hash=Digest(file);
            if(name.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
                using var doc=ReadObject(file);
                known|=Recognized(name,doc.RootElement);
            }
            if(name=="palette.txt"&&new[]{"nord","nord-dark","green"}.Contains(File.ReadAllText(file).Trim())&&
                File.Exists(Path.Combine(path,"window.txt")))known=true;
            result.files.Add(name,hash);
            signatures.Append('|').Append(name).Append(':').Append(hash);
        }
        CountBackups(result,signatures);
        if(result.version==0&&!known&&result.backups==0)
            throw new InvalidDataException("没有识别到 WDM 配置或操作备份。请选个人数据文件夹，不要选程序目录或清风词库目录。");
        result.configs=result.files.Count;
        using var sha=SHA256.Create();
        result.fingerprint=Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(signatures.Append('|').Append(result.backups).ToString())));
        return result;
    }

    public static void Prepare(string path,string? expected=null){
        NoLinks(path);
        var marker=Path.Combine(path,Manifest);
        PreferenceFile.Locked(marker,()=>{
            int version=CheckVersion(path);
            if(version==Current&&expected==null){
                foreach(var name in Settings.Concat(new[]{"Backups","WebView2","UpgradeBackups"}))NoLinks(Path.Combine(path,name));
                return;
            }
            Review? previous=null;
            if(expected!=null||Directory.Exists(path)&&Directory.EnumerateFileSystemEntries(path).Any()){
                previous=Inspect(path);
                if(expected!=null&&previous.fingerprint!=expected)
                    throw new IOException("目标目录的配置或备份清单已变化，请重新核对。");
            }
            if(version==Current)return;
            Directory.CreateDirectory(path);
            if(previous!=null&&previous.files.Count!=0){
                var backup=Path.Combine(path,"UpgradeBackups","v0-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N"));
                NoLinks(backup);
                Directory.CreateDirectory(backup);
                foreach(var pair in previous.files){
                    var target=Path.Combine(backup,pair.Key);
                    File.Copy(Path.Combine(path,pair.Key),target,false);
                    if(Digest(target)!=pair.Value)throw new IOException("升级前配置校验失败，未切换数据格式。");
                }
                if(Inspect(path).fingerprint!=previous.fingerprint)throw new IOException("原配置已变化，已取消升级。");
            }
            // 提交点前只有新增的独立副本，失败无需回写任何原件。
            PreferenceFile.Update(marker,null,JsonSerializer.Serialize(new {product="WDM",version=Current,id=Guid.NewGuid().ToString("N")}));
        });
    }
}
