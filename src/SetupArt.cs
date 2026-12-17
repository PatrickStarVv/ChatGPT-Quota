using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace ChatGPTQuotaSetup
{
    internal static class SetupArt
    {
        static GraphicsPath Rounded(float x,float y,float w,float r)
        {
            var path=new GraphicsPath();
            float d=r*2;
            path.AddArc(x,y,d,d,180,90);
            path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+w-d,d,d,0,90);
            path.AddArc(x,y+w-d,d,d,90,90);
            path.CloseFigure();
            return path;
        }
        public static Bitmap Draw(int size,bool installer)
        {
            var image=new Bitmap(size,size,PixelFormat.Format32bppArgb);
            using (var g=Graphics.FromImage(image)) Paint(g,0,0,size,installer);
            return image;
        }
        // Paint the same gauge directly at the panel's current DPI.
        public static void Paint(Graphics g,int x,int y,int size,bool installer)
        {
            var state=g.Save();
            try {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                g.TranslateTransform(x,y);
                g.ScaleTransform(size/100f,size/100f);
                var navy=Color.FromArgb(15,33,54);
                var mint=Color.FromArgb(130,255,207);
                var face=new Rectangle(3,3,86,86);
                if (!installer) {g.TranslateTransform(-1,-1);g.ScaleTransform(1.1f,1.1f);}
                using (var path=Rounded(3,3,86,22))
                using (var paint=new LinearGradientBrush(face,Color.FromArgb(18,196,159),Color.FromArgb(0,95,106),65f))
                    g.FillPath(paint,path);
                using (var arc=new Pen(Color.White,size<=24?10:8)) {
                    arc.StartCap=arc.EndCap=LineCap.Round;
                    g.DrawArc(arc,18,22,54,54,151,158);
                    arc.Color=mint;
                    g.DrawArc(arc,18,22,54,54,333,48);
                }
                using(var hand=new Pen(Color.White,size<=24?8:6)) {
                    hand.StartCap=hand.EndCap=LineCap.Round;
                    g.DrawLine(hand,45,50,59,38);
                }
                g.FillEllipse(Brushes.White,38,43,14,14);
                if(installer) {
                    using (var b=new SolidBrush(navy)) g.FillEllipse(b,53,53,46,46);
                    using (var p=new Pen(Color.White,size<=24?6.5f:5)) {
                        p.StartCap=p.EndCap=LineCap.Round;
                        p.LineJoin=LineJoin.Round;
                        g.DrawLine(p,76,64,76,84);
                        g.DrawLines(p,new [] {new Point(67,77),new Point(76,86),new Point(85,77)});
                    }
                }
            } finally { g.Restore(state); }
        }
#if ARTBUILD
        static byte[] Frame(int size,bool setup)
        {
            using(var bmp=Draw(size,setup))
            using(var stream=new MemoryStream())
            using(var outFile=new BinaryWriter(stream)) {
                if(size>=64 || (!setup && size>32)) bmp.Save(stream,ImageFormat.Png);
                else {
                    outFile.Write(40); outFile.Write(size); outFile.Write(size*2);
                    outFile.Write((short)1); outFile.Write((short)32); outFile.Write(new byte[24]);
                    for(int y=size-1;y>=0;y--)
                        for(int x=0;x<size;x++) outFile.Write(bmp.GetPixel(x,y).ToArgb());
                    outFile.Write(new byte[((size+31)/32)*4*size]);
                }
                return stream.ToArray();
            }
        }
        static void Save(string path,bool setup,params int[] sizes)
        {
            var frames=new byte[sizes.Length][];
            using(var ico=new BinaryWriter(File.Create(path))) {
                ico.Write((short)0);ico.Write((short)1);ico.Write((short)sizes.Length);
                int offset=6+sizes.Length*16;
                for(int i=0;i<sizes.Length;i++) {
                    int n=sizes[i];
                    frames[i]=Frame(n,setup);
                    ico.Write(new byte[]{(byte)n,(byte)n,0,0,1,0,32,0});
                    ico.Write(frames[i].Length);
                    ico.Write(offset);
                    offset+=frames[i].Length;
                }
                foreach(var bytes in frames) ico.Write(bytes);
            }
        }
        public static int Main()
        {
            try {
                int[] sizes={16,20,24,32,40,48,64,128,256};
                Save(@"build\setup.ico",true,sizes);
                Save(@"build\widget.ico",false,sizes);
                // Only the Windows installed-apps list needs a separate MSI icon.
                Save(@"build\program.ico",false,16,32,48);
                using (var preview=Draw(256,true)) preview.Save(@"build\setup-icon.png",ImageFormat.Png);
                return 0;
            } catch(Exception e) {Console.Error.WriteLine(e.Message);return 1;}
        }
#endif
    }
}
