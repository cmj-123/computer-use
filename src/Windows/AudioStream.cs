using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ComputerUse
{
    internal interface IAudioFrameSource
    {
        IList<AudioFrame> Snapshot();
    }

    internal sealed class AudioFrame
    {
        public readonly byte[] Pcm16;
        public readonly DateTime CapturedAt;
        public readonly long Sequence;
        public AudioFrame(byte[] pcm16, DateTime capturedAt, long sequence)
        {
            Pcm16 = pcm16; CapturedAt = capturedAt; Sequence = sequence;
        }
    }

    internal sealed class AudioRingBuffer
    {
        readonly object gate = new object();
        readonly Queue<AudioFrame> frames = new Queue<AudioFrame>();
        readonly int capacity;
        long sequence;

        public AudioRingBuffer(int capacity) { this.capacity = Math.Max(1, capacity); }
        public int Count { get { lock (gate) return frames.Count; } }
        public void Add(byte[] pcm16)
        {
            if (pcm16 == null || pcm16.Length == 0) return;
            lock (gate)
            {
                frames.Enqueue(new AudioFrame(pcm16, DateTime.UtcNow, ++sequence));
                while (frames.Count > capacity) frames.Dequeue();
            }
        }
        public IList<AudioFrame> Snapshot()
        {
            lock (gate) return new List<AudioFrame>(frames);
        }
    }

    // Native Windows microphone capture. It keeps the newest PCM chunks. The
    // optional ContinuousAsrStream decides when a window is uploaded.
    internal sealed class MicrophoneStream : IAudioFrameSource, IDisposable
    {
        const int WAVE_MAPPER = -1, CALLBACK_FUNCTION = 0x00030000, WAVE_FORMAT_PCM = 1, MM_WIM_DATA = 0x3C0;
        [StructLayout(LayoutKind.Sequential)] struct WAVEFORMATEX
        {
            public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec;
            public ushort nBlockAlign, wBitsPerSample, cbSize;
        }
        [StructLayout(LayoutKind.Sequential)] struct WAVEHDR
        {
            public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded, dwUser, dwFlags, dwLoops;
            public IntPtr lpNext, reserved;
        }
        delegate void WaveInProc(IntPtr hWaveIn, uint message, IntPtr instance, IntPtr parameter1, IntPtr parameter2);
        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr handle, int device, ref WAVEFORMATEX format, WaveInProc callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr handle);
        [DllImport("winmm.dll")] static extern int waveInStop(IntPtr handle);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr handle);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr handle);

        readonly object gate = new object();
        readonly List<IntPtr> headers = new List<IntPtr>();
        readonly List<IntPtr> buffers = new List<IntPtr>();
        readonly WaveInProc callback;
        readonly AudioRingBuffer ring;
        IntPtr handle;
        volatile bool running;

        public MicrophoneStream(int capacity = 12)
        {
            ring = new AudioRingBuffer(capacity);
            callback = OnWaveMessage;
        }
        public bool IsRunning { get { lock (gate) return running; } }
        public IList<AudioFrame> Snapshot() { return ring.Snapshot(); }

        public bool Start()
        {
            lock (gate)
            {
                if (running) return true;
                var format = new WAVEFORMATEX
                {
                    wFormatTag = WAVE_FORMAT_PCM, nChannels = 1, nSamplesPerSec = 16000,
                    wBitsPerSample = 16, nBlockAlign = 2, nAvgBytesPerSec = 32000, cbSize = 0
                };
                if (waveInOpen(out handle, WAVE_MAPPER, ref format, callback, IntPtr.Zero, CALLBACK_FUNCTION) != 0)
                {
                    handle = IntPtr.Zero;
                    return false;
                }
                try
                {
                    for (int i = 0; i < 3; i++)
                    {
                        IntPtr data = Marshal.AllocHGlobal(3200);
                        IntPtr header = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WAVEHDR)));
                        buffers.Add(data); headers.Add(header);
                        Marshal.StructureToPtr(new WAVEHDR { lpData = data, dwBufferLength = 3200 }, header, false);
                        Check(waveInPrepareHeader(handle, header, Marshal.SizeOf(typeof(WAVEHDR))));
                        Check(waveInAddBuffer(handle, header, Marshal.SizeOf(typeof(WAVEHDR))));
                    }
                    Check(waveInStart(handle));
                    running = true;
                    return true;
                }
                catch
                {
                    StopLocked();
                    return false;
                }
            }
        }

        void OnWaveMessage(IntPtr wave, uint message, IntPtr instance, IntPtr parameter1, IntPtr parameter2)
        {
            if (message != MM_WIM_DATA || parameter1 == IntPtr.Zero) return;
            try
            {
                var header = (WAVEHDR)Marshal.PtrToStructure(parameter1, typeof(WAVEHDR));
                int count = (int)Math.Min(header.dwBytesRecorded, header.dwBufferLength);
                if (count > 0)
                {
                    var pcm = new byte[count]; Marshal.Copy(header.lpData, pcm, 0, count); ring.Add(pcm);
                }
                IntPtr current = handle;
                if (running && current != IntPtr.Zero) waveInAddBuffer(current, parameter1, Marshal.SizeOf(typeof(WAVEHDR)));
            }
            catch { }
        }

        static void Check(int result)
        {
            if (result != 0) throw new InvalidOperationException("Windows 麦克风采集初始化失败（错误码 " + result + "）。");
        }

        public void Dispose()
        {
            lock (gate) StopLocked();
        }

        void StopLocked()
        {
            running = false;
            if (handle != IntPtr.Zero)
            {
                try { waveInStop(handle); waveInReset(handle); } catch { }
                foreach (IntPtr header in headers) try { waveInUnprepareHeader(handle, header, Marshal.SizeOf(typeof(WAVEHDR))); } catch { }
                try { waveInClose(handle); } catch { }
            }
            foreach (IntPtr header in headers) try { Marshal.FreeHGlobal(header); } catch { }
            foreach (IntPtr data in buffers) try { Marshal.FreeHGlobal(data); } catch { }
            headers.Clear(); buffers.Clear(); handle = IntPtr.Zero;
        }
    }
}
