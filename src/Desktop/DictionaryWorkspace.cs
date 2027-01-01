using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Wdm.Core;

namespace Wdm.Desktop;

// 一个实例对应一个词库工作区。独立窗口和嵌入宿主均持有 View，窗口按钮、边框和布局由宿主处理。
public sealed partial class DictionaryWorkspace : IDisposable
{
    public WebView2 View {get;}=new() { Dock=DockStyle.Fill };
    public bool Ready {get;private set;}
    public bool Saving => saving;
    public bool SettingsOpen {get;private set;}
    public int SidebarWidth {get;set;}
    public string UiTheme {get;private set;}=WdmInfo.Themes[0];
    public event Action<string>? WindowTheme;
    public event Action<int,string?>? CaptionMask;
    public event Action<bool,bool,string>? CaptionSettings;
    public event Action? CloseRequested;
    public event Action<string>? RendererFailed;

    private readonly string home,profile;
    private MemoryMappedFile? browserSession;
    private string? hostBrowserProfile;
    private bool awaitingFirstUse;
    private string caption=WdmInfo.Name+"　·　"+WdmInfo.Version;
    private int captionDpi,initialSize;
    private bool closing,started,loading,saving,rendererFailed;
    private Dictionary<string,UiPalette>? palettes;
    private readonly string assets;
    internal Dictionary<string,UiPalette> Palettes => palettes??=UiPalette.Read(assets);
    private const string Origin="wdm-local://app", PageUrl=Origin+"/index.html";
    private readonly JavaScriptSerializer json = new() { MaxJsonLength = 16*1024*1024 };
    private int revision;
    private EntryNotes entryNotes=EntryNotes.Empty;
    private CodeNotices codeNotices=CodeNotices.Empty;
    private Storage storage=null!;
    private Pronunciation pronunciation=null!;
    private CancellationTokenSource? analysis;
    private Relations? relations;
    private int relationTicket;
    private string currentOptions="{}";
    private Catalog? catalog;
    private CancellationTokenSource? search, detail;
    private string install="", user="";

    public DictionaryWorkspace(string applicationDirectory,string profileDirectory)
        : this(applicationDirectory,profileDirectory,Path.Combine(applicationDirectory,"desktop")) {}

    public DictionaryWorkspace(string applicationDirectory,string profileDirectory,string assetDirectory)
    {
        assets=assetDirectory.Length==0?"":Path.GetFullPath(assetDirectory);
        home=Path.GetFullPath(applicationDirectory);
        profile=Path.GetFullPath(profileDirectory);
        View.Disposed+=(_,_)=>{
            // 嵌入宿主可能只释放控件。工作区主动关闭时由 Dispose 在控件退出后释放。
            if(closing)return;
            Stop();
            ReleaseBrowserSession();
        };
    }

    public Task InitializeAsync(string? uiTheme=null,int defaultSize=14)=>InitializeAsync(uiTheme,null,defaultSize);

    public async Task InitializeAsync(string? uiTheme,CoreWebView2Environment? hostEnvironment,int defaultSize=14)
    {
        if(closing)throw new ObjectDisposedException(nameof(DictionaryWorkspace));
        if(started)throw new InvalidOperationException("词库工作区已经启动。");
        started=true;
        initialSize=defaultSize==16?16:14;
        ProfileFormat.CheckVersion(profile);
        var saved=LoadInterface();
        awaitingFirstUse=hostEnvironment!=null;
        StartPaths();
        preserveExisting=await ShouldPreserveBackups(storage);
        if(closing)return;
        PresentTheme(uiTheme!=null && Palettes.ContainsKey(uiTheme)?uiTheme:saved);
        if(hostEnvironment!=null){
            // 复用宿主浏览器进程，缓存清理仍限于这份词库配置的独立浏览器配置文件。
            var controller=hostEnvironment.CreateCoreWebView2ControllerOptions();
            controller.ProfileName="WDM-"+Storage.PathKey(profile);
            await View.EnsureCoreWebView2Async(hostEnvironment,controller);
            if(closing)return;
            hostBrowserProfile=View.CoreWebView2.Profile.ProfilePath;
            ConfigureBrowser(hostEnvironment);
            return;
        }
        int requested=SavedLimits().cache;
        var session=await Task.Run(()=>SharedCacheLimit(requested));
        // 控件初始化或重试期间，宿主可能先关闭窗口，不能等下一次异步回调才释放句柄。
        MemoryMappedFile? pending=session.map;
        void CancelOpening(object? sender,EventArgs args){
            pending?.Dispose();
            pending=null;
        }
        View.Disposed+=CancelOpening;
        try{
            if(closing)return;
            var env=await StartBrowserAsync(session.cache);
            if(closing||env==null)return;
            try{ConfigureBrowser(env);}
            catch{Dispose();throw;}
            if(closing)return;
            browserSession=pending;
            pending=null;
        }finally{
            View.Disposed-=CancelOpening;
            pending?.Dispose();
        }
    }

