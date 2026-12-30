using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace VocalPlayer.UI;

internal static partial class Native
{
	private const int CtlColorStatic = 0x0138;
	private const int BlackBrush = 4;
	private const int UseImmersiveDarkMode = 20;

	[LibraryImport("dwmapi.dll")]
	private static partial int DwmSetWindowAttribute(IntPtr window, int attribute, in int value, int size);

	[LibraryImport("gdi32.dll")]
	private static partial IntPtr GetStockObject(int index);

	[LibraryImport("kernel32.dll")]
	private static partial uint SetThreadExecutionState(uint flags);

	[LibraryImport("user32.dll")]
	private static partial uint MapVirtualKeyW(uint code, uint type);

	/// <summary>What a punctuation key types on the current keyboard layout.</summary>
	public static string? KeyCharacter(Key key)
	{
		var character = (char)(MapVirtualKeyW((uint)KeyInterop.VirtualKeyFromKey(key), 2) & 0xFFFF);
		return char.IsControl(character) ? null : character.ToString();
	}

	public static void UseDarkTitleBar(Window window)
	{
		if (SystemParameters.HighContrast) return;
		window.SourceInitialized += (_, _) => _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, UseImmersiveDarkMode, 1, sizeof(int));
	}

	/// <summary>The video is drawn on a Windows "static" control, which paints its bars in the light default colour.</summary>
	public static void UseBlackVideoBackground(Window window) => window.SourceInitialized += (_, _) =>
		HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)!.AddHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool handled) =>
		{
			if (message != CtlColorStatic) return IntPtr.Zero;
			handled = true;
			return GetStockObject(BlackBrush);
		});

	/// <summary>Keeps the screen on, also while the movie waits for narration.</summary>
	public static void KeepScreenOn(bool on) => _ = SetThreadExecutionState(0x80000000 | (on ? 0x00000003u : 0));
}
