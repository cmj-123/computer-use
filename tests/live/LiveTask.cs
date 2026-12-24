using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Linq;

namespace ComputerUse
{
    internal sealed partial class MainWindow
    {
        internal Agent TestAgent { get { return agent; } }
        internal void TestSpeech(string text) { DispatchTranscript(text); }
        internal void TestMouse() { UserMouseActivity(true); }
        internal void TestKey() { UserKeyActivity(); }
        internal void TestEscape()
        {
            if (!Win32.EscapeMonitorActive) throw new Exception("No Windows keyboard hook");
            Win32.KeyboardSignal(0x1b,0);
        }
        internal void TestPause() { PauseResume(); }
        internal void TestStop() { StopAll(); }
        internal async Task TestChooseWindows(params WindowSurface[] views)
        {
            island.More.IsEnabled = true;
            try
            {
                island.More.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(100);
                var item = menu.Items.OfType<MenuItem>().Single(x => ((string)x.Header).StartsWith("操作窗口"));
                item.IsSubmenuOpen = true;
                await Task.Delay(170);
                if (!item.IsSubmenuOpen || item.Items.Count < 3) throw new Exception("Window submenu did not open");
                foreach (var pane in views)
                {
                    var choice = item.Items.OfType<MenuItem>().FirstOrDefault(x =>
                        x.Tag is WindowSurface && ((WindowSurface)x.Tag).Root == pane.Root && ((WindowSurface)x.Tag).Pid == pane.Pid);
                    if (choice == null || !choice.IsEnabled) throw new Exception("Missing test window in submenu");
                    choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    await Task.Delay(50);
                    if (!choice.IsChecked || !item.IsSubmenuOpen) throw new Exception("Window menu did not retain selection");
                }
                if (selected.Count != views.Length || !selected.Select(s=>s.Handle).SequenceEqual(views.Select(v=>v.Handle)))
                    throw new Exception("Unexpected selected windows");
            }
            finally
            {
                if (menu != null) menu.IsOpen = false;
                island.More.IsEnabled = false;
            }
        }
    }

    internal static partial class LiveProbe
    {
        static int Run(string option)
        {
            var settings = Settings();
            settings.Mode = "auto";
            string stop = "", resume = "";
            if (option == "--interrupt")
            {
                stop = Control(settings,"停止");
                resume = Control(settings,"继续");
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var window = new MainWindow(false, false, settings);
            window.island.Input.IsEnabled = false;
            window.island.More.IsEnabled = false;
            int exit = 1;
            window.Loaded += async delegate
            {
                try
                {
                    using (var pad = new TestPad(settings))
                    {
                        await Until(() => pad.Ready(), 5000, "waiting for focused test window");
                        var agent = window.TestAgent;
                        Log("Native hints " + ControlHints.Describe(Win32.GetForegroundWindow(),pad.Area,IntPtr.Zero));
                        agent.View = pad;
                        agent.ExecuteInput = pad.Execute;
                        agent.StateChanged += (state,detail) => Log("UI " + state +
                            (state == Phase.Error || state == Phase.Paused ? " " + SafeError(detail) : ""));
                        int connected = 0;
                        agent.SessionChanged += status => {
                            if (status == "已连接") System.Threading.Interlocked.Increment(ref connected);
                            Log("Session " + status + (status == "空闲" ? " last completed=" + agent.Latency.LastRequestMs + " ms" : ""));
                        };
                        if (option == "--interrupt")
                        {
                            window.TestSpeech("观察输入框的位置");
                            await Until(() => System.Threading.Volatile.Read(ref connected) > 0, 5000, "awaiting response headers");
                            if (!agent.IsRunning || agent.IsPaused || window.phase != Phase.Thinking) throw new Exception("Stop missed active request");
                            var timer = Stopwatch.StartNew();
                            window.TestSpeech(stop);
                            await Until(() => !window.queue.Running && !agent.IsRunning, 1500, "stopping");
                            Log("Stop to idle=" + timer.ElapsedMilliseconds + " ms");
                            if (pad.Inputs != 0 || agent.Completed) throw new Exception("Action after stop");
                        }
                        bool acoustic = false;
                        var text = await Task.Run(() => Listen(settings, out acoustic, option != "--acoustic"));
                        if (!IsTask(text)) throw new Exception("ASR mismatch");
                        if (!pad.Ready()) throw new Exception("Focus changed during speech");
                        var elapsed = Stopwatch.StartNew();
                        long before = agent.Latency.Requests;
                        window.TestSpeech(text);
                        if (option == "--interrupt")
                        {
                            await Until(() => System.Threading.Volatile.Read(ref connected) > 1, 4000, "awaiting open response stream");
                            if (agent.IsPaused || window.phase != Phase.Thinking || !agent.IsRunning) throw new Exception("Takeover missed request");
                            var detector = new MouseTakeoverDetector();
                            var timer = Stopwatch.StartNew();
                            bool external = false;
                            Action<bool> mouse = delegate { external = true; };
                            Action key = delegate { external = true; };
                            Win32.UserMouseActivity += mouse;
                            Win32.UserKeyActivity += key;
                            try
                            {
                                if (detector.Observe(false,true,0,0,DateTime.UtcNow)) window.TestMouse();
                                if (!agent.IsPaused || window.phase != Phase.Paused) throw new Exception("Not paused");
                                Log("Simulated takeover to paused=" + timer.ElapsedMilliseconds + " ms");
                                await Task.Delay(170);
                                int saved = pad.Shots;
                                await Task.Delay(350);
                                if (external || !agent.IsPaused || pad.Shots != saved || pad.Inputs != 0 || !pad.Ready())
                                    throw new Exception("Unexpected activity while paused");
                                timer.Restart();
                                window.TestSpeech(resume);
                                await Until(() => agent.Latency.Requests > before + 1, 2000, "waiting for fresh frame");
                                if (pad.Shots <= saved) throw new Exception("Reused stale frame");
                                Log("Resume to fresh request=" + timer.ElapsedMilliseconds + " ms");
                            }
                            finally { Win32.UserMouseActivity -= mouse; Win32.UserKeyActivity -= key; }
                        }
                        await Until(delegate {
                            if (agent.IsPaused || agent.Reviewing || agent.Latency.Requests > 8)
                                throw new Exception("Manual attention or step limit");
                            return !window.queue.Running;
                        }, 29000, "completing form");
                        if (!agent.Completed || !pad.Complete || pad.Inputs != 3) throw new Exception("Form result not verified");
                        Log("PASS click/type/click + green result + done, ASR to done=" + elapsed.ElapsedMilliseconds +
                            " ms; shots=" + pad.Shots + " decisions=" + agent.Latency.Requests + " acoustic=" + acoustic);
                        exit = option == "--acoustic" && !acoustic ? 2 : 0;
                    }
                }
                catch (Exception e) { Log("FAIL " + SafeError(e.Message)); }
                finally
                {
                    window.TestStop();
                    window.Close();
                    app.Shutdown(exit);
                }
            };
            app.Run(window);
            return exit;
        }

        static async Task Until(Func<bool> ready, int limit, string stage)
        {
            var timer = Stopwatch.StartNew();
            while (!ready())
            {
                if (timer.ElapsedMilliseconds > limit) throw new Exception("Timeout " + stage);
                await Task.Delay(10);
            }
        }
    }
}
