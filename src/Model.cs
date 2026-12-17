using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Drawing;
using System.Windows.Forms;

namespace TrayRecall
{
    public class Place
    {
        public string Display;
        public int Left, Top, Width, Height;
        public int X, Y, W, H, State;

        public static Place From(Rectangle bounds, Rectangle work, string device, int state)
        {
            return new Place { Display = device, Left = work.Left, Top = work.Top, Width = work.Width,
                Height = work.Height, X = bounds.Left, Y = bounds.Top, W = bounds.Width, H = bounds.Height, State = state };
        }

        public Rectangle Map(Rectangle work)
        {
            if (Width <= 0 || Height <= 0 || W <= 0 || H <= 0) return Rectangle.Empty;
            double sx = (double)work.Width / Width, sy = (double)work.Height / Height;
            int w = Math.Min(work.Width, Math.Max(64, (int)Math.Round(W * sx)));
            int h = Math.Min(work.Height, Math.Max(48, (int)Math.Round(H * sy)));
            int x = work.Left + (int)Math.Round(((double)X - Left) * sx);
            int y = work.Top + (int)Math.Round(((double)Y - Top) * sy);
            // Windows often places invisible resize borders a few pixels off screen.
            int gutter = Width == work.Width && Height == work.Height ? 10 : 0;
            x = Math.Max(work.Left - gutter, Math.Min(work.Right - w + gutter, x));
            y = Math.Max(work.Top, Math.Min(work.Bottom - h + gutter, y));
            return new Rectangle(x, y, w, h);
        }

