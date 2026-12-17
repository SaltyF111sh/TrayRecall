using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Drawing=System.Drawing;
using Forms=System.Windows.Forms;

namespace TrayRecall
{
    internal static partial class Tests
    {
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
        static async Task<List<Item>> WaitFor(Func<Item,bool> predicate,bool documents)
        {
            for (int n=0;n<25;n++)
            {
                await Task.Delay(120);
                var entries=Desktop.Scan(true).Where(predicate).ToList();
                if (entries.Count>0) return await Desktop.Enrich(entries,documents);
            }
            return new List<Item>();
        }

        static async Task More()
        {
            string file=Path.Combine(Root,"TrayRecall 试验文档.txt");
            File.WriteAllText(file,"TrayRecall");
            string notepad=Path.Combine(Environment.SystemDirectory,"notepad.exe");
            var request=new Item { Target=file, Kind="file", Title=Path.GetFileName(file), Name="notepad", Exe=notepad, ClassName="Notepad",
                Box=Place.From(new Drawing.Rectangle(85,72,610,417),Forms.Screen.PrimaryScreen.WorkingArea,Forms.Screen.PrimaryScreen.DeviceName,0) };
            var current=Desktop.Scan(true).Select(x=>x.Handle).ToList();
            try
            {
                var result=await Restore.Apply(new List<Item>{request},false,false,CancellationToken.None,s=>{});
                Console.WriteLine("File open: "+result.Rows[0].Message);
                var notepads=await WaitFor(x=>!current.Contains(x.Handle) && x.Title.Contains("TrayRecall 试验文档"),true);
                Check(result.Done==1 && notepads.Count==1,"launch document with spaces and non-ASCII path");
                Item win=notepads.First();
                Check(win.Target==file,"recover Notepad document path");
                Check(win.Box.Destination()==request.Box.Destination(),"position newly opened document");
                var next=await Restore.Apply(new List<Item>{request},false,false,CancellationToken.None,s=>{});
                Check(next.Done==1 && !next.Rows[0].Launched,"restore existing document without duplicate");
            }
            finally
            {
                foreach (var item in Desktop.Scan(true).Where(i=>!current.Contains(i.Handle) && i.Name.ToLower()=="notepad" && i.Title.Contains("TrayRecall 试验文档")))
                    if (Desktop.IsSame(item)) PostMessage(item.Hwnd,0x10,IntPtr.Zero,IntPtr.Zero);
            }
            await Task.Delay(200);
            var folder=new Item { Kind="folder",Target=Root,Title=Path.GetFileName(Root),Name="文件资源管理器",ClassName="CabinetWClass",Box=request.Box };
            try
            {
                var opened=await Restore.Apply(new List<Item>{folder},false,false,CancellationToken.None,s=>{});
                Console.WriteLine("Folder open: "+opened.Rows[0].Message);
                var folders=await Desktop.Enrich(Desktop.Scan(true).Where(i=>i.Kind=="folder" && !current.Contains(i.Handle)).ToList(),false);
                Check(folders.Any(i=>i.Target==Root),"resolve real Explorer path");
                Check(opened.Done==1 && opened.Rows[0].Window.Target==Root,"open and position folder");
            }
            finally
            {
                var folders=Desktop.Scan(true).Where(i=>i.Kind=="folder" && !current.Contains(i.Handle)).ToList();
                Desktop.AddFolders(folders);
                foreach (var i in folders.Where(i=>i.Target==Root))
                    if (Desktop.IsSame(i)) PostMessage(i.Hwnd,0x10,IntPtr.Zero,IntPtr.Zero);
            }
            request.Target=Path.Combine(Root,"missing.txt");
            var failed=await Restore.Apply(new List<Item>{request},false,false,CancellationToken.None,s=>{});
            Check(failed.Done==0 && failed.Rows[0].Message.Contains("不存在"),"missing file warning");
            var stop=new CancellationTokenSource();
            stop.Cancel();
            var cancelled=await Restore.Apply(new List<Item>{request},false,false,stop.Token,s=>{});
            Check(cancelled.Cancelled && !cancelled.Rows[0].Launched,"cancel before launch");
            await Bridge();
        }
        static async Task Bridge()
        {
            var psi=new ProcessStartInfo(Exe,Browser.Origin) { UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardInput=true, RedirectStandardOutput=true };
            using (var proc=Process.Start(psi))
            {
                try
                {
                    var input=new BinaryWriter(proc.StandardInput.BaseStream);
                    var output=new BinaryReader(proc.StandardOutput.BaseStream);
                    Browser.WritePacket(input,"{\"browser\":\"chrome\"}");
                    var read=Task.Run(delegate
                    {
                        var command=Browser.ReadPacket(output);
                        Browser.WritePacket(input,"{\"windows\":[{\"windowId\":73,\"title\":\"test page\",\"tabs\":[\"https://example.org/\"],\"activeTab\":0}]}");
                        string fill=Browser.ReadPacket(output);
                        Browser.WritePacket(input,"{\"opened\":1}");
                        return command+fill;
                    });
                    await Task.Delay(300);
                    var browser=new Item { Kind="browser", Name="chrome",Title="test page - Chrome" };
                    await Browser.Attach(new List<Item>{browser});
                    Check(browser.BrowserWindow==73 &&
                        browser.Tabs.SequenceEqual(new[]{"https://example.org/"}),"native browser bridge over stdio + local pipe");
                    int added=await Browser.Fill(browser,new List<string>{"https://example.com/"});
                    Check(added==1 && read.IsCompleted && read.Result.Contains("snapshot") && read.Result.Contains("fill"),"request missing tabs on existing window");
                }
                finally
                {
                    proc.StandardInput.Close();
                    proc.WaitForExit(1300);
                }
            }
        }
    }
}

