using System;
using System.Drawing;
using System.Windows.Threading;

namespace ComputerUse
{
    internal sealed partial class MainWindow
    {
        NumberSet numberSet;
        DispatcherTimer numberTimer;

        // Runs on the UI thread from Submit. Returns true when the text was a
        // numbering command, so it is never sent to the model as a task.
        bool TryNumberCommand(string text)
        {
            if (previewMode) return false;
            bool visible = numberSet != null && !NumberExpired();
            var request = LocalNumbers.Parse(text, visible);
            if (request == null) return false;
            if (queue.Running)
            {
                SetState("当前有任务在运行，请先停止再使用编号", phase);
                return true;
            }
            try
            {
                if (request.Command == NumberCommand.Hide)
                {
                    ClearNumbers(true);
                    SetState("已隐藏编号", Phase.Idle);
                    return true;
                }
                if (!settings.Independent)
                {
                    SetState("编号直选仅用于独立操作模式", Phase.Error);
                    return true;
                }
                if (request.Command == NumberCommand.Show)
                {
                    Rectangle area = Screen.Area(settings.Display);
                    numberSet = ScreenNumbers.Capture(NumberTarget(), area);
                    ScreenNumbers.Draw(overlay, numberSet);
                    StartNumberTimer();
                    SetState("已显示 1–" + numberSet.Items.Count + " 编号 · 说“点击编号 3”", Phase.Watching);
                    return true;
                }
                if (numberSet == null)
                {
                    SetState("请先说“显示编号”", Phase.Idle);
                    return true;
                }
                if (NumberExpired())
                {
                    ClearNumbers(true);
                    SetState("编号已过期 · 请重新说“显示编号”", Phase.Idle);
                    return true;
                }
                if (request.Index < 1)
                {
                    SetState("没听清编号，请说“点击编号 3”", Phase.Watching);
                    return true;
                }
                if (request.Index > numberSet.Items.Count)
                {
                    SetState("编号应在 1 到 " + numberSet.Items.Count + " 之间", Phase.Watching);
                    return true;
                }
                string label = ScreenNumbers.Click(numberSet, request.Index, Screen.Area(settings.Display));
                ClearNumbers(true);
                SetState(label, Phase.Done);
            }
            catch (UserError error) { ClearNumbers(true); SetState(error.Message, Phase.Error); }
            catch (TargetChanged error) { ClearNumbers(true); SetState(error.Message, Phase.Error); }
            catch (Exception error) { ClearNumbers(true); SetState("编号操作失败：" + error.Message, Phase.Error); }
            return true;
        }

        IntPtr NumberTarget()
        {
            IntPtr foreground = Win32.GetForegroundWindow();
            if (foreground != IntPtr.Zero && !Win32.OwnWindow(foreground) && WindowSurface.Available(foreground))
                return foreground;
            // Typing in the bar makes the bar itself foreground. Fall back to
            // the last external window when it is still the same process.
            if (lastTarget != IntPtr.Zero && WindowSurface.Owner(lastTarget) == lastPid &&
                WindowSurface.Available(lastTarget))
                return lastTarget;
            return foreground;
        }

        bool NumberExpired()
        {
            return numberSet == null || (DateTime.UtcNow - numberSet.At).TotalMilliseconds > ScreenNumbers.LifetimeMs;
        }

        void ClearNumbers(bool clearOverlay)
        {
            if (numberTimer != null) numberTimer.Stop();
            bool had = numberSet != null;
            numberSet = null;
            if (clearOverlay && had && overlay != null) overlay.ClearMark();
        }

        void StartNumberTimer()
        {
            if (numberTimer == null)
            {
                numberTimer = new DispatcherTimer();
                numberTimer.Tick += delegate
                {
                    numberTimer.Stop();
                    if (numberSet == null) return;
                    numberSet = null;
                    overlay.ClearMark();
                    if (!queue.Running && phase == Phase.Watching)
                        SetState("编号已过期 · 请重新说“显示编号”", Phase.Idle);
                };
            }
            numberTimer.Stop();
            numberTimer.Interval = TimeSpan.FromMilliseconds(ScreenNumbers.LifetimeMs);
            numberTimer.Start();
        }
    }
}
