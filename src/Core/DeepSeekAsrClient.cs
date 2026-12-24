using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal interface IAudioTranscriber : IDisposable
    {
        Task<string> TranscribeAsync(IList<AudioFrame> frames, CancellationToken token);
    }

    // DeepSeek exposes ASR as a separate file endpoint. This client sends short
    // WAV windows so the desktop voice loop can use the same model account.
    internal sealed class DeepSeekAsrClient : IAudioTranscriber
    {
        readonly AppSettings settings;
        readonly HttpClient http;

        public DeepSeekAsrClient(AppSettings settings)
        {
            this.settings = settings;
            var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            http = new HttpClient(handler);
            http.Timeout = TimeSpan.FromSeconds(20);
        }

        public async Task<string> TranscribeAsync(IList<AudioFrame> frames, CancellationToken token)
        {
            byte[] wav = AudioWav.Encode(SpeechAudio.WithPadding(SpeechAudio.Enhance(frames)));
            if (wav.Length == 0) return "";
            string root = settings.BaseUrl.TrimEnd('/');
            if (root.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) root = root.Substring(0, root.Length - 3).TrimEnd('/');
            using (var form = new MultipartFormDataContent())
            using (var file = new ByteArrayContent(wav))
            {
                file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
                form.Add(file, "file", "speech.wav");
                using (var request = new HttpRequestMessage(HttpMethod.Post, root + "/v1/tools/asr"))
                {
                    request.Content = form;
                    if (!String.IsNullOrWhiteSpace(settings.ApiKey)) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + settings.ApiKey.Trim());
                    using (HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, token))
                    {
                        string body = await response.Content.ReadAsStringAsync();
                        if (!response.IsSuccessStatusCode)
                        {
                            string message = "语音识别服务返回 " + (int)response.StatusCode + "：" + (body.Length > 500 ? body.Substring(0, 500) : body);
                            if ((int)response.StatusCode == 408 || (int)response.StatusCode == 429 || (int)response.StatusCode >= 500) throw new TransientModelError(message);
                            throw new UserError(message);
                        }
                        try { return Json.Get(Json.Object(body), "text") as string ?? ""; }
                        catch (FormatException) { throw new UserError("语音识别服务返回格式无效。"); }
                    }
                }
            }
        }

        public void Dispose() { http.Dispose(); }
    }
}
