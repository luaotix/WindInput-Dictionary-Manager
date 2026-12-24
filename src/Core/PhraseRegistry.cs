using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;

namespace Wdm.Core;

// 两份登记表都用 id、enabled、off_schemas。不在浏览时创建文件，不写入系统组原稿。
internal sealed class PhraseRegistry
{
    internal readonly Book FileBook;
    private readonly string key;
    private readonly TomlTable table=new();
    private static readonly UTF8Encoding Utf8=new(false,true);
    internal PhraseRegistry(string folder,bool system,List<string> warnings)
    {
        key=system?"group":"lib";
        var file=Path.Combine(folder,system?"index.toml":"libs.toml");
        FileBook=new Book(-1,system?"短语组设置":"短语分库设置","phrase",file,null){
            origin="phraseRegistry",domain="phrases"
        };
        try{
            if(File.Exists(file)){
                FileBook.Original=File.ReadAllBytes(file);
                table=Parse(FileBook.Original);
                var entries=Rows(table);
                var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var row in entries){
                    if(Get(row,"id") is not string id || !ids.Add(id) ||
                       Get(row,"enabled") is object enabled && enabled is not bool ||
                       Get(row,"off_schemas") is object off && (off is not TomlArray list || list.Any(x=>x is not string)))
                        throw new InvalidDataException();
                }
                if((File.GetAttributes(file)&(FileAttributes.ReadOnly|FileAttributes.ReparsePoint))!=0){
                    warnings.Add(FileBook.file+" 只读，无法修改"+FileBook.name+"。");return;
                }
            }
            FileBook.editable=true;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or TomlException or DecoderFallbackException or InvalidDataException){
            table=new TomlTable();
            warnings.Add(FileBook.file+" 无法识别，未开放"+FileBook.name+"的写入。");
        }
    }
    private static TomlTable Parse(byte[]? bytes)=>bytes==null?new TomlTable():
        TomlSerializer.Deserialize<TomlTable>(Utf8.GetString(bytes).TrimStart('\uFEFF'))??new TomlTable();
    private static object? Get(TomlTable value,string name)=>value.TryGetValue(name,out var item)?item:null;
    private TomlTableArray Rows(TomlTable model)
    {
        if(Get(model,key) is TomlTableArray rows)return rows;
        if(Get(model,key) is not (null or TomlArray { Count:0 }))throw new InvalidDataException();
        var result=new TomlTableArray();
        model[key]=result;
        return result;
    }
    private static TomlTable? Find(TomlTableArray rows,string id)=>rows.FirstOrDefault(r=>Get(r,"id") as string==id);
    internal PhraseSource Source(string id,string layer,bool enabled,string[] off)
    {
        var row=Find(Rows(table),id);
        return new PhraseSource{id=id,layer=layer,canConfigure=FileBook.editable,DefaultEnabled=enabled,DefaultOff=off,
            offSchemas=row!=null&&row.ContainsKey("off_schemas")?Catalog.Strings(row["off_schemas"]):off};
    }
    internal bool Enabled(PhraseSource source)=>Find(Rows(table),source.id) is TomlTable row && Get(row,"enabled") is bool state?
        state:source.DefaultEnabled;
    internal void CheckWritable()
    {
        if(!FileBook.editable)throw new InvalidOperationException(FileBook.file+" 无法安全写入，请先检查文件。");
        Storage.Verify(FileBook.PathName,FileBook.Original);
    }
    internal void CheckNewName(string name)
    {
        if(Rows(table).Any(r=>string.Equals(Get(r,"id") as string,name,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("「"+name+"」已有短语分库设置，请换个名称。");
    }
    internal Alteration? Update(Book book,Change change)
    {
        CheckWritable();
        var info=book.phraseSource!;
        var model=Parse(FileBook.Original);
        var rows=Rows(model);
        var row=Find(rows,info.id);
        if(change.action=="phraseSettings"){
            if(row==null){row=new TomlTable{{"id",info.id}};rows.Add(row);}
            if(book.enabled!=change.enabled){
                if(change.enabled==info.DefaultEnabled)row.Remove("enabled");
                else row["enabled"]=change.enabled;
            }
            var next=change.offSchemas.Distinct(StringComparer.Ordinal).ToArray();
            if(!next.SequenceEqual(info.offSchemas)){
                if(next.SequenceEqual(info.DefaultOff))row.Remove("off_schemas");
                else{
                    var off=new TomlArray();
                    foreach(var id in next)off.Add(id);
                    row["off_schemas"]=off;
                }
            }
            if(row.Count==1)rows.Remove(row);
        }else{
            if(row==null)return null;
            if(change.action=="renameLibrary")row["id"]=change.name;
            else rows.Remove(row);
        }
        if(rows.Count==0)model[key]=new TomlArray();
        string header=key=="group"?"# 清风输入法短语组登记\n":"# 清风输入法 · 用户短语分库的开关（含按方案关闭）。可手动编辑。\n";
        var output=TomlSerializer.Serialize(model);
        if(!output.TrimStart().StartsWith("#"))output=header+output;
        var bytes=Utf8.GetBytes(output);
        if(Rows(Parse(bytes)).Count!=rows.Count)throw new InvalidDataException("短语设置校验失败。");
        return new Alteration(FileBook,bytes);
    }
}

public sealed partial class Catalog
{
    internal static bool Management(string action)=>action is "createLibrary" or "renameLibrary" or "deleteLibrary" or "phraseSettings";
    internal static void CheckLibraryName(string name)
    {
        if(string.IsNullOrWhiteSpace(name)||name!=name.Trim()||name.Length>80||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
            name.StartsWith(".")||name.EndsWith(".")||name.Contains("..")||name.Any(char.IsControl)||
            Regex.IsMatch(name,@"^(?:con|prn|aux|nul|com[1-9¹²³]|lpt[1-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
            throw new InvalidDataException("请填写有效的分库名称，最多 80 个字符，不能使用路径、保留名或首尾空格。");
    }
    private Book NewLibrary(string name)
    {
        CheckLibraryName(name);
        var file=Path.Combine(PhraseFolder,name+LibrarySuffix);
        if(File.Exists(file)||Directory.Exists(file))throw new InvalidOperationException("已有同名的用户短语分库，请换个名称。");
        return new Book(-1,name,"phrase",file,null){origin="phraseLib",domain="phrases",editable=true};
    }
    internal Book? RecoverablePhraseFile(string path)
    {
        if(PhraseFolder==""||!string.Equals(Path.GetDirectoryName(path),PhraseFolder,StringComparison.OrdinalIgnoreCase))return null;
        foreach(var state in new[]{Groups,Libs})
            if(string.Equals(state?.FileBook.PathName,path,StringComparison.OrdinalIgnoreCase))return state!.FileBook;
        var file=Path.GetFileName(path);
        if(!file.EndsWith(LibrarySuffix,StringComparison.OrdinalIgnoreCase))return null;
        return NewLibrary(file.Substring(0,file.Length-LibrarySuffix.Length));
    }
    internal List<Alteration> Manage(Change change)
    {
        if(PhraseFolder==""||Libs==null||Groups==null)throw new InvalidOperationException("请先核对短语目录。");
        CheckPhraseFolder(PhraseFolder);
        var plan=new List<Alteration>();
        Book? dest=null;
        if(change.action is "createLibrary" or "renameLibrary"){
            dest=NewLibrary(change.name);
            Libs.CheckWritable();
            Libs.CheckNewName(change.name);
            if(change.action=="createLibrary"){
                plan.Add(new Alteration(dest,Encoding.UTF8.GetBytes(LibraryHeader)));
                return plan;
            }
        }
        var source=Books.ElementAtOrDefault(change.target);
        if(source?.phraseSource==null)throw new InvalidOperationException("请选择要管理的短语分组或用户分库。");
        if(change.action=="phraseSettings"){
            if(change.offSchemas==null || change.offSchemas.Any(x=>!source.phraseSource.offSchemas.Contains(x)&&!PhraseSchemas.Any(d=>d.id==x)))
                throw new InvalidDataException("可用的输入方案已变化，请刷新后重试。");
            if(change.enabled==source.enabled&&new HashSet<string>(change.offSchemas).SetEquals(source.phraseSource.offSchemas))return plan;
            if(!source.pendingCreation)Storage.Verify(source.PathName,source.Original);
        }else{
            if(source.origin!="phraseLib"||!source.editable||source.Original==null)
                throw new InvalidOperationException("只能重命名或删除可编辑的用户分库。");
            if(dest!=null)plan.Add(new Alteration(dest,source.Original));
            plan.Add(new Alteration(source,null));
        }
        var setting=(source.isSystem?Groups:Libs).Update(source,change);
        if(setting!=null)plan.Add(setting);
        return plan;
    }
}
