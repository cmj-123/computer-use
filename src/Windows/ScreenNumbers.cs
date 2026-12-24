using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using NativeUia;

namespace ComputerUse
{
    internal sealed class NumberCandidate
    {
        internal Rectangle Bounds;
        internal string Name;
        internal string Role;
    }

    internal sealed class NumberItem
    {
        internal int Index;
        internal Rectangle Bounds;
        internal string Name;
        internal string Role;
        internal Point Center
        {
            get { return new Point(Bounds.Left + Bounds.Width / 2, Bounds.Top + Bounds.Height / 2); }
        }
    }

    internal sealed class NumberSet
    {
        internal List<NumberItem> Items = new List<NumberItem>();
        internal IntPtr Handle, Root;
        internal uint Pid;
        internal Rectangle Bounds, Area;
        internal string Kind, Title;
        internal DateTime At;
    }

    // Numbered controls: a local, model-free way to pick one control by digit.
    // The list is bound to the window geometry it was drawn for. A click only
    // resolves by the same UIA name and point checks as a model action.
    internal static class ScreenNumbers
    {
        internal const int Max = LocalNumbers.Max;
        internal const int LifetimeMs = 20000;

        internal static string Role(int type)
        {
            switch (type)
            {
                case 50000: return "按钮";
                case 50002: return "复选框";
                case 50003: return "下拉框";
                case 50004: return "输入框";
                case 50005: return "链接";
                case 50007: return "列表项";
                case 50011: return "菜单项";
                case 50013: return "单选框";
                case 50015: return "滑块";
                case 50019: return "标签页";
                case 50024: return "树项";
                case 50031: return "拆分按钮";
                default: return "控件";
            }
        }

        // Pure layout: drop tiny, off-area, huge and duplicate rectangles, sort
        // into reading order (rows from top, left to right inside a row) and
        // assign 1..max. Kept separate from UIA so the rules stay testable.
        internal static List<NumberItem> Arrange(IList<NumberCandidate> raw, Rectangle windowBounds, Rectangle area, int max = Max)
        {
            var accepted = new List<NumberItem>();
            if (raw == null || windowBounds.Width <= 0 || windowBounds.Height <= 0 || max <= 0) return accepted;
            var seen = new HashSet<string>();
            long windowArea = (long)windowBounds.Width * windowBounds.Height;
            foreach (var candidate in raw)
            {
                if (candidate == null) continue;
                Rectangle box = candidate.Bounds;
                if (box.Width < 8 || box.Height < 8) continue;
                Point center = new Point(box.Left + box.Width / 2, box.Top + box.Height / 2);
                if (!windowBounds.Contains(center) || !area.Contains(center)) continue;
                if (windowArea > 0 && (long)box.Width * box.Height * 100 >= windowArea * 85) continue;
                string name = candidate.Name ?? "";
                string role = String.IsNullOrEmpty(candidate.Role) ? "控件" : candidate.Role;
                string key = role + "|" + name + "|" + box.X + "|" + box.Y + "|" + box.Width + "|" + box.Height;
                if (!seen.Add(key)) continue;
                accepted.Add(new NumberItem { Bounds = box, Name = name, Role = role });
            }
            accepted.Sort(delegate(NumberItem a, NumberItem b)
            {
                int order = a.Center.Y.CompareTo(b.Center.Y);
                if (order != 0) return order;
                return a.Center.X.CompareTo(b.Center.X);
            });
            // Controls on one toolbar or row often differ by a few pixels in
            // height. Group neighbours into rows before ordering left to right.
            var rows = new List<List<NumberItem>>();
            foreach (var item in accepted)
            {
                if (rows.Count == 0 || Math.Abs(item.Center.Y - rows[rows.Count - 1][0].Center.Y) > 12)
                    rows.Add(new List<NumberItem>());
                rows[rows.Count - 1].Add(item);
            }
            var ordered = new List<NumberItem>();
            foreach (var row in rows)
            {
                row.Sort(delegate(NumberItem a, NumberItem b) { return a.Center.X.CompareTo(b.Center.X); });
                ordered.AddRange(row);
            }
            var result = new List<NumberItem>();
            for (int i = 0; i < ordered.Count && i < max; i++)
            {
                ordered[i].Index = i + 1;
                result.Add(ordered[i]);
            }
            return result;
        }

