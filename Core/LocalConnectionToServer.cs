using System;
using System.Collections.Generic;
using UnityEngine;

namespace Mirror
{
    public class LocalConnectionToServer : NetworkConnectionToServer
    {
        internal LocalConnectionToClient connectionToClient;

        internal readonly Queue<NetworkWriterPooled> queue = new Queue<NetworkWriterPooled>();

        bool connectedEventPending;
        bool disconnectedEventPending;
        internal void QueueConnectedEvent() => connectedEventPending = true;
        internal void QueueDisconnectedEvent() => disconnectedEventPending = true;

        internal override void Send(ArraySegment<byte> segment, int channelId = Channels.Reliable)
        {
            if (segment.Count == 0)
            {
                Debug.LogError("LocalConnection.SendBytes cannot send zero bytes");
                return;
            }

            NetworkWriterPooled writer = NetworkWriterPool.Get();
            writer.WriteBytes(segment.Array, segment.Offset, segment.Count);
            connectionToClient.queue.Enqueue(writer);
        }

        internal override void Update()
        {
            base.Update();

            if (connectedEventPending)
            {
                connectedEventPending = false;
                NetworkClient.OnConnectedEvent?.Invoke();
            }

            while (queue.Count > 0)
            {
                NetworkWriterPooled writer = queue.Dequeue();
                ArraySegment<byte> message = writer.ToArraySegment();

                Batcher batcher = GetBatchForChannelId(Channels.Reliable);
                batcher.AddMessage(message, NetworkTime.localTime);

                using (NetworkWriterPooled batchWriter = NetworkWriterPool.Get())
                {
                    if (batcher.GetBatch(batchWriter))
                    {
                        NetworkClient.OnTransportData(batchWriter.ToArraySegment(), Channels.Reliable);
                    }
                }

                NetworkWriterPool.Return(writer);
            }

            if (disconnectedEventPending)
            {
                disconnectedEventPending = false;
                NetworkClient.OnDisconnectedEvent?.Invoke();
            }
        }

        internal void DisconnectInternal()
        {
            isReady = false;
            NetworkClient.ready = false;
        }

        public override void Disconnect()
        {
            connectionToClient.DisconnectInternal();
            DisconnectInternal();

            NetworkServer.RemoveLocalConnection();

            NetworkClient.OnTransportDisconnected();
        }

        internal override bool IsAlive(float timeout) => true;
    }
}
