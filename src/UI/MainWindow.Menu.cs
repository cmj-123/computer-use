using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Markup;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ComputerUse
{
    internal sealed partial class MainWindow
    {
        readonly List<WindowSurface> selected = new List<WindowSurface>();
        static MenuItem Add(ItemsControl parent, string title, Action run, bool enabled = true)
        {
            var item = new MenuItem { Header = title, IsEnabled = enabled, Icon = Symbol(title) };
            if (run != null) item.Click += delegate { run(); };
            parent.Items.Add(item);
            return item;
        }

        static string Symbol(string title)
        {
            if (title.StartsWith("当前")) return "\uE823";
            if (title.Contains("聆听")) return "\uE720";
            if (title.Contains("多行")) return "\uE70F";
            if (title.StartsWith("最近")) return "\uE8BD";
            if (title.StartsWith("任务队列")) return "\uE8FD";
            if (title.StartsWith("观察")) return "\uE7F4";
            if (title.StartsWith("操作窗口")) return "\uE8A7";
            if (title.StartsWith("独立指针")) return "\uE962";
            if (title.StartsWith("清除")) return "\uE75C";
            if (title.StartsWith("回到")) return "\uE74A";
            if (title.StartsWith("设置")) return "\uE713";
            if (title == "退出") return "\uE7E8";
            if (title.StartsWith("暂停")) return "\uE769";
            if (title.StartsWith("继续") || title.StartsWith("运行")) return "\uE768";
            if (title.StartsWith("停止")) return "\uE71A";
            if (title.StartsWith("清空") || title.StartsWith("移出")) return "\uE74D";
            if (title.StartsWith("模拟")) return "\uE73E";
            return "";
        }

        static string Short(string task)
        {
            task = task.Replace('\n',' ').Replace('\r',' ');
            return task.Length <= 32 ? task : task.Substring(0, 32) + "…";
        }

        void OpenMenu()
        {
            if (menu != null && menu.IsOpen) { menu.IsOpen = false; return; }
            menu = BuildMenu();
            var area = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
            var scale = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
            var bar = island.Body;
            var p = scale.Transform(bar.PointToScreen(new Point()));
            double below = area.Bottom * scale.M22 - p.Y - bar.ActualHeight;
            if (island.Status.Visibility == Visibility.Visible) below -= 32;
            double above = p.Y - area.Top * scale.M22;
            bool up = below < (queue.Running ? 478 : 382) && above > below;
            menu.MaxHeight = Math.Max(78, Math.Min(480, (up ? above : below) - 10));
            menu.PlacementTarget = bar;
            menu.Placement = up ? PlacementMode.Top : PlacementMode.Bottom;
            menu.HorizontalOffset = bar.ActualWidth - 239;
            menu.VerticalOffset = up ? 7 : island.Status.Visibility == Visibility.Visible ? 30 : -3;
            menu.IsOpen = true;
        }

        internal ContextMenu BuildMenu()
        {
            ContextMenu menu;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Menu.xaml"))
                menu = (ContextMenu)XamlReader.Load(stream);
            if (queue.Running)
            {
                var current = Add(menu, "当前 · " + Short(queue.Active), null, false);
                current.ToolTip = Tip(queue.Active);
                ToolTipService.SetShowOnDisabled(current, true);
                if (phase != Phase.Asking) Add(menu, phase == Phase.Paused ? "继续当前任务" : "暂停当前任务", PauseResume);
                if (agent != null && agent.WaitingForChange) Add(menu,"立即重新查看",agent.Recheck);
                Add(menu, "停止并清空队列", StopAll);
                if (previewMode) Add(menu, "模拟完成", delegate { FinishPreview(true); });
                menu.Items.Add(new Separator());
            }
            Add(menu, Listening ? "关闭连续聆听" : "开启连续聆听", ToggleVoice);
            Add(menu, "多行文字输入…", delegate
            {
                if (!settings.Independent && queue.Running && phase != Phase.Paused) PauseResume();
                new PromptWindow(text => { if (phase == Phase.Asking && queue.Running) Reply(text); else if(!TryAmend(text)) Submit(text, false); }) { Owner = this }.Show();
            });
            if (feedback.Length > 0 && !queue.Running) Add(menu, "最近反馈…", ShowFeedback);
            var tasks = Add(menu, "任务队列  (" + queue.Count + ")", null, queue.Count > 0);
            if (queue.Count > 0)
            {
                if (!queue.Running) Add(tasks, "运行下一条", delegate { if (queue.Next()) RunQueue(); });
                for (int i = 0; i < queue.Count; i++)
                {
                    int index = i;
                    string task = queue[i];
                    var entry = Add(tasks, (index + 1) + "   " + Short(task), null);
                    entry.ToolTip = Tip(task);
                    Add(entry, "移出队列", delegate {
                        if (index < queue.Count && queue[index] == task) queue.Remove(index);
                        Refresh();
                    });
                }
                Add(tasks, "清空等待任务", delegate { queue.Clear(); Refresh(); });
            }
            menu.Items.Add(new Separator());
            if (settings.Independent)
            {
                var targets = Add(menu,WindowMenuTitle,null,!previewMode && !queue.Running);
                targets.ToolTip = Tip("按任务中的应用名和窗口标题自动识别，未匹配时观察桌面。也可手动限定最多 4 个窗口。独立指针不会移动系统鼠标。");
                Add(targets,"正在读取窗口…",null,false);
                targets.SubmenuOpened += delegate(object sender, RoutedEventArgs args) {
                    if (Object.ReferenceEquals(args.OriginalSource,targets)) PopulateWindows(targets);
                };
            }
            else AddMonitors(menu);
            Add(menu, "清除屏幕标注", delegate { overlay.ClearMark(); }, !previewMode && overlay.IsVisible);
            Add(menu, "回到顶部居中", PositionWindow);
            Add(menu, "记忆与偏好…", delegate {
                if (Listening) StopVoice();
                new MemoryWindow(preferences) { Owner = this }.ShowDialog();
            }, !queue.Running);
            Add(menu, "设置…", delegate {
                if (Listening) StopVoice();
                agent.Forget();
                var oldMode = settings.ControlMode;
                new SettingsWindow(settings) { Owner = this }.ShowDialog();
                if (oldMode != settings.ControlMode)
                {
                    ConfigureInputMode();
                    selected.Clear();
                    UpdateSource();
                }
                speaker.Enabled = settings.SpeechEnabled;
            }, !previewMode && !queue.Running);
            Add(menu, "退出", Close);
            return menu;
        }

        string ScopeLabel { get { return settings.Display.Length==0 ? "自动识别应用" : "指定屏幕"; } }
        string WindowMenuTitle { get { return "操作窗口" + (selected.Count > 0 ? "  ·  " + selected.Count + " 个" : "  ·  "+ScopeLabel); } }

        void AddMonitors(ItemsControl parent)
        {
            var monitors = Add(parent,"观察屏幕",null,!queue.Running);
            SelectScreen(monitors,"整个桌面","");
            int number = 0;
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
                SelectScreen(monitors, (screen.Primary ? "主屏 " : "屏幕 ") + (++number) + "    " +
                    screen.Bounds.Width + " × " + screen.Bounds.Height,screen.DeviceName);
        }

        void PopulateWindows(MenuItem parent)
        {
            parent.Items.Clear();
            var clear = Add(parent,"自动识别应用",delegate {
                if (queue.Running) return;
                selected.Clear(); settings.Display=""; UpdateSource();
            });
            clear.IsChecked = selected.Count == 0 && settings.Display.Length==0;
            AddMonitors(parent);
            parent.Items.Add(new Separator());
            Add(parent,"选择窗口  ·  最多 4 个",null,false);
            var windows = WindowSurface.Visible(Win32.VirtualScreen,true);
            foreach (var current in selected)
                if (!windows.Exists(w => w.Root == current.Root && w.Pid == current.Pid)) windows.Add(current);
            foreach (var entry in windows)
            {
                var item = Add(parent,Short(entry.Title),null);
                item.Tag = entry;
                item.ToolTip = Tip(entry.Title);
                item.StaysOpenOnClick = true;
                item.Click += delegate { ToggleWindow(entry); RefreshWindows(parent); };
            }
            RefreshWindows(parent);
        }

        void RefreshWindows(MenuItem parent)
        {
            parent.Header = WindowMenuTitle;
            ((MenuItem)parent.Items[0]).IsChecked = selected.Count == 0;
            foreach (object child in parent.Items)
            {
                var item = child as MenuItem;
                if (item == null || item.Tag == null) continue;
                var entry = (WindowSurface)item.Tag;
                int index = selected.FindIndex(x => x.Root == entry.Root && x.Pid == entry.Pid);
                item.IsChecked = index >= 0;
                item.Header = (index >= 0 ? (index+1) + "   " : "") + Short(entry.Title);
                item.IsEnabled = !queue.Running && (item.IsChecked || selected.Count < 4);
            }
        }

        internal void ToggleWindow(WindowSurface entry)
        {
            if (queue.Running || previewMode || !settings.Independent) return;
            int index = selected.FindIndex(x => x.Root == entry.Root && x.Pid == entry.Pid);
            if (index >= 0) selected.RemoveAt(index);
            else if (selected.Count < 4 && WindowSurface.Owner(entry.Root) == entry.Pid && WindowSurface.Available(entry.Root))
            {
                IntPtr pane = WindowSurface.DocumentPane(entry.Root);
                selected.Add(new WindowSurface(pane == IntPtr.Zero ? entry.Root : pane));
            }
            UpdateSource();
        }

        void UpdateSource()
        {
            if (previewMode) return;
            agent.Forget();
            overlay.ClearMark();
            if (selected.Count > 0) agent.View = new WindowSource(settings,selected.ToArray());
            else agent.View = new DesktopSource(settings);
            SetState(selected.Count > 0 ? "独立指针 · 仅查看 " + selected.Count + " 个窗口" :
                (settings.Independent ? "独立指针 · "+ScopeLabel : "跟随屏幕"),Phase.Idle);
        }

        internal static ToolTip Tip(string text)
        {
            var content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 330, MaxHeight = 224,
                Foreground = Brushes.White, FontSize = 12.5 };
            var border = new Border { Background = new SolidColorBrush(Color.FromRgb(39,46,56)), CornerRadius = new CornerRadius(10),
                Child = content, Padding = new Thickness(11,7,11,7) };
            return new ToolTip { Content = border, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Padding = new Thickness(0), HasDropShadow = false, Placement = PlacementMode.Bottom };
        }

        void SelectScreen(MenuItem parent, string title, string device)
        {
            var item = Add(parent, title, delegate {
                if (queue.Running) return;
                settings.Display = device;
                if (selected.Count > 0 || agent.View is WindowSource) { selected.Clear(); UpdateSource(); }
                if (overlay != null) overlay.ClearMark();
                SetState(title, Phase.Idle);
            });
            item.IsChecked = selected.Count == 0 && settings.Display == device;
        }
    }
}
