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

        public PromptWindow(Action<string> submit)
        {
            this.submit = submit;
            Title = "Computer Use";
            Width = 380; Height = 128;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brushes.White;
            Foreground = Brushes.Black;
            ResizeMode = ResizeMode.NoResize;
            var panel = new DockPanel { Margin = new Thickness(12) };
            input = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 48, Padding = new Thickness(8) };
            input.KeyDown += Input_KeyDown;
            DockPanel.SetDock(input, Dock.Top);
            panel.Children.Add(input);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var cancel = new Button { Content = "取消", Foreground = Brushes.Black, Width = 70, Margin = new Thickness(0, 0, 8, 0) };
            cancel.Click += delegate { Close(); };
            var send = new Button { Content = "执行", Foreground = Brushes.Black, Width = 70 };
            send.Click += delegate { Submit(); };
            row.Children.Add(cancel); row.Children.Add(send); panel.Children.Add(row);
            Content = panel;
            Loaded += delegate { input.Focus(); };
        }

        void Input_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers != ModifierKeys.Shift)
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
