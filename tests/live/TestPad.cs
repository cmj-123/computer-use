using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ComputerUse
{
    // The live test reads pixels only from a disposable, separate test process.
    // No desktop fallback, even on a locked workstation or failed PrintWindow.
    internal sealed class TestPad : IScreenSource, IDisposable
    {
        static readonly Rectangle Field = new Rectangle(120, 164, 560, 78);
        static readonly Rectangle ButtonArea = new Rectangle(200, 292, 400, 88);
        const string Title = "Computer Use Test";
        const string Focused = Title + " - Input";
        const string Passed = Title + " - PASS";
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref Point pt);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out Win32.RECT rect);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint id);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        sealed class BackgroundForm : Form
        {
            bool preparing = true;
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    var p = base.CreateParams;
                    if (preparing) p.ExStyle |= 0x08000000;
                    return p;
                }
            }
            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                BeginInvoke((Action)delegate { preparing = false; UpdateStyles(); });
            }
        }

        public static void ShowPad(bool background = false)
        {
            var pin = background ? "6842" : new Random().Next(1000,10000).ToString();
            Application.EnableVisualStyles();
            using (var form = background ? new BackgroundForm() : new Form())
            using (var timer = new Timer { Interval = 60000 })
            {
                form.AutoScaleMode = AutoScaleMode.None;
                form.ClientSize = new Size(800,440);
                form.FormBorderStyle = FormBorderStyle.None;
                form.StartPosition = FormStartPosition.CenterScreen;
                form.Text = Title;
                form.BackColor = Color.White;
                form.TopMost = true;
                var label = new Label { Text = pin, ForeColor = Color.RoyalBlue, Font = new Font("Segoe UI",42,FontStyle.Bold),
                    TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(20,24,760,105) };
                var field = new TextBox { Multiline = true, ShortcutsEnabled = false, MaxLength = 4,
                    Font = new Font("Segoe UI",30), TextAlign = HorizontalAlignment.Center, Bounds = Field };
                var finish = new Button { Text = "完成", Font = new Font("Microsoft YaHei UI",23), Bounds = ButtonArea,
                    ForeColor = Color.White, BackColor = Color.FromArgb(30,40,50), FlatStyle = FlatStyle.Flat };
                var hint = new Label { Text = "输入框", TextAlign = ContentAlignment.MiddleCenter,
                    Font = new Font("Microsoft YaHei UI",13), Bounds = new Rectangle(100,123,600,36) };
                form.Controls.AddRange(new Control[] { label, finish, field, hint });
                if (!background) form.ActiveControl = finish;
                bool clicked = false, typed = false, pressed = false;
                field.MouseDown += delegate { clicked = true; };
                field.KeyPress += delegate(object sender, KeyPressEventArgs e) {
                    e.Handled = e.KeyChar < '0' || e.KeyChar > '9';
                    if (clicked && !e.Handled) typed = true;
                };
                field.GotFocus += delegate { form.Text = Focused; hint.Text = "输入框已聚焦"; field.BackColor = Color.AliceBlue; };
                field.LostFocus += delegate { form.Text = Title; hint.Text = "输入框"; };
                finish.MouseDown += delegate { pressed = true; };
                finish.Click += delegate {
                    if ((!background && (!clicked || !typed || !pressed)) || field.Text != pin) return;
                    form.Text = Passed;
                    label.Text = "已完成";
                    label.ForeColor = Color.SeaGreen;
                    finish.Text = "验证成功";
                    finish.BackColor = Color.SeaGreen;
                };
                timer.Tick += delegate { form.Close(); };
                timer.Start();
                if (!background) form.Shown += delegate { form.Activate(); };
                Application.Run(form);
            }
        }

        readonly Process child;
        readonly AppSettings settings;
        IntPtr handle;
        public int Shots;
        public int Inputs;
        public bool Complete { get { return Win32.WindowTitle(handle) == Passed; } }
        public WindowSurface Surface { get { return new WindowSurface(handle); } }
        public TestPad(AppSettings settings, string args = "--pad")
        {
            this.settings = settings;
            child = Process.Start(new ProcessStartInfo(Application.ExecutablePath, args) { UseShellExecute = false, CreateNoWindow = true });
        }

        public bool Ready(bool requireFocus = true)
        {
            child.Refresh();
            if (child.HasExited) throw new Exception("Test window closed");
            handle = child.MainWindowHandle;
            if (handle == IntPtr.Zero || Win32.WindowTitle(handle) != Title) return false;
            return !requireFocus || Win32.GetForegroundWindow() == handle;
        }

        public Rectangle Area
        {
            get
            {
                var p = new Point();
                Win32.RECT r;
                uint pid;
                if (handle == IntPtr.Zero || GetWindowThreadProcessId(handle, out pid) == 0 || pid != child.Id ||
                    !GetClientRect(handle, out r) || !ClientToScreen(handle, ref p) || r.Right != 800 || r.Bottom != 440)
                    throw new Exception("Test window unavailable or resized");
                return new Rectangle(p, new Size(800,440));
            }
        }

        public ScreenObservation Capture()
        {
            var area = Area;
            var bmp = new Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            try
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    var dc = g.GetHdc();
                    try { if (!PrintWindow(handle, dc, 3)) throw new Exception("Test capture failed"); }
                    finally { g.ReleaseHdc(dc); }
                }
                if (Area != area || Win32.GetForegroundWindow() != handle) throw new Exception("Focus lost");
                System.Threading.Interlocked.Increment(ref Shots);
                return Screen.Encode(settings, bmp, area, handle, Win32.WindowTitle(handle));
            }
            catch { bmp.Dispose(); throw; }
        }

        public void Execute(Plan plan, Rectangle area, Action check)
        {
            var point = plan.HasPoint ? Coords.PointIn(area,plan.X,plan.Y) : Point.Empty;
            var relative = new Point(point.X-area.X, point.Y-area.Y);
            if ((Inputs == 0 && (plan.Action != "click" || !Field.Contains(relative))) ||
                (Inputs == 1 && (plan.Action != "type" || !System.Text.RegularExpressions.Regex.IsMatch(plan.Text, @"\A[0-9]{4}\z"))) ||
                (Inputs == 2 && (plan.Action != "click" || !ButtonArea.Contains(relative))) || Inputs >= 3)
                throw new Exception("Blocked unexpected test action " + plan.Action + " " + relative);
            Win32.Execute(plan,area,delegate {
                check();
                if (Area != area || Win32.GetForegroundWindow() != handle ||
                    (plan.HasPoint ? GetAncestor(Win32.TargetWindow(point),2) != handle : Win32.WindowTitle(handle) != Focused))
                    throw new Exception("Test target changed");
            });
            Inputs++;
        }

        public void Dispose()
        {
            if (!child.HasExited) child.CloseMainWindow();
            child.Dispose();
        }
    }
}
