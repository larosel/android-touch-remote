using System.Globalization;
using System.Linq;

namespace AndroidTouchRemote;

internal static class AdapterAddress
{
	public static string? Format(ulong address)
	{
		if (address >= 281474976710655L || address == 0L)
		{
			return null;
		}
		string hex = address.ToString("X12", CultureInfo.InvariantCulture);
		return string.Join(':', from i in Enumerable.Range(0, 6)
			select hex.Substring(i * 2, 2));
	}
}
