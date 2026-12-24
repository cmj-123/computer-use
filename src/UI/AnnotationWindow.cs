using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Area = System.Drawing.Rectangle;

namespace ComputerUse
{
    internal sealed class AnnotationWindow : Window
    {
        readonly Canvas canvas = new Canvas { ClipToBounds = true, Background = Brushes.Transparent };
        static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(40, 116, 247));
        Area bounds;
        readonly DispatcherTimer fade = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(440) };

        public AnnotationWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowActivated = false;
            ShowInTaskbar = false;
            IsHitTestVisible = false;
            ResizeMode = ResizeMode.NoResize;
            Content = canvas;
            fade.Tick += delegate { ClearMark(); };
            Closed += delegate { fade.Stop(); };
            SourceInitialized += delegate { Win32.ExcludeOverlay(new WindowInteropHelper(this).Handle); };
        }

        internal static Point Map(Area area, int x, int y, double width, double height)
        {
            var p = Coords.PointIn(area, x, y);
            return new Point((p.X - area.Left) * width / area.Width, (p.Y - area.Top) * height / area.Height);
        }

        public void Pulse(Plan plan, Area area)
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            ShowMark(plan, "", area);
            foreach (UIElement item in canvas.Children)
            {
                item.RenderTransformOrigin = new Point(.5,.5);
                var duration = TimeSpan.FromMilliseconds(400);
                if (item is Ellipse)
                {
                    var zoom = new ScaleTransform(1,1);
                    item.RenderTransform = zoom;
                    var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
                    zoom.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(.58,1.28,duration) { EasingFunction = ease });
                    zoom.BeginAnimation(ScaleTransform.ScaleYProperty,new DoubleAnimation(.58,1.28,duration) { EasingFunction = ease });
                }
                item.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.95,0,duration));
            }
            fade.Start();
        }

        public void ShowMark(Plan plan, string text, Area area)
        {
            if (fade.IsEnabled) ClearMark();
            if (plan != null && plan.Action == "clear") { ClearMark(); return; }
            if (area != bounds || plan == null || !plan.IsAnnotation || canvas.Children.Count >= 48) canvas.Children.Clear();
            bounds = area;
            var helper = new WindowInteropHelper(this);
            var source = HwndSource.FromHwnd(helper.EnsureHandle());
            var matrix = source.CompositionTarget.TransformFromDevice;
            var origin = matrix.Transform(new Point(area.Left, area.Top));
            Left = origin.X; Top = origin.Y;
            Width = area.Width * matrix.M11; Height = area.Height * matrix.M22;
            var p = plan != null && plan.HasPoint ? Map(area, plan.X, plan.Y, Width, Height) : new Point(Width / 2, Height * .16);
            if (plan != null && plan.Stroke != null)
            {
                var line = new Polyline { Stroke = Ink, StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                foreach (var pt in plan.Stroke)
                {
                    p = Map(area, pt.X, pt.Y, Width, Height);
                    line.Points.Add(p);
                }
                canvas.Children.Add(line);
            }
            else if (plan != null && plan.HasPoint && plan.Action != "label")
            {
                if (plan.HasEnd)
                {
                    var end = Map(area, plan.X2, plan.Y2, Width, Height);
                    if (plan.Action == "mark")
                        Place(new Rectangle { Width = end.X - p.X, Height = end.Y - p.Y, RadiusX = 6, RadiusY = 6,
                            Stroke = Ink, StrokeThickness = 3 }, p.X, p.Y);
                    else canvas.Children.Add(new Line { X1 = p.X, Y1 = p.Y, X2 = end.X, Y2 = end.Y, Stroke = Ink, StrokeThickness = 3 });
                }
                if (!plan.HasEnd || plan.Action == "drag")
                    Place(new Ellipse { Width = 32, Height = 32, Stroke = Ink, StrokeThickness = 3 }, p.X - 16, p.Y - 16);
            }
            if (!String.IsNullOrWhiteSpace(text))
            {
                var label = new Border { Background = new SolidColorBrush(Color.FromArgb(240,28,32,40)),
                    CornerRadius = new CornerRadius(10), Padding = new Thickness(12,7,12,7),
                    Child = new TextBlock { Text = text, FontSize = 14, Foreground = Brushes.White,
                        MaxWidth = 340, TextWrapping = TextWrapping.Wrap } };
                label.Measure(new Size(Width, Height));
                double offset = plan != null && plan.Action == "label" ? 0 : 20;
                Place(label, Math.Max(0, Math.Min(p.X + offset, Width - label.DesiredSize.Width)),
                    Math.Max(0, Math.Min(p.Y + offset, Height - label.DesiredSize.Height)));
            }
            if (canvas.Children.Count > 0 && !IsVisible) Show();
        }

        void Place(UIElement element, double x, double y)
        {
            Canvas.SetLeft(element, x); Canvas.SetTop(element, y);
            canvas.Children.Add(element);
        }

        public void ClearMark()
        {
            fade.Stop();
            canvas.Children.Clear();
            if (IsVisible) Hide();
        }
    }
}
