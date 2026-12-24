using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ComputerUse
{
    // View, edit, delete and clear the user's persistent preferences. Uses the
    // same UserMemory store that planning context reads from.
    internal sealed class MemoryWindow : Window
    {
        sealed class Row
        {
            internal MemoryEntry Entry;
            public override string ToString()
            {
                string scope = Entry.Scope.Length > 0 ? "（" + Entry.Scope + "）" : "";
                return "[" + Entry.Id + "] " + UserMemory.KindLabel(Entry.Kind) + " · " + Entry.Text + scope;
            }
        }

        readonly UserMemory memory;
        readonly ListBox list = new ListBox();
        readonly TextBox editor = new TextBox();
        readonly TextBlock status = new TextBlock();
        bool loading;

        internal MemoryWindow(UserMemory memory)
        {
            this.memory = memory ?? new UserMemory();
            Title = "记忆与偏好";
            Width = 580; Height = 480; MinWidth = 460; MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Dialogs.Style(this);
            var root = new DockPanel { Margin = new Thickness(16) };
            var header = new TextBlock
            {
                Text = "长期偏好与习惯只保存在本机；新任务按需参考，用户最新指令优先。可在此查看、修改、删除或清空。",
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 10)
            };
            DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
            AddButton(buttons, "新增", delegate { AddFromEditor(); });
            AddButton(buttons, "更新所选", delegate { UpdateSelected(); });
            AddButton(buttons, "删除所选", delegate { DeleteSelected(); });
            AddButton(buttons, "清空全部", delegate { ClearAll(); });
            AddButton(buttons, "关闭", delegate { Close(); });

            status.TextWrapping = TextWrapping.Wrap; status.Foreground = Brushes.DimGray; status.Margin = new Thickness(0, 6, 0, 0);
            DockPanel.SetDock(status, Dock.Bottom); root.Children.Add(status);

            var editorBox = new Border
            {
                CornerRadius = new CornerRadius(10), Background = Brushes.White, BorderBrush = Brushes.Gainsboro,
                BorderThickness = new Thickness(1), Padding = new Thickness(8), Margin = new Thickness(0, 10, 0, 0)
            };
            DockPanel.SetDock(editorBox, Dock.Bottom); root.Children.Add(editorBox);
            editor.AcceptsReturn = true; editor.TextWrapping = TextWrapping.Wrap; editor.MaxLength = UserMemory.MaxTextLength;
            editor.Height = 66; editor.BorderThickness = new Thickness(0); editor.Background = Brushes.Transparent;
            editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; editor.FontSize = 13.5;
            editorBox.Child = editor;

            list.BorderBrush = Brushes.Gainsboro; list.BorderThickness = new Thickness(1); list.Background = Brushes.White;
            list.FontSize = 13.5;
            list.SelectionChanged += delegate
            {
                if (loading) return;
                var row = list.SelectedItem as Row;
                if (row != null) editor.Text = row.Entry.Text;
            };
            root.Children.Add(list);
            Content = root;
            Loaded += delegate { Reload(); };
        }

        static void AddButton(Panel parent, string text, Action action)
        {
            var button = new Button { Content = text, MinWidth = 68, Margin = new Thickness(6, 0, 0, 0) };
            if (text == "关闭") button.IsCancel = true;
            button.Click += delegate { action(); };
            parent.Children.Add(button);
        }

        internal void Reload()
        {
            loading = true;
            list.Items.Clear();
            foreach (MemoryEntry entry in memory.List()) list.Items.Add(new Row { Entry = entry });
            loading = false;
            status.Text = list.Items.Count == 0 ? "当前还没有保存任何长期记忆。" : "共 " + list.Items.Count + " 条记忆；选中一条可在下方修改。";
        }

        internal int CountShown { get { return list.Items.Count; } }
        internal string StatusText { get { return status.Text; } }
        internal string EditorText { get { return editor.Text; } set { editor.Text = value ?? ""; } }
        internal void SelectIndex(int index) { list.SelectedIndex = index; }

        internal bool AddFromEditor()
        {
            string text = editor.Text.Trim();
            if (text.Length == 0) { status.Text = "请先输入要记住的内容。"; return false; }
            try
            {
                bool replaced;
                var entry = memory.Add(text, "preference", "", false, out replaced);
                editor.Text = "";
                Reload();
                status.Text = (replaced ? "已更新记忆 [" : "已新增记忆 [") + entry.Id + "]：" + entry.Text;
                return true;
            }
            catch (Exception error) { status.Text = error.Message; return false; }
        }

        internal bool UpdateSelected()
        {
            var row = list.SelectedItem as Row;
            if (row == null) { status.Text = "请先在列表中选择要修改的记忆。"; return false; }
            string text = editor.Text.Trim();
            if (text.Length == 0) { status.Text = "内容不能为空。"; return false; }
            try
            {
                if (!memory.Update(row.Entry.Id, text)) { status.Text = "该记忆已不存在，请刷新。"; Reload(); return false; }
                Reload();
                status.Text = "已更新记忆 [" + row.Entry.Id + "]：" + text;
                return true;
            }
            catch (Exception error) { status.Text = error.Message; return false; }
        }

        internal bool DeleteSelected()
        {
            var row = list.SelectedItem as Row;
            if (row == null) { status.Text = "请先选择要删除的记忆。"; return false; }
            try
            {
                bool removed = memory.Remove(row.Entry.Id);
                editor.Text = "";
                Reload();
                status.Text = removed ? "已删除记忆 [" + row.Entry.Id + "]。" : "该记忆已不存在。";
                return removed;
            }
            catch (Exception error) { status.Text = error.Message; return false; }
        }

        internal int ClearAll()
        {
            try
            {
                int count = memory.Clear();
                editor.Text = "";
                Reload();
                status.Text = count > 0 ? "已清空 " + count + " 条记忆。" : "当前没有长期记忆。";
                return count;
            }
            catch (Exception error) { status.Text = error.Message; return 0; }
        }
    }
}
