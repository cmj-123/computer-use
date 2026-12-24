using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ComputerUse
{
    internal sealed class PromptWindow : Window
    {
        readonly TextBox input;
        readonly Action<string> submit;

        public PromptWindow(Action<string> submit, string feedback = null)
        {
            this.submit = submit;
            bool reading = feedback != null;
            Title = reading ? "最近反馈" : "多行文字输入";
            Width = 400; Height = reading ? 290 : 218;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Dialogs.Style(this);
            ResizeMode = ResizeMode.NoResize;
            var panel = new DockPanel { Margin = new Thickness(15) };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(row, Dock.Bottom);
            panel.Children.Add(row);
            var cancel = new Button { Content = reading ? "关闭" : "取消", Width = 75, IsCancel = true };
            cancel.Click += delegate { Close(); };
            row.Children.Add(cancel);
            if (!reading)
            {
                var send = new Button { Content = "提交", Tag = "Primary", Width = 75, Margin = new Thickness(8,0,0,0) };
                send.Click += delegate { Submit(); };
                row.Children.Add(send);
            }
            input = new TextBox { Text = feedback ?? "", IsReadOnly = reading, AcceptsReturn = true, MaxLength = 4000,
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Brushes.Transparent,
                FocusVisualStyle = null, BorderThickness = new Thickness(0), FontSize = 14 };
            input.KeyDown += Input_KeyDown;
            panel.Children.Add(new Border { CornerRadius = new CornerRadius(12), Background = Brushes.White,
                Padding = new Thickness(10), BorderBrush = Brushes.Gainsboro, BorderThickness = new Thickness(1), Child = input });
            Content = panel;
            Loaded += delegate { input.Focus(); };
        }

        void Input_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); return; }
            if (!input.IsReadOnly && e.Key == Key.Enter && Keyboard.Modifiers != ModifierKeys.Shift)
            {
                e.Handled = true;
                Submit();
            }
        }

        void Submit()
        {
            string value = input.Text.Trim();
            if (value.Length == 0) return;
            submit(value);
            Close();
        }
    }
}
