using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace TrayRecall
{
    internal partial class Main
    {
        const string StartupKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        static string StartupCommand { get { return "\""+Browser.Exe+"\" --tray"; } }
        static bool AutoStart()
        {
            using (var key=Registry.CurrentUser.OpenSubKey(StartupKey))
                return key!=null && string.Equals(key.GetValue("TrayRecall") as string,StartupCommand,StringComparison.OrdinalIgnoreCase);
        }
        static void SetStartup(bool enabled)
        {
            using (var key=Registry.CurrentUser.CreateSubKey(StartupKey))
            {
                if (enabled) key.SetValue("TrayRecall",StartupCommand);
                else key.DeleteValue("TrayRecall",false);
            }
        }
        static void OpenDirectory(string dir)
        {
            Process.Start(new ProcessStartInfo("explorer.exe",Restore.Quote(dir)) { UseShellExecute=false });
        }
        static Button Dropdown(int value,int[] values,Func<int,string> label,Action<int> change)
        {
            var button=Btn("",null,"Outline");
            button.Width=179;
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var layout=Cols(-1,20);
            var caption=Put(layout,Text(label(value)));
            Put(layout,Symbol("\uE70D",12,Sub),1);
            button.Content=layout;
            button.Click+=delegate
            {
                var menu=Popup();
                foreach (var v in values)
                    Menu(menu,label(v),delegate { value=v; change(v); caption.Text=label(v); },value==v ? "\uE73E" : null);
                OpenMenu(button,menu);
            };
            return button;
        }
        static void OptionRow(StackPanel group,string title,string help,UIElement control)
        {
            if (group.Children.Count>0) Put(group,Rule());
            var item=Put(group,Cols(-1,0));
            item.Margin=M(0,14,0,14);
            var stack=Put(item,Stack());
            stack.VerticalAlignment=VerticalAlignment.Center;
            stack.Margin=M(0,0,24,0);
            Put(stack,Text(title,14,Ink,true));
            if (help.Length>0) Put(stack,Para(help,12.5)).Margin=Gap(3);
            Put(item,control,1);
        }
        static StackPanel Group(StackPanel parent,string title)
        {
            Put(parent,Text(title,14,Sub,true)).Margin=Gap(parent.Children.Count==0 ? 0 : 21,9);
            var stack=Stack();
            var panel=Put(parent,Tile(stack,White,12,Line));
            panel.Padding=M(20,2,20,2);
            return stack;
        }
        internal void Settings()
        {
            var prefs=Storage.Decode<Options>(Storage.Encode(db.Prefs));
            var pageBody=Rows(0,-1,0);
            pageBody.Margin=M(34,44,25,18);
            var header=Put(pageBody,Header("偏好设置",Home));
            var inner=Stack();
            inner.Margin=M(0,0,11,4);
            Put(pageBody,Scroll(inner),0,1);
            var general=Group(inner,"保存与恢复");
            var login=Check("登录时启动",!test && AutoStart());
            OptionRow(general,"开机启动","登录 Windows 后在托盘中静默运行。",login);
            var quick=Check("一键快存",prefs.Quick);
            OptionRow(general,"使用保存快捷键时","启用后直接按日期存档，跳过编辑界面。托盘菜单仍可手动命名。",quick);
            var minimized=Check("包含最小化窗口",prefs.IncludeMinimized);
            OptionRow(general,"识别范围","仅记录当前虚拟桌面的普通窗口。",minimized);
            var hide=Check("收起其他窗口",prefs.MinimizeOthers);
            OptionRow(general,"恢复时","可将未选中的窗口最小化，随时撤销上一次布局。",hide);
            OptionRow(general,"自动存档","布局变化时保留最近 8 份。自动存档不拍截图，也不请求浏览器标签。置顶可转为手动存档。",
                Dropdown(prefs.Minutes,new[]{0,5,10,15,30,60},v=>v==0 ? "关闭" : "每 "+v+" 分钟",v=>prefs.Minutes=v));
            var excluded=Field(prefs.Excluded,"忽略的程序",1200);
            OptionRow(general,"忽略的程序","新存档跳过这些程序。填写进程名，用逗号分隔。整屏截图仍会包含可见内容。",new Border { Width=232,
                Child=Placeholder(excluded,"例如  WeGame, 微信.exe") });
            var hotkeys=Group(inner,"全局快捷键");
            if (!string.IsNullOrEmpty(HotkeyErrors)) Put(hotkeys,Para(HotkeyErrors,13,Red)).Margin=Gap(10,10);
            var keys=Enumerable.Range(0,13).ToArray();
            OptionRow(hotkeys,"保存当前现场","",Dropdown(prefs.SaveKey,keys,Options.KeyName,v=>prefs.SaveKey=v));
            OptionRow(hotkeys,"显示或隐藏存档库","",Dropdown(prefs.ShowKey,keys,Options.KeyName,v=>prefs.ShowKey=v));
            OptionRow(hotkeys,"撤销上次布局","",Dropdown(prefs.UndoKey,keys,Options.KeyName,v=>prefs.UndoKey=v));
            var tabs=Group(inner,"浏览器标签页  ·  可选");
            var browserToggle=Check("读取标签页",prefs.CaptureBrowser);
            var prepare=Btn("准备扩展",null,"Outline","\uE8B7");
            prepare.Click+=delegate
            {
                Browser.Enable(db.Root);
                browserToggle.IsChecked=true;
                OpenDirectory(Browser.Folder(db.Root));
                Notify("扩展已准备。请按下方说明加载扩展，再保存设置。");
            };
            OptionRow(tabs,"Chrome / Edge","保存时读取普通窗口里的 HTTP 和 HTTPS 网址。本机明文存储，网址可能包含私人信息。",browserToggle);
            OptionRow(tabs,"安装本地扩展","点击「准备扩展」会为当前用户注册本机通信服务并打开扩展文件夹。进入 chrome://extensions 或 edge://extensions，打开开发者模式，点击「加载已解压的扩展程序」并选择该文件夹。",prepare);
            var path=Put(tabs,Field(Browser.Folder(db.Root),"扩展路径"));
            path.IsReadOnly=true; path.Margin=Gap(0,16); path.MinHeight=34;
            var storage=Group(inner,"本地数据");
            OptionRow(storage,"存档文件夹","保存名称、窗口标题、路径和你选用的预览图或标签地址。",Btn("打开目录",()=>OpenDirectory(db.Root),"Outline","\uE838"));
            OptionRow(storage,"恢复范围","已打开的窗口优先复用。未保存的编辑内容、终端会话和程序运行进度由原应用管理。",Badge("仅本机",Green,"#DFF6EE"));
            var footer=Put(pageBody,Cols(-1,0,0),0,2);
            footer.Margin=M(0,16,11,0);
            Put(footer,Text("TrayRecall  1.0    ·    关闭主窗口后仍在托盘运行",12,Sub));
            Put(footer,Btn("取消",Home),1).Margin=M(0,0,10,0);
            Put(footer,Btn("保存设置",delegate
            {
                var enabled=new[]{prefs.SaveKey,prefs.ShowKey,prefs.UndoKey}.Where(k=>k!=0).ToList();
                if (enabled.Distinct().Count()!=enabled.Count) { Notify("请为每个功能选择不同的快捷键",true); return; }
                prefs.Quick=quick.IsChecked==true; prefs.MinimizeOthers=hide.IsChecked==true;
                prefs.Excluded=excluded.Text.Trim();
                prefs.IncludeMinimized=minimized.IsChecked==true; prefs.CaptureBrowser=browserToggle.IsChecked==true;
                if (!test)
                {
                    if (AutoStart()!=(login.IsChecked==true)) SetStartup(login.IsChecked==true);
                    if (prefs.CaptureBrowser) Browser.Enable(db.Root);
                    else if (db.Prefs.CaptureBrowser || File.Exists(Path.Combine(db.Root,"browser-host.json"))) Browser.Disable();
                }
                db.Prefs=prefs; db.Configure(); ApplyOptions(); Home();
                if (!string.IsNullOrEmpty(HotkeyErrors)) Notify(HotkeyErrors,true); else Notify("设置已保存");
            },"Primary"),2);
            Switch("settings",pageBody);
        }
    }
}

