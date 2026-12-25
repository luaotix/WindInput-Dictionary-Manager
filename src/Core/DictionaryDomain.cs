using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Tomlyn.Model;

namespace Wdm.Core;

public sealed partial class Catalog
{
    // 第一次加词前仅提供一个空的目标，浏览和切换不会创建任何词库。
    private void PendingMain(string path)
    {
        string columns=Scheme=="pinyin"?"text, code, weight":"code, text, weight";
        var header=$"---\nname: {Scheme}.user\ncolumns: [{columns}]\nwind:\n  kind: words\n  escape: true\n...\n";
        var b=new Book(Books.Count,"主词库","user",path,null){
            origin="main",pendingCreation=true,editable=true,Original=Encoding.UTF8.GetBytes(header)
        };
        Read(new MemoryStream(b.Original),b);
        Books.Add(b);
    }

    internal static void AcceptEmptyMain(Book book)
    {
        var bytes=File.ReadAllBytes(book.PathName);
        var empty=new Book(book.id,book.name,"user",book.PathName,null);
        if(book.origin=="userPhrase"){
            if(ReadPhraseRows(empty,bytes,false)!=0||empty.count!=0)throw new IOException("默认短语库已有新记录，请刷新后重试。");
        }else if(Read(new MemoryStream(bytes),empty)!=0 || empty.count!=0 || empty.Word!=book.Word ||
           empty.Code!=book.Code || empty.Weight!=book.Weight)
            throw new IOException("主词库已出现新内容或格式变化，请刷新后重新添加。");
        book.Original=bytes;
    }

    private void ScanTables(string schemas,string localExt,TomlTable? schema)
    {
        if(Value(schema,"dictionaries") is not TomlTableArray tables){
            Warnings.Add("未找到有效的方案词库清单。");
            return;
        }
        var seen=new Dictionary<string,Book>();
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in tables){
            if(Domain.table&&Value(item,"type") is string type&&type!="rime_codetable")continue;
            if(Value(item,"path") is not string relative || !relative.EndsWith(".dict.yaml",StringComparison.OrdinalIgnoreCase))continue;
            var path=DictionaryDomain.ResolveTable(schemas,relative);
            if(path==null){Warnings.Add("已跳过无效的方案词库路径。");continue;}
            if(!paths.Add(path))continue;
            string label=Value(item,"label") as string??Stem(path);
            bool main=Value(item,"default") is true || (paths.Count==1&&!tables.Any(t=>Value(t,"default") is true));
            if(Domain.imported)Add(path,label,main?"system":"ext",origin:main?"system":"builtIn",seen:seen);
            else AddInstalled(path,label,main?"system":"ext",seen);
        }
        if(!Domain.imported)foreach(var path in Files(Path.Combine(schemas,Scheme,"ext")))
            if(paths.Add(Path.GetFullPath(path)))AddInstalled(path,Stem(path),"ext",seen);
        foreach(var path in Files(localExt)){
            if(paths.Contains(path)||SystemFiles.ContainsKey(Path.GetFullPath(path)))continue;
            Add(path,Stem(path)+" · 用户","ext",origin:"localExt",seen:seen);
        }
    }

    private Dictionary<string,string>? fullCodes;
    internal string TableCode(string word)
    {
        // 短语触发码不属于码表，不能用于出码或同码候选。
        var matches=Search("words",word,true,0,wordOnly:true).rows;
        var found=matches.FirstOrDefault(e=>e.code.Length>0&&e.code.Length<=Domain.maxLength)?.code??"";
        var encoder=Value(Domain.Config,"encoder") as TomlTable;
        bool wubi=Scheme=="wubi86";
        if(!wubi && (found!=""||encoder==null))return found;
        if(fullCodes==null){
            var codes=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var book in Books.Where(b=>b.isSystem&&!b.isPhrase))
                foreach(var row in book.Entries){
                    if(row.word.Length!=1 && !(row.word.Length==2 && char.IsSurrogatePair(row.word,0)))continue;
                    if(row.code.Length==0||row.code.Length>Domain.maxLength||(wubi&&!ValidWubi(row.code)))continue;
                    if(!codes.TryGetValue(row.word,out var other)||other.Length<row.code.Length)codes[row.word]=row.code;
                }
            fullCodes=codes;
        }
        var parts=new List<string>();
        for(int i=0;i<word.Length;i++){
            var ch=char.ConvertFromUtf32(char.ConvertToUtf32(word,i));
            parts.Add(fullCodes.TryGetValue(ch,out var code)?code:"");
            i+=ch.Length-1;
        }
        if(parts.Count==1)return parts[0].Length>0?parts[0]:found;
        if(found!="")return found;
        if(Value(encoder,"max_word_length") is long max&&parts.Count>max)return "";
        string? formula=null;
        if(Value(encoder,"rules") is TomlTableArray rules){
            foreach(var rule in rules){
                if((Value(rule,"length_equal") is long n&&n==parts.Count) ||
                   (Value(rule,"length_in_range") is TomlArray range && range.Count==2 &&
                    range[0] is long min&&range[1] is long limit&&parts.Count>=min&&parts.Count<=limit)){
                    formula=Value(rule,"formula") as string;
                    break;
                }
            }
        }else if(wubi){
            formula=parts.Count switch {2=>"AaAbBaBb",3=>"AaBaCaCb",>=4 and <=10=>"AaBaCaZa",_=>null};
        }
        // 只解释成对的取码位置。无法识别的公式留给用户手填。
        if(formula==null||formula.Length%2!=0||formula.Length>Domain.maxLength*2)return "";
        var output=new StringBuilder();
        for(int i=0;i<formula.Length;i+=2){
            int pos=formula[i]=='Z'?parts.Count-1:formula[i]-'A';
            int letter=formula[i+1]-'a';
            if(formula[i] is <'A' or >'Z' || pos<0 || pos>=parts.Count || letter<0 || letter>25 || letter>=parts[pos].Length)return "";
            output.Append(parts[pos][letter]);
        }
        return output.ToString();
    }
    internal static bool ValidWubi(string code)=>code.Length is >=1 and <=4 && code.All(c=>c is >= 'a' and <= 'z');

    public Page SameCode(string code)
    {
        if(!Domain.table || code.Length==0 || code.Length>128)return new Page();
        return Search("words","",false,0,filter:r=>string.Equals(r.code,code,StringComparison.OrdinalIgnoreCase),sort:Domain.natural?"":"weight",descending:true);
    }
}
