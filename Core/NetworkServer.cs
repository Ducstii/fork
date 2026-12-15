using System;
using System.Collections.Generic;
using System.Linq;
using Mirror.RemoteCalls;
using UnityEngine;

namespace Mirror
{
    public enum ReplacePlayerOptions
    {
        KeepAuthority,
        KeepActive,
        Unspawn,
        Destroy
    }

    public enum RemovePlayerOptions
    {
        KeepActive,
        Unspawn,
        Destroy
    }

    public static partial class NetworkServer
    {
        static bool initialized;
        public static int maxConnections;

        public static int tickRate = 60;

        public static float tickInterval => tickRate < int.MaxValue ? 1f / tickRate : 0;

        public static int sendRate => tickRate;
        public static float sendInterval => sendRate < int.MaxValue ? 1f / sendRate : 0;
        static double lastSendTime;

        public static int unreliableBaselineRate = 1;
        public static float unreliableBaselineInterval => unreliableBaselineRate < int.MaxValue ? 1f / unreliableBaselineRate : 0;
        static double lastUnreliableBaselineTime;

        public static bool unreliableRedundancy = false;

        public static LocalConnectionToClient localConnection { get; private set; }

        public static Dictionary<int, NetworkConnectionToClient> connections =
            new Dictionary<int, NetworkConnectionToClient>();

        internal static Dictionary<ushort, NetworkMessageDelegate> handlers =
            new Dictionary<ushort, NetworkMessageDelegate>();

        public static readonly Dictionary<uint, NetworkIdentity> spawned =
            new Dictionary<uint, NetworkIdentity>();

        public static bool listen;

        [Obsolete("NetworkServer.dontListen was replaced with NetworkServer.listen. The new value is the opposite, and avoids double negatives like 'dontListen=false'")]
        public static bool dontListen
        {
            get => !listen;
            set => listen = !value;
        }

        public static bool active { get; internal set; }

        public static bool activeHost => localConnection != null;

        public static bool isLoadingScene;

        public static InterestManagementBase aoi;

        public static bool exceptionsDisconnect = true;

        public static bool disconnectInactiveConnections;
        public static float disconnectInactiveTimeout = 60;

        public static Action<NetworkConnectionToClient> OnConnectedEvent;
        public static Action<NetworkConnectionToClient> OnDisconnectedEvent;
        public static Action<NetworkConnectionToClient, TransportError, string> OnErrorEvent;
        public static Action<NetworkConnectionToClient, Exception> OnTransportExceptionEvent;

        public static int actualTickRate;
        static double actualTickRateStart;
        static int actualTickRateCounter;

        public static TimeSample earlyUpdateDuration;
        public static TimeSample lateUpdateDuration;

        public static TimeSample fullUpdateDuration;

        public static void Listen(int maxConns)
        {
            Initialize();

            if (listen && !Utils.IsWebGL)
            {
                maxConnections = maxConns;

                Transport.active.ServerStart();

                if (Transport.active is PortTransport portTransport)
                {
                    if (Utils.IsHeadless())
                    {
#if !UNITY_EDITOR
                        Console.ForegroundColor = ConsoleColor.Green;
                        Console.WriteLine($"Server listening on port {portTransport.Port}");
                        Console.ResetColor();
#else
                        Debug.Log($"Server listening on port {portTransport.Port}");
#endif
                    }
                }
                else
                    Debug.Log("Server started listening");
            }
            else
                maxConnections = 0;

            active = true;
            RegisterMessageHandlers();
        }

        static void Initialize()
        {
            if (initialized)
                return;

            if (!WeaverFuse.Weaved())
            {
                throw new Exception("NetworkServer won't start because Weaving failed or didn't run.");
            }

            connections.Clear();

            if (aoi != null) aoi.ResetState();

            NetworkTime.ResetStatics();

            Debug.Assert(Transport.active != null, "There was no active transport when calling NetworkServer.Listen, If you are calling Listen manually then make sure to set 'Transport.active' first");
            AddTransportHandlers();

            initialized = true;

            earlyUpdateDuration = new TimeSample(sendRate);
            lateUpdateDuration = new TimeSample(sendRate);
            fullUpdateDuration = new TimeSample(sendRate);
        }

