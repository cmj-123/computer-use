using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.Recognition;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal enum VoiceCommand { None, Stop, Pause, Resume }

    internal static class VoiceCommands
    {
        public static VoiceCommand Parse(string transcript)
        {
            string key = (transcript ?? "").Trim().TrimEnd('。','，','！','.', '!', '?','？',',').Trim().ToLowerInvariant();
            switch (key)
            {
                case "停": case "停下": case "停止": case "停止任务": case "停止一下":
                case "停一下": case "先停": case "先停一下": case "停住": case "停下吧": case "停掉":
                case "取消": case "取消任务": case "stop": return VoiceCommand.Stop;
                case "暂停": case "暂停任务": case "先暂停": case "暂停一下": case "pause":
                case "暂停下": case "先暂停一下": case "歇一下": case "先歇一下": return VoiceCommand.Pause;
                case "继续": case "继续任务": case "恢复": case "恢复任务": case "继续一下": case "resume":
                case "接着做": case "接着来": case "继续做": case "继续吧": case "恢复一下": case "接着": case "恢复了": return VoiceCommand.Resume;
                default: return VoiceCommand.None;
            }
        }

        public static Grammar GrammarFor(RecognizerInfo info)
        {
            if (info == null || info.Culture.Name != "zh-CN") return null;
            var grammar = new GrammarBuilder { Culture = info.Culture };
            grammar.Append(new Choices("暂停","继续","停止","暂停任务","继续任务","停止任务",
                "暂停一下","先暂停","暂停下","停一下","先停","接着做","继续吧","继续做","恢复了"));
            return new Grammar(grammar) { Name = "TaskControls" };
        }
    }

    // The same PCM window feeds the local command grammar and the remote
    // transcriber. A confident short command takes no network round trip.
    internal sealed class ControlRecognizer : IDisposable
    {
        readonly SpeechRecognitionEngine engine;
        internal float Confidence { get; private set; }
        internal string Heard { get; private set; }
        internal int StartMs { get; private set; }
        internal int EndMs { get; private set; }

        public ControlRecognizer()
        {
            var info = SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(x => x.Culture.Name == "zh-CN");
            var grammar = VoiceCommands.GrammarFor(info);
            if (grammar == null) return;
            engine = new SpeechRecognitionEngine(info);
            engine.LoadGrammar(grammar);
            engine.EndSilenceTimeout = TimeSpan.FromMilliseconds(210);
            engine.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(350);
        }

        public string Match(IList<AudioFrame> frames)
        {
            Confidence = 0; Heard = ""; StartMs = EndMs = 0;
            if (engine == null || frames == null || frames.Count < 4 || frames.Count > 21) return "";
            using (var audio = new MemoryStream(AudioWav.Encode(frames),false))
            {
                engine.SetInputToWaveStream(audio);
                try
                {
                    var result = engine.Recognize(TimeSpan.FromSeconds(1));
                    if (result == null) return "";
                    Heard = result.Text.Replace(" ","");
                    Confidence = result.Confidence;
                    StartMs = (int)result.Audio.AudioPosition.TotalMilliseconds;
                    EndMs = StartMs + (int)result.Audio.Duration.TotalMilliseconds;
                    if (Confidence < .88f || VoiceCommands.Parse(Heard) == VoiceCommand.None) return "";
                    // A restricted grammar can report a high-confidence match
                    // for just two syllables in the middle of a longer sentence.
                    // Fall back to the full transcript if other speech exists.
                    int elapsed = 0;
                    foreach (var frame in frames)
                    {
                        int end = elapsed + frame.Pcm16.Length/32;
                        if ((end <= StartMs || elapsed >= EndMs+60) && SpeechSegments.Rms(frame.Pcm16) >= 140)
                            return "";
                        elapsed = end;
                    }
                    return Heard;
                }
                finally { engine.SetInputToNull(); }
            }
        }

        public void Dispose() { if (engine != null) engine.Dispose(); }
    }

    internal sealed class VoiceTranscriber : IAudioTranscriber
    {
        readonly IAudioTranscriber full;
        readonly Func<bool> active;
        readonly Task<ControlRecognizer> local;

        public VoiceTranscriber(IAudioTranscriber full, Func<bool> active)
        {
            this.full = full; this.active = active;
            local = Task.Run(delegate {
                try { return new ControlRecognizer(); }
                catch (Exception) { return null; }
            });
        }

        public async Task<string> TranscribeAsync(IList<AudioFrame> frames, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (active() && local.Status == TaskStatus.RanToCompletion && local.Result != null && frames.Count <= 21)
            {
                string command = "";
                try { command = await Task.Run(() => local.Result.Match(frames),token).ConfigureAwait(false); }
                catch (Exception) { token.ThrowIfCancellationRequested(); }
                token.ThrowIfCancellationRequested();
                if (command.Length != 0) return command;
            }
            return await full.TranscribeAsync(frames,token).ConfigureAwait(false);
        }

        public void Dispose()
        {
            full.Dispose();
            local.ContinueWith(t => { if (t.Result != null) t.Result.Dispose(); },TaskScheduler.Default);
        }
    }
}
