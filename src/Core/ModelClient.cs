using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed class ModelClient : IDisposable
    {
        readonly AppSettings settings;
        readonly HttpClient http;
        public event Action<long> ResponseHeaders;
        public ModelClient(AppSettings settings)
        {
            this.settings = settings;
            var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            http = new HttpClient(handler);
            http.Timeout = TimeSpan.FromSeconds(45);
            http.DefaultRequestHeaders.ExpectContinue = false;
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }

        public async Task<Plan> NextAsync(string task, IList<string> screenDataUrls, string ocr, string title, string previous, CancellationToken token)
        {
            string prompt = Prompt(task, ocr, title, previous, screenDataUrls == null ? 0 : screenDataUrls.Count);
            var content = new List<Dictionary<string, object>> { new Dictionary<string, object> { {"type", "text"}, {"text", prompt} } };
            if (screenDataUrls != null)
                foreach (string screenDataUrl in screenDataUrls)
                    if (!String.IsNullOrEmpty(screenDataUrl))
                        content.Add(new Dictionary<string, object> { {"type", "image_url"}, {"image_url", new Dictionary<string, object> { {"url", screenDataUrl}, {"detail", "low"} }} });
            var body = new Dictionary<string, object>
            {
                {"model", settings.Model},
                {"stream", settings.Stream},
                {"temperature", 0.0},
                {"max_tokens", 96},
                {"response_format", new Dictionary<string, object> { {"type", "json_object"} }},
                {"messages", new object[] {
                    new Dictionary<string, object> { {"role","system"}, {"content", SystemPrompt()} },
                    new Dictionary<string, object> { {"role","user"}, {"content", content} }
                }}
            };
            string json = Json.Encode(body);
            using (var request = new HttpRequestMessage(HttpMethod.Post, settings.BaseUrl.TrimEnd('/') + "/chat/completions"))
            {
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                if (!String.IsNullOrWhiteSpace(settings.ApiKey)) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + settings.ApiKey.Trim());
                Stopwatch timer = Stopwatch.StartNew();
                using (HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token))
                {
                    var headers = ResponseHeaders;
                    if (headers != null) headers(timer.ElapsedMilliseconds);
                    if (!response.IsSuccessStatusCode)
                    {
                        string error = await response.Content.ReadAsStringAsync();
                        string message = "模型服务返回 " + (int)response.StatusCode + "：" + Truncate(error, 500);
                        if ((int)response.StatusCode == 408 || (int)response.StatusCode == 429 || (int)response.StatusCode >= 500)
                            throw new TransientModelError(message);
                        throw new UserError(message);
                    }
                    string output = settings.Stream ? await ReadStreamAsync(response, token) : await ReadJsonAsync(response);
                    if (String.IsNullOrWhiteSpace(output)) throw new UserError("模型没有返回动作 JSON。");
                    return Plan.Parse(output);
                }
            }
        }

        async Task<string> ReadJsonAsync(HttpResponseMessage response)
        {
            string text = await response.Content.ReadAsStringAsync();
            var root = Json.Object(text);
            var choices = Json.Get(root, "choices") as List<object>;
            if (choices == null || choices.Count == 0) throw new UserError("模型响应缺少 choices。");
            var choice = Json.Map(choices[0]);
            var message = Json.Map(Json.Get(choice, "message"));
            return Json.Get(message, "content") as string;
        }

        async Task<string> ReadStreamAsync(HttpResponseMessage response, CancellationToken token)
        {
            var result = new StringBuilder();
            using (var reader = new StreamReader(await response.Content.ReadAsStreamAsync(), Encoding.UTF8))
            {
                while (!reader.EndOfStream)
                {
                    token.ThrowIfCancellationRequested();
                    string line = await reader.ReadLineAsync();
                    if (line == null || !line.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                    string payload = line.Substring(5).Trim();
                    if (payload == "[DONE]") break;
                    try
                    {
                        var root = Json.Object(payload);
                        var choices = Json.Get(root, "choices") as List<object>;
                        if (choices == null || choices.Count == 0) continue;
                        var choice = Json.Map(choices[0]);
                        var delta = Json.Get(choice, "delta") as Dictionary<string, object>;
                        if (delta == null) continue;
                        string piece = Json.Get(delta, "content") as string;
                        if (piece != null) result.Append(piece);
                    }
                    catch (FormatException) { }
                }
            }
            return result.ToString();
        }

        public async Task<bool> PingAsync(CancellationToken token)
        {
            string baseUrl = settings.BaseUrl.TrimEnd('/');
            using (var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/models"))
            {
                if (!String.IsNullOrWhiteSpace(settings.ApiKey)) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + settings.ApiKey.Trim());
                using (HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, token))
                    return response.IsSuccessStatusCode;
            }
        }

        public void Dispose()
        {
            http.Dispose();
        }

        string SystemPrompt()
        {
            string custom = settings.SystemPrompt.Trim();
            return (custom.Length == 0 ? "" : custom + "\n\n") +
@"你是桌面电脑操作代理。每次回复只能是一个 JSON 对象，不能输出 Markdown 或解释。
你将看到最近若干张连续屏幕帧和可选 OCR。最后一张是当前画面，较早帧只用于判断变化。坐标 x/y 使用截图左上角为 (0,0)、右下角为 (1000,1000) 的整数。
一次只发一个动作，动作完成后等待下一轮屏幕反馈。动作字段必须来自以下协议：
点击：{""action"":""click"",""x"":0,""y"":0,""note"":""...""}
双击、右键、移动、拖动：double_click/right_click/move/drag，其中拖动需要 x2,y2。
输入文字：{""action"":""type"",""text"":""..."",""note"":""...""}
按键：{""action"":""key"",""key"":""enter"",""note"":""...""}，可用 key 包括 tab shift+tab enter escape space backspace delete left right up down home end pageup pagedown ctrl+a ctrl+c ctrl+v ctrl+f ctrl+z ctrl+s。
滚动：{""action"":""scroll"",""x"":0,""y"":0,""delta"":1,""note"":""...""}，delta 为 -8..8，正数向下。
等待：{""action"":""wait"",""ms"":200}
标注：{""action"":""mark"",""x"":0,""y"":0,""x2"":1,""y2"":1,""note"":""...""}
观察、追问、完成：{""action"":""watch"",""note"":""...""}、{""action"":""ask"",""note"":""...""}、{""action"":""done"",""note"":""...""}。
不要猜测屏幕外内容，不要连续发送动作。涉及删除、发送、付款、提交、登录、授权、下载、上传、终端或不可逆操作时，设置 confirm:true，等待用户确认。
如果已经完成用户目标，返回 done。";
        }

        static string Prompt(string task, string ocr, string title, string previous, int frameCount)
        {
            return "用户目标：" + Truncate(task, 4000) + "\n当前前台窗口：" + Truncate(title, 300) +
                "\n上一动作：" + Truncate(previous, 1000) + "\n连续屏幕帧数：" + frameCount + "（最后一帧优先）\nOCR：" + Truncate(ocr, 6000) +
                "\n请只返回下一个动作 JSON。";
        }

        static string Truncate(string value, int max)
        {
            if (String.IsNullOrEmpty(value)) return "";
            return value.Length <= max ? value : value.Substring(0, max);
        }
    }
}
