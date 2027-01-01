using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Wdm.Core;

namespace Wdm.Desktop;

public sealed partial class DictionaryWorkspace
{
    internal string RootsFile=>Path.Combine(profile,"roots.txt");
    internal string InterfaceFile=>Path.Combine(profile,"appearance.json");
    private string defaultInstall="", defaultUser="";
    public string? DefaultInstallation {get;set;}
    public string? DefaultUserDirectory {get;set;}
    public bool UseHostPaths {get;set;}
    private string? currentRoots;
    private static string ReadOptions(string file)=>PreferenceFile.Read(file)??"{}";
    internal static void WritePreference(string file,string text)=>PreferenceFile.Write(file,text);

    private void StartPaths()
    {
        Directory.CreateDirectory(profile);
        if(UseHostPaths){
            // 宿主统一管理路径，不读取、覆盖或删除旧版本留在个人目录里的路径。
            install=defaultInstall=RootOr(DefaultInstallation,"");
            user=defaultUser=RootOr(DefaultUserDirectory,"");
            if(install==""||user=="")throw new InvalidDataException("请在主窗口的常规设置中核对清风路径。");
        }else ReadStandalonePaths();
        // 预加载与首次进入可能相隔很久，嵌入时到首次读取再检测清风版本和可用方案。
        if(!awaitingFirstUse){
            startupVersion=InstalledVersion(install);
            if(WindVersion.Supports(startupVersion)){LoadDomains();ApplyStartup();}
        }
        storage=new Storage(user,profile,domains.StoreId);
#if UI_TEST
        if(!File.Exists(storage.SettingsFile))File.WriteAllText(storage.SettingsFile,json.Serialize(new {categories=new System.Collections.Generic.Dictionary<string,string>{
            {"sub/文学补充.dict.yaml","imported"},{"sub/旧稿.dict.yaml","personal"}}}));
#endif
    }

    private void ReadStandalonePaths()
    {
#if UI_TEST
        defaultInstall=defaultUser=MakeFixture();
#else
        var file=Path.Combine(home,"wdm.paths");
#if LOCAL_PATHS
        // 只有开发脚本构建的固定预览入口可以读取源码根目录。路径不编入程序或复制到输出。
        if(!File.Exists(file)){
            var project=Path.GetFullPath(Path.Combine(home,@"..\..\..\..\.."));
            var preview=Path.Combine(project,@"src\Desktop\bin\Release\net48");
            if(home.TrimEnd('\\').Equals(preview,StringComparison.OrdinalIgnoreCase)&&
                File.Exists(Path.Combine(project,@"src\Desktop\Wdm.Desktop.csproj")))
                file=Path.Combine(project,"wdm.paths");
        }
#endif
        var roots=File.Exists(file)?File.ReadAllLines(file):Array.Empty<string>();
        defaultInstall=RootOr(roots.ElementAtOrDefault(0),DefaultInstallation??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindInput"));
        defaultUser=RootOr(roots.ElementAtOrDefault(1),DefaultUserDirectory??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"WindInput"));
#endif
        currentRoots=PreferenceFile.Read(RootsFile);
        var saved=(currentRoots??"").Split(new[]{"\r\n","\n","\r"},StringSplitOptions.None);
        install=RootOr(saved.ElementAtOrDefault(0),defaultInstall);
        user=RootOr(saved.ElementAtOrDefault(1),defaultUser);
    }
#if UI_TEST
    internal string TestVersion=WindVersion.Minimum;
    private string InstalledVersion(string root)=>TestVersion;
#else
    private static string InstalledVersion(string root)=>WindVersion.Detect(root);
#endif
    private string? startupVersion;
    private bool blocked;
    private bool CheckVersion(bool forSave=false)
    {
        var version=startupVersion??InstalledVersion(install);
        startupVersion=null;
        if(WindVersion.Supports(version))return true;
        // 保存失败时保留编辑器与当前快照。重新检测并载入目录会丢弃尚未提交的内容。
        if(forSave){
            PostJson(new {saveError=WindVersion.Notice(version)+" 本次未保存，请确认清风版本后重试。"});
            return false;
        }
        blocked=true;
        search?.Cancel(); detail?.Cancel(); analysis?.Cancel();
        catalog=null;
        PostJson(new {incompatible=WindVersion.Notice(version),install,user});
        return false;
    }

