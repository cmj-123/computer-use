using System;
using System.Runtime.InteropServices;
using System.Threading;
using NativeUia;

namespace ComputerUse
{
    internal static class TrayActivation
    {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);

        internal static bool Matches(string app,string label)
        {
            return !String.IsNullOrWhiteSpace(label) && String.Equals(AppLaunch.Canonical(label.Trim()),app,StringComparison.OrdinalIgnoreCase);
        }
        // Only the notification area and its overflow host. Never click the
        // taskbar by coordinate or search unrelated applications' controls.
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        internal static bool TryInvoke(string app,CancellationToken token,Action<string> trace=null)
        {
            IUIAutomationInvokePattern toggle=null;
            bool opened=false;
            try
            {
                if(Scan(app,token,trace,ref toggle)) return true;
                if(toggle==null || IsWindowVisible(FindWindow("TopLevelWindowForOverflowXamlIsland",null))) return false;
                token.ThrowIfCancellationRequested();
                toggle.Invoke();
                opened=true;
                token.WaitHandle.WaitOne(320);
                token.ThrowIfCancellationRequested();
                var again=toggle;
                return Scan(app,token,trace,ref again);
            }
            catch(COMException) {return false;}
            finally
            {
                if(opened && IsWindowVisible(FindWindow("TopLevelWindowForOverflowXamlIsland",null)))
                    try {toggle.Invoke();} catch(COMException) {}
            }
        }

        static bool Scan(string app,CancellationToken token,Action<string> trace,ref IUIAutomationInvokePattern toggle)
        {
            try
            {
                var bar=FindWindow("Shell_TrayWnd",null);
                if(bar==IntPtr.Zero) return false;
                var client=ControlTarget.CreateClient();
                IUIAutomationElement hit=null;
                foreach(var hwnd in new[]{bar,FindWindowEx(bar,IntPtr.Zero,"TrayNotifyWnd",null),
                    FindWindow("NotifyIconOverflowWindow",null),FindWindow("TopLevelWindowForOverflowXamlIsland",null)})
                {
                    token.ThrowIfCancellationRequested();
                    if(hwnd==IntPtr.Zero || WindowSurface.Owner(hwnd)!=WindowSurface.Owner(bar)) continue;
                    var root=client.ElementFromHandle(hwnd);
                    if(root==null) continue;
                    var items=root.FindAll(TreeScope.TreeScope_Descendants,client.CreateTrueCondition());
                    if(trace!=null) trace(WindowSurface.Class(hwnd)+" count="+items.Length);
                    for(int i=0;i<Math.Min(256,items.Length);i++)
                    {
                        var node=items.GetElement(i);
                        if(hwnd==bar && node.CurrentClassName=="SystemTray.NormalButton" &&
                           node.CurrentAutomationId=="SystemTrayIcon" && (node.CurrentName.Contains("隐藏") || node.CurrentName.Contains("hidden")))
                            toggle=node.GetCurrentPattern(10000) as IUIAutomationInvokePattern;
                        if(hwnd==bar && node.CurrentAutomationId!="NotifyItemIcon") continue;
                        if(node.CurrentProcessId!=WindowSurface.Owner(bar) || node.CurrentIsEnabled==0 ||
                           !Matches(app,node.CurrentName) || !(node.GetCurrentPattern(10000) is IUIAutomationInvokePattern)) continue;
                        if(hit!=null) return false;
                        hit=node;
                    }
                }
                if(hit==null || !Matches(app,hit.CurrentName)) return false;
                var invoke=hit.GetCurrentPattern(10000) as IUIAutomationInvokePattern;
                if(invoke==null) return false;
                token.ThrowIfCancellationRequested();
                invoke.Invoke();
                return true;
            }
            catch(COMException) {return false;}
            catch(InvalidCastException) {return false;}
            catch(TargetChanged) {return false;}
        }
    }
}