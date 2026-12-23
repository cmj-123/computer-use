using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ComputerUse
{
    internal sealed class ConfirmWindow : Window
    {
        bool resolved;
        readonly Action<bool> complete;

        public ConfirmWindow(string description, Action<bool> complete)
        {
            this.complete = complete;
            Title = "确认桌面操作";
            Width = 390;
            Height = 170;
            MinWidth = 390;
            MinHeight = 170;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            ShowInTaskbar = false;
            Background = Brushes.White;
            var root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var text = new TextBlock
            {
                Text = String.IsNullOrWhiteSpace(description) ? "模型请求执行一个敏感操作。" : description,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.Black,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(text, 0);
            root.Children.Add(text);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var reject = new Button { Content = "拒绝", Width = 78, Margin = new Thickness(0, 8, 8, 0), Padding = new Thickness(8, 4, 8, 4) };
            var accept = new Button { Content = "确认执行", Width = 92, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(8, 4, 8, 4) };
            reject.Click += delegate { Resolve(false); };
            accept.Click += delegate { Resolve(true); };
            buttons.Children.Add(reject); buttons.Children.Add(accept);
            Grid.SetRow(buttons, 1);
            root.Children.Add(buttons);
            Content = root;
            Closed += delegate
            {
                if (resolved) return;
                resolved = true;
                complete(false);
            };
        }

        void Resolve(bool value)
        {
            if (resolved) return;
            resolved = true;
            complete(value);
            Close();
        }
    }
}
