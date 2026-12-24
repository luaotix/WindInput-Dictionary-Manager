using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Threading.Tasks;
using Wdm.Core;

namespace Wdm.Desktop;

public sealed partial class DictionaryWorkspace
{
    private sealed class StartupOptions
    {
        public string mode {get;set;}="last";
        public bool sort {get;set;}=true;
        public bool filters {get;set;}
        public string domain {get;set;}="";
        public string root {get;set;}="";
        public string scope {get;set;}="all";
    }

    private sealed class Marker
    {
        public string book {get;set;}="";
        public int line {get;set;}
        public string mark {get;set;}="";
        public bool detail {get;set;}
        public int offset {get;set;}
    }

    private sealed class Position
    {
        public string sort {get;set;}="";
        public bool descending {get;set;}
        public string query {get;set;}="";
        public bool exact {get;set;}
        public int? maxUses {get;set;}
        public int? minIdle {get;set;}
        public int page {get;set;}
        public int scroll {get;set;}
        public int left {get;set;}
        public Marker? marker {get;set;}
        public void Trim(StartupOptions options)
        {
            if(!options.filters){
                if(query!=""||maxUses.HasValue||minIdle.HasValue)Reset();
                query="";exact=false;maxUses=minIdle=null;
            }
            if(!options.sort){
                if(sort!="")Reset();
                sort="";descending=false;
            }
        }
        private void Reset(){marker=null;page=scroll=left=0;}
    }

    private sealed class ViewMemory
    {
        public bool active {get;set;}
        public string view {get;set;}="browse";
        public string scope {get;set;}="all";
        public string subject {get;set;}="";
        public string pool {get;set;}="normal";
        public string peer {get;set;}="";
        public string kind {get;set;}="";
        public string label {get;set;}="";
        public int top {get;set;}
        public int sidebar {get;set;}
        public Dictionary<string,Position> positions {get;set;}=new();
        public void Trim(StartupOptions options)
        {
            foreach(var p in positions.Values)p?.Trim(options);
            if(!options.filters){kind=peer=label="";positions.Remove("@comparison");}
        }
    }

