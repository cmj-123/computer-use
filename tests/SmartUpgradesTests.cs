using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace ComputerUse.Tests
{
    internal static partial class Runner
    {
        static void SmartUpgradesTests()
        {
            Test("Zoom plan validates region and stays an observation", delegate
            {
                var zoom = Plan.Parse(@"{""action"":""zoom"",""x"":100,""y"":200,""w"":300,""h"":150,""note"":""价格""}");
                Equal("zoom", zoom.Action);
                Equal(100, zoom.ZoomX); Equal(200, zoom.ZoomY); Equal(300, zoom.ZoomW); Equal(150, zoom.ZoomH);
                IsFalse(zoom.HasPoint);
                IsFalse(zoom.IsInput);
                IsFalse(zoom.IsAnnotation);
                IsFalse(Safety.NeedsReview(ControlMode.Review, zoom, "放大核对价格"));
                Throws(delegate { Plan.Parse(@"{""action"":""zoom"",""x"":0,""y"":0,""w"":19,""h"":100}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""zoom"",""x"":900,""y"":0,""w"":200,""h"":100}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""zoom"",""x"":0,""y"":700,""w"":100,""h"":301}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""zoom"",""x"":0,""y"":0,""w"":100}"); });
                Throws(delegate { Plan.Parse(@"{""action"":""zoom"",""x"":0,""y"":0,""w"":100,""h"":100,""target"":""x""}"); });
            });

            Test("Zoom crop maps permille region and caps sharpening scale", delegate
            {
                var plan = Plan.Parse(@"{""action"":""zoom"",""x"":250,""y"":500,""w"":500,""h"":250}");
                var region = ZoomDetail.Pixels(plan, 800, 400);
                Equal(new Rectangle(200, 200, 400, 100), region);
                var small = ZoomDetail.OutputSize(region.Width, region.Height);
                Equal(1024, small.Width);
                Equal(256, small.Height);
                var tiny = ZoomDetail.OutputSize(20, 10);
                Equal(80, tiny.Width);
                Equal(40, tiny.Height);
                var big = ZoomDetail.OutputSize(2000, 1000);
                Equal(1024, big.Width);
                Equal(512, big.Height);
            });

            Test("Zoom detail encodes a JPEG crop of the requested area", delegate
            {
                using (var source = new Bitmap(200, 100))
                {
                    using (var g = Graphics.FromImage(source)) g.Clear(Color.FromArgb(240, 30, 30));
                    var plan = Plan.Parse(@"{""action"":""zoom"",""x"":0,""y"":0,""w"":500,""h"":500}");
                    string url = ZoomDetail.CropDataUrl(source, plan);
                    IsTrue(url.StartsWith("data:image/jpeg;base64,", StringComparison.Ordinal));
                    byte[] bytes = Convert.FromBase64String(url.Substring(url.IndexOf(',') + 1));
                    using (var stream = new MemoryStream(bytes))
                    using (var decoded = Image.FromStream(stream))
                    {
                        Equal(400, decoded.Width);
                        Equal(200, decoded.Height);
                        using (var check = new Bitmap(decoded))
                        {
                            var pixel = check.GetPixel(200, 100);
                            IsTrue(pixel.R > 150 && pixel.R > pixel.G * 2);
                        }
                    }
                }
            });

            Test("Local number commands stay exact", delegate
            {
                var request = LocalNumbers.Parse("请显示一下控件编号。", false);
                Equal(NumberCommand.Show, request.Command);
                Equal(NumberCommand.Hide, LocalNumbers.Parse("隐藏编号", false).Command);
                Equal(NumberCommand.Show, LocalNumbers.Parse("show numbers", false).Command);
                request = LocalNumbers.Parse("点击编号 3", false);
                Equal(NumberCommand.Click, request.Command);
                Equal(3, request.Index);
                Equal(12, LocalNumbers.Parse("点击编号十二", true).Index);
                Equal(48, LocalNumbers.Parse("点击编号四十八", false).Index);
                Equal(7, LocalNumbers.Parse("click number 7", false).Index);
                IsTrue(LocalNumbers.Parse("点击 4", true) != null);
                IsTrue(LocalNumbers.Parse("点击 4", false) == null);
                IsTrue(LocalNumbers.Parse("点击编号旁边的按钮", true) == null);
                IsTrue(LocalNumbers.Parse("显示编号的规则文档", false) == null);
                IsTrue(LocalNumbers.Parse("在 Word 里输入 3", true) == null);
                Equal(0, LocalNumbers.Parse("点击编号 0", false).Index);
                Equal(49, LocalNumbers.Parse("点击编号 49", false).Index);
                Equal(0, LocalNumbers.Parse("点击编号一百", false).Index);
            });

            Test("Number layout orders rows, filters unsafe boxes and caps count", delegate
            {
                var window = new Rectangle(0, 0, 1000, 800);
                var area = new Rectangle(0, 0, 1000, 800);
                var raw = new List<NumberCandidate>();
                raw.Add(new NumberCandidate { Bounds = new Rectangle(300, 104, 80, 30), Name = "B", Role = "按钮" });
                raw.Add(new NumberCandidate { Bounds = new Rectangle(100, 100, 80, 30), Name = "A", Role = "按钮" });
                raw.Add(new NumberCandidate { Bounds = new Rectangle(100, 200, 80, 30), Name = "C", Role = "链接" });
                raw.Add(new NumberCandidate { Bounds = new Rectangle(100, 200, 80, 30), Name = "C", Role = "链接" });
                raw.Add(new NumberCandidate { Bounds = new Rectangle(120, 300, 4, 4), Name = "tiny", Role = "按钮" });
                raw.Add(new NumberCandidate { Bounds = new Rectangle(0, 0, 990, 790), Name = "huge", Role = "控件" });
                raw.Add(new NumberCandidate { Bounds = new Rectangle(2000, 100, 80, 30), Name = "off", Role = "按钮" });
                var items = ScreenNumbers.Arrange(raw, window, area);
                Equal(3, items.Count);
                Equal("A", items[0].Name); Equal(1, items[0].Index);
                Equal("B", items[1].Name); Equal(2, items[1].Index);
                Equal("C", items[2].Name); Equal(3, items[2].Index);
                var many = new List<NumberCandidate>();
                for (int i = 0; i < 60; i++)
                    many.Add(new NumberCandidate { Bounds = new Rectangle(10 + (i % 10) * 60, 10 + (i / 10) * 50, 40, 24), Name = "b" + i, Role = "按钮" });
                var capped = ScreenNumbers.Arrange(many, window, area);
                Equal(ScreenNumbers.Max, capped.Count);
                Equal(1, capped[0].Index);
                Equal(ScreenNumbers.Max, capped[capped.Count - 1].Index);
                Equal("b0", capped[0].Name);
            });
        }
    }
}
