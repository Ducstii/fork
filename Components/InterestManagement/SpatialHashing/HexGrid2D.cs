using UnityEngine;

namespace Mirror
{
    internal class HexGrid2D
    {
        internal float cellRadius;

        Vector2 originOffset;

        readonly float sqrt3Div3;
        readonly float oneDiv3;
        readonly float twoDiv3;
        readonly float sqrt3;
        readonly float sqrt3Div2;

        internal HexGrid2D(ushort visRange)
        {
            cellRadius = visRange / 2f;

            originOffset = Vector2.zero;

            sqrt3Div3 = Mathf.Sqrt(3) / 3f;
            oneDiv3 = 1f / 3f;
            twoDiv3 = 2f / 3f;
            sqrt3 = Mathf.Sqrt(3);
            sqrt3Div2 = Mathf.Sqrt(3) / 2f;
        }

        static readonly Cell2D[] neighborCellsBase = new Cell2D[]
        {
            new Cell2D(0, 0),
            new Cell2D(1, -1),
            new Cell2D(1, 0),
            new Cell2D(0, 1),
            new Cell2D(-1, 1),
            new Cell2D(-1, 0),
            new Cell2D(0, -1)
        };

        internal Vector2 CellToWorld(Cell2D cell)
        {
            float x = cellRadius * (sqrt3 * cell.q + sqrt3Div2 * cell.r);
            float z = cellRadius * (1.5f * cell.r);

            return new Vector2(x, z) - originOffset;
        }

        internal Cell2D WorldToCell(Vector2 position)
        {
            position += originOffset;

            float q = (sqrt3Div3 * position.x - oneDiv3 * position.y) / cellRadius;
            float r = (twoDiv3 * position.y) / cellRadius;

            return RoundToCell(q, r);
        }

        Cell2D RoundToCell(float q, float r)
        {
            float s = -q - r;
            int qInt = Mathf.RoundToInt(q);
            int rInt = Mathf.RoundToInt(r);
            int sInt = Mathf.RoundToInt(s);

            float qDiff = Mathf.Abs(q - qInt);
            float rDiff = Mathf.Abs(r - rInt);
            float sDiff = Mathf.Abs(s - sInt);

            if (qDiff > rDiff && qDiff > sDiff)
                qInt = -rInt - sInt;
            else if (rDiff > sDiff)
                rInt = -qInt - sInt;

            return new Cell2D(qInt, rInt);
        }

        internal void GetNeighborCells(Cell2D center, Cell2D[] neighbors)
        {
            if (neighbors.Length != 7)
                throw new System.ArgumentException("Neighbor array must have exactly 7 elements");

            for (int i = 0; i < neighborCellsBase.Length; i++)
            {
                neighbors[i] = new Cell2D(
                    center.q + neighborCellsBase[i].q,
                    center.r + neighborCellsBase[i].r
                );
            }
        }

#if UNITY_EDITOR
        internal void DrawHexGizmo(Vector3 center, float radius, HexSpatialHash2DInterestManagement.CheckMethod checkMethod)
        {
            const int segments = 6;

            Vector3[] corners = new Vector3[segments];

            for (int i = 0; i < segments; i++)
            {
                float angle = 2 * Mathf.PI / segments * i + Mathf.PI / 2;

                if (checkMethod == HexSpatialHash2DInterestManagement.CheckMethod.XZ_FOR_3D)
                {
                    corners[i] = center + new Vector3(radius * Mathf.Cos(angle), 0, radius * Mathf.Sin(angle));
                }
                else
                {
                    corners[i] = center + new Vector3(radius * Mathf.Cos(angle), radius * Mathf.Sin(angle), 0);
                }
            }

            for (int i = 0; i < segments; i++)
            {
                Vector3 cornerA = corners[i];
                Vector3 cornerB = corners[(i + 1) % segments];
                Gizmos.DrawLine(cornerA, cornerB);
            }
        }
#endif
    }

    internal struct Cell2D
    {
        internal readonly int q;
        internal readonly int r;

        internal Cell2D(int q, int r)
        {
            this.q = q;
            this.r = r;
        }

        public override bool Equals(object obj) =>
            obj is Cell2D other && q == other.q && r == other.r;

        public override int GetHashCode() => (q << 16) ^ r;
    }
}