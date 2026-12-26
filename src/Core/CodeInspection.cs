using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Wdm.Core;

// start/length 用于 WebView2 字符串切片，position 是从 1 开始的 Unicode 字符位置。
public sealed record CodeMark(int start,int length,int position,string unicode,string token,string name,string reason,bool error);

public sealed class CodeInspection
{
    public List<CodeMark> marks {get;}=new();
    public bool error {get;private set;}
    public bool invisible {get;private set;}
    public string problem {get;private set;}="";
    public string? cleaned {get;private set;}
    public bool repairable {get;private set;}
    private bool tooLong;
    internal bool OnlyTooLong=>tooLong&&marks.Count==0;

    private static (string,string) Label(int cp,string unicode)=>cp switch {
        0x20=>("␣","半角空格"),0x3000=>("全空","全角空格"),0xA0=>("NBSP","不换行空格"),
        0x200B=>("ZWSP","零宽空格"),0x200C=>("ZWNJ","零宽非连接符"),0x200D=>("ZWJ","零宽连接符"),
        0xFEFF=>("BOM","字节顺序标记"),0x2060=>("WJ","连接符"),0xAD=>("SHY","软连字符"),
        9=>("Tab","制表符"),10=>("LF","换行符"),13=>("CR","回车符"),
        0x200E=>("LRM","从左至右标记"),0x200F=>("RLM","从右至左标记"),
        _=>(unicode,"不可见字符")
    };

    internal static CodeInspection? Scan(Book book,string code,bool suggest=true)
    {
        bool phrase=book.isPhrase,record=book.group is "freq" or "shadow";
        bool wubi=!phrase&&!record&&book.domain=="wubi86";
        bool pinyin=!phrase&&book.domain=="pinyin";
        int limit=phrase?128:record?256:wubi?4:book.domain=="english"?32:Math.Min(128,book.Definition.maxLength);
        CodeInspection? report=null;
        if(code.Length>limit)
            report=new CodeInspection{error=true,tooLong=true,problem=$"本方案编码最多 {limit} 个字符"};
        else if(string.IsNullOrWhiteSpace(code))
            report=new CodeInspection{error=true,problem="编码不能为空"};
        int index=0;
        for(int i=0;i<code.Length;i++){
            index++;
            char c=code[i];
            if(c is >= 'a' and <= 'z')continue;
            if(!wubi&&c is >= '!' and <= '~' && c!='#'&&c!='\\')continue;
            bool space=char.IsWhiteSpace(c),edge=i==0||i==code.Length-1;
            bool repeated=c==' '&&(i>0&&code[i-1]==' '||i+1<code.Length&&code[i+1]==' ');
            if(pinyin&&c==' '&&!edge&&!repeated)continue;
            int length=char.IsSurrogatePair(code,i)?2:1;
            int cp=length==2?char.ConvertToUtf32(code,i):c;
            var category=CharUnicodeInfo.GetUnicodeCategory(code,i);
            bool control=category==UnicodeCategory.Control;
            bool hidden=space||control||category==UnicodeCategory.Format||
                cp is 0x34F or 0x115F or 0x1160 or 0x3164 or 0xFFA0 or >=0xFE00 and <=0xFE0F or >=0xE0100 and <=0xE01EF;
            bool wide=cp is >=0xFF01 and <=0xFF5E;
            bool bad=control||phrase&&space||!record&&c=='\\'||c=='#'&&(phrase||i==0)||
                !phrase&&!record&&i==0&&c=='\uFEFF'||wubi;
            if(!hidden&&!wide&&!bad){i+=length-1;continue;}
            var unicode="U+"+cp.ToString("X4");
            var (token,name)=hidden?Label(cp,unicode):("",wide?"全角字符":c.ToString());
            string reason=control?"编码不能包含控制字符":phrase&&space?"短语编码不能包含空白":
                wubi?"五笔编码只允许小写英文字母":bad&&c=='#'?(phrase?"短语编码不能包含 #":"编码不能以 # 开头"):
                bad&&c=='\\'?"编码不能包含反斜杠":bad?"编码不能以 BOM 开头或含控制字符":
                wide?"请核对是否需要全角字符":repeated?"存在连续空格":space&&edge?"编码首尾有空白":
                space?"请核对编码中的空白":"请核对不可见字符";
            report??=new CodeInspection();
            report.marks.Add(new CodeMark(i,length,index,unicode,token,name,reason,bad));
            report.invisible|=hidden;
            report.error|=bad;
            i+=length-1;
        }
        if(report==null||!suggest||report.marks.Count==0)return report;
        // 只在预览和明确选择修正时使用。保留普通拼音音节分隔和有实际键义的符号。
        var text=new StringBuilder(code.Length);
        int end=0;
        foreach(var mark in report.marks){
            text.Append(code,end,mark.start-end);
            end=mark.start+mark.length;
            if(mark.token=="")text.Append(code,mark.start,mark.length);
            else if(pinyin&&char.IsWhiteSpace(code[mark.start])&&text.Length>0&&text[text.Length-1]!=' ')text.Append(' ');
        }
        text.Append(code,end,code.Length-end);
        var cleaned=text.ToString().Trim(' ');
        if(pinyin&&cleaned.Contains("  "))
            cleaned=string.Join(" ",cleaned.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries));
        if(cleaned!=code&&cleaned.Length>0){
            report.cleaned=cleaned;
            report.repairable=Scan(book,cleaned,false)?.error!=true;
        }
        return report;
    }

    internal static void Validate(Book book,string code)
    {
        var report=Scan(book,code,false);
        if(report?.error!=true)return;
        if(report.problem!="")throw new InvalidDataException(report.problem+"。");
        var m=report.marks.First(item=>item.error);
        throw new InvalidDataException($"第 {m.position} 个字符是{m.name}（{m.unicode}），{m.reason}。");
    }

}
