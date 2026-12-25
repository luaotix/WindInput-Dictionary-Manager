using System;
using System.Linq;
using System.Threading;

namespace Wdm.Core;

public sealed partial class Catalog
{
    // 只为返回的这一页生成定位标记。优先检查原行，词库重排后再查找同词同码，避免保存词条原文。
    public static string Fingerprint(Entry e){
        unchecked{
            ulong value=14695981039346656037UL;
            foreach(char c in e.word)value=(value^c)*1099511628211UL;
            value*=1099511628211UL;
            foreach(char c in e.code)value=(value^c)*1099511628211UL;
            return value.ToString("X16");
        }
    }
    public Entry? Locate(string identity,int line,string mark,CancellationToken token){
        var book=Books.Concat(Tables).FirstOrDefault(b=>b.identity==identity);
        if(book==null)return null;
        var entries=book.Entries;
        var direct=entries.FirstOrDefault(e=>e.line==line);
        if(direct!=null&&Fingerprint(direct)==mark)return direct;
        Entry? closest=null;
        foreach(var e in entries){
            if((e.line&4095)==0)token.ThrowIfCancellationRequested();
            if(Fingerprint(e)!=mark)continue;
            if(closest==null||Math.Abs((long)e.line-line)<Math.Abs((long)closest.line-line))closest=e;
        }
        return closest;
    }
}
