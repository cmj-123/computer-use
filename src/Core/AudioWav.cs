using System;
using System.Collections.Generic;
using System.IO;

namespace ComputerUse
{
    internal static class AudioWav
    {
        public static byte[] Encode(IList<AudioFrame> frames)
        {
            if (frames == null || frames.Count == 0) return new byte[0];
            int dataLength = 0;
            foreach (AudioFrame frame in frames)
                if (frame != null && frame.Pcm16 != null) dataLength += frame.Pcm16.Length;
            using (var output = new MemoryStream(44 + dataLength))
            using (var writer = new BinaryWriter(output))
            {
                writer.Write(new[] { 'R', 'I', 'F', 'F' });
                writer.Write(36 + dataLength);
                writer.Write(new[] { 'W', 'A', 'V', 'E' });
                writer.Write(new[] { 'f', 'm', 't', ' ' });
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)1);
                writer.Write(16000);
                writer.Write(32000);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write(new[] { 'd', 'a', 't', 'a' });
                writer.Write(dataLength);
                foreach (AudioFrame frame in frames)
                    if (frame != null && frame.Pcm16 != null) writer.Write(frame.Pcm16);
                writer.Flush();
                return output.ToArray();
            }
        }
    }
}
