using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CodexQuota
{
    internal static class Art
    {
        public static Color Level(int n)
        {
            if (n < 0) return Color.FromArgb(181, 191, 205);
            if (n <= 10) return Color.FromArgb(255, 118, 110);
            if (n <= 25) return Color.FromArgb(255, 194, 79);
            return Color.FromArgb(76, 225, 176);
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

        // Match the clock's foreground. Keep the status colours for low quota only.
        static Color DigitColor(int n, bool light)
        {
            if (n < 0) return light ? Color.FromArgb(83,91,104) : Level(n);
            if (n <= 10) return light ? Color.FromArgb(176,29,32) : Color.FromArgb(255,133,127);
            if (n <= 25) return light ? Color.FromArgb(140,78,0) : Color.FromArgb(255,202,100);
            return light ? Color.FromArgb(23,25,29) : Color.White;
        }

        // Rasterize with the font's native hinting. Move the result only by whole
        // pixels; a fractional offset or resampling makes tiny strokes fuzzy.
        public static Bitmap Tile(int n, int size, bool light=false)
        {
            var result=new Bitmap(size,size,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            Color color=DigitColor(n,light);
            string label=n<0 ? "–" : n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            int em=(int)Math.Round(size*(n==100 ? .70 : .90),MidpointRounding.AwayFromZero);
            using (var mask=new Bitmap(size*2,size*2))
            using (var format=StringFormat.GenericTypographic) {
                int left, right, top, bottom;
                do {
                    using (var g=Graphics.FromImage(mask))
                    using (var font=new Font("Segoe UI Semibold",em,FontStyle.Regular,GraphicsUnit.Pixel)) {
                        g.Clear(Color.Black);
                        // Increase the glyph height before hinting, keeping the same digit spacing.
                        g.ScaleTransform(1f,1.11f);
                        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                        g.DrawString(label,font,Brushes.White,size/4,size/4,format);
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
                } while (right-left+1>size && em>=6);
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

    internal sealed class Card : Form
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int key, ref int value, int size);
        const int Wide = 316;
        const int Row = 102;
        const int UpdateHeight = 40;
        int tall;
        float scale;
        bool dark, choosing;
        const int ItemHeight = 25;
        int hover, selected = -1;
        public static readonly int[] Choices = { 1, 2, 5, 10, 15, 30 };
        public int Minutes { get; private set; }
        public event Action<int> IntervalChanged;
        internal string UpdateVersion { get; set; }
        internal event Action UpdateClicked;
        bool HasUpdate { get { return !String.IsNullOrEmpty(UpdateVersion); } }
        int UpdateTop { get { return tall-52-UpdateHeight; } }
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
            Text = "Codex 剩余额度";
            KeyPreview = true;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            Deactivate += delegate { Hide(); };
            VisibleChanged += delegate { if (!Visible) CloseChoices(); };
            KeyDown += delegate(object s, KeyEventArgs e) {
                if (choosing) {
                    if (e.KeyCode == Keys.Escape) CloseChoices();
                    if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) Choose(selected);
                    if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) {
                        selected = (selected + Choices.Length + (e.KeyCode == Keys.Down ? 1 : -1)) % Choices.Length;
                        Invalidate();
                    }
                    e.SuppressKeyPress = true;
                    return;
                }
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Down) OpenChoices();
                if (e.KeyCode == Keys.Escape) Hide();
                if (e.KeyCode == Keys.F5 || e.KeyCode == Keys.Enter) refresh();
                if (e.KeyCode == Keys.U && HasUpdate && UpdateClicked!=null) {
                    e.SuppressKeyPress=true;
                    UpdateClicked();
                }
            };
            MouseMove += delegate(object s, MouseEventArgs e) {
                int item = ItemAt(e.Location);
                if (item >= 0 && item != selected) { selected = item; Invalidate(); }
                SetHover(choosing ? (item>=0 ? 3 : 0) : ButtonAt(e.Location));
            };
            MouseLeave += delegate { SetHover(0); };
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
            int round = 2;
            DwmSetWindowAttribute(Handle,33,ref round,4);
        }

        int MenuTop { get { return tall-52-Choices.Length*ItemHeight; } }
        int ItemAt(Point p)
        {
            float y = p.Y/scale - MenuTop;
            if (!choosing || p.X < 98*scale || p.X >= 198*scale || y < 0 || y >= Choices.Length*ItemHeight) return -1;
            return (int)(y/ItemHeight);
        }
        int ButtonAt(Point p)
        {
            if (HasUpdate && p.X>=20*scale && p.X<296*scale &&
                p.Y>=UpdateTop*scale && p.Y<(UpdateTop+30)*scale) return 4;
            if (p.Y < (tall-42)*scale || p.Y >= (tall-10)*scale) return 0;
            if (p.X >= 98*scale && p.X < 198*scale) return 1;
            return !busy && p.X >= 205*scale && p.X < 297*scale ? 2 : 0;
        }
        internal void ClickAt(Point p)
        {
            if (choosing) { Choose(ItemAt(p)); return; }
            int button=ButtonAt(p);
            if (button==1) OpenChoices();
            if (button==2) refresh();
            if (button==4 && UpdateClicked!=null) UpdateClicked();
        }
        void OpenChoices()
        {
            selected=Array.IndexOf(Choices,Minutes);
            choosing=true;
            SetHover(0);
            Invalidate();
        }
        void CloseChoices()
        {
            choosing=false;
            SetHover(0);
            Invalidate();
        }
        void Choose(int index)
        {
            CloseChoices();
            if (index<0 || Choices[index]==Minutes) return;
            Minutes=Choices[index];
            if (IntervalChanged!=null) IntervalChanged(Minutes);
        }
        void SetHover(int value)
        {
            if (hover == value) return;
            hover = value;
            Cursor = hover!=0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
        public void Present(Snapshot snap, bool loading, Point anchor)
        {
            bool light = true;
            try {
                light = (int)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1) != 0;
            } catch (Exception) {}
            Configure(snap,loading,!light,scale);
            Rectangle area = Screen.FromPoint(anchor).WorkingArea;
            int x = Math.Max(area.Left+8,Math.Min(area.Right-Width-10,anchor.X-Width/2));
            int y = anchor.Y < area.Top ? area.Top + 10 : area.Bottom-Height-10;
            Location = new Point(x,y);
            if (!Visible) { Show(); Activate(); }
        }
        public void Configure(Snapshot snap, bool loading, bool night, float dpi)
        {
            data = snap;
            busy = loading;
            dark = night;
            scale = dpi;
            tall = 56 + Math.Max(1, data == null ? 0 : data.Windows.Length)*Row + 52;
            if (HasUpdate) tall+=UpdateHeight;
            ClientSize = new Size((int)Math.Round(Wide*scale),(int)Math.Round(tall*scale));
            AccessibleName = data == null ? "正在查询 Codex 额度" : data.Tip();
            AccessibleDescription = HasUpdate ? "发现新版本 v"+UpdateVersion+"，按 U 打开 GitHub 发布页" : null;
            SetHover(0);
            Invalidate();
        }

        static void Write(Graphics g,string text,Color color,float size,float x,float y,float w,float h,bool bold=false,bool right=false,bool latin=false)
        {
            using (var font = new Font(latin ? "Segoe UI" : "Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var fmt = new StringFormat { Alignment = right ? StringAlignment.Far : StringAlignment.Near,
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
            Color accent=dark ? Art.Level(90) : Color.FromArgb(0,141,104);
            g.Clear(dark ? Color.FromArgb(31,35,42) : Color.White);
            Art.Box(g,fg,20,17,25,25,7);
            using (var pen=new Pen(dark ? Color.FromArgb(31,35,42) : Color.White,1.8f)) {
                pen.StartCap=pen.EndCap=LineCap.Round;
                g.DrawLines(pen,new [] {new Point(26,25),new Point(30,29),new Point(26,33)});
                g.DrawLine(pen,33,33,39,33);
            }
            Write(g,"Codex 额度",fg,16,52,14,149,30,true);
            if (data != null && data.Plan.Length>0) {
                int w=Math.Min(104,24+8*data.Plan.Length);
                Art.Box(g,soft,296-w,18,w,23,11);
                Write(g,data.Plan,sub,11,296-w,18,w-11,22,true,true,true);
            }
            if (data==null || data.Error != null) {
                Write(g,data==null ? "正在查询额度…" : "暂时无法显示额度",fg,17,18,67,280,31,true);
                Write(g,data==null ? "正在连接本机 Codex" : data.Error,sub,13,18,100,280,27);
            } else {
                int y=56;
                var now=DateTimeOffset.Now;
                foreach (var w in data.Windows) {
                    int n=w.Remaining;
                    Color bar=n>25 ? accent : dark ? Art.Level(n) : n>10 ? Color.FromArgb(205,126,0) : Color.FromArgb(207,62,51);
                    Write(g,w.Label+"剩余",fg,14,18,y+4,180,35,true);
                    Write(g,n+"%",fg,28,194,y-2,105,44,true,true,true);
                    Art.Box(g,line,20,y+47,276,8,4);
                    if (n>0) Art.Box(g,bar,20,y+47,2.76f*n,8,4);
                    string duration=w.Countdown(now);
                    if (duration.Length==0) {
                        Write(g,w.ResetStatus,sub,12,18,y+61,280,28);
                    } else {
                        Write(g,"Resets in",sub,13,18,y+61,63,28,false,false,true);
                        Write(g,duration,fg,14,79,y+61,127,28,true,false,true);
                        Write(g,w.ResetLabel,sub,13,205,y+61,93,28,false,true);
                    }
                    y+=Row;
                }
            }
            int top=tall-52;
            if (HasUpdate) {
                int y=UpdateTop;
                Color link=dark ? accent : Color.FromArgb(0,105,78);
                Art.Box(g,Color.FromArgb(hover==4 ? 42 : 23,accent),20,y,276,30,8);
                Write(g,"发现新版本 v"+UpdateVersion,link,12,29,y,185,30,true);
                Write(g,"GitHub",link,12,216,y,49,30,false,true,true);
                using (var pen=new Pen(link,1.5f)) {
                    g.DrawLine(pen,273,y+19,281,y+11);
                    g.DrawLines(pen,new [] {new Point(274,y+11),new Point(281,y+11),new Point(281,y+18)});
                }
            }
            using (var pen=new Pen(line,1)) {
                g.DrawLine(pen,20,top,296,top);
                g.DrawRectangle(pen,0,0,Wide-1,tall-1);
            }
            Write(g,busy ? "正在更新…" : (data == null || data.Error != null ? "稍后重试" : data.Time.ToString("HH:mm")+" 更新"),sub,12,18,top,79,52);
            Art.Box(g,hover==1 || choosing ? line : soft,98,top+10,100,32,8);
            Write(g,"每 "+Minutes+" 分钟",fg,12,107,top+10,73,32);
            using(var pen=new Pen(sub,1.4f)) {
                int d = choosing ? -2 : 2;
                g.DrawLines(pen,new [] {new Point(177,top+26-d),new Point(181,top+26+d),new Point(185,top+26-d)});
            }
            Art.Box(g,hover==2 ? line : soft,205,top+10,92,32,8);
            using(var pen=new Pen(busy ? sub : fg,1.4f)) {
                g.DrawArc(pen,218,top+21,10,10,5,300);
                g.DrawLines(pen,new [] { new Point(224,top+24),new Point(228,top+24),new Point(228,top+20) });
            }
            Write(g,"刷新",busy ? sub : fg,13,239,top+10,53,32);
            if (choosing) {
                int height=Choices.Length*ItemHeight;
                Art.Box(g,Color.FromArgb(40,Color.Black),96,MenuTop-3,104,height+12,10);
                Art.Box(g,line,98,MenuTop-4,100,height+8,9);
                Art.Box(g,dark ? Color.FromArgb(38,43,52) : Color.White,99,MenuTop-3,98,height+6,8);
                for (int i=0;i<Choices.Length;i++) {
                    int y=MenuTop+i*ItemHeight;
                    if (i==selected) Art.Box(g,line,102,y,92,ItemHeight,5);
                    if (Choices[i]==Minutes) {
                        using(var pen=new Pen(accent,1.8f))
                            g.DrawLines(pen,new [] {new Point(110,y+12),new Point(113,y+15),new Point(119,y+9)});
                    }
                    Write(g,Choices[i]+" 分钟",fg,12,126,y,65,ItemHeight);
                }
            }
        }
    }
}
