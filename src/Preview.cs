using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using Path = System.IO.Path;

namespace TrayRecall
{
    internal class Preview : FrameworkElement
    {
        readonly List<Item> entries;
        readonly ImageSource photo;
        readonly int hue;
        readonly bool hero;
        static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static readonly string[][] Palettes =
        {
            new [] { "#DAD7FF", "#B1B9FA", "#9283F5", "#6058D9", "#4943C5" },
            new [] { "#C8EDEE", "#A6DADD", "#65C5CB", "#218EA6", "#227E8B" },
            new [] { "#FFE6D4", "#F5CCD8", "#EFADB3", "#D875A6", "#B16090" },
            new [] { "#C9E3FF", "#AEC9FA", "#819CED", "#5375D6", "#485DC1" },
            new [] { "#E3DCF9", "#E2BDE7", "#C995DD", "#9152C9", "#8048B0" }
        };

        public Preview(IEnumerable<Item> items, string data, int seed = 0, bool welcome = false)
        {
            entries = items.Where(x => x.Selected).ToList();
            hue = (seed & 0x7fffffff) % Palettes.Length;
            hero = welcome;
            ClipToBounds = true;
            if (data == null) return;
            try
            {
                var bmp = new BitmapImage();
                using (var stream = new MemoryStream(Convert.FromBase64String(data)))
                {
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = stream;
                    bmp.EndInit();
                    bmp.Freeze();
                }
                photo = bmp;
            }
            catch (Exception ex) { Storage.Log(ex); }
        }

        public static string Capture()
        {
            var desktop = Forms.SystemInformation.VirtualScreen;
            if (desktop.Width < 2 || desktop.Height < 2 || (long)desktop.Width * desktop.Height > 80000000)
                throw new InvalidOperationException("屏幕尺寸不支持截图");
            double ratio = Math.Min(1, Math.Min(1100.0 / desktop.Width, 680.0 / desktop.Height));
            using (var full = new Drawing.Bitmap(desktop.Width, desktop.Height, Drawing.Imaging.PixelFormat.Format24bppRgb))
            using (var small = new Drawing.Bitmap((int)(desktop.Width * ratio), (int)(desktop.Height * ratio)))
            using (var stream = new MemoryStream())
            {
                using (var g = Drawing.Graphics.FromImage(full))
                {
                    g.Clear(Drawing.Color.Black);
                    foreach (var screen in Forms.Screen.AllScreens)
                        g.CopyFromScreen(screen.Bounds.Location, new Drawing.Point(screen.Bounds.Left-desktop.X,screen.Bounds.Top-desktop.Y),screen.Bounds.Size);
                }
                using (var g = Drawing.Graphics.FromImage(small))
                {
                    g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(full,0,0,small.Width,small.Height);
                }
                small.Save(stream, Drawing.Imaging.ImageFormat.Jpeg);
                return Convert.ToBase64String(stream.ToArray());
            }
        }
        public static ImageSource AppIcon(Item item)
        {
            string file = item.Exe;
            if (item.Kind == "folder") file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            if (string.IsNullOrWhiteSpace(file) || file.StartsWith(@"\\") || !Desktop.CanStart(file)) return null;
            ImageSource result;
            if (Cache.TryGetValue(file, out result)) return result;
            try
            {
                if (File.Exists(file))
                using (var icon = Drawing.Icon.ExtractAssociatedIcon(file))
                {
                    if (icon != null)
                    {
                        result = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        result.Freeze();
                    }
                }
            }
            catch (Exception ex) { Storage.Log(ex); }
            Cache[file] = result;
            return result;
        }
        static Brush B(string color) { return Main.B(color); }

