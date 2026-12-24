using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#if SYSTEM_OCR
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Windows.Foundation;
#endif

namespace ComputerUse
{
    internal static class Ocr
    {
        internal static string EvidenceText(string hints, int height = 1000)
        {
            // Windows may enumerate columns first. Join only fragments with
            // near-identical vertical centres, never the entire OCR transcript.
            var fragments = new System.Collections.Generic.List<Tuple<int,int,string>>();
            foreach (string line in hints.Split('\n'))
            {
                var match=System.Text.RegularExpressions.Regex.Match(line,@"^\[(\d{1,4}),(\d{1,4})\] (.+)");
                if (!match.Success) continue;
                fragments.Add(Tuple.Create(int.Parse(match.Groups[1].Value),int.Parse(match.Groups[2].Value),match.Groups[3].Value.Trim()));
            }
            int tolerance=Math.Min(14,6000/Math.Max(1,height));
            var lines = new StringBuilder();
            var sorted=fragments.OrderBy(p=>p.Item2).ToArray();
            for (int i=0; i<sorted.Length;)
            {
                int first=i++;
                while (i<sorted.Length && sorted[i].Item2-sorted[first].Item2<=tolerance) i++;
                var row=sorted.Skip(first).Take(i-first).OrderBy(p=>p.Item1);
                lines.AppendLine(String.Join(" ",row.Select(p=>p.Item3)));
            }
            return lines.ToString();
        }

        internal static string CleanLine(string value)
        {
            var text = new StringBuilder();
            for (int i=0; i<value.Length && text.Length < 128; i++)
            {
                char c = value[i];
                if (c == ' ' && i > 0 && i+1 < value.Length && IsCjk(value[i-1]) && IsCjk(value[i+1])) continue;
                if (!Char.IsControl(c)) text.Append(c);
            }
            return text.ToString();
        }

        static bool IsCjk(char value) { return value >= '\u3400' && value <= '\u9fff'; }
        public static Task<string> ReadFrameAsync(ScreenFrame frame,string locale,CancellationToken token)
        {
            // Decode exactly the image the model receives. A second capture
            // might show a newer scene, or an unrelated application.
            return Task.Run(async delegate {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (frame == null || !frame.DataUrl.StartsWith("data:image/jpeg;base64,",StringComparison.Ordinal)) return "";
                    byte[] data = Convert.FromBase64String(frame.DataUrl.Substring(frame.DataUrl.IndexOf(',')+1));
                    using (var memory = new MemoryStream(data,false))
                    using (var bitmap = new Bitmap(memory))
                        return await ReadAsync(bitmap,locale,token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { return ""; }
            },token);
        }

#if SYSTEM_OCR
        public static async Task<string> ReadAsync(Bitmap bitmap, string locale, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var language = new Language(locale);
            var engine = OcrEngine.TryCreateFromLanguage(language) ?? OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) return "";
            int width = bitmap.Width, height = bitmap.Height;
            if (Math.Max(width,height) > OcrEngine.MaxImageDimension || (long)width*height > 9000000) return "";
            var rect = new Rectangle(0,0,width,height);
            byte[] pixels = new byte[width*height*4];
            var bits = bitmap.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try
            {
                for (int y=0; y < height; y++)
                    Marshal.Copy(IntPtr.Add(bits.Scan0,bits.Stride*y),pixels,width*y*4,width*4);
            }
            finally { bitmap.UnlockBits(bits); }
            token.ThrowIfCancellationRequested();
            IBuffer buffer;
            using (var writer = new DataWriter()) { writer.WriteBytes(pixels); buffer = writer.DetachBuffer(); }
            using (var image = SoftwareBitmap.CreateCopyFromBuffer(buffer,BitmapPixelFormat.Bgra8,width,height,BitmapAlphaMode.Ignore))
            {
                var operation = engine.RecognizeAsync(image);
                var completion = new TaskCompletionSource<OcrResult>();
                operation.Completed = delegate(IAsyncOperation<OcrResult> job,AsyncStatus status)
                {
                    try
                    {
                        if (status == AsyncStatus.Canceled) completion.TrySetCanceled();
                        else completion.TrySetResult(job.GetResults());
                    }
                    catch (Exception e) { completion.TrySetException(e); }
                };
                OcrResult result;
                using (token.Register(delegate { try { operation.Cancel(); } catch { } }))
                    result = await completion.Task.ConfigureAwait(false);
                var text = new StringBuilder();
                foreach (var line in result.Lines)
                {
                    token.ThrowIfCancellationRequested();
                    if (line.Words.Count == 0 || String.IsNullOrWhiteSpace(line.Text)) continue;
                    int first = 0;
                    while (first < line.Words.Count && text.Length < 1450)
                    {
                        var box = line.Words[first].BoundingRect;
                        string fragment = line.Words[first++].Text;
                        while (first < line.Words.Count && fragment.Length < 128)
                        {
                            var next = line.Words[first];
                            double gap = next.BoundingRect.X-box.Right;
                            if (gap > Math.Max(next.BoundingRect.Height,box.Height)*.8) break;
                            bool number = fragment.Length > 0 && next.Text.Length > 0 &&
                                Char.IsDigit(fragment[fragment.Length-1]) && Char.IsDigit(next.Text[0]) && gap < box.Height*.40;
                            fragment += (number ? "" : " ") + next.Text;
                            box.Union(next.BoundingRect);
                            first++;
                        }
                        text.Append("[").Append(Coords.Scale(box.X + box.Width/2,width)).Append(",")
                            .Append(Coords.Scale(box.Y + box.Height/2,height)).Append("] ").AppendLine(CleanLine(fragment));
                    }
                    if (text.Length > 1450) break;
                }
                return text.ToString();
            }
        }
#else
        public static Task<string> ReadAsync(Bitmap bitmap, string locale, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult("");
        }
#endif
    }
}
