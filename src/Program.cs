using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("TrayRecall")]
[assembly: AssemblyDescription("Windows 桌面存档")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyProduct("TrayRecall")]
[assembly: AssemblyCompany("TrayRecall")]

namespace TrayRecall
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            if (args.Length > 0 && args[0].StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase))
            {
                if (args[0] == Browser.Origin) Browser.Native();
                return;
            }
            bool first;
            string target=args.Length==2 && args[0]=="--restore" && Storage.IsId(args[1]) ? args[1] : null;
            string id = @"Local\TrayRecall.Session." + System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
            using (var mutex = new Mutex(true, id, out first))
            using (var activate = new EventWaitHandle(false,EventResetMode.AutoReset,id + ".Show"))
            using (var channel=MemoryMappedFile.CreateOrOpen(id+".Command",16))
            using (var command=channel.CreateViewAccessor())
            {
                if (!first)
                {
                    byte[] bytes=(target==null ? Guid.Empty : new Guid(target)).ToByteArray();
                    command.WriteArray(0,bytes,0,16);
                    activate.Set(); return;
                }
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    TrayRecall.Main.LoadTheme();
                    string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrayRecall");
                    var window = new TrayRecall.Main(new Storage(root),false);
                    app.MainWindow = window;
                    app.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e)
                    {
                        Storage.Log(e.Exception);
                        window.Report(e.Exception.Message);
                        e.Handled = true;
                    };
                    var signal = ThreadPool.RegisterWaitForSingleObject(activate, delegate
                    {
                        byte[] bytes=new byte[16];
                        command.ReadArray(0,bytes,0,16);
                        Guid slot=new Guid(bytes);
                        app.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (slot==Guid.Empty) window.Reveal();
                            else window.OpenSave(slot.ToString("N"));
                        }));
                    }, null, -1, false);
                    window.Start(target!=null || args.Contains("--tray"));
                    if (target!=null) app.Dispatcher.BeginInvoke(new Action(()=>window.OpenSave(target)));
                    app.Run();
                    signal.Unregister(null);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("启动失败\n" + ex.Message, "TrayRecall", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }

    internal partial class Main
    {
        readonly Storage db;
        readonly bool test;
        readonly Grid root = new Grid();
        readonly Grid page = new Grid();
        readonly DispatcherTimer autoTimer = new DispatcherTimer();
        readonly List<int> registered = new List<int>();
        HwndSource source;
        Forms.NotifyIcon tray;
        internal Forms.ContextMenuStrip TrayMenu;
        System.Drawing.Icon trayArt;
        CancellationTokenSource cancel;
        List<Item> undo;
        Outcome lastReport;
        bool exiting, busy;
        int section;
        string view = "home", query = "";
        bool sortByName;
        IntPtr hwnd;
        internal string HotkeyErrors { get; private set; }
        const int SaveId = 0x4A01, ShowId = 0x4A02, UndoId = 0x4A03;

        internal Main(Storage store, bool testing)
        {
            db=store; test=testing;
            Title="TrayRecall";
            FontFamily=Font;
            FontSize=13;
            Foreground=B(Ink);
            Background=B(Bg);
            Width=Math.Min(1080,SystemParameters.WorkArea.Width-38);
            Height=Math.Min(724,SystemParameters.WorkArea.Height-42);
            MinWidth=Math.Min(860,Width); MinHeight=Math.Min(575,Height);
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            UseLayoutRounding=true;
            SnapsToDevicePixels=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this,TextRenderingMode.ClearType);
            RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
            Icon=AppLogo(32).Source;
            WindowChrome.SetWindowChrome(this,new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6),
                CornerRadius = new CornerRadius(0), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
            Content=Tile(root, Bg, 0, "#D5D9E6");
            Put(root,page);
            var bar = Put(root,new Grid { VerticalAlignment=VerticalAlignment.Top, Height=40, Background=Brushes.Transparent,
                Margin=M(0,4,0,0) });
            bar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ClickCount==2) ToggleMax();
                else if (e.LeftButton==MouseButtonState.Pressed) DragMove();
            };
            var controls = Put(bar,Stack(true));
            controls.HorizontalAlignment=HorizontalAlignment.Right;
            controls.Margin=M(0,0,6,0);
            var minimize = Put(controls,IconBtn("\uE921","最小化",()=>WindowState=WindowState.Minimized));
            var maximize = Put(controls,IconBtn("\uE922","最大化 / 还原",ToggleMax));
            var close = Put(controls,IconBtn("\uE8BB","隐藏到托盘",HidePanel));
            foreach (var button in new [] { minimize,maximize,close })
            {
                button.Width=42; button.Height=31;
                ((TextBlock)((StackPanel)button.Content).Children[0]).FontSize=11;
            }
            StateChanged += delegate
            {
                ((TextBlock)((StackPanel)maximize.Content).Children[0]).Text=WindowState==WindowState.Maximized ? "\uE923" : "\uE922";
                ((Border)Content).Padding=WindowState==WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
            };
            shade = Put(root,Tile(null,"#5A202036",0));
            shade.Visibility=Visibility.Collapsed;
            toast=Put(root,Tile(null,"#272942",10));
            toast.Padding=M(15,10,13,10);
            toast.MaxWidth=625;
            toast.HorizontalAlignment=HorizontalAlignment.Center;
            toast.VerticalAlignment=VerticalAlignment.Bottom;
            toast.Margin=Gap(0,24);
            toast.Visibility=Visibility.Collapsed;
            dismiss.Tick += delegate { toast.Visibility=Visibility.Collapsed; dismiss.Stop(); };
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (!exiting && !test) { e.Cancel=true; HidePanel(); }
            };
            PreviewKeyDown += OnKey;
            Home();
        }

        void ToggleMax() { WindowState=WindowState==WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }
        internal void Start(bool hidden)
        {
            hwnd=new WindowInteropHelper(this).EnsureHandle();
            source=HwndSource.FromHwnd(hwnd);
            source.AddHook(WndProc);
            using (Stream stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("TrayRecall.ico"))
            using (var original=new System.Drawing.Icon(stream,new System.Drawing.Size(32,32))) trayArt=(System.Drawing.Icon)original.Clone();
            TrayMenu=new Forms.ContextMenuStrip { ShowImageMargin=false, ShowCheckMargin=false, RenderMode=Forms.ToolStripRenderMode.System };
            TrayMenu.Items.Add("TrayRecall");
            TrayMenu.Opening+=delegate { PopulateTray(); };
            tray=new Forms.NotifyIcon { Icon=trayArt, Text="TrayRecall  ·  桌面存档", ContextMenuStrip=TrayMenu, Visible=true };
            tray.MouseClick += delegate(object sender,Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left) Reveal();
            };
            tray.BalloonTipClicked += delegate { Reveal(); if (lastReport!=null && !busy && view=="home") ReportPage(lastReport); };
            autoTimer.Tick += async delegate { await Automatic(); };
            ApplyOptions();
            if (!hidden || db.Invalid>0) Reveal();
            if (db.Invalid>0) Notify("有 " + db.Invalid + " 个文件无法读取，已保留原文件。",true);
            else if (HotkeyErrors.Length>0) Report(HotkeyErrors);
        }
        internal void Reveal()
        {
            if (!IsVisible) Show();
            if (WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
            Activate();
            if (hwnd!=IntPtr.Zero) Desktop.SetForegroundWindow(hwnd);
        }
        internal void OpenSave(string id)
        {
            var save=db.All.Find(s=>s.Id==id);
            if (save==null) { Reveal(); Notify("快捷方式对应的存档已不存在。",true); return; }
            if (busy) { Report("正在处理其他操作，请稍后再试。"); return; }
            StartRestore(save.Items,db.Prefs.MinimizeOthers,false);
        }
        void HidePanel()
        {
            if (busy && cancel != null) { Notify("正在恢复，点击「停止」可中止后续操作。",true); return; }
            Hide();
        }
        void ExitApp()
        {
            if (busy) { Report("正在处理，请稍后退出。"); return; }
            Stop();
            Application.Current.Shutdown();
        }
        internal void Stop()
        {
            exiting=true;
            autoTimer.Stop();
            foreach (int id in registered) Desktop.UnregisterHotKey(hwnd,id);
            tray.Visible=false;
            tray.Dispose(); trayArt.Dispose(); TrayMenu.Dispose();
            source.RemoveHook(WndProc);
            Close();
        }
        void TrayAction(string text, Action action, bool enabled=true)
        {
            var item=new Forms.ToolStripMenuItem(text.Replace("&","&&")) { Enabled=enabled, Padding=new Forms.Padding(9,4,12,4) };
            if (action!=null) item.Click+=delegate { Dispatcher.BeginInvoke(action); };
            TrayMenu.Items.Add(item);
        }
        void PopulateTray()
        {
            var previous=TrayMenu.Items.Cast<Forms.ToolStripItem>().ToArray();
            TrayMenu.Items.Clear();
            foreach (var old in previous) old.Dispose();
            TrayAction("打开 TrayRecall",Reveal);
            TrayAction("保存当前现场",()=>Capture(null,false),!busy);
            if (db.All.Count>0)
            {
                TrayMenu.Items.Add(new Forms.ToolStripSeparator());
                TrayAction("快速恢复",null,false);
                foreach (var s in db.All.Take(7))
                {
                    Save target=s;
                    string name=s.Name.Length>22 ? s.Name.Substring(0,21)+"…" : s.Name;
                    TrayAction((s.Pin ? "★   " : "      ")+name,()=>StartRestore(target.Items,db.Prefs.MinimizeOthers,false),!busy);
                }
            }
            TrayMenu.Items.Add(new Forms.ToolStripSeparator());
            TrayAction("撤销上次布局",UndoLast,undo!=null && !busy);
            TrayAction("偏好设置",()=>{ Reveal(); if (AllowNavigate()) Settings(); },!busy);
            TrayAction("退出",ExitApp);
        }
        void Balloon(string title,string text, bool warn)
        {
            if (tray!=null) tray.ShowBalloonTip(4800,title,text,warn ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
        }
        public void Report(string text)
        {
            if (IsVisible) Notify(text,true); else Balloon("TrayRecall",text,true);
        }

        void Bind(int id,int key,List<string> missing)
        {
            if (key<=0 || key>12) return;
            if (Desktop.RegisterHotKey(hwnd,id,0x4003,(uint)(0x6F+key))) registered.Add(id);
            else missing.Add(Options.KeyName(key));
        }
        void ApplyOptions()
        {
            if (test) return;
            foreach (int id in registered) Desktop.UnregisterHotKey(hwnd,id);
            registered.Clear();
            var missing = new List<string>();
            Bind(SaveId,db.Prefs.SaveKey,missing); Bind(ShowId,db.Prefs.ShowKey,missing); Bind(UndoId,db.Prefs.UndoKey,missing);
            HotkeyErrors=missing.Count==0 ? "" : "快捷键被占用，可在设置中更改  " + string.Join("、",missing);
            autoTimer.Stop();
            if (db.Prefs.Minutes>0)
            {
                autoTimer.Interval=TimeSpan.FromMinutes(db.Prefs.Minutes);
                autoTimer.Start();
            }
        }
        IntPtr WndProc(IntPtr handle,int message,IntPtr wParam,IntPtr lParam,ref bool handled)
        {
            if (message==0x0312)
            {
                int id=wParam.ToInt32();
                handled=true;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (id==ShowId) { if (IsActive && !busy) HidePanel(); else Reveal(); }
                    if (id==SaveId) Capture(null,db.Prefs.Quick);
                    if (id==UndoId) UndoLast();
                }));
            }
            return IntPtr.Zero;
        }
        void OnKey(object sender,KeyEventArgs e)
        {
            if (closeDialog!=null) { if (e.Key==Key.Escape) { closeDialog(); e.Handled=true; } return; }
            if (busy) { if (e.Key==Key.Escape && cancel!=null) cancel.Cancel(); return; }
            var ctrl=Keyboard.Modifiers==ModifierKeys.Control;
            if (e.Key==Key.Escape)
            {
                if (view=="home" && query.Length!=0) search.Clear();
                else if (view=="home") HidePanel();
                else Back();
                e.Handled=true;
            }
            else if (ctrl && e.Key==Key.N && view=="home") { e.Handled=true; Capture(null,false); }
            else if (ctrl && e.Key==Key.F && view=="home") { e.Handled=true; search.Focus(); search.SelectAll(); }
            else if (ctrl && e.Key==Key.S && view=="edit") { e.Handled=true; Commit(); }
            else if (ctrl && e.Key==Key.Enter && view=="edit" && !creating) { e.Handled=true; RestoreSelection(); }
            else if (ctrl && e.Key==Key.Z && view=="home" && !search.IsKeyboardFocused) { e.Handled=true; UndoLast(); }
        }

        void Switch(string name, UIElement body)
        {
            view=name;
            page.Children.Clear();
            page.Children.Add(body);
            toast.Visibility=Visibility.Collapsed;
        }
    }
}