        static void Mini(DrawingContext dc, Rect rect, ImageSource img, string accent, bool top)
        {
            double w = rect.Width, h = rect.Height;
            double r = Math.Min(6, Math.Min(w,h)/6);
            dc.PushClip(new RectangleGeometry(rect,r,r));
            dc.DrawRoundedRectangle(B(top ? "#FDFDFF" : "#EBEEFE"), null,rect,r,r);
            double bar = Math.Min(12, h * .22);
            dc.DrawRectangle(B(top ? "#E7E7F9" : "#D8DCF4"),null,new Rect(rect.X,rect.Y,w,bar));
            if (w > 32 && bar > 5)
            {
                for (int n = 0; n < 3; n++) dc.DrawEllipse(B(n == 0 ? accent : "#B0B4D2"),null,new Point(rect.X + 6 + 5*n, rect.Y+bar/2),1.45,1.45);
            }
            double size = Math.Min(26, Math.Min(w*.48,(h-bar)*.65));
            if (size >= 5)
            {
                var area = new Rect(rect.X+(w-size)/2,rect.Y+bar+(h-bar-size)/2,size,size);
                if (img != null) dc.DrawImage(img,area);
                else
                {
                    dc.DrawRoundedRectangle(B(accent),null,area,3,3);
                    if (size>11) dc.DrawRectangle(B("#EBFFFFFF"),null,new Rect(area.X+size*.2,area.Y+size*.3,size*.6,size*.1));
                }
            }
            dc.Pop();
            dc.DrawRoundedRectangle(null,new Pen(B("#CAFFFFFF"),1.2),rect,r,r);
        }
        static void Layer(DrawingContext dc, Rect rect, ImageSource icon, string accent, bool top)
        {
            for (int k=4;k>0;k--)
            {
                var shadow = rect;
                shadow.Offset(0,k*1.15);
                shadow.Inflate(k,k);
                dc.DrawRoundedRectangle(B("#08212F6E"),null,shadow,7,7);
            }
            Mini(dc,rect,icon,accent,top);
        }

