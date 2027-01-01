using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Wdm.Desktop;

// 每次进程只拥有这个新建目录，不扫描和清理以前的验收结果。
internal static class UiTestRun
{
    private static readonly string Home=AppDomain.CurrentDomain.BaseDirectory;
    private static readonly string Parent=Path.GetFullPath(Path.Combine(Home,"TestProfile"));
    internal static readonly bool Capture=Environment.GetEnvironmentVariable("WDM_TEST_SCREENSHOTS")=="1";
    internal static readonly string Root=Create();

    private static string Create()
    {
        var parent=Directory.CreateDirectory(Parent);
        if((parent.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("测试配置目录不能是链接。");
        string path=Path.Combine(Parent,Guid.NewGuid().ToString("N"));
        if(Directory.Exists(path))throw new IOException("测试目录已存在。");
        return Directory.CreateDirectory(path).FullName;
    }

    internal static void Cleanup()
    {
        // WebView2 的浏览器子进程可能稍后才释放缓存。只清理本次创建的目录。
        for(int attempt=0;attempt<40;attempt++){
            try{
                if(!Directory.Exists(Root))return;
                if(Path.GetDirectoryName(Root)!=Parent||!Guid.TryParseExact(Path.GetFileName(Root),"N",out _)||
                    ((File.GetAttributes(Parent)|File.GetAttributes(Root))&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("测试目录位置已变化。");
                Directory.Delete(Root,true);
                return;
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
                if(attempt==39){
                    File.AppendAllText(Path.Combine(Home,"result.txt"),Environment.NewLine+"测试目录清理失败。"+ex.Message);
                    Environment.ExitCode=1;
                    return;
                }
                System.Threading.Thread.Sleep(150);
            }
        }
    }
}

partial class MainWindow
{
    private delegate bool ChildWindow(IntPtr hwnd,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent,ChildWindow callback,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder text,int count);
    // 只向此合成测试窗口内的 WebView2 发送侧键消息，不移动系统指针。
    private void TestSideButton(int button)
    {
        IntPtr target=IntPtr.Zero;
        EnumChildWindows(web.Handle,(hwnd,_)=>{
            var name=new StringBuilder(128);
            GetClassName(hwnd,name,name.Capacity);
            if(name.ToString()!="Chrome_RenderWidgetHostHWND")return true;
            target=hwnd;
            return false;
        },IntPtr.Zero);
        if(target==IntPtr.Zero)throw new Exception("没有找到测试页窗口");
        PostMessage(target,0x20b,(IntPtr)((button<<16)|(button==1?32:64)),(IntPtr)0x00640064);
        PostMessage(target,0x20c,(IntPtr)(button<<16),(IntPtr)0x00640064);
    }
    private async Task TestWindowLayout()
    {
        var folder=Path.Combine(profile,"layout");
        Directory.CreateDirectory(folder);
        async Task<MainWindow> Open()
        {
            var w=new MainWindow(folder){ShowInTaskbar=false,Opacity=0};
            w.Show();
            await Task.Delay(90);
            w.SetWindowTheme("nord");
            return w;
        }
        var area=Screen.FromHandle(Handle).WorkingArea;
        int dpi=(int)GetDpiForWindow(Handle);
        File.WriteAllText(Path.Combine(home,"layout.txt"),$"DPI {dpi} work {area} initial {Bounds} web "+await web.ExecuteScriptAsync("[devicePixelRatio,innerWidth,innerHeight]"));
        var moved=new Rectangle(area.X+29,area.Y+37,Math.Min(area.Width-50,MinimumSize.Width+83),Math.Min(area.Height-60,MinimumSize.Height+52));
        var expected=WindowBounds(new WindowLayout(),area,dpi,false);
        if(Bounds!=expected)throw new Exception($"首次尺寸 {Bounds} 预期 {expected}");
        File.WriteAllText(Path.Combine(folder,"window.txt"),"Normal");
        using(var w=await Open()){
            if(w.Bounds!=expected||w.initialSize!=16)throw new Exception("旧版普通窗口或字号");
            w.workspace.TestLegacySettings();
            w.Bounds=moved;
            moved=w.Bounds;
            w.sidebarWidth=315;
            w.Close();
        }
        using(var w=await Open()){
            if(w.Bounds!=moved)throw new Exception($"重新启动后普通窗口 {w.Bounds} 预期 {moved}");
            if(w.sidebarWidth!=315)throw new Exception("未恢复侧栏宽度");
            w.WindowState=FormWindowState.Maximized;
            await Task.Delay(80);
            w.Close();
        }
        using(var w=await Open()){
            if(w.WindowState!=FormWindowState.Maximized)throw new Exception("重新打开未最大化");
            w.WindowState=FormWindowState.Minimized;
            await Task.Delay(80);
            w.Close();
        }
        using(var w=await Open()){
            if(w.WindowState!=FormWindowState.Maximized)throw new Exception("最大化后最小化关闭，重新打开未最大化");
            w.WindowState=FormWindowState.Normal;
            await Task.Delay(80);
            if(w.Bounds!=moved)throw new Exception($"最大化后还原 {w.Bounds} 预期 {moved}");
            w.WindowState=FormWindowState.Minimized;
            w.Close();
        }
        using(var w=await Open()){
            if(w.WindowState!=FormWindowState.Normal||w.Bounds!=moved)throw new Exception($"最小化关闭后还原 {w.Bounds} 预期 {moved}");
            w.Close();
        }
        var saved=new WindowLayout{Dpi=96,Width=1800,Height=1300,X=60,Y=22};
        var other=new Rectangle(-3100,10,3100,2200);
        if(WindowBounds(saved,other,144,true)!=new Rectangle(-3010,43,2700,1950))throw new Exception("缩放变化");
        saved.X=11000;saved.Y=-2500;saved.Height=5000;
        if(!other.Contains(WindowBounds(saved,other,144,true))||!other.Contains(WindowBounds(saved,other,144,false)))throw new Exception("恢复到可用屏幕");
        File.WriteAllText(Path.Combine(folder,"window.json"),"bad");
        using(var w=await Open()){
            if(w.Bounds!=expected)throw new Exception("损坏配置回退");
            w.Close();
        }
        Activate();web.Focus();
    }
    private async Task TestPhraseOrder(DictionaryWorkspace app)
    {
        Task<string> Run(string command)=>app.View.ExecuteScriptAsync(command);
        async Task Expect(string condition){
            for(int i=0;i<100;i++){
                await Task.Delay(50);
                if(await Run("!organizationBusy()&&!loading&&!$('results').inert&&("+condition+")")=="true")return;
            }
            throw new Exception("短语拖动 "+condition+" "+await Run("[scope,names(),prefs.order,$('orgStatus').textContent,$('warning').textContent]"));
        }
        await Run(@"const files=()=>[...document.querySelectorAll('.phraseFiles button')],
            names=()=>files().map(el=>books[el.dataset.scope].name).join(),
            point=(el,f)=>{const r=el.getBoundingClientRect();return [r.left+r.width/2,r.top+r.height*f]};
            files()[0].click()");
        await Expect("files().length===5&&names().startsWith('默认库,A库,B库,')&&currentRows.length>0");
        await Run("$('results').querySelector('input').click();$('results').querySelector('button').click()");
        await Expect("selection.size===1&&!$('detail').hidden");
        async Task Drag(int from,int to,bool after,bool cancel=false){
            await Run($"files()[{to}].scrollIntoView({{block:'center'}})");
            await Task.Delay(100);
            var pts=json.Deserialize<double[][]>(await Run($"[point(files()[{from}],.5),point(files()[{to}],{(after?".75":".25")})]"));
            async Task Mouse(string type,int index,int buttons){
                await app.View.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    json.Serialize(new {type,x=pts[index][0],y=pts[index][1],button="left",buttons,clickCount=1}));
            }
            await Mouse("mousePressed",0,1);
            await Mouse("mouseMoved",1,1);
            await Task.Delay(80);
            if(cancel)await Run("window.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))");
            await Mouse("mouseReleased",1,0);
        }
        var initial=app.TestOptions;
        await Drag(2,1,false,true);
        await Expect("files()[0].classList.contains('active')&&!$('detail').hidden&&!document.body.classList.contains('sortingBooks')");
        await Drag(2,3,false);
        await Expect("names().startsWith('默认库,A库,B库,')&&!document.querySelector('[data-drop]')");
        if(app.TestOptions!=initial)throw new Exception("取消或跨组拖动不应写入设置");
        await Drag(2,1,false);
        await Expect("names().startsWith('默认库,B库,A库,')&&selection.size===1&&!$('detail').hidden");
        await Drag(0,1,true);
        await Expect("names().startsWith('B库,默认库,A库,')&&files()[1].classList.contains('active')");
        await Run("const expectedSystem=files().slice(3).reverse().map(el=>books[el.dataset.scope].name).join()");
        await Drag(4,3,false);
        await Expect("names()==='B库,默认库,A库,'+expectedSystem");
        await Run("const beforeRefresh=revision;$('refresh').click()");
        await Expect("revision>beforeRefresh&&names()==='B库,默认库,A库,'+expectedSystem");
        if(app.TestStorage.History().Length!=0)throw new Exception("短语库排序不应修改词库");
    }

    private async Task TestWrapText()
    {
        var folder=Directory.CreateDirectory(Path.Combine(profile,"wrap-test")).FullName;
        for(int pass=0;pass<2;pass++){
            using var shell=new Form{ShowInTaskbar=false,Opacity=0,ClientSize=new Size(1980,1220)};
            using var app=new DictionaryWorkspace(home,folder);
            shell.Controls.Add(app.View);
            shell.Show();
            await app.InitializeAsync("nord");
            Task<string> Run(string js)=>app.View.ExecuteScriptAsync(js);
            async Task Expect(string condition){
                for(int i=0;i<100;i++){
                    await Task.Delay(50);
                    if(app.Ready&&await Run("!!("+condition+")")=="true")return;
                }
                throw new Exception("自动换行 "+pass+" "+condition+" "+await Run("[scope,innerWidth,$('warning').textContent,$('wrapText').checked,resultAnchor(),currentRows.length,$('results').scrollTop,$('word').textContent]"));
            }
            async Task Shot(string name){
                if(!UiTestRun.Capture)return;
                await Task.Delay(220);
                using var file=File.Create(Path.Combine(home,"wrap-"+name+".png"));
                await app.View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
            }
            await Expect("revision&&!loading&&!$('results').inert&&currentRows.length");
            await Run("""
              const paneW=$('results'),wrapW=$('wrapText'),rowW=i=>paneW.children[i],cellW=i=>rowW(i).querySelector('[data-col=word]'),
                topW=i=>rowW(i).getBoundingClientRect().top-paneW.getBoundingClientRect().top,
                fitsW=el=>el.clientWidth>0&&el.scrollWidth<=el.clientWidth+1&&el.scrollHeight<=el.clientHeight+1;
              """);
            if(pass==0){
                File.WriteAllText(app.RootsFile,app.TestUser+Environment.NewLine+app.TestUser);
                var dict=Path.Combine(app.TestUser,"data/pinyin/user.dict.yaml");
                File.AppendAllText(dict,new string('A',96)+"\tce shi\t1000\n");
                await Run("$('refresh').click()");
                await Expect("revision>1&&!paneW.inert&&!wrapW.checked");
                await Run("choose(String(books.find(b=>b.origin==='main').id))");
                await Expect("!paneW.inert&&currentRows.some(r=>r.word.length===96)");
                await Run("const longW=currentRows.findIndex(r=>r.word.length===96),normalW=rowW(0).offsetHeight;wrapW.click()");
                await Expect("fitsW(cellW(longW))&&rowW(longW).offsetHeight>normalW&&rowW(0).offsetHeight===normalW");
                await Run("wrapW.click();choose('phraseUsers')");
                await Expect("!paneW.inert&&!wrapW.checked&&currentRows[2]?.code==='mail'&&currentRows[4]?.code==='test2'");
                await Run("const shortW=rowW(0).offsetHeight;wrapW.click()");
                await Expect("wrapW.checked&&rowW(0).offsetHeight===shortW&&cellW(2).offsetHeight>cellW(0).offsetHeight&&fitsW(cellW(3))&&cellW(4).offsetHeight>=cellW(0).offsetHeight*12-1");
                await Shot("phrases");
                await Run("rowW(15).querySelector('input').click();paneW.scrollTop+=topW(15)-70;rowW(15).querySelector('button').click()");
                await Expect("!$('detail').hidden&&selection.size===1&&Math.abs(topW(15)-70)<2");
                await Run("wrapW.click()");
                await Expect("!wrapW.checked&&Math.abs(topW(15)-70)<2&&rowW(4).offsetHeight===shortW");
                await Run("wrapW.click();sizeColumns({...columnWidths(),word:1.6});applyUiTheme('nord-dark')");
                await Expect("Math.abs(topW(15)-70)<2&&selection.size===1&&fitsW(cellW(4))");
                await Shot("detail");
                await Run("$('dismiss').click();$('unselect').click();sizeColumns();paneW.scrollTop+=topW(18)+7;savePosition();choose('all')");
                await Expect("!paneW.inert&&!wrapW.checked");
                await Run("choose('phraseUsers')");
                await Expect("!paneW.inert&&wrapW.checked&&Math.abs(topW(18)+7)<2");
                await Run("rowW(20).querySelector('button').click();paneW.scrollTop+=topW(20)-60");
                await Expect("Math.abs(topW(20)-60)<2&&wrapW.checked");
            }else{
                await Expect("scope==='phraseUsers'&&wrapW.checked&&!$('detail').hidden&&rowW(20).querySelector('.selected')&&Math.abs(topW(20)-60)<2");
                await Run("$('dismiss').click();paneW.scrollTop=0;applyUiTheme('green');document.documentElement.style.fontSize='20px'");
                shell.ClientSize=new Size(1250,960);
                await Expect("fitsW(document.querySelector('footer'))&&fitsW(cellW(4))&&wrapW.offsetWidth>0");
                await Shot("narrow");
                await Run("choose('all')");
                await Expect("!paneW.inert&&!wrapW.checked");
            }
            if(!await app.CanCloseAsync()||app.TestStorage.History().Length!=0)throw new Exception("换行不应写入词库");
        }
    }

    // 只使用工作区公开入口。普通 Form 没有 WDM 窗口、布局文件和标题栏实现。
    private async Task TestResume()
    {
        var folder=Path.Combine(profile,"restore-test");
        Directory.CreateDirectory(folder);
        var nav=Path.Combine(folder,"navigation.json");
        File.WriteAllText(Path.Combine(folder,"appearance.json"),"{\"startup\":{\"mode\":\"last\",\"filters\":true,\"sort\":true}}");
        string temp="",original="";
        // 复用同一个隔离配置和用户目录，反复销毁并新建工作区，避免把页面后退误作重启恢复。
        for(int pass=0;pass<10;pass++){
            using var shell=new Form{ShowInTaskbar=false,Opacity=0,Size=new Size(1420,1050)};
            using var app=new DictionaryWorkspace(home,folder);
            if(pass==4){app.LaunchDomain="pinyin";app.LaunchScope="phraseUsers";}
            shell.Controls.Add(app.View);
            shell.Show();
            await app.InitializeAsync("nord");
            Task<string> Run(string command)=>app.View.ExecuteScriptAsync(command);
            async Task Expect(string condition){
                for(int i=0;i<120;i++){
                    await Task.Delay(50);
                    if(app.Ready&&await Run(condition)=="true")return;
                }
                throw new Exception("恢复测试 "+pass+" "+condition+" "+await Run("[scope,page,sortState,currentRows.length,$('warning').textContent,$('settingsStatus').textContent,$('word').textContent,$('query').value,document.body.dataset.page,$('detail').hidden,$('results').scrollTop,positions.get('temp'),renderedMarks.length]"));
            }
            await Expect("revision>0 && !loading && !$('results').inert && (currentRows.length>0 || !!$('results').querySelector('.empty') || !$('analysis').hidden || !$('library').hidden)");
            if(pass==0){
                File.WriteAllText(app.RootsFile,app.TestUser+Environment.NewLine+app.TestUser);
                temp=Path.Combine(app.TestUser,"data/pinyin/temp.dict.yaml");
                long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                original="---\ncolumns: [text, code, weight, count, created_at]\n...\n"+
                    string.Concat(Enumerable.Range(0,325).Select(i=>$"山海{i}\tshan hai\t800\t2\t{now-90000-i}\n"));
                File.WriteAllText(temp,original);
                var phrases=Path.Combine(app.TestUser,"data","phrases");
                foreach(var name in new[]{"A库","B库"})
                    File.WriteAllText(Path.Combine(phrases,name+".phrases.dict.yaml"),"---\ncolumns: [code,text,weight,position,enabled]\nwind: {kind: phrase_lib, escape: true}\n...\n");
                File.WriteAllText(Path.Combine(phrases,"extra.phrases.toml"),"name='附加组'\n[[phrases]]\ncode='abc'\ntext='示例'\n");
                await Run("$('refresh').click()");
                await Expect("books.some(b=>b.canManageTemp) && !$('results').inert");
                await TestPhraseOrder(app);
                await Run("$('settings').click()");
                await Expect("$('startMode').value==='last' && $('keepSort').checked && !$('keepFilters') && !$('clearRestored') && !('filters' in settingsData.startup)");
                await Run("$('startMode').value='fixed';$('startMode').onchange({target:$('startMode')});$('startScope').value='temp';$('startScope').onchange({target:$('startScope')});$('startOptions').scrollIntoView({block:'center'})");
                await Expect("dirtySettings() && settingsDraft.value.startup.scope==='temp'");
                if(UiTestRun.Capture){
                    using var shot=File.Create(Path.Combine(home,"startup.png"));
                    await app.View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,shot);
                }
                await Run("$('discard').click()");
                await Expect("!dirtySettings() && !savingOptions && settingsData.startup.mode==='last'");
                await Run("$('back').click();choose('temp')");
                await Expect("!$('results').inert && currentRows[0]?.temp?.uses===2");
                await Run("openEditor('move',[currentRows[0]]);$('destination').value=books.find(b=>b.name==='文学补充').id;$('destination').dispatchEvent(new Event('change'));$('cancel').click();openEditor('move',[currentRows[1]])");
                await Expect("!$('apply').disabled && books[buildChange().target].name==='文学补充'");
                await Run("$('cancel').click()");
                await Run("headers.lastUsed.querySelector('button').click();$('query').value='山海';$('minIdle').value='1';search(2)");
                await Expect("page===2 && currentRows[12]?.word==='山海212'");
                await Run("$('results').scrollTop=180;$('results').children[12].querySelector('button').click();$('allRows').click();choose('all')");
                await Expect("!$('results').inert && !sortState.sort && $('query').value==='山海' && !$('minIdle').value");
                await Run("choose('temp')");
                await Expect("page===2 && sortState.sort==='lastUsed' && sortState.descending && $('word').textContent==='山海212' && !$('detail').hidden && positions.get('temp').scroll>0");
                await Run("choose('all')");
                await Expect("!$('results').inert && $('query').value==='山海'");
                await Run("$('clear').click()");
                await Expect("!$('results').inert && !$('query').value");
                await Run("sideNavigate(-1)");
                await Expect("!restoring && $('query').value==='山海'");
                await Run("sideNavigate(1)");
                await Expect("!restoring && !$('query').value");
                await Run("setMatch(true);choose('temp')");
                await Expect("!$('results').inert && !$('query').value && exact && page===0 && $('detail').hidden && $('minIdle').value==='1' && sortState.sort==='lastUsed'");
                await Run("changeDomain('english')");
                await Expect("!changingDomain && domain.id==='english' && !$('results').inert && exact && !$('query').value && !$('minIdle').value");
                await Run("$('query').value='OldQuery';search()");
                await Expect("!$('results').inert && !currentRows.length");
                await Run("changeDomain('pinyin')");
                await Expect("!changingDomain && domain.id==='pinyin' && !$('results').inert && scope==='all' && exact && $('query').value==='OldQuery'");
                await Run("$('clear').click();changeDomain('english')");
                await Expect("!changingDomain && domain.id==='english' && !$('results').inert && !$('query').value && exact");
                await Run("changeDomain('pinyin')");
                await Expect("!changingDomain && domain.id==='pinyin' && !$('results').inert && !$('query').value");
                await Run("choose('temp')");
                await Expect("!$('results').inert && $('minIdle').value==='1' && !$('query').value && exact");
                await Run("$('query').value='山海223';search()");
                await Expect("!$('results').inert && currentRows.length===1 && !JSON.stringify(workspaceSnapshot()).includes('山海')");
                await Run("$('allRows').click();$('settings').click()");
            }else if(pass==1){
                await Expect("[...document.querySelectorAll('.phraseFiles button')].slice(0,3).map(el=>books[el.dataset.scope].name).join()==='B库,默认库,A库'");
                await Expect("scope==='temp' && page===0 && sortState.sort==='lastUsed' && sortState.descending && !$('query').value && !exact && !$('minIdle').value && $('detail').hidden && !selection.size && currentRows.length===100");
                await Run("$('results').querySelector('button').click();$('single-move').click()");
                await Expect("editing && !$('apply').disabled && books[buildChange().target].origin==='main'");
                await Run("$('cancel').click();search(1)");
                await Expect("!$('results').inert && page===1 && currentRows.length===25");
                await Run("$('results').children[10].querySelector('button').click()");
                await Expect("!$('detail').hidden && $('word').textContent==='山海310'");
            }else if(pass==2){
                await Expect("scope==='temp' && !$('query').value && !$('minIdle').value && sortState.sort==='lastUsed' && page===1 && !$('detail').hidden && $('word').textContent==='山海310'");
                await Run("$('settings').click();patchStartup({mode:'fixed',domain:'english',scope:'all',root:rootKey})");
                await Expect("!$('startScope').disabled && [...$('startScope').options].some(o=>o.value==='main/user.dict.yaml')");
                await Run("patchStartup({scope:'main/user.dict.yaml'});$('saveOptions').click()");
                await Expect("!dirtySettings() && !savingOptions");
            }else if(pass==3){
                await Expect("domain.id==='english' && books[+scope]?.origin==='main'");
            }else if(pass==4){
                await Expect("scope==='phraseUsers' && domain.id==='pinyin'");
                await Run("$('settings').click();patchStartup({mode:'last',sort:false});$('saveOptions').click()");
                await Expect("!savingOptions && !dirtySettings()");
                await Run("$('back').click();manage()");
            }else if(pass==5){
                await Expect("!$('library').hidden && !settingsData.startup.sort");
                await Run("startCompare(books.find(b=>b.origin==='main').id,'all')");
                await Expect("!$('analysis').hidden && !!report");
            }else if(pass==6){
                await Expect("!$('analysis').hidden && !!report && books[report.source].origin==='main' && $('pool').value==='all'");
                await Run("$('settings').click();patchStartup({sort:true});$('saveOptions').click()");
                await Expect("!dirtySettings() && !savingOptions");
                await Run("$('back').click();$('summary').querySelector('button:not(:disabled)').click()");
                await Expect("!!slice && !$('results').inert && currentRows.length>0");
            }else if(pass==7){
                await Expect("!slice && !$('results').inert && currentRows.length>0 && $('slice').hidden && !$('query').value");
                await Run("choose(String(books.find(b=>b.name==='文学补充').id))");
                await Expect("!$('results').inert && !slice && currentRows.length===5");
                await Run("headers.weight.querySelector('button').click()");
                await Expect("!$('results').inert && sortState.sort==='weight'");
                await Run("$('settings').click();patchStartup({mode:'fixed',domain:'pinyin',scope:scopeName(scope),root:rootKey});$('saveOptions').click()");
                await Expect("!savingOptions && !dirtySettings()");
                await Run("$('back').click();$('manageLibraries').click();$('renameLibrary').click();$('libraryName').value='改名测试';$('organizerSave').click()");
                await Expect("!pendingLibrary && !loading && books[+scope]?.name==='改名测试' && !$('results').inert");
            }else if(pass==8){
                await Expect("books[+scope]?.name==='改名测试' && sortState.sort==='weight' && sortState.descending");
                await Run("$('settings').click();patchStartup({mode:'all'});$('saveOptions').click()");
                await Expect("!savingOptions && !dirtySettings()");
            }else await Expect("scope==='all' && !$('browse').hidden && !$('results').inert");

            if(!await app.CanCloseAsync())throw new Exception("恢复测试无法关闭 "+pass);
            if(pass==0)File.WriteAllText(temp,original.Split(new[]{"...\n"},StringSplitOptions.None)[0]+"...\n"+
                string.Concat(original.Split('\n').Where(l=>l.StartsWith("山海")).Skip(200).Select(l=>l+"\n")));
            var saved=File.ReadAllText(nav);
            if(new[]{"山海","OldQuery","\"query\"","\"exact\"","\"minIdle\"","\"maxUses\"","@comparison"}.Any(saved.Contains))
                throw new Exception("浏览记录仍包含搜索或筛选条件");
            if(pass==0){
                // 模拟旧版本启用了恢复筛选，旧页码属于筛选结果，不能用于完整列表。
                var views=json.Deserialize<Dictionary<string,Dictionary<string,object>>>(saved);
                var active=views.Values.Single(v=>v["active"] is true);
                var positions=(Dictionary<string,object>)active["positions"];
                positions["temp"]=new {query="旧搜索",exact=true,minIdle=2,maxUses=3,page=1,sort="lastUsed",descending=true};
                File.WriteAllText(nav,json.Serialize(views));
            }
        }
    }

    private async Task TestHostedView()
    {
        string folder=Path.Combine(profile,"hosted");
        Directory.CreateDirectory(folder);
        var settings=Path.Combine(folder,"appearance.json");
        File.WriteAllText(settings,json.Serialize(new {uiTheme="green",font=new {size=19,ui="WdmMissingTestFont",points=72,weight=950},unknown=34}));
        using var shell=new Form{ShowInTaskbar=false,Opacity=0,Size=Size};
        using var page=new DictionaryWorkspace(home,folder);
        string current="";
        bool canToggle=false,approved=false;
        int masks=0;
        page.WindowTheme+=theme=>current=theme;
        page.CaptionSettings+=(open,enabled,tip)=>canToggle=enabled;
        page.CaptionMask+=(dpi,mask)=>{if(dpi==144&&mask?.Length>0)masks++;};
        page.CloseRequested+=()=>approved=true;
        shell.Controls.Add(page.View);
        shell.Show();
        page.UpdateCaption(0,"宿主标题");
        page.TestVersion="0.137.0-beta.1";
        await page.InitializeAsync("nord-dark");
        Task<string> Run(string script)=>page.View.ExecuteScriptAsync(script);
        async Task Expect(string condition)
        {
            for(int i=0;i<160;i++){
                await Task.Delay(50);
                if(page.Ready && await Run(condition)=="true")return;
            }
            throw new Exception("宿主页面未符合预期 "+condition);
        }
        await Expect("$('compatibility').open && loading && books.length===0 && $('versionReason').textContent.includes('0.137.0-beta.1')");
        await Run("$('versionRetry').click()");
        await Expect("$('compatibility').open && !$('compatibility').inert && books.length===0");
        if(File.Exists(page.RootsFile))throw new Exception("不支持的路径被保存");
        File.WriteAllText(page.DomainsFile,"{\"enabled\":[");
        page.TestVersion=Wdm.Core.WindVersion.Minimum;
        await Run("$('versionRetry').click()");
        await Expect("!$('compatibility').open");
        await Expect("!loading && !$('settings').hidden && currentRows.length===100 && caption==='宿主标题' && settingsData.uiTheme==='nord-dark' && settingsData.font.size===19 && settingsData.font.points===72");
        if(!canToggle||current!="nord-dark"||!await page.CanCloseAsync())throw new Exception("初始宿主状态");
        page.UpdateCaption(144,"组合窗口");
        await Expect("captionDpi===144 && $('settings').hidden && caption==='组合窗口'");
        await Run("$('results').querySelector('button').click();$('results').querySelectorAll('input')[1].click();$('results').scrollTop=214");
        await Expect("!$('detail').hidden && selection.size===1 && $('results').scrollTop>0");
        await Run("const snapshot=()=>JSON.stringify([scope,ticket,selection.size,$('word').textContent,$('results').scrollTop]);const prior=snapshot()");
        if(!await page.TrySetUiThemeAsync("nord")||await page.TrySetUiThemeAsync("bad"))throw new Exception("宿主换色");
        await Expect("snapshot()===prior && document.documentElement.dataset.uiTheme==='nord'");
        page.ToggleSettings();
        await Expect("settingsDraft && !$('preferences').hidden && !dirtySettings() && document.querySelector('#themeChoices :checked').value==='nord'");
        await Run("$('themeTab').click()");
        await Expect("!$('fontsReady').hidden && $('uiFamily').value==='WdmMissingTestFont' && $('previewWeightValue').value==='950' && !dirtySettings()");
        for(int i=0;masks==0&&i<30;i++)await Task.Delay(50);
        if(masks==0||!page.SettingsOpen||!canToggle)throw new Exception("宿主标题与设置按钮没有响应");
        await Run("$('generalTab').click();$('defaultWeight').value='1234';$('defaultWeight').oninput()");
        if(await page.TrySetUiThemeAsync("green")||await page.CanCloseAsync())throw new Exception("覆盖草稿");
        await Expect("!!pendingExit && !$('exitGuard').hidden && $('defaultWeight').value==='1234'");
        await Run("$('exitStay').click();$('saveOptions').click()");
        await Expect("!savingOptions && defaultWeight()==='1234' && !dirtySettings()");
        string saved=File.ReadAllText(settings);
        if(!saved.Contains("\"uiTheme\":\"green\"")||!saved.Contains("\"unknown\":34")||!saved.Contains("WdmMissingTestFont"))
            throw new Exception("宿主配色、缺失字体或未编辑字段被改写");
        await Run("$('themeTab').click();document.querySelector('#themeChoices [value=nord-dark]').click()");
        await Expect("dirtySettings() && settingsData.uiTheme==='nord'");
        if(current!="nord-dark"||await page.CanCloseAsync())throw new Exception("宿主未收到预览或关闭确认");
        await Run("$('exitDiscard').click()");
        for(int i=0;!approved&&i<30;i++)await Task.Delay(50);
        if(!approved||current!="nord"||File.ReadAllText(settings)!=saved)throw new Exception("宿主未回退配色或未收到关闭请求");
        shell.Close();
    }

    private async Task CaptureSwatches(string file)
    {
        // 记录每个采样位置及文字颜色，可从同名实窗 PNG 读取渐变和半透明叠加后的实际底色。
        var data=await web.ExecuteScriptAsync(@"(()=>{
            const selectors=['#title','#count','#manage','#domainTabs [aria-pressed=true]','#refresh','#add',
              '#results button.selected [data-col=word]','#results button.selected [data-col=book]',
              '#results .rowWrap:nth-child(2) [data-col=code]','#results .rowWrap:nth-child(2) [data-col=book]',
              '#word','#origin','#other div:first-child p'];
            return {width:innerWidth,height:innerHeight,theme:document.documentElement.dataset.uiTheme,
              items:selectors.map(selector=>{
                const el=document.querySelector(selector),{x,y,width,height}=el.getBoundingClientRect();
                return {selector,x,y,width,height,fg:getComputedStyle(el).color}
              })};
        })()");
        if(data=="null")throw new Exception("截图采样数据 "+file);
        if(UiTestRun.Capture)File.WriteAllText(Path.Combine(home,file+".json"),data);
    }

    private async void RunTest(object? sender,EventArgs args)
    {
        var result=Path.Combine(home,"result.txt");
        async Task Wait(string condition)
        {
            for(int i=0;i<120;i++)
            {
                await Task.Delay(100);
                if(ready && await web.ExecuteScriptAsync(condition)=="true") return;
            }
            throw new Exception("Timeout: "+condition+" ready="+ready+" "+(web.CoreWebView2==null?"":await web.ExecuteScriptAsync("[document.body?.innerText.slice(0,240),document.getElementById('settingsStatus')?.textContent,document.getElementById('orgStatus')?.textContent,document.body.dataset.page]")));
        }
        async Task Capture(string file)
        {
            if(!UiTestRun.Capture)return;
            // 截图仅替换路径输入框的显示值，不触发输入事件，也不修改测试数据目录。
            await web.ExecuteScriptAsync(@"for(const id of ['install','user','profileDir','locationInput']){
                const box=$(id);
                if(box.offsetWidth){box.dataset.beforeCapture=box.value;box.value='C:/Example/'+({install:'WindInput',user:'User',profileDir:'Data',locationInput:'NewData'})[id]}
            }");
            try{
                await Task.Delay(240);
                using var output=File.Create(Path.Combine(home,file+".png"));
                await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,output);
            }
            finally{
                await web.ExecuteScriptAsync("for(const box of document.querySelectorAll('[data-before-capture]')){box.value=box.dataset.beforeCapture;delete box.dataset.beforeCapture}");
            }
        }
        try
        {
            await Wait("document.querySelectorAll('#results button').length===100");
            // 实际按下、松开标签左边缘，确认重复点击不会使输入框失焦或改变外框。
            await web.ExecuteScriptAsync("""
              $('query').blur();
              const queryFrame=()=>{
                const s=getComputedStyle($('query').parentElement);
                return [s.borderColor,s.backgroundColor,s.boxShadow,s.outlineStyle].join();
              },idleFrame=queryFrame();
              let queryBlurs=0;
              $('query').addEventListener('blur',()=>queryBlurs++,{once:true});
              """);
            var edge=json.Deserialize<double[]>(await web.ExecuteScriptAsync("(()=>{const r=$('query').parentElement.getBoundingClientRect();return [r.left+1,r.top+r.height/2]})()"));
            for(int click=0;click<2;click++){
                foreach(var type in new[]{"mousePressed","mouseReleased"}){
                    await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                        json.Serialize(new {type,x=edge[0],y=edge[1],button="left",buttons=type=="mousePressed"?1:0,clickCount=1}));
                    await Wait("document.activeElement===$('query')&&queryFrame()===idleFrame&&queryBlurs===0");
                }
            }
            await web.ExecuteScriptAsync("document.dispatchEvent(new KeyboardEvent('keydown',{key:'f',ctrlKey:true,bubbles:true}))");
            await Wait("document.activeElement===$('query')&&getComputedStyle($('query').parentElement).outlineStyle==='solid'");
            await TestEditorActions();
            if(Environment.GetEnvironmentVariable("WDM_TEST_ACTIONS")=="1"){File.WriteAllText(result,"PASS");return;}
            await TestEntryNotes();
            if(Environment.GetEnvironmentVariable("WDM_TEST_NOTES")=="1"){File.WriteAllText(result,"PASS");return;}
            await TestWrapText();
            if(Environment.GetEnvironmentVariable("WDM_TEST_WRAP")=="1"){File.WriteAllText(result,"PASS");return;}
            await TestPhraseTemplates();
            if(Environment.GetEnvironmentVariable("WDM_TEST_TEMPLATES")=="1"){File.WriteAllText(result,"PASS");return;}
            await TestCodeInspection();
            if(Environment.GetEnvironmentVariable("WDM_TEST_INSPECTION")=="1"){File.WriteAllText(result,"PASS");return;}
            await TestRecords();
            if(Environment.GetEnvironmentVariable("WDM_TEST_RECORDS")=="1"){File.WriteAllText(result,"PASS");return;}
            await TestAdditions();
            if(Environment.GetEnvironmentVariable("WDM_TEST_ADDITIONS")=="1"){File.WriteAllText(result,"PASS");return;}
            if(Environment.GetEnvironmentVariable("WDM_TEST_WORKSPACE")=="1"){await TestWorkspace();File.WriteAllText(result,"PASS");return;}
            if(Environment.GetEnvironmentVariable("WDM_TEST_RESUME")=="1"){await TestResume();File.WriteAllText(result,"PASS");return;}
            await TestWindowLayout();
            await Wait("settingsData.font.size===14 && !document.querySelector('#themeChoices input:not([value])')");
            if(_customFrame)_settingsButton.PerformClick();else await web.ExecuteScriptAsync("$('settings').click()");
            await Wait("!$('preferences').hidden && $('settings').hidden===(captionDpi>0) && $('defaultWeight').value==='1000' && $('lowercaseEnglishCode').checked");
            await web.ExecuteScriptAsync("document.activeElement.blur()");
            await Capture("settings");
            await web.ExecuteScriptAsync(@"const press=(key,extra={},target=document.activeElement)=>target.dispatchEvent(new KeyboardEvent('keydown',{key,...extra,cancelable:true,bubbles:true}));
              const mod=key=>press(key,{ctrlKey:true});
              const binding=id=>document.querySelector('[data-binding='+id+']');
              const setNumber=(id,n)=>{$(id).value=n;$(id).dispatchEvent(new Event('input',{bubbles:true}))};
              const pickTheme=id=>document.querySelector('#themeChoices input[value='+id+']').click();
              $('themeTab').click();");
            await Wait("!$('fontsReady').hidden && !dirtySettings() && $('themeChoices').children.length===3");
            await Capture("appearance");
            await web.ExecuteScriptAsync("pickTheme('nord-dark');setNumber('uiSize',21);$('aboutTab').click();$('saveOptions').click()");
            await Wait("document.activeElement===$('uiSize') && !$('themePrefs').hidden && !savingOptions");
            if(File.Exists(workspace.InterfaceFile)||_windowTheme!="nord-dark")throw new Exception("预览不应写配置");
            await web.ExecuteScriptAsync("$('keyTab').click();$('back').click()");
            await Wait("!!pendingExit && !$('exitGuard').hidden");
            await web.ExecuteScriptAsync("press('Escape');$('aboutTab').click()");
            await Wait("!pendingExit && !$('settingsActions').hidden && $('uiSize').value==='21'");
            Close();
            await Wait("pendingExit?.reason==='close'");
            await web.ExecuteScriptAsync("$('exitStay').click();$('discard').click();$('keyTab').click()");
            await Wait("!dirtySettings() && document.documentElement.dataset.uiTheme==='nord' && $('uiSize').value==='14'");
            await web.ExecuteScriptAsync("$('aboutTab').click()");
            await Wait("settingsTab==='about' && !$('aboutPrefs').textContent.includes('本机数据') && !$('aboutData')");
            await Wait("$('currentRelease').textContent==='" + WdmInfo.Version + "'");
#if WDM_STABLE
            await Wait("$('currentRelease').parentElement.textContent.includes('正式版')");
#else
            await Wait("$('currentRelease').parentElement.textContent.includes('预览版')");
#endif
            await Capture("about");
            await web.ExecuteScriptAsync("$('storageTab').click()");
            await Wait("settingsTab==='storage' && !!usageInfo && $('profileDir').value.includes('TestProfile') && $('profileSize').textContent.includes('共') && +$('backupLimit').value===5 && +$('cacheLimit').value===5 && !$('cacheLimit').closest('details') && $('cacheLimit').offsetWidth>0 && $('clearWebCache').offsetWidth>0 && $('limitTrack').hidden");
            await web.ExecuteScriptAsync("$('changeProfile').click();$('locationInput').value=$('profileDir').value+'-new';$('scheduleLocation').click()");
            await Wait("!$('pendingLocation').hidden && $('locationNote').textContent.includes('-new')");
            await web.ExecuteScriptAsync("$('undoLocation').click()");
            await Wait("$('pendingLocation').hidden");
            var adopt=Directory.CreateDirectory(Path.Combine(UiTestRun.Root,"adopt")).FullName;
            File.WriteAllText(Path.Combine(adopt,"appearance.json"),"{\"uiTheme\":\"green\"}");
            await web.ExecuteScriptAsync("$('useProfile').click();$('locationInput').value="+json.Serialize(adopt)+";$('scheduleLocation').click()");
            await Wait("!$('locationReview').hidden && $('locationReview').textContent.includes('旧版') && !$('scheduleLocation').disabled && $('pendingLocation').hidden");
            await Capture("existing-profile");
            await web.ExecuteScriptAsync("$('locationInput').dispatchEvent(new Event('input'));$('scheduleLocation').click()");
            await Wait("!$('locationReview').hidden && !$('scheduleLocation').disabled");
            await web.ExecuteScriptAsync("$('scheduleLocation').click()");
            await Wait("!$('pendingLocation').hidden && $('locationNote').textContent.includes('待切换') && $('locationEdit').hidden");
            if(File.Exists(Path.Combine(adopt,"wdm-profile.json")))throw new Exception("提前修改了目标目录");
            await web.ExecuteScriptAsync("$('undoLocation').click()");
            await Wait("$('pendingLocation').hidden");
            await web.ExecuteScriptAsync("$('useProfile').click();$('locationInput').value='bad';$('scheduleLocation').click()");
            await Wait("!!$('folderError').textContent && $('pendingLocation').hidden");
            await web.ExecuteScriptAsync("$('dismissLocation').click()");
            await Wait("$('locationEdit').hidden && !$('folderError').textContent");
            await web.ExecuteScriptAsync("$('clearWebCache').click();$('cacheCancel').click();$('clearWebCache').click();$('cacheConfirm').click()");
            await Wait("!$('clearWebCache').disabled && $('storageStatus').textContent.includes('已清理')");
            await web.ExecuteScriptAsync("$('manageData').click()");
            await Wait("dataDialog.open && cleanupPreview && !cleanupPreview.plan.count && $('previewCleanup').disabled && !$('dataDialog').querySelector('[data-local-folder]')");
            await web.ExecuteScriptAsync("$('dataClose').click()");
            await web.ExecuteScriptAsync("$('keyTab').click()");
            if(_windowTheme!="nord"||File.Exists(workspace.InterfaceFile))throw new Exception("配色取消");

            await Wait("!$('keyPrefs').hidden && $('keyList').children.length===4 && $('keyList').querySelectorAll('[data-binding]').length===15 && getComputedStyle($('keyList')).gridTemplateColumns.split(' ').length===2 && $('keyPrefs').scrollWidth<=$('keyPrefs').clientWidth");
            await Wait("[...document.querySelectorAll('.keyActions,.keyRow button')].every(el=>el.scrollWidth<=el.clientWidth+1)");
            await Wait("[...document.querySelectorAll('.keyActions .icon')].every(el=>el.disabled && getComputedStyle(el).visibility==='hidden')");
            await Capture("shortcuts");
            await web.ExecuteScriptAsync("const savedKeys=settingsData.shortcuts;settingsData.shortcuts={search:'Ctrl+H',edit:''};initShortcuts()");
            await Wait("bindings.search==='Ctrl+H' && bindings.history==='' && bindings.edit===''");
            await web.ExecuteScriptAsync("settingsData.shortcuts=savedKeys;initShortcuts()");
            await Wait("bindings.search==='Ctrl+F' && bindings.history==='Ctrl+H'");
            // 独立列出所有同功能入口，防止实现中漏掉某个按钮时测试仍然通过。
            await web.ExecuteScriptAsync(@"
              const hintTargets={
                search:['#query'],searchAll:['#everywhere'],match:['#mode button:first-child','#mode button:last-child'],
                add:['#add'],edit:['#single-edit'],save:['#apply','#saveOptions'],refresh:['#refresh'],
                manage:['#manage','#toLibrary'],newLibrary:['#newLibrary','#newUserBook'],
                history:['#history'],compare:['#compare','#toCompare','#compareCurrent'],
                phrases:['#books [data-scope=phrase]'],settings:['#settings','#back']
              };
              const customHints=Object.fromEntries(Object.keys(keyDefaults).map((id,i)=>[id,'Alt+'+String.fromCharCode(65+i)]));
              const noHints=Object.fromEntries(Object.keys(keyDefaults).map(id=>[id,'']));
              function checkHints(expected){
                const row=currentRows.find(r=>books[r.book].editable);
                singleActions(row,books[row.book]);
                navigation();
                return Object.entries(hintTargets).every(([id,targets])=>targets.every(selector=>{
                  const el=document.querySelector(selector),key=expected[id];
                  if(!el||!el.title)return false;
                  const aria=[el.id==='back'?'Escape':'',key.replace('Ctrl+','Control+')].filter(Boolean).join(' ');
                  return (el.getAttribute('aria-keyshortcuts')||'')===aria &&
                    (key?el.title.endsWith(key+')'):!el.title.includes('+')&&!/\bF\d/.test(el.title));
                })) && document.querySelector('.search').title===$('query').title &&
                  $('hint').textContent===expected.search && $('back').title.includes('Esc') &&
                  !$('quickSave').hasAttribute('aria-keyshortcuts');
              }
              function changeKeys(keys){
                for(const [id,key] of Object.entries(keys)){
                  binding(id).click();
                  if(key)press(key.slice(-1),{altKey:true});else press('Delete');
                }
              }");
            await Wait("checkHints(keyDefaults) && binding('back').title.includes('Alt+←') && binding('forward').title.includes('Alt+→')");
            await web.ExecuteScriptAsync("changeKeys(customHints)");
            await Wait("dirtySettings() && checkHints(keyDefaults) && binding('back').title.includes(customHints.back)");
            await web.ExecuteScriptAsync("$('saveOptions').click()");
            await Wait("!savingOptions && !dirtySettings() && checkHints(customHints)");
            if(_customFrame&&_settingsTip.GetToolTip(_settingsButton)!=json.Deserialize<string>(await web.ExecuteScriptAsync("$('settings').title")))
                throw new Exception("标题栏快捷键提示未更新");
            await web.ExecuteScriptAsync("changeKeys(noHints);$('saveOptions').click()");
            await Wait("!savingOptions && !dirtySettings() && checkHints(noHints) && $('hint').hidden");
            await web.ExecuteScriptAsync("$('keyReset').click();$('saveOptions').click()");
            await Wait("!savingOptions && !dirtySettings() && checkHints(keyDefaults)");
            await web.ExecuteScriptAsync("binding('search').click();mod('n')");
            await Wait("$('keyHint').textContent.includes('新增') && binding('add').closest('.keyConflict') && bindings.search==='Ctrl+F'");
            await web.ExecuteScriptAsync("mod('c')");
            await Wait("$('keyHint').textContent.includes('常用操作')");
            await web.ExecuteScriptAsync("press('Escape')");
            await Wait("!$('preferences').hidden && !binding('search').classList.contains('listening') && !document.querySelector('.keyConflict')");
            await web.ExecuteScriptAsync("binding('search').click();mod('k')");
            await Wait("settingsDraft.value.shortcuts.search==='Ctrl+K' && bindings.search==='Ctrl+F' && $('hint').textContent==='Ctrl+F' && getComputedStyle(binding('search').nextElementSibling).visibility==='visible'");
            await web.ExecuteScriptAsync("$('saveOptions').click()");
            await Wait("!savingOptions && bindings.search==='Ctrl+K' && $('hint').textContent==='Ctrl+K' && !dirtySettings()");
            if(!File.ReadAllText(workspace.InterfaceFile).Contains("Ctrl+K"))throw new Exception("快捷键保存");
            await web.ExecuteScriptAsync("preferenceMessage({settings:"+File.ReadAllText(workspace.InterfaceFile)+",caption,defaultInstall:defaults.install,defaultUser:defaults.user})");
            await Wait("bindings.search==='Ctrl+K' && $('hint').textContent==='Ctrl+K'");
            await web.ExecuteScriptAsync("mod('f')");
            await Wait("!$('preferences').hidden");
            await web.ExecuteScriptAsync("mod('k')");
            await Wait("!$('browse').hidden && document.activeElement===$('query')");
            await web.ExecuteScriptAsync("press('n',{ctrlKey:true,isComposing:true})");
            await Wait("!editing");
            await web.ExecuteScriptAsync("choose(String(books.find(b=>b.origin==='sub').id));$('query').value='星河';mod('e')");
            await Wait("exact && !$('results').inert && $('mode').querySelector('[data-match=exact]').getAttribute('aria-pressed')==='true'");
            await web.ExecuteScriptAsync("const ctrlShift=key=>press(key,{ctrlKey:true,shiftKey:true});ctrlShift('f')");
            await Wait("scope==='all' && exact && $('query').value==='星河' && document.activeElement===$('query') && !$('results').inert");
            await web.ExecuteScriptAsync("$('query').value='';mod('e')");
            await Wait("!exact && !$('results').inert");
            await web.ExecuteScriptAsync("mod('m')");
            await Wait("!$('library').hidden");
            await web.ExecuteScriptAsync("mod('d')");
            await Wait("!$('analysis').hidden && report!==null");
            await web.ExecuteScriptAsync("mod('p')");
            await Wait("phraseMode() && !$('results').inert");
            await web.ExecuteScriptAsync("choose('phraseUsers');$('query').value='date';ctrlShift('f')");
            await Wait("scope==='phrase' && $('query').value==='date' && !$('results').inert");
            await web.ExecuteScriptAsync("choose('all')");
            await Wait("!phraseMode() && !$('results').inert && $('query').value==='date' && currentRows.length===2 && $('results').innerText.includes('系统短语') && $('results').innerText.includes('停用')");
            await web.ExecuteScriptAsync("$('query').value='SpaceTools';mod('e')");
            await Wait("exact && !$('results').inert && currentRows.length===2 && currentRows.every(r=>r.phrase) && $('results').innerText.includes('短语')");
            await web.ExecuteScriptAsync("$('results').querySelector('button').click();press('F2')");
            await Wait("editing && $('phraseText').value==='SpaceTools' && $('phraseEnabled').value==='1' && $('editTitle').textContent==='编辑短语'");
            await web.ExecuteScriptAsync("$('cancel').click();choose('system')");
            await Wait("!$('results').inert && $('query').value==='SpaceTools' && !currentRows.length");
            await web.ExecuteScriptAsync("mod('p')");
            await Wait("scope==='phrase' && exact && $('query').value==='SpaceTools' && !$('results').inert && currentRows.length===2");
            await web.ExecuteScriptAsync("choose('all');$('query').value='清风徐来';search()");
            await Wait("!$('results').inert && currentRows.length===1 && $('coverage').textContent.includes('仅短语收录') && !$('quick').hidden");
            await web.ExecuteScriptAsync("$('query').value='清风';mod('e')");
            await Wait("!exact && !$('results').inert && currentRows.length===2");
            await web.ExecuteScriptAsync("$('allRows').click()");
            await Wait("selection.size===2 && $('move').hidden && !$('weights') && $('remove').hidden && $('selectedCount').textContent.includes('分开操作')");
            await web.ExecuteScriptAsync("$('unselect').click();$('clear').click()");
            await Wait("!$('results').inert && currentRows[0].word==='星河'");
            await web.ExecuteScriptAsync("mod('n')");
            await Wait("editing && actionOpen==='add'");
            await web.ExecuteScriptAsync("mod('m');press('F5')");
            await Wait("editing && actionOpen==='add' && !loading");
            await web.ExecuteScriptAsync("press('Escape');mod(',');binding('search').click();press('Delete')");
            await Wait("!$('preferences').hidden && !settingsDraft.value.shortcuts.search && bindings.search==='Ctrl+K'");
            await web.ExecuteScriptAsync("binding('add').click();mod('f');binding('search').nextElementSibling.click()");
            await Wait("settingsDraft.value.shortcuts.add==='Ctrl+F' && !settingsDraft.value.shortcuts.search && $('keyHint').textContent.includes('新增')");
            await web.ExecuteScriptAsync("binding('add').nextElementSibling.click();binding('search').nextElementSibling.click();binding('refresh').click();press('F7')");
            await Wait("settingsDraft.value.shortcuts.search==='Ctrl+F' && settingsDraft.value.shortcuts.refresh==='F7'");
            await web.ExecuteScriptAsync("$('keyReset').click();mod('s')");
            await Wait("!savingOptions && bindings.refresh==='F5' && bindings.search==='Ctrl+F' && !dirtySettings()");

            await web.ExecuteScriptAsync("$('themeTab').click()");
            await Wait("!$('fontsReady').hidden && Object.keys(fontList).length>1");
            await web.ExecuteScriptAsync("const variable=Object.keys(fontList).find(k=>k==='Segoe UI Variable')||Object.keys(fontList).find(k=>fontList[k].some(a=>a.tag==='wght'));$('uiFamily').value=variable;$('uiFamily').onchange()");
            await Wait("!!document.querySelector('#axisList input[type=range]')");
            await web.ExecuteScriptAsync("const axis=document.querySelector('#axisList input[type=range]:enabled');axis.value=485;axis.oninput();$('points').value=33;$('points').oninput({target:$('points')});$('saveOptions').click()");
            await Wait("document.documentElement.style.getPropertyValue('--weight-body')==='485' && $('word').style.fontSize==='33px'");
            await web.ExecuteScriptAsync(@"const sidebarStyle=()=>getComputedStyle($('domainTabs').firstChild);
              const fontSnapshot=JSON.stringify(settingsData.font);
              press('End',{},$('sidebarGrip'));
              const wideSize=parseFloat(sidebarStyle().fontSize),wideWeight=+sidebarStyle().fontWeight;
              press('Home',{},$('sidebarGrip'));");
            await Wait("parseFloat(sidebarStyle().fontSize)<wideSize && +sidebarStyle().fontWeight>wideWeight && JSON.stringify(settingsData.font)===fontSnapshot");
            await web.ExecuteScriptAsync(@"const axisTest={ui:'Test',size:16,axes:{wdth:100,opsz:15}};
              const testAxes=[{tag:'wdth',min:75,default:100,max:125},{tag:'opsz',min:8,default:12,max:24}];
              applySidebarFont(axisTest,UiType.resolve(axisTest,testAxes),testAxes)");
            await Wait("sidebarStyle().fontVariationSettings.includes('wdth') && sidebarStyle().fontVariationSettings.includes('92') && sidebarStyle().fontVariationSettings.includes('opsz')");
            await web.ExecuteScriptAsync("press('Enter',{},$('sidebarGrip'));applyFonts()");
            await Capture("fonts");
            if(_customFrame&&_captionMask==null)throw new Exception("标题字体");
            await web.ExecuteScriptAsync("$('fontReset').click();$('saveOptions').click()");
            await Wait("!savingOptions && !dirtySettings() && settingsData.font.size===14");
            await web.ExecuteScriptAsync("$('generalTab').click();$('back').click()");
            await web.ExecuteScriptAsync("$('results').querySelector('button').click()");
            await Wait("$('other').children.length===4");
            await web.ExecuteScriptAsync(@"const titleBox=$('word'), titleSize=()=>parseFloat(getComputedStyle(titleBox).fontSize),
                expandedTitle=()=>getComputedStyle(titleBox).overflowY==='visible' &&
                  titleBox.getBoundingClientRect().right<$('dismiss').getBoundingClientRect().left &&
                  titleBox.getBoundingClientRect().bottom<=$('origin').getBoundingClientRect().top+.1 &&
                  $('detail').scrollWidth<=$('detail').clientWidth;
                $('results').querySelectorAll('button')[4].click()");
            await Wait("titleBox.textContent==='不好说' && expandedTitle() && titleSize()===settingsData.font.points && $('other').children.length===1");
            await Capture("detail-short");
            await web.ExecuteScriptAsync("$('results').querySelector('button').click()");
            await Wait("$('other').children.length===4 && expandedTitle()");
            var originalTheme=workspace.UiTheme;
            if(UiTestRun.Capture)await web.ExecuteScriptAsync("$('books').scrollTop=0;$('query').blur()");
            foreach(var theme in WdmInfo.Themes){
                if(!await workspace.TrySetUiThemeAsync(theme))throw new Exception("切换配色 "+theme);
                await Wait($"document.documentElement.dataset.uiTheme==='{theme}' && !$('detail').hidden && $('other').children.length===4");
                if(_windowTheme!=theme)throw new Exception("标题配色 "+theme);
                var file=theme=="nord"?"browse":theme=="green"?"browse-green":"browse-dark";
                await Capture(file);
                await CaptureSwatches(file);
            }
            if(!await workspace.TrySetUiThemeAsync(originalTheme))throw new Exception("还原配色");
            await web.ExecuteScriptAsync(@"const rows=()=>Array.from(document.querySelectorAll('#results button.columns'));
              const act=(n,opts={})=>rows()[n].dispatchEvent(new MouseEvent('click',{bubbles:true,...opts}));
              const side=n=>window.dispatchEvent(new MouseEvent('mouseup',{button:n}));
              const sortBy=key=>document.querySelector('[data-sort='+key+']').click();
              $('dismiss').click();act(1,{ctrlKey:true});act(4,{shiftKey:true});act(7,{ctrlKey:true});");
            await Wait("selection.size===5 && $('batch').getBoundingClientRect().bottom<=$('tablebox').getBoundingClientRect().top && getComputedStyle(rows()[0].parentElement).backgroundColor!==getComputedStyle(rows()[1].parentElement).backgroundColor");
            await Capture("batch");
            await web.ExecuteScriptAsync(@"const headFor=key=>document.querySelector('[data-sort='+key+']');
              const columnCenter=el=>{const r=el.getBoundingClientRect();return [Math.round(r.x+r.width/2),Math.round(r.y+r.height/2)]};
              const cellsMatch=()=>[...document.querySelectorAll('.labels>[data-col]:not([hidden])')].every((h,i)=>{
                const c=rows()[0].children[i],a=h.getBoundingClientRect(),b=c.getBoundingClientRect();
                return h.dataset.col===c.dataset.col && Math.abs(a.left-b.left)<1 && Math.abs(a.right-b.right)<1;
              });
              const tableStyle=getComputedStyle($('tablebox')), resultWidth=$('results').clientWidth;
              $('results').scrollTop=120");
            await Wait("tableStyle.borderLeftWidth==='0px' && tableStyle.boxShadow==='none' && $('results').classList.contains('scrolling') && cellsMatch()");
            await Wait("!$('results').classList.contains('scrolling') && $('results').clientWidth===resultWidth");
            async Task DragColumn(string key,string to)
            {
                var p=json.Deserialize<int[]>(await web.ExecuteScriptAsync($"[...columnCenter(headFor('{key}')),...columnCenter(headFor('{to}'))]"));
                await Drag(p[0],p[1],p[2],p[3]);
            }
            async Task ResizeColumn(string key,int dx)
            {
                var p=json.Deserialize<int[]>(await web.ExecuteScriptAsync($"columnCenter(headFor('{key}').nextElementSibling)"));
                await Drag(p[0],p[1],p[0]+dx,p[1]);
            }
            await Wait("columnOrder(['code','word','weight']).join()==='code,word,weight,book,status' && columnWidths([26,32,12,30]).weight===.8 && columnWidths([26,32,12,30]).status===1");
            await DragColumn("weight","word");
            await Wait("resultColumns.join()==='weight,word,code,book' && !sortState.sort && selection.size===5 && Math.abs($('results').scrollTop-120)<1 && cellsMatch()");
            if(!workspace.TestStorage.ReadBookOptions().Contains("\"columnOrder\":[\"weight\",\"word\",\"code\",\"book\",\"status\"]"))throw new Exception("未保存列顺序");
            var resizePoint=json.Deserialize<int[]>(await web.ExecuteScriptAsync("columnCenter(headFor('weight').nextElementSibling)"));
            await Drag(resizePoint[0],resizePoint[1],resizePoint[0]+15,resizePoint[1]);
            await Wait("prefs.widths.weight>1 && prefs.widths.word===1 && prefs.widths.code===1 && cellsMatch()");
            for(int i=0;i<30&&!workspace.TestOptions.Contains("\"widths\"");i++)await Task.Delay(50);
            if(!workspace.TestOptions.Contains("\"widths\""))throw new Exception("拖动列宽未提交");
            await web.ExecuteScriptAsync("$('settings').click();$('themeTab').click();$('resetWidths').click();$('density').value='compact';$('density').dispatchEvent(new Event('change'));pickTheme('green')");
            await Wait("settingsDraft.value.resetWidths && settingsDraft.value.uiTheme==='green' && settingsDraft.value.density==='compact' && prefs.widths.weight>1 && document.documentElement.dataset.density==='normal'");
            var originalInterface=File.ReadAllText(workspace.InterfaceFile);
            var originalLayout=workspace.TestStorage.ReadBookOptions();
            using(var locked=new FileStream(workspace.TestStorage.SettingsFile,FileMode.Open,FileAccess.Read,FileShare.Read)){
                await web.ExecuteScriptAsync("$('saveOptions').click()");
                await Wait("!savingOptions && $('settingsStatus').dataset.state==='error' && settingsDraft.value.resetWidths && dirtySettings()");
                if(File.ReadAllText(workspace.InterfaceFile)!=originalInterface||workspace.TestStorage.ReadBookOptions()!=originalLayout)throw new Exception("列表提交失败未回退");
            }
            File.WriteAllText(workspace.TestStorage.SettingsFile,originalLayout+" ");
            await web.ExecuteScriptAsync("$('saveOptions').click()");
            await Wait("!savingOptions && $('settingsStatus').textContent.includes('其他窗口')");
            if(workspace.TestStorage.ReadBookOptions()!=originalLayout+" ")throw new Exception("覆盖其他窗口");
            File.WriteAllText(workspace.TestStorage.SettingsFile,originalLayout);
            await web.ExecuteScriptAsync("$('saveOptions').click()");
            await Wait("!savingOptions && !prefs.widths && prefs.density==='compact' && settingsData.uiTheme==='green' && !dirtySettings()");
            if(workspace.ReadTestTheme()!="green"||!workspace.TestStorage.ReadBookOptions().Contains("compact"))throw new Exception("保存列表和配色");
            await web.ExecuteScriptAsync("pickTheme('nord');$('density').value='normal';$('density').dispatchEvent(new Event('change'));$('back').click();$('exitSave').click()");
            await Wait("!settingsDraft && !$('browse').hidden && selection.size===5 && Math.abs($('results').scrollTop-120)<1 && cellsMatch()");
            await web.ExecuteScriptAsync("$('results').scrollTop=0");
            await DragColumn("word","weight");
            await Wait("resultColumns.join()==='word,weight,code,book' && selection.size===5 && cellsMatch()");
            await DragColumn("code","word");
            await Wait("resultColumns.join()==='code,word,weight,book' && cellsMatch() && !sortState.sort");
            await Capture("columns");
            await web.ExecuteScriptAsync("act(7,{ctrlKey:true});act(0,{ctrlKey:true});act(2,{ctrlKey:true,shiftKey:true})");
            await Wait("selection.size===5 && !selection.has(keyOf(currentRows[7]))");
            await web.ExecuteScriptAsync("$('unselect').click()");
            await DragColumn("weight","weight");
            await Wait("!$('results').inert && currentRows[0].weight==='8600' && rows()[0].firstChild.textContent===currentRows[0].code && cellsMatch()");
            await web.ExecuteScriptAsync("sortBy('weight')");
            await Wait("!$('results').inert && currentRows[0].weight==='1'");
            await web.ExecuteScriptAsync("sortBy('code')");
            await Wait("!$('results').inert && currentRows[0].code==='bai chuan gui hai'");
            await web.ExecuteScriptAsync("sortBy('code')");
            await Wait("!$('results').inert && currentRows[0].code==='zhao yang'");
            await Wait("!$('results').classList.contains('scrolling') && cellsMatch()");
            await Capture("sort");
            await web.ExecuteScriptAsync("sortBy('code')");
            await Wait("!$('results').inert && currentRows[0].word==='星河'");
            await web.ExecuteScriptAsync("choose('phrase')");
            await Wait("currentRows.length===100 && currentRows[0]?.word==='清风徐来' && $('compareCurrent').hidden && $('lookup').hidden");
            await Wait("rows()[0].firstChild.textContent==='wind' && headFor('word').textContent==='短语' && cellsMatch()");
            await web.ExecuteScriptAsync("$('settings').click();$('resetColumns').click();$('discard').click()");
            await Wait("resultColumns.join()==='code,word,weight,book,status' && !dirtySettings()");
            await web.ExecuteScriptAsync("$('resetColumns').click();$('back').click();$('exitSave').click()");
            await Wait("resultColumns.join()==='word,code,weight,book,status' && cellsMatch()");
            await Capture("phrases");
            await web.ExecuteScriptAsync(@"const rectOf=k=>headFor(k).parentElement.getBoundingClientRect(),
                columnState=()=>Object.fromEntries(resultColumns.map(k=>[k,rectOf(k)])),
                samePx=(a,b)=>Math.abs(a-b)<1,
                movedTogether=(before,key,dx)=>resultColumns.every((k,i)=>
                  samePx(rectOf(k).width,before[k].width+(k===key?dx:0)) &&
                  samePx(rectOf(k).x,before[k].x+(i>resultColumns.indexOf(key)?dx:0)));
                const beforeLast=columnState()");
            await ResizeColumn("status",-24);
            await Wait("movedTogether(beforeLast,'status',-24) && prefs.widths.status<1 && cellsMatch()");
            await DragColumn("status","word");
            await Wait("resultColumns.join()==='status,word,code,weight,book' && samePx(rectOf('status').width,beforeLast.status.width-24) && !sortState.sort && cellsMatch()");
            await DragColumn("book","word");
            await Wait("resultColumns.join()==='status,book,word,code,weight' && !sortState.sort && cellsMatch()");
            await web.ExecuteScriptAsync("const oldColumnRevision=revision; $('refresh').click()");
            await Wait("revision!==oldColumnRevision && !loading && !$('results').inert && resultColumns.join()==='status,book,word,code,weight' && samePx(rectOf('status').width,beforeLast.status.width-24) && cellsMatch()");
            await web.ExecuteScriptAsync("sortBy('status')");
            await Wait("!$('results').inert && sortState.sort==='status' && currentRows[0].phrase.issue==='停用' && rows()[0].firstChild.dataset.col==='status' && cellsMatch()");
            await Capture("columns-reordered");
            await web.ExecuteScriptAsync("sortBy('status')");
            await Wait("!$('results').inert && sortState.descending");
            await web.ExecuteScriptAsync("sortBy('status')");
            await Wait("!$('results').inert && !sortState.sort && cellsMatch()");
            await web.ExecuteScriptAsync("choose('all')");
            await Wait("!$('results').inert && resultColumns.join()==='book,word,code,weight' && cellsMatch()");
            await web.ExecuteScriptAsync("choose('phrase')");
            await Wait("!$('results').inert && resultColumns.join()==='status,book,word,code,weight' && samePx(rectOf('status').width,beforeLast.status.width-24) && cellsMatch()");
            await web.ExecuteScriptAsync("$('settings').click();$('themeTab').click()");
            await Wait("$('listPreview').firstChild.firstChild.dataset.col==='status' && $('listPreview').firstChild.children.length===5");
            await web.ExecuteScriptAsync("$('resetColumns').click();$('resetWidths').click();$('back').click();$('exitSave').click()");
            await Wait("!settingsDraft && !prefs.widths && !prefs.columnOrder && resultColumns.join()==='word,code,weight,book,status' && cellsMatch()");
            await DragColumn("code","word");
            await Wait("resultColumns.join()==='code,word,weight,book,status' && cellsMatch()");
            await ResizeColumn("weight",-180);
            await Wait("prefs.widths.weight<1 && cellsMatch()");
            await web.ExecuteScriptAsync("const beforeWord=columnState()");
            await ResizeColumn("word",115);
            await Wait("movedTogether(beforeWord,'word',115) && cellsMatch() && $('results').scrollWidth>$('results').clientWidth");
            await web.ExecuteScriptAsync("$('results').scrollLeft=300");
            await Wait("$('results').scrollLeft>15 && cellsMatch()");
            await Capture("columns-scrolled");
            await web.ExecuteScriptAsync("$('results').scrollLeft=0");
            await Wait("cellsMatch() && $('columnHeader').scrollLeft===0");
            await web.ExecuteScriptAsync("$('settings').click();$('resetColumns').click();$('resetWidths').click();$('back').click();$('exitSave').click()");
            await Wait("!settingsDraft && !prefs.widths && !prefs.columnOrder && resultColumns.join()==='word,code,weight,book,status' && cellsMatch()");
            await web.ExecuteScriptAsync(@"const statusAt=i=>rows()[i].querySelector('[data-col=status]'),
                sourceAt=i=>rows()[i].querySelector('[data-col=book]');
                choose('phraseUsers')");
            await Wait("!$('results').inert && currentRows[0].code==='wind' && headFor('book').textContent==='来源' && headFor('status').title.startsWith('停用优先') && cellsMatch()");
            await web.ExecuteScriptAsync("sortBy('status')");
            await Wait("!$('results').inert && currentRows.slice(0,4).map(r=>r.code).join()==='date,test103,test104,test105' && currentRows.slice(0,3).every(r=>r.phrase.issue==='停用') && !currentRows[3].phrase.issue && statusAt(0).innerText.includes('覆盖') && statusAt(0).innerText.includes('停用') && sourceAt(0).innerText==='默认库' && cellsMatch()");
            await Capture("phrase-status");
            await web.ExecuteScriptAsync("$('tablebox').style.flex='0 0 320px'");
            await Wait("cellsMatch() && $('results').scrollWidth<=$('results').clientWidth && statusAt(0).scrollWidth<=statusAt(0).clientWidth && statusAt(0).scrollHeight<=rows()[0].clientHeight && sourceAt(0).lastChild.scrollWidth<=sourceAt(0).lastChild.clientWidth");
            await Capture("phrase-status-small");
            await web.ExecuteScriptAsync("const beforeBook=columnState()");
            await ResizeColumn("book",32);
            await Wait("movedTogether(beforeBook,'book',32) && prefs.widths.book>1 && cellsMatch() && sortState.sort==='status'");
            await web.ExecuteScriptAsync("headFor('book').nextElementSibling.dispatchEvent(new MouseEvent('dblclick'))");
            await Wait("!prefs.widths && cellsMatch()");
            await web.ExecuteScriptAsync("$('tablebox').style.removeProperty('flex');sortBy('status')");
            await Wait("!$('results').inert && sortState.descending && currentRows[0].code==='wind' && currentRows.every(r=>!r.phrase.issue)");
            await web.ExecuteScriptAsync("$('next').click()");
            await Wait("!$('results').inert && page===1 && currentRows.slice(-3).every(r=>r.phrase.issue==='停用')");
            await web.ExecuteScriptAsync("sortBy('status')");
            await Wait("!$('results').inert && !sortState.sort && page===0 && currentRows[1].code==='date'");
            await web.ExecuteScriptAsync("sortBy('status')");
            await Wait("!$('results').inert && currentRows[0].code==='date'");
            await web.ExecuteScriptAsync("choose('all')");
            await Wait("!$('results').inert && !sortState.sort && headFor('status').parentElement.hidden && rows()[0].children.length===4 && cellsMatch()");
            await web.ExecuteScriptAsync("side(3)");
            await Wait("!restoring && scope==='phraseUsers' && sortState.sort==='status' && currentRows[0].code==='date' && cellsMatch()");
            await web.ExecuteScriptAsync("choose('phrase')");
            await Wait("!$('results').inert && !sortState.sort && currentRows[0].code==='wind' && cellsMatch()");
            await web.ExecuteScriptAsync("sortBy('status')");
            await Wait("!$('results').inert && currentRows.filter(r=>r.phrase.issue==='停用').length===4 && cellsMatch()");
            await web.ExecuteScriptAsync("sortBy('book')");
            await Wait("!$('results').inert && sortState.sort==='book' && !sortState.descending && cellsMatch()");
            await web.ExecuteScriptAsync("sortBy('book')");
            await Wait("!$('results').inert && sortState.descending && books[currentRows[0].book].isSystem && cellsMatch()");
            await web.ExecuteScriptAsync("sortBy('book')");
            await Wait("!$('results').inert && !sortState.sort && currentRows[0].code==='wind' && cellsMatch()");
            await web.ExecuteScriptAsync("act(5)");
            await Wait("titleBox.textContent.startsWith('明月') && expandedTitle() && titleSize()===settingsData.font.points && titleBox.clientHeight>titleSize()*2");
            await Capture("detail-wrap");
            await web.ExecuteScriptAsync("act(3)");
            await Wait("titleBox.textContent.startsWith('请在') && expandedTitle() && titleSize()<settingsData.font.points && titleSize()>=16");
            await Capture("detail-long");
            await web.ExecuteScriptAsync("const wideWordSize=titleSize(); $('detail').style.width='210px'");
            await Wait("expandedTitle() && titleSize()<wideWordSize");
            await Capture("detail-narrow");
            await web.ExecuteScriptAsync("$('detail').style.removeProperty('width')");
            await Wait("titleSize()===wideWordSize");
            await web.ExecuteScriptAsync("act(4)");
            await Wait("titleBox.textContent.startsWith('春江') && titleBox.scrollHeight>titleBox.clientHeight && titleBox.clientHeight<=Math.ceil(8*parseFloat(getComputedStyle(titleBox).lineHeight))");
            await web.ExecuteScriptAsync("titleBox.scrollTop=30");
            await Wait("titleBox.scrollTop>0 && titleBox.classList.contains('scrolling')");
            await Capture("detail-scroll");
            await Wait("!titleBox.classList.contains('scrolling')");
            await web.ExecuteScriptAsync("act(0)");
            await Wait("titleBox.textContent==='清风徐来' && titleBox.scrollTop===0 && expandedTitle() && titleSize()===settingsData.font.points");
            await web.ExecuteScriptAsync("$('dismiss').click();$('unselect').click()");
            await web.ExecuteScriptAsync("act(98,{ctrlKey:true});$('next').click()");
            await Wait("page===1 && currentRows.length===10");
            await web.ExecuteScriptAsync("act(7,{shiftKey:true})");
            await Wait("selection.size===10 && !$('move').hidden");
            await web.ExecuteScriptAsync("$('move').click()");
            await Wait("editing && $('apply').disabled && $('failure').textContent.includes('新建分库')");
            await web.ExecuteScriptAsync("press('Escape');$('unselect').click()");
            TestSideButton(1);
            await Wait("page===0 && phraseMode() && !restoring");
            TestSideButton(2);
            await Wait("page===1 && currentRows.length===10 && !restoring");
            await web.ExecuteScriptAsync("$('query').value='date';search()");
            await Wait("currentRows.length===2 && $('lookup').hidden && document.querySelectorAll('#results input').length===1");
            await web.ExecuteScriptAsync("$('allRows').click();$('move').click();mod('s')");
            await Wait("editing && !saving && $('apply').disabled && $('failure').innerText.includes('系统覆盖')");
            await web.ExecuteScriptAsync("press('Escape');$('unselect').click()");
            await web.ExecuteScriptAsync("act(0)");
            await Wait("$('phraseInfo').textContent.includes('覆盖') && $('other').children.length===2");
            await Capture("phrase-detail");
            await web.ExecuteScriptAsync("side(3)");
            await Wait("!restoring && $('query').value==='date' && $('detail').hidden");
            await web.ExecuteScriptAsync("side(4)");
            await Wait("!restoring && !$('detail').hidden && $('other').children.length===2");
            await web.ExecuteScriptAsync("$('add').click();$('editCode').value='demo';$('phraseText').value='第一行\\n第二行';$('phraseText').dispatchEvent(new Event('input',{bubbles:true}));$('apply').click()");
            await Wait("!editing && currentRows.length===1 && currentRows[0].word==='第一行\\n第二行' && $('query').value==='demo'");
            await web.ExecuteScriptAsync("act(0);$('single-edit').click();$('phrasePosition').value=7;$('phraseEnabled').value='0';$('apply').click()");
            await Wait("!editing && currentRows[0]?.phrase?.position===7 && !currentRows[0].phrase.enabled");
            await web.ExecuteScriptAsync(@"
                const phraseLibrary=()=>books.find(b=>b.origin==='phraseLib'),
                    phraseMain=()=>books.find(b=>b.origin==='userPhrase'),
                    phraseSystem=()=>books.find(b=>b.origin==='systemPhrase'),
                    sourceRow=id=>document.querySelector('#books [data-scope=""'+id+'""]'),
                    schemaBox=id=>document.querySelector('.librarySchemas input[value=""'+id+'""]');
                ctrlShift('n');$('libraryName').value='工作短语';$('organizerSave').click()");
            await Wait("!pendingLibrary && !editing && !$('organizer').open && !$('results').inert && books[+scope]?.name==='工作短语' && currentRows.length===0");
            await web.ExecuteScriptAsync("$('add').click()");
            await Wait("editing && +$('destination').value===phraseLibrary().id");
            await web.ExecuteScriptAsync("$('editCode').value='thanks';$('phraseText').value='感谢您的来信';$('phrasePosition').value=2;$('phraseText').dispatchEvent(new Event('input',{bubbles:true}));$('apply').click()");
            await Wait("!editing && !$('results').inert && currentRows[0]?.word==='感谢您的来信' && currentRows[0]?.book===phraseLibrary().id && prefs.phraseTarget===phraseLibrary().identity");
            await web.ExecuteScriptAsync("$('manageLibraries').click()");
            await Wait("$('organizer').open && +$('librarySource').value===phraseLibrary().id && schemaBox('english').disabled && schemaBox('pinyin').checked && schemaBox('shuangpin').checked");
            await web.ExecuteScriptAsync("schemaBox('shuangpin').click()");
            await Wait("!$('organizerSave').disabled && $('organizer').scrollWidth<=$('organizer').clientWidth");
            await web.ExecuteScriptAsync("document.querySelector('.librarySchemas').dispatchEvent(new Event('scroll'))");
            await Wait("document.querySelector('.librarySchemas').classList.contains('scrolling')");
            await Capture("phrase-scope");
            await web.ExecuteScriptAsync("$('organizerSave').click()");
            await Wait("!pendingLibrary && !$('results').inert && phraseLibrary().phraseSource.offSchemas.join()==='shuangpin' && rows()[0].innerText.includes('方案停用')");
            await web.ExecuteScriptAsync("$('manageLibraries').click();$('renameLibrary').click();$('libraryName').value='常用回复';$('organizerSave').click()");
            await Wait("!pendingLibrary && !$('results').inert && books[+scope]?.name==='常用回复' && phraseLibrary().phraseSource.offSchemas.join()==='shuangpin'");
            await web.ExecuteScriptAsync("sourceRow('phraseUsers').click()");
            await Wait("scope==='phraseUsers' && !$('results').inert && currentRows.length===1");
            // 全选覆盖两个库，第二页还含带分类和系统覆盖的记录。
            await web.ExecuteScriptAsync("$('clear').click()");
            await Wait("!$('results').inert && currentRows.length===100");
            await web.ExecuteScriptAsync("$('allRows').click();$('selectMatches').click()");
            await Wait("selection.size===110 && !$('move').hidden && !$('batch').hidden");
            await web.ExecuteScriptAsync("$('move').click()");
            await Wait("editing && $('apply').disabled && $('destination').options.length===3 && document.activeElement===$('destination')");
            await web.ExecuteScriptAsync(@"
                const pickMoveTarget=b=>{$('destination').value=b.id;$('destination').dispatchEvent(new Event('change'))};
                pickMoveTarget(phraseMain())");
            await Wait("buildChange().rows.length===1 && buildChange().rows[0].book===phraseLibrary().id");
            await web.ExecuteScriptAsync("pickMoveTarget(phraseLibrary())");
            await Wait("buildChange().rows.length===106 && $('fields').innerText.includes('2 条系统覆盖') && $('fields').innerText.includes('1 条带分类') && $('fields').innerText.includes('1 条已在目标库') && $('fields').innerText.includes('双拼') && $('apply').innerText.includes('106') && $('editor').scrollWidth<=$('editor').clientWidth");
            await Capture("phrase-batch-move");
            var phraseWindow=Size;
            Size=MinimumSize;
            await web.ExecuteScriptAsync(@"const phraseStyle=document.documentElement.style,phraseSize=phraseStyle.fontSize,
                phraseTheme=document.documentElement.dataset.uiTheme;phraseStyle.fontSize='20px'");
            foreach(var theme in WdmInfo.Themes){
                await web.ExecuteScriptAsync($"WtmUI.theme(document.documentElement,'{theme}')");
                await Wait($"document.documentElement.dataset.uiTheme==='{theme}' && $('editor').scrollWidth<=$('editor').clientWidth && $('fields').scrollWidth<=$('fields').clientWidth && $('apply').getBoundingClientRect().bottom<=innerHeight");
                await Capture("phrase-move-narrow-"+theme);
            }
            await web.ExecuteScriptAsync("phraseStyle.fontSize=phraseSize;WtmUI.theme(document.documentElement,phraseTheme)");
            Size=phraseWindow;
            await web.ExecuteScriptAsync("press('Escape')");
            await Wait("!editing && selection.size===110 && phraseLibrary().count===1");
            await web.ExecuteScriptAsync("$('move').click();pickMoveTarget(phraseLibrary());mod('s')");
            await Wait("!editing && !$('results').inert && !selection.size && phraseLibrary().count===107 && phraseMain().count===3 && $('notice').textContent.includes('已移动 106 条短语到「常用回复」') && currentRows.filter(r=>r.book===phraseMain().id).every(r=>fixedPhrase(r))");
            await web.ExecuteScriptAsync("$('history').click()");
            await Wait("!!$('backupId') && $('backupId').selectedOptions[0].text.includes('跨库移动 · 106 条')");
            await web.ExecuteScriptAsync("$('apply').click()");
            await Wait("!editing && !$('results').inert && phraseLibrary().count===1 && phraseMain().count===109");
            await web.ExecuteScriptAsync("$('query').value='thanks';search()");
            await Wait("!$('results').inert && currentRows.length===1 && currentRows[0].book===phraseLibrary().id");
            await web.ExecuteScriptAsync("act(0);$('single-move').click()");
            await Wait("editing && +$('destination').value===phraseMain().id");
            await web.ExecuteScriptAsync("$('apply').click()");
            await Wait("!editing && !$('results').inert && currentRows[0]?.book===phraseMain().id && currentRows[0].phrase.position===2 && !phraseLibrary().count");
            await web.ExecuteScriptAsync("choose('phrase');$('add').click()");
            await Wait("editing && +$('destination').value===phraseLibrary().id");
            await web.ExecuteScriptAsync("$('cancel').click();$('query').value='';sourceRow('phraseSystems').click()");
            await Wait("!$('results').inert && currentRows.length===2 && currentRows.every(r=>r.book===phraseSystem().id) && currentRows[0].phrase.overrideEnabled===false");
            await web.ExecuteScriptAsync("act(1);$('systemEnabled').click()");
            await Wait("!pendingLibrary && !$('results').inert && currentRows[1]?.phrase.overrideEnabled===false");
            // 操作后会按词条标记恢复详情。重复点击会折叠详情，不能使用已关闭的按钮。
            await web.ExecuteScriptAsync("if(!rows()[1].classList.contains('selected'))act(1)");
            await Wait("!$('detail').hidden && !!$('systemReset') && rows()[1].classList.contains('selected')");
            await web.ExecuteScriptAsync("$('systemReset').click();$('organizerSave').click()");
            await Wait("!pendingLibrary && !$('results').inert && currentRows[1]?.phrase.overrideEnabled===null");
            await web.ExecuteScriptAsync("sourceRow(phraseSystem().id).click();$('manageLibraries').click();$('phraseSwitch').click();$('organizerSave').click()");
            await Wait("!pendingLibrary && !$('results').inert && books[+scope]?.enabled===false && !books[+scope].editable");
            await web.ExecuteScriptAsync("$('manageLibraries').click();$('phraseSwitch').click();$('organizerSave').click()");
            await Wait("!pendingLibrary && !$('results').inert && books[+scope]?.enabled===true");
            await web.ExecuteScriptAsync("sourceRow('phraseSystems').click();$('books').scrollTop=$('books').scrollHeight");
            await Wait("!$('results').inert && currentRows.length===2 && $('books').scrollWidth<=$('books').clientWidth");
            await Capture("phrase-groups");
            await web.ExecuteScriptAsync("sourceRow(phraseLibrary().id).click();$('manageLibraries').click();$('organizerExtra').click()");
            await Wait("$('organizerSave').textContent==='删除分库' && phraseLibrary().name==='常用回复'");
            await web.ExecuteScriptAsync("$('organizerSave').click()");
            await Wait("!pendingLibrary && !$('results').inert && !phraseLibrary() && scope==='phraseUsers'");
            await web.ExecuteScriptAsync("$('history').click()");
            await Wait("!!$('backupId') && $('backupId').selectedOptions[0].text.includes('删除短语分库')");
            await web.ExecuteScriptAsync("$('apply').click()");
            await Wait("!editing && !$('results').inert && phraseLibrary()?.name==='常用回复' && phraseLibrary().phraseSource.offSchemas.join()==='shuangpin'");
            await web.ExecuteScriptAsync("sourceRow(phraseLibrary().id).click();$('manageLibraries').click();$('organizerExtra').click();$('organizerSave').click()");
            await Wait("!pendingLibrary && !$('results').inert && !phraseLibrary() && scope==='phraseUsers'");
            await web.ExecuteScriptAsync("choose('all')");
            await Wait("!$('results').inert && currentRows[0].word==='星河' && $('query').value===''");
            await web.ExecuteScriptAsync("$('manage').click();document.querySelector('.bookTable').style.maxHeight='100px';document.querySelector('.bookTable').scrollTop=70;ctrlShift('n');$('libraryName').value='人物地名';$('organizerSave').click()");
            await Wait("!pendingLibrary && !$('library').hidden && books[+scope]?.name==='人物地名' && books[+scope].count===0 && pageTop('library')===70 && !$('orgStatus').hidden");
            await web.ExecuteScriptAsync("document.querySelector('.bookTable').style.maxHeight=''");
            await web.ExecuteScriptAsync("$('manageUserBooks').click()");
            await Wait("$('organizer').open && +$('librarySource').value===+scope && schemaBox('pinyin').checked && schemaBox('shuangpin').checked");
            await Capture("book-settings");
            await web.ExecuteScriptAsync("schemaBox('shuangpin').click()");
            await Wait("$('renameLibrary').disabled && $('organizerExtra').disabled && $('librarySource').disabled && !$('organizerSave').disabled");
            await web.ExecuteScriptAsync("$('organizerSave').click()");
            await Wait("!pendingLibrary && !$('library').hidden && books[+scope].offSchemas.join()==='shuangpin'");
            await web.ExecuteScriptAsync("choose(scope);$('manageLibraries').click();$('renameLibrary').click();$('libraryName').value='文学补充';$('organizerSave').click()");
            await Wait("!pendingLibrary && $('organizerError').textContent.includes('同名')");
            await web.ExecuteScriptAsync("$('libraryName').value='地理志';$('libraryName').oninput()");
            await Capture("book-rename");
            await web.ExecuteScriptAsync("$('organizerSave').click()");
            await Wait("!pendingLibrary && !$('results').inert && books[+scope]?.name==='地理志' && books[+scope].file==='地理志.dict.yaml' && books[+scope].offSchemas.join()==='shuangpin'");
            await web.ExecuteScriptAsync("$('manageLibraries').click();$('organizerExtra').click();$('organizerSave').click()");
            await Wait("!pendingLibrary && !$('results').inert && !books.some(b=>b.name==='地理志') && scope==='all'");
            await web.ExecuteScriptAsync("$('history').click()");
            await Wait("!!$('backupId') && $('backupId').selectedOptions[0].text.includes('删除用户分库')");
            await web.ExecuteScriptAsync("$('apply').click()");
            await Wait("!editing && !$('results').inert && books.some(b=>b.name==='地理志'&&b.offSchemas.join()==='shuangpin')");
            await web.ExecuteScriptAsync("sourceRow(books.find(b=>b.name==='地理志').id).click();$('manageLibraries').click();$('organizerExtra').click();$('organizerSave').click()");
            await Wait("!pendingLibrary && !$('results').inert && !books.some(b=>b.name==='地理志') && scope==='all'");
            await web.ExecuteScriptAsync(@"
                $('manage').click();
                const lit=()=>books.find(b=>b.name==='文学补充'),draft=()=>books.find(b=>b.name==='旧稿');
                const card=b=>Array.from($('bookList').querySelectorAll('[data-organize-book]')).find(x=>+x.dataset.organizeBook===b.id);
                const groupRow=id=>Array.from($('bookList').querySelectorAll('[data-folder]')).find(x=>x.dataset.folder===id);
                const dragItem=(source,target,ratio=.2)=>{
                  const a=source.querySelector('.dragGrip')||source,rect=a.getBoundingClientRect(),dest=target.getBoundingClientRect();
                  const ptr=(type,r,f)=>new PointerEvent(type,{bubbles:true,button:0,clientX:r.left+15,clientY:r.top+r.height*f,pointerId:77});
                  a.dispatchEvent(ptr('pointerdown',rect,.5));window.dispatchEvent(ptr('pointermove',dest,ratio));window.dispatchEvent(ptr('pointerup',dest,ratio));
                };
            ");
            await Wait("prefs.folders.length===2 && category(books[0])==='personal' && category(lit())==='imported' && category(draft())==='personal' && !organizationBusy()");
            await web.ExecuteScriptAsync("$('newFolder').click();$('folderName').value='个人词库';$('organizerSave').click()");
            await Wait("$('organizerError').textContent.includes('同名')");
            await web.ExecuteScriptAsync("$('folderName').value='写作';$('organizerSave').click()");
            await Wait("!organizationBusy() && prefs.folders.length===3");
            await web.ExecuteScriptAsync("const workId=prefs.folders[2].id;groupRow(workId).querySelector('.orgTool').click();$('folderName').value='小说写作';document.querySelector('.swatches [data-color=blue]').click();$('organizerSave').click()");
            await Wait("!organizationBusy() && groups[workId]==='小说写作' && prefs.folders[2].color==='blue'");
            await web.ExecuteScriptAsync("dragItem(groupRow(workId),groupRow('personal'))");
            await Wait("!organizationBusy() && prefs.folders[0].id===workId");
            await web.ExecuteScriptAsync("for(const b of [draft(),lit()])card(b).querySelector('[data-pick]').click();$('assignFolder').value=workId;$('assignBooks').click()");
            await Wait("!organizationBusy() && category(draft())===workId && category(lit())===workId && orderedBooks()[0]===draft()");
            await web.ExecuteScriptAsync("dragItem(card(lit()),card(draft()))");
            await Wait("!organizationBusy() && orderedBooks()[0]===lit()");
            await web.ExecuteScriptAsync(@"dragItem(document.querySelector('#books [data-scope=""'+draft().id+'""]'),document.querySelector('#books [data-scope=imported]'))");
            await Wait("!organizationBusy() && category(draft())==='imported'");
            await web.ExecuteScriptAsync("card(lit()).dispatchEvent(new MouseEvent('contextmenu',{bubbles:true}));$('bookOptions').click();$('bookLock').click();$('organizerSave').click()");
            await Wait("!organizationBusy() && lit().name==='文学补充' && lit().locked && !lit().editable && lit().canEdit && card(lit()).innerText.includes('已保护')");
            await web.ExecuteScriptAsync("$('orgStatus').hidden=true;document.querySelector('.bookTable').scrollTop=0");
            await Capture("library");
            await Wait("books.length===7 && books.filter(b=>b.file==='成语.dict.yaml').length===1 && $('bookList').innerText.includes('已合并 1 份相同副本')");
            await web.ExecuteScriptAsync("card(books.find(b=>b.file==='成语.dict.yaml')).querySelector('.orgTool').click()");
            await Wait("$('organizerBody').innerText.includes('用户目录 · 成语.dict.yaml') && $('organizerBody').innerText.includes('安装目录 · 成语.dict.yaml') && !$('bookFolder') && $('bookLock').disabled");
            await Capture("merged");
            await web.ExecuteScriptAsync("$('organizerCancel').click()");
            await web.ExecuteScriptAsync("const idiom=()=>books.find(b=>b.file==='成语.dict.yaml');card(idiom()).querySelector('.orgTool').click();$('inspectOverride').click()");
            await Wait("!$('organizerSave').disabled && $('organizerBody').textContent.includes('两个文件完全相同')");
            await web.ExecuteScriptAsync("$('organizerCancel').click()");
            string localOverride=Path.Combine(workspace.TestUser,"schemas/pinyin/ext/成语.dict.yaml");
            string bundled=Path.Combine(workspace.TestUser,"data/schemas/pinyin/ext/成语.dict.yaml");
            string originalText=File.ReadAllText(bundled);
            string example="百川归海\tbai chuan gui hai\t1900\n水天一色\tshui tian yi se\t10\n霜月城外\tshuang yue cheng\t600\n海阔天空\thai kuo tian kong\t900\n";
            File.WriteAllText(localOverride,example);
            File.AppendAllText(bundled,"胜兵必骄\tsheng bing bi jiao\t0\n败兵必哀\tbai bing bi ai\t0\n");
            await web.ExecuteScriptAsync("$('refresh').click()");
            await Wait("!loading && !$('results').inert && idiom().hasOverride && !idiom().identicalOverride && idiom().count===4");
            await web.ExecuteScriptAsync("$('query').value='';choose(String(idiom().id))");
            await Wait("!$('overrideDetails').hidden && !$('results').inert && currentRows.length===4 && $('title').textContent.includes('用户覆盖')");
            await web.ExecuteScriptAsync("$('overrideDetails').click()");
            await Wait("!$('organizerSave').disabled && $('overrideFilter').options.length===5 && document.querySelectorAll('.overrideLine').length===6 && $('organizer').scrollWidth<=$('organizer').clientWidth");
            await web.ExecuteScriptAsync("document.querySelector('.overrideList').dispatchEvent(new Event('scroll'));$('overrideQuery').value='拼写中';$('overrideQuery').oninput({isComposing:true})");
            await Task.Delay(300);
            await Wait("document.querySelector('.overrideList').classList.contains('scrolling') && document.querySelectorAll('.overrideLine').length===6");
            await web.ExecuteScriptAsync("$('overrideQuery').value=''");
            await Capture("override-diff");
            await web.ExecuteScriptAsync("$('overrideFilter').value='weight';$('overrideFilter').onchange()");
            await Wait("!$('organizerSave').disabled && document.querySelectorAll('.overrideLine').length===2 && $('organizerBody').innerText.includes('1900')");
            await web.ExecuteScriptAsync("$('overrideFilter').value='system';$('overrideQuery').value='胜兵';$('overrideQuery').oninput()");
            await Wait("document.querySelectorAll('.overrideLine').length===2 && document.querySelector('.overrideList').innerText.includes('胜兵必骄')");
            await web.ExecuteScriptAsync("$('organizerSave').click()");
            await Wait("$('organizerSave').textContent==='确认恢复' && $('organizerBody').textContent.includes('保存记录')");
            await web.ExecuteScriptAsync("$('organizerCancel').click()");
            if(File.ReadAllText(localOverride)!=example)throw new Exception("取消恢复不应移动文件");
            await web.ExecuteScriptAsync("$('manage').click();card(idiom()).querySelector('.orgTool').click();$('inspectOverride').click()");
            await Wait("!$('organizerSave').disabled && $('overrideFilter').options.length===5");
            await web.ExecuteScriptAsync("$('organizerSave').click();$('organizerSave').click()");
            await Wait("!pendingOverride && !$('organizer').open && !idiom().hasOverride && idiom().count===5 && !$('library').hidden && card(idiom()).textContent.includes('内置')");
            if(File.Exists(localOverride)||!File.ReadAllText(bundled).Contains("胜兵必骄"))throw new Exception("未正确恢复内置");
            await web.ExecuteScriptAsync("$('history').click()");
            await Wait("!!$('backupId') && $('backupId').selectedOptions[0].text.includes('恢复使用内置词库')");
            await web.ExecuteScriptAsync("$('apply').click()");
            await Wait("!editing && !$('results').inert && idiom().hasOverride && idiom().count===4");
            if(File.ReadAllText(localOverride)!=example)throw new Exception("未还原用户覆盖原件");
            File.WriteAllText(bundled,originalText);
            File.WriteAllText(localOverride,originalText);
            await web.ExecuteScriptAsync("$('refresh').click()");
            await Wait("!loading && !$('results').inert && idiom().identicalOverride");
            await web.ExecuteScriptAsync("$('manage').click()");
            await web.ExecuteScriptAsync("card(lit()).querySelector('.orgTool').click()");
            await Wait("!$('renameLibrary') && $('organizerExtra').hidden && $('bookOptions') && schemaBox('pinyin').disabled");
            await web.ExecuteScriptAsync("$('bookOptions').click()");
            await Wait("$('bookLock').checked && $('organizerBody').textContent.includes('文学补充')");
            await Capture("organization");
            await web.ExecuteScriptAsync("$('organizerCancel').click();choose(workId);$('refresh').click()");
            await Wait("!loading && !$('results').inert && scope===workId && currentRows.length===5 && !$('results').querySelector('input') && lit().locked && orderedBooks()[0].name==='文学补充'");
            await web.ExecuteScriptAsync("$('add').click()");
            await Wait("!!$('destination') && !Array.from($('destination').options).some(o=>+o.value===lit().id)");
            await web.ExecuteScriptAsync("$('cancel').click();startCompare(lit().id)");
            await Wait("!!report && $('subject').selectedOptions[0].text==='文学补充' && Array.from($('pool').options).some(o=>o.value===workId)");
            await web.ExecuteScriptAsync("$('manage').click();groupRow(workId).querySelector('.orgTool').click();$('organizerExtra').click();$('organizerSave').click()");
            await Wait("!organizationBusy() && !groups[workId] && category(lit())==='pending' && lit().locked && lit().name==='文学补充'");
            await web.ExecuteScriptAsync("card(lit()).querySelector('.access').click()");
            await Wait("!organizationBusy() && lit().editable");
            await web.ExecuteScriptAsync("card(lit()).querySelector('.orgTool').click();$('bookOptions').click();$('bookFolder').value='imported';$('organizerSave').click()");
            await Wait("!organizationBusy() && category(lit())==='imported' && lit().name==='文学补充'");
            await web.ExecuteScriptAsync("$('orgStatus').hidden=true");
            await web.ExecuteScriptAsync("startCompare(books.find(b=>b.name==='文学补充').id)");
            await Wait("report?.total===5 && report.overall.shared===3 && report.overall.otherCode===1 && report.peers.length===4");
            await Capture("compare");
            await web.ExecuteScriptAsync("$('inspectManaged').click()");
            await Wait("currentRows.length===2 && currentRows.map(r=>r.word).join(',')==='星河,微澜'");
            TestSideButton(1);
            await Wait("!$('analysis').hidden && report?.total===5");
            TestSideButton(2);
            await Wait("!restoring && !$('browse').hidden && slice?.kind==='managed' && currentRows.length===2");
            await web.ExecuteScriptAsync("$('returnCompare').click();$('summary').querySelector('.other').click()");
            await Wait("currentRows.length===1 && currentRows[0].word==='朝阳'");
            await web.ExecuteScriptAsync("$('returnCompare').click();$('summary').querySelector('.only').click()");
            await Wait("currentRows.length===1 && currentRows[0].word==='星河灿烂'");
            await web.ExecuteScriptAsync("$('returnCompare').click();$('summary').querySelector('.managedOnly').click()");
            await Wait("currentRows.length===1 && currentRows[0].word==='微澜'");
            await web.ExecuteScriptAsync("$('returnCompare').click();$('summary').querySelector('.systemOnly').click() ");
            await Wait("report.both===1 && report.managedOnly===1 && report.systemOnly===1 && currentRows.length===1 && currentRows[0].word==='水天一色' && !$('results').inert");
            await web.ExecuteScriptAsync("$('returnCompare').click();$('summary').querySelector('.both').click()");
            await Wait("currentRows.length===1 && currentRows[0].word==='星河' && !$('results').inert");
            await web.ExecuteScriptAsync("$('allRows').click();$('selectMatches').click()");
            await Wait("selection.size===1 && !$('selectMatches').disabled");
            await web.ExecuteScriptAsync("choose('system');$('query').value='星河';search()");
            await Wait("!$('lookup').hidden && $('quick').hidden && $('coverage').textContent.includes('4 个词库')");
            await web.ExecuteScriptAsync("choose('all');$('query').value='霜月城';search()");
            await Wait("!$('quick').hidden && $('quickCode').value==='shuang yue cheng' && currentRows.length===1");
            await Wait("$('quickWeight').value==='1000'");
            await Capture("quick");
            await web.ExecuteScriptAsync("$('quickWeight').value='2100';$('quickBook').value='0';$('quickSave').click()");
            await Wait("!quickSaving && $('quick').hidden && currentRows.some(r=>r.word==='霜月城' && r.weight==='2100')");
            await web.ExecuteScriptAsync("$('history').click()");
            await Wait("!!$('backupId')");
            await web.ExecuteScriptAsync("$('apply').click()");
            await Wait("!editing && books[0].count===8 && !$('quick').hidden");
            await web.ExecuteScriptAsync("$('query').value='行';search()");
            await Wait("!!$('quickVariants').querySelector('select') && $('quickWeight').value==='1000'");
            await web.ExecuteScriptAsync("const alt=$('quickVariants').querySelector('select');alt.value='hang';alt.dispatchEvent(new Event('change'))");
            await Wait("$('quickCode').value==='hang'");
            await web.ExecuteScriptAsync("$('clear').click()");
            await Wait("currentRows.length===100 && !$('next').disabled");
            await web.ExecuteScriptAsync("$('next').click()");
            await Wait("$('page').value==='2' && $('detail').hidden");
            await web.ExecuteScriptAsync("$('query').value='星河';$('query').dispatchEvent(new Event('input'))");
            await Wait("$('results').children.length===5");
            await web.ExecuteScriptAsync("$('mode').lastElementChild.click()");
            await Wait("$('results').children.length===4");
            await web.ExecuteScriptAsync("document.querySelector('[data-scope=system]').click()");
            await Wait("$('results').children.length===1");
            await web.ExecuteScriptAsync("$('everywhere').click()");
            await Wait("$('results').children.length===4");
            await web.ExecuteScriptAsync("$('refresh').click()");
            await Wait("$('results').children.length===4 && !$('refresh').disabled");
            await web.ExecuteScriptAsync("$('results').querySelector('input').click();$('selectMatches').click()");
            await Wait("selection.size===3 && !$('weights') && $('move').textContent==='移动'");
            await web.ExecuteScriptAsync("$('unselect').click();act(currentRows.findIndex(r=>r.book===lit().id));$('single-edit').click()");
            await Wait("editing && $('editWeight').value==='3500'");
            await web.ExecuteScriptAsync("$('editWeight').value='5250';$('apply').click()");
            await Wait("!editing && !$('results').inert && currentRows.some(r=>r.book===lit().id && r.weight==='5250') && currentRows[0].weight==='8000'");
            await web.ExecuteScriptAsync("$('manage').click();card(lit()).querySelector('.access').click()");
            await Wait("!organizationBusy() && lit().locked");
            await web.ExecuteScriptAsync("$('history').click()");
            await Wait("!!$('backupId') && $('apply').disabled && $('failure').textContent.includes('只读')");
            await web.ExecuteScriptAsync("$('cancel').click();$('manage').click();card(lit()).querySelector('.access').click()");
            await Wait("!organizationBusy() && lit().editable");
            await web.ExecuteScriptAsync("$('history').click()");
            await Wait("!!$('backupId')");
            await web.ExecuteScriptAsync("$('apply').click()");
            await Wait("!editing && !$('results').inert && currentRows[0].weight==='8000' && currentRows.some(r=>r.book===lit().id && r.weight==='3500')");
            await web.ExecuteScriptAsync("$('add').click();$('editWord').value='星河';$('editCode').value='xing he';$('editCode').dispatchEvent(new Event('input',{bubbles:true}));$('apply').click()");
            await Wait("$('failure').textContent.includes('同词同码')");
            await web.ExecuteScriptAsync("$('editWord').value='星辰';$('editCode').value='xing chen';$('editWeight').value='123';$('apply').click()");
            await Wait("!editing && books[0].count===9");
            await web.ExecuteScriptAsync("$('query').value='星辰';search()");
            await Wait("currentRows.length===1 && currentRows[0].word==='星辰'");
            await web.ExecuteScriptAsync("$('results').querySelector('button').click();press('F2');$('editWeight').value='456';mod('s')");
            await Wait("!editing && currentRows[0].weight==='456'");
            await web.ExecuteScriptAsync("$('results').querySelector('button').click();$('single-move').click();$('apply').click()");
            await Wait("!editing && currentRows[0].book!==0 && books[0].count===8");
            await web.ExecuteScriptAsync("$('results').querySelector('button').click();$('single-delete').click()");
            await Wait("actionOpen==='delete' && !$('apply').title && !$('apply').hasAttribute('aria-keyshortcuts')");
            await web.ExecuteScriptAsync("$('apply').click()");
            await Wait("!editing && currentRows.length===0");
            await web.ExecuteScriptAsync("$('query').value='星河';search()");
            await Wait("currentRows.length===4");
            await web.ExecuteScriptAsync("$('settings').click();pickTheme('nord-dark');$('back').click();$('exitSave').click()");
            await Wait("!settingsDraft && !$('browse').hidden");
            await web.ExecuteScriptAsync("$('results').querySelector('button').click()");
            await Wait("$('other').children.length===4");
            if(_windowTheme!="nord-dark")throw new Exception("Palette");
            var initialSize=Size;
            Size=MinimumSize;
            await Wait("expandedTitle() && titleSize()===settingsData.font.points");
            await Capture("small");
            await web.ExecuteScriptAsync("act(0,{ctrlKey:true});act(2,{shiftKey:true})");
            await Wait("selection.size===3 && $('batch').offsetWidth>0 && $('results').clientHeight>30");
            await Capture("small-batch");
            await web.ExecuteScriptAsync("$('unselect').click()");
            await Wait("document.body.scrollWidth<=innerWidth && document.body.scrollHeight<=innerHeight");
            await Wait("$('tablebox').clientWidth>=275 && $('results').scrollWidth<=$('results').clientWidth");
            await Wait("document.querySelector('.columns .source').offsetWidth>50");
            await web.ExecuteScriptAsync("press('ArrowLeft',{ctrlKey:true},headFor('weight'))");
            await Wait("resultColumns.join()==='word,weight,code,book' && cellsMatch() && !$('detail').hidden && !$('results').inert");
            await web.ExecuteScriptAsync("press('ArrowRight',{ctrlKey:true},headFor('weight'))");
            await Wait("resultColumns.join()==='word,code,weight,book' && cellsMatch()");
            await web.ExecuteScriptAsync("$('single-edit').click()");
            await Wait("$('editor').scrollWidth<=$('editor').clientWidth && $('apply').offsetWidth>0");
            await Capture("small-edit");
            await web.ExecuteScriptAsync("$('editWord').value='霜月城';$('editWord').dispatchEvent(new Event('input'))");
            await Wait("$('editCode').value==='shuang yue cheng'");
            await web.ExecuteScriptAsync("$('editWord').value='行';$('editWord').dispatchEvent(new Event('input'));$('editCode').value='hang';$('editCode').dispatchEvent(new Event('input'))");
            await Wait("!!document.querySelector('#fields .variants select') && $('editCode').value==='hang'");
            await web.ExecuteScriptAsync("$('cancel').click()");
            await Wait("!editing && !$('settings').disabled");
            await web.ExecuteScriptAsync("$('settings').click();$('themeTab').click();$('uiSize').value=20;$('uiSize').dispatchEvent(new Event('input'));$('saveOptions').click()");
            await Wait("!savingOptions && settingsData.font.size===20 && $('prefScroll').scrollWidth<=$('prefScroll').clientWidth");
            await Capture("large-type");
            await web.ExecuteScriptAsync("$('storageTab').click()");
            await Wait("!!usageInfo && !$('storagePrefs').hidden && $('storagePrefs').scrollWidth<=$('storagePrefs').clientWidth && $('prefScroll').scrollWidth<=$('prefScroll').clientWidth");
            await Wait("$('changeProfile').offsetTop===document.querySelector('[data-local-folder=profile]').offsetTop");
            await Capture("storage-small");
            await web.ExecuteScriptAsync("$('keyTab').click()");
            await Wait("!$('keyPrefs').hidden && getComputedStyle($('keyList')).gridTemplateColumns.split(' ').length===1 && $('prefScroll').scrollWidth<=$('prefScroll').clientWidth && [...document.querySelectorAll('.keyActions,.keyRow button')].every(el=>el.scrollWidth<=el.clientWidth+1)");
            await Capture("shortcuts-small");
            await web.ExecuteScriptAsync("$('back').click();$('query').value='霜月城';search()");
            await Wait("!$('quick').hidden && $('quickCode').value==='shuang yue cheng'");
            await Capture("compact");
            await Wait("$('lookup').scrollWidth<=$('lookup').clientWidth && document.body.scrollWidth<=innerWidth");
            await web.ExecuteScriptAsync("$('manage').click();$('pickAll').click()");
            await Capture("small-library");
            await Wait("$('library').scrollWidth<=$('library').clientWidth && document.querySelector('.bookTable').scrollWidth<=document.querySelector('.bookTable').clientWidth");
            await web.ExecuteScriptAsync("$('compare').click()");
            await Wait("report!==null && !$('report').hidden");
            await Wait("$('analysis').scrollWidth<=$('analysis').clientWidth");
            await web.ExecuteScriptAsync("$('settings').click();$('fontReset').click();$('generalTab').click();setNumber('defaultWeight',2300);$('saveOptions').click()");
            await Wait("!savingOptions && defaultWeight()==='2300' && settingsData.font.size===14");
            await web.ExecuteScriptAsync("$('back').click();choose('all');$('query').value='百川归海';search()");
            await Wait("!$('quick').hidden && $('quickWeight').value==='2300' && $('coverage').textContent.includes('仅系统') && !!document.querySelector('#results .systemBadge')");
            await web.ExecuteScriptAsync("$('add').click()");
            await Wait("$('editWeight').value==='2300'");
            await web.ExecuteScriptAsync("$('cancel').click()");
            await Wait("!editing && !$('settings').disabled");
            await web.ExecuteScriptAsync("$('settings').click();setNumber('defaultWeight',0);$('saveOptions').click()");
            await Wait("defaultWeight()==='0' && $('quickWeight').value==='0'");
            await web.ExecuteScriptAsync("$('defaultWeight').value='1.5';$('defaultWeight').onchange()");
            await Wait("defaultWeight()==='0' && $('defaultWeight').value==='1.5' && dirtySettings()");
            await web.ExecuteScriptAsync("$('defaultWeight').value='2300';$('defaultWeight').onchange();$('user').value='invalid';pathEdited();$('applyPaths').click();$('exitSave').click()");
            await Wait("!changingPaths && $('pathNote').textContent.includes('用户数据目录无效') && books.length===7");
            string alternate=Path.Combine(profile,"alternate");
            Directory.CreateDirectory(Path.Combine(alternate,"data","pinyin"));
            File.WriteAllText(Path.Combine(alternate,"data","pinyin","user.dict.yaml"),"长河\tchang he\t890\n");
            Directory.CreateDirectory(Path.Combine(alternate,"data","schemas","pinyin"));
            File.WriteAllText(Path.Combine(alternate,"data","pinyin_map.txt"),"U+6CB3: hé # 河\n");
            var oldStore=new Wdm.Core.Storage(alternate,profile);
            var dicts=Path.Combine(alternate,"data","pinyin","dicts");
            Directory.CreateDirectory(dicts);
            for(int index=0;index<2;index++){
                File.WriteAllText(Path.Combine(dicts,"旧词库.dict.yaml"),"#"+new string('x',2700000)+"\n山\tshan\t300\n");
                var sample=Wdm.Core.Catalog.Load(alternate,alternate);
                oldStore.Save(sample,new Wdm.Core.Change{action="deleteBook",target=sample.Books.Single(b=>b.origin=="sub").id});
            }
            await web.ExecuteScriptAsync("$('install').value=$('user').value="+json.Serialize(alternate)+";pathEdited();$('applyPaths').click()");
            await Wait("!changingPaths && !$('browse').hidden && currentRows[0]?.word==='长河' && selection.size===0 && $('query').value==='' && !Object.keys(prefs.categories).length");
            await Wait("settingsData.limits.mode==='forever'");
            await web.ExecuteScriptAsync("$('refresh').click()");
            await Wait("!loading && !$('refresh').disabled && currentRows[0]?.word==='长河'");
            if(oldStore.History().Length!=2)throw new Exception("未保护旧版超额备份");
            await web.ExecuteScriptAsync("$('query').value='河';search()");
            await Wait("books.length===1 && prefs.folders.length===0 && category(books[0])==='pending' && $('quickCode').value==='he' && $('quickWeight').value==='2300'");
            if(!File.ReadAllText(workspace.RootsFile).Contains(alternate)||!File.ReadAllText(workspace.InterfaceFile).Contains("2300"))throw new Exception("偏好保存");
            await web.ExecuteScriptAsync("$('settings').click();$('resetPaths').click();$('applyPaths').click()");
            await Wait("books.length===7 && currentRows[0]?.word==='星河' && books.some(b=>category(b)==='imported') && defaultWeight()==='2300'");
            if(File.Exists(workspace.RootsFile))throw new Exception("默认目录");
            await Wait("settingsData.limits.mode==='mb' && settingsData.limits.limit===5");
            await Wait("domain.id==='pinyin' && $('domainTabs').children.length===3");
            await web.ExecuteScriptAsync("const tabFor=id=>Array.from($('domainTabs').children).find(t=>t.dataset.domain===id); const toggleFor=id=>Array.from($('domainChoices').querySelectorAll('input')).find(t=>t.value===id);$('settings').click();$('generalTab').click();toggleFor('english').click()");
            await Wait("!changingDomain && !tabFor('english') && !$('preferences').hidden");
            await web.ExecuteScriptAsync("toggleFor('english').click()");
            await Wait("!changingDomain && !!tabFor('english')");
            Size=initialSize;
            foreach(var id in new[]{"wubi86","kf","chaizi_xiaohe"}){
                await web.ExecuteScriptAsync($"toggleFor('{id}').click()");
                await Wait("!changingDomain");
            }
            await web.ExecuteScriptAsync(@"const splitter=$('sidebarGrip'), bar=$('sidebar'), list=$('books');
              const sidebarKey=key=>press(key,{},splitter);
              const fits=()=>[...$('domainTabs').querySelectorAll('span')].every(s=>s.scrollWidth<=s.clientWidth);
              sidebarKey('Home');");
            await Wait("bar.offsetWidth===156 && !!tabFor('pinyin') && !!$('moreDomains')");
            async Task Drag(int x,int y,int toX,int toY)
            {
                async Task Mouse(string type,int pos,int top,int buttons){
                    await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                        json.Serialize(new {type,x=pos,y=top,button="left",buttons,clickCount=1}));
                }
                await Mouse("mousePressed",x,y,1);
                await Mouse("mouseMoved",toX,toY,1);
                await Mouse("mouseReleased",toX,toY,0);
            }
            await web.ExecuteScriptAsync("const narrowSize=parseFloat(sidebarStyle().fontSize)");
            await Drag(156,80,205,80);
            await Wait("bar.offsetWidth===205 && !splitter.classList.contains('dragging')");
            if(sidebarWidth!=205)throw new Exception("拖动侧栏后未记录宽度");
            await Wait("!!tabFor('pinyin') && !!tabFor('english') && !!tabFor('kf') && fits() && $('domainMenu').childElementCount===1 && $('domainMenu').firstChild.dataset.domain==='chaizi_xiaohe'");
            await Wait("parseFloat(sidebarStyle().fontSize)>narrowSize && parseFloat(sidebarStyle().fontSize)<wideSize");
            await web.ExecuteScriptAsync(@"const orderButton=id=>[...$('domainOrder').children].find(b=>b.dataset.domain===id);
              const orderIds=()=>[...$('domainOrder').children].map(b=>b.dataset.domain).join(',');
              const centerOf=id=>{const r=orderButton(id).getBoundingClientRect();return [Math.round(r.x+r.width/2),Math.round(r.y+r.height/2)]};
              $('prefScroll').scrollTop=0");
            await Wait("orderIds()==='pinyin,english,chaizi_xiaohe,kf'");
            var drag=json.Deserialize<int[]>(await web.ExecuteScriptAsync("[...centerOf('kf'),...centerOf('pinyin')]"));
            await Drag(drag[0],drag[1],drag[2],drag[3]);
            await Wait("!changingDomain && orderIds()==='kf,pinyin,english,chaizi_xiaohe' && $('domainTabs').firstChild===tabFor('kf') && domain.id==='pinyin'");
            if(!workspace.RestoresDomain("pinyin",4,"kf"))throw new Exception("方案顺序恢复失败");
            await Capture("domain-order");
            await web.ExecuteScriptAsync("toggleFor('kf').click()");
            await Wait("!changingDomain && !orderButton('kf')");
            await web.ExecuteScriptAsync("toggleFor('kf').click()");
            await Wait("!changingDomain && orderIds()==='kf,pinyin,english,chaizi_xiaohe'");
            await web.ExecuteScriptAsync("press('ArrowRight',{},orderButton('kf'))");
            await Wait("!changingDomain && orderIds()==='pinyin,kf,english,chaizi_xiaohe' && document.activeElement===orderButton('kf')");
            await web.ExecuteScriptAsync("press('End')");
            await Wait("!changingDomain && orderIds()==='pinyin,english,chaizi_xiaohe,kf' && fits()");
            await Capture("sidebar");
            await web.ExecuteScriptAsync("$('moreDomains').click()");
            await Wait("!$('domainMenu').hidden && document.activeElement===$('domainMenu').firstChild");
            await web.ExecuteScriptAsync("press('Escape');const listWidth=list.clientWidth;list.dispatchEvent(new Event('scroll'))");
            await Wait("$('domainMenu').hidden && list.classList.contains('scrolling') && list.clientWidth===listWidth");
            await Wait("!list.classList.contains('scrolling') && list.clientWidth===listWidth");
            await web.ExecuteScriptAsync("sidebarKey('End')");
            await Wait("!!tabFor('chaizi_xiaohe') && !$('moreDomains') && $('domainTabs').children.length===4 && fits()");
            await Capture("sidebar-wide");
            Size=MinimumSize;
            await Wait("!!$('moreDomains') && !!tabFor('pinyin') && fits()");
            Size=initialSize;
            await Wait("!$('moreDomains') && fits()");
            await web.ExecuteScriptAsync("splitter.dispatchEvent(new MouseEvent('dblclick'))");
            await Wait("!bar.style.width && !!$('moreDomains')");
            if(sidebarWidth!=0)throw new Exception("未清除自定义侧栏宽度");
            foreach(var id in new[]{"chaizi_xiaohe","kf","wubi86"}){
                await web.ExecuteScriptAsync($"toggleFor('{id}').click()");
                await Wait("!changingDomain");
            }
            Size=MinimumSize;
            await web.ExecuteScriptAsync("$('back').click();choose('all');$('query').value='SpaceTools';setMatch(true);tabFor('wubi86').click()");
            await Wait("!changingDomain && domain.id==='wubi86' && !prefs.folders.length && !selection.size && !$('results').inert && exact && $('query').value==='SpaceTools' && currentRows.length===2 && currentRows.every(r=>r.phrase) && books.find(b=>b.origin==='main').pendingCreation");
            await web.ExecuteScriptAsync("setMatch(false);$('clear').click()");
            await Wait("!$('results').inert && currentRows.filter(r=>!r.phrase).length===8 && currentRows.some(r=>r.phrase)");
            await web.ExecuteScriptAsync("choose('shadow')");
            await Wait("!$('results').inert && currentRows.length===1 && currentRows[0].code==='*'");
            await web.ExecuteScriptAsync("act(0)");
            await Wait("!$('detail').hidden && $('adjustmentInfo').textContent==='屏蔽整词' && !$('matches').textContent.includes('查询中') && $('codePeers').hidden");
            await web.ExecuteScriptAsync("choose('all')");
            await Wait("!$('results').inert && !recordMode()");
            await web.ExecuteScriptAsync("$('query').value='a';$('mode').lastElementChild.click()");
            await Wait("currentRows.length===2 && currentRows[0].word==='工'");
            await web.ExecuteScriptAsync("act(0)");
            await Wait("!$('codePeers').hidden && $('codePeers').querySelectorAll('.peerCode').length===2 && $('other').children.length===3");
            await Capture("wubi-small");
            Size=initialSize;
            await Capture("wubi");
            await web.ExecuteScriptAsync("$('add').click();$('editCode').value='a';$('editCode').dispatchEvent(new Event('input'))");
            await Wait("!!document.querySelector('#fields .samePreview') && $('fields').textContent.includes('工 9999')");
            await web.ExecuteScriptAsync("$('cancel').click()");
            await web.ExecuteScriptAsync("$('query').value='文中';search()");
            await Wait("!$('quick').hidden && $('quickCode').value==='yykh' && $('codeLabel').textContent==='五笔编码'");
            await web.ExecuteScriptAsync("$('quickSave').click()");
            await Wait("!quickSaving && currentRows[0]?.word==='文中' && !books[0].pendingCreation");
            await web.ExecuteScriptAsync("$('manage').click();card(lit()).querySelector('.access').click()");
            await Wait("!organizationBusy() && lit().locked");
            await web.ExecuteScriptAsync("tabFor('english').click()");
            await Wait("!changingDomain && domain.id==='english' && $('query').value==='' && !exact && !$('results').inert && currentRows.filter(r=>!r.phrase).length===2 && currentRows.some(r=>r.phrase)");
            await Capture("english");
            await web.ExecuteScriptAsync("$('query').value='Open Book';search()");
            await Wait("!$('quick').hidden && $('quickCode').value==='openbook' && !$('quickCodeCheck') && $('quickBook').options.length===1");
            await Capture("english-code");
            await web.ExecuteScriptAsync("$('settings').click();$('generalTab').click();$('lowercaseEnglishCode').click()");
            await Wait("dirtySettings() && $('englishCodeExample').textContent.endsWith('OpenBook') && $('quickCode').value==='openbook'");
            await web.ExecuteScriptAsync("$('discard').click()");
            await Wait("!dirtySettings() && $('lowercaseEnglishCode').checked && $('englishCodeExample').textContent.endsWith('openbook')");
            await web.ExecuteScriptAsync("$('lowercaseEnglishCode').click();$('saveOptions').click()");
            await Wait("!savingOptions && !dirtySettings() && $('quickCode').value==='OpenBook'");
            if(!File.ReadAllText(workspace.InterfaceFile).Contains("\"lowercaseEnglishCode\":false"))throw new Exception("关闭英文编码全小写未保存");
            await web.ExecuteScriptAsync("$('back').click();$('add').click()");
            await Wait("$('editWord').value==='Open Book' && $('editCode').value==='OpenBook'");
            await web.ExecuteScriptAsync("$('cancel').click()");
            await Wait("!editing && !$('settings').disabled");
            await web.ExecuteScriptAsync("$('quickCode').value='MyCode';$('quickCode').dispatchEvent(new Event('input'));$('settings').click()");
            await Wait("!!settingsDraft && !$('lowercaseEnglishCode').checked && readings.get('quickCode').manual");
            await web.ExecuteScriptAsync("$('lowercaseEnglishCode').click();$('saveOptions').click()");
            await Wait("!savingOptions && !dirtySettings() && settingsData.lowercaseEnglishCode && $('quickCode').value==='MyCode'");
            await web.ExecuteScriptAsync("$('back').click();$('add').click()");
            await Wait("$('editCode').value==='openbook'");
            await web.ExecuteScriptAsync("$('editWord').value='vibe coding';$('editWord').dispatchEvent(new Event('input',{bubbles:true}))");
            await Wait("$('editCode').value==='vibecoding' && !$('editCodeCheck') && !$('apply').disabled");
            await web.ExecuteScriptAsync("$('editCode').value='vibe coding';$('editCode').dispatchEvent(new Event('input',{bubbles:true}))");
            await Wait("$('editCodeCheck')?.textContent.includes('半角空格') && $('editCode').value==='vibe coding'");
            await web.ExecuteScriptAsync("$('fields').querySelector('.variants+button').click()");
            await Wait("$('editCode').value==='vibecoding' && $('editWord').value==='vibe coding' && !$('editCodeCheck')");
            await web.ExecuteScriptAsync("$('cancel').click();search()");
            await Wait("!$('quick').hidden && $('quickCode').value==='openbook'");
            await web.ExecuteScriptAsync("$('quickSave').click()");
            await Wait("!quickSaving && currentRows[0]?.word==='Open Book' && currentRows[0].code==='openbook'");
            await web.ExecuteScriptAsync("$('settings').click();toggleFor('english').click()");
            await Wait("!changingDomain && !$('preferences').hidden && domain.id==='pinyin' && !tabFor('english') && !lit().locked && category(lit())==='imported'");
            await web.ExecuteScriptAsync("toggleFor('wubi86').click()");
            await Wait("!changingDomain && $('domainTabs').children.length===1");
            await web.ExecuteScriptAsync("toggleFor('pinyin').click()");
            await Wait("toggleFor('pinyin').checked && $('domainNote').textContent.includes('至少')");
            await web.ExecuteScriptAsync("toggleFor('wubi86').click()");
            await Wait("!changingDomain && !!tabFor('wubi86')");
            await web.ExecuteScriptAsync("$('back').click();tabFor('wubi86').click()");
            await Wait("!changingDomain && domain.id==='wubi86' && lit().locked && currentRows[0]?.word==='文中'");
            if(!workspace.HasSavedOrder())
                throw new Exception("启用状态与显示顺序未独立保存");
            if(!workspace.RestoresDomain("wubi86",2))throw new Exception("未能恢复上次使用的词库方案");
            await web.ExecuteScriptAsync("$('settings').click();$('generalTab').click();$('prefScroll').scrollTop=0");
            await Wait("!toggleFor('chaizi').checked && !toggleFor('stroke').checked && !toggleFor('chaizi_xiaohe').checked && !toggleFor('kf').checked");
            File.WriteAllText(Path.Combine(workspace.TestUser,"schemas","demo.schema.toml"),"[schema]\nid='demo'\nname='自定义码表'\n[engine]\ntype='codetable'\n[[dictionaries]]\npath='demo/codes.dict.yaml'\ntype='rime_codetable'\n");
            Directory.CreateDirectory(Path.Combine(workspace.TestUser,"schemas","demo"));
            File.WriteAllText(Path.Combine(workspace.TestUser,"schemas","demo","codes.dict.yaml"),"---\ncolumns: [code, text, weight]\n...\n;\t：\t300\n");
            await web.ExecuteScriptAsync("$('scanDomains').click()");
            await Wait("!changingDomain && !!toggleFor('demo') && !toggleFor('demo').checked && toggleFor('wubi86').checked && !toggleFor('english').checked");
            foreach(var id in new[]{"english","stroke","chaizi_xiaohe","demo"}){
                await web.ExecuteScriptAsync($"toggleFor('{id}').click()");
                await Wait($"!changingDomain && toggleFor('{id}').checked");
            }
            await Capture("discovery");
            await web.ExecuteScriptAsync("$('back').click();$('moreDomains').click()");
            await Wait("!$('domainMenu').hidden && $('domainMenu').children.length+$('domainTabs').querySelectorAll('button[data-domain]').length===6 && fits()");
            await Capture("overflow");
            await web.ExecuteScriptAsync("document.querySelector('#domainMenu [data-domain=chaizi_xiaohe]').click()");
            await Wait("!changingDomain && domain.id==='chaizi_xiaohe' && !!tabFor('chaizi_xiaohe') && currentRows.filter(r=>!r.phrase).length===2 && currentRows[0].code==='bdsc' && books[1].thirdParty && !books[1].editable && !prefs.folders.length");
            await web.ExecuteScriptAsync("act(0)");
            await Wait("!$('codePeers').hidden && $('other').children.length===2 && $('origin').textContent.includes('第三方')");
            await Capture("codetable");
            await web.ExecuteScriptAsync("$('moreDomains').click();document.querySelector('#domainMenu [data-domain=demo]').click()");
            await Wait("!changingDomain && domain.id==='demo' && currentRows.filter(r=>!r.phrase).length===1 && currentRows[0].code===';'");
            await web.ExecuteScriptAsync("$('query').value='：';$('add').click()");
            await Wait("$('editCode').value===';' && $('fields').textContent.includes('同码 1 条')");
            await web.ExecuteScriptAsync("$('apply').click()");
            await Wait("!editing && currentRows.length===2 && books[0].count===1");
            if(!workspace.RestoresDomain("demo",6))throw new Exception("第三方方案偏好丢失");
            await web.ExecuteScriptAsync("mod('h')");
            await Wait("!!$('backupId') && !!$('historyData') && !$('apply').title && !$('apply').hasAttribute('aria-keyshortcuts')");
            await web.ExecuteScriptAsync("const recordsBefore=$('backupId').options.length,selectedBefore=$('backupId').value;$('historyData').click()");
            await Wait("dataDialog.open && cleanupPreview?.plan.count===1 && $('backupScope').value==='single' && $('retainLabel').hidden && $('backupStats').textContent===cleanupPreview.plan.title");
            await web.ExecuteScriptAsync("$('previewCleanup').click()");
            await Wait("!$('confirmCleanup').hidden && document.activeElement===$('dataClose')");
            await web.ExecuteScriptAsync("$('dataClose').click();$('dataClose').click()");
            await Wait("!dataDialog.open && $('backupId').value===selectedBefore && $('backupId').options.length===recordsBefore");
            await web.ExecuteScriptAsync("$('historyData').click()");
            await Wait("!!cleanupPreview?.plan.count");
            await web.ExecuteScriptAsync("$('previewCleanup').click();$('confirmCleanup').click()");
            await Wait("!clearingBackups && cleanupPreview?.plan.count===0 && $('dataStatus').textContent.includes('已清理 1 条') && $('backupId')?.options.length===recordsBefore-1 && $('backupId').value!==selectedBefore");
            await web.ExecuteScriptAsync("$('dataClose').click();$('cancel').click()");
            await Wait("!editing && !dataDialog.open && !$('settings').disabled");
            await web.ExecuteScriptAsync("$('settings').click();$('storageTab').click()");
            await Wait("!!usageInfo && usageInfo.plan.total>10 && usageInfo.plan.phraseCount>0 && !$('limitTrack').hidden && !$('cacheLimit').closest('details') && $('cacheLimit').offsetWidth>0 && $('clearWebCache').offsetWidth>0 && $('storagePrefs').scrollWidth<=$('storagePrefs').clientWidth");
            await Capture("storage");
            await web.ExecuteScriptAsync("$('limitMode').value='records';$('limitMode').onchange();setNumber('backupLimit',3)");
            await Wait("!!usageInfo && !$('trimConsent').hidden && !$('trimConfirm').checked");
            await web.ExecuteScriptAsync("$('saveOptions').click()");
            await Wait("dirtySettings() && $('settingsStatus').textContent.includes('请先确认')");
            await Capture("storage-consent");
            await web.ExecuteScriptAsync("$('discard').click()");
            await Wait("!dirtySettings() && !!usageInfo && usageInfo.plan.total>10 && $('limitMode').value==='mb'");
            await web.ExecuteScriptAsync("$('manageData').click()");
            await Wait("dataDialog.open && !!cleanupPreview && $('backupScope').value==='current'");
            await web.ExecuteScriptAsync("$('backupScope').value='all';$('backupScope').onchange()");
            await Wait("cleanupPreview?.plan.matching>10 && cleanupPreview.plan.count>0 && !$('previewCleanup').disabled && dataDialog.scrollWidth<=dataDialog.clientWidth");
            await Capture("data-backups");
            await web.ExecuteScriptAsync("$('backupKeep').value='0';$('backupKeep').onchange()");
            await Wait("cleanupPreview?.plan.count>0 && cleanupPreview.plan.count===cleanupPreview.plan.total && cleanupPreview.plan.phrases>0");
            await web.ExecuteScriptAsync("$('previewCleanup').click()");
            await Wait("$('cleanupDetails').textContent.includes('共享短语') && !$('confirmCleanup').hidden");
            await Capture("data-confirm");
            await web.ExecuteScriptAsync("$('dataClose').click();$('dataClose').click();$('limitMode').value='records';$('limitMode').onchange();setNumber('backupLimit',3)");
            await Wait("!!usageInfo && !$('trimConsent').hidden && usageInfo.plan.count>0");
            await web.ExecuteScriptAsync("$('trimConfirm').click();$('saveOptions').click()");
            await Wait("!savingOptions && !dirtySettings() && usageInfo?.plan.total===3 && $('trimConsent').hidden");
            await web.ExecuteScriptAsync("$('back').click()");
            await Wait("!dataDialog.open && $('preferences').hidden && currentRows.length===2");
            await web.ExecuteScriptAsync("$('newLibrary').click();$('libraryName').value='容量测试';$('organizerSave').click()");
            await Wait("!pendingLibrary && !loading && books[+scope]?.name==='容量测试' && $('notice').textContent.includes('清理 1 条')");
            await web.ExecuteScriptAsync("$('settings').click();$('storageTab').click()");
            await Wait("!!usageInfo && usageInfo.plan.total===3 && $('backupLimit').value==='3' && !$('storagePrefs').hidden");
            await web.ExecuteScriptAsync("$('back').click()");
            var tempRoot=Path.Combine(workspace.TestUser,"data","pinyin");
            Directory.CreateDirectory(Path.Combine(tempRoot,"dicts"));
            var tempTarget=Path.Combine(tempRoot,"dicts","随笔.dict.yaml");
            File.WriteAllText(tempTarget,"旧词\tjiu ci\t1200\n");
            var epoch=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var sampleTemp="---\ncolumns: [text, code, weight, count, created_at]\nwind:\n  kind: temp\n...\n"+
                $"浅滩\tqian tan\t800\t5\t{epoch-25*86400}\n湖心亭\thu xin ting\t800\t1\t{epoch-15*86400}\n"+
                $"江上月\tjiang shang yue\t800\t2\t{epoch-23*86400}\n长夏\tchang xia\t800\t1\t{epoch-3*86400}\n"+
                $"暮色四合\tmu se si he\t800\t3\t{epoch-11*86400}\n石板桥\tshi ban qiao\t800\t4\t{epoch-8*86400}\n";
            File.WriteAllText(Path.Combine(tempRoot,"temp.dict.yaml"),sampleTemp);
            File.WriteAllText(Path.Combine(tempRoot,"freq.table.yaml"),$"---\ncolumns: [code, text, count, last_used]\n...\nqiantan\t浅滩\t4\t{epoch-3660}\njiangshangyue\t江上月\t1\t{epoch-18*86400}\n");
            await web.ExecuteScriptAsync("tabFor('pinyin').click()");
            await Wait("!changingDomain && domain.id==='pinyin' && books.some(b=>b.canManageTemp)");
            await web.ExecuteScriptAsync("choose('temp')");
            await Wait("!$('results').inert && rows().length===6 && resultColumns.includes('uses') && headers.weight.hidden && $('add').disabled");
            await web.ExecuteScriptAsync("sortBy('lastUsed')");
            await Wait("!$('results').inert && currentRows[0]?.temp?.idle===0 && currentRows[0].temp.uses===5");
            await web.ExecuteScriptAsync("const beforeTempOrder=JSON.stringify(prefs.columnOrder);moveColumn('idle',0)");
            await Wait("resultColumns[0]==='idle' && cellsMatch() && JSON.stringify(prefs.columnOrder)===beforeTempOrder");
            await web.ExecuteScriptAsync("moveColumn('idle',4)");
            await Wait("resultColumns[4]==='idle' && cellsMatch()");
            await Capture("temp");
            await web.ExecuteScriptAsync("act(0)");
            await Wait("!$('detail').hidden && $('weightFact').hidden && $('useCount').textContent==='5' && !!$('single-move') && !$('single-edit')");
            await Capture("temp-detail");
            await web.ExecuteScriptAsync("$('single-move').click()");
            await Wait("editing && !$('apply').disabled && books[buildChange().target].origin==='main' && !dirtyEditor() && document.activeElement===$('destination')");
            await web.ExecuteScriptAsync("$('destination').value=books.find(b=>b.name==='随笔').id;$('destination').dispatchEvent(new Event('change'))");
            await web.ExecuteScriptAsync("$('cancel').click();$('allRows').click();$('maxUses').value='2';$('minIdle').value='10';$('minIdle').oninput()");
            await Wait("!$('results').inert && !selection.size && currentRows.length===2 && currentRows.every(r=>r.temp.idle>=10 && r.temp.uses<=2)");
            await web.ExecuteScriptAsync("act(0,{ctrlKey:true});$('selectMatches').click()");
            await Wait("selection.size===2 && !$('weights')");
            await web.ExecuteScriptAsync("$('move').click()");
            await Wait("editing && !$('apply').disabled && buildChange().action==='transferTemp' && books[buildChange().target].name==='随笔' && !dirtyEditor()");
            await Capture("temp-transfer");
            await web.ExecuteScriptAsync("$('apply').click()");
            await Wait("!editing && !loading && currentRows.length===0 && books.find(b=>b.canManageTemp)?.count===4");
            if(!File.ReadAllText(tempTarget).Contains("江上月\tjiang shang yue\t800"))throw new Exception("转移到指定分库失败");
            await web.ExecuteScriptAsync("$('resetTemp').click()");
            await Wait("currentRows.length===4 && !selection.size");
            await web.ExecuteScriptAsync("act(0);$('single-move').click()");
            await Wait("editing && !$('apply').disabled && books[buildChange().target].name==='随笔'");
            await web.ExecuteScriptAsync("$('cancel').click()");
            await Wait("!editing && !$('detail').hidden && document.activeElement===$('single-move') && $('word').textContent===currentRows[0].word");
            await web.ExecuteScriptAsync("$('single-delete').click()");
            await Wait("editing && buildChange().action==='deleteTemp'");
            await web.ExecuteScriptAsync("$('apply').click()");
            await Wait("!editing && currentRows.length===3");
            await web.ExecuteScriptAsync("$('history').click()");
            await Wait("!!$('backupId') && !$('apply').disabled");
            await web.ExecuteScriptAsync("$('apply').click()");
            await Wait("!editing && currentRows.length===4");
            await web.ExecuteScriptAsync("$('query').value='浅滩';choose('all')");
            await Wait("currentRows.length===1 && currentRows[0].temp?.uses===5 && rows()[0].querySelector('[data-col=weight]').textContent==='—' && $('allRows').disabled");
            await Wait("!$('results').inert && $('tempFilters').hidden && !headers.weight.hidden && headers.uses.hidden && !sortState.sort");
            await TestResume();
            await TestHostedView();
            await TestWorkspace();
            File.WriteAllText(result,"PASS");
        }
        catch(Exception ex){File.WriteAllText(result,ex.ToString());Environment.ExitCode=1;}
        finally {allowClose=true;Close();}
    }
}

namespace Wdm.Desktop
{
public sealed partial class DictionaryWorkspace
{
    internal string TestUser=>user;
    internal string TestOptions=>currentOptions;
    internal Wdm.Core.Storage TestStorage=>storage;
    internal string ReadTestTheme()=>LoadInterface();
    internal bool RestoresDomain(string name,int count,string? first=null)
    {
        domains=new Domains();
        LoadDomains();
        return domains.active==name && domains.enabled.Length==count && (first==null || domains.enabled[0]==first);
    }
    internal bool HasSavedOrder()
    {
        var saved=json.Deserialize<Domains>(File.ReadAllText(DomainsFile));
        return saved.enabled.SequenceEqual(new[]{"pinyin","wubi86"})&&saved.order.Contains("english");
    }

    internal void TestLegacySettings()
    {
        File.WriteAllText(Path.Combine(profile,"palette.txt"),"green");
        File.WriteAllText(InterfaceFile,"bad");
        if(LoadInterface()!="green"||!damagedAppearance)throw new Exception("旧版配色和损坏偏好回退");
        File.WriteAllText(InterfaceFile,"{\"uiTheme\":\"nord-dark\",\"unknown\":45,\"limits\":{\"mode\":\"records\",\"limit\":27,\"cache\":9},\"font\":{\"size\":20}}");
        if(LoadInterface()!="nord-dark"||SavedLimits().limit!=27||SavedLimits().mode!="records"||SavedLimits().cache!=9)throw new Exception("全局配色优先级");
        SaveInterface(new Request{defaultWeight=76});
        var savedInterface=File.ReadAllText(InterfaceFile);
        if(!savedInterface.Contains("\"unknown\":45")||!savedInterface.Contains("\"size\":20"))throw new Exception("未编辑的偏好丢失");
    }

    private string MakeFixture()
    {
        string path=Path.Combine(UiTestRun.Root,"sample-"+Guid.NewGuid().ToString("N").Substring(0,8));
        void Save(string name,string data)
        {
            var file=Path.Combine(path,name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file,data);
        }
        Save("config.toml","[schema]\nactive=\"shuangpin\"");
        Save("data/schemas/pinyin.schema.toml","[schema]\nid='pinyin'\nname='全拼'\n");
        Save("data/schemas/shuangpin.schema.toml","[schema]\nid='shuangpin'\nname='双拼'\n");
        Save("data/schemas/wubi86.schema.toml","[schema]\nid='wubi86'\nname='五笔'\n[engine]\ntype='codetable'\n[[dictionaries]]\nlabel='极点五笔主词库'\npath='wubi86/main.dict.yaml'\ndefault=true\n");
        void CodeTable(string folder,string id,string title,string suffix="")
        {
            Save($"{folder}/{id}.schema.toml",$"[schema]\nid='{id}'\nname='{title}'\n{suffix}\n[engine]\ntype='codetable'\n[engine.codetable]\nmax_code_length=64\n[[dictionaries]]\nlabel='{title}码表'\npath='{id}/codes.dict.yaml'\ntype='rime_codetable'\ndefault=true\n");
            Save($"{folder}/{id}/codes.dict.yaml","---\ncolumns: [code, text, weight]\n...\nbdsc\t的\t600\nbduc\t的\t500\n");
        }
        CodeTable("data/schemas","stroke","笔画","role='aux'");
        CodeTable("schemas","chaizi","部件拆字");
        CodeTable("schemas","chaizi_xiaohe","部件拆字·小鹤双拼","hidden=true");
        CodeTable("schemas","kf","快符");
        Save("data/schemas/wubi86/main.dict.yaml","---\ncolumns: [code, text, weight]\n...\na\t工\t9999\na\t戈\t9998\naaa\t工\t9000\naaaa\t工\t8020\nkhk\t中\t100\nyygy\t文\t101\nkhyy\t中文\t400\n");
        Save("data/schemas/english.schema.toml","[schema]\nid='english'\nname='英文'\n[phrases]\nenabled=false\n[[dictionaries]]\nlabel='英文主词库'\npath='english/en.dict.yaml'\ndefault=true\n");
        Save("data/schemas/english/en.dict.yaml","Example\tExample\nDictionary\tDictionary\n");
        Save("data/wubi86/dicts/文学补充.dict.yaml","---\ncolumns: [code, text, weight]\n...\naawt\t工作\t1200\n");
        Save("data/wubi86/shadow.dict.yaml","---\ncolumns: [code, text, action, position, cand_id]\n...\n*\t原点\tdelete\t\t\n");
        Save("data/pinyin_map.txt","U+971C: shuāng # 霜\nU+6708: yuè # 月\nU+57CE: chéng # 城\nU+884C: xíng,háng # 行\n");
        Save("data/pinyin/dicts.toml","[schemas.shuangpin]\noff=[\"旧稿\"]");
        Save("data/pinyin/user.dict.yaml","星河\txing he\t8000\n云海\tyun hai\t3000\n微光\twei guang\t5000\n远山\tyuan shan\t1200\n不好说\tbu hao shuo\t1000\n晨曦\tchen xi\t8600\n流萤\tliu ying\t600\n清风\tqing feng\t900\n");
        Save("data/pinyin/dicts/文学补充.dict.yaml","星河\txing he\t3500\n星河灿烂\txing he can lan\t1200\n水天一色\tshui tian yi se\t800\n微澜\twei lan\t300\n朝阳\tzhao yang\t4000\n");
        Save("data/pinyin/dicts/旧稿.dict.yaml","星河\txing he\t600\n微澜\twei lan\t400\n");
        Save("data/schemas/pinyin/cn_dicts/base.dict.yaml","星河\txing he\t1500\n朝阳\tchao yang\t4000\n水天一色\tshuitianyise\t3400\n"+string.Concat(Enumerable.Range(1,120).Select(i=>"示例"+i+"\tshi li\t"+i+"\n")));
        Save("data/schemas/pinyin/ext/成语.dict.yaml","百川归海\tbai chuan gui hai\t2000\n水天一色\tshui tian yi se\t10\n霜月城外\tshuang yue cheng wai\t600\n");
        Save("schemas/pinyin/ext/成语.dict.yaml",File.ReadAllText(Path.Combine(path,"data/schemas/pinyin/ext/成语.dict.yaml")));
        var longPhrase="请在收到这封邮件后确认明天的会议时间和地点，以便我们提前安排好行程。";
        var veryLong=string.Join("\\n",Enumerable.Repeat("春江潮水连海平，海上明月共潮生。",12));
        string SamplePhrase(int i){
            string text=i switch {
                1=>longPhrase,2=>veryLong,3=>"明月松间照，清泉石上流。",
                102 or 103=>"SpaceTools",104=>"临时通知",105=>"本月日期",_=>"测试短语"+i
            };
            int enabled=i is 103 or 104?0:1,overrides=i==105?1:0;
            return $"test{i}\t{text}\t{i}\t0\t{enabled}\t{(i==101?"分类":"")}\t{overrides}\n";
        }
        Save("data/phrases.dict.yaml","# 短语\n---\ncolumns: [code, text, weight, position, enabled, category, overrides_system]\nwind: {kind: phrases, escape: true}\n...\nwind\t清风徐来\t2100\t2\t1\t\t0\ndate\t$Y年$M月$D日\t500\t1\t0\t\t1\nmail\t此致\\n敬礼\t800\t0\t1\t\t0\n"+
            string.Concat(Enumerable.Range(1,105).Select(SamplePhrase)));
        Save("data/phrases/datetime.phrases.toml","name='日期时间'\n[[phrases]]\ncode='date'\ntext='$Y年$M月$D日'\nweight=1000\nposition=1\n[[phrases]]\ncode='time'\ntext='$H:$m'\n");
        return path;
    }
}
}
