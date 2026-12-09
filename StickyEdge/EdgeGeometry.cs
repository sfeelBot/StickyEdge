using System;
using System.Windows;

namespace StickyEdge
{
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
