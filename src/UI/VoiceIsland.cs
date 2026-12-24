using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ComputerUse
{
    internal enum IslandMode { Idle, Listening, Working, Paused, Review, Error }

    internal sealed class VoiceIsland
    {
        public readonly Grid Root;
        public readonly Button Mic;
        public readonly Grid Body;
        public readonly TextBox Input;
        public readonly Button More, Status;
        readonly TextBlock hint, caption, count;
        readonly Ellipse dot, dark;
        readonly FrameworkElement[] icons;
        readonly Rectangle[] bars = new Rectangle[5];
        readonly DispatcherTimer meter = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
        readonly Func<double> level;
        readonly bool animate;
        int icon = -1;
        public IslandMode Mode { get; private set; }
        public bool Busy { get { return Mode == IslandMode.Working || Mode == IslandMode.Paused || Mode == IslandMode.Review; } }
        public bool HasDraft { get { return !String.IsNullOrWhiteSpace(Input.Text); } }

        public VoiceIsland(Func<double> readLevel, bool motion)
        {
            level = readLevel;
            animate = motion;
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Shell.xaml"))
                Root = (Grid)XamlReader.Load(stream);
            Body = (Grid)Root.FindName("Body");
            Mic = (Button)Root.FindName("Mic");
            More = (Button)Root.FindName("More");
            ((Border)Root.FindName("Grip")).ToolTip = MainWindow.Tip("按住拖动");
            More.ToolTip = MainWindow.Tip("更多选项");
            Input = (TextBox)Root.FindName("Input");
            hint = (TextBlock)Root.FindName("Hint");
            Status = (Button)Root.FindName("Status");
            caption = (TextBlock)Root.FindName("Caption");
            count = (TextBlock)Root.FindName("Count");
            dot = (Ellipse)Root.FindName("Dot");
            dark = (Ellipse)Root.FindName("Dark");
            var wave = (StackPanel)Root.FindName("Wave");
            icons = new FrameworkElement[] { (Grid)Root.FindName("Microphone"), (FrameworkElement)Root.FindName("Send"),
                                             wave, (Rectangle)Root.FindName("Stop") };
            for (int i = 0; i < bars.Length; i++)
            {
                bars[i] = new Rectangle { Width = 2, Height = 4, Margin = new Thickness(1,0,1,0),
                    VerticalAlignment = VerticalAlignment.Center, RadiusX = 1, RadiusY = 1, Fill = Brushes.White };
                wave.Children.Add(bars[i]);
            }
            meter.Tick += delegate { UpdateWave(); };
            Root.Loaded += delegate { if (animate && icon == 2) meter.Start(); };
            Root.Unloaded += delegate { meter.Stop(); };
            Input.TextChanged += delegate { hint.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; UpdateIcon(); };
            UpdateIcon();
        }

        public void SetGlass(ImageSource texture)
        {
            var panel = (Border)Root.FindName("Glass");
            panel.Background = texture == null ? (Brush)new SolidColorBrush(Color.FromRgb(218,224,232))
                : new ImageBrush(texture) { Stretch = Stretch.Fill };
        }

        public static IslandMode Resolve(Phase phase, bool listening)
        {
            switch (phase)
            {
                case Phase.Paused: return IslandMode.Paused;
                case Phase.Confirming: return IslandMode.Review;
                case Phase.Error: return IslandMode.Error;
                case Phase.Done: case Phase.Idle: case Phase.Asking:
                    return listening ? IslandMode.Listening : IslandMode.Idle;
                default: return IslandMode.Working;
            }
        }

        public void Present(Phase phase, bool listening, string message, int waiting)
        {
            Mode = Resolve(phase, listening);
            hint.Text = phase == Phase.Asking ? "补充说明…" : Busy ? "输入下一条指令…" : "Talk or type";
            if (Busy && Input.ToolTip == null) Input.ToolTip = MainWindow.Tip("输入“补充，…”调整当前任务 · Enter 排队 · Ctrl+Enter 替换");
            else if (!Busy) Input.ToolTip = null;
            UpdateIcon();
            if (String.IsNullOrWhiteSpace(message) && listening) message = "正在聆听";
            caption.MaxWidth = waiting > 0 ? 179 : 253;
            caption.Text = (message ?? "").Replace('\r',' ').Replace('\n',' ');
            count.Text = waiting == 0 ? "" : "  ·  排队 " + waiting;
            bool visible = waiting != 0 || caption.Text.Length != 0;
            if (visible && Status.Visibility != Visibility.Visible && animate)
                Status.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            Status.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(Status, caption.Text + count.Text);
            dot.Fill = phase == Phase.Error ? Brushes.IndianRed : Mode == IslandMode.Paused || Mode == IslandMode.Review ?
                Brushes.DarkGoldenrod : Mode == IslandMode.Working ? Brushes.SlateBlue : Brushes.SeaGreen;
            if (animate && visible && (Mode == IslandMode.Working || listening))
            {
                if (!dot.HasAnimatedProperties) Breathe(dot, .45, 1, 850, 0);
            }
            else dot.BeginAnimation(UIElement.OpacityProperty, null);
        }

        void UpdateIcon()
        {
            int next = Busy ? 3 : HasDraft ? 1 : Mode == IslandMode.Listening ? 2 : 0;
            if (icon == next) return;
            icon = next;
            string[] names = { "开启连续聆听", "发送指令", "结束聆听", "停止任务" };
            AutomationProperties.SetName(Mic, names[next]);
            Mic.ToolTip = MainWindow.Tip(names[next]);
            Tween(dark, UIElement.OpacityProperty, next == 0 ? 0 : 1, 145);
            for (int i = 0; i < icons.Length; i++)
                Tween(icons[i], UIElement.OpacityProperty, i == next ? 1 : 0, i == next ? 165 : 85);
            if (next == 2)
            {
                UpdateWave();
                if (Root.IsLoaded && animate) meter.Start();
            }
            else meter.Stop();
        }

        public static double Level(byte[] samples)
        {
            double rms = SpeechSegments.Rms(samples);
            return Math.Min(1, Math.Log10(1 + Math.Max(0, rms - 60) / 100) / 1.8);
        }

        void UpdateWave()
        {
            double volume = level();
            for (int i = 0; i < bars.Length; i++)
            {
                double weight = 1 - Math.Abs(i - 2) * .15;
                double height = 3 + weight * (1.5 + volume * (13 + 6 * Math.Cos(i * 2.4 + volume * 5)));
                Tween(bars[i], FrameworkElement.HeightProperty, height, 108);
            }
        }

        public void Press(bool down)
        {
            Scale((ScaleTransform)Mic.RenderTransform, down ? .86 : 1, down ? 85 : 185);
        }

        void Scale(ScaleTransform transform, double scale, int duration)
        {
            Tween(transform, ScaleTransform.ScaleXProperty, scale, duration);
            Tween(transform, ScaleTransform.ScaleYProperty, scale, duration);
        }

        void Tween(IAnimatable target, DependencyProperty property, double value, int ms)
        {
            if (!animate) { ((DependencyObject)target).SetValue(property, value); return; }
            target.BeginAnimation(property, new DoubleAnimation(value, TimeSpan.FromMilliseconds(ms))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        static void Breathe(UIElement element, double low, double high, int ms, int offset)
        {
            element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(low, high, TimeSpan.FromMilliseconds(ms)) {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromMilliseconds(offset), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        }
    }
}
