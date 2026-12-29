using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using ChatGPTQuotaSetup;

namespace ChatGPTQuota
{
    // Channel numbers are presentation-only. They are never used to calculate quota.
    internal sealed class Episode
    {
        internal readonly string Name, Extra;
        internal readonly int First, Second, Button;
        internal readonly Color Night, Day, Accent, Highlight;
        internal readonly bool NightScene;
        Episode(string name,string extra,int first,int second,int button,int night,int day,int ink,int light,bool nightScene=false) {
            Name=name;Extra=extra;First=first;Second=second;Button=button;NightScene=nightScene;
            Night=NewYear.RGB(night);Day=NewYear.RGB(day);Accent=NewYear.RGB(ink);Highlight=NewYear.RGB(light);
        }
        internal static readonly Episode[] Guide={
            new Episode("羊村全家福","谁混进来了？", 0,1,5,0x141C37,0xECF0FF,0x374B93,0xFFDA84,true),
            new Episode("一起玩吗？","我才没睡呢",   2,3,0,0x302036,0xFFF0EB,0xAB3958,0xFFB1BF),
            new Episode("羊呢？","趁热吃吧",         4,1,1,0x302333,0xFFEACF,0x9F3435,0xFFB482),
            new Episode("羊村保卫战","又飞远了",      1,0,0,0x112E2B,0xE5F4DE,0x246445,0xBCEB95),
            new Episode("回家的路","晚安，小灰灰",     4,5,1,0x1D1A35,0xF0ECFF,0x564097,0xE4C4FF,true)
        };
        internal static int Saved(object value) {
            return value is int && (int)value>=0 && (int)value<Guide.Length ? (int)value : 0;
        }
        internal Color Paper(bool night) { return night ? Night : Day; }
        internal Color Face(bool night) { return night ? NewYear.Mix(Night,Color.White,6) : NewYear.Mix(Day,Color.White,73); }
        internal Color Ink(bool night) { return night ? NewYear.RGB(0xFAF9FF) : NewYear.Mix(Night,Color.Black,9); }
        internal Color Muted(bool night) { return NewYear.Mix(Face(night),Ink(night),night ? 73 : 69); }
        internal Color Rule(bool night) { return NewYear.Mix(Face(night),Ink(night),night ? 17 : 12); }
        internal Color AccentInk(bool night) { return night ? Highlight : Accent; }
        internal Color Tint(bool night) { return NewYear.Mix(Face(night),AccentInk(night),night ? 12 : 9); }
    }

    internal sealed class Sheet : IDisposable
    {
        readonly string file;
        readonly int columns;
        Bitmap sheet;
        internal Sheet(string file,int columns) { this.file=file;this.columns=columns; }
        public void Dispose(){ if(sheet!=null) sheet.Dispose();sheet=null; }
        internal void Paint(Graphics g,int index,float x,float y,float size)
        {
            if(sheet==null) {
                using(var stream=typeof(NewYear).Assembly.GetManifestResourceStream(file))
                using(var png=new Bitmap(stream)) sheet=new Bitmap(png);
            }
            int cell=sheet.Width/columns;
            var state=g.Save();
            try {
                g.PixelOffsetMode=PixelOffsetMode.Half;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.DrawImage(sheet,new RectangleF(x,y,size,size),
                    new RectangleF(index%columns*cell,index/columns*cell,cell,cell),GraphicsUnit.Pixel);
            }finally{g.Restore(state);}
        }
    }

    internal sealed partial class Card
    {
        // UI-only state. Fetching data, crossing 0% or changing the interval never reveals a picture.
        enum View { Daily, Lights, Extra }
        enum Prop { Bell, Hat, Football, Cake, Crumbs, Pan, Egg, Crown, Camera, Bow, SmallCrown, Glasses, Moon, MoonLit }
        readonly Sheet props=new Sheet("Props.png",4);
        View scene;
        Target pressed;
        int pressedStation=-1;
        PointF hat;
        internal string StillName {
            get {return (channel+1).ToString("00",System.Globalization.CultureInfo.InvariantCulture)+
                 (scene==View.Lights ? "-lit" : scene==View.Extra ? "-extra" : "")+".jpg";}
        }
        string ChannelTitle {
            get {
                var s=Episode.Guide[channel];
                return scene==View.Extra ? s.Extra : scene==View.Lights ? "狼堡的灯还亮着" : s.Name;
            }
        }
        void CancelInput()
        {
            pressed=Target.None;
            pressedStation=-1;
        }
        void SwitchView(View value)
        {
            CancelInput();
            scene=value;
            SetHover(Target.None);
            Invalidate();
        }

