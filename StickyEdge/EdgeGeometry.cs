using System;
using System.Windows;

namespace StickyEdge
{
    public readonly record struct DeviceRect(int X, int Y, int Width, int Height);
    public readonly record struct PanelMotion(double HostLeft, double HostWidth, double FromOffset, double ToOffset);

    public static class EdgeGeometry
    {
        public const double SnapDistance = 40;

        public static double ClampX(double x, Rect workArea, double width) =>
            Math.Max(workArea.Left, Math.Min(x, workArea.Right - width));

        public static double ClampY(double y, Rect workArea, double height) =>
            Math.Max(workArea.Top, Math.Min(y, workArea.Bottom - height));

        public static EdgeSide NearestSide(double x, Rect workArea, double width) =>
            x - workArea.Left <= workArea.Right - (x + width) ? EdgeSide.Left : EdgeSide.Right;

        public static double DockLeft(EdgeSide side, Rect workArea, double width) =>
            side == EdgeSide.Left ? workArea.Left : ClampX(workArea.Right - width, workArea, width);

        public static double HiddenOffset(EdgeSide side, double width, double stripWidth) =>
            (side == EdgeSide.Left ? -1 : 1) * (width - stripWidth);

        public static Rect ResizeNote(Rect start, Vector offset, Rect workArea, bool fromLeft,
            double minWidth, double minHeight)
        {
            double maxWidth = Math.Max(1, fromLeft ? start.Right - workArea.Left : workArea.Right - start.Left);
            double maxHeight = Math.Max(1, workArea.Bottom - start.Top);
            double width = Math.Clamp(start.Width + (fromLeft ? -offset.X : offset.X), Math.Min(minWidth, maxWidth), maxWidth);
            double height = Math.Clamp(start.Height + offset.Y, Math.Min(minHeight, maxHeight), maxHeight);
            return new Rect(fromLeft ? start.Right - width : start.Left, start.Top, width, height);
        }

        public static DeviceRect ToDeviceRect(Rect bounds, double scale) => new(
            (int)Math.Round(bounds.X * scale, MidpointRounding.AwayFromZero),
            (int)Math.Round(bounds.Y * scale, MidpointRounding.AwayFromZero),
            (int)Math.Round(bounds.Width * scale, MidpointRounding.AwayFromZero),
            (int)Math.Round(bounds.Height * scale, MidpointRounding.AwayFromZero));

        public static PanelMotion PlanPanelMotion(double current, double target, double width, Rect workArea)
        {
            double hostLeft = Math.Max(workArea.Left, Math.Min(current, target));
            double hostRight = Math.Min(workArea.Right, Math.Max(current + width, target + width));
            return new PanelMotion(hostLeft, Math.Max(1, hostRight - hostLeft),
                current - hostLeft, target - hostLeft);
        }

        public static double PanelLeft(double hostLeft, double panelOffset) => hostLeft + panelOffset;

        public static bool TrySnap(ref double x, Rect workArea, double width, double threshold = SnapDistance)
        {
            var left = Math.Abs(x - workArea.Left);
            var right = Math.Abs(workArea.Right - (x + width));
            if (Math.Min(left, right) > threshold) return false;
            if (left <= right) x = workArea.Left;
            else x = workArea.Right - width;
            return true;
        }
    }
}
