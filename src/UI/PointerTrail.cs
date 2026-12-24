using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Area = System.Drawing.Rectangle;
using Pixel = System.Drawing.Point;

namespace ComputerUse
{
    // Short-lived path behind the virtual mouse. It samples the desktop, so it
    // uses the same click-through, non-activating and capture-excluded overlay
    // styles as AnnotationWindow. The trail only covers the target monitor.
    internal sealed class PointerTrail : Window
    {
        readonly Canvas canvas = new Canvas { ClipToBounds = true, Background = Brushes.Transparent };
        readonly Polyline halo, ink;
        readonly Ellipse head;
        readonly DispatcherTimer fade = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        readonly DispatcherTimer hide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(340) };
        Area area;
        int points;

        internal int Count { get { return points; } }
        internal bool Active { get { return IsVisible && points > 0; } }

        public PointerTrail()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowActivated = false;
            ShowInTaskbar = false;
            IsHitTestVisible = false;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            halo = new Polyline
            {
                Stroke = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), StrokeThickness = 4.6,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            };
            ink = new Polyline
            {
                Stroke = new SolidColorBrush(Color.FromArgb(200, 17, 20, 24)), StrokeThickness = 2,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            };
            head = new Ellipse
            {
                Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromArgb(235, 17, 20, 24)),
                Stroke = Brushes.White, StrokeThickness = 1.2
            };
            canvas.Children.Add(halo); canvas.Children.Add(ink); canvas.Children.Add(head);
            Content = canvas;
            fade.Tick += delegate { fade.Stop(); FadeOut(); };
            hide.Tick += delegate { hide.Stop(); Finish(); };
            Closed += delegate { StopTimers(); };
        }

        void StopTimers() { fade.Stop(); hide.Stop(); }

        internal void Begin(Area monitor, Pixel from)
        {
            if (monitor.Width < 2 || monitor.Height < 2) return;
            var helper = new WindowInteropHelper(this);
            var source = HwndSource.FromHwnd(helper.EnsureHandle());
            if (source == null || source.CompositionTarget == null) return;
            var matrix = source.CompositionTarget.TransformFromDevice;
            area = monitor;
            var origin = matrix.Transform(new Point(monitor.Left, monitor.Top));
            Left = origin.X; Top = origin.Y;
            Width = monitor.Width * matrix.M11; Height = monitor.Height * matrix.M22;
            canvas.Width = Width; canvas.Height = Height;
            StopTimers();
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            halo.Points.Clear(); ink.Points.Clear(); points = 0;
            Add(from);
            if (!IsVisible) Show();
            Win32.ExcludeOverlay(helper.Handle);
        }

        internal void Add(Pixel p)
        {
            if (area.Width < 2 || area.Height < 2 || canvas.Width < 2) return;
            double x = (p.X - area.Left) * canvas.Width / area.Width;
            double y = (p.Y - area.Top) * canvas.Height / area.Height;
            if (x < -4 || y < -4 || x > canvas.Width + 4 || y > canvas.Height + 4) return;
            var point = new Point(x, y);
            ink.Points.Add(point); halo.Points.Add(point);
            if (ink.Points.Count > 96) { ink.Points.RemoveAt(0); halo.Points.RemoveAt(0); }
            points = ink.Points.Count;
            Canvas.SetLeft(head, x - 3.5); Canvas.SetTop(head, y - 3.5);
            if (!IsVisible) { Show(); Win32.ExcludeOverlay(new WindowInteropHelper(this).Handle); }
        }

        internal void End()
        {
            if (!IsVisible) return;
            if (points == 0) { Finish(); return; }
            StopTimers();
            fade.Start();
        }

        void FadeOut()
        {
            BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300)) { FillBehavior = FillBehavior.Stop });
            hide.Stop();
            hide.Start();
        }

        internal void Abort()
        {
            StopTimers();
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            halo.Points.Clear(); ink.Points.Clear(); points = 0;
            if (IsVisible) Hide();
        }

        void Finish()
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            halo.Points.Clear(); ink.Points.Clear(); points = 0;
            if (IsVisible) Hide();
        }
    }
}
