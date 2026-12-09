using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;

namespace StickyEdge
{
    public readonly record struct DesktopMonitor(string Name, Rect Bounds, Rect WorkArea, bool Primary);

    public static class MonitorLayout
    {
        // WPF is system-DPI aware. Use the same desktop coordinate space for all monitors.
        internal static double Scale => GetDpiForSystem() / 96.0;

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        internal static DesktopMonitor[] Read()
        {
            double scale = Scale;
            return Screen.AllScreens.Select(screen => new DesktopMonitor(screen.DeviceName,
                ToDip(screen.Bounds, scale), ToDip(screen.WorkingArea, scale), screen.Primary)).ToArray();
        }

        private static Rect ToDip(System.Drawing.Rectangle rect, double scale) =>
            new(rect.X / scale, rect.Y / scale, rect.Width / scale, rect.Height / scale);

        public static DesktopMonitor Select(IReadOnlyList<DesktopMonitor> monitors, Point position, string? preferred = null)
        {
            var best = monitors.FirstOrDefault(display => display.Primary);
            if (best.Name == null) best = monitors[0];
            double nearest = double.PositiveInfinity;
            foreach (var monitor in monitors)
            {
                if (monitor.Name == preferred) return monitor;
                if (position.X >= monitor.Bounds.Left && position.X < monitor.Bounds.Right &&
                    position.Y >= monitor.Bounds.Top && position.Y < monitor.Bounds.Bottom)
                {
                    best = monitor;
                    nearest = -1;
                    continue;
                }
                double dx = position.X - Math.Clamp(position.X, monitor.Bounds.Left, monitor.Bounds.Right);
                double dy = position.Y - Math.Clamp(position.Y, monitor.Bounds.Top, monitor.Bounds.Bottom);
                double distance = dx * dx + dy * dy;
                if (distance < nearest)
                {
                    nearest = distance;
                    best = monitor;
                }
            }
            return best;
        }
    }
}
