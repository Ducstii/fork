namespace Mirror.NorthwoodExtensions;

public interface ISelfSerializingServerToClientMessage<T> : NetworkMessage
{
	void Serialize(NetworkWriter writer);

	void ClientProcessMessage();
}
