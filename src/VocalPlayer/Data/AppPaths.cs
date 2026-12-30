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

	/// <summary>VOCALPLAYER_DATA redirects it, which keeps test runs away from real data.</summary>
	public static AppPaths Default => new(Environment.GetEnvironmentVariable("VOCALPLAYER_DATA") is { Length: > 0 } custom
		? custom
		: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VocalPlayer"));

	public string Root { get; }
	public string Settings => Path.Combine(Root, "settings.json");
	public string History => Path.Combine(Root, "history.db");
	public string SpeechCache => Path.Combine(Root, "cache");
	public string Voices => Path.Combine(Root, "tts", "voices");
	public string ErrorLog => Path.Combine(Root, "error.log");
}
