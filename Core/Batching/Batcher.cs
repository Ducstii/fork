using System;
using System.Collections.Generic;

namespace Mirror
{
    public class Batcher
    {
        readonly int threshold;

        public const int TimestampSize = sizeof(double);

        public static int MessageHeaderSize(int messageSize) =>
            Compression.VarUIntSize((ulong)messageSize);

        public static int MaxMessageOverhead(int messageSize) =>
            TimestampSize + MessageHeaderSize(messageSize);

        readonly Queue<NetworkWriterPooled> batches = new Queue<NetworkWriterPooled>();

        NetworkWriterPooled batch;
        double batchTimestamp;

        public Batcher(int threshold)
        {
            this.threshold = threshold;
        }

        public void AddMessage(ArraySegment<byte> message, double timeStamp)
        {
            if (batch != null && batchTimestamp != timeStamp)
            {
                batches.Enqueue(batch);
                batch = null;
                batchTimestamp = 0;
            }

            int headerSize = Compression.VarUIntSize((ulong)message.Count);
            int neededSize = headerSize + message.Count;

            if (batch != null &&
                batch.Position + neededSize > threshold)
            {
                batches.Enqueue(batch);
                batch = null;
                batchTimestamp = 0;
            }

            if (batch == null)
            {
                batch = NetworkWriterPool.Get();

                batch.WriteDouble(timeStamp);

                batchTimestamp = timeStamp;
            }

            Compression.CompressVarUInt(batch, (ulong)message.Count);
            batch.WriteBytes(message.Array, message.Offset, message.Count);
        }

        static void CopyAndReturn(NetworkWriterPooled batch, NetworkWriter writer)
        {
            if (writer.Position != 0)
                throw new ArgumentException($"GetBatch needs a fresh writer!");

            ArraySegment<byte> segment = batch.ToArraySegment();
            writer.WriteBytes(segment.Array, segment.Offset, segment.Count);

            NetworkWriterPool.Return(batch);
        }

        public bool GetBatch(NetworkWriter writer)
        {
            if (batches.TryDequeue(out NetworkWriterPooled first))
            {
                CopyAndReturn(first, writer);
                return true;
            }

            if (batch != null)
            {
                CopyAndReturn(batch, writer);
                batch = null;
                return true;
            }

            return false;
        }

        public void Clear()
        {
            if (batch != null)
            {
                NetworkWriterPool.Return(batch);
                batch = null;
                batchTimestamp = 0;
            }

            foreach (NetworkWriterPooled queued in batches)
                NetworkWriterPool.Return(queued);

            batches.Clear();
        }
    }
}
