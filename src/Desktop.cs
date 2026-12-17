using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TrayRecall
{
    internal static class Desktop
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int Left, Top, Right, Bottom;
            public Rectangle Value { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        struct Placement
        {
            public int Length, Flags, Show;
            public Point Min, Max;
            public Rect Normal;
        }
        delegate bool Callback(IntPtr hwnd, IntPtr arg);
        [DllImport("user32.dll")] static extern bool EnumWindows(Callback call, IntPtr arg);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr hwnd, Callback call, IntPtr arg);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
        [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr hwnd, out int process);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder s, int max);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder s, int max);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr hwnd, ref Placement wp);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int command);
        [DllImport("user32.dll", SetLastError=true)] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", SetLastError=true)] internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
        [DllImport("dwmapi.dll")] internal static extern int DwmFlush();
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr proc, int flags, StringBuilder path, ref int count);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long creation, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int GetApplicationUserModelId(IntPtr process,ref int count,StringBuilder value);
        [DllImport("shell32.dll", CharSet=CharSet.Unicode)] static extern IntPtr CommandLineToArgvW(string cmd, out int count);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr block);
        [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint obj, ref Guid iid, [MarshalAs(UnmanagedType.IDispatch)] out object result);

        static readonly int Self = Process.GetCurrentProcess().Id;
        static readonly HashSet<string> Skip = Set("Progman WorkerW Shell_TrayWnd Shell_SecondaryTrayWnd DV2ControlHost tooltips_class32 Windows.UI.Core.CoreWindow ApplicationManager_DesktopShellWindow XamlExplorerHostIslandWindow");
        static readonly HashSet<string> SkipProc = Set("TextInputHost SearchHost SearchApp ShellExperienceHost StartMenuExperienceHost LockApp SystemSettingsBroker ooPz-overlay2");
        static readonly HashSet<string> Readers = Set("notepad notepad++ WINWORD EXCEL POWERPNT AcroRd32 Acrobat SumatraPDF FoxitPDFReader PDFXEdit Code Code-Insiders antigravity cursor Typora Obsidian WINWORD WPS et wpp wordpad devenv sublime_text mspaint");
        static readonly HashSet<string> Editors = Set("code code-insiders cursor antigravity sublime_text devenv");
        static readonly HashSet<string> Browsers = Set("msedge chrome brave vivaldi opera firefox chromium");
        static readonly HashSet<string> NoLaunch = Set("cmd powershell pwsh wscript cscript mshta regedit rundll32 dllhost msiexec taskhostw conhost svchost setup uninstall ApplicationFrameHost mmc");
        static readonly HashSet<string> Documents = Set(".txt .md .markdown .pdf .doc .docx .xls .xlsx .xlsb .ppt .pptx .odt .ods .odp .rtf .csv .tsv .tex .log .json .xml .png .jpg .jpeg .webp .gif .bmp .svg .tif .tiff .eps .psd .ai .fig .drawio .xmind .code-workspace .sln .ipynb .py .cs .cpp .java .ts .sql .yaml .yml .toml .ini .css .rst .epub .mobi .mp3 .mp4 .wav .flac .mkv .mov .avi .webm .m4a .zip .rar .7z .wps .et .dps .pages .numbers .key .html .htm");
        static readonly HashSet<string> CodeFiles = Set(".ts .cs .py .java .cpp .sql .ini .css .yml .yaml .toml .tex .md .rst .ipynb .log .json .xml .csv .tsv .txt .markdown");
        static HashSet<string> Set(string list) { return new HashSet<string>(list.Split(' '), StringComparer.OrdinalIgnoreCase); }

        public static bool CanDocument(string path) { return Documents.Contains(Path.GetExtension(path)); }
        public static bool TextFile(string path) { return CodeFiles.Contains(Path.GetExtension(path)); }
        public static bool IsEditor(string name) { return Editors.Contains(name); }
        public static bool IsReader(string name) { return Readers.Contains(name); }
        public static bool CanStart(string path)
        {
            return !string.IsNullOrEmpty(path) && Path.IsPathRooted(path) &&
                string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase) &&
                !NoLaunch.Contains(Path.GetFileNameWithoutExtension(path)) &&
                !path.StartsWith(@"\\", StringComparison.Ordinal) && path.IndexOf('"') == -1;
        }
        public static bool Web(string url)
        {
            Uri uri;
            return !string.IsNullOrEmpty(url) && url.Length <= 8192 && !url.Contains("\"") &&
                !url.Any(char.IsControl) && Uri.TryCreate(url, UriKind.Absolute, out uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
                uri.UserInfo.Length == 0 && uri.Host.Length != 0;
        }
        static string ClassOf(IntPtr hwnd)
        {
            StringBuilder s = new StringBuilder(256);
            GetClassName(hwnd, s, s.Capacity);
            return s.ToString();
        }
        static string TitleOf(IntPtr hwnd)
        {
            StringBuilder s = new StringBuilder(1025);
            GetWindowText(hwnd, s, s.Capacity);
            return s.ToString().Trim();
        }

        class ProcessInfo { public string Path = "", Name = "", AppId=""; public long Start; }
        static ProcessInfo Lookup(int pid)
        {
            ProcessInfo info = new ProcessInfo();
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return info;
            try
            {
                int size = 4096;
                StringBuilder path = new StringBuilder(size);
                if (QueryFullProcessImageName(h, 0, path, ref size))
                {
                    info.Path = path.ToString();
                    info.Name = Path.GetFileNameWithoutExtension(info.Path);
                }
                long exit, kernel, user;
                GetProcessTimes(h, out info.Start, out exit, out kernel, out user);
                int length=256;
                var appId=new StringBuilder(length);
                if (GetApplicationUserModelId(h,ref length,appId)==0 && appId.ToString().Contains("!"))
                    info.AppId=appId.ToString();
            }
            finally { CloseHandle(h); }
            return info;
        }

        static ProcessInfo FrameApp(IntPtr frame, int owner)
        {
            ProcessInfo package=null;
            EnumChildWindows(frame,delegate(IntPtr child,IntPtr arg)
            {
                int pid;
                GetWindowThreadProcessId(child,out pid);
                if (pid==owner || ClassOf(child)!="Windows.UI.Core.CoreWindow") return true;
                var info=Lookup(pid);
                if (info.AppId.Length==0) return true;
                package=info;
                return false;
            },IntPtr.Zero);
            return package;
        }

        static Place ReadPlace(IntPtr hwnd)
        {
            Rect raw;
            if (!GetWindowRect(hwnd, out raw)) return null;
            Rectangle rect = raw.Value;
            int state = IsIconic(hwnd) ? 2 : IsZoomed(hwnd) ? 1 : 0;
            Screen screen = Screen.FromHandle(hwnd);
            if (state != 0)
            {
                Placement wp = new Placement { Length = Marshal.SizeOf(typeof(Placement)) };
                if (GetWindowPlacement(hwnd, ref wp))
                {
                    rect = wp.Normal.Value;
                    // WINDOWPLACEMENT uses workspace coordinates for normal windows.
                    rect.Offset(screen.WorkingArea.Left - screen.Bounds.Left, screen.WorkingArea.Top - screen.Bounds.Top);
                    if (state == 2 && (wp.Flags & 2) != 0) state = 3;
                }
            }
            if (rect.Width < 35 || rect.Height < 25 || rect.X < -31000) return null;
            return Place.From(rect, screen.WorkingArea, screen.DeviceName, state);
        }

        public static List<Item> Scan(bool minimized)
        {
            var result = new List<Item>();
            var cache = new Dictionary<int, ProcessInfo>();
            EnumWindows(delegate(IntPtr h, IntPtr param)
            {
                if (!IsWindowVisible(h) || (!minimized && IsIconic(h))) return true;
                int ext = GetLong(h, -20);
                if ((ext & 0x08000080) != 0 || (GetWindow(h, 4) != IntPtr.Zero && (ext & 0x40000) == 0)) return true;
                int pid, cloaked;
                GetWindowThreadProcessId(h, out pid);
                if (pid == Self || pid <= 4 || (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0)) return true;
                string cls = ClassOf(h);
                if (Skip.Contains(cls) || cls == "#32770") return true;
                string title = TitleOf(h);
                if (title.Length == 0) return true;
                ProcessInfo proc;
                if (!cache.TryGetValue(pid, out proc)) cache.Add(pid, proc = Lookup(pid));
                if (SkipProc.Contains(proc.Name)) return true;
                if (Browsers.Contains(proc.Name) && PrivateTitle(title)) return true;
                bool folder = cls == "CabinetWClass" || cls == "ExploreWClass";
                if (!folder && proc.Name.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return true;
                Place box = ReadPlace(h);
                if (box == null) return true;
                var app=proc.Name.Equals("ApplicationFrameHost",StringComparison.OrdinalIgnoreCase) ? FrameApp(h,pid) ?? proc : proc;
                string name = folder ? "文件资源管理器" : proc.Name.Length == 0 ? cls : proc.Name;
                if (name.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) name = title;
                var item = new Item { Handle = h.ToInt64(), Pid = pid, Started = proc.Start, Name = name,
                    Title = title, ClassName = cls, Exe = app.Path, Box = box, AppId=app.AppId,
                    Kind = folder ? "folder" : Browsers.Contains(name) ? "browser" : "app",
                    LiveOnly = folder || (app.AppId.Length==0 && (!CanStart(app.Path) ||
                        app.Path.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0)) };
                result.Add(item);
                return true;
            }, IntPtr.Zero);
            return result;
        }

        static bool PrivateTitle(string title)
        {
            string[] markers={"InPrivate","InPrivate 浏览","Incognito","无痕模式","隐身模式","隐私浏览","Private Browsing"};
            return markers.Any(m=>title.EndsWith(m,StringComparison.OrdinalIgnoreCase) ||
                title.IndexOf(" - "+m+" - ",StringComparison.OrdinalIgnoreCase)>=0 ||
                title.IndexOf("("+m+")",StringComparison.OrdinalIgnoreCase)>=0);
        }

        public static bool IsSame(Item item)
        {
            if (item.Handle == 0 || !IsWindow(item.Hwnd)) return false;
            int id;
            GetWindowThreadProcessId(item.Hwnd, out id);
            return id == item.Pid && item.ClassName == ClassOf(item.Hwnd) &&
                (item.Started == 0 || Lookup(id).Start == item.Started);
        }

        public static bool Minimize(Item item)
        {
            return IsSame(item) && !IsHungAppWindow(item.Hwnd) && (IsIconic(item.Hwnd) || ShowWindowAsync(item.Hwnd, 7));
        }

        public static async Task<bool> Position(Item live, Place box)
        {
            if (!IsSame(live) || IsHungAppWindow(live.Hwnd)) return false;
            IntPtr h = live.Hwnd;
            if (box == null)
            {
                if (IsIconic(h)) ShowWindowAsync(h, 9);
                return true;
            }
            Rectangle rect = box.Destination();
            if (rect.IsEmpty) return false;
            Place now=ReadPlace(h);
            if (now!=null && now.State==box.State && now.X==rect.X && now.Y==rect.Y &&
                now.W==rect.Width && now.H==rect.Height)
            {
                if (now.State>=2) return true;
                return SetWindowPos(h,IntPtr.Zero,0,0,0,0,0x4013);
            }
            if (IsZoomed(h) || IsIconic(h))
            {
                ShowWindowAsync(h, 9);
                for (int i = 0; i < 12 && IsIconic(h); i++) await Task.Delay(22);
                // A minimized maximized window first returns to maximized.
                if (IsZoomed(h)) ShowWindowAsync(h,9);
                for (int i = 0; i < 12 && IsZoomed(h); i++) await Task.Delay(22);
            }
            if (!IsSame(live)) return false;
            // No activation and no synchronous calls to a foreign GUI thread.
            if (!SetWindowPos(h, IntPtr.Zero, rect.X, rect.Y, rect.Width, rect.Height, 0x4010)) return false;
            if (box.State == 1 || box.State == 3) ShowWindowAsync(h, 3);
            if (box.State >= 2) ShowWindowAsync(h, 7);
            if (box.State > 0) await Task.Delay(45);
            return true;
        }

        public static void Front(Item live)
        {
            if (IsSame(live) && !IsIconic(live.Hwnd)) SetForegroundWindow(live.Hwnd);
        }

        public static void AddFolders(List<Item> items)
        {
            var folders = items.Where(i => i.Kind == "folder").ToList();
            if (folders.Count == 0) return;
            dynamic shell = null, windows = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                windows = shell.Windows();
                for (int n = 0; n < windows.Count; n++)
                {
                    dynamic window = null;
                    try
                    {
                        window = windows.Item(n);
                        if (window == null) continue;
                        long handle = (long)window.HWND;
                        Item item = folders.FirstOrDefault(i => i.Handle == handle);
                        if (item == null) continue;
                        string folder = window.Document.Folder.Self.Path;
                        if (!string.IsNullOrEmpty(folder) && Path.IsPathRooted(folder))
                        {
                            item.Target = folder;
                            item.LiveOnly = false;
                        }
                    }
                    catch (Exception ex) { Storage.Log(ex); }
                    finally { if (window != null) Marshal.ReleaseComObject(window); }
                }
            }
            catch (Exception ex) { Storage.Log(ex); }
            finally
            {
                if (windows != null) Marshal.ReleaseComObject(windows);
                if (shell != null) Marshal.ReleaseComObject(shell);
            }
        }

        static void AddOffice(Item item)
        {
            string type = item.Name.ToLowerInvariant();
            string cls = type == "winword" ? "_WwG" : type == "excel" ? "EXCEL7" : type == "powerpnt" ? "paneClassDC" : "";
            if (cls.Length == 0 || !IsSame(item) || IsHungAppWindow(item.Hwnd)) return;
            EnumChildWindows(item.Hwnd, delegate(IntPtr child, IntPtr param)
            {
                if (ClassOf(child) != cls) return true;
                object obj = null;
                try
                {
                    Guid dispatch = new Guid("00020400-0000-0000-C000-000000000046");
                    if (AccessibleObjectFromWindow(child, 0xfffffff0, ref dispatch, out obj) != 0 || obj == null) return true;
                    dynamic view = obj;
                    string full = type == "winword" ? view.Document.FullName :
                        type == "excel" ? view.Parent.FullName : view.Presentation.FullName;
                    if (Path.IsPathRooted(full) && CanDocument(full))
                    {
                        item.Target = full;
                        item.Kind = "file";
                        item.LiveOnly = false;
                        return false;
                    }
                }
                catch (Exception ex) { Storage.Log(ex); }
                finally { if (obj != null) Marshal.ReleaseComObject(obj); }
                return true;
            }, IntPtr.Zero);
        }

        static List<string> ParseArgs(string command)
        {
            var args = new List<string>();
            if (string.IsNullOrWhiteSpace(command)) return args;
            int count;
            IntPtr argv = CommandLineToArgvW(command, out count);
            if (argv == IntPtr.Zero) return args;
            try
            {
                for (int i = 1; i < count; i++) args.Add(Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)));
            }
            finally { LocalFree(argv); }
            return args;
        }

        static void AddDocuments(List<Item> items)
        {
            var readers = items.Where(i => i.Kind == "app" && Readers.Contains(i.Name)).ToList();
            if (readers.Count == 0) return;
            foreach (var entry in readers) AddOffice(entry);
            var missing = readers.Where(i => i.Target.Length == 0).ToList();
            if (missing.Count == 0) return;
            // Inspect only known document readers. Do not store or replay process arguments.
            string where = string.Join(" OR ", missing.Select(v => v.Pid).Distinct().Select(id => "ProcessId=" + id));
            try
            {
                using (var query = new ManagementObjectSearcher("SELECT ProcessId,CommandLine FROM Win32_Process WHERE " + where))
                using (var found = query.Get())
                {
                    foreach (ManagementObject process in found)
                    using (process)
                    {
                        int pid = Convert.ToInt32(process["ProcessId"]);
                        var args = ParseArgs(process["CommandLine"] as string);
                        foreach (Item item in missing.Where(i => i.Pid == pid))
                        foreach (string path in args)
                        {
                            if (string.IsNullOrWhiteSpace(path) || path.Length < 3 || path[1] != ':' || !Path.IsPathRooted(path)) continue;
                            string name = Path.GetFileName(path.TrimEnd('\\'));
                            bool dir = IsEditor(item.Name) && Directory.Exists(path);
                            if (name.Length == 0 || (!dir && (!CanDocument(path) || !File.Exists(path)))) continue;
                            if (item.Title.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0 &&
                                (dir || Path.GetFileNameWithoutExtension(name).Length < 3 ||
                                 item.Title.IndexOf(Path.GetFileNameWithoutExtension(name), StringComparison.OrdinalIgnoreCase) < 0)) continue;
                            item.Target = path;
                            item.Kind = dir ? "workspace" : "file";
                            item.LiveOnly = false;
                            break;
                        }
                    }
                }
            }
            catch (Exception ex) { Storage.Log(ex); }
        }

        public static Task<T> Sta<T>(Func<T> work)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(delegate()
            {
                try { tcs.SetResult(work()); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return tcs.Task;
        }

        public static async Task<List<Item>> Enrich(List<Item> entries, bool docs)
        {
            if (entries.Count == 0) return entries;
            var copy = Storage.Decode<List<Item>>(Storage.Encode(entries));
            Task<List<Item>> job = Sta(delegate { AddFolders(copy); if (docs) AddDocuments(copy); return copy; });
            if (await Task.WhenAny(job, Task.Delay(docs ? 3200 : 1000)) == job) return await job;
            return entries;
        }
    }
}

