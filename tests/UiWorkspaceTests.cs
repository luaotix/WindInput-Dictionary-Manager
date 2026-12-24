using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Wdm.Desktop;

partial class MainWindow
{
    private async Task TestWorkspace()
    {
        string folder=Path.Combine(profile,"workspace");
        Directory.CreateDirectory(folder);
        using var shell=new Form{ShowInTaskbar=false,Opacity=0,Size=Size};
        using var app=new DictionaryWorkspace(home,folder);
        shell.Controls.Add(app.View);
        shell.Show();
        await app.InitializeAsync();
        Task<string> Run(string js)=>app.View.ExecuteScriptAsync(js);
        async Task Expect(string condition)
        {
            for(int i=0;i<120;i++){
                await Task.Delay(50);
                if(app.Ready && await Run(condition)=="true")return;
            }
            throw new Exception(condition+" "+await Run("[domain.id,revision,loading,changingDomain,changingPaths,document.body.inert,document.body.dataset.page,$('title').textContent,$('detail').hidden,currentRows.length,$('warning').textContent,$('analysis').scrollTop,window.scrollMemory?.top]"));
        }
        await Expect("!loading && currentRows.length===100");
        var paletteFolder=Directory.CreateDirectory(Path.Combine(folder,"colors")).FullName;
        var colors=json.Deserialize<Dictionary<string,Dictionary<string,string>>>(
            File.ReadAllText(Path.Combine(home,"desktop",UiPalette.FileName)));
        var baseTheme=colors[WdmInfo.Themes[0]];
        foreach(var role in new[]{"paper","accent"}){
            var previous=baseTheme[role];
            baseTheme[role]+="80";
            File.WriteAllText(Path.Combine(paletteFolder,UiPalette.FileName),json.Serialize(colors));
            try{
                UiPalette.Read(paletteFolder);
                throw new Exception("透明窗口颜色未被拒绝 "+role);
            }catch(InvalidDataException ex) when(ex.Message.Contains(role)&&ex.Message.Contains("不透明色")){}
            baseTheme[role]=previous;
        }
        if(app.View.CoreWebView2.Settings.IsPinchZoomEnabled||app.View.CoreWebView2.Settings.IsSwipeNavigationEnabled)
            throw new Exception("缩放与滑动导航仍开启");
        await Run("$('page').value='2';$('page').onkeydown({key:'Enter',isComposing:true,target:$('page')})");
        await Expect("page===0 && !$('results').inert");
        app.TestSaving=true;
        try{
            await Run("$('refresh').click()");
            await Expect("!loading && !$('results').inert && $('warning').textContent.includes('稍后刷新')");
        }finally{app.TestSaving=false;}
        await Run("send('history',{revision:revision-1}).catch(e=>window.historyError=e.message)");
        await Expect("window.historyError?.includes('词库正在变化')");
        string options=app.TestBookOptions;
        var originalOptions=File.Exists(options)?File.ReadAllBytes(options):null;
        File.WriteAllText(options,"{\"locked\":[]}");
        try{
            await Run("window.oldOrder=resultColumns.join();window.oldFolds=JSON.stringify(folds);$('books').querySelector('.fold').click();moveColumn('word',1)");
            await Expect("$('orgStatus').textContent.includes('其他窗口') && resultColumns.join()===window.oldOrder && JSON.stringify(folds)===window.oldFolds && $('results').querySelector('.columns').firstChild.dataset.col==='word' && !!$('groups').querySelector('button.active')");
        }finally{
            if(originalOptions==null)File.Delete(options);
            else File.WriteAllBytes(options,originalOptions);
        }
        await Run("fontList.TestVariable=[{tag:'wght',name:'Weight',min:1,max:950,default:400}];window.fontSample={...defaultFonts(),ui:'TestVariable',weight:950};setupFonts(window.fontSample);$('uiFamily').value='';$('uiFamily').onchange()");
        await Expect("window.fontSample.weight===900 && $('previewWeightValue').validity.valid");
        string nav=Path.Combine(folder,"navigation.json"),appearance=Path.Combine(folder,"appearance.json");
        foreach(var invalid in new[]{"{broken","{\"bad\":null,\"part\":{\"positions\":null}}"}){
            File.WriteAllText(appearance,invalid=="{broken"?"{broken":"{\"startup\":null}");
            File.WriteAllText(nav,invalid);
            if(!await app.CanCloseAsync())throw new Exception("偏好损坏后无法保存位置");
            if(!Directory.GetFiles(folder,"navigation.json.*.original").Any(p=>File.ReadAllText(p)==invalid)
                ||!File.ReadAllText(nav).Contains("\"active\":true"))throw new Exception("损坏位置未备份、重建");
        }
        File.Delete(appearance);
        using(var probe=new MainWindow(Path.Combine(profile,"closing")){ShowInTaskbar=false,Opacity=0}){
            probe.Show();
            var rect=probe.Bounds;
            rect.Offset(4,6);
            var memory=Marshal.AllocHGlobal(16);
            try{
                Marshal.Copy(new[]{rect.Left,rect.Top,rect.Right,rect.Bottom},0,memory,4);
                int dpi=(int)GetDpiForWindow(probe.Handle);
                var msg=Message.Create(probe.Handle,WM_DPICHANGED,(IntPtr)(dpi|(dpi<<16)),memory);
                probe.WndProc(ref msg);
                if(probe.Bounds!=rect)throw new Exception("未采用 DPI 变更的建议矩形");
            }finally{Marshal.FreeHGlobal(memory);}
            probe.ApproveClose();
            probe.workspace.TestSaving=true;
            await Task.Delay(100);
            if(probe.IsDisposed||probe.allowClose)throw new Exception("保存期间的关闭许可未撤销");
            probe.workspace.TestSaving=false;
            probe.Close();
        }
        await Run("changeDomain('wubi86')");
        await Expect("!changingDomain && domain.id==='wubi86' && !$('results').inert");
        await Run("const phraseId=books.find(b=>b.isPhrase).id;$('subject').add(new Option('短语',phraseId));$('subject').value=String(phraseId);startCompare(phraseId)");
        await Expect("!!report");
        await Expect("$('subject').selectedIndex>=0 && !books[report.source].isPhrase");
        await Run("$('report').style.minHeight='200vh';$('analysis').scrollTop=130;window.scrollMemory=workspaceSnapshot().memory;settings(true)");
        await Expect("window.scrollMemory.top===130 && workspaceSnapshot().memory.top===130");
        await Run("settings(false);$('analysis').scrollTop=0;resumeAnalysis=window.scrollMemory;finishComparison()");
        await Expect("Math.abs($('analysis').scrollTop-130)<1");
        await Run("settings(true);commitOrganization(p=>p.folds.pending=false,'整理完成')");
        await Expect("!pendingOrg && !$('preferences').hidden && previousPage==='analysis' && !!report");
        await Run("settings(false)");
        await Expect("!$('analysis').hidden && !!report");
        await Run("changeDomain('pinyin')");
        await Expect("domain.id==='pinyin' && currentRows.length===100");
        await Run("document.querySelector('#results button').click()");
        await Expect("!!$('single-edit') && !$('detail').hidden");
        await Run("changeDomain('wubi86')");
        await Expect("domain.id==='wubi86' && !$('analysis').hidden && !!report");
        await Run("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))");
        await Expect("!$('browse').hidden && $('detail').hidden && !$('single-edit') && $('title').textContent.includes('五笔') && currentRows.length>0 && !$('results').inert");
        foreach(var action in new[]{"changeDomain('pinyin')","$('scanDomains').click()"}){
            app.TestVersion="0.137.0-beta.1";
            await Run(action);
            await Expect("$('compatibility').open && !document.body.inert && !document.body.hasAttribute('aria-busy') && !changingDomain && !changingPaths");
            app.TestVersion=Wdm.Core.WindVersion.Minimum;
            await Run("$('versionRetry').click()");
            await Expect("!$('compatibility').open && !loading && !document.body.inert && currentRows.length>0");
        }
        await Run("send('settings',{revision,listChanges:{density:'compact'},limits:{mode:'forever',limit:1,cache:19}}).then(()=>window.limitSaved=true)");
        await Expect("window.limitSaved===true");
        if(!File.ReadAllText(app.TestBookOptions).Contains("compact"))throw new Exception("未同时保存行距与存储上限");
        using(var otherShell=new Form{ShowInTaskbar=false,Opacity=0,Size=Size})
        using(var other=new DictionaryWorkspace(home,folder)){
            otherShell.Controls.Add(other.View);
            otherShell.Show();
            await other.InitializeAsync();
            for(int i=0;i<100&&!other.Ready;i++)await Task.Delay(50);
            if(!other.Ready||other.View.CoreWebView2.BrowserProcessId!=app.View.CoreWebView2.BrowserProcessId)
                throw new Exception("同一配置的第二个窗口未复用浏览器。");
            other.View.Dispose();
            if(other.TestSessionOpen||!app.TestSessionOpen)throw new Exception("宿主直接释放控件时错误释放了共享参数");
        }
        await Run("settings(true);showTab('storage');$('cacheConfirm').click();window.cacheLocked=clearingCache && document.body.inert && closeSnapshot()===true;settings(false)");
        await Expect("window.cacheLocked && !clearingCache && !document.body.inert && !$('preferences').hidden && $('storageStatus').dataset.state==='ok'");
        await Run("showTab('general');$('startMode').value='fixed';$('startMode').onchange({target:$('startMode')});$('startDomain').value='english';$('startDomain').onchange({target:$('startDomain')})");
        await Expect("!$('startScope').disabled && settingsDraft.value.startup.domain==='english'");
        await Run("$('saveOptions').click()");
        await Expect("!savingOptions && !dirtySettings() && settingsData.startup.domain==='english'");
        const string toggleEnglish="$('domainChoices').querySelector('input[value=english]').click()";
        await Run(toggleEnglish);
        await Expect("!changingDomain && settingsDraft.value.startup.domain===domain.id && $('startScope').value==='all'");
        await Expect("!dirtySettings() && $('discard').disabled && $('saveOptions').disabled");
        await Run("$('keepSort').click();"+toggleEnglish);
        await Expect("!changingDomain && $('startDomain').value==='english' && !$('startScope').disabled && !$('keepSort').checked && dirtySettings()");
        await Run("$('keepSort').click();"+toggleEnglish);
        await Expect("!changingDomain && !dirtySettings() && $('startDomain').value===domain.id");
        await Run("$('defaultWeight').value='2112';$('defaultWeight').oninput();$('discard').click()");
        await Expect("!dirtySettings() && $('defaultWeight').value===String(settingsData.defaultWeight) && $('startDomain').value===domain.id");
        await Run("$('back').click()");
        await Expect("$('preferences').hidden && !pendingExit && $('exitGuard').hidden");
        await Run("settings(true);"+toggleEnglish);
        await Expect("!changingDomain && !dirtySettings() && $('startDomain').value==='english' && !$('startScope').disabled");
        await Run("$('defaultWeight').value='2334';$('defaultWeight').oninput();"+toggleEnglish);
        await Expect("!changingDomain && $('startDomain').value===domain.id && settingsDraft.value.defaultWeight===2334 && dirtySettings()");
        await Run("$('back').click()");
        await Expect("!!pendingExit && !$('exitGuard').hidden");
        await Run("$('exitDiscard').click()");
        await Expect("$('preferences').hidden && !pendingExit && $('exitGuard').hidden");
        await Run("settings(true)");
        await Expect("!dirtySettings() && $('startDomain').value===domain.id && $('defaultWeight').value===String(settingsData.defaultWeight)");
        await Run("$('keepSort').click();$('saveOptions').click()");
        await Expect("!savingOptions && !dirtySettings() && settingsData.startup.domain===domain.id && !settingsData.startup.sort");
        await Run("$('back').click();choose('all');saveWorkspace()");
        await Expect("!$('browse').hidden && !$('results').inert && currentRows.length>0");
        foreach(bool changeRoot in new[]{false,true}){
            var edit=changeRoot?"$('user').value+='-unsaved';$('user').oninput()":
                "$('defaultWeight').value='2666';$('defaultWeight').oninput();settingsDraft.patch({uiTheme:'green'})";
            var oldRoot=await Run("rootKey");
            var savedAppearance=File.ReadAllText(appearance);
            await Run("settings(true);showTab('general');"+edit);
            await Expect("dirtySettings() || pathsEdited()");
            app.TestVersion="0.137.0-beta.1";
            await Run(toggleEnglish);
            await Expect("$('compatibility').open && !$('versionDraft').hidden && !changingDomain && !changingPaths");
            var allowed=await app.CanCloseAsync();
            var guarded=await Run("!!pendingExit || !$('exitGuard').hidden");
            await Run("$('versionRetry').click()");
            await Expect("$('compatibility').open && !$('compatibility').inert && (dirtySettings() || pathsEdited()) && !$('versionDraft').hidden");
            app.TestVersion=Wdm.Core.WindVersion.Minimum;
            if(changeRoot)await Run("$('versionUser').value="+json.Serialize(app.TestNewRoot()));
            await Run("$('versionRetry').click()");
            await Expect("!$('compatibility').open && !loading");
            if(!allowed||guarded!="false")
                throw new Exception($"版本阻断期间关窗许可 {allowed}，后台退出确认 {guarded}，恢复状态 "+
                    await Run("[!!settingsDraft,!!pendingExit,$('browse').hidden,$('count').textContent]"));
            await Expect("!settingsDraft && !pendingExit && $('exitGuard').hidden && !$('sidebar').inert && !$('prefScroll').inert && !$('browse').hidden && !$('results').inert && currentRows.length>0 && !pathsEdited() && document.documentElement.dataset.uiTheme===settingsData.uiTheme");
            if(File.ReadAllText(appearance)!=savedAppearance)throw new Exception("版本恢复时提交了未保存的设置");
            if((await Run("rootKey")!=oldRoot)!=changeRoot)throw new Exception("重新检测后使用了错误的用户目录");
            await Run("settings(true)");
            await Expect("!dirtySettings() && settingsDraft.value.startup.root===rootKey && settingsDraft.value.startup.domain===domain.id && settingsDraft.value.limits.cache===19 && $('defaultWeight').value===String(settingsData.defaultWeight)");
            await Run("$('back').click()");
            await Expect("!settingsDraft && !pendingExit");
        }
        await Run("settings(false);choose('phraseUsers')");
        await Expect("!$('results').inert && phraseMode()");
        var phrases=Path.Combine(app.TestUser,"data/phrases.dict.yaml");
        using(var output=new StreamWriter(phrases,false,new UTF8Encoding(false))){
            output.Write("---\ncolumns: [code, text, weight, position, enabled, category, overrides_system]\nwind: {kind: phrases, escape: true}\n...\n");
            for(int i=0;i<100000;i++)output.WriteLine($"example{i}\t长短语示例{i}\t1000\t0\t1\t\t{(i==99999?1:0)}");
        }
        await Run("$('refresh').click()");
        await Expect("!loading && currentRows[0]?.word==='长短语示例0'");
        await Run("$('results').querySelector('input').click();$('selectMatches').click()");
        await Expect("selection.size===100000 && !$('selectMatches').disabled && [...selection.values()].at(-1).phrase.overrides");
        await Run("$('allRows').click();$('remove').click()");
        await Expect("actionOpen==='delete' && $('fields').textContent.includes('长短语示例100 · example100') && $('fields').textContent.includes('覆盖记录')");
        await Run("$('cancel').click();$('unselect').click();anchor=99999;clickSelection({shiftKey:true},currentRows[0])");
        await Expect("selection.size===100000 && !pendingRange && !$('count').textContent.includes('失败')");
        await Run("selection.delete(keyOf(currentRows[0]));selection.set('extra',currentRows[1]);updateSelection();$('allRows').click()");
        await Expect("selection.size===100000 && $('allRows').indeterminate && $('warning').textContent.includes('最多选择')");
        await Run("$('unselect').click()");
        await Run("$('add').click();$('phraseText').value='尚未保存的长短语'.repeat(20)");
        if(await app.TrySetUiThemeAsync("green"))throw new Exception("编辑未保存时应推迟宿主换色");
        if(await app.CanCloseAsync())throw new Exception("关闭时遗漏短语草稿");
        await Expect("$('editExit').open && document.activeElement===$('editStay')");
        await Run("$('editStay').click()");
        await Expect("!$('editExit').open && editing && $('phraseText').value==='尚未保存的长短语'.repeat(20)");
        app.TestSaving=true;
        try{
            await Run("$('editCode').value='testdraft';$('apply').click()");
            await Expect("!saving && editing && $('failure').textContent.includes('稍后重试')");
        }finally{app.TestSaving=false;}
        var beforeRetry=File.GetLastWriteTimeUtc(phrases);
        app.TestVersion="0.137.0-beta.1";
        await Run("$('apply').click()");
        await Expect("!saving && editing && !$('compatibility').open && $('failure').textContent.includes('0.137.0-beta.1') && $('phraseText').value==='尚未保存的长短语'.repeat(20)");
        if(File.GetLastWriteTimeUtc(phrases)!=beforeRetry)throw new Exception("清风版本不符时修改了短语");
        app.TestVersion=Wdm.Core.WindVersion.Minimum;
        bool closed=false;
        app.CloseRequested+=()=>closed=true;
        if(await app.CanCloseAsync())throw new Exception("保存失败后未保护草稿");
        await Run("$('editDiscard').click()");
        for(int i=0;!closed&&i<60;i++)await Task.Delay(50);
        if(!closed)throw new Exception("放弃编辑后未收到关闭请求");
        int failed=0;
        app.RendererFailed+=_=>failed++;
        if(await app.TestCloseAsync(()=>Task.FromResult("{"))||!app.Ready)
            throw new Exception("异常的关闭快照需要保留窗口，不能误报渲染失败");
        if(await app.TestCloseAsync(()=>Task.FromException<string>(new InvalidOperationException("模拟控制器失效")))||app.Ready)
            throw new Exception("脚本执行失效后仍在等待渲染器处理关闭请求");
        app.TestRendererFailure();
        await Task.Delay(100);
        if(failed!=1||app.Ready||!await app.CanCloseAsync())throw new Exception("渲染失败后宿主应只收到一次通知且可关闭");
        bool heldDuringDispose=false;
        app.View.Disposed+=(_,_)=>heldDuringDispose=app.TestSessionOpen;
        app.Dispose();
        if(!heldDuringDispose||app.TestSessionOpen)throw new Exception("应在控件完成释放后再解除最后一个窗口的缓存参数");
        using var reopened=new DictionaryWorkspace(home,folder);
        shell.Controls.Add(reopened.View);
        await reopened.InitializeAsync();
        for(int i=0;i<100&&!reopened.Ready;i++)await Task.Delay(50);
        if(!reopened.Ready||reopened.TestCacheLimit()!=19)throw new Exception("立即重开时没有使用已保存的缓存上限");
        await TestFailedBrowserStartup(shell);
    }

