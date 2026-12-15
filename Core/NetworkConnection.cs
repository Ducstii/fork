using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Mirror
{
    [Serializable]
    public abstract class NetworkConnection
    {
        public const int LocalConnectionId = 0;

        public bool isAuthenticated;

        [NonSerialized]
        public object authenticationData;

        public bool isReady;

        public float lastMessageTime;

        public NetworkIdentity identity { get; internal set; }

        public readonly HashSet<NetworkIdentity> owned = new HashSet<NetworkIdentity>();

        protected Dictionary<int, Batcher> batches = new Dictionary<int, Batcher>();

        public double remoteTimeStamp { get; internal set; }

        internal NetworkConnection()
        {
            lastMessageTime = Time.time;
        }

        protected Batcher GetBatchForChannelId(int channelId)
        {
            Batcher batch;
            if (!batches.TryGetValue(channelId, out batch))
            {
                int threshold = Transport.active.GetBatchThreshold(channelId);

                batch = new Batcher(threshold);
                batches[channelId] = batch;
            }
            return batch;
        }

        public void Send<T>(T message, int channelId = Channels.Reliable)
            where T : struct, NetworkMessage
        {
            using (NetworkWriterPooled writer = NetworkWriterPool.Get())
            {
                NetworkMessages.Pack(message, writer);

                int max = NetworkMessages.MaxMessageSize(channelId);
                if (writer.Position > max)
                {
                    Debug.LogError($"NetworkConnection.Send: message of type {typeof(T)} with a size of {writer.Position} bytes is larger than the max allowed message size in one batch: {max}.\nThe message was dropped, please make it smaller.");
                    return;
                }

                NetworkDiagnostics.OnSend(message, channelId, writer.Position, 1);
                Send(writer.ToArraySegment(), channelId);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal virtual void Send(ArraySegment<byte> segment, int channelId = Channels.Reliable)
        {
            GetBatchForChannelId(channelId).AddMessage(segment, NetworkTime.localTime);
        }

        protected abstract void SendToTransport(ArraySegment<byte> segment, int channelId = Channels.Reliable);

        internal virtual void Update()
        {
            foreach (KeyValuePair<int, Batcher> kvp in batches)
            {
                using (NetworkWriterPooled writer = NetworkWriterPool.Get())
                {
                    while (kvp.Value.GetBatch(writer))
                    {
                        ArraySegment<byte> segment = writer.ToArraySegment();

                        SendToTransport(segment, kvp.Key);

                        writer.Position = 0;
                    }
                }
            }
        }

        internal virtual bool IsAlive(float timeout) => Time.time - lastMessageTime < timeout;

        public abstract void Disconnect();

        public virtual void Cleanup()
        {
            foreach (Batcher batcher in batches.Values)
            {
                batcher.Clear();
            }
        }
    }
}