        const float CakeSize=24,CakeLift=1.6f;
        static float MarkerX(int n) {return Math.Max(30,Math.Min(330,26+3.08f*n));}
        static int MarkerY(int row) {return RowsTop+row*Row+49;}
        // Match the bowl and sloping handle in each 360 x 150 header.
        bool OverPan(float x,float y)
        {
            float u,v;
            if(scene==View.Extra) {
                // The paw covers the middle of the handle.
                if(x>=109 && x<=139 && (x<120 || x>130) && Math.Abs(y-99+.28f*(x-112))<=4) return true;
                u=(x-170)/34;
                v=(y-84)/29;
            } else {
                if(y>=101 && y<=121 && Math.Abs(x-41+.27f*(y-103))<=3) return true;
                u=(x-31.5f+.23f*(y-133))/12;
                v=(y-133)/13;
            }
            return u*u+v*v<=1;
        }

        Target DetailAt(Point p)
        {
            float x=p.X/scale,y=p.Y/scale;
            if(x>=11 && x<50 && y>=Header+4 && y<Header+38) return Target.Restore;
            if(channel==0 && Math.Abs(x-202)<=23 && Math.Abs(y-FooterTop-24)<=16) return Target.Camera;
            if(channel==2) return OverPan(x,y) ? Target.Pan : Target.None;
            if(channel==4) {
                if(scene==View.Daily && Math.Abs(x-247)<=14 && Math.Abs(y-86)<=13) return Target.Star;
                if(scene==View.Lights && Math.Abs(x-100)<=16 && Math.Abs(y-36)<=14) return Target.Attic;
                return Target.None;
            }
            if(data==null || data.Error!=null || data.Windows==null || data.Windows.Length==0) return Target.None;
            int last=data.Windows.Length-1;
            float dx=x-MarkerX(data.Windows[last].Remaining),dy=y-MarkerY(last);
            if(channel==1 && scene==View.Daily && Math.Abs(dx)<=CakeSize/2 && Math.Abs(dy+CakeLift)<=CakeSize/2) return Target.Cake;
            if(channel==3 && scene==View.Daily && Math.Abs(dx)<=16 && Math.Abs(dy)<=15) return Target.Hat;
            return Target.None;
        }

        void ClickDetail(Target target)
        {
            switch(target) {
                case Target.Restore: SwitchView(View.Daily);break;
                case Target.Camera: case Target.Pan: SwitchView(scene==View.Extra ? View.Daily : View.Extra);break;
                case Target.Cake: case Target.Attic: SwitchView(View.Extra);break;
                case Target.Star: SwitchView(View.Lights);break;
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left) return;
            CancelInput();
            pressed=ButtonAt(e.Location);
            pressedStation=StationAt(e.Location);
            if(pressed==Target.Hat) {
                Capture=true;
                hat=new PointF(e.X/scale,e.Y/scale);
                Cursor=Cursors.SizeAll;
                Invalidate();
            }
        }

