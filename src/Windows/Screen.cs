using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace ComputerUse
{
    internal sealed class ScreenObservation : IDisposable
    {
        public Bitmap Bitmap;
        public string DataUrl;
        public string ForegroundTitle;
        public IntPtr Foreground;
        public Rectangle Area;
        public WindowSurface[] Surfaces { get; set; }
        public SceneMap Scene { get; set; }
        public void Dispose() { if (Bitmap != null) Bitmap.Dispose(); }
    }

    internal interface IScreenSource
    {
        Rectangle Area { get; }
        ScreenObservation Capture();
    }

    // A scoped capture has no global desktop fallback. It may be observed
    // again before accepting a write or a final answer.
    internal interface IIsolatedSource : IScreenSource { }

    internal sealed class DesktopSource : IStreamingSource
    {
        readonly AppSettings settings;
        public DesktopSource(AppSettings settings) { this.settings = settings; }
        public Rectangle Area { get { return Screen.Area(settings.Display); } }
        public ScreenObservation Capture() { return Screen.Capture(settings); }
        public ScreenObservation Capture(FrameEncoder encoder) { return Screen.Capture(settings,encoder); }
    }

    internal static class Screen
    {
        public static Rectangle Area(string device)
        {
            if (String.IsNullOrEmpty(device)) return Win32.VirtualScreen;
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
                if (screen.DeviceName == device) return screen.Bounds;
            throw new UserError("所选显示器已断开，请重新选择屏幕。");
        }

        public static ScreenObservation Capture(AppSettings settings, FrameEncoder encoder = null)
        {
            Rectangle area = Area(settings.Display);
            var foreground = Win32.GetForegroundWindow();
            string title = Win32.OnDisplay(foreground, settings.Display) ? Win32.ForegroundTitle() : "焦点在其他显示器";
            var windows = settings.Independent ? WindowSurface.Visible(area,false).ToArray() : null;
            var bitmap = Win32.Capture(area);
            try
            {
                var shot = Encode(settings,bitmap,area,foreground,title,encoder);
                shot.Surfaces = windows;
                return shot;
            }
            catch { bitmap.Dispose(); throw; }
        }

        static readonly ImageCodecInfo jpeg = Array.Find(ImageCodecInfo.GetImageEncoders(),c => c.MimeType == "image/jpeg");

        internal static ScreenObservation Encode(AppSettings settings, Bitmap bitmap, Rectangle area, IntPtr foreground, string title,
            FrameEncoder encoder = null)
        {
            var shot = new ScreenObservation { Bitmap = bitmap, Area = area, Foreground = foreground, ForegroundTitle = title };
            Bitmap image = bitmap;
            try
            {
                if (bitmap.Width > settings.VisionMaxWidth)
                {
                    int height = Math.Max(1,(int)Math.Round(bitmap.Height * (double)settings.VisionMaxWidth / bitmap.Width));
                    image = new Bitmap(settings.VisionMaxWidth,height,PixelFormat.Format24bppRgb);
                    using (Graphics g = Graphics.FromImage(image)) g.DrawImage(bitmap,new Rectangle(0,0,image.Width,image.Height));
                }
                if (encoder != null && encoder.Match(image,settings))
                {
                    shot.Scene = encoder.Scene; shot.DataUrl = encoder.Data;
                    return shot;
                }
                shot.Scene = settings.Independent ? new SceneMap(image) : null;
                using (var stream = new MemoryStream())
                {
                    if (jpeg == null) image.Save(stream,ImageFormat.Jpeg);
                    else using (var parameters = new EncoderParameters(1))
                    {
                        parameters.Param[0] = new EncoderParameter(Encoder.Quality,(long)settings.VisionJpegQuality);
                        image.Save(stream,jpeg,parameters);
                    }
                    shot.DataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(stream.GetBuffer(),0,(int)stream.Length);
                }
                if (encoder != null) encoder.Store(shot.DataUrl,shot.Scene);
                return shot;
            }
            finally { if (!Object.ReferenceEquals(image,bitmap)) image.Dispose(); }
        }
    }
}