    // 组合窗口明确指定的目标仅作用于首次打开，不覆盖用户的固定启动位置。
    public string? LaunchDomain {get;set;}
    public string? LaunchScope {get;set;}
    private string? RequestedScope;
    private string MemoryFile=>Path.Combine(profile,"navigation.json");
    private string ViewKey=>Path.GetFileNameWithoutExtension(storage.SettingsFile);
    private string RootKey=>ViewKey.Substring(0,24);
    private StartupOptions Options(){
        try{
            if(interfaceOptions.TryGetValue("startup",out var data))
                return data as StartupOptions??json.ConvertToType<StartupOptions>(data)??new StartupOptions();
        }catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex.Message);}
        return new StartupOptions();
    }
    private void ApplyStartup(){
        var options=Options();
        var root=Path.GetFileName(new Storage(user,profile).SettingsFile).Substring(0,24);
        try{
            var last=Views().FirstOrDefault(pair=>pair.Value?.active==true&&BelongsTo(pair.Key,root)).Key;
            if(last!=null){
                var scheme=last==root?"pinyin":last.Substring(root.Length+1);
                if(domains.enabled.Contains(scheme))domains.active=scheme;
            }
        }catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex.Message);}
        if(LaunchScope!=null||LaunchDomain!=null){
            if(domains.enabled.Contains(LaunchDomain))domains.active=LaunchDomain!;
            RequestedScope=LaunchDomain!=null&&LaunchDomain!=domains.active?"all":LaunchScope??"all";
        }else if(options.mode=="fixed"){
            RequestedScope="all";
            if(options.root==root&&domains.enabled.Contains(options.domain)){
                domains.active=options.domain;
                RequestedScope=options.scope;
            }
        }else if(options.mode=="all")RequestedScope="all";
    }
    private async Task<object> Locations(string scheme){
        if(!domains.enabled.Contains(scheme))throw new InvalidDataException("请选择已启用的方案。");
        var root=install;var data=user;
        var active=scheme==domains.active?catalog:null;
        return await Task.Run<object>(()=>{
            var list=active??Catalog.Load(root,data,scheme);
            var store=new Storage(data,profile,scheme);
            return new {books=list.Books.Select(b=>new {b.identity,b.name,b.origin,b.group,b.isSystem,b.isPhrase}).ToArray(),
                options=store.ReadBookOptions()};
        });
    }

    private static bool BadJson(Exception ex)=>ex is ArgumentException or InvalidOperationException or FormatException or OverflowException;

    private static Dictionary<string,ViewMemory> DecodeViews(string text,JavaScriptSerializer codec,out bool damaged)
    {
        damaged=false;
        try{
            var views=codec.Deserialize<Dictionary<string,ViewMemory>>(text)??throw new ArgumentException();
            foreach(var key in views.Keys.ToArray()){
                var view=views[key];
                if(view==null){views.Remove(key);damaged=true;continue;}
                if(view.positions==null){view.positions=new();damaged=true;}
                foreach(var id in view.positions.Where(p=>p.Value==null).Select(p=>p.Key).ToArray()){
                    view.positions.Remove(id);
                    damaged=true;
                }
            }
            return views;
        }catch(Exception ex) when(BadJson(ex)){damaged=true;return new();}
    }
    private Dictionary<string,ViewMemory> Views()=>DecodeViews(ReadOptions(MemoryFile),json,out _);
    private ViewMemory? ReadView(){
        try{
            if(Views().TryGetValue(ViewKey,out var state)){
                state.Trim(Options());
                return state;
            }
        }catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex.Message);}
        return null;
    }
    private static bool BelongsTo(string key,string root)=>key==root||key.StartsWith(root+"-",StringComparison.Ordinal);
    private Task StoreView(ViewMemory memory){
        var root=RootKey;
        var key=ViewKey;
        memory.Trim(Options());
        return UpdateViews(all=>{
            foreach(var pair in all)if(BelongsTo(pair.Key,root))pair.Value.active=false;
            memory.active=true;
            all[key]=memory;
        });
    }
    private void TrimViews(StartupOptions options){
        _=UpdateViews(all=>{foreach(var state in all.Values)state.Trim(options);},true);
    }

    private Task memoryWrites=Task.CompletedTask;
    // 在界面线程捕获方案与变更；文件读取、锁等待和写入按消息顺序在后台执行。
    private Task UpdateViews(Action<Dictionary<string,ViewMemory>> change,bool existingOnly=false)
    {
        var file=MemoryFile;
        var appearance=InterfaceFile;
        async Task ApplyAfter(Task prior){
            await prior;
            try{
                await Task.Run(()=>PreferenceFile.Locked(file,()=>{
                    var original=PreferenceFile.Read(file);
                    if(existingOnly&&original==null)return;
                    var codec=new JavaScriptSerializer{MaxJsonLength=16*1024*1024};
                    var views=DecodeViews(original??"{}",codec,out var damaged);
                    change(views);
                    // 另一窗口刚关闭记忆时，不能再把旧搜索词写回来。无法确认时也不保留搜索词。
                    var options=new StartupOptions();
                    try{
                        var global=codec.Deserialize<Dictionary<string,object>>(ReadOptions(appearance));
                        if(global!=null&&global.TryGetValue("startup",out var data)&&data!=null)
                            options=codec.ConvertToType<StartupOptions>(data)??new StartupOptions();
                    }catch(Exception ex) when(BadJson(ex)){}
                    foreach(var state in views.Values)state.Trim(options);
                    var text=codec.Serialize(views);
                    if(damaged)File.Copy(file,file+"."+Guid.NewGuid().ToString("N")+".original");
                    if(text!=original)PreferenceFile.Update(file,original,text);
                },1000));
            }catch(Exception ex){PostJson(new {memoryError="未能保存浏览位置。"+ex.Message});}
        }
        return memoryWrites=ApplyAfter(memoryWrites);
    }

    private void RemapLocation(Book original,Change change){
        if(change.action is not ("renameLibrary" or "renameBook" or "deleteBook" or "deleteLibrary"))return;
        var replacement=change.action.StartsWith("rename")?catalog?.Books.FirstOrDefault(b=>b.origin==original.origin&&
            (b.isPhrase?b.phraseSource?.id:b.name)==change.name)?.identity:null;
        var options=Options();
        if(options.root==RootKey&&options.scope==original.identity&&domains.enabled.Contains(options.domain)&&
           (original.isPhrase||options.domain==domains.active)){
            options=json.Deserialize<StartupOptions>(json.Serialize(options));
            options.scope=replacement??"all";
            try{SaveInterface(new Request{startup=options});}
            catch(Exception ex){PostJson(new {memoryError="启动位置未能同步。"+ex.Message});}
        }
        var key=ViewKey;var root=RootKey;
        _=UpdateViews(all=>{
            foreach(var item in all.Where(x=>x.Key==key||original.isPhrase&&BelongsTo(x.Key,root))){
                var v=item.Value;
                if(v.scope==original.identity)v.scope=replacement??"all";
                if(v.subject==original.identity)v.subject=replacement??"";
                if(v.peer==original.identity)v.peer=replacement??"";
                if(v.positions.TryGetValue(original.identity,out var pos)){
                    v.positions.Remove(original.identity);
                    if(replacement!=null)v.positions[replacement]=pos;
                }
                foreach(var p in v.positions.Values)if(p.marker?.book==original.identity){
                    if(replacement==null)p.marker=null;
                    else p.marker.book=replacement;
                }
            }
        },true);
    }
}
