using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using ChatGPTQuotaSetup;

namespace ChatGPTQuota
{
    // Use the shell's full tooltip buffer. The hidden window only receives tray messages.
    sealed class NativeTrayIcon : NativeWindow, IDisposable
    {
        const int Callback=0x8001, LeftUp=0x202, RightUp=0x205;
        const uint Add=0, Modify=1, Delete=2, MessageFlag=1, IconFlag=2, TipFlag=4;
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Data
        {
            public int Size;
            public IntPtr Window;
            public uint Id,Flags,Message;
            public IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=Snapshot.TipLimit+1)] public string Tip;
            public uint State,StateMask;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string Info;
            public uint Version;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string Title;
            public uint InfoFlags;
            public Guid Guid;
            public IntPtr Balloon;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IconIdentifier
        {
            public int Size;
            public IntPtr Window;
            public uint Id;
            public Guid Guid;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct IconRect { public int Left,Top,Right,Bottom; }

        [DllImport("shell32.dll",ExactSpelling=true)]
        static extern int Shell_NotifyIconGetRect([In] ref IconIdentifier icon,out IconRect rect);
        [DllImport("shell32.dll",ExactSpelling=true)]
        static extern bool Shell_NotifyIconW(uint command,[In] ref Data data);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr window);

        readonly int taskbarCreated=RegisterWindowMessage("TaskbarCreated");
        Data data;
        bool visible,registered;
        public event Action LeftClick;
        public event Action RightClick;
        public event EventHandler Registered;
        internal Point PopupAnchor { get; private set; }

        public NativeTrayIcon()
        {
            CreateHandle(new CreateParams { Style=unchecked((int)0x80000000),ExStyle=0x80 });
            data=new Data { Size=Marshal.SizeOf(typeof(Data)),Window=Handle,Id=1,Message=Callback,Tip="" };
        }

        public string Text
        {
            get { return data.Tip; }
            set {
                if(value.Length>Snapshot.TipLimit) throw new ArgumentOutOfRangeException("value");
                data.Tip=value;
                Sync(TipFlag);
            }
        }
        public Icon Icon
        {
            set { data.Icon=value.Handle; Sync(IconFlag); }
        }
        public bool Visible
        {
            set { visible=value; Sync(IconFlag|TipFlag); }
        }

        void Sync(uint flags)
        {
            if(!visible || data.Icon==IntPtr.Zero) {
                if(registered) Shell_NotifyIconW(Delete,ref data);
                registered=false;
                return;
            }
            data.Flags=flags;
            if(registered && Shell_NotifyIconW(Modify,ref data)) return;
            data.Flags=MessageFlag|IconFlag|TipFlag;
            registered=Shell_NotifyIconW(Add,ref data) || Shell_NotifyIconW(Modify,ref data);
            if(registered && Registered!=null) Registered(this,EventArgs.Empty);
        }

        internal Rectangle Bounds()
        {
            if(!registered) return Rectangle.Empty;
            var id=new IconIdentifier { Size=Marshal.SizeOf(typeof(IconIdentifier)),Window=data.Window,Id=data.Id };
            IconRect r;
            if(Shell_NotifyIconGetRect(ref id,out r)!=0 || r.Right<=r.Left || r.Bottom<=r.Top) return Rectangle.Empty;
            return Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        }

        protected override void WndProc(ref Message m)
        {
            if(m.Msg==Callback) {
                if(!visible || m.WParam!=(IntPtr)data.Id || (m.LParam!=(IntPtr)LeftUp && m.LParam!=(IntPtr)RightUp)) return;
                // Capture before opening the menu. Async completions must not follow the pointer.
                Point click=Cursor.Position;
                Rectangle r=Bounds();
                PopupAnchor=r.IsEmpty ? click : new Point(r.Left+r.Width/2,r.Top+r.Height/2);
                if(m.LParam==(IntPtr)LeftUp && LeftClick!=null) LeftClick();
                if(m.LParam==(IntPtr)RightUp && RightClick!=null) {
                    SetForegroundWindow(Handle);
                    RightClick();
                }
                return;
            }
            if(taskbarCreated!=0 && m.Msg==taskbarCreated) {
                registered=false;
                Sync(IconFlag|TipFlag);
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            Visible=false;
            if(Handle!=IntPtr.Zero) DestroyHandle();
        }
    }

    internal enum TrayPalette { Dark, DarkGray, MediumGray, LightGray, Light }

    // Sample just nine pixels next to the digits, even on transparent taskbars.
    internal static class TrayBackground
    {
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,uint flags);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern int GetClassName(IntPtr window,StringBuilder name,int capacity);

        // Schedule by local wall time. A late wake-up consumes all missed slots at once.
        internal static DateTime NextSample(DateTime local)
        {
            if(local.Hour<11) return local.Date.AddHours(11);
            if(local.Hour<19) return local.Date.AddHours(19);
            return local.Date.AddDays(1).AddHours(11);
        }

        internal static Rectangle Strip(Rectangle bounds,int pixels)
        {
            if(bounds.Width<12 || bounds.Height<12 || bounds.Width>256 || bounds.Height>256)
                return Rectangle.Empty;
            // A padded slot lets us measure the wallpaper at the height of the strokes.
            int inset=(bounds.Width-pixels)/2;
            if(inset>=4 && pixels>=12)
                return new Rectangle(bounds.Left+inset-2,bounds.Top+(bounds.Height-9)/2,1,9);
            // Tight icon bounds: stay above the digits and clear of the top-right dot.
            return new Rectangle(bounds.Left+(bounds.Width-9)/3,
                bounds.Top+Math.Max(0,(bounds.Height-pixels)/2-1),9,1);
        }

