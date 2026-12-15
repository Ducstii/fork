using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Mirror
{
    [AddComponentMenu("Network/ Interest Management/ Spatial Hash/Hex Spatial Hash (3D)")]
    public class HexSpatialHash3DInterestManagement : InterestManagement
    {
        [Range(1, 60), Tooltip("Time interval in seconds between observer rebuilds")]
        public byte rebuildInterval = 1;

        [Range(1, 60), Tooltip("Time interval in seconds between static object rebuilds")]
        public byte staticRebuildInterval = 10;

        [Range(10, 5000), Tooltip("Radius of super hex.\nSet to 10% larger than camera far clip plane.")]
        public ushort visRange = 1100;

        [Range(10, 5000), Tooltip("Cell3D height effects all 3 layers")]
        public ushort cellHeight = 500;

        [Range(1, 100), Tooltip("Distance an object must move for updating cell positions")]
        public ushort minMoveDistance = 1;

        double lastRebuildTime;

        byte rebuildCounter = 0;

        HexGrid3D grid;

        readonly List<HashSet<NetworkIdentity>> cells = new List<HashSet<NetworkIdentity>>();

        readonly Dictionary<NetworkIdentity, (Cell3D cell, Vector3 worldPos)> lastIdentityPositions = new Dictionary<NetworkIdentity, (Cell3D, Vector3)>();

        readonly Dictionary<NetworkConnectionToClient, (Cell3D cell, Vector3 worldPos)> lastConnectionPositions = new Dictionary<NetworkConnectionToClient, (Cell3D, Vector3)>();

        readonly Cell3D[] neighborCells = new Cell3D[21];

        readonly Dictionary<NetworkConnectionToClient, HashSet<NetworkIdentity>> connectionObservers = new Dictionary<NetworkConnectionToClient, HashSet<NetworkIdentity>>();

        readonly List<NetworkIdentity> identityKeys = new List<NetworkIdentity>();

        readonly Stack<HashSet<NetworkIdentity>> cellPool = new Stack<HashSet<NetworkIdentity>>();

        readonly HashSet<NetworkIdentity> staticObjects = new HashSet<NetworkIdentity>();

        const ushort MAX_AREA = 9000;

        int minQ, maxQ, sizeQ;
        int minR, maxR, sizeR;
        int minLayer, maxLayer, layerOffset, sizeLayers;

        void Awake()
        {
            grid = new HexGrid3D(visRange, cellHeight);
            ComputeGridBounds();

            int maxSize = sizeQ * sizeR * sizeLayers;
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
            float[] zs = { -MAX_AREA, MAX_AREA };

            for (int xi = 0; xi < xs.Length; ++xi)
                for (int zi = 0; zi < zs.Length; ++zi)
                {
                    float x = xs[xi];
                    float z = zs[zi];

                    float q = (sqrt3Div3 * x - (1f / 3f) * z) / radius;
                    float r = ((2f / 3f) * z) / radius;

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

            minLayer = Mathf.FloorToInt((-MAX_AREA - cellHeight * 0.5f) / cellHeight) - 1;
            maxLayer = Mathf.FloorToInt((MAX_AREA - cellHeight * 0.5f) / cellHeight) + 1;

            layerOffset = -minLayer;
            sizeLayers = maxLayer - minLayer + 1;
        }

        void LateUpdate()
        {
            if (NetworkTime.unscaledTime - lastRebuildTime >= rebuildInterval)
            {
                foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
                    if (conn?.identity != null)
                    {
                        Vector3 position = conn.identity.transform.position;
                        if (!lastConnectionPositions.TryGetValue(conn, out (Cell3D cell, Vector3 worldPos) last) ||
                            Vector3.Distance(position, last.worldPos) >= minMoveDistance)
                        {
                            Cell3D cell = grid.WorldToCell(position);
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
                    if (conn?.identity == null || !lastConnectionPositions.TryGetValue(conn, out (Cell3D cell, Vector3 worldPos) connPos))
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
            Vector3 position = identity.transform.position;

            Cell3D newCell = grid.WorldToCell(position);

            if (Mathf.Abs(position.x) > MAX_AREA || Mathf.Abs(position.y) > MAX_AREA || Mathf.Abs(position.z) > MAX_AREA)
                return;

            if (lastIdentityPositions.TryGetValue(identity, out (Cell3D cell, Vector3 worldPos) previous))
            {
                if (Vector3.Distance(position, previous.worldPos) >= minMoveDistance || !newCell.Equals(previous.cell))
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

        void AddToCell(Cell3D cell, NetworkIdentity identity)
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
            if (!lastIdentityPositions.TryGetValue(identity, out (Cell3D cell, Vector3 worldPos) identityPos) ||
                !lastConnectionPositions.TryGetValue(newObserver, out (Cell3D cell, Vector3 worldPos) observerPos))
                return false;

            grid.GetNeighborCells(observerPos.cell, neighborCells);

            for (int i = 0; i < neighborCells.Length; i++)
                if (neighborCells[i].Equals(identityPos.cell))
                    return true;

            return false;
        }

        public override void OnRebuildObservers(NetworkIdentity identity, HashSet<NetworkConnectionToClient> newObservers)
        {
            if (!lastIdentityPositions.TryGetValue(identity, out (Cell3D cell, Vector3 worldPos) identityPos))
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
            if (lastIdentityPositions.TryGetValue(identity, out (Cell3D cell, Vector3 worldPos) pos))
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

        int GetCellIndex(Cell3D cell)
        {
            int qOffset = cell.q - minQ;
            int rOffset = cell.r - minR;
            int layer = cell.layer + layerOffset;

            if (qOffset < 0 || qOffset >= sizeQ ||
                rOffset < 0 || rOffset >= sizeR ||
                layer < 0 || layer >= sizeLayers)
                return -1;

            return qOffset + rOffset * sizeQ + layer * sizeQ * sizeR;
        }

#if UNITY_EDITOR

        void OnDrawGizmos()
        {
            if (NetworkClient.localPlayer == null) return;

            if (grid == null)
                grid = new HexGrid3D(visRange, cellHeight);

            Vector3 playerPosition = NetworkClient.localPlayer.transform.position;

            Cell3D playerCell = grid.WorldToCell(playerPosition);

            grid.GetNeighborCells(playerCell, neighborCells);

            Gizmos.color = Color.cyan;

            for (int i = 0; i < neighborCells.Length; i++)
            {
                Vector3 worldPos = grid.CellToWorld(neighborCells[i]);

                int relativeLayer = neighborCells[i].layer - playerCell.layer;

                grid.DrawHexGizmo(worldPos, grid.cellRadius, grid.cellHeight, relativeLayer);
            }
        }

#endif
    }
}