    private void ConfigureBrowser(CoreWebView2Environment env)
    {
        var core=View.CoreWebView2;
        core.ProcessFailed+=(_,args)=>{
            if(args.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)
                ReportRendererFailure();
        };
        View.ZoomFactor=1.0;
        View.AllowExternalDrop=false;
        core.Settings.IsGeneralAutofillEnabled=false;
        core.Settings.IsPasswordAutosaveEnabled=false;
        core.Settings.AreDefaultContextMenusEnabled=false;
        core.Settings.AreDevToolsEnabled=false;
        core.Settings.AreBrowserAcceleratorKeysEnabled=false;
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsStatusBarEnabled=false;
        core.Settings.IsZoomControlEnabled=false;
        core.Settings.IsPinchZoomEnabled=false;
        core.Settings.IsSwipeNavigationEnabled=false;
        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
        core.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=PageUrl || Ready;
        core.FrameNavigationStarting+=(_,e)=>e.Cancel=true;
        core.NewWindowRequested+=(_,e)=>e.Handled=true;
        core.DownloadStarting+=(_,e)=>e.Cancel=true;
        core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.WebMessageReceived+=OnMessage;
        var bytes=DictionaryView.Build(assets,UiTheme,string.Concat(Palettes.Values.Select(p=>p.Css)));
        core.WebResourceRequested+=(_,e)=>e.Response=
            e.Request.Uri==PageUrl && e.Request.Method=="GET" && e.ResourceContext==CoreWebView2WebResourceContext.Document
            ? env.CreateWebResourceResponse(new MemoryStream(bytes,false),200,"OK","Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nX-DNS-Prefetch-Control: off")
            : env.CreateWebResourceResponse(null,403,"Blocked","Cache-Control: no-store");
        core.Navigate(PageUrl);
    }

