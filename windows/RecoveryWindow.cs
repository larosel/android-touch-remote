namespace AndroidTouchRemote;

internal static class RecoveryWindow
{
	internal const int ConnectionBudgetMs = 15000;

	// Reserve time for a fresh scan and authenticated attach inside the 15-second recovery.
	internal const int ConfirmedDeviceBudgetMs = 4000;
	internal const int CachedMetadataBudgetMs = 800;

	internal const int ScanBudgetMs = 3500;

	internal const int AddressProbeBudgetMs = 1250;
	internal const int UnreachableRetryDelayMs = 1000;
}
