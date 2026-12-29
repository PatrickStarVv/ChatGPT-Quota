using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace ChatGPTQuotaSetup
{
    internal static class NewYear
    {
        internal const string Setting="NewYear2027Channel";
        internal static readonly Color Sky=RGB(0x090D36),Title=RGB(0xFFF9E7),Year=RGB(0xFFDA84),
            Caption=RGB(0xD2DBFA),Accent=RGB(0x354990),Logo=RGB(0x657BDA);
        internal static Color RGB(int v) {return Color.FromArgb(unchecked((int)0xff000000)|v);}
        internal static Color Mix(Color a,Color b,int f)
        {
            return Color.FromArgb((a.R*(100-f)+b.R*f)/100,(a.G*(100-f)+b.G*f)/100,(a.B*(100-f)+b.B*f)/100);
        }
        internal static Color Shade(Color a,int percent){return Mix(a,Color.Black,100-percent);}

        internal static void Star(Graphics g,float x,float y,float r,Color c)
        {
            float s=r*.26f;
            using(var b=new SolidBrush(c))
                g.FillPolygon(b,new[]{new PointF(x,y-r),new PointF(x+s,y-s),new PointF(x+r,y),new PointF(x+s,y+s),
                    new PointF(x,y+r),new PointF(x-s,y+s),new PointF(x-r,y),new PointF(x-s,y-s)});
        }
    }

    // Keep a single scaled still per window. Stream and decoder close together.
    internal sealed class NewYearBanner : IDisposable
    {
        Bitmap scaled;
        string last;
        public void Dispose() { if(scaled!=null) scaled.Dispose(); scaled=null; }
        internal void Paint(Graphics target,int width,int height,string file)
        {
            if(width<=0 || height<=0) return;
            if(scaled==null || scaled.Width!=width || scaled.Height!=height || last!=file) {
                Dispose();
                bool setup=file=="Cover.jpg";
                using(var stream=typeof(NewYear).Assembly.GetManifestResourceStream(file)) {
                    if(stream==null) throw new InvalidDataException("Missing "+file);
                    using(var image=Image.FromStream(stream)) {
                        scaled=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
                        using(var g=Graphics.FromImage(scaled))
                        using(var wrap=new ImageAttributes()) {
                            int left=setup ? width-3*height : 0;
                            g.Clear(NewYear.Sky);
                            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode=PixelOffsetMode.Half;
                            wrap.SetWrapMode(WrapMode.TileFlipXY);
                            g.DrawImage(image,new Rectangle(left,0,width-left,height),0,0,image.Width,image.Height,GraphicsUnit.Pixel,wrap);
                            if(setup) {
                                var band=new Rectangle(left-1,0,height,height);
                                using(var fade=new LinearGradientBrush(band,NewYear.Sky,Color.FromArgb(0,NewYear.Sky),0f))
                                    g.FillRectangle(fade,band);
                            }
                        }
                        last=file;
                    }
                }
            }
            target.DrawImageUnscaled(scaled,0,0);
        }
    }

}
