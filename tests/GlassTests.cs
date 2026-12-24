using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Diagnostics;
using Drawing = System.Drawing;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void GlassTests()
        {
            Test("Physical work area clamp at negative origins and mixed scales", delegate {
                var desktop = new Drawing.Rectangle(-2560, -300, 2560, 1440);
                Equal(new Point(-2560, -300), MainWindow.Clamp(desktop, new Point(-2700,-800), new Vector(425,130)));
                Equal(new Point(-680,932), MainWindow.Clamp(desktop, new Point(-1,1190), new Vector(680,208)));
            });
            Test("Frost preserves backdrop color and diffuses fine stripes", delegate {
                using (var bitmap = new Drawing.Bitmap(616,92))
                using (var g = Drawing.Graphics.FromImage(bitmap))
                {
                    g.Clear(Drawing.Color.White);
                    for (int x = 0; x < bitmap.Width; x += 8) g.FillRectangle(Drawing.Brushes.Black,x,0,4,92);
                    var data = GlassBackdrop.Frost(bitmap);
                    for (int i = 0; i < data.Length; i++) IsTrue(data[i] >= 90 && data[i] <= 165);
                    g.Clear(Drawing.Color.FromArgb(210,100,40));
                    var warm = GlassBackdrop.Frost(bitmap);
                    Equal((byte)40,warm[0]); Equal((byte)210,warm[2]);
                }
            });
            Test("Capsule mask, contrast and clipping at 100/125/150/200 percent", RenderScaleSheet);
            Test("Menu layout, long task, constrained viewport and disabled actions", RenderMenu);
            Test("Reject on close and wrapped long feedback", delegate {
                bool? decision = null;
                var review = new ConfirmWindow(new string('文', 4000), value => decision = value);
                review.Close();
                Equal(false, decision.Value);
                var detail = new PromptWindow(null, new string('文', 1800));
                detail.Close();
            });
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--visual") >= 0)
            {
                Test("Annotation surface draws and clears without activation", LiveAnnotations);
                Test("Assistant island bounds place the mouse launch beside the capsule", LiveAssistantHome);
                Test("Closure engine captures a disappearing menu on the real desktop", LiveClosureDelayedCapture);
                Test("Virtual black mouse glides over the real desktop without focus or cursor change", LivePointer);
                Test("Live backdrop follows light and dark test windows", LiveGlass);
            }
        }

        static void LiveAnnotations()
        {
            var overlay = new AnnotationWindow();
            Window backdrop = null;
            try
            {
                var area = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                var foreground = Win32.GetForegroundWindow();
                var plan = Plan.Parse(@"{""action"":""draw"",""points"":[[100,100],[300,240],[400,125]]}");
                overlay.ShowMark(plan, "测试", area);
                overlay.UpdateLayout();
                Equal(foreground, Win32.GetForegroundWindow());
                var canvas = (Canvas)overlay.Content;
                Equal(2, canvas.Children.Count);
                var label = Plan.Parse(@"{""action"":""label"",""x"":1000,""y"":1000,""note"":""屏幕右下角文字测试""}");
                overlay.ShowMark(label, label.Note, area);
                overlay.UpdateLayout();
                var last = (Border)canvas.Children[2];
                IsTrue(Canvas.GetLeft(last) + last.ActualWidth <= overlay.Width + 1);
                IsTrue(Canvas.GetTop(last) + last.ActualHeight <= overlay.Height + 1);
                overlay.ClearMark();
                IsFalse(overlay.IsVisible);
                Equal(0, canvas.Children.Count);

                // Adaptive bubble tone against controlled light and dark windows.
                var work = SystemParameters.WorkArea;
                backdrop = new Window {
                    WindowStyle = WindowStyle.None, Width = 420, Height = 240, Left = work.Left + 40, Top = work.Top + 40,
                    ShowActivated = false, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true,
                    Background = Brushes.White
                };
                backdrop.Show();
                backdrop.UpdateLayout();
                PumpFor(350);
                var topLeft = backdrop.PointToScreen(new Point(0, 0));
                var bottomRight = backdrop.PointToScreen(new Point(backdrop.ActualWidth, backdrop.ActualHeight));
                area = new Drawing.Rectangle((int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y),
                    (int)Math.Round(bottomRight.X - topLeft.X), (int)Math.Round(bottomRight.Y - topLeft.Y));
                var bubble = Plan.Parse(@"{""action"":""label"",""x"":500,""y"":500,""note"":""自适应气泡""}");
                overlay.ShowMark(bubble, bubble.Note, area);
                overlay.UpdateLayout();
                Equal(1, canvas.Children.Count);
                var onLight = ((SolidColorBrush)((Border)canvas.Children[0]).Background).Color;
                IsTrue(onLight.R < 90 && onLight.G < 90 && onLight.B < 90);
                overlay.ClearMark();
                backdrop.Background = new SolidColorBrush(Color.FromRgb(16, 20, 28));
                PumpFor(350);
                overlay.ShowMark(bubble, bubble.Note, area);
                overlay.UpdateLayout();
                Equal(1, canvas.Children.Count);
                var onDark = ((SolidColorBrush)((Border)canvas.Children[0]).Background).Color;
                IsTrue(onDark.R > 220 && onDark.G > 220 && onDark.B > 220);
                overlay.ClearMark();
            }
            finally { if (backdrop != null) backdrop.Close(); overlay.Close(); }
        }

        static void PumpFor(int ms)
        {
            var frame = new DispatcherFrame();
            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            tick.Tick += delegate { tick.Stop(); frame.Continue = false; };
            tick.Start();
            Dispatcher.PushFrame(frame);
        }

        // The launch point must hug the real capsule at the current DPI, no
        // matter where the island sits on the desktop.
        static void LiveAssistantHome()
        {
            var main = new MainWindow(true);
            try
            {
                main.Show();
                main.UpdateLayout();
                var bounds = main.AssistantBounds();
                var work = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(main).Handle).WorkingArea;
                IsTrue(bounds.Width > 100 && bounds.Height > 30);
                IsTrue(work.Contains(bounds));
                var origin = main.island.Body.PointToScreen(new Point(0, 0));
                Equal((int)Math.Round(origin.X), bounds.Left);
                Equal((int)Math.Round(origin.Y), bounds.Top);
                var target = new Drawing.Point(work.Left + work.Width * 2 / 3, work.Top + work.Height / 2);
                var launch = VirtualPointer.LaunchPoint(bounds, target);
                IsFalse(bounds.Contains(launch));
                IsTrue(Math.Abs(launch.X - bounds.Right) <= 30 || Math.Abs(launch.Y - bounds.Bottom) <= 30 ||
                    Math.Abs(launch.X - bounds.Left) <= 30 || Math.Abs(launch.Y - bounds.Top) <= 30);
            }
            finally { main.Close(); }
        }

        // Optional interactive smoke test: a real frame on the desktop verifies
        // that the mouse and its trail never take focus, never move the system
        // cursor and never block hit-testing of the application underneath.
        static void LivePointer()
        {
            var pointer = new VirtualPointer();
            try
            {
                var work = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                var home = new Drawing.Rectangle(work.Left + (work.Width - 680) / 2, work.Top + 10, 680, 208);
                pointer.Home = delegate { return home; };
                var foreground = Win32.GetForegroundWindow();
                var cursor = System.Windows.Forms.Cursor.Position;
                var target = new Drawing.Point(work.Left + work.Width * 2 / 3, work.Top + work.Height * 2 / 5);
                var samples = new System.Collections.Generic.List<Drawing.Point>();
                var visit = VisitPumped(pointer, target, true, false, samples, null);
                visit.GetAwaiter().GetResult();
                IsTrue(pointer.IsVisible);
                Equal(target, pointer.Position);
                // The mouse must never take focus or move the hardware cursor.
                // Only assert that when the user was not operating the desktop
                // during the glide; otherwise the real cursor is theirs to move.
                if (IdleMilliseconds() >= 350)
                {
                    Equal(foreground, Win32.GetForegroundWindow());
                    Equal(cursor, System.Windows.Forms.Cursor.Position);
                }
                IsTrue(samples.Count >= 4);
                IsTrue(pointer.TrailPoints >= 3);
                IsTrue(pointer.TrailVisible);
                IsFalse(Win32.OwnWindow(Win32.TargetWindow(target)));
                pointer.Describe("可视鼠标测试", false);
                Equal("可视鼠标测试", pointer.Caption);
                PumpFor(900);
                IsFalse(pointer.TrailVisible);
                pointer.Dismiss();
                IsFalse(pointer.IsVisible);
            }
            finally { pointer.Close(); }
        }

        // Optional interactive smoke test. Only present controlled colors and
        // compare the tiny blur brush in memory. Do not persist desktop content.
        static void LiveGlass()
        {
            var area = SystemParameters.WorkArea;
            var scene = new Window {
                WindowStyle = WindowStyle.None, Width = 400, Height = 124, ShowActivated = false,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true,
                Left = area.Left + (area.Width - 400)/2, Top = area.Top, Background = Brushes.MidnightBlue
            };
            var main = new MainWindow(true);
            var timer = new Stopwatch();
            try
            {
                scene.Show();
                main.Show();
                timer.Start();
                var glass = (Border)main.island.Root.FindName("Glass");
                foreach (var color in new[] { Brushes.MidnightBlue, Brushes.WhiteSmoke, Brushes.MidnightBlue })
                {
                    scene.Background = color;
                    var limit = timer.ElapsedMilliseconds + 2400;
                    bool match = false;
                    do
                    {
                        var frame = new DispatcherFrame();
                        var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(42) };
                        tick.Tick += delegate { tick.Stop(); frame.Continue = false; };
                        tick.Start();
                        Dispatcher.PushFrame(frame);
                        var brush = glass.Background as ImageBrush;
                        if (brush == null) continue;
                        var image = (BitmapSource)brush.ImageSource;
                        var pixel = new byte[3];
                        image.CopyPixels(new Int32Rect(32,5,1,1), pixel, 3, 0);
                        match = Math.Abs(pixel[2]-color.Color.R) < 12 && Math.Abs(pixel[0]-color.Color.B) < 12;
                    } while (!match && timer.ElapsedMilliseconds < limit);
                    if (!match) throw new Exception("backdrop did not follow test window (" + main.Title + ")");
                }
                var dpi = PresentationSource.FromVisual(main).CompositionTarget.TransformToDevice.M11;
                Console.WriteLine("Live dark / light / dark at " + dpi * 100 + "% in " + timer.ElapsedMilliseconds + " ms");
            }
            finally { main.Close(); scene.Close(); }
        }

        static RenderTargetBitmap Render(FrameworkElement root, double scale)
        {
            root.Measure(new Size(root.Width, root.Height));
            root.Arrange(new Rect(0, 0, root.Width, root.Height));
            root.UpdateLayout();
            var result = new RenderTargetBitmap((int)Math.Ceiling(root.Width * scale),
                (int)Math.Ceiling(root.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            result.Render(root);
            return result;
        }

        static void SaveImage(BitmapSource image, string name)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name + ".png"))) encoder.Save(file);
        }

        static void RenderScaleSheet()
        {
            var page = new DrawingVisual();
            double top = 0;
            using (var dc = page.RenderOpen())
            {
                foreach (var scale in new[] {1, 1.25, 1.5, 2})
                {
                    int w = (int)(340 * scale), h = (int)(104 * scale);
                    for (int side = 0; side < 2; side++)
                    {
                        var bar = new VoiceIsland(() => .5, false);
                        var rect = new Rect(side * 700, top, 700, h + 18);
                        using (var background = new Drawing.Bitmap(w,h))
                        using (var g = Drawing.Graphics.FromImage(background))
                        {
                            g.Clear(side == 0 ? Drawing.Color.FromArgb(242,245,249) : Drawing.Color.FromArgb(20,26,36));
                            var stripe = side == 0 ? Drawing.Brushes.LightSteelBlue : Drawing.Brushes.SlateBlue;
                            var ink = side == 0 ? Drawing.Brushes.DimGray : Drawing.Brushes.White;
                            g.FillRectangle(stripe, w / 2, 0, w / 6, h);
                            for (int row = 0; row < 5; row++)
                                g.DrawString("Background   0123456789   Sample text  •  Background   0123456789   Sample text   0123456789", Drawing.SystemFonts.MessageBoxFont, ink, 0, row * h / 5);
                            using (var sample = background.Clone(new Drawing.Rectangle((int)(16*scale),(int)(12*scale),(int)(308*scale),(int)(46*scale)), background.PixelFormat))
                                bar.SetGlass(GlassBackdrop.Texture(GlassBackdrop.Frost(sample)));
                            using (var memory = new MemoryStream())
                            {
                                background.Save(memory, Drawing.Imaging.ImageFormat.Png);
                                memory.Position = 0;
                                var image = BitmapFrame.Create(memory, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                                dc.DrawRectangle(side == 0 ? Brushes.WhiteSmoke : new SolidColorBrush(Color.FromRgb(20,26,36)), null, rect);
                                dc.DrawImage(image, new Rect(rect.X + (700-w)/2, top + 9, w, h));
                            }
                        }
                        if (side == 1) bar.Input.Text = "校对今天的设计稿";
                        bar.Present(Phase.Idle, false, "", 0);
                        var pixels = Render(bar.Root, scale);
                        int stride = pixels.PixelWidth * 4;
                        var raw = new byte[stride * pixels.PixelHeight];
                        pixels.CopyPixels(raw, stride, 0);
                        for (int y = 0; y < h; y++)
                            for (int x = 0; x < w; x++)
                            {
                                double dx = Math.Max(0, Math.Abs((x+.5) / scale - 170) - 131);
                                double dy = (y+.5) / scale - 35;
                                double d = Math.Sqrt(dx * dx + dy * dy);
                                int alpha = raw[y*stride+x*4+3];
                                if (d > 36 && alpha > 1) throw new Exception("non-transparent margin " + x + "," + y);
                                if (d > 25 && alpha > 48) throw new Exception("rectangular edge " + x + "," + y);
                                if (d < 21 && alpha < 254) throw new Exception("see-through interior " + x + "," + y);
                            }
                        dc.DrawImage(pixels, new Rect(rect.X + (700-w)/2, top + 9, w, h));
                        bar.Input.Text = new string('界', 4000);
                        bar.Present(Phase.Paused, false, new string('测', 500), 9999);
                        Render(bar.Root, scale);
                        IsTrue(bar.Status.ActualWidth <= bar.Body.ActualWidth);
                        IsTrue(bar.Input.TranslatePoint(new Point(bar.Input.ActualWidth,0),bar.Body).X <
                            bar.More.TranslatePoint(new Point(),bar.Body).X);
                    }
                    top += h + 18;
                }
            }
            var full = new RenderTargetBitmap(1400,(int)top,96,96, PixelFormats.Pbgra32);
            full.Render(page);
            SaveImage(full,"glass-scales");
        }

        static void AssertFits(ContextMenu parent, MenuItem last)
        {
            var bottom = last.TranslatePoint(new Point(0,last.ActualHeight),parent);
            IsTrue(bottom.Y <= parent.ActualHeight);
        }

        static void RenderOverview(MainWindow main)
        {
            const int width = 730, height = 438;
            var scene = new DrawingVisual();
            var menu = main.BuildMenu();
            menu.Visibility = Visibility.Visible;
            menu.Width = 252; menu.Height = 322;
            var phases = new[] { Phase.Idle, Phase.Idle, Phase.Idle, Phase.Thinking, Phase.Paused };
            var statuses = new[] { "", "", "正在聆听", "分析屏幕 · 第 2 步", "已暂停 · 点击继续" };
            using (var dc = scene.RenderOpen())
            {
                var backdrop = new LinearGradientBrush(Color.FromRgb(233,239,245), Color.FromRgb(150,169,202), 24);
                backdrop.GradientStops.Insert(1, new GradientStop(Color.FromRgb(201,213,226), .48));
                dc.DrawRectangle(backdrop, null, new Rect(0,0,width,height));
                for (int i = 0; i < phases.Length; i++)
                {
                    var bar = new VoiceIsland(() => .6, false);
                    using (var background = new Drawing.Bitmap(308,46))
                    using (var g = Drawing.Graphics.FromImage(background))
                    {
                        g.Clear(i == 0 ? Drawing.Color.FromArgb(225,234,242) : Drawing.Color.FromArgb(165,185,209));
                        bar.SetGlass(GlassBackdrop.Texture(GlassBackdrop.Frost(background)));
                    }
                    if (i == 1) bar.Input.Text = "整理本周的会议记录";
                    bar.Present(phases[i], i == 2, statuses[i], i == 3 ? 2 : 0);
                    int y = i == 0 ? 11 : 11 + (i-1) * 104;
                    dc.DrawImage(Render(bar.Root, 2), new Rect(i == 0 ? 20 : 370, y, 340, 104));
                }
                dc.DrawImage(Render(menu, 2), new Rect(105,66,252,322));
                var pointer = new VirtualPointer();
                try
                {
                    pointer.Describe("Excel B3");
                    var art = (Canvas)pointer.Content;
                    var icon = Render(art,2);
                    dc.DrawImage(icon,new Rect(4,171,art.Width,art.Height));
                    var alpha = new byte[4];
                    icon.CopyPixels(new Int32Rect(44,44,1,1),alpha,4,0);
                    IsTrue(alpha[3] > 220);
                    icon.CopyPixels(new Int32Rect(1,1,1,1),alpha,4,0);
                    Equal((byte)0,alpha[3]);
                }
                finally { pointer.Close(); }
            }
            var sheet = new RenderTargetBitmap(width*2,height*2,192,192,PixelFormats.Pbgra32);
            sheet.Render(scene);
            SaveImage(sheet,"overview");
        }

        static void RenderMenu()
        {
            var main = new MainWindow(true);
            try
            {
                RenderOverview(main);
                main.island.Input.Text = new string('长', 3900);
                main.SendDraft(false);
                main.island.Input.Text = "检查回复";
                main.SendDraft(false);
                var menu = main.BuildMenu();
                IsFalse(((MenuItem)menu.Items[0]).IsEnabled);
                menu.Visibility = Visibility.Visible;
                menu.Width = 252; menu.Height = 503;
                var image = Render(menu, 2);
                var row = (MenuItem)menu.Items[1];
                Equal(34.0, row.ActualHeight);
                IsTrue(row.ActualWidth <= 212);
                SaveImage(image, "menu");
                AssertFits(menu, (MenuItem)menu.Items[menu.Items.Count-1]);
                menu.Height = 196;
                Render(menu,1.25);
                IsTrue(menu.ActualHeight <= 196);
            }
            finally { main.Close(); }
        }
    }
}