        internal static NumberSet Capture(IntPtr window, Rectangle area)
        {
            if (window == IntPtr.Zero || Win32.OwnWindow(window) || !WindowSurface.Available(window))
                throw new UserError("当前没有可显示编号的外部窗口");
            var surface = new WindowSurface(window);
            if (surface.Pid == 0 || surface.Bounds.Width < 40 || surface.Bounds.Height < 30)
                throw new UserError("当前窗口无法显示编号");
            var raw = new List<NumberCandidate>();
            try
            {
                IUIAutomation2 client = ControlTarget.CreateClient();
                var root = client.ElementFromHandle(surface.Handle);
                if (root == null || root.CurrentProcessId != surface.Pid) throw new UserError("无法读取当前窗口的控件");
                // Only control types the independent click path can really
                // invoke or select. Edits are targets for typing, not clicks.
                var condition = client.CreatePropertyCondition(30003, 50000);
                foreach (int type in new[] { 50002, 50005, 50007, 50013, 50019, 50024 })
                    condition = client.CreateOrCondition(condition, client.CreatePropertyCondition(30003, type));
                condition = client.CreateAndCondition(condition, client.CreatePropertyCondition(30022, false));
                var cache = client.CreateCacheRequest();
                foreach (int property in new[] { 30001, 30002, 30003, 30010, 30019, 30022 }) cache.AddProperty(property);
                var nodes = root.FindAllBuildCache(TreeScope.TreeScope_Descendants, condition, cache);
                int limit = Math.Min(nodes.Length, 600);
                for (int i = 0; i < limit && raw.Count < Max * 4; i++)
                {
                    var node = nodes.GetElement(i);
                    if (node == null || node.CachedProcessId != surface.Pid || node.CachedIsOffscreen != 0 ||
                        node.CachedIsEnabled == 0 || node.CachedIsPassword != 0) continue;
                    var rawBox = node.CachedBoundingRectangle;
                    var box = Rectangle.FromLTRB(rawBox.left, rawBox.top, rawBox.right, rawBox.bottom);
                    if (box.Width < 8 || box.Height < 8) continue;
                    string name = "";
                    try { name = (node.CurrentName ?? "").Trim(); }
                    catch (Exception) { continue; }
                    if (name.Length > 200) continue;
                    name = name.Replace('\n', ' ').Replace('\r', ' ');
                    raw.Add(new NumberCandidate { Bounds = box, Name = name, Role = Role(node.CachedControlType) });
                }
            }
            catch (UserError) { throw; }
            catch (Exception) { throw new UserError("无法读取当前窗口的控件，请重试"); }
            var items = Arrange(raw, surface.Bounds, area);
            if (items.Count == 0) throw new UserError("当前窗口没有可编号的控件");
            return new NumberSet
            {
                Items = items, Handle = surface.Handle, Root = surface.Root, Pid = surface.Pid,
                Bounds = surface.Bounds, Kind = surface.Kind, Title = surface.Title, Area = area, At = DateTime.UtcNow
            };
        }

        // Draw numbered chips over the target area using the existing
        // annotation overlay. Nothing about the controls leaves this machine.
        internal static void Draw(AnnotationWindow overlay, NumberSet set)
        {
            if (overlay == null || set == null) return;
            overlay.ClearMark();
            foreach (var item in set.Items)
            {
                // Sit the chip on the control's top-left corner when there is
                // room, so the control's own caption stays readable.
                int left = item.Bounds.Left - 14, top = item.Bounds.Top - 14;
                if (left < set.Area.Left) left = item.Bounds.Left;
                if (top < set.Area.Top) top = item.Bounds.Top;
                if (left + 34 > set.Area.Right) left = Math.Max(set.Area.Left, set.Area.Right - 34);
                if (top + 30 > set.Area.Bottom) top = Math.Max(set.Area.Top, set.Area.Bottom - 30);
                int x = Coords.Scale(left - set.Area.Left, set.Area.Width);
                int y = Coords.Scale(top - set.Area.Top, set.Area.Height);
                var label = Plan.Parse(Json.Encode(new { action = "label", x = x, y = y, note = item.Index.ToString() }));
                overlay.ShowMark(label, item.Index.ToString(), set.Area);
            }
        }

        internal static string Click(NumberSet set, int index, Rectangle area)
        {
            if (set == null) throw new UserError("请先说“显示编号”");
            if (area != set.Area) throw new UserError("屏幕布局已变化，请重新显示编号");
            if (index < 1 || index > set.Items.Count) throw new UserError("编号应在 1 到 " + set.Items.Count + " 之间");
            if (!WindowSurface.Available(set.Root)) throw new UserError("目标窗口已关闭，请重新显示编号");
            IntPtr foreground = Win32.GetForegroundWindow();
            if (foreground != IntPtr.Zero && !Win32.OwnWindow(foreground) && foreground != set.Handle &&
                WindowSurface.GetAncestor(foreground, 2) != set.Root)
                throw new UserError("前台窗口已经切换，请重新显示编号");
            var current = new WindowSurface(set.Handle);
            if (!current.Matches() || current.Root != set.Root || current.Pid != set.Pid ||
                current.Bounds != set.Bounds || current.Kind != set.Kind || current.Title != set.Title)
                throw new UserError("目标窗口已经变化，请重新显示编号");
            // An isolated snapshot resolves child windows without treating the
            // floating bar as an occluder; name checks guard the actual click.
            var surface = new WindowSurface(set.Handle).Snapshot(Point.Empty);
            if (surface == null) throw new UserError("目标窗口当前不可用，请重新显示编号");
            var item = set.Items[index - 1];
            Point point = item.Center;
            if (!surface.Bounds.Contains(point)) throw new UserError("控件位置已变化，请重新显示编号");
            IntPtr hwnd = surface.Hit(point);
            if (hwnd == IntPtr.Zero || Win32.OwnWindow(hwnd)) throw new UserError("该编号当前不可点击，请重新显示编号");
            var destination = new IndependentInput.Destination
            {
                Surface = surface, Hwnd = hwnd, Point = point, Class = WindowSurface.Class(hwnd)
            };
            destination.Check();
            int x = Coords.Scale(point.X - set.Area.Left, set.Area.Width);
            int y = Coords.Scale(point.Y - set.Area.Top, set.Area.Height);
            var fields = new Dictionary<string, object> { { "action", "click" }, { "x", x }, { "y", y } };
            if (!String.IsNullOrEmpty(item.Name)) fields["target"] = item.Name;
            var plan = Plan.Parse(Json.Encode(fields));
            var input = new IndependentInput(false, "编号选择");
            input.Execute(destination, plan, delegate { }, null);
            string name = item.Name.Length > 28 ? item.Name.Substring(0, 28) + "…" : item.Name;
            return "已点击编号 " + index + (name.Length == 0 ? "" : " · " + item.Role + " " + name);
        }
    }
}
