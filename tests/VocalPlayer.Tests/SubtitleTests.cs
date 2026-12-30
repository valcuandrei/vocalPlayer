using System.Text;
using VocalPlayer.Playback;
using VocalPlayer.Speech;
using VocalPlayer.Subtitles;

namespace VocalPlayer.Tests;

public class SubtitleParserTests
{
	private static SubtitleCue Cue(double start, double end, string text) => Cues.Cue(start, end, text);

	[Fact]
	public void Parses_srt_and_strips_markup()
	{
		var cues = SubtitleParser.Parse("1\r\n00:00:01,500 --> 00:00:03,000\r\n<i>Bună</i> seara!\r\n{\\an8}Ce faci?\r\n\r\n2\r\n01:02:03,004 --> 01:02:04,000\r\nBine.\r\n");
		Assert.Equal([Cue(1.5, 3, "Bună seara!\nCe faci?"), Cue(3723.004, 3724, "Bine.")], cues);
	}

	[Fact]
	public void Tolerates_sloppy_srt()
	{
		// No index, '.' separator, no blank line between cues, unsorted, an empty cue and a negative duration.
		var cues = SubtitleParser.Parse("00:00:05.000 --> 00:00:06.000\nDoi\n2\n00:00:01,000 --> 00:00:02,000\nUnu\n\n3\n00:00:08,000 --> 00:00:09,000\n\n4\n00:00:11,000 --> 00:00:10,000\nGreșit\n");
		Assert.Equal(["Unu", "Doi"], cues.Select(c => c.Text));
	}

	[Fact]
	public void Keeps_numeric_dialogue()
	{
		var cues = SubtitleParser.Parse("1\n00:00:01,000 --> 00:00:02,000\n42\n\n2\n00:00:03,000 --> 00:00:04,000\nDa\n");
		Assert.Equal(["42", "Da"], cues.Select(c => c.Text));
	}

	[Fact]
	public void Parses_webvtt()
	{
		var cues = SubtitleParser.Parse("""
			WEBVTT - title

			STYLE
			::cue { color: red }

			NOTE a comment

			intro
			00:01.000 --> 00:02.000 align:start position:10%
			<v Ana>Tom &amp; <b>Jerry</b></v>

			NOTE
			another comment

			second cue
			01:00:03.500 --> 01:00:04.000
			<00:00:03.600><c.loud>Da</c>
			""");
		Assert.Equal([Cue(1, 2, "Tom & Jerry"), Cue(3603.5, 3604, "Da")], cues);
	}

	[Fact]
	public void Parses_ass_and_skips_what_is_not_speech()
	{
		var cues = SubtitleParser.Parse("""
			[Script Info]
			ScriptType: v4.00+

			[Events]
			Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
			Comment: 0,0:00:00.00,0:00:01.00,Default,,0,0,0,,Not shown
			Dialogue: 0,0:00:01.50,0:00:03.00,Default,Ana,0,0,0,,{\i1}Bună{\i0} seara, Ștefan!\NCe faci?
			Dialogue: 0,0:00:04.00,0:00:05.00,Default,,0,0,0,,{\p1}m 0 0 l 100 0 100 100{\p0}
			""");
		Assert.Equal([Cue(1.5, 3, "Bună seara, Ștefan!\nCe faci?")], cues);
	}

	[Fact]
	public void Parses_ssa_field_order() => Assert.Equal([Cue(1, 2, "Da, bine")], SubtitleParser.Parse(
		"[Events]\nFormat: Marked, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: Marked=0,0:00:01.00,0:00:02.00,Default,,0,0,0,,Da, bine\n"));

	[Fact]
	public void Joins_repeated_and_simultaneous_text() => Assert.Equal(
		[Cue(1, 3, "Unu"), Cue(4, 5, "Doi\nTrei"), Cue(8, 9, "Unu")],
		SubtitleParser.Tidy([Cue(1, 2, "Unu"), Cue(2, 3, "Unu"), Cue(4, 5, "Doi"), Cue(4, 5, "Trei"), Cue(8, 9, "Unu")]));

	[Theory]
	[InlineData("utf-8")]
	[InlineData("utf-16")]
	[InlineData("utf-16BE")]
	public void Decodes_unicode_with_and_without_bom(string name)
	{
		const string text = "Știi că țara aceasta e frumoasă în amurg";
		var encoding = Encoding.GetEncoding(name);
		Assert.Equal(text, SubtitleEncoding.Decode([.. encoding.GetPreamble(), .. encoding.GetBytes(text)], "en"));
		if (name == "utf-8") Assert.Equal(text, SubtitleEncoding.Decode(encoding.GetBytes(text), "en"));
	}

	[Theory]
	[InlineData("ro", null, "Ştiţi că", new byte[] { 0xAA, 0x74, 0x69, 0xFE, 0x69, 0x20, 0x63, 0xE3 })]
	[InlineData("ru", null, "Привет", new byte[] { 0xCF, 0xF0, 0xE8, 0xE2, 0xE5, 0xF2 })]
	[InlineData("fr", null, "été", new byte[] { 0xE9, 0x74, 0xE9 })]
	[InlineData("fr", "windows-1251", "Да", new byte[] { 0xC4, 0xE0 })]
	public void Decodes_legacy_encodings_by_language_or_choice(string language, string? choice, string expected, byte[] bytes) =>
		Assert.Equal(expected, SubtitleEncoding.Decode(bytes, language, choice));

	[Theory]
	[InlineData("Ştiţi", "Știți")]
	[InlineData("- Vii?\n- Nu.", "Vii? Nu.")]
	[InlineData("♪ La la la ♪", "La la la")]
	[InlineData("...", "")]
	[InlineData("♪ ♪", "")]
	public void Prepares_text_for_speech(string subtitle, string spoken) => Assert.Equal(spoken, SpeechText.FromSubtitle(subtitle, "ro"));
}

