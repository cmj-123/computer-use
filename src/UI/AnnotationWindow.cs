using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace ComputerUse
{
    internal sealed class AnnotationWindow : Window
    {
        const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOOLWINDOW = 0x80;
        const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

        Canvas canvas;
        public AnnotationWindow()
        {
            InitializeComponent();
            Loaded += delegate
            {
                var source = new WindowInteropHelper(this);
                int style = GetWindowLong(source.Handle, GWL_EXSTYLE);
                SetWindowLong(source.Handle, GWL_EXSTYLE, style | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
                SetWindowDisplayAffinity(source.Handle, WDA_EXCLUDEFROMCAPTURE);
            };
        }

        void InitializeComponent()
        {
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            WindowState = WindowState.Normal;
            var root = new Canvas { Background = Brushes.Transparent };
            Content = root;
            canvas = root;
        }

        public void ShowMark(Plan plan, string text)
        {
            canvas.Children.Clear();
            if (plan == null || !plan.HasPoint) return;
            double left = plan.X / 1000.0 * Math.Max(1, ActualWidth - 1);
            double top = plan.Y / 1000.0 * Math.Max(1, ActualHeight - 1);
            var ring = new Ellipse { Width = 32, Height = 32, Stroke = Brushes.DeepSkyBlue, StrokeThickness = 4 };
            Canvas.SetLeft(ring, left - 16); Canvas.SetTop(ring, top - 16); canvas.Children.Add(ring);
            if (plan.HasEnd)
            {
                var line = new Line { X1 = left, Y1 = top, X2 = plan.X2 / 1000.0 * ActualWidth, Y2 = plan.Y2 / 1000.0 * ActualHeight, Stroke = Brushes.DeepSkyBlue, StrokeThickness = 3 };
                canvas.Children.Add(line);
            }
            if (!String.IsNullOrWhiteSpace(text))
            {
                var label = new Border { Background = new SolidColorBrush(Color.FromArgb(220, 10, 22, 30)), CornerRadius = new CornerRadius(6), Padding = new Thickness(8) };
                label.Child = new System.Windows.Controls.TextBlock { Text = text, Foreground = Brushes.White, MaxWidth = 360, TextWrapping = System.Windows.TextWrapping.Wrap };
                Canvas.SetLeft(label, Math.Min(left + 20, Math.Max(0, ActualWidth - 380)));
                Canvas.SetTop(label, Math.Min(top + 20, Math.Max(0, ActualHeight - 80)));
                canvas.Children.Add(label);
            }
            if (!IsVisible) Show();
            ActivateOverlay();
        }

        public void ClearMark()
        {
            canvas.Children.Clear();
            if (IsVisible) Hide();
        }

        void ActivateOverlay() { Topmost = true; }
    }
}
