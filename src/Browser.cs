using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace TrayRecall
{
    internal static class Browser
    {
        public const string Origin = "chrome-extension://dfjegdpdpapihideckngkfimcddlagep/";
        const string HostName = "local.trayrecall.tabs";
        static readonly string[] Keys = { @"Software\Microsoft\Edge\NativeMessagingHosts\", @"Software\Google\Chrome\NativeMessagingHosts\" };
        public static string Exe { get { return Assembly.GetExecutingAssembly().Location; } }
        public static string Folder(string root) { return Path.Combine(root, "Browser"); }
        public static void Enable(string root)
        {
            string directory = Folder(root);
            Directory.CreateDirectory(directory);
            foreach (string resource in new[] { "manifest.json", "tabs.js", "TrayRecall.png" })
            using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            using (var dest = File.Create(Path.Combine(directory, resource))) input.CopyTo(dest);
            var host = new { name = HostName, description = "TrayRecall browser bridge", path = Exe,
                type = "stdio", allowed_origins = new[] { Origin } };
            string path = Path.Combine(root, "browser-host.json");
            Storage.Write(path, Storage.Encode(host));
            foreach (string key in Keys)
            using (var reg = Registry.CurrentUser.CreateSubKey(key + HostName)) reg.SetValue("", path);
        }

        public static void Disable()
        {
            foreach (string key in Keys) Registry.CurrentUser.DeleteSubKey(key + HostName, false);
        }

        public class Greeting { public string Browser { get; set; } }
        public class TabSet
        {
            public int WindowId { get; set; }
            public string Title { get; set; }
            public List<string> Tabs { get; set; }
            public int ActiveTab { get; set; }
        }
        public class Response
        {
            public List<TabSet> Windows { get; set; }
            public int Opened { get; set; }
            public string Error { get; set; }
        }
        static string Pipe(string name) { return "TrayRecall.Browser." + Process.GetCurrentProcess().SessionId + "." + name; }

        [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
        static bool LocalPeer(PipeStream stream, bool server)
        {
            uint pid;
            bool ok = server ? GetNamedPipeClientProcessId(stream.SafePipeHandle, out pid) :
                GetNamedPipeServerProcessId(stream.SafePipeHandle, out pid);
            if (!ok) return false;
            using (var other = Process.GetProcessById((int)pid))
                return string.Equals(other.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase);
        }

        internal static string ReadPacket(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 1 || count > 4194304) throw new InvalidDataException();
            byte[] bytes = reader.ReadBytes(count);
            if (bytes.Length != count) throw new EndOfStreamException();
            return Encoding.UTF8.GetString(bytes);
        }

        internal static void WritePacket(BinaryWriter writer, string data)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(data);
            writer.Write(bytes.Length);
            writer.Write(bytes);
            writer.Flush();
        }

        // Chromium starts a separate copy of the executable with stdin/stdout redirected.
        // The host only requests tabs while the desktop app is capturing a manual save.
        public static void Native()
        {
            try
            {
                var input = new BinaryReader(Console.OpenStandardInput());
                var output = new BinaryWriter(Console.OpenStandardOutput());
                string name = Storage.Decode<Greeting>(ReadPacket(input)).Browser;
                if (name != "chrome" && name != "msedge") return;
                var response = new System.Collections.Concurrent.BlockingCollection<string>(1);
                var sid = WindowsIdentity.GetCurrent().User;
                var acl = new PipeSecurity();
                acl.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.FullControl, AccessControlType.Allow));
                Task.Run(delegate
                {
                    try
                    {
                        while (true)
                        using (var pipe = new NamedPipeServerStream(Pipe(name), PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                            PipeOptions.None, 4096, 4096, acl))
                        {
                            pipe.WaitForConnection();
                            if (!LocalPeer(pipe, true)) continue;
                            string answer;
                            response.TryTake(out answer);
                            try
                            {
                                string request=ReadPacket(new BinaryReader(pipe));
                                WritePacket(output,request);
                                if (response.TryTake(out answer, 7000)) WritePacket(new BinaryWriter(pipe), answer);
                            }
                            catch (IOException ex) { Storage.Log(ex); }
                        }
                    }
                    catch (Exception ex) { Storage.Log(ex); }
                });
                while (true) response.TryAdd(ReadPacket(input));
            }
            catch (EndOfStreamException) { return; }
            catch (Exception ex) { Storage.Log(ex); }
        }

        static Response Exchange(string name,string request)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", Pipe(name), PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification))
                {
                    client.Connect(230);
                    if (LocalPeer(client, false))
                    {
                        WritePacket(new BinaryWriter(client),request);
                        return Storage.Decode<Response>(ReadPacket(new BinaryReader(client)));
                    }
                }
            }
            catch (TimeoutException) { return null; }
            catch (Exception ex) { Storage.Log(ex); }
            return null;
        }

        public static void Assign(List<Item> candidates, List<TabSet> sets)
        {
            foreach (var item in candidates)
            {
                // Without a matching active title it is unsafe to guess which profile/window this is.
                var match = sets.Where(t => t.Tabs != null && !string.IsNullOrWhiteSpace(t.Title) &&
                    item.Title.IndexOf(t.Title.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderByDescending(t => t.Title.Length).FirstOrDefault();
                if (match == null) continue;
                sets.Remove(match);
                item.BrowserWindow = match.WindowId;
                item.Tabs = match.Tabs.Where(Desktop.Web).ToList();
                item.ActiveTab = Math.Max(0, Math.Min(match.ActiveTab, item.Tabs.Count - 1));
            }
        }

        public static async Task Attach(List<Item> entries)
        {
            foreach (var group in entries.Where(i => i.Kind == "browser" && (i.Name == "chrome" || i.Name == "msedge")).GroupBy(i => i.Name))
            {
                var job = Task.Run(() => Exchange(group.Key,"{\"action\":\"snapshot\"}"));
                if (await Task.WhenAny(job, Task.Delay(2200)) != job) continue;
                Response result=await job;
                if (result!=null && result.Windows!=null) Assign(group.ToList(), result.Windows);
            }
        }
        public static async Task<int> Fill(Item live,List<string> wanted)
        {
            string request=Storage.Encode(new { action="fill", windowId=live.BrowserWindow, tabs=wanted.Where(Desktop.Web).ToList() });
            var job=Task.Run(()=>Exchange(live.Name,request));
            if (await Task.WhenAny(job,Task.Delay(7600))!=job) return -1;
            Response result=await job;
            return result==null || !string.IsNullOrEmpty(result.Error) ? -1 : result.Opened;
        }
    }
}

