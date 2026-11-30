using System;
using System.Drawing;

namespace AndroidTouchRemote;

internal static class ListLayoutMetrics
{
	public static (Size Size, Size Minimum) Fit(Size available, int dpi, Size? current = null)
	{
		int num = Math.Min(available.Width, Scale(465));
		int num2 = Math.Min(available.Height, Scale(330));
		int width = Math.Clamp(current?.Width ?? Scale(860), num, available.Width);
		int height = Math.Clamp(current?.Height ?? Scale(560), num2, available.Height);
		return (Size: new Size(width, height), Minimum: new Size(num, num2));
		int Scale(int value)
		{
			return EditorLayoutMetrics.Scale(value, dpi);
		}
	}

	public static (int Shortcut, int Action, int Position) Columns(int viewportWidth, int scrollGutter)
	{
		int num = Math.Max(0, viewportWidth - Math.Max(0, scrollGutter));
		int num2 = num * 43 / 100;
		int num3 = num * 35 / 100;
		return (Shortcut: num2, Action: num3, Position: num - num2 - num3);
	}
}
