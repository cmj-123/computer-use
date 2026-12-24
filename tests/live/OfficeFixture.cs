using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Drawing;
using System.Threading;

namespace ComputerUse
{
    // Dedicated Office instances only. These documents are created in memory,
    // never opened from the user's files and never added to recent files.
    internal sealed class OfficeFixture : IDisposable
    {
        dynamic excel, word, book, doc, sheet;
        bool ownExcel, ownWord;
        public WindowSurface ExcelPane, WordPane;
        public int Number { get; private set; }
        public const string TaskText = "把左侧 Excel 表格中的蓝色四位数字填入下方黄色空格，再把同一数字写到右侧 Word 文档末尾。两边都只填数字，核对后结束。";
        public int ExcelPid { get; private set; }
        public int WordPid { get; private set; }

        public void Open()
        {
            var before = new HashSet<int>();
            foreach (var p in Process.GetProcessesByName("WINWORD")) using (p) before.Add(p.Id);
            foreach (var p in Process.GetProcessesByName("EXCEL")) using (p) before.Add(p.Id);

            var bounds = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            double scale;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = 72.0/g.DpiX;
            int size = bounds.Width/2;
            excel = Activator.CreateInstance(Type.GetTypeFromProgID("Excel.Application",true));
            IntPtr excelRoot = new IntPtr((int)excel.Hwnd);
            ExcelPid = (int)WindowSurface.Owner(excelRoot);
            if (ExcelPid == 0 || before.Contains(ExcelPid) || excel.Workbooks.Count != 0)
                throw new Exception("Cannot isolate Excel");
            ownExcel = true;
            book = excel.Workbooks.Add();
            sheet = book.Worksheets[1];
            Number = new Random().Next(1000,10000);
            sheet.Range["A1:B4"].Font.Size = 19;
            sheet.Range["A1:B4"].ColumnWidth = 15;
            sheet.Range["A1:B4"].RowHeight = 48;
            sheet.Range["A1:B4"].HorizontalAlignment = -4108;
            sheet.Range["A1:B4"].VerticalAlignment = -4108;
            sheet.Range["A1"].Value2 = "原始编号";
            sheet.Range["B1"].Value2 = Number;
            sheet.Range["B1"].Font.Color = 0xc65f12;
            sheet.Range["B1"].Font.Bold = true;
            sheet.Range["A3"].Value2 = "抄入此处";
            sheet.Range["B3"].Interior.Color = 0x8cdeff;
            excel.Visible = true;
            excel.WindowState = -4143;
            excel.Left = bounds.Left * scale;
            excel.Top = (bounds.Top + 200)*scale;
            excel.Width = size*scale;
            excel.Height = (bounds.Height - 220)*scale;
            excel.ActiveWindow.Zoom = 100;

            word = Activator.CreateInstance(Type.GetTypeFromProgID("Word.Application",true));
            if (word.Documents.Count != 0) throw new Exception("Cannot isolate Word");
            doc = word.Documents.Add();
            var wordRoot = new IntPtr((int)doc.ActiveWindow.Hwnd);
            WordPid = (int)WindowSurface.Owner(wordRoot);
            if (WordPid == 0 || before.Contains(WordPid)) throw new Exception("Word reuse detected");
            ownWord = true;
            doc.Content.Text = "本次编号  ";
            doc.Content.Font.Size = 24;
            word.Visible = true;
            word.WindowState = 0;
            word.Left = (int)((bounds.Left + size)*scale);
            word.Top = (int)((bounds.Top+200)*scale);
            word.Width = (int)(size*scale);
            word.Height = (int)((bounds.Height-220)*scale);
            word.ActiveWindow.View.Zoom.Percentage = 85;
            Thread.Sleep(600);
            excelRoot = new IntPtr((int)excel.Hwnd);
            wordRoot = new IntPtr((int)doc.ActiveWindow.Hwnd);
            ExcelPane = new WindowSurface(WindowSurface.DocumentPane(excelRoot));
            WordPane = new WindowSurface(WindowSurface.DocumentPane(wordRoot));
            Console.WriteLine("Test processes Excel={0} Word={1} panes={2} {3} {4} {5}", ExcelPid,WordPid,
                ExcelPane.Kind,ExcelPane.Bounds,WordPane.Kind,WordPane.Bounds);
            if (ExcelPane.Pid != ExcelPid || WordPane.Pid != WordPid || ExcelPane.Kind != "EXCEL7" || WordPane.Kind != "_WwG")
                throw new Exception("Document panes not available");
        }

        public bool Verified()
        {
            return Convert.ToString(sheet.Range["B3"].Value2) == Number.ToString() &&
                ((string)doc.Content.Text).Trim() == "本次编号  " + Number;
        }

        public void Minimize(bool yes)
        {
            excel.WindowState = yes ? -4140 : -4143;
        }

        public void ReplaceSourceNumber()
        {
            // Change just the last digit and preserve the layout.
            Number = Number / 10 * 10 + (Number + 3) % 10;
            sheet.Range["B1"].Value2 = Number;
        }

        public bool UnmodifiedDestinations()
        {
            return sheet.Range["B3"].Value2 == null && ((string)doc.Content.Text).TrimEnd('\r') == "本次编号  ";
        }

        public void Dispose()
        {
            try { if (book != null) book.Close(false); } catch { }
            try { if (doc != null) doc.Close(0); } catch { }
            try { if (ownExcel && excel.Workbooks.Count == 0) excel.Quit(); } catch { }
            try { if (ownWord && word.Documents.Count == 0) word.Quit(0); } catch { }
            sheet = doc = book = excel = word = null;
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    internal static partial class LiveProbe
    {
        static int OfficeView()
        {
            using (var fixture = new OfficeFixture())
            {
                fixture.Open();
                var source = new WindowSource(new AppSettings { VisionMaxWidth = 1500, VisionJpegQuality = 85 },fixture.ExcelPane,fixture.WordPane);
                using (var shot = source.Capture())
                {
                    Log("Test view " + shot.Area + " " + shot.ForegroundTitle);
                    File.WriteAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"office-view.jpg"),
                        Convert.FromBase64String(shot.DataUrl.Split(',')[1]));
                }
                return 0;
            }
        }
    }
}
