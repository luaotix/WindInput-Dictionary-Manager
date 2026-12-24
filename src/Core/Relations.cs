using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Wdm.Core;

// 每个来源词库按词面和编码计一次。每一行仍保留原文件行号，便于逐条处理。
public sealed class Relations
{
    public sealed class Peer
    {
        public int id {get;}
        public int shared => Same.Count;
        public int otherCode => Different.Count;
        internal readonly HashSet<int> Same=new(),Different=new();
        internal Peer(int id) { this.id=id; }
        internal void Merge(Peer peer)
        {
            Same.UnionWith(peer.Same);
            Different.UnionWith(peer.Different);
        }
        internal void Finish()=>Different.ExceptWith(Same);
    }
    public int source {get;}
    public int total {get;}
    public List<Peer> peers {get;}=new();
    public Peer overall {get;}=new(-1);
    // 按目标库来源分组。同一条词命中多个库时只占一格，临时记录单独兜底。
    private const byte Managed=1,SystemBook=2,Temporary=4;
    private readonly byte[] matches;
    public int managedOnly {get;}
    public int systemOnly {get;}
    public int both {get;}
    public int temporaryOnly {get;}
    private readonly Dictionary<int,int> keys=new();
    public Relations(Catalog data,int book,int[]? compare,CancellationToken token=default)
    {
        source=book;
        if(data.Books[book].isPhrase)throw new ArgumentException("短语不参与词库对比。");
        var first=new Dictionary<string,int>(StringComparer.Ordinal);
        var variants=new Dictionary<string,List<int>>(StringComparer.Ordinal);
        var codes=new List<string>();
        int Find(string word,string code)
        {
            if (!first.TryGetValue(word,out var i)) return -1;
            if (string.Equals(codes[i],code,StringComparison.OrdinalIgnoreCase)) return i;
            if (variants.TryGetValue(word,out var ids))
                foreach(var v in ids)
                    if(string.Equals(codes[v],code,StringComparison.OrdinalIgnoreCase))return v;
            return -1;
        }
        foreach(var row in data.Books[book].Entries)
        {
            if ((row.line&1023)==0) token.ThrowIfCancellationRequested();
            var index=Find(row.word,row.Key);
            if(index<0)
            {
                index=codes.Count;
                codes.Add(row.Key);
                if(!first.ContainsKey(row.word)) first.Add(row.word,index);
                else
                {
                    if (!variants.TryGetValue(row.word,out var ids)) variants.Add(row.word,ids=new());
                    ids.Add(index);
                }
            }
            keys.Add(row.line,index);
        }
        total=codes.Count;
        matches=new byte[total];
        foreach(var b in data.Books)
        {
            token.ThrowIfCancellationRequested();
            if(b.isPhrase || b.id==book || (compare==null? b.group=="temp": !compare.Contains(b.id)))continue;
            var peer=new Peer(b.id);
            foreach(var row in b.Entries)
            {
                if ((row.line&1023)==0) token.ThrowIfCancellationRequested();
                if(!first.TryGetValue(row.word,out int index))continue;
                int matched=Find(row.word,row.Key);
                if (matched>=0)peer.Same.Add(matched);
                if(index!=matched)peer.Different.Add(index);
                if (variants.TryGetValue(row.word,out var ids))
                    foreach (int v in ids) if(v!=matched)peer.Different.Add(v);
            }
            peer.Finish();
            byte origin=b.isSystem?SystemBook:b.group=="temp"?Temporary:Managed;
            foreach(var key in peer.Same)matches[key]|=origin;
            peers.Add(peer);
            overall.Merge(peer);
        }
        overall.Finish();
        foreach(var key in overall.Same)
            switch(Group(key)){
                case Managed: managedOnly++; break;
                case SystemBook: systemOnly++; break;
                case Managed|SystemBook: both++; break;
                case Temporary: temporaryOnly++; break;
            }
    }

    private int Group(int key)=>matches[key]==Temporary?Temporary:matches[key]&(Managed|SystemBook);

    public Func<Entry,bool> Filter(int peerId,string kind)
    {
        var peer=peerId<0 ? overall : peers.Single(p=>p.id==peerId);
        return row=>{
            if(row.book!=source)return false;
            int k=keys[row.line];
            return kind switch {
                "managed" when peerId<0=>(matches[k]&Managed)!=0,
                "managedOnly" when peerId<0=>Group(k)==Managed,
                "systemOnly" when peerId<0=>Group(k)==SystemBook,
                "both" when peerId<0=>Group(k)==(Managed|SystemBook),
                "temporaryOnly" when peerId<0=>Group(k)==Temporary,
                "same"=>peer.Same.Contains(k),
                "other"=>peer.Different.Contains(k),
                "only"=>!peer.Same.Contains(k) && !peer.Different.Contains(k),
                _=>throw new ArgumentException("未知对比条件。")
            };
        };
    }
}
