using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Mirror
{
    [AddComponentMenu("Network/ Interest Management/ Spatial Hash/Hex Spatial Hash (2D)")]
    public class HexSpatialHash2DInterestManagement : InterestManagement
    {
        [Range(1, 60), Tooltip("Time interval in seconds between observer rebuilds")]
        public byte rebuildInterval = 1;

        [Range(1, 60), Tooltip("Time interval in seconds between static object rebuilds")]
        public byte staticRebuildInterval = 10;

        [Range(10, 5000), Tooltip("Radius of super hex.\nSet to 10% larger than camera far clip plane.")]
        public ushort visRange = 1100;

        [Range(1, 100), Tooltip("Distance an object must move for updating cell positions")]
        public ushort minMoveDistance = 1;

        [Tooltip("Spatial Hashing supports XZ for 3D games or XY for 2D games.")]
        public CheckMethod checkMethod = CheckMethod.XZ_FOR_3D;

        double lastRebuildTime;

        byte rebuildCounter = 0;

        HexGrid2D grid;

        readonly List<HashSet<NetworkIdentity>> cells = new List<HashSet<NetworkIdentity>>();

        readonly Dictionary<NetworkIdentity, (Cell2D cell, Vector2 worldPos)> lastIdentityPositions = new Dictionary<NetworkIdentity, (Cell2D, Vector2)>();

        readonly Dictionary<NetworkConnectionToClient, (Cell2D cell, Vector2 worldPos)> lastConnectionPositions = new Dictionary<NetworkConnectionToClient, (Cell2D, Vector2)>();

        readonly Cell2D[] neighborCells = new Cell2D[7];

        readonly Dictionary<NetworkConnectionToClient, HashSet<NetworkIdentity>> connectionObservers = new Dictionary<NetworkConnectionToClient, HashSet<NetworkIdentity>>();

        readonly List<NetworkIdentity> identityKeys = new List<NetworkIdentity>();

        readonly Stack<HashSet<NetworkIdentity>> cellPool = new Stack<HashSet<NetworkIdentity>>();

        readonly HashSet<NetworkIdentity> staticObjects = new HashSet<NetworkIdentity>();

        const ushort MAX_AREA = 9000;

        int minQ, maxQ, sizeQ;
        int minR, maxR, sizeR;

        public enum CheckMethod
        {
            XZ_FOR_3D,
            XY_FOR_2D
        }

        void Awake()
        {
            grid = new HexGrid2D(visRange);
            ComputeGridBounds();

            int maxSize = sizeQ * sizeR;
            cells.Clear();
            cells.Capacity = maxSize;
            for (int i = 0; i < maxSize; ++i)
                cells.Add(null);
        }

        void ComputeGridBounds()
        {
            float radius = visRange * 0.5f;
            float sqrt3Div3 = Mathf.Sqrt(3f) / 3f;

            float qMinF = float.PositiveInfinity;
            float qMaxF = float.NegativeInfinity;
            float rMinF = float.PositiveInfinity;
            float rMaxF = float.NegativeInfinity;

            float[] xs = { -MAX_AREA, MAX_AREA };
            float[] ys = { -MAX_AREA, MAX_AREA };

            for (int xi = 0; xi < xs.Length; ++xi)
                for (int yi = 0; yi < ys.Length; ++yi)
                {
                    float x = xs[xi];
                    float y = ys[yi];

                    float q = (sqrt3Div3 * x - (1f / 3f) * y) / radius;
                    float r = ((2f / 3f) * y) / radius;

                    qMinF = Mathf.Min(qMinF, q);
                    qMaxF = Mathf.Max(qMaxF, q);
                    rMinF = Mathf.Min(rMinF, r);
                    rMaxF = Mathf.Max(rMaxF, r);
                }

            minQ = Mathf.FloorToInt(qMinF) - 1;
            maxQ = Mathf.CeilToInt(qMaxF) + 1;
            minR = Mathf.FloorToInt(rMinF) - 1;
            maxR = Mathf.CeilToInt(rMaxF) + 1;

            sizeQ = maxQ - minQ + 1;
            sizeR = maxR - minR + 1;
        }

        Vector2 ProjectToGrid(Vector3 position) =>
            checkMethod == CheckMethod.XZ_FOR_3D
            ? new Vector2(position.x, position.z)
            : new Vector2(position.x, position.y);

        void LateUpdate()
        {
            if (NetworkTime.unscaledTime - lastRebuildTime >= rebuildInterval)
            {
                foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
                    if (conn?.identity != null)
                    {
                        Vector2 position = ProjectToGrid(conn.identity.transform.position);
                        if (!lastConnectionPositions.TryGetValue(conn, out (Cell2D cell, Vector2 worldPos) last) ||
                            Vector2.Distance(position, last.worldPos) >= minMoveDistance)
                        {
                            Cell2D cell = grid.WorldToCell(position);
                            lastConnectionPositions[conn] = (cell, position);
                        }
                    }

                identityKeys.Clear();
                identityKeys.AddRange(lastIdentityPositions.Keys);

                bool updateStatic = rebuildCounter >= staticRebuildInterval;
                foreach (NetworkIdentity identity in identityKeys)
                    if (updateStatic || !staticObjects.Contains(identity))
                        UpdateIdentityPosition(identity);

                if (updateStatic)
                    rebuildCounter = 0;
                else
                    rebuildCounter++;

                connectionObservers.Clear();
                foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
                {
                    if (conn?.identity == null || !lastConnectionPositions.TryGetValue(conn, out (Cell2D cell, Vector2 worldPos) connPos))
                        continue;

                    grid.GetNeighborCells(connPos.cell, neighborCells);

                    HashSet<NetworkIdentity> observers = new HashSet<NetworkIdentity>();
                    connectionObservers[conn] = observers;

                    for (int i = 0; i < neighborCells.Length; i++)
                    {
                        int index = GetCellIndex(neighborCells[i]);
                        if (index >= 0 && index < cells.Count && cells[index] != null)
                        {
                            foreach (NetworkIdentity identity in cells[index])
                                observers.Add(identity);
                        }
                    }
                }

                base.RebuildAll();

                lastRebuildTime = NetworkTime.unscaledTime;
            }
        }

        public override void OnSpawned(NetworkIdentity identity)
        {
            UpdateIdentityPosition(identity);

            Renderer[] renderers = identity.gameObject.GetComponentsInChildren<Renderer>();
            if (renderers.Any(r => r.isPartOfStaticBatch))
                staticObjects.Add(identity);
        }

        void UpdateIdentityPosition(NetworkIdentity identity)
        {
            Vector2 position = ProjectToGrid(identity.transform.position);

            Cell2D newCell = grid.WorldToCell(position);

            if (Mathf.Abs(position.x) > MAX_AREA || Mathf.Abs(position.y) > MAX_AREA)
                return;

            if (lastIdentityPositions.TryGetValue(identity, out (Cell2D cell, Vector2 worldPos) previous))
            {
                if (Vector2.Distance(position, previous.worldPos) >= minMoveDistance || !newCell.Equals(previous.cell))
                {
                    if (!newCell.Equals(previous.cell))
                    {
                        int oldIndex = GetCellIndex(previous.cell);
                        if (oldIndex >= 0 && oldIndex < cells.Count && cells[oldIndex] != null)
                            cells[oldIndex].Remove(identity);
                        AddToCell(newCell, identity);
                    }
                    lastIdentityPositions[identity] = (newCell, position);
                }
            }
            else
            {
                AddToCell(newCell, identity);
                lastIdentityPositions[identity] = (newCell, position);
            }
        }

        void AddToCell(Cell2D cell, NetworkIdentity identity)
        {
            int index = GetCellIndex(cell);
            if (index < 0 || index >= cells.Count)
                return;

            if (cells[index] == null)
                cells[index] = cellPool.Count > 0 ? cellPool.Pop() : new HashSet<NetworkIdentity>();

            cells[index].Add(identity);
        }

        public override bool OnCheckObserver(NetworkIdentity identity, NetworkConnectionToClient newObserver)
        {
            if (!lastIdentityPositions.TryGetValue(identity, out (Cell2D cell, Vector2 worldPos) identityPos) ||
                !lastConnectionPositions.TryGetValue(newObserver, out (Cell2D cell, Vector2 worldPos) observerPos))
                return false;

            grid.GetNeighborCells(observerPos.cell, neighborCells);

            for (int i = 0; i < neighborCells.Length; i++)
                if (neighborCells[i].Equals(identityPos.cell))
                    return true;

            return false;
        }

        public override void OnRebuildObservers(NetworkIdentity identity, HashSet<NetworkConnectionToClient> newObservers)
        {
            if (!lastIdentityPositions.TryGetValue(identity, out (Cell2D cell, Vector2 worldPos) identityPos))
                return;

            foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
            {
                if (conn?.identity == null)
                    continue;

                if (connectionObservers.TryGetValue(conn, out HashSet<NetworkIdentity> observers) && observers.Contains(identity))
                    newObservers.Add(conn);
            }
        }

        public override void ResetState()
        {
            lastRebuildTime = 0;
            for (int i = 0; i < cells.Count; i++)
                if (cells[i] != null)
                {
                    cells[i].Clear();
                    cellPool.Push(cells[i]);
                    cells[i] = null;
                }

            lastIdentityPositions.Clear();
            lastConnectionPositions.Clear();
            connectionObservers.Clear();
            identityKeys.Clear();
            staticObjects.Clear();
            rebuildCounter = 0;
        }

        public override void OnDestroyed(NetworkIdentity identity)
        {
            if (lastIdentityPositions.TryGetValue(identity, out (Cell2D cell, Vector2 worldPos) pos))
            {
                int index = GetCellIndex(pos.cell);
                if (index >= 0 && index < cells.Count && cells[index] != null)
                {
                    cells[index].Remove(identity);
                    if (cells[index].Count == 0)
                    {
                        cellPool.Push(cells[index]);
                        cells[index] = null;
                    }
                }
                lastIdentityPositions.Remove(identity);
                staticObjects.Remove(identity);
            }
        }

        int GetCellIndex(Cell2D cell)
        {
            int qOffset = cell.q - minQ;
            int rOffset = cell.r - minR;

            if (qOffset < 0 || qOffset >= sizeQ ||
                rOffset < 0 || rOffset >= sizeR)
                return -1;

            return qOffset + rOffset * sizeQ;
        }

#if UNITY_EDITOR
        void OnDrawGizmos()
        {
            if (NetworkClient.localPlayer == null) return;

            if (grid == null)
                grid = new HexGrid2D(visRange);

            Vector3 playerPosition = NetworkClient.localPlayer.transform.position;

            Vector2 projectedPos = ProjectToGrid(playerPosition);
            Cell2D playerCell = grid.WorldToCell(projectedPos);

            grid.GetNeighborCells(playerCell, neighborCells);

            Gizmos.color = Color.cyan;

            for (int i = 0; i < neighborCells.Length; i++)
            {
                Vector2 worldPos2D = grid.CellToWorld(neighborCells[i]);

                Vector3 worldPos = checkMethod == CheckMethod.XZ_FOR_3D
                    ? new Vector3(worldPos2D.x, 0, worldPos2D.y)
                    : new Vector3(worldPos2D.x, worldPos2D.y, 0);

                grid.DrawHexGizmo(worldPos, grid.cellRadius, checkMethod);
            }
        }
#endif
    }
}