using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using Drawing = System.Drawing;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void AnnotationTests()
        {
            Test("Erase plan validates bounds and stays annotation-only", delegate
            {
                var point = Plan.Parse(@"{""action"":""erase"",""x"":10,""y"":20}");
                Equal("erase", point.Action);
                IsTrue(point.IsAnnotation); IsFalse(point.IsInput);
                IsTrue(point.HasEnd == false);
                Equal("擦除标注 (10, 20)", point.Describe());
                var region = Plan.Parse(@"{""action"":""erase"",""x"":800,""y"":700,""x2"":100,""y2"":50,""note"":""去掉旧框""}");
                IsTrue(region.IsAnnotation); IsFalse(region.IsInput); IsTrue(region.HasEnd);
                Equal(800, region.X); Equal(50, region.Y2);
                IsFalse(Safety.NeedsReview(ControlMode.Review, region, "删除旧标注"));
                Throws(delegate { Plan.Parse(@"{""action"":""erase"",""y"":10}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""erase"",""x"":1001,""y"":10}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""erase"",""x"":10,""y"":10,""x2"":-1,""y2"":20}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""erase"",""x"":10,""y"":10,""extra"":1}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""plan"",""steps"":[{""action"":""erase"",""x"":1,""y"":1},{""action"":""key"",""key"":""enter""}]}"); });
            });

            Test("Annotation coordinates stay stable across monitors and DPI scales", delegate
            {
                var area = new Drawing.Rectangle(0, 0, 1000, 1000);
                var rect = AnnotationWindow.MapRect(area, 100, 200, 300, 600, 1000, 1000);
                Equal(new Rect(100, 200, 200, 399), rect);
                var reversed = AnnotationWindow.MapRect(area, 300, 600, 100, 200, 1000, 1000);
                Equal(rect, reversed);
                // Negative-origin monitor at 150% scale: pixels map to a 960x540 DIP surface.
                var left = new Drawing.Rectangle(-1920, 0, 1920, 1080);
                var scaled = AnnotationWindow.MapRect(left, 0, 0, 1000, 1000, 960, 540);
                Equal(959.5, scaled.Width); Equal(539.5, scaled.Height);
                Equal(0.0, scaled.Left); Equal(0.0, scaled.Top);
                // Right-to-left drag on a secondary monitor with a non-zero origin.
                var right = new Drawing.Rectangle(1920, -200, 2560, 1440);
                var flipped = AnnotationWindow.MapRect(right, 800, 600, 200, 100, 2560, 1440);
                IsTrue(flipped.Left >= 0 && flipped.Top >= 0);
                IsTrue(flipped.Right <= 2560 && flipped.Bottom <= 1440);
                IsTrue(flipped.Width > 1000 && flipped.Height > 500);
            });

            Test("Bubble tone picks contrast against the sampled backdrop", delegate
            {
                Equal(BubbleTone.Dark, AnnotationWindow.ToneFor(1.0));
                Equal(BubbleTone.Dark, AnnotationWindow.ToneFor(0.58));
                Equal(BubbleTone.Light, AnnotationWindow.ToneFor(0.57));
                Equal(BubbleTone.Light, AnnotationWindow.ToneFor(0.0));
                Equal(360.0, AnnotationWindow.BubbleMaxWidth(1920));
                Equal(360.0, AnnotationWindow.BubbleMaxWidth(392));
                Equal(268.0, AnnotationWindow.BubbleMaxWidth(300));
                Equal(96.0, AnnotationWindow.BubbleMaxWidth(80));
            });

            Test("Brush, mark, bubble and erase keep entries independent", delegate
            {
                var overlay = new AnnotationWindow();
                try
                {
                    var area = new Drawing.Rectangle(0, 0, 400, 300);
                    var canvas = (Canvas)overlay.Content;
                    var draw = Plan.Parse(@"{""action"":""draw"",""points"":[[100,100],[300,100]],""note"":""说明""}");
                    overlay.ShowMark(draw, draw.Note, area);
                    Equal(2, overlay.ItemCount);
                    Equal(2, canvas.Children.Count);
                    IsTrue(canvas.Children[0] is Polyline);
                    var bubble = (Border)canvas.Children[1];
                    IsTrue(Canvas.GetLeft(bubble) >= 0 && Canvas.GetLeft(bubble) + bubble.DesiredSize.Width <= overlay.Width + 1);
                    IsTrue(Canvas.GetTop(bubble) >= 0 && Canvas.GetTop(bubble) + bubble.DesiredSize.Height <= overlay.Height + 1);
                    IsTrue(bubble.Background is System.Windows.Media.SolidColorBrush);

                    var mark = Plan.Parse(@"{""action"":""mark"",""x"":600,""y"":600,""x2"":800,""y2"":800}");
                    overlay.ShowMark(mark, "", area);
                    Equal(3, overlay.ItemCount);
                    Equal(3, canvas.Children.Count);
                    var box = (Rectangle)canvas.Children[2];
                    var markStart = AnnotationWindow.Map(area, 600, 600, overlay.Width, overlay.Height);
                    var markEnd = AnnotationWindow.Map(area, 800, 800, overlay.Width, overlay.Height);
                    Equal(markEnd.X - markStart.X, box.Width); Equal(markEnd.Y - markStart.Y, box.Height);
                    Equal(markStart.X, Canvas.GetLeft(box)); Equal(markStart.Y, Canvas.GetTop(box));

                    var label = Plan.Parse(@"{""action"":""label"",""x"":500,""y"":100,""note"":""提示文字""}");
                    overlay.ShowMark(label, label.Note, area);
                    Equal(4, overlay.ItemCount);
                    Equal(4, canvas.Children.Count);
                    var tip = (Border)canvas.Children[3];
                    IsTrue(Canvas.GetLeft(tip) + tip.DesiredSize.Width <= overlay.Width + 1);
                    IsTrue(Canvas.GetTop(tip) + tip.DesiredSize.Height <= overlay.Height + 1);

                    // Erase a region that only intersects the stroke.
                    var eraseStroke = Plan.Parse(@"{""action"":""erase"",""x"":80,""y"":80,""x2"":160,""y2"":120}");
                    overlay.ShowMark(eraseStroke, "", area);
                    Equal(3, overlay.ItemCount);
                    Equal(3, canvas.Children.Count);
                    foreach (UIElement child in canvas.Children) IsFalse(child is Polyline);

                    // Erase only the text label bubble, leaving the stroke bubble and box.
                    var eraseLabel = Plan.Parse(@"{""action"":""erase"",""x"":480,""y"":90,""x2"":560,""y2"":140}");
                    overlay.ShowMark(eraseLabel, "", area);
                    Equal(2, overlay.ItemCount);
                    Equal(2, canvas.Children.Count);

                    // Erase the whole surface hides the window once nothing is left.
                    var eraseAll = Plan.Parse(@"{""action"":""erase"",""x"":0,""y"":0,""x2"":1000,""y2"":1000}");
                    overlay.ShowMark(eraseAll, "", area);
                    Equal(0, overlay.ItemCount);
                    Equal(0, canvas.Children.Count);
                    IsFalse(overlay.IsVisible);

                    // A single point erase drops just the mark box around it.
                    overlay.ShowMark(mark, "", area);
                    Equal(1, overlay.ItemCount);
                    IsTrue(overlay.IsVisible);
                    var erasePoint = Plan.Parse(@"{""action"":""erase"",""x"":700,""y"":700}");
                    overlay.ShowMark(erasePoint, "", area);
                    Equal(0, overlay.ItemCount);
                    Equal(0, canvas.Children.Count);
                    IsFalse(overlay.IsVisible);
                    // Erasing nothing is harmless and keeps the overlay hidden.
                    overlay.ShowMark(erasePoint, "", area);
                    Equal(0, overlay.ItemCount);
                    IsFalse(overlay.IsVisible);

                    overlay.ShowMark(label, label.Note, area);
                    Equal(1, overlay.ItemCount);
                    IsTrue(overlay.IsVisible);
                    overlay.ShowMark(Plan.Parse(@"{""action"":""clear""}"), "", area);
                    Equal(0, overlay.ItemCount);
                    Equal(0, canvas.Children.Count);
                    IsFalse(overlay.IsVisible);
                }
                finally { overlay.Close(); }
            });

            Test("Overlay window stays click-through and excluded from capture", delegate
            {
                var overlay = new AnnotationWindow();
                try
                {
                    var area = new Drawing.Rectangle(0, 0, 320, 200);
                    var label = Plan.Parse(@"{""action"":""label"",""x"":100,""y"":100,""note"":""穿透测试""}");
                    overlay.ShowMark(label, label.Note, area);
                    overlay.UpdateLayout();
                    IsFalse(overlay.IsHitTestVisible);
                    IsTrue(overlay.Topmost);
                    IsFalse(overlay.ShowInTaskbar);
                    IsFalse(overlay.ShowActivated);
                    var handle = new System.Windows.Interop.WindowInteropHelper(overlay).Handle;
                    IsTrue(handle != IntPtr.Zero);
                    int style = GetWindowLong(handle, -20);
                    IsTrue((style & 0x8000000) != 0); // WS_EX_TRANSPARENT: mouse passes through
                    IsTrue((style & 0x80) != 0);      // WS_EX_TOOLWINDOW: no taskbar entry
                    IsTrue((style & 0x20) != 0);      // WS_EX_LAYERED
                    overlay.ClearMark();
                    IsFalse(overlay.IsVisible);
                }
                finally { overlay.Close(); }
            });
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hwnd, int index);
    }
}
