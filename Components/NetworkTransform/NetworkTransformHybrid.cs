using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Mirror
{
    [AddComponentMenu("Network/Network Transform (Hybrid)")]
    public class NetworkTransformHybrid : NetworkTransformBase
    {
        [Header("Additional Settings")]
        [Tooltip("If we only sync on change, then we need to correct old snapshots if more time than sendInterval * multiplier has elapsed.\n\nOtherwise the first move will always start interpolating from the last move sequence's time, which will make it stutter when starting every time.")]
        public float onlySyncOnChangeCorrectionMultiplier = 2;

        [Header("Rotation")]
        [Tooltip("Sensitivity of changes needed before an updated state is sent over the network")]
        public float rotationSensitivity = 0.01f;

        [Header("Precision")]
        [Tooltip("Position is rounded in order to drastically minimize bandwidth.\n\nFor example, a precision of 0.01 rounds to a centimeter. In other words, sub-centimeter movements aren't synced until they eventually exceeded an actual centimeter.\n\nDepending on how important the object is, a precision of 0.01-0.10 (1-10 cm) is recommended.\n\nFor example, even a 1cm precision combined with delta compression cuts the Benchmark demo's bandwidth in half, compared to sending every tiny change.")]
        [Range(0.00_01f, 1f)]
        public float positionPrecision = 0.01f;

        [Tooltip("Rotation is rounded in degrees in order to drastically minimize bandwidth.\n\nFor example, a precision of 0.001 rounds to a millidegree. In other words, sub-millidegree movements aren't synced until they eventually exceeded an actual millidegree.\n\nDepending on how important the object is, a precision of 0.001-0.01 (1-10 millidegrees) is recommended.\n\nFor example, even a 1 millidegree precision combined with delta compression cuts the Benchmark demo's bandwidth in half, compared to sending every tiny change.")]
        [Range(0.00_01f, 1f)]
        public float rotationPrecision = 0.001f;

        [Tooltip("Scale is rounded in order to drastically minimize bandwidth.\n\nFor example, a precision of 0.01 rounds the multiplier to 1/100th. In other words, sub-1/100th scale changes aren't synced until they eventually exceeded an actual 1/100th change.\n\nDepending on how important the object is, a precision of 0.01-0.1 (1-10 hundredths) is recommended.\n\nFor example, even a 1/100th precision combined with delta compression cuts the Benchmark demo's bandwidth in half, compared to sending every tiny change.")]
        [Range(0.00_01f, 1f)]
        public float scalePrecision = 0.01f;

        [Header("Debug")]
        public bool debugDraw = false;

        protected Vector3Long lastSerializedPosition = Vector3Long.zero;
        protected Vector3Long lastDeserializedPosition = Vector3Long.zero;

        protected Vector4Long lastSerializedRotation = Vector4Long.zero;
        protected Vector4Long lastDeserializedRotation = Vector4Long.zero;

        protected Vector3Long lastSerializedScale = Vector3Long.zero;
        protected Vector3Long lastDeserializedScale = Vector3Long.zero;

        protected TransformSnapshot last;

        protected override void Configure()
        {
            base.Configure();

            ResetState();

            syncMethod = SyncMethod.Hybrid;
        }

        protected virtual void Update()
        {
            if (updateMethod == UpdateMethod.Update)
                DoUpdate();
        }

        protected virtual void FixedUpdate()
        {
            if (updateMethod == UpdateMethod.FixedUpdate)
                DoUpdate();

            if (pendingSnapshot.HasValue && !IsClientWithAuthority)
            {
                Apply(pendingSnapshot.Value, pendingSnapshot.Value);
                pendingSnapshot = null;
            }
        }

        protected virtual void LateUpdate()
        {
            if (updateMethod == UpdateMethod.LateUpdate)
                DoUpdate();

            if (isServer || (IsClientWithAuthority && NetworkClient.ready))
            {
                if (!onlySyncOnChange || Changed(Construct()))
                    SetDirty();
            }
        }

        void DoUpdate()
        {
            if (isServer) UpdateServer();
            else if (isClient) UpdateClient();
        }

        protected virtual void UpdateServer()
        {
            if (syncDirection == SyncDirection.ClientToServer &&
                connectionToClient != null &&
                !isOwned)
            {
                if (serverSnapshots.Count > 0)
                {
                    SnapshotInterpolation.StepInterpolation(
                        serverSnapshots,
                        connectionToClient.remoteTimeline,
                        out TransformSnapshot from,
                        out TransformSnapshot to,
                        out double t);

                    TransformSnapshot computed = TransformSnapshot.Interpolate(from, to, t);

                    if (updateMethod == UpdateMethod.FixedUpdate)
                        pendingSnapshot = computed;
                    else
                        Apply(computed, to);
                }
            }
        }

        protected virtual void UpdateClient()
        {
            if (!IsClientWithAuthority)
            {
                if (clientSnapshots.Count > 0)
                {
                    SnapshotInterpolation.StepInterpolation(
                        clientSnapshots,
                        NetworkTime.unscaledTime,
                        out TransformSnapshot from,
                        out TransformSnapshot to,
                        out double t);

                    TransformSnapshot computed = TransformSnapshot.Interpolate(from, to, t);

                    if (updateMethod == UpdateMethod.FixedUpdate)
                        pendingSnapshot = computed;
                    else
                        Apply(computed, to);

                    if (debugDraw)
                    {
                        Debug.DrawLine(from.position, to.position, Color.white, 10f);
                        Debug.DrawLine(computed.position, computed.position + Vector3.up, Color.white, 10f);
                    }
                }
            }
        }

        protected virtual bool Changed(TransformSnapshot current) =>
            QuantizedChanged(last.position, current.position, positionPrecision) ||
            Quaternion.Angle(last.rotation, current.rotation) > rotationSensitivity ||
            QuantizedChanged(last.scale, current.scale, scalePrecision);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected bool QuantizedChanged(Vector3 u, Vector3 v, float precision)
        {
            Compression.ScaleToLong(u, precision, out Vector3Long uQuantized);
            Compression.ScaleToLong(v, precision, out Vector3Long vQuantized);
            return uQuantized != vQuantized;
        }

        public override void OnSerialize(NetworkWriter writer, bool initialState)
        {
            TransformSnapshot snapshot = Construct();

            if (initialState)
            {
                int startPosition = writer.Position;


                if (syncPosition) writer.WriteVector3(snapshot.position);
                if (syncRotation) writer.WriteQuaternion(snapshot.rotation);
                if (syncScale) writer.WriteVector3(snapshot.scale);

                if (syncPosition) Compression.ScaleToLong(snapshot.position, positionPrecision, out lastSerializedPosition);
                if (syncRotation && !compressRotation) Compression.ScaleToLong(snapshot.rotation, rotationPrecision, out lastSerializedRotation);
                if (syncScale) Compression.ScaleToLong(snapshot.scale, scalePrecision, out lastSerializedScale);

                last = snapshot;
            }
            else
            {
                int startPosition = writer.Position;

                if (syncPosition)
                {
                    Compression.ScaleToLong(snapshot.position, positionPrecision, out Vector3Long quantized);
                    DeltaCompression.Compress(writer, lastSerializedPosition, quantized);
                }
                if (syncRotation)
                {
                    if (compressRotation)
                    {
                        writer.WriteUInt(Compression.CompressQuaternion(snapshot.rotation));
                    }
                    else
                    {
                        Compression.ScaleToLong(snapshot.rotation, rotationPrecision, out Vector4Long quantized);
                        DeltaCompression.Compress(writer, lastSerializedRotation, quantized);
                    }
                }
                if (syncScale)
                {
                    Compression.ScaleToLong(snapshot.scale, scalePrecision, out Vector3Long quantized);
                    DeltaCompression.Compress(writer, lastSerializedScale, quantized);
                }
            }
        }

        public override void OnDeserialize(NetworkReader reader, bool initialState)
        {
            Vector3? position = null;
            Quaternion? rotation = null;
            Vector3? scale = null;

            if (initialState)
            {
                if (syncPosition)
                {
                    position = reader.ReadVector3();

                    if (debugDraw) Debug.DrawLine(position.Value, position.Value + Vector3.up , Color.green, 10.0f);
                }
                if (syncRotation) rotation = reader.ReadQuaternion();
                if (syncScale) scale = reader.ReadVector3();

                if (syncPosition) Compression.ScaleToLong(position.Value, positionPrecision, out lastDeserializedPosition);
                if (syncRotation && !compressRotation) Compression.ScaleToLong(rotation.Value, rotationPrecision, out lastDeserializedRotation);
                if (syncScale) Compression.ScaleToLong(scale.Value, scalePrecision, out lastDeserializedScale);

                if (isServer) OnClientToServerSync(position, rotation, scale);
                else if (isClient) OnServerToClientSync(position, rotation, scale);
            }
            else
            {
                if (syncPosition)
                {
                    Vector3Long quantized = DeltaCompression.Decompress(reader, lastDeserializedPosition);
                    position = Compression.ScaleToFloat(quantized, positionPrecision);

                    if (debugDraw) Debug.DrawLine(position.Value, position.Value + Vector3.up , Color.yellow, 10.0f);
                }
                if (syncRotation)
                {
                    if (compressRotation)
                    {
                        rotation = Compression.DecompressQuaternion(reader.ReadUInt());
                    }
                    else
                    {
                        Vector4Long quantized = DeltaCompression.Decompress(reader, lastDeserializedRotation);
                        rotation = Compression.ScaleToFloat(quantized, rotationPrecision);
                    }
                }
                if (syncScale)
                {
                    Vector3Long quantized = DeltaCompression.Decompress(reader, lastDeserializedScale);
                    scale = Compression.ScaleToFloat(quantized, scalePrecision);
                }

                if (isServer) OnClientToServerSync(position, rotation, scale);
                else if (isClient) OnServerToClientSync(position, rotation, scale);
            }
        }

        protected virtual void OnClientToServerSync(Vector3? position, Quaternion? rotation, Vector3? scale)
        {
            if (syncDirection != SyncDirection.ClientToServer) return;

            if (serverSnapshots.Count >= connectionToClient.snapshotBufferSizeLimit) return;

            if (onlySyncOnChange &&
                NeedsCorrection(serverSnapshots, connectionToClient.remoteTimeStamp, NetworkServer.sendInterval * sendIntervalMultiplier, onlySyncOnChangeCorrectionMultiplier))
            {
                RewriteHistory(
                    serverSnapshots,
                    connectionToClient.remoteTimeStamp,
                    NetworkTime.localTime,
                    NetworkServer.sendInterval * sendIntervalMultiplier,
                    GetPosition(),
                    GetRotation(),
                    GetScale());
            }

            AddSnapshot(serverSnapshots, connectionToClient.remoteTimeStamp + timeStampAdjustment + offset, position, rotation, scale);
        }

        protected virtual void OnServerToClientSync(Vector3? position, Quaternion? rotation, Vector3? scale)
        {
            if (IsClientWithAuthority) return;

            if (onlySyncOnChange &&
                NeedsCorrection(clientSnapshots, NetworkClient.connection.remoteTimeStamp, NetworkClient.sendInterval * sendIntervalMultiplier, onlySyncOnChangeCorrectionMultiplier))
            {
                RewriteHistory(
                    clientSnapshots,
                    NetworkClient.connection.remoteTimeStamp,
                    NetworkTime.localTime,
                    NetworkClient.sendInterval * sendIntervalMultiplier,
                    GetPosition(),
                    GetRotation(),
                    GetScale());
            }

            AddSnapshot(clientSnapshots, NetworkClient.connection.remoteTimeStamp + timeStampAdjustment + offset, position, rotation, scale);
        }

        static bool NeedsCorrection(
            SortedList<double, TransformSnapshot> snapshots,
            double remoteTimestamp,
            double bufferTime,
            double toleranceMultiplier) =>
                snapshots.Count == 1 &&
                remoteTimestamp - snapshots.Keys[0] >= bufferTime * toleranceMultiplier;

        static void RewriteHistory(
            SortedList<double, TransformSnapshot> snapshots,
            double remoteTimeStamp,
            double localTime,
            double sendInterval,
            Vector3 position,
            Quaternion rotation,
            Vector3 scale)
        {
            snapshots.Clear();

            SnapshotInterpolation.InsertIfNotExists(
                snapshots,
                NetworkClient.snapshotSettings.bufferLimit,
                new TransformSnapshot(
                    remoteTimeStamp - sendInterval,
                    localTime - sendInterval,
                    position,
                    rotation,
                    scale
                )
            );
        }

        protected override void OnTeleport(Vector3 destination)
        {
            target.position = destination;

            base.ResetState();
        }

        public override void ResetState()
        {
            base.ResetState();

            last = new TransformSnapshot(
                0, 0,
                GetPosition(),
                GetRotation(),
                GetScale()
            );

            if (syncPosition) Compression.ScaleToLong(GetPosition(), positionPrecision, out lastSerializedPosition);
            if (syncRotation && !compressRotation) Compression.ScaleToLong(GetRotation(), rotationPrecision, out lastSerializedRotation);
            if (syncScale) Compression.ScaleToLong(GetScale(), scalePrecision, out lastSerializedScale);

            lastDeserializedPosition = lastSerializedPosition;
            lastDeserializedRotation = lastSerializedRotation;
            lastDeserializedScale = lastSerializedScale;
        }
    }
}
