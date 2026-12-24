using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;

namespace Wdm.Core;

// 词条文件按词库方案存储。全拼和双拼共用文件，各自保存停用名单。
internal sealed class BookRegistry
{
    private static readonly UTF8Encoding Utf8=new(false,true);
    internal readonly Book FileBook;
    internal bool Valid;
    private TomlTable schemas=new();
    private static TomlTable Parse(byte[]? bytes)
    {
        var root=bytes==null?new TomlTable():TomlSerializer.Deserialize<TomlTable>(Utf8.GetString(bytes).TrimStart('\uFEFF'))??new();
        if(!root.TryGetValue("schemas",out var value))root["schemas"]=value=new TomlTable();
        if(value is not TomlTable list)throw new InvalidDataException("分库开关格式无效。");
        foreach(var item in list.Values){
            if(item is not TomlTable row || row.TryGetValue("off",out var off) &&
               (off is not TomlArray names||names.Any(x=>x is not string)))
                throw new InvalidDataException("分库停用名单格式无效。");
        }
        return root;
    }
    internal BookRegistry(string folder,string scheme,List<string> warnings)
    {
        var path=Path.Combine(folder,"dicts.toml");
        FileBook=new Book(-1,"分库开关","registry",path,null){domain=scheme,origin="bookRegistry"};
        try{
            if(File.Exists(path))FileBook.Original=File.ReadAllBytes(path);
            schemas=(TomlTable)Parse(FileBook.Original)["schemas"]!;
            Valid=true;
            FileBook.editable=FileBook.Original==null||(File.GetAttributes(path)&(FileAttributes.ReadOnly|FileAttributes.ReparsePoint))==0;
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or DecoderFallbackException or TomlException){
            warnings.Add("dicts.toml 无法读取或格式异常，请检查分库开关。");
        }
    }
    private static bool Matches(object? item,string name)=>string.Equals(item as string,name,StringComparison.OrdinalIgnoreCase);
    internal string[] Off(string name)=>schemas.Where(pair=>((TomlTable)pair.Value!).TryGetValue("off",out var items)
        && ((TomlArray)items!).Any(v=>Matches(v,name))).Select(pair=>pair.Key).ToArray();

    internal void Verify()
    {
        if(!Valid||!FileBook.editable)throw new InvalidOperationException("dicts.toml 只读或格式异常，无法安全修改分库。");
        Storage.Verify(FileBook.PathName,FileBook.Original);
    }
    internal static void Validate(byte[]? bytes)=>Parse(bytes);
    internal Alteration? Update(string oldName,string newName,string[] off,string[] supported)
    {
        Verify();
        if(newName!=""&&newName!=oldName&&Off(newName).Length!=0)
            throw new InvalidOperationException("已有同名分库的停用设置，请换个名称。");
        if(oldName=="")return null;
        bool settings=oldName==newName;
        if(settings&&(off==null||off.Except(supported).Any()))throw new InvalidDataException("请输入当前分库支持的方案。");
        var root=Parse(FileBook.Original);
        var next=(TomlTable)root["schemas"]!;
        bool changed=false;
        foreach(var id in next.Keys.Union(supported).ToArray()){
            if(settings&&!supported.Contains(id))continue;
            var row=next.TryGetValue(id,out var found)?(TomlTable)found!:new TomlTable();
            var names=row.TryGetValue("off",out var value)?(TomlArray)value!:new TomlArray();
            bool exists=names.Any(s=>Matches(s,oldName));
            if(settings?exists==off!.Contains(id):!exists)continue;
            for(int i=names.Count-1;i>=0;i--){
                if(!Matches(names[i],oldName))continue;
                if(settings||newName=="")names.RemoveAt(i);
                else names[i]=newName;
            }
            if(settings&&!exists)names.Add(oldName);
            row["off"]=names;
            next[id]=row;
            changed=true;
        }
        if(!changed)return null;
        var text=TomlSerializer.Serialize(root);
        if(!text.TrimStart().StartsWith("#"))text="# 清风输入法 · 用户分库开关\n"+text;
        var bytes=Utf8.GetBytes(text);
        Validate(bytes);
        return new Alteration(FileBook,bytes);
    }
}

