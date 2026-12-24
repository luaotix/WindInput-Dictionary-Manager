using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace Wdm.Core;

// 定位文件独立于个人数据，切换时源目录一直有效，直至目标的全部文件校验完成。
public sealed class ProfileLocation
{
    private sealed class Pointer
    {
        public string directory {get;set;}="";
        public string pending {get;set;}="";
        public string existing {get;set;}="";
        public bool portable {get;set;}
    }
    private readonly string file;
    private readonly JavaScriptSerializer json=new();
    private string? original;
    private readonly string portable;
    private string existing="";
    public bool Attaching=>existing!="";
    public string Active {get;private set;}
    public string Pending {get;private set;}="";
    public string Warning {get;private set;}="";

    public ProfileLocation(string program,string legacy)
    {
        file=Path.Combine(program,"data-location.json");
        portable=Path.GetFullPath(Path.Combine(program,"Data"));
        ProfileFormat.NoLinks(file);
        original=PreferenceFile.Read(file);
        if(original!=null){
            var state=json.Deserialize<Pointer>(original)??throw new InvalidDataException("无法读取 "+file);
            Active=state.portable?portable:LocalPath(state.directory);
            existing=state.existing??"";
            Pending=state.pending??"";
            if(!Directory.Exists(Active)||!Directory.EnumerateFileSystemEntries(Active).Any())
                throw new IOException("找不到原有 WDM 数据，请检查磁盘和 "+file+" 中的目录。\n"+Active);
        }else{
            Active=Directory.Exists(legacy)&&!Directory.Exists(portable)?legacy:portable;
        }
        Active=LocalPath(Active);
    }

    private static string LocalPath(string path)
    {
        path=path?.Trim().Trim('"').Trim()??"";
        if(string.IsNullOrWhiteSpace(path)||path.Length<4||!char.IsLetter(path[0])||path[1]!=':'||
           path[2]!='\\'&&path[2]!='/'||path.IndexOf(':',2)>=0)throw new IOException("请选择本机磁盘中的独立文件夹。");
        var full=Path.GetFullPath(path).TrimEnd('\\');
        if(full.Length<4)throw new IOException("不能使用磁盘根目录。");
        return full;
    }
    private static void NoLinks(string path)=>ProfileFormat.NoLinks(path);
    private string Independent(string target)
    {
        var dest=LocalPath(target);
        NoLinks(Active);
        NoLinks(dest);
        if((dest+"\\").StartsWith(Active+"\\",StringComparison.OrdinalIgnoreCase)||
           (Active+"\\").StartsWith(dest+"\\",StringComparison.OrdinalIgnoreCase))
            throw new IOException("请选择与当前数据目录互不包含的独立目录。");
        return dest;
    }
    private string Destination(string target)
    {
        var dest=Independent(target);
        if(File.Exists(dest)||Directory.Exists(dest)&&Directory.EnumerateFileSystemEntries(dest).Any())
            throw new IOException("目标目录已有内容，请选择空文件夹。");
        return dest;
    }
    private void Write(string active,string pending,string fingerprint="")
    {
        bool local=active.Equals(portable,StringComparison.OrdinalIgnoreCase);
        var text=json.Serialize(new Pointer{directory=local?"Data":active,pending=pending,existing=fingerprint,portable=local});
        PreferenceFile.Update(file,original,text);
        original=text;
        Active=active;
        Pending=pending;
        existing=fingerprint;
    }

    public ProfileFormat.Review InspectExisting(string target)=>ProfileFormat.Inspect(Independent(target));
    public void Attach(string target,string fingerprint){
        var candidate=InspectExisting(target);
        if(candidate.fingerprint!=fingerprint)throw new IOException("目录内容已变化，请重新检查。");
        Write(Active,candidate.path,candidate.fingerprint);
    }

    // 仅供启动时定位文件失效的交互式恢复使用。确认后仍须复核用户看到的目录和原指针。
    public static void Recover(string program,ProfileFormat.Review candidate,string? original){
        var pointer=Path.Combine(program,"data-location.json");
        NoLinks(pointer);
        PreferenceFile.Locked(pointer,()=>{
            if(PreferenceFile.Read(pointer)!=original)throw new IOException("定位文件已改变，请重新打开 WDM。");
            var dest=LocalPath(candidate.path);
            ProfileFormat.Prepare(dest,candidate.fingerprint);
            if(original!=null)File.Copy(pointer,pointer+"."+Guid.NewGuid().ToString("N")+".original",false);
            bool local=dest.Equals(Path.GetFullPath(Path.Combine(program,"Data")),StringComparison.OrdinalIgnoreCase);
            var next=new JavaScriptSerializer().Serialize(new Pointer{directory=local?"Data":dest,portable=local});
            PreferenceFile.Update(pointer,original,next);
        });
    }
    // 便携目录只记相对位置。下次若只剩定位文件，可以提示找回，避免写出一份空配置。
    public void PrepareForStartup(){
        ProfileFormat.Prepare(Active);
        if(original==null&&Active.Equals(portable,StringComparison.OrdinalIgnoreCase))Write(Active,"");
        ApplyPending();
    }
    public void Schedule(string target)=>Write(Active,target==""?"":Destination(target));

