using System;
using System.Collections.Generic;
using UnityEngine;

namespace Mirror
{
    public enum CoordinateSpace { Local, World }
    public enum UpdateMethod { Update, FixedUpdate, LateUpdate }

    public abstract class NetworkTransformBase : NetworkBehaviour
    {
        internal TransformSnapshot? pendingSnapshot;

        [Header("Target")]
        [Tooltip("The Transform component to sync. May be on on this GameObject, or on a child.")]
        public Transform target;

        [Header("Base Settings")]
        [Tooltip("Select which Update method to use.\nSelect FixedUpdate for non-kinematic rigidbodies.")]
        public UpdateMethod updateMethod = UpdateMethod.Update;

        protected bool IsClientWithAuthority => isClient && authority;

        public readonly SortedList<double, TransformSnapshot> clientSnapshots = new SortedList<double, TransformSnapshot>(16);
        public readonly SortedList<double, TransformSnapshot> serverSnapshots = new SortedList<double, TransformSnapshot>(16);

        [Header("Selective Sync\nDon't change these at Runtime")]
        public bool syncPosition = true;
        public bool syncRotation = true;
        public bool syncScale = false;

        [Header("Bandwidth Savings")]
        [Tooltip("When true, changes are not sent unless greater than sensitivity values below.")]
        public bool onlySyncOnChange = true;
        [Tooltip("Apply smallest-three quaternion compression. This is lossy, you can disable it if the small rotation inaccuracies are noticeable in your project.")]
        public bool compressRotation = true;

        [Header("Interpolation")]
        [Tooltip("Set to false to have a snap-like effect on position movement.")]
        public bool interpolatePosition = true;
        [Tooltip("Set to false to have a snap-like effect on rotations.")]
        public bool interpolateRotation = true;
        [Tooltip("Set to false to remove scale smoothing. Example use-case: Instant flipping of sprites that use -X and +X for direction.")]
        public bool interpolateScale = true;

        [Header("Coordinate Space")]
        [Tooltip("Local by default. World may be better when changing hierarchy, or non-NetworkTransforms root position/rotation/scale values.")]
        public CoordinateSpace coordinateSpace = CoordinateSpace.Local;

        public uint sendIntervalMultiplier
        {
            get
            {
                if (syncInterval > 0)
                {
                    float multiples = syncInterval / NetworkServer.sendInterval;

                    return multiples > 1 ? (uint)Mathf.RoundToInt(multiples) : 1;
                }

                return 1;
            }
        }

        [Header("Timeline Offset")]
        [Tooltip("Add a small timeline offset to account for decoupled arrival of NetworkTime and NetworkTransform snapshots.\nfixes: https://github.com/MirrorNetworking/Mirror/issues/3427")]
        public bool timelineOffset = true;

        protected double timeStampAdjustment => NetworkServer.sendInterval * (sendIntervalMultiplier - 1);
        protected double offset => timelineOffset ? NetworkServer.sendInterval * sendIntervalMultiplier : 0;

        public Vector3 velocity { get; private set; }
        public Vector3 angularVelocity { get; private set; }

        [Header("Debug")]
        public bool showGizmos;
        public bool showOverlay;
        public Color overlayColor = new Color(0, 0, 0, 0.5f);

        protected override void OnValidate()
        {
            if (Application.isPlaying) return;

            base.OnValidate();

            Configure();
        }

        internal override bool showSyncMethod() => false;

        protected virtual void Configure()
        {
            if (target == null) target = transform;

            if (coordinateSpace == CoordinateSpace.World) syncScale = false;
        }

        protected virtual void Awake()
        {
            Configure();
        }

        protected virtual Vector3 GetPosition() =>
            coordinateSpace == CoordinateSpace.Local ? target.localPosition : target.position;

        protected virtual Quaternion GetRotation() =>
            coordinateSpace == CoordinateSpace.Local ? target.localRotation : target.rotation;

        protected virtual Vector3 GetScale() =>
            coordinateSpace == CoordinateSpace.Local ? target.localScale : target.lossyScale;

        protected virtual void SetPosition(Vector3 position)
        {
            if (coordinateSpace == CoordinateSpace.Local)
                target.localPosition = position;
            else
                target.position = position;
        }

        protected virtual void SetRotation(Quaternion rotation)
        {
            if (coordinateSpace == CoordinateSpace.Local)
                target.localRotation = rotation;
            else
                target.rotation = rotation;
        }

        protected virtual void SetScale(Vector3 scale)
        {
            if (coordinateSpace == CoordinateSpace.Local)
                target.localScale = scale;
        }

        protected virtual TransformSnapshot Construct()
        {
            return new TransformSnapshot(
                NetworkTime.localTime,
                0,
                GetPosition(),
                GetRotation(),
                GetScale()
            );
        }

        protected void AddSnapshot(SortedList<double, TransformSnapshot> snapshots, double timeStamp, Vector3? position, Quaternion? rotation, Vector3? scale)
        {
            if (!position.HasValue) position = snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].position : GetPosition();
            if (!rotation.HasValue) rotation = snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].rotation : GetRotation();
            if (!scale.HasValue) scale = snapshots.Count > 0 ? snapshots.Values[snapshots.Count - 1].scale : GetScale();

