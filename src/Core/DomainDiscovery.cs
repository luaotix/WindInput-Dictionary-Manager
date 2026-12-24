using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tomlyn;
using Tomlyn.Model;

namespace Wdm.Core;

// 只读取方案声明。脚本、原始词表和混输入口均不作为独立码表载入。
public sealed record DictionaryDomain(string id,string label,string codeLabel,string example)
{
    public static readonly string[] Defaults={"pinyin","english","wubi86"};
    public bool table {get;internal init;}
    public bool imported {get;internal init;}
    public bool auxiliary {get;internal init;}
    public bool natural {get;internal init;}
    public int maxLength {get;internal init;}=128;
    internal string Manifest="";
    internal TomlTable? Config;
    internal static readonly DictionaryDomain Pinyin=new("pinyin","拼音","全拼编码","xing he");
    public static string CheckId(string id)
    {
        if(string.IsNullOrEmpty(id)||id.Length>128||!char.IsLetterOrDigit(id[0])&&id[0]!='_'||
           id.Any(ch=>!(char.IsLetterOrDigit(ch)||ch=='_'||ch=='-'||ch=='.'))||id.EndsWith(".")||
           id.Contains("..")||id=="phrases")throw new InvalidDataException("词库方案标识无效。");
        return id;
    }
    internal static string? ResolveTable(string root,string relative)
    {
        if(!relative.EndsWith(".dict.yaml",StringComparison.OrdinalIgnoreCase)||Path.IsPathRooted(relative)||
           relative.Split('/','\\').Any(s=>s==""||s=="."||s==".."||s.EndsWith(".")||s.EndsWith(" ")||s.IndexOfAny(Path.GetInvalidFileNameChars())>=0))return null;
        var path=Path.GetFullPath(root);
        foreach(var segment in relative.Split('/','\\')){
            path=Path.Combine(path,segment);
            if((Directory.Exists(path)||File.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return null;
        }
        return path;
    }
    public static DictionaryDomain[] Discover(string install,string user,List<string>? notices=null)
    {
        var result=new Dictionary<string,DictionaryDomain>(StringComparer.OrdinalIgnoreCase);
        var bundled=Path.Combine(install,"data","schemas");
        foreach(bool local in new[]{false,true}){
            var folder=local?Path.Combine(user,"schemas"):bundled;
            if(!Directory.Exists(folder))continue;
            string[] files;
            try{files=Directory.GetFiles(folder,"*.schema.toml");}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){notices?.Add("方案目录读取失败。");continue;}
            foreach(var file in files.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)){
                try{
                    if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)continue;
                    var data=TomlSerializer.Deserialize<TomlTable>(File.ReadAllText(file));
                    static object? V(TomlTable? obj,string key)=>obj!=null&&obj.TryGetValue(key,out var value)?value:null;
                    var header=V(data,"schema") as TomlTable;
                    var engine=V(data,"engine") as TomlTable;
                    string stem=Path.GetFileName(file).Substring(0,Path.GetFileName(file).Length-".schema.toml".Length);
                    string id=V(header,"id") as string??stem;
                    if(!local&&id=="pinyin"){result[id]=Pinyin;continue;}
                    if(!local&&id=="english"){
                        result[id]=new("english","英文","英文编码","dictionary"){Manifest=file,Config=data,maxLength=32};continue;
                    }
                    if(V(engine,"type") as string!="codetable")continue;
                    CheckId(id);
                    if(id.ToLowerInvariant() is "shuangpin" or "pinyin" or "english" or "phrases" ||
                       local&&id.Equals("wubi86",StringComparison.OrdinalIgnoreCase) || result.ContainsKey(id)){
                        notices?.Add(Path.GetFileName(file)+" 与已有方案标识冲突，已跳过。");continue;
                    }
                    if(V(data,"dictionaries") is not TomlTableArray entries ||
                       !entries.Any(item=>V(item,"path") is string p && (V(item,"type")==null||V(item,"type") as string=="rime_codetable") &&
                            ResolveTable(folder,p) is string full && File.Exists(full))){
                        notices?.Add(Path.GetFileName(file)+" 缺少可读取的标准码表。");continue;
                    }
                    var settings=V(engine,"codetable") as TomlTable;
                    var title=(V(header,"name") as string)?.Trim();
                    var label=id=="wubi86"&&!local?"五笔":string.IsNullOrEmpty(title)?id:title!;
                    var limit=V(settings,"max_code_length") is long n && n>0?(int)Math.Min(128,n):id=="wubi86"?4:128;
                    result[id]=new(id,label,id=="wubi86"?"五笔编码":"方案编码",id=="wubi86"?"khlg":""){
                        table=true,imported=local,auxiliary=V(header,"role") as string=="aux"||V(data,"overlay")!=null,
                        natural=V(settings,"base_sort") as string=="natural",maxLength=limit,Manifest=file,Config=data
                    };
                }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or TomlException or ArgumentException or NotSupportedException){
                    notices?.Add(Path.GetFileName(file)+" 方案定义无效或无法读取，已跳过。");
                }
            }
        }
        if(Directory.Exists(Path.Combine(bundled,"pinyin")))result["pinyin"]=Pinyin;
        return result.Values.OrderBy(x=>x.imported?5:x.auxiliary?4:x.id=="pinyin"?0:x.id=="english"?1:x.id=="wubi86"?2:3)
            .ThenBy(x=>x.label,StringComparer.CurrentCulture).ToArray();
    }
}
