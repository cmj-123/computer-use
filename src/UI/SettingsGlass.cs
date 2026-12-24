using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Point = System.Windows.Point;
using Rectangle = System.Drawing.Rectangle;

namespace ComputerUse
{
    // Frosted "liquid glass" pane for the settings window: samples the
    // desktop behind the rounded window, blurs it to a small texture and
    // tints it. Falls back to a static pastel glass bitmap when excluded
    // capture is unavailable, so the dialog never depends on screen capture.
    internal sealed class SettingsGlass
    {
        const int Cols = 96, Rows = 112;
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        readonly Window window;
        readonly FrameworkElement surface;
        readonly DispatcherTimer delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        bool closed, sampling, excluded;
        int failures;

        internal SettingsGlass(Window window, FrameworkElement surface)
        {
            this.window = window;
            this.surface = surface;
            window.SourceInitialized += delegate
            {
                try { excluded = SetWindowDisplayAffinity(new WindowInteropHelper(window).Handle, 0x11); }
                catch (Exception) { excluded = false; }
            };
            window.Loaded += delegate { delay.Stop(); delay.Start(); };
            window.LocationChanged += delegate { Arm(); };
            window.SizeChanged += delegate { Arm(); };
            window.Closed += delegate { closed = true; delay.Stop(); };
            delay.Tick += delegate { delay.Stop(); Refresh(); };
        }

        void Arm()
        {
            if (closed) return;
            delay.Stop();
            delay.Start();
        }

        async void Refresh()
        {
            if (closed || sampling || !window.IsVisible || window.WindowState == WindowState.Minimized || !excluded) return;
            try
            {
                Point topLeft = window.PointToScreen(new Point(0, 0));
                Point bottomRight = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
                int x = (int)topLeft.X, y = (int)topLeft.Y;
                int w = (int)(bottomRight.X - topLeft.X), h = (int)(bottomRight.Y - topLeft.Y);
                if (w < 80 || h < 80) return;
                sampling = true;
                byte[] pixels = await Task.Run(delegate
                {
                    try
                    {
                        using (Bitmap capture = Win32.Capture(new Rectangle(x, y, w, h))) return Texture(capture);
                    }
                    catch (Exception) { return null; }
                });
                sampling = false;
                if (closed) return;
                if (pixels == null)
                {
                    if (++failures >= 2)
                    {
                        excluded = false;
                        surface.SetValue(Panel.BackgroundProperty, StaticBrush());
                    }
                    return;
                }
                failures = 0;
                BitmapSource frame = BitmapSource.Create(Cols, Rows, 96, 96, PixelFormats.Bgr32, null, pixels, Cols * 4);
                frame.Freeze();
                var brush = new ImageBrush(frame) { Stretch = Stretch.Fill };
                brush.Freeze();
                surface.SetValue(Panel.BackgroundProperty, brush);
            }
            catch (Exception) { sampling = false; }
        }

        internal static ImageBrush StaticBrush()
        {
            using (Bitmap synthetic = SyntheticScreen())
            {
                byte[] pixels = Texture(synthetic);
                BitmapSource frame = BitmapSource.Create(Cols, Rows, 96, 96, PixelFormats.Bgr32, null, pixels, Cols * 4);
                frame.Freeze();
                var brush = new ImageBrush(frame) { Stretch = Stretch.Fill };
                brush.Freeze();
                return brush;
            }
        }

