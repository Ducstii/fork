using System;
using System.Runtime.CompilerServices;

namespace Mirror
{
    public static class NetworkReaderPool
    {
        static readonly Pool<NetworkReaderPooled> Pool = new Pool<NetworkReaderPooled>(
            () => new NetworkReaderPooled(new byte[]{}),
            1000
        );

        public static int Count => Pool.Count;

        public static NetworkReaderPooled Get(byte[] bytes)
        {
            NetworkReaderPooled reader = Pool.Get();
            reader.SetBuffer(bytes);
            return reader;
        }

        public static NetworkReaderPooled Get(ArraySegment<byte> segment)
        {
            NetworkReaderPooled reader = Pool.Get();
            reader.SetBuffer(segment);
            return reader;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Return(NetworkReaderPooled reader)
        {
            Pool.Return(reader);
        }
    }
}
