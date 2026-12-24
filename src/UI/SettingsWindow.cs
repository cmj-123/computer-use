using System;
using System.Windows;
using System.Windows.Controls;

namespace ComputerUse
{
    internal sealed class SettingsWindow : Window
    {
        readonly TextBox baseUrl, model, system, interval, width, quality;
        readonly PasswordBox apiKey;
        readonly CheckBox stream;
        readonly CheckBox speech;
        readonly CheckBox deepSeekAsr;
        readonly CheckBox ocr;
        readonly ComboBox mode;
        readonly AppSettings settings;

        public SettingsWindow(AppSettings settings)
        {
            this.settings = settings;
            Title = "Computer Use 设置";
            Width = 600; Height = Math.Min(680, SystemParameters.WorkArea.Height); WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Dialogs.Style(this);
            var grid = new Grid { Margin = new Thickness(18) };
            for (int i = 0; i < 12; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Add(grid, "模型接口地址", baseUrl = Box(settings.BaseUrl), 0);
            apiKey = new PasswordBox { Password = settings.ApiKey ?? "", Height = 30, Margin = new Thickness(0, 3, 0, 9), Padding = new Thickness(7) };
            Add(grid, "API Key（保存在本机用户目录）", apiKey, 1);
            Add(grid, "模型名", model = Box(settings.Model), 2);
            Add(grid, "采样间隔（毫秒）", interval = Box(settings.CaptureIntervalMs.ToString()), 3);
            Add(grid, "视觉图片最大宽度", width = Box(settings.VisionMaxWidth.ToString()), 4);
            Add(grid, "JPEG 图片质量（35-90）", quality = Box(settings.VisionJpegQuality.ToString()), 5);
            Add(grid, "系统提示词（可选）", system = Box(settings.SystemPrompt, 80), 6);
            stream = new CheckBox { Content = "启用 SSE 流式响应（服务支持时可减少等待）", IsChecked = settings.Stream, Margin = new Thickness(0, 8, 0, 8) };
            Grid.SetRow(stream, 7); grid.Children.Add(stream);
            speech = new CheckBox { Content = "启用语音播报", IsChecked = settings.SpeechEnabled, Margin = new Thickness(0, 8, 0, 8) };
            Grid.SetRow(speech, 8); grid.Children.Add(speech);
            deepSeekAsr = new CheckBox { Content = "DeepSeek 连续听写（按句上传，聆听期间暂停播报）", IsChecked = settings.DeepSeekAsrEnabled, Margin = new Thickness(0, 8, 0, 8) };
            Grid.SetRow(deepSeekAsr, 9); grid.Children.Add(deepSeekAsr);
            mode = new ComboBox { ItemsSource = new[] { "指导 · 仅标注", "审阅 · 每次输入前确认", "前台自动 · 复核高风险输入", "独立操作 · 虚拟指针，不弹审阅" }, SelectedIndex = (int)settings.ControlMode, Height = 30 };
            Add(grid, "操作模式", mode, 10);
            ocr = new CheckBox { Content = "Windows 文字定位（将识别文字和位置随画面发给模型）",
                IsChecked = settings.OcrMode == "on", Margin = new Thickness(0,8,0,8) };
            Grid.SetRow(ocr,11); grid.Children.Add(ocr);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var save = new Button { Content = "保存", Tag = "Primary", Padding = new Thickness(18, 6, 18, 6), Margin = new Thickness(6) };
            save.Click += delegate { Save(); DialogResult = true; };
            var cancel = new Button { Content = "取消", Foreground = System.Windows.Media.Brushes.Black, Padding = new Thickness(18, 6, 18, 6), Margin = new Thickness(6) };
            cancel.Click += delegate { Close(); };
            buttons.Children.Add(cancel); buttons.Children.Add(save);
            var layout = new DockPanel();
            DockPanel.SetDock(buttons,Dock.Bottom);
            buttons.Margin = new Thickness(12,2,12,10);
            layout.Children.Add(buttons);
            layout.Children.Add(new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = layout;
        }

        TextBox Box(string value, int height = 30)
        {
            return new TextBox { Text = value ?? "", Height = height, Margin = new Thickness(0, 3, 0, 9), Padding = new Thickness(7) };
        }

        void Add(Grid grid, string label, UIElement box, int row)
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = label, Foreground = System.Windows.Media.Brushes.Gray });
            panel.Children.Add(box);
            Grid.SetRow(panel, row); grid.Children.Add(panel);
        }

        void Save()
        {
            settings.BaseUrl = baseUrl.Text.Trim();
            settings.ApiKey = apiKey.Password.Trim();
            settings.Model = model.Text.Trim();
            settings.SystemPrompt = system.Text;
            int parsed;
            if (Int32.TryParse(interval.Text, out parsed)) settings.CaptureIntervalMs = Math.Max(80, Math.Min(2000, parsed));
            if (Int32.TryParse(width.Text, out parsed)) settings.VisionMaxWidth = Math.Max(320, Math.Min(4096, parsed));
            if (Int32.TryParse(quality.Text, out parsed)) settings.VisionJpegQuality = Math.Max(35, Math.Min(90, parsed));
            settings.Stream = stream.IsChecked == true;
            settings.SpeechEnabled = speech.IsChecked == true;
            settings.DeepSeekAsrEnabled = deepSeekAsr.IsChecked == true;
            settings.OcrMode = ocr.IsChecked == true ? "on" : "off";
            settings.Mode = ((ControlMode)mode.SelectedIndex).ToString().ToLowerInvariant();
            settings.Save();
        }
    }
}
