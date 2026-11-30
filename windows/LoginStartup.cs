using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace AndroidTouchRemote;

internal static class LoginStartup
{
	internal const string LegacyTrayArgument = "--tray";
	private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
	private const string Entry = "GalaxyTouch";

	[SupportedOSPlatform("windows")]
	internal static void RemoveLegacyRegistration()
	{
		try
		{
			using RegistryKey? run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
			if (run?.GetValue(Entry) is string command && command.StartsWith('"') &&
				command.EndsWith(".exe\" " + LegacyTrayArgument, StringComparison.OrdinalIgnoreCase))
			{
				run.DeleteValue(Entry, throwOnMissingValue: false);
			}
		}
		catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
		{
			// A registry policy or competing Windows process can prevent cleanup.
		}
	}
}
