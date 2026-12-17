using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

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
        public ContextMenuStrip ContextMenuStrip { get; set; }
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
        }

        Point IconCenter(Point click)
        {
            var id=new IconIdentifier { Size=Marshal.SizeOf(typeof(IconIdentifier)),Window=data.Window,Id=data.Id };
            IconRect r;
            if(Shell_NotifyIconGetRect(ref id,out r)!=0 || r.Right<=r.Left || r.Bottom<=r.Top) return click;
            return new Point(r.Left+(r.Right-r.Left)/2,r.Top+(r.Bottom-r.Top)/2);
        }

        protected override void WndProc(ref Message m)
        {
            if(m.Msg==Callback) {
                if(!visible || m.WParam!=(IntPtr)data.Id || (m.LParam!=(IntPtr)LeftUp && m.LParam!=(IntPtr)RightUp)) return;
                // Capture before opening the menu. Async completions must not follow the pointer.
                Point click=Cursor.Position;
                PopupAnchor=IconCenter(click);
                if(m.LParam==(IntPtr)LeftUp && LeftClick!=null) LeftClick();
                if(m.LParam==(IntPtr)RightUp && ContextMenuStrip!=null) {
                    SetForegroundWindow(Handle);
                    var size=ContextMenuStrip.GetPreferredSize(Size.Empty);
                    ContextMenuStrip.Show(TrayMenu.MainPosition(PopupAnchor,size,Screen.FromPoint(PopupAnchor).WorkingArea));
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
            if (n < 0) return light ? Color.FromArgb(83,91,104) : Color.FromArgb(181,191,205);
            if (n < 20) return light ? Color.FromArgb(176,29,32) : Color.FromArgb(255,133,127);
            if (n < 50) return light ? Color.FromArgb(140,78,0) : Color.FromArgb(255,202,100);
            return light ? Color.FromArgb(23,101,78) : Color.FromArgb(122,214,178);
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
        public static Bitmap Tile(int n, int size, bool light=false)
        {
            var result=new Bitmap(size,size,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            Color color=Level(n,light);
            string label=n<0 ? "–" : n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            int em=n==100 ? size : (int)Math.Round(size*.90,MidpointRounding.AwayFromZero);
            using (var mask=new Bitmap(size*2,size*2))
            using (var format=StringFormat.GenericTypographic) {
                int left, right, top, bottom;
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
                            g.ScaleTransform(1f,1.11f);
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
                    em--;
                } while ((right-left+1>size || bottom-top+1>size) && em>=6);
                int dx=(size-(right-left+1))/2, dy=(size-(bottom-top+1)+1)/2;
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

        public static Icon TrayIcon(int n, bool light, int size)
        {
            // Store straight alpha in an ICO. Bitmap.GetHicon can darken translucent edges.
            using (var bmp = Tile(n,size,light))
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

    // Keep the standard menu's hit testing and keyboard handling.
    internal sealed class TrayMenu : ToolStripRenderer
    {
        internal const float FontSize=10f;
        const int Gap=4;
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
        Color background,foreground,hover,line,highlightText;

        internal void SetTheme(bool light)
        {
            bool contrast=SystemInformation.HighContrast;
            background=contrast ? SystemColors.Menu : light ? Color.FromArgb(250,250,250) : Color.FromArgb(44,44,44);
            foreground=contrast ? SystemColors.MenuText : light ? Color.FromArgb(28,28,28) : Color.WhiteSmoke;
            hover=contrast ? SystemColors.Highlight : light ? Color.FromArgb(233,233,233) : Color.FromArgb(65,65,65);
            line=contrast ? SystemColors.MenuText : light ? Color.Gainsboro : Color.FromArgb(66,66,66);
            highlightText=contrast ? SystemColors.HighlightText : foreground;
        }

        internal void Apply(ToolStripDropDownMenu menu,Font font)
        {
            menu.Font=font;
            menu.ShowImageMargin=false;
            menu.ShowCheckMargin=true;
            menu.Renderer=this;
            int pad=(int)Math.Round(font.Height*.22);
            menu.ItemAdded+=delegate(object sender,ToolStripItemEventArgs e) {
                var item=e.Item as ToolStripMenuItem;
                if(item==null) return;
                item.Padding=new Padding(0,pad,0,pad);
                if(menu is ContextMenuStrip) item.ShowShortcutKeys=false;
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
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                Art.Box(e.Graphics,hover,4,1,e.Item.Width-8,e.Item.Height-2,5);
            }
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var color=!e.Item.Enabled ? SystemColors.GrayText : e.Item.Selected ? highlightText : foreground;
            var rect=new Rectangle(e.TextRectangle.X,0,e.TextRectangle.Width,e.Item.Height);
            TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,rect,color,
                TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor=e.Item.Selected ? highlightText : foreground;
            if(e.Item.Owner.DefaultDropDownDirection==ToolStripDropDownDirection.Left)
                e.Direction=ArrowDirection.Left;
            base.OnRenderArrow(e);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int mid=e.Item.Height/2;
            using(var pen=new Pen(line)) e.Graphics.DrawLine(pen,1,mid,e.Item.Width-2,mid);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            float u=e.Item.Height/40f,x=e.ImageRectangle.Left+e.ImageRectangle.Width/2f+4*u,y=e.Item.Height/2f;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(e.Item.Selected ? highlightText : foreground,Math.Max(1.5f,2*u)))
                e.Graphics.DrawLines(pen,new[]{new PointF(x-6*u,y),new PointF(x-2*u,y+4*u),new PointF(x+6*u,y-5*u)});
        }
    }

    internal enum UpdateStep { Available, Downloading, Verifying, Failed, Rejected, NotStarted, Installing, Current, CheckFailed }

    internal sealed class Card : Form
    {
        const int Wide = 316;
        const int Row = 102;
        const int UpdateHeight = 40;
        const int NotesLeft = 139, NotesWidth = 64, ActionLeft = 209, ActionRight = 296;
        int FooterTop { get { return UpdateTop + (HasBanner ? UpdateHeight : 0); } }
        int Tall { get { return FooterTop + 52; } }
        float scale;
        bool dark;
        enum Target { None, Refresh, Notes, Update }
        Target hover;
        public static readonly int[] Choices = { 1, 2, 5, 10, 15, 30 };
        public int Minutes { get; private set; }
        internal string UpdateVersion { get; set; }
        internal bool ManualUpdate { get; set; }
        UpdateStep step;
        int percent;
        internal bool ShowingCheckResult { get { return step==UpdateStep.Current || step==UpdateStep.CheckFailed; } }
        bool UpdateEnabled { get { return HasBanner && !ShowingCheckResult && step!=UpdateStep.Verifying && step!=UpdateStep.Installing; } }
        bool ShowNotes { get { return HasBanner && step==UpdateStep.Available; } }
        int ActionStart { get { return step==UpdateStep.Downloading ? 240 : ActionLeft; } }
        string UpdateText {
            get {
                switch (step) {
                    case UpdateStep.Current: return "已是最新版本 v"+Updates.Current.ToString(3);
                    case UpdateStep.CheckFailed: return "检查更新失败，请稍后重试";
                    case UpdateStep.Downloading: return "下载中  "+percent+"%";
                    case UpdateStep.Verifying: return "正在验证签名…";
                    case UpdateStep.Failed: return "更新失败";
                    case UpdateStep.Rejected: return "签名验证失败";
                    case UpdateStep.NotStarted: return "安装程序未启动";
                    case UpdateStep.Installing: return "已验证，等待安装";
                    default: return "新版本 v"+UpdateVersion;
                }
            }
        }
        string UpdateAction {
            get {
                switch (step) {
                    case UpdateStep.Available: return ManualUpdate ? "GitHub" : "立即更新";
                    case UpdateStep.Downloading: return "取消";
                    case UpdateStep.NotStarted: return "重试启动";
                    case UpdateStep.Rejected:
                    case UpdateStep.Failed: return "重试";
                    default: return "";
                }
            }
        }
        internal void SetUpdateStep(UpdateStep value,int progress=0)
        {
            if ((step!=value || !HasBanner) && (hover==Target.Update || hover==Target.Notes)) SetHover(Target.None);
            step=value;
            percent=Math.Max(0,Math.Min(100,progress));
            DescribeUpdate();
            Invalidate();
        }
        void DescribeUpdate()
        {
            AccessibleDescription=HasBanner ? UpdateText+(ShowNotes ? "，按 L 查看更新日志" : "")+
                (UpdateEnabled ? "，按 U "+UpdateAction : "") : null;
        }
        internal event Action UpdateNotesClicked;
        internal event Action UpdateClicked;
        bool HasBanner { get { return ShowingCheckResult || !String.IsNullOrEmpty(UpdateVersion); } }
        int UpdateTop { get { return 56 + (data==null ? 1 : Math.Max(1,data.Windows.Length))*Row; } }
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
            Text = "ChatGPT 额度";
            KeyPreview = true;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            Deactivate += delegate { Hide(); };
            KeyDown += delegate(object s, KeyEventArgs e) {
                if (e.KeyCode == Keys.Escape) Hide();
                if (!busy && (e.KeyCode == Keys.F5 || e.KeyCode == Keys.Enter)) refresh();
                if (e.KeyData == Keys.L && ShowNotes && UpdateNotesClicked!=null) {
                    e.SuppressKeyPress=true;
                    UpdateNotesClicked();
                }
                if (e.KeyCode == Keys.U && UpdateEnabled && UpdateClicked!=null) {
                    e.SuppressKeyPress=true;
                    UpdateClicked();
                }
            };
            MouseMove += delegate(object s, MouseEventArgs e) { SetHover(ButtonAt(e.Location)); };
            MouseLeave += delegate { SetHover(Target.None); };
            MouseClick += delegate(object s, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left) ClickAt(e.Location);
            };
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

        internal void SetInterval(int minutes)
        {
            if (minutes==Minutes || Array.IndexOf(Choices,minutes)<0) return;
            Minutes=minutes;
            Invalidate();
        }
        Target ButtonAt(Point p)
        {
            if (UpdateEnabled && p.Y>=UpdateTop*scale && p.Y<(UpdateTop+30)*scale) {
                if (ShowNotes && p.X>=NotesLeft*scale && p.X<(NotesLeft+NotesWidth)*scale) return Target.Notes;
                if (p.X>=ActionStart*scale && p.X<ActionRight*scale) return Target.Update;
            }
            if (!busy && p.X>=205*scale && p.X<297*scale &&
                p.Y>=(FooterTop+10)*scale && p.Y<(FooterTop+42)*scale) return Target.Refresh;
            return Target.None;
        }
        internal void ClickAt(Point p)
        {
            var button=ButtonAt(p);
            if (button==Target.Refresh) refresh();
            if (button==Target.Notes && UpdateNotesClicked!=null) UpdateNotesClicked();
            if (button==Target.Update && UpdateClicked!=null) UpdateClicked();
        }
        void SetHover(Target value)
        {
            if (hover == value) return;
            hover = value;
            Cursor = hover!=Target.None ? Cursors.Hand : Cursors.Default;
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
            bool light = true;
            try {
                light = (int)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1) != 0;
            } catch (Exception) {}
            Configure(snap,loading,!light,scale,tip);
            Location=PopupPosition(anchor,Size,Screen.FromPoint(anchor).WorkingArea);
            if (!Visible) { Show(); Activate(); }
        }
        public void Configure(Snapshot snap, bool loading, bool night, float dpi, string tip=null)
        {
            data = snap;
            busy = loading;
            dark = night;
            scale = dpi;
            ClientSize=new Size((int)Math.Round(Wide*scale),(int)Math.Round(Tall*scale));
            AccessibleName = data == null ? "查询额度中…" : tip ?? data.Tip();
            DescribeUpdate();
            SetHover(Target.None);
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
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            g.ScaleTransform(scale,scale);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            Color fg=dark ? Color.WhiteSmoke : Color.FromArgb(22,31,42);
            Color sub=dark ? Color.FromArgb(174,184,194) : Color.FromArgb(90,102,116);
            Color line=dark ? Color.FromArgb(62,68,77) : Color.FromArgb(224,229,234);
            Color soft=dark ? Color.FromArgb(49,55,65) : Color.FromArgb(239,243,246);
            Color accent=dark ? Color.FromArgb(76,225,176) : Color.FromArgb(0,141,104);
            g.Clear(dark ? Color.FromArgb(31,35,42) : Color.White);
            ChatGPTQuotaSetup.SetupArt.Paint(g,20,17,25,false);
            Write(g,"ChatGPT 额度",fg,16,52,14,140,30,true);
            if (data != null && data.Plan.Length>0) {
                int w=Math.Min(104,24+8*data.Plan.Length);
                Art.Box(g,soft,296-w,18,w,23,11);
                Write(g,data.Plan,sub,11,296-w,18,w,23,true,StringAlignment.Center,true);
            }
            if (data==null || data.Error != null) {
                Write(g,data==null ? "查询额度中…" : "暂无法获取额度",fg,17,18,67,280,31,true);
                Write(g,data==null ? "正在连接 ChatGPT" : data.Error,sub,13,18,100,280,27);
            } else {
                int y=56;
                var now=DateTimeOffset.Now;
                foreach (var w in data.Windows) {
                    int n=w.Remaining;
                    Color bar=Art.Level(n,!dark);
                    string label=w.Label;
                    // Leading digits have a wider left bearing than Chinese glyphs.
                    float labelX=Char.IsDigit(label[0]) ? 17 : (float)Math.Ceiling(18*scale)/scale;
                    Write(g,label,fg,14,labelX,y+4,180,35,true);
                    Write(g,n+"%",bar,28,194,y-2,105,44,true,StringAlignment.Far,true);
                    Art.Box(g,line,20,y+47,276,8,4);
                    if (n>0) Art.Box(g,bar,20,y+47,2.76f*n,8,4);
                    string duration=w.Countdown(now);
                    if (duration.Length==0) {
                        Write(g,w.ResetStatus,sub,12,18,y+61,280,28);
                    } else {
                        Write(g,"Resets in",sub,13,18,y+61,63,28,latin:true);
                        Write(g,duration,fg,14,79,y+61,127,28,true,latin:true);
                        Write(g,w.ResetLabel,sub,13,205,y+61,93,28,align:StringAlignment.Far);
                    }
                    y+=Row;
                }
            }
            int top=FooterTop;
            if (HasBanner) {
                int y=UpdateTop;
                bool error=step==UpdateStep.Failed || step==UpdateStep.Rejected || step==UpdateStep.NotStarted || step==UpdateStep.CheckFailed;
                Color link=error ? Art.Level(0,!dark) : dark ? accent : Color.FromArgb(0,105,78);
                Art.Box(g,Color.FromArgb(23,link),20,y,276,30,8);
                Write(g,UpdateText,link,12,29,y,ShowingCheckResult ? 258 : ShowNotes ? NotesLeft-29 : 177,30,true);
                if (ShowNotes) {
                    if (hover==Target.Notes) Art.Box(g,Color.FromArgb(23,link),NotesLeft,y,NotesWidth,30,6);
                    Write(g,"更新日志",link,12,NotesLeft,y,NotesWidth,30,align:StringAlignment.Center);
                    using (var pen=new Pen(Color.FromArgb(88,link),1))
                        g.DrawLine(pen,ActionLeft-3,y+8,ActionLeft-3,y+22);
                }
                if (hover==Target.Update) Art.Box(g,Color.FromArgb(23,link),ActionStart,y,ActionRight-ActionStart,30,8);
                if (step==UpdateStep.Downloading) {
                    Art.Box(g,Color.FromArgb(54,link),118,y+13,109,4,2);
                    Art.Box(g,link,118,y+13,109*percent/100f,4,2);
                }
                bool arrow=step==UpdateStep.Available && !ManualUpdate;
                Write(g,UpdateAction,link,12,ActionStart,y,ActionRight-ActionStart-(arrow?20:0),30,true,StringAlignment.Center);
                if (arrow) using (var pen=new Pen(link,1.5f)) {
                    pen.StartCap=pen.EndCap=LineCap.Round;
                    g.DrawLine(pen,277,y+9,277,y+17);
                    g.DrawLines(pen,new [] {new Point(273,y+14),new Point(277,y+18),new Point(281,y+14)});
                    g.DrawLine(pen,272,y+21,282,y+21);
                }
            }
            using (var pen=new Pen(line,1)) {
                g.DrawLine(pen,20,top,296,top);
                g.DrawRectangle(pen,0,0,Wide-1,Tall-1);
            }
            string status=busy ? "刷新中…" : data==null || data.Error!=null ? "稍后重试" : "刷新于 "+data.Time.ToString("HH:mm");
            Color muted=dark ? Color.FromArgb(181,192,204) : sub;
            Write(g,status,muted,12.5f,18,top,94,52);
            using(var pen=new Pen(dark ? Color.FromArgb(73,83,97) : line,1))
                g.DrawLine(pen,112,top+19,112,top+33);
            using(var pen=new Pen(muted,1.2f)) {
                pen.StartCap=pen.EndCap=LineCap.Round;
                pen.LineJoin=LineJoin.Round;
                g.DrawArc(pen,125,top+20,12,12,224,298);
                g.DrawLines(pen,new[]{new PointF(126.8f,top+18.8f),new PointF(126.8f,top+21.8f),new PointF(129.8f,top+21.8f)});
                g.DrawLines(pen,new[]{new PointF(131,top+22.8f),new PointF(131,top+26),new PointF(133.2f,top+27.5f)});
            }
            Write(g,Minutes+"m",muted,12.5f,141,top,54,52);
            Art.Box(g,hover==Target.Refresh ? line : soft,205,top+10,92,32,8);
            using(var pen=new Pen(busy ? sub : fg,1.4f)) {
                g.DrawArc(pen,228,top+21,10,10,5,300);
                g.DrawLines(pen,new [] { new Point(234,top+24),new Point(238,top+24),new Point(238,top+20) });
            }
            Write(g,"刷新",busy ? sub : fg,13,242,top+10,38,32,align:StringAlignment.Center);
        }
    }
}
