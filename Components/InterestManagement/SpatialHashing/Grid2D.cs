using System.Collections.Generic;
using UnityEngine;

namespace Mirror
{
    public struct Grid2D<T>
    {
        readonly Dictionary<Vector2Int, HashSet<T>> grid;

        readonly Vector2Int[] neighbourOffsets;

        public Grid2D(int initialCapacity)
        {
            grid = new Dictionary<Vector2Int, HashSet<T>>(initialCapacity);

            neighbourOffsets = new[] {
                Vector2Int.up,
                Vector2Int.up + Vector2Int.left,
                Vector2Int.up + Vector2Int.right,
                Vector2Int.left,
                Vector2Int.zero,
                Vector2Int.right,
                Vector2Int.down,
                Vector2Int.down + Vector2Int.left,
                Vector2Int.down + Vector2Int.right
            };
        }

        public void Add(Vector2Int position, T value)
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

        void GetAt(Vector2Int position, HashSet<T> result)
        {
            if (grid.TryGetValue(position, out HashSet<T> hashSet))
            {
                foreach (T entry in hashSet)
                    result.Add(entry);
            }
        }

        public void GetWithNeighbours(Vector2Int position, HashSet<T> result)
        {
            result.Clear();

            foreach (Vector2Int offset in neighbourOffsets)
                GetAt(position + offset, result);
        }

        public void ClearNonAlloc()
        {
            foreach (HashSet<T> hashSet in grid.Values)
                hashSet.Clear();
        }
    }
}
