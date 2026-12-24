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
        public string VisionQuality = "standard"; // standard: clear default / economy: fewer tokens
        public string Provider = "deepseek";
        public List<ProviderProfile> Providers = ProviderCatalog.DefaultProfiles();
        public bool SpeechEnabled = true;
        public bool DeepSeekAsrEnabled = false;
        public string AsrMode = "auto"; // auto: DeepSeek key -> cloud, else local; local; deepseek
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
                result.AsrMode = StringValue(map, "asr_mode", "", 16).Trim().ToLowerInvariant();
                if (result.AsrMode != "auto" && result.AsrMode != "local" && result.AsrMode != "deepseek")
                    result.AsrMode = result.DeepSeekAsrEnabled ? "deepseek" : "auto";
                result.DeepSeekAsrEnabled = result.AsrMode == "deepseek";
                result.Mode = StringValue(map, "mode", result.Mode, 16);
                result.Locale = StringValue(map, "locale", result.Locale, 32);
                result.CaptureIntervalMs = IntValue(map, "capture_interval_ms", result.CaptureIntervalMs, 80, 2000);
                result.VisionMaxWidth = IntValue(map, "vision_max_width", result.VisionMaxWidth, 320, 4096);
                result.VisionJpegQuality = IntValue(map, "vision_jpeg_quality", result.VisionJpegQuality, 35, 90);
                result.OcrMode = StringValue(map, "ocr_mode", result.OcrMode, 16);
                result.VisionQuality = StringValue(map, "vision_quality", result.VisionQuality, 16);
                if (!String.Equals(result.VisionQuality, "economy", StringComparison.OrdinalIgnoreCase))
                    result.VisionQuality = "standard";
                result.Provider = StringValue(map, "provider", result.Provider, 32);
                var saved = ReadProviders(map);
                if (saved != null && saved.Count > 0)
                {
                    result.Providers = saved;
                    result.EnsureProviders();
                    var active = result.FindProfile(result.Provider);
                    if (active == null) { active = result.Providers[0]; result.Provider = active.Id; }
                    result.BaseUrl = active.BaseUrl;
                    result.Model = active.Model;
                    result.ApiKey = active.ApiKey;
                }
                else
                {
                    // Legacy single-provider file: keep its endpoint and key,
                    // placing them in the matching preset or the custom slot.
                    result.Providers = ProviderCatalog.DefaultProfiles();
                    string target = ProviderCatalog.DetectPresetId(result.BaseUrl, result.Model);
                    var profile = result.FindProfile(target);
                    if (profile == null) profile = result.Providers[0];
                    profile.BaseUrl = result.BaseUrl;
                    profile.Model = result.Model;
                    profile.ApiKey = result.ApiKey;
                    result.Provider = profile.Id;
                }
            }
            catch { return result; }
            return result;
        }

        static List<ProviderProfile> ReadProviders(Dictionary<string, object> map)
        {
            var raw = Json.Get(map, "providers") as List<object>;
            if (raw == null) return null;
            var list = new List<ProviderProfile>();
            foreach (var item in raw)
            {
                var entry = item as Dictionary<string, object>;
                if (entry == null) continue;
                string id = StringValue(entry, "id", "", 32).Trim();
                if (id.Length == 0) continue;
                if (list.Exists(delegate(ProviderProfile p) { return p.Id == id; })) continue;
                list.Add(new ProviderProfile
                {
                    Id = id,
                    Name = StringValue(entry, "name", id, 64),
                    BaseUrl = StringValue(entry, "base_url", "", 256),
                    Model = StringValue(entry, "model", "", 128),
                    ApiKey = SecretCodec.Unprotect(StringValue(entry, "api_key", "", 16384))
                });
            }
            return list;
        }

        internal ProviderProfile FindProfile(string id)
        {
            if (Providers == null) return null;
            foreach (var profile in Providers)
                if (String.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase)) return profile;
            return null;
        }

        internal void EnsureProviders()
        {
            if (Providers == null) Providers = new List<ProviderProfile>();
            if (Providers.Count == 0) Providers = ProviderCatalog.DefaultProfiles();
            foreach (var preset in ProviderCatalog.Presets())
                if (Providers.Find(delegate(ProviderProfile p) { return p.Id == preset.Id; }) == null)
                    Providers.Add(ProviderCatalog.NewProfile(preset.Id));
        }

        internal ProviderProfile ActiveProfile()
        {
            EnsureProviders();
            var profile = FindProfile(Provider);
            if (profile == null) { profile = Providers[0]; Provider = profile.Id; }
            return profile;
        }

        // Legacy top-level fields are the active provider's values.
        internal void SyncActiveFromLegacy()
        {
            var profile = ActiveProfile();
            profile.BaseUrl = BaseUrl;
            profile.Model = Model;
            profile.ApiKey = ApiKey;
        }

        public void Save(string file = null)
        {
            SyncActiveFromLegacy();
            string asrMode = (AsrMode ?? "").Trim().ToLowerInvariant();
            if (asrMode != "auto" && asrMode != "local" && asrMode != "deepseek")
                asrMode = DeepSeekAsrEnabled ? "deepseek" : "auto";
            if (asrMode == "auto" && DeepSeekAsrEnabled) asrMode = "deepseek";
            DeepSeekAsrEnabled = asrMode == "deepseek";
            var profiles = new List<object>();
            foreach (var p in Providers)
                profiles.Add(new Dictionary<string, object>
                {
                    {"id", p.Id}, {"name", p.Name}, {"base_url", p.BaseUrl ?? ""},
                    {"model", p.Model ?? ""}, {"api_key", SecretCodec.Protect(p.ApiKey ?? "")}
                });
            var map = new Dictionary<string, object>
            {
                {"base_url", BaseUrl.TrimEnd('/')},
                {"api_key", SecretCodec.Protect(ApiKey)},
                {"model", Model},
                {"system_prompt", SystemPrompt},
                {"stream", Stream},
                {"vision_quality", VisionQuality},
                {"provider", Provider},
                {"providers", profiles},
                {"speech_enabled", SpeechEnabled},
                {"deepseek_asr_enabled", DeepSeekAsrEnabled},
                {"asr_mode", asrMode},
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
