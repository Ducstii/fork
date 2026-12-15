using System.Collections.Generic;
using UnityEngine;

namespace Mirror
{
    public interface PredictedState
    {
        double timestamp { get; }

        Vector3 position { get; set; }
        Vector3 positionDelta { get; set; }

        Quaternion rotation { get; set; }
        Quaternion rotationDelta { get; set; }

        Vector3 velocity { get; set; }
        Vector3 velocityDelta { get; set; }

        Vector3 angularVelocity { get; set; }
        Vector3 angularVelocityDelta { get; set; }
    }

    public static class Prediction
    {
        public static bool Sample<T>(
            SortedList<double, T> history,
            double timestamp,
            out T before,
            out T after,
            out int afterIndex,
            out double t)
        {
            before = default;
            after  = default;
            t = 0;
            afterIndex = -1;

            if (history.Count < 2) {
                return false;
            }

            if (timestamp < history.Keys[0]) {
                return false;
            }

            int index = 0;
            KeyValuePair<double, T> prev = new KeyValuePair<double, T>();

            for (int i = 0; i < history.Count; ++i)
            {
                double key = history.Keys[i];
                T value = history.Values[i];

                if (timestamp == key)
                {
                    before = value;
                    after = value;
                    afterIndex = index;
                    t = Mathd.InverseLerp(key, key, timestamp);
                    return true;
                }

                if (key > timestamp)
                {
                    before = prev.Value;
                    after = value;
                    afterIndex = index;
                    t = Mathd.InverseLerp(prev.Key, key, timestamp);
                    return true;
                }

                prev = new KeyValuePair<double, T>(key, value);
                index += 1;
            }

            return false;
        }

        public static T CorrectHistory<T>(
            SortedList<double, T> history,
            int stateHistoryLimit,
            T corrected,
            T before,
            T after,
            int afterIndex)
            where T: PredictedState
        {
            if (history.Count >= stateHistoryLimit)
            {
                history.RemoveAt(0);
                afterIndex -= 1;
            }

            double previousDeltaTime = after.timestamp - before.timestamp;
            double correctedDeltaTime = after.timestamp - corrected.timestamp;

            double multiplier = previousDeltaTime != 0 ? correctedDeltaTime / previousDeltaTime : 0;

            after.positionDelta        = Vector3.Lerp(Vector3.zero, after.positionDelta, (float)multiplier);
            after.velocityDelta        = Vector3.Lerp(Vector3.zero, after.velocityDelta, (float)multiplier);
            after.angularVelocityDelta = Vector3.Lerp(Vector3.zero, after.angularVelocityDelta, (float)multiplier);
            after.rotationDelta        = Quaternion.Slerp(Quaternion.identity, after.rotationDelta, (float)multiplier).normalized;

            history[after.timestamp] = after;

            T last = corrected;
            for (int i = afterIndex; i < history.Count; ++i)
            {
                double key = history.Keys[i];
                T value = history.Values[i];

                value.position        = last.position + value.positionDelta;
                value.velocity        = last.velocity + value.velocityDelta;
                value.angularVelocity = last.angularVelocity + value.angularVelocityDelta;
                value.rotation        = (value.rotationDelta * last.rotation).normalized;

                history[key] = value;

                last = value;
            }

            return last;
        }
    }
}
