using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace TrayRecall
{
    internal partial class Main
    {
        TextBox search;
        ScrollViewer listing;
        readonly string[] headings={"全部存档","我的置顶","自动存档"};
        Border body;
        bool AllowNavigate()
        {
            if (busy || closeDialog!=null) return false;
            if (view=="edit" && Changed()) { Reveal(); Notify("请先保存或取消正在编辑的存档。",true); return false; }
            return true;
        }
        void Back()
        {
            if (view=="edit" && Changed())
            {
                Dialog("放弃这次更改？",Para("未保存的内容将被丢弃，原有存档会保留。"),"放弃更改",delegate { Home(); return true; },true);
                return;
            }
            Home();
        }

        Button Nav(string title, string icon, Action action, int number = -1, bool active = false)
        {
            var button=Btn(title,action);
            button.Height=43;
            button.Margin=Gap(2);
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var inner=Cols(22,-1,0);
            Put(inner,Symbol(icon,16));
            Put(inner,new TextBlock { Text=title, FontSize=13.5, VerticalAlignment=VerticalAlignment.Center,Margin=M(9,0,0,0) },1);
            if (number>=0) Put(inner,Text(number.ToString(),12,active ? Accent : Weak),2);
            button.Content=inner;
            button.Foreground=B(active ? Accent : "#555C74");
            button.FontWeight=active ? FontWeights.SemiBold : FontWeights.Normal;
            if (active) button.Background=B(Soft);
            return button;
        }
        UIElement Sidebar()
        {
            var layout=Rows(0,0,0,-1,0);
            layout.Margin=M(15,25,15,19);
            var brand=Put(layout,Stack(true));
            brand.Margin=M(8,0,0,0);
            Put(brand,AppLogo(36));
            Put(brand,Text("TrayRecall",21,Ink,true)).Margin=M(10,0,0,1);
            var create=Put(layout,Btn("保存现场",()=>Capture(null,false),"Primary","\uE710","Ctrl + N"),0,1);
            create.Height=44; create.FontSize=14; create.Margin=M(4,36,4,24);
            var nav=Put(layout,Stack(),0,2);
            int[] counts={db.All.Count, db.All.Count(s=>s.Pin), db.All.Count(s=>s.Auto)};
            string[] icons={"\uE8A9","\uE718","\uE81C"};
            for(int n=0;n<3;n++)
            {
                int i=n;
                Put(nav,Nav(headings[i],icons[i],delegate { query=""; section=i; Home(); },counts[i],section==i));
            }
            var bottom=Put(layout,Stack(),0,4);
            if (lastReport!=null) Put(bottom,Nav("上次恢复结果","\uE9F9",()=>ReportPage(lastReport)));
            var undoButton=Put(bottom,Nav("撤销上次布局","\uE7A7",UndoLast));
            undoButton.IsEnabled=undo!=null;
            undoButton.ToolTip=undo==null ? "恢复后可以撤销窗口位置和最小化状态" : Options.KeyName(db.Prefs.UndoKey);
            Put(bottom,Nav("偏好设置","\uE713",Settings));
            Put(bottom,Rule()).Margin=M(10,14,10,15);
            var status=Put(bottom,Stack(true));
            status.Margin=M(14,0,0,1);
            Put(status,Tile(null,"#29B18C",4)).Width=8;
            ((Border)status.Children[0]).Height=8;
            Put(status,Text("本机存储",12,Sub)).Margin=M(9,0,0,0);
            Put(status,Text("·  v1.0",12,Weak)).Margin=M(7,0,0,0);
            var card=Tile(layout,White,0,Line);
            card.BorderThickness=M(0,0,1,0);
            return card;
        }
        internal void Home()
        {
            draft=null;
            var shell=Cols(204,-1);
            Put(shell,Sidebar());
            var content=Put(shell,Rows(0,-1),1);
            content.Margin=M(30,53,24,22);
            var header=Put(content,Cols(-1,0,0));
            header.Margin=M(0,0,7,24);
            Put(header,Text(headings[section],25,Ink,true));
            search=Field(query,"搜索存档、应用或路径");
            search.Width=215;
            search.Padding=M(34,8,28,8);
            var searchWrap=Put(header,Placeholder(search,"搜索存档或应用"),1);
            var lens=Put(searchWrap,Symbol("\uE721",14,Weak));
            lens.IsHitTestVisible=false;
            lens.HorizontalAlignment=HorizontalAlignment.Left;
            lens.Margin=M(13,0,0,0);
            var clear=Put(searchWrap,IconBtn("\uE894","清空搜索",()=>search.Clear()));
            clear.HorizontalAlignment=HorizontalAlignment.Right;
            clear.Visibility=query.Length==0 ? Visibility.Collapsed : Visibility.Visible;
            var sort=Put(header,IconBtn("\uE8CB","排序方式",null),2);
            sort.Width=39; sort.Height=38; sort.Style=(Style)Application.Current.Resources["Outline"];
            sort.Margin=M(10,0,0,0);
            sort.Click += delegate
            {
                var choices=Popup();
                Menu(choices,"最近保存",delegate { sortByName=false; Cards(); },!sortByName ? "\uE73E" : null);
                Menu(choices,"按名称排序",delegate { sortByName=true; Cards(); },sortByName ? "\uE73E" : null);
                OpenMenu(sort,choices);
            };
            body=Put(content,new Border(),0,1);
            search.TextChanged += delegate
            {
                query=search.Text;
                clear.Visibility=query.Length==0 ? Visibility.Collapsed : Visibility.Visible;
                Cards();
            };
            Switch("home",shell);
            Cards();
        }
        static bool Contains(string value,string key)
        {
            return !string.IsNullOrEmpty(value) && value.IndexOf(key,StringComparison.CurrentCultureIgnoreCase)>=0;
        }
        void Cards()
        {
            string key=query.Trim();
            var found=db.All.Where(s=>(section==0 || (section==1 && s.Pin) || (section==2 && s.Auto)) &&
                (key.Length==0 || Contains(s.Name,key) || Contains(s.Note,key) ||
                 s.Items.Any(i=>Contains(i.Name,key)||Contains(i.Caption,key)||Contains(i.Target,key)))).ToList();
            if (sortByName) found=found.OrderByDescending(s=>s.Pin).ThenBy(s=>s.Name).ToList();
            if (found.Count==0)
            {
                body.Child=Empty(key);
                return;
            }
            var cards=new UniformGrid { Columns=2 };
            foreach (var s in found) Put(cards,Card(s));
            listing=Scroll(cards);
            listing.SizeChanged += delegate
            {
                double width=listing.ActualWidth-12;
                int count=Math.Max(1,Math.Min(5,(int)(width/296)));
                cards.Columns=count;
            };
            body.Child=listing;
            listing.Margin=M(-8,-4,-5,0);
        }

        UIElement Empty(string key)
        {
            bool fresh=key.Length==0 && section==0;
            var layout=Rows(-1,0);
            layout.Margin=M(0,0,7,6);
            var center=Stack();
            center.HorizontalAlignment=HorizontalAlignment.Center;
            center.VerticalAlignment=VerticalAlignment.Center;
            Put(layout,Tile(center,White,16,Line));
            if (fresh)
            {
                var art=Put(center,new Preview(new List<Item>(),null,0,true));
                art.Width=292; art.Height=187;
                art.Margin=Gap(0,10);
            }
            else Put(center,Symbol(key.Length>0 ? "\uE721" : section==1 ? "\uE718" : "\uE81C",35,Accent)).Margin=Gap(0,22);
            string title=key.Length>0 ? "没有匹配的存档" : fresh ? "给现在的桌面存个档" :
                section==1 ? "还没有置顶的存档" : "还没有自动存档";
            var h=Put(center,Text(title,22,Ink,true));
            h.HorizontalAlignment=HorizontalAlignment.Center;
            var caption=Put(center,Para(key.Length>0 ? "换个关键词，或输入应用名称和文件路径。" :
                fresh ? "记住窗口、文件和它们的位置，下次一键回到这里。" :
                section==1 ? "点击存档卡片上的图钉，把常用的工作现场留在最前面。" :
                db.Prefs.Minutes==0 ? "在偏好设置中选择保存间隔，自动保留最近 8 次变化。" : "桌面布局发生变化时，会在下个保存间隔自动记录。",13.5));
            caption.Margin=Gap(10,24);
            caption.HorizontalAlignment=HorizontalAlignment.Center;
            Button action;
            if (key.Length>0) action=Btn("清空搜索",()=>search.Clear(),"Soft");
            else if (fresh) action=Btn("保存第一个现场",()=>Capture(null,false),"Primary","\uE74E");
            else if (section==1) action=Btn("查看全部存档",delegate { section=0; Home(); },"Soft");
            else action=Btn("偏好设置",Settings,"Soft","\uE713");
            Put(center,action).HorizontalAlignment=HorizontalAlignment.Center;
            action.Height=42;
            if (fresh)
            {
                var hints=Put(layout,Cols(-1,1,-1,1,-1),0,1);
                hints.Margin=Gap(24,4);
                string[] titles={"保存当前现场","打开存档库","撤销上次布局"};
                int[] keys={db.Prefs.SaveKey,db.Prefs.ShowKey,db.Prefs.UndoKey};
                for(int i=0;i<3;i++)
                {
                    if (i>0) Put(hints,new Border { Background=B(Line),Height=31 },2*i-1);
                    var group=Put(hints,Stack(),i*2);
                    group.HorizontalAlignment=HorizontalAlignment.Center;
                    Put(group,Text(titles[i],12,Sub)).HorizontalAlignment=HorizontalAlignment.Center;
                    var caps=Put(group,Stack(true));
                    caps.Margin=Gap(7);
                    foreach (string part in Options.KeyName(keys[i]).Split(new[]{" + "},StringSplitOptions.None))
                    {
                        var cap=Put(caps,Tile(Text(part,11.5,"#555E79",true),White,5,"#DCDDEB"));
                        cap.Padding=M(7,2,7,3); cap.Margin=M(2,0,2,0);
                    }
                }
            }
            return layout;
        }

        static string When(Save save)
        {
            var time=save.Local;
            var days=(DateTime.Today-time.Date).Days;
            return (days==0 ? "今天" : days==1 ? "昨天" : time.Year==DateTime.Now.Year ? time.ToString("MM 月 dd 日") : time.ToString("yyyy-MM-dd")) + "  "+time.ToString("HH:mm");
        }
        static UIElement ItemIcon(Item item,double size)
        {
            var app=Preview.AppIcon(item);
            if (app!=null) return new Image { Source=app, Width=size, Height=size };
            var b=Tile(Symbol(item.Kind=="url" || item.Kind=="browser" ? "\uE774" : item.Kind=="file" ? "\uE8A5" : "\uE8B7",size*.65,Accent),Soft,5);
            b.Height=size; b.Width=size;
            return b;
        }
        static void Hover(Border card)
        {
            card.Cursor=Cursors.Hand;
            card.MouseEnter+=delegate { card.BorderBrush=B("#B4ACF6"); };
            card.MouseLeave+=delegate { card.BorderBrush=B(Line); };
        }
        Border Card(Save save)
        {
            var stack=Stack();
            var card=Tile(stack,White,14,Line,12);
            card.Margin=M(8,5,8,12);
            Hover(card);
            card.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                if (!e.Handled) Edit(save.Copy(),false);
            };
            var top=Put(stack,new Grid { Height=132 });
            Put(top,new Preview(save.Items,save.Photo,save.Id.GetHashCode()));
            var pin=Put(top,IconBtn(save.Pin ? "\uE77A" : "\uE718",save.Pin ? "取消置顶" : "置顶",()=>Pin(save)));
            pin.HorizontalAlignment=HorizontalAlignment.Right; pin.VerticalAlignment=VerticalAlignment.Top;
            pin.Margin=new Thickness(9); pin.Width=31; pin.Height=31;
            pin.Background=B(save.Pin ? Accent : "#EEFFFFFF"); pin.Foreground=B(save.Pin ? White : "#454764");
            if (save.Auto) Put(top,Badge("自动",White,"#B5282947")).VerticalAlignment=VerticalAlignment.Top;
            if (save.Auto) ((Border)top.Children[top.Children.Count-1]).Margin=new Thickness(10);
            var details=Put(stack,Cols(-1,0));
            details.Margin=M(5,12,0,0);
            var name=Put(details,Text(save.Name,16,Ink,true));
            name.ToolTip=save.Name;
            var more=Put(details,IconBtn("\uE712","更多操作",null),1);
            more.Click += delegate { OpenMenu(more,CardMenu(save)); };
            card.ContextMenu=CardMenu(save);
            var hint=Put(stack,Text(string.IsNullOrWhiteSpace(save.Note) ? When(save)+"    ·    "+save.Items.Count+" 项" :
                save.Note.Replace("\r","").Replace("\n"," "),12.5,Sub));
            hint.ToolTip=When(save)+"    ·    "+save.Items.Count+" 项\n"+save.Note;
            hint.Margin=M(5,1,5,12);
            var foot=Put(stack,Cols(-1,0));
            foot.Margin=M(4,0,3,3);
            var icons=Put(foot,Stack(true));
            var groups=save.Items.GroupBy(i=>i.Name).ToList();
            foreach (var group in groups.Take(4))
            {
                var icon=Put(icons,Tile(ItemIcon(group.First(),21),White,4));
                icon.Margin=M(0,0,8,0); icon.ToolTip=group.Key+"  ×  "+group.Count();
            }
            if (groups.Count>4) Put(icons,Text("+"+(groups.Count-4),12,Sub));
            var start=Put(foot,Btn("恢复",()=>StartRestore(save.Items,db.Prefs.MinimizeOthers,false),"Soft","\uE768","恢复全部内容"),1);
            start.Height=34; start.Padding=M(13,0,13,0);
            return card;
        }
        ContextMenu CardMenu(Save save)
        {
            var menu=Popup();
            Menu(menu,"查看与编辑",()=>Edit(save.Copy(),false),"\uE70F");
            Menu(menu,"仅恢复已打开的窗口",()=>StartRestore(save.Items,false,true),"\uE8A7");
            if (!save.Auto) Menu(menu,"创建桌面快捷方式",()=>MakeShortcut(save),"\uE8A7");
            Menu(menu,"用当前桌面更新",()=>Capture(save,false),"\uE72C");
            Menu(menu,save.Pin ? "取消置顶" : "置顶",()=>Pin(save),"\uE718");
            Menu(menu,"复制为新存档",delegate
            {
                var copy=save.Copy();
                copy.Id=Guid.NewGuid().ToString("N"); copy.Auto=false; copy.Pin=false;
                copy.Name=copy.Name+" · 副本"; copy.Time=DateTime.UtcNow.Ticks; db.Put(copy); section=0; query=""; Home();
                Notify("已创建副本");
            },"\uE8C8");
            menu.Items.Add(new Separator());
            Menu(menu,"删除存档",()=>Delete(save),"\uE74D").Foreground=B(Red);
            return menu;
        }
        void MakeShortcut(Save save)
        {
            string title=string.Concat(save.Name.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
            if (title.Length>64) title=title.Substring(0,64);
            var choose=new Microsoft.Win32.SaveFileDialog { Title="保存恢复快捷方式",DefaultExt=".lnk",
                AddExtension=true,Filter="Windows 快捷方式|*.lnk",FileName="TrayRecall - "+title+".lnk",
                InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                DereferenceLinks=false,OverwritePrompt=true };
            if (choose.ShowDialog(this)!=true) return;
            WriteLink(choose.FileName,save);
            Notify("已创建快捷方式，双击即可恢复这份存档。");
        }
        internal static void WriteLink(string file,Save save)
        {
            if (!Storage.IsId(save.Id) || !string.Equals(Path.GetExtension(file),".lnk",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择 .lnk 快捷方式");
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link=null;
            try
            {
                link=shell.CreateShortcut(file);
                link.TargetPath=Browser.Exe;
                link.Arguments="--restore "+save.Id;
                link.WorkingDirectory=Path.GetDirectoryName(Browser.Exe);
                link.IconLocation=Browser.Exe+",0";
                link.Description="恢复工作现场 · "+save.Name;
                link.Save();
            }
            finally
            {
                if (link!=null) System.Runtime.InteropServices.Marshal.ReleaseComObject(link);
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            }
        }
        void Pin(Save save)
        {
            var copy=save.Copy();
            copy.Pin=!save.Pin;
            if (copy.Auto && copy.Pin) copy.Auto=false;
            db.Put(copy);
            Home();
        }
        void Delete(Save save)
        {
            Dialog("删除「"+save.Name+"」？",Para("将移除这份存档和附带的预览图，原来的文件和程序都会保留。"),"删除",delegate
            {
                db.Remove(save); Home();
                Notify("存档已删除",false,delegate { db.Put(save); Home(); },"撤销");
                return true;
            },true);
        }
    }
}

