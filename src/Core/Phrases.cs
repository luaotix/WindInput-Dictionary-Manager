using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Tomlyn;
using System.Text;
using System.Text.RegularExpressions;
using Tomlyn.Model;

namespace Wdm.Core;

// 状态列首次点击时的顺序。覆盖标记与单条开关独立，停用优先。
internal enum PhraseState { Disabled, LibraryOff, GroupOff, SchemaOff, Filtered, OtherPlatform, Override, Enabled }

public sealed class PhraseInfo
{
    public int position {get;set;}
    public bool enabled {get;set;}
    public string category {get;set;}="";
    public bool overrides {get;set;}
    public bool? overrideEnabled {get;internal set;}
    public bool windows=>platform is "" or "all" or "desktop" or "windows";
    public string platform {get;set;}="";
    internal PhraseState State {get;private set;}=PhraseState.Enabled;
    internal void SetState(PhraseState source,PhraseSchema? schema)
    {
        if(!windows)State=PhraseState.OtherPlatform;
        else if(!(overrideEnabled??enabled))State=PhraseState.Disabled;
        else if(source!=PhraseState.Enabled)State=source;
        else if(schema!=null&&category!=""&&(schema.excluded.Contains(category)||
            schema.categories.Length>0&&!schema.categories.Contains(category)))State=PhraseState.Filtered;
        else State=overrides||overrideEnabled!=null?PhraseState.Override:PhraseState.Enabled;
    }
    public string issue=>State switch {
        PhraseState.Disabled=>"停用",PhraseState.LibraryOff=>"整库停用",PhraseState.GroupOff=>"整组停用",
        PhraseState.SchemaOff=>"方案停用",
        PhraseState.Filtered=>"分类受限",PhraseState.OtherPlatform=>"其他平台",_=>""
    };

    internal static string Decode(string raw)=>Regex.Replace(raw,@"\\[\\nrt]",m=>m.Value[1] switch {
        'n'=>"\n",'r'=>"\r",'t'=>"\t",_=>"\\"
    });
    internal static string Encode(string text)=>text.Replace("\\","\\\\").Replace("\t","\\t").Replace("\r","\\r").Replace("\n","\\n");
    // 命令及内插表达式的反斜杠由清风表达式解析器处理，不能再按普通短语解码一次。
    private static readonly Regex Expression=new(@"^\s*\$(?:CC1?|AA|SS)\s*\(|(?<![\\$])\{\s*[a-zA-Z][\w.]*\s*(?:\(|\})");
    internal static string PhraseText(string value)=>Expression.IsMatch(value)?value:Decode(value);
    internal static string EncodeText(string value)=>Expression.IsMatch(value)
        ?value.Replace("\t","\\t").Replace("\r","\\r").Replace("\n","\\n"):Encode(value);
    internal static string CheckWeight(string weight)
    {
        if(!int.TryParse(weight,out int value)||value<0||value>10000)
            throw new InvalidDataException("短语权重应为 0 到 10000 的整数。");
        return value.ToString();
    }
    internal static string FormatFields(Change change,Book target,Entry? old=null,bool system=false)
    {
        if(string.IsNullOrWhiteSpace(change.word)||change.word.Length>10000||change.word.IndexOf('\0')>=0)
            throw new InvalidDataException("请填写短语内容，最多 10000 个字符且不能含空字符。");
        if(change.position<0)throw new InvalidDataException("短语顺序须为非负整数。");
        var basic=string.Join("\t",EncodeText(change.word),CheckWeight(change.weight.Trim()),change.position.ToString(),change.enabled?"1":"0");
        if(target.origin=="phraseLib")return basic;
        return basic+"\t"+Encode(old?.phrase?.category??"")+"\t"+(system||old?.phrase?.overrides==true?"1":"0");
    }
    internal static string Format(Change change,Book target,Entry? old=null,bool system=false)
    {
        CodeInspection.Validate(target,change.code);
        if(old?.phrase?.overrides==true && (change.word!=old.word||change.code!=old.code))
            throw new InvalidDataException("系统覆盖记录只能调整权重、顺序和启用状态。");
        return change.code+"\t"+FormatFields(change,target,old,system);
    }
}

public sealed class PhraseSource
{
    public string id {get;internal set;}="";
    public string layer {get;internal set;}="";
    public string[] offSchemas {get;internal set;}=Array.Empty<string>();
    public bool canConfigure {get;internal set;}
    public int windows {get;internal set;}
    internal bool DefaultEnabled=true;
    internal string[] DefaultOff=Array.Empty<string>();
}

public sealed record PhraseSchema(string id,string name,bool enabled,string[] categories,string[] excluded);

