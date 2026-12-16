namespace Mirror;

public struct NetworkPingMessage(double value) : NetworkMessage
{
	public double localTime = value;
}