    private static Pronunciation MakePronunciation(string root,Catalog data)
    {
#if UI_TEST
        return new Pronunciation(root,null,data);
#else
        return new Pronunciation(root,word=>new WindEdit(root).Encode(word,data.Scheme),data);
#endif
    }
    private static string RootOr(string? path,string fallback)
    {
        var raw=path?.Trim().Trim('"').Trim()??"";
        if(raw.Length<3||raw[1]!=':'||!char.IsLetter(raw[0])||(raw[2]!='\\'&&raw[2]!='/'))return fallback;
        try
        {
            var full=Path.GetFullPath(raw).TrimEnd('\\');
            return full.Length>2?full:full+"\\";
        }
        catch(Exception e) when(e is IOException or ArgumentException or NotSupportedException){return fallback;}
    }
    private bool pickingFolder;
    private async Task<string> PickFolder(string description,string selected,bool allowNew)
    {
        if(pickingFolder)return "";
        pickingFolder=true;
        try{
            // 先退出 WebMessageReceived 的回调栈，再打开 WinForms 模态窗口。
            await Task.Yield();
            if(closing||View.IsDisposed)return "";
            using var dialog=new FolderBrowserDialog{
                Description=description,SelectedPath=selected,ShowNewFolderButton=allowNew
            };
            return dialog.ShowDialog(View.FindForm())==DialogResult.OK?dialog.SelectedPath:"";
        }finally{pickingFolder=false;}
    }
    private async Task BrowsePath(Request request)
    {
        if(UseHostPaths){PostJson(new {pathError="请在主窗口的常规设置中修改清风路径。"});return;}
        try{
            string description=request.scope=="install"?"选择清风安装目录（包含 data\\schemas）":"选择清风用户数据目录（包含 data）";
            var path=await PickFolder(description,RootOr(request.query,""),false);
            if(!closing&&path!="")PostJson(new {folder=request.scope,path});
        }catch(Exception ex){PostJson(new {pathError=ex.Message});}
    }

    private async Task ChangeRoots(Request request)
    {
        if(loading||saving){PostJson(new {pathError="正在读写词库，请稍后再试。"});return;}
        if(UseHostPaths&&(!blocked||request.install!=install||request.user!=user)){
            PostJson(new {pathError="请在主窗口的常规设置中修改清风路径。"});
            return;
        }
        loading=true;
        try
        {
            string nextInstall=RootOr(request.install,""),nextUser=RootOr(request.user,"");
            var version=nextInstall==""?"":InstalledVersion(nextInstall);
            if(!WindVersion.Supports(version))throw new InvalidDataException(WindVersion.Notice(version));
            if(nextInstall=="" || !Directory.Exists(Path.Combine(nextInstall,"data","schemas")))
                throw new InvalidDataException(@"清风安装目录无效，请选择包含受支持方案的 data\schemas 所在的安装目录。");
            if(nextUser=="" || !Directory.Exists(Path.Combine(nextUser,"data")))
                throw new InvalidDataException("用户数据目录无效，请选择清风用户数据目录。");
            var text=PreferenceFile.Read(DomainsFile);
            var state=ResolveDomains(nextInstall,nextUser,ReadDomains(text));
            if(state.all.Length==0)throw new InvalidDataException("未找到支持的词库方案。");
            if(!File.Exists(Path.Combine(nextUser,"config.toml"))&&!state.all.Any(d=>Directory.Exists(Path.Combine(nextUser,"data",d.id))))
                throw new InvalidDataException("用户数据目录无效，请选择清风用户数据目录。");
            var next=await Task.Run(()=>LoadSelection(nextInstall,nextUser,state));
            if(closing)return;
            var store=new Storage(nextUser,profile,state.StoreId);
            var options=store.ReadBookOptions();
            next.Configure(options);
            var protect=await ShouldPreserveBackups(store);
            await memoryWrites;
            if(closing)return;
            if(!UseHostPaths){
                var nextRoots=nextInstall==defaultInstall&&nextUser==defaultUser?null:nextInstall+Environment.NewLine+nextUser;
                PreferenceFile.Update(RootsFile,currentRoots,nextRoots);
                currentRoots=nextRoots;
            }
            currentDomains=text;
            search?.Cancel(); detail?.Cancel(); analysis?.Cancel(); relations=null;
            blocked=false;
            install=nextInstall; user=nextUser; storage=store; domains=state; preserveExisting=protect;
            Publish(next,UseHostPaths?"已重新载入词库。":"已切换词库位置。",true,options);
        }
        catch(Exception ex){ PostJson(new {pathError=ex.GetBaseException().Message}); }
        finally { loading=false; }
    }
}
