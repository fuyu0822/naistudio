using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

class IconMaker
{
    static void Main(string[] args)
    {
        using(var bmp=new Bitmap(256,256))
        using(var g=Graphics.FromImage(bmp))
        using(var path=new GraphicsPath())
        using(var stream=new MemoryStream())
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            path.AddArc(4,4,112,112,180,90); path.AddArc(140,4,112,112,270,90);
            path.AddArc(140,140,112,112,0,90); path.AddArc(4,140,112,112,90,90); path.CloseFigure();
            g.FillPath(new SolidBrush(Color.FromArgb(8,119,106)),path);
            g.FillEllipse(new SolidBrush(Color.FromArgb(255,184,112)),116,57,78,78);
            using(var brush=new SolidBrush(Color.White))
            {
                using(var hills=new GraphicsPath())
                {
                    hills.AddBezier(37,174,75,117,82,85,134,147);
                    hills.AddBezier(134,147,180,209,201,113,224,143);
                    hills.AddBezier(224,143,192,194,171,226,119,173);
                    hills.AddBezier(119,173,76,124,56,183,37,174);
                    g.FillPath(brush,hills);
                }
                g.FillPolygon(brush,new Point[]{new Point(79,40),new Point(85,60),new Point(104,66),new Point(85,72),new Point(79,92),new Point(73,72),new Point(54,66),new Point(73,60)});
            }
            bmp.Save(stream,ImageFormat.Png);
            using(var writer=new BinaryWriter(File.Create(args[0])))
            {
                writer.Write((short)0); writer.Write((short)1); writer.Write((short)1);
                writer.Write(0); writer.Write((short)1); writer.Write((short)32);
                writer.Write((int)stream.Length); writer.Write(22); writer.Write(stream.ToArray());
            }
        }
    }
}