        public Rectangle Destination()
        {
            Screen screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == Display) ?? Screen.PrimaryScreen;
            return Map(screen.WorkingArea);
        }
    }

    public class Item
    {
        public string Name = "", Title = "", Exe = "", Kind = "app", Target = "", ClassName = "", AppId = "";
        public long Handle, Started;
        public int Pid;
        public Place Box;
        public List<string> Tabs = new List<string>();
        public int ActiveTab;
        public bool LiveOnly;
        [ScriptIgnore] public bool Selected = true;
        [ScriptIgnore] public int BrowserWindow;
        [ScriptIgnore] public IntPtr Hwnd { get { return new IntPtr(Handle); } }
        [ScriptIgnore] public string Caption { get { return string.IsNullOrWhiteSpace(Title) ? Name : Title; } }
        [ScriptIgnore] public string Info
        {
            get
            {
                if (LiveOnly) return Name + "  ·  仅匹配已打开的窗口";
                if (Tabs.Count > 0) return Name + "  ·  " + Tabs.Count + " 个标签页";
                if (Target.Length > 0) return Target;
                if (Kind == "browser") return Name + "  ·  窗口布局，未附标签页";
                if (!string.IsNullOrEmpty(AppId)) return Name + "  ·  Windows 应用";
                if (Desktop.IsEditor(Name)) return Name + "  ·  未识别项目，可指定目录";
                if (Desktop.IsReader(Name)) return Name + "  ·  未识别文件，仅启动程序";
                return Name + "  ·  " + (Exe.Length == 0 ? "仅布局" : "可重新启动");
            }
        }
    }

    public class Save
    {
        public int Version = 1;
        public string Id = Guid.NewGuid().ToString("N");
        public string Name = "", Note = "", Photo;
        public long Time = DateTime.UtcNow.Ticks;
        public bool Pin, Auto;
        public List<Item> Items = new List<Item>();
        [ScriptIgnore] public DateTime Local { get { return new DateTime(Time, DateTimeKind.Utc).ToLocalTime(); } }
        public Save Copy() { return Storage.Decode<Save>(Storage.Encode(this)); }

        public bool SameLayout(Save other)
        {
            if (other == null || Items.Count != other.Items.Count) return false;
            for (int i = 0; i < Items.Count; i++)
            {
                Item a = Items[i], b = other.Items[i];
                if (a.Caption != b.Caption || a.Target != b.Target || a.Exe != b.Exe ||
                    Storage.Encode(a.Box) != Storage.Encode(b.Box) || !a.Tabs.SequenceEqual(b.Tabs)) return false;
            }
            return true;
        }
    }

    public class Options
    {
        public int SaveKey = 9, ShowKey = 10, UndoKey = 11;
        public bool MinimizeOthers, IncludeMinimized = true, Quick, CaptureBrowser;
        public int Minutes;
        public string Excluded="";
        public bool Includes(Item item)
        {
            if (string.IsNullOrWhiteSpace(Excluded)) return true;
            string exe=Path.GetFileNameWithoutExtension(item.Exe);
            foreach (var raw in Excluded.Split(',', '，', ';', '；', '\r', '\n'))
            {
                string name=raw.Trim();
                if (name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) name=name.Substring(0,name.Length-4);
                if (name.Length>0 && (string.Equals(name,exe,StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name,item.Name,StringComparison.OrdinalIgnoreCase))) return false;
            }
            return true;
        }
        public static string KeyName(int n) { return n == 0 ? "未启用" : "Ctrl + Alt + F" + n; }
    }

    public class Storage
    {
        public readonly string Root, Saves;
        public List<Save> All = new List<Save>();
        public Options Prefs = new Options();
        public int Invalid;
        static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = 12000000, RecursionLimit = 30 }; }
        public static string Encode(object obj) { return Serializer().Serialize(obj); }
        public static T Decode<T>(string text) { return Serializer().Deserialize<T>(text); }
        public Storage(string root)
        {
            Root = root;
            Saves = Path.Combine(root, "Saves");
            Directory.CreateDirectory(Saves);
            string prefs = Path.Combine(Root, "settings.json");
            if (File.Exists(prefs))
            {
                try { Prefs = Decode<Options>(File.ReadAllText(prefs)) ?? new Options(); }
                catch (Exception ex) { Invalid++; Log(ex); }
            }
            foreach (string file in Directory.EnumerateFiles(Saves, "*.json"))
            {
                try
                {
                    Save save = Decode<Save>(File.ReadAllText(file));
                    if (save == null || save.Version != 1 || !IsId(save.Id) || Path.GetFileNameWithoutExtension(file) != save.Id ||
                        save.Items == null || save.Name == null || save.Note == null || save.Time <= 0 ||
                        save.Time > DateTime.MaxValue.Ticks || save.Items.Any(i => i == null || i.Exe == null ||
                        i.Tabs == null || i.Target == null || i.Name == null || i.Title == null)) throw new InvalidDataException("存档格式错误");
                    All.Add(save);
                }
                catch (Exception ex) { Invalid++; Log(ex); }
            }
            Sort();
        }

        public static bool IsId(string value)
        {
            Guid id;
            return Guid.TryParseExact(value, "N", out id);
        }

        public static void Log(Exception ex)
        {
            System.Diagnostics.Trace.WriteLine(ex.GetType().Name + " " + ex.Message);
        }

        public static void Write(string path, string data)
        {
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, data, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        public void Configure() { Write(Path.Combine(Root, "settings.json"), Encode(Prefs)); }
        string PathOf(Save s)
        {
            if (!IsId(s.Id)) throw new InvalidDataException("无效的存档标识");
            return Path.Combine(Saves, s.Id + ".json");
        }

        public void Sort() { All = All.OrderByDescending(s => s.Pin).ThenByDescending(s => s.Time).ToList(); }
        public void Put(Save s)
        {
            Write(PathOf(s), Encode(s));
            All.RemoveAll(v => v.Id == s.Id);
            All.Add(s);
            Sort();
            if (s.Auto)
                foreach (Save old in All.Where(v => v.Auto && !v.Pin).Skip(8).ToList()) Remove(old);
        }

        public void Remove(Save s)
        {
            File.Delete(PathOf(s));
            All.RemoveAll(v => v.Id == s.Id);
        }
    }
}