public class EmbeddedSubtitleTests
{
	private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

	[Theory]
	[InlineData("tracks.mkv", 0, "Bună seara!", "Ce faci, Ștefan?\nBine.")]
	[InlineData("tracks.mkv", 1, "Good evening, sir!\nHow are you?", "Fine.")]
	[InlineData("text.mp4", 0, "Bună seara!", "Ce faci, Ștefan?\nBine.")]
	[InlineData("text.webm", 0, "Bună seara!", "Ce faci, Ștefan?\nBine.")]
	public void Reads_text_tracks(string file, int track, string first, string second) => Assert.Equal(
		[Cues.Cue(1, 2.5, first), Cues.Cue(3, 4, second)], EmbeddedSubtitles.Read(Fixture(file), track, TestContext.Current.CancellationToken));

	[Fact]
	public void Reads_matroska_without_an_index()
	{
		// Renaming the index element makes the reader scan the whole file.
		var data = File.ReadAllBytes(Fixture("tracks.mkv"));
		var path = Path.GetTempFileName();
		try
		{
			byte[] cues = [0x1C, 0x53, 0xBB, 0x6B], seek = [0x53, 0xAB, 0x84, .. cues];
			var reference = data.AsSpan().IndexOf(seek);
			Assert.True(reference > 0);
			data[reference + 6] = 0x6C;
			var index = data.AsSpan().LastIndexOf(cues);
			new byte[] { 0x1C, 0x53, 0xBB, 0x6C }.CopyTo(data, index);
			File.WriteAllBytes(path, data);
			Assert.Equal(EmbeddedSubtitles.Read(Fixture("tracks.mkv"), 0, TestContext.Current.CancellationToken), EmbeddedSubtitles.Read(path, 0, TestContext.Current.CancellationToken));
		}
		finally
		{
			File.Delete(path);
		}
	}

	[Fact]
	public void Knows_which_tracks_are_text()
	{
		Assert.Equal([true, true, false], EmbeddedSubtitles.ListReadable(Fixture("tracks.mkv"))); // the third one is images
		Assert.Empty(EmbeddedSubtitles.ListReadable(Fixture("surround.mkv")));
	}

	[Fact]
	public void Truncated_files_fail_cleanly()
	{
		var path = Path.GetTempFileName();
		try
		{
			foreach (var file in (string[])["tracks.mkv", "text.mp4"])
			{
				var data = File.ReadAllBytes(Fixture(file));
				for (var length = 0; length < data.Length; length += data.Length / 40)
				{
					File.WriteAllBytes(path, data[..length]);
					var error = Record.Exception(() => EmbeddedSubtitles.ListReadable(path).Count > 0 ? EmbeddedSubtitles.Read(path, 0, TestContext.Current.CancellationToken) : []);
					Assert.True(error is null or IOException or InvalidDataException, $"{file} cut at {length}: {error}");
				}
			}
		}
		finally
		{
			File.Delete(path);
		}
	}
}

public sealed class SubtitleSourceTests : IDisposable
{
	private readonly TemporaryFolder _folder = new();
	private string Movie => _folder.File("Film 1.mkv");
	public void Dispose() => _folder.Dispose();

	[Theory]
	[InlineData("rum", "ro")]
	[InlineData("ron", "ro")]
	[InlineData("ro-RO", "ro")]
	[InlineData("Romanian", "ro")]
	[InlineData("ger", "de")]
	[InlineData("und", null)]
	[InlineData("forced", null)]
	[InlineData("", null)]
	public void Understands_language_tags(string tag, string? expected) => Assert.Equal(expected, Languages.Normalize(tag));

	[Fact]
	public void Finds_files_that_belong_to_the_movie()
	{
		foreach (var name in (string[])["Film 1.srt", "Film 1.en.srt", "Film 1.ro.ass", "Film 10.srt", "Other.srt", "Film 1.txt", "Subs/Film 1.fr.vtt"]) _folder.File(name, "x");
		var found = SubtitleSources.FindFiles(Movie);
		Assert.Equal(["Film 1.srt", "Film 1.en.srt", "Film 1.ro.ass", "Film 1.fr.vtt"], found.Select(s => s.Label));
		Assert.Equal([null, "en", "ro", "fr"], found.Select(s => s.Language));
	}

	[Fact]
	public void Prefers_the_voice_language_then_unknown_then_others()
	{
		MovieTrack[] tracks = [new(5, 0, "English", "en", "subt"), new(6, 1, "Romanian, Forced", "ro", "subt"), new(7, 2, "Romanian", "ro", "subt"), new(8, 3, "Romanian", "ro", "bdpg")];
		var embedded = SubtitleSources.FromTracks(tracks, [true, true, true, false]).ToList();
		var unknown = SubtitleSources.FromFile("C:\\Film.srt", "C:\\Film.mkv");
		Assert.Equal("embedded:2", SubtitleSources.Choose([SubtitleSources.None, .. embedded, unknown], "ro")!.Id);
		Assert.Equal(unknown, SubtitleSources.Choose([.. embedded, unknown], "fr"));
		Assert.Equal("embedded:0", SubtitleSources.Choose(embedded, "en")!.Id);
		Assert.Equal("embedded:3", SubtitleSources.Choose([embedded[3]], "ro")!.Id); // images are better than nothing
		Assert.Null(SubtitleSources.Choose([embedded[3]], "en"));
		// When both readers disagree about the tracks, none may be narrated under the wrong name.
		Assert.All(SubtitleSources.FromTracks(tracks, [true]), s => Assert.False(s.CanNarrate));
	}
}