        void Welcome(DrawingContext dc, double w, double h, string[] palette)
        {
            double scale = Math.Min(w/316,h/220);
            dc.PushTransform(new TranslateTransform((w-316*scale)/2,(h-220*scale)/2));
            dc.PushTransform(new ScaleTransform(scale,scale));
            dc.DrawEllipse(B("#EBE9FF"),null,new Point(158,112),133,93);
            dc.DrawEllipse(null,new Pen(B("#FFFFFF"),1.2),new Point(158,112),147,79);
            dc.PushTransform(new RotateTransform(-10,150,120));
            Layer(dc,new Rect(47,60,177,113),null,palette[3],false);
            dc.Pop();
            dc.PushTransform(new RotateTransform(7,185,100));
            var a = new Rect(94,42,170,116);
            Layer(dc,a,null,palette[3],true);
            dc.DrawRoundedRectangle(B("#FBFBFF"),null,new Rect(94,55,170,103),4,4);
            dc.DrawRoundedRectangle(B("#ECEAFF"),null,new Rect(106,66,38,80),4,4);
            for(int i=0;i<4;i++)
                dc.DrawRoundedRectangle(B(i == 0 ? palette[3] : "#CFCAF9"),null,new Rect(113,75+i*12,24,5),2,2);
            dc.DrawRoundedRectangle(B("#D2CCFF"),null,new Rect(153,66,99,49),4,4);
            dc.PushClip(new RectangleGeometry(new Rect(153,66,99,49),4,4));
            dc.DrawEllipse(B("#A499FB"),null,new Point(186,120),51,27);
            dc.DrawEllipse(B("#786DE3"),null,new Point(252,116),60,36);
            dc.DrawEllipse(B("#FFF2C3"),null,new Point(179,81),7,7);
            dc.Pop();
            dc.DrawRoundedRectangle(B("#BAB7EF"),null,new Rect(153,125,65,5),2,2);
            dc.DrawRoundedRectangle(B("#E2E0F7"),null,new Rect(153,135,48,5),2,2);
            dc.Pop();
            dc.DrawEllipse(B("#DDD8FF"),null,new Point(225,157),37,37);
            dc.DrawEllipse(B("#5F53D9"),new Pen(B("#FFF"),3),new Point(223,153),32,32);
            dc.DrawGeometry(null,new Pen(B("#FFF"),3.4) { StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round },
                Geometry.Parse("M 209,146 A 16,16 0 1 1 209,161 M 209,137 L 209,147 L 219,147 M 224,144 L 224,154 L 231,158"));
            dc.DrawGeometry(B("#9280F9"),null,Geometry.Parse("M 56 23 Q 57 35 68 36 Q 57 37 56 49 Q 55 37 44 36 Q 55 35 56 23"));
            dc.DrawEllipse(B("#FFBF73"),null,new Point(279,61),5,5);
            dc.DrawEllipse(B("#50BFAE"),null,new Point(34,151),4,4);
            dc.Pop(); dc.Pop();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 12 || h < 12) return;
            var colors = Palettes[hue];
            if (hero) { Welcome(dc,w,h,colors); return; }
            var area = new Rect(0,0,w,h);
            dc.PushClip(new RectangleGeometry(area,9,9));
            var grad = new LinearGradientBrush(((SolidColorBrush)B(colors[0])).Color,((SolidColorBrush)B(colors[1])).Color,60);
            dc.DrawRectangle(grad,null,area);
            if (photo != null)
            {
                double s = Math.Min(w/photo.Width,h/photo.Height);
                dc.DrawImage(photo,new Rect((w-photo.Width*s)/2,(h-photo.Height*s)/2,photo.Width*s,photo.Height*s));
                dc.Pop(); return;
            }
            dc.DrawEllipse(B(colors[2]),null,new Point(w*0.26,h*1.4),w*.72,h*.9);
            dc.DrawEllipse(B(colors[3]),null,new Point(w*1.04,h*1.29),w*.72,h*1.09);
            dc.DrawEllipse(B("#1EFFFFFF"),null,new Point(w*.5,h*1.58),w*.77,h*.88);
            var groups = entries.Where(e => e.Box != null && e.Box.Width>0 && e.Box.Height>0)
                .GroupBy(e => e.Box.Display).OrderBy(g => g.First().Box.Left).ToList();
            if (groups.Count == 0 && entries.Count != 0)
            {
                int n = Math.Min(entries.Count,4);
                for (int i = n-1;i >= 0;i--)
                    Layer(dc,new Rect(w*.26 + (i-(n-1)*.5)*32,h*.17+i*3,w*.48,h*.62),AppIcon(entries[i]),colors[3],i==0);
            }
            for (int i=0; i<groups.Count; i++)
            {
                var group = groups[i];
                Place monitor = group.First().Box;
                double fraction = 1.0/groups.Count;
                double s = Math.Min((w*fraction-22)/monitor.Width,(h-30)/monitor.Height);
                if (s <= 0) continue;
                double sw = monitor.Width*s, sh = monitor.Height*s;
                double x = (w*fraction-sw)/2+i*w*fraction, y=(h-sh)/2;
                var bounds = new Rect(x,y,sw,sh);
                dc.DrawRoundedRectangle(B("#1A1D2152"),new Pen(B("#8AFFFFFF"),1),bounds,6,6);
                var list = group.Where(v => v.Box.State < 2).Take(10).ToList();
                bool allMin = list.Count == 0;
                if (allMin) list = group.Take(6).ToList();
                foreach (var item in list.AsEnumerable().Reverse())
                {
                    Place p=item.Box;
                    var rect = p.State==1 || p.State==3 ? bounds :
                        new Rect(x + (p.X-monitor.Left)*s, y+(p.Y-monitor.Top)*s,Math.Max(p.W*s,12),Math.Max(p.H*s,10));
                    rect.Intersect(bounds);
                    if (rect.IsEmpty || rect.Width < 4 || rect.Height < 4) continue;
                    if (allMin) dc.PushOpacity(.64);
                    Layer(dc,rect,AppIcon(item),colors[4],item==list[0]);
                    if (allMin) dc.Pop();
                }
            }
            dc.Pop();
        }
    }
}

