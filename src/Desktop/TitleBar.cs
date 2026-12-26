using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

using System.Runtime.InteropServices;
using System.Windows.Forms;

partial class MainWindow
{
    // 保留系统可调整边框和窗口命令，只向上扩展客户区。WebView2 从拖动区下方开始。
    private const int WM_NCCALCSIZE = 0x83, WM_NCHITTEST = 0x84, WM_NCMOUSELEAVE = 0x2a2;
    private const int WM_DPICHANGED = 0x2e0, WM_SETTINGCHANGE = 0x1a;
    private const int HTCAPTION = 2, HTSYSMENU = 3, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14;
    private const int HTMINBUTTON = 8, HTMAXBUTTON = 9, HTCLOSE = 20;
    private const int WM_NCMOUSEMOVE = 0xa0, WM_NCLBUTTONDOWN = 0xa1, WM_NCLBUTTONDBLCLK = 0xa3;
    private const int WM_SYSCOMMAND = 0x112, SC_MINIMIZE = 0xf020, SC_MAXIMIZE = 0xf030, SC_RESTORE = 0xf120, SC_CLOSE = 0xf060;
    private const int SM_CYSIZEFRAME = 33, SM_CXPADDEDBORDER = 92;
    private const uint SWP_FRAMECHANGED = 0x20, SWP_NOMOVE = 2, SWP_NOSIZE = 1, SWP_NOZORDER = 4, SWP_NOACTIVATE = 16;
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseTracking { public int Size, Flags; public IntPtr Window; public int HoverTime; }
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref MouseTracking request);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    private Dictionary<string,UiPalette> _palettes => workspace.Palettes;
    private string? _windowTheme;
    private bool _customFrame;
    private const int WM_WINDOWPOSCHANGED = 0x47;
    private bool _updatingBounds;
    private int _hotButton, _pressedButton;
    private readonly Button _settingsButton = new() {
        AccessibleName = "设置", TabIndex = 1, Visible = false, FlatStyle = FlatStyle.Flat,
        UseVisualStyleBackColor = false, Margin = Padding.Empty
    };
    private readonly ToolTip _settingsTip = new();
    private Icon? _captionIcon;
    private bool _settingsOpen;
    private int _frameDpi = 96;
    private int Dip(int value) => (value * _frameDpi + 48) / 96;
    private int ResizeBand => GetSystemMetricsForDpi(SM_CYSIZEFRAME, (uint)_frameDpi) +
                              GetSystemMetricsForDpi(SM_CXPADDEDBORDER, (uint)_frameDpi);

    private void InitializeTitleBar()
    {
        DoubleBuffered = true;
        Disposed += (_, _) => { _captionIcon?.Dispose(); _captionMask?.Dispose(); _settingsTip.Dispose(); };
        // 设置属于应用，使用可聚焦的按钮。右侧三个系统命令仍按非客户区处理。
        _settingsButton.FlatAppearance.BorderSize = 0;
        _settingsButton.Paint += PaintSettingsButton;
        _settingsButton.Click += (_, _) => {
            if (!ready || closing) return;
            workspace.ToggleSettings();
        };
        Controls.Add(_settingsButton);
        Activated += (_, _) => InvalidateTitleBar();
        Deactivate += (_, _) => InvalidateTitleBar();
        SizeChanged += (_, _) => { PlaceSettingsButton(); InvalidateTitleBar(); };
        MouseCaptureChanged += (_, _) => {
            if (!Capture) { _pressedButton = 0; HighlightButton(0); }
        };
    }

    private void PlaceSettingsButton()
    {
        if (_customFrame)
        {
            int inset = Dip(4);
            _settingsButton.Bounds = new Rectangle(ClientSize.Width - 3 * Dip(46) - Dip(42),
                inset, Dip(34), Math.Max(0, Padding.Top - 2 * inset));
        }
        _settingsButton.Visible = _customFrame;
    }

    private void UpdateSettingsButton(bool open, bool enabled, string tip)
    {
        _settingsOpen = open;
        _settingsButton.Enabled = enabled;
        _settingsButton.AccessibleDescription = open ? "返回词库" : "打开设置";
        _settingsTip.SetToolTip(_settingsButton, tip);
        _settingsButton.Invalidate();
    }

    private void PaintSettingsButton(object? sender, PaintEventArgs e)
    {
        if (!_customFrame || _windowTheme == null) return;
        var button = _settingsButton;
        var palette = _palettes[_windowTheme];
        var box = button.ClientRectangle;
        int d=Dip(6);
        if(ClientSize.Width<=1||Padding.Top<=0||d<=0||box.Width<d||box.Height<d)return;
        var g = e.Graphics;
        // 使用与整窗相同的渐变坐标，按钮静止时不留底色。
        PaintTitleSurface(g, new Rectangle(-button.Left, -button.Top, ClientSize.Width, Padding.Top), palette);
        bool hot = button.Enabled && box.Contains(button.PointToClient(Cursor.Position));
        if (hot || _settingsOpen)
        {
            using var shade = new SolidBrush(Color.FromArgb(hot && button.Capture ? 44 : hot ? 28 : 20, palette["accent"]));
            using var path = new GraphicsPath();
            path.AddArc(0,0,d,d,180,90);
            path.AddArc(box.Width-d,0,d,d,270,90);
            path.AddArc(box.Width-d,box.Height-d,d,d,0,90);
            path.AddArc(0,box.Height-d,d,d,90,90);
            path.CloseFigure();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillPath(shade,path);
        }
        var color = palette[_settingsOpen || hot ? "accent" : ContainsFocus ? "ink" : "muted"];
        using var ink = new SolidBrush(button.Enabled ? color : Color.FromArgb(100,color));
        using var font = new Font("Segoe MDL2 Assets", Dip(15), FontStyle.Regular, GraphicsUnit.Pixel);
        using var center = new StringFormat { Alignment=StringAlignment.Center, LineAlignment=StringAlignment.Center };
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawString("\uE713",font,ink,box,center);
        if (button.Focused) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(box,-1,-1),color,palette["sky-glow"]);
    }

    private Bitmap? _captionMask;
    private void SetCaptionMask(long? dpi, string? encoded)
    {
        _captionMask?.Dispose();
        _captionMask = null;
        InvalidateTitleBar();
        if (dpi is null or <=0 or >576 || dpi != _frameDpi || encoded == null) return;
        int w = Dip(448), h = Dip(34), count = w*h;
        if (encoded.Length != ((count+2)/3)*4) return;
        byte[] alpha;
        try { alpha = Convert.FromBase64String(encoded); }
        catch (FormatException) { return; }
        if (alpha.Length != count) return;
        var pixels = new int[count];
        for (int i = 0; i < count; i++) pixels[i] = alpha[i] << 24;
        var bitmap = new Bitmap(w,h,PixelFormat.Format32bppArgb);
        var bits = bitmap.LockBits(new Rectangle(0,0,w,h), ImageLockMode.WriteOnly, bitmap.PixelFormat);
        try { Marshal.Copy(pixels,0,bits.Scan0,count); }
        finally { bitmap.UnlockBits(bits); }
        _captionMask = bitmap;
    }

    private void InvalidateTitleBar()
    {
        if (_customFrame)
        {
            Invalidate(new Rectangle(0, 0, ClientSize.Width, Padding.Top));
            _settingsButton.Invalidate();
        }
    }

    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        // Windows 已还原外框。WinForms 按标准标题栏再次换算相同的客户区时会多加一行高度。
        if (_updatingBounds && _customFrame && specified == BoundsSpecified.All &&
            WindowState == FormWindowState.Normal && x == Left && y == Top && width == Width &&
            height > Height && height == base.SizeFromClientSize(ClientSize).Height)
            height = Height;
        base.SetBoundsCore(x, y, width, height, specified);
    }

    private void SetWindowTheme(string theme, bool refresh = false)
    {
        if (!_palettes.ContainsKey(theme)) return;
        _windowTheme = theme;
        BackColor=web.DefaultBackgroundColor=_palettes[theme]["paper"];
        bool enabled = !SystemInformation.HighContrast && Application.RenderWithVisualStyles;
        if (_customFrame == enabled && !refresh) { InvalidateTitleBar(); return; }
        _frameDpi = (int)GetDpiForWindow(Handle);
        int side = Dip(16);
        if (enabled && Icon != null && _captionIcon?.Width != side)
        {
            _captionIcon?.Dispose();
            _captionIcon = new Icon(Icon, side, side);
        }
        _customFrame = enabled;
        workspace.UpdateCaption(enabled?_frameDpi:0);
        _hotButton = _pressedButton = 0;
        Padding = new Padding(0, enabled ? Dip(34) : 0, 0, 0);
        PlaceSettingsButton();
        SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
            SWP_FRAMECHANGED | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

        InvalidateTitleBar();
    }

    private int TitleButton(Point p)
    {
        if (p.Y < 0 || p.Y >= Padding.Top || !IsZoomed(Handle) && p.Y < Dip(4)) return 0;
        int offset = ClientSize.Width - 1 - p.X;
        if (offset < 0) return 0;
        return (offset / Dip(46)) switch { 0 => HTCLOSE, 1 => HTMAXBUTTON, 2 => HTMINBUTTON, _ => 0 };
    }

    private void HighlightButton(int hit)
    {
        if (_hotButton == hit) return;
        _hotButton = hit;
        InvalidateTitleBar();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_pressedButton != 0) HighlightButton(TitleButton(e.Location) == _pressedButton ? _pressedButton : 0);
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_pressedButton != 0 && e.Button == MouseButtons.Left)
        {
            int button = _pressedButton;
            _pressedButton = 0;
            Capture = false;
            HighlightButton(0);
            if (TitleButton(e.Location) == button)
            {
                int command = button == HTCLOSE ? SC_CLOSE : button == HTMINBUTTON ? SC_MINIMIZE :
                    IsZoomed(Handle) ? SC_RESTORE : SC_MAXIMIZE;
                PostMessage(Handle, WM_SYSCOMMAND, (IntPtr)command, IntPtr.Zero);
            }
        }
        base.OnMouseUp(e);
    }

    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0x0319 && ready) // WM_APPCOMMAND
        {
            var command=(m.LParam.ToInt64()>>16)&0xfff;
            if(command is 1 or 2){
                workspace.Navigate(command==1?-1:1);
                m.Result=(IntPtr)1;
                return;
            }
        }
        if (_customFrame)
        {
            if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
            {
                // 让 Windows 决定左右和下沿。最大化时顶部的隐形边框位于工作区外。
                int top = Marshal.ReadInt32(m.LParam, sizeof(int));
                base.WndProc(ref m);
                Marshal.WriteInt32(m.LParam, sizeof(int), top + (IsZoomed(m.HWnd) ? ResizeBand : 0));
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_WINDOWPOSCHANGED && !_updatingBounds)
            {
                _updatingBounds = true;
                try { base.WndProc(ref m); }
                finally { _updatingBounds = false; }
                return;
            }
            if (m.Msg == WM_NCHITTEST)
            {
                var p = PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
                if (p.Y >= 0 && p.Y < Padding.Top)
                {
                    int button = TitleButton(p);
                    if (_settingsButton.Bounds.Contains(p)) m.Result = (IntPtr)1; // HTCLIENT
                    else if (button != 0) m.Result = (IntPtr)button;
                    else if (!IsZoomed(m.HWnd) && p.Y < ResizeBand)
                        m.Result = (IntPtr)(p.X < ResizeBand ? HTTOPLEFT :
                            p.X >= ClientSize.Width - ResizeBand ? HTTOPRIGHT : HTTOP);
                    else if (p.X >= 0 && p.X < ClientSize.Width)
                        m.Result = (IntPtr)(p.X < Dip(34) ? HTSYSMENU : HTCAPTION);
                    else base.WndProc(ref m);
                    return;
                }
            }
            if (m.Msg == WM_NCMOUSELEAVE) HighlightButton(0);
            if (m.Msg is WM_NCMOUSEMOVE or WM_NCLBUTTONDOWN or WM_NCLBUTTONDBLCLK)
            {
                int hit = (int)m.WParam;
                if (hit is HTMINBUTTON or HTMAXBUTTON or HTCLOSE)
                {
                    if (m.Msg == WM_NCMOUSEMOVE)
                    {
                        var track = new MouseTracking { Size = Marshal.SizeOf<MouseTracking>(), Flags = 0x12, Window = Handle };
                        TrackMouseEvent(ref track);
                        HighlightButton(hit);
                    }
                    else
                    {
                        _pressedButton = hit;
                        Capture = true;
                        HighlightButton(hit);
                        InvalidateTitleBar();
                        return;
                    }
                }
                else HighlightButton(0);
            }
        }
        Rectangle suggested=Rectangle.Empty;
        if(m.Msg==WM_DPICHANGED&&m.LParam!=IntPtr.Zero&&WindowState==FormWindowState.Normal)
            suggested=Rectangle.FromLTRB(Marshal.ReadInt32(m.LParam),Marshal.ReadInt32(m.LParam,4),
                Marshal.ReadInt32(m.LParam,8),Marshal.ReadInt32(m.LParam,12));
        base.WndProc(ref m);
        if (m.Msg==WM_DPICHANGED && IsHandleCreated){
            bool resize=suggested.Width>0&&suggested.Height>0&&WindowState==FormWindowState.Normal;
            var screen=resize?Screen.FromRectangle(suggested):Screen.FromHandle(Handle);
            int dpi=(int)(m.WParam.ToInt64()&0xffff);
            MinimumSize=MinimumFor(screen.WorkingArea,dpi>0?dpi:(int)GetDpiForWindow(Handle));
            if(resize&&Bounds!=suggested)
                SetWindowPos(Handle,IntPtr.Zero,suggested.Left,suggested.Top,suggested.Width,suggested.Height,
                    SWP_NOZORDER|SWP_NOACTIVATE);
        }
        if (_windowTheme != null && (m.Msg == WM_DPICHANGED || m.Msg == WM_SETTINGCHANGE) && IsHandleCreated)
            SetWindowTheme(_windowTheme, true);
    }

    private static void PaintTitleSurface(Graphics graphics, Rectangle area, UiPalette palette)
    {
        using var fill = new LinearGradientBrush(area, palette.TitleStops[0], palette.TitleStops[4], 0f)
        {
            InterpolationColors = new ColorBlend
            {
                Positions = new[] { 0f, .22f, .54f, .85f, 1f },
                Colors = palette.TitleStops
            }
        };
        graphics.FillRectangle(fill, area);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int width = ClientSize.Width, height = Padding.Top;
        if (!_customFrame || _windowTheme == null || width <= 1 || height <= 0) return;
        var palette = _palettes[_windowTheme];
        PaintTitleSurface(e.Graphics, new Rectangle(0, 0, width, height), palette);
        int side = Dip(16);
        if (_captionIcon != null) e.Graphics.DrawIcon(_captionIcon, new Rectangle(Dip(12), (height - side) / 2, side, side));
        using var ink = new SolidBrush(palette[ContainsFocus ? "ink" : "muted"]);
        using var format = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var title = new Rectangle(Dip(35), 0, Math.Max(0, _settingsButton.Left - Dip(45)), height);
        if (_captionMask is Bitmap mask && mask.Height == height && mask.Width <= title.Width)
        {
            using var tint = new ImageAttributes();
            tint.SetColorMatrix(new ColorMatrix {
                Matrix40=ink.Color.R/255f, Matrix41=ink.Color.G/255f, Matrix42=ink.Color.B/255f
            });
            e.Graphics.DrawImage(mask,new Rectangle(title.X,0,mask.Width,height),0,0,mask.Width,height,GraphicsUnit.Pixel,tint);
        }
        else
        {
            using var titleFont = new Font("Microsoft YaHei UI", Dip(13), FontStyle.Regular, GraphicsUnit.Pixel);
            e.Graphics.DrawString(WdmInfo.Name + "   ·   " + WdmInfo.Version, titleFont, ink, title, format);
        }
        using var glyphs = new Font("Segoe MDL2 Assets", Dip(10), FontStyle.Regular, GraphicsUnit.Pixel);
        format.Alignment = StringAlignment.Center;
        var box = new Rectangle(width - Dip(46), 0, Dip(46), height);
        foreach (var button in new[] { HTCLOSE, HTMAXBUTTON, HTMINBUTTON })
        {
            bool hot = button == _hotButton, close = button == HTCLOSE;
            if (hot)
            {
                using var hover = new SolidBrush(close ? Color.FromArgb(_pressedButton == 0 ? 232 : 192,17,35)
                    : Color.FromArgb(_pressedButton == 0 ? 24 : 42,palette["ink"]));
                e.Graphics.FillRectangle(hover, box);
            }
            var symbol = close ? "\uE8BB" : button == HTMINBUTTON ? "\uE921" : IsZoomed(Handle) ? "\uE923" : "\uE922";
            e.Graphics.DrawString(symbol, glyphs, hot && close ? Brushes.White : ink, box, format);
            box.X -= box.Width;
        }
    }
}

