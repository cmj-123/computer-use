using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ComputerUse
{
    internal sealed class AppSettings
    {
        public string BaseUrl = "https://api.deepseek.com";
        public string ApiKey = "";
        public string Display = ""; // Current session only. Empty selects the virtual desktop.
        public string Model = "deepseek-flash";
        public string SystemPrompt = "";
        public bool Stream = false;
        public bool SpeechEnabled = true;
        public bool DeepSeekAsrEnabled = false;
        public string Mode = "independent";
        public bool Independent { get { return ControlMode == ControlMode.Independent; } }
        public string Locale = "zh-Hans-CN";
        public int CaptureIntervalMs = 100;
        public int VisionMaxWidth = 1280;
        public int VisionJpegQuality = 55;
        public string OcrMode = "off";

        public ControlMode ControlMode
        {
            get
            {
                ControlMode value;
                return Enum.TryParse<ControlMode>(Mode, true, out value) && Enum.IsDefined(typeof(ControlMode), value) ? value : ControlMode.Review;
            }
        }

        public static string Path
        {
            get
            {
                string root = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ComputerUse");
                Directory.CreateDirectory(root);
                return System.IO.Path.Combine(root, "settings.json");
            }
        }

        public static AppSettings Load(string file = null)
        {
            var result = new AppSettings();
            string path = file ?? Path;
            if (!File.Exists(path)) return result;
            try
            {
                var map = Json.Object(File.ReadAllText(path, Encoding.UTF8));
                result.BaseUrl = StringValue(map, "base_url", result.BaseUrl, 256);
                if (String.Equals(result.BaseUrl.TrimEnd('/'), "https://api.deepseek.com/v1", StringComparison.OrdinalIgnoreCase))
                    result.BaseUrl = "https://api.deepseek.com";
                result.ApiKey = StringValue(map, "api_key", result.ApiKey, 4096);
                result.Model = StringValue(map, "model", result.Model, 128);
                result.SystemPrompt = StringValue(map, "system_prompt", result.SystemPrompt, 8000);
                result.Stream = BoolValue(map, "stream", result.Stream);
                result.SpeechEnabled = BoolValue(map, "speech_enabled", result.SpeechEnabled);
                result.DeepSeekAsrEnabled = BoolValue(map, "deepseek_asr_enabled", result.DeepSeekAsrEnabled);
                result.Mode = StringValue(map, "mode", result.Mode, 16);
                result.Locale = StringValue(map, "locale", result.Locale, 32);
                result.CaptureIntervalMs = IntValue(map, "capture_interval_ms", result.CaptureIntervalMs, 80, 2000);
                result.VisionMaxWidth = IntValue(map, "vision_max_width", result.VisionMaxWidth, 320, 4096);
                result.VisionJpegQuality = IntValue(map, "vision_jpeg_quality", result.VisionJpegQuality, 35, 90);
                result.OcrMode = StringValue(map, "ocr_mode", result.OcrMode, 16);
            }
            catch { return result; }
            return result;
        }

        public void Save(string file = null)
        {
            var map = new Dictionary<string, object>
            {
                {"base_url", BaseUrl.TrimEnd('/')},
                {"api_key", ApiKey},
                {"model", Model},
                {"system_prompt", SystemPrompt},
                {"stream", Stream},
                {"speech_enabled", SpeechEnabled},
                {"deepseek_asr_enabled", DeepSeekAsrEnabled},
                {"mode", Mode},
                {"locale", Locale},
                {"capture_interval_ms", CaptureIntervalMs},
                {"vision_max_width", VisionMaxWidth},
                {"vision_jpeg_quality", VisionJpegQuality},
                {"ocr_mode", OcrMode}
            };
            string path = file ?? Path, temp = path + ".tmp";
            File.WriteAllText(temp, Json.Encode(map), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
        }

        static string StringValue(Dictionary<string, object> map, string key, string fallback, int max)
        {
            object value = Json.Get(map, key); string s = value as string;
            return s != null && s.Length <= max ? s : fallback;
        }

        static bool BoolValue(Dictionary<string, object> map, string key, bool fallback)
        {
            object value = Json.Get(map, key); return value is bool ? (bool)value : fallback;
        }

        static int IntValue(Dictionary<string, object> map, string key, int fallback, int min, int max)
        {
            object value = Json.Get(map, key);
            return value is int && (int)value >= min && (int)value <= max ? (int)value : fallback;
        }
    }
}
