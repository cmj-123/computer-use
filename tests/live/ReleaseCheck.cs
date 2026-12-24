using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NativeUia;

namespace ComputerUse
{
    internal static partial class LiveProbe
    {
        // Verify only the sibling production build. Never log draft contents
        // or close a task, draft, open dialog or menu.
        static int ReleaseCheck(bool retireOld)
        {
            string file = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\ComputerUse.exe"));
            if (!File.Exists(file)) throw new Exception("Build the release first");
            var matches = Process.GetProcessesByName("ComputerUse").Where(p => {
                try { return String.Equals(p.MainModule.FileName,file,StringComparison.OrdinalIgnoreCase); }
                catch (Exception) { return false; }
            }).ToArray();
            if (matches.Length != 1) { Log("Release instances=" + matches.Length); return 2; }
            using (var instance = matches[0])
            {
                bool old = instance.StartTime.ToUniversalTime() < File.GetLastWriteTimeUtc(file);
                var roots = WindowSurface.Visible(Win32.VirtualScreen,false).Where(w=>w.Pid == instance.Id).ToList();
                var bar = roots.FirstOrDefault(w => w.Title == "Computer Use" && w.Kind.StartsWith("HwndWrapper[ComputerUse.exe;"));
                if (bar == null) { Log("No visible floating bar"); return 3; }
                var uia = ControlTarget.CreateClient();
                var element = uia.ElementFromHandle(bar.Root);
                if (element == null || element.CurrentProcessId != instance.Id || element.CurrentFrameworkId != "WPF")
                    throw new Exception("Unexpected release window");
                var children = element.FindAll(TreeScope.TreeScope_Descendants,uia.CreateTrueCondition());
                bool hasMic = false, empty = false, more = false, status = false;
                for (int i=0;i<children.Length;i++)
                {
                    var control = children.GetElement(i);
                    string id = control.CurrentAutomationId;
                    if (id == "Mic" && control.CurrentControlType == 50000 && control.CurrentName == "开启连续聆听") hasMic = true;
                    if (id == "More" && control.CurrentName == "更多选项") more = true;
                    if (id == "Status" && control.CurrentIsOffscreen == 0)
                    {
                        status = true;
                        var text = control.CurrentName ?? "";
                        var known = new [] { "未找到 Windows", "无法打开麦克风", "模型服务返回", "模型返回的单步 JSON",
                            "未执行", "等待画面变化", "分析屏幕", "已完成", "重新读取", "连接暂时中断", "已停止", "已暂停" };
                        var label = known.FirstOrDefault(t=>text.StartsWith(t));
                        if (label != null) Log("Release state category " + label);
                    }
                    if (id == "Input" && control.CurrentControlType == 50004 && control.CurrentIsPassword == 0)
                    {
                        var value = control.GetCurrentPattern(10002) as IUIAutomationValuePattern;
                        empty = value != null && value.CurrentValue == "";
                    }
                }
                bool active = Win32.GetForegroundWindow() == bar.Root;
                uint lastInput = LastUserInteraction();
                bool quiet = lastInput != 0 && unchecked((uint)Environment.TickCount-lastInput) > 60000;
                bool idle = roots.Count == 1 && hasMic && empty && more && !status && bar.Matches() && (!active || quiet);
                Log("Release pid=" + instance.Id + " previous=" + old + " windows=" + roots.Count + " visible=" + bar.Bounds +
                    " elements=" + children.Length + " mic idle=" + hasMic + " empty=" + empty + " menu=" + more + " status=" + status +
                    " active=" + active + " idle=" + idle + " independent=" + (element.CurrentHelpText == "独立指针 · Esc 停止"));
                if (!retireOld) return more ? 0 : 3;
                if (!old || !idle || !bar.Matches() || instance.HasExited) return 4;
                var pattern = element.GetCurrentPattern(10009) as IUIAutomationWindowPattern;
                if (pattern == null || lastInput != LastUserInteraction()) return 4;
                pattern.Close();
                if (!instance.WaitForExit(3000)) return 5;
                Log("Idle previous release closed normally");
                return 0;
            }
        }
    }
}
