using System.Collections.Generic;
using UnityEngine;

namespace Mirror
{
    [AddComponentMenu("Network/Network Transform (Unreliable)")]
    public class NetworkTransformUnreliable : NetworkTransformBase
    {
        uint sendIntervalCounter = 0;
        double lastSendIntervalTime = double.MinValue;

        [Header("Additional Settings")]
        [Tooltip("How much time, as a multiple of send interval, has passed before clearing buffers.\nA larger buffer means more delay, but results in smoother movement.\nExample: 1 for faster responses minimal smoothing, 5 covers bad pings but has noticable delay, 3 is recommended for balanced results.")]
        public float bufferResetMultiplier = 3;

        [Header("Sensitivity"), Tooltip("Sensitivity of changes needed before an updated state is sent over the network")]
        public float positionSensitivity = 0.01f;
        public float rotationSensitivity = 0.01f;
        public float scaleSensitivity = 0.01f;

        protected TransformSnapshot lastSnapshot;
        protected Changed cachedChangedComparison;
        protected bool hasSentUnchangedPosition;

        protected override void Configure()
        {
            base.Configure();

            syncMethod = SyncMethod.Reliable;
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

            if (pendingSnapshot.HasValue)
            {
                Apply(pendingSnapshot.Value, pendingSnapshot.Value);
                pendingSnapshot = null;
            }
        }

        protected virtual void LateUpdate()
        {
            if (updateMethod == UpdateMethod.LateUpdate)
                DoUpdate();

            if (isServer) UpdateServerBroadcast();
            else if (isClient && IsClientWithAuthority) UpdateClientBroadcast();
        }

        void DoUpdate()
        {
            if (isServer) UpdateServerInterpolation();
            else if (isClient && !IsClientWithAuthority) UpdateClientInterpolation();
        }

        protected virtual void CheckLastSendTime()
        {
            if (sendIntervalCounter >= sendIntervalMultiplier)
                sendIntervalCounter = 0;

            if (AccurateInterval.Elapsed(NetworkTime.localTime, NetworkServer.sendInterval, ref lastSendIntervalTime))
                sendIntervalCounter++;
        }

        void UpdateServerBroadcast()
        {
            CheckLastSendTime();

            if (sendIntervalCounter == sendIntervalMultiplier &&
                (syncDirection == SyncDirection.ServerToClient || IsClientWithAuthority))
            {
                TransformSnapshot snapshot = Construct();

                cachedChangedComparison = CompareChangedSnapshots(snapshot);

                if ((cachedChangedComparison == Changed.None || cachedChangedComparison == Changed.CompressRot) && hasSentUnchangedPosition && onlySyncOnChange) { return; }

                SyncData syncData = new SyncData(cachedChangedComparison, snapshot);

                RpcServerToClientSync(syncData);

                if (cachedChangedComparison == Changed.None || cachedChangedComparison == Changed.CompressRot)
                {
                    hasSentUnchangedPosition = true;
                }
                else
                {
                    hasSentUnchangedPosition = false;
                    UpdateLastSentSnapshot(cachedChangedComparison, snapshot);
                }
            }
        }

