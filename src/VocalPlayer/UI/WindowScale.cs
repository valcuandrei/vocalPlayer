using System.Windows;

namespace VocalPlayer.UI;

internal static class WindowScale
{
	public static void SetMinimum(Window window, Size normal, double scale) =>
		(window.MinWidth, window.MinHeight) = (Math.Min(normal.Width * scale, SystemParameters.WorkArea.Width), Math.Min(normal.Height * scale, SystemParameters.WorkArea.Height));

	/// <summary>Larger controls need a larger window, as far as the screen allows. Never makes it smaller than it is.</summary>
	public static void Grow(Window window, Size normal, double scale)
	{
		var area = SystemParameters.WorkArea;
		var (width, height) = (window.Width, window.Height);
		window.Width = Math.Min(Math.Max(width, normal.Width * scale), area.Width);
		window.Height = Math.Min(Math.Max(height, normal.Height * scale), area.Height);
		if (double.IsNaN(window.Left) || double.IsNaN(window.Top)) return; // not shown yet, so Windows places it
		window.Left = Math.Clamp(window.Left - (window.Width - width) / 2, area.Left, Math.Max(area.Left, area.Right - window.Width));
		window.Top = Math.Clamp(window.Top - (window.Height - height) / 2, area.Top, Math.Max(area.Top, area.Bottom - window.Height));
	}
}
