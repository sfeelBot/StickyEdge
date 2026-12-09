namespace StickyEdge
{
    public static class MotionTokens
    {
        public const double ShowMilliseconds = 420;
        public const double HideMilliseconds = 220;
        public const double ReducedMilliseconds = 80;
        public const double ShowScale = 0.985;
        public const double HideScale = 0.985;
        public const double ShowOvershoot = 0.035;
        public const double HideOvershoot = 0.025;

        public static double SampleShow(double progress)
        {
            progress = System.Math.Clamp(progress, 0, 1);
            return progress < 0.8
                ? progress / 0.8 * (1 + ShowOvershoot)
                : 1 + ShowOvershoot - (progress - 0.8) / 0.2 * ShowOvershoot;
        }

        public static double SampleHide(double progress)
        {
            progress = System.Math.Clamp(progress, 0, 1);
            return progress < 0.82
                ? progress / 0.82 * (1 + HideOvershoot)
                : 1 + HideOvershoot - (progress - 0.82) / 0.18 * HideOvershoot;
        }
    }
}
