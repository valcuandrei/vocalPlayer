using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using VocalPlayer.Audio;
using VocalPlayer.Playback;

namespace VocalPlayer.Data;

/// <summary>Remembered for each movie. New movies start from the most recently used values.</summary>
public sealed class MoviePreferences
{
	public const string NoSubtitles = "none";

	public string? Voice { get; set; }
	public bool Narrate { get; set; } = true;
	public SyncMode SyncMode { get; set; } = SyncMode.Adaptive;
	public int SpeechSpeed { get; set; } = 100;
	public int MaximumSpeed { get; set; } = 135;
	public DuckingMode DuckingMode { get; set; } = DuckingMode.Intelligent;
	public int DuckingStrength { get; set; } = 75;
	public int RestoreDelay { get; set; } = 400;
	public int MovieVolume { get; set; } = 100;
	public int NarrationVolume { get; set; } = 100;

	// Only meaningful for one movie.
	public int? AudioTrack { get; set; }
	/// <summary>A file path, "embedded:{index}", "none", or null for automatic.</summary>
	public string? Subtitles { get; set; }
	public string? SubtitleEncoding { get; set; }
	public int SubtitleOffset { get; set; }
	public int AudioOffset { get; set; }
	public int PlaybackSpeed { get; set; } = 100;

	public MoviePreferences ForNewMovie()
	{
		var copy = (MoviePreferences)MemberwiseClone();
		copy.AudioTrack = null;
		copy.Subtitles = null;
		copy.SubtitleEncoding = null;
		copy.SubtitleOffset = 0;
		copy.AudioOffset = 0;
		copy.PlaybackSpeed = 100;
		return copy;
	}

	public void Validate()
	{
		if (!Enum.IsDefined(SyncMode)) SyncMode = SyncMode.Adaptive;
		if (!Enum.IsDefined(DuckingMode)) DuckingMode = DuckingMode.Intelligent;
		SpeechSpeed = Math.Clamp(SpeechSpeed, 70, 200);
		MaximumSpeed = Math.Clamp(MaximumSpeed, 100, 200);
		DuckingStrength = Math.Clamp(DuckingStrength, 0, 100);
		RestoreDelay = Math.Clamp(RestoreDelay, 0, 3000);
		MovieVolume = Math.Clamp(MovieVolume, 0, 100);
		NarrationVolume = Math.Clamp(NarrationVolume, 0, 200);
		SubtitleOffset = Math.Clamp(SubtitleOffset, -600_000, 600_000);
		AudioOffset = Math.Clamp(AudioOffset, -3000, 3000);
		PlaybackSpeed = Math.Clamp(PlaybackSpeed, 50, 200);
	}
}

public sealed class AppSettings
{
	private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

	public MoviePreferences Defaults { get; set; } = new();
	/// <summary>The interface language chosen by the user. Null follows Windows.</summary>
	public string? Language { get; set; }
	public int InitialBuffer { get; set; } = 30;
	public int Lookahead { get; set; } = 90;
	public int CacheLimitMegabytes { get; set; } = 2048;
	public int InterfaceScale { get; set; } = 100;
	public bool ShowSubtitles { get; set; } = true;
	public int SubtitleSize { get; set; } = 36;
	public bool ResumePlayback { get; set; } = true;
	/// <summary>Only shortcuts that differ from the defaults. An empty value means no shortcut.</summary>
	public Dictionary<string, string> Shortcuts { get; set; } = [];

	/// <summary>Never fails: an unreadable file is set aside and defaults are used.</summary>
	public static AppSettings Load(string path)
	{
		var settings = new AppSettings();
		try
		{
			if (File.Exists(path)) settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? settings;
		}
		catch (JsonException)
		{
			File.Move(path, path + ".invalid", overwrite: true);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// Keep the file and run with defaults.
		}
		settings.Defaults ??= new();
		settings.Shortcuts ??= [];
		settings.Defaults.Validate();
		settings.InitialBuffer = Math.Clamp(settings.InitialBuffer, 0, 300);
		settings.Lookahead = Math.Clamp(settings.Lookahead, 30, 300);
		settings.CacheLimitMegabytes = Math.Clamp(settings.CacheLimitMegabytes, 100, 50_000);
		settings.InterfaceScale = Math.Clamp(settings.InterfaceScale, 100, 250);
		settings.SubtitleSize = Math.Clamp(settings.SubtitleSize, 20, 96);
		return settings;
	}

	/// <summary>Replaces the file in one step so that a crash cannot truncate it.</summary>
	public void Save(string path)
	{
		var temporary = path + ".tmp";
		File.WriteAllText(temporary, JsonSerializer.Serialize(this, Json));
		File.Move(temporary, path, overwrite: true);
	}

	internal static string Serialize(MoviePreferences preferences) => JsonSerializer.Serialize(preferences, new JsonSerializerOptions(Json) { WriteIndented = false });

	internal static MoviePreferences? DeserializePreferences(string json)
	{
		try
		{
			var preferences = JsonSerializer.Deserialize<MoviePreferences>(json, Json);
			preferences?.Validate();
			return preferences;
		}
		catch (JsonException)
		{
			return null;
		}
	}
}
