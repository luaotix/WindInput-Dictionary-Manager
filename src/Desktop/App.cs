using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using Wdm.Desktop;

internal static class WdmInfo
{
    internal const string Name = "清风输入法词库管理器";
    internal static readonly string Version = typeof(WdmInfo).Assembly.GetName().Version.ToString(3);
    internal static readonly string[] Themes = { "nord", "nord-dark", "green" };
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr mode);

#if !UI_TEST
    private static Wdm.Core.ProfileLocation? OpenData(string home,string legacy,bool first){
        var file=Path.Combine(home,"data-location.json");
        var original=Wdm.Core.PreferenceFile.Read(file);
        try{
            var location=new Wdm.Core.ProfileLocation(home,legacy);
            if(location.Pending!=""&&!first)throw new IOException("请关闭其他 WDM 窗口后再启动，以完成目录切换。");
            location.PrepareForStartup();
            return location;
        }catch(Exception error) when(first&&(error is IOException or InvalidDataException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)){
            if(MessageBox.Show(error.Message+"\n\n是否重新选择已有的 WDM 个人数据目录？取消将退出，保留原设置。",
                Name,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return null;
        }
        using var picker=new FolderBrowserDialog{Description="选择已有的 WDM 个人数据目录",ShowNewFolderButton=false};
        while(picker.ShowDialog()==DialogResult.OK){
            try{
                var item=Wdm.Core.ProfileFormat.Inspect(picker.SelectedPath);
                var text=$"改用以下 WDM 个人数据目录？\n{item.path}\n\n配置文件 {item.configs} 个，识别到操作备份 {item.backups} 条。"+
                    (item.version==0?"\n首次升级前会备份配置。":"")+"\n不合并两个目录。";
                if(MessageBox.Show(text,Name,MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return null;
                Wdm.Core.ProfileLocation.Recover(home,item,original);
                return new Wdm.Core.ProfileLocation(home,legacy);
            }catch(Exception ex){MessageBox.Show(ex.Message,Name,MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        return null;
    }
#endif

    [STAThread]
    public static void Main()
    {
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
#if UI_TEST
        try{
            using var window=new MainWindow();
            Application.Run(window);
        }finally{UiTestRun.Cleanup();}
#else
        try{
            var home=AppDomain.CurrentDomain.BaseDirectory;
            var legacy=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WDM","Preview");
            var key=new Wdm.Core.Storage(home,home).SettingsKey;
            using var start=new System.Threading.Mutex(false,@"Local\WdmStart-"+key);
            try{if(!start.WaitOne(0))throw new IOException("WDM 正在启动或迁移，请稍后重试。");}
            catch(System.Threading.AbandonedMutexException){}
            using var running=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,@"Local\WdmOpen-"+key,out var first);
            Wdm.Core.ProfileLocation? location;
            try{
                location=OpenData(home,legacy,first);
                if(location==null)return;
            }finally{start.ReleaseMutex();}
            if(location.Warning!="")MessageBox.Show(location.Warning,Name,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            Application.Run(new MainWindow(location));
        }catch(Exception ex){MessageBox.Show(ex.Message,Name,MessageBoxButtons.OK,MessageBoxIcon.Error);}
#endif
    }
}

partial class MainWindow : Form
{
    private readonly DictionaryWorkspace workspace;
    private WebView2 web=>workspace.View;
    private bool ready=>workspace.Ready;
    private int sidebarWidth {get=>workspace.SidebarWidth;set=>workspace.SidebarWidth=value;}
    private readonly JavaScriptSerializer json=new();
    private readonly string home = AppDomain.CurrentDomain.BaseDirectory;
    private readonly string profile;
    private bool closing,allowClose,checkingDraft;

#if UI_TEST
    public MainWindow(string? layoutProfile=null)
#else
    public MainWindow(Wdm.Core.ProfileLocation location)
#endif
    {
        Text = WdmInfo.Name + " · " + WdmInfo.Version;
        var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Icon=icon;
        Disposed+=(_,_)=>icon?.Dispose();
#if UI_TEST
        profile = layoutProfile??Path.Combine(UiTestRun.Root,"profile");
#else
        profile=location.Active;
#endif
        AutoScaleMode = AutoScaleMode.None;
        workspace=new DictionaryWorkspace(home,profile);
#if !UI_TEST
        workspace.Location=location;
#else
        var app=Directory.CreateDirectory(profile+"-app").FullName;
        Directory.CreateDirectory(profile);
        workspace.Location=new Wdm.Core.ProfileLocation(app,profile);
#endif
        workspace.WindowTheme+=theme=>SetWindowTheme(theme);
        workspace.CaptionMask+=(dpi,mask)=>SetCaptionMask(dpi,mask);
        workspace.CaptionSettings+=UpdateSettingsButton;
        workspace.CloseRequested+=ApproveClose;
        workspace.RendererFailed+=message=>{
            if(!closing&&!IsDisposed)MessageBox.Show(this,message,WdmInfo.Name,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        };
        RestoreWindow();
        Controls.Add(web);
        InitializeTitleBar();
        Shown += Start;
#if UI_TEST
        if(layoutProfile==null)Shown += RunTest;
        else Shown -= Start;
#endif
        FormClosing += async (_,e) => {
            if(workspace.Saving){allowClose=false;e.Cancel=true;return;}
            if(ready && !allowClose && e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;
                if(checkingDraft)return;
                checkingDraft=true;
                try { if(await workspace.CanCloseAsync())ApproveClose(); }
                finally {checkingDraft=false;}
                return;
            }
            closing=true;
            SaveWindow();
        };
        FormClosed+=(_,_)=>workspace.Dispose();
    }

    private void ApproveClose()
    {
        if(allowClose||closing||workspace.Saving||IsDisposed)return;
        BeginInvoke(new Action(()=>{
            if(closing||workspace.Saving||IsDisposed)return;
            allowClose=true;
            try{Close();}finally{allowClose=false;}
        }));
    }

    private async void Start(object? sender, EventArgs args)
    {
        try
        {
            UpdateSettingsButton(false,false,"设置");
            await workspace.InitializeAsync(defaultSize:initialSize);
            if(!closing)web.Focus();
        }
        catch (Exception ex)
        {
            if (closing) return;
#if UI_TEST
            File.WriteAllText(Path.Combine(home,"result.txt"),ex.ToString());
            Environment.ExitCode=1;
#else
            MessageBox.Show(this,ex.GetBaseException().Message,WdmInfo.Name,MessageBoxButtons.OK,MessageBoxIcon.Error);
#endif
            Close();
        }
    }
}
