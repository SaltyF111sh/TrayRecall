using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

namespace TrayRecall
{
    internal static partial class Tests
    {
        static int passed;
        static readonly string Output=AppDomain.CurrentDomain.BaseDirectory;
        static readonly string Root=Path.Combine(Output,"test-"+Guid.NewGuid().ToString("N"));
        static readonly string Exe=Assembly.GetExecutingAssembly().Location;
        class Fixture : Forms.Form
        {
            protected override bool ShowWithoutActivation { get { return true; } }
        }
        static void Sample(string id)
        {
            var window=new Fixture { Text=id, Bounds=new Drawing.Rectangle(125,98,535,320), StartPosition=Forms.FormStartPosition.Manual };
            window.Controls.Add(new Forms.Label { Text="TrayRecall · 临时测试窗口",AutoSize=true,Left=34,Top=36 });
            var timer=new Forms.Timer { Interval=30000 };
            timer.Tick+=delegate { window.Close(); };
            timer.Start();
            Forms.Application.Run(window);
        }
        static void Check(bool ok,string description)
        {
            if (!ok) throw new Exception("FAILED: "+description);
            Console.WriteLine("PASS  "+description); passed++;
        }
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length>0 && args[0]==Browser.Origin) { Browser.Native(); return 0; }
            if (args.Length==2 && args[0]=="--sample") { Sample(args[1]); return 0; }
            try
            {
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                TrayRecall.Main.LoadTheme();
                bool success=false;
                app.DispatcherUnhandledException+=delegate(object sender,DispatcherUnhandledExceptionEventArgs e)
                {
                    Console.WriteLine(e.Exception); e.Handled=true; app.Shutdown(-1);
                };
                app.Startup+=async delegate
                {
                    try
                    {
                        await Run();
                        success=true;
                        Console.WriteLine("TOTAL "+passed);
                    }
                    catch (Exception ex) { Console.WriteLine(ex); }
                    finally { app.Shutdown(); }
                };
                app.Run();
                return success ? 0 : 1;
            }
            catch (Exception ex) { Console.WriteLine(ex); return 1; }
            finally
            {
                if (Directory.Exists(Root))
                {
                    foreach (string f in Directory.GetFiles(Root)) File.Delete(f);
                    string saves=Path.Combine(Root,"Saves");
                    if (Directory.Exists(saves))
                    {
                        foreach (string f in Directory.GetFiles(saves)) File.Delete(f);
                        Directory.Delete(saves);
                    }
                    Directory.Delete(Root);
                }
            }
        }
        static void Render(TrayRecall.Main window,string name)
        {
            var panel=(FrameworkElement)window.Content;
            window.UpdateLayout();
            int w=(int)Math.Ceiling(panel.ActualWidth), h=(int)Math.Ceiling(panel.ActualHeight);
            var img=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            img.Render(panel);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(img));
            using(var stream=File.Create(Path.Combine(Output,name+".png"))) encoder.Save(stream);
            Console.WriteLine("UI "+name+" "+w+" x "+h);
        }
        static Save Example(int index)
        {
            var model=new Save { Name=new[]{"论文写作","模型实验","Live2D 工作室","周末放松"}[index], Pin=index==0 };
            if (index==0) model.Note="继续调整第 3 章的消融实验表格";
            var desktop=new Drawing.Rectangle(0,0,1800,1020);
            string win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string system=Environment.SystemDirectory;
            string notepad=Path.Combine(system,"notepad.exe");
            string paint=Path.Combine(system,"mspaint.exe");
            model.Items.Add(new Item { Title="论文初稿 · 第三章.txt - 记事本", Name="记事本", Kind="file", Exe=notepad,Target=@"D:\论文\论文初稿 · 第三章.txt",
                Box=Place.From(new Drawing.Rectangle(30,20,960,980),desktop,"test",index==1 ? 1 : 0) });
            model.Items.Add(new Item { Title="参考资料",Name="文件资源管理器",Target=@"D:\论文\参考资料", Kind="folder",
                Exe=Path.Combine(win,"explorer.exe"),Box=Place.From(new Drawing.Rectangle(1000,20,750,490),desktop,"test",0) });
            model.Items.Add(new Item { Title="插图.png - 画图",Name="画图",Exe=paint,
                Box=Place.From(new Drawing.Rectangle(990,530,780,470),desktop,"test",0) });
            model.Items.Add(new Item { Title="预测模型 · 实验看板",Name="msedge",Kind="browser",Tabs=new List<string>{"https://example.com/","https://example.org/"},
                Box=Place.From(new Drawing.Rectangle(190,30,1100,900),desktop,"test",2) });
            model.Items.Add(new Item { Title="实验记录",Name="终端",LiveOnly=true, Box=Place.From(new Drawing.Rectangle(900,80,860,625),desktop,"test",2) });
            return model;
        }
        static async Task Run()
        {
            var db=new Storage(Root);
            var window=new TrayRecall.Main(db,true) { ShowActivated=false, ShowInTaskbar=false };
            window.Show();
            await Task.Delay(150);
            Render(window,"home");
            var a=Example(0);
            db.Put(a);
            db.Put(Example(1)); db.Put(Example(2)); db.Put(Example(3));
            window.Home();
            await Task.Delay(120);
            Render(window,"cards");
            window.Edit(a.Copy(),false);
            await Task.Delay(100);
            Render(window,"editor");
            window.Edit(a.Copy(),true);
            await Task.Delay(80);
            Render(window,"new");
            window.Settings();
            await Task.Delay(80);
            Render(window,"settings");
            window.Width=860; window.Height=575;
            window.Edit(a.Copy(),false);
            await Task.Delay(90);
            Render(window,"narrow");
            window.Hide();
            Check(new Storage(Root).All.Count==4,"save and reload");
            a.Name="改名后的存档"; db.Put(a);
            Check(new Storage(Root).All.First().Name==a.Name,"atomic update and pin");
            Check(a.SameLayout(a.Copy()),"copy layout");
            var preferences=new Options { Excluded="NOTEPAD.exe， explorer" };
            Check(!preferences.Includes(a.Items[0]) && !preferences.Includes(a.Items[1]) && preferences.Includes(a.Items[2]),"application exclusion by process name");
            var one=new Item { Exe=Exe, Title="workspace-A",Handle=21,Pid=1,Started=100,ClassName="sample" };
            var two=new Item { Exe=Exe, Title="workspace-B",Handle=22,Pid=1,Started=100,ClassName="sample" };
            var unknown=new Item { Exe=Exe, Title="workspace-C",ClassName="sample" };
            var plan=Restore.Match(new []{unknown,one},new List<Item>{one,two});
            Check(plan[0].Window==two && plan[1].Window==one,"same-app exact identity takes priority over fallback");
            for(int i=0;i<11;i++) db.Put(new Save { Name="automatic "+i, Auto=true,Items=a.Items });
            Check(new Storage(Root).All.Count==12,"automatic retention");
            Check(Desktop.Web("https://example.com/#1") && !Desktop.Web("file:///C:/windows/") && !Desktop.Web("https://x:y@example.com/"),"URL validation");
            var p=Place.From(new Drawing.Rectangle(2020,50,800,650),new Drawing.Rectangle(1920,0,1920,1080),"B",0);
            Check(p.Map(new Drawing.Rectangle(0,0,960,540))==new Drawing.Rectangle(50,25,400,325),"monitor remap");
            var pos=Place.From(new Drawing.Rectangle(-4000,780,1700,1000),new Drawing.Rectangle(0,0,1920,1080),"old",0).Map(new Drawing.Rectangle(0,0,1280,720));
            Check(pos.Left>=0 && pos.Right<=1280 && pos.Bottom<=720,"missing display bounds");
            var request=a.Items[0];
            var other=a.Copy().Items[0];
            other.Target=@"E:\其他\论文初稿 · 第三章.txt";
            Check(Restore.Score(request,other)==0,"different paths with same file name");
            var browser=new Item { Name="chrome",Title="示例网页 - Google Chrome" };
            var message="{\"windows\":[{\"title\":\"示例网页\",\"tabs\":[\"https://example.org\",\"chrome://settings\"],\"activeTab\":0}]}";
            var sets=Storage.Decode<Browser.Response>(message);
            Browser.Assign(new List<Item>{browser},sets.Windows);
            Check(browser.Tabs.Count==1,"match browser tabs and reject internal pages");
            Check(Desktop.Scan(true).All(i=>i.Pid!=Process.GetCurrentProcess().Id),"exclude own process");
            await Live();
            await More();
            await AppCheck();
        }
        static async Task Live()
        {
            string title="TrayRecall test " + Guid.NewGuid().ToString("N");
            using (var proc=Process.Start(new ProcessStartInfo(Exe,"--sample "+Restore.Quote(title)) { UseShellExecute=false,CreateNoWindow=true }))
            try
            {
                Item live=null;
                for (int i=0;i<40 && live==null;i++)
                {
                    await Task.Delay(90);
                    live=Desktop.Scan(true).FirstOrDefault(x=>x.Pid==proc.Id && x.Title==title);
                }
                Check(live!=null,"capture real native window");
                var original=live.Box.Destination();
                var alt=new Drawing.Rectangle(390,220,615,390);
                var model=Storage.Decode<Item>(Storage.Encode(live));
                model.Box=Place.From(alt,Forms.Screen.PrimaryScreen.WorkingArea,Forms.Screen.PrimaryScreen.DeviceName,0);
                var result=await Restore.Apply(new List<Item>{model},false,true,System.Threading.CancellationToken.None,s=>{});
                var moved=Desktop.Scan(true).Single(x=>x.Handle==live.Handle);
                Console.WriteLine("Actual "+moved.Box.Destination()+"  "+result.Rows[0].Message);
                Check(result.Done==1 && moved.Box.Destination()==alt,"real window moved and verified");
                Check(await Restore.Undo(result.Undo)==1,"undo available");
                await Task.Delay(180);
                Check(Desktop.Scan(true).Single(x=>x.Handle==live.Handle).Box.Destination()==original,"restored original geometry");
                model.Box.State=1;
                Check(await Desktop.Position(live,model.Box),"maximize call");
                await Task.Delay(270);
                Check(Desktop.Scan(true).Single(x=>x.Handle==live.Handle).Box.State==1,"maximized");
                model.Box.State=2;
                await Desktop.Position(live,model.Box);
                await Task.Delay(270);
                Check(Desktop.Scan(true).Single(x=>x.Handle==live.Handle).Box.State>=2 && !Desktop.Scan(false).Any(x=>x.Handle==live.Handle),"minimize and exclude minimized");
                await Desktop.Position(live,live.Box);
                await Task.Delay(190);
                Check(Desktop.Scan(true).Single(x=>x.Handle==live.Handle).Box.State==0,"restore normal");
                model.Box.State=3;
                await Desktop.Position(live,model.Box);
                await Task.Delay(300);
                var stored=Desktop.Scan(true).Single(x=>x.Handle==live.Handle);
                Check(stored.Box.State==3,"minimized maximized state");
                await Desktop.Position(stored,live.Box);
                await Task.Delay(200);
                var back=Desktop.Scan(true).Single(x=>x.Handle==live.Handle);
                Check(back.Box.State==0 && back.Box.Destination()==original,"restore from minimized maximized");
            }
            finally
            {
                if (!proc.HasExited) { proc.CloseMainWindow(); proc.WaitForExit(1200); }
            }
        }
    }
}

