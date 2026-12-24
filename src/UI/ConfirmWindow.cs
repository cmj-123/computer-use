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
            Height = 288;
            MinWidth = 390;
            MinHeight = 170;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            ShowInTaskbar = false;
            Dialogs.Style(this);
            var root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var text = new TextBlock
            {
                Text = String.IsNullOrWhiteSpace(description) ? "模型请求执行一个敏感操作。" : description,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Foreground,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Top
            };
            Grid.SetRow(text, 0);
            root.Children.Add(new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var reject = new Button { Content = "拒绝", IsCancel = true, Width = 78, Margin = new Thickness(0, 8, 8, 0), Padding = new Thickness(8, 4, 8, 4) };
            var accept = new Button { Content = "允许这一步", Tag = "Primary", Width = 108, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(8, 4, 8, 4) };
            Loaded += delegate { reject.Focus(); };
            PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e) {
                if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; Resolve(false); }
            };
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
            Close();
            complete(value);
        }
    }
}
