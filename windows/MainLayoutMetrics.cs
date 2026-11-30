using System;
using System.Drawing;

namespace AndroidTouchRemote;

internal static class MainLayoutMetrics
{
	public static int FooterHeight(int clientHeight, int requestedHeight, int dpi)
	{
		if (clientHeight <= 1)
		{
			return 0;
		}
		int min = Math.Min(clientHeight / 3, EditorLayoutMetrics.Scale(42, dpi));
		int max = Math.Min(clientHeight / 3, EditorLayoutMetrics.Scale(138, dpi));
		return Math.Clamp(requestedHeight, min, max);
	}

	public static (Size Size, Size Minimum) WindowSize(Size available, int contentHeight, int statusHeight, int dpi, Size? current = null)
	{
		int num = Math.Min(available.Width, Scale(365));
		int num2 = Math.Min(available.Height, Scale(245));
		int value = current?.Width ?? Scale(650);
		return (Size: new Size(height: Math.Clamp(current?.Height ?? Math.Max(Scale(398), contentHeight + Math.Clamp(statusHeight, Scale(42), Scale(138)) + Scale(18)), num2, available.Height), width: Math.Clamp(value, num, available.Width)), Minimum: new Size(num, num2));
		int Scale(int logical)
		{
			return EditorLayoutMetrics.Scale(logical, dpi);
		}
	}
}
