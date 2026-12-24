using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void InteractionTests()
        {
            Test("Queue holds after questions and failures, supports priority replacement", delegate
            {
                var tasks = new TaskQueue();
                IsTrue(tasks.Submit("first", false));
                IsFalse(tasks.Submit("second", false));
                IsFalse(tasks.Submit("third", false));
                IsFalse(tasks.Finish(false, "which?"));
                IsTrue(tasks.Submit("A", false));
                IsTrue(tasks.Active.Contains("which?") && tasks.Active.EndsWith("A"));
                IsTrue(tasks.Finish(true, ""));
                Equal("second", tasks.Active);
                tasks.Submit("replace", true);
                IsTrue(tasks.Finish(false, ""));
                Equal("replace", tasks.Active);
                IsFalse(tasks.Finish(false, ""));
                IsTrue(tasks.Next());
                Equal("third", tasks.Active);
                tasks.Submit("never", false);
                tasks.Stop();
                IsFalse(tasks.Finish(false, ""));
                Equal(0, tasks.Count);
            });
            Test("Pen, label, box and clear never inject input; validate stroke bounds", delegate
            {
                var pen = Plan.Parse(@"{""action"":""draw"",""points"":[[0,0],[1000,1000]]}");
                Equal(2, pen.Stroke.Count);
                IsTrue(pen.IsAnnotation);
                IsFalse(pen.IsInput);
                IsFalse(Plan.Parse(@"{""action"":""mark"",""x"":2,""y"":3,""x2"":5,""y2"":9}").IsInput);
                IsFalse(Plan.Parse(@"{""action"":""label"",""x"":2,""y"":3,""note"":""测试""}").IsInput);
                IsTrue(Plan.Parse(@"{""action"":""clear""}").IsAnnotation);
                Throws(delegate { Plan.Parse(@"{""action"":""draw"",""points"":[[0,0],[1001,1]]}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""draw"",""points"":[[1,1]]}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""label"",""x"":2,""y"":3}"); });
            });
            Test("Monitor selection, negative origin and scaled annotations", delegate
            {
                var area = new System.Drawing.Rectangle(-1920, -100, 1920, 1080);
                var point = Coords.PointIn(area, 1000, 1000);
                Equal(-1, point.X); Equal(979, point.Y);
                var mapped = AnnotationWindow.Map(area, 1000, 1000, 960, 540);
                Equal(959.5, mapped.X); Equal(539.5, mapped.Y);
                foreach (var display in System.Windows.Forms.Screen.AllScreens)
                    Equal(display.Bounds, Screen.Area(display.DeviceName));
                Throws(delegate { Screen.Area("missing-device"); });
            });
            Test("After-header stalled SSE stops promptly", delegate
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                var ready = new ManualResetEventSlim();
                var release = new ManualResetEventSlim();
                var server = Task.Run(delegate {
                    using (var client = listener.AcceptTcpClient())
                    using (var stream = client.GetStream())
                    {
                        ReadRequest(stream);
                        var bytes = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nContent-Length: 2048\r\n\r\ndata: ");
                        stream.Write(bytes, 0, bytes.Length);
                        release.Wait(3500);
                    }
                });
                try
                {
                    using (var client = new ModelClient(LocalSettings(listener, true)))
                    using (var session = new RealtimeSession(client))
                    {
                        client.ResponseHeaders += delegate { ready.Set(); };
                        var run = session.DecideAsync("test", new List<string>(), 0, "", "", "", CancellationToken.None);
                        IsTrue(ready.Wait(2200));
                        Thread.Sleep(80);
                        session.Interrupt();
                        IsTrue(SpinWait.SpinUntil(() => run.IsCompleted, 1500));
                        IsTrue(run.IsCanceled);
                    }
                }
                finally { release.Set(); listener.Stop(); server.Wait(4000); }
            });
            Test("Reviewed click, typing and key use fresh screen feedback with simulated input", delegate
            {
                var executed = new List<string>();
                var reviews = new List<string>();
                LocalSteps(new[] { @"{""action"":""click"",""x"":500,""y"":500}", @"{""action"":""type"",""text"":""hello""}",
                    @"{""action"":""key"",""key"":""shift+tab""}", @"{""action"":""done""}" }, delegate(Agent agent) {
                    agent.ExecuteInput = delegate(Plan p, System.Drawing.Rectangle area, Action check) { check(); executed.Add(p.Action); };
                    agent.StateChanged += delegate(Phase phase, string detail)
                    {
                        if (phase == Phase.Confirming) { reviews.Add(detail); agent.Confirm(true); }
                    };
                    IsTrue(agent.StartAsync("local review").Wait(10000));
                    IsTrue(agent.Completed);
                });
                Equal("click,type,key", String.Join(",", executed));
                Equal(3, reviews.Count);
                IsTrue(reviews[1].Contains("hello") && reviews[2].Contains("SHIFT+TAB"));
            });
            Test("Rejected or interrupted review cannot execute later", delegate
            {
                foreach (bool reject in new[] { true, false })
                {
                    int executed = 0;
                    LocalSteps(new[] { @"{""action"":""click"",""x"":500,""y"":500}" }, delegate(Agent agent)
                    {
                        agent.ExecuteInput = delegate { executed++; };
                        agent.StateChanged += delegate(Phase phase, string detail)
                        {
                            if (phase == Phase.Confirming)
                            {
                                if (reject) agent.Confirm(false);
                                else agent.NotifyUserMouseActivity();
                            }
                        };
                        Task run = agent.StartAsync("review");
                        IsTrue(SpinWait.SpinUntil(() => agent.IsPaused, 4000));
                        agent.Confirm(true);
                        agent.Stop();
                        IsTrue(run.Wait(2000)); IsFalse(agent.Completed);
                    });
                    Equal(0, executed);
                }
            });
            Test("Takeover aborts in-flight action, resumes on a new observation", delegate
            {
                var active = new ManualResetEventSlim();
                int done = 0;
                LocalSteps(new[] { @"{""action"":""wait"",""ms"":5000}", @"{""action"":""done""}" }, delegate(Agent agent)
                {
                    agent.ExecuteInput = delegate(Plan plan, System.Drawing.Rectangle area, Action check)
                    {
                        active.Set();
                        Win32.Execute(plan, area, check);
                        done++;
                    };
                    var task = agent.StartAsync("test");
                    IsTrue(active.Wait(4000));
                    agent.NotifyUserMouseActivity();
                    IsTrue(agent.IsPaused);
                    agent.TogglePause();
                    IsTrue(task.Wait(4000)); IsTrue(agent.Completed);
                    Equal(0, done);
                });
            });
            Test("Idle, draft, voice, queue, pause, resume, stop and stale transcript", delegate
            {
                var main = new MainWindow(true);
                try
                {
                    var ui = main.island;
                    Equal(Visibility.Collapsed, ui.Status.Visibility);
                    ui.Input.Text = "中文指令";
                    Equal("发送指令", AutomationProperties.GetName(ui.Mic));
                    Click(ui.Mic);
                    Equal("中文指令", main.queue.Active);
                    Equal("停止任务", AutomationProperties.GetName(ui.Mic));
                    ui.Input.Text = "第二条";
                    main.SendDraft(false);
                    Equal(1, main.queue.Count);
                    Click(ui.Status); Equal(Phase.Paused, main.phase);
                    Click(ui.Status); Equal(Phase.Thinking, main.phase);
                    main.FinishPreview(true);
                    Equal("第二条", main.queue.Active);
                    Click(ui.Mic); IsFalse(main.queue.Running);
                    Click(ui.Mic); Equal(IslandMode.Listening, ui.Mode);
                    main.Recognized("语音任务");
                    main.Recognized("排队下一条");
                    Equal(1, main.queue.Count);
                    main.Recognized("补充，只看蓝色区域");
                    IsTrue(main.queue.Active.Contains("语音任务") && main.queue.Active.EndsWith("只看蓝色区域"));
                    Equal(1, main.queue.Count);
                    main.Recognized("暂停。"); Equal(Phase.Paused, main.phase);
                    main.Recognized("继续"); Equal(Phase.Thinking, main.phase);
                    main.Recognized("停止！");
                    main.Recognized("过期文本");
                    IsFalse(main.queue.Running); Equal(0, main.queue.Count);
                    IsFalse(MainWindow.DragThreshold(new Vector(.5, .5)));
                    IsTrue(MainWindow.DragThreshold(new Vector(24, 0)));
                }
                finally { main.Close(); }
            });
            Test("Compact WPF layout across eight states and snapshot export", RenderStates);
        }

        static AppSettings LocalSettings(TcpListener server, bool stream)
        {
            return new AppSettings { BaseUrl = "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port,
                Model = "test", Mode = "review", Stream = stream, VisionMaxWidth = 320, CaptureIntervalMs = 80 };
        }

        static void LocalSteps(string[] actions, Action<Agent> test, IScreenSource isolated = null, Action<string> inspect = null)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var config = LocalSettings(listener,false);
            if (isolated != null) config.Mode = "independent";
            var agent = new Agent(config, null);
            if (isolated != null) agent.View = isolated;
            var server = Task.Run(delegate
            {
                foreach (var action in actions)
                {
                    using (var client = listener.AcceptTcpClient())
                    using (var stream = client.GetStream())
                    {
                        var request = Encoding.UTF8.GetString(ReadRequest(stream));
                        IsTrue(request.Contains("image_url"));
                        if (inspect != null) inspect(request);
                        WriteResponse(stream, 200, "{\"choices\":[{\"message\":{\"content\":" + Json.Encode(action) + "}}]}");
                    }
                }
            });
            try { test(agent); IsTrue(server.Wait(2000)); }
            finally { agent.Dispose(); listener.Stop(); }
        }

        static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }

        static void RenderStates()
        {
            var canvas = new Canvas { Width = 736, Height = 472, Background = new LinearGradientBrush(
                Color.FromRgb(235,239,244), Color.FromRgb(165,184,206), 35) };
            var phases = new[] { Phase.Idle, Phase.Idle, Phase.Idle, Phase.Thinking, Phase.Paused, Phase.Confirming, Phase.Asking, Phase.Done };
            var labels = new[] { "", "", "正在聆听", "分析屏幕 · 第 2 步", "点击继续 · 鼠标接管 · 已暂停", "等待审阅", "需要整理哪一周的记录？", "已完成 · 会议记录已整理" };
            var bars = new List<VoiceIsland>();
            for (int i = 0; i < phases.Length; i++)
            {
                var ui = new VoiceIsland(() => .66, false);
                bars.Add(ui);
                ui.SetGlass(null);
                if (i == 1) ui.Input.Text = "整理本周的会议记录";
                ui.Present(phases[i], i == 2, labels[i], i == 3 ? 2 : 0);
                Canvas.SetLeft(ui.Root, 14 + (i % 2) * 368);
                Canvas.SetTop(ui.Root, 18 + (i / 2) * 112);
                canvas.Children.Add(ui.Root);
            }
            canvas.Measure(new Size(canvas.Width, canvas.Height));
            canvas.Arrange(new Rect(0, 0, canvas.Width, canvas.Height));
            canvas.UpdateLayout();
            foreach (var ui in bars)
            {
                Equal(308.0, ui.Body.ActualWidth); Equal(46.0, ui.Body.ActualHeight);
                Equal(32.0, ui.Mic.ActualHeight);
                IsTrue(ui.Input.ActualWidth >= 185);
                if (ui.Status.Visibility == Visibility.Visible) IsTrue(ui.Status.TranslatePoint(new Point(), ui.Root).Y > 58);
            }
            var image = new RenderTargetBitmap(1472, 944, 192, 192, PixelFormats.Pbgra32);
            image.Render(canvas);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "states.png"))) encoder.Save(file);
        }
    }
}
