using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace ComputerUse
{
    // An on-demand close-up: the model names a permille region of the latest
    // frame, and the next request carries a sharper crop from the full-size
    // capture. Never invented pixels, never a second screen source.
    internal static class ZoomDetail
    {
        internal const int MinSizePm = 20;
        internal const int MaxEdge = 1024;
        internal const int MaxScale = 4;

        internal static Rectangle Pixels(Plan plan, int width, int height)
        {
            if (plan == null || plan.Action != "zoom" || width < 2 || height < 2) throw new InvalidAction();
            int left = (int)Math.Floor(plan.ZoomX * (double)width / 1000.0);
            int top = (int)Math.Floor(plan.ZoomY * (double)height / 1000.0);
            int right = (int)Math.Ceiling((plan.ZoomX + plan.ZoomW) * (double)width / 1000.0);
            int bottom = (int)Math.Ceiling((plan.ZoomY + plan.ZoomH) * (double)height / 1000.0);
            left = Math.Max(0, Math.Min(width - 1, left));
            top = Math.Max(0, Math.Min(height - 1, top));
            right = Math.Max(left + 1, Math.Min(width, right));
            bottom = Math.Max(top + 1, Math.Min(height, bottom));
            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        internal static Size OutputSize(int width, int height)
        {
            if (width < 1 || height < 1) throw new ArgumentOutOfRangeException();
            double edge = Math.Max(width, height);
            double scale = Math.Min(MaxScale, MaxEdge / edge);
            int w = Math.Max(1, (int)Math.Round(width * scale));
            int h = Math.Max(1, (int)Math.Round(height * scale));
            if (w > MaxEdge) w = MaxEdge;
            if (h > MaxEdge) h = MaxEdge;
            return new Size(w, h);
        }

        internal static string CropDataUrl(Bitmap source, Plan plan)
        {
            if (source == null) throw new InvalidAction();
            Rectangle region = Pixels(plan, source.Width, source.Height);
            if (region.Width < 8 || region.Height < 8) throw new InvalidAction();
            Size size = OutputSize(region.Width, region.Height);
            using (var target = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(target))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.DrawImage(source, new Rectangle(0, 0, size.Width, size.Height), region, GraphicsUnit.Pixel);
                }
                using (var stream = new MemoryStream())
                {
                    var codec = Array.Find(ImageCodecInfo.GetImageEncoders(), delegate(ImageCodecInfo c)
                    {
                        return c.MimeType == "image/jpeg";
                    });
                    if (codec == null) target.Save(stream, ImageFormat.Jpeg);
                    else using (var parameters = new EncoderParameters(1))
                    {
                        parameters.Param[0] = new EncoderParameter(Encoder.Quality, 92L);
                        target.Save(stream, codec, parameters);
                    }
                    return "data:image/jpeg;base64," + Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length);
                }
            }
        }
    }
}
