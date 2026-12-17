using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TrayRecall
{
    internal partial class Main
    {
        bool doingAuto;
        TextBlock Progress(string title,bool canStop)
        {
            var column=Stack();
            column.VerticalAlignment=VerticalAlignment.Center;
            column.HorizontalAlignment=HorizontalAlignment.Center;
            column.MaxWidth=530;
            Put(column,AppLogo(55));
            var head=Put(column,Text(title,22,Ink,true));
            head.Margin=Gap(18,12);
            head.HorizontalAlignment=HorizontalAlignment.Center;
            var line=Put(column,Text("正在检测窗口…",13,Sub));
            line.HorizontalAlignment=HorizontalAlignment.Center;
            var spinner=Put(column,new ProgressBar { IsIndeterminate=true,Height=4,Width=235,
                Foreground=B(Accent),Background=B("#E7E5F7"),BorderThickness=new Thickness(0) });
            spinner.Margin=Gap(27);
            if (canStop)
            {
                var stop=Put(column,Btn("停止",delegate { if (cancel!=null) cancel.Cancel(); },"Outline"));
                stop.Margin=Gap(22);
                stop.HorizontalAlignment=HorizontalAlignment.Center;
            }
            Switch("busy",column);
            return line;
        }

        internal async void Capture(Save old,bool quick)
        {
            if (!AllowNavigate()) return;
            busy=true;
            bool wasVisible=IsVisible;
            var snapshot=new Save { Name=DateTime.Now.ToString("MM 月 dd 日  HH:mm") };
            try
            {
                var entries=Desktop.Scan(db.Prefs.IncludeMinimized).Where(db.Prefs.Includes).ToList();
                if (!quick || wasVisible) { Progress("正在记录工作现场",false); Reveal(); }
                snapshot.Items=await Desktop.Enrich(entries,true);
                if (db.Prefs.CaptureBrowser) await Browser.Attach(snapshot.Items);
                if (old!=null)
                {
                    snapshot.Name=old.Name; snapshot.Note=old.Note; snapshot.Pin=old.Pin; snapshot.Id=old.Id;
                    snapshot.Items.AddRange(old.Items.Where(i=>i.Box==null));
                }
                if (quick)
                {
                    if (snapshot.Items.Count==0) { Home(); Report("当前没有可保存的窗口。"); return; }
                    db.Put(snapshot); section=0; query=""; Home();
                    string message="已保存 "+snapshot.Items.Count+" 个窗口";
                    if (wasVisible) Notify(message); else Balloon("TrayRecall",message,false);
                    return;
                }
                Edit(snapshot,old==null,old!=null);
                if (db.Prefs.CaptureBrowser && snapshot.Items.Any(i=>i.Kind=="browser" && i.Tabs.Count==0))
                    Notify("部分浏览器窗口没有可用标签，已仅记录布局。可从条目菜单补充网址。",true);
            }
            catch (Exception ex) { Home(); Report("保存失败  "+ex.Message); }
            finally { busy=false; }
        }

        internal async Task Automatic()
        {
            if (busy || doingAuto || db.Prefs.Minutes<=0 || (IsVisible && view=="edit")) return;
            doingAuto=true;
            try
            {
                var entries=Desktop.Scan(db.Prefs.IncludeMinimized).Where(db.Prefs.Includes).ToList();
                if (entries.Count==0) return;
                var save=new Save { Name="自动存档  "+DateTime.Now.ToString("MM-dd  HH:mm"),Auto=true };
                save.Items=await Desktop.Enrich(entries,true);
                if (busy || db.Prefs.Minutes<=0 || save.SameLayout(db.All.FirstOrDefault(s=>s.Auto))) return;
                db.Put(save);
                if (view=="home" && closeDialog==null && !search.IsKeyboardFocused) Home();
            }
            catch (Exception ex) { Report("自动存档失败  "+ex.Message); }
            finally { doingAuto=false; }
        }

        internal async void StartRestore(List<Item> entries,bool minimize,bool existingOnly)
        {
            if (!AllowNavigate() || entries.Count==0) return;
            busy=true;
            cancel=new CancellationTokenSource();
            try
            {
                var line=Progress("正在恢复桌面",true);
                Reveal();
                var outcome=await Restore.Apply(entries,minimize,existingOnly,cancel.Token,s=>line.Text=s,db.Prefs.CaptureBrowser);
                lastReport=outcome;
                undo=outcome.Undo.Count==0 ? null : outcome.Undo;
                if (outcome.Done==outcome.Rows.Count && !outcome.Cancelled)
                {
                    Hide();
                    Home();
                    string key=undo==null || db.Prefs.UndoKey==0 ? "" : "  ·  "+Options.KeyName(db.Prefs.UndoKey)+" 撤销布局";
                    Balloon("TrayRecall",outcome.Summary+key,false);
                }
                else { ReportPage(outcome); Reveal(); }
            }
            catch (Exception ex) { Home(); Reveal(); Report("恢复中断  "+ex.Message); }
            finally { cancel.Dispose(); cancel=null; busy=false; }
        }

        internal async void UndoLast()
        {
            if (!AllowNavigate()) return;
            if (undo==null) { Report("还没有可撤销的布局"); return; }
            busy=true;
            int total=undo.Count;
            try
            {
                Progress("正在撤销布局",false);
                int count=await Restore.Undo(undo);
                undo=null;
                Home();
                string message="已还原 "+count+" / "+total+" 个窗口的位置，保留新打开的内容。";
                if (count==total) { Hide(); Balloon("TrayRecall",message,false); }
                else { Reveal(); Notify(message,true); }
            }
            catch (Exception ex) { Home(); Report("撤销失败  "+ex.Message); }
            finally { busy=false; }
        }

        internal void ReportPage(Outcome data)
        {
            var body=Rows(0,0,-1,0);
            body.Margin=M(34,46,34,22);
            Put(body,Header("恢复结果",Home));
            var summary=Put(body,Tile(Text(data.Summary,16,data.Done==data.Rows.Count ? Green : Ink,true),White,12,Line,18),0,1);
            summary.Margin=Gap(0,12);
            var rows=Stack();
            Put(body,Tile(Scroll(rows),White,12,Line,12),0,2);
            foreach (var entry in data.Rows.OrderBy(r=>r.Success))
            {
                var row=Put(rows,Cols(42,-48,-52));
                row.Margin=M(4,10,6,10);
                Put(row,ItemIcon(entry.Entry,24));
                var caption=Put(row,Text(entry.Entry.Caption,13.5,Ink,true),1);
                caption.ToolTip=entry.Entry.Info;
                Put(row,Para(entry.Message,13,entry.Success ? Green : Red),2).Margin=M(20,0,0,0);
            }
            var foot=Put(body,Cols(-1,0,0),0,3);
            foot.Margin=Gap(18);
            Put(foot,Text("撤销只调整原来窗口的位置和状态，保留新打开的内容。",12.5,Sub));
            var button=Put(foot,Btn("撤销布局",UndoLast,"Outline","\uE7A7"),1);
            button.IsEnabled=undo!=null; button.Margin=M(10,0,10,0);
            Put(foot,Btn("完成",Home,"Primary"),2);
            Switch("report",body);
        }
    }
}

