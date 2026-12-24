using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Area = System.Drawing.Rectangle;
using Color = System.Windows.Media.Color;

namespace ComputerUse
{
    internal enum BubbleTone { Light, Dark }

    internal sealed class AnnotationWindow : Window
    {
        sealed class Entry
        {
            internal readonly List<UIElement> Elements = new List<UIElement>();
            internal Rect Bounds;
        }

        readonly Canvas canvas = new Canvas { ClipToBounds = true, Background = Brushes.Transparent };
        readonly List<Entry> entries = new List<Entry>();
        static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(40, 116, 247));
        Area bounds;
        readonly DispatcherTimer fade = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(440) };
        internal int ItemCount { get { return entries.Count; } }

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

        // Normalised DIP rectangle for an erase region (x,y)-(x2,y2) in the
        // same permille coordinate space as marks, independent of monitor
        // origin and DPI scale.
        internal static Rect MapRect(Area area, int x, int y, int x2, int y2, double width, double height)
        {
            Point a = Map(area, x, y, width, height);
            Point b = Map(area, x2, y2, width, height);
            return new Rect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        // Auto background: dark bubble on bright backdrops, light bubble on
        // dark ones, so text stays readable over any application.
        internal static BubbleTone ToneFor(double luminance)
        {
            return luminance >= 0.58 ? BubbleTone.Dark : BubbleTone.Light;
        }

        internal static double BubbleMaxWidth(double canvasWidth)
        {
            return Math.Max(96.0, Math.Min(360.0, canvasWidth - 32.0));
        }

        public void Pulse(Plan plan, Area area)
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            ShowMark(plan, "", area);
            foreach (UIElement item in canvas.Children)
            {
                item.RenderTransformOrigin = new Point(.5, .5);
                var duration = TimeSpan.FromMilliseconds(400);
                if (item is Ellipse)
                {
                    var zoom = new ScaleTransform(1, 1);
                    item.RenderTransform = zoom;
                    var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
                    zoom.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(.58, 1.28, duration) { EasingFunction = ease });
                    zoom.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.58, 1.28, duration) { EasingFunction = ease });
                }
                item.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.95, 0, duration));
            }
            fade.Start();
        }

        public void ShowMark(Plan plan, string text, Area area)
        {
            if (fade.IsEnabled) ClearMark();
            if (plan != null && plan.Action == "clear") { ClearMark(); return; }
            if (plan != null && plan.Action == "erase") { Erase(plan, area); return; }
            if (area != bounds || plan == null || !plan.IsAnnotation || entries.Count >= 48)
            {
                canvas.Children.Clear();
                entries.Clear();
            }
            bounds = area;
            var helper = new WindowInteropHelper(this);
            var source = HwndSource.FromHwnd(helper.EnsureHandle());
            var matrix = source.CompositionTarget.TransformFromDevice;
            var origin = matrix.Transform(new Point(area.Left, area.Top));
            Left = origin.X; Top = origin.Y;
            Width = area.Width * matrix.M11; Height = area.Height * matrix.M22;
            // Keep the drawing surface in the same DIP space as the window so
            // mapping stays correct on scaled and negative-origin monitors.
            canvas.Width = Width;
            canvas.Height = Height;
            var p = plan != null && plan.HasPoint ? Map(area, plan.X, plan.Y, Width, Height) : new Point(Width / 2, Height * .16);
            if (plan != null && plan.Stroke != null) AddStroke(plan, area, p);
            else if (plan != null && plan.HasPoint && plan.Action != "label") AddShape(plan, area, p);
            if (!String.IsNullOrWhiteSpace(text)) AddBubble(plan, text, area, p);
            if (entries.Count > 0 && !IsVisible) Show();
        }

        void AddStroke(Plan plan, Area area, Point last)
        {
            var line = new Polyline
            {
                Stroke = Ink, StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            };
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var pt in plan.Stroke)
            {
                var mapped = Map(area, pt.X, pt.Y, Width, Height);
                line.Points.Add(mapped);
                if (mapped.X < minX) minX = mapped.X;
                if (mapped.Y < minY) minY = mapped.Y;
                if (mapped.X > maxX) maxX = mapped.X;
                if (mapped.Y > maxY) maxY = mapped.Y;
            }
            if (minX == double.MaxValue) return;
            AddEntry(new List<UIElement> { line },
                new Rect(minX - 5, minY - 5, Math.Max(10, maxX - minX + 10), Math.Max(10, maxY - minY + 10)));
        }

        void AddShape(Plan plan, Area area, Point p)
        {
            var elements = new List<UIElement>();
            double minX = p.X, minY = p.Y, maxX = p.X, maxY = p.Y;
            if (plan.HasEnd)
            {
                var end = Map(area, plan.X2, plan.Y2, Width, Height);
                minX = Math.Min(p.X, end.X); minY = Math.Min(p.Y, end.Y);
                maxX = Math.Max(p.X, end.X); maxY = Math.Max(p.Y, end.Y);
                if (plan.Action == "mark")
                {
                    // Accept reversed corners too; negative widths would throw.
                    var rect = new Rectangle
                    {
                        Width = Math.Max(1, Math.Abs(end.X - p.X)), Height = Math.Max(1, Math.Abs(end.Y - p.Y)),
                        RadiusX = 6, RadiusY = 6, Stroke = Ink, StrokeThickness = 3
                    };
                    Canvas.SetLeft(rect, minX); Canvas.SetTop(rect, minY);
                    elements.Add(rect);
                }
                else
                    // A Line carries absolute canvas coordinates; do not offset it
                    // with Canvas.Left/Top or it would be drawn twice as far.
                    elements.Add(new Line { X1 = p.X, Y1 = p.Y, X2 = end.X, Y2 = end.Y, Stroke = Ink, StrokeThickness = 3 });
            }
            if (!plan.HasEnd || plan.Action == "drag")
            {
                var ring = new Ellipse { Width = 32, Height = 32, Stroke = Ink, StrokeThickness = 3 };
                Canvas.SetLeft(ring, p.X - 16); Canvas.SetTop(ring, p.Y - 16);
                minX = Math.Min(minX, p.X - 16); minY = Math.Min(minY, p.Y - 16);
                maxX = Math.Max(maxX, p.X + 16); maxY = Math.Max(maxY, p.Y + 16);
                elements.Add(ring);
            }
            if (elements.Count == 0) return;
            AddEntry(elements, new Rect(minX - 4, minY - 4, Math.Max(8, maxX - minX + 8), Math.Max(8, maxY - minY + 8)));
        }

        bool IsNumericChip(Plan plan, string text)
        {
            if (plan == null || plan.Action != "label" || String.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
                if (text[i] < '0' || text[i] > '9') return false;
            return true;
        }

        void AddBubble(Plan plan, string text, Area area, Point anchor)
        {
            double maxWidth = BubbleMaxWidth(canvas.Width);
            var block = new TextBlock
            {
                Text = text, FontSize = 13.5, FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                TextWrapping = TextWrapping.Wrap, MaxWidth = maxWidth, LineHeight = 19,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight
            };
            var label = new Border
            {
                CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 8, 12, 8),
                BorderThickness = new Thickness(1), Child = block, SnapsToDevicePixels = true
            };
            label.Measure(new Size(Math.Max(1, canvas.Width), Math.Max(1, canvas.Height)));
            double width = Math.Min(canvas.Width, Math.Max(0, label.DesiredSize.Width));
            double height = Math.Min(canvas.Height, Math.Max(0, label.DesiredSize.Height));
            double offset = plan != null && plan.Action == "label" ? 0 : 20;
            double x = Math.Max(0, Math.Min(anchor.X + offset, Math.Max(0, canvas.Width - width)));
            double y = Math.Max(0, Math.Min(anchor.Y + offset, Math.Max(0, canvas.Height - height)));
            bool numeric = IsNumericChip(plan, text);
            BubbleTone tone = numeric ? BubbleTone.Dark : SampleTone(area, x, y, width, height);
            ApplyTone(label, block, tone, !numeric);
            Canvas.SetLeft(label, x);
            Canvas.SetTop(label, y);
            AddEntry(new List<UIElement> { label }, new Rect(x, y, width, height));
        }

        void ApplyTone(Border label, TextBlock block, BubbleTone tone, bool shadow)
        {
            if (tone == BubbleTone.Dark)
            {
                label.Background = new SolidColorBrush(Color.FromArgb(240, 28, 32, 40));
                label.BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));
                block.Foreground = Brushes.White;
            }
            else
            {
                label.Background = new SolidColorBrush(Color.FromArgb(242, 250, 251, 253));
                label.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 11, 27, 46));
                block.Foreground = new SolidColorBrush(Color.FromRgb(27, 31, 39));
            }
            if (shadow)
                label.Effect = new DropShadowEffect
                {
                    BlurRadius = 14, ShadowDepth = 2, Direction = 270, Opacity = 0.28, Color = Color.FromRgb(11, 27, 46)
                };
        }

        // Sample the desktop behind the future bubble (the overlay excludes
        // itself from capture). Any failure keeps the safe dark bubble.
        BubbleTone SampleTone(Area area, double x, double y, double width, double height)
        {
            try
            {
                if (canvas.Width < 1 || canvas.Height < 1) return BubbleTone.Dark;
                double scaleX = area.Width / canvas.Width, scaleY = area.Height / canvas.Height;
                int px = area.Left + (int)Math.Floor(x * scaleX);
                int py = area.Top + (int)Math.Floor(y * scaleY);
                int pw = Math.Max(4, (int)Math.Ceiling(width * scaleX));
                int ph = Math.Max(4, (int)Math.Ceiling(height * scaleY));
                pw = Math.Min(pw, area.Width); ph = Math.Min(ph, area.Height);
                if (pw < 4 || ph < 4) return BubbleTone.Dark;
                using (var bitmap = Win32.Capture(new Area(px, py, pw, ph)))
                {
                    if (bitmap == null || bitmap.Width < 1 || bitmap.Height < 1) return BubbleTone.Dark;
                    double sum = 0;
                    int count = 0;
                    int step = Math.Max(1, (int)Math.Sqrt((double)bitmap.Width * bitmap.Height / 256.0));
                    for (int yy = step / 2; yy < bitmap.Height; yy += step)
                        for (int xx = step / 2; xx < bitmap.Width; xx += step)
                        {
                            var pixel = bitmap.GetPixel(xx, yy);
                            sum += (0.2126 * pixel.R + 0.7152 * pixel.G + 0.0722 * pixel.B) / 255.0;
                            count++;
                        }
                    if (count == 0) return BubbleTone.Dark;
                    return ToneFor(sum / count);
                }
            }
            catch (Exception) { return BubbleTone.Dark; }
        }

        void Erase(Plan plan, Area area)
        {
            if (entries.Count == 0 || area != bounds) return;
            Rect region;
            if (plan.HasEnd)
                region = MapRect(area, plan.X, plan.Y, plan.X2, plan.Y2, canvas.Width, canvas.Height);
            else
            {
                var p = Map(area, plan.X, plan.Y, canvas.Width, canvas.Height);
                region = new Rect(p.X - 24, p.Y - 24, 48, 48);
            }
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (!region.IntersectsWith(entries[i].Bounds)) continue;
                foreach (var element in entries[i].Elements) canvas.Children.Remove(element);
                entries.RemoveAt(i);
            }
            if (entries.Count == 0)
            {
                fade.Stop();
                if (IsVisible) Hide();
            }
        }

        Entry AddEntry(UIElement element, Rect region)
        {
            return AddEntry(new List<UIElement> { element }, region);
        }

        Entry AddEntry(List<UIElement> elements, Rect region)
        {
            var entry = new Entry { Bounds = region };
            foreach (var element in elements)
            {
                entry.Elements.Add(element);
                canvas.Children.Add(element);
            }
            entries.Add(entry);
            return entry;
        }

        public void ClearMark()
        {
            fade.Stop();
            canvas.Children.Clear();
            entries.Clear();
            if (IsVisible) Hide();
        }
    }
}