        static bool OverWolf(PointF point) {
            return point.X>=282 && point.X<=333 && point.Y>=3 && point.Y<=55;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if(pressed!=Target.Hat) {
                SetHover(ButtonAt(e.Location),StationAt(e.Location));
                return;
            }
            hat=new PointF(e.X/scale,e.Y/scale);
            Cursor=OverWolf(hat) ? Cursors.Hand : Cursors.SizeAll;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if(e.Button!=MouseButtons.Left) return;
            var before=pressed;
            int station=pressedStation;
            CancelInput();
            if(before==Target.Hat) {
                if(channel==3 && OverWolf(new PointF(e.X/scale,e.Y/scale))) SwitchView(View.Extra);
                if(Capture) Capture=false;
                Cursor=Cursors.Default;
                hover=Target.None;
                Invalidate();
            } else if((station>=0 && station==StationAt(e.Location)) ||
                      (before!=Target.None && before==ButtonAt(e.Location))) {
                ClickAt(e.Location);
            }
            SetHover(ButtonAt(e.Location),StationAt(e.Location));
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if(!Capture && (pressed!=Target.None || pressedStation>=0)) {
                CancelInput();
                Cursor=Cursors.Default;
                hover=Target.None;
                Invalidate();
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if(!Visible) SwitchView(View.Daily);
            base.OnVisibleChanged(e);
        }

        void DrawProp(Graphics g,Prop prop,float cx,float cy,float size)
        {
            props.Paint(g,(int)prop,cx-size*.5f,cy-size*.5f,size);
        }

        void DrawMarker(Graphics g,int index,int n,Color bar,Color paper)
        {
            float x=MarkerX(n),y=MarkerY(index);
            bool last=index==data.Windows.Length-1;
            if(channel==4) {
                using(var b=new SolidBrush(paper)) {
                    g.FillEllipse(b,x-9,y-9,18,18);
                    b.Color=bar;g.FillEllipse(b,x-7.5f,y-7.5f,15,15);
                    b.Color=paper;g.FillEllipse(b,x-5,y-5,10,10);
                    b.Color=bar;g.FillEllipse(b,x-1.8f,y-7,8.5f,8.5f);
                }
            } else if(channel==0) {
                DrawProp(g,index==0 ? Prop.Bell : Prop.Hat,x,y,23);
            } else if(!last) {
                DrawProp(g,channel==1 ? Prop.Football : channel==2 ? Prop.Crown : Prop.Bell,x,y,23);
            } else if(channel==1) {
                DrawProp(g,scene==View.Extra ? Prop.Crumbs : Prop.Cake,x,y-CakeLift,CakeSize);
            } else if(channel==2) {
                DrawProp(g,scene==View.Extra ? Prop.Egg : Prop.Pan,Math.Min(x+3.5f,333),y-3.4f,26);
            } else if(scene!=View.Extra && pressed!=Target.Hat) {
                DrawProp(g,Prop.Hat,x,y,25);
            }
        }

        void DrawIllustrationDetails(Graphics g)
        {
            if(pressed==Target.Hat) {
                DrawProp(g,Prop.Hat,hat.X,hat.Y,OverWolf(hat) ? 32 : 27);
            } else if(scene==View.Lights) {
                Glow(g,100,36,19,98);Glow(g,247,86,9,132);
                NewYear.Star(g,111,22,4.7f,NewYear.RGB(0xFFEC8C));
                NewYear.Star(g,93,29,2.1f,NewYear.RGB(0xFFEFAB));
            } else if(scene==View.Extra && channel==0) {
                using(var frame=new Pen(NewYear.RGB(0xFFF0C5),4))
                    g.DrawRectangle(frame,2,2,Wide-4,Header-4);
                Art.Box(g,Color.FromArgb(158,39,20,22),8,Header-18,57,12,2);
                Write(g,"2027.01.01",NewYear.RGB(0xFFE9A6),8.5f,8,Header-18,57,12,true,StringAlignment.Center,true);
            } else if(scene==View.Extra && channel==3) {
                var saved=g.Save();
                g.TranslateTransform(99,59);
                g.RotateTransform(-5);
                using(var font=new FontFamily("Microsoft YaHei UI"))
                using(var letters=new GraphicsPath())
                using(var fmt=new StringFormat {Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}) {
                    letters.AddString("我一定会",font,(int)FontStyle.Bold,20,new PointF(0,-15),fmt);
                    using(var ink=new SolidBrush(NewYear.RGB(0x311C22)))
                    using(var pen=new Pen(ink,1.1f)) {
                        pen.LineJoin=LineJoin.Round;
                        g.DrawPath(pen,letters);g.FillPath(ink,letters);
                        letters.Reset();
                        letters.AddString("回来的！",font,(int)FontStyle.Bold,28.5f,new PointF(6,10),fmt);
                        pen.Width=2.3f;
                        g.DrawPath(pen,letters);
                        ink.Color=NewYear.RGB(0xF24D22);
                        g.FillPath(ink,letters);
                    }
                }
                g.Restore(saved);
            }
        }

        static void Glow(Graphics g,float x,float y,float radius,int alpha)
        {
            using(var path=new GraphicsPath()) {
                path.AddEllipse(x-radius,y-radius,2*radius,2*radius);
                using(var brush=new PathGradientBrush(path)) {
                    brush.CenterColor=Color.FromArgb(alpha,255,210,78);
                    brush.SurroundColors=new[]{Color.FromArgb(0,255,175,40)};
                    g.FillPath(brush,path);
                }
            }
        }
    }
}