    private async Task<CoreWebView2Environment?> StartBrowserAsync(int cache)
    {
        // 最后一个控件释放后，旧浏览器可能还在退出。只对共享参数冲突做有限重试。
        for(int delay=100;!closing;delay*=2){
            var local=new CoreWebView2CustomSchemeRegistration("wdm-local") {
                HasAuthorityComponent=true, TreatAsSecure=true,
                AllowedOrigins=new List<string>{Origin}
            };
            var options=new CoreWebView2EnvironmentOptions(customSchemeRegistrations:new(){local}) {
                AdditionalBrowserArguments="--disk-cache-size="+(cache*1048576L)+" --disable-background-networking --disable-component-update --host-resolver-rules=\"MAP * ~NOTFOUND\"",
                IsCustomCrashReportingEnabled=true
            };
            try{
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(profile,"WebView2"),options);
                if(closing)return null;
                await View.EnsureCoreWebView2Async(env);
                return env;
            }catch(Exception ex) when((closing||View.Disposing||View.IsDisposed)&&
                (ex is OperationCanceledException or InvalidOperationException||ex.HResult==unchecked((int)0x80004004))){
                // 宿主直接释放控件时，创建控制器的 E_ABORT 回调可能早于 Disposed 事件。
                return null;
            }catch(Exception ex) when(ex.HResult==unchecked((int)0x8007139F)){
                if(closing)return null;
                if(delay>800)throw new InvalidOperationException("当前数据目录的界面运行参数不一致，请关闭使用此目录的所有窗口后重新打开。");
                await Task.Delay(delay);
            }
        }
        return null;
    }

    // 同一配置的多个进程共享浏览器，首个窗口确定启动参数，最后一个窗口释放后失效。
    private string CacheMapName=>@"Local\WdmWebCache-"+Storage.PathKey(profile);
    private (MemoryMappedFile map,int cache) SharedCacheLimit(int requested)
    {
        var name=CacheMapName;
        using var gate=new Mutex(false,name+"-init");
        try{if(!gate.WaitOne(1000))throw new IOException("其他窗口正在初始化浏览器，请稍后重试。");}
        catch(AbandonedMutexException){}
        try{
            var map=MemoryMappedFile.CreateOrOpen(name,sizeof(int));
            try{
                using var view=map.CreateViewAccessor(0,sizeof(int));
                int cache=view.ReadInt32(0);
                if(cache is >=1 and <=2047)return (map,cache);
                view.Write(0,requested);
                return (map,requested);
            }catch{map.Dispose();throw;}
        }finally{gate.ReleaseMutex();}
    }

    private void PresentTheme(string theme)
    {
        UiTheme=theme;
        View.DefaultBackgroundColor=Palettes[theme]["paper"];
        WindowTheme?.Invoke(theme);
    }

    // 仅将控件执行脚本失败视为渲染中断，解析页面返回值或保存偏好失败仍由调用方处理。
    private async Task<string?> RunViewScriptAsync(Func<Task<string>> run)
    {
        try{
            return await run();
        }catch(Exception ex) when(ex is COMException or InvalidOperationException){
            System.Diagnostics.Trace.WriteLine(ex.Message);
            ReportRendererFailure();
            return null;
        }
    }

    // 宿主换色只改变当前会话的显示基准。页面有未提交内容时让调用方稍后再试。
    public async Task<bool> TrySetUiThemeAsync(string theme)
    {
        if(!Ready||closing||saving||pickingFolder||!Palettes.ContainsKey(theme))return false;
        var script="applyHostTheme("+json.Serialize(theme)+")";
        var result=await RunViewScriptAsync(()=>View.ExecuteScriptAsync(script));
        if(closing||result!="true")return false;
        if(UiTheme!=theme)PresentTheme(theme);
        return true;
    }

    public void UpdateCaption(int dpi,string? title=null)
    {
        captionDpi=dpi;
        if(title!=null)caption=title;
        PostJson(new {captionDpi,caption});
    }

    public void ToggleSettings()
    {
        if(!Ready||closing)return;
        View.Focus();
        PostJson(new {toggleSettings=true});
    }

    public void Navigate(int direction)
    {
        if(direction is 1 or -1)PostJson(new {navigate=direction});
    }

    public Task<bool> CanCloseAsync()=>CheckCloseAsync(()=>View.ExecuteScriptAsync("closeSnapshot()"));

    public void NotifyPhrasesChanged()
    {
        // 首次进入直接读取最新文件，不在后台排队做第二次刷新。
        if(!awaitingFirstUse)PostJson(new {hostPhrasesChanged=true});
    }

    // 宿主可能在换色或打开设置时反复请求显示。只启动一次，列表可先显示读取状态。
    public void Activate()
    {
        if(!Ready||closing||!awaitingFirstUse)return;
        awaitingFirstUse=false;
        _=RefreshAsync(enforceRetention:false);
    }

    public async Task<bool> CanHideAsync()
    {
        if(saving||pickingFolder)return false;
        if(!Ready||closing||awaitingFirstUse)return true;
        var result=await RunViewScriptAsync(()=>View.ExecuteScriptAsync("canHideWorkspace()"));
        return result=="true"&&!saving&&!pickingFolder;
    }

    private async Task<bool> CheckCloseAsync(Func<Task<string>> capture)
    {
        if(saving||pickingFolder)return false;
        if(!Ready||closing||awaitingFirstUse)return true;
        try {
            var check=RunViewScriptAsync(capture);
            if(await Task.WhenAny(check,Task.Delay(3000))==check){
                var value=await check;
                if(value==null)return false;
                if(value.StartsWith("{")){
                    var snapshot=json.Deserialize<Request>(value);
                    if(snapshot.revision==revision&&snapshot.memory!=null)await StoreView(snapshot.memory);
                }else if(value!="false")return false;
            }else{
                _=check.ContinueWith(t=>System.Diagnostics.Trace.WriteLine(t.Exception),TaskContinuationOptions.OnlyOnFaulted);
                return false;
            }
        }
        catch(Exception ex){
            System.Diagnostics.Trace.WriteLine(ex.Message);
            return false;
        }
        return !saving&&!pickingFolder;
    }

    private void Stop()
    {
        closing=true;
        Ready=false;
        search?.Cancel(); detail?.Cancel(); analysis?.Cancel();
    }

    private void ReleaseBrowserSession()
    {
        var session=browserSession;
        browserSession=null;
        session?.Dispose();
    }

    public void Dispose()
    {
        if(closing)return;
        Stop();
        try{View.Dispose();}
        finally{ReleaseBrowserSession();}
    }

    private void ReportRendererFailure()
    {
        if(closing||rendererFailed)return;
        rendererFailed=true;
        Ready=false;
        search?.Cancel();detail?.Cancel();analysis?.Cancel();
        if(!View.IsHandleCreated||View.IsDisposed)return;
        View.BeginInvoke(new Action(()=>{
            if(closing)return;
            CaptionSettings?.Invoke(false,false,"界面已停止");
            RendererFailed?.Invoke("词库管理界面已停止响应，请重新打开窗口。如果刚才正在保存，请先核对词库和保存记录。");
        }));
    }

    private void PostJson(object data)
    {
        if(!Ready||closing||View.IsDisposed)return;
        var payload=json.Serialize(data);
        try{
            var core=View.CoreWebView2;
            if(core==null){ReportRendererFailure();return;}
            core.PostWebMessageAsJson(payload);
        }catch(Exception ex) when(ex is COMException or InvalidOperationException){
            System.Diagnostics.Trace.WriteLine(ex.Message);
            ReportRendererFailure();
        }
    }
    private sealed class PageMessage
    {
        public int id {get;set;}
        public string op {get;set;}="";
        public Request args {get;set;}=new();
    }
    private sealed class Request
    {
        public string op {get;set;}="";
        public string scope {get;set;}="all";
        public string previousNote {get;set;}="";
        public string note {get;set;}="";
        public string query {get;set;}="";
        public string theme {get;set;}="";
        public bool includeSaved {get;set;}
        public bool exact {get;set;}
        public bool open {get;set;}
        public string tip {get;set;}="设置";
        public int page {get;set;}
        public int width {get;set;}
        public string sort {get;set;}="";
        public bool descending {get;set;}
        public int? maxUses {get;set;}
        public int? minIdle {get;set;}
        public int from {get;set;}=-1;
        public int to {get;set;}=-1;
        public bool phrases {get;set;}
        public Limits? limits {get;set;}
        public string consent {get;set;}="";
        public int keep {get;set;}
        public string selected {get;set;}="";
        public string token {get;set;}="";
        public int ticket {get;set;}
        public int sequence {get;set;}
        public int revision {get;set;}
        public Change? change {get;set;}
        public RowId[] rows {get;set;}=Array.Empty<RowId>();
        public int[]? include {get;set;}
        public string[]? schemes {get;set;}
        public bool enabled {get;set;}
        public int book {get;set;}
        public int peer {get;set;}=-1;
        public int comparison {get;set;}
        public string filter {get;set;}="";
        public string install {get;set;}="";
        public string user {get;set;}="";
        public int dpi {get;set;}
        public string? mask {get;set;}
        public string options {get;set;}="";
        public string? uiTheme {get;set;}
        public Dictionary<string,object>? font {get;set;}
        public Dictionary<string,string>? shortcuts {get;set;}
        public int? defaultWeight {get;set;}
        public bool? lowercaseEnglishCode {get;set;}
        public bool? wrapWords {get;set;}
        public bool? wrapPhrases {get;set;}
        public StartupOptions? startup {get;set;}
        public ViewMemory? memory {get;set;}
        public Marker? marker {get;set;}
        public ListChanges? listChanges {get;set;}
    }
    private async Task RefreshAsync(bool enforceRetention)
    {
        try{
            if(saving){PostJson(new {refreshBusy="正在处理其他操作，请稍后刷新。"});return;}
            if(loading||!CheckVersion())return;
            if(hostBrowserProfile!=null&&revision==0){
                LoadDomains();
                ApplyStartup();
                storage=new Storage(user,profile,domains.StoreId);
            }
            loading=true;
            try{await Reload(enforceRetention ? await EnforceRetention() : null);}
            finally{loading=false;}
        }catch(OperationCanceledException){}
        catch(Exception ex){PostJson(new {error=ex.GetBaseException().Message});}
    }
    private async Task Reload(string? status=null)
    {
        if(closing)return;
        search?.Cancel(); detail?.Cancel(); analysis?.Cancel(); relations=null;
        var next=await Task.Run(()=>LoadSelection(install,user,domains));
        if(!closing)Publish(next,status,false);
    }
    private void Publish(Catalog next,string? status,bool moved,string? options=null,bool staySettings=false)
    {
        currentOptions=options??storage.ReadBookOptions();
        if(options==null)next.Configure(currentOptions);
        try{entryNotes=storage.ReadNotes(next);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException){
            entryNotes=EntryNotes.Empty;
            next.Warnings.Add("无法读取词条备注。"+ex.Message);
        }
        try{codeNotices=storage.ReadCodeNotices();}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException){
            codeNotices=CodeNotices.Empty;
            next.Warnings.Add("无法读取编码忽略记录，暂时显示所有编码提示。"+ex.Message);
        }
        pronunciation=MakePronunciation(install,next);
        PostJson(new {options=currentOptions});
        catalog=next;
        revision++;
        var resume=revision==1||moved?ReadView():null;
        PostJson(new {resume,rootKey=RootKey,launchScope=revision==1?RequestedScope:null,books=catalog.Books,tables=catalog.Tables, warnings=catalog.Warnings, phraseSchemas=catalog.PhraseSchemas, activeSchema=catalog.ActiveSchema, domains=DomainInfo(), install,user, size=Page.Size,revision,status,moved,staySettings,limits=moved?SavedLimits():null });
    }
    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (closing || rendererFailed || e.Source!=PageUrl) return;
        try
        {
            var message=json.Deserialize<PageMessage>(e.WebMessageAsJson);
            var r=message.args;
            r.op=message.op;
            if(blocked && r.op is not ("paths" or "browsePath" or "captionMask" or "captionSettings" or "windowTheme" or "fonts" or "closeEditor"))
            {
                if(message.id!=0)PostJson(new {message.id,error="清风输入法版本不适配。"});
                return;
            }
            if(r.op=="save"&&saving){
                PostJson(new {saveError="正在处理其他操作，请稍后重试。"});
                return;
            }
            if((r.op is "save" or "domain" or "rescan") && !CheckVersion(forSave:r.op=="save"))return;
            switch (r.op)
            {
                case "ready":
                    if (Ready) return;
                    Ready=true;
                    LoadTemplates();
                    // 即使某个目录的分类文件暂不可读，也要让用户能打开设置并切换目录。
                    string initialOptions;
                    try { initialOptions=awaitingFirstUse?"{}":storage.ReadBookOptions(); }
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { initialOptions="{}"; }
                    PostJson(new {profilePath=profile,canRelocate=Location!=null,nextProfile=Location?.Pending,attaching=Location?.Attaching,limits=SavedLimits(),limitDefaults=new {mb=Limits.BackupMB,records=Limits.Records},options=initialOptions,settings=interfaceOptions,initialSize,defaultInstall,defaultUser,install,user,
                        sidebarWidth=SidebarWidth,captionDpi,caption,uiTheme=UiTheme});
                    if(!awaitingFirstUse)await RefreshAsync(View.Visible);
                    break;
                case "templates":
                case "templateDocs":
                case "templatePath":
                    await TemplateRequest(message.id,r);
                    break;
                case "refresh":
                    if(!awaitingFirstUse)await RefreshAsync(View.Visible);
                    break;
                case "remember":
                    if(r.memory!=null&&r.revision==revision)await StoreView(r.memory);
                    break;
                case "locations":
                    try {PostJson(new {message.id,data=await Locations(r.scope)});}
                    catch(Exception ex){PostJson(new {message.id,error=ex.Message});}
                    break;
                case "editRecords":
                case "importRecords":
                case "exportRecords":
                    try{
                        if(loading||saving||pickingFolder||catalog==null||r.revision!=revision)
                            throw new InvalidOperationException("数据已变化，请刷新后重试。");
                        PostJson(new {message.id,data=await RecordFileAsync(r,catalog)});
                    }catch(Exception ex){PostJson(new {message.id,error=ex.Message});}
                    break;
                case "sidebar":
                    SidebarWidth=r.width;
                    break;
                case "captionMask":
                    CaptionMask?.Invoke(r.dpi,r.mask);
                    break;
                case "browsePath":
                    await BrowsePath(r);
                    break;
                case "paths":
                    await ChangeRoots(r);
                    break;
                case "rescan":
                case "domainOrder":
                case "domain":
                    await SwitchDomain(r);
                    break;
                case "fonts":
                    try {
                        var font=r.includeSaved && interfaceOptions.TryGetValue("font",out var value)
                            ?value as Dictionary<string,object>:null;
                        string Family(string key)=>font!=null && font.TryGetValue(key,out var name)?name as string??"":"";
                        var ui=Family("ui");var candidate=Family("candidate");
                        PostJson(new {message.id,data=await Task.Run(()=>Typography.EditorInventory(ui,candidate))});
                    }
                    catch(Exception ex) { PostJson(new {message.id,error=ex.Message}); }
                    break;
                case "settings":
                    try
                    {
                        await CommitSettings(message.id,r);
                    }
                    catch(Exception ex){PostJson(new {message.id,error=ex.Message});}
                    break;
                case "options":
                    try
                    {
                        if(loading||catalog==null||r.revision!=revision)throw new InvalidOperationException("词库正在变化，请稍后重试。");
                        storage.UpdateBookOptions(currentOptions,r.options);
                        if(r.ticket!=0)search?.Cancel();
                        currentOptions=r.options;
                        catalog.Configure(currentOptions);
                        if(r.ticket!=0)PostJson(new {organized=true,r.ticket});
                    }
                    catch(Exception ex){PostJson(new {optionsError=ex.GetBaseException().Message,r.ticket,r.revision,r.sequence,previous=currentOptions});}
                    break;
                case "lookup":
                    var current=catalog;
                    if(current==null||loading)return;
                    var lookup=await Task.Run(()=>current.Search("all",r.query,true,0,wordOnly:true));
                    if(current==catalog)PostJson(new {r.op,r.ticket,r.query,result=lookup});
                    break;
                case "encode":
                    var encoder=pronunciation;
                    if(loading||encoder==null)return;
                    var lower=!interfaceOptions.TryGetValue("lowercaseEnglishCode",out var preference)||preference is not false;
                    var reading=await Task.Run(()=>encoder.Suggest(r.query,lower));
                    if(encoder==pronunciation)PostJson(new {r.op,r.ticket,r.query,reading});
                    break;
                case "sameCode":
                    var codes=catalog;
                    if(loading||codes==null||r.revision!=revision)return;
                    var matches=await Task.Run(()=>codes.SameCode(r.query));
                    if(codes==catalog)PostJson(new {r.op,r.ticket,r.query,r.scope,result=matches});
                    break;
                case "compare":
                    var data=catalog;
                    if (loading||data==null||r.revision!=revision)return;
                    analysis?.Cancel();
                    using (var cancel=new CancellationTokenSource())
                    {
                        analysis=cancel;
                        try
                        {
                            var report=await Task.Run(()=>new Relations(data,r.book,r.include,cancel.Token));
                            if(cancel.IsCancellationRequested)return;
                            relations=report;
                            relationTicket=r.ticket;
                            PostJson(new {r.op,r.ticket,report});
                        }
                        finally { if(analysis==cancel)analysis=null; }
                    }
                    break;
                case "overrideDiff":
                    try{
                        var context=catalog;
                        if(loading||context==null||revision!=r.revision)
                            throw new InvalidOperationException("词库已变化，请刷新后重试。");
                        var differences=await Task.Run(()=>context.CompareOverride(r.book,r.filter,r.page,r.query));
                        if(context!=catalog||revision!=r.revision)throw new InvalidOperationException("词库已变化，请重新选择。");
                        PostJson(new {message.id,data=differences});
                    }catch(Exception ex){PostJson(new {message.id,error=ex.GetBaseException().Message});}
                    break;
                case "inspectLocation":
                case "location":
                case "pickLocation":
                case "storageInfo":
                case "clearCache":
                case "dataFolder":
                case "backupPlan":
                case "clearBackups":
                    await ManageDataAsync(message.id,r);
                    break;
                case "history":
                    try{
                        var historyStore=storage;
                        var historyCatalog=catalog;
                        if(loading||historyCatalog==null||revision!=r.revision)
                            throw new InvalidOperationException("词库正在变化，请稍后查看保存记录。");
                        var history=await Task.Run(()=>historyStore.History().Select(b=>new {
                            b.id,b.title,
                            files=b.files.Select(f=>new {
                                file=Path.GetFileName(f.path),
                                book=historyCatalog.FindBook(f.path)?.id??(b.library!=null&&b.library.from==b.library.to?
                                    historyCatalog.Books.FirstOrDefault(x=>x.origin=="sub"&&string.Equals(x.name,b.library.to,StringComparison.OrdinalIgnoreCase))?.id:null)
                            }).ToArray()
                        }).ToArray());
                        if(closing)return;
                        if(loading||revision!=r.revision||storage!=historyStore||catalog!=historyCatalog)
                            throw new InvalidOperationException("词库已变化，请重新打开保存记录。");
                        PostJson(new {message.id,data=history});
                    }catch(Exception ex){PostJson(new {message.id,error=ex.Message});}
                    break;
                case "save":
                    if (loading || catalog==null || r.revision!=revision || r.change==null)
                    {
                        PostJson(new { saveError="词库已刷新，请重新选择。" });
                        return;
                    }
                    saving=loading=true;
                    string? status=null;
                    try
                    {
#if UI_TEST
                        WindEdit? wind=null;
#else
                        var wind=new WindEdit(install);
#endif
                        var original=catalog.Books.ElementAtOrDefault(r.change.target);
                        status=await Task.Run(()=>storage.Save(catalog,r.change,wind));
                        if(closing)return;
                        status+=await EnforceRetention();
                        await Reload(status);
                        if(!closing&&original!=null)RemapLocation(original,r.change);
                    }
                    catch(Exception ex)
                    {
                        PostJson(new {saveError=(status==null ? "" : status+" 请重新刷新。")+ex.Message});
                    }
                    finally { saving=loading=false; }
                    break;
                case "checkAddition":
                    try{
                        var additionCatalog=catalog;
                        if(loading||additionCatalog==null||r.revision!=revision||r.change==null)
                            throw new InvalidOperationException("词库已变化，请重新选择。");
                        var batch=await Task.Run(()=>additionCatalog.CheckAddition(r.change));
                        PostJson(new {message.id,data=batch});
                    }catch(Exception ex){PostJson(new {message.id,error=ex.Message});}
                    break;
                case "inspectCode":
                    try{
                        if(loading||catalog==null||r.revision!=revision)throw new InvalidOperationException("词库已变化，请重新选择。");
                        PostJson(new {message.id,data=catalog.InspectCode(r.book,r.query)});
                    }catch(Exception ex){PostJson(new {message.id,error=ex.Message});}
                    break;
                case "saveNote":
                    try{
                        if(loading||saving||catalog==null||r.revision!=revision)throw new InvalidOperationException("词库已变化，请重新选择。");
                        entryNotes=storage.SaveNote(catalog,r.rows.Single(),r.previousNote,r.note);
                        PostJson(new {message.id,data=true});
                    }catch(Exception ex){PostJson(new {message.id,error=ex.Message});}
                    break;
                case "ignoreCode":
                    try{
                        if(loading||saving||catalog==null||r.revision!=revision)throw new InvalidOperationException("词库已变化，请重新选择。");
                        var ignored=catalog.Preview(r.rows).Single();
                        codeNotices=storage.IgnoreCode(ignored);
                        PostJson(new {message.id,data=true});
                    }catch(Exception ex){PostJson(new {message.id,error=ex.Message});}
                    break;
                case "selectionPreview":
                    try{
                        if(loading||catalog==null||r.revision!=revision)throw new InvalidOperationException("词库已变化，请重新选择。");
                        PostJson(new {message.id,data=catalog.Preview(r.rows)});
                    }catch(Exception ex){PostJson(new {message.id,error=ex.Message});}
                    break;
                case "search":
                case "selectRange":
                case "selectMatches":
                case "detail":
                    var snapshot=catalog;
                    bool selecting=r.op is "selectRange" or "selectMatches";
                    if (loading || snapshot==null || selecting&&r.revision!=revision){
                        if(selecting)PostJson(new {r.op,r.ticket,selectionError="词库正在变化，请稍后重新选择。"});
                        return;
                    }
                    bool same=r.op=="detail";
                    using (var source=new CancellationTokenSource())
                    {
                        if (same) { detail?.Cancel(); detail=source; }
                        else { search?.Cancel(); search=source; }
                        try
                        {
                            Func<Entry,bool>? filter=null;
                            if (!same && r.filter!="")
                            {
                                if (relations==null || relationTicket!=r.comparison)throw new InvalidOperationException("词库已变化，请重新对比。");
                                filter=relations.Filter(r.peer,r.filter);
                            }
                            bool range=r.op=="selectRange";
                            var notes=same?null:entryNotes;
                            var notices=r.op=="search"||range?codeNotices:null;
                            var page=await Task.Run(()=>snapshot.Search(same ? (r.phrases?"phrase":"all") : r.scope,r.query,same || r.exact,r.page,source.Token,
                                same,r.op=="selectMatches",same?null:r.include,filter,same||r.op=="selectMatches"?"":r.sort,r.descending,
                                range?r.from:-1,range?r.to:-1,r.maxUses,r.minIdle,
                                r.op=="search"&&r.marker!=null?snapshot.Locate(r.marker.book,r.marker.line,r.marker.mark,source.Token):null,
                                notices,notes));
                            if(source.IsCancellationRequested||snapshot!=catalog)return;
                            if(selecting){
                                // 后续行只传移动所需的异常标记，避免展开整批字符详情。
                                var rows=page.rows.Take(Page.Size).ToArray();
                                var rest=await Task.Run(()=>page.rows.Skip(Page.Size).Select(x=>{
                                    source.Token.ThrowIfCancellationRequested();
                                    var check=x.inspection;
                                    int flags=check==null?0:1|(check.error?2:0)|(check.repairable?4:0);
                                    return new[]{x.book,x.line,
                                        x.phrase?.overrides==true?2:!string.IsNullOrEmpty(x.phrase?.category)?1:0,flags};
                                }).ToArray(),source.Token);
                                if(source.IsCancellationRequested||snapshot!=catalog)return;
                                PostJson(new {r.op,r.ticket,result=new {page.total,rows,rest}});
                            }else PostJson(new {r.op,r.ticket,result=page,notes=r.op=="search"?notes?.ForPage(page):null,marks=r.op=="search"?page.rows.Select(Catalog.Fingerprint).ToArray():null});
                        }
                        catch(Exception ex) when(selecting&&ex is not OperationCanceledException){
                            PostJson(new {r.op,r.ticket,selectionError="未能选择词条。"+ex.GetBaseException().Message});
                        }
                        finally
                        {
                            if (search==source) search=null;
                            if (detail==source) detail=null;
                        }
                    }
                    break;
                case "captionSettings":
                    SettingsOpen=r.open;
                    CaptionSettings?.Invoke(r.open,r.enabled,r.tip);
                    break;
                case "windowTheme":
                    if(Palettes.ContainsKey(r.theme))PresentTheme(r.theme);
                    break;
                case "closeEditor":
                    await memoryWrites;
                    if(!closing&&!saving&&!pickingFolder)CloseRequested?.Invoke();
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { PostJson(new { error=ex.GetBaseException().Message }); }
    }
}
