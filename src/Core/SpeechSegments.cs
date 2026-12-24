using System;
using System.Collections.Generic;

namespace ComputerUse
{
    // Input is mono, 16 kHz, 16-bit PCM in 100 ms frames. Never dispatch a
    // fragment of an utterance if the ring overflowed or speech runs too long.
    internal sealed class SpeechSegments
    {
        readonly List<AudioFrame> pending = new List<AudioFrame>();
        AudioFrame lead;
        long sequence;
        int voiced, quiet;
        bool discard;
        public event Action Started;
        public event Action Dropped;

        public IList<AudioFrame> Next(IList<AudioFrame> frames)
        {
            if (frames == null) return null;
            foreach (var frame in frames)
            {
                if (frame.Sequence <= sequence) continue;
                if (frame.Sequence != sequence + 1) Drop();
                sequence = frame.Sequence;
                bool speech = Rms(frame.Pcm16) >= 140;
                quiet = speech ? 0 : Math.Min(7, quiet + 1);
                if (discard)
                {
                    if (quiet == 7) discard = false;
                    continue;
                }
                if (!speech && pending.Count == 0) { lead = frame; continue; }
                if (lead != null) { pending.Add(lead); lead = null; }
                pending.Add(frame);
                if (speech && ++voiced == 2)
                {
                    var handler = Started;
                    if (handler != null) handler();
                }
                // Long phrases often contain a half-second pause at a comma.
                if (quiet >= (voiced >= 12 ? 7 : 5))
                {
                    var result = voiced >= 2 ? new List<AudioFrame>(pending) : null;
                    pending.Clear();
                    voiced = 0;
                    if (result != null) return result;
                }
                if (pending.Count >= 150) Drop();
            }
            return null;
        }

        void Drop()
        {
            pending.Clear();
            lead = null;
            voiced = quiet = 0;
            discard = true;
            var handler = Dropped;
            if (handler != null) handler();
        }

        public static double Rms(byte[] pcm)
        {
            if (pcm == null || pcm.Length < 2) return 0;
            double energy = 0;
            for (int i = 1; i < pcm.Length; i += 2)
            {
                double sample = unchecked((short)(pcm[i - 1] | pcm[i] << 8));
                energy += sample * sample;
            }
            return Math.Sqrt(energy / (pcm.Length / 2));
        }
    }
}
