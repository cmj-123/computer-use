using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void PartialVoiceTests()
        {
            Test("Partial transcripts commit clauses while speech continues", delegate
            {
                var committer = new PartialCommitter();
                IsTrue(committer.Update("打开记") == null);
                IsTrue(committer.Update("打开记事本") == null);
                Equal("打开记事本", committer.Update("打开记事本，然后输入你好"));
                Equal(1, committer.Clauses);
                IsTrue(committer.Update("打开记事本，然后输入你好") == null);
                Equal("然后输入你好", committer.Finish("打开记事本，然后输入你好"));

                var linked = new PartialCommitter();
                Equal("把A1填红", linked.Update("把A1填红然后把B2填蓝然后保存"));
                Equal(1, linked.Clauses);
                Equal("然后把B2填蓝", linked.Update("把A1填红然后把B2填蓝然后保存"));
                Equal(2, linked.Clauses);
                IsTrue(linked.Update("把A1填红然后把B2填蓝然后保存") == null);
                Equal("然后保存", linked.Finish("把A1填红然后把B2填蓝然后保存"));

                var punctuated = new PartialCommitter();
                Equal("把A1填红", punctuated.Update("把A1填红，再把B2填蓝，保存"));
                Equal("再把B2填蓝", punctuated.Update("把A1填红，再把B2填蓝，保存"));
                Equal("保存", punctuated.Finish("把A1填红，再把B2填蓝，保存"));

                var prefix = new PartialCommitter();
                IsTrue(prefix.Update("排队，打开画图") == null);
                Equal("排队，打开画图", prefix.Finish("排队，打开画图"));
                var amend = new PartialCommitter();
                IsTrue(amend.Update("改成，整理文档") == null);
                Equal("改成，整理文档", amend.Finish("改成，整理文档"));
                var mismatch = new PartialCommitter();
                Equal("打开记事本", mismatch.Update("打开记事本，然后"));
                Equal("", mismatch.Finish("完全不同的另一句话"));
                var plain = new PartialCommitter();
                Equal("整理表格", plain.Finish("整理表格。"));
            });

            Test("Connector-prefixed clauses steer the running task", delegate
            {
                Equal(NaturalIntent.Steer, IntentRouter.Classify("然后输入你好").Kind);
                Equal(NaturalIntent.Steer, IntentRouter.Classify("然后把颜色改成红色").Kind);
                Equal(NaturalIntent.Steer, IntentRouter.Classify("最后保存一下").Kind);
                Equal(NaturalIntent.None, IntentRouter.Classify("然后呢").Kind);
                Equal(NaturalIntent.None, IntentRouter.Classify("接着做").Kind);
            });

            Test("Continuous ASR emits partial transcripts while speech is still open", delegate
            {
                var source = new FakeAudioSource();
                AddFrames(source, 10, true);
                var transcriber = new ImmediatePartialTranscriber("打开记事本，然后");
                var stream = new ContinuousAsrStream(transcriber, source, true, 120);
                var got = new ManualResetEvent(false);
                string partial = "";
                stream.PartialTranscript += delegate(string value) { partial = value; got.Set(); };
                stream.Start();
                try
                {
                    IsTrue(got.WaitOne(1800));
                    Equal("打开记事本，然后", partial);
                    IsTrue(transcriber.Calls >= 1);
                }
                finally
                {
                    stream.Stop();
                    stream.Dispose();
                    got.Close();
                }
            });
        }

        sealed class ImmediatePartialTranscriber : IAudioTranscriber
        {
            readonly string text;
            public int Calls;
            public ImmediatePartialTranscriber(string text) { this.text = text; }
            public Task<string> TranscribeAsync(IList<AudioFrame> frames, CancellationToken token)
            {
                Interlocked.Increment(ref Calls);
                return Task.FromResult(text);
            }
            public void Dispose() { }
        }
    }
}