        void UpdateServerInterpolation()
        {
            if (syncDirection == SyncDirection.ClientToServer &&
                connectionToClient != null &&
                !isOwned)
            {
                if (serverSnapshots.Count == 0) return;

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

        void UpdateClientBroadcast()
        {
            if (!NetworkClient.ready) return;

            CheckLastSendTime();
            if (sendIntervalCounter == sendIntervalMultiplier)
            {
                TransformSnapshot snapshot = Construct();

                cachedChangedComparison = CompareChangedSnapshots(snapshot);

                if ((cachedChangedComparison == Changed.None || cachedChangedComparison == Changed.CompressRot) && hasSentUnchangedPosition && onlySyncOnChange) { return; }

                SyncData syncData = new SyncData(cachedChangedComparison, snapshot);

                CmdClientToServerSync(syncData);

                if (cachedChangedComparison == Changed.None || cachedChangedComparison == Changed.CompressRot)
                {
                    hasSentUnchangedPosition = true;
                }
                else
                {
                    hasSentUnchangedPosition = false;
                    UpdateLastSentSnapshot(cachedChangedComparison, snapshot);
                }
            }
        }

        void UpdateClientInterpolation()
        {
            if (clientSnapshots.Count == 0) return;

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
        }

        public override void OnSerialize(NetworkWriter writer, bool initialState)
        {
            if (initialState)
            {
                if (syncPosition) writer.WriteVector3(GetPosition());
                if (syncRotation) writer.WriteQuaternion(GetRotation());
                if (syncScale) writer.WriteVector3(GetScale());
            }
        }

        public override void OnDeserialize(NetworkReader reader, bool initialState)
        {
            if (initialState)
            {
                if (syncPosition) SetPosition(reader.ReadVector3());
                if (syncRotation) SetRotation(reader.ReadQuaternion());
                if (syncScale) SetScale(reader.ReadVector3());
            }
        }

        protected virtual void UpdateLastSentSnapshot(Changed change, TransformSnapshot currentSnapshot)
        {
            if (change == Changed.None || change == Changed.CompressRot) return;

            if ((change & Changed.PosX) > 0) lastSnapshot.position.x = currentSnapshot.position.x;
            if ((change & Changed.PosY) > 0) lastSnapshot.position.y = currentSnapshot.position.y;
            if ((change & Changed.PosZ) > 0) lastSnapshot.position.z = currentSnapshot.position.z;

            if (compressRotation)
            {
                if ((change & Changed.Rot) > 0) lastSnapshot.rotation = currentSnapshot.rotation;
            }
            else
            {
                Vector3 newRotation;
                newRotation.x = (change & Changed.RotX) > 0 ? currentSnapshot.rotation.eulerAngles.x : lastSnapshot.rotation.eulerAngles.x;
                newRotation.y = (change & Changed.RotY) > 0 ? currentSnapshot.rotation.eulerAngles.y : lastSnapshot.rotation.eulerAngles.y;
                newRotation.z = (change & Changed.RotZ) > 0 ? currentSnapshot.rotation.eulerAngles.z : lastSnapshot.rotation.eulerAngles.z;

                lastSnapshot.rotation = Quaternion.Euler(newRotation);
            }

            if ((change & Changed.Scale) > 0) lastSnapshot.scale = currentSnapshot.scale;
        }

        protected virtual Changed CompareChangedSnapshots(TransformSnapshot currentSnapshot)
        {
            Changed change = Changed.None;

            if (syncPosition)
            {
                bool positionChanged = Vector3.SqrMagnitude(lastSnapshot.position - currentSnapshot.position) > positionSensitivity * positionSensitivity;
                if (positionChanged)
                {
                    if (Mathf.Abs(lastSnapshot.position.x - currentSnapshot.position.x) > positionSensitivity) change |= Changed.PosX;
                    if (Mathf.Abs(lastSnapshot.position.y - currentSnapshot.position.y) > positionSensitivity) change |= Changed.PosY;
                    if (Mathf.Abs(lastSnapshot.position.z - currentSnapshot.position.z) > positionSensitivity) change |= Changed.PosZ;
                }
            }

            if (syncRotation)
            {
                if (compressRotation)
                {
                    bool rotationChanged = Quaternion.Angle(lastSnapshot.rotation, currentSnapshot.rotation) > rotationSensitivity;
                    if (rotationChanged)
                    {
                        change |= Changed.CompressRot;
                        change |= Changed.Rot;
                    }
                    else
                    {
                        change |= Changed.CompressRot;
                    }
                }
                else
                {
                    if (Mathf.Abs(lastSnapshot.rotation.eulerAngles.x - currentSnapshot.rotation.eulerAngles.x) > rotationSensitivity) change |= Changed.RotX;
                    if (Mathf.Abs(lastSnapshot.rotation.eulerAngles.y - currentSnapshot.rotation.eulerAngles.y) > rotationSensitivity) change |= Changed.RotY;
                    if (Mathf.Abs(lastSnapshot.rotation.eulerAngles.z - currentSnapshot.rotation.eulerAngles.z) > rotationSensitivity) change |= Changed.RotZ;
                }
            }

            if (syncScale)
            {
                if (Vector3.SqrMagnitude(lastSnapshot.scale - currentSnapshot.scale) > scaleSensitivity * scaleSensitivity) change |= Changed.Scale;
            }

            return change;
        }

        [Command(channel = Channels.Unreliable)]
        void CmdClientToServerSync(SyncData syncData)
        {
            OnClientToServerSync(syncData);
            if (syncDirection == SyncDirection.ClientToServer)
                RpcServerToClientSync(syncData);
        }

        protected virtual void OnClientToServerSync(SyncData syncData)
        {
            if (syncDirection != SyncDirection.ClientToServer) return;

            if (serverSnapshots.Count >= connectionToClient.snapshotBufferSizeLimit) return;

            double timestamp = connectionToClient.remoteTimeStamp;

            if (onlySyncOnChange)
            {
                double timeIntervalCheck = bufferResetMultiplier * sendIntervalMultiplier * NetworkClient.sendInterval;

                if (serverSnapshots.Count > 0 && serverSnapshots.Values[serverSnapshots.Count - 1].remoteTime + timeIntervalCheck < timestamp)
                    ResetState();
            }

            UpdateSyncData(ref syncData, serverSnapshots);

            AddSnapshot(serverSnapshots, connectionToClient.remoteTimeStamp + timeStampAdjustment + offset, syncData.position, syncData.quatRotation, syncData.scale);
        }

        [ClientRpc(channel = Channels.Unreliable)]
        void RpcServerToClientSync(SyncData syncData) =>
            OnServerToClientSync(syncData);

        protected virtual void OnServerToClientSync(SyncData syncData)
        {
            if (isServer) return;

            if (IsClientWithAuthority) return;

            double timestamp = NetworkClient.connection.remoteTimeStamp;

            if (onlySyncOnChange)
            {
                double timeIntervalCheck = bufferResetMultiplier * sendIntervalMultiplier * NetworkServer.sendInterval;

                if (clientSnapshots.Count > 0 && clientSnapshots.Values[clientSnapshots.Count - 1].remoteTime + timeIntervalCheck < timestamp)
                    ResetState();
            }

            UpdateSyncData(ref syncData, clientSnapshots);

            AddSnapshot(clientSnapshots, NetworkClient.connection.remoteTimeStamp + timeStampAdjustment + offset, syncData.position, syncData.quatRotation, syncData.scale);
        }

        protected virtual void UpdateSyncData(ref SyncData syncData, SortedList<double, TransformSnapshot> snapshots)
        {
            if (syncData.changedDataByte == Changed.None || syncData.changedDataByte == Changed.CompressRot)
            {
                syncData.position = snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].position : GetPosition();
                syncData.quatRotation = snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].rotation : GetRotation();
                syncData.scale = snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].scale : GetScale();
            }
            else
            {
                syncData.position.x = (syncData.changedDataByte & Changed.PosX) > 0 ? syncData.position.x : (snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].position.x : GetPosition().x);
                syncData.position.y = (syncData.changedDataByte & Changed.PosY) > 0 ? syncData.position.y : (snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].position.y : GetPosition().y);
                syncData.position.z = (syncData.changedDataByte & Changed.PosZ) > 0 ? syncData.position.z : (snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].position.z : GetPosition().z);

                if ((syncData.changedDataByte & Changed.CompressRot) == 0)
                {
                    syncData.vecRotation.x = (syncData.changedDataByte & Changed.RotX) > 0 ? syncData.vecRotation.x : (snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].rotation.eulerAngles.x : GetRotation().eulerAngles.x);
                    syncData.vecRotation.y = (syncData.changedDataByte & Changed.RotY) > 0 ? syncData.vecRotation.y : (snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].rotation.eulerAngles.y : GetRotation().eulerAngles.y); ;
                    syncData.vecRotation.z = (syncData.changedDataByte & Changed.RotZ) > 0 ? syncData.vecRotation.z : (snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].rotation.eulerAngles.z : GetRotation().eulerAngles.z);

                    syncData.quatRotation = Quaternion.Euler(syncData.vecRotation);
                }
                else
                {
                    syncData.quatRotation = (syncData.changedDataByte & Changed.Rot) > 0 ? syncData.quatRotation : (snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].rotation : GetRotation());
                }

                syncData.scale = (syncData.changedDataByte & Changed.Scale) > 0 ? syncData.scale : (snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].scale : GetScale());
            }
        }

        protected virtual void DeconstructSyncData(System.ArraySegment<byte> receivedPayload, out byte? changedFlagData, out Vector3? position, out Quaternion? rotation, out Vector3? scale)
        {
            using (NetworkReaderPooled reader = NetworkReaderPool.Get(receivedPayload))
            {
                SyncData syncData = reader.Read<SyncData>();
                changedFlagData = (byte)syncData.changedDataByte;
                position = syncData.position;
                rotation = syncData.quatRotation;
                scale = syncData.scale;
            }
        }

        public override void ResetState()
        {
            base.ResetState();

            lastSnapshot = default;
        }
    }
}