    private async Task TestFailedBrowserStartup(Form shell)
    {
        // 用独立的 WebView2 持续占用测试目录，验证冲突不会被无限重试或留下缓存参数。
        var folder=Path.Combine(profile,"incompatible-browser");
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(folder,"WebView2"),
            new CoreWebView2EnvironmentOptions{
                AdditionalBrowserArguments="--disk-cache-size=3145728 --disable-background-networking --disable-component-update --host-resolver-rules=\"MAP * ~NOTFOUND\""
            });
        using var holder=new WebView2();
        shell.Controls.Add(holder);
        await holder.EnsureCoreWebView2Async(env);
        using var failed=new DictionaryWorkspace(home,folder);
        shell.Controls.Add(failed.View);
        try{
            await failed.InitializeAsync();
            throw new Exception("未检测到同目录 WebView2 参数冲突");
        }catch(InvalidOperationException ex) when(ex.Message.Contains("运行参数不一致")){}
        if(failed.Ready||failed.TestSessionOpen||failed.TestNewCacheLimit(37)!=37)
            throw new Exception("初始化失败后仍占用了缓存参数，影响后续窗口");
        foreach(bool viewOnly in new[]{false,true}){
            using var interrupted=new DictionaryWorkspace(home,folder);
            shell.Controls.Add(interrupted.View);
            var startup=interrupted.InitializeAsync();
            for(int i=0;i<200&&!startup.IsCompleted&&!interrupted.TestHasCacheMap();i++)await Task.Delay(10);
            if(startup.IsCompleted||!interrupted.TestHasCacheMap())throw new Exception("未进入初始化期间的共享参数检查");
            if(viewOnly)interrupted.View.Dispose();
            else interrupted.Dispose();
            var released=!interrupted.TestHasCacheMap();
            await startup;
            if(!released||interrupted.Ready||interrupted.TestHasCacheMap())
                throw new Exception("初始化尚未完成时关闭窗口，临时缓存参数没有立即释放");
        }
    }
}

namespace Wdm.Desktop
{
    public sealed partial class DictionaryWorkspace
    {
        internal bool TestSaving{set=>saving=value;}
        internal string TestBookOptions=>storage.SettingsFile;
        internal string TestNewRoot()=>MakeFixture();
        internal bool TestHasCacheMap(){
            try{
                using var map=System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(CacheMapName);
                return true;
            }catch(FileNotFoundException){return false;}
        }
        internal bool TestSessionOpen=>browserSession?.SafeMemoryMappedFileHandle.IsClosed==false;
        internal int TestNewCacheLimit(int requested){
            var session=SharedCacheLimit(requested);
            using(session.map)return session.cache;
        }
        internal int TestCacheLimit(){
            using var view=browserSession!.CreateViewAccessor(0,sizeof(int));
            return view.ReadInt32(0);
        }
        internal Task<bool> TestCloseAsync(Func<Task<string>> capture)=>CheckCloseAsync(capture);
        internal void TestRendererFailure()=>ReportRendererFailure();
    }
}
