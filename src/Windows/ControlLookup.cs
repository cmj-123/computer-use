using System;
using System.Drawing;
using System.Runtime.InteropServices;
using NativeUia;

namespace ComputerUse
{
    // Snap a named click to its control inside the pinned window. Only an
    // exact or normalized-equal name that resolves to exactly one visible
    // control is used; duplicate or unknown names keep the model's point.
    internal static class ControlLookup
    {
        internal static Point? LocateByName(WindowSurface surface, string name)
        {
            IUIAutomation2 client = null;
            return LocateByName(ref client, surface, name);
        }

        internal static Point? LocateByName(ref IUIAutomation2 client, WindowSurface surface, string name)
        {
            if (surface == null || !surface.Isolated || String.IsNullOrWhiteSpace(name)) return null;
            string wanted = ControlTarget.NormalizeName(name);
            if (wanted.Length == 0) return null;
            try
            {
                if (client == null) client = ControlTarget.CreateClient();
                var root = client.ElementFromHandle(surface.Handle);
                if (root == null || root.CurrentProcessId != surface.Pid) return null;
                var condition = client.CreatePropertyCondition(30003, 50000);
                foreach (int type in new[] { 50002, 50004, 50005, 50007, 50011, 50013, 50019, 50031 })
                    condition = client.CreateOrCondition(condition, client.CreatePropertyCondition(30003, type));
                condition = client.CreateAndCondition(condition, client.CreatePropertyCondition(30022, false));
                var cache = client.CreateCacheRequest();
                foreach (int property in new[] { 30001, 30002, 30003, 30010, 30019, 30022 }) cache.AddProperty(property);
                var nodes = root.FindAllBuildCache(TreeScope.TreeScope_Descendants, condition, cache);
                Point? found = null;
                int matches = 0;
                int limit = Math.Min(nodes.Length, 600);
                for (int i = 0; i < limit; i++)
                {
                    var node = nodes.GetElement(i);
                    if (node == null || node.CachedProcessId != surface.Pid || node.CachedIsOffscreen != 0 ||
                        node.CachedIsEnabled == 0 || node.CachedIsPassword != 0) continue;
                    string caption;
                    try { caption = node.CurrentName; }
                    catch (Exception) { continue; }
                    if (ControlTarget.NormalizeName(caption) != wanted) continue;
                    var raw = node.CachedBoundingRectangle;
                    var box = Rectangle.FromLTRB(raw.left, raw.top, raw.right, raw.bottom);
                    if (box.Width < 4 || box.Height < 4) continue;
                    var center = new Point(box.Left + box.Width / 2, box.Top + box.Height / 2);
                    if (!surface.Bounds.Contains(center)) continue;
                    matches++;
                    if (matches > 1) return null;
                    found = center;
                }
                return matches == 1 ? found : null;
            }
            catch (COMException) { return null; }
            catch (Exception) { return null; }
        }
    }
}
