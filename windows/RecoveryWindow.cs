namespace GalaxyTouch;

internal static class RecoveryWindow
{
	internal const int ConnectionBudgetMs = 15000;

	// Leave time to connect using the scan results inside the 15-second recovery.
	internal const int ConfirmedDeviceBudgetMs = 4000;

	internal const int ScanBudgetMs = 3500;

	internal const int AddressProbeBudgetMs = 1250;
}
