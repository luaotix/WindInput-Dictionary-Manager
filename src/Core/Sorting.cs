using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace Wdm.Core;

public sealed partial class Catalog
{
    // 只保留上一次有序查询的行引用。刷新后随整个快照释放，不改变原始词库。
    private sealed record SortedResult(string Key,List<Entry> Rows,int[] Sources,CodeNotices? Notices,EntryNotes? Notes,int Pinned);
    private volatile SortedResult? lastSort;
    private static readonly StringComparer Chinese=StringComparer.Create(CultureInfo.GetCultureInfo("zh-CN"),true);
    private static int AdjustmentOrder(Entry row)=>row.adjustment?.action=="pin"?2:row.code=="*"?1:0;

    private void Order(List<Entry> rows,string field,bool descending,CancellationToken token)
    {
        var titles=field=="book"?Books.Concat(Tables).Select(b=>b.name).ToArray():Array.Empty<string>();
        int comparisons=0;
        int Compare(Entry a,Entry b)
        {
            if((++comparisons&8191)==0)token.ThrowIfCancellationRequested();
            int diff;
            switch(field)
            {
                case "code":diff=StringComparer.OrdinalIgnoreCase.Compare(a.Key,b.Key);break;
                case "word":diff=Chinese.Compare(a.word,b.word);break;
                case "action":diff=AdjustmentOrder(a).CompareTo(AdjustmentOrder(b));break;
                case "position":
                    bool ap=int.TryParse(a.adjustment?.position,out int pa),bp=int.TryParse(b.adjustment?.position,out int pb);
                    if(ap!=bp)return ap?-1:1;
                    diff=pa.CompareTo(pb);
                    break;
                case "book":diff=a.book==b.book?0:Chinese.Compare(titles[a.book],titles[b.book]);break;
                case "status":
                    diff=(int)(a.phrase?.State??PhraseState.Enabled)-(int)(b.phrase?.State??PhraseState.Enabled);
                    break;
                case "uses":
                case "lastUsed":
                case "idle":
                    if(a.temp==null||b.temp==null)return a.temp==b.temp?0:a.temp==null?1:-1;
                    diff=field=="uses"?a.temp.uses.CompareTo(b.temp.uses):
                        field=="idle"?a.temp.idle.CompareTo(b.temp.idle):a.temp.lastUsed.CompareTo(b.temp.lastUsed);
                    break;
                case "weight":
                    bool av=a.NumericWeight.HasValue&&Source(a.book).group!="temp",bv=b.NumericWeight.HasValue&&Source(b.book).group!="temp";
                    if(av!=bv)return av?-1:1;
                    diff=av?a.NumericWeight.GetValueOrDefault().CompareTo(b.NumericWeight.GetValueOrDefault()):0;
                    break;
                default:throw new ArgumentException("未知排序列。");
            }
            if(diff!=0)return descending?-diff:diff;
            return a.book==b.book?a.line.CompareTo(b.line):a.book.CompareTo(b.book);
        }
        try { rows.Sort(Compare); }
        catch(InvalidOperationException) when(token.IsCancellationRequested){throw new OperationCanceledException(token);}
        token.ThrowIfCancellationRequested();
    }
}
