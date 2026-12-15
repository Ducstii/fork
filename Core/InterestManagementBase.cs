using UnityEngine;

namespace Mirror
{
    [DisallowMultipleComponent]
    [HelpURL("https://mirror-networking.gitbook.io/docs/guides/interest-management")]
    public abstract class InterestManagementBase : MonoBehaviour
    {
        protected virtual void OnEnable()
        {
            NetworkServer.aoi = this;
            NetworkClient.aoi = this;
        }

        [ServerCallback]
        public virtual void ResetState() {}

        public abstract bool OnCheckObserver(NetworkIdentity identity, NetworkConnectionToClient newObserver);


        [ServerCallback]
        public virtual void SetHostVisibility(NetworkIdentity identity, bool visible)
        {
            foreach (Renderer rend in identity.GetComponentsInChildren<Renderer>())
                rend.enabled = visible;

            foreach (Light light in identity.GetComponentsInChildren<Light>())
                light.enabled = visible;

            foreach (AudioSource audio in identity.GetComponentsInChildren<AudioSource>())
                audio.enabled = visible;

            foreach (Canvas canvas in identity.GetComponentsInChildren<Canvas>())
                canvas.enabled = visible;

            foreach (Terrain terrain in identity.GetComponentsInChildren<Terrain>())
            {
                terrain.drawHeightmap = visible;
                terrain.drawTreesAndFoliage = visible;
            }

            foreach (ParticleSystem particle in identity.GetComponentsInChildren<ParticleSystem>())
            {
                ParticleSystem.EmissionModule emission = particle.emission;
                emission.enabled = visible;
            }
        }

        [ServerCallback]
        public virtual void OnSpawned(NetworkIdentity identity) {}

        [ServerCallback]
        public virtual void OnDestroyed(NetworkIdentity identity) {}

        public abstract void Rebuild(NetworkIdentity identity, bool initialize);

        protected void AddObserver(NetworkConnectionToClient connection, NetworkIdentity identity)
        {
            connection.AddToObserving(identity);
            identity.observers.Add(connection.connectionId, connection);
        }

        protected void RemoveObserver(NetworkConnectionToClient connection, NetworkIdentity identity)
        {
            connection.RemoveFromObserving(identity, false);
            identity.observers.Remove(connection.connectionId);
        }
    }
}
