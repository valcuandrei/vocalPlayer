using System.IO;
using VocalPlayer.Localization;
using VocalPlayer.Playback;

namespace VocalPlayer.Subtitles;

/// <param name="Id">A file path, "embedded:{index}" or "none"; this is what is remembered for a movie.</param>
/// <param name="Track">The LibVLC track, for subtitles inside the movie.</param>
/// <param name="CanNarrate">False for images and for text that can only be displayed.</param>
public sealed record SubtitleSource(string Id, string? Language, MovieTrack? Track, bool CanNarrate)
{
	public string Label => Track is null
		? CanNarrate ? Path.GetFileName(Id) : Localizer.Text("NoSubtitles")
		: Localizer.Text(CanNarrate ? "TrackInMovie" : "TrackDisplayOnly", Track.Label);

	public bool IsFile => Track is null && CanNarrate;

	/// <summary>What screen readers say for a list item.</summary>
	public override string ToString() => Label;
}

/// <summary>Finds the subtitles available for a movie and picks one.</summary>
public static class SubtitleSources
{
	public static readonly SubtitleSource None = new(Data.MoviePreferences.NoSubtitles, null, null, false);
	private static readonly string[] Folders = ["", "Subs", "Subtitles"];

	public static SubtitleSource FromFile(string path, string? movie = null)
	{
		var name = Path.GetFileNameWithoutExtension(path);
		var movieName = Path.GetFileNameWithoutExtension(movie);
		// "Film.ro.srt", "Film.Romanian.forced.srt"
		var tags = movieName is { Length: > 0 } && name.StartsWith(movieName, StringComparison.OrdinalIgnoreCase) ? name[movieName.Length..] : Path.GetExtension(name);
		var language = tags.Split('.', '_', ' ', '-').Select(Languages.Normalize).FirstOrDefault(l => l is not null);
		return new SubtitleSource(path, language, null, true);
	}

	/// <summary>Files next to the movie, or in a subtitle folder, whose names begin with the movie's name.</summary>
	public static IReadOnlyList<SubtitleSource> FindFiles(string movie)
	{
		var name = Path.GetFileNameWithoutExtension(movie);
		var result = new List<SubtitleSource>();
		foreach (var folder in Folders.Select(f => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(movie))!, f)))
		{
			try
			{
				if (!Directory.Exists(folder)) continue;
				result.AddRange(Directory.EnumerateFiles(folder)
					.Where(f => SubtitleParser.IsSubtitleFile(f) && Path.GetFileName(f).StartsWith(name, StringComparison.OrdinalIgnoreCase)
						&& !char.IsLetterOrDigit(Path.GetFileName(f)[name.Length])) // "Film 1" is not "Film 10"
					.OrderBy(f => Path.GetFileName(f).Length)
					.Select(f => FromFile(f, movie)));
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
				// An unreadable folder has no subtitles for us.
			}
		}
		return result;
	}

	/// <param name="readable">From <see cref="EmbeddedSubtitles.ListReadable"/>. Ignored if it does not agree with LibVLC.</param>
	public static IEnumerable<SubtitleSource> FromTracks(IReadOnlyList<MovieTrack> tracks, IReadOnlyList<bool> readable) => tracks.Select(track =>
		new SubtitleSource($"embedded:{track.Index}", track.Language, track, readable.Count == tracks.Count && readable[track.Index]));

	/// <summary>Prefers subtitles that can be narrated in the voice's language, and files over tracks.</summary>
	public static SubtitleSource? Choose(IReadOnlyList<SubtitleSource> sources, string? language) => sources
		.Where(s => s != None && (s.CanNarrate || s.Language == language))
		.OrderBy(s => (s.CanNarrate ? 0 : 100) + (s.Language == language ? 0 : s.Language is null ? 10 : 20)
			+ (IsForced(s) ? 5 : 0) + (s.IsFile ? 0 : 1))
		.FirstOrDefault();

	/// <summary>Forced subtitles only translate foreign phrases.</summary>
	private static bool IsForced(SubtitleSource source) => (source.Track is { } track ? track.Description : Path.GetFileName(source.Id))?.Contains("forced", StringComparison.OrdinalIgnoreCase) == true;
}
