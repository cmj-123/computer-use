using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Cursor = System.Windows.Forms.Cursor;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        static void WpfPad()
        {
            var app = new Application();
            var window = new Window { Width = 420, Height = 250, Title = "Computer Use Test", Topmost = true, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize, Background = Brushes.White };
            var field = new TextBox { FontSize = 24, Margin = new Thickness(42,0,42,0), Height = 50 };
            var button = new Button { Content = "完成", HorizontalAlignment = HorizontalAlignment.Center, FontSize = 20, Width = 200, Height = 48 };
            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2,GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3,GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3,GridUnitType.Star) });
            layout.Children.Add(new TextBlock { Text = "6842", VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, FontSize = 25, Foreground = Brushes.RoyalBlue });
            var slider = new Slider { Width=120, Height=28, HorizontalAlignment=HorizontalAlignment.Right,
                VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,12,0), Minimum=0, Maximum=100, Value=25 };
            var password = new PasswordBox { Width=90, Height=26, HorizontalAlignment=HorizontalAlignment.Left,
                VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(12,0,0,0), Password="test" };
            var scroll = new ScrollViewer { Width=38, Height=80, HorizontalAlignment=HorizontalAlignment.Left,
                Content = new TextBlock { Text = "A\nB\nC\nD\nE\nF\nG\nH\nI", FontSize=15 } };
            Grid.SetRow(scroll,1);
            layout.Children.Add(slider); layout.Children.Add(password); layout.Children.Add(scroll);
            Grid.SetRow(field,1); Grid.SetRow(button,2);
            layout.Children.Add(field); layout.Children.Add(button);
            window.Content = layout;
            button.Click += delegate {
                if (field.Text != "6842" || slider.Value < 70 || slider.Value > 90 || scroll.VerticalOffset <= 0 || password.Password != "test") return;
                window.Title = "Computer Use Test - PASS";
                button.Content = "验证成功";
                button.Background = Brushes.PaleGreen;
            };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(35) };
            timer.Tick += delegate { timer.Stop(); window.Close(); };
            timer.Start();
            app.Run(window);
        }

        static int BackgroundControls()
        {
            var app = new Application();
            int exit = 1;
            var sentinel = new TextBox { Text = "我的前台窗口", FontSize = 15 };
            var main = new Window { Title = "Background test", Width = 200, Height = 90, Top = 35, Left = 24,
                ShowActivated = false, ShowInTaskbar = false, Content = sentinel };
            main.Loaded += async delegate {
                try
                {
                    var settings = new AppSettings();
                    await Task.Delay(150);
                    foreach (var covered in new [] { false, true })
                    foreach (var kind in new [] { "--native-pad", "--wpf-pad" })
                    using (var pad = new TestPad(settings,kind))
                    {
                        var pointer = new VirtualPointer();
                        Window cover = null;
                        IntPtr coverHandle = IntPtr.Zero;
                        var upper = new TextBox { Text = "正在使用其他应用", FontSize = 18,
                            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
                        try
                        {
                            await Until(() => pad.Ready(false),5000,"child pad");
                            await Task.Delay(200);
                            if (covered)
                            {
                                cover = new Window { Width=492, Height=330, Title="Other application", Content=upper,
                                    WindowStartupLocation=WindowStartupLocation.CenterScreen, ShowActivated=false,
                                    ShowInTaskbar=false, Topmost=true, WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize };
                                cover.Show();
                                coverHandle = new WindowInteropHelper(cover).Handle;
                                await Task.Delay(145);
                            }
                            var fg = Win32.GetForegroundWindow();
                            if (fg == IntPtr.Zero || fg == pad.Surface.Root) throw new Exception("Fixture must run in background");
                            var focus = ControlHints.Focus(fg);
                            var cursor = Cursor.Position;
                            Action verify = delegate {
                                if (fg != Win32.GetForegroundWindow() || focus != ControlHints.Focus(fg) ||
                                    sentinel.Text != "我的前台窗口" || upper.Text != "正在使用其他应用")
                                    throw new Exception("Foreground, overlying field or keyboard focus changed");
                                if (cursor != Cursor.Position) throw new Exception("System pointer moved");
                            };
                            verify();
                            Log("Background confirmed, system focus recorded " + kind + " covered=" + covered);
                            Action<IndependentInput.Destination> verifyHit = dst => {
                                var hit = WindowSurface.GetAncestor(Win32.TargetWindow(dst.Point),2);
                                if (hit != (covered ? coverHandle : dst.Surface.Root))
                                    throw new Exception("Pointer blocked hit test or unexpected stacking order " + WindowSurface.Class(hit));
                            };
                            var source = new WindowSource(settings,pad.Surface);
                            var input = new IndependentInput();
                            if (kind == "--wpf-pad")
                            {
                                foreach (string motion in new [] {
                                    "{\"action\":\"click\",\"x\":110,\"y\":128}",
                                    "{\"action\":\"drag\",\"x\":780,\"y\":125,\"x2\":915,\"y2\":125}",
                                    "{\"action\":\"scroll\",\"x\":30,\"y\":430,\"delta\":2}" })
                                using (var shot = source.Capture())
                                {
                                    Plan plan = Plan.Parse(motion);
                                    var f = new ScreenFrame(shot.DataUrl,shot.ForegroundTitle,shot.Area,DateTime.UtcNow) { Surfaces = shot.Surfaces };
                                    var dst = input.Resolve(f,plan);
                                    await pointer.Visit(dst.Point,true,verify);
                                    verifyHit(dst);
                                    if (plan.HasEnd) await pointer.Visit(dst.End,false,verify);
                                    bool blocked = false;
                                    try { await Task.Run(()=>input.Execute(dst,plan,delegate { })); }
                                    catch (TargetChanged error)
                                    {
                                        if (plan.Action != "click") throw;
                                        Log("Protected field refused " + error.Message);
                                        blocked = true;
                                    }
                                    if (blocked != (plan.Action == "click") || input.Bound) throw new Exception("Invalid protected field state");
                                    await Task.Delay(65);
                                    verify();
                                    Log("Motion " + plan.Action + " foreground unchanged");
                                }
                            }
                            foreach (string json in new [] {
                                "{\"action\":\"click\",\"x\":500,\"y\":450}",
                                "{\"action\":\"type\",\"text\":\"xyz\"}",
                                "{\"action\":\"key\",\"key\":\"ctrl+a\"}",
                                "{\"action\":\"type\",\"text\":\"6842\"}",
                                "{\"action\":\"click\",\"target\":\"完成\",\"x\":500,\"y\":805}" })
                            {
                                Plan plan = Plan.Parse(json);
                                using (var shot = source.Capture())
                                {
                                    var frame = new ScreenFrame(shot.DataUrl,shot.ForegroundTitle,shot.Area,DateTime.UtcNow) { Surfaces = shot.Surfaces };
                                    var dst = input.Resolve(frame,plan);
                                    await pointer.Visit(dst.Point,true,verify);
                                    verify();
                                    verifyHit(dst);
                                    if (plan.Target != null)
                                    {
                                        var wrong = Plan.Parse(json.Replace("完成","取消"));
                                        bool refused = false;
                                        try { await Task.Run(()=>input.Execute(dst,wrong,delegate {})); }
                                        catch (TargetChanged error) { refused = error.Message.Contains("名称"); }
                                        if (!refused || pad.Complete) throw new Exception("Wrong button was not refused");
                                        Log("PASS wrong button blocked " + kind);
                                    }
                                    await Task.Run(()=>input.Execute(dst,plan,delegate { }));
                                    pointer.Describe(input.Label,dst.Covered);
                                    if (dst.Covered != covered || pointer.Caption.StartsWith("后台") != covered)
                                        throw new Exception("Incorrect background pointer label");
                                    await Task.Delay(90);
                                    verify();
                                    Log(kind + " " + plan.Action + " " + input.Label + " focus unchanged");
                                }
                            }
                            await Until(() => pad.Complete,1500,"form readback");
                            verify();
                            Log("PASS " + kind + " background input / select / replace / invoke covered=" + covered);
                            if (kind == "--wpf-pad" && !covered)
                            using (var second = new TestPad(settings,"--native-pad"))
                            {
                                await Until(() => second.Ready(false),3500,"second pad");
                                var pair = new WindowSource(settings,pad.Surface,second.Surface);
                                using (var shot = pair.Capture())
                                {
                                    var frame = new ScreenFrame(shot.DataUrl,shot.ForegroundTitle,shot.Area,DateTime.UtcNow) { Surfaces = shot.Surfaces };
                                    bool rejected = false;
                                    try { input.Resolve(frame,Plan.Parse(@"{""action"":""drag"",""x"":200,""y"":200,""x2"":840,""y2"":200}")); }
                                    catch (TargetChanged error) { rejected = error.Message.Contains("跨窗口"); }
                                    if (!rejected) throw new Exception("Cross-window drag not rejected");
                                    verify();
                                    Log("PASS cross-window drag blocked");
                                }
                            }
                        }
                        finally { pointer.Close(); if (cover != null) cover.Close(); }
                    }
                    exit = 0;
                }
                catch (Exception error) { Log("FAIL " + error.GetType().Name + " " + SafeError(error.Message)); }
                finally { main.Close(); }
            };
            app.Run(main);
            return exit;
        }
    }
}
