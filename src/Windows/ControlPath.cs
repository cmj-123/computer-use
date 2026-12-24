using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using NativeUia;

namespace ComputerUse
{
    // A covered target must be resolved from its own accessibility tree.
    // Never ask the provider of the covering application about its contents.
    internal static class ControlPath
    {
        static bool Exposed(WindowSurface surface,Point point)
        {
            return WindowSurface.GetAncestor(Win32.TargetWindow(point),2) == surface.Root;
        }

        internal static IEnumerable<IUIAutomationElement> At(IUIAutomation2 client, WindowSurface surface,
            Point point, int levels, Action check)
        {
            check();
            if(surface.Isolated && surface.Kind.StartsWith("Chrome_WidgetWin"))
            {
                var dialog=WindowHints.Dialog(client,surface,WindowHints.Content(client,surface));
                if(dialog!=null)
                {
                    if(!WindowHints.Box(dialog).Contains(point)) throw new TargetChanged("网页弹窗挡住了落点");
                    var buttons=dialog.FindAll(TreeScope.TreeScope_Descendants,client.CreatePropertyCondition(30003,50026));
                    IUIAutomationElement hit=null;
                    for(int i=0;i<Math.Min(24,buttons.Length);i++)
                    {
                        var e=buttons.GetElement(i);
                        var r=WindowHints.Box(e);
                        if(!r.Contains(point) || r.Width>140 || r.Height>140 || !WindowHints.Box(dialog).Contains(r) ||
                            e.CurrentProcessId!=surface.Pid || e.CurrentIsOffscreen!=0 || e.CurrentIsPassword!=0 ||
                            e.CurrentIsEnabled==0 || e.GetCurrentPattern(10000)==null) continue;
                        if(hit!=null) throw new TargetChanged("多个图标重叠，未点击");
                        hit=e;
                    }
                    if(hit!=null) { check(); yield return hit; yield break; }
                }
            }
            if (Exposed(surface,point))
            {
                var node = client.ElementFromPoint(new tagPOINT { x=point.X, y=point.Y });
                for (int i=0; node != null && i<levels; i++, node=client.ControlViewWalker.GetParentElement(node))
                {
                    if (!Exposed(surface,point)) throw new TargetChanged("窗口层级有变化，重新定位");
                    if (node.CurrentProcessId != surface.Pid) yield break;
                    var hwnd = node.CurrentNativeWindowHandle;
                    if (hwnd != IntPtr.Zero && WindowSurface.GetAncestor(hwnd,2) != surface.Root) yield break;
                    yield return node;
                    if (hwnd == surface.Root) yield break;
                }
                yield break;
            }
            if (!surface.Isolated) throw new TargetChanged("目标被其他窗口遮挡");
            var branch = Branch(client,surface,point,check);
            for (int i=branch.Count-1; i>=0 && branch.Count-i<=levels; i--) yield return branch[i];
        }

        // Limit traversal to a single unambiguous path with a bounded budget.
        // No names, text or values are requested from sibling elements.
        static List<IUIAutomationElement> Branch(IUIAutomation2 client, WindowSurface surface,Point point,Action check)
        {
            var time = Stopwatch.StartNew();
            var branch = new List<IUIAutomationElement>();
            var parent = client.ElementFromHandle(surface.Handle);
            if (parent == null || parent.CurrentNativeWindowHandle != surface.Handle || parent.CurrentProcessId != surface.Pid)
                throw new TargetChanged("无法确定窗口归属");
            // Chromium has a disabled D3D host beside the accessible document.
            // Scope to the document itself, never to another process or tab.
            if (surface.Kind.StartsWith("Chrome_WidgetWin"))
            {
                var docs=parent.FindAll(TreeScope.TreeScope_Descendants,client.CreatePropertyCondition(30003,50030));
                IUIAutomationElement document=null;
                for (int i=0;i<docs.Length;i++)
                {
                    var d=docs.GetElement(i);
                    var box=d.CurrentBoundingRectangle;
                    if (d.CurrentProcessId!=surface.Pid || d.CurrentIsOffscreen!=0 || d.CurrentIsEnabled==0 ||
                        !Rectangle.FromLTRB(box.left,box.top,box.right,box.bottom).Contains(point)) continue;
                    if (document!=null) throw new TargetChanged("网页中有重叠文档，请露出目标");
                    document=d;
                }
                if (document==null) throw new TargetChanged("未找到当前网页的可访问区域");
                parent=document;
                branch.Add(document);
            }
            var walker = client.RawViewWalker;
            var cache = client.CreateCacheRequest();
            foreach (int property in new [] { 30001,30002,30010,30019,30020,30022 }) cache.AddProperty(property);
            int left = 180;
            for (int depth=0; depth<16; depth++)
            {
                check();
                IUIAutomationElement hit = null;
                for (var child = walker.GetFirstChildElementBuildCache(parent,cache); child != null;
                    child = walker.GetNextSiblingElementBuildCache(child,cache))
                {
                    if (--left < 0 || time.ElapsedMilliseconds > 450)
                        throw new TargetChanged("后台界面复杂，请露出目标区域");
                    if (child.CachedIsOffscreen != 0) continue;
                    var raw = child.CachedBoundingRectangle;
                    if (!Rectangle.FromLTRB(raw.left,raw.top,raw.right,raw.bottom).Contains(point)) continue;
                    if (child.CachedProcessId != surface.Pid || child.CachedIsPassword != 0 || child.CachedIsEnabled == 0 ||
                        (child.CachedNativeWindowHandle != IntPtr.Zero &&
                        WindowSurface.GetAncestor(child.CachedNativeWindowHandle,2) != surface.Root))
                        throw new TargetChanged("受保护或不可用的后台控件");
                    if (hit != null) throw new TargetChanged("该区域有重叠控件，请露出目标");
                    hit = child;
                }
                if (hit == null) return branch;
                branch.Add(hit);
                parent = hit;
            }
            throw new TargetChanged("后台控件层级过深，请露出目标");
        }

        internal static void Confirm(IUIAutomation2 client,WindowSurface surface,Point point,
            IUIAutomationElement intended,Action check)
        {
            check();
            if (Exposed(surface,point) && !surface.Isolated) return;
            if (surface.Isolated)
            {
                foreach (var node in At(client,surface,point,16,check))
                    if (client.CompareElements(node,intended) != 0) { check(); return; }
            }
            throw new TargetChanged("后台控件已变化，正在重新观察");
        }
    }
}
