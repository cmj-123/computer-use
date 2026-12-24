using System;
using System.Linq;
using System.Threading;
using System.Windows;

namespace ComputerUse
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            bool preview = Environment.GetCommandLineArgs().Any(x => String.Equals(x, "--preview", StringComparison.OrdinalIgnoreCase));
            bool inspect = Environment.GetCommandLineArgs().Contains("--inspect");
            if (preview) { app.Run(new MainWindow(true,inspect)); return; }
            bool first;
            using (var show = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ComputerUse.Desktop.Show.v1",out first))
            {
                if (!first) { show.Set(); return; }
                var window = new MainWindow();
                var registration = ThreadPool.RegisterWaitForSingleObject(show,delegate {
                    if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke((Action)window.ShowExisting);
                },null,Timeout.Infinite,false);
                try { app.Run(window); }
                finally { registration.Unregister(null); }
            }
        }
    }
}
