using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Collections.Generic;

class IconMaker
{
    static GraphicsPath Round(int x, int y, int w, int h, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x+w-d, y, d, d, 270, 90);
        path.AddArc(x+w-d, y+h-d, d, d, 0, 90);
        path.AddArc(x, y+h-d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
    static byte[] Draw(int size)
    {
        using (var bmp = new Bitmap(size, size))
        using (Graphics g = Graphics.FromImage(bmp))
        using (var memory = new MemoryStream())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(size/128f, size/128f);
            using (var b = new LinearGradientBrush(new Rectangle(0,0,128,128),Color.FromArgb(129,113,255),Color.FromArgb(69,54,203),55f))
            using (var tile = Round(1,1,126,126,30)) g.FillPath(b,tile);
            using (var shadow = new SolidBrush(Color.FromArgb(190,208,255)))
            using (var back = Round(36,24,72,59,11)) g.FillPath(shadow,back);
            using (var edge = new Pen(Color.FromArgb(93,77,223),6))
            using (var front = Round(20,42,76,61,11))
            {
                g.DrawPath(edge,front);
                g.FillPath(Brushes.White,front);
            }
            using (var fill = new SolidBrush(Color.FromArgb(91,78,226)))
            {
                g.FillRectangle(fill,20,58,76,5);
                g.FillEllipse(fill,29,48,6,6);
                g.FillEllipse(fill,39,48,6,6);
                g.FillPolygon(fill,new Point[]{new Point(65,61),new Point(82,61),new Point(82,88),new Point(74,82),new Point(65,88)});
            }
            bmp.Save(memory,ImageFormat.Png);
            return memory.ToArray();
        }
    }
    public static void Main(string[] args)
    {
        int[] sizes = {16,20,24,32,40,48,64,128,256};
        var list = new List<byte[]>();
        foreach(int size in sizes) list.Add(Draw(size));
        using (var writer = new BinaryWriter(File.Create(args[0])))
        {
            writer.Write((short)0); writer.Write((short)1); writer.Write((short)sizes.Length);
            int offset = 6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++)
            {
                writer.Write((byte)sizes[i]); writer.Write((byte)sizes[i]); writer.Write((short)0);
                writer.Write((short)1); writer.Write((short)32); writer.Write(list[i].Length); writer.Write(offset);
                offset += list[i].Length;
            }
            foreach(var data in list) writer.Write(data);
        }
        File.WriteAllBytes(args[1],Draw(128));
    }
}

