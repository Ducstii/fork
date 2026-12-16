using System;

namespace Mirror.NorthwoodExtensions;

public static class SelfSerializingMessages
{
	public static void RegisterClientToServer<T>(Func<NetworkReader, T> deserialize) where T : struct, ISelfSerializingClientToServerMessage<T>
	{
		Writer<T>.write = (NetworkWriter writer, T msg) =>
		{
			msg.Serialize(writer);
		};
		Reader<T>.read = deserialize;
		NetworkServer.ReplaceHandler((NetworkConnectionToClient conn, T msg) =>
		{
			msg.ServerProcessMessage(conn);
		});
	}

	public static void RegisterServerToClient<T>(Func<NetworkReader, T> deserialize) where T : struct, ISelfSerializingServerToClientMessage<T>
	{
		Writer<T>.write = (NetworkWriter writer, T msg) =>
		{
			msg.Serialize(writer);
		};
		Reader<T>.read = deserialize;
		NetworkClient.ReplaceHandler((T msg) =>
		{
			msg.ClientProcessMessage();
		});
	}
}
