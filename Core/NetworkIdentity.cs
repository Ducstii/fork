using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Mirror.RemoteCalls;
using UnityEngine;
using UnityEngine.Serialization;

#if UNITY_EDITOR
using UnityEditor;

#if UNITY_2021_2_OR_NEWER
using UnityEditor.SceneManagement;
#else
using UnityEditor.Experimental.SceneManagement;
#endif
#endif

namespace Mirror
{
    public enum Visibility { Default, ForceHidden, ForceShown }

    public struct NetworkIdentitySerialization
    {
        public int tick;

        public NetworkWriter ownerWriterReliable;
        public NetworkWriter observersWriterReliable;

        public NetworkWriter ownerWriterUnreliableBaseline;
        public NetworkWriter observersWriterUnreliableBaseline;

        public NetworkWriter ownerWriterUnreliableDelta;
        public NetworkWriter observersWriterUnreliableDelta;

        public void ResetWriters()
        {
            ownerWriterReliable.Position = 0;
            observersWriterReliable.Position = 0;
            ownerWriterUnreliableBaseline.Position = 0;
            observersWriterUnreliableBaseline.Position = 0;
            ownerWriterUnreliableDelta.Position = 0;
            observersWriterUnreliableDelta.Position = 0;
        }
    }

    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-1)]
    [AddComponentMenu("Network/Network Identity")]
    [HelpURL("https://mirror-networking.gitbook.io/docs/components/network-identity")]
    public sealed class NetworkIdentity : MonoBehaviour
    {
        public bool isClient { get; internal set; }

        public bool isServer { get; internal set; }

        public bool isHost => isServer && isClient;

        public bool isLocalPlayer { get; internal set; }

        public bool isServerOnly => isServer && !isClient;

        public bool isClientOnly => isClient && !isServer;

        public bool isOwned { get; internal set; }

        internal bool clientStarted;

        internal bool hostInitialSpawn;

        public readonly Dictionary<int, NetworkConnectionToClient> observers =
            new Dictionary<int, NetworkConnectionToClient>();

        internal bool dirty;

        public uint netId { get; internal set; }

        [FormerlySerializedAs("m_SceneId"), HideInInspector]
        public ulong sceneId;

        [SerializeField, HideInInspector] uint _assetId;

        public uint assetId
        {
            get
            {
#if UNITY_EDITOR
                if (_assetId == 0)
                    SetupIDs();
#endif
                return _assetId;
            }
            internal set
            {
                if (value == 0)
                {
                    Debug.LogError($"Can not set AssetId to empty guid on NetworkIdentity '{name}', old assetId '{_assetId}'");
                    return;
                }

                _assetId = value;
            }
        }

        [FormerlySerializedAs("m_ServerOnly")]
        [Tooltip("Prevents this object from being spawned / enabled on clients")]
        public bool serverOnly;

        internal bool destroyCalled;

        public NetworkConnection connectionToServer { get; internal set; }

        public NetworkConnectionToClient connectionToClient
        {
            get => _connectionToClient;
            internal set
            {
                _connectionToClient?.RemoveOwnedObject(this);
                _connectionToClient = value;
                _connectionToClient?.AddOwnedObject(this);
            }
        }
        [NonSerialized] NetworkConnectionToClient _connectionToClient;

        public NetworkBehaviour[] NetworkBehaviours { get; private set; }

        const int MaxNetworkBehaviours = 64;

        [Tooltip("Visibility can overwrite interest management. ForceHidden can be useful to hide monsters while they respawn. ForceShown can be useful for score NetworkIdentities that should always broadcast to everyone in the world.")]
        [FormerlySerializedAs("visible")]
        public Visibility visibility = Visibility.Default;

        NetworkIdentitySerialization lastSerialization = new NetworkIdentitySerialization
        {
            ownerWriterReliable = new NetworkWriter(),
            observersWriterReliable = new NetworkWriter(),
            ownerWriterUnreliableBaseline = new NetworkWriter(),
            observersWriterUnreliableBaseline = new NetworkWriter(),
            ownerWriterUnreliableDelta = new NetworkWriter(),
            observersWriterUnreliableDelta = new NetworkWriter(),
        };

        internal double lastUnreliableStateTime;

        internal byte lastUnreliableBaselineSent;
        internal byte lastUnreliableBaselineReceived;

        static readonly Dictionary<ulong, NetworkIdentity> sceneIds =
            new Dictionary<ulong, NetworkIdentity>();

        internal void HandleRemoteCall(byte componentIndex, ushort functionHash, RemoteCallType remoteCallType, NetworkReader reader, NetworkConnectionToClient senderConnection = null)
        {
            if (this == null)
            {
                Debug.LogWarning($"{remoteCallType} [{functionHash}] received for deleted object [netId={netId}]");
                return;
            }

            if (componentIndex >= NetworkBehaviours.Length)
            {
                Debug.LogWarning($"Component [{componentIndex}] not found for [netId={netId}]");
                return;
            }

            NetworkBehaviour invokeComponent = NetworkBehaviours[componentIndex];
            if (!RemoteProcedureCalls.Invoke(functionHash, remoteCallType, reader, invokeComponent, senderConnection))
            {
                Debug.LogError($"Found no receiver for incoming {remoteCallType} [{functionHash}] on {gameObject.name}, the server and client should have the same NetworkBehaviour instances [netId={netId}].");
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        internal static void ResetStatics()
        {
            ResetClientStatics();
            ResetServerStatics();
        }

        internal static void ResetClientStatics()
        {
            previousLocalPlayer = null;
            clientAuthorityCallback = null;
        }

        internal static void ResetServerStatics()
        {
            nextNetworkId = 1;
        }

        public static NetworkIdentity GetSceneIdentity(ulong id) => sceneIds[id];

        static uint nextNetworkId = 1;
        internal static uint GetNextNetworkId() => nextNetworkId++;

        public static void ResetNextNetworkId() => nextNetworkId = 1;

        public delegate void ClientAuthorityCallback(NetworkConnectionToClient conn, NetworkIdentity identity, bool authorityState);

        public static event ClientAuthorityCallback clientAuthorityCallback;

        [SerializeField, HideInInspector] internal bool hasSpawned;
        public bool SpawnedFromInstantiate { get; private set; }

        internal void InitializeNetworkBehaviours()
        {
            NetworkBehaviours = GetComponentsInChildren<NetworkBehaviour>(true);
            ValidateComponents();

            for (int i = 0; i < NetworkBehaviours.Length; ++i)
            {
                NetworkBehaviour component = NetworkBehaviours[i];
                component.netIdentity = this;
                component.ComponentIndex = (byte)i;
            }
        }

        void ValidateComponents()
        {
            if (NetworkBehaviours == null)
            {
                Debug.LogError($"NetworkBehaviours array is null on {gameObject.name}!\n" +
                    $"Typically this can happen when a networked object is a child of a " +
                    $"non-networked parent that's disabled, preventing Awake on the networked object " +
                    $"from being invoked, where the NetworkBehaviours array is initialized.", gameObject);
            }
            else if (NetworkBehaviours.Length > MaxNetworkBehaviours)
            {
                Debug.LogError($"NetworkIdentity {name} has too many NetworkBehaviour components: only {MaxNetworkBehaviours} NetworkBehaviour components are allowed in order to save bandwidth.", this);
            }
        }

        internal void Awake()
        {
            InitializeNetworkBehaviours();

            if (hasSpawned)
            {
                Debug.LogError($"{name} has already spawned. Don't call Instantiate for NetworkIdentities that were in the scene since the beginning (aka scene objects).  Otherwise the client won't know which object to use for a SpawnSceneObject message.");
                SpawnedFromInstantiate = true;
                Destroy(gameObject);
            }
            hasSpawned = true;
        }

        void OnValidate()
        {
            hasSpawned = false;

#if UNITY_EDITOR
            DisallowChildNetworkIdentities();
            SetupIDs();
#endif
        }

        public static uint AssetGuidToUint(Guid guid) => (uint)guid.GetHashCode();

#if UNITY_EDITOR
        void DisallowChildNetworkIdentities()
        {
#if UNITY_2020_3_OR_NEWER
            NetworkIdentity[] identities = GetComponentsInChildren<NetworkIdentity>(true);
#else
            NetworkIdentity[] identities = GetComponentsInChildren<NetworkIdentity>();
#endif
            if (identities.Length > 1)
            {
                if (name != "PrefabWithChildrenForClientScene")
                    Debug.LogError($"'{name}' has another NetworkIdentity component on '{identities[1].name}'. There should only be one NetworkIdentity, and it must be on the root object. Please remove the other one.", this);
            }
        }

        void AssignAssetID(string path)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                Undo.RecordObject(this, "Assigned AssetId");

                Guid guid = new Guid(AssetDatabase.AssetPathToGUID(path));
                assetId = AssetGuidToUint(guid);
            }
        }

        void AssignAssetID(GameObject prefab) => AssignAssetID(AssetDatabase.GetAssetPath(prefab));

        void AssignSceneID()
        {
            if (Application.isPlaying)
                return;

            bool duplicate = sceneIds.TryGetValue(sceneId, out NetworkIdentity existing) && existing != null && existing != this;
            if (sceneId == 0 || duplicate)
            {
                sceneId = 0;

                if (BuildPipeline.isBuildingPlayer)
                    throw new InvalidOperationException($"Scene {gameObject.scene.path} needs to be opened and resaved before building, because the scene object {name} has no valid sceneId yet.");

                Undo.RecordObject(this, "Generated SceneId");

                uint randomId = Utils.GetTrueRandomUInt();

                duplicate = sceneIds.TryGetValue(randomId, out existing) && existing != null && existing != this;
                if (!duplicate)
                {
                    sceneId = randomId;
                }
            }

            sceneIds[sceneId] = this;
        }

        public void SetSceneIdSceneHashPartInternal()
        {
            string scenePath = gameObject.scene.path.ToLower();

            uint pathHash = (uint)scenePath.GetStableHashCode();

            ulong shiftedHash = (ulong)pathHash << 32;

            sceneId = (sceneId & 0xFFFFFFFF) | shiftedHash;
        }

        void SetupIDs()
        {
            if (Utils.IsPrefab(gameObject))
            {
                sceneId = 0;
                AssignAssetID(gameObject);
            }
            else if (PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                if (PrefabStageUtility.GetPrefabStage(gameObject) != null)
                {
                    sceneId = 0;

#if UNITY_2020_1_OR_NEWER
                    string path = PrefabStageUtility.GetPrefabStage(gameObject).assetPath;
#else
                    string path = PrefabStageUtility.GetPrefabStage(gameObject).prefabAssetPath;
#endif

                    AssignAssetID(path);
                }
            }
            else if (Utils.IsSceneObjectWithPrefabParent(gameObject, out GameObject prefab))
            {
                AssignSceneID();
                AssignAssetID(prefab);
            }
            else
            {
                AssignSceneID();

                if (!EditorApplication.isPlaying)
                {
                    _assetId = 0;
                }
            }
        }
#endif

        internal void OnDestroy()
        {
            if (SpawnedFromInstantiate)
                return;

            if (isServer && !destroyCalled)
            {
                NetworkServer.Destroy(gameObject);
            }

            if (isLocalPlayer)
            {
                if (NetworkClient.localPlayer == this)
                    NetworkClient.localPlayer = null;
            }

            if (isClient)
            {
                if (NetworkClient.connection != null)
                    NetworkClient.connection.owned.Remove(this);

                if (NetworkClient.spawned.TryGetValue(netId, out NetworkIdentity entry))
                {
                    if (entry == this || entry == null)
                        NetworkClient.spawned.Remove(netId);
                }
            }

            this.NetworkBehaviours = null;
        }

        internal void OnStartServer()
        {
            foreach (NetworkBehaviour comp in NetworkBehaviours)
            {
                try
                {
                    comp.OnStartServer();
                }
                catch (Exception e)
                {
                    Debug.LogException(e, comp);
                }
            }
        }

        internal void OnStopServer()
        {
            foreach (NetworkBehaviour comp in NetworkBehaviours)
            {
                try
                {
                    comp.OnStopServer();
                }
                catch (Exception e)
                {
                    Debug.LogException(e, comp);
                }
            }
        }

        internal void OnStartClient()
        {
            if (clientStarted) return;

            clientStarted = true;

            foreach (NetworkBehaviour comp in NetworkBehaviours)
            {
                try
                {
                    comp.OnStartClient();
                }
                catch (Exception e)
                {
                    Debug.LogException(e, comp);
                }
            }
        }

        internal void OnStopClient()
        {
            if (!clientStarted) return;

            foreach (NetworkBehaviour comp in NetworkBehaviours)
            {
                try
                {
                    comp.OnStopClient();
                }
                catch (Exception e)
                {
                    Debug.LogException(e, comp);
                }
            }
        }

        internal static NetworkIdentity previousLocalPlayer = null;
        internal void OnStartLocalPlayer()
        {
            if (previousLocalPlayer == this)
                return;
            previousLocalPlayer = this;

            foreach (NetworkBehaviour comp in NetworkBehaviours)
            {
                try
                {
                    comp.OnStartLocalPlayer();
                }
                catch (Exception e)
                {
                    Debug.LogException(e, comp);
                }
            }
        }

        internal void OnStopLocalPlayer()
        {
            foreach (NetworkBehaviour comp in NetworkBehaviours)
            {
                try
                {
                    comp.OnStopLocalPlayer();
                }
                catch (Exception e)
                {
                    Debug.LogException(e, comp);
                }
            }
        }

        (ulong, ulong) ServerDirtyMasks_Spawn()
        {
            ulong ownerMask = 0;
            ulong observerMask = 0;

            NetworkBehaviour[] components = NetworkBehaviours;
            for (int i = 0; i < components.Length; ++i)
            {
                NetworkBehaviour component = components[i];
                ulong nthBit = 1ul << i;

                ownerMask |= nthBit;

                if (component.syncMode == SyncMode.Observers)
                {
                     observerMask |= nthBit;
                }
            }

            return (ownerMask, observerMask);
        }

        void ServerDirtyMasks_Broadcast(
            out ulong ownerMaskReliable, out ulong observerMaskReliable,
            out ulong ownerMaskUnreliableBaseline, out ulong observerMaskUnreliableBaseline,
            out ulong ownerMaskUnreliableDelta, out ulong observerMaskUnreliableDelta)
        {
            ownerMaskReliable              = 0;
            observerMaskReliable           = 0;
            ownerMaskUnreliableBaseline    = 0;
            observerMaskUnreliableBaseline = 0;
            ownerMaskUnreliableDelta       = 0;
            observerMaskUnreliableDelta    = 0;

            NetworkBehaviour[] components = NetworkBehaviours;
            for (int i = 0; i < components.Length; ++i)
            {
                NetworkBehaviour component = components[i];
                ulong nthBit = 1ul << i;

                if (component.syncMethod == SyncMethod.Reliable)
                {
                    bool dirty = component.IsDirty();

                    if (component.syncDirection == SyncDirection.ServerToClient && dirty)
                        ownerMaskReliable |= nthBit;

                    if (component.syncMode == SyncMode.Observers)
                    {
                        if (dirty) observerMaskReliable |= nthBit;
                    }
                }
                else if (component.syncMethod == SyncMethod.Hybrid)
                {
                    {
                        bool dirty = component.IsDirty();

                        if (component.syncDirection == SyncDirection.ServerToClient && dirty)
                            ownerMaskUnreliableDelta |= nthBit;

                        if (component.syncMode == SyncMode.Observers)
                        {
                            if (dirty) observerMaskUnreliableDelta |= nthBit;
                        }
                    }
                    {
                        bool dirty = component.IsDirty_BitsOnly();

                        if (component.syncDirection == SyncDirection.ServerToClient && dirty)
                            ownerMaskUnreliableBaseline |= nthBit;

                        if (component.syncMode == SyncMode.Observers)
                        {
                            if (dirty) observerMaskUnreliableBaseline |= nthBit;
                        }
                    }
                }
            }
        }

        void ClientDirtyMasks(out ulong dirtyMaskReliable, out ulong dirtyMaskUnreliableBaseline, out ulong dirtyMaskUnreliableDelta)
        {
            dirtyMaskReliable           = 0;
            dirtyMaskUnreliableBaseline = 0;
            dirtyMaskUnreliableDelta    = 0;

            NetworkBehaviour[] components = NetworkBehaviours;
            for (int i = 0; i < components.Length; ++i)
            {
                NetworkBehaviour component = components[i];
                ulong nthBit = 1ul << i;

                if (isOwned && component.syncDirection == SyncDirection.ClientToServer)
                {
                    if (component.syncMethod == SyncMethod.Reliable)
                    {
                        if (component.IsDirty()) dirtyMaskReliable |= nthBit;
                    }
                    else if (component.syncMethod == SyncMethod.Hybrid)
                    {
                        if (component.IsDirty_BitsOnly()) dirtyMaskUnreliableBaseline |= nthBit;

                        if (component.IsDirty()) dirtyMaskUnreliableDelta |= nthBit;
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsDirty(ulong mask, int index)
        {
            ulong nthBit = 1ul << index;
            return (mask & nthBit) != 0;
        }

        internal void SerializeServer_Spawn(NetworkWriter ownerWriter, NetworkWriter observersWriter)
        {
            ValidateComponents();
            NetworkBehaviour[] components = NetworkBehaviours;

            (ulong ownerMask, ulong observerMask) = ServerDirtyMasks_Spawn();

            if (ownerMask != 0) Compression.CompressVarUInt(ownerWriter, ownerMask);
            if (observerMask != 0) Compression.CompressVarUInt(observersWriter, observerMask);

            if ((ownerMask | observerMask) != 0)
            {
                for (int i = 0; i < components.Length; ++i)
                {
                    NetworkBehaviour comp = components[i];

                    bool ownerDirty = IsDirty(ownerMask, i);
                    bool observersDirty = IsDirty(observerMask, i);
                    if (ownerDirty || observersDirty)
                    {
                        using (NetworkWriterPooled temp = NetworkWriterPool.Get())
                        {
                            comp.Serialize(temp, true);
                            ArraySegment<byte> segment = temp.ToArraySegment();

                            if (ownerDirty) ownerWriter.WriteBytes(segment.Array, segment.Offset, segment.Count);
                            if (observersDirty) observersWriter.WriteBytes(segment.Array, segment.Offset, segment.Count);
                        }
                    }
                }
            }
        }

        internal void SerializeServer_Broadcast(
            NetworkWriter ownerWriterReliable, NetworkWriter observersWriterReliable,
            NetworkWriter ownerWriterUnreliableBaseline, NetworkWriter observersWriterUnreliableBaseline,
            NetworkWriter ownerWriterUnreliableDelta, NetworkWriter observersWriterUnreliableDelta,
            bool unreliableBaseline)
        {
            ValidateComponents();
            NetworkBehaviour[] components = NetworkBehaviours;

            ServerDirtyMasks_Broadcast(
                out ulong ownerMaskReliable, out ulong observerMaskReliable,
                out ulong ownerMaskUnreliableBaseline, out ulong observerMaskUnreliableBaseline,
                out ulong ownerMaskUnreliableDelta, out ulong observerMaskUnreliableDelta
            );

            if (ownerMaskReliable != 0)      Compression.CompressVarUInt(ownerWriterReliable, ownerMaskReliable);
            if (observerMaskReliable != 0)   Compression.CompressVarUInt(observersWriterReliable, observerMaskReliable);

            if (ownerMaskUnreliableDelta != 0)    Compression.CompressVarUInt(ownerWriterUnreliableDelta, ownerMaskUnreliableDelta);
            if (observerMaskUnreliableDelta != 0) Compression.CompressVarUInt(observersWriterUnreliableDelta, observerMaskUnreliableDelta);

            if (unreliableBaseline)
            {
                if (ownerMaskUnreliableBaseline != 0) Compression.CompressVarUInt(ownerWriterUnreliableBaseline, ownerMaskUnreliableBaseline);
                if (observerMaskUnreliableBaseline != 0) Compression.CompressVarUInt(observersWriterUnreliableBaseline, observerMaskUnreliableBaseline);
            }

            if ((ownerMaskReliable | observerMaskReliable |
                 ownerMaskUnreliableBaseline | observerMaskUnreliableBaseline |
                 ownerMaskUnreliableDelta | observerMaskUnreliableDelta)
                 != 0)
            {
                for (int i = 0; i < components.Length; ++i)
                {
                    NetworkBehaviour comp = components[i];

                    bool ownerDirtyReliable               = IsDirty(ownerMaskReliable, i);
                    bool observersDirtyReliable           = IsDirty(observerMaskReliable, i);
                    bool ownerDirtyUnreliableBaseline     = IsDirty(ownerMaskUnreliableBaseline, i);
                    bool observersDirtyUnreliableBaseline = IsDirty(observerMaskUnreliableBaseline, i);
                    bool ownerDirtyUnreliableDelta        = IsDirty(ownerMaskUnreliableDelta, i);
                    bool observersDirtyUnreliableDelta    = IsDirty(observerMaskUnreliableDelta, i);

                    if (ownerDirtyReliable || observersDirtyReliable)
                    {
                        using (NetworkWriterPooled temp = NetworkWriterPool.Get())
                        {
                            comp.Serialize(temp, false);
                            ArraySegment<byte> segment = temp.ToArraySegment();

                            if (ownerDirtyReliable)     ownerWriterReliable.WriteBytes(segment.Array, segment.Offset, segment.Count);
                            if (observersDirtyReliable) observersWriterReliable.WriteBytes(segment.Array, segment.Offset, segment.Count);
                        }

                        comp.ClearAllDirtyBits();
                    }
                    if (ownerDirtyUnreliableDelta || observersDirtyUnreliableDelta)
                    {
                        using (NetworkWriterPooled temp = NetworkWriterPool.Get())
                        {
                            comp.Serialize(temp, false);
                            ArraySegment<byte> segment = temp.ToArraySegment();

                            if (ownerDirtyUnreliableDelta)     ownerWriterUnreliableDelta.WriteBytes(segment.Array, segment.Offset, segment.Count);
                            if (observersDirtyUnreliableDelta) observersWriterUnreliableDelta.WriteBytes(segment.Array, segment.Offset, segment.Count);

                            comp.lastSyncTime = NetworkTime.localTime;
                        }
                    }
                    if (unreliableBaseline && (ownerDirtyUnreliableBaseline || observersDirtyUnreliableBaseline))
                    {
                        using (NetworkWriterPooled temp = NetworkWriterPool.Get())
                        {
                            comp.Serialize(temp, true);
                            ArraySegment<byte> segment = temp.ToArraySegment();

                            if (ownerDirtyUnreliableBaseline)     ownerWriterUnreliableBaseline.WriteBytes(segment.Array, segment.Offset, segment.Count);
                            if (observersDirtyUnreliableBaseline) observersWriterUnreliableBaseline.WriteBytes(segment.Array, segment.Offset, segment.Count);
                        }

                        comp.ClearAllDirtyBits(false);
                    }
                }
            }
        }

        internal void SerializeClient(NetworkWriter writerReliable, NetworkWriter writerUnreliableBaseline, NetworkWriter writerUnreliableDelta, bool unreliableBaseline)
        {
            ValidateComponents();
            NetworkBehaviour[] components = NetworkBehaviours;

            ClientDirtyMasks(out ulong dirtyMaskReliable, out ulong dirtyMaskUnreliableBaseline, out ulong dirtyMaskUnreliableDelta);

            if (dirtyMaskReliable   != 0)         Compression.CompressVarUInt(writerReliable,           dirtyMaskReliable);
            if (dirtyMaskUnreliableDelta != 0)    Compression.CompressVarUInt(writerUnreliableDelta,    dirtyMaskUnreliableDelta);
            if (dirtyMaskUnreliableBaseline != 0) Compression.CompressVarUInt(writerUnreliableBaseline, dirtyMaskUnreliableBaseline);

            if (dirtyMaskReliable != 0 || dirtyMaskUnreliableDelta != 0 || dirtyMaskUnreliableBaseline != 0)
            {
                for (int i = 0; i < components.Length; ++i)
                {
                    NetworkBehaviour comp = components[i];

                    if (IsDirty(dirtyMaskReliable, i))
                    {
                        comp.Serialize(writerReliable, false);

                        comp.ClearAllDirtyBits();
                    }
                    if (IsDirty(dirtyMaskUnreliableDelta, i))
                    {
                        comp.Serialize(writerUnreliableDelta, false);

                        comp.lastSyncTime = NetworkTime.localTime;
                    }
                    if (unreliableBaseline && IsDirty(dirtyMaskUnreliableBaseline, i))
                    {
                        comp.Serialize(writerUnreliableBaseline, true);

                        comp.ClearAllDirtyBits(false);
                    }
                }
            }
        }

        internal bool DeserializeServer(NetworkReader reader, bool initialState)
        {
            ValidateComponents();
            NetworkBehaviour[] components = NetworkBehaviours;

            ulong mask = Compression.DecompressVarUInt(reader);

            for (int i = 0; i < components.Length; ++i)
            {
                if (IsDirty(mask, i))
                {
                    NetworkBehaviour comp = components[i];

                    if (comp.syncDirection == SyncDirection.ClientToServer)
                    {
                        if (!comp.Deserialize(reader, initialState)) return false;

                        comp.SetDirty();
                    }
                }
            }

            return true;
        }

        internal void DeserializeClient(NetworkReader reader, bool initialState)
        {
            ValidateComponents();
            NetworkBehaviour[] components = NetworkBehaviours;

            ulong mask = Compression.DecompressVarUInt(reader);

            for (int i = 0; i < components.Length; ++i)
            {
                if (IsDirty(mask, i))
                {
                    NetworkBehaviour comp = components[i];
                    comp.Deserialize(reader, initialState);
                }
            }
        }

        internal NetworkIdentitySerialization GetServerSerializationAtTick(int tick, bool unreliableBaselineElapsed)
        {
            if (lastSerialization.tick != tick
#if UNITY_EDITOR
                || !Application.isPlaying
#endif
               )
            {
                lastSerialization.ResetWriters();

                SerializeServer_Broadcast(
                    lastSerialization.ownerWriterReliable,
                    lastSerialization.observersWriterReliable,
                    lastSerialization.ownerWriterUnreliableBaseline,
                    lastSerialization.observersWriterUnreliableBaseline,
                    lastSerialization.ownerWriterUnreliableDelta,
                    lastSerialization.observersWriterUnreliableDelta,
                    unreliableBaselineElapsed
                );

                lastSerialization.tick = tick;
            }

            return lastSerialization;
        }

        internal void AddObserver(NetworkConnectionToClient conn)
        {
            if (observers.ContainsKey(conn.connectionId))
            {
                return;
            }

            if (observers.Count == 0)
            {
                ClearAllComponentsDirtyBits();
            }

            observers[conn.connectionId] = conn;
            conn.AddToObserving(this);
        }

        internal void ClearAllComponentsDirtyBits()
        {
            foreach (NetworkBehaviour comp in NetworkBehaviours)
            {
                comp.ClearAllDirtyBits();
            }
        }

        internal bool HasDirtyComponents()
        {
            foreach (NetworkBehaviour comp in NetworkBehaviours)
            {
                if (comp.IsDirty_BitsOnly()) return true;
            }
            return false;
        }

        internal void RemoveObserver(NetworkConnectionToClient conn)
        {
            observers.Remove(conn.connectionId);
        }

        public bool AssignClientAuthority(NetworkConnectionToClient conn)
        {
            if (!isServer)
            {
                Debug.LogError("AssignClientAuthority can only be called on the server for spawned objects.");
                return false;
            }

            if (conn == null)
            {
                Debug.LogError($"AssignClientAuthority for {gameObject} owner cannot be null. Use RemoveClientAuthority() instead.");
                return false;
            }

            if (connectionToClient != null && conn != connectionToClient)
            {
                Debug.LogError($"AssignClientAuthority for {gameObject} already has an owner. Use RemoveClientAuthority() first.");
                return false;
            }

            SetClientOwner(conn);

            NetworkServer.SendChangeOwnerMessage(this, conn);

            clientAuthorityCallback?.Invoke(conn, this, true);

            if (conn.observing.Contains(this))
            {
                foreach (NetworkBehaviour comp in NetworkBehaviours)
                    if (comp.syncMode == SyncMode.Owner)
                        comp.SetDirty();
            }
            else
            {
                NetworkServer.RebuildObservers(this, false);
            }
            
            return true;
        }

        internal void SetClientOwner(NetworkConnectionToClient conn)
        {
            if (connectionToClient != null && conn != connectionToClient)
            {
                Debug.LogError($"Object {this} netId={netId} already has an owner. Use RemoveClientAuthority() first", this);
                return;
            }

            connectionToClient = conn;
        }

        internal void RemoveClientOwner()
        {
            if (connectionToClient != null)
            {
                clientAuthorityCallback?.Invoke(connectionToClient, this, false);
                connectionToClient = null;
            }
        }

        public void RemoveClientAuthority()
        {
            if (!isServer)
            {
                Debug.LogError("RemoveClientAuthority can only be called on the server for spawned objects.");
                return;
            }

            if (connectionToClient?.identity == this)
            {
                Debug.LogError("RemoveClientAuthority cannot remove authority for a player object");
                return;
            }

            if (connectionToClient != null)
            {
                NetworkConnectionToClient previousOwner = connectionToClient;
                RemoveClientOwner();
                NetworkServer.SendChangeOwnerMessage(this, previousOwner);
            }
        }

        internal void ResetState()
        {
            hasSpawned = false;
            clientStarted = false;
            isClient = false;
            isServer = false;

            isOwned = false;
            NotifyAuthority();

            netId = 0;
            connectionToServer = null;
            connectionToClient = null;

            ClearObservers();

            if (isLocalPlayer)
            {
                if (NetworkClient.localPlayer == this)
                    NetworkClient.localPlayer = null;
            }

            previousLocalPlayer = null;
            isLocalPlayer = false;
        }

        bool hadAuthority;
        internal void NotifyAuthority()
        {
            if (!hadAuthority && isOwned)
                OnStartAuthority();
            if (hadAuthority && !isOwned)
                OnStopAuthority();
            hadAuthority = isOwned;
        }

        internal void OnStartAuthority()
        {
            foreach (NetworkBehaviour comp in NetworkBehaviours)
            {
                try
                {
                    comp.OnStartAuthority();
                }
                catch (Exception e)
                {
                    Debug.LogException(e, comp);
                }
            }
        }

        internal void OnStopAuthority()
        {
            foreach (NetworkBehaviour comp in NetworkBehaviours)
            {
                try
                {
                    comp.OnStopAuthority();
                }
                catch (Exception e)
                {
                    Debug.LogException(e, comp);
                }
            }
        }

        internal void ClearObservers()
        {
            foreach (NetworkConnectionToClient conn in observers.Values)
            {
                conn.RemoveFromObserving(this, true);
            }
            observers.Clear();
        }
    }
}
