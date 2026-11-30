using System.Collections.Generic;

namespace AndroidTouchRemote;

internal sealed class LiveGestureQueue<T>
{
	public readonly record struct Entry(T Value, long ReceivedAt)
	{
		public bool IsExpired(long now)
		{
			return now - ReceivedAt >= LifetimeMs;
		}
	}

	public const int MaximumPending = 4;

	public const int LifetimeMs = 650;

	public const int PacingMs = 110;

	private readonly Queue<Entry> pending = new Queue<Entry>();

	public int Count => pending.Count;

	public bool Enqueue(T value, long now, out int expiredCount)
	{
		expiredCount = PurgeExpired(now);
		if (pending.Count >= MaximumPending)
		{
			return false;
		}
		pending.Enqueue(new Entry(value, now));
		return true;
	}

	public bool TryTake(long now, out Entry entry, out int expiredCount)
	{
		expiredCount = PurgeExpired(now);
		return pending.TryDequeue(out entry);
	}

	public int Clear()
	{
		int count = pending.Count;
		pending.Clear();
		return count;
	}

	private int PurgeExpired(long now)
	{
		int count = 0;
		while (pending.TryPeek(out var entry) && entry.IsExpired(now))
		{
			pending.Dequeue();
			count++;
		}
		return count;
	}
}
