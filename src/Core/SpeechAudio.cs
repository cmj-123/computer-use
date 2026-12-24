using System;
using System.Collections.Generic;

namespace ComputerUse
{
    // Audio preparation before cloud/desktop ASR. Real microphones often
    // deliver quiet, hummy or DC-biased captures; normalising level and
    // trimming low-frequency rumble makes a large difference to transcription
    // accuracy without altering the recording saved elsewhere (there is none).
    internal static class SpeechAudio
    {
        internal const int SampleRate = 16000;
        internal const int BytesPerSecond = SampleRate * 2; // mono, 16-bit
        // Single-pole high-pass near 80 Hz at 16 kHz.
        const double Alpha = 0.9689;
        const double TargetRms = 2600.0;
        const double MaxGain = 8.0;
        const double MinSignalRms = 45.0;

        sealed class Stage
        {
            internal AudioFrame Frame;
            internal byte[] Pcm;
        }

        internal static List<AudioFrame> Enhance(IList<AudioFrame> frames)
        {
            var result = new List<AudioFrame>();
            if (frames == null || frames.Count == 0) return result;
            var stages = new List<Stage>();
            double prevX = 0, prevY = 0, sumSq = 0;
            long samples = 0;
            int peak = 0;
            for (int f = 0; f < frames.Count; f++)
            {
                AudioFrame frame = frames[f];
                if (frame == null) continue;
                byte[] pcm = frame.Pcm16 ?? new byte[0];
                int length = pcm.Length - (pcm.Length % 2);
                byte[] filtered = new byte[length];
                for (int i = 0; i < length; i += 2)
                {
                    short sample = (short)(pcm[i] | (pcm[i + 1] << 8));
                    double x = sample;
                    double y = Alpha * (prevY + x - prevX);
                    prevX = x;
                    prevY = y;
                    int value = (int)Math.Round(y);
                    if (value > 32767) value = 32767;
                    else if (value < -32768) value = -32768;
                    int magnitude = value < 0 ? -value : value;
                    if (magnitude > peak) peak = magnitude;
                    sumSq += (double)value * value;
                    samples++;
                    filtered[i] = (byte)(value & 0xFF);
                    filtered[i + 1] = (byte)((value >> 8) & 0xFF);
                }
                stages.Add(new Stage { Frame = frame, Pcm = filtered });
            }
            double rms = samples > 0 ? Math.Sqrt(sumSq / samples) : 0;
            double gain = 1.0;
            if (rms >= MinSignalRms)
            {
                gain = TargetRms / rms;
                if (gain > MaxGain) gain = MaxGain;
                if (peak > 0)
                {
                    double headroom = 30000.0 / peak;
                    if (gain > headroom) gain = headroom;
                }
                if (gain < 1.0) gain = 1.0;
            }
            for (int s = 0; s < stages.Count; s++)
            {
                Stage stage = stages[s];
                byte[] pcm = stage.Pcm;
                if (Math.Abs(gain - 1.0) > 0.01)
                {
                    for (int i = 0; i < pcm.Length; i += 2)
                    {
                        short sample = (short)(pcm[i] | (pcm[i + 1] << 8));
                        int value = (int)Math.Round(sample * gain);
                        if (value > 32767) value = 32767;
                        else if (value < -32768) value = -32768;
                        pcm[i] = (byte)(value & 0xFF);
                        pcm[i + 1] = (byte)((value >> 8) & 0xFF);
                    }
                }
                result.Add(new AudioFrame(pcm, stage.Frame.CapturedAt, stage.Frame.Sequence));
            }
            return result;
        }

        // Add quiet lead-in / tail so a clipped first or last syllable is still
        // decoded. Chunks stay 100 ms @ 16 kHz mono like live frames.
        internal static List<AudioFrame> WithPadding(IList<AudioFrame> frames, int preMs = 100, int postMs = 200)
        {
            var result = new List<AudioFrame>();
            if (frames == null || frames.Count == 0) return result;
            DateTime first = frames[0].CapturedAt;
            DateTime last = frames[frames.Count - 1].CapturedAt;
            long sequence = frames[frames.Count - 1].Sequence;
            int chunk = BytesPerSecond / 10;
            int before = Math.Max(0, (int)((long)preMs * BytesPerSecond / 1000));
            for (int offset = 0, k = 1; offset < before; offset += chunk, k++)
                result.Add(new AudioFrame(new byte[Math.Min(chunk, before - offset)], first.AddMilliseconds(-preMs + 100 * (k - 1)), sequence - k));
            foreach (AudioFrame frame in frames)
                if (frame != null) result.Add(frame);
            int after = Math.Max(0, (int)((long)postMs * BytesPerSecond / 1000));
            for (int offset = 0, k = 1; offset < after; offset += chunk, k++)
                result.Add(new AudioFrame(new byte[Math.Min(chunk, after - offset)], last.AddMilliseconds(100 * k), sequence + k));
            return result;
        }
    }
}
