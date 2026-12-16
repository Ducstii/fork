namespace Mirror.NorthwoodExtensions;

public interface ISelfSerializingClientToServerMessage<T> : NetworkMessage
{
	void Serialize(NetworkWriter writer);

	void ServerProcessMessage(NetworkConnection conn);
}