        internal static double Read(Rectangle bounds,int pixels,out bool onTaskbar)
        {
            onTaskbar=false;
            var strip=Strip(bounds,pixels);
            if(strip.IsEmpty) return -1;
            try {
                if(bounds.Contains(Cursor.Position)) return -1;
                // Skip hidden, covered and locked desktops even if Explorer returns an old rect.
                var center=new Point(strip.X+strip.Width/2,strip.Y+strip.Height/2);
                var host=GetAncestor(WindowFromPoint(center),2); // GA_ROOT
                if(host==IntPtr.Zero) return -1;
                var name=new StringBuilder(64);
                GetClassName(host,name,name.Capacity);
                switch(name.ToString()) {
                    case "Shell_TrayWnd": case "Shell_SecondaryTrayWnd": onTaskbar=true; break;
                    case "NotifyIconOverflowWindow": case "TopLevelWindowForOverflowXamlIsland": break;
                    default: return -1;
                }
                using(var sample=new Bitmap(strip.Width,strip.Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb)) {
                    using(var g=Graphics.FromImage(sample))
                        g.CopyFromScreen(strip.Location,Point.Empty,strip.Size);
                    return Median(sample);
                }
            } catch(ExternalException) { return -1; }
              catch(ArgumentException) { return -1; }
              catch(System.Security.SecurityException) { return -1; }
        }

        internal static double Median(Bitmap sample)
        {
            int width=sample.Width;
            var samples=new double[width*sample.Height];
            for(int i=0;i<samples.Length;i++) samples[i]=Luminance(sample.GetPixel(i%width,i/width));
            Array.Sort(samples);
            return samples[samples.Length/2];
        }

        static double Linear(byte channel)
        {
            double s=channel/255.0;
            return s<=0.04045 ? s/12.92 : Math.Pow((s+0.055)/1.055,2.4);
        }

