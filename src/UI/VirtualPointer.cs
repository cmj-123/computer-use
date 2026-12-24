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
    // A click-through sprite. Only this small surface moves, never the hardware
    // cursor. The tip is positioned in physical pixels across mixed-DPI screens.
    internal sealed class VirtualPointer : Window
    {
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        readonly Ellipse ripple;
        readonly Border tag;
        readonly TextBlock label;
        readonly IntPtr handle;
        readonly NativePopup menu;
        internal int ShellMenus {get;private set;}
        internal int NativeMenus { get; private set; }
        internal void HideMenu() { menu.Dispose(); }
        internal void ShowMenu(ShellTransfer.CommandMenu command)
        {
            if(menu.Show(Position,command)) {NativeMenus++; if(command!=null) ShellMenus++;}
        }
        readonly ScaleTransform direction = new ScaleTransform(1,1);
        readonly ScaleTransform upright = new ScaleTransform(1,1);
        internal string Caption { get { return tag.Visibility == Visibility.Visible ? label.Text : ""; } }
        int generation;
        internal Pixel Position { get; private set; }
        internal int Visits { get; private set; }

        public VirtualPointer()
        {
            Title = "Computer Use · 独立指针";
            Width = 144; Height = 70;
            WindowStyle = WindowStyle.None; AllowsTransparency = true;
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Topmost = true; ShowActivated = false; IsHitTestVisible = false;
            Background = Brushes.Transparent;
            var art = new Canvas { Width = Width, Height = Height, RenderTransformOrigin = new Point(.5,.5),
                RenderTransform = direction };
            ripple = new Ellipse { Width = 30, Height = 30, Opacity = 0, StrokeThickness = 1.8,
                Stroke = new SolidColorBrush(Color.FromRgb(99,82,236)),
                Fill = new SolidColorBrush(Color.FromArgb(46,110,98,235)), RenderTransformOrigin = new Point(.5,.5) };
            Canvas.SetLeft(ripple,3); Canvas.SetTop(ripple,3);
            art.Children.Add(ripple);
            var arrow = new Path
            {
                Data = Geometry.Parse("M18,18 Q17,16 19,17 L40,27 Q42.4,28.2 39.4,29.5 L31.5,31.4 Q30.6,31.6 30.3,32.5 L27.3,40.7 Q26.1,43 25,40.4 Z"),
                Fill = new LinearGradientBrush(Color.FromRgb(80,148,255),Color.FromRgb(91,52,222),70),
                Stroke = Brushes.White, StrokeThickness = 1.7, StrokeLineJoin = PenLineJoin.Round,
                Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 1.7, Opacity = .42, Color = Color.FromRgb(29,21,78) }
            };
            art.Children.Add(arrow);
            label = new TextBlock {
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"), FontSize = 11.5,
                FontWeight = FontWeights.Medium, Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 82
            };
            tag = new Border {
                Child = label, Padding = new Thickness(8,2,8,3), CornerRadius = new CornerRadius(11),
                Background = new LinearGradientBrush(Color.FromRgb(80,99,220),Color.FromRgb(93,63,201),40),
                BorderBrush = new SolidColorBrush(Color.FromArgb(165,255,255,255)), BorderThickness = new Thickness(.75),
                Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = .26, Color = Color.FromRgb(36,18,98) },
                Visibility = Visibility.Collapsed, RenderTransformOrigin = new Point(.5,.5), RenderTransform = upright
            };
            Canvas.SetLeft(tag,35); Canvas.SetTop(tag,37); art.Children.Add(tag);
            Content = art;
            handle = new WindowInteropHelper(this).EnsureHandle();
            menu=new NativePopup(handle);
            Closed+=delegate { menu.Dispose(); };
            Win32.ExcludeOverlay(handle);
        }

        // Keep the arrow and its caption inside the destination monitor.
        // Mirror only the artwork; the logical hotspot never moves.
        internal Pixel Origin(Pixel p, System.Drawing.Rectangle screen, double sx, double sy)
        {
            bool left = p.X+(Width-18)*sx > screen.Right && p.X-screen.Left > screen.Right-p.X;
            bool up = p.Y+(Height-18)*sy > screen.Bottom && p.Y-screen.Top > screen.Bottom-p.Y;
            direction.ScaleX = upright.ScaleX = left ? -1 : 1;
            direction.ScaleY = upright.ScaleY = up ? -1 : 1;
            return new Pixel(p.X-(int)Math.Round((left ? Width-18 : 18)*sx),
                p.Y-(int)Math.Round((up ? Height-18 : 18)*sy));
        }

        void Place(Pixel p)
        {
            var source = HwndSource.FromHwnd(handle);
            if (source == null || source.CompositionTarget == null) return;
            var transform = source.CompositionTarget.TransformToDevice;
            var origin = Origin(p,System.Windows.Forms.Screen.FromPoint(p).Bounds,transform.M11,transform.M22);
            SetWindowPos(handle,IntPtr.Zero,origin.X,origin.Y,0,0,0x15);
            Position = p;
        }

        public async Task Visit(Pixel target, bool press, Action check)
        {
            check();
            int current = ++generation;
            if (Position != target) tag.Visibility = Visibility.Collapsed;
            bool animate = SystemParameters.ClientAreaAnimation;
            if (IsVisible && animate && Position != target)
            {
                var from = Position;
                double dx = target.X-from.X, dy = target.Y-from.Y;
                double ms = Math.Min(174, 64 + Math.Sqrt(dx*dx + dy*dy) * .067);
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed.TotalMilliseconds < ms)
                {
                    check();
                    if (generation != current) throw new OperationCanceledException();
                    double t = clock.Elapsed.TotalMilliseconds/ms;
                    t = t*t*(3-2*t);
                    Place(new Pixel(from.X+(int)Math.Round(t*dx),from.Y+(int)Math.Round(t*dy)));
                    await Task.Delay(12);
                }
            }
            check();
            if (generation != current) throw new OperationCanceledException();
            Place(target);
            if (!IsVisible) { Show(); Place(target); }
            Win32.ExcludeOverlay(handle);
            Visits++;
            if (press && animate)
            {
                var zoom = new ScaleTransform(.36,.36);
                ripple.RenderTransform = zoom;
                var duration = TimeSpan.FromMilliseconds(360);
                var grow = new DoubleAnimation(.28,1.12,duration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
                zoom.BeginAnimation(ScaleTransform.ScaleXProperty,grow);
                zoom.BeginAnimation(ScaleTransform.ScaleYProperty,grow);
                ripple.BeginAnimation(OpacityProperty,new DoubleAnimation(1,0,duration));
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
            tag.Visibility = Visibility.Collapsed;
            if (IsVisible) Hide();
        }
    }
}