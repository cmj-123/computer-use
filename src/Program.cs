using System;
using System.Linq;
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
            app.Run(new MainWindow(preview));
        }
    }
}
