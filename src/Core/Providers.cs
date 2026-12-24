using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed class ProviderPreset
    {
        internal string Id, Name, BaseUrl, DefaultModel, KeyName;
        internal string[] Models;
    }

    internal sealed class ProviderProfile
    {
        internal string Id = "custom";
        internal string Name = "自定义兼容";
        internal string BaseUrl = "";
        internal string Model = "";
        internal string ApiKey = "";
    }

    // What the shipped catalog knows about a model. Unknown stays false so a
    // probe or the user has to confirm before a desktop task is allowed.
    internal sealed class ModelSpec
    {
        internal bool ImageKnown;
        internal bool Image;
        internal bool Video;
        internal string VisionStyle = "generic";      // deepseek / qwen / none / generic
        internal string MaxTokensField = "max_tokens"; // max_tokens / max_completion_tokens
        internal bool OmitTemperature;
        internal string Thinking = "none";            // deepseek / mimo / none
        internal bool JsonMode = true;
    }

    internal static class ProviderCatalog
    {
        static readonly ProviderPreset[] presets = new ProviderPreset[]
        {
            new ProviderPreset { Id = "deepseek", Name = "DeepSeek", BaseUrl = "https://api.deepseek.com",
                DefaultModel = "deepseek-flash", KeyName = "DEEPSEEK_API_KEY",
                Models = new[] { "deepseek-flash" } },
            new ProviderPreset { Id = "kimi", Name = "Kimi（月之暗面）", BaseUrl = "https://api.moonshot.cn/v1",
                DefaultModel = "kimi-k3.1-pro", KeyName = "MOONSHOT_API_KEY",
                Models = new[] { "kimi-k3.1-pro", "kimi-k3.1-pro-highspeed", "kimi-k3" } },
            new ProviderPreset { Id = "qwen", Name = "Qwen（阿里云百炼）", BaseUrl = "https://dashscope.aliyuncs.com/compatible-mode/v1",
                DefaultModel = "qwen3.8-flash", KeyName = "DASHSCOPE_API_KEY",
                Models = new[] { "qwen3.8-flash", "qwen3.8-max", "qwen3-vl-plus", "qwen3.8-omni-flash" } },
            new ProviderPreset { Id = "mimo", Name = "小米 MiMo", BaseUrl = "https://api.xiaomimimo.com/v1",
                DefaultModel = "mimo-v2.6-flash", KeyName = "MIMO_API_KEY",
                Models = new[] { "mimo-v2.6-flash", "mimo-v2.6-pro", "mimo-v2.6-pro-ultraspeed" } },
            new ProviderPreset { Id = "custom", Name = "自定义兼容", BaseUrl = "",
                DefaultModel = "", KeyName = "", Models = new string[0] }
        };

        internal static ProviderPreset[] Presets()
        {
            var list = new List<ProviderPreset>();
            foreach (var preset in presets)
                list.Add(new ProviderPreset
                {
                    Id = preset.Id, Name = preset.Name, BaseUrl = preset.BaseUrl, DefaultModel = preset.DefaultModel,
                    KeyName = preset.KeyName, Models = (string[])preset.Models.Clone()
                });
            return list.ToArray();
        }

        internal static ProviderPreset Find(string id)
        {
            foreach (var preset in presets)
                if (String.Equals(preset.Id, id, StringComparison.OrdinalIgnoreCase)) return preset;
            return null;
        }

        internal static ProviderProfile NewProfile(string id)
        {
            var preset = Find(id);
            if (preset == null) preset = Find("custom");
            return new ProviderProfile { Id = preset.Id, Name = preset.Name, BaseUrl = preset.BaseUrl, Model = preset.DefaultModel, ApiKey = "" };
        }

        internal static List<ProviderProfile> DefaultProfiles()
        {
            var list = new List<ProviderProfile>();
            foreach (var preset in presets) list.Add(NewProfile(preset.Id));
            return list;
        }

        internal static string[] ModelsFor(string presetId)
        {
            var preset = Find(presetId);
            return preset == null ? new string[0] : (string[])preset.Models.Clone();
        }

        // Endpoint host decides the provider; model id only helps when the
        // endpoint was left empty. Unknown or local hosts behave as generic
        // OpenAI-compatible profiles and rely on probing.
        internal static string DetectPresetId(string baseUrl, string model)
        {
            string url = (baseUrl ?? "").Trim().ToLowerInvariant();
            if (url.Length > 0)
            {
                if (url.IndexOf("deepseek.com", StringComparison.Ordinal) >= 0) return "deepseek";
                if (url.IndexOf("moonshot", StringComparison.Ordinal) >= 0) return "kimi";
                if (url.IndexOf("dashscope", StringComparison.Ordinal) >= 0) return "qwen";
                if (url.IndexOf("xiaomimimo", StringComparison.Ordinal) >= 0) return "mimo";
                return "custom";
            }
            string name = (model ?? "").Trim().ToLowerInvariant();
            if (name.StartsWith("deepseek", StringComparison.Ordinal)) return "deepseek";
            if (name.StartsWith("kimi", StringComparison.Ordinal)) return "kimi";
            if (name.StartsWith("qwen", StringComparison.Ordinal)) return "qwen";
            if (name.StartsWith("mimo", StringComparison.Ordinal)) return "mimo";
            return "custom";
        }

        internal static ModelSpec Resolve(string presetId, string model)
        {
            var spec = new ModelSpec();
            string id = (presetId ?? "").Trim().ToLowerInvariant();
            string name = (model ?? "").Trim().ToLowerInvariant();
            if (id == "deepseek")
            {
                if (name.StartsWith("deepseek-flash", StringComparison.Ordinal) ||
                    name.IndexOf("vision", StringComparison.Ordinal) >= 0)
                {
                    spec.ImageKnown = true; spec.Image = true; spec.Video = false;
                    spec.VisionStyle = "deepseek"; spec.Thinking = "deepseek";
                }
            }
            else if (id == "kimi")
            {
                if (name.StartsWith("kimi-k3", StringComparison.Ordinal))
                {
                    spec.ImageKnown = true; spec.Image = true; spec.Video = true;
                    spec.VisionStyle = "none"; spec.OmitTemperature = true;
                    spec.MaxTokensField = "max_completion_tokens";
                }
            }
            else if (id == "qwen")
            {
                if (name.StartsWith("qwen3.8", StringComparison.Ordinal) ||
                    name.StartsWith("qwen3.7", StringComparison.Ordinal) ||
                    name.StartsWith("qwen3.6", StringComparison.Ordinal) ||
                    name.StartsWith("qwen3.5", StringComparison.Ordinal) ||
                    name.StartsWith("qwen3-vl", StringComparison.Ordinal) ||
                    name.StartsWith("qwen-vl", StringComparison.Ordinal) ||
                    name.StartsWith("qwen2.5-vl", StringComparison.Ordinal) ||
                    name.StartsWith("qvq", StringComparison.Ordinal) ||
                    name.IndexOf("-omni", StringComparison.Ordinal) >= 0)
                {
                    spec.ImageKnown = true; spec.Image = true; spec.Video = true;
                    spec.VisionStyle = "qwen";
                }
            }
            else if (id == "mimo")
            {
                if (name.StartsWith("mimo-v2", StringComparison.Ordinal))
                {
                    spec.ImageKnown = true; spec.Image = true; spec.Video = true;
                    spec.VisionStyle = "none"; spec.Thinking = "mimo";
                    spec.MaxTokensField = "max_completion_tokens";
                }
            }
            return spec;
        }

        internal static ModelSpec ResolveEndpoint(string baseUrl, string model)
        {
            return Resolve(DetectPresetId(baseUrl, model), model);
        }
    }

    // Windows DPAPI (CurrentUser) for API keys at rest. Legacy plaintext keys
    // are read once and encrypted on the next save. If the API is unavailable,
    // keep the old plaintext behaviour rather than losing the user's key.
    internal static class SecretCodec
    {
        const string Prefix = "dpapi:";

        internal static string Protect(string plain)
        {
            if (String.IsNullOrEmpty(plain)) return "";
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(plain);
                byte[] encrypted = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
                return Prefix + Convert.ToBase64String(encrypted);
            }
            catch (Exception) { return plain; }
        }

        internal static string Unprotect(string stored)
        {
            if (String.IsNullOrEmpty(stored)) return "";
            if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;
            try
            {
                byte[] data = Convert.FromBase64String(stored.Substring(Prefix.Length));
                byte[] plain = ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plain);
            }
            catch (Exception) { return ""; }
        }
    }

    // Probe results live beside the settings, keyed by provider endpoint and
    // model, with a short expiry. Nothing here contains screen content.
    internal sealed class CapabilityStore
    {
        internal const int TtlDays = 14;
        readonly string file;
        readonly int ttlDays;
        readonly object gate = new object();

        internal CapabilityStore(string path = null, int ttl = TtlDays)
        {
            file = path ?? Path.Combine(Path.GetDirectoryName(AppSettings.Path), "capabilities.json");
            ttlDays = ttl;
        }

        internal static string Key(string presetId, string baseUrl, string model)
        {
            return (presetId ?? "") + "|" + (baseUrl ?? "").Trim().TrimEnd('/').ToLowerInvariant() + "|" +
                (model ?? "").Trim().ToLowerInvariant();
        }

        internal string Get(string presetId, string baseUrl, string model)
        {
            lock (gate)
            {
                Dictionary<string, object> entries = Load();
                object raw;
                var entry = entries.TryGetValue(Key(presetId, baseUrl, model), out raw)
                    ? raw as Dictionary<string, object> : null;
                if (entry == null) return null;
                string state = Json.Get(entry, "image") as string;
                if (state != "supported" && state != "unsupported" && state != "invalid-key" && state != "unknown") return null;
                long ticks;
                if (!Int64.TryParse(Json.Get(entry, "at") as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) return null;
                try
                {
                    var at = new DateTime(ticks, DateTimeKind.Utc);
                    if (DateTime.UtcNow - at > TimeSpan.FromDays(ttlDays)) return null;
                }
                catch (ArgumentOutOfRangeException) { return null; }
                return state;
            }
        }

        internal void Set(string presetId, string baseUrl, string model, string state, string detail = null)
        {
            lock (gate)
            {
                Dictionary<string, object> entries = Load();
                entries[Key(presetId, baseUrl, model)] = new Dictionary<string, object>
                {
                    { "image", state ?? "unknown" },
                    { "at", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture) },
                    { "detail", detail ?? "" }
                };
                try
                {
                    string dir = Path.GetDirectoryName(file);
                    if (!String.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    string temp = file + ".tmp";
                    File.WriteAllText(temp, Json.Encode(new Dictionary<string, object> { { "entries", entries } }), new UTF8Encoding(false));
                    if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
                }
                catch (Exception) { }
            }
        }

        Dictionary<string, object> Load()
        {
            try
            {
                if (!File.Exists(file)) return new Dictionary<string, object>();
                var root = Json.Object(File.ReadAllText(file, Encoding.UTF8));
                return Json.Get(root, "entries") as Dictionary<string, object> ?? new Dictionary<string, object>();
            }
            catch (Exception) { return new Dictionary<string, object>(); }
        }

        internal bool CanRunScreen(AppSettings settings, out string reason)
        {
            ModelSpec spec = ProviderCatalog.ResolveEndpoint(settings.BaseUrl, settings.Model);
            string preset = ProviderCatalog.DetectPresetId(settings.BaseUrl, settings.Model);
            string cached = Get(preset, settings.BaseUrl, settings.Model);
            return Gate(spec, cached, out reason);
        }

        // Pure decision used by the main window and tests: a model known or
        // probed to reject images must not be used as the desktop executor.
        internal static bool Gate(ModelSpec spec, string cachedState, out string reason)
        {
            if (spec != null && spec.ImageKnown && !spec.Image)
            {
                reason = "当前模型不支持图片输入，请更换支持图片的模型或供应商";
                return false;
            }
            if (cachedState == "unsupported")
            {
                reason = "当前模型已检测为不支持图片输入，请更换模型或在设置中重新检测";
                return false;
            }
            reason = "";
            return true;
        }
    }

    internal static class ProviderCapabilities
    {
        internal static readonly CapabilityStore Default = new CapabilityStore();
    }

    // Small network helpers for the settings page. The probe only uploads a
    // synthetic 64x64 image and a four-token reply; no screen content is used.
    internal static class ProviderProbe
    {
        internal const string Supported = "supported";
        internal const string Unsupported = "unsupported";
        internal const string InvalidKey = "invalid-key";
        internal const string Unknown = "unknown";

        static HttpClient NewClient()
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromSeconds(18);
            client.DefaultRequestHeaders.ExpectContinue = false;
            return client;
        }

        internal static string ClassifyImage(int status, string body)
        {
            if (status >= 200 && status < 300) return Supported;
            if (status == 401 || status == 403) return InvalidKey;
            if (status == 400)
            {
                string text = (body ?? "").ToLowerInvariant();
                if (Regex.IsMatch(text, @"image|vision|multimodal|multi-modal|多模态|图片|图像|不支持|not support|unsupported|no vision"))
                    return Unsupported;
                return Unknown;
            }
            return Unknown;
        }

        internal static string[] ParseModels(string json)
        {
            try
            {
                var root = Json.Object(json);
                var data = Json.Get(root, "data") as List<object>;
                if (data == null) return new string[0];
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var list = new List<string>();
                foreach (var item in data)
                {
                    var entry = item as Dictionary<string, object>;
                    var id = entry == null ? null : Json.Get(entry, "id") as string;
                    if (String.IsNullOrWhiteSpace(id)) continue;
                    id = id.Trim();
                    if (id.Length > 128 || !seen.Add(id)) continue;
                    list.Add(id);
                    if (list.Count >= 200) break;
                }
                list.Sort(StringComparer.OrdinalIgnoreCase);
                return list.ToArray();
            }
            catch (Exception) { return new string[0]; }
        }

        internal static async Task<string[]> ListModelsAsync(string baseUrl, string apiKey, CancellationToken token)
        {
            if (String.IsNullOrWhiteSpace(baseUrl)) return new string[0];
            try
            {
                using (var http = NewClient())
                using (var request = new HttpRequestMessage(HttpMethod.Get, baseUrl.Trim().TrimEnd('/') + "/models"))
                {
                    if (!String.IsNullOrWhiteSpace(apiKey))
                        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey.Trim());
                    using (var response = await http.SendAsync(request, token).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode) return new string[0];
                        string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        return ParseModels(text);
                    }
                }
            }
            catch (OperationCanceledException) { if (token.IsCancellationRequested) throw; return new string[0]; }
            catch (Exception) { return new string[0]; }
        }

        internal static string ProbeImageDataUrl()
        {
            using (var bitmap = new Bitmap(64, 64, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.White);
                    using (var red = new SolidBrush(Color.FromArgb(200, 40, 40)))
                    using (var blue = new SolidBrush(Color.FromArgb(40, 80, 200)))
                    {
                        g.FillRectangle(red, 3, 3, 26, 58);
                        g.FillRectangle(blue, 35, 3, 26, 58);
                    }
                    using (var ink = new SolidBrush(Color.Black))
                    using (var font = new Font(FontFamily.GenericSansSerif, 30f, FontStyle.Bold, GraphicsUnit.Pixel))
                        g.DrawString("7", font, ink, 20, 12);
                }
                using (var stream = new MemoryStream())
                {
                    bitmap.Save(stream, ImageFormat.Png);
                    return "data:image/png;base64," + Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length);
                }
            }
        }

        internal static Dictionary<string, object> ProbeBody(string model, ModelSpec spec)
        {
            var image = new Dictionary<string, object> { { "url", ProbeImageDataUrl() } };
            if (spec != null && !String.IsNullOrEmpty(spec.VisionStyle) && spec.VisionStyle == "deepseek")
                image["detail"] = "auto";
            var content = new object[]
            {
                new Dictionary<string, object> { { "type", "text" }, { "text", "只回答：可" } },
                new Dictionary<string, object> { { "type", "image_url" }, { "image_url", image } }
            };
            var body = new Dictionary<string, object>
            {
                { "model", model },
                { "stream", false },
                { "temperature", 0.0 },
                { "max_tokens", 16 },
                { "messages", new object[] { new Dictionary<string, object> { { "role", "user" }, { "content", content } } } }
            };
            if (spec != null)
            {
                if (spec.OmitTemperature) body.Remove("temperature");
                if (spec.MaxTokensField == "max_completion_tokens")
                {
                    object value;
                    if (body.TryGetValue("max_tokens", out value)) { body.Remove("max_tokens"); body["max_completion_tokens"] = value; }
                }
                if (spec.Thinking == "mimo")
                    body["thinking"] = new Dictionary<string, object> { { "type", "disabled" } };
            }
            return body;
        }

        internal static async Task<string> ProbeImageAsync(string baseUrl, string apiKey, string model, ModelSpec spec, CancellationToken token)
        {
            if (String.IsNullOrWhiteSpace(baseUrl) || String.IsNullOrWhiteSpace(model)) return Unknown;
            try
            {
                using (var http = NewClient())
                using (var request = new HttpRequestMessage(HttpMethod.Post, baseUrl.Trim().TrimEnd('/') + "/chat/completions"))
                {
                    request.Content = new StringContent(Json.Encode(ProbeBody(model, spec)), Encoding.UTF8, "application/json");
                    if (!String.IsNullOrWhiteSpace(apiKey))
                        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey.Trim());
                    using (var response = await http.SendAsync(request, token).ConfigureAwait(false))
                    {
                        string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        return ClassifyImage((int)response.StatusCode, text);
                    }
                }
            }
            catch (OperationCanceledException) { if (token.IsCancellationRequested) throw; return Unknown; }
            catch (Exception) { return Unknown; }
        }
    }
}
