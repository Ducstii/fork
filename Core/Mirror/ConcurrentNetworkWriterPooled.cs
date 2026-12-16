using System;

namespace Mirror;

public class ConcurrentNetworkWriterPooled : NetworkWriter, IDisposable
{
	public void Dispose()
	{
		ConcurrentNetworkWriterPool.Return(this);
	}
}
