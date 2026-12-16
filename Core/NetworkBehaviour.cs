using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Mirror
{
    public enum SyncMethod { Reliable, Hybrid }

    public enum SyncMode { Observers, Owner }

    public enum SyncDirection { ServerToClient, ClientToServer }

    [AddComponentMenu("")]
    [HelpURL("https://mirror-networking.gitbook.io/docs/guides/networkbehaviour")]
    public abstract class NetworkBehaviour : MonoBehaviour
    {
        [Tooltip("Choose between:\n- Reliable: only sends when changed. Recommended for most games!\n- Unreliable: immediately sends at the expense of bandwidth. Only for hardcore competitive games.\nClick the Help icon for full details.")]
        [HideInInspector] public SyncMethod syncMethod = SyncMethod.Reliable;

        [Tooltip("Server Authority calls OnSerialize on the server and syncs it to clients.\n\nClient Authority calls OnSerialize on the owning client, syncs it to server, which then broadcasts it to all other clients.\n\nUse server authority for cheat safety.")]
        [HideInInspector] public SyncDirection syncDirection = SyncDirection.ServerToClient;

        [Tooltip("By default synced data is sent from the server to all Observers of the object.\nChange this to Owner to only have the server update the client that has ownership authority for this object")]
        [HideInInspector] public SyncMode syncMode = SyncMode.Observers;

        [Tooltip("Time in seconds until next change is synchronized to the client. '0' means send immediately if changed. '0.5' means only send changes every 500ms.\n(This is for state synchronization like SyncVars, SyncLists, OnSerialize. Not for Cmds, Rpcs, etc.)")]
        [Range(0, 2)]
        [HideInInspector] public float syncInterval = 0;
        internal double lastSyncTime;

        public bool isServer => netIdentity.isServer;

        public bool isClient => netIdentity.isClient;

        public bool isHost => isServer && isClient;

        public bool isLocalPlayer => netIdentity.isLocalPlayer;

        public bool isServerOnly => netIdentity.isServerOnly;

        public bool isClientOnly => netIdentity.isClientOnly;

        public bool isOwned => netIdentity.isOwned;

        public bool authority
        {
            get
            {
                if (isClient && isServer) return syncDirection == SyncDirection.ServerToClient || isOwned;

                if (isClient) return syncDirection == SyncDirection.ClientToServer && isOwned;

                return syncDirection == SyncDirection.ServerToClient;
            }
        }

        public uint netId => netIdentity.netId;

        public NetworkConnection connectionToServer => netIdentity.connectionToServer;

        public NetworkConnectionToClient connectionToClient => netIdentity.connectionToClient;

        protected readonly List<SyncObject> syncObjects = new List<SyncObject>();

        internal bool HasSyncObjects() => syncObjects.Count > 0;

        internal virtual bool showSyncMethod() => true;

        public NetworkIdentity netIdentity { get; internal set; }

        public byte ComponentIndex { get; internal set; }

        protected ulong syncVarDirtyBits;
        internal ulong syncObjectDirtyBits;

        ulong syncVarHookGuard;

        internal readonly List<Action> deferredSyncVarHooks = new List<Action>();

        internal readonly List<Action> deferredSyncCollectionActions = new List<Action>();

        protected virtual void OnValidate()
        {
            if (Application.isPlaying) return;

#if UNITY_2021_3_OR_NEWER
            if (GetComponent<NetworkIdentity>() == null &&
                GetComponentInParent<NetworkIdentity>(true) == null)
            {
                Debug.LogError($"{GetType()} on {name} requires a NetworkIdentity. Please add a NetworkIdentity component to {name} or its parents.", this);
            }
#elif UNITY_2020_3_OR_NEWER
            NetworkIdentity[] parentsIds = GetComponentsInParent<NetworkIdentity>(true);
            int parentIdsCount = parentsIds != null ? parentsIds.Length : 0;
            if (GetComponent<NetworkIdentity>() == null && parentIdsCount == 0)
            {
                Debug.LogError($"{GetType()} on {name} requires a NetworkIdentity. Please add a NetworkIdentity component to {name} or its parents.", this);
            }
#endif
        }

        protected bool GetSyncVarHookGuard(ulong dirtyBit) =>
            (syncVarHookGuard & dirtyBit) != 0UL;

        protected void SetSyncVarHookGuard(ulong dirtyBit, bool value)
        {
            if (value)
                syncVarHookGuard |= dirtyBit;
            else
                syncVarHookGuard &= ~dirtyBit;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void SetSyncObjectDirtyBit(ulong dirtyBit)
        {
            syncObjectDirtyBits |= dirtyBit;
_            NetworkServer.MarkDirty(netIdentity);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetSyncVarDirtyBit(ulong dirtyBit)
        {
            syncVarDirtyBits |= dirtyBit;
            NetworkServer.MarkDirty(netIdentity);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetDirty() => SetSyncVarDirtyBit(ulong.MaxValue);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsDirty() =>
            (syncVarDirtyBits | syncObjectDirtyBits) != 0UL &&
            NetworkTime.localTime - lastSyncTime >= syncInterval;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsDirty_BitsOnly() => (syncVarDirtyBits | syncObjectDirtyBits) != 0UL;

        public void ClearAllDirtyBits(bool clearSyncTime = true)
        {
            if (clearSyncTime) lastSyncTime = NetworkTime.localTime;
            syncVarDirtyBits = 0L;
            syncObjectDirtyBits = 0L;

            for (int i = 0; i < syncObjects.Count; ++i)
            {
                syncObjects[i].ClearChanges();
            }
        }

        protected void InitSyncObject(SyncObject syncObject)
        {
            if (syncObject == null)
            {
                Debug.LogError("Uninitialized SyncObject. Manually call the constructor on your SyncList, SyncSet, SyncDictionary or SyncField<T>");
                return;
            }

            syncObject.networkBehaviour = this;
            
            int index = syncObjects.Count;
            syncObjects.Add(syncObject);

            ulong nthBit = 1UL << index;
            syncObject.OnDirty = () => SetSyncObjectDirtyBit(nthBit);

            syncObject.IsWritable = () =>
            {
                if (NetworkServer.active && NetworkClient.active)
                    return syncDirection == SyncDirection.ServerToClient || isOwned;

                if (NetworkServer.active)
                    return syncDirection == SyncDirection.ServerToClient;

                if (NetworkClient.active)
                {
                    if (netId != 0) return syncDirection == SyncDirection.ClientToServer && isOwned;

                    return true;
                }

                throw new Exception("InitSyncObject: IsWritable: neither NetworkServer nor NetworkClient are active.");
            };

            syncObject.IsRecording = () =>
            {
                if (isServer && isClient) return netIdentity.observers.Count > 0;

                if (isServer) return netIdentity.observers.Count > 0;

                if (isClient) return syncDirection == SyncDirection.ClientToServer && isOwned;

                return false;
            };
        }

        protected void SendCommandInternal(string functionFullName, ushort functionHashCode, NetworkWriter writer, int channelId, bool requiresAuthority = true)
        {
            if (!NetworkClient.active)
            {
                Debug.LogError($"Command {functionFullName} called on {name} without an active client.", gameObject);
                return;
            }

            if (!NetworkClient.ready)
            {
                if (channelId == Channels.Reliable)
                    Debug.LogWarning($"Command {functionFullName} called on {name} while NetworkClient is not ready.\nThis may be ignored if client intentionally set NotReady.", gameObject);
                return;
            }

            if (!(!requiresAuthority || isLocalPlayer || isOwned))
            {
                Debug.LogWarning($"Command {functionFullName} called on {name} without authority.", gameObject);
                return;
            }

            if (NetworkClient.connection == null)
            {
                Debug.LogError($"Command {functionFullName} called on {name} with no client running.", gameObject);
                return;
            }

            if (netId == 0)
            {
                Debug.LogWarning($"Command {functionFullName} called on {name} with netId=0. Maybe it wasn't spawned yet?", gameObject);
                return;
            }

            CommandMessage message = new CommandMessage
            {
                netId = netId,
                componentIndex = ComponentIndex,
                functionHash = functionHashCode,
                payload = writer.ToArraySegment()
            };

            NetworkClient.connection.Send(message, channelId);
        }

        protected void SendRPCInternal(string functionFullName, ushort functionHashCode, NetworkWriter writer, int channelId, bool includeOwner)
        {
            if (!NetworkServer.active)
            {
                Debug.LogError($"RPC Function {functionFullName} called without an active server.", gameObject);
                return;
            }

            if (!isServer)
            {
                Debug.LogWarning($"ClientRpc {functionFullName} called on un-spawned object: {name}", gameObject);
                return;
            }

            RpcMessage message = new RpcMessage
            {
                netId = netId,
                componentIndex = ComponentIndex,
                functionHash = functionHashCode,
                payload = writer.ToArraySegment()
            };

            if (netIdentity.observers == null || netIdentity.observers.Count == 0)
                return;

            using (NetworkWriterPooled serialized = NetworkWriterPool.Get())
            {
                serialized.Write(message);

                foreach (NetworkConnectionToClient conn in netIdentity.observers.Values)
                {
                    bool isOwner = conn == netIdentity.connectionToClient;
                    if ((!isOwner || includeOwner) && conn.isReady)
                    {
                        conn.Send(message, channelId);
                    }
                }
            }
        }

        protected void SendTargetRPCInternal(NetworkConnection conn, string functionFullName, ushort functionHashCode, NetworkWriter writer, int channelId)
        {
            if (!NetworkServer.active)
            {
                Debug.LogError($"TargetRPC {functionFullName} was called on {name} when server not active.", gameObject);
                return;
            }

            if (!isServer)
            {
                Debug.LogWarning($"TargetRpc {functionFullName} called on {name} but that object has not been spawned or has been unspawned.", gameObject);
                return;
            }

            if (conn is null)
            {
                conn = connectionToClient;
            }

            if (conn is null)
            {
                Debug.LogError($"TargetRPC {functionFullName} can't be sent because it was given a null connection. Make sure {name} is owned by a connection, or if you pass a connection manually then make sure it's not null. For example, TargetRpcs can be called on Player/Pet which are owned by a connection. However, they can not be called on Monsters/Npcs which don't have an owner connection.", gameObject);
                return;
            }

            if (!(conn is NetworkConnectionToClient connToClient))
            {
                Debug.LogError($"TargetRPC {functionFullName} called on {name} requires a NetworkConnectionToClient but was given {conn.GetType().Name}", gameObject);
                return;
            }

            RpcMessage message = new RpcMessage
            {
                netId = netId,
                componentIndex = ComponentIndex,
                functionHash = functionHashCode,
                payload = writer.ToArraySegment()
            };

            conn.Send(message, channelId);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void GeneratedSyncVarSetter<T>(T value, ref T field, ulong dirtyBit, Action<T, T> OnChanged)
        {
            if (!SyncVarEqual(value, ref field))
            {
                T oldValue = field;
                SetSyncVar(value, ref field, dirtyBit);

                if (OnChanged != null)
                {
                    if (NetworkServer.activeHost && !GetSyncVarHookGuard(dirtyBit) && NetworkClient.spawned.ContainsKey(netIdentity.netId))
                    {
                        SetSyncVarHookGuard(dirtyBit, true);
                        OnChanged(oldValue, value);
                        SetSyncVarHookGuard(dirtyBit, false);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void GeneratedSyncVarSetter_GameObject(GameObject value, ref GameObject field, ulong dirtyBit, Action<GameObject, GameObject> OnChanged, ref uint netIdField)
        {
            if (!SyncVarGameObjectEqual(value, netIdField))
            {
                GameObject oldValue = field;
                SetSyncVarGameObject(value, ref field, dirtyBit, ref netIdField);

                if (OnChanged != null)
                {
                    if (NetworkServer.activeHost && !GetSyncVarHookGuard(dirtyBit) && NetworkClient.spawned.ContainsKey(netIdentity.netId))
                    {
                        SetSyncVarHookGuard(dirtyBit, true);
                        OnChanged(oldValue, value);
                        SetSyncVarHookGuard(dirtyBit, false);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void GeneratedSyncVarSetter_NetworkIdentity(NetworkIdentity value, ref NetworkIdentity field, ulong dirtyBit, Action<NetworkIdentity, NetworkIdentity> OnChanged, ref uint netIdField)
        {
            if (!SyncVarNetworkIdentityEqual(value, netIdField))
            {
                NetworkIdentity oldValue = field;
                SetSyncVarNetworkIdentity(value, ref field, dirtyBit, ref netIdField);

                if (OnChanged != null)
                {
                    if (NetworkServer.activeHost && !GetSyncVarHookGuard(dirtyBit) && NetworkClient.spawned.ContainsKey(netIdentity.netId))
                    {
                        SetSyncVarHookGuard(dirtyBit, true);
                        OnChanged(oldValue, value);
                        SetSyncVarHookGuard(dirtyBit, false);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void GeneratedSyncVarSetter_NetworkBehaviour<T>(T value, ref T field, ulong dirtyBit, Action<T, T> OnChanged, ref NetworkBehaviourSyncVar netIdField)
            where T : NetworkBehaviour
        {
            if (!SyncVarNetworkBehaviourEqual(value, netIdField))
            {
                T oldValue = field;
                SetSyncVarNetworkBehaviour(value, ref field, dirtyBit, ref netIdField);

                if (OnChanged != null)
                {
                    if (NetworkServer.activeHost && !GetSyncVarHookGuard(dirtyBit) && NetworkClient.spawned.ContainsKey(netIdentity.netId))
                    {
                        SetSyncVarHookGuard(dirtyBit, true);
                        OnChanged(oldValue, value);
                        SetSyncVarHookGuard(dirtyBit, false);
                    }
                }
            }
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public static bool SyncVarGameObjectEqual(GameObject newGameObject, uint netIdField)
        {
            uint newNetId = 0;
            if (newGameObject != null)
            {
                if (newGameObject.TryGetComponent(out NetworkIdentity identity))
                {
                    newNetId = identity.netId;
                    if (newNetId == 0)
                    {
                        Debug.LogWarning($"SetSyncVarGameObject GameObject {newGameObject} has a zero netId. Maybe it is not spawned yet?");
                    }
                }
            }

            return newNetId == netIdField;
        }

        protected void SetSyncVarGameObject(GameObject newGameObject, ref GameObject gameObjectField, ulong dirtyBit, ref uint netIdField)
        {
            if (GetSyncVarHookGuard(dirtyBit))
                return;

            uint newNetId = 0;
            if (newGameObject != null)
            {
                if (newGameObject.TryGetComponent(out NetworkIdentity identity))
                {
                    newNetId = identity.netId;
                    if (newNetId == 0)
                    {
                        Debug.LogWarning($"SetSyncVarGameObject GameObject {newGameObject} has a zero netId. Maybe it is not spawned yet?");
                    }
                }
            }

            SetSyncVarDirtyBit(dirtyBit);
            gameObjectField = newGameObject;
            netIdField = newNetId;
        }

        protected GameObject GetSyncVarGameObject(uint netId, ref GameObject gameObjectField)
        {
            if (isServer || !isClient)
            {
                return gameObjectField;
            }

            if (NetworkClient.spawned.TryGetValue(netId, out NetworkIdentity identity) && identity != null)
                return gameObjectField = identity.gameObject;
            return null;
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public static bool SyncVarNetworkIdentityEqual(NetworkIdentity newIdentity, uint netIdField)
        {
            uint newNetId = 0;
            if (newIdentity != null)
            {
                newNetId = newIdentity.netId;
                if (newNetId == 0)
                {
                    Debug.LogWarning($"SetSyncVarNetworkIdentity NetworkIdentity {newIdentity} has a zero netId. Maybe it is not spawned yet?");
                }
            }

            return newNetId == netIdField;
        }

        public void GeneratedSyncVarDeserialize<T>(ref T field, Action<T, T> OnChanged, T value)
        {
            T previous = field;
            field = value;

            if (OnChanged != null)
            {
                bool changed = !SyncVarEqual(previous, ref field);
                bool hostInitialSpawnInHostMode = NetworkServer.activeHost && netIdentity.hostInitialSpawn;
                if (changed || hostInitialSpawnInHostMode)
                {
                    if (NetworkClient.active && !NetworkServer.active && !NetworkClient.isSpawnFinished)
                    {
                        T capturedPrevious = previous;
                        T capturedNew = field;
                        deferredSyncVarHooks.Add(() => OnChanged(capturedPrevious, capturedNew));
                    }
                    else
                    {
                        OnChanged(previous, field);
                    }
                }
            }
        }

        public void GeneratedSyncVarDeserialize_GameObject(ref GameObject field, Action<GameObject, GameObject> OnChanged, NetworkReader reader, ref uint netIdField)
        {
            uint previousNetId = netIdField;
            GameObject previousGameObject = field;
            netIdField = reader.ReadUInt();

            field = GetSyncVarGameObject(netIdField, ref field);

            if (OnChanged != null)
            {
                bool changed = !SyncVarEqual(previousNetId, ref netIdField);
                bool hostInitialSpawnInHostMode = NetworkServer.activeHost && netIdentity.hostInitialSpawn;
                if (changed || hostInitialSpawnInHostMode)
                {
                    if (NetworkClient.active && !NetworkServer.active && !NetworkClient.isSpawnFinished)
                    {
                        GameObject capturedPrevious = previousGameObject;
                        GameObject capturedNew = field;
                        deferredSyncVarHooks.Add(() => OnChanged(capturedPrevious, capturedNew));
                    }
                    else
                    {
                        OnChanged(previousGameObject, field);
                    }
                }
            }
        }

        public void GeneratedSyncVarDeserialize_NetworkIdentity(ref NetworkIdentity field, Action<NetworkIdentity, NetworkIdentity> OnChanged, NetworkReader reader, ref uint netIdField)
        {
            uint previousNetId = netIdField;
            NetworkIdentity previousIdentity = field;
            netIdField = reader.ReadUInt();

            field = GetSyncVarNetworkIdentity(netIdField, ref field);

            if (OnChanged != null)
            {
                bool changed = !SyncVarEqual(previousNetId, ref netIdField);
                bool hostInitialSpawnInHostMode = NetworkServer.activeHost && netIdentity.hostInitialSpawn;
                if (changed || hostInitialSpawnInHostMode)
                {
                    if (NetworkClient.active && !NetworkServer.active && !NetworkClient.isSpawnFinished)
                    {
                        NetworkIdentity capturedPrevious = previousIdentity;
                        NetworkIdentity capturedNew = field;
                        deferredSyncVarHooks.Add(() => OnChanged(capturedPrevious, capturedNew));
                    }
                    else
                    {
                        OnChanged(previousIdentity, field);
                    }
                }
            }
        }

        public void GeneratedSyncVarDeserialize_NetworkBehaviour<T>(ref T field, Action<T, T> OnChanged, NetworkReader reader, ref NetworkBehaviourSyncVar netIdField)
            where T : NetworkBehaviour
        {
            NetworkBehaviourSyncVar previousNetId = netIdField;
            T previousBehaviour = field;
            netIdField = reader.ReadNetworkBehaviourSyncVar();

            field = GetSyncVarNetworkBehaviour(netIdField, ref field);

            if (OnChanged != null)
            {
                bool changed = !SyncVarEqual(previousNetId, ref netIdField);
                bool hostInitialSpawnInHostMode = NetworkServer.activeHost && netIdentity.hostInitialSpawn;
                if (changed || hostInitialSpawnInHostMode)
                {
                    if (NetworkClient.active && !NetworkServer.active && !NetworkClient.isSpawnFinished)
                    {
                        T capturedPrevious = previousBehaviour;
                        T capturedNew = field;
                        deferredSyncVarHooks.Add(() => OnChanged(capturedPrevious, capturedNew));
                    }
                    else
                    {
                        OnChanged(previousBehaviour, field);
                    }
                }
            }
        }

        protected void SetSyncVarNetworkIdentity(NetworkIdentity newIdentity, ref NetworkIdentity identityField, ulong dirtyBit, ref uint netIdField)
        {
            if (GetSyncVarHookGuard(dirtyBit))
                return;

            uint newNetId = 0;
            if (newIdentity != null)
            {
                newNetId = newIdentity.netId;
                if (newNetId == 0)
                {
                    Debug.LogWarning($"SetSyncVarNetworkIdentity NetworkIdentity {newIdentity} has a zero netId. Maybe it is not spawned yet?");
                }
            }

            SetSyncVarDirtyBit(dirtyBit);
            netIdField = newNetId;
            identityField = newIdentity;
        }

        protected NetworkIdentity GetSyncVarNetworkIdentity(uint netId, ref NetworkIdentity identityField)
        {
            if (isServer || !isClient)
            {
                return identityField;
            }

            NetworkClient.spawned.TryGetValue(netId, out identityField);
            return identityField;
        }

        protected static bool SyncVarNetworkBehaviourEqual<T>(T newBehaviour, NetworkBehaviourSyncVar syncField) where T : NetworkBehaviour
        {
            uint newNetId = 0;
            byte newComponentIndex = 0;
            if (newBehaviour != null)
            {
                newNetId = newBehaviour.netId;
                newComponentIndex = newBehaviour.ComponentIndex;
                if (newNetId == 0)
                {
                    Debug.LogWarning($"SetSyncVarNetworkIdentity NetworkIdentity {newBehaviour} has a zero netId. Maybe it is not spawned yet?");
                }
            }

            return syncField.Equals(newNetId, newComponentIndex);
        }

        protected void SetSyncVarNetworkBehaviour<T>(T newBehaviour, ref T behaviourField, ulong dirtyBit, ref NetworkBehaviourSyncVar syncField) where T : NetworkBehaviour
        {
            if (GetSyncVarHookGuard(dirtyBit))
                return;

            uint newNetId = 0;
            byte componentIndex = 0;
            if (newBehaviour != null)
            {
                newNetId = newBehaviour.netId;
                componentIndex = newBehaviour.ComponentIndex;
                if (newNetId == 0)
                {
                    Debug.LogWarning($"{nameof(SetSyncVarNetworkBehaviour)} NetworkIdentity {newBehaviour} has a zero netId. Maybe it is not spawned yet?");
                }
            }

            syncField = new NetworkBehaviourSyncVar(newNetId, componentIndex);

            SetSyncVarDirtyBit(dirtyBit);

            behaviourField = newBehaviour;
        }

        protected T GetSyncVarNetworkBehaviour<T>(NetworkBehaviourSyncVar syncNetBehaviour, ref T behaviourField) where T : NetworkBehaviour
        {
            if (isServer || !isClient)
            {
                return behaviourField;
            }

            if (!NetworkClient.spawned.TryGetValue(syncNetBehaviour.netId, out NetworkIdentity identity))
            {
                return null;
            }

            if (syncNetBehaviour.componentIndex >= identity.NetworkBehaviours.Length)
            {
                Debug.LogError($"[SyncVar] {typeof(T)} on {name}'s {GetType()}: can't access {identity.name} NetworkBehaviour[{syncNetBehaviour.componentIndex}] because it only has {identity.NetworkBehaviours.Length} components.\nWas a NetworkBeahviour accidentally destroyed at runtime?");
                return null;
            }

            behaviourField = identity.NetworkBehaviours[syncNetBehaviour.componentIndex] as T;
            return behaviourField;
        }

        protected static bool SyncVarEqual<T>(T value, ref T fieldValue)
        {
            return EqualityComparer<T>.Default.Equals(value, fieldValue);
        }

        protected void SetSyncVar<T>(T value, ref T fieldValue, ulong dirtyBit)
        {
            SetSyncVarDirtyBit(dirtyBit);
            fieldValue = value;
        }

        public virtual void OnSerialize(NetworkWriter writer, bool initialState)
        {
            SerializeSyncObjects(writer, initialState);
            SerializeSyncVars(writer, initialState);
        }

        public virtual void OnDeserialize(NetworkReader reader, bool initialState)
        {
            DeserializeSyncObjects(reader, initialState);
            DeserializeSyncVars(reader, initialState);
        }

        void SerializeSyncObjects(NetworkWriter writer, bool initialState)
        {
            if (initialState)
                SerializeObjectsAll(writer);
            else
                SerializeObjectsDelta(writer);
        }

        void DeserializeSyncObjects(NetworkReader reader, bool initialState)
        {
            if (initialState)
            {
                DeserializeObjectsAll(reader);
            }
            else
            {
                DeserializeObjectsDelta(reader);
            }
        }

        protected virtual void SerializeSyncVars(NetworkWriter writer, bool initialState)
        {
        }

        protected virtual void DeserializeSyncVars(NetworkReader reader, bool initialState)
        {
        }

        public void SerializeObjectsAll(NetworkWriter writer)
        {
            for (int i = 0; i < syncObjects.Count; i++)
            {
                SyncObject syncObject = syncObjects[i];
                syncObject.OnSerializeAll(writer);
            }
        }

        public void SerializeObjectsDelta(NetworkWriter writer)
        {
            writer.WriteULong(syncObjectDirtyBits);

            for (int i = 0; i < syncObjects.Count; i++)
            {
                SyncObject syncObject = syncObjects[i];
                if ((syncObjectDirtyBits & (1UL << i)) != 0)
                {
                    syncObject.OnSerializeDelta(writer);
                }
            }
        }

        internal void DeserializeObjectsAll(NetworkReader reader)
        {
            for (int i = 0; i < syncObjects.Count; i++)
            {
                SyncObject syncObject = syncObjects[i];
                syncObject.OnDeserializeAll(reader);
            }
        }

        internal void DeserializeObjectsDelta(NetworkReader reader)
        {
            ulong dirty = reader.ReadULong();
            for (int i = 0; i < syncObjects.Count; i++)
            {
                SyncObject syncObject = syncObjects[i];
                if ((dirty & (1UL << i)) != 0)
                {
                    syncObject.OnDeserializeDelta(reader);
                }
            }
        }

        internal void Serialize(NetworkWriter writer, bool initialState)
        {
            int headerPosition = writer.Position;
            writer.WriteByte(0);
            int contentPosition = writer.Position;

            try
            {
                OnSerialize(writer, initialState);
            }
            catch (Exception e)
            {
                Debug.LogError($"OnSerialize failed for: object={name} component={GetType()} sceneId={netIdentity.sceneId:X}\n\n{e}");
            }
            int endPosition = writer.Position;

            writer.Position = headerPosition;
            int size = endPosition - contentPosition;
            byte safety = (byte)(size & 0xFF);
            writer.WriteByte(safety);
            writer.Position = endPosition;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ErrorCorrection(int size, byte safety)
        {
            uint cleared = (uint)size & 0xFFFFFF00;

            return (int)(cleared | safety);
        }

        internal bool Deserialize(NetworkReader reader, bool initialState)
        {
            bool result = true;

            byte safety = reader.ReadByte();
            int chunkStart = reader.Position;

            try
            {
                OnDeserialize(reader, initialState);
            }
            catch (Exception e)
            {
                Debug.LogError($"OnDeserialize failed Exception={e.GetType()} (see below) object={name} component={GetType()} netId={netId}. Possible Reasons:\n" +
                               $"  * Do {GetType()}'s OnSerialize and OnDeserialize calls write the same amount of data? \n" +
                               $"  * Was there an exception in {GetType()}'s OnSerialize/OnDeserialize code?\n" +
                               $"  * Are the server and client the exact same project?\n" +
                               $"  * Maybe this OnDeserialize call was meant for another GameObject? The sceneIds can easily get out of sync if the Hierarchy was modified only in the client OR the server. Try rebuilding both.\n\n" +
                               $"Exception {e}");
                result = false;
            }

            int size = reader.Position - chunkStart;
            byte sizeHash = (byte)(size & 0xFF);
            if (sizeHash != safety)
            {
                Debug.LogWarning($"{name} (netId={netId}): {GetType()} OnDeserialize size mismatch. It read {size} bytes, which caused a size hash mismatch of {sizeHash:X2} vs. {safety:X2}. Make sure that OnSerialize and OnDeserialize write/read the same amount of data in all cases.");

                int correctedSize = ErrorCorrection(size, safety);
                reader.Position = chunkStart + correctedSize;
                result = false;
            }

            return result;
        }

        internal void ResetSyncObjects()
        {
            foreach (SyncObject syncObject in syncObjects)
            {
                syncObject.Reset();
            }
        }

        public virtual void OnStartServer() {}

        public virtual void OnStopServer() {}

        public virtual void OnStartClient() {}

        public virtual void OnStopClient() {}

        public virtual void OnStartLocalPlayer() {}

        public virtual void OnStopLocalPlayer() {}

        public virtual void OnStartAuthority() {}

        public virtual void OnStopAuthority() {}

        [EditorBrowsable(EditorBrowsableState.Never)]
        public virtual bool Weaved() => false;
    }
}
