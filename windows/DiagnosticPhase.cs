namespace AndroidTouchRemote;

internal enum DiagnosticPhase
{
	Open,
	Pairing,
	ServiceDiscovery,
	CharacteristicDiscovery,
	AuthenticationRead,
	Attach,
	GestureRead,
	GestureWrite,
	RecoveryScan,
	OpenConfirmedDevice
}
