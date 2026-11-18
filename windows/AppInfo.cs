using System.Globalization;
using System.Linq;
using System.Reflection;

namespace GalaxyTouch;

internal static class AppInfo
{
	private static readonly Assembly AppAssembly = typeof(AppInfo).Assembly;

	internal static readonly string Name = AppAssembly.GetCustomAttribute<AssemblyProductAttribute>()!.Product;
	internal static readonly string Version = AppAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
		.InformationalVersion.Split('+')[0];
	internal static readonly int VersionCode = int.Parse(AppAssembly.GetCustomAttributes<AssemblyMetadataAttribute>()
		.Single(attribute => attribute.Key == nameof(VersionCode)).Value!, CultureInfo.InvariantCulture);
}
