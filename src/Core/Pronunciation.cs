using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Wdm.Core;

public sealed class Pronunciation
{
    private readonly Lazy<Dictionary<string,string[]>> map;
    private readonly Func<string,string>? encode;
    private readonly Catalog? catalog;
    public Pronunciation(string install,Func<string,string>? encode,Catalog? catalog=null)
    {
        this.catalog=catalog;
        this.encode=encode;
        map=new Lazy<Dictionary<string,string[]>>(()=>Read(Path.Combine(install,"data","pinyin_map.txt")));
    }

    private static string Strip(string syllable)
    {
        var text=new StringBuilder();
        foreach(char c in syllable.Trim().Normalize(NormalizationForm.FormD))
        {
            if(c=='\u0308' && text.Length>0 && text[text.Length-1]=='u')text[text.Length-1]='v';
            else if(CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark)text.Append(c);
        }
        return text.ToString();
    }
    private static Dictionary<string,string[]> Read(string path)
    {
        var table=new Dictionary<string,string[]>();
        if (!File.Exists(path)) return table;
        foreach(var raw in File.ReadLines(path))
        {
            if(!raw.StartsWith("U+",StringComparison.Ordinal))continue;
            int pos=raw.IndexOf(':');
            if(pos<3 || !int.TryParse(raw.Substring(2,pos-2),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out int point)
               || point<0 || point>0x10FFFF || point is >=0xD800 and <=0xDFFF)continue;
            var py=raw.Substring(pos+1).Split('#')[0].Split(',').Select(Strip).Where(s=>s.Length>0).Distinct().ToArray();
            if(py.Length>0)table[char.ConvertFromUtf32(point)]=py;
        }
        return table;
    }

    public sealed class Reading
    {
        public string code {get;internal set;}="";
        public bool online {get;internal set;}
        public bool partial {get;internal set;}
        public List<string[]> choices {get;}=new();
    }
    public Reading Suggest(string word,bool lowercaseEnglishCode=true)
    {
        var r=new Reading();
        if(string.IsNullOrWhiteSpace(word))return r;
        if(catalog?.Scheme=="english"){
            // 仅自动出码时合并英文词组，其他不可见字符留给编码检查。
            var code=word.Replace(" ","").Replace("\u3000","");
            if(code.Length<=32)r.code=lowercaseEnglishCode?code.ToLowerInvariant():code;
            return r;
        }
        if(word.Length>256)return r;
        if(catalog?.Domain.table==true){
            var native=NativeCode(word);
            r.online=native.Length>0 && native.Length<=catalog.Domain.maxLength;
            if(r.online)r.code=native;
            else r.code=catalog.TableCode(word);
            return r;
        }
        var syllables=new List<string>();
        for(int i=0;i<word.Length;i++)
        {
            var ch=char.ConvertFromUtf32(char.ConvertToUtf32(word,i));
            if(ch.Length==2)i++;
            if(!map.Value.TryGetValue(ch,out var options))
            {
                if(!string.IsNullOrWhiteSpace(ch)) r.partial=true;
                continue;
            }
            syllables.Add(options[0]);
            if(options.Length>1)r.choices.Add(new[]{ch,(syllables.Count-1).ToString()}.Concat(options).ToArray());
        }
        r.code=NativeCode(word);
        r.online=r.code.Length!=0;
        if(!r.online)r.code=string.Join(" ",syllables);
        if(r.code.Length>128){r.code="";r.partial=true;}
        return r;
    }
    private string NativeCode(string word)
    {
        try{return encode?.Invoke(word)??"";}
        catch(Exception e) when(e is IOException or TimeoutException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or UnauthorizedAccessException){return "";}
    }
}
