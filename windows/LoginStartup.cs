using System;
using System.IO;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace GalaxyTouch;

internal static class LoginStartup
{
	private const string RunKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

	private const string Entry = "GalaxyTouch";

	[SupportedOSPlatform("windows")]
	public static bool IsEnabled()
	{
		using RegistryKey registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", writable: false);
		return registryKey?.GetValue("GalaxyTouch", null) is string text && text.Length > 0;
	}

	public static string Command(string exe)
	{
		if (!Path.IsPathFullyQualified(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || exe.IndexOfAny(new char[4] { '"', '\r', '\n', '\0' }) >= 0 || string.Equals(Path.GetFileName(exe), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
		{
			throw new ArgumentException($"{AppInfo.Name} 실행 파일로 실행해야 로그인 자동 시작을 켤 수 있습니다.");
		}
		return "\"" + exe + "\" --tray";
	}

	[SupportedOSPlatform("windows")]
	public static void SetEnabled(bool enabled)
	{
		if (!enabled)
		{
			using (RegistryKey registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", writable: true))
			{
				registryKey?.DeleteValue("GalaxyTouch", throwOnMissingValue: false);
				return;
			}
		}
		string value = Command(Environment.ProcessPath ?? "");
		using RegistryKey registryKey2 = Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", writable: true);
		if (registryKey2 == null)
		{
			throw new InvalidOperationException("로그인 시작 위치를 열 수 없습니다.");
		}
		registryKey2.SetValue("GalaxyTouch", value, RegistryValueKind.String);
	}
}
