using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Wdm.Desktop;

partial class MainWindow
{
    // 坐标相对于显示器工作区，尺寸是普通窗口的外框尺寸。
    private sealed class WindowLayout
    {
        public string Monitor {get;set;}="";
        public int X {get;set;}
        public int Y {get;set;}
        public int Width {get;set;}
        public int Height {get;set;}
        public int Dpi {get;set;}
        public bool Maximized {get;set;}
        public int SidebarWidth {get;set;}
        public int InitialSize {get;set;}
        public bool Valid()=>Dpi is >=48 and <=960 && Width is >0 and <=100000 && Height is >0 and <=100000 &&
            X is >=-100000 and <=100000 && Y is >=-100000 and <=100000;
    }
    private string LayoutFile=>Path.Combine(profile,"window.json");
    private bool lastMaximized;
    private int initialSize;
    private WindowLayout ReadLayout()
    {
        try
        {
            if(File.Exists(LayoutFile))
                return json.Deserialize<WindowLayout>(File.ReadAllText(LayoutFile))??new WindowLayout();
            var legacy=Path.Combine(profile,"window.txt");
            return new WindowLayout{Maximized=File.Exists(legacy)&&File.ReadAllText(legacy).Trim()=="Maximized"};
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or OverflowException or FormatException)
        {
            return new WindowLayout();
        }
    }
    // WebView2 同时采用 Windows 显示缩放和辅助功能文字缩放。
    // 只用组合缩放计算首次尺寸和最小尺寸，不能再放大已保存的窗口。
    private static double ReadTextScale()
    {
        try
        {
            var factor=Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Accessibility","TextScaleFactor",100);
            if(factor is int percent && percent>=100 && percent<=225)return percent/100.0;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){ }
        return 1;
    }
    private static readonly double TextScale=ReadTextScale();
    private static int UiPixels(int logical,int dpi)=>(int)Math.Round(logical*TextScale*dpi/96);
    private static Size MinimumFor(Rectangle area,int dpi)=>new(
        Math.Min(area.Width,UiPixels(790,dpi)), Math.Min(area.Height,UiPixels(540,dpi)));

    private static Rectangle WindowBounds(WindowLayout saved,Rectangle area,int dpi,bool sameScreen)
    {
        var minimum=MinimumFor(area,dpi);
        bool valid=saved.Valid();
        int Scale(int value)=>(int)Math.Round((double)value*dpi/saved.Dpi);
        int width=valid?Scale(saved.Width):Math.Min(area.Width*82/100,UiPixels(1200,dpi));
        int height=valid?Scale(saved.Height):Math.Min(area.Height*84/100,UiPixels(780,dpi));
        width=Math.Max(minimum.Width,Math.Min(area.Width,width));
        height=Math.Max(minimum.Height,Math.Min(area.Height,height));
        int x=valid&&sameScreen?Scale(saved.X):(area.Width-width)/2;
        int y=valid&&sameScreen?Scale(saved.Y):(area.Height-height)/2;
        return new Rectangle(area.Left+Math.Max(0,Math.Min(area.Width-width,x)),
            area.Top+Math.Max(0,Math.Min(area.Height-height,y)),width,height);
    }
    private void RestoreWindow()
    {
        var saved=ReadLayout();
        // 旧版未选择字体时默认 16。记录首次使用的字号，避免新用户第二次启动被误判为旧版。
        initialSize=saved.InitialSize is 14 or 16 ? saved.InitialSize :
            new[]{LayoutFile,workspace.InterfaceFile,workspace.DomainsFile,workspace.RootsFile,Path.Combine(profile,"window.txt"),Path.Combine(profile,"palette.txt")}.Any(File.Exists) ? 16 : 14;
        sidebarWidth=saved.SidebarWidth;
        var prior=Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==saved.Monitor);
        var area=(prior??Screen.FromPoint(Cursor.Position)).WorkingArea;
        StartPosition=FormStartPosition.Manual;
        // 在目标屏创建句柄后取该屏的 DPI，避免按主屏缩放两次。
        Location=new Point(area.Left+area.Width/4,area.Top+area.Height/4);
        int dpi=(int)GetDpiForWindow(Handle);
        MinimumSize=MinimumFor(area,dpi);
        Bounds=WindowBounds(saved,area,dpi,prior!=null);
        lastMaximized=saved.Maximized;
        Resize+=(_,_)=>{
            if(WindowState!=FormWindowState.Minimized)lastMaximized=WindowState==FormWindowState.Maximized;
        };
        if(saved.Maximized)Shown+=(_,_)=>WindowState=FormWindowState.Maximized;
    }
    private int DpiForLayout(Screen screen)
    {
        var current=(int)GetDpiForWindow(Handle);
        if(Screen.FromHandle(Handle).DeviceName==screen.DeviceName)return current;
        // 最大化后跨屏时，RestoreBounds 可能仍在原屏。用目标屏上不显示的句柄读取其窗口 DPI。
        var probe=new NativeWindow();
        var area=screen.WorkingArea;
        try{
            probe.CreateHandle(new CreateParams{Style=unchecked((int)0x80000000),Width=1,Height=1,
                X=area.Left+area.Width/2,Y=area.Top+area.Height/2});
            int dpi=(int)GetDpiForWindow(probe.Handle);
            return dpi>0?dpi:current;
        }catch(System.ComponentModel.Win32Exception){return current;}
        finally{if(probe.Handle!=IntPtr.Zero)probe.DestroyHandle();}
    }

    private void SaveWindow()
    {
        var normal=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
        if(normal.Width<=0||normal.Height<=0)return;
        var screen=Screen.FromRectangle(normal);
        var layout=new WindowLayout{
            Monitor=screen.DeviceName, X=normal.Left-screen.WorkingArea.Left,Y=normal.Top-screen.WorkingArea.Top,
            Width=normal.Width,Height=normal.Height,Dpi=DpiForLayout(screen),SidebarWidth=sidebarWidth,InitialSize=initialSize,
            Maximized=WindowState==FormWindowState.Maximized || WindowState==FormWindowState.Minimized&&lastMaximized
        };
        try
        {
            Directory.CreateDirectory(profile);
            DictionaryWorkspace.WritePreference(LayoutFile,json.Serialize(layout));
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){ }
    }
}
