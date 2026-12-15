using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Mirror
{
    public class Pool<T>
    {
        readonly Stack<T> objects = new Stack<T>();

        readonly Func<T> objectGenerator;

        public Pool(Func<T> objectGenerator, int initialCapacity)
        {
            this.objectGenerator = objectGenerator;

            for (int i = 0; i < initialCapacity; ++i)
                objects.Push(objectGenerator());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T Get() => objects.Count > 0 ? objects.Pop() : objectGenerator();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Return(T item)
        {
            if (item == null)
                throw new ArgumentNullException(nameof(item));

            objects.Push(item);
        }

        public int Count => objects.Count;
    }
}
