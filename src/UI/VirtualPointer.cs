using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Pixel = System.Drawing.Point;

namespace ComputerUse
{
    // A click-through black mouse sprite. Only this small surface moves, never
    // the hardware cursor. The tip is positioned in physical pixels across
    // mixed-DPI screens. The first time it appears in a task it runs out from
    // beside the assistant's floating island (Home), then glides along a soft
    // curve with a fading trail so every movement stays visible.
    internal sealed class VirtualPointer : Window
    {
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        readonly Ellipse ripple;
        readonly Border tag;
        readonly TextBlock label;
        readonly IntPtr handle;
        HwndSource source;
        readonly NativePopup menu;
        readonly PointerTrail trail = new PointerTrail();
        Path leftKey;
        Rectangle wheel;
        static readonly Brush KeyIdleBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
        static readonly Brush KeyPressedBrush = new SolidColorBrush(Color.FromArgb(210, 255, 255, 255));
        static readonly Brush WheelIdleBrush = new SolidColorBrush(Color.FromRgb(154, 161, 172));
        static readonly Brush WheelPressedBrush = Brushes.White;
        internal int ShellMenus { get; private set; }
        internal int NativeMenus { get; private set; }
        internal void HideMenu() { menu.Dispose(); }
        internal void ShowMenu(ShellTransfer.CommandMenu command)
        {
            if (menu.Show(Position, command)) { NativeMenus++; if (command != null) ShellMenus++; }
        }
        readonly ScaleTransform direction = new ScaleTransform(1, 1);
        readonly ScaleTransform upright = new ScaleTransform(1, 1);
        internal string Caption { get { return tag.Visibility == Visibility.Visible ? label.Text : ""; } }
        int generation;
        bool holding;
        // Physical pixel rectangle of the assistant island; null falls back to
        // a point near the top of the target monitor.
        internal Func<System.Drawing.Rectangle> Home { get; set; }
        internal Pixel Position { get; private set; }
        internal int Visits { get; private set; }
        internal int Presses { get; private set; }
        internal bool Holding { get { return holding; } }
        internal int TrailPoints { get { return trail.Count; } }
        internal bool TrailVisible { get { return trail.Active; } }

