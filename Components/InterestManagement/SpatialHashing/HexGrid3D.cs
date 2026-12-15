using UnityEngine;

namespace Mirror
{
    internal class HexGrid3D
    {
        internal float cellRadius;

        internal float cellHeight;

        Vector3 originOffset;

        readonly float sqrt3Div3;
        readonly float oneDiv3;
        readonly float twoDiv3;
        readonly float sqrt3;
        readonly float sqrt3Div2;

        internal HexGrid3D(ushort visRange, ushort height)
        {
            cellRadius = visRange / 2f;

            cellHeight = height;

            originOffset = new Vector3(0, -cellHeight / 2, 0);

            sqrt3Div3 = Mathf.Sqrt(3) / 3f;
            oneDiv3 = 1f / 3f;
            twoDiv3 = 2f / 3f;
            sqrt3 = Mathf.Sqrt(3);
            sqrt3Div2 = Mathf.Sqrt(3) / 2f;
        }

        static readonly Cell3D[] neighborCellsBase = new Cell3D[]
        {
            new Cell3D(0, 0, 0),
            new Cell3D(0, 0, 1),
            new Cell3D(1, -1, 1), new Cell3D(1, 0, 1), new Cell3D(0, 1, 1),
            new Cell3D(-1, 1, 1), new Cell3D(-1, 0, 1), new Cell3D(0, -1, 1),
            new Cell3D(1, -1, 0), new Cell3D(1, 0, 0), new Cell3D(0, 1, 0),
            new Cell3D(-1, 1, 0), new Cell3D(-1, 0, 0), new Cell3D(0, -1, 0),
            new Cell3D(0, 0, -1),
            new Cell3D(1, -1, -1), new Cell3D(1, 0, -1), new Cell3D(0, 1, -1),
            new Cell3D(-1, 1, -1), new Cell3D(-1, 0, -1), new Cell3D(0, -1, -1)
        };

        internal Vector3 CellToWorld(Cell3D cell)
        {
            float x = cellRadius * (sqrt3 * cell.q + sqrt3Div2 * cell.r);
            float z = cellRadius * (1.5f * cell.r);

            float y = cell.layer * cellHeight + cellHeight / 2;

            return new Vector3(x, y, z) - originOffset;
        }

        internal Cell3D WorldToCell(Vector3 position)
        {
            position += originOffset;

            int layer = Mathf.FloorToInt(position.y / cellHeight);

            float q = (sqrt3Div3 * position.x - oneDiv3 * position.z) / cellRadius;
            float r = (twoDiv3 * position.z) / cellRadius;

            return RoundToCell(q, r, layer);
        }

        Cell3D RoundToCell(float q, float r, int layer)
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

            return new Cell3D(qInt, rInt, layer);
        }

        internal void GetNeighborCells(Cell3D center, Cell3D[] neighbors)
        {
            if (neighbors.Length != 21)
                throw new System.ArgumentException("Neighbor array must have exactly 21 elements");

            for (int i = 0; i < neighborCellsBase.Length; i++)
            {
                neighbors[i] = new Cell3D(
                    center.q + neighborCellsBase[i].q,
                    center.r + neighborCellsBase[i].r,
                    center.layer + neighborCellsBase[i].layer
                );
            }
        }

#if UNITY_EDITOR

        internal void DrawHexGizmo(Vector3 center, float radius, float height, int relativeLayer)
        {
            const int segments = 6;

            Vector3[] corners = new Vector3[segments];

            for (int i = 0; i < segments; i++)
            {
                float angle = 2 * Mathf.PI / segments * i + Mathf.PI / 2;

                corners[i] = center + new Vector3(radius * Mathf.Cos(angle), 0, radius * Mathf.Sin(angle));
            }

            Color gizmoColor;
            switch (relativeLayer)
            {
                case 1:
                    gizmoColor = Color.green;
                    break;
                case 0:
                    gizmoColor = Color.cyan;
                    break;
                case -1:
                    gizmoColor = Color.yellow;
                    break;
                default:
                    gizmoColor = Color.red;
                    break;
            }

            Color previousColor = Gizmos.color;

            Gizmos.color = gizmoColor;

            for (int i = 0; i < segments; i++)
            {
                Vector3 cornerA = corners[i];

                Vector3 cornerB = corners[(i + 1) % segments];

                Vector3 cornerATop = cornerA + Vector3.up * (height / 2);
                Vector3 cornerBTop = cornerB + Vector3.up * (height / 2);
                Vector3 cornerABottom = cornerA - Vector3.up * (height / 2);
                Vector3 cornerBBottom = cornerB - Vector3.up * (height / 2);

                Gizmos.DrawLine(cornerATop, cornerBTop);
                Gizmos.DrawLine(cornerBTop, cornerBBottom);
                Gizmos.DrawLine(cornerBBottom, cornerABottom);
                Gizmos.DrawLine(cornerABottom, cornerATop);
            }

            Gizmos.color = previousColor;
        }

#endif
    }

    internal struct HexOffset
    {
        internal int qOffset;
        internal int rOffset;

        internal HexOffset(int q, int r)
        {
            qOffset = q;
            rOffset = r;
        }
    }

    internal struct Cell3D
    {
        internal readonly int q;
        internal readonly int r;
        internal readonly int layer;

        internal Cell3D(int q, int r, int layer)
        {
            this.q = q;
            this.r = r;
            this.layer = layer;
        }

        public override bool Equals(object obj) =>
            obj is Cell3D other
            && q == other.q
            && r == other.r
            && layer == other.layer;

        public override int GetHashCode() => (q << 16) ^ (r << 8) ^ layer;
    }
}
