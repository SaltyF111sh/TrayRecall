using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Threading;
using System.Windows.Automation;

namespace TrayRecall
{
    internal static partial class Tests
    {
        static IEnumerable<T> Find<T>(DependencyObject node) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            {
                var item=VisualTreeHelper.GetChild(node,i);
                if (item is T) yield return (T)item;
                foreach (var result in Find<T>(item)) yield return result;
            }
        }
        static Button ButtonNamed(DependencyObject root,string name)
        {
            return Find<Button>(root).First(b=>AutomationProperties.GetName(b)==name);
        }
        static async Task AppCheck()
        {
            var data=new Storage(Root);
            var sample=Example(2);
            string path=Path.Combine(Root,"临时快捷方式.lnk");
            TrayRecall.Main.WriteLink(path,sample);
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic shortcut=shell.CreateShortcut(path);
            Check(shortcut.Arguments=="--restore "+sample.Id && string.Equals(shortcut.TargetPath,Exe,StringComparison.OrdinalIgnoreCase),"shortcut ID and executable");
            System.Runtime.InteropServices.Marshal.ReleaseComObject(shortcut);
            System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);

            var win=new TrayRecall.Main(data,false);
            win.Start(true);
            try
            {
                var hwnd=new WindowInteropHelper(win).Handle;
                Check(hwnd!=IntPtr.Zero && !win.IsVisible,"silent tray startup");
                Check(win.HotkeyErrors.Length==0,"all three default hotkeys registered");
                var menu=win.TrayMenu;
                menu.Show(new System.Drawing.Point(70,70));
                await Task.Delay(130);
                Check(menu.Visible && menu.Items.Count>=8,"tray menu with saves");
                menu.Close();
                PostMessage(hwnd,0x0312,new IntPtr(0x4A02),IntPtr.Zero);
                await Task.Delay(150);
                Check(win.IsVisible,"global show command");
                win.Edit(sample,true);
                await Task.Delay(80);
                var box=Find<TextBox>(win).First(t=>AutomationProperties.GetName(t)=="存档名称");
                box.Text="测试保存工作现场";
                var checkboxes=Find<CheckBox>(win).Where(c=>!string.IsNullOrEmpty(AutomationProperties.GetName(c))).ToList();
                Check(checkboxes.Count==sample.Items.Count,"one selection per item");
                var first=checkboxes.First();
                first.IsChecked=false;
                first.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                ButtonNamed(win,"保存现场").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(100);
                var stored=new Storage(Root).All.First(x=>x.Id==sample.Id);
                Check(stored.Name==box.Text && stored.Items.Count==4,"save selected items from editor");
                var search=Find<TextBox>(win).First(t=>AutomationProperties.GetName(t).StartsWith("搜索"));
                search.Text="测试保存工作现场";
                await Task.Delay(90);
                Check(Find<Button>(win).Count(b=>AutomationProperties.GetName(b)=="恢复")==1,"search filters to one save");
                win.Close();
                Check(!win.IsVisible,"close hides to tray");
                PostMessage(hwnd,0x0312,new IntPtr(0x4A01),IntPtr.Zero);
                for(int n=0;n<60 && !Find<TextBlock>(win).Any(t=>t.Text=="保存工作现场");n++) await Task.Delay(100);
                Check(win.IsVisible && Find<TextBlock>(win).Any(t=>t.Text=="保存工作现场"),"hotkey capture enters editor");
                win.Hide();
            }
            finally { win.Stop(); }

            if (Environment.GetEnvironmentVariable("TRAYRECALL_TEST_CALC")=="1")
            {
                string appId="Microsoft.WindowsCalculator_8wekyb3d8bbwe!App";
                var previous=Desktop.Scan(true);
                if (previous.Any(w=>w.AppId==appId) || Process.GetProcessesByName("CalculatorApp").Any()) return;
                var request=new Item { AppId=appId,Kind="app",Name="calculator" };
                try
                {
                    var result=await Restore.Apply(new List<Item>{request},false,false,CancellationToken.None,s=>{});
                    Console.WriteLine("Calculator: "+result.Rows[0].Message);
                    var found=await WaitFor(i=>i.AppId==appId,false);
                    Check(result.Done==1 && found.Count>0,"packaged app activation and detection");
                }
                finally
                {
                    foreach(var item in Desktop.Scan(true).Where(w=>w.AppId==appId && !previous.Any(old=>old.Handle==w.Handle)))
                        if(Desktop.IsSame(item)) PostMessage(item.Hwnd,0x10,IntPtr.Zero,IntPtr.Zero);
                }
            }
        }
    }
}

