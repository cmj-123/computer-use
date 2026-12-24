using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        sealed class ScriptedView : IIsolatedSource
        {
            public volatile string Image = "one";
            public volatile bool Missing;
            public int Captures;
            public Rectangle Area { get { if (Missing) throw new FrameUnavailable(); return new Rectangle(-200,10,640,400); } }
            public ScreenObservation Capture()
            {
                Interlocked.Increment(ref Captures);
                return new ScreenObservation { Area = Area, ForegroundTitle = "fixture", DataUrl = Image, Surfaces = new WindowSurface[0] };
            }
        }

        static void IndependentTests()
        {
            WorkflowTests();
            RoutingTests();
            Test("Public URL planning can pause, resume and stop without reading an existing screen",delegate {
                var listener=new TcpListener(IPAddress.Loopback,0);
                listener.Start();
                var config=LocalSettings(listener,false);
                config.Mode="independent";
                var view=new ScriptedView{ Image="must-not-be-uploaded" };
                var agent=new Agent(config,null){View=view,Web=new BrowserSession().Create("edge","搜索论文")};
                try
                {
                    var first=listener.AcceptTcpClientAsync();
                    var run=agent.StartAsync("在网上查找论文");
                    for(int i=0;i<2;i++)
                    {
                        IsTrue(first.Wait(2200));
                        using(var client=first.Result)
                        {
                            client.ReceiveTimeout=1800;
                            string body=Encoding.UTF8.GetString(ReadRequest(client.GetStream()));
                            IsTrue(body.Contains("navigate"));
                            IsFalse(body.Contains("image_url") || body.Contains(view.Image));
                            Equal(0,view.Captures);
                            if(i==0)
                            {
                                agent.TogglePause();
                                IsTrue(agent.IsPaused);
                                first=listener.AcceptTcpClientAsync();
                                IsFalse(first.Wait(180));
                                agent.TogglePause();
                            }
                            else agent.Stop();
                        }
                    }
                    IsTrue(run.Wait(1600));
                    Equal(0,view.Captures);
                    IsFalse(agent.Completed);
                }
                finally { agent.Dispose();listener.Stop(); }
            });
            Test("Launch requests accept known apps only and respect negation",delegate {
                Equal("edge,记事本",String.Join(",",AppLaunch.Requested("打开 Edge，再启动记事本，再打开 Edge")));
                Equal(0,AppLaunch.Requested("不要打开 Chrome，别启动画图，不需要运行记事本").Length);
                Equal(0,AppLaunch.Requested(@"打开 C:\fake.exe 运行 powershell 打开 Edge.exe").Length);
                Equal(0,AppLaunch.Requested("只查看已有 Edge 网页").Length);
            });
            Test("Launch-only commands use local resolution without losing follow-up actions",delegate {
                foreach(string request in new[]{"打开微信","请帮我打开 WeChat。","把微信打开","启动一下微信客户端","切换到 Weixin","调出微信"})
                    Equal("微信",AppLaunch.Single(request));
                Equal("计算器",AppLaunch.Single("打开计算器"));
                Equal("visual studio code",AppLaunch.Single("打开 Visual Studio Code"));
                Equal("企业微信",AppLaunch.Single("打开企业微信"));
                Equal("微信",String.Join(",",AppLaunch.Requested("打开微信，搜索联系人")));
                Equal(null,AppLaunch.Single("打开微信，搜索联系人"));
                Equal(null,AppLaunch.Single("不要打开微信"));
                Equal(0,AppLaunch.Requested("不要再打开微信").Length);
                Equal(0,AppLaunch.Requested("在输入框输入打开微信").Length);
                Equal(0,AppLaunch.Requested("查看订单\n助手提问（仅供参考） 打开微信").Length);
                Equal(0,AppLaunch.Requested("打开微信支付").Length);
                Equal(-1,AppRouter.Rank("打开企业微信","Qt51514QWindowIcon","微信"));
                IsTrue(AppRouter.Rank("在 WeChat 查看","Qt51514QWindowIcon","微信")>=0);
                var task="打开微信，再打开画图";
                IsTrue(AppLaunch.OnlyLaunches(task,AppLaunch.Requested(task)));
                IsFalse(AppLaunch.OnlyLaunches(task+"，再画一个圆",AppLaunch.Requested(task)));
            });
            Test("Installed launch targets must be local executables without arguments",delegate {
                IsTrue(InstalledApps.Allowed(@"D:\app\Weixin\Weixin.exe",""));
                IsFalse(InstalledApps.Allowed(@"D:\app\Weixin\Uninstall.exe",""));
                IsFalse(InstalledApps.Allowed(@"D:\app\app.exe","--run"));
                IsFalse(InstalledApps.Allowed(@"\\server\app.exe",""));
                IsFalse(InstalledApps.Allowed(@"D:\app\file.cmd",""));
                IsFalse(InstalledApps.Allowed(@"C:\Windows\System32\cmd.exe",""));
            });
            Test("Routing recognizes a named Edge page even with extra tabs",delegate {
                Equal(1,AppRouter.Rank("在测验网页中查看编号","Chrome_WidgetWin_1","测验 和另外 1 个页面 - 个人 - Microsoft Edge"));
                Equal(0,AppRouter.Rank("Quiz in Edge","Chrome_WidgetWin_1","Quiz and 2 more pages - Microsoft Edge"));
                Equal(0,AppRouter.Rank("记事本","Notepad","记事本"));
                IsFalse(WindowHints.SameWindows(new ScreenFrame("a","test",Rectangle.Empty,DateTime.UtcNow),
                    new ScreenFrame("a","test",Rectangle.Empty,DateTime.UtcNow)));
            });
            Test("Automatic routing prefers exact folders and separates browser brands",delegate {
                Equal(1,AppRouter.Rank("从收件箱复制到归档","CabinetWClass",@"C:\Work\收件箱"));
                Equal(7,AppRouter.Rank("从收件箱复制到归档","CabinetWClass","归档"));
                IsTrue(AppRouter.Rank("在Edge浏览器填表","Chrome_WidgetWin_1","Test - Microsoft Edge")>=100000);
                Equal(-1,AppRouter.Rank("在Edge浏览器填表","Chrome_WidgetWin_1","Other - Google Chrome"));
                Equal(-1,AppRouter.Rank("观察画面","XLMAIN","Book - Excel"));
                IsTrue(AppRouter.Rank("Excel 和 Word","OpusApp","Doc - Word")>=100000);
            });
            Test("Window names retain separators and file actions identify their source",delegate {
                Equal(1,AppRouter.Rank("从收件箱复制","CabinetWClass","收件箱 - 文件资源管理器"));
                Equal(2,AppRouter.Rank("归档项目 - 甲到目标","CabinetWClass",@"C:\目录\项目 - 甲"));
                Equal(-1,AppRouter.Rank("归档项目到目标","CabinetWClass","项目 - 乙"));
                var p=Plan.Parse(@"{""action"":""right_click"",""file"":""memo.txt"",""x"":1,""y"":2}");
                IsTrue(p.Describe().Contains("memo.txt"));
            });
            Test("Shell exposes the native copy verb and exactly one private CF_HDROP path",delegate {
                var file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"shell-"+Guid.NewGuid().ToString("N")+".txt");
                try
                {
                    File.WriteAllText(file,"test");
                    using(var command=new ShellTransfer.CommandMenu())
                    {
                        Equal(file,ShellTransfer.Resolve(file,true,delegate{},command));
                        IsFalse(command.IsInvalid);
                    }
                    Equal(file,ShellTransfer.Resolve(file,false,delegate{}));
                    Throws(delegate { ShellTransfer.Resolve(file,true,delegate{throw new OperationCanceledException();}); });
                }
                finally { File.Delete(file); }
            });
            Test("Cross-process drop requires an explicit named destination",delegate {
                IsTrue(IndependentInput.ExplicitDrop("把文件拖放到 Drop123","Drop123"));
                IsFalse(IndependentInput.ExplicitDrop("复制文件到 Drop123","Drop123"));
                IsFalse(IndependentInput.ExplicitDrop("不要拖放到 Drop123","Drop123"));
                IsFalse(IndependentInput.ExplicitDrop("复制文件到 Drop","Drop"));
                IsTrue(IndependentInput.ExplicitDrop("Drag the report into Drop123","Drop123"));
                IsFalse(IndependentInput.ExplicitDrop("把文件拖放到别处","Drop123"));
                IsFalse(IndependentInput.ExplicitDrop("把文件拖放到别处",""));
            });
            Test("Explorer file plans reject paths, reserved names and global input",delegate {
                foreach(var name in new [] {"..","aux.txt","../note.txt",@"a\b","a:b","trailing.","NUL","*.txt"})
                    IsFalse(ExplorerTarget.ValidName(name));
                var p=Plan.Parse(@"{""action"":""drag"",""x"":12,""y"":34,""x2"":777,""y2"":888,""file"":""说明.txt""}");
                Equal("说明.txt",p.FileName);
                Throws(delegate { Win32.Execute(p,Rectangle.Empty,null); });
                Throws(delegate { Plan.Parse(@"{""action"":""right_click"",""x"":1,""y"":1,""file"":""../file""}"); });
                IsTrue(ExplorerTarget.CopyRequested("把这个文件拖到另一窗口"));
                IsFalse(ExplorerTarget.CopyRequested("查看文件列表"));
            });
            Test("File copy cancels cleanly, rechecks before commit and refuses overwrite",delegate {
                var root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-"+Guid.NewGuid().ToString("N"));
                var dest=Directory.CreateDirectory(Path.Combine(root,"dest")).FullName;
                var path=Path.Combine(root,"test.txt");
                var result=Path.Combine(dest,"test.txt");
                try {
                    File.WriteAllText(path,new string('a',300000));
                    int count=0;
                    Throws(delegate { ExplorerTarget.Copy(path,dest,delegate{},delegate{ if(++count==2) throw new OperationCanceledException(); }); });
                    Equal(2,count);
                    Equal(0,Directory.GetFiles(dest).Length);
                    count=0;
                    Throws(delegate { ExplorerTarget.Copy(path,dest,delegate{ if(++count==2) throw new TargetChanged("changed"); },delegate{}); });
                    Equal(2,count);
                    Equal(0,Directory.GetFiles(dest).Length);
                    ExplorerTarget.Copy(path,dest,delegate{},delegate{});
                    File.WriteAllText(path,"new");
                    Throws(delegate { ExplorerTarget.Copy(path,dest,delegate{},delegate{}); });
                    Equal(300000,File.ReadAllText(result).Length);
                    Equal("new",File.ReadAllText(path));
                } finally {
                    File.Delete(result); File.Delete(path); Directory.Delete(dest); Directory.Delete(root);
                }
            });
            Test("Direct Office writes require one visible cell or end anchor, never desktop input",delegate {
                var sheet = Plan.Parse(@"{""action"":""fill"",""x"":100,""y"":290,""cell"":""b3"",""text"":""0531""}");
                var doc = Plan.Parse(@"{""action"":""fill"",""x"":790,""y"":320,""anchor"":""end"",""text"":""0531""}");
                Equal("B3",sheet.Cell);
                IsTrue(sheet.WritesText && doc.WritesText && sheet.IsInput && doc.IsInput);
                Equal("end",doc.Anchor);
                foreach (string invalid in new [] {
                    @"""anchor"":""point"",""text"":""Z""", @"""cell"":""A2:B3"",""text"":""Z""",
                    @"""cell"":""A2"",""anchor"":""end"",""text"":""Z""", @"""text"":""Z""",
                    @"""cell"":""B3""", @"""cell"":""A2"",""text"":"" """, @"""anchor"":""end"",""text"":""X"",""key"":""enter""" })
                    Throws(delegate { Plan.Parse(@"{""action"":""fill"",""x"":55,""y"":30," + invalid + "}"); });
                Throws(delegate { Win32.Execute(sheet,new Rectangle(0,0,20,20),null); });
                var view = new ScriptedView();
                LocalSteps(new [] { @"{""action"":""fill"",""x"":1,""y"":2,""cell"":""B3"",""text"":""a""}",
                    @"{""action"":""done""}" },delegate(Agent agent) {
                        int actions = 0;
                        agent.ExecuteInput = delegate { actions++; };
                        agent.IndependentAction += delegate { actions++; };
                        IsTrue(agent.StartAsync("test").Wait(2500));
                        IsTrue(agent.Completed);
                        Equal(0,actions);
                    },view);
            });
            Test("Pointer flips at monitor edges while preserving its hotspot and background label",delegate {
                var pointer = new VirtualPointer();
                try
                {
                    var monitor = new Rectangle(-1920,-160,1920,1080);
                    foreach (double scale in new [] {1.0,1.25,1.5,2.0})
                    foreach (bool left in new [] {false,true})
                    foreach (bool up in new [] {false,true})
                    {
                        var tip = new Point(left ? monitor.Right-2 : monitor.Left+1,up ? monitor.Bottom-2 : monitor.Top+1);
                        var origin = pointer.Origin(tip,monitor,scale,scale);
                        Equal(tip.X,origin.X+(int)Math.Round((left ? pointer.Width-18 : 18)*scale));
                        Equal(tip.Y,origin.Y+(int)Math.Round((up ? pointer.Height-18 : 18)*scale));
                        pointer.Describe("Excel B3",true);
                        Equal("后台 · Excel B3",pointer.Caption);
                        pointer.Describe("",true);
                        Equal("后台操作",pointer.Caption);
                        pointer.Dismiss();
                        Equal("",pointer.Caption);
                    }
                }
                finally { pointer.Close(); }
            });
            Test("Range drags map a negative-origin slider and reject off-track drops",delegate {
                var rect = new Rectangle(-1800,200,301,101);
                Equal(.5,ControlMotion.Fraction(rect,new Point(-1650,250),false));
                Equal(.75,ControlMotion.Fraction(rect,new Point(-1650,225),true));
                Throws(delegate { ControlMotion.Fraction(rect,new Point(-1499,250),false); });
            });
            Test("OCR consumes only supported frame data, honors cancellation and keeps language boundaries",delegate {
                Equal("中文 Test Text",Ocr.CleanLine("中 文 Test Text"));
                var broken = new ScreenFrame("fixture","",new Rectangle(0,0,2,2),DateTime.UtcNow);
                Equal("",Ocr.ReadFrameAsync(broken,"zh-CN",CancellationToken.None).GetAwaiter().GetResult());
                using (var stop = new CancellationTokenSource())
                {
                    stop.Cancel();
                    Throws(delegate { Ocr.ReadFrameAsync(broken,"zh-CN",stop.Token).GetAwaiter().GetResult(); });
                }
            });
            Test("Settings leave save and cancel visible above a scrollable form",delegate {
                var main = new SettingsWindow(new AppSettings());
                try
                {
                    var root = (System.Windows.Controls.DockPanel)main.Content;
                    root.Width = 480; root.Height = 350;
                    Render(root,1.25);
                    var buttons = (System.Windows.Controls.StackPanel)root.Children[0];
                    var scroll = (System.Windows.Controls.ScrollViewer)root.Children[1];
                    IsTrue(buttons.ActualHeight > 22);
                    IsTrue(buttons.TranslatePoint(new System.Windows.Point(0,buttons.ActualHeight),root).Y <= root.Height);
                    IsTrue(scroll.ScrollableHeight > 10);
                }
                finally { main.Close(); }
            });
            Test("A single physical Esc fires stop and injected keys are ignored",delegate {
                int count = 0;
                Action onEscape = delegate { count++; };
                Win32.EscapePressed += onEscape;
                try
                {
                    Win32.KeyboardSignal(0x1b,0x10);
                    Win32.KeyboardSignal(0x41,0);
                    Equal(0,count);
                    Win32.KeyboardSignal(0x1b,0);
                    Equal(1,count);
                }
                finally { Win32.EscapePressed -= onEscape; }
            });
            Test("Frame cache keeps exact pixels, metadata is live and a one-pixel change invalidates it",delegate {
                var cache = new FrameEncoder();
                var settings = new AppSettings();
                var area = new Rectangle(-320,10,1280,720);
                string data;
                using (var image = new Bitmap(area.Width,area.Height,System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(image)) g.Clear(Color.White);
                    using (var first = Screen.Encode(settings,(Bitmap)image.Clone(),area,IntPtr.Zero,"old",cache))
                        data = first.DataUrl;
                    using (var second = Screen.Encode(settings,(Bitmap)image.Clone(),area,IntPtr.Zero,"new",cache))
                    {
                        IsTrue(Object.ReferenceEquals(data,second.DataUrl));
                        Equal("new",second.ForegroundTitle);
                    }
                    image.SetPixel(703,600,Color.Black);
                    using (var third = Screen.Encode(settings,(Bitmap)image.Clone(),area,IntPtr.Zero,"test",cache))
                        IsFalse(Object.ReferenceEquals(data,third.DataUrl));
                    settings.VisionJpegQuality = 85;
                    using (Screen.Encode(settings,(Bitmap)image.Clone(),area,IntPtr.Zero,"test",cache)) { }
                    Equal(1L,cache.Reused);
                }
            });
            Test("Independent mode is explicit, never asks for action review, legacy modes retained",delegate {
                var config = new AppSettings();
                IsTrue(config.Independent);
                var p = Plan.Parse(@"{""action"":""click"",""x"":500,""y"":42,""confirm"":true}");
                IsFalse(Safety.NeedsReview(config.ControlMode,p,"提交"));
                config.Mode = "999";
                Equal(ControlMode.Review,config.ControlMode);
                IsTrue(Safety.NeedsReview(config.ControlMode,p,"提交"));
            });
            Test("Excel cell validation and literal-only writes",delegate {
                Equal("B3",Plan.Parse(@"{""action"":""click"",""x"":2,""y"":3,""cell"":""b3""}").Cell);
                IsTrue(Plan.ValidCell("XFD1048576"));
                foreach (string bad in new [] { "", "A0", "A01", "$B3", "XFE1", "XFD1048577", "B3:C4", "Sheet2!B3", "B 3", "A-2", "123" })
                    IsFalse(Plan.ValidCell(bad));
                Throws(delegate { Plan.Parse(@"{""action"":""type"",""cell"":""B3"",""text"":""bad""}"); });
                Equal("end",Plan.Parse(@"{""action"":""click"",""x"":10,""y"":100,""anchor"":""end""}").Anchor);
                Throws(delegate { Plan.Parse(@"{""action"":""click"",""x"":10,""y"":100,""anchor"":""end"",""cell"":""B3""}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""click"",""x"":10,""y"":100,""anchor"":""somewhere""}"); });
                foreach (var text in new [] { "  =1+1", "@formula", "+1", "-1", "" }) IsFalse(OfficeTarget.SafeLiteral(text));
                IsTrue(OfficeTarget.SafeLiteral("0042"));
            });
            Test("Virtual edit never splits UTF-16 pairs or CRLF",delegate {
                string sample = "a\U0001F642\r\nb";
                Equal(3,ControlTarget.After(sample,1));
                Equal(1,ControlTarget.Before(sample,3));
                Equal(3,ControlTarget.Before(sample,5));
                Equal(5,ControlTarget.After(sample,3));
            });
            Test("Missing binding or missing surface never routes keys to the foreground",delegate {
                var input = new IndependentInput();
                var frame = new ScreenFrame("one","fixture",new Rectangle(0,0,640,420),DateTime.UtcNow);
                Throws(delegate { input.Resolve(frame,Plan.Parse(@"{""action"":""type"",""text"":""ignored""}")); });
                Throws(delegate { input.Resolve(frame,Plan.Parse(@"{""action"":""key"",""key"":""enter""}")); });
                Throws(delegate { input.Resolve(frame,Plan.Parse(@"{""action"":""click"",""x"":100,""y"":200}")); });
                IsFalse(input.Bound);
            });
            Test("Scene change detects a single small digit but ignores a blinking caret",delegate {
                using (var bitmap = new Bitmap(1280,720))
                using (var g = Graphics.FromImage(bitmap))
                using (var font = new Font("Segoe UI",16,GraphicsUnit.Pixel))
                {
                    g.Clear(Color.White);
                    g.DrawString("8026",font,Brushes.RoyalBlue,340,300);
                    var before = new SceneMap(bitmap);
                    g.FillRectangle(Brushes.Black,401,302,1,19);
                    IsFalse(before.Changed(new SceneMap(bitmap)));
                    g.Clear(Color.White);
                    g.DrawString("8029",font,Brushes.RoyalBlue,340,300);
                    IsTrue(before.Changed(new SceneMap(bitmap)));
                }
            });
            Test("A final answer for a changed pinned view is discarded and rechecked",delegate {
                var view = new ScriptedView();
                LocalSteps(new [] { @"{""action"":""done"",""note"":""obsolete""}", @"{""action"":""done"",""note"":""verified""}" },
                    delegate(Agent agent) {
                        int requests = 0, done = 0;
                        string outcome = "";
                        agent.StateChanged += (phase,text) => {
                            if (phase == Phase.Thinking && ++requests == 1) view.Image = "two";
                            if (phase == Phase.Done) { done++; outcome = text; }
                        };
                        IsTrue(agent.StartAsync("read").Wait(2200));
                        Equal(1,done);
                        IsTrue(agent.Completed && outcome.Contains("verified"));
                        Equal(2L,agent.Latency.Requests);
                    },view);
            });
            Test("Scene comparisons reject changed destinations but allow unrelated user activity",delegate {
                using (var bitmap = new Bitmap(1200,720))
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.White);
                    var before = new SceneMap(bitmap);
                    g.FillRectangle(Brushes.Black,21,22,130,135);
                    var side = new SceneMap(bitmap);
                    IsTrue(before.Changed(side));
                    IsFalse(before.ChangedAt(side,500,500));
                    g.FillRectangle(Brushes.DarkBlue,553,315,90,90);
                    var current = new SceneMap(bitmap);
                    IsTrue(side.ChangedAt(current,500,500));
                    IsFalse(current.Changed(new SceneMap(bitmap)));
                }
            });
            Test("Late dictation cannot start a task, pause a duplicate goal or amend the next one",delegate {
                var main = new MainWindow(true);
                try
                {
                    Click(main.island.Mic);
                    main.Recognized("整理文档");
                    long original = main.queue.Generation;
                    main.FinishPreview(true);
                    main.Recognized("我在打电话",original);
                    IsFalse(main.queue.Running);
                    main.island.Input.Text = "整理文档";
                    main.SendDraft(false);
                    main.Recognized("暂停任务",original);
                    main.Recognized("补充，先看表格",original);
                    Equal(Phase.Thinking,main.phase);
                    Equal("整理文档",main.queue.Active);
                    main.Recognized("排队，核对总数",original);
                    Equal(1,main.queue.Count);
                    main.Recognized("暂停任务",main.queue.Generation);
                    Equal(Phase.Paused,main.phase);
                    main.Recognized("继续任务",main.queue.Generation);
                    Equal(Phase.Thinking,main.phase);
                }
                finally { main.Close(); }
            });
            Test("Incidental transcripts and commands inside longer sentences do not replace a task",delegate {
                var main = new MainWindow(true);
                try
                {
                    Click(main.island.Mic);
                    main.Recognized("整理表格");
                    main.Recognized("打开微信");
                    Equal("整理表格",main.queue.Active);
                    IsTrue(System.Windows.Automation.AutomationProperties.GetName(main.island.Status).Contains("改成"));
                    foreach (var words in new [] { "嗯", "取消订阅", "停止一下视频", "继续开会", "我说继续", "暂停任务提醒", "好", "改成。" })
                    {
                        main.Recognized(words);
                        Equal("整理表格",main.queue.Active);
                        Equal(Phase.Thinking,main.phase);
                    }
                    main.Recognized("改成，整理文档");
                    Equal("整理文档",main.queue.Active);
                    main.Recognized("排队，下一条"); Equal(1,main.queue.Count);
                    main.Recognized("暂停任务。"); Equal(Phase.Paused, main.phase);
                    main.Recognized("继续任务。"); Equal(Phase.Thinking,main.phase);
                    main.Recognized("停止任务。"); IsFalse(main.queue.Running); Equal(0,main.queue.Count);
                }
                finally { main.Close(); }
            });
            Test("Independent dispatch ignores takeover, holds on unsupported targets and stops without injection",delegate {
                var view = new ScriptedView();
                int sends = 0, prompts = 0;
                LocalSteps(new [] { @"{""action"":""type"",""text"":""one"",""confirm"":true}", @"{""action"":""key"",""key"":""enter""}" },
                    delegate(Agent agent) {
                        agent.ExecuteInput = delegate { sends++; };
                        agent.StateChanged += (phase,text) => { if (phase == Phase.Confirming) prompts++; };
                        var running = agent.StartAsync("test");
                        agent.NotifyUserMouseActivity();
                        IsFalse(agent.IsPaused);
                        IsTrue(SpinWait.SpinUntil(()=>agent.Latency.Requests == 2,3000));
                        Thread.Sleep(280);
                        IsTrue(agent.IsRunning && !agent.IsPaused);
                        Equal(2L,agent.Latency.Requests);
                        agent.Stop();
                        IsTrue(running.Wait(1200));
                        Equal(0,sends); Equal(0,prompts); IsFalse(agent.Completed);
                    },view);
            });
            Test("Monitoring a static scene consumes no extra model calls and resumes on a changed frame",delegate {
                var view = new ScriptedView();
                LocalSteps(new [] { @"{""action"":""watch"",""monitor"":true}", @"{""action"":""done""}" },delegate(Agent agent) {
                    var running = agent.StartAsync("watch");
                    IsTrue(SpinWait.SpinUntil(()=>view.Captures>=5,2000));
                    IsTrue(agent.IsRunning); Equal(1L,agent.Latency.Requests);
                    view.Image = "two";
                    IsTrue(running.Wait(2000)); IsTrue(agent.Completed);
                },view);
            });
            Test("Unavailable window automatically recovers without desktop fallback",delegate {
                var view = new ScriptedView { Missing = true };
                LocalSteps(new [] { @"{""action"":""done""}" },delegate(Agent agent) {
                    var running = agent.StartAsync("watch");
                    IsTrue(SpinWait.SpinUntil(()=>view.Captures>=2,2000));
                    IsTrue(agent.IsRunning); Equal(0L,agent.Latency.Requests);
                    view.Missing = false;
                    IsTrue(running.Wait(2200)); IsTrue(agent.Completed);
                },view);
            });
            Test("Extended model outage backs off, stays active and reconnects with a new frame",delegate {
                var listener = new TcpListener(IPAddress.Loopback,0);
                listener.Start();
                var config = LocalSettings(listener,false);
                config.Mode = "independent";
                var view = new ScriptedView();
                var agent = new Agent(config,null) { View = view };
                var last = "";
                var server = Task.Run(delegate {
                    for (int i=0;i<3;i++)
                    using (var client = listener.AcceptTcpClient())
                    using (var stream = client.GetStream())
                    {
                        last = Encoding.UTF8.GetString(ReadRequest(stream));
                        if (i == 2) WriteResponse(stream,200,"{\"choices\":[{\"message\":{\"content\":\"{\\\"action\\\":\\\"done\\\"}\"}}]}");
                        else WriteResponse(stream,503,"busy");
                    }
                });
                try
                {
                    int reconnecting = 0;
                    agent.StateChanged += (phase,detail) => {
                        if (phase == Phase.Watching && detail.Contains("重试")) Interlocked.Increment(ref reconnecting);
                    };
                    var run = agent.StartAsync("test");
                    IsTrue(SpinWait.SpinUntil(()=>Volatile.Read(ref reconnecting)>0,2400));
                    IsTrue(agent.IsRunning); IsFalse(agent.IsPaused);
                    view.Image = "after-network";
                    IsTrue(run.Wait(3600) && agent.Completed);
                    IsTrue(server.Wait(500));
                    IsTrue(last.Contains("after-network")); Equal(2L,agent.Latency.Requests);
                }
                finally { agent.Dispose(); listener.Stop(); }
            });
            Test("Explicit recheck wakes a static watch without a pause",delegate {
                var view = new ScriptedView();
                LocalSteps(new [] { @"{""action"":""watch"",""monitor"":true}", @"{""action"":""done""}" }, delegate(Agent agent) {
                    var running = agent.StartAsync("test");
                    IsTrue(SpinWait.SpinUntil(()=>agent.WaitingForChange,2000));
                    IsFalse(agent.IsPaused);
                    agent.Recheck();
                    IsTrue(running.Wait(1500)); IsTrue(agent.Completed);
                },view);
            });
            Test("Pause and stop remain responsive during a long independent wait",delegate {
                var view = new ScriptedView();
                LocalSteps(new [] { @"{""action"":""wait"",""ms"":5000}" },delegate(Agent agent) {
                    var running = agent.StartAsync("wait");
                    IsTrue(SpinWait.SpinUntil(()=>agent.Latency.Requests==1,2000));
                    Thread.Sleep(140);
                    agent.TogglePause();
                    IsTrue(agent.IsPaused);
                    int before = view.Captures;
                    Thread.Sleep(300);
                    IsTrue(view.Captures <= before+1);
                    agent.Stop(); IsTrue(running.Wait(600)); IsFalse(agent.Completed);
                },view);
            });
        }
    }
}