            SnapshotInterpolation.InsertIfNotExists(
                snapshots,
                NetworkClient.snapshotSettings.bufferLimit,
                new TransformSnapshot(
                    timeStamp,
                    NetworkTime.localTime,
                    position.Value,
                    rotation.Value,
                    scale.Value
                )
            );
        }

        protected virtual void Apply(TransformSnapshot interpolated, TransformSnapshot endGoal)
        {
            if (!isOwned && Time.deltaTime > 0)
            {
                velocity = (transform.localPosition - interpolated.position) / Time.deltaTime;
                angularVelocity = (transform.localRotation.eulerAngles - interpolated.rotation.eulerAngles) / Time.deltaTime;
            }

            if (syncPosition) SetPosition(interpolatePosition ? interpolated.position : endGoal.position);
            if (syncRotation) SetRotation(interpolateRotation ? interpolated.rotation : endGoal.rotation);
            if (syncScale) SetScale(interpolateScale ? interpolated.scale : endGoal.scale);
        }

        [Command]
        public void CmdTeleport(Vector3 destination)
        {
            if (syncDirection != SyncDirection.ClientToServer) return;

            OnTeleport(destination);

            RpcTeleport(destination);
        }

        [Command]
        public void CmdTeleport(Vector3 destination, Quaternion rotation)
        {
            if (syncDirection != SyncDirection.ClientToServer) return;

            OnTeleport(destination, rotation);

            RpcTeleport(destination, rotation);
        }

        [ClientRpc]
        public void RpcTeleport(Vector3 destination)
        {
            OnTeleport(destination);
        }

        [ClientRpc]
        public void RpcTeleport(Vector3 destination, Quaternion rotation)
        {
            OnTeleport(destination, rotation);
        }

        [Server]
        public void ServerTeleport(Vector3 destination, Quaternion rotation)
        {
            OnTeleport(destination, rotation);
            RpcTeleport(destination, rotation);
        }

        [ClientRpc]
        void RpcResetState()
        {
            ResetState();
        }

        protected virtual void OnTeleport(Vector3 destination)
        {
            target.position = destination;

            ResetState();
        }

        protected virtual void OnTeleport(Vector3 destination, Quaternion rotation)
        {
            target.position = destination;
            target.rotation = rotation;

            ResetState();
        }

        public virtual void ResetState()
        {
            serverSnapshots.Clear();
            clientSnapshots.Clear();

            Physics.SyncTransforms();
        }

        public virtual void Reset()
        {
            ResetState();
            syncDirection = SyncDirection.ClientToServer;

            syncInterval = 0.05f;
        }

        protected virtual void OnEnable()
        {
            ResetState();

            if (NetworkServer.active)
                NetworkIdentity.clientAuthorityCallback += OnClientAuthorityChanged;
        }

        protected virtual void OnDisable()
        {
            ResetState();

            if (NetworkServer.active)
                NetworkIdentity.clientAuthorityCallback -= OnClientAuthorityChanged;
        }

        [ServerCallback]
        void OnClientAuthorityChanged(NetworkConnectionToClient conn, NetworkIdentity identity, bool authorityState)
        {
            if (identity != netIdentity) return;

            if (syncDirection == SyncDirection.ClientToServer)
            {
                ResetState();
                RpcResetState();
            }
        }

#if UNITY_EDITOR || (!UNITY_SERVER && DEBUG)
        protected virtual void OnGUI()
        {
            if (!showOverlay) return;
            if (!Camera.main) return;

            if (!Debug.isDebugBuild) return;

            Vector3 point = Camera.main.WorldToScreenPoint(target.position);

            if (point.z >= 0 && Utils.IsPointInScreen(point))
            {
                GUI.color = overlayColor;
                GUILayout.BeginArea(new Rect(point.x, Screen.height - point.y, 200, 100));

                GUILayout.Label($"Server Buffer:{serverSnapshots.Count}");
                GUILayout.Label($"Client Buffer:{clientSnapshots.Count}");

                GUILayout.EndArea();
                GUI.color = Color.white;
            }
        }

        protected virtual void DrawGizmos(SortedList<double, TransformSnapshot> buffer)
        {
            if (buffer.Count < 2) return;

            double threshold = NetworkTime.localTime - NetworkClient.bufferTime;
            Color oldEnoughColor = new Color(0, 1, 0, 0.5f);
            Color notOldEnoughColor = new Color(0.5f, 0.5f, 0.5f, 0.3f);

            for (int i = 0; i < buffer.Count; ++i)
            {
                TransformSnapshot entry = buffer.Values[i];
                bool oldEnough = entry.localTime <= threshold;
                Gizmos.color = oldEnough ? oldEnoughColor : notOldEnoughColor;
                Gizmos.DrawWireCube(entry.position, Vector3.one);
            }

            Gizmos.color = Color.green;
            Gizmos.DrawLine(buffer.Values[0].position, target.position);
            Gizmos.color = Color.white;
            Gizmos.DrawLine(target.position, buffer.Values[1].position);
        }

        protected virtual void OnDrawGizmos()
        {
            if (!Application.isPlaying) return;
            if (!showGizmos) return;

            if (isServer) DrawGizmos(serverSnapshots);
            if (isClient) DrawGizmos(clientSnapshots);
        }
#endif
    }
}