        static Bitmap SyntheticScreen()
        {
            var bitmap = new Bitmap(360, 400, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            using (var background = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 360, 400),
                System.Drawing.Color.FromArgb(226, 236, 250), System.Drawing.Color.FromArgb(238, 233, 250), 35f))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillRectangle(background, 0, 0, 360, 400);
                using (var blue = new SolidBrush(System.Drawing.Color.FromArgb(150, 96, 165, 255))) g.FillEllipse(blue, -60, -40, 300, 240);
                using (var violet = new SolidBrush(System.Drawing.Color.FromArgb(130, 170, 150, 255))) g.FillEllipse(violet, 190, 60, 250, 260);
                using (var teal = new SolidBrush(System.Drawing.Color.FromArgb(120, 120, 225, 230))) g.FillEllipse(teal, -30, 270, 280, 210);
                using (var warm = new SolidBrush(System.Drawing.Color.FromArgb(110, 255, 235, 210))) g.FillEllipse(warm, 160, -60, 240, 200);
            }
            return bitmap;
        }

        static byte[] Texture(Bitmap source)
        {
            byte[] rgb = new byte[Cols * Rows * 3];
            using (var small = new Bitmap(Cols, Rows, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(small))
                using (var attributes = new ImageAttributes())
                {
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(source, new Rectangle(0, 0, Cols, Rows), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
                }
                var bits = small.LockBits(new Rectangle(0, 0, Cols, Rows), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                try
                {
                    for (int y = 0; y < Rows; y++)
                        Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), rgb, y * Cols * 3, Cols * 3);
                }
                finally { small.UnlockBits(bits); }
            }
            // Two separable box passes approximate the frosted blur.
            byte[] buffer = new byte[rgb.Length];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 0; y < Rows; y++)
                    for (int x = 0; x < Cols; x++)
                    {
                        int r = 0, g = 0, b = 0;
                        for (int k = -2; k <= 2; k++)
                        {
                            int sx = Math.Max(0, Math.Min(Cols - 1, x + k));
                            int i = (y * Cols + sx) * 3;
                            b += rgb[i]; g += rgb[i + 1]; r += rgb[i + 2];
                        }
                        int o = (y * Cols + x) * 3;
                        buffer[o] = (byte)(b / 5); buffer[o + 1] = (byte)(g / 5); buffer[o + 2] = (byte)(r / 5);
                    }
                for (int y = 0; y < Rows; y++)
                    for (int x = 0; x < Cols; x++)
                    {
                        int r = 0, g = 0, b = 0;
                        for (int k = -2; k <= 2; k++)
                        {
                            int sy = Math.Max(0, Math.Min(Rows - 1, y + k));
                            int i = (sy * Cols + x) * 3;
                            b += buffer[i]; g += buffer[i + 1]; r += buffer[i + 2];
                        }
                        int o = (y * Cols + x) * 3;
                        rgb[o] = (byte)(b / 5); rgb[o + 1] = (byte)(g / 5); rgb[o + 2] = (byte)(r / 5);
                    }
            }
            // Frosted white wash, top-left sheen and a cool bottom-right haze.
            byte[] bgra = new byte[Cols * Rows * 4];
            for (int y = 0; y < Rows; y++)
                for (int x = 0; x < Cols; x++)
                {
                    int i = (y * Cols + x) * 3;
                    int o = (y * Cols + x) * 4;
                    double nx = x / (double)(Cols - 1), ny = y / (double)(Rows - 1);
                    double b = rgb[i], g = rgb[i + 1], r = rgb[i + 2];
                    const double frost = 0.60;
                    double outR = r + (255 - r) * frost;
                    double outG = g + (255 - g) * frost;
                    double outB = b + (255 - b) * frost;
                    double dx = nx - 0.14, dy = ny - 0.04;
                    double sheen = Math.Max(0, 1.0 - Math.Sqrt(dx * dx + dy * dy) / 0.68);
                    double add = sheen * sheen * 26.0;
                    outR += add; outG += add; outB += add * 1.02;
                    double cool = Math.Max(0, nx * 0.45 + ny * 0.55 - 0.58) * 18.0;
                    outB += cool; outG += cool * 0.35;
                    bgra[o] = (byte)Math.Max(0, Math.Min(255, outB));
                    bgra[o + 1] = (byte)Math.Max(0, Math.Min(255, outG));
                    bgra[o + 2] = (byte)Math.Max(0, Math.Min(255, outR));
                    bgra[o + 3] = 255;
                }
            return bgra;
        }
    }
}
