using System;
using System.Runtime.CompilerServices;
using UnityEngine;
#if !UNITY_2020_3_OR_NEWER
using Stopwatch = System.Diagnostics.Stopwatch;
#endif

namespace Mirror
{
    public static class NetworkTime
    {
        const float DefaultPingInterval = 0.1f;
        public static float PingInterval = DefaultPingInterval;

        public const int PingWindowSize = 50;

        static double lastPingTime;

        static ExponentialMovingAverage _rtt = new ExponentialMovingAverage(PingWindowSize);

#if UNITY_2020_3_OR_NEWER
        public static double localTime
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => Time.unscaledTimeAsDouble;
        }

        public static double localScaledTime
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => Time.timeAsDouble;
        }
#else
        static readonly Stopwatch stopwatch = new Stopwatch();
        static NetworkTime() => stopwatch.Start();
        static double localFrameTime;
        public static double localTime => localFrameTime;
        public static double localScaledTime => localFrameTime;
#endif

        public static double time
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => NetworkServer.active
                ? localScaledTime
                : NetworkClient.localTimelineScaled;
        }

        public static double unscaledTime
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => NetworkServer.active
                ? localTime
                : NetworkClient.localTimeline;
        }

        static int PredictionErrorWindowSize = 20;
        static ExponentialMovingAverage _predictionErrorUnadjusted = new ExponentialMovingAverage(PredictionErrorWindowSize);
        public static double predictionErrorUnadjusted => _predictionErrorUnadjusted.Value;
        public static double predictionErrorAdjusted { get; private set; }

        public static double predictedTime
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => NetworkServer.active
                ? localTime
                : localTime + predictionErrorUnadjusted;
        }

        public static double offset => localTime - unscaledTime;

        public static double rtt => _rtt.Value;

        public static double rttVariance => _rtt.Variance;

        [RuntimeInitializeOnLoadMethod]
        public static void ResetStatics()
        {
            PingInterval = DefaultPingInterval;
            lastPingTime = 0;
            _rtt = new ExponentialMovingAverage(PingWindowSize);
#if !UNITY_2020_3_OR_NEWER
            stopwatch.Restart();
#endif
        }

        internal static void UpdateClient()
        {
            if (localTime >= lastPingTime + PingInterval)
                SendPing();
        }

        internal static void SendPing()
        {
            NetworkPingMessage pingMessage = new NetworkPingMessage
            (
                localTime,
                predictedTime
            );
            NetworkClient.Send(pingMessage, Channels.Unreliable);
            lastPingTime = localTime;
        }

        internal static void OnServerPing(NetworkConnectionToClient conn, NetworkPingMessage message)
        {
            double unadjustedError = localTime - message.localTime;

            double adjustedError = localTime - message.predictedTimeAdjusted;

            NetworkPongMessage pongMessage = new NetworkPongMessage
            (
                message.localTime,
                unadjustedError,
                adjustedError
            );
            conn.Send(pongMessage, Channels.Unreliable);
        }

        internal static void OnClientPong(NetworkPongMessage message)
        {
            if (message.localTime > localTime) return;

            double newRtt = localTime - message.localTime;
            _rtt.Add(newRtt);

            _predictionErrorUnadjusted.Add(message.predictionErrorUnadjusted);
            predictionErrorAdjusted = message.predictionErrorAdjusted;
        }

        internal static void OnClientPing(NetworkPingMessage message)
        {
            NetworkPongMessage pongMessage = new NetworkPongMessage
            (
                message.localTime,
                0, 0
            );
            NetworkClient.Send(pongMessage, Channels.Unreliable);
        }

        internal static void OnServerPong(NetworkConnectionToClient conn, NetworkPongMessage message)
        {
            if (message.localTime > localTime) return;

            double newRtt = localTime - message.localTime;
            conn._rtt.Add(newRtt);
        }

        internal static void EarlyUpdate()
        {
#if !UNITY_2020_3_OR_NEWER
            localFrameTime = stopwatch.Elapsed.TotalSeconds;
#endif
        }
    }
}
