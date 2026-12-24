using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace ComputerUse
{
    internal static class Dialogs
    {
        public static void Style(Window window)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Dialog.xaml"))
                window.Resources = (ResourceDictionary)XamlReader.Load(stream);
            window.FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
            window.FontSize = 13;
            window.Background = new SolidColorBrush(Color.FromRgb(250,251,253));
            window.Foreground = new SolidColorBrush(Color.FromRgb(34,41,51));
            TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
        }
    }
}
