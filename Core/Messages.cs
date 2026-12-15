using System;
using UnityEngine;

namespace Mirror
{
    public struct TimeSnapshotMessage : NetworkMessage
    {
        public double scaledTime;
    }

    public struct ReadyMessage : NetworkMessage {}

    public struct NotReadyMessage : NetworkMessage {}

    public struct AddPlayerMessage : NetworkMessage {}

    public struct SceneMessage : NetworkMessage
    {
        public string sceneName;
        public SceneOperation sceneOperation;
        public bool customHandling;
    }

    public enum SceneOperation : byte
    {
        Normal,
        LoadAdditive,
        UnloadAdditive
    }

    public struct CommandMessage : NetworkMessage
    {
        public uint netId;
        public byte componentIndex;
        public ushort functionHash;
        public ArraySegment<byte> payload;
    }

    public struct RpcMessage : NetworkMessage
    {
        public uint netId;
        public byte componentIndex;
        public ushort functionHash;
        public ArraySegment<byte> payload;
    }

    [Flags] public enum SpawnFlags : byte
    {
        None          = 0,
        isOwner       = 1 << 0,
        isLocalPlayer = 1 << 1
    }

    public struct SpawnMessage : NetworkMessage
    {
        public uint netId;
        public SpawnFlags spawnFlags;
        public ulong sceneId;
        public uint assetId;
        public Vector3 position;
        public Quaternion rotation;
        public Vector3 scale;
        public ArraySegment<byte> payload;

        public bool isOwner
        {
            get => spawnFlags.HasFlag(SpawnFlags.isOwner);
            set => spawnFlags = 
                value 
                ? spawnFlags | SpawnFlags.isOwner 
                : spawnFlags & ~SpawnFlags.isOwner;
        }

        public bool isLocalPlayer
        {
            get => spawnFlags.HasFlag(SpawnFlags.isLocalPlayer);
            set => spawnFlags = 
                value 
                ? spawnFlags | SpawnFlags.isLocalPlayer 
                : spawnFlags & ~SpawnFlags.isLocalPlayer;
        }
    }

    public struct ChangeOwnerMessage : NetworkMessage
    {
        public uint netId;
        public SpawnFlags spawnFlags;

        public bool isOwner
        {
            get => spawnFlags.HasFlag(SpawnFlags.isOwner);
            set => spawnFlags = 
                value 
                ? spawnFlags | SpawnFlags.isOwner 
                : spawnFlags & ~SpawnFlags.isOwner;
        }

        public bool isLocalPlayer
        {
            get => spawnFlags.HasFlag(SpawnFlags.isLocalPlayer);
            set => spawnFlags = 
                value 
                ? spawnFlags | SpawnFlags.isLocalPlayer 
                : spawnFlags & ~SpawnFlags.isLocalPlayer;
        }
    }

    public struct ObjectSpawnStartedMessage : NetworkMessage {}

    public struct ObjectSpawnFinishedMessage : NetworkMessage {}

    public struct ObjectDestroyMessage : NetworkMessage
    {
        public uint netId;
    }

    public struct ObjectHideMessage : NetworkMessage
    {
        public uint netId;
    }

    public struct EntityStateMessage : NetworkMessage
    {
        public uint netId;
        public ArraySegment<byte> payload;
    }

    public struct EntityStateMessageUnreliableBaseline : NetworkMessage
    {
        public byte baselineTick;

        public uint netId;
        public ArraySegment<byte> payload;
    }

    public struct EntityStateMessageUnreliableDelta : NetworkMessage
    {
        public byte baselineTick;

        public uint netId;
        public ArraySegment<byte> payload;
    }

    public struct NetworkPingMessage : NetworkMessage
    {
        public double localTime;

        public double predictedTimeAdjusted;

        public NetworkPingMessage(double localTime, double predictedTimeAdjusted)
        {
            this.localTime = localTime;
            this.predictedTimeAdjusted = predictedTimeAdjusted;
        }
    }

    public struct NetworkPongMessage : NetworkMessage
    {
        public double localTime;

        public double predictionErrorUnadjusted;
        public double predictionErrorAdjusted;

        public NetworkPongMessage(double localTime, double predictionErrorUnadjusted, double predictionErrorAdjusted)
        {
            this.localTime = localTime;
            this.predictionErrorUnadjusted = predictionErrorUnadjusted;
            this.predictionErrorAdjusted = predictionErrorAdjusted;
        }
    }
}