public sealed partial class Catalog
{
    internal BookRegistry Registry=null!;
    private const string BookSuffix=".dict.yaml";
    internal string SubFolder=>Path.Combine(UserRoot,"data",Scheme,"dicts");
    internal string[] SubSchemas=>Scheme=="pinyin"?new[]{"pinyin","shuangpin"}:new[]{Scheme};
    internal void CheckSubFolder()
    {
        var data=Path.Combine(UserRoot,"data");
        if(!Directory.Exists(data))throw new IOException("未找到清风用户数据目录，请先核对路径。");
        foreach(var path in new[]{UserRoot,data,Path.Combine(data,Scheme),SubFolder}){
            if(File.Exists(path)||Directory.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("分库目录异常或含重定向，已停止保存。");
        }
    }
    internal Book SubFile(string name,bool existing)
    {
        CheckLibraryName(name);
        string path=Path.Combine(SubFolder,name+BookSuffix);
        var book=FindBook(path);
        if(existing){
            if(book==null||book.origin!="sub"||!book.editable||book.Original==null||!book.name.Equals(name,StringComparison.OrdinalIgnoreCase)||
               (File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.ReadOnly))!=0)
                throw new InvalidOperationException("请选择可编辑的用户分库。已保护的分库须先解除只读保护。");
            Storage.Verify(path,book.Original);
            return book;
        }
        if(book!=null||File.Exists(path)||Directory.Exists(path))
            throw new InvalidOperationException("已有同名的用户分库，请换个名称。");
        return new Book(-1,name,"user",path,true){origin="sub",domain=Scheme,editable=true};
    }
    internal static void CheckSubBytes(Book book,byte[] bytes)
    {
        var sample=new Book(-1,book.name,"user",book.PathName,null);
        if(Read(new MemoryStream(bytes),sample)!=0||sample.Weight!=2||sample.Code+sample.Word!=1)
            throw new InvalidDataException("分库文件格式不受支持。");
    }
    private byte[] NamedSubFile(string name,byte[]? original)
    {
        var utf8=new UTF8Encoding(false,true);
        string title="name: \""+name+"\"";
        if(original==null){
            var spacing=Scheme=="pinyin"?"  code_spacing: syllable\n":"";
            return utf8.GetBytes("---\n"+title+"\ncolumns: [code, text, weight]\nwind:\n  kind: words\n"+spacing+"  escape: true\n...\n");
        }
        // 只更新 YAML 头内的名称。旧式无文件头的分库直接沿用原始内容。
        var text=utf8.GetString(original);
        var head=Regex.Match(text,@"\A\uFEFF?(?:[ \t]*(?:#[^\r\n]*)?\r?\n)*---[ \t]*\r?\n");
        if(!head.Success)return original;
        var end=new Regex(@"(?m)^\.\.\.[ \t]*\r?$").Match(text,head.Length);
        if(!end.Success)throw new InvalidDataException("分库文件头不完整。");
        var match=new Regex(@"(?m)^name[ \t]*:[^\r\n]*").Match(text,head.Length,end.Index-head.Length);
        if(match.Success){
            // name 可能是带引号的值。保留同一行的注释，避免误把名称内的 # 当成注释。
            var value=match.Value.Substring(match.Value.IndexOf(':')+1).TrimStart();
            var suffix=Regex.Match(value,@"^(?:""(?:\\.|[^""\\])*""|'(?:''|[^'])*'|[^""'].*?)(?<tail>[ \t]+#.*)$");
            return utf8.GetBytes(text.Remove(match.Index,match.Length).Insert(match.Index,title+suffix.Groups["tail"].Value));
        }
        return utf8.GetBytes(text.Insert(head.Length,title+(head.Value.EndsWith("\r\n")?"\r\n":"\n")));
    }
    internal List<Alteration> ManageSub(Change change,out SubBackup operation)
    {
        CheckSubFolder();
        var plan=new List<Alteration>();
        Book? source=null;
        if(change.action!="createBook"){
            var selected=Books.ElementAtOrDefault(change.target);
            if(selected?.origin!="sub")throw new InvalidOperationException("仅可管理普通用户分库。");
            source=SubFile(selected.name,true);
        }
        string from=source?.name??"";
        string to=change.action switch {"deleteBook"=>"","bookSettings"=>from,_=>change.name};
        if(change.action is "createBook" or "renameBook"){
            var dest=SubFile(to,false);
            var bytes=NamedSubFile(to,source?.Original);
            CheckSubBytes(dest,bytes);
            plan.Add(new Alteration(dest,bytes));
        }
        var setting=Registry.Update(from,to,change.offSchemas,SubSchemas);
        if(setting!=null)plan.Add(setting);
        if(source!=null&&from!=to)plan.Add(new Alteration(source,null));
        operation=new SubBackup{from=from,to=to};
        return plan;
    }
}
