using System;
using System.Drawing;

namespace AndroidTouchRemote;

internal static class EditorLayoutMetrics
{
	public static int Scale(int logical, int dpi)
	{
		return (int)Math.Round((double)(logical * Math.Max(96, dpi)) / 96.0, MidpointRounding.AwayFromZero);
	}

	public static Size AvailableClient(Size workArea, Size windowChrome, int dpi)
	{
		int num = Scale(12, dpi) * 2;
		return new Size(Math.Max(1, workArea.Width - Math.Max(0, windowChrome.Width) - num), Math.Max(1, workArea.Height - Math.Max(0, windowChrome.Height) - num));
	}

	public static (Size Size, Size Minimum) EditorSize(Size available, Size preferredBody, Size preferredFooter, int dpi, Size? current = null)
	{
		int num = Math.Min(available.Width, Scale(365, dpi));
		int num2 = Math.Min(available.Height, Math.Max(Scale(180, dpi), preferredFooter.Height + Scale(65, dpi)));
		int value = current?.Width ?? Scale(560, dpi);
		return (Size: new Size(height: Math.Clamp(current?.Height ?? Math.Max(Scale(340, dpi), preferredBody.Height + preferredFooter.Height + Scale(12, dpi)), num2, available.Height), width: Math.Clamp(value, num, available.Width)), Minimum: new Size(num, num2));
	}
}
