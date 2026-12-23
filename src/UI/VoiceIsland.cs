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
        readonly Border light, hover;
        readonly Grid active, symbols;
        readonly Grid[] faces = new Grid[6];
        readonly Rectangle[] bars = new Rectangle[9];
        readonly Ellipse[] dots = new Ellipse[3];
        readonly DispatcherTimer meter = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
        readonly Func<double> level;
        readonly bool animate;
        readonly GradientStop accent;
        IslandMode mode;
        public IslandMode Mode { get { return mode; } }

        public VoiceIsland(Func<double> readLevel, bool motion)
        {
            level = readLevel;
            animate = motion;
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Shell.xaml"))
                Root = (Grid)XamlReader.Load(stream);
            Body = (Grid)Root.FindName("Body");
            Mic = (Button)Root.FindName("Mic");
            light = (Border)Root.FindName("Light");
            light.Background = light.Background.Clone();
            accent = ((RadialGradientBrush)light.Background).GradientStops[0];
            hover = (Border)Root.FindName("Hover");
            active = (Grid)Root.FindName("Active");
            symbols = (Grid)Root.FindName("Symbols");
            foreach (IslandMode item in Enum.GetValues(typeof(IslandMode)))
            {
                Grid face = (Grid)Root.FindName(item.ToString());
                face.RenderTransform = new ScaleTransform();
                faces[(int)item] = face;
            }
            var wave = (StackPanel)Root.FindName("Wave");
            for (int i = 0; i < bars.Length; i++)
            {
                bars[i] = new Rectangle { Width = 3, Height = 4, Margin = new Thickness(1,0,1,0),
                    VerticalAlignment = VerticalAlignment.Center, RadiusX = 1.5, RadiusY = 1.5, Fill = Brushes.White };
                wave.Children.Add(bars[i]);
            }
            var panel = (StackPanel)Root.FindName("Dots");
            for (int i = 0; i < dots.Length; i++)
            {
                dots[i] = new Ellipse { Width = 5, Height = 5, Margin = new Thickness(2.3,0,2.3,0), Fill = Brushes.White };
                panel.Children.Add(dots[i]);
            }

            meter.Tick += delegate { UpdateWave(); };
            Root.Loaded += delegate { if (animate && mode == IslandMode.Listening) meter.Start(); };
            Root.Unloaded += delegate { meter.Stop(); };
            Mic.MouseEnter += delegate { Hover(true); };
            Mic.MouseLeave += delegate { Hover(false); };
            if (animate) Breathe(light, .22, .7, 2200, 0);
        }

        public void SetBackdrop(bool enabled)
        {
            ((Border)Root.FindName("Tint")).Background = new SolidColorBrush(
                Color.FromArgb((byte)(enabled ? 148 : 235), 14, 15, 18));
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

        public void SetMode(IslandMode next)
        {
            if (mode == next) return;
            mode = next;
            bool expanded = next != IslandMode.Idle && next != IslandMode.Error;
            Tween(Body, FrameworkElement.WidthProperty, expanded ? 104 : 58, 320);
            Tween(active, UIElement.OpacityProperty, expanded ? 1 : 0, expanded ? 215 : 110);
            for (int i = 0; i < faces.Length; i++)
            {
                bool selected = i == (int)next;
                Tween(faces[i], UIElement.OpacityProperty, selected ? 1 : 0, selected ? 220 : 115);
                Scale((ScaleTransform)faces[i].RenderTransform, selected ? 1 : .72, 235);
            }
            Color color = next == IslandMode.Error ? Color.FromArgb(235,255,96,83) :
                next == IslandMode.Paused || next == IslandMode.Review ? Color.FromArgb(185,255,179,87) :
                next == IslandMode.Listening ? Color.FromArgb(220,91,218,255) :
                next == IslandMode.Working ? Color.FromArgb(192,148,160,255) : Color.FromArgb(121,194,222,252);
            if (animate) accent.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(color, TimeSpan.FromMilliseconds(280)));
            else accent.Color = color;
            if (next == IslandMode.Listening)
            {
                UpdateWave();
                if (Root.IsLoaded && animate) meter.Start();
            }
            else meter.Stop();
            for (int i = 0; i < dots.Length; i++)
            {
                if (animate && next == IslandMode.Working) Breathe(dots[i], .35, 1, 430, i * 120);
                else dots[i].BeginAnimation(UIElement.OpacityProperty, null);
            }
            string[] names = { "开启连续聆听", "聆听中，点击停止", "执行中，点击停止", "已暂停，右键继续或点击停止", "等待确认，点击停止", "发生错误，查看提示" };
            AutomationProperties.SetName(Mic, names[(int)next]);
        }

        public static double Level(byte[] samples)
        {
            if (samples == null || samples.Length < 2) return 0;
            double energy = 0;
            for (int i = 1; i < samples.Length; i += 2)
            {
                double sample = unchecked((short)(samples[i - 1] | samples[i] << 8));
                energy += sample * sample;
            }
            double rms = Math.Sqrt(energy / (samples.Length / 2));
            return Math.Min(1, Math.Log10(1 + Math.Max(0, rms - 60) / 100) / 1.8);
        }

        void UpdateWave()
        {
            double volume = level();
            for (int i = 0; i < bars.Length; i++)
            {
                double weight = 1 - Math.Abs(i - 4) * .15;
                double height = 3 + weight * (1.5 + volume * (13 + 6 * Math.Cos(i * 2.4 + volume * 5)));
                Tween(bars[i], FrameworkElement.HeightProperty, height, 108);
            }
        }

        public void Press(bool down)
        {
            Scale((ScaleTransform)symbols.RenderTransform, down ? .86 : Mic.IsMouseOver ? 1.06 : 1, down ? 85 : 185);
        }

        void Hover(bool over)
        {
            Tween(hover, UIElement.OpacityProperty, over ? .085 : 0, 170);
            Press(false);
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
