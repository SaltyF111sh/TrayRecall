using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace TrayRecall
{
    internal class RowResult
    {
        public Item Entry, Window;
        public bool Success, Launched;
        public string Message;
    }

    internal class Outcome
    {
        public readonly List<RowResult> Rows = new List<RowResult>();
        public readonly List<Item> Undo = new List<Item>();
        public int Minimized;
        public bool Cancelled;
        public int Done { get { return Rows.Count(x => x.Success); } }
        public string Summary
        {
            get
            {
                return (Cancelled ? "已停止  ·  " : "") + "已恢复 " + Done + " / " + Rows.Count +
                    (Minimized > 0 ? "  ·  收起 " + Minimized + " 个其他窗口" : "");
            }
        }
    }

    internal static class Restore
    {
        [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IApplicationActivationManager
        {
            void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string arguments,
                uint flags,out uint processId);
        }
        static int OpenPackage(string id)
        {
            if (!id.Contains("!") || id.Length>255 || id.Any(char.IsControl)) throw new InvalidDataException("应用 ID 无效");
            Type type=Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"));
            var activation=(IApplicationActivationManager)Activator.CreateInstance(type);
            try
            {
                uint pid;
                activation.ActivateApplication(id,null,0,out pid);
                return (int)pid;
            }
            finally { Marshal.ReleaseComObject(activation); }
        }

        static bool Equal(string one, string two) { return string.Equals(one, two, StringComparison.OrdinalIgnoreCase); }
        static bool PathEqual(string one, string two) { return Equal(one.TrimEnd('\\'), two.TrimEnd('\\')); }
        static bool MatchesTitle(Item request, Item live)
        {
            if (request.Target.Length == 0 || request.Kind == "url") return false;
            string file = Path.GetFileName(request.Target.TrimEnd('\\'));
            if (file.Length == 0) return false;
            return live.Title.StartsWith(file + " ", StringComparison.OrdinalIgnoreCase) ||
                Equal(file, live.Title) || live.Title.IndexOf(" " + file + " ", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        internal static int Score(Item request, Item live)
        {
            bool same = request.Handle != 0 && request.Handle == live.Handle && request.Pid == live.Pid &&
                request.Started == live.Started && request.ClassName == live.ClassName;
            if (request.Kind == "url") return 0;
            if (request.Kind == "folder" || request.Kind == "file" || request.Kind == "workspace")
            {
                if (request.Target.Length > 0)
                {
                    if (live.Target.Length > 0) return PathEqual(request.Target, live.Target) ? (same ? 160 : 145) : 0;
                    if (request.Kind == "folder") return same && Equal(request.Title, live.Title) ? 101 : 0;
                    if (Equal(request.Exe, live.Exe) && (MatchesTitle(request, live) || (same && Equal(request.Title, live.Title)))) return 105;
                    return 0;
                }
            }
            if (same) return 130;
            if (!string.IsNullOrEmpty(request.AppId) && Equal(request.AppId,live.AppId))
                return Equal(request.Title,live.Title) ? 120 : 30;
            if (request.Exe.Length == 0 || !Equal(request.Exe, live.Exe) ||
                (request.ClassName.Length>0 && request.ClassName != live.ClassName)) return 0;
            if (request.Tabs.Count > 0 && live.Tabs.Count > 0 && request.Tabs.SequenceEqual(live.Tabs)) return 127;
            if (Equal(request.Title, live.Title)) return 110;
            if (request.Kind == "folder" || request.Tabs.Count > 0 || request.LiveOnly) return 0;
            return 25;
        }

        public static List<RowResult> Match(IEnumerable<Item> wanted, List<Item> live)
        {
            var rows = wanted.Select(w => new RowResult { Entry = w, Message = "未处理" }).ToList();
            var used = new HashSet<long>();
            // Allocate exact matches before fallback matches, independent of z-order.
            var pairs = from r in rows from l in live let score = Score(r.Entry, l)
                        where score > 0 orderby score descending select new { Row = r, Window = l };
            foreach (var pair in pairs)
                if (pair.Row.Window == null && used.Add(pair.Window.Handle)) pair.Row.Window = pair.Window;
            return rows;
        }

        internal static string Quote(string arg)
        {
            if (arg.IndexOf('"') >= 0 || arg.Any(char.IsControl)) throw new InvalidDataException("路径或网址包含非法字符");
            int n = arg.Length - arg.TrimEnd('\\').Length;
            return "\"" + arg + new string('\\', n) + "\"";
        }

        static int Run(string exe, string args, bool byShell)
        {
            if (args.Length > 30500) throw new InvalidDataException("启动参数过长，请减少标签页数量");
            var info = new ProcessStartInfo(exe, args) { UseShellExecute = byShell };
            if (!byShell) info.WorkingDirectory = Path.GetDirectoryName(exe);
            using (var process = Process.Start(info)) return process == null ? 0 : process.Id;
        }

        static int Launch(Item item)
        {
            string target = item.Target;
            if (item.LiveOnly) throw new InvalidOperationException("仅保存布局，请先手动打开此窗口");
            if (item.Kind == "folder")
            {
                if (!Path.IsPathRooted(target) || !Directory.Exists(target)) throw new DirectoryNotFoundException("找不到文件夹");
                return Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), Quote(target), false);
            }
            if (item.Kind == "url")
            {
                if (!Desktop.Web(target)) throw new InvalidDataException("网址无效");
                return Run(new Uri(target).AbsoluteUri, "", true);
            }
            if (item.Kind=="app" && !string.IsNullOrEmpty(item.AppId)) return OpenPackage(item.AppId);
            bool available = Desktop.CanStart(item.Exe) && File.Exists(item.Exe);
            if (item.Kind == "file" || item.Kind == "workspace")
            {
                bool workspace = item.Kind == "workspace";
                if (!Path.IsPathRooted(target) || (workspace ? !Directory.Exists(target) : !File.Exists(target)))
                    throw new FileNotFoundException(workspace ? "找不到项目目录" : "文件已移动或不存在");
                if (!workspace && !Desktop.CanDocument(target)) throw new InvalidDataException("不支持此文件类型");
                if (available) return Run(item.Exe, (workspace ? "--new-window " : "") + Quote(target), false);
                if (workspace) throw new FileNotFoundException("找不到项目编辑器");
                if (Desktop.TextFile(target))
                    return Run(Path.Combine(Environment.SystemDirectory, "notepad.exe"), Quote(target), false);
                return Run(target, "", true);
            }
            if (!available) throw new FileNotFoundException("无法找到可直接启动的程序");
            string args = "";
            if (item.Kind == "browser")
            {
                if (item.Tabs.Any(u => !Desktop.Web(u))) throw new InvalidDataException("包含不可恢复的标签页");
                if (Equal(item.Name, "firefox")) args = "-new-window";
                else args = "--new-window";
                var tabs = item.Tabs.Skip(item.ActiveTab).Concat(item.Tabs.Take(item.ActiveTab));
                args += " " + (item.Tabs.Count == 0 ? "about:blank" : string.Join(" ", tabs.Select(u => Quote(new Uri(u).AbsoluteUri))));
            }
            return Run(item.Exe, args, false);
        }

        static async Task FindAfterLaunch(RowResult row, HashSet<long> existing, CancellationToken stop)
        {
            Item item = row.Entry;
            int pid = await Task.Run(() => Launch(item));
            row.Launched = true;
            if (item.Kind == "url") { row.Success = true; row.Message = "已交给默认浏览器"; return; }
            if (item.Box == null) { row.Success = true; row.Message = "已发送打开请求"; return; }
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 6500 && !stop.IsCancellationRequested)
            {
                await Task.Delay(sw.ElapsedMilliseconds > 1300 ? 310 : 135);
                var now = Desktop.Scan(true);
                var fresh = now.Where(x => !existing.Contains(x.Handle)).ToList();
                if (item.Kind == "folder")
                {
                    var folders = await Desktop.Enrich(now.Where(x => x.Kind == "folder").ToList(), false);
                    row.Window = folders.FirstOrDefault(x => PathEqual(item.Target, x.Target));
                }
                else
                {
                    row.Window = fresh.FirstOrDefault(x => x.Pid == pid && (x.ClassName == item.ClassName || MatchesTitle(item, x))) ??
                        fresh.FirstOrDefault(x => !string.IsNullOrEmpty(item.AppId) && Equal(item.AppId,x.AppId)) ??
                        fresh.FirstOrDefault(x => item.Target.Length > 0 && MatchesTitle(item, x)) ??
                        fresh.FirstOrDefault(x => Equal(item.Exe, x.Exe) && x.ClassName == item.ClassName);
                    if (row.Window == null && sw.ElapsedMilliseconds > 750)
                        row.Window = fresh.FirstOrDefault(x => x.Pid == pid);
                    if (row.Window == null && item.Kind == "file")
                        row.Window = now.FirstOrDefault(x => Equal(x.Exe, item.Exe) && MatchesTitle(item, x));
                }
                if (row.Window != null) { await Task.Delay(175); return; }
            }
            row.Message = stop.IsCancellationRequested ? "已停止等待" : "已请求打开，未识别到对应窗口";
        }



        public static async Task<Outcome> Apply(List<Item> entries, bool hideRest, bool existingOnly, CancellationToken stop, Action<string> status, bool tabsEnabled=false)
        {
            var result = new Outcome();
            status("正在识别已打开的窗口…");
            List<Item> before = await Desktop.Enrich(Desktop.Scan(true), true);
            if (!existingOnly && tabsEnabled && entries.Any(i=>i.Tabs.Count>0)) await Browser.Attach(before);
            result.Rows.AddRange(Match(entries, before));
            if (!existingOnly)
                foreach (var row in result.Rows.Where(r=>r.Window!=null && r.Entry.Tabs.Count>0 && !r.Entry.LiveOnly && r.Window.BrowserWindow==0))
                    row.Window=null;
            var reserved = new HashSet<long>(result.Rows.Where(r => r.Window != null).Select(r => r.Window.Handle));
            foreach (RowResult row in result.Rows.Where(r => r.Window == null))
            {
                if (stop.IsCancellationRequested) break;
                if (existingOnly || row.Entry.LiveOnly)
                {
                    row.Message = "未找到正在运行的窗口";
                    continue;
                }
                status("正在打开  " + row.Entry.Caption);
                try
                {
                    var handles = new HashSet<long>(Desktop.Scan(true).Select(v => v.Handle));
                    await FindAfterLaunch(row, handles, stop);
                    if (row.Window != null && !reserved.Add(row.Window.Handle))
                    {
                        row.Window = null;
                        row.Message = "程序复用了其他窗口，已跳过重复定位";
                    }
                }
                catch (Exception ex) { row.Message = ex.Message; Storage.Log(ex); }
            }
            foreach (RowResult row in result.Rows.AsEnumerable().Reverse())
            {
                if (stop.IsCancellationRequested) break;
                if (row.Window == null) continue;
                status("正在排列  " + row.Entry.Caption);
                try
                {
                    Item old = before.FirstOrDefault(i => i.Handle == row.Window.Handle);
                    if (old != null && !result.Undo.Contains(old)) result.Undo.Add(old);
                    row.Success = await Desktop.Position(row.Window, row.Entry.Box);
                    row.Message = !row.Success ? "无法调整，窗口已关闭、无响应或权限不同" :
                        row.Launched ? "已打开并定位" : row.Entry.Box == null ? "已在运行" : "已复用并定位";
                    if (!existingOnly && !row.Launched && !row.Entry.LiveOnly && row.Entry.Tabs.Count>0 &&
                        row.Window.BrowserWindow!=0 && row.Entry.Tabs.Except(row.Window.Tabs).Any())
                    {
                        status("正在补齐标签页…");
                        int added=await Browser.Fill(row.Window,row.Entry.Tabs);
                        if (added<0) { row.Success=false; row.Message="窗口已找到，标签页未能补齐"; }
                        else row.Message+="  ·  新增 "+added+" 个标签页";
                    }
                }
                catch (Exception ex) { row.Message = ex.Message; Storage.Log(ex); }
            }
            if (hideRest && !stop.IsCancellationRequested && result.Rows.Any(r => r.Success && r.Window != null))
            {
                foreach (Item extra in before.Where(i => !reserved.Contains(i.Handle) && i.Box.State < 2))
                {
                    if (Desktop.Minimize(extra))
                    {
                        result.Undo.Add(extra);
                        result.Minimized++;
                    }
                }
            }
            result.Undo.Sort((a,b) => before.IndexOf(a).CompareTo(before.IndexOf(b)));
            result.Cancelled = stop.IsCancellationRequested;
            if (!result.Cancelled)
            {
                await Task.Delay(130);
                var after = Desktop.Scan(true);
                foreach (var row in result.Rows.Where(r => r.Success && r.Window != null && r.Entry.Box != null))
                {
                    var actual = after.FirstOrDefault(i => i.Handle == row.Window.Handle);
                    Place wanted = row.Entry.Box;
                    Rectangle rect = wanted.Destination();
                    if (actual == null || (actual.Box.State != wanted.State && (actual.Box.State < 2 || wanted.State < 2)))
                    {
                        row.Success = false;
                        row.Message = "窗口未保持目标显示状态";
                    }
                    else if (wanted.State == 0 && (Math.Abs(rect.X - actual.Box.X) > 24 || Math.Abs(rect.Y - actual.Box.Y) > 24 ||
                        Math.Abs(rect.Width - actual.Box.W) > 32 || Math.Abs(rect.Height - actual.Box.H) > 32))
                    {
                        row.Success = false;
                        row.Message = "窗口已打开，位置或尺寸受程序限制";
                    }
                }
                RowResult top = result.Rows.FirstOrDefault(r => r.Success && r.Window != null && (r.Entry.Box == null || r.Entry.Box.State < 2));
                if (top != null) Desktop.Front(top.Window);
            }
            return result;
        }

        public static async Task<int> Undo(List<Item> old)
        {
            int count = 0;
            foreach (Item item in old.AsEnumerable().Reverse())
                if (await Desktop.Position(item, item.Box)) count++;
            Item top = old.FirstOrDefault(i => i.Box.State < 2);
            if (top != null) Desktop.Front(top);
            return count;
        }
    }
}

