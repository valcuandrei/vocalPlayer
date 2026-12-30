using System.IO;

namespace VocalPlayer.Data;

/// <summary>Everything the application stores lives in one folder.</summary>
public sealed class AppPaths
{
	public AppPaths(string root)
	{
		Root = root;
		Directory.CreateDirectory(root);
	}

	public static AppPaths Default => For(AppContext.BaseDirectory, Environment.GetEnvironmentVariable("VOCALPLAYER_DATA"));

	/// <param name="application">The portable version has portable.txt here, and keeps its data beside it.</param>
	/// <param name="redirected">VOCALPLAYER_DATA, which keeps test runs away from real data.</param>
	internal static AppPaths For(string application, string? redirected)
	{
		var root = !string.IsNullOrEmpty(redirected) ? redirected
			: File.Exists(Path.Combine(application, "portable.txt")) ? Path.Combine(application, "Data")
			: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VocalPlayer");
		return new AppPaths(root) { InstallerLanguage = ReadLanguage(Path.Combine(application, "language.txt")) };
	}

	/// <summary>The language chosen in the installer, which counts until the user chooses one in the settings.</summary>
	public string? InstallerLanguage { get; private init; }

	private static string? ReadLanguage(string path)
	{
		try
		{
			return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			return null; // Windows decides
		}
	}

	public string Root { get; }
	public string Settings => Path.Combine(Root, "settings.json");
	public string History => Path.Combine(Root, "history.db");
	public string SpeechCache => Path.Combine(Root, "cache");
	public string Voices => Path.Combine(Root, "tts", "voices");
	public string ErrorLog => Path.Combine(Root, "error.log");
}
