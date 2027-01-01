using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Wdm.Core;

public sealed partial class Storage
{
    public string BackupPath=>root;

    internal sealed record BackupItem(string Id,string Domain,string Title,long Bytes,string Stamp,string[] Files);
    public sealed class CleanupPlan
    {
        internal Storage Owner=null!;
        internal string Scope="",Selected="";
        internal int Keep;
        internal BackupItem[] Items=Array.Empty<BackupItem>();
        internal string Mode="";
        public string fingerprint=>Hash(System.Text.Encoding.UTF8.GetBytes(string.Join("|",Items.Select(i=>i.Id+i.Stamp))));
        public int total {get;internal set;}
        public long bytes {get;internal set;}
        public int skipped {get;internal set;}
        public int matching {get;internal set;}
        public long matchingBytes {get;internal set;}
        public int phraseCount {get;internal set;}
        public long phraseBytes {get;internal set;}
        public int count=>Items.Length;
        public long freed=>Items.Sum(i=>i.Bytes);
        public int phrases=>Items.Count(i=>i.Domain=="phrases");
        public string title=>Scope=="single"&&count==1?Items[0].Title:"";
    }

    private static bool Redirected(string path)=>(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;
    private void CheckBackupRoot()
    {
        var parent=Directory.GetParent(root)!;
        foreach(var dir in new[]{parent.Parent!.FullName,parent.FullName,root})
            if(Directory.Exists(dir)&&Redirected(dir))throw new IOException("备份目录包含重定向，已停止操作。");
    }
    // 只接受 WDM 生成的完整记录。清理从不使用清单中指向真实词库的 path。
    private BackupItem? InspectBackup(string dir)
    {
        var id=Path.GetFileName(dir);
        if(!Regex.IsMatch(id,@"\A[0-9]{19}-[a-f0-9]{8}\z")||Redirected(dir))return null;
        var manifest=Path.Combine(dir,"backup.json");
        if(!File.Exists(manifest)||Redirected(manifest))return null;
        var backup=ReadBackup(dir);
        if(backup==null||string.IsNullOrEmpty(backup.domain)||string.IsNullOrWhiteSpace(backup.title))return null;
        var files=new List<string>();
        for(int i=0;i<backup.files.Count;i++){
            var entry=backup.files[i];
            if(!ValidDigest(entry.before)||!ValidDigest(entry.after)||entry.before=="-"&&entry.after=="-")return null;
            if(entry.before!="-")files.Add(i+".bak");
        }
        if(backup.noteHash!=null){
            if(backup.noteHash.Length!=64||!ValidDigest(backup.noteHash))return null;
            files.Add("notes.bak");
        }
        files.Add("backup.json");
        var actual=Directory.GetFileSystemEntries(dir);
        if(actual.Length!=files.Count||!new HashSet<string>(actual.Select(Path.GetFileName),StringComparer.Ordinal).SetEquals(files))return null;
        var stamps=new List<string>{Hash(File.ReadAllBytes(manifest))};
        long bytes=0;
        foreach(string file in files){
            var info=new FileInfo(Path.Combine(dir,file));
            if(!info.Exists||(info.Attributes&(FileAttributes.ReparsePoint|FileAttributes.ReadOnly|FileAttributes.Directory))!=0)return null;
            if(file=="notes.bak"&&Hash(File.ReadAllBytes(info.FullName))!=backup.noteHash)return null;
            bytes+=info.Length;
            stamps.Add(info.Length+"-"+info.LastWriteTimeUtc.Ticks);
        }
        return new BackupItem(id,backup.domain,backup.title,bytes,string.Join("/",stamps),files.ToArray());
    }
    private static bool ValidDigest(string value)=>value=="-"||value!=null&&Regex.IsMatch(value,@"\A[A-F0-9]{64}\z");

    public CleanupPlan PlanCleanup(string scope,int keep,string selected="")
    {
        if(scope is not ("current" or "phrases" or "all" or "single")||keep is not (0 or 10 or 30 or 50)||
           scope=="single"&&(string.IsNullOrEmpty(selected)||keep!=0))throw new ArgumentException("请选择清理范围和保留数量。");
        return SelectBackups(scope,keep,selected,"");
    }

    public CleanupPlan PlanRetention(string mode,int limit)
    {
        if(mode is not ("mb" or "records" or "forever")||limit<1)throw new ArgumentException("备份上限必须是正整数。");
        return SelectBackups("all",limit,"",mode);
    }
    private CleanupPlan SelectBackups(string scope,int keep,string selected,string mode)
    {
        var plan=new CleanupPlan{Owner=this,Scope=scope,Keep=keep,Selected=selected,Mode=mode};
        CheckBackupRoot();
        if(!Directory.Exists(root))return plan;
        var candidates=new List<BackupItem>();
        foreach(string folder in BackupFolders()){
            BackupItem? item;
            try{item=InspectBackup(folder);}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){item=null;}
            if(item==null){plan.skipped++;continue;}
            plan.total++;
            plan.bytes+=item.Bytes;
            if(item.Domain=="phrases"){plan.phraseCount++;plan.phraseBytes+=item.Bytes;}
            if(scope switch{
                "current"=>item.Domain==domain,
                "phrases"=>item.Domain=="phrases",
                "single"=>item.Id==selected&&(item.Domain==domain||item.Domain=="phrases"),
                _=>true
            })candidates.Add(item);
        }
        plan.matching=candidates.Count;
        plan.matchingBytes=candidates.Sum(i=>i.Bytes);
        // 全部方案也分别保留最近的记录，低频使用的词库不会被其他方案挤掉。
        if(mode==""){
            plan.Items=candidates.GroupBy(i=>i.Domain).SelectMany(group=>group.Skip(keep)).Reverse().ToArray();
        }else if(mode!="forever"){
            // 自动清理仅移除最早的完整操作，单次快照再大也要能撤销刚完成的操作。
            int retained=candidates.Count;
            long size=plan.bytes;
            while(retained>1&&(mode=="records"?retained>keep:size>keep*1048576L))
                size-=candidates[--retained].Bytes;
            plan.Items=candidates.Skip(retained).Reverse().ToArray();
        }
        return plan;
    }
    public void ClearBackups(CleanupPlan plan)
    {
        if(plan.Owner!=this||plan.count==0)throw new InvalidOperationException("没有可以清理的备份。");
        using var mutex=new Mutex(false,@"Local\WdmEdit-"+key);
        try{if(!mutex.WaitOne(0))throw new InvalidOperationException("另一个 WDM 正在保存，请稍后再试。");}
        catch(AbandonedMutexException){}
        try{
            var current=SelectBackups(plan.Scope,plan.Keep,plan.Selected,plan.Mode);
            if(!current.Items.Select(i=>(i.Id,i.Stamp)).SequenceEqual(plan.Items.Select(i=>(i.Id,i.Stamp))))
                throw new InvalidOperationException("备份已变化，请重新核对清理范围。");
            int done=0;
            try{
                foreach(var item in current.Items){
                    CheckBackupRoot();
                    var dir=Path.Combine(root,item.Id);
                    if(InspectBackup(dir)?.Stamp!=item.Stamp)throw new IOException("备份已变化。");
                    // 只删除已经逐一核验的文件，保留任何外来文件和子目录。
                    foreach(string name in item.Files)File.Delete(Path.Combine(dir,name));
                    Directory.Delete(dir,false);
                    done++;
                }
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
                throw new InvalidOperationException($"已清理 {done} 条，剩余记录未能全部清理，请检查文件占用和权限。",ex);
            }
        }finally{mutex.ReleaseMutex();}
    }
}
