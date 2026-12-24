using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace ComputerUse
{
    // Result of one delayed capture, fed back into the task state and the
    // planner's "last result".
    internal sealed class CaptureOutcome
    {
        internal bool Success;       // captured and matched the expectation
        internal bool Verified;      // expect_change matched the observed change
        internal bool Changed;       // screen changed between arming and capture
        internal string Path = "";   // saved image, when a frame was captured
        internal int Width, Height;
        internal long Bytes;
        internal string Detail = "";
        internal string Method = "";
        internal string Signature = "";
        internal string Summary
        {
            get
            {
                string head = Success ? "延时截图成功" : "延时截图未通过验证";
                string where = Path.Length == 0 ? "" : "，已保存到 " + Path + (Bytes > 0 ? "（" + Width + "×" + Height + "，" + Bytes + " 字节）" : "");
                return head + where + (Detail.Length == 0 ? "" : "。" + Detail);
            }
        }
    }

    // Delayed screen capture used when an interface element disappears before
    // a normal look (for example a context menu). The built-in countdown works
    // with every screen source; external tools are only discovered and listed
    // as capabilities, never launched blindly.
    internal static class CaptureTools
    {
        internal sealed class Discovery
        {
            internal bool Builtin = true;
            internal readonly List<string> External = new List<string>();
            internal string ExternalDetail = "";
            internal string Describe()
            {
                string text = "延时截图方式：内置倒计时捕获（builtin-delay，可用：先设置倒计时，期间用其他动作打开目标，到期自动捕获并验证）";
                if (External.Count > 0) text += "；已检测到外部截图工具（" + String.Join("、", External.ToArray()) + "，当前不自动调用，仅作备选）";
                else text += "；未检测到可用的外部延时截图工具，使用内置方式";
                return text;
            }
        }

        internal static string DefaultDirectory
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (String.IsNullOrEmpty(root)) root = Path.GetTempPath();
                return Path.Combine(root, "ComputerUse", "captures");
            }
        }

        internal static Discovery Discover()
        {
            var result = new Discovery();
            try
            {
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (!String.IsNullOrEmpty(windows))
                {
                    string snipping = Path.Combine(windows, "System32", "SnippingTool.exe");
                    if (File.Exists(snipping)) result.External.Add("SnippingTool.exe");
                    string host = Path.Combine(windows, "System32", "ScreenClippingHost.exe");
                    if (File.Exists(host)) result.External.Add("ScreenClippingHost.exe");
                }
            }
            catch (Exception) { }
            return result;
        }

        internal static bool CanCapture(IScreenSource view)
        {
            return view != null;
        }

        internal static string ExtensionFor(string mime)
        {
            mime = (mime ?? "").ToLowerInvariant();
            if (mime.Contains("png")) return ".png";
            if (mime.Contains("jpeg") || mime.Contains("jpg")) return ".jpg";
            if (mime.Contains("bmp")) return ".bmp";
            return ".img";
        }

        internal static bool DecodeDataUrl(string dataUrl, out byte[] bytes, out string extension, out string error)
        {
            bytes = null; extension = ".png"; error = "";
            if (String.IsNullOrEmpty(dataUrl) || !dataUrl.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                error = "当前画面不是可保存的图像数据";
                return false;
            }
            int comma = dataUrl.IndexOf(',');
            if (comma < 0 || dataUrl.IndexOf(";base64", StringComparison.OrdinalIgnoreCase) < 0)
            {
                error = "图像数据格式不可识别";
                return false;
            }
            string mime = dataUrl.Substring(5, dataUrl.IndexOf(';') - 5);
            extension = ExtensionFor(mime);
            try { bytes = Convert.FromBase64String(dataUrl.Substring(comma + 1)); }
            catch (FormatException) { error = "图像数据损坏，无法保存"; return false; }
            if (bytes == null || bytes.Length == 0) { error = "图像数据为空"; return false; }
            return true;
        }

        internal static bool TryReadSize(byte[] bytes, out int width, out int height)
        {
            width = height = 0;
            try
            {
                using (var stream = new MemoryStream(bytes))
                using (var image = Image.FromStream(stream))
                {
                    width = image.Width; height = image.Height;
                    return width > 0 && height > 0;
                }
            }
            catch (Exception) { return false; }
        }

        internal static CaptureOutcome Fail(string detail, string signature = "", bool saved = false, string path = "")
        {
            return new CaptureOutcome { Success = false, Verified = false, Detail = detail, Signature = signature, Path = saved ? path : "" };
        }

        // Save the captured frame, verify it is a real image and compare it
        // with the frame recorded when the countdown was armed.
        internal static CaptureOutcome SaveFrame(ScreenFrame frame, ScreenFrame before, bool expectChange, string directory, string signature, string method = "builtin-delay")
        {
            if (frame == null) return Fail("倒计时结束时没有取得屏幕画面", signature);
            byte[] bytes; string extension; string error;
            if (!DecodeDataUrl(frame.DataUrl, out bytes, out extension, out error))
                return Fail(error, signature);
            int width, height;
            if (!TryReadSize(bytes, out width, out height))
                return Fail("捕获到的数据无法解析为有效图片", signature);
            string path = "";
            try
            {
                if (String.IsNullOrEmpty(directory)) directory = DefaultDirectory;
                Directory.CreateDirectory(directory);
                string stem = "capture-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
                path = Path.Combine(directory, stem + extension);
                for (int n = 1; File.Exists(path) && n < 100; n++)
                    path = Path.Combine(directory, stem + "-" + n + extension);
                File.WriteAllBytes(path, bytes);
            }
            catch (Exception error2)
            {
                return Fail("无法保存截图：" + error2.Message, signature);
            }
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= 0)
                return Fail("截图文件写入后为空", signature, false, path);
            bool changed = before == null ? false : frame.ChangedSince(before);
            bool verified = expectChange ? changed : !changed;
            string detail = verified
                ? (changed ? "画面在倒计时内出现可见变化" : "画面按预期保持不变")
                : (expectChange ? "画面在倒计时内没有出现可见变化（目标可能没有打开，或菜单已消失）" : "画面发生了变化，与 expect_change=false 不符");
            return new CaptureOutcome
            {
                Success = verified, Verified = verified, Changed = changed, Path = path,
                Width = width, Height = height, Bytes = info.Length, Detail = detail,
                Method = method, Signature = signature
            };
        }
    }
}
