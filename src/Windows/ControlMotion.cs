using System;
using System.Drawing;
using NativeUia;

namespace ComputerUse
{
    internal static class ControlMotion
    {
        const int RangeValuePattern = 10003, ScrollPattern = 10004, Slider = 50015;
        // An explicit page-scroll request targets the document, never a
        // nested widget under the pointer. No focus or foreground change.
        internal static bool? ScrollDocument(WindowSurface surface, string page, int delta, Action check)
        {
            var client=ControlTarget.CreateClient();
            check();
            var doc=WindowHints.Content(client,surface);
            if(doc==null || page==null || TaskBrowser.PageKey(TaskBrowser.DocumentAddress(doc))!=page)
                throw new UserError("页面已变化，未滚动");
            if(WindowHints.Dialog(client,surface,doc)!=null)
                throw new UserError("页面上有弹窗，请先处理弹窗");
            var scroll=doc.GetCurrentPattern(ScrollPattern) as IUIAutomationScrollPattern;
            if(scroll==null || scroll.CurrentVerticallyScrollable==0) return null;
            double before=scroll.CurrentVerticalScrollPercent;
            if(before<0) return null;
            // A previous smooth scroll may still be coasting in the opposite
            // direction. Settle the baseline before sending a new command.
            for(int n=0;n<10;n++)
            {
                check();
                System.Threading.Thread.Sleep(30);
                double sample=scroll.CurrentVerticalScrollPercent;
                if(sample<0) throw new UserError("无法读取页面滚动位置");
                if(sample==before) break;
                before=sample;
            }
            var direction=delta>0 ? ScrollAmount.ScrollAmount_SmallIncrement : ScrollAmount.ScrollAmount_SmallDecrement;
            for(int n=0;n<Math.Abs(delta);n++)
            {
                check();
                if(doc.CurrentIsOffscreen!=0 || doc.CurrentProcessId!=surface.Pid || doc.CurrentIsEnabled==0)
                    throw new UserError("页面已变化，已停止滚动");
                scroll.Scroll(ScrollAmount.ScrollAmount_NoAmount,direction);
            }
            for(int n=0;n<24;n++)
            {
                check();
                double after=scroll.CurrentVerticalScrollPercent;
                if(after>=0 && (after-before)*delta>0) return true;
                System.Threading.Thread.Sleep(30);
            }
            return false;
        }
        internal static double Fraction(Rectangle box,Point drop,bool vertical)
        {
            if (!box.Contains(drop) || box.Width < 2 || box.Height < 2)
                throw new TargetChanged("请在同一滑块内拖动");
            return vertical ? (double)(box.Bottom-1-drop.Y)/(box.Height-1) : (double)(drop.X-box.X)/(box.Width-1);
        }

        // Use the target's accessibility provider. No down/up messages, focus
        // changes, capture or system-wide mouse events are needed for sliders.
        internal static bool Execute(ref IUIAutomation2 client,WindowSurface surface,Point from,Point to,int delta,Action check)
        {
            bool scroll = delta != 0;
            if (client == null) client = ControlTarget.CreateClient();
            foreach (var node in ControlPath.At(client,surface,from,9,check))
            {
                if (node.CurrentProcessId != surface.Pid || node.CurrentIsEnabled == 0 || node.CurrentIsPassword != 0 ||
                    node.CurrentIsOffscreen != 0) break;
                var raw = node.CurrentBoundingRectangle;
                var rect = Rectangle.FromLTRB(raw.left,raw.top,raw.right,raw.bottom);
                if (!rect.Contains(from)) break;
                if (scroll)
                {
                    var pattern = node.GetCurrentPattern(ScrollPattern) as IUIAutomationScrollPattern;
                    if (pattern == null || pattern.CurrentVerticallyScrollable == 0) continue;
                    ControlPath.Confirm(client,surface,from,node,check);
                    var direction = delta > 0 ? ScrollAmount.ScrollAmount_SmallIncrement : ScrollAmount.ScrollAmount_SmallDecrement;
                    for (int step=0; step < Math.Abs(delta); step++)
                    {
                        check();
                        pattern.Scroll(ScrollAmount.ScrollAmount_NoAmount,direction);
                    }
                    return true;
                }
                if (node.CurrentControlType != Slider) continue;
                var range = node.GetCurrentPattern(RangeValuePattern) as IUIAutomationRangeValuePattern;
                if (range == null || range.CurrentIsReadOnly != 0 || !rect.Contains(to)) break;
                var orientation = node.CurrentOrientation;
                bool vertical = orientation == OrientationType.OrientationType_Vertical ||
                    (orientation == OrientationType.OrientationType_None && rect.Height > rect.Width);
                double min = range.CurrentMinimum, max = range.CurrentMaximum;
                double value = min + Fraction(rect,to,vertical)*(max-min);
                if (Double.IsNaN(value) || Double.IsInfinity(value) || max <= min) break;
                ControlPath.Confirm(client,surface,to,node,check);
                range.SetValue(value);
                return true;
            }
            return false;
        }
    }
}
