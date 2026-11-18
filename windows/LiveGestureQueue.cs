using System.Collections.Generic;

namespace GalaxyTouch;

internal sealed class LiveGestureQueue<T>
{
	public readonly record struct Entry(T Value, long ReceivedAt)
	{
		public bool IsExpired(long now)
		{
			return now - ReceivedAt >= 650;
		}
	}

	public const int MaximumPending = 4;

	public const int LifetimeMs = 650;

	public const int PacingMs = 110;

	private readonly Queue<Entry> pending = new Queue<Entry>();

	public int Count => pending.Count;

	public bool Enqueue(T value, long now)
	{
		PurgeExpired(now);
		if (pending.Count >= 4)
		{
			return false;
		}
		pending.Enqueue(new Entry(value, now));
		return true;
	}

	public bool TryTake(long now, out Entry entry)
	{
		PurgeExpired(now);
		return pending.TryDequeue(out entry);
	}

	public void Clear()
	{
		pending.Clear();
	}

	private void PurgeExpired(long now)
	{
		Entry result;
		while (pending.TryPeek(out result) && result.IsExpired(now))
		{
			pending.Dequeue();
		}
	}
}