        public VirtualPointer()
        {
            Title = "Computer Use · 独立指针";
            Width = 144; Height = 70;
            WindowStyle = WindowStyle.None; AllowsTransparency = true;
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Topmost = true; ShowActivated = false; IsHitTestVisible = false;
            Background = Brushes.Transparent;
            var art = new Canvas
            {
                Width = Width, Height = Height, RenderTransformOrigin = new Point(.5, .5),
                RenderTransform = direction
            };
            ripple = new Ellipse
            {
                Width = 30, Height = 30, Opacity = 0, StrokeThickness = 2,
                Stroke = new SolidColorBrush(Color.FromArgb(240, 250, 251, 253)),
                Fill = new SolidColorBrush(Color.FromArgb(42, 17, 20, 24)),
                RenderTransformOrigin = new Point(.5, .5)
            };
            Canvas.SetLeft(ripple, 3); Canvas.SetTop(ripple, 3);
            art.Children.Add(ripple);
            art.Children.Add(BuildMouse());
            label = new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"), FontSize = 11.5,
                FontWeight = FontWeights.Medium, Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 82
            };
            tag = new Border
            {
                Child = label, Padding = new Thickness(8, 2, 8, 3), CornerRadius = new CornerRadius(9),
                Background = new LinearGradientBrush(Color.FromRgb(42, 46, 54), Color.FromRgb(18, 20, 25), 90),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), BorderThickness = new Thickness(.75),
                Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = .3, Color = Colors.Black },
                Visibility = Visibility.Collapsed, RenderTransformOrigin = new Point(.5, .5), RenderTransform = upright
            };
            Canvas.SetLeft(tag, 40); Canvas.SetTop(tag, 30); art.Children.Add(tag);
            Content = art;
            handle = new WindowInteropHelper(this).EnsureHandle();
            source = HwndSource.FromHwnd(handle);
            menu = new NativePopup(handle);
            Closed += delegate { menu.Dispose(); trail.Close(); };
            Win32.ExcludeOverlay(handle);
            ApplyHolding();
        }

        // A top-down black mouse tilted towards its hotspot at (0,0). A white
        // rim keeps it readable on dark desktops; the left button and wheel
        // brighten while dragging.
        FrameworkElement BuildMouse()
        {
            var mouse = new Canvas { Width = 48, Height = 52, RenderTransform = new RotateTransform(-36, 0, 0) };
            var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            fill.GradientStops.Add(new GradientStop(Color.FromRgb(58, 63, 71), 0));
            fill.GradientStops.Add(new GradientStop(Color.FromRgb(12, 14, 18), .52));
            fill.GradientStops.Add(new GradientStop(Color.FromRgb(27, 30, 36), 1));
            var body = new Path
            {
                Data = Geometry.Parse("M0,0 C-2.7,0 -10.5,5.2 -10.5,16 C-10.5,27.5 -7,36.5 0,36.5 C7,36.5 10.5,27.5 10.5,16 C10.5,5.2 2.7,0 0,0 Z"),
                Fill = fill,
                Stroke = new SolidColorBrush(Color.FromArgb(240, 255, 255, 255)), StrokeThickness = 1.3,
                StrokeLineJoin = PenLineJoin.Round,
                Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 1.5, Opacity = .45, Color = Colors.Black }
            };
            mouse.Children.Add(body);
            leftKey = new Path
            {
                Data = Geometry.Parse("M0,1.5 C-2.3,1.5 -9,5.9 -9.4,14.2 L-0.5,14.2 Z"),
                Fill = KeyIdleBrush
            };
            mouse.Children.Add(leftKey);
            mouse.Children.Add(new Line
            {
                X1 = 0, Y1 = 1.6, X2 = 0, Y2 = 15.4,
                Stroke = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)), StrokeThickness = 1,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            });
            wheel = new Rectangle
            {
                Width = 3.2, Height = 6.4, RadiusX = 1.6, RadiusY = 1.6, Fill = WheelIdleBrush,
                Stroke = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)), StrokeThickness = .5
            };
            Canvas.SetLeft(wheel, -1.6); Canvas.SetTop(wheel, 6.2);
            mouse.Children.Add(wheel);
            var shine = new Ellipse { Width = 11, Height = 3.2, Fill = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)) };
            Canvas.SetLeft(shine, -5.5); Canvas.SetTop(shine, 29);
            mouse.Children.Add(shine);
            Canvas.SetLeft(mouse, 18); Canvas.SetTop(mouse, 18);
            return mouse;
        }

        void ApplyHolding()
        {
            leftKey.Fill = holding ? KeyPressedBrush : KeyIdleBrush;
            wheel.Fill = holding ? WheelPressedBrush : WheelIdleBrush;
        }

        internal void Release()
        {
            if (!holding) return;
            holding = false;
            ApplyHolding();
        }

        // Keep the mouse and its caption inside the destination monitor.
        // Mirror only the artwork; the logical hotspot never moves.
        internal Pixel Origin(Pixel p, System.Drawing.Rectangle screen, double sx, double sy)
        {
            bool left = p.X + (Width - 18) * sx > screen.Right && p.X - screen.Left > screen.Right - p.X;
            bool up = p.Y + (Height - 18) * sy > screen.Bottom && p.Y - screen.Top > screen.Bottom - p.Y;
            direction.ScaleX = upright.ScaleX = left ? -1 : 1;
            direction.ScaleY = upright.ScaleY = up ? -1 : 1;
            return new Pixel(p.X - (int)Math.Round((left ? Width - 18 : 18) * sx),
                p.Y - (int)Math.Round((up ? Height - 18 : 18) * sy));
        }

        void Place(Pixel p)
        {
            if (source == null) source = HwndSource.FromHwnd(handle);
            if (source != null && source.CompositionTarget != null)
            {
                var transform = source.CompositionTarget.TransformToDevice;
                var origin = Origin(p, System.Windows.Forms.Screen.FromPoint(p).Bounds, transform.M11, transform.M22);
                SetWindowPos(handle, IntPtr.Zero, origin.X, origin.Y, 0, 0, 0x15);
            }
            // Keep the logical position exact even if the handle is between
            // messages; checks and live tests rely on it matching the target.
            Position = p;
        }

        // Shortest safe distance from the island's outline, just outside it.
        internal static Pixel LaunchPoint(System.Drawing.Rectangle home, Pixel target)
        {
            if (home.Width < 4 || home.Height < 4) return target;
            int gapX = target.X < home.Left ? home.Left - target.X : target.X > home.Right ? target.X - home.Right : 0;
            int gapY = target.Y < home.Top ? home.Top - target.Y : target.Y > home.Bottom ? target.Y - home.Bottom : 0;
            const int margin = 10;
            Pixel p;
            if (gapX == 0 && gapY == 0)
            {
                // Target lies behind the island: slip out under its lower edge.
                p = new Pixel(Clamp(target.X, home.Left + 24, home.Right - 24), home.Bottom + margin);
            }
            else if (gapY >= gapX)
            {
                int x = Clamp(target.X, home.Left + 24, home.Right - 24);
                p = new Pixel(x, target.Y < home.Top ? home.Top - margin : home.Bottom + margin);
            }
            else
            {
                int y = Clamp(target.Y, home.Top + 8, home.Bottom - 8);
                p = new Pixel(target.X < home.Left ? home.Left - margin : home.Right + margin, y);
            }
            // Never start on top of the destination (e.g. a target right next
            // to the island): step further outside along the same side.
            if (Math.Abs(p.X - target.X) + Math.Abs(p.Y - target.Y) < 14)
            {
                int dx = p.X - Clamp(target.X, home.Left + 24, home.Right - 24);
                int dy = p.Y - Clamp(target.Y, home.Top + 8, home.Bottom - 8);
                if (dy != 0) p.Y += dy > 0 ? 16 : -16;
                else if (dx != 0) p.X += dx > 0 ? 16 : -16;
                else p.Y = home.Bottom + margin + 16;
            }
            return p;
        }

        static int Clamp(int value, int low, int high)
        {
            if (low > high) return (low + high) / 2;
            return Math.Max(low, Math.Min(high, value));
        }

        Pixel StartPoint(Pixel target)
        {
            System.Drawing.Rectangle home = Home != null ? Home() : System.Drawing.Rectangle.Empty;
            if (home.Width > 2 && home.Height > 2) return LaunchPoint(home, target);
            var monitor = System.Windows.Forms.Screen.FromPoint(target).Bounds;
            return new Pixel(monitor.Left + monitor.Width / 2, monitor.Top + Math.Max(24, monitor.Height / 8));
        }

        // Longer trips run a little longer so the path stays readable, with a
        // lower bound for short hops and a ceiling so steps never feel sluggish.
        internal static double MoveDuration(double distance)
        {
            return Math.Max(220, Math.Min(720, 150 + Math.Max(0, distance) * 0.45));
        }

        internal static double Ease(double u)
        {
            u = Math.Max(0, Math.Min(1, u));
            return u < 0.5 ? 4 * u * u * u : 1 - Math.Pow(-2 * u + 2, 3) / 2;
        }

        // Quadratic curve through a control point pushed sideways from the
        // midpoint. Launching from the island arcs wider than later hops.
        internal static Pixel PathPoint(Pixel from, Pixel target, double t, bool launch)
        {
            if (t <= 0) return from;
            if (t >= 1) return target;
            double dx = target.X - from.X, dy = target.Y - from.Y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist < 1) return target;
            double nx = -dy / dist, ny = dx / dist;
            double bend = launch ? Math.Min(84.0, dist * 0.16) : Math.Min(26.0, dist * 0.07);
            double side = dx >= 0 ? -1.0 : 1.0;
            double cx = from.X + dx * 0.5 + nx * bend * side;
            double cy = from.Y + dy * 0.5 + ny * bend * side;
            double u = 1 - t;
            return new Pixel((int)Math.Round(u * u * from.X + 2 * u * t * cx + t * t * target.X),
                (int)Math.Round(u * u * from.Y + 2 * u * t * cy + t * t * target.Y));
        }

        void Ripple()
        {
            var zoom = new ScaleTransform(.36, .36);
            ripple.RenderTransform = zoom;
            var duration = TimeSpan.FromMilliseconds(360);
            var grow = new DoubleAnimation(.28, 1.12, duration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            ripple.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, duration));
        }

        public async Task Visit(Pixel target, bool press, Action check, bool held = false)
        {
            check();
            int current = ++generation;
            if (Position != target) tag.Visibility = Visibility.Collapsed;
            holding = held;
            ApplyHolding();
            bool animate = SystemParameters.ClientAreaAnimation;
            bool launch = !IsVisible && animate;
            Pixel from;
            if (launch)
            {
                from = StartPoint(target);
                // Move the handle before showing it so nothing flashes at the
                // default window origin; then it runs out from beside the island.
                Place(from);
                Show();
                Place(from);
                Win32.ExcludeOverlay(handle);
            }
            else if (!IsVisible)
            {
                // Reduced-motion systems place the mouse straight on the target.
                from = target;
                Place(target);
                Show();
                Place(target);
                Win32.ExcludeOverlay(handle);
            }
            else from = Position;
            try
            {
                if (animate && from != target)
                {
                    var monitor = System.Windows.Forms.Screen.FromPoint(target).Bounds;
                    trail.Begin(monitor, from);
                    double dx = target.X - from.X, dy = target.Y - from.Y;
                    double ms = MoveDuration(Math.Sqrt(dx * dx + dy * dy));
                    var clock = Stopwatch.StartNew();
                    while (true)
                    {
                        check();
                        if (generation != current) throw new OperationCanceledException();
                        double u = Math.Min(1, clock.Elapsed.TotalMilliseconds / ms);
                        var p = PathPoint(from, target, Ease(u), launch);
                        Place(p);
                        trail.Add(p);
                        if (u >= 1) break;
                        await Task.Delay(12);
                    }
                }
                check();
                if (generation != current) throw new OperationCanceledException();
                Place(target);
                if (!IsVisible) { Show(); Place(target); }
                Win32.ExcludeOverlay(handle);
                trail.End();
            }
            catch (Exception)
            {
                trail.Abort();
                throw;
            }
            Visits++;
            if (press)
            {
                Presses++;
                if (animate) Ripple();
            }
        }

        public void Describe(string destination, bool covered = false)
        {
            if (covered) destination = String.IsNullOrEmpty(destination) ? "后台操作" : "后台 · " + destination;
            if (String.IsNullOrEmpty(destination)) { tag.Visibility = Visibility.Collapsed; return; }
            label.Text = destination;
            tag.Visibility = Visibility.Visible;
        }

        public void Dismiss()
        {
            menu.Dispose();
            generation++;
            holding = false;
            ApplyHolding();
            trail.Abort();
            tag.Visibility = Visibility.Collapsed;
            if (IsVisible) Hide();
        }
    }
}
