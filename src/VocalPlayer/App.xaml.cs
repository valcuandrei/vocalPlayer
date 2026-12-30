using System.IO;
using System.Windows;
using System.Windows.Media;
using VocalPlayer.Data;
using VocalPlayer.Localization;
using VocalPlayer.UI;

namespace VocalPlayer;

public partial class App : Application
{
	/// <summary>Lets the installer and uninstaller notice that the player is running.</summary>
	private readonly Mutex _running = new(false, "VocalPlayer");

	/// <summary>Usage: VocalPlayer.exe [movie [subtitles]]</summary>
	protected override void OnStartup(StartupEventArgs e)
	{
		base.OnStartup(e);
		LoadTheme();

		MainWindow window;
		AppPaths? paths = null;
		try
		{
			paths = AppPaths.Default;
			window = new MainWindow(new MainViewModel(paths));
		}
		catch (Exception error)
		{
			ShutdownMode = ShutdownMode.OnExplicitShutdown; // closing the message must not end the application with success
			Report(error, paths);
			Shutdown(1);
			return;
		}
		DispatcherUnhandledException += (_, args) =>
		{
			args.Handled = true;
			Report(args.Exception, paths, window.ViewModel.ScaleFactor);
		};
		window.Show();
		if (e.Args.Length > 0) _ = window.ViewModel.OpenAsync(e.Args[0], e.Args.ElementAtOrDefault(1));
	}

	/// <summary>Dark by default. A Windows contrast theme takes precedence, because its user needs those colours.</summary>
	internal void LoadTheme()
	{
		var contrast = SystemParameters.HighContrast;
		Resources.MergedDictionaries.Add(new ResourceDictionary
		{
			Source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{(contrast ? "HC" : "Dark")}.xaml"),
		});
		Resources["AppBackground"] = contrast ? SystemColors.WindowBrush : Frozen(0x0E, 0x0E, 0x10);
		Resources["AppForeground"] = contrast ? SystemColors.WindowTextBrush : Brushes.White;
		Resources["AppSecondary"] = contrast ? SystemColors.WindowTextBrush : Frozen(0xC8, 0xC8, 0xCE);
		Resources["AppPanel"] = contrast ? SystemColors.WindowBrush : Frozen(0x1C, 0x1C, 0x20);
		Resources["AppAccent"] = contrast ? SystemColors.HighlightBrush : Frozen(0xFF, 0xD5, 0x4A);
		Resources["AppAccentText"] = contrast ? SystemColors.HighlightTextBrush : Brushes.Black;
		Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/VocalPlayer;component/UI/Styles.xaml") });
	}

	private static SolidColorBrush Frozen(byte red, byte green, byte blue)
	{
		var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
		brush.Freeze();
		return brush;
	}

	private static void Report(Exception error, AppPaths? paths, double scale = 1)
	{
		try
		{
			if (paths is not null) File.WriteAllText(paths.ErrorLog, $"{DateTime.Now:u}\n{error}");
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// The message below still tells the user.
		}
		MessageWindow.Show(Localizer.Text("SomethingWrong", Errors.Describe(error)), question: false, scale);
	}
}