public sealed partial class Catalog
{
    internal const string LibrarySuffix=".phrases.dict.yaml";
    internal const string DefaultHeader="# 清风输入法 · 用户短语与系统短语的修改\n---\ncolumns: [code, text, weight, position, enabled, category, overrides_system]\nwind: {kind: phrases, escape: true}\n...\n# no comment\n";
    internal const string LibraryHeader="# 清风输入法 · 用户短语分库\n---\ncolumns: [code, text, weight, position, enabled]\nwind: {kind: phrase_lib, escape: true}\n...\n# no comment\n";
    public List<PhraseSchema> PhraseSchemas {get;}=new();
    public string ActiveSchema {get;private set;}="";
    internal PhraseRegistry? Groups,Libs;
    internal string PhraseFolder="";
    internal static string[] Strings(object? value)=>value is TomlArray array?array.OfType<string>().ToArray():Array.Empty<string>();

    private void ScanPhraseSchemas(string install,string user)
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var folder in new[]{Path.Combine(install,"data","schemas"),Path.Combine(user,"schemas")}){
            foreach(var file in PhraseFiles(folder,".schema.toml")){
                var schema=Config(file);
                if(schema==null)continue;
                var header=Value(schema,"schema") as TomlTable;
                var id=Value(header,"id") as string??Path.GetFileName(file).Substring(0,Path.GetFileName(file).Length-".schema.toml".Length);
                try{DictionaryDomain.CheckId(id);}catch(InvalidDataException){continue;}
                if(!seen.Add(id))continue;
                var defaults=Value(schema,"phrases") as TomlTable;
                var overrides=Value(Config(Path.Combine(user,"schema_overrides",id+".toml")),"phrases") as TomlTable;
                object? Setting(string key)=>Value(overrides,key)??Value(defaults,key);
                string name=id switch {"pinyin"=>"全拼","shuangpin"=>"双拼",_=>Value(header,"name") as string??id};
                PhraseSchemas.Add(new(id,name,Setting("enabled") is not false,Strings(Setting("categories")),Strings(Setting("exclude_categories"))));
            }
        }
    }
    private string[] PhraseFiles(string folder,string suffix)
    {
        if(!Directory.Exists(folder))return Array.Empty<string>();
        try{return Directory.GetFiles(folder,"*"+suffix).Where(p=>p.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))
            .OrderBy(p=>p,StringComparer.CurrentCulture).ToArray();}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            Warnings.Add(Path.GetFileName(folder)+" 目录无法读取。");return Array.Empty<string>();
        }
    }
    internal static void CheckPhraseFolder(string folder)
    {
        if(!Directory.Exists(Path.GetDirectoryName(folder)))throw new IOException("未找到清风用户数据目录，请在设置中核对路径。");
        foreach(var path in new[]{Path.GetDirectoryName(folder)!,folder})
            if((File.Exists(path)||Directory.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("短语目录含重定向，无法确定写入位置。");
    }
    private void ScanPhrases(string install,string user,string? active)
    {
        string local=Path.Combine(user,"data","phrases");
        string main=Path.Combine(user,"data","phrases.dict.yaml");
        string builtin=Path.Combine(install,"data","phrases");
        string custom=Path.Combine(user,"system.phrases.toml");
        if(!File.Exists(main)&&!Directory.Exists(local)&&!Directory.Exists(builtin)&&!File.Exists(custom)&&
            !File.Exists(Path.Combine(install,"wind_input.exe")))return;
        try{CheckPhraseFolder(local);}
        catch(IOException ex){Warnings.Add(ex.Message);return;}
        PhraseFolder=Path.GetFullPath(local);
        ActiveSchema=active??"";
        ScanPhraseSchemas(install,user);
        Libs=new PhraseRegistry(local,false,Warnings);
        Groups=new PhraseRegistry(local,true,Warnings);
        AddUserPhrases(main,"");
        foreach(string path in PhraseFiles(local,LibrarySuffix)){
            var id=Path.GetFileName(path).Substring(0,Path.GetFileName(path).Length-LibrarySuffix.Length);
            if(id.Length>0)AddUserPhrases(path,id);
        }
        const string suffix=".phrases.toml";
        var sources=new Dictionary<string,(string path,string layer)>(StringComparer.OrdinalIgnoreCase);
        if(File.Exists(custom))sources["system"]=(custom,"custom");
        else foreach(var file in PhraseFiles(builtin,suffix))
            sources[Path.GetFileName(file).Substring(0,Path.GetFileName(file).Length-suffix.Length)]=(file,"builtin");
        foreach(var file in PhraseFiles(local,suffix)){
            var id=Path.GetFileName(file).Substring(0,Path.GetFileName(file).Length-suffix.Length);
            if(id.Length>0)sources[id]=(file,sources.ContainsKey(id)?"shadow":"user");
        }
        var mainBook=Books.FirstOrDefault(b=>b.origin=="userPhrase");
        var changes=(mainBook?.Entries??new List<Entry>()).Where(r=>r.phrase!.overrides).ToLookup(r=>(r.code,r.word));
        foreach(var source in sources.OrderBy(p=>p.Value.layer is "user" or "shadow")){
            var group=source.Key;
            var (path,layer)=source.Value;
            try{
                var bytes=File.ReadAllBytes(path);
                var config=TomlSerializer.Deserialize<TomlTable>(new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF'));
                if(Value(config,"phrases") is not TomlTableArray phrases)throw new InvalidDataException();
                var label=(Value(config,"name") as string)?.Trim();
                var info=Groups.Source(group,layer,Value(config,"enabled") is not false,Strings(Value(config,"off_schemas")));
                var book=new Book(Books.Count,string.IsNullOrEmpty(label)?group:label!,"phrase",path,Groups.Enabled(info)){
                    origin="systemPhrase",Word=1,Code=0,phraseSource=info,Original=bytes
                };
                int index=0;
                foreach(var row in phrases){
                    index++;
                    if(Value(row,"text") is not string text||Value(row,"code") is not string code)continue;
                    var phrase=new PhraseInfo{
                        enabled=Value(row,"enabled") is not false,platform=Value(row,"platform") as string??"",
                        category=Value(row,"category") as string??"",position=Value(row,"position") is long n?(int)n:0,
                        overrideEnabled=changes[(code,text)].LastOrDefault()?.phrase?.enabled
                    };
                    book.Entries.Add(new Entry(book,index,text,code,Value(row,"weight")?.ToString()??"1000"){phrase=phrase});
                }
                info.windows=book.Entries.Count(row=>row.phrase!.windows);
                Books.Add(book);
                if(index>book.count)Warnings.Add(book.file+" 有 "+(index-book.count)+" 条短语无法识别。");
            }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException or TomlException){
                Warnings.Add(Path.GetFileName(path)+" 无法读取或短语分组格式不受支持。");
            }
        }
        var schema=PhraseSchemas.FirstOrDefault(s=>s.id==ActiveSchema);
        foreach(var book in Books.Where(b=>b.isPhrase)){
            var state=PhraseState.Enabled;
            if(book.enabled==false)state=book.isSystem?PhraseState.GroupOff:PhraseState.LibraryOff;
            else if(schema!=null&&(!schema.enabled||book.phraseSource!.offSchemas.Contains(schema.id)))state=PhraseState.SchemaOff;
            foreach(var row in book.Entries)row.phrase!.SetState(state,schema);
        }
    }
    private void AddUserPhrases(string path,string id)
    {
        bool library=id!="";
        var info=Libs!.Source(id,"library",true,Array.Empty<string>());
        var book=new Book(Books.Count,library?id:"默认库","phrase",path,Libs.Enabled(info)){
            origin=library?"phraseLib":"userPhrase",Word=1,Code=0,phraseSource=info
        };
        try{
            book.pendingCreation=!library&&!File.Exists(path);
            book.Original=book.pendingCreation?Encoding.UTF8.GetBytes(DefaultHeader):File.ReadAllBytes(path);
            int skipped=ReadPhraseRows(book,book.Original,library);
            book.editable=skipped==0&&(book.pendingCreation||(File.GetAttributes(path)&(FileAttributes.ReadOnly|FileAttributes.ReparsePoint))==0);
            if(skipped>0)Warnings.Add(book.file+" 有 "+skipped+" 条短语无法识别，仅供查阅。");
        }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException){
            Warnings.Add(book.file+" 无法读取或短语格式不受支持。");
        }
        info.windows=book.count;
        Books.Add(book);
    }
    internal static int ReadPhraseRows(Book book,byte[] bytes,bool library)
    {
        var text=new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');
        if(text.IndexOf('\0')>=0)throw new InvalidDataException("短语文件中含有空字符。");
        var lines=Regex.Split(text,@"\r\n|\r|\n");
        var end=Array.FindIndex(lines,x=>x.Trim()=="...");
        if(end<0)throw new InvalidDataException();
        var header=Regex.Replace(string.Join("",lines.Take(end).Where(s=>!s.TrimStart().StartsWith("#"))),@"\s+","");
        var columns=library?"[code,text,weight,position,enabled]":"[code,text,weight,position,enabled,category,overrides_system]";
        if(!header.Contains("columns:"+columns)||!Regex.IsMatch(header,library?@"kind:phrase_lib(?:,|escape:|\})":@"kind:phrases(?:,|escape:|\})")||
            !header.Contains("escape:true"))throw new InvalidDataException();
        int skipped=0;
        for(int i=end+1;i<lines.Length;i++){
            if(string.IsNullOrWhiteSpace(lines[i])||lines[i].TrimStart().StartsWith("#"))continue;
            var f=lines[i].Split('\t');
            if(f.Length!=(library?5:7)||!int.TryParse(f[3],out int position)||f[4] is not ("0" or "1")||
                !library && f[6] is not ("0" or "1")||f[0]==""||f[1]=="")
            {skipped++;continue;}
            book.Entries.Add(new Entry(book,i+1,PhraseInfo.PhraseText(f[1]),f[0],f[2]){
                phrase=new PhraseInfo{position=position,enabled=f[4]=="1",category=library?"":PhraseInfo.Decode(f[5]),overrides=!library&&f[6]=="1"}
            });
        }
        return skipped;
    }
}
