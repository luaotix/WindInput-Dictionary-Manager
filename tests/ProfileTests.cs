using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Wdm.Core;

static partial class Tests
{
    static void ProfileAdoption(string root)
    {
        var app=Directory.CreateDirectory(Path.Combine(root,"WDM")).FullName;
        string defaultDir=Path.Combine(app,"Data"),old=Path.Combine(root,"legacy"),pointer=Path.Combine(app,"data-location.json");
        ProfileLocation Open()=>new ProfileLocation(app,old);
        void Reject(Action action){
            try{action();}catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException){return;}
            throw new Exception("无效的接管操作未被拦截");
        }
        var state=Open();
        state.PrepareForStartup();
        bool Portable()=>File.Exists(pointer)&&!File.ReadAllText(pointer).Contains(app)&&Open().Active==defaultDir;
        Check(state.Active==defaultDir&&ProfileFormat.CheckVersion(defaultDir)==1&&Portable(),"默认便携模式");
        string moved=app+"移动后";
        Directory.Move(app,moved);
        var relocated=new ProfileLocation(moved,old);
        Check(relocated.Active==Path.Combine(moved,"Data"),"移动整个便携目录");
        Directory.Move(moved,app);
        Directory.Move(defaultDir,defaultDir+"离线");
        Reject(()=>Open());
        Directory.Move(defaultDir+"离线",defaultDir);
        var folder=Directory.CreateDirectory(Path.Combine(root,"已有")).FullName;
        Reject(()=>state.InspectExisting(folder));
        Save(folder,"other.txt","无关数据");
        Save(folder,"appearance.json","{}");
        Reject(()=>state.InspectExisting(folder));
        Reject(()=>state.InspectExisting(defaultDir));
        Reject(()=>state.InspectExisting(app));
        Reject(()=>state.InspectExisting(Path.Combine(defaultDir,"Backups")));
        Save(folder,"appearance.json","{\"uiTheme\":\"green\",\"unknown\":17}");
        Save(folder,"roots.txt","E:\\Example\nE:\\Data");
        Save(folder,"WebView2/Cache","不备份");
        var backup=Path.Combine("Backups","123456789012345678901234","202603");
        Save(folder,Path.Combine(backup,"backup.json"),"{\"id\":\"202603\",\"domain\":\"pinyin\",\"files\":[{\"path\":\"x\"}]}");
        Save(folder,Path.Combine(backup,"0.bak"),"个人原件");
        var review=state.InspectExisting(folder);
        Check(review.configs==2&&review.backups==1&&review.version==0&&Portable(),"预览只读");
        Save(folder,"roots.txt","E:\\Example\nE:\\Changed");
        Reject(()=>state.Attach(folder,review.fingerprint));
        state.Attach(folder,state.InspectExisting(folder).fingerprint);
        Check(Open().Attaching&&Open().Active==defaultDir&&!File.Exists(Path.Combine(folder,ProfileFormat.Manifest)),"暂存不改变目标");
        state.Schedule("");
        Check(Portable()&&!Open().Attaching,"取消后不固定便携目录");
        state.Attach(folder,state.InspectExisting(folder).fingerprint);
        Save(folder,"roots.txt","E:\\Example\nE:\\Updated");
        state=Open();state.ApplyPending();
        Check(state.Active==defaultDir&&Portable()&&state.Warning!=""&&!Directory.Exists(Path.Combine(folder,"UpgradeBackups")),"重启前目录改变");
        var cfg=Path.Combine(folder,"appearance.json");
        var bytes=File.ReadAllBytes(cfg);
        state.Attach(folder,state.InspectExisting(folder).fingerprint);
        state=Open();state.ApplyPending();
        Check(state.Active==folder&&Open().Active==folder&&state.Pending==""&&ProfileFormat.CheckVersion(folder)==1,"接管已有目录 "+state.Warning);
        var copies=Directory.GetDirectories(Path.Combine(folder,"UpgradeBackups")).Single();
        Check(Directory.GetFiles(copies).Length==2&&bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(copies,"appearance.json")))&&
            File.ReadAllBytes(cfg).SequenceEqual(bytes)&&File.ReadAllText(Path.Combine(folder,backup,"0.bak"))=="个人原件"&&
            !Directory.Exists(Path.Combine(copies,"WebView2"))&&!Directory.Exists(Path.Combine(copies,"Backups")),"升级副本与原件");
        ProfileFormat.Prepare(folder);
        Check(Directory.GetDirectories(Path.Combine(folder,"UpgradeBackups")).Length==1,"同版升级幂等");
        var invalid=Path.Combine(root,"损坏");
        Save(invalid,"schemes.json","{bad");
        Reject(()=>ProfileFormat.Prepare(invalid));
        var future=Path.Combine(root,"未来版");
        Save(future,ProfileFormat.Manifest,"{\"product\":\"WDM\",\"version\":99}");
        Reject(()=>ProfileFormat.Prepare(future));
        Reject(()=>state.InspectExisting(future));
        Check(Directory.GetFileSystemEntries(future).Length==1,"较高版本不得改写");
        var failed=Path.Combine(root,"备份被阻止");
        Save(failed,"appearance.json","{\"defaultWeight\":500}");
        Save(failed,"UpgradeBackups","占位");
        Reject(()=>ProfileFormat.Prepare(failed));
        Check(!File.Exists(Path.Combine(failed,ProfileFormat.Manifest))&&File.ReadAllText(Path.Combine(failed,"appearance.json"))=="{\"defaultWeight\":500}","备份失败回退");
        var replacement=state.InspectExisting(defaultDir);
        var before=File.ReadAllText(pointer);
        Directory.Move(folder,folder+"离线");
        Reject(()=>Open());
        Reject(()=>ProfileLocation.Recover(app,replacement,"过时"));
        ProfileLocation.Recover(app,replacement,before);
        Check(Open().Active==defaultDir&&Portable()&&Directory.GetFiles(app,"*.original").Any(f=>File.ReadAllText(f)==before),"失效定位重选和保留原指针");
        Console.WriteLine("Existing profile review, adoption, format upgrade, rollback and recovery passed.");
    }
    static void ProfileTests(string root)
    {
        string app=Directory.CreateDirectory(Path.Combine(root,"应用")).FullName,old=Path.Combine(root,"旧版"),dest=Path.Combine(root,"新 数据");
        ProfileLocation Open()=>new ProfileLocation(app,old);
        Check(Open().Active==Path.Combine(app,"Data"),"新用户数据目录");
        Save(old,"window.json","{}");
        const string templateJson="""{"templates":[],"defaults":{},"recent":[]}""";
        Save(old,"phrase-templates.json",templateJson);
        Save(old,"WebView2/lock","运行锁");
        Save(old,"Backups/旧记录/0.bak","原件");
        Save(old,"Backups/旧记录/backup.json","{}");
        var settings=Path.Combine(old,"window.json");
        var other=Path.Combine(app,"window.json");
        PreferenceFile.Locked(settings,()=>{
            Task.Run(()=>{
                PreferenceFile.Write(other,"独立窗口");
                try{PreferenceFile.Write(settings,"同一配置");throw new Exception("未拦截同配置并发写入");}
                catch(IOException ex) when(ex.Message.Contains("另一个窗口")){}
            }).GetAwaiter().GetResult();
        });
        Check(File.ReadAllText(other)=="独立窗口"&&File.ReadAllText(settings)=="{}","不同配置间误拦截");
        using(File.Open(settings,FileMode.Open,FileAccess.Read,FileShare.Read)){
            try{PreferenceFile.Write(settings,"新布局");throw new Exception("覆盖占用的偏好文件");}
            catch(IOException){}
        }
        Check(!Directory.EnumerateFiles(old,"*.tmp").Any(),"偏好更新失败残留");
        try{PreferenceFile.Update(settings,"过时布局","新布局");throw new Exception("覆盖其他窗口的设置");}
        catch(IOException ex) when(ex.Message.Contains("已更改")){}
        var state=Open();
        Check(state.Active==old,"识别旧目录");
        foreach(string folder in new[]{"relative",old,Path.Combine(old,"子目录"),root,app+@"\.."}){
            try{state.Schedule(folder);throw new Exception("接受了错误目录");}catch(IOException){}
        }
        state.Schedule("  \""+dest+"\"  ");
        Check(!Directory.Exists(dest)&&Open().Pending==dest,"不在运行中迁移");
        state.Schedule("");
        Check(Open().Pending=="","取消");
        state.Schedule(dest);
        Save(dest,"保护","不可覆盖");
        state=Open();
        state.ApplyPending();
        Check(state.Warning!=""&&state.Active==old&&File.ReadAllText(Path.Combine(dest,"保护"))=="不可覆盖","目标改变，保留原位置");
        dest+="2";
        state.Schedule(dest);
        Save(old,"appearance.json","新偏好");
        var pointer=Path.Combine(app,"data-location.json");
        Directory.CreateDirectory(dest);
        using(File.Open(pointer,FileMode.Open,FileAccess.Read,FileShare.Read)){
            state=Open();
            state.ApplyPending();
            Check(state.Warning!=""&&Open().Active==old&&!Directory.EnumerateFileSystemEntries(dest).Any(),
                "更新定位文件失败后应撤销已复制文件，保留原来的空目录");
        }
        var backup=Path.Combine(old,"Backups/旧记录/0.bak");
        var copy=Path.Combine(dest,"Backups/旧记录/0.bak");
        File.SetLastWriteTimeUtc(backup,DateTime.UtcNow.AddDays(-7));
        File.SetAttributes(backup,FileAttributes.ReadOnly);
        state=Open();
        try{
            state.ApplyPending();
            Check(state.Warning==""&&File.Exists(copy)&&File.GetLastWriteTimeUtc(copy)==File.GetLastWriteTimeUtc(backup)
                &&File.GetAttributes(copy).HasFlag(FileAttributes.ReadOnly)&&File.GetAttributes(backup).HasFlag(FileAttributes.ReadOnly),
                "只读文件迁移及时间戳 "+state.Warning);
        }finally{
            File.SetAttributes(backup,FileAttributes.Normal);
            if(File.Exists(copy))File.SetAttributes(copy,FileAttributes.Normal);
        }
        Check(Open().Active==dest&&Open().Pending==""&&File.ReadAllText(Path.Combine(dest,"appearance.json"))=="新偏好"&&
            File.ReadAllText(ProfileFormat.TemplatePath(dest))==templateJson&&
            File.ReadAllText(Path.Combine(dest,"Backups/旧记录/0.bak"))=="原件"&&!Directory.Exists(Path.Combine(dest,"WebView2"))&&
            File.Exists(Path.Combine(old,"window.json")),"迁移与回退副本");
        Directory.Move(dest,dest+"离线");
        try{Open();throw new Exception("缺失目录时创建了空数据");}catch(IOException){}
        ProfileAdoption(Path.Combine(root,"接管"));
        Console.WriteLine("Profile selection, verified transfer, old data, cancellation and missing target checks passed.");
    }
}
