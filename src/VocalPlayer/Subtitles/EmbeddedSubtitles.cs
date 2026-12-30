using System.IO;

namespace VocalPlayer.Subtitles;

/// <summary>
/// Reads whole subtitle tracks out of movie files. LibVLC can only display them as the movie plays,
/// which is too late: narration has to be generated ahead of time.
/// </summary>
public static class EmbeddedSubtitles
{
	/// <summary>The file's subtitle tracks in file order, which is also LibVLC's order. True marks text tracks that can be read.</summary>
	public static IReadOnlyList<bool> ListReadable(string path) => Open(path, reader => reader.Tracks.Select(t => t.Format is not null).ToList(), []);

	/// <param name="index">Position among all subtitle tracks of the file.</param>
	public static IReadOnlyList<SubtitleCue> Read(string path, int index, CancellationToken cancellation = default) =>
		Open(path, reader =>
		{
			var track = reader.Tracks[index];
			var format = track.Format ?? throw new InvalidDataException();
			var cues = reader.Read(track, cancellation).OrderBy(c => c.Start).ToList();
			return SubtitleParser.Tidy(cues.Select((c, i) => new SubtitleCue(c.Start,
				c.Duration > TimeSpan.Zero ? c.Start + c.Duration : UntilNext(cues, i),
				SubtitleParser.PlainText(c.Text, format))));
		}, []);

	/// <summary>Without a stored duration, show until the next subtitle but not for long.</summary>
	private static TimeSpan UntilNext(List<RawCue> cues, int index)
	{
		var limit = cues[index].Start + TimeSpan.FromSeconds(4);
		return index + 1 < cues.Count && cues[index + 1].Start < limit ? cues[index + 1].Start : limit;
	}

	private static T Open<T>(string path, Func<ISubtitleContainer, T> use, T unsupported)
	{
		using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
		var header = new byte[8];
		if (stream.ReadAtLeast(header, 8, throwOnEndOfStream: false) < 8) return unsupported;
		stream.Position = 0;
		if (header is [0x1A, 0x45, 0xDF, 0xA3, ..]) return use(new MatroskaSubtitles(stream));
		if (header.AsSpan(4).SequenceEqual("ftyp"u8)) return use(new Mp4Subtitles(stream));
		return unsupported;
	}
}

internal sealed record RawCue(TimeSpan Start, TimeSpan Duration, string Text);

/// <param name="Format">Null when the track is not readable text.</param>
internal sealed record ContainerTrack(int Number, SubtitleFormat? Format);

internal interface ISubtitleContainer
{
	IReadOnlyList<ContainerTrack> Tracks { get; }
	IEnumerable<RawCue> Read(ContainerTrack track, CancellationToken cancellation);
}
