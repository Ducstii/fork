using System;
using UnityEngine;
using UnityEngine.Events;

namespace Mirror
{
#if !UNITY_2020_3_OR_NEWER
    [Serializable]
    public class NetworkConnectionToClientEvent : UnityEvent<NetworkConnectionToClient> { }
#endif

    [HelpURL("https://mirror-networking.gitbook.io/docs/components/network-authenticators")]
    [RequireComponent(typeof(NetworkManager))]
    public abstract class NetworkAuthenticator : MonoBehaviour
    {
        [Header("Event Listeners (optional)")]
        [Tooltip("Mirror has an internal subscriber to this event. You can add your own here.")]
#if !UNITY_2020_3_OR_NEWER
        public NetworkConnectionToClientEvent OnServerAuthenticated = new NetworkConnectionToClientEvent();
#else
        public UnityEvent<NetworkConnectionToClient> OnServerAuthenticated = new UnityEvent<NetworkConnectionToClient>();
#endif

        [Tooltip("Mirror has an internal subscriber to this event. You can add your own here.")]
        public UnityEvent OnClientAuthenticated = new UnityEvent();

        public virtual void OnStartServer() {}

        public virtual void OnStopServer() {}

        public virtual void OnServerAuthenticate(NetworkConnectionToClient conn) {}

        protected void ServerAccept(NetworkConnectionToClient conn)
        {
            OnServerAuthenticated.Invoke(conn);
        }

        protected void ServerReject(NetworkConnectionToClient conn)
        {
            conn.Disconnect();
        }

        public virtual void OnStartClient() {}

        public virtual void OnStopClient() {}

        public virtual void OnClientAuthenticate() {}

        protected void ClientAccept()
        {
            OnClientAuthenticated.Invoke();
        }

        protected void ClientReject()
        {
            NetworkClient.connection.isAuthenticated = false;

            NetworkClient.connection.Disconnect();
        }
        
        void Reset()
        {
#if UNITY_EDITOR
            NetworkManager manager = GetComponent<NetworkManager>();
            if (manager != null && manager.authenticator == null)
            {
                UnityEditor.Undo.RecordObject(manager, "Assigned NetworkManager authenticator");
                manager.authenticator = this;
            }
#endif
        }
    }
}
