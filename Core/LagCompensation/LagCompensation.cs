using System.Collections.Generic;

namespace Mirror
{
    public static class LagCompensation
    {
        public static void Insert<T>(
            Queue<KeyValuePair<double, T>> history,
            int historyLimit,
            double timestamp,
            T capture)
            where T : Capture
        {
            if (history.Count >= historyLimit)
                history.Dequeue();

            history.Enqueue(new KeyValuePair<double, T>(timestamp, capture));
        }

        public static bool Sample<T>(
            Queue<KeyValuePair<double, T>> history,
            double timestamp,
            double interval,
            out T before,
            out T after,
            out double t)
            where T : Capture
        {
            before = default;
            after  = default;
            t = 0;

            if(history.Count < 2) {
                return false;
            }

            if (timestamp < history.Peek().Key) {
                return false;
            }

            KeyValuePair<double, T> prev = new KeyValuePair<double, T>();
            KeyValuePair<double, T> prevPrev = new KeyValuePair<double, T>();
            foreach(KeyValuePair<double, T> entry in history) {
                if (timestamp == entry.Key) {
                    before = entry.Value;
                    after = entry.Value;
                    t = Mathd.InverseLerp(before.timestamp, after.timestamp, timestamp);
                    return true;
                }

                if (entry.Key > timestamp) {
                    before = prev.Value;
                    after = entry.Value;
                    t = Mathd.InverseLerp(before.timestamp, after.timestamp, timestamp);
                    return true;
                }

                prevPrev = prev;
                prev = entry;
            }

            if (prev.Key < timestamp && timestamp <= prev.Key + interval) {
                before = prevPrev.Value;
                after = prev.Value;

                t = 1 + Mathd.InverseLerp(after.timestamp, after.timestamp + interval, timestamp);
                return true;
            }

            return false;
        }

        public static double EstimateTime(double serverTime, double rtt, double bufferTime)
        {
            double latency = rtt / 2;
            return serverTime - latency - bufferTime;
        }

        public static void DrawGizmos<T>(Queue<KeyValuePair<double, T>> history)
            where T : Capture
        {
            foreach (KeyValuePair<double, T> entry in history)
                entry.Value.DrawGizmo();
        }
    }
}
