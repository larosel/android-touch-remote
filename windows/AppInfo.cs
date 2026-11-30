using System.Reflection;

namespace AndroidTouchRemote;

internal static class AppInfo
{
	internal const string RepositoryUrl = "https://github.com/larosel/android-touch-remote";

	private static readonly Assembly AppAssembly = typeof(AppInfo).Assembly;

	internal static readonly string Name = AppAssembly.GetCustomAttribute<AssemblyProductAttribute>()!.Product;
	internal static readonly string Version = AppAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
		.InformationalVersion.Split('+')[0];
}
