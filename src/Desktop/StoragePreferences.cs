using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Wdm.Core;

namespace Wdm.Desktop;

public sealed partial class DictionaryWorkspace
{
    internal ProfileLocation? Location {get;set;}
    private sealed class Limits
    {
        public const int BackupMB=5,CacheMB=5,Records=50;
        public string mode {get;set;}="mb";
        public int limit {get;set;}=BackupMB;
        public int cache {get;set;}=CacheMB;
        public void Validate()
        {
            if(mode is not ("mb" or "records" or "forever")||limit<1||cache<1||cache>2047)
                throw new InvalidDataException("请输入有效的备份上限和 1 至 2047 MiB 的缓存上限。");
        }
    }
    // 升级时，未明确设置上限的用户若已有超额备份，先保留原件，待本人选择。
    private bool preserveExisting;
    private async Task<bool> ShouldPreserveBackups(Storage store)
    {
        if(interfaceOptions.ContainsKey("limits")||damagedAppearance)return false;
        try{
            return await Task.Run(()=>store.PlanRetention("mb",Limits.BackupMB).count>0);
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return true;}
    }
    private Limits SavedLimits()
    {
        if(damagedAppearance)return new Limits{mode="forever"};
        if(interfaceOptions.TryGetValue("limits",out var value)){
            try{
                var limits=value as Limits??json.ConvertToType<Limits>(value);
                limits.Validate();
                return limits;
            }catch(Exception){return new Limits{mode="forever"};}
        }
        return preserveExisting?new Limits{mode="forever",limit=1}:new Limits();
    }

    private async Task<string> EnforceRetention()
    {
        try{
            if(damagedAppearance||ReadOptions(InterfaceFile)!=currentAppearance)return "";
            var limits=SavedLimits();
            if(closing)return "";
            if(await Task.Run(CacheBytes)>limits.cache*1048576L&&!closing){
                try{await ClearWebCache();}catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex.Message);}
            }
            if(closing||limits.mode=="forever")return "";
            var store=storage;
            return await Task.Run(()=>{
                var plan=store.PlanRetention(limits.mode,limits.limit);
                if(plan.count>0)store.ClearBackups(plan);
                if(limits.mode=="mb"&&plan.bytes-plan.freed>limits.limit*1048576L)
                    return "最新一条备份已超过容量上限，已保留用于撤销。";
                return plan.count==0?"":$"已按上限清理 {plan.count} 条旧备份。";
            });
        }catch(Exception ex){return "自动清理未完成。"+ex.Message;}
    }

    private async Task CommitSettings(int id,Request request)
    {
        if(saving||loading||request.revision!=revision)throw new InvalidOperationException("词库已变化，请重新检查设置。");
        if(request.limits==null){SaveInterface(request);await memoryWrites;PostJson(new {id,data=true});return;}
        saving=loading=true;
        try{
            var limits=request.limits;
            limits.Validate();
            var old=SavedLimits();
            var plan=await Task.Run(()=>storage.PlanRetention(limits.mode,limits.limit));
            bool trimCache=limits.cache<old.cache&&await Task.Run(CacheBytes)>limits.cache*1048576L;
            if(closing)return;
            if((plan.count>0||trimCache)&&plan.fingerprint!=request.consent)
                throw new InvalidOperationException("清理范围发生变化，请在存储管理中重新确认。");
            SaveInterface(request);
            await memoryWrites;
            if(closing)return;
            preserveExisting=false;
            string note="";
            try{
                if(plan.count>0){
                    await Task.Run(()=>storage.ClearBackups(plan));
                    note=$"已清理 {plan.count} 条旧备份。";
                }
                if(trimCache&&!closing){
                    await ClearWebCache();
                    note+="已清理超限缓存。";
                }
                if(hostBrowserProfile==null&&limits.cache!=old.cache)note+="关闭全部窗口再打开，WebView2 会采用新上限。";
            }catch(Exception ex){note+="清理未完成。"+ex.Message;}
            PostJson(new {id,data=new {note}});
        }finally{saving=loading=false;}
    }
    private Task ClearWebCache()=>View.CoreWebView2.Profile.ClearBrowsingDataAsync(
        CoreWebView2BrowsingDataKinds.DiskCache|CoreWebView2BrowsingDataKinds.CacheStorage);

    private string BrowserDirectory=>hostBrowserProfile??Path.Combine(profile,"WebView2");
    private long CacheBytes()=>Measure(Path.Combine(hostBrowserProfile??Path.Combine(BrowserDirectory,"EBWebView","Default"),"Cache"));
    private static long Measure(string dir)
    {
        long size=0;
        try{
            if(!Directory.Exists(dir)||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return 0;
            foreach(var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
                try{
                    if((entry.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                    size+=entry is FileInfo file?file.Length:Measure(entry.FullName);
                }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
            }
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        return size;
    }
    private async Task StorageInfo(int id,Request request,Storage store)
    {
        var limits=request.limits??SavedLimits();
        limits.Validate();
        var result=await Task.Run(()=>{
            var plan=store.PlanRetention(limits.mode,limits.limit);
            var webBytes=Measure(BrowserDirectory);
            return new {plan,preserveExisting,profileBytes=Measure(profile)+(hostBrowserProfile==null?0:webBytes),webBytes,
                cacheBytes=CacheBytes(),backupBytes=Measure(Path.Combine(profile,"Backups")),folder=store.BackupPath,
                path=profile,nextProfile=Location?.Pending,attaching=Location?.Attaching,user,exists=Directory.Exists(store.BackupPath)};
        });
        if(request.revision!=revision||store!=storage)throw new InvalidOperationException("请刷新存储用量。");
        PostJson(new {id,data=result});
    }
}
