using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Wdm.Core;

namespace Wdm.Desktop;

public sealed partial class DictionaryWorkspace
{
    private Storage.CleanupPlan? cleanup;
    private string cleanupToken="";
    private int lastPlanRequest;

    private async Task ManageDataAsync(int id,Request request)
    {
        if(id==0)return;
        try{
            var store=storage;
            if(request.op=="dataFolder"){
                // 浏览器只传固定目录类别，不接受路径或程序名。
                var folder=request.scope switch{
                    "profile"=>profile,
                    "backups"=>store.BackupPath,
                    "webview"=>Path.Combine(profile,"WebView2"),
                    _=>throw new InvalidOperationException("未知的本机数据目录。")
                };
                if(!Directory.Exists(folder))throw new IOException("该目录尚未生成。");
#if !UI_TEST
                Process.Start(new ProcessStartInfo(folder){UseShellExecute=true,Verb="open"})?.Dispose();
#endif
                PostJson(new {id,data=true});
                return;
            }
            if(saving||loading||request.revision!=revision)throw new InvalidOperationException("词库已变化，请重新核对备份。");
            if(request.op=="pickLocation"){
                if(Location==null)throw new InvalidOperationException("此窗口的数据位置由宿主指定。");
                var existing=request.scope=="existing";
                var path=await PickFolder(existing?"选择已有的 WDM 个人数据目录":"选择独立的空文件夹存放 WDM 个人数据",profile,!existing);
                if(!closing)PostJson(new {id,data=path});
                return;
            }
            if(request.op=="inspectLocation"){
                var location=Location??throw new InvalidOperationException("此窗口的数据位置由宿主指定。");
                var item=await Task.Run(()=>location.InspectExisting(request.query));
                PostJson(new {id,data=item});
                return;
            }
            if(request.op=="location"){
                if(Location==null)throw new InvalidOperationException("此窗口的数据位置由宿主指定。");
                var location=Location;
                if(request.scope=="existing"){
                    saving=true;
                    try{await Task.Run(()=>location.Attach(request.query,request.token));}
                    finally{saving=false;}
                }else location.Schedule(request.query);
                PostJson(new {id,data=new {path=location.Pending,attaching=location.Attaching}});
                return;
            }
            if(request.op=="storageInfo"){await StorageInfo(id,request,store);return;}
            if(request.op=="clearCache"){
                saving=true;
                try{await ClearWebCache();PostJson(new {id,data=true});}
                finally{saving=false;}
                return;
            }
            if(request.op=="backupPlan"){
                int serial=++lastPlanRequest;
                cleanup=null;
                var plan=await Task.Run(()=>store.PlanCleanup(request.scope,request.keep,request.selected));
                if(serial!=lastPlanRequest||storage!=store||request.revision!=revision)
                    throw new InvalidOperationException("请重新核对清理范围。");
                cleanup=plan;
                cleanupToken=Guid.NewGuid().ToString("N");
                PostJson(new {id,data=new {plan,token=cleanupToken,user}});
                return;
            }
            var confirmed=cleanup;
            if(confirmed==null||request.token!=cleanupToken)throw new InvalidOperationException("清理范围有变化，请重新确认。");
            cleanup=null;
            saving=loading=true;
            try{
                await Task.Run(()=>store.ClearBackups(confirmed));
                PostJson(new {id,data=true});
            }finally{saving=loading=false;}
        }catch(Exception ex){PostJson(new {id,error=ex.Message});}
    }
}
