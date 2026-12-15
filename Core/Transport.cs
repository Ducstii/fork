using System;
using System.Globalization;
using System.Net;
using UnityEngine;

namespace Mirror
{
    public abstract class Transport : MonoBehaviour
    {
        public static Transport active;

        public abstract bool Available();

        public virtual bool IsEncrypted => false;

        public virtual string EncryptionCipher => "";

        public Action OnClientConnected;

        public Action<ArraySegment<byte>, int> OnClientDataReceived;

        public Action<ArraySegment<byte>, int> OnClientDataSent;

        public Action<TransportError, string> OnClientError;

        public Action<Exception> OnClientTransportException;

        public Action OnClientDisconnected;

        [Obsolete("Use OnServerConnectedWithAddress and pass the remote client address instead")]
        public Action<int> OnServerConnected;

        public Action<int, string> OnServerConnectedWithAddress;

        public Action<int, ArraySegment<byte>, int> OnServerDataReceived;

        public Action<int, ArraySegment<byte>, int> OnServerDataSent;

        public Action<int, TransportError, string> OnServerError;

        public Action<int, Exception> OnServerTransportException;

        public Action<int> OnServerDisconnected;

        public abstract bool ClientConnected();

        public abstract void ClientConnect(string address);

        public virtual void ClientConnect(Uri uri)
        {
            ClientConnect(uri.Host);
        }

        public abstract void ClientSend(ArraySegment<byte> segment, int channelId = Channels.Reliable);

        public abstract void ClientDisconnect();

        public abstract Uri ServerUri();

        public abstract bool ServerActive();

        public abstract void ServerStart();

        public abstract void ServerSend(int connectionId, ArraySegment<byte> segment, int channelId = Channels.Reliable);

        public abstract void ServerDisconnect(int connectionId);

        public abstract string ServerGetClientAddress(int connectionId);

        public abstract void ServerStop();

        public abstract int GetMaxPacketSize(int channelId = Channels.Reliable);

        public virtual int GetBatchThreshold(int channelId = Channels.Reliable)
        {
            return GetMaxPacketSize(channelId);
        }

#pragma warning disable UNT0001
        public void Update() {}
        public void LateUpdate() {}
#pragma warning restore UNT0001

        public virtual void ClientEarlyUpdate() {}
        public virtual void ServerEarlyUpdate() {}
        public virtual void ClientLateUpdate() {}
        public virtual void ServerLateUpdate() {}

        public abstract void Shutdown();

        public virtual void OnApplicationQuit()
        {
            Shutdown();
        }

        protected static Uri TryBuildValidUri(string scheme, string hostname, int port)
        {
            if (!string.IsNullOrWhiteSpace(hostname))
            {
                try
                {
                    IdnMapping idn = new IdnMapping();
                    string asciiHostname = idn.GetAscii(hostname);
                    
                    UriBuilder builder = new UriBuilder
                    {
                        Scheme = scheme,
                        Host = asciiHostname,
                        Port = port
                    };
                    
                    Uri testUri = builder.Uri;
                    if (!string.IsNullOrEmpty(testUri.Host) && testUri.Port == port && string.IsNullOrEmpty(testUri.UserInfo))
                    {
                        return testUri;
                    }
                }
                catch
                {
                }

                try
                {
                    UriBuilder builder = new UriBuilder
                    {
                        Scheme = scheme,
                        Host = hostname,
                        Port = port
                    };
                    
                    Uri testUri = builder.Uri;
                    if (!string.IsNullOrEmpty(testUri.Host) && testUri.Port == port && string.IsNullOrEmpty(testUri.UserInfo))
                    {
                        return testUri;
                    }
                }
                catch
                {
                }
            }

            UriBuilder fallbackBuilder = new UriBuilder
            {
                Scheme = scheme,
                Host = "localhost",
                Port = port
            };
            return fallbackBuilder.Uri;
        }
    }
}
