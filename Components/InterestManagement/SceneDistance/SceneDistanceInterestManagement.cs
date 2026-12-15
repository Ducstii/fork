using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mirror
{
    [AddComponentMenu("Network/ Interest Management/ Scene/Scene Distance Interest Management")]
    public class SceneDistanceInterestManagement : InterestManagement
    {
        [Tooltip("The maximum range that objects will be visible at. Add DistanceInterestManagementCustomRange onto NetworkIdentities for custom ranges.")]
        public int visRange = 500;

        [Tooltip("Minimum distance an object has to move before we rebuild observers for it. This is a performance optimization to avoid rebuilding observers every frame for objects that are moving but haven't moved far enough to change their visibility.")]
        [Range(0.1f, 100f)]
        public float minMoveDistance = 0.1f;

        [Tooltip("Rebuild all in seconds.")]
        [Range(1, 60)]
        public float rebuildInterval = 1;
        double lastRebuildTime;

        [Tooltip("Rebuild static objects every nth rebuild interval.\nThis is a performance optimization to avoid rebuilding observers every regular interval for static objects that haven't moved.")]
        [Range(1, 60)]
        public byte staticRebuildInterval = 10;
        byte rebuildCounter = 0;

        readonly Dictionary<NetworkIdentity, DistanceInterestManagementCustomRange> CustomRanges = new Dictionary<NetworkIdentity, DistanceInterestManagementCustomRange>();

        readonly List<(NetworkConnectionToClient conn, Vector3 pos)> cachedConnections = new List<(NetworkConnectionToClient, Vector3)>();

        readonly Dictionary<NetworkIdentity, Vector3> lastIdentityPositions = new Dictionary<NetworkIdentity, Vector3>();

        readonly HashSet<NetworkIdentity> dirtyIdentities = new HashSet<NetworkIdentity>();

        readonly HashSet<NetworkIdentity> staticObjects = new HashSet<NetworkIdentity>();

        readonly Dictionary<Scene, HashSet<NetworkIdentity>> sceneObjects =
            new Dictionary<Scene, HashSet<NetworkIdentity>>();

        readonly Dictionary<NetworkIdentity, Scene> lastObjectScene =
            new Dictionary<NetworkIdentity, Scene>();

        HashSet<Scene> dirtyScenes = new HashSet<Scene>();

        [ServerCallback]
        int GetVisRange(NetworkIdentity identity)
        {
            return CustomRanges.TryGetValue(identity, out DistanceInterestManagementCustomRange custom) ? custom.visRange : visRange;
        }

        [ServerCallback]
        public override void ResetState()
        {
            lastRebuildTime = 0D;
            CustomRanges.Clear();
            cachedConnections.Clear();
            staticObjects.Clear();
            lastIdentityPositions.Clear();
            dirtyIdentities.Clear();
            sceneObjects.Clear();
            lastObjectScene.Clear();
            dirtyScenes.Clear();
            rebuildCounter = 0;
        }

        [ServerCallback]
        public override void OnSpawned(NetworkIdentity identity)
        {
            if (identity.TryGetComponent(out DistanceInterestManagementCustomRange custom))
                CustomRanges[identity] = custom;

            if (identity.GetComponentsInChildren<Renderer>().Any(r => r.isPartOfStaticBatch))
                staticObjects.Add(identity);

            Scene currentScene = identity.gameObject.scene;
            lastObjectScene[identity] = currentScene;
            lastIdentityPositions[identity] = identity.transform.position;
            dirtyIdentities.Add(identity);

            if (!sceneObjects.TryGetValue(currentScene, out HashSet<NetworkIdentity> objects))
            {
                objects = new HashSet<NetworkIdentity>();
                sceneObjects.Add(currentScene, objects);
            }

            objects.Add(identity);
        }

        [ServerCallback]
        public override void OnDestroyed(NetworkIdentity identity)
        {
            CustomRanges.Remove(identity);
            lastIdentityPositions.Remove(identity);
            dirtyIdentities.Remove(identity);
            staticObjects.Remove(identity);

            if (lastObjectScene.TryGetValue(identity, out Scene currentScene))
            {
                lastObjectScene.Remove(identity);
                if (sceneObjects.TryGetValue(currentScene, out HashSet<NetworkIdentity> objects) && objects.Remove(identity))
                    dirtyScenes.Add(currentScene);
            }
        }

        [ServerCallback]
        void LateUpdate()
        {
            foreach (NetworkIdentity identity in NetworkServer.spawned.Values)
            {
                if (!lastObjectScene.TryGetValue(identity, out Scene currentScene))
                    continue;

                Scene newScene = identity.gameObject.scene;
                if (newScene != currentScene)
                {
                    dirtyScenes.Add(currentScene);
                    dirtyScenes.Add(newScene);

                    if (sceneObjects.TryGetValue(currentScene, out HashSet<NetworkIdentity> currentObjects))
                        currentObjects.Remove(identity);

                    lastObjectScene[identity] = newScene;

                    if (!sceneObjects.TryGetValue(newScene, out HashSet<NetworkIdentity> newObjects))
                    {
                        newObjects = new HashSet<NetworkIdentity>();
                        sceneObjects.Add(newScene, newObjects);
                    }

                    newObjects.Add(identity);
                }
            }

            if (NetworkTime.localTime >= lastRebuildTime + rebuildInterval)
            {
                RebuildConnectionCache();

                rebuildCounter++;
                bool updateStatic = rebuildCounter >= staticRebuildInterval;
                float minMoveDistanceSq = minMoveDistance * minMoveDistance;

                foreach ((NetworkConnectionToClient conn, Vector3 pos) in cachedConnections)
                {
                    if (conn == null || conn.identity == null)
                        continue;

                    NetworkIdentity connIdentity = conn.identity;
                    if (!lastIdentityPositions.TryGetValue(connIdentity, out Vector3 last) ||
                        (pos - last).sqrMagnitude >= minMoveDistanceSq)
                    {
                        lastIdentityPositions[connIdentity] = pos;
                        dirtyScenes.Add(connIdentity.gameObject.scene);
                    }
                }

                foreach (NetworkIdentity identity in NetworkServer.spawned.Values)
                {
                    if (!updateStatic && staticObjects.Contains(identity))
                        continue;

                    Vector3 pos = identity.transform.position;
                    if (!lastIdentityPositions.TryGetValue(identity, out Vector3 last) ||
                        (pos - last).sqrMagnitude >= minMoveDistanceSq)
                    {
                        lastIdentityPositions[identity] = pos;
                        dirtyIdentities.Add(identity);
                    }
                }

                if (updateStatic)
                    rebuildCounter = 0;

                lastRebuildTime = NetworkTime.localTime;
            }

            if (dirtyScenes.Count > 0 || dirtyIdentities.Count > 0)
            {
                if (cachedConnections.Count == 0)
                    RebuildConnectionCache();

                foreach (Scene dirtyScene in dirtyScenes)
                    RebuildSceneObservers(dirtyScene);

                foreach (NetworkIdentity identity in dirtyIdentities)
                    if (identity != null && !dirtyScenes.Contains(identity.gameObject.scene))
                        NetworkServer.RebuildObservers(identity, false);

                dirtyScenes.Clear();
                dirtyIdentities.Clear();
            }
        }

        [ServerCallback]
        void RebuildConnectionCache()
        {
            cachedConnections.Clear();
            foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
                if (conn != null && conn.isAuthenticated && conn.identity != null)
                    cachedConnections.Add((conn, conn.identity.transform.position));
        }

        void RebuildSceneObservers(Scene scene)
        {
            if (!sceneObjects.TryGetValue(scene, out HashSet<NetworkIdentity> objects))
                return;

            foreach (NetworkIdentity netIdentity in objects)
                if (netIdentity != null)
                    NetworkServer.RebuildObservers(netIdentity, false);
        }

        public override bool OnCheckObserver(NetworkIdentity identity, NetworkConnectionToClient newObserver)
        {
            if (newObserver == null || newObserver.identity == null)
                return false;

            if (identity.gameObject.scene != newObserver.identity.gameObject.scene)
                return false;

            int range = GetVisRange(identity);
            return (identity.transform.position - newObserver.identity.transform.position).sqrMagnitude < (long)range * range;
        }

        public override void OnRebuildObservers(NetworkIdentity identity, HashSet<NetworkConnectionToClient> newObservers)
        {
            int range = GetVisRange(identity);
            long rangeSq = (long)range * range;
            Vector3 position = identity.transform.position;

            if (cachedConnections.Count > 0)
            {
                foreach ((NetworkConnectionToClient conn, Vector3 connPos) in cachedConnections)
                    if (conn != null && conn.identity != null && conn.identity.gameObject.scene == identity.gameObject.scene &&
                        (connPos - position).sqrMagnitude < rangeSq)
                        newObservers.Add(conn);
            }
            else
            {
                if (!sceneObjects.TryGetValue(identity.gameObject.scene, out HashSet<NetworkIdentity> objects))
                    return;

                foreach (NetworkIdentity networkIdentity in objects)
                    if (networkIdentity != null && networkIdentity.connectionToClient != null)
                    {
                        NetworkConnectionToClient conn = networkIdentity.connectionToClient;
                        if (conn != null && conn.isAuthenticated && conn.identity != null)
                            if ((conn.identity.transform.position - position).sqrMagnitude < rangeSq)
                                newObservers.Add(conn);
                    }
            }
        }
    }
}
