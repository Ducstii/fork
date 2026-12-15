using System.Diagnostics;
using System.Threading;

namespace Mirror
{
    public struct TimeSample
    {
        readonly Stopwatch watch;

        double beginTime;

        ExponentialMovingAverage ema;

        public double average;

        public TimeSample(int n)
        {
            watch     = new Stopwatch();
            watch.Start();
            ema       = new ExponentialMovingAverage(n);
            beginTime = 0;
            average   = 0;
        }

        public void Begin()
        {
            beginTime = watch.Elapsed.TotalSeconds;
        }

        public void End()
        {
            double elapsed = watch.Elapsed.TotalSeconds - beginTime;
            ema.Add(elapsed);

            Interlocked.Exchange(ref average, ema.Value);
        }
    }
}
