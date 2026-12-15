using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace Mirror
{
    public static class NetworkMessageId<T> where T : struct, NetworkMessage
    {
        public static readonly ushort Id = CalculateId();

        static ushort CalculateId() => typeof(T).FullName.GetStableHashCode16();
    }

    public static class NetworkMessages
    {
        public const int IdSize = sizeof(ushort);

        public static readonly Dictionary<ushort, Type> Lookup =
            new Dictionary<ushort, Type>();

        public static void LogTypes()
        {
            StringBuilder builder = new StringBuilder();
            builder.AppendLine("NetworkMessageIds:");
            foreach (KeyValuePair<ushort, Type> kvp in Lookup)
            {
                builder.AppendLine($"  Id={kvp.Key} = {kvp.Value}");
            }
            Debug.Log(builder.ToString());
        }

        public static int MaxContentSize(int channelId)
        {
            int transportMax = Transport.active.GetMaxPacketSize(channelId);
            return transportMax - IdSize - Batcher.MaxMessageOverhead(transportMax);
        }

        public static int MaxMessageSize(int channelId) =>
            MaxContentSize(channelId) + IdSize;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort GetId<T>() where T : struct, NetworkMessage =>
            NetworkMessageId<T>.Id;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Pack<T>(T message, NetworkWriter writer)
            where T : struct, NetworkMessage
        {
            writer.WriteUShort(NetworkMessageId<T>.Id);
            writer.Write(message);
        }

        public static bool UnpackId(NetworkReader reader, out ushort messageId)
        {
            try
            {
                messageId = reader.ReadUShort();
                return true;
            }
            catch (System.IO.EndOfStreamException)
            {
                messageId = 0;
                return false;
            }
        }

        internal static NetworkMessageDelegate WrapHandler<T, C>(Action<C, T, int> handler, bool requireAuthentication, bool exceptionsDisconnect)
            where T : struct, NetworkMessage
            where C : NetworkConnection
            => (conn, reader, channelId) =>
            {
                T message = default;
                int startPos = reader.Position;
                try
                {
                    if (requireAuthentication && !conn.isAuthenticated)
                    {
                        Debug.LogWarning($"Disconnecting connection: {conn}. Received message {typeof(T)} that required authentication, but the user has not authenticated yet");
                        conn.Disconnect();
                        return;
                    }

                    message = reader.Read<T>();
                }
                catch (Exception exception)
                {
                    if (exceptionsDisconnect)
                    {
                        Debug.LogError($"Disconnecting connection: {conn} because reading a message of type {typeof(T)} caused an Exception. This can happen if the other side accidentally (or an attacker intentionally) sent invalid data. Reason: {exception}");
                        conn.Disconnect();
                        return;
                    }
                    else
                    {
                        Debug.LogError($"Caught an Exception when reading a message from: {conn} of type {typeof(T)}. Reason: {exception}");
                        return;
                    }
                }
                finally
                {
                    int endPos = reader.Position;
                    NetworkDiagnostics.OnReceive(message, channelId, endPos - startPos);
                }

                try
                {
                    handler((C)conn, message, channelId);
                }
                catch (Exception exception)
                {
                    if (exceptionsDisconnect)
                    {
                        Debug.LogError($"Disconnecting connection: {conn} because handling a message of type {typeof(T)} caused an Exception. This can happen if the other side accidentally (or an attacker intentionally) sent invalid data. Reason: {exception}");
                        conn.Disconnect();
                    }
                    else
                    {
                        Debug.LogError($"Caught an Exception when handling a message from: {conn} of type {typeof(T)}. Reason: {exception}");
                    }
                }
            };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static NetworkMessageDelegate WrapHandler<T, C>(Action<C, T> handler, bool requireAuthentication, bool exceptionsDisconnect)
            where T : struct, NetworkMessage
            where C : NetworkConnection
        {
            void Wrapped(C conn, T msg, int _) => handler(conn, msg);
            return WrapHandler((Action<C, T, int>)Wrapped, requireAuthentication, exceptionsDisconnect);
        }
    }
}
