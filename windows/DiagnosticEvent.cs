namespace GalaxyTouch;

internal enum DiagnosticEvent
{
	AppStarted,
	ConnectStarted,
	Connected,
	ConnectFailed,
	ConnectTimeout,
	Disconnected,
	ReconnectStarted,
	Reconnected,
	ReconnectFailed,
	ReadFailed,
	ReadTimeout,
	ReadDisposed,
	WriteFailed,
	WriteTimeout,
	WriteDisposed,
	CommandAccepted,
	CommandRejected,
	QueueFull,
	ConnectionStatusChanged,
	SessionStatusChanged,
	CacheFallback,
	OpenConfirmedDevice,
	ConfirmedDeviceFallback,
	ReconnectRetryScheduled,
	ReconnectRetryStarted,
	RfcommSocketConnecting,
	RfcommAuthenticationRead
}
