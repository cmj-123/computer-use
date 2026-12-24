using System;
using System.Collections.Generic;
using System.Speech.Recognition;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ComputerUse
{
    internal sealed class SettingsWindow : Window
    {
        static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(27, 31, 39));
        static readonly Brush Soft = new SolidColorBrush(Color.FromRgb(93, 104, 119));
        static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(122, 133, 147));
        static readonly Brush Good = new SolidColorBrush(Color.FromRgb(46, 125, 79));
        static readonly Brush Bad = new SolidColorBrush(Color.FromRgb(178, 58, 46));
        static readonly Brush Warn = new SolidColorBrush(Color.FromRgb(168, 106, 28));

        readonly TextBox baseUrl, system, interval, width, quality;
        readonly PasswordBox apiKey;
        readonly ComboBox providerBox, modelBox, qualityBox, mode, asrBox;
        readonly CheckBox stream, speech, ocr;
        readonly Button detect;
        readonly TextBlock status;
        readonly AppSettings settings;
        readonly CapabilityStore capabilities = ProviderCapabilities.Default;
        readonly List<ProviderProfile> providers;
        readonly SettingsGlass glass;
        CancellationTokenSource probe;
        bool loading;
        int current = -1;

        public SettingsWindow(AppSettings settings)
        {
            this.settings = settings;
            settings.EnsureProviders();
            providers = settings.Providers;
            Title = "Computer Use 设置";
            Width = 660;
            Height = Math.Min(780, Math.Max(520, SystemParameters.WorkArea.Height - 40));
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
            FontSize = 13;
            Foreground = Ink;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            using (var xaml = typeof(SettingsWindow).Assembly.GetManifestResourceStream("Glass.xaml"))
                Resources = (ResourceDictionary)XamlReader.Load(xaml);

            var layout = new DockPanel { LastChildFill = true, ClipToBounds = true, Background = SettingsGlass.StaticBrush() };
            layout.SizeChanged += delegate
            {
                if (layout.ActualWidth > 0 && layout.ActualHeight > 0)
                    layout.Clip = new RectangleGeometry(new Rect(0, 0, layout.ActualWidth, layout.ActualHeight), 22, 22);
            };
            Content = layout;

            loading = true;
            var content = new StackPanel { Margin = new Thickness(26, 22, 24, 6) };

            // ── header (drag handle) ───────────────────────────────────────
            var close = new Button { Style = Of("GlassIconButton"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, ToolTip = "关闭" };
            close.Content = new Path
            {
                Data = Geometry.Parse("M 0 0 L 10 10 M 10 0 L 0 10"), Stroke = Ink, StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Width = 10, Height = 10, Stretch = Stretch.None,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            close.Click += delegate { Close(); };
            var titles = new StackPanel();
            titles.Children.Add(new TextBlock { Text = "设置", FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = Ink });
            titles.Children.Add(new TextBlock { Text = "Computer Use · 供应商、视觉与交互偏好", FontSize = 12.5, Foreground = Soft, Margin = new Thickness(1, 4, 0, 0) });
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.Children.Add(titles);
            Grid.SetColumn(close, 1);
            headerGrid.Children.Add(close);
            var header = new Border { Background = Brushes.Transparent, Padding = new Thickness(2, 2, 0, 0), Margin = new Thickness(0, 0, 0, 16), Child = headerGrid };
            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                try { DragMove(); }
                catch (InvalidOperationException) { }
            };
            content.Children.Add(header);

            // ── model service card ────────────────────────────────────────
            providerBox = new ComboBox { Style = Of("GlassCombo") };
            for (int i = 0; i < providers.Count; i++) providerBox.Items.Add(providers[i].Name);
            baseUrl = Input("");
            apiKey = new PasswordBox { Style = Of("GlassPassword") };
            detect = new Button { Content = "检测", Style = Of("GlassSecondary"), MinWidth = 78, Height = 38, Padding = new Thickness(16, 0, 16, 0) };
            detect.Click += delegate { Detect(); };
            modelBox = new ComboBox { Style = Of("GlassCombo"), IsEditable = true, IsTextSearchEnabled = false };
            modelBox.LostFocus += delegate { UpdateStatus(); };
            var modelRow = new Grid();
            modelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            modelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            modelRow.Children.Add(modelBox);
            detect.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(detect, 1);
            modelRow.Children.Add(detect);
            status = new TextBlock { Style = Of("GlassHint"), Foreground = Muted, Margin = new Thickness(2, 8, 0, 12) };

            var modelCard = new StackPanel();
            modelCard.Children.Add(Field("供应商", providerBox));
            modelCard.Children.Add(Field("模型接口地址", baseUrl));
            modelCard.Children.Add(Field("API Key（加密保存，不写入日志）", apiKey));
            modelCard.Children.Add(Field("模型名（可下拉选择，或直接输入）", modelRow));
            modelCard.Children.Add(status);
            content.Children.Add(Card("模型服务", "选择供应商并填入该家的密钥。打开设置或点击「检测」时会用一张 64×64 合成小图确认图片输入能力，不会发送屏幕内容。", modelCard));

            // ── vision & capture card ─────────────────────────────────────
            qualityBox = new ComboBox
            {
                Style = Of("GlassCombo"),
                ItemsSource = new[] { "标准（清晰优先，推荐）", "省流（更少图片 token）" }
            };
            qualityBox.SelectedIndex = String.Equals(settings.VisionQuality, "economy", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            interval = Input(settings.CaptureIntervalMs.ToString());
            width = Input(settings.VisionMaxWidth.ToString());
            quality = Input(settings.VisionJpegQuality.ToString());
            var metrics = new Grid();
            metrics.ColumnDefinitions.Add(new ColumnDefinition());
            metrics.ColumnDefinitions.Add(new ColumnDefinition());
            metrics.ColumnDefinitions.Add(new ColumnDefinition());
            var intervalField = Field("采样间隔（毫秒）", interval);
            var widthField = Field("图片最大宽度", width);
            var jpegField = Field("JPEG 质量（35–90）", quality);
            intervalField.Margin = new Thickness(0, 0, 10, 14);
            widthField.Margin = new Thickness(0, 0, 10, 14);
            jpegField.Margin = new Thickness(0, 0, 0, 14);
            metrics.Children.Add(intervalField);
            Grid.SetColumn(widthField, 1); metrics.Children.Add(widthField);
            Grid.SetColumn(jpegField, 2); metrics.Children.Add(jpegField);
            content.Children.Add(Card("视觉与采集", "图片按供应商各自的上限发送；标准档更清晰，省流档减少图片 token。", Field("视觉精度", qualityBox), metrics));

            // ── voice & interaction card ──────────────────────────────────
            mode = new ComboBox
            {
                Style = Of("GlassCombo"),
                ItemsSource = new[] { "指导 · 仅标注", "审阅 · 每次输入前确认", "前台自动 · 复核高风险输入", "独立操作 · 虚拟指针，不弹审阅" },
                SelectedIndex = (int)settings.ControlMode
            };
            var modeField = Field("操作模式", mode);
            asrBox = new ComboBox
            {
                Style = Of("GlassCombo"),
                ItemsSource = new[]
                {
                    "自动（推荐：DeepSeek 凭据走云端听写，其余用本机）",
                    "本机 Windows 识别器",
                    "DeepSeek 连续听写（使用当前供应商的接口和密钥）"
                },
                SelectedIndex = AsrIndex(settings)
            };
            var asrField = Field("语音识别", asrBox);
            asrField.Children.Add(new TextBlock { Text = LocalRecognizerSummary(), Style = Of("GlassHint") });
            stream = Switch("SSE 流式响应", "服务支持时边生成边返回，减少等待", settings.Stream);
            speech = Switch("语音播报", "任务完成或需要确认时朗读简短提示", settings.SpeechEnabled);
            ocr = Switch("Windows 文字定位", "把本机识别的文字和位置随画面发给模型，辅助辨认细小文字", settings.OcrMode == "on");
            content.Children.Add(Card("语音与交互", "操作模式与语音选项；切换模式不会改变当前任务的安全校验。",
                modeField, asrField, stream, speech, ocr));

            // ── custom instructions card ──────────────────────────────────
            system = new TextBox { Style = Of("GlassTextArea"), Text = settings.SystemPrompt ?? "" };
            var systemField = Field("系统提示词（可选）", system);
            systemField.Children.Add(new TextBlock { Text = "追加在内置操作规则之后，每个任务都会附带；修改后对下一次任务生效。", Style = Of("GlassHint") });
            content.Children.Add(Card("补充指令", "为模型补充长期偏好（例如语言、格式、禁忌）；不要写入密码或密钥。", systemField));

            // ── footer (kept as the first DockPanel child: stack of actions) ─
            var footerHint = new TextBlock
            {
                Text = "密钥以 Windows DPAPI 加密保存在本机 · 保存后生效", Style = Of("GlassHint"),
                Margin = new Thickness(2, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center
            };
            var footerButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "取消", Style = Of("GlassSecondary"), MinWidth = 84 };
            cancel.Click += delegate { Close(); };
            var save = new Button { Content = "保存", Style = Of("GlassPrimary"), MinWidth = 100, Margin = new Thickness(10, 0, 0, 0) };
            save.Click += delegate { Save(); DialogResult = true; };
            footerButtons.Children.Add(cancel);
            footerButtons.Children.Add(save);
            var footerGrid = new Grid();
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footerGrid.Children.Add(footerHint);
            Grid.SetColumn(footerButtons, 1);
            footerGrid.Children.Add(footerButtons);
            var footer = new StackPanel();
            footer.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x80, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x1A, 11, 27, 46)),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(26, 14, 24, 16),
                Child = footerGrid
            });
            layout.Children.Add(footer);
            DockPanel.SetDock(footer, Dock.Bottom);

            var scroll = new ScrollViewer
            {
                Style = Of("GlassScroll"), Content = content, Focusable = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            layout.Children.Add(scroll);
            glass = new SettingsGlass(this, layout);

            loading = false;
            int initial = providers.FindIndex(delegate(ProviderProfile p)
            {
                return String.Equals(p.Id, settings.Provider, StringComparison.OrdinalIgnoreCase);
            });
            if (initial < 0) initial = 0;
            LoadProvider(initial);
            providerBox.SelectedIndex = initial;
            providerBox.SelectionChanged += delegate
            {
                if (loading) return;
                int next = providerBox.SelectedIndex;
                if (next < 0 || next == current) return;
                CommitCurrent();
                LoadProvider(next);
            };
            Loaded += delegate
            {
                if (apiKey.Password.Trim().Length > 0 && !HasCachedState()) Detect();
            };
            Closed += delegate { CancelProbe(); };
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Escape) return;
                Close();
                e.Handled = true;
            };
        }

        static int AsrIndex(AppSettings settings)
        {
            string mode = (settings.AsrMode ?? "").Trim().ToLowerInvariant();
            if (mode == "local") return 1;
            if (mode == "deepseek") return 2;
            return settings.DeepSeekAsrEnabled ? 2 : 0;
        }

        static string LocalRecognizerSummary()
        {
            try
            {
                var installed = SpeechRecognitionEngine.InstalledRecognizers();
                if (installed == null || installed.Count == 0)
                    return "本机未安装 Windows 语音识别器；“自动”需 DeepSeek 接口和密钥才能走云端听写，否则请安装对应语言的语音识别组件。";
                RecognizerInfo zh = null;
                string names = "";
                foreach (var item in installed)
                {
                    names += (names.Length == 0 ? "" : "、") + item.Culture.Name;
                    if (zh == null && item.Culture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) zh = item;
                }
                if (zh == null)
                    return "本机没有中文语音识别器（已安装：" + names + "）。中文听写请选择“自动”或“DeepSeek 连续听写”，或在 Windows 安装中文语音识别组件。";
                return "本机中文识别器：" + zh.Culture.Name + " · " + zh.Description + "。识别准确率不足时改用“自动/DeepSeek 连续听写”。";
            }
            catch (Exception)
            {
                return "无法读取本机 Windows 语音识别器信息；可在 Windows 设置中安装对应语言的语音识别组件。";
            }
        }

        Style Of(string key)
        {
            return (Style)FindResource(key);
        }

        TextBox Input(string value)
        {
            return new TextBox { Style = Of("GlassInput"), Text = value ?? "" };
        }

        StackPanel Field(string label, UIElement control)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            panel.Children.Add(new TextBlock { Text = label, Style = Of("GlassLabel") });
            panel.Children.Add(control);
            return panel;
        }

        CheckBox Switch(string title, string detail, bool on)
        {
            var labels = new StackPanel();
            labels.Children.Add(new TextBlock { Text = title, FontSize = 13, Foreground = Ink, FontWeight = FontWeights.Medium });
            labels.Children.Add(new TextBlock { Text = detail, FontSize = 11.5, Foreground = Soft, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
            return new CheckBox { Style = Of("GlassSwitch"), IsChecked = on, Content = labels, Margin = new Thickness(0, 0, 0, 14) };
        }

        Border Card(string title, string subtitle, params UIElement[] children)
        {
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = title, Style = Of("GlassHeading") });
            if (!String.IsNullOrEmpty(subtitle)) body.Children.Add(new TextBlock { Text = subtitle, Style = Of("GlassSubHeading") });
            foreach (UIElement child in children) body.Children.Add(child);
            return new Border { Style = Of("GlassCard"), Child = body };
        }

        void LoadProvider(int index)
        {
            if (index < 0 || index >= providers.Count) return;
            current = index;
            ProviderProfile profile = providers[index];
            baseUrl.Text = profile.BaseUrl ?? "";
            apiKey.Password = profile.ApiKey ?? "";
            string preset = ProviderCatalog.DetectPresetId(profile.BaseUrl ?? "", profile.Model ?? "");
            string[] models = ProviderCatalog.ModelsFor(preset);
            if (models.Length == 0) models = ProviderCatalog.ModelsFor(profile.Id);
            modelBox.ItemsSource = models;
            modelBox.Text = !String.IsNullOrEmpty(profile.Model) ? profile.Model : (models.Length > 0 ? models[0] : "");
            UpdateStatus();
        }

        void CommitCurrent()
        {
            if (current < 0 || current >= providers.Count) return;
            ProviderProfile profile = providers[current];
            profile.BaseUrl = baseUrl.Text.Trim();
            profile.Model = (modelBox.Text ?? "").Trim();
            profile.ApiKey = apiKey.Password.Trim();
        }

        void CancelProbe()
        {
            if (probe == null) return;
            try { probe.Cancel(); } catch (ObjectDisposedException) { }
            probe.Dispose();
            probe = null;
        }

        bool HasCachedState()
        {
            string url = baseUrl.Text.Trim(), model = (modelBox.Text ?? "").Trim();
            if (url.Length == 0 || model.Length == 0) return false;
            return capabilities.Get(ProviderCatalog.DetectPresetId(url, model), url, model) != null;
        }

        // Cached probe result wins over the static catalog; the catalog fills
        // in known models before any network probe has run.
        string CurrentState()
        {
            string url = baseUrl.Text.Trim(), model = (modelBox.Text ?? "").Trim();
            if (url.Length == 0 || model.Length == 0) return null;
            string preset = ProviderCatalog.DetectPresetId(url, model);
            string cached = capabilities.Get(preset, url, model);
            if (cached != null) return cached;
            ModelSpec spec = ProviderCatalog.ResolveEndpoint(url, model);
            if (spec.ImageKnown) return spec.Image ? "supported" : "unsupported";
            return null;
        }

        void UpdateStatus()
        {
            if (String.IsNullOrWhiteSpace(apiKey.Password))
            {
                SetStatus("未配置 API Key：填写后可检测图片输入能力。历史配置的明文密钥会在保存时自动加密。", Muted);
                return;
            }
            string state = CurrentState();
            if (state == null)
            {
                SetStatus("图片输入：未检测（点「检测」自动判断，只发送一张 64×64 合成小图）", Muted);
                return;
            }
            ShowState(state, null);
        }

        void ShowState(string state, string source)
        {
            string suffix = String.IsNullOrEmpty(source) ? "" : " · " + source;
            if (state == ProviderProbe.Supported)
                SetStatus("图片输入：支持" + suffix + "，可作桌面执行模型。", Good);
            else if (state == ProviderProbe.Unsupported)
                SetStatus("图片输入：不支持" + suffix + " —— 只能作文本用途，不能用于桌面操作。请更换支持图片的模型。", Bad);
            else if (state == ProviderProbe.InvalidKey)
                SetStatus("API Key 无效或无权限（401/403）" + suffix + "。Kimi 注意国内 .cn 与国际 .ai 平台的密钥不通用。", Warn);
            else
                SetStatus("图片输入：未能确认" + suffix + "（服务繁忙、超时或参数不符），可稍后重试。", Warn);
        }

        void SetStatus(string text, Brush brush)
        {
            status.Text = text;
            status.Foreground = brush;
        }

        async void Detect()
        {
            string url = baseUrl.Text.Trim(), key = apiKey.Password.Trim(), model = (modelBox.Text ?? "").Trim();
            if (key.Length == 0) { SetStatus("请先填写 API Key 再检测。", Warn); return; }
            if (url.Length == 0) { SetStatus("请先填写模型接口地址。", Warn); return; }
            if (model.Length == 0) { SetStatus("请先填写模型名。", Warn); return; }
            CancelProbe();
            var source = new CancellationTokenSource();
            probe = source;
            CommitCurrent();
            string preset = ProviderCatalog.DetectPresetId(url, model);
            ModelSpec spec = ProviderCatalog.ResolveEndpoint(url, model);
            detect.IsEnabled = false;
            detect.Content = "检测中";
            SetStatus("正在检测图片输入能力（只发送一张合成小图）…", Muted);
            try
            {
                string state = await ProviderProbe.ProbeImageAsync(url, key, model, spec, source.Token);
                if (source.IsCancellationRequested || probe != source) return;
                capabilities.Set(preset, url, model, state, "");
                ShowState(state, "已检测");
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (probe == source) SetStatus("检测失败：" + Shorten(error.Message, 120), Warn);
            }
            finally
            {
                if (probe == source)
                {
                    probe = null;
                    detect.IsEnabled = true;
                    detect.Content = "检测";
                }
                source.Dispose();
            }
        }

        static string Shorten(string text, int max)
        {
            if (String.IsNullOrEmpty(text)) return "";
            return text.Length <= max ? text : text.Substring(0, max) + "…";
        }

        void Save()
        {
            CommitCurrent();
            if (current >= 0 && current < providers.Count) settings.Provider = providers[current].Id;
            settings.BaseUrl = baseUrl.Text.Trim();
            settings.ApiKey = apiKey.Password.Trim();
            settings.Model = (modelBox.Text ?? "").Trim();
            settings.SystemPrompt = system.Text;
            int parsed;
            if (Int32.TryParse(interval.Text, out parsed)) settings.CaptureIntervalMs = Math.Max(80, Math.Min(2000, parsed));
            if (Int32.TryParse(width.Text, out parsed)) settings.VisionMaxWidth = Math.Max(320, Math.Min(4096, parsed));
            if (Int32.TryParse(quality.Text, out parsed)) settings.VisionJpegQuality = Math.Max(35, Math.Min(90, parsed));
            settings.VisionQuality = qualityBox.SelectedIndex == 1 ? "economy" : "standard";
            settings.Stream = stream.IsChecked == true;
            settings.SpeechEnabled = speech.IsChecked == true;
            settings.AsrMode = asrBox.SelectedIndex == 2 ? "deepseek" : asrBox.SelectedIndex == 1 ? "local" : "auto";
            settings.DeepSeekAsrEnabled = settings.AsrMode == "deepseek";
            settings.OcrMode = ocr.IsChecked == true ? "on" : "off";
            settings.Mode = ((ControlMode)mode.SelectedIndex).ToString().ToLowerInvariant();
            settings.Save();
        }
    }
}
