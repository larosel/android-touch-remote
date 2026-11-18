namespace GalaxyTouch;

internal static class RecoveryWindow
{
	internal const int LifetimeMs = 6000;

	internal const int ConnectionBudgetMs = 15000;

	// Reserve time for a fresh scan and authenticated attach inside the 15-second recovery.
	internal const int ConfirmedDeviceBudgetMs = 4000;

	internal const int ScanBudgetMs = 3500;

	internal const int AddressProbeBudgetMs = 1250;

	internal static int RemainingMilliseconds(long receivedAt, long now)
	{
		long num = now - receivedAt;
		if (num >= 0 && num < 6000)
		{
			return 6000 - (int)num;
		}
		return 0;
	}
}
