using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace AndroidTouchRemote;

internal sealed class DiagnosticsLog
{
	private const int Capacity = 150;

	private readonly object gate = new object();

	private readonly Queue<string> rows = new Queue<string>();

	internal void Record(DiagnosticEvent code)
	{
		if (Enum.IsDefined(code))
		{
			Append(code.ToString());
		}
	}

	internal void RecordFailure<TGatt>(DiagnosticEvent code, DiagnosticPhase phase, Exception? error, TGatt? gattStatus, byte? protocolError, DiagnosticCacheLane? cacheLane = null) where TGatt : struct, Enum
	{
		if (!Enum.IsDefined(code) || !Enum.IsDefined(phase))
		{
			return;
		}
		string text = code.ToString() + " stage=" + phase;
		if (cacheLane.HasValue)
		{
			DiagnosticCacheLane valueOrDefault = cacheLane.GetValueOrDefault();
			if (Enum.IsDefined(valueOrDefault))
			{
				text = text + " cache=" + valueOrDefault;
			}
		}
		if (error != null)
		{
			text = text + " exception=" + ExceptionKind(error) + " hr=0x" + ((uint)error.HResult).ToString("X8", CultureInfo.InvariantCulture);
		}
		if (gattStatus.HasValue)
		{
			TGatt valueOrDefault2 = gattStatus.GetValueOrDefault();
			if (Enum.IsDefined(valueOrDefault2))
			{
				string text2 = text;
				TGatt val = valueOrDefault2;
				text = text2 + " gatt=" + val;
			}
		}
		if (protocolError.HasValue)
		{
			text = text + " protocol=0x" + protocolError.GetValueOrDefault().ToString("X2", CultureInfo.InvariantCulture);
		}
		Append(text);
	}

	internal void RecordRecoveryScan(int count)
	{
		Append($"RecoveryScanCompleted peers={count}");
	}

	internal void RecordHotkeyRegistrationFailure(int error)
	{
		Append(FormattableString.Invariant($"{DiagnosticEvent.HotkeyRegistrationFailed} win32={error}"));
	}

	internal void RecordGestureCount(DiagnosticEvent code, int count)
	{
		if (count > 0)
		{
			Append(FormattableString.Invariant($"{code} count={count}"));
		}
	}

	internal void RecordRfcommReady(bool usesSessionNonce, long elapsedMs)
	{
		Append(FormattableString.Invariant($"RfcommReady mode={(usesSessionNonce ? "Session" : "Legacy")} elapsedMs={elapsedMs}"));
	}

	internal void RecordRfcommLegacyRead(long elapsedMs, long idleMs)
	{
		Append(FormattableString.Invariant($"RfcommLegacyChallengeReceived elapsedMs={elapsedMs} idleMs={idleMs}"));
	}

	internal void RecordRfcommWrite(long inputAgeMs, long idleMs)
	{
		Append(FormattableString.Invariant($"RfcommWriteStarted inputAgeMs={inputAgeMs} idleMs={idleMs}"));
	}

	internal void RecordRfcommReply(byte status, long elapsedMs)
	{
		string outcome = status == 0 ? DiagnosticEvent.CommandAccepted.ToString() : $"CommandRejected stage=GestureWrite protocol=0x{status:X2}";
		Append(FormattableString.Invariant($"{outcome} roundTripMs={elapsedMs}"));
	}

	internal void RecordConnectionStage(DiagnosticPhase phase, DiagnosticCacheLane? cacheLane)
	{
		Append($"ConnectionStage stage={phase} cache={cacheLane}");
	}

	internal void RecordConnectionStatus<TStatus>(TStatus status) where TStatus : struct, Enum
	{
		if (Enum.IsDefined(status))
		{
			string text = DiagnosticEvent.ConnectionStatusChanged.ToString();
			TStatus val = status;
			Append(text + " status=" + val);
		}
	}

	internal void RecordSessionStatus<TStatus, TBluetooth>(TStatus status, TBluetooth error) where TStatus : struct, Enum where TBluetooth : struct, Enum
	{
		if (Enum.IsDefined(status))
		{
			string text = DiagnosticEvent.SessionStatusChanged.ToString();
			TStatus val = status;
			string text2 = text + " status=" + val;
			if (Enum.IsDefined(error))
			{
				string text3 = text2;
				TBluetooth val2 = error;
				text2 = text3 + " bluetooth=" + val2;
			}
			Append(text2);
		}
	}

	private static string ExceptionKind(Exception error)
	{
		if (!(error is ObjectDisposedException))
		{
			if (!(error is OperationCanceledException))
			{
				if (!(error is COMException))
				{
					if (!(error is TimeoutException))
					{
						if (!(error is UnauthorizedAccessException))
						{
							if (!(error is IOException))
							{
								if (!(error is InvalidOperationException))
								{
									if (!(error is ArgumentException))
									{
										if (error is NotSupportedException)
										{
											return "NotSupportedException";
										}
										return "OtherException";
									}
									return "ArgumentException";
								}
								return "InvalidOperationException";
							}
							return "IOException";
						}
						return "UnauthorizedAccessException";
					}
					return "TimeoutException";
				}
				return "COMException";
			}
			return "OperationCanceledException";
		}
		return "ObjectDisposedException";
	}

	internal string Snapshot()
	{
		lock (gate)
		{
			return string.Join(Environment.NewLine, rows);
		}
	}

	private void Append(string entry)
	{
		lock (gate)
		{
			if (rows.Count >= Capacity)
			{
				rows.Dequeue();
			}
			rows.Enqueue(DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture) + " " + entry);
		}
	}
}
