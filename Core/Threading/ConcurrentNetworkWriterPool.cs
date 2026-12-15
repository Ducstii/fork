using System.Runtime.CompilerServices;

namespace Mirror
{
    public static class ConcurrentNetworkWriterPool
    {
        public const int InitialCapacity = 1000;


        static readonly ConcurrentPool<ConcurrentNetworkWriterPooled> pool =
            new ConcurrentPool<ConcurrentNetworkWriterPooled>(
                () => new ConcurrentNetworkWriterPooled(),
                InitialCapacity
            );

        public static int Count => pool.Count;

        public static ConcurrentNetworkWriterPooled Get()
        {
            ConcurrentNetworkWriterPooled writer = pool.Get();
            writer.Position = 0;
            return writer;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Return(ConcurrentNetworkWriterPooled writer)
        {
            pool.Return(writer);
        }
    }
}
