namespace StickyEdge
{
    public static class MotionTokens
    {
        public static double Duration(bool hide, bool free) =>
            (hide, free) switch
            {
                (true, false) => 360,
                (false, false) => 520,
                (true, true) => 520,
                (false, true) => 620
            };
    }
}