        internal static double Luminance(Color c)
        {
            return .2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B);
        }

        // Wider thresholds after the first sample prevent flicker on textured backgrounds.
        static readonly double[] initial = { .050, .140, .189, .80 };
        static readonly double[] rising  = { .055, .146, .193, .81 };
        static readonly double[] falling = { .045, .134, .185, .79 };

        internal static TrayPalette Choose(double background,TrayPalette? previous=null)
        {
            var upper=previous.HasValue ? rising : initial;
            int index=(int)previous.GetValueOrDefault();
            while(index<upper.Length && background>=upper[index]) index++;
            while(index>0 && background<falling[index-1]) index--;
            return (TrayPalette)index;
        }

        // Rows follow TrayPalette. Columns: 50–100%, 20–49%, 0–19%, stale/unavailable.
        static readonly int[,] colors = {
            { 0x7AD6B2, 0xFFCA64, 0xFF857F, 0xB5BFCD },
            { 0x89DEB9, 0xEBCF84, 0xF6B2A9, 0xD2D9E2 },
            { 0x96DFBE, 0xEBCF84, 0xF7C4C8, 0xD2D9E2 },
            { 0x08382B, 0x4E2606, 0x650919, 0x252A33 },
            { 0x17654E, 0xB37700, 0xB01D20, 0x535B68 }
        };

        internal static Color Ink(int level,TrayPalette palette)
        {
            int column=level<0 ? 3 : level<20 ? 2 : level<50 ? 1 : 0;
            return Color.FromArgb(unchecked((int)0xff000000) | colors[(int)palette,column]);
        }
    }

    internal static class Art
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int key, ref int value, int size);
        internal static void RoundWindow(IntPtr handle)
        {
            int round=2;
            DwmSetWindowAttribute(handle,33,ref round,4);
        }

        // Share the same thresholds between the taskbar, percentages and bars.
        public static Color Level(int n, bool light)
        {
            return TrayBackground.Ink(n,light ? TrayPalette.Light : TrayPalette.Dark);
        }

        public static void Box(Graphics g, Color color, float x, float y, float w, float h, float r)
        {
            float d = Math.Min(Math.Min(w, h), r * 2);
            if (d <= 0) return;
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(color)) {
                path.AddArc(x, y, d, d, 180, 90);
                path.AddArc(x + w - d, y, d, d, 270, 90);
                path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
                path.AddArc(x, y + h - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
            }
        }

        public static bool LightTaskbar()
        {
            try {
                return (int)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                                               "SystemUsesLightTheme",0) != 0;
            } catch (Exception) { return false; }
        }

        // Rasterize with the font's native hinting. Move the result only by whole
        // pixels; a fractional offset or resampling makes tiny strokes fuzzy.
        public static Bitmap Tile(int n, int size, bool light=false, bool updateDot=false, Color? ink=null)
        {
            var result=new Bitmap(size,size,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            Color color=ink ?? Level(n,light);
            string label=n<0 ? "–" : n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            int em=n==100 ? size : (int)Math.Round(size*.90,MidpointRounding.AwayFromZero);
            using (var mask=new Bitmap(size*2,size*2))
            using (var format=StringFormat.GenericTypographic) {
                int left, right, top, bottom;
                float scaleX=1f;
                do {
                    using (var g=Graphics.FromImage(mask))
                    using (var font=new Font("Segoe UI Semibold",em,FontStyle.Regular,GraphicsUnit.Pixel)) {
                        g.Clear(Color.Black);
                        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                        if (n==100) {
                            // Narrow the glyphs before rasterization. Place both zeros on
                            // whole pixels so the strokes stay separated in a 20 px icon.
                            const float widthScale=.65f;
                            float firstZero=(float)Math.Ceiling(em*.25);
                            float secondZero=firstZero+(float)Math.Ceiling(em*.40);
                            g.ScaleTransform(widthScale,1f);
                            g.DrawString("1",font,Brushes.White,0,size/4,format);
                            g.DrawString("0",font,Brushes.White,firstZero/widthScale,size/4,format);
                            g.DrawString("0",font,Brushes.White,secondZero/widthScale,size/4,format);
                        } else {
                            g.ScaleTransform(scaleX,1.11f);
                            g.DrawString(label,font,Brushes.White,size/4,size/4,format);
                        }
                    }
                    left=top=size*2;
                    right=bottom=-1;
                    for (int y=0;y<mask.Height;y++)
                        for (int x=0;x<mask.Width;x++) {
                            if (mask.GetPixel(x,y).R<12) continue;
                            left=Math.Min(x,left); top=Math.Min(y,top);
                            right=Math.Max(x,right); bottom=Math.Max(y,bottom);
                        }
                    int width=right-left+1, height=bottom-top+1;
                    if (width<=size && height<=size) break;
                    // At 125% some pairs ending in 4 are one pixel too wide. Keep their height.
                    if (size==20 && n>=10 && n<100 && width==size+1 && height<=size && scaleX==1f)
                        scaleX=(float)size/width;
                    else em--;
                } while (em>=6);
                int dx=(size-(right-left+1))/2, dy=(size-(bottom-top+1)+1)/2;
                if (updateDot) {
                    // Leave one clear row above the digits, preserving the font and its pixel grid.
                    int diameter=(int)Math.Round(size*.15,MidpointRounding.AwayFromZero);
                    diameter=Math.Min(diameter,size-(bottom-top+1)-1);
                    if (diameter>0) {
                        dy=Math.Max(dy,diameter+1);
                        using(var g=Graphics.FromImage(result))
                        using(var brush=new SolidBrush(light ? Color.FromArgb(229,22,54) : Color.FromArgb(255,83,97))) {
                            g.SmoothingMode=SmoothingMode.AntiAlias;
                            g.PixelOffsetMode=PixelOffsetMode.Half;
                            g.FillEllipse(brush,size-diameter,0,diameter,diameter);
                        }
                    }
                }
                for (int y=top;y<=bottom;y++)
                    for (int x=left;x<=right;x++) {
                        int alpha=mask.GetPixel(x,y).R;
                        // Lighten only the antialiased edges, leaving solid stems fully opaque.
                        if (size>=20 && n!=100) alpha-=alpha*(255-alpha)/(255*6);
                        if (alpha>0) result.SetPixel(dx+x-left,dy+y-top,Color.FromArgb(alpha,color));
                    }
            }
            return result;
        }

        public static Icon TrayIcon(int n, bool light, int size, bool updateDot=false, Color? ink=null)
        {
            // Store straight alpha in an ICO. Bitmap.GetHicon can darken translucent edges.
            using (var bmp = Tile(n,size,light,updateDot,ink))
            using (var stream = new MemoryStream())
            using (var ico = new BinaryWriter(stream)) {
                int maskBytes = ((size+31)/32)*4*size;
                ico.Write(new byte[]{0,0,1,0,1,0,(byte)size,(byte)size,0,0,1,0,32,0});
                ico.Write(40+size*size*4+maskBytes);
                ico.Write(22);
                // BITMAPINFOHEADER, followed by bottom-up BGRA and a 1-bit mask.
                ico.Write(40);
                ico.Write(size);
                ico.Write(size*2);
                ico.Write((short)1);
                ico.Write((short)32);
                ico.Write(new byte[24]);
                for (int y=size-1;y>=0;y--)
                    for (int x=0;x<size;x++)
                        ico.Write(bmp.GetPixel(x,y).ToArgb());
                ico.Write(new byte[maskBytes]);
                stream.Position=0;
                return new Icon(stream,size,size);
            }
        }
    }

    internal sealed class TrayContextMenu : ContextMenuStrip
    {
        bool versionDown;
        Task pendingHide;

        // Framework closes the menu here, before the item's own Click handler runs.
        protected override void OnItemClicked(ToolStripItemClickedEventArgs e)
        {
            if(!(e.ClickedItem is CheckMenuItem)) base.OnItemClicked(e);
        }

        protected override void OnItemAdded(ToolStripItemEventArgs e)
        {
            base.OnItemAdded(e);
            var parent=e.Item as ToolStripMenuItem;
            if(parent==null || !parent.HasDropDownItems) return;
            var sub=parent.DropDown;
            sub.MouseEnter+=delegate { pendingHide=null; };
            sub.MouseLeave+=delegate {
                // The parent window can receive MouseMove before the child gets MouseLeave.
                if(sub.Visible && !Bounds.Contains(MousePosition)) LeaveRows();
            };
            sub.PreviewKeyDown+=delegate { pendingHide=null; };
            sub.Closed+=delegate { pendingHide=null; };
        }

        protected override void OnPreviewKeyDown(PreviewKeyDownEventArgs e)
        {
            pendingHide=null;
            base.OnPreviewKeyDown(e);
        }

        internal void LeaveRows()
        {
            ToolStripMenuItem open=null;
            bool stale=false;
            foreach(ToolStripItem row in Items) {
                var item=row as ToolStripMenuItem;
                if(item==null) continue;
                if(item.Pressed && item.HasDropDownItems) open=item;
                else if(item.Selected) stale=true;
            }
            // During a submenu transition WinForms reselects the command just left.
            // Clear the actual selection so Enter cannot invoke a stale command.
            if(stale) base.OnLostFocus(EventArgs.Empty);
            if(open!=null && pendingHide==null && Visible) HideAfterCrossing(open);
        }

        async void HideAfterCrossing(ToolStripMenuItem open)
        {
            // Allow crossing the gap in either direction, without polling the pointer.
            var delay=pendingHide=Task.Delay(200);
            await delay;
            if(pendingHide!=delay) return;
            pendingHide=null;
            if(IsDisposed || !Visible || open.IsDisposed || !open.Pressed) return;
            var point=MousePosition;
            if(open.DropDown.Bounds.Contains(point) || open.Bounds.Contains(PointToClient(point))) return;
            open.HideDropDown();
            if(open.Selected) base.OnLostFocus(EventArgs.Empty);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            LeaveRows();
        }

        // The version shares a row with Exit but is never a mouse target.
        internal bool OverVersion(Point point)
        {
            var exit=GetItemAt(point) as ExitMenuItem;
            return exit!=null && point.X>=exit.Bounds.Left+exit.ExitWidth;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var row=GetItemAt(e.Location);
            if(row is ExitMenuItem && OverVersion(e.Location)) { OnMouseLeave(EventArgs.Empty); return; }
            base.OnMouseMove(e);
            if(row!=null && row.CanSelect && row.Enabled) pendingHide=null;
            else LeaveRows();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            versionDown=OverVersion(e.Location);
            if(!versionDown) { base.OnMouseDown(e); return; }
            // A keyboard selection may have changed while the pointer was stationary.
            base.OnMouseMove(e);
            OnMouseLeave(EventArgs.Empty);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool ignore=versionDown || OverVersion(e.Location);
            versionDown=false;
            // Release any pressed item without dispatching a click, including after a drag.
            base.OnMouseUp(ignore ? new MouseEventArgs(e.Button,e.Clicks,-1,-1,e.Delta) : e);
        }
    }

    internal sealed class CheckMenuItem : ToolStripMenuItem
    {
        const string Label="检查更新";
        bool pending;
        internal bool CanDownload { get; private set; }

        internal CheckMenuItem() : base(Label) {}

        internal void BeginCheck()
        {
            pending=true;
            Enabled=false;
            Text="检查中…";
        }

        internal void FinishCheck(Version latest)
        {
            // Closing the menu drops only this request's inline feedback.
            if(!pending) return;
            pending=false;
            CanDownload=latest!=null && latest>Updates.Current;
            Text=latest==null ? "检查失败" : CanDownload ? "新版 v"+latest : "已是最新版本";
            Enabled=latest==null || CanDownload;
        }

        internal void ResetCheck()
        {
            pending=CanDownload=false;
            Text=Label;
            Enabled=true;
        }
    }

    internal sealed class ExitMenuItem : ToolStripMenuItem
    {
        internal readonly string VersionText="v"+Updates.Current.ToString(3);
        internal Font VersionFont {get;private set;}
        internal int ExitWidth {get;private set;}

        internal ExitMenuItem() : base("退出")
        {
            AccessibleDescription="当前版本 "+VersionText;
        }

        internal int Measure(Font font,int inset,int portrait)
        {
            if(VersionFont!=null) VersionFont.Dispose();
            VersionFont=new Font(font.FontFamily,font.SizeInPoints*.875f,GraphicsUnit.Point);
            ExitWidth=TrayMenu.TextWidth(Text,font)+2*inset+portrait;
            return ExitWidth+TrayMenu.TextWidth(VersionText,VersionFont)+inset*3/2;
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing && VersionFont!=null) VersionFont.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class TrayMenu : ToolStripRenderer
    {
        internal const float FontSize=9.5f;
        const int Gap=4;
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
        const TextFormatFlags TextFlags=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|
            TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
        Color background,foreground,hover,line,highlightText,secondary;
        int inset;

        internal static int TextWidth(string text,Font font)
        {
            // The framework overload without a device context ignores NoPadding.
            using(var g=Graphics.FromHwnd(IntPtr.Zero))
                return TextRenderer.MeasureText(g,text,font,Size.Empty,TextFlags).Width;
        }

        readonly Sheet faces=new Sheet("Friends.png",3);
        internal void SetTheme(bool light,int channel=0)
        {
            bool contrast=SystemInformation.HighContrast;
            var skin=Episode.Guide[channel];
            background=contrast ? SystemColors.Menu : skin.Face(!light);
            foreground=contrast ? SystemColors.MenuText : skin.Ink(!light);
            hover=contrast ? SystemColors.Highlight : skin.Tint(!light);
            line=contrast ? SystemColors.MenuText : skin.Rule(!light);
            highlightText=contrast ? SystemColors.HighlightText : skin.AccentInk(!light);
            secondary=contrast ? SystemColors.MenuText : skin.Muted(!light);
        }

        internal void Apply(ToolStripDropDownMenu menu,Font font,bool compact=false)
        {
            var textFont=compact ? new Font(font.FontFamily,font.SizeInPoints*9f/FontSize,GraphicsUnit.Point) : font;
            menu.Font=textFont;
            if(compact) menu.Disposed+=delegate { textFont.Dispose(); };
            menu.ShowImageMargin=false;
            menu.ShowCheckMargin=false;
            menu.Renderer=this;
            inset=TextWidth("额",font);
            // WinForms rounds its preferred row height to even pixels. Size each row
            // from the scaled font instead, keeping two extra pixels on each edge.
            int pad=(int)Math.Round(font.Height*.225);
            int height=font.Height+2*(pad+2)-(compact ? 1 : 0);
            int gutter=compact ? 7*inset/2 : 4*inset;
            int portrait=menu is ContextMenuStrip ? inset*2 : 0;
            if(portrait>0) menu.Disposed+=delegate { faces.Dispose(); };
            menu.ItemAdded+=delegate(object sender,ToolStripItemEventArgs e) {
                var item=e.Item as ToolStripMenuItem;
                if(item==null) return;
                item.Padding=new Padding(0,pad,0,pad);
                item.ShowShortcutKeys=false;
                var exit=item as ExitMenuItem;
                int width=exit==null ? TextWidth(item.Text,textFont)+gutter+portrait : exit.Measure(textFont,inset,portrait);
                // Painting and hit testing must use the same full width.
                item.AutoSize=false;
                if(width>menu.MinimumSize.Width) {
                    // DropDownMenu otherwise widens itself when the check result arrives.
                    if(menu is TrayContextMenu) menu.MaximumSize=new Size(width,0);
                    menu.MinimumSize=new Size(width,0);
                    foreach(ToolStripItem row in menu.Items)
                        if(row is ToolStripMenuItem) row.Width=width;
                }
                item.Size=new Size(menu.MinimumSize.Width,height);
            };
            if(!(menu is ContextMenuStrip)) menu.Opened+=delegate { PositionSubmenu(menu); };
            menu.HandleCreated+=delegate { Art.RoundWindow(menu.Handle); };
        }

        internal static Point MainPosition(Point icon,Size size,Rectangle work)
        {
            var pos=Card.PopupPosition(icon,size,work);
            if(icon.Y<work.Top || icon.Y>=work.Bottom) return pos;
            // A side taskbar or the hidden-icons flyout can put the icon far from the bottom.
            int y=icon.Y-size.Height-20;
            if(icon.X<work.Left || icon.X>=work.Right) y=icon.Y-size.Height/2;
            else if(y<work.Top+10) y=icon.Y+20;
            pos.Y=Math.Max(work.Top+10,Math.Min(y,work.Bottom-size.Height-10));
            return pos;
        }

        internal static void AlignSubmenus(ContextMenuStrip menu,Rectangle work)
        {
            // Pick one side for the whole menu, after Windows has placed it.
            int widest=0;
            foreach(ToolStripItem item in menu.Items) {
                var parent=item as ToolStripMenuItem;
                if(parent!=null && parent.Available && parent.HasDropDownItems)
                    widest=Math.Max(widest,parent.DropDown.GetPreferredSize(Size.Empty).Width);
            }
            int right=work.Right-menu.Right, left=menu.Left-work.Left;
            menu.DefaultDropDownDirection=right>=widest+Gap+10 || right>=left
                ? ToolStripDropDownDirection.Right : ToolStripDropDownDirection.Left;
        }

        static void PositionSubmenu(ToolStripDropDownMenu sub)
        {
            var item=sub.OwnerItem;
            if(item==null || item.Owner==null) return;
            var menu=item.Owner;
            var work=Screen.FromRectangle(menu.Bounds).WorkingArea;
            bool left=menu.DefaultDropDownDirection==ToolStripDropDownDirection.Left;
            int x=left ? menu.Left-sub.Width-Gap : menu.Right+Gap;
            int row=menu.Top+item.Bounds.Top-sub.Padding.Top;
            int y=Math.Max(work.Top+10,Math.Min(row,menu.Bottom-sub.Height));
            if(x<work.Left || x+sub.Width>work.Right || y+sub.Height>work.Bottom) return;
            // WinForms snaps Location back to the owner item. Move only the existing popup.
            const uint NoSize=1,NoZOrder=4,NoActivate=16;
            SetWindowPos(sub.Handle,IntPtr.Zero,x,y,0,0,NoSize|NoZOrder|NoActivate);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(background);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if(e.Item.Selected && e.Item.Enabled) {
                var exit=e.Item as ExitMenuItem;
                int width=exit==null ? e.Item.Width : exit.ExitWidth;
                float pad=inset*.23f;
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                Art.Box(e.Graphics,hover,pad,1,width-2*pad,e.Item.Height-2,pad*1.35f);
            }
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var color=!e.Item.Enabled ? secondary : e.Item.Selected ? highlightText : foreground;
            var rect=new Rectangle(inset,0,e.Item.Width-2*inset,e.Item.Height);
            if(e.Item.Owner is ContextMenuStrip) {
                int portrait=e.Item is ExitMenuItem ? 1 : e.Item is CheckMenuItem ? 0 :
                    e.Text=="开机自启" ? 2 : e.Text=="额度周期" ? 5 : 3;
                float side=Math.Min(e.Item.Height-3,inset*1.75f);
                faces.Paint(e.Graphics,portrait,inset*.58f,(e.Item.Height-side)/2f,side);
                rect.X+=2*inset;rect.Width-=2*inset;
            }
            TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,rect,color,TextFlags|TextFormatFlags.EndEllipsis);
            var exit=e.Item as ExitMenuItem;
            if(exit!=null) {
                TextRenderer.DrawText(e.Graphics,exit.VersionText,exit.VersionFont,rect,secondary,TextFlags|TextFormatFlags.Right);
            } else if(e.Item is ToolStripMenuItem && ((ToolStripMenuItem)e.Item).Checked) {
                DrawMark(e.Graphics,e.Item,color,false);
            }
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            DrawMark(e.Graphics,e.Item,e.Item.Selected ? highlightText : foreground,true);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int mid=e.Item.Height/2;
            using(var pen=new Pen(line)) e.Graphics.DrawLine(pen,inset/2,mid,e.Item.Width-inset/2,mid);
        }

        void DrawMark(Graphics g,ToolStripItem item,Color color,bool arrow)
        {
            float u=inset/17f,x=item.Width-inset-5*u,y=(item.Height-1)/2f;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(color,Math.Max(1.4f,1.8f*u))) {
                pen.LineJoin=LineJoin.Round;
                pen.StartCap=pen.EndCap=LineCap.Round;
                if(arrow) {
                    float dx=(item.Owner.DefaultDropDownDirection==ToolStripDropDownDirection.Left ? -2.3f : 2.3f)*u;
                    g.DrawLines(pen,new[]{new PointF(x-dx,y-4.6f*u),new PointF(x+dx,y),new PointF(x-dx,y+4.6f*u)});
                } else g.DrawLines(pen,new[]{new PointF(x-5.5f*u,y),new PointF(x-1.8f*u,y+3.8f*u),new PointF(x+5.5f*u,y-4.5f*u)});
            }
        }
    }

    internal sealed partial class Card : Form
    {
        const int Wide = 360;
        const int Header = 150, RowsTop = Header+42, Row = 101;
        readonly Sheet faces=new Sheet("Friends.png",3);
        int channel,stationHover=-1;
        internal int Channel {get {return channel;}}
        internal event Action<int> ChannelChanged;
        internal void Tune(int number) {
            int count=Episode.Guide.Length;
            int next=(number%count+count)%count;
            if(next==channel) return;
            channel=next;
            dark=Episode.Guide[next].NightScene;
            SwitchView(View.Daily);
            if(ChannelChanged!=null) ChannelChanged(next);
        }
        int StationAt(Point p) {
            float x=p.X/scale,y=p.Y/scale-Header;
            if(y<5 || y>=37) return -1;
            if(x>=277 && x<346) return Episode.Guide.Length;
            return x>=192 && x<192+Episode.Guide.Length*16 ? (int)((x-192)/16) : -1;
        }
        readonly NewYearBanner banner=new NewYearBanner();
        const int UpdateHeight = 40;
        const int IgnoreLeft = 114, IgnoreRight = 200, ActionLeft = 209, ActionRight = 347;
        int FooterTop { get { return UpdateTop + (HasBanner ? UpdateHeight : 0); } }
        int Tall { get { return FooterTop + 52; } }
        float scale;
        bool dark;
        enum Target { None, Refresh, Ignore, Update, Restore, Camera, Cake, Pan, Hat, Star, Attic }
        Target hover;
        public static readonly int[] Choices = { 1, 2, 5, 10 };
        public int Minutes { get; private set; }
        internal string UpdateVersion { get; set; }
        string UpdateText { get { return "新版 v"+UpdateVersion; } }
        internal event Action UpdateClicked;
        internal event Action IgnoreClicked;
        bool HasBanner { get { return !String.IsNullOrEmpty(UpdateVersion); } }
        int UpdateTop { get { return RowsTop + (data==null || data.Windows==null ? 1 : Math.Max(1,data.Windows.Length))*Row; } }
        Snapshot data;
        bool busy;
        readonly Action refresh;

        public Card(Action onRefresh, int minutes = 5)
        {
            refresh = onRefresh;
            Minutes = Array.IndexOf(Choices, minutes) >= 0 ? minutes : 5;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            ShowInTaskbar = false;
            TopMost = true;
            Text = "ChatGPT Quota";
            KeyPreview = true;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            Deactivate += delegate { Hide(); };
            // The tray also uses this handle for update and shutdown callbacks.
            FormClosing += delegate(object sender,FormClosingEventArgs e) {
                if(e.CloseReason!=CloseReason.UserClosing) return;
                e.Cancel=true;
                Hide();
            };
            KeyDown += delegate(object s, KeyEventArgs e) {
                if (e.KeyData == Keys.Escape) Hide();
                else if (!busy && (e.KeyData == Keys.F5 || e.KeyData == Keys.Enter)) refresh();
                else if (e.KeyData == Keys.I && HasBanner && IgnoreClicked!=null) IgnoreClicked();
                else if (e.KeyData == Keys.U && HasBanner && UpdateClicked!=null) UpdateClicked();
                else return;
                e.SuppressKeyPress=true;
            };
            MouseLeave += delegate { if(pressed!=Target.Hat) SetHover(Target.None); };
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; cp.ExStyle |= 0x80; return cp; }
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Art.RoundWindow(Handle);
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(keyData==Keys.Left || keyData==Keys.Right) {
                Tune(channel+(keyData==Keys.Right ? 1 : -1));
                return true;
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }

        internal void SetInterval(int minutes)
        {
            if (minutes==Minutes || Array.IndexOf(Choices,minutes)<0) return;
            Minutes=minutes;
            Invalidate();
        }
        Target ButtonAt(Point p)
        {
            if (HasBanner && p.Y>=UpdateTop*scale && p.Y<(UpdateTop+30)*scale) {
                if (p.X>=IgnoreLeft*scale && p.X<IgnoreRight*scale) return Target.Ignore;
                if (p.X>=ActionLeft*scale && p.X<ActionRight*scale) return Target.Update;
            }
            if (!busy && p.X>=235*scale && p.X<347*scale &&
                p.Y>=(FooterTop+7)*scale && p.Y<(FooterTop+41)*scale) return Target.Refresh;
            return Target.None;
        }
        // Only test hidden details for presses and releases, never for hover.
        Target HitAt(Point p)
        {
            var button=ButtonAt(p);
            return button==Target.None ? DetailAt(p) : button;
        }
        internal void ClickAt(Point p)
        {
            int station=StationAt(p);
            if(station>=0) {
                Tune(station==Episode.Guide.Length ? channel+1 : station);
                return;
            }
            var button=HitAt(p);
            if (button==Target.Refresh) refresh();
            else if (button==Target.Ignore && IgnoreClicked!=null) IgnoreClicked();
            else if (button==Target.Update && UpdateClicked!=null) UpdateClicked();
            else ClickDetail(button);
        }
        void SetHover(Target value,int station=-1)
        {
            if (hover == value && stationHover==station) return;
            hover = value;
            stationHover = station;
            Cursor = hover!=Target.None || station>=0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
        internal static Point PopupPosition(Point anchor,Size size,Rectangle area)
        {
            int x=Math.Max(area.Left+8,Math.Min(area.Right-size.Width-10,anchor.X-size.Width/2));
            int y=anchor.Y<area.Top ? area.Top+10 : area.Bottom-size.Height-10;
            return new Point(x,Math.Max(area.Top,y));
        }

        public void Present(Snapshot snap, bool loading, Point anchor, string tip)
        {
            Configure(snap,loading,Episode.Guide[channel].NightScene,scale,tip);
            Location=PopupPosition(anchor,Size,Screen.FromPoint(anchor).WorkingArea);
            // The refresh can finish while the pointer stays over the same button.
            var pointer=PointToClient(Cursor.Position);
            if (!Visible) { Show(); Activate(); }
            if(pressed!=Target.Hat) SetHover(ButtonAt(pointer),StationAt(pointer));
        }
        public void Configure(Snapshot snap, bool loading, bool night, float dpi, string tip=null)
        {
            data = snap;
            busy = loading;
            dark = night;
            scale = dpi;
            ClientSize=new Size((int)Math.Round(Wide*scale),(int)Math.Round(Tall*scale));
            AccessibleName = data == null ? "查询额度中…" : tip ?? data.Tip();
            AccessibleDescription="左右方向键换台"+(HasBanner ? "。"+UpdateText+"，按 I 忽略此版本，按 U 前往下载" : "");
            Invalidate();
        }

        static void Write(Graphics g,string text,Color color,float size,float x,float y,float w,float h,bool bold=false,StringAlignment align=StringAlignment.Near,bool latin=false)
        {
            using (var font = new Font(latin ? "Segoe UI" : "Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var fmt = new StringFormat { Alignment = align,
                LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
                g.DrawString(text,font,brush,new RectangleF(x,y,w,h),fmt);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing) {CancelInput();banner.Dispose();faces.Dispose();props.Dispose();}
            base.Dispose(disposing);
        }
        void ChannelStrip(Graphics g,Episode skin)
        {
            Color key=skin.AccentInk(dark),paper=skin.Paper(dark),ink=skin.Ink(dark);
            float y=Header+21;
            using(var p=new Pen(key,1.45f)) {
                p.StartCap=p.EndCap=LineCap.Round;
                g.DrawLine(p,27,y-7,22,y-13);
                g.DrawLine(p,27,y-7,33,y-14);
            }
            Art.Box(g,key,15,y-8,31,20,5);
            Art.Box(g,paper,17,y-6,21,16,3);
            Write(g,(channel+1).ToString("00"),key,11,16.7f,y-7,21.5f,18,true,StringAlignment.Center,true);
            using(var b=new SolidBrush(paper)) {
                g.FillEllipse(b,40,y-3,3,3);g.FillEllipse(b,40,y+3,3,3);
            }
            Write(g,ChannelTitle,ink,14.2f,52,Header,136,43,true);
            for(int i=0;i<Episode.Guide.Length;i++) {
                float cx=200+16*i, r=i==stationHover ? 4 : 2.6f;
                if(i==channel) Art.Box(g,key,cx-5.4f,y-3.1f,10.8f,6.2f,3);
                else {
                    Color col=i==stationHover ? key : NewYear.Mix(paper,ink,30);
                    using(var b=new SolidBrush(col)) g.FillEllipse(b,cx-r,y-r,2*r,2*r);
                }
            }
            bool over=stationHover==Episode.Guide.Length;
            Art.Box(g,over?key:skin.Face(dark),277,y-13,69,26,13);
            Color control=over?paper:key;
            Write(g,"换台",control,12,285,y-13,35,26,true,StringAlignment.Center);
            using(var p=new Pen(control,1.6f)){
                p.LineJoin=LineJoin.Round;p.StartCap=p.EndCap=LineCap.Round;
                for(int i=324;i<333;i+=5) g.DrawLines(p,new[]{new PointF(i,y-3.3f),new PointF(i+3.4f,y),new PointF(i,y+3.3f)});
            }
        }
        void DrawWindow(Graphics g,Episode skin,int index,int y)
        {
            var w=data.Windows[index];
            int n=w.Remaining;
            Color ink=skin.Ink(dark),sub=skin.Muted(dark),face=skin.Face(dark);
            Color bar=Art.Level(data.Stale ? -1 : n,!dark);
            Art.Box(g,face,12,y,336,94,14);
            faces.Paint(g,index==0 ? skin.First : skin.Second,20,y+5,33);
            Write(g,w.Label,ink,14.5f,55,y+4,169,35,true);
            Write(g,n+"%",bar,28,235,y-1,101,44,true,StringAlignment.Far,true);
            Art.Box(g,skin.Rule(dark),26,y+45,308,8,4);
            if(n>0) {
                float wFill=3.08f*n;
                if(wFill>=8) Art.Box(g,bar,26,y+45,wFill,8,4);
                else using (var b=new SolidBrush(bar)) g.FillEllipse(b,26,y+45,wFill,8);
            }
            DrawMarker(g,index,n,bar,face);
            string duration=w.Countdown(DateTimeOffset.Now);
            if(duration.Length==0) {
                Write(g,w.ResetStatus,sub,12.5f,24,y+58,310,29);
            } else {
                Write(g,duration+" 后重置",sub,13,24,y+58,202,29);
                Write(g,w.ResetLabel,sub,12.7f,232,y+58,104,29,align:StringAlignment.Far);
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            var skin=Episode.Guide[channel];
            Color paper=skin.Paper(dark),fg=skin.Ink(dark),sub=skin.Muted(dark),accent=skin.AccentInk(dark);
            g.Clear(paper);
            banner.Paint(g,ClientSize.Width,(int)Math.Round(Header*scale),StillName);
            g.ScaleTransform(scale,scale);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            ChannelStrip(g,skin);
            if (data==null || data.Error!=null || data.Windows==null || data.Windows.Length==0) {
                Art.Box(g,skin.Face(dark),12,RowsTop,336,94,14);
                faces.Paint(g,data==null ? 0 : 1,24,RowsTop+18,54);
                Write(g,data==null ? "查询额度中…" : "暂无法获取额度",fg,16,88,RowsTop+14,247,31,true);
                Write(g,data==null ? "正在连接…" : data.Error??"请稍后再试",sub,12,88,RowsTop+46,247,29);
            } else {
                for(int i=0;i<data.Windows.Length;i++) DrawWindow(g,skin,i,RowsTop+i*Row);
            }
            if(HasBanner) {
                int y=UpdateTop;
                Art.Box(g,skin.Face(dark),12,y,336,30,9);
                Write(g,UpdateText,accent,12,22,y,IgnoreLeft-22,30,true);
                if(hover==Target.Ignore) Art.Box(g,skin.Tint(dark),IgnoreLeft,y,IgnoreRight-IgnoreLeft,30,8);
                Write(g,"忽略此版本",sub,12,IgnoreLeft,y,IgnoreRight-IgnoreLeft,30,false,StringAlignment.Center);
                if(hover==Target.Update) Art.Box(g,skin.Tint(dark),ActionLeft,y,ActionRight-ActionLeft,30,8);
                Write(g,"前往下载",accent,12,ActionLeft,y,ActionRight-ActionLeft-16,30,true,StringAlignment.Center);
                using(var pen=new Pen(accent,1.5f)) {
                    pen.StartCap=pen.EndCap=LineCap.Round;
                    g.DrawLine(pen,307,y+20,316,y+11);
                    g.DrawLines(pen,new[]{new Point(308,y+11),new Point(316,y+11),new Point(316,y+19)});
                }
            }
            int top=FooterTop;
            if (!busy && data!=null && data.Stale) {
                Write(g,"刷新失败",sub,12.5f,17,top+4,98,20);
                Write(g,"上次 "+data.Time.ToString("HH:mm"),sub,12,17,top+22,98,20);
            } else {
                string status=busy ? "刷新中…" : data==null || data.Error!=null ? "稍后重试" : "刷新于 "+data.Time.ToString("HH:mm");
                Write(g,status,sub,12.5f,17,top-2,99,52);
            }
            using(var pen=new Pen(NewYear.Mix(paper,fg,24),1))
                g.DrawLine(pen,114,top+17,114,top+31);
            using(var pen=new Pen(sub,1.2f)) {
                pen.StartCap=pen.EndCap=LineCap.Round;
                pen.LineJoin=LineJoin.Round;
                g.DrawEllipse(pen,126,top+18,12,12);
                g.DrawLines(pen,new[]{new PointF(132,top+20.8f),new PointF(132,top+24),new PointF(134.2f,top+25.5f)});
            }
            Write(g,Minutes+"m",sub,12.5f,141,top-2,45,52,latin:true);
            int prop=(int)Prop.Camera+channel+(channel==4 && scene!=View.Daily ? 1 : 0);
            DrawProp(g,(Prop)prop,202,top+24,42);
            Color key=busy ? sub : hover==Target.Refresh ? paper : accent;
            Art.Box(g,hover==Target.Refresh && !busy ? accent : skin.Face(dark),235,top+7,112,34,13);
            faces.Paint(g,skin.Button,253,top+8,31);
            Write(g,"刷新",key,13.2f,288,top+7,49,34,true,StringAlignment.Center);
            DrawIllustrationDetails(g);
        }
    }
}
