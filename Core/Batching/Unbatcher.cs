using System;
using System.Collections.Generic;

namespace Mirror
{
    [Serializable]
    public class Unbatcher
    {
        readonly Queue<NetworkWriterPooled> batches = new Queue<NetworkWriterPooled>();

        public int BatchesCount => batches.Count;

        public void Clear()
        {
            while (batches.Count > 0)
            {
                NetworkWriterPooled writer = batches.Dequeue();
                NetworkWriterPool.Return(writer);
            }
#if UNITY_2021_3_OR_NEWER
            reader.SetBuffer(Array.Empty<byte>());
#else
            reader.SetBuffer(new ArraySegment<byte>(Array.Empty<byte>()));
#endif
        }

        readonly NetworkReader reader = new NetworkReader(new byte[0]);

        double readerRemoteTimeStamp;

        void StartReadingBatch(NetworkWriterPooled batch)
        {
            reader.SetBuffer(batch.ToArraySegment());

            readerRemoteTimeStamp = reader.ReadDouble();
        }

        public bool AddBatch(ArraySegment<byte> batch)
        {
            if (batch.Count < Batcher.TimestampSize)
                return false;

            NetworkWriterPooled writer = NetworkWriterPool.Get();
            writer.WriteBytes(batch.Array, batch.Offset, batch.Count);

            if (batches.Count == 0)
                StartReadingBatch(writer);

            batches.Enqueue(writer);
            return true;
        }

        public bool GetNextMessage(out ArraySegment<byte> message, out double remoteTimeStamp)
        {
            message = default;
            remoteTimeStamp = 0;

            if (batches.Count == 0)
                return false;

            if (reader.Capacity == 0)
                return false;

            if (reader.Remaining == 0)
            {
                NetworkWriterPooled writer = batches.Dequeue();
                NetworkWriterPool.Return(writer);

                if (batches.Count > 0)
                {
                    NetworkWriterPooled next = batches.Peek();
                    StartReadingBatch(next);
                }
                else return false;
            }

            remoteTimeStamp = readerRemoteTimeStamp;

            if (reader.Remaining == 0)
                return false;

            ulong rawSize = Compression.DecompressVarUInt(reader);

            if (rawSize > int.MaxValue)
            {
                Clear();
                throw new InvalidOperationException($"GetNextMessage: size prefix {rawSize} exceeds int.MaxValue. All batches cleared.");
            }

            int size = (int)rawSize;

            if (reader.Remaining < size)
            {
                Clear();
                throw new InvalidOperationException($"GetNextMessage: malformed batch with message size {size} > remaining {reader.Remaining}. All batches cleared.");
            }

            message = reader.ReadBytesSegment(size);
            return true;
        }
    }
}
