using System.Runtime.CompilerServices;

namespace Mirror
{
    public static class AccurateInterval
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Elapsed(double time, double interval, ref double lastTime)
        {
            if (time < lastTime + interval)
                return false;

            long multiplier = (long)(time / interval);
            lastTime = multiplier * interval;
            return true;
        }
    }
}
