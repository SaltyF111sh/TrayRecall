using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace TrayRecall
{
    internal partial class Main : Window
    {
        internal const string Ink = "#20233B", Sub = "#686F87", Weak = "#838AA0", Line = "#E3E6F0", White = "#FFFFFF",
            Bg = "#F5F6FB", Accent = "#5C50D8", Soft = "#EFEDFF", Green = "#118367", Red = "#C03F55";
        static readonly FontFamily Font = new FontFamily("Segoe UI, Microsoft YaHei UI, Microsoft YaHei");
        static readonly FontFamily Symbols = new FontFamily("Segoe MDL2 Assets");
        static readonly Dictionary<string, Brush> BrushesByName = new Dictionary<string, Brush>();
        internal static Brush B(string color)
        {
            Brush brush;
            if (!BrushesByName.TryGetValue(color, out brush))
            {
                brush = (Brush)new BrushConverter().ConvertFromString(color);
                brush.Freeze();
                BrushesByName.Add(color, brush);
            }
            return brush;
        }
        internal static void LoadTheme()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Styles.xaml"))
                Application.Current.Resources = (ResourceDictionary)XamlReader.Load(stream);
        }

        static Thickness M(double x, double y, double r, double b) { return new Thickness(x, y, r, b); }
        static Thickness Gap(double top, double bottom = 0) { return M(0, top, 0, bottom); }
        static T Put<T>(Panel panel, T child, int col = 0, int row = 0) where T : UIElement
        {
            if (col != 0) Grid.SetColumn(child, col);
            if (row != 0) Grid.SetRow(child, row);
            panel.Children.Add(child);
            return child;
        }
        static GridLength Unit(double val) { return val == 0 ? GridLength.Auto : val < 0 ? new GridLength(-val,GridUnitType.Star) : new GridLength(val); }
        static Grid Cols(params double[] widths)
        {
            var g = new Grid();
            foreach (double n in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = Unit(n) });
            return g;
        }
        static Grid Rows(params double[] heights)
        {
            var g = new Grid();
            foreach (double n in heights) g.RowDefinitions.Add(new RowDefinition { Height = Unit(n) });
            return g;
        }
        static StackPanel Stack(bool horizontal = false)
        {
            return new StackPanel { Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical };
        }
        static TextBlock Text(string value, double size = 13, string color = Ink, bool bold = false)
        {
            var t = new TextBlock { Text = value, FontSize = size, Foreground = B(color),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            return t;
        }
        static TextBlock Para(string value, double size = 13, string color = Sub)
        {
            var t = Text(value, size, color);
            t.TextWrapping = TextWrapping.Wrap;
            t.LineHeight = Math.Round(size * 1.65);
            return t;
        }
        static TextBlock Symbol(string glyph, double size = 16, string color = null)
        {
            var icon = new TextBlock { Text = glyph, FontFamily = Symbols, FontSize = size,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (color != null) icon.Foreground = B(color);
            return icon;
        }
        static Border Tile(UIElement child = null, string bg = White, double radius = 12, string line = null, double padding = 0)
        {
            return new Border { Child = child, Background = B(bg), CornerRadius = new CornerRadius(radius),
                Padding = new Thickness(padding), BorderBrush = line == null ? null : B(line), BorderThickness = new Thickness(line == null ? 0 : 1) };
        }
        static Button Btn(string label, Action click, string style = "Flat", string glyph = null, string hint = null)
        {
            var b = new Button { Style = (Style)Application.Current.Resources[style] };
            if (glyph == null) b.Content = label;
            else
            {
                var line = Stack(true);
                Put(line, Symbol(glyph, 15));
                if (!string.IsNullOrEmpty(label))
                    Put(line, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = M(8,0,0,0) });
                else { b.Width = 34; b.Height = 34; b.Padding = new Thickness(0); }
                b.Content = line;
            }
            if (hint != null) b.ToolTip = hint;
            AutomationProperties.SetName(b, string.IsNullOrEmpty(label) ? hint ?? "操作" : label);
            if (click != null) b.Click += delegate { click(); };
            return b;
        }
        static Button IconBtn(string glyph, string hint, Action click)
        {
            return Btn(null, click, "Flat", glyph, hint);
        }
        static CheckBox Check(string text, bool value)
        {
            return new CheckBox { Content = text, IsChecked = value, Padding = M(string.IsNullOrEmpty(text) ? 0 : 9,0,0,0),
                MinHeight = 24, VerticalAlignment = VerticalAlignment.Center };
        }
        static TextBox Field(string value, string label, int length = 128)
        {
            var box = new TextBox { Text = value, MaxLength = length, BorderThickness = new Thickness(1), MinHeight = 38 };
            AutomationProperties.SetName(box, label);
            return box;
        }
        static Grid Placeholder(TextBox field, string hint)
        {
            var g = new Grid();
            Put(g, field);
            var text = Put(g, Text(hint, 13, Weak));
            text.Margin = M(field.Padding.Left+3, 0, 9, 0);
            text.IsHitTestVisible = false;
            Action sync = () => text.Visibility = string.IsNullOrEmpty(field.Text) ? Visibility.Visible : Visibility.Hidden;
            field.TextChanged += delegate { sync(); };
            sync();
            return g;
        }
        static ScrollViewer Scroll(UIElement content)
        {
            return new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly,
                CanContentScroll = false, Focusable = false };
        }
        static Border Rule() { return new Border { Height = 1, Background = B(Line) }; }
        static Border Badge(string label, string fg = Accent, string bg = Soft)
        {
            var t = Tile(Text(label, 11.5, fg, true), bg, 5);
            t.Padding = M(8,3,8,3);
            t.HorizontalAlignment = HorizontalAlignment.Left;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }
        static MenuItem Menu(ItemsControl menu, string label, Action action, string glyph = null)
        {
            var item = new MenuItem { Header = label, FontFamily = Font, FontSize = 13, Foreground = B(Ink),
                Padding = M(9,6,16,6), MinHeight = 30 };
            if (glyph != null) item.Icon = Symbol(glyph, 14, Sub);
            if (action != null) item.Click += delegate { action(); };
            menu.Items.Add(item);
            return item;
        }
        static ContextMenu Popup()
        {
            return new ContextMenu { FontFamily = Font, Background = B(White), BorderBrush = B(Line),
                Padding = new Thickness(4), MinWidth = 170, HasDropShadow = true };
        }
        static void OpenMenu(Button anchor, ContextMenu menu)
        {
            menu.PlacementTarget = anchor;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        Border shade, toast;
        Action closeDialog;
        readonly DispatcherTimer dismiss = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        void Notify(string message, bool warn = false, Action follow = null, string label = null)
        {
            dismiss.Stop();
            var content = Cols(23,-1,0);
            Put(content, Symbol(warn ? "\uE7BA" : "\uE73E", 15, warn ? "#FFCA86" : "#68E6BF"));
            Put(content, Para(message, 13, White), 1).Margin = M(5,0,10,0);
            if (follow != null)
            {
                var b = Put(content, Btn(label, delegate { toast.Visibility = Visibility.Collapsed; follow(); }), 2);
                b.Foreground = B("#CFC9FF");
                b.Height = 28;
            }
            toast.Child = content;
            toast.Visibility = Visibility.Visible;
            dismiss.Start();
        }

        void Dialog(string title, UIElement body, string confirm, Func<bool> action, bool destructive = false, double width = 420)
        {
            var box = Rows(0,0,0);
            Put(box, Text(title, 19, Ink, true)).Margin = Gap(0,17);
            Put(box, body, 0, 1);
            var actions = Put(box, Stack(true), 0, 2);
            actions.HorizontalAlignment = HorizontalAlignment.Right;
            actions.Margin = Gap(22);
            var dialog = Tile(box, White, 15, null, 24);
            dialog.MaxWidth = width;
            dialog.VerticalAlignment = VerticalAlignment.Center;
            dialog.Margin = new Thickness(16);
            shade.Child = dialog;
            shade.Visibility = Visibility.Visible;
            page.IsEnabled = false;
            closeDialog = delegate
            {
                page.IsEnabled = true;
                shade.Visibility = Visibility.Collapsed;
                shade.Child = null;
                closeDialog = null;
            };
            var cancel = Put(actions, Btn("取消", delegate { closeDialog(); }));
            cancel.Margin = M(0,0,10,0);
            var yes = Put(actions, Btn(confirm, delegate
            {
                var close = closeDialog;
                if (action() && closeDialog == close) close();
            }, "Primary"));
            if (destructive) { yes.Background = B(Red); yes.BorderBrush = B(Red); }
            yes.IsDefault = !destructive;
            cancel.Focus();
        }

        static Image AppLogo(double size)
        {
            var bmp = new BitmapImage();
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("TrayRecall.png"))
            {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = stream;
                bmp.EndInit();
                bmp.Freeze();
            }
            return new Image { Width = size, Height = size, Source = bmp };
        }
    }
}

