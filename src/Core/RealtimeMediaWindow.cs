using System;
using System.Collections.Generic;
using System.Text;

namespace ComputerUse
{
    // A timestamp-aligned view of the latest screen and microphone windows.
    // The current DeepSeek action endpoint consumes screen images and text, so
    // audio remains available as aligned PCM metadata and ASR transcript.
    internal sealed class RealtimeMediaWindow
    {
        public readonly IList<ScreenFrame> ScreenFrames;
        public readonly IList<string> ScreenDataUrls;
        public readonly IList<AudioFrame> AudioFrames;
        public readonly string Transcript;
        public readonly DateTime AlignedAtUtc;
        public bool HasPinnedOffice
        {
            get
            {
                var frame = ScreenFrames.Count == 0 ? null : ScreenFrames[ScreenFrames.Count-1];
                return frame != null && frame.Surfaces != null && Array.Exists(frame.Surfaces,
                    s => s.Isolated && (s.Kind == "EXCEL7" || s.Kind == "_WwG"));
            }
        }

        internal RealtimeMediaWindow(IList<ScreenFrame> screens, IList<AudioFrame> audio, string transcript, DateTime alignedAtUtc)
        {
            ScreenFrames = screens ?? new List<ScreenFrame>();
            ScreenDataUrls = new List<string>();
            foreach (ScreenFrame frame in ScreenFrames) if (frame != null && !String.IsNullOrEmpty(frame.DataUrl)) ScreenDataUrls.Add(frame.DataUrl);
            AudioFrames = audio ?? new List<AudioFrame>();
            Transcript = transcript ?? "";
            AlignedAtUtc = alignedAtUtc;
        }

        public static RealtimeMediaWindow Align(IList<ScreenFrame> screens, IList<AudioFrame> audio, string transcript)
        {
            var selectedScreens = screens == null ? new List<ScreenFrame>() : new List<ScreenFrame>(screens);
            DateTime anchor = selectedScreens.Count == 0 ? DateTime.UtcNow : selectedScreens[selectedScreens.Count - 1].CapturedAt;
            var selectedAudio = new List<AudioFrame>();
            if (audio != null)
            {
                DateTime start = anchor.AddMilliseconds(-1200);
                DateTime end = anchor.AddMilliseconds(250);
                foreach (AudioFrame frame in audio)
                    if (frame != null && frame.CapturedAt >= start && frame.CapturedAt <= end) selectedAudio.Add(frame);
            }
            return new RealtimeMediaWindow(selectedScreens, selectedAudio, transcript, anchor);
        }

        public string DescribeAudio()
        {
            var text = new StringBuilder();
            text.Append("对齐音频帧数：").Append(AudioFrames.Count);
            if (AudioFrames.Count > 0)
            {
                text.Append("，序列 ").Append(AudioFrames[0].Sequence).Append("-").Append(AudioFrames[AudioFrames.Count - 1].Sequence);
                text.Append("，首帧 ").Append(AudioFrames[0].CapturedAt.ToString("o"));
                text.Append("，末帧 ").Append(AudioFrames[AudioFrames.Count - 1].CapturedAt.ToString("o"));
            }
            if (!String.IsNullOrWhiteSpace(Transcript)) text.Append("，ASR：").Append(Transcript);
            return text.ToString();
        }
    }
}
