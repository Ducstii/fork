using System;
using System.Collections.Generic;
using UnityEngine;

namespace Mirror
{
    public struct Capture3D : Capture
    {
        public double timestamp { get; set; }
        public Vector3 position;
        public Vector3 size;

        public Capture3D(double timestamp, Vector3 position, Vector3 size)
        {
            this.timestamp = timestamp;
            this.position = position;
            this.size = size;
        }

        public void DrawGizmo()
        {
            Gizmos.DrawWireCube(position, size);
        }

        public static Capture3D Interpolate(Capture3D from, Capture3D to, double t) =>
            new Capture3D(
                0,
                Vector3.LerpUnclamped(from.position, to.position, (float)t),
                Vector3.LerpUnclamped(from.size, to.size, (float)t)
            );

        public override string ToString() => $"(time={timestamp} pos={position} size={size})";
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("Network/ Lag Compensation/ Lag Compensator")]
    [HelpURL("https://mirror-networking.gitbook.io/docs/manual/general/lag-compensation")]
    public class LagCompensator : NetworkBehaviour
    {
        [Header("Components")]
        [Tooltip("The collider to keep a history of.")]
        public Collider trackedCollider;

        [Header("Settings")]
        public LagCompensationSettings lagCompensationSettings = new LagCompensationSettings();
        double lastCaptureTime;

        readonly Queue<KeyValuePair<double, Capture3D>> history = new Queue<KeyValuePair<double, Capture3D>>();

        [Header("Debugging")]
        public Color historyColor = Color.white;

        [ServerCallback]
        protected virtual void Update()
        {
            if (NetworkTime.localTime >= lastCaptureTime + lagCompensationSettings.captureInterval)
            {
                lastCaptureTime = NetworkTime.localTime;
                Capture();
            }
        }

        [ServerCallback]
        protected virtual void Capture()
        {
            Capture3D capture = new Capture3D(
                NetworkTime.localTime,
                trackedCollider.bounds.center,
                trackedCollider.bounds.size
            );

            LagCompensation.Insert(history, lagCompensationSettings.historyLimit, NetworkTime.localTime, capture);
        }

        protected virtual void OnDrawGizmos()
        {
            Gizmos.color = historyColor;
            LagCompensation.DrawGizmos(history);
        }

        [ServerCallback]
        public virtual bool Sample(NetworkConnectionToClient viewer, out Capture3D sample)
        {
            double estimatedTime = LagCompensation.EstimateTime(NetworkTime.localTime, viewer.rtt, NetworkClient.bufferTime);

            if (LagCompensation.Sample(history, estimatedTime, lagCompensationSettings.captureInterval, out Capture3D resultBefore, out Capture3D resultAfter, out double t))
            {
                sample = Capture3D.Interpolate(resultBefore, resultAfter, t);
                return true;
            }
            else Debug.Log($"CmdClicked: history doesn't contain {estimatedTime:F3}");

            sample = default;
            return false;
        }

        [ServerCallback]
        public virtual bool BoundsCheck(
            NetworkConnectionToClient viewer,
            Vector3 hitPoint,
            float toleranceDistance,
            out float distance,
            out Vector3 nearest)
        {
            if (Sample(viewer, out Capture3D capture))
            {
                Bounds bounds = new Bounds(capture.position, capture.size);
                nearest = bounds.ClosestPoint(hitPoint);
                distance = Vector3.Distance(nearest, hitPoint);
                return distance <= toleranceDistance;
            }
            nearest = hitPoint;
            distance = 0;
            return false;
        }

        [ServerCallback]
        public virtual bool RaycastCheck(
            NetworkConnectionToClient viewer,
            Vector3 originPoint,
            Vector3 hitPoint,
            float tolerancePercent,
            int layerMask,
            out RaycastHit hit)
        {
            if (Sample(viewer, out Capture3D capture))
            {
                GameObject temp = new GameObject("LagCompensatorTest");
                temp.transform.position = capture.position;
                BoxCollider tempCollider = temp.AddComponent<BoxCollider>();
                tempCollider.size = capture.size * (1 + tolerancePercent);

                Vector3 direction = hitPoint - originPoint;
                float maxDistance = direction.magnitude * 2;
                bool result = Physics.Raycast(originPoint, direction, out hit, maxDistance, layerMask);

                Destroy(temp);
                return result;
            }

            hit = default;
            return false;
        }
    }
}