    private static IEnumerable<string> Files(string path)
    {
        foreach(var entry in new DirectoryInfo(path).EnumerateFileSystemInfos()){
            if((entry.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("个人数据中含链接，已停止迁移。");
            if(entry is DirectoryInfo){
                foreach(var file in Files(entry.FullName))yield return file;
            }else yield return entry.FullName;
        }
    }
    private static string Digest(string file)
    {
        using var sha=SHA256.Create();
        using var stream=File.OpenRead(file);
        return Convert.ToBase64String(sha.ComputeHash(stream));
    }
    private static void DeleteCopy(string path)
    {
        NoLinks(Path.GetDirectoryName(path)!);
        var attributes=File.GetAttributes(path);
        if((attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("目标已变成链接。");
        if((attributes&FileAttributes.ReadOnly)!=0)File.SetAttributes(path,attributes&~FileAttributes.ReadOnly);
        try{File.Delete(path);}
        catch{if(File.Exists(path))File.SetAttributes(path,attributes);throw;}
    }
    public void ApplyPending()
    {
        if(Pending=="")return;
        var created=new Stack<(string path,string hash)>();
        var folders=new Stack<string>();
        Warning="";
        try{
            if(Attaching){
                var selected=Independent(Pending);
                if(PreferenceFile.Read(file)!=original)throw new IOException("待切换记录已改变。");
                ProfileFormat.Prepare(selected,existing);
                Write(selected,"");
                return;
            }
            string target=Destination(Pending);
            var source=Active+"\\";
            // WebView2 只承载本地界面，运行数据在新位置重建，不携带正在退出的浏览器锁。
            var content=Directory.EnumerateFileSystemEntries(Active)
                .Where(p=>!Path.GetFileName(p).Equals("WebView2",StringComparison.OrdinalIgnoreCase)).ToArray();
            if(content.Any(p=>(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0))
                throw new IOException("数据目录含有链接。");
            var list=content.SelectMany(p=>Directory.Exists(p)?Files(p):new[]{p}).ToArray();
            if(list.Length==0)throw new IOException("源目录没有可迁移的个人文件。");
            void PrepareFolder(string path){
                NoLinks(path);
                if(Directory.Exists(path))return;
                if(!path.Equals(target,StringComparison.OrdinalIgnoreCase))PrepareFolder(Path.GetDirectoryName(path)!);
                Directory.CreateDirectory(path);
                folders.Push(path);
            }
            foreach(string file in list){
                var copy=Path.Combine(target,file.Substring(source.Length));
                var folder=Path.GetDirectoryName(copy)!;
                PrepareFolder(folder);
                var temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
                var hash=Digest(file);
                try{
                    File.Copy(file,temp,false);
                    // File.Copy 通常已保留时间。只在目标文件系统需要时临时解除副本只读。
                    var stamp=File.GetLastWriteTimeUtc(file);
                    if(File.GetLastWriteTimeUtc(temp)!=stamp){
                        var attrs=File.GetAttributes(temp);
                        File.SetAttributes(temp,attrs&~FileAttributes.ReadOnly);
                        File.SetLastWriteTimeUtc(temp,stamp);
                        File.SetAttributes(temp,attrs);
                    }
                    if(Digest(temp)!=hash)throw new IOException("迁移文件校验失败。");
                    File.Move(temp,copy);
                    created.Push((copy,hash));
                }finally{if(File.Exists(temp))DeleteCopy(temp);}
            }
            foreach(string file in list)
                if(Digest(file)!=Digest(Path.Combine(target,file.Substring(source.Length))))
                    throw new IOException("迁移文件校验失败。");
            Write(target,"");
        }catch(Exception ex){
            Warning=(Attaching?"切换未完成":"迁移未完成")+"，仍使用原目录。"+ex.Message;
            // 不递归删除目标，发生外部改动时保留该文件和所属目录。
            var incomplete=false;
            foreach(var item in created){
                try{
                    NoLinks(Path.GetDirectoryName(item.path)!);
                    if(Digest(item.path)==item.hash)DeleteCopy(item.path);
                    else incomplete=true;
                }catch(Exception){incomplete=true;}
            }
            foreach(var dir in folders){
                try{NoLinks(dir);Directory.Delete(dir,false);}
                catch(Exception){incomplete=true;}
            }
            if(incomplete)Warning+=" 部分副本未能撤回，请核对目标目录。";
            try{Write(Active,"");Warning+=" 请解决问题后重新选择目录。";}
            catch(Exception){Warning+=" 未能取消待切换记录，请在存储管理中核对。";}
        }
    }
}
