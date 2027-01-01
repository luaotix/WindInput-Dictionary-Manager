using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Wdm.Core;

public sealed class BackupFile
{
    public string path {get;set;}="";
    public string before {get;set;}="";
    public string after {get;set;}="";
    public string systemHash {get;set;}="";
}

public sealed class Backup
{
    public string domain {get;set;}="";
    public string id {get;set;}="";
    public string title {get;set;}="";
    public SubBackup? library {get;set;}
    public string? noteHash {get;set;}
    public List<BackupFile> files {get;set;}=new();
}

public sealed partial class Storage
{
    private readonly string root,key,userRoot;
    public string SettingsKey=>key;
    private readonly JavaScriptSerializer json=new();
    // “-”只表示操作前后文件不存在，与真实的空文件摘要区分。
    private static string Hash(byte[]? bytes)
    {
        if(bytes==null)return "-";
        using var sha=SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
    }

    private readonly string domain;
    public static string PathKey(string path)=>
        Hash(Encoding.UTF8.GetBytes(Path.GetFullPath(path).TrimEnd('\\').ToUpperInvariant())).Substring(0,24);
    public Storage(string user,string profile,string scheme="pinyin")
    {
        domain=DictionaryDomain.CheckId(scheme);
        userRoot=Path.GetFullPath(user);
        key=PathKey(user);
        SettingsFile=Path.Combine(profile,key+(domain=="pinyin"?"":"-"+domain)+".json");
        root=Path.Combine(profile,"Backups",key);
    }
    private Backup? ReadBackup(string dir)
    {
        var file=Path.Combine(dir,"backup.json");
        try{
            if(Redirected(dir)||!File.Exists(file)||Redirected(file))return null;
            var backup=json.Deserialize<Backup>(File.ReadAllText(file));
            if(backup==null||backup.id!=Path.GetFileName(dir)||backup.files==null||backup.files.Count==0||
                backup.files.Any(f=>f==null||string.IsNullOrEmpty(f.path)))return null;
            if(backup.domain=="")backup.domain=backup.files.All(f=>Path.GetFileName(f.path)=="phrases.dict.yaml" &&
                Path.GetFileName(Path.GetDirectoryName(f.path))=="data")?"phrases":"pinyin";
            return backup;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or FormatException or OverflowException){return null;}
    }
    public Backup[] History()
    {
        CheckBackupRoot();
        if(!Directory.Exists(root))return Array.Empty<Backup>();
        return BackupFolders().Select(ReadBackup).Where(b=>b!=null&&(b.domain==domain||b.domain=="phrases")).Cast<Backup>().ToArray();
    }
    private IEnumerable<string> BackupFolders()=>Directory.GetDirectories(root)
        .Where(p=>!Redirected(p))
        .OrderByDescending(p=>File.GetLastWriteTimeUtc(Path.Combine(p,"backup.json"))).ThenByDescending(p=>p);
    private byte[] ReadOriginal(string id,int index)
    {
        var file=Path.Combine(root,id,index+".bak");
        if(!LocalFolder(file,root)||Redirected(file))throw new IOException("备份文件包含重定向，已停止恢复。");
        return File.ReadAllBytes(file);
    }
    private List<Alteration> Restore(Catalog catalog,string id,out SubBackup? previous,out NoteDelta[] notes)
    {
        var backup=History().SingleOrDefault(b=>b.id==id) ?? throw new InvalidDataException("找不到所选备份。");
        previous=backup.library;
        notes=ReadNoteBackup(backup);
        if(previous!=null)return RestoreSub(catalog,backup,previous);
        var plan=new List<Alteration>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<backup.files.Count;i++)
        {
            var f=backup.files[i];
            if(!string.IsNullOrEmpty(f.systemHash)){
                if(backup.files.Count!=1||backup.domain!=domain||(f.before=="-")==(f.after=="-"))
                    throw new InvalidDataException("覆盖备份的记录无效。");
                var target=catalog.OverrideFile(f.path);
                if(target.Pair!.BuiltInHash!=f.systemHash)throw new InvalidOperationException("内置词库已更新，请重新检查，避免覆盖新版。");
                var hash=Hash(target.Original);
                if(hash==f.before)continue;
                if(hash!=f.after)throw new InvalidOperationException("用户覆盖文件已经变化，已停止恢复。");
                var copy=f.before=="-"?null:ReadOriginal(id,i);
                if(Hash(copy)!=f.before)throw new InvalidDataException("备份内容校验失败。");
                plan.Add(new Alteration(target,copy));
                continue;
            }
            var b=catalog.FindBook(f.path)??(backup.domain=="phrases"?catalog.RecoverablePhraseFile(f.path):null);
            if (b?.locked==true) throw new InvalidOperationException($"「{b.name}」已设为只读，请先在词库管理中解除保护。");
            if (b==null || (!b.editable&&!b.canManageTemp&&!b.canManageRecords) || b.pendingCreation || !seen.Add(b.PathName) || b.domain!=backup.domain) throw new InvalidOperationException("备份涉及的词库已移走或不可编辑。");
            if((f.before=="-"||f.after=="-")&&b.origin is not ("phraseLib" or "phraseRegistry"))
                throw new InvalidDataException("该备份不能改变文件的存在状态。");
            var current=Hash(b.Original);
            if (current==f.before) continue;
            if (current!=f.after) throw new InvalidOperationException($"「{b.name}」后来又发生了变化。请先恢复更新的记录，避免覆盖其他修改。");
            var bytes=f.before=="-"?null:ReadOriginal(id,i);
            if(bytes!=null && b.origin=="phraseLib" && Catalog.ReadPhraseRows(new Book(-1,b.name,"phrase",b.PathName,null),bytes,true)!=0)
                throw new InvalidDataException("备份中的短语分库格式异常。");
            if(bytes!=null && b.canManageTemp)Catalog.ValidateTempBackup(b,bytes);
            if(bytes!=null && b.canManageRecords)Catalog.ValidateRecords(b,bytes);
            if (Hash(bytes)!=f.before) throw new InvalidDataException("备份内容校验失败。");
            plan.Add(new Alteration(b,bytes));
        }
        return plan;
    }

    private static void WriteNew(string path,byte[] content)
    {
        using (var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            file.Write(content,0,content.Length);
            file.Flush(true);
        }
        if (!File.ReadAllBytes(path).SequenceEqual(content)) throw new IOException("文件写入校验失败。");
    }
    private void BackupAll(List<Alteration> changes,string description,SubBackup? operation,List<NoteDelta> notes)
    {
        CheckBackupRoot();
        var now=DateTime.Now;
        var backup=new Backup {
            domain=changes[0].Book.domain,library=operation,
            id=now.ToUniversalTime().Ticks.ToString("D19")+"-"+Guid.NewGuid().ToString("N").Substring(0,8),
            title=now.ToString("MM-dd HH:mm:ss")+"  ·  "+description
        };
        var dir=Directory.CreateDirectory(Path.Combine(root,backup.id)).FullName;
        foreach (var change in changes.Where(a=>a.Book.origin!="bookLayout"))
        {
            if(change.Before!=null)WriteNew(Path.Combine(dir,backup.files.Count+".bak"),change.Before);
            backup.files.Add(new BackupFile{path=change.Book.PathName,before=Hash(change.Before),after=Hash(change.After),systemHash=change.Book.Pair?.BuiltInHash??""});
        }
        if(notes.Count>0){
            var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(notes);
            WriteNew(Path.Combine(dir,"notes.bak"),bytes);
            backup.noteHash=Hash(bytes);
        }
        WriteNew(Path.Combine(dir,"backup.json"),Encoding.UTF8.GetBytes(json.Serialize(backup)));
    }
    internal static void Verify(string path,byte[]? expected)
    {
        if(expected==null){
            if(File.Exists(path)||Directory.Exists(path))throw new IOException(Path.GetFileName(path)+" 已出现，请刷新后重试。");
            return;
        }
        if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0 || !File.ReadAllBytes(path).SequenceEqual(expected))
            throw new IOException(Path.GetFileName(path)+" 已被其他程序改动，请刷新后重新选择。");
    }
    private static void Replace(string path,byte[]? expected,byte[]? bytes)
    {
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        var previous=temp+".old";
        try
        {
            if(bytes==null){
                Verify(path,expected);
                File.Move(path,previous);
                try{
                    Verify(previous,expected);
                    File.Delete(previous);
                }catch{
                    if(!File.Exists(path))File.Move(previous,path);
                    throw;
                }
                return;
            }
            WriteNew(temp,bytes);
            Verify(path,expected);
            if(expected==null){File.Move(temp,path);return;}
            File.Replace(temp,path,previous);
            if (!File.ReadAllBytes(previous).SequenceEqual(expected))
            {
                try{
                    Verify(path,bytes);
                    File.Replace(previous,path,null);
                }catch(Exception conflict){
                    // previous 可能是唯一一份外部写入的内容，不能作为普通临时文件清除。
                    throw new IOException("并发修改后无法安全恢复，请检查当前文件及保留的原件 "+previous,conflict);
                }
                throw new IOException("写入时检测到并发修改，已放弃替换。");
            }
            // 原件已经单独校验、备份。清除临时文件失败不能改变替换结果。
            try { File.Delete(previous); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    // 文件本身可能是普通文件，但父目录已被替换为指向其他位置的连接。
    internal static bool LocalFolder(string file,string boundary)
    {
        var root=Path.GetFullPath(boundary).TrimEnd('\\');
        for(var dir=new FileInfo(file).Directory;dir!=null;dir=dir.Parent){
            if(dir.Exists&&(dir.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            if(string.Equals(dir.FullName.TrimEnd('\\'),root,StringComparison.OrdinalIgnoreCase))return true;
        }
        return false;
    }
    private void CheckLocation(Book book)
    {
        var boundary=book.origin is "bookLayout" or "entryNotes"?Path.GetDirectoryName(SettingsFile)!:userRoot;
        if(!LocalFolder(book.PathName,boundary))throw new IOException("文件不在原目录或目录含重定向，已停止写入。");
    }
    internal void Commit(IEnumerable<Alteration> changes)
    {
        var applied=new Stack<Alteration>();
        try
        {
            foreach (var item in changes)
            {
                CheckLocation(item.Book);
                Replace(item.Book.PathName,item.DiskBefore,item.After);
                applied.Push(item);
                Verify(item.Book.PathName,item.After);
            }
        }
        catch (Exception e)
        {
            var failed=new List<string>();
            foreach(var item in applied)
            {
                try {
                    CheckLocation(item.Book);
                    Replace(item.Book.PathName,item.After,item.DiskBefore);
                    Verify(item.Book.PathName,item.DiskBefore);
                }
                catch { failed.Add(item.Book.name); }
            }
            if (failed.Count!=0) throw new IOException("部分词库未能自动回退，请检查保存记录和备份。"+string.Join("、",failed)+" "+e.Message);
            throw;
        }
    }

    public string Save(Catalog catalog,Change c,WindEdit? wind=null)
    {
        if(catalog.Scheme!=domain||!string.Equals(catalog.UserRoot.TrimEnd('\\'),userRoot.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("词库方案已切换，请重新选择。");
        using var mutex=new Mutex(false,@"Local\WdmEdit-"+key);
        try { if (!mutex.WaitOne(0)) throw new InvalidOperationException("另一个 WDM 正在保存。"); }
        catch(AbandonedMutexException) { }
        try
        {
            string description=c.action switch {
                "addAdjustment"=>"新增候选调整","editAdjustment"=>"编辑候选调整",
                "deleteRecords"=>"删除","clearRecords"=>"清空","editRecords"=>"编辑文件","importRecords"=>"导入",
                "transferTemp"=>"转移临时词条","deleteTemp"=>"删除临时词条",
                "add"=>"新增词条", "edit"=>"编辑词条", "weight"=>"修改权重", "move"=>"跨库移动",
                "createBook"=>"新建用户分库", "renameBook"=>"重命名用户分库", "deleteBook"=>"删除用户分库", "bookSettings"=>"修改词库开关",
                "createLibrary"=>"新建短语分库", "deleteLibrary"=>"删除短语分库", "renameLibrary"=>"重命名短语分库",
                "phraseSettings"=>"修改短语开关或方案范围", "systemEnabled"=>"修改系统短语状态", "systemReset"=>"还原系统短语",
                "phraseEnabled"=>c.enabled?"启用短语":"停用短语",
                "useBuiltIn"=>"恢复使用内置词库", "delete"=>"删除词条", "restore"=>"恢复备份", _=>throw new InvalidOperationException("未知操作。")
            };
            bool manage=Catalog.Management(c.action);
            bool ordinary=c.action is "createBook" or "renameBook" or "deleteBook" or "bookSettings";
            bool records=c.action is "addAdjustment" or "editAdjustment" or "deleteRecords" or "clearRecords" or "editRecords" or "importRecords";
            SubBackup? operation=null,previous=null;
            var restoredNotes=Array.Empty<NoteDelta>();
            if(catalog.PhraseFolder!="" && manage)Catalog.CheckPhraseFolder(catalog.PhraseFolder);
            List<Alteration> plan;
            if(c.action=="useBuiltIn")plan=new(){new(catalog.OverrideTarget(c.target),null)};
            else if(c.action=="restore")plan=Restore(catalog,c.backup,out previous,out restoredNotes);
            else if(ordinary)plan=catalog.ManageSub(c,out operation);
            else if(manage)plan=catalog.Manage(c);
            else if(records){
                plan=catalog.PlanRecords(c);
                var table=plan.Single().Book;
                if(c.action=="deleteRecords"&&table.group=="shadow")description="撤销";
                if(c.action.EndsWith("Records"))description=table.name+" · "+description;
                description+=" · "+c.Added+" 条";
            }else plan=Document.Plan(catalog,c);
            if (c.action is not ("restore" or "useBuiltIn")&&!manage&&!ordinary&&!records) description+=" · "+(c.action=="add"?c.Added:c.rows.Length)+" 条";
            bool phraseMove=c.action=="move"&&catalog.Books[c.target].isPhrase;
            if(c.action=="transferTemp"||phraseMove)description+=" → "+catalog.Books[c.target].name;
            foreach(var a in plan)if(a.Book.canManageTemp)Catalog.CheckTempFile(a.Book);
            foreach(var a in plan)if(a.Book.canManageRecords)Catalog.CheckRecordFile(a.Book);
            if (plan.Count==0) throw new InvalidOperationException("内容没有变化，无需保存。");
            // 保存前在与设置相同的互斥锁内重新检查，防止其他窗口已开启保护。
            var policy=BookOptions.Parse(ReadBookOptions());
            if(previous!=null)operation=new SubBackup{from=previous.to,to=previous.from};
            if(operation!=null){
                PrepareSub(catalog,plan,operation,previous,policy);
                description+=" · "+string.Join(" → ",new[]{operation.from,operation.to}.Where(n=>n!="").Distinct());
            }
            foreach(var item in plan)
                if(policy.Protected(item.Book))throw new InvalidOperationException("「"+item.Book.name+"」已设为只读，请刷新词库。");
            if(plan.Any(a=>a.Book.isPhrase)){
                Catalog.CheckPhraseFolder(catalog.PhraseFolder);
                if(!manage && !c.action.StartsWith("system"))description="短语 · "+description;
                if(manage)description+=" · "+(c.action=="createLibrary"?c.name:catalog.Books[c.target].name);
            }
            var systemFile=plan.Count==1&&plan[0].Book.origin=="overrideFile"?plan[0].Book:null;
            if(systemFile!=null)description+=" · "+systemFile.file;
            else if(operation==null&&plan.Any(a=>a.Structure)&&plan.Any(a=>!a.Book.isPhrase))throw new InvalidDataException("备份包含非短语文件。");
            var pending=plan.Select(a=>a.Book).SingleOrDefault(b=>b.pendingCreation);
            foreach(var a in plan){
                CheckLocation(a.Book);
                if(a.Book!=pending)Verify(a.Book.PathName,a.Before);
                else if(File.Exists(a.Book.PathName))throw new IOException("目标词库已经创建，请刷新后重试。");
            }
            bool saved=false,online=false;
            string warning="";
            Exception? error=null;
            try
            {
                online=wind?.Begin(plan)??false;
                if(pending!=null){
                    CheckLocation(pending);
                    if(online){
                        // 清风开启首次编辑会话时会生成正式文件头，保留该文件头再生成修改计划。
                        if(records){
                            Catalog.AcceptEmptyTable(pending);
                            plan=catalog.PlanRecords(c);
                        }else{
                            Catalog.AcceptEmptyMain(pending);
                            plan=Document.Plan(catalog,c);
                        }
                    }else{
                        Directory.CreateDirectory(Path.GetDirectoryName(pending.PathName)!);
                        plan.Single(a=>a.Book==pending).Creating=true;
                    }
                }
                if(operation!=null){
                    catalog.CheckSubFolder();
                    Directory.CreateDirectory(catalog.SubFolder);
                    catalog.Registry.Verify();
                }
                else if(systemFile==null&&plan.Any(a=>a.Structure))Directory.CreateDirectory(catalog.PhraseFolder);
                if(plan.Any(a=>a.Book.isPhrase))Catalog.CheckPhraseFolder(catalog.PhraseFolder);
                foreach(var a in plan) Verify(a.Book.PathName,a.DiskBefore);
                void VerifyCommit(){
                    if(operation!=null){
                        catalog.CheckSubFolder();
                        catalog.Registry.Verify();
                        if(operation.from==operation.to)catalog.SubFile(operation.from,true);
                    }
                    if(systemFile!=null){
                        catalog.CheckOverridePath(systemFile.Pair!);
                        systemFile.Pair!.Verify();
                    }
                    foreach(var a in plan)if(a.Book.canManageTemp)Catalog.CheckTempFile(a.Book);
                    foreach(var a in plan)if(a.Book.canManageRecords)Catalog.CheckRecordFile(a.Book);
                }
                CommitWithNotes(catalog,c,plan,description,operation,restoredNotes,VerifyCommit);
                saved=true;
            }
            catch(Exception ex) { error=ex; }
            finally { if (wind!=null) warning=wind.End(saved); }
            if (error!=null) throw new InvalidOperationException(error.Message+" "+warning,error);
            var summary=phraseMove?$"已移动 {c.rows.Length} 条短语到「{catalog.Books[c.target].name}」。":
                c.action is "phraseEnabled" or "systemEnabled"?(c.enabled?"已启用这条短语。":"已停用这条短语。"):
                c.action=="add"&&(c.Added>1||c.Skipped>0||c.supplementLine!=0)
                ? $"新增 {c.Added} 条"+(c.Skipped>0?$"，跳过重复 {c.Skipped} 条":"")+"。" : "";
            if (warning!="") return summary+"文件已保存。"+warning;
            if(systemFile!=null){
                var result=plan[0].After==null?"已恢复使用内置词库，用户覆盖已备份。":"已还原用户覆盖。";
                return result+(online?"清风已自动刷新。":"下次加载方案时生效。");
            }
            return summary+(online ? "已保存，清风已自动刷新。" : "已保存到本地。未连接清风，下次加载词库时生效。");
        }
        finally { mutex.ReleaseMutex(); }
    }
}
