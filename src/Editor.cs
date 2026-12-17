using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace TrayRecall
{
    internal partial class Main
    {
        Save draft;
        bool creating, dirty, updating;
        TextBox saveName, note;
        CheckBox pinDraft, photoOption, hideOthers, onlyOpen;
        Border preview;
        StackPanel entryList;
        ScrollViewer entryScroller;
        TextBlock selection;
        Button commit, restoreSelection, selectAll;
        string savedPhoto;
        static Grid Header(string title,Action back)
        {
            var row=Cols(0,-1,0);
            row.Margin=M(0,0,0,21);
            var button=Put(row,IconBtn("\uE72B","返回存档库  Esc",back));
            button.Margin=M(0,0,10,0);
            Put(row,Text(title,23,Ink,true),1);
            return row;
        }
        bool Changed()
        {
            return draft!=null && (dirty || (creating && (saveName.Text!=draft.Name || note.Text.Length>0)) ||
                pinDraft.IsChecked!=draft.Pin || saveName.Text!=draft.Name || note.Text!=draft.Note ||
                savedPhoto!=draft.Photo || (creating && draft.Items.Any(i=>!i.Selected)));
        }

        internal void Edit(Save model,bool isNew,bool replacing=false)
        {
            draft=model; creating=isNew; updating=replacing; dirty=replacing;
            savedPhoto=model.Photo;
            var screen=Rows(0,-1,0);
            screen.Margin=M(28,43,28,20);
            var header=Put(screen,Header(replacing ? "更新工作现场" : creating ? "保存工作现场" : "存档详情",Back));
            var actions=Put(header,Stack(true),2);
            if (!creating && !updating)
            {
                Put(actions,Btn("更新为当前桌面",delegate
                {
                    if (Changed()) { Notify("请先保存修改，再更新桌面。",true); return; }
                    Capture(model,false);
                },"Outline","\uE72C")).Margin=M(0,0,9,0);
                Put(actions,IconBtn("\uE74D","删除存档",()=>Delete(model)));
            }
            else Put(actions,Badge(When(model),Sub,"#E9EBF5"));
            var columns=Put(screen,Cols(-38,18,-62),0,1);
            var info=Stack();
            Put(columns,Tile(Scroll(info),White,14,Line,18));
            preview=Put(info,Tile(null,Bg,9));
            preview.Height=155;
            Put(info,Text("存档名称",13,Ink,true)).Margin=Gap(17,7);
            saveName=Field(model.Name,"存档名称",70);
            Put(info,Placeholder(saveName,"起个名字，方便下次找到"));
            Put(info,Text("备注",13,Ink,true)).Margin=Gap(15,7);
            note=Field(model.Note,"备注",900);
            note.Height=72; note.TextWrapping=TextWrapping.Wrap; note.AcceptsReturn=true;
            note.VerticalContentAlignment=VerticalAlignment.Top;
            note.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            Put(info,Placeholder(note,"做到哪了？下一步做什么？"));
            pinDraft=Put(info,Check("置顶这份存档",model.Pin));
            pinDraft.Margin=Gap(15,7);
            photoOption=Put(info,Check(model.Photo==null ? "附加当前整屏截图" : "保留整屏截图",model.Photo!=null));
            photoOption.ToolTip="包括所有显示器和未勾选的窗口。仅保存在本机。";
            photoOption.Click += async delegate { await TogglePhoto(); };
            if (!creating && !updating && model.Photo==null) photoOption.Visibility=Visibility.Collapsed;
            var hint=Put(info,Para(creating || updating ? "默认使用布局示意图。截图会包含所有屏幕上的可见内容。" : "保存修改会保留全部条目。可从右侧菜单移除或修改单项。",12,Sub));
            hint.Margin=Gap(8);
            var list=Rows(0,0,-1,0);
            var right=Put(columns,Tile(list,White,14,Line,15),2);
            right.AllowDrop=true;
            right.PreviewDragOver+=delegate(object sender,DragEventArgs e)
            {
                e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled=true;
            };
            right.Drop+=delegate(object sender,DragEventArgs e)
            {
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files!=null) AddPaths(files);
            };
            var top=Put(list,Cols(-1,0,0));
            selection=Put(top,Text("选择内容",15,Ink,true));
            selectAll=Put(top,Btn("全选",delegate
            {
                bool all=draft.Items.All(i=>i.Selected);
                foreach (var item in draft.Items) item.Selected=!all;
                RenderEntries();
            }),1);
            var append=Put(top,Btn("添加",null,"Soft","\uE710"),2);
            append.Click+=delegate
            {
                var menu=Popup();
                Menu(menu,"文件或程序",()=>BrowseFiles(null),"\uE8A5");
                Menu(menu,"文件夹",()=>BrowseFolder(null),"\uE8B7");
                Menu(menu,"网页链接",()=>EditUrls(null),"\uE774");
                OpenMenu(append,menu);
            };
            Put(list,Rule(),0,1).Margin=Gap(12,4);
            entryList=Stack();
            entryScroller=Put(list,Scroll(entryList),0,2);
            Put(list,Para(creating || updating ? "只保存勾选项。可拖入文件、文件夹，或点「⋯」指定路径。" :
                "勾选要恢复的内容。取消勾选只影响本次恢复。",12),0,3).Margin=Gap(10);
            var footer=Put(screen,Cols(-1,0,0),0,2);
            footer.Margin=Gap(18);
            if (creating || updating)
            {
                Put(footer,Text("Ctrl + S  保存     ·     Esc  返回",12,Sub));
                Put(footer,Btn("取消",Back),1).Margin=M(0,0,12,0);
                commit=Put(footer,Btn(updating ? "确认更新" : "保存现场",Commit,"Primary","\uE74E"),2);
                restoreSelection=null;
            }
            else
            {
                var toggles=Put(footer,Stack(true));
                onlyOpen=Put(toggles,Check("仅已打开的窗口",false));
                onlyOpen.ToolTip="只重新排列当前窗口，跳过未打开的文件和程序";
                hideOthers=Put(toggles,Check("收起其他窗口",db.Prefs.MinimizeOthers));
                hideOthers.ToolTip="只最小化没有被选中的其他窗口";
                hideOthers.Margin=M(17,0,0,0);
                commit=Put(footer,Btn("保存修改",Commit,"Outline"),1);
                commit.Margin=M(0,0,10,0);
                restoreSelection=Put(footer,Btn("恢复所选",RestoreSelection,"Primary","\uE768","Ctrl + Enter"),2);
            }
            Switch("edit",screen);
            RenderEntries();
            if (creating)
                Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate { saveName.Focus(); saveName.SelectAll(); }));
        }
        async Task TogglePhoto()
        {
            if (photoOption.IsChecked!=true) { draft.Photo=null; RefreshSelection(); return; }
            if (savedPhoto!=null) { draft.Photo=savedPhoto; RefreshSelection(); return; }
            busy=true;
            Hide();
            try
            {
                await Task.Delay(235);
                Desktop.DwmFlush();
                draft.Photo=await Task.Run(()=>Preview.Capture());
                dirty=true;
            }
            catch (Exception ex) { photoOption.IsChecked=false; Report("无法截图  "+ex.Message); }
            finally { busy=false; Reveal(); RefreshSelection(); }
        }
        void RefreshSelection()
        {
            int count=draft.Items.Count(i=>i.Selected);
            selection.Text=(creating || updating ? "保存内容" : "恢复内容")+"   "+count+" / "+draft.Items.Count;
            selectAll.Content=count==draft.Items.Count && count>0 ? "取消全选" : "全选";
            commit.IsEnabled=(creating || updating ? count : draft.Items.Count)>0;
            if (restoreSelection!=null) restoreSelection.IsEnabled=count>0;
            preview.Child=new Preview(draft.Items,draft.Photo,draft.Id.GetHashCode());
        }
        void RenderEntries()
        {
            double offset=entryScroller.VerticalOffset;
            var displays=draft.Items.Where(i=>i.Box!=null).Select(i=>i.Box.Display).Distinct().OrderBy(n=>n).ToList();
            entryList.Children.Clear();
            if (draft.Items.Count==0)
            {
                var empty=Put(entryList,Para("还没有可保存的窗口，点击「添加」选择文件、文件夹或网址。"));
                empty.Margin=Gap(35);
                empty.TextAlignment=TextAlignment.Center;
            }
            foreach (var item in draft.Items)
            {
                var row=Cols(30,37,-1,0,36);
                var outer=Put(entryList,Tile(row,White,8));
                outer.Padding=M(6,10,2,10);
                outer.Margin=Gap(1,1);
                outer.MouseEnter+=delegate { outer.Background=B("#F6F6FD"); };
                outer.MouseLeave+=delegate { outer.Background=B(White); };
                var choose=Put(row,Check("",item.Selected));
                System.Windows.Automation.AutomationProperties.SetName(choose,item.Caption);
                choose.Click+=delegate { item.Selected=choose.IsChecked==true; RefreshSelection(); };
                var icon=Put(row,Tile(ItemIcon(item,25),"Transparent",0),1);
                icon.HorizontalAlignment=HorizontalAlignment.Left;
                var labels=Put(row,Stack(),2);
                labels.Margin=M(2,0,5,0);
                Put(labels,Text(item.Caption,13.5,Ink,true)).ToolTip=item.Caption;
                var description=Put(labels,Text(item.Info,12,Sub));
                description.Margin=Gap(4);
                description.ToolTip=item.Tabs.Count>0 ? string.Join("\n",item.Tabs.Take(12)) : item.Info;
                var tag=item.Box==null ? "附加" : item.Box.State>=2 ? "最小化" : item.Box.State==1 ? "最大化" : "";
                if (item.Box!=null)
                {
                    var position=item.Box;
                    icon.ToolTip="窗口位置  "+position.X+", "+position.Y+"    尺寸  "+position.W+" × "+position.H;
                    if (displays.Count>1) tag=("屏 "+(displays.IndexOf(position.Display)+1)+"  "+tag).Trim();
                }
                if (tag!="") Put(row,Badge(tag,Sub,Bg),3);
                var more=Put(row,IconBtn("\uE712","编辑或移除",null),4);
                more.Click+=delegate { OpenMenu(more,EntryMenu(item)); };
                outer.ContextMenu=EntryMenu(item);
                labels.Cursor=Cursors.Hand;
                labels.MouseLeftButtonUp+=delegate { choose.IsChecked=!item.Selected; item.Selected=!item.Selected; RefreshSelection(); };
            }
            entryScroller.ScrollToVerticalOffset(offset);
            RefreshSelection();
        }
        ContextMenu EntryMenu(Item item)
        {
            var menu=Popup();
            if (item.Kind=="browser" || item.Kind=="url")
                Menu(menu,"编辑网址与标签页",()=>EditUrls(item),"\uE774");
            if (item.Kind!="url")
            {
                Menu(menu,"指定文件或程序",()=>BrowseFiles(item),"\uE8A5");
                Menu(menu,Desktop.IsEditor(item.Name) ? "指定项目目录" : "指定文件夹",()=>BrowseFolder(item),"\uE8B7");
            }
            if (item.Box!=null && (Desktop.CanStart(item.Exe) || item.Target.Length>0))
            {
                Menu(menu,"仅复用已打开的窗口",delegate
                {
                    item.LiveOnly=!item.LiveOnly; dirty=true; RenderEntries();
                },item.LiveOnly ? "\uE73E" : null);
            }
            Menu(menu,"从存档移除",delegate { draft.Items.Remove(item); dirty=true; RenderEntries(); },"\uE74D").Foreground=B(Red);
            return menu;
        }
        void BrowseFiles(Item entry)
        {
            var open=new OpenFileDialog { Title="选择文件或程序", Multiselect=entry==null, CheckFileExists=true, Filter="文件和程序|*.*" };
            if (open.ShowDialog(this)!=true) return;
            if (entry==null) AddPaths(open.FileNames);
            else AssignPath(open.FileName,entry);
        }
        void BrowseFolder(Item entry)
        {
            using (var picker=new Forms.FolderBrowserDialog { Description="选择一个文件夹", ShowNewFolderButton=false })
                if (picker.ShowDialog()==Forms.DialogResult.OK) AssignPath(picker.SelectedPath,entry);
        }
        void AddPaths(string[] paths)
        {
            foreach (var path in paths) AssignPath(path,null);
        }
        void AssignPath(string path,Item replace)
        {
            var v=new Item { Box=replace==null ? null : replace.Box };
            bool folder=Directory.Exists(path);
            if (!folder && !File.Exists(path)) { Notify("找不到指定文件",true); return; }
            if (folder)
            {
                v.Target=path;
                if (replace!=null && Desktop.IsEditor(replace.Name))
                {
                    v.Kind="workspace"; v.Exe=replace.Exe; v.Name=replace.Name;
                    v.ClassName=replace.ClassName;
                }
                else { v.Kind="folder"; v.Name="文件资源管理器"; v.ClassName="CabinetWClass"; }
                v.Title=new DirectoryInfo(path).Name;
            }
            else if (Desktop.CanStart(path))
            {
                v.Exe=path; v.Name=Path.GetFileNameWithoutExtension(path);
                v.Title=v.Name;
            }
            else if (Desktop.CanDocument(path))
            {
                v.Kind="file"; v.Target=path; v.Name="文档"; v.Title=Path.GetFileName(path);
                if (replace!=null && Desktop.IsReader(replace.Name) && Desktop.CanStart(replace.Exe))
                { v.Name=replace.Name; v.Exe=replace.Exe; v.ClassName=replace.ClassName; }
            }
            else { Notify("不支持该文件类型，可直接添加它的应用程序。",true); return; }
            if (replace==null) draft.Items.Add(v);
            else draft.Items[draft.Items.IndexOf(replace)]=v;
            dirty=true; RenderEntries();
            if (replace==null) entryScroller.ScrollToEnd();
        }
        void EditUrls(Item item)
        {
            var panel=Stack();
            bool browser=item!=null && item.Kind=="browser";
            Put(panel,Para(browser ? "每行一个 http 或 https 网址。留空可只保存浏览器布局。" : "每行一个 http 或 https 网址，恢复时使用默认浏览器。"));
            var box=Put(panel,Field(item==null ? "" : browser ? string.Join("\r\n",item.Tabs) : item.Target,"网址",250000));
            box.Height=176;
            box.AcceptsReturn=true; box.TextWrapping=TextWrapping.Wrap; box.VerticalContentAlignment=VerticalAlignment.Top;
            box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto; box.Margin=Gap(13);
            Dialog("网页链接",panel,"确认",delegate
            {
                var urls=box.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                    .Select(u=>u.Trim()).Where(u=>u.Length>0).ToList();
                if ((!browser && urls.Count==0) || urls.Any(u=>!Desktop.Web(u))) { Notify("请填写完整的 http 或 https 网址",true); return false; }
                if (browser) { item.Tabs=urls; item.ActiveTab=0; }
                else
                {
                    if (item!=null) draft.Items.Remove(item);
                    foreach (string url in urls)
                        draft.Items.Add(new Item { Kind="url",Name="网页",Title=new Uri(url).Host,Target=url });
                }
                dirty=true; RenderEntries(); return true;
            },false,510);
            box.Focus();
        }
        internal void Commit()
        {
            if (saveName.Text.Trim().Length==0) { Notify("先给存档起个名字",true); saveName.Focus(); return; }
            var final=draft.Copy();
            if (creating || updating) final.Items=draft.Items.Where(i=>i.Selected).ToList();
            if (final.Items.Count==0) { Notify("请至少保留一项",true); return; }
            final.Name=saveName.Text.Trim(); final.Note=note.Text.Trim(); final.Pin=pinDraft.IsChecked==true;
            final.Auto=false;
            if (creating || updating) final.Time=DateTime.UtcNow.Ticks;
            db.Put(final);
            query=""; section=0; Home();
            Notify("已保存「"+final.Name+"」  ·  "+final.Items.Count+" 项");
        }
        void RestoreSelection()
        {
            if (Changed()) { Notify("先保存修改，再恢复所选内容。",true); return; }
            var items=draft.Items.Where(i=>i.Selected).ToList();
            if (items.Count>0) StartRestore(items,hideOthers.IsChecked==true,onlyOpen.IsChecked==true);
        }
    }
}

