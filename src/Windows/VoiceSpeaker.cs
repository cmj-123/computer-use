using System;
using System.Speech.Synthesis;

namespace ComputerUse
{
    internal sealed class VoiceSpeaker : IDisposable
    {
        readonly object gate = new object();
        readonly SpeechSynthesizer synthesizer;
        readonly Action<string> testOutput;
        bool enabled = true;

        public VoiceSpeaker() : this(null) { }
        internal VoiceSpeaker(Action<string> testOutput)
        {
            this.testOutput = testOutput;
            if (testOutput == null) synthesizer = new SpeechSynthesizer();
        }

        public bool Enabled { get { lock (gate) return enabled; } set { lock (gate) enabled = value; } }

        public void Speak(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return;
            lock (gate)
            {
                if (!enabled) return;
                string value = text.Trim();
                if (value.Length > 180) value = value.Substring(0, 180);
                if (testOutput != null) { testOutput(value); return; }
                try
                {
                    synthesizer.SpeakAsyncCancelAll();
                    synthesizer.SpeakAsync(value);
                }
                catch { }
            }
        }

        public void Stop()
        {
            lock (gate)
            {
                if (testOutput != null) return;
                try { synthesizer.SpeakAsyncCancelAll(); } catch { }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (testOutput != null) return;
                try { synthesizer.SpeakAsyncCancelAll(); synthesizer.Dispose(); } catch { }
            }
        }
    }
}
