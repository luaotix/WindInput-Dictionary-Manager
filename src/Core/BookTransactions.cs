using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Wdm.Core;

// 恢复分库时只回填该库的偏好，保留后来调整的界面与其他词库设置。
public sealed class SubBackup
{
    public string from {get;set;}="";
    public string to {get;set;}="";
    public bool registryChanged {get;set;}
    public string registryHash {get;set;}="";
    public string? category {get;set;}
    public int orderIndex {get;set;}=-1;
    public bool target {get;set;}
}

public sealed partial class Storage
{
    private List<Alteration> RestoreSub(Catalog catalog,Backup backup,SubBackup previous)
    {
        catalog.CheckSubFolder();
        catalog.Registry.Verify();
        var registry=catalog.Registry.FileBook;
        var problem=new InvalidDataException("分库备份不完整或记录不匹配。");
        if(backup.domain!=domain||previous.from==null||previous.to==null||previous.from==""&&previous.to=="")throw problem;
        if(Hash(registry.Original)!=previous.registryHash)
            throw new InvalidOperationException("分库开关后来发生了变化，请先恢复更新的记录。");
        bool settings=previous.from==previous.to;
        var create=!settings&&previous.from!=""?catalog.SubFile(previous.from,false):null;
        var remove=!settings&&previous.to!=""?catalog.SubFile(previous.to,true):null;
        var plan=new List<Alteration>();
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<backup.files.Count;i++){
            var f=backup.files[i];
            var book=new[]{create,remove,registry}.FirstOrDefault(b=>b!=null&&b.PathName.Equals(f.path,StringComparison.OrdinalIgnoreCase));
            if(book==null||!paths.Add(book.PathName)||!string.IsNullOrEmpty(f.systemHash))throw problem;
            if(Hash(book.Original)!=f.after)
                throw new InvalidOperationException("分库内容后来发生了变化，请先恢复更新的记录。");
            var bytes=f.before=="-"?null:ReadOriginal(backup.id,i);
            if(Hash(bytes)!=f.before)throw new InvalidDataException("分库备份内容校验失败。");
            if(book==registry)BookRegistry.Validate(bytes);
            else if(book==create&&bytes!=null)Catalog.CheckSubBytes(book,bytes);
            else if(book!=remove||bytes!=null)throw problem;
            plan.Add(new Alteration(book,bytes));
        }
        if(create!=null&&!paths.Contains(create.PathName)||remove!=null&&!paths.Contains(remove.PathName)||
            paths.Contains(registry.PathName)!=previous.registryChanged)throw problem;
        return plan.OrderBy(a=>a.Book==create?0:a.Book==registry?1:2).ToList();
    }

    private void PrepareSub(Catalog catalog,List<Alteration> plan,SubBackup change,SubBackup? previous,BookOptions policy)
    {
        var registry=catalog.Registry.FileBook;
        var update=plan.SingleOrDefault(a=>a.Book==registry);
        change.registryChanged=update!=null;
        change.registryHash=Hash(update==null?registry.Original:update.After);
        var source=change.from==""?null:catalog.SubFile(change.from,true);
        if(source!=null&&policy.Protected(source))throw new InvalidOperationException("分库已设为只读，请先解除保护。");
        if(change.from==change.to)return;
        var oldKey=source?.identity??"";
        var key=plan.SingleOrDefault(a=>a.Book.origin=="sub"&&a.After!=null)?.Book.identity??"";
        var original=File.Exists(SettingsFile)?File.ReadAllBytes(SettingsFile):null;
        var text=original==null?"{}":new UTF8Encoding(false,true).GetString(original).TrimStart('\uFEFF');
        var invalid=new InvalidDataException("分库分类、顺序或目标库设置格式异常，请先检查词库设置。");
        var prefs=json.Deserialize<Dictionary<string,object>>(text)??throw invalid;
        prefs.TryGetValue("categories",out var value);
        prefs.TryGetValue("order",out var list);
        prefs.TryGetValue("target",out var current);
        if(value is not (null or Dictionary<string,object>)||list is not (null or IList)||current is not (null or string))
            throw invalid;
        var categories=value as Dictionary<string,object>??new Dictionary<string,object>();
        if(categories.Values.Any(id=>id is not string)||list is IList items&&items.Cast<object>().Any(id=>id is not string))
            throw invalid;
        var order=(list as IList)?.Cast<string>().ToList()??new List<string>();
        string target=current as string??"";
        var comparer=StringComparer.OrdinalIgnoreCase;
        bool changed=false;
        // SubFile 已确认新文件不存在。仅清理这个目标名残存的布局，不能解除只读保护。
        if(key!=""){
            foreach(var stale in categories.Keys.Where(k=>comparer.Equals(k,key)).ToArray()){
                categories.Remove(stale);
                changed=true;
            }
            if(order.RemoveAll(k=>comparer.Equals(k,key))>0){prefs["order"]=order;changed=true;}
            if(comparer.Equals(target,key)){prefs.Remove("target");changed=true;}
        }
        if(oldKey!=""){
            foreach(var old in categories.Keys.Where(k=>comparer.Equals(k,oldKey)).ToArray()){
                if(change.category!=null&&change.category!=(string)categories[old])throw invalid;
                change.category=(string)categories[old];
                categories.Remove(old);
                changed=true;
            }
            change.orderIndex=order.FindIndex(k=>comparer.Equals(k,oldKey));
            if(order.RemoveAll(k=>comparer.Equals(k,oldKey))>0){prefs["order"]=order;changed=true;}
            if(comparer.Equals(target,oldKey)){change.target=true;prefs.Remove("target");changed=true;}
        }
        var restore=oldKey==""?previous:change;
        if(key!=""&&restore!=null){
            if(restore.category!=null){categories[key]=restore.category;prefs["categories"]=categories;changed=true;}
            if(restore.orderIndex>=0){
                order.Insert(Math.Min(order.Count,restore.orderIndex),key);
                prefs["order"]=order;
                changed=true;
            }
            if(restore.target&&!prefs.ContainsKey("target")){prefs["target"]=key;changed=true;}
        }
        if(!changed)return;
        var next=json.Serialize(prefs);
        BookOptions.Parse(next);
        var layout=new Book(-1,"词库设置","layout",SettingsFile,null){origin="bookLayout",domain=domain,Original=original};
        plan.Add(new Alteration(layout,Encoding.UTF8.GetBytes(next)));
    }
}
