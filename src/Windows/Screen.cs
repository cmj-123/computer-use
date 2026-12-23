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
        public Rectangle Area;
        public void Dispose() { if (Bitmap != null) Bitmap.Dispose(); }
    }

    internal static class Screen
    {
        public static ScreenObservation Capture(AppSettings settings)
        {
            Rectangle area = Win32.VirtualScreen;
            Bitmap bitmap = Win32.Capture(area);
            string dataUrl;
            using (var stream = new MemoryStream())
            {
                Bitmap image = bitmap;
                if (bitmap.Width > settings.VisionMaxWidth)
                {
                    int height = Math.Max(1, (int)Math.Round(bitmap.Height * (double)settings.VisionMaxWidth / bitmap.Width));
                    image = new Bitmap(settings.VisionMaxWidth, height);
                    using (Graphics g = Graphics.FromImage(image))
                    {
                        g.DrawImage(bitmap, new Rectangle(0, 0, image.Width, image.Height));
                    }
                }
                ImageCodecInfo jpeg = null;
                foreach (ImageCodecInfo codec in ImageCodecInfo.GetImageEncoders())
                    if (codec.MimeType == "image/jpeg") { jpeg = codec; break; }
                if (jpeg == null) image.Save(stream, ImageFormat.Jpeg);
                else
                {
                    var parameters = new EncoderParameters(1);
                    parameters.Param[0] = new EncoderParameter(Encoder.Quality, (long)settings.VisionJpegQuality);
                    image.Save(stream, jpeg, parameters);
                    parameters.Dispose();
                }
                if (!Object.ReferenceEquals(image, bitmap)) image.Dispose();
                dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(stream.ToArray());
            }
            return new ScreenObservation { Bitmap = bitmap, DataUrl = dataUrl, Area = area, ForegroundTitle = Win32.ForegroundTitle() };
        }
    }
}
