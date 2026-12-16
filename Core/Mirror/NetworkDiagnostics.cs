using System;
using UnityEngine;

namespace Mirror;

public static class NetworkDiagnostics
{
	public readonly struct MessageInfo
	{
		public readonly NetworkMessage message;

		public readonly int channel;

		public readonly int bytes;

		public readonly int count;

		internal MessageInfo(NetworkMessage message, int channel, int bytes, int count)
		{
			this.message = message;
			this.channel = channel;
			this.bytes = bytes;
			this.count = count;
		}
	}

	public static event Action<MessageInfo> OutMessageEvent;

	public static event Action<MessageInfo> InMessageEvent;

	[RuntimeInitializeOnLoadMethod]
	private static void ResetStatics()
	{
		InMessageEvent = null;
		OutMessageEvent = null;
	}

	internal static void OnSend<T>(T message, int channel, int bytes, int count) where T : struct, NetworkMessage
	{
		if (count > 0 && OutMessageEvent != null)
		{
			MessageInfo obj = new MessageInfo(message, channel, bytes, count);
			OutMessageEvent?.Invoke(obj);
		}
	}

	internal static void OnReceive<T>(T message, int channel, int bytes) where T : struct, NetworkMessage
	{
		if (InMessageEvent != null)
		{
			MessageInfo obj = new MessageInfo(message, channel, bytes, 1);
			InMessageEvent?.Invoke(obj);
		}
	}
}
