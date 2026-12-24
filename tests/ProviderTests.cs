using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void ProviderTests()
        {
            Test("Provider presets and catalog classify known multimodal models", delegate
            {
                Equal(5, ProviderCatalog.Presets().Length);
                Equal("deepseek-flash", ProviderCatalog.Find("deepseek").DefaultModel);
                Equal("https://api.moonshot.cn/v1", ProviderCatalog.Find("kimi").BaseUrl);
                Equal("deepseek", ProviderCatalog.DetectPresetId("https://api.deepseek.com", "x"));
                Equal("kimi", ProviderCatalog.DetectPresetId("https://api.moonshot.ai/v1", "x"));
                Equal("qwen", ProviderCatalog.DetectPresetId("https://dashscope.aliyuncs.com/compatible-mode/v1", "x"));
                Equal("mimo", ProviderCatalog.DetectPresetId("https://api.xiaomimimo.com/v1", "x"));
                Equal("custom", ProviderCatalog.DetectPresetId("https://example.test/v1", "x"));

                var ds = ProviderCatalog.ResolveEndpoint("https://api.deepseek.com", "deepseek-flash");
                IsTrue(ds.ImageKnown && ds.Image && !ds.Video);
                Equal("deepseek", ds.VisionStyle); Equal("deepseek", ds.Thinking);
                var kimi = ProviderCatalog.ResolveEndpoint("https://api.moonshot.cn/v1", "kimi-k3.1-pro");
                IsTrue(kimi.ImageKnown && kimi.Image && kimi.Video);
                Equal("none", kimi.VisionStyle); IsTrue(kimi.OmitTemperature);
                Equal("max_completion_tokens", kimi.MaxTokensField);
                var qwen = ProviderCatalog.ResolveEndpoint("https://dashscope.aliyuncs.com/compatible-mode/v1", "qwen3.8-flash");
                IsTrue(qwen.ImageKnown && qwen.Image && qwen.Video); Equal("qwen", qwen.VisionStyle);
                IsTrue(ProviderCatalog.ResolveEndpoint("https://dashscope.aliyuncs.com/compatible-mode/v1", "qwen3-vl-plus").Image);
                var mimo = ProviderCatalog.ResolveEndpoint("https://api.xiaomimimo.com/v1", "mimo-v2.6-flash");
                IsTrue(mimo.ImageKnown && mimo.Image && mimo.Video);
                Equal("mimo", mimo.Thinking); Equal("max_completion_tokens", mimo.MaxTokensField);
                IsFalse(ProviderCatalog.ResolveEndpoint("https://dashscope.aliyuncs.com/compatible-mode/v1", "qwen-plus").ImageKnown);
                IsFalse(ProviderCatalog.ResolveEndpoint("https://api.moonshot.cn/v1", "moonshot-v1-8k").ImageKnown);
                Equal("kimi-k3.1-pro", ProviderCatalog.ModelsFor("kimi")[0]);
            });

            Test("Unknown endpoint stays generic and keeps detail", delegate
            {
                var spec = ProviderCatalog.ResolveEndpoint("http://127.0.0.1:9/v1", "test");
                IsFalse(spec.ImageKnown); Equal("generic", spec.VisionStyle); Equal("max_tokens", spec.MaxTokensField);
                IsFalse(spec.OmitTemperature); Equal("none", spec.Thinking); IsTrue(spec.JsonMode);

                var settings = new AppSettings { BaseUrl = "http://127.0.0.1:9/v1", Model = "test" };
                using (var client = new ModelClient(settings))
                {
                    string json = Json.Encode(client.BuildBody("t", new List<string> { "data:image/jpeg;base64,AAAA" }, "", "", "",
                        false, false, false, false));
                    IsTrue(json.Contains("\"detail\":\"auto\""));
                    IsTrue(json.Contains("\"image_url\""));
                    IsTrue(json.Contains("\"temperature\":0"));
                    IsTrue(json.Contains("\"max_tokens\":1024"));
                    IsTrue(json.Contains("\"response_format\""));
                    settings.VisionQuality = "economy";
                    json = Json.Encode(client.BuildBody("t", new List<string> { "data:image/jpeg;base64,AAAA" }, "", "", "",
                        false, false, false, false));
                    IsTrue(json.Contains("\"detail\":\"low\""));
                }
            });

            Test("Image policy follows provider and vision quality", delegate
            {
                var image = new List<string> { "data:image/jpeg;base64,AAAA" };
                var ds = new AppSettings { BaseUrl = "https://api.deepseek.com", Model = "deepseek-flash", ApiKey = "k" };
                using (var client = new ModelClient(ds))
                {
                    string standard = Json.Encode(client.BuildBody("t", image, "", "", "", false, false, false, false));
                    IsTrue(standard.Contains("\"detail\":\"auto\""));
                    IsTrue(standard.Contains("\"disabled\""));
                    IsTrue(standard.Contains("\"temperature\":0"));
                    IsTrue(standard.Contains("\"max_tokens\":1024"));
                    string thinking = Json.Encode(client.BuildBody("t", image, "", "", "", false, false, true, false));
                    IsTrue(thinking.Contains("\"enabled\""));
                    IsTrue(thinking.Contains("\"reasoning_effort\":\"low\""));
                    IsTrue(thinking.Contains("\"max_tokens\":4096"));
                    IsFalse(thinking.Contains("\"temperature\""));
                    ds.VisionQuality = "economy";
                    string economy = Json.Encode(client.BuildBody("t", image, "", "", "", false, false, false, false));
                    IsTrue(economy.Contains("\"detail\":\"low\""));
                }

                var qwen = new AppSettings { BaseUrl = "https://dashscope.aliyuncs.com/compatible-mode/v1", Model = "qwen3.8-flash" };
                using (var client = new ModelClient(qwen))
                {
                    string standard = Json.Encode(client.BuildBody("t", image, "", "", "", false, false, false, false));
                    IsTrue(standard.Contains("\"detail\":\"high\""));
                    IsTrue(standard.Contains("\"max_pixels\":1600000"));
                    IsTrue(standard.Contains("\"temperature\":0"));
                    IsFalse(standard.Contains("\"thinking\""));
                    qwen.VisionQuality = "economy";
                    string economy = Json.Encode(client.BuildBody("t", image, "", "", "", false, false, false, false));
                    IsTrue(economy.Contains("\"detail\":\"low\""));
                    IsFalse(economy.Contains("\"max_pixels\""));
                }

                var kimi = new AppSettings { BaseUrl = "https://api.moonshot.cn/v1", Model = "kimi-k3.1-pro" };
                using (var client = new ModelClient(kimi))
                {
                    string body = Json.Encode(client.BuildBody("t", image, "", "", "", false, false, false, false));
                    IsFalse(body.Contains("\"detail\""));
                    IsFalse(body.Contains("\"temperature\""));
                    IsTrue(body.Contains("\"max_completion_tokens\":1024"));
                    IsFalse(body.Contains("\"max_tokens\""));
                    IsTrue(body.Contains("\"response_format\""));
                    IsTrue(body.Contains("\"image_url\""));
                }

                var mimo = new AppSettings { BaseUrl = "https://api.xiaomimimo.com/v1", Model = "mimo-v2.6-flash" };
                using (var client = new ModelClient(mimo))
                {
                    string body = Json.Encode(client.BuildBody("t", image, "", "", "", false, false, false, false));
                    IsTrue(body.Contains("\"max_completion_tokens\":1024"));
                    IsTrue(body.Contains("\"thinking\""));
                    IsTrue(body.Contains("\"disabled\""));
                    IsTrue(body.Contains("\"temperature\":0"));
                    IsFalse(body.Contains("\"detail\""));
                }
            });

            Test("Stable prefix and safe fallback request bodies", delegate
            {
                var settings = new AppSettings { BaseUrl = "https://api.deepseek.com", Model = "deepseek-flash" };
                var image = new List<string> { "data:image/jpeg;base64,AAAA" };
                using (var client = new ModelClient(settings))
                {
                    var plain = client.BuildBody("t", image, "", "", "", false, false, false, false);
                    var thinking = client.BuildBody("t", image, "", "", "", false, false, true, false);
                    Equal(Json.Encode(plain["messages"]), Json.Encode(thinking["messages"]));

                    var safe = client.BuildBody("t", image, "", "", "", false, false, false, true);
                    string safeJson = Json.Encode(safe);
                    IsFalse(safeJson.Contains("\"detail\""));
                    IsFalse(safeJson.Contains("\"temperature\""));
                    IsFalse(safeJson.Contains("\"response_format\""));
                    IsFalse(safeJson.Contains("\"thinking\""));
                    IsTrue(safeJson.Contains("\"max_tokens\":1024"));
                    IsTrue(safeJson.Contains("\"image_url\""));
                }
            });

            Test("Probe classifies status codes and keeps key errors distinct", delegate
            {
                Equal(ProviderProbe.Supported, ProviderProbe.ClassifyImage(200, "{}"));
                Equal(ProviderProbe.Unsupported, ProviderProbe.ClassifyImage(400, "{\"error\":\"This model does not support image input\"}"));
                Equal(ProviderProbe.Unsupported, ProviderProbe.ClassifyImage(400, "不支持图片"));
                Equal(ProviderProbe.InvalidKey, ProviderProbe.ClassifyImage(401, "bad key"));
                Equal(ProviderProbe.InvalidKey, ProviderProbe.ClassifyImage(403, "forbidden"));
                Equal(ProviderProbe.Unknown, ProviderProbe.ClassifyImage(429, "busy"));
                Equal(ProviderProbe.Unknown, ProviderProbe.ClassifyImage(503, "down"));
                Equal(ProviderProbe.Unknown, ProviderProbe.ClassifyImage(400, "unknown parameter foo"));

                string data = ProviderProbe.ProbeImageDataUrl();
                IsTrue(data.StartsWith("data:image/png;base64,", StringComparison.Ordinal));
                byte[] bytes = Convert.FromBase64String(data.Substring(data.IndexOf(',') + 1));
                using (var stream = new MemoryStream(bytes))
                using (var decoded = new Bitmap(stream))
                {
                    Equal(64, decoded.Width); Equal(64, decoded.Height);
                }
                string[] models = ProviderProbe.ParseModels("{\"data\":[{\"id\":\"m2\"},{\"id\":\"m1\"},{\"id\":\"m1\"},{\"x\":1}]}");
                Equal("m1,m2", String.Join(",", models));
            });

            Test("Probe and model listing work against a local endpoint", delegate
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                string capturedBody = "", capturedHeaders = "";
                var server = new Thread(new ThreadStart(delegate
                {
                    try
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            using (TcpClient client = listener.AcceptTcpClient())
                            using (NetworkStream stream = client.GetStream())
                            {
                                string headers;
                                byte[] body = ReadProbeRequest(stream, out headers);
                                if (headers.StartsWith("GET /models", StringComparison.Ordinal))
                                    WriteProbeResponse(stream, 200, "{\"data\":[{\"id\":\"m2\"},{\"id\":\"m1\"}]}");
                                else if (i == 0)
                                {
                                    capturedHeaders = headers; capturedBody = Encoding.UTF8.GetString(body);
                                    WriteProbeResponse(stream, 200, "{\"choices\":[]}");
                                }
                                else if (i == 1) WriteProbeResponse(stream, 400, "This model does not support image input");
                                else WriteProbeResponse(stream, 401, "bad key");
                            }
                        }
                    }
                    catch (Exception) { }
                }));
                server.Start();
                try
                {
                    string url = "http://127.0.0.1:" + port;
                    var spec = ProviderCatalog.ResolveEndpoint(url, "probe-model");
                    Equal(ProviderProbe.Supported, ProviderProbe.ProbeImageAsync(url, "probe-secret", "probe-model", spec, CancellationToken.None).GetAwaiter().GetResult());
                    Equal(ProviderProbe.Unsupported, ProviderProbe.ProbeImageAsync(url, "probe-secret", "probe-model", spec, CancellationToken.None).GetAwaiter().GetResult());
                    Equal(ProviderProbe.InvalidKey, ProviderProbe.ProbeImageAsync(url, "probe-secret", "probe-model", spec, CancellationToken.None).GetAwaiter().GetResult());
                    var models = ProviderProbe.ListModelsAsync(url, "probe-secret", CancellationToken.None).GetAwaiter().GetResult();
                    Equal("m1,m2", String.Join(",", models));
                    IsTrue(capturedHeaders.StartsWith("POST /chat/completions", StringComparison.Ordinal));
                    IsTrue(capturedHeaders.Contains("Bearer probe-secret"));
                    IsTrue(capturedBody.Contains("\"image_url\""));
                    IsTrue(capturedBody.Contains("data:image/png;base64,"));
                    IsTrue(capturedBody.Contains("\"max_tokens\":16"));
                }
                finally { listener.Stop(); if (server.IsAlive) server.Join(2000); }
            });

            Test("API keys are encrypted at rest and legacy settings migrate", delegate
            {
                string dir = Path.Combine(Path.GetTempPath(), "cu-provider-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    string file = Path.Combine(dir, "settings.json");
                    string deepKey = "sk-deep-test-secret-123456";
                    string kimiKey = "sk-kimi-test-secret-abcdef";
                    var settings = new AppSettings { Provider = "deepseek", BaseUrl = "https://api.deepseek.com", Model = "deepseek-flash", ApiKey = deepKey };
                    settings.FindProfile("deepseek").ApiKey = deepKey;
                    var kimi = settings.FindProfile("kimi");
                    kimi.ApiKey = kimiKey; kimi.BaseUrl = "https://api.moonshot.cn/v1"; kimi.Model = "kimi-k3.1-pro";
                    settings.Save(file);
                    string raw = File.ReadAllText(file);
                    IsFalse(raw.Contains(deepKey)); IsFalse(raw.Contains(kimiKey));
                    IsTrue(raw.Contains("\"providers\""));
                    var loaded = AppSettings.Load(file);
                    Equal("deepseek", loaded.Provider); Equal(deepKey, loaded.ApiKey); Equal("deepseek-flash", loaded.Model);
                    var kimiLoaded = loaded.FindProfile("kimi");
                    Equal(kimiKey, kimiLoaded.ApiKey); Equal("https://api.moonshot.cn/v1", kimiLoaded.BaseUrl);
                    loaded.Provider = "kimi"; loaded.BaseUrl = kimiLoaded.BaseUrl; loaded.Model = kimiLoaded.Model; loaded.ApiKey = kimiLoaded.ApiKey;
                    loaded.Save(file);
                    var again = AppSettings.Load(file);
                    Equal("kimi", again.Provider); Equal(kimiKey, again.ApiKey); Equal("https://api.moonshot.cn/v1", again.BaseUrl);
                    IsFalse(File.ReadAllText(file).Contains(kimiKey));

                    string legacyFile = Path.Combine(dir, "legacy.json");
                    File.WriteAllText(legacyFile, "{\"base_url\":\"https://api.deepseek.com\",\"api_key\":\"sk-legacy-plain-777\",\"model\":\"deepseek-flash\",\"capture_interval_ms\":123}");
                    var migrated = AppSettings.Load(legacyFile);
                    Equal("deepseek", migrated.Provider); Equal("sk-legacy-plain-777", migrated.ApiKey); Equal(123, migrated.CaptureIntervalMs);
                    migrated.Save(legacyFile);
                    IsFalse(File.ReadAllText(legacyFile).Contains("sk-legacy-plain-777"));
                    Equal("sk-legacy-plain-777", AppSettings.Load(legacyFile).ApiKey);
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });

            Test("Capability cache expires and gates execution", delegate
            {
                string dir = Path.Combine(Path.GetTempPath(), "cu-caps-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    string file = Path.Combine(dir, "capabilities.json");
                    var store = new CapabilityStore(file, 14);
                    Equal(null, store.Get("custom", "http://127.0.0.1:9/v1", "visionless"));
                    store.Set("custom", "http://127.0.0.1:9/v1", "visionless", "unsupported", "test");
                    Equal("unsupported", store.Get("custom", "http://127.0.0.1:9/v1", "visionless"));
                    IsTrue(File.ReadAllText(file).Contains("unsupported"));
                    var settings = new AppSettings { BaseUrl = "http://127.0.0.1:9/v1", Model = "visionless" };
                    string reason;
                    IsFalse(store.CanRunScreen(settings, out reason));
                    IsTrue(reason.Contains("不支持图片"));
                    var fresh = new AppSettings { BaseUrl = "http://127.0.0.1:9/v1", Model = "fresh" };
                    IsTrue(store.CanRunScreen(fresh, out reason));
                    var expired = new CapabilityStore(Path.Combine(dir, "expired.json"), -1);
                    expired.Set("custom", "http://127.0.0.1:9/v1", "visionless", "supported", "test");
                    Equal(null, expired.Get("custom", "http://127.0.0.1:9/v1", "visionless"));

                    var noVision = new ModelSpec { ImageKnown = true, Image = false };
                    IsFalse(CapabilityStore.Gate(noVision, null, out reason));
                    IsFalse(CapabilityStore.Gate(new ModelSpec(), "unsupported", out reason));
                    IsTrue(CapabilityStore.Gate(new ModelSpec(), "supported", out reason));
                    IsTrue(CapabilityStore.Gate(new ModelSpec(), null, out reason));
                    var dsSettings = new AppSettings();
                    IsTrue(ProviderCapabilities.Default.CanRunScreen(dsSettings, out reason));
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });
        }

        static byte[] ReadProbeRequest(NetworkStream stream, out string headers)
        {
            int contentLength = 0, previous = -1, current;
            var header = new StringBuilder();
            while ((current = stream.ReadByte()) >= 0)
            {
                header.Append((char)current);
                if (previous == 13 && current == 10 && header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) break;
                previous = current;
            }
            headers = header.ToString();
            foreach (string line in headers.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    Int32.TryParse(line.Substring(15).Trim(), out contentLength);
            var body = new List<byte>();
            for (int i = 0; i < contentLength; i++)
            {
                int value = stream.ReadByte();
                if (value < 0) break;
                body.Add((byte)value);
            }
            return body.ToArray();
        }

        static void WriteProbeResponse(NetworkStream stream, int status, string body)
        {
            string reason = status == 200 ? "OK" : status == 400 ? "Bad Request" : "Unauthorized";
            string response = "HTTP/1.1 " + status + " " + reason + "\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: " +
                Encoding.UTF8.GetByteCount(body) + "\r\n\r\n" + body;
            byte[] output = Encoding.UTF8.GetBytes(response);
            stream.Write(output, 0, output.Length);
        }
    }
}
