using System.Collections.Generic;
using UnityEngine;

namespace Mirror
{
    public struct Grid3D<T>
    {
        readonly Dictionary<Vector3Int, HashSet<T>> grid;

        readonly Vector3Int[] neighbourOffsets;

        public Grid3D(int initialCapacity)
        {
            grid = new Dictionary<Vector3Int, HashSet<T>>(initialCapacity);

            neighbourOffsets = new Vector3Int[9 * 3];
            int i = 0;
            for (int x = -1; x <= 1; x++)
            {
                for (int y = -1; y <= 1; y++)
                {
                    for (int z = -1; z <= 1; z++)
                    {
                        neighbourOffsets[i] = new Vector3Int(x, y, z);
                        i += 1;
                    }
                }
            }
        }

        public void Add(Vector3Int position, T value)
        {
            if (!grid.TryGetValue(position, out HashSet<T> hashSet))
            {
#if !UNITY_2021_3_OR_NEWER
                hashSet = new HashSet<T>();
#else
                hashSet = new HashSet<T>(128);
#endif
                grid[position] = hashSet;
            }

            hashSet.Add(value);
        }

        void GetAt(Vector3Int position, HashSet<T> result)
        {
            if (grid.TryGetValue(position, out HashSet<T> hashSet))
            {
                foreach (T entry in hashSet)
                    result.Add(entry);
            }
        }

        public void GetWithNeighbours(Vector3Int position, HashSet<T> result)
        {
            result.Clear();

            foreach (Vector3Int offset in neighbourOffsets)
                GetAt(position + offset, result);
        }

        public void ClearNonAlloc()
        {
            foreach (HashSet<T> hashSet in grid.Values)
                hashSet.Clear();
        }
    }
}
