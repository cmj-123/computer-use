using System;

namespace ComputerUse
{
    internal sealed class MouseTakeoverDetector
    {
        int lastX, lastY;
        bool hasPoint;
        DateTime lastSignal = DateTime.MinValue;

        public bool Observe(bool injected, bool button, int x, int y, DateTime now)
        {
            if (injected) return false;
            if (button)
            {
                lastX = x; lastY = y; hasPoint = true; lastSignal = now;
                return true;
            }
            if (!hasPoint)
            {
                lastX = x; lastY = y; hasPoint = true;
                return false;
            }
            int dx = x - lastX, dy = y - lastY;
            lastX = x; lastY = y;
            if (dx * dx + dy * dy < 36) return false;
            if ((now - lastSignal).TotalMilliseconds < 120) return false;
            lastSignal = now;
            return true;
        }
    }
}