        static void AddTransportHandlers()
        {
#pragma warning disable CS0618
            Transport.active.OnServerConnected += OnTransportConnected;
#pragma warning restore CS0618
            Transport.active.OnServerConnectedWithAddress += OnTransportConnectedWithAddress;
            Transport.active.OnServerDataReceived += OnTransportData;
            Transport.active.OnServerDisconnected += OnTransportDisconnected;
            Transport.active.OnServerError += OnTransportError;
            Transport.active.OnServerTransportException += OnTransportException;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void Shutdown()
        {
            if (initialized)
            {
                DisconnectAll();

                Transport.active.ServerStop();

                RemoveTransportHandlers();

                initialized = false;
            }

            listen = true;
            isLoadingScene = false;
            lastSendTime = 0;
            actualTickRate = 0;

            exceptionsDisconnect = true;

            localConnection = null;

            connections.Clear();
            connectionsCopy.Clear();
            handlers.Clear();

            CleanupSpawned();
            active = false;

            NetworkIdentity.ResetStatics();

            OnConnectedEvent = null;
            OnDisconnectedEvent = null;
            OnErrorEvent = null;
            OnTransportExceptionEvent = null;

            if (aoi != null) aoi.ResetState();
        }

        static void RemoveTransportHandlers()
        {
#pragma warning disable CS0618
            Transport.active.OnServerConnected -= OnTransportConnected;
#pragma warning restore CS0618
            Transport.active.OnServerConnectedWithAddress -= OnTransportConnectedWithAddress;
            Transport.active.OnServerDataReceived -= OnTransportData;
            Transport.active.OnServerDisconnected -= OnTransportDisconnected;
            Transport.active.OnServerError -= OnTransportError;
        }

        static void CleanupSpawned()
        {
            foreach (NetworkIdentity identity in spawned.Values.ToList())
            {
                if (identity != null)
                {
                    Destroy(identity.gameObject);
                }
            }

            spawned.Clear();
        }

        internal static void RegisterMessageHandlers()
        {
            RegisterHandler<ReadyMessage>(OnClientReadyMessage);
            RegisterHandler<CommandMessage>(OnCommandMessage);
            RegisterHandler<NetworkPingMessage>(NetworkTime.OnServerPing, false);
            RegisterHandler<NetworkPongMessage>(NetworkTime.OnServerPong, false);
            RegisterHandler<EntityStateMessage>(OnEntityStateMessage, true);
            RegisterHandler<EntityStateMessageUnreliableBaseline>(OnEntityStateMessageUnreliableBaseline, true);
            RegisterHandler<EntityStateMessageUnreliableDelta>(OnEntityStateMessageUnreliableDelta, true);
            RegisterHandler<TimeSnapshotMessage>(OnTimeSnapshotMessage, false);
        }

        static void OnClientReadyMessage(NetworkConnectionToClient conn, ReadyMessage msg)
        {
            SetClientReady(conn);
        }

        static void OnCommandMessage(NetworkConnectionToClient conn, CommandMessage msg, int channelId)
        {
            if (!conn.isReady)
            {
                if (channelId == Channels.Reliable)
                {
                    if (spawned.TryGetValue(msg.netId, out NetworkIdentity netIdentity))
                        if (msg.componentIndex < netIdentity.NetworkBehaviours.Length && netIdentity.NetworkBehaviours[msg.componentIndex] is NetworkBehaviour component)
                            if (RemoteProcedureCalls.GetFunctionMethodName(msg.functionHash, out string methodName))
                            {
                                Debug.LogWarning($"Command {methodName} received for {netIdentity.name} [netId={msg.netId}] component {component.name} [index={msg.componentIndex}] when client not ready.\nThis may be ignored if client intentionally set NotReady.");
                                return;
                            }

                    if (RemoteProcedureCalls.GetFunctionMethodName(msg.functionHash, out string method))
                    {
                        Debug.LogWarning($"Command {method} received from {conn} when client was not ready.\nThis may be ignored if client intentionally set NotReady.");
                        return;
                    }

                    Debug.LogWarning($"Command received from {conn} while client is not ready.\nThis may be ignored if client intentionally set NotReady.");
                }
                return;
            }

            if (!spawned.TryGetValue(msg.netId, out NetworkIdentity identity))
            {
                if (channelId == Channels.Reliable)
                    Debug.LogWarning($"Spawned object not found when handling Command message netId={msg.netId}");
                return;
            }

            bool requiresAuthority = RemoteProcedureCalls.CommandRequiresAuthority(msg.functionHash);
            if (requiresAuthority && identity.connectionToClient != conn)
            {
                if (msg.componentIndex < identity.NetworkBehaviours.Length && identity.NetworkBehaviours[msg.componentIndex] is NetworkBehaviour component)
                    if (RemoteProcedureCalls.GetFunctionMethodName(msg.functionHash, out string methodName))
                    {
                        Debug.LogWarning($"Command {methodName} received for {identity.name} [netId={msg.netId}] component {component.name} [index={msg.componentIndex}] without authority");
                        return;
                    }

                Debug.LogWarning($"Command received for {identity.name} [netId={msg.netId}] without authority");
                return;
            }

            using NetworkReaderPooled networkReader = NetworkReaderPool.Get(msg.payload);
            identity.HandleRemoteCall(msg.componentIndex, msg.functionHash, RemoteCallType.Command, networkReader, conn);
        }

        static void OnEntityStateMessage(NetworkConnectionToClient connection, EntityStateMessage message)
        {
            if (spawned.TryGetValue(message.netId, out NetworkIdentity identity) && identity != null)
            {
                if (identity.connectionToClient == connection)
                {
                    using NetworkReaderPooled reader = NetworkReaderPool.Get(message.payload);
                    if (!identity.DeserializeServer(reader, false))
                    {
                        if (exceptionsDisconnect)
                        {
                            Debug.LogError($"Server failed to deserialize client state for {identity.name} with netId={identity.netId}, Disconnecting.");
                            connection.Disconnect();
                        }
                        else
                            Debug.LogWarning($"Server failed to deserialize client state for {identity.name} with netId={identity.netId}.");
                    }
                }
                else
                    Debug.LogWarning($"EntityStateMessage from {connection} for {identity.name} without authority.");
            }
        }

        static void OnEntityStateMessageUnreliableBaseline(NetworkConnectionToClient connection, EntityStateMessageUnreliableBaseline message, int channelId)
        {
            if (channelId != Channels.Reliable)
            {
                Debug.LogError($"Server OnEntityStateMessageUnreliableBaseline arrived on channel {channelId} instead of Reliable. This should never happen!");
                return;
            }

            if (spawned.TryGetValue(message.netId, out NetworkIdentity identity) && identity != null)
            {
                if (identity.connectionToClient == connection)
                {
                    identity.lastUnreliableBaselineReceived = message.baselineTick;

                    using NetworkReaderPooled reader = NetworkReaderPool.Get(message.payload);
                    if (!identity.DeserializeServer(reader, true))
                    {
                        if (exceptionsDisconnect)
                        {
                            Debug.LogError($"Server failed to deserialize client unreliable state for {identity.name} with netId={identity.netId}, Disconnecting.");
                            connection.Disconnect();
                        }
                        else
                            Debug.LogWarning($"Server failed to deserialize client unreliable state for {identity.name} with netId={identity.netId}.");
                    }
                }
                else
                    Debug.LogWarning($"EntityStateMessage from {connection} for {identity.name} without authority.");
            }
        }

        static void OnEntityStateMessageUnreliableDelta(NetworkConnectionToClient connection, EntityStateMessageUnreliableDelta message, int channelId)
        {
            if (spawned.TryGetValue(message.netId, out NetworkIdentity identity) && identity != null)
            {
                if (identity.connectionToClient == connection)
                {
                    if (connection.remoteTimeStamp < identity.lastUnreliableStateTime)
                    {
                        Debug.Log($"Server caught out of order Unreliable state message for {identity.name}. This is fine.\nIdentity timestamp={identity.lastUnreliableStateTime:F3} batch remoteTimestamp={connection.remoteTimeStamp:F3}");
                        return;
                    }
                    else if (connection.remoteTimeStamp == identity.lastUnreliableStateTime)
                    {
                        if (!unreliableRedundancy) Debug.Log($"Server caught duplicate Unreliable state message for {identity.name}. This is fine.\nIdentity timestamp={identity.lastUnreliableStateTime:F3} batch remoteTimestamp={connection.remoteTimeStamp:F3}");
                        return;
                    }

                    if (message.baselineTick != identity.lastUnreliableBaselineReceived)
                    {
                        Debug.Log($"Server caught Unreliable state message for old baseline for {identity} with baselineTick={identity.lastUnreliableBaselineReceived} messageBaseline={message.baselineTick}. This is fine.");
                        return;
                    }

                    identity.lastUnreliableStateTime = connection.remoteTimeStamp;

                    using NetworkReaderPooled reader = NetworkReaderPool.Get(message.payload);
                    if (!identity.DeserializeServer(reader, false))
                    {
                        if (exceptionsDisconnect)
                        {
                            Debug.LogError($"Server failed to deserialize client unreliable state for {identity.name} with netId={identity.netId}, Disconnecting.");
                            connection.Disconnect();
                        }
                        else
                            Debug.LogWarning($"Server failed to deserialize client unreliable state for {identity.name} with netId={identity.netId}.");
                    }
                }
                else
                    Debug.LogWarning($"EntityStateMessage from {connection} for {identity.name} without authority.");
            }
        }

        static void OnTimeSnapshotMessage(NetworkConnectionToClient connection, TimeSnapshotMessage message)
        {
            connection.OnTimeSnapshot(new TimeSnapshot(connection.remoteTimeStamp, NetworkTime.localTime, message.scaledTime));
        }

        public static bool AddConnection(NetworkConnectionToClient conn)
        {
            if (!connections.ContainsKey(conn.connectionId))
            {
                connections[conn.connectionId] = conn;
                return true;
            }
            return false;
        }

        public static bool RemoveConnection(int connectionId) =>
            connections.Remove(connectionId);

        internal static void SetLocalConnection(LocalConnectionToClient conn)
        {
            if (localConnection != null)
            {
                Debug.LogError("Local Connection already exists");
                return;
            }

            localConnection = conn;
        }

        internal static void RemoveLocalConnection()
        {
            localConnection?.Disconnect();
            localConnection = null;
            RemoveConnection(0);
        }

        public static bool HasExternalConnections()
        {
            if (connections.Count > 0)
            {
                if (connections.Count == 1 && localConnection != null)
                    return false;

                return true;
            }
            return false;
        }

        public static void SendToAll<T>(T message, int channelId = Channels.Reliable, bool sendToReadyOnly = false)
            where T : struct, NetworkMessage
        {
            if (!active)
            {
                Debug.LogWarning("Can not send using NetworkServer.SendToAll<T>(T msg) because NetworkServer is not active");
                return;
            }

            using NetworkWriterPooled writer = NetworkWriterPool.Get();
            NetworkMessages.Pack(message, writer);
            ArraySegment<byte> segment = writer.ToArraySegment();

            int max = NetworkMessages.MaxMessageSize(channelId);
            if (writer.Position > max)
            {
                Debug.LogError($"NetworkServer.SendToAll: message of type {typeof(T)} with a size of {writer.Position} bytes is larger than the max allowed message size in one batch: {max}.\nThe message was dropped, please make it smaller.");
                return;
            }

            int count = 0;
            foreach (NetworkConnectionToClient conn in connections.Values)
            {
                if (sendToReadyOnly && !conn.isReady)
                    continue;

                count++;
                conn.Send(segment, channelId);
            }

            NetworkDiagnostics.OnSend(message, channelId, segment.Count, count);
        }

        public static void SendToReady<T>(T message, int channelId = Channels.Reliable)
            where T : struct, NetworkMessage
        {
            if (!active)
            {
                Debug.LogWarning("Can not send using NetworkServer.SendToReady<T>(T msg) because NetworkServer is not active");
                return;
            }

            SendToAll(message, channelId, true);
        }

        static void SendToObservers<T>(NetworkIdentity identity, T message, int channelId = Channels.Reliable)
            where T : struct, NetworkMessage
        {
            if (identity == null || identity.observers.Count == 0)
                return;

            using NetworkWriterPooled writer = NetworkWriterPool.Get();
            NetworkMessages.Pack(message, writer);
            ArraySegment<byte> segment = writer.ToArraySegment();

            int max = NetworkMessages.MaxMessageSize(channelId);
            if (writer.Position > max)
            {
                Debug.LogError($"NetworkServer.SendToObservers: message of type {typeof(T)} with a size of {writer.Position} bytes is larger than the max allowed message size in one batch: {max}.\nThe message was dropped, please make it smaller.");
                return;
            }

            foreach (NetworkConnectionToClient conn in identity.observers.Values)
            {
                conn.Send(segment, channelId);
            }

            NetworkDiagnostics.OnSend(message, channelId, segment.Count, identity.observers.Count);
        }

        public static void SendToReadyObservers<T>(NetworkIdentity identity, T message, bool includeOwner = true, int channelId = Channels.Reliable)
            where T : struct, NetworkMessage
        {
            if (identity == null || identity.observers.Count == 0)
                return;

            using NetworkWriterPooled writer = NetworkWriterPool.Get();
            NetworkMessages.Pack(message, writer);
            ArraySegment<byte> segment = writer.ToArraySegment();

            int max = NetworkMessages.MaxMessageSize(channelId);
            if (writer.Position > max)
            {
                Debug.LogError($"NetworkServer.SendToReadyObservers: message of type {typeof(T)} with a size of {writer.Position} bytes is larger than the max allowed message size in one batch: {max}.\nThe message was dropped, please make it smaller.");
                return;
            }

            int count = 0;
            foreach (NetworkConnectionToClient conn in identity.observers.Values)
            {
                bool isOwner = conn == identity.connectionToClient;
                if ((!isOwner || includeOwner) && conn.isReady)
                {
                    count++;
                    conn.Send(segment, channelId);
                }
            }

            NetworkDiagnostics.OnSend(message, channelId, segment.Count, count);
        }

        public static void SendToReadyObservers<T>(NetworkIdentity identity, T message, int channelId)
            where T : struct, NetworkMessage
        {
            SendToReadyObservers(identity, message, true, channelId);
        }

        static void OnTransportConnected(int connectionId)
            => OnTransportConnectedWithAddress(connectionId, Transport.active.ServerGetClientAddress(connectionId));

        static void OnTransportConnectedWithAddress(int connectionId, string clientAddress)
        {
            if (IsConnectionAllowed(connectionId, clientAddress))
            {
                NetworkConnectionToClient conn = new NetworkConnectionToClient(connectionId, clientAddress);
                OnConnected(conn);
            }
            else
            {
                Transport.active.ServerDisconnect(connectionId);
            }
        }

        static bool IsConnectionAllowed(int connectionId, string address)
        {
            if (!listen)
            {
                Debug.Log($"Server not listening, rejecting connectionId={connectionId} with address={address}");
                return false;
            }

            if (connectionId == 0)
            {
                Debug.LogError($"Server.HandleConnect: invalid connectionId={connectionId}. Needs to be != 0, because 0 is reserved for local player.");
                return false;
            }

            if (connections.ContainsKey(connectionId))
            {
                Debug.LogError($"Server connectionId={connectionId} already in use. Client with address={address} will be kicked");
                return false;
            }

            if (connections.Count >= maxConnections)
            {
                Debug.LogError($"Server full, client connectionId={connectionId} with address={address} will be kicked");
                return false;
            }

            return true;
        }

        internal static void OnConnected(NetworkConnectionToClient conn)
        {
            AddConnection(conn);
            OnConnectedEvent?.Invoke(conn);
        }

        static bool UnpackAndInvoke(NetworkConnectionToClient connection, NetworkReader reader, int channelId)
        {
            if (NetworkMessages.UnpackId(reader, out ushort msgType))
            {
                if (handlers.TryGetValue(msgType, out NetworkMessageDelegate handler))
                {
                    handler.Invoke(connection, reader, channelId);
                    connection.lastMessageTime = Time.time;
                    return true;
                }
                else
                {
                    Debug.LogWarning($"Unknown message id: {msgType} for connection: {connection}. This can happen if no handler was registered for this message.");
                    return false;
                }
            }
            else
            {
                Debug.LogWarning($"Invalid message header for connection: {connection}.");
                return false;
            }
        }

        internal static void OnTransportData(int connectionId, ArraySegment<byte> data, int channelId)
        {
            if (connections.TryGetValue(connectionId, out NetworkConnectionToClient connection))
            {
                if (!connection.unbatcher.AddBatch(data))
                {
                    if (exceptionsDisconnect)
                    {
                        Debug.LogError($"NetworkServer: received message from connectionId:{connectionId} was too short (messages should start with message id). Disconnecting.");
                        connection.Disconnect();
                    }
                    else
                        Debug.LogWarning($"NetworkServer: received message from connectionId:{connectionId} was too short (messages should start with message id).");

                    return;
                }

                try
                {
                    while (!isLoadingScene &&
                           connection.unbatcher.GetNextMessage(out ArraySegment<byte> message, out double remoteTimestamp))
                    {
                        using NetworkReaderPooled reader = NetworkReaderPool.Get(message);
                        if (reader.Remaining >= NetworkMessages.IdSize)
                        {
                            connection.remoteTimeStamp = remoteTimestamp;

                            if (!UnpackAndInvoke(connection, reader, channelId))
                            {
                                if (exceptionsDisconnect)
                                {
                                    Debug.LogError($"NetworkServer: failed to unpack and invoke message. Disconnecting {connectionId}.");
                                    connection.Disconnect();
                                }
                                else
                                    Debug.LogWarning($"NetworkServer: failed to unpack and invoke message from connectionId:{connectionId}.");

                                return;
                            }
                        }
                        else
                        {
                            if (exceptionsDisconnect)
                            {
                                Debug.LogError($"NetworkServer: received message from connectionId:{connectionId} was too short (messages should start with message id). Disconnecting.");
                                connection.Disconnect();
                            }
                            else
                                Debug.LogWarning($"NetworkServer: received message from connectionId:{connectionId} was too short (messages should start with message id).");

                            return;
                        }
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError($"NetworkServer: failed to parse batch from connectionId:{connectionId}: {e.Message}. Disconnecting.");
                    connection.Disconnect();
                    return;
                }

                if (!isLoadingScene && connection.unbatcher.BatchesCount > 0)
                {
                    Debug.LogError($"Still had {connection.unbatcher.BatchesCount} batches remaining after processing, even though processing was not interrupted by a scene change. This should never happen, as it would cause ever growing batches.\nPossible reasons:\n* A message didn't deserialize as much as it serialized\n*There was no message handler for a message id, so the reader wasn't read until the end.");

                    connection.unbatcher.Clear();
                    connection.Disconnect();
                }
            }
            else Debug.LogError($"HandleData Unknown connectionId:{connectionId}");
        }

        internal static void OnTransportDisconnected(int connectionId)
        {
            if (connections.TryGetValue(connectionId, out NetworkConnectionToClient conn))
            {
                conn.Cleanup();
                RemoveConnection(connectionId);

                if (OnDisconnectedEvent != null)
                {
                    OnDisconnectedEvent.Invoke(conn);
                }
                else
                {
                    DestroyPlayerForConnection(conn);
                }
            }
        }

        static void OnTransportError(int connectionId, TransportError error, string reason)
        {
            Debug.LogWarning($"Server Transport Error for connId={connectionId}: {error}: {reason}. This is fine.");
            connections.TryGetValue(connectionId, out NetworkConnectionToClient conn);
            OnErrorEvent?.Invoke(conn, error, reason);
        }

        static void OnTransportException(int connectionId, Exception exception)
        {
            Debug.LogWarning($"Server Transport Exception for connId={connectionId}: {exception}");
            connections.TryGetValue(connectionId, out NetworkConnectionToClient conn);
            OnTransportExceptionEvent?.Invoke(conn, exception);
        }

        public static void DestroyPlayerForConnection(NetworkConnectionToClient conn)
        {
            conn.DestroyOwnedObjects();
            conn.RemoveFromObservingsObservers();
            conn.identity = null;
        }

        public static void RegisterHandler<T>(Action<NetworkConnectionToClient, T> handler, bool requireAuthentication = true)
            where T : struct, NetworkMessage
        {
            ushort msgType = NetworkMessageId<T>.Id;
            if (handlers.ContainsKey(msgType))
            {
                Debug.LogWarning($"NetworkServer.RegisterHandler replacing handler for {typeof(T).FullName}, id={msgType}. If replacement is intentional, use ReplaceHandler instead to avoid this warning.");
            }

            NetworkMessages.Lookup[msgType] = typeof(T);

            handlers[msgType] = NetworkMessages.WrapHandler(handler, requireAuthentication, exceptionsDisconnect);
        }

        public static void RegisterHandler<T>(Action<NetworkConnectionToClient, T, int> handler, bool requireAuthentication = true)
            where T : struct, NetworkMessage
        {
            ushort msgType = NetworkMessageId<T>.Id;
            if (handlers.ContainsKey(msgType))
            {
                Debug.LogWarning($"NetworkServer.RegisterHandler replacing handler for {typeof(T).FullName}, id={msgType}. If replacement is intentional, use ReplaceHandler instead to avoid this warning.");
            }

            NetworkMessages.Lookup[msgType] = typeof(T);

            handlers[msgType] = NetworkMessages.WrapHandler(handler, requireAuthentication, exceptionsDisconnect);
        }

        public static void ReplaceHandler<T>(Action<T> handler, bool requireAuthentication = true)
            where T : struct, NetworkMessage
        {
            ReplaceHandler<T>((_, value) => { handler(value); }, requireAuthentication);
        }

        public static void ReplaceHandler<T>(Action<NetworkConnectionToClient, T> handler, bool requireAuthentication = true)
            where T : struct, NetworkMessage
        {
            ushort msgType = NetworkMessageId<T>.Id;

            NetworkMessages.Lookup[msgType] = typeof(T);

            handlers[msgType] = NetworkMessages.WrapHandler(handler, requireAuthentication, exceptionsDisconnect);
        }

        public static void ReplaceHandler<T>(Action<NetworkConnectionToClient, T, int> handler, bool requireAuthentication = true)
            where T : struct, NetworkMessage
        {
            ushort msgType = NetworkMessageId<T>.Id;

            NetworkMessages.Lookup[msgType] = typeof(T);

            handlers[msgType] = NetworkMessages.WrapHandler(handler, requireAuthentication, exceptionsDisconnect);
        }

        public static void UnregisterHandler<T>()
            where T : struct, NetworkMessage
        {
            ushort msgType = NetworkMessageId<T>.Id;
            handlers.Remove(msgType);
        }

        public static void ClearHandlers() => handlers.Clear();

        internal static bool GetNetworkIdentity(GameObject go, out NetworkIdentity identity)
        {
            if (!go.TryGetComponent(out identity))
            {
                Debug.LogError($"GameObject {go.name} doesn't have NetworkIdentity.");
                return false;
            }
            return true;
        }

        public static void DisconnectAll()
        {
            foreach (NetworkConnectionToClient conn in connections.Values.ToList())
            {
                conn.Disconnect();

                if (conn.connectionId != NetworkConnection.LocalConnectionId)
                    OnTransportDisconnected(conn.connectionId);
            }

            connections.Clear();
            localConnection = null;
        }

        public static bool AddPlayerForConnection(NetworkConnectionToClient conn, GameObject player, uint assetId)
        {
            if (GetNetworkIdentity(player, out NetworkIdentity identity))
            {
                identity.assetId = assetId;
            }
            return AddPlayerForConnection(conn, player);
        }

        public static bool AddPlayerForConnection(NetworkConnectionToClient conn, GameObject player)
        {
            if (!player.TryGetComponent(out NetworkIdentity identity))
            {
                Debug.LogWarning($"AddPlayer: player GameObject has no NetworkIdentity. Please add a NetworkIdentity to {player}");
                return false;
            }

            if (conn.identity != null)
            {
                Debug.Log("AddPlayer: player object already exists");
                return false;
            }

            conn.identity = identity;

            identity.SetClientOwner(conn);

            if (conn is LocalConnectionToClient)
            {
                identity.isOwned = true;
                NetworkClient.InternalAddPlayer(identity);
            }

            SetClientReady(conn);

            Respawn(identity);
            return true;
        }

        [Obsolete("Use ReplacePlayerForConnection(NetworkConnectionToClient conn, GameObject player, uint assetId, ReplacePlayerOptions replacePlayerOptions) instead")]
        public static bool ReplacePlayerForConnection(NetworkConnectionToClient conn, GameObject player, uint assetId, bool keepAuthority = false)
        {
            if (GetNetworkIdentity(player, out NetworkIdentity identity))
                identity.assetId = assetId;

            return ReplacePlayerForConnection(conn, player, keepAuthority ? ReplacePlayerOptions.KeepAuthority : ReplacePlayerOptions.KeepActive);
        }

        [Obsolete("Use ReplacePlayerForConnection(NetworkConnectionToClient conn, GameObject player, ReplacePlayerOptions replacePlayerOptions) instead")]
        public static bool ReplacePlayerForConnection(NetworkConnectionToClient conn, GameObject player, bool keepAuthority = false)
        {
            return ReplacePlayerForConnection(conn, player, keepAuthority ? ReplacePlayerOptions.KeepAuthority : ReplacePlayerOptions.KeepActive);
        }

        public static bool ReplacePlayerForConnection(NetworkConnectionToClient conn, GameObject player, uint assetId, ReplacePlayerOptions replacePlayerOptions)
        {
            if (GetNetworkIdentity(player, out NetworkIdentity identity))
                identity.assetId = assetId;

            return ReplacePlayerForConnection(conn, player, replacePlayerOptions);
        }

        public static bool ReplacePlayerForConnection(NetworkConnectionToClient conn, GameObject player, ReplacePlayerOptions replacePlayerOptions)
        {
            if (!player.TryGetComponent(out NetworkIdentity identity))
            {
                Debug.LogError($"ReplacePlayer: playerGameObject has no NetworkIdentity. Please add a NetworkIdentity to {player}");
                return false;
            }

            if (identity.connectionToClient != null && identity.connectionToClient != conn)
            {
                Debug.LogError($"Cannot replace player for connection. New player is already owned by a different connection{player}");
                return false;
            }

            NetworkIdentity previousPlayer = conn.identity;

            conn.identity = identity;

            identity.SetClientOwner(conn);

            if (conn is LocalConnectionToClient)
            {
                identity.isOwned = true;
                NetworkClient.InternalAddPlayer(identity);
            }

            SpawnObserversForConnection(conn);

            Respawn(identity);

            if (previousPlayer != null)
                switch (replacePlayerOptions)
                {
                    case ReplacePlayerOptions.KeepAuthority:
                        SendChangeOwnerMessage(previousPlayer, conn);
                        break;
                    case ReplacePlayerOptions.KeepActive:
                        previousPlayer.RemoveClientAuthority();
                        break;
                    case ReplacePlayerOptions.Unspawn:
                        UnSpawn(previousPlayer.gameObject);
                        break;
                    case ReplacePlayerOptions.Destroy:
                        Destroy(previousPlayer.gameObject);
                        break;
                }

            return true;
        }

        [Obsolete("Use RemovePlayerForConnection(NetworkConnectionToClient conn, RemovePlayerOptions removeOptions) instead")]
        public static void RemovePlayerForConnection(NetworkConnectionToClient conn, bool destroyServerObject)
        {
            if (destroyServerObject)
                RemovePlayerForConnection(conn, RemovePlayerOptions.Destroy);
            else
                RemovePlayerForConnection(conn, RemovePlayerOptions.Unspawn);
        }

        public static void RemovePlayerForConnection(NetworkConnectionToClient conn, RemovePlayerOptions removeOptions = RemovePlayerOptions.KeepActive)
        {
            if (conn.identity == null) return;

            switch (removeOptions)
            {
                case RemovePlayerOptions.KeepActive:
                    conn.identity.connectionToClient = null;
                    conn.owned.Remove(conn.identity);
                    SendChangeOwnerMessage(conn.identity, conn);
                    break;
                case RemovePlayerOptions.Unspawn:
                    UnSpawn(conn.identity.gameObject);
                    break;
                case RemovePlayerOptions.Destroy:
                    Destroy(conn.identity.gameObject);
                    break;
            }

            conn.identity = null;
        }

        public static void SetClientReady(NetworkConnectionToClient conn)
        {
            conn.isReady = true;

            if (conn.identity != null)
                SpawnObserversForConnection(conn);
        }

        static void SpawnObserversForConnection(NetworkConnectionToClient conn)
        {
            if (!conn.isReady)
            {
                return;
            }

            conn.Send(new ObjectSpawnStartedMessage());

            foreach (NetworkIdentity identity in spawned.Values)
            {
                if (identity.gameObject.activeSelf)
                {
                    if (identity.visibility == Visibility.ForceShown)
                    {
                        identity.AddObserver(conn);
                    }
                    else if (identity.visibility == Visibility.ForceHidden)
                    {
                    }
                    else if (identity.visibility == Visibility.Default)
                    {
                        if (aoi != null)
                        {
                            if (aoi.OnCheckObserver(identity, conn))
                                identity.AddObserver(conn);
                        }
                        else
                        {
                            identity.AddObserver(conn);
                        }
                    }
                }
            }

            conn.Send(new ObjectSpawnFinishedMessage());
        }

        public static void SetClientNotReady(NetworkConnectionToClient conn)
        {
            conn.isReady = false;
            conn.RemoveFromObservingsObservers();
            conn.Send(new NotReadyMessage());
        }

        public static void SetAllClientsNotReady()
        {
            foreach (NetworkConnectionToClient conn in connections.Values)
            {
                SetClientNotReady(conn);
            }
        }

        internal static void ShowForConnection(NetworkIdentity identity, NetworkConnectionToClient conn)
        {
            if (conn.isReady)
                SendSpawnMessage(identity, conn);
        }

        internal static void HideForConnection(NetworkIdentity identity, NetworkConnectionToClient conn)
        {
            ObjectHideMessage msg = new ObjectHideMessage
            {
                netId = identity.netId
            };
            conn.Send(msg);
        }

        internal static void SendSpawnMessage(NetworkIdentity identity, NetworkConnectionToClient conn)
        {
            if (identity.serverOnly) return;

            using NetworkWriterPooled ownerWriter = NetworkWriterPool.Get(), observersWriter = NetworkWriterPool.Get();
            bool isOwner = identity.connectionToClient == conn;
            ArraySegment<byte> payload = CreateSpawnMessagePayload(isOwner, identity, ownerWriter, observersWriter);
            SpawnMessage message = new SpawnMessage
            {
                netId = identity.netId,
                isLocalPlayer = conn.identity == identity,
                isOwner = isOwner,
                sceneId = identity.sceneId,
                assetId = identity.assetId,
                position = identity.transform.localPosition,
                rotation = identity.transform.localRotation,
                scale = identity.transform.localScale,
                payload = payload
            };
            conn.Send(message);
        }

        static ArraySegment<byte> CreateSpawnMessagePayload(bool isOwner, NetworkIdentity identity, NetworkWriterPooled ownerWriter, NetworkWriterPooled observersWriter)
        {
            if (identity.NetworkBehaviours.Length == 0)
            {
                return default;
            }

            identity.SerializeServer_Spawn(ownerWriter, observersWriter);

            ArraySegment<byte> ownerSegment = ownerWriter.ToArraySegment();
            ArraySegment<byte> observersSegment = observersWriter.ToArraySegment();

            ArraySegment<byte> payload = isOwner ? ownerSegment : observersSegment;

            return payload;
        }

        internal static void SendChangeOwnerMessage(NetworkIdentity identity, NetworkConnectionToClient conn)
        {
            if (identity.netId == 0 || identity.serverOnly) return;

            if (!conn.observing.Contains(identity)) return;

            conn.Send(new ChangeOwnerMessage
            {
                netId = identity.netId,
                isOwner = identity.connectionToClient == conn,
                isLocalPlayer = (conn.identity == identity && identity.connectionToClient == conn)
            });
        }

        static bool ValidParent(NetworkIdentity identity) =>
            identity.transform.parent == null ||
            identity.transform.parent.gameObject.activeInHierarchy;

        public static bool SpawnObjects()
        {
            if (!active)
                return false;

            NetworkIdentity[] identities = Resources.FindObjectsOfTypeAll<NetworkIdentity>();

            foreach (NetworkIdentity identity in identities)
            {
                if (Utils.IsSceneObject(identity) && identity.netId == 0)
                {
                    identity.gameObject.SetActive(true);
                }
            }

            foreach (NetworkIdentity identity in identities)
            {
                if (Utils.IsSceneObject(identity) && identity.netId == 0 && ValidParent(identity))
                {
                    Spawn(identity.gameObject, identity.connectionToClient);
                }
            }

            return true;
        }

        public static void Spawn(GameObject obj, GameObject ownerPlayer)
        {
            if (!ownerPlayer.TryGetComponent(out NetworkIdentity identity))
            {
                Debug.LogError("Player object has no NetworkIdentity");
                return;
            }

            if (identity.connectionToClient == null)
            {
                Debug.LogError("Player object is not a player.");
                return;
            }

            Spawn(obj, identity.connectionToClient);
        }

        static void Respawn(NetworkIdentity identity)
        {
            if (identity.netId == 0)
            {
                Spawn(identity.gameObject, identity.connectionToClient);
            }
            else
            {
                SendSpawnMessage(identity, identity.connectionToClient);
            }
        }

        public static void Spawn(GameObject obj, NetworkConnectionToClient ownerConnection = null)
        {
            SpawnObject(obj, ownerConnection);
        }

        public static void Spawn(GameObject obj, uint assetId, NetworkConnectionToClient ownerConnection = null)
        {
            if (GetNetworkIdentity(obj, out NetworkIdentity identity))
            {
                identity.assetId = assetId;
            }
            SpawnObject(obj, ownerConnection);
        }

        static void SpawnObject(GameObject obj, NetworkConnectionToClient ownerConnection)
        {
            if (Utils.IsPrefab(obj))
            {
                Debug.LogError($"GameObject {obj.name} is a prefab, it can't be spawned. Instantiate it first.", obj);
                return;
            }

            if (!active)
            {
                Debug.LogError($"SpawnObject for {obj}, NetworkServer is not active. Cannot spawn objects without an active server.", obj);
                return;
            }

            if (!obj.TryGetComponent(out NetworkIdentity identity))
            {
                Debug.LogError($"SpawnObject {obj} has no NetworkIdentity. Please add a NetworkIdentity to {obj}", obj);
                return;
            }

            if (identity.SpawnedFromInstantiate)
            {
                return;
            }

            if (spawned.ContainsKey(identity.netId))
            {
                Debug.LogWarning($"{identity.name} [netId={identity.netId}] was already spawned.", identity.gameObject);
                return;
            }

            identity.connectionToClient = (NetworkConnectionToClient)ownerConnection;

            if (ownerConnection is LocalConnectionToClient)
                identity.isOwned = true;

            identity.gameObject.SetActive(true);

            if (!identity.isServer && identity.netId == 0)
            {
                identity.isLocalPlayer = NetworkClient.localPlayer == identity;
                identity.isClient = NetworkClient.active;
                identity.isServer = true;
                identity.netId = NetworkIdentity.GetNextNetworkId();

                spawned[identity.netId] = identity;

                identity.OnStartServer();
            }

            if (aoi)
            {
                try
                {
                    aoi.OnSpawned(identity);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }

            RebuildObservers(identity, true);
        }

        static void UnSpawnInternal(GameObject obj, bool resetState)
        {
            if (!active)
            {
                Debug.LogWarning("NetworkServer.Unspawn() called without an active server. Servers can only destroy while active, clients can only ask the server to destroy (for example, with a [Command]), after which the server may decide to destroy the object and broadcast the change to all clients.");
                return;
            }

            if (obj == null)
            {
                Debug.Log("NetworkServer.Unspawn(): object is null");
                return;
            }

            if (!GetNetworkIdentity(obj, out NetworkIdentity identity))
            {
                return;
            }

            if (active && aoi)
            {
                try
                {
                    aoi.OnDestroyed(identity);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }

            spawned.Remove(identity.netId);

            identity.connectionToClient?.RemoveOwnedObject(identity);

            SendToObservers(identity, new ObjectDestroyMessage
            {
                netId = identity.netId
            });
            identity.ClearObservers();

            if (NetworkClient.active && activeHost)
            {
                NetworkClient.InvokeUnSpawnHandler(identity.assetId, identity.gameObject);

                if (identity.isLocalPlayer)
                    identity.OnStopLocalPlayer();

                identity.OnStopClient();
                identity.isOwned = false;
                identity.NotifyAuthority();

                NetworkClient.connection.owned.Remove(identity);
                NetworkClient.spawned.Remove(identity.netId);
            }

            identity.OnStopServer();

            if (resetState)
            {
                identity.ResetState();
                identity.gameObject.SetActive(false);
            }
        }

        public static void UnSpawn(GameObject obj) => UnSpawnInternal(obj, resetState: true);

        public static void Destroy(GameObject obj)
        {
            if (!active)
            {
                Debug.LogWarning("NetworkServer.Destroy() called without an active server. Servers can only destroy while active, clients can only ask the server to destroy (for example, with a [Command]), after which the server may decide to destroy the object and broadcast the change to all clients.");
                return;
            }

            if (obj == null)
            {
                Debug.Log("NetworkServer.Destroy(): object is null");
                return;
            }

            if (!GetNetworkIdentity(obj, out NetworkIdentity identity))
            {
                Debug.LogWarning($"NetworkServer.Destroy() called on {obj.name} which doesn't have a NetworkIdentity component.");
                return;
            }

            if (identity.sceneId != 0)
            {
                UnSpawnInternal(obj, resetState: true);
            }
            else
            {
                UnSpawnInternal(obj, resetState: false);
                identity.destroyCalled = true;

                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(obj);
                }
                else
                {
                    GameObject.DestroyImmediate(obj);
                }
            }
        }

        static void RebuildObserversDefault(NetworkIdentity identity, bool initialize)
        {
            if (initialize)
            {
                if (identity.visibility != Visibility.ForceHidden)
                {
                    AddAllReadyServerConnectionsToObservers(identity);
                }
                else if (identity.connectionToClient != null)
                {
                    identity.AddObserver(identity.connectionToClient);
                }
            }
        }

        internal static void AddAllReadyServerConnectionsToObservers(NetworkIdentity identity)
        {
            foreach (NetworkConnectionToClient conn in connections.Values)
            {
                if (conn.isReady)
                    identity.AddObserver(conn);
            }

            if (localConnection != null && localConnection.isReady)
            {
                identity.AddObserver(localConnection);
            }
        }

        public static void RebuildObservers(NetworkIdentity identity, bool initialize)
        {
            if (aoi == null || identity.visibility == Visibility.ForceShown)
            {
                RebuildObserversDefault(identity, initialize);
            }
            else
            {
                aoi.Rebuild(identity, initialize);
            }
        }


        static NetworkWriter SerializeForConnection_ReliableComponents(
            NetworkIdentity identity,
            NetworkConnectionToClient connection,
            bool unreliableBaselineElapsed)
        {
            NetworkIdentitySerialization serialization = identity.GetServerSerializationAtTick(Time.frameCount, unreliableBaselineElapsed);

            bool owned = identity.connectionToClient == connection;

            if (owned)
            {
                if (serialization.ownerWriterReliable.Position > 0)
                    return serialization.ownerWriterReliable;
            }
            else
            {
                if (serialization.observersWriterReliable.Position > 0)
                    return serialization.observersWriterReliable;
            }

            return null;
        }

        static (NetworkWriter, NetworkWriter) SerializeForConnection_UnreliableComponents(
            NetworkIdentity identity,
            NetworkConnectionToClient connection,
            bool unreliableBaselineElapsed)
        {
            NetworkIdentitySerialization serialization = identity.GetServerSerializationAtTick(Time.frameCount, unreliableBaselineElapsed);

            bool owned = identity.connectionToClient == connection;

            NetworkWriter baselineWriter = null;
            NetworkWriter deltaWriter = null;

            if (owned)
            {
                if (serialization.ownerWriterUnreliableBaseline.Position > 0)
                    baselineWriter = serialization.ownerWriterUnreliableBaseline;

                if (serialization.ownerWriterUnreliableDelta.Position > 0)
                    deltaWriter = serialization.ownerWriterUnreliableDelta;
            }
            else
            {
                if (serialization.observersWriterUnreliableBaseline.Position > 0)
                    baselineWriter = serialization.observersWriterUnreliableBaseline;

                if (serialization.observersWriterUnreliableDelta.Position > 0)
                    deltaWriter = serialization.observersWriterUnreliableDelta;
            }

            return (baselineWriter, deltaWriter);
        }

        static void BroadcastToConnection(NetworkConnectionToClient connection, bool unreliableBaselineElapsed)
        {
            bool hasNull = false;
            foreach (NetworkIdentity identity in connection.observing)
            {
                if (identity != null)
                {
                    NetworkWriter serialization = SerializeForConnection_ReliableComponents(identity, connection,
                        unreliableBaselineElapsed);

                    if (serialization != null)
                    {
                        EntityStateMessage message = new EntityStateMessage
                        {
                            netId = identity.netId,
                            payload = serialization.ToArraySegment()
                        };
                        connection.Send(message);
                    }

                    (NetworkWriter baselineSerialization, NetworkWriter deltaSerialization) = SerializeForConnection_UnreliableComponents(identity, connection, unreliableBaselineElapsed);

                    if (deltaSerialization != null)
                    {
                        EntityStateMessageUnreliableDelta message = new EntityStateMessageUnreliableDelta
                        {
                            baselineTick = identity.lastUnreliableBaselineSent,
                            netId = identity.netId,
                            payload = deltaSerialization.ToArraySegment()
                        };
                        connection.Send(message, Channels.Unreliable);

                        if (unreliableRedundancy) connection.Send(message, Channels.Unreliable);
                    }

                    if (unreliableBaselineElapsed)
                    {
                        if (baselineSerialization != null)
                        {
                            identity.lastUnreliableBaselineSent = (byte)Time.frameCount;

                            EntityStateMessageUnreliableBaseline message = new EntityStateMessageUnreliableBaseline
                            {
                                baselineTick = identity.lastUnreliableBaselineSent,
                                netId = identity.netId,
                                payload = baselineSerialization.ToArraySegment()
                            };
                            connection.Send(message, Channels.Reliable);
                        }
                    }
                }
                else
                {
                    hasNull = true;
                    Debug.LogWarning($"Found 'null' entry in observing list for connectionId={connection.connectionId}. Please call NetworkServer.Destroy to destroy networked objects. Don't use GameObject.Destroy.");
                }
            }

            if (hasNull) connection.observing.RemoveWhere(identity => identity == null);
        }

        static bool DisconnectIfInactive(NetworkConnectionToClient connection)
        {
            if (disconnectInactiveConnections &&
                !connection.IsAlive(disconnectInactiveTimeout))
            {
                Debug.LogWarning($"Disconnecting {connection} for inactivity!");
                connection.Disconnect();
                return true;
            }
            return false;
        }

        internal static readonly List<NetworkConnectionToClient> connectionsCopy =
            new List<NetworkConnectionToClient>();

        static void Broadcast(bool unreliableBaselineElapsed)
        {
            connectionsCopy.Clear();
            connections.Values.CopyTo(connectionsCopy);

            foreach (NetworkConnectionToClient connection in connectionsCopy)
            {
                if (DisconnectIfInactive(connection))
                    continue;

                if (connection.isReady)
                {
                    connection.Send(new TimeSnapshotMessage { scaledTime = NetworkTime.localScaledTime }, Channels.Unreliable);

                    BroadcastToConnection(connection, unreliableBaselineElapsed);
                }

                connection.Update();
            }
        }

        internal static void NetworkEarlyUpdate()
        {
            if (active)
            {
                earlyUpdateDuration.Begin();
                fullUpdateDuration.Begin();
            }

            if (Transport.active != null)
                Transport.active.ServerEarlyUpdate();

            foreach (NetworkConnectionToClient connection in connections.Values)
                connection.UpdateTimeInterpolation();

            if (active) earlyUpdateDuration.End();
        }

        internal static void NetworkLateUpdate()
        {
            if (active)
            {
                lateUpdateDuration.Begin();

                bool sendIntervalElapsed = AccurateInterval.Elapsed(NetworkTime.localTime, sendInterval, ref lastSendTime);
                bool unreliableBaselineElapsed = AccurateInterval.Elapsed(NetworkTime.localTime, unreliableBaselineInterval, ref lastUnreliableBaselineTime);
                if (!Application.isPlaying || sendIntervalElapsed)
                    Broadcast(unreliableBaselineElapsed);
            }

            if (Transport.active != null)
                Transport.active.ServerLateUpdate();

            if (active)
            {
                ++actualTickRateCounter;

                if (NetworkTime.localTime >= actualTickRateStart + 1)
                {
                    float elapsed = (float)(NetworkTime.localTime - actualTickRateStart);
                    actualTickRate = Mathf.RoundToInt(actualTickRateCounter / elapsed);
                    actualTickRateStart = NetworkTime.localTime;
                    actualTickRateCounter = 0;
                }

                lateUpdateDuration.End();
                fullUpdateDuration.End();
            }
        }
    }
}
