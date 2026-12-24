using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void SpeechTests()
        {
            Test("Speech preprocessing lifts quiet audio and pads utterances", delegate
            {
                var frames = new List<AudioFrame> { Tone(1, 120), Tone(2, 120) };
                double before = SpeechSegments.Rms(frames[0].Pcm16);
                var enhanced = SpeechAudio.Enhance(frames);
                Equal(2, enhanced.Count);
                Equal(1L, enhanced[0].Sequence);
                double after = SpeechSegments.Rms(enhanced[0].Pcm16);
                IsTrue(after > before * 3);
                IsTrue(after > 500);
                for (int i = 0; i < enhanced[0].Pcm16.Length; i += 2)
                {
                    short sample = (short)(enhanced[0].Pcm16[i] | (enhanced[0].Pcm16[i + 1] << 8));
                    IsTrue(sample >= -32768 && sample <= 32767);
                }
                var padded = SpeechAudio.WithPadding(enhanced);
                Equal(5, padded.Count);
                Equal(3200, padded[0].Pcm16.Length);
                Equal(3200, padded[padded.Count - 1].Pcm16.Length);
                for (int i = 0; i < padded[0].Pcm16.Length; i++)
                    Equal((byte)0, padded[0].Pcm16[i]);
                for (int i = 0; i < padded[padded.Count - 1].Pcm16.Length; i++)
                    Equal((byte)0, padded[padded.Count - 1].Pcm16[i]);
                double silent = SpeechSegments.Rms(new byte[3200]);
                Equal(0.0, silent);
            });

            Test("Voice transcript normalization joins split Han and full-width digits", delegate
            {
                Equal("打开浏览器", VoiceText.Normalize("打 开 浏 览 器"));
                Equal("打开浏览器", VoiceText.Normalize("打 开 浏 览 器。"));
                Equal("排队，打开记事本", VoiceText.Normalize("排 队， 打 开 记 事 本"));
                Equal("打开 Edge 浏览器", VoiceText.Normalize("打开 　Edge 浏览器！"));
                Equal("点击编号3", VoiceText.Normalize("点击编号３"));
                Equal("hello world", VoiceText.Normalize(" hello   world "));
                Equal("", VoiceText.Normalize("   。  "));
            });

            Test("ASR policy prefers cloud dictation only for DeepSeek credentials", delegate
            {
                var settings = new AppSettings { BaseUrl = "https://api.deepseek.com", Model = "deepseek-flash" };
                IsFalse(AsrPolicy.UseRemote(settings));
                settings.ApiKey = "sk-test";
                IsTrue(AsrPolicy.UseRemote(settings));
                Equal("DeepSeek 听写", AsrPolicy.Label(settings));
                settings.BaseUrl = "https://dashscope.aliyuncs.com/compatible-mode/v1";
                settings.Model = "qwen3.8-flash";
                IsFalse(AsrPolicy.UseRemote(settings));
                settings.AsrMode = "deepseek";
                IsTrue(AsrPolicy.UseRemote(settings));
                settings.AsrMode = "local";
                IsFalse(AsrPolicy.UseRemote(settings));
                settings.AsrMode = "auto";
                settings.BaseUrl = "https://api.deepseek.com";
                settings.Model = "deepseek-flash";
                settings.ApiKey = "sk-test";
                IsTrue(AsrPolicy.UseRemote(settings));
                settings.DeepSeekAsrEnabled = true;
                settings.AsrMode = "auto";
                IsTrue(AsrPolicy.UseRemote(settings));
            });

            Test("ASR mode round trips and legacy settings upgrade to auto", delegate
            {
                string dir = Path.Combine(Path.GetTempPath(), "cu-asr-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    string file = Path.Combine(dir, "settings.json");
                    var settings = new AppSettings();
                    Equal("auto", settings.AsrMode);
                    settings.Save(file);
                    Equal("auto", AppSettings.Load(file).AsrMode);
                    settings.AsrMode = "deepseek";
                    settings.Save(file);
                    var deep = AppSettings.Load(file);
                    Equal("deepseek", deep.AsrMode); IsTrue(deep.DeepSeekAsrEnabled);
                    settings.AsrMode = "local";
                    settings.DeepSeekAsrEnabled = true;
                    settings.Save(file);
                    var local = AppSettings.Load(file);
                    Equal("local", local.AsrMode); IsFalse(local.DeepSeekAsrEnabled);

                    string legacyOff = Path.Combine(dir, "legacy-off.json");
                    File.WriteAllText(legacyOff, "{\"base_url\":\"https://api.deepseek.com\",\"model\":\"deepseek-flash\",\"deepseek_asr_enabled\":false}");
                    Equal("auto", AppSettings.Load(legacyOff).AsrMode);
                    string legacyOn = Path.Combine(dir, "legacy-on.json");
                    File.WriteAllText(legacyOn, "{\"base_url\":\"https://api.deepseek.com\",\"model\":\"deepseek-flash\",\"deepseek_asr_enabled\":true}");
                    var on = AppSettings.Load(legacyOn);
                    Equal("deepseek", on.AsrMode); IsTrue(on.DeepSeekAsrEnabled);
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });

            Test("Speech segmentation follows the adaptive ambient noise floor", delegate
            {
                Equal(110.0, SpeechSegments.Threshold(0));
                IsTrue(SpeechSegments.Threshold(200) > 300 && SpeechSegments.Threshold(200) < 400);
                IsTrue(SpeechSegments.Threshold(5000) <= 700);

                var segments = new SpeechSegments();
                var frames = new List<AudioFrame>();
                int sequence = 0;
                for (int i = 0; i < 30; i++) frames.Add(Tone(++sequence, 200));
                IsTrue(segments.Next(frames) == null);
                for (int i = 0; i < 10; i++) frames.Add(Tone(++sequence, 900));
                for (int i = 0; i < 5; i++) frames.Add(Tone(++sequence, 0));
                var result = segments.Next(frames);
                IsTrue(result != null);
                Equal(16, result.Count);
            });
        }

        static AudioFrame Tone(int sequence, short amplitude, int samples = 1600)
        {
            byte[] pcm = new byte[samples * 2];
            for (int i = 0; i < samples; i++)
            {
                short value = (short)((i % 2 == 0) ? amplitude : -amplitude);
                pcm[i * 2] = (byte)(value & 0xFF);
                pcm[i * 2 + 1] = (byte)((value >> 8) & 0xFF);
            }
            return new AudioFrame(pcm, DateTime.UtcNow, sequence);
        }
    }
}
