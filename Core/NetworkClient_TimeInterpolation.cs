using System;
using System.Collections.Generic;
using UnityEngine;

namespace Mirror
{
    public static partial class NetworkClient
    {
        public static SnapshotInterpolationSettings snapshotSettings = new SnapshotInterpolationSettings();

        public static double bufferTimeMultiplier;

        public static double initialBufferTime => NetworkServer.sendInterval * snapshotSettings.bufferTimeMultiplier;
        public static double bufferTime        => NetworkServer.sendInterval * bufferTimeMultiplier;

        public static SortedList<double, TimeSnapshot> snapshots = new SortedList<double, TimeSnapshot>();

        internal static double localTimeline;

        internal static double localTimescale = 1;

        internal static double localTimelineScaled;

        static ExponentialMovingAverage driftEma;

        [Obsolete("NeworkClient.dynamicAdjustment was moved to NetworkClient.snapshotSettings.dynamicAdjustment")]
        public static bool dynamicAdjustment => snapshotSettings.dynamicAdjustment;
        [Obsolete("NeworkClient.dynamicAdjustmentTolerance was moved to NetworkClient.snapshotSettings.dynamicAdjustmentTolerance")]
        public static float dynamicAdjustmentTolerance => snapshotSettings.dynamicAdjustmentTolerance;
        [Obsolete("NeworkClient.dynamicAdjustment was moved to NetworkClient.snapshotSettings.dynamicAdjustment")]
        public static int deliveryTimeEmaDuration => snapshotSettings.deliveryTimeEmaDuration;

        static ExponentialMovingAverage deliveryTimeEma;

        static void InitTimeInterpolation()
        {
            bufferTimeMultiplier = snapshotSettings.bufferTimeMultiplier;
            localTimeline = 0;
            localTimescale = 1;
            localTimelineScaled = 0;
            snapshots.Clear();

            driftEma = new ExponentialMovingAverage(NetworkServer.sendRate * snapshotSettings.driftEmaDuration);
            deliveryTimeEma = new ExponentialMovingAverage(NetworkServer.sendRate * snapshotSettings.deliveryTimeEmaDuration);
        }

        static void OnTimeSnapshotMessage(TimeSnapshotMessage message)
        {
            OnTimeSnapshot(new TimeSnapshot(connection.remoteTimeStamp, NetworkTime.localTime, message.scaledTime));
        }

        public static void OnTimeSnapshot(TimeSnapshot snap)
        {
            if (snapshotSettings.dynamicAdjustment)
            {
                bufferTimeMultiplier = SnapshotInterpolation.DynamicAdjustment(
                    NetworkServer.sendInterval,
                    deliveryTimeEma.StandardDeviation,
                    snapshotSettings.dynamicAdjustmentTolerance
                );
            }

            SnapshotInterpolation.InsertAndAdjust(
                snapshots,
                snapshotSettings.bufferLimit,
                snap,
                ref localTimeline,
                ref localTimescale,
                NetworkServer.sendInterval,
                bufferTime,
                snapshotSettings.catchupSpeed,
                snapshotSettings.slowdownSpeed,
                ref driftEma,
                snapshotSettings.catchupNegativeThreshold,
                snapshotSettings.catchupPositiveThreshold,
                ref deliveryTimeEma);
        }

        static void UpdateTimeInterpolation()
        {
            if (snapshots.Count > 0)
            {
                SnapshotInterpolation.StepTime(Time.unscaledDeltaTime, ref localTimeline, localTimescale);

                SnapshotInterpolation.StepInterpolation(snapshots, localTimeline, out TimeSnapshot from, out TimeSnapshot to, out double t);

                localTimelineScaled = Mathd.LerpUnclamped(from.remoteScaledTime, to.remoteScaledTime, t);
            }
        }
    }
}
