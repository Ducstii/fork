using System.Runtime.CompilerServices;

namespace Mirror
{
    public static class NetworkWriterPool
    {
        static readonly Pool<NetworkWriterPooled> Pool = new Pool<NetworkWriterPooled>(
            () => new NetworkWriterPooled(),
            1000
        );

        public static int Count => Pool.Count;

        public static NetworkWriterPooled Get()
        {
            NetworkWriterPooled writer = Pool.Get();
            writer.Reset();
            return writer;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Return(NetworkWriterPooled writer)
        {
            Pool.Return(writer);
        }
    }
}
