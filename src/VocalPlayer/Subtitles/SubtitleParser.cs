using System.Globalization;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;

namespace VocalPlayer.Subtitles;

/// <param name="Text">Plain text, markup removed, line breaks preserved.</param>
public sealed record SubtitleCue(TimeSpan Start, TimeSpan End, string Text);

public enum SubtitleFormat { Srt, Ass, WebVtt }

/// <summary>Reads SRT, WebVTT, ASS and SSA. Tolerant, because subtitle files found in practice often are not valid.</summary>
public static partial class SubtitleParser
{
	public static readonly string[] Extensions = [".srt", ".ass", ".ssa", ".vtt"];

	public static bool IsSubtitleFile(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

	/// <param name="language">Two-letter language, used to guess a legacy encoding.</param>
	/// <param name="encoding">Overrides detection, for example "windows-1250".</param>
	public static IReadOnlyList<SubtitleCue> Load(string path, string language, string? encoding = null)
	{
		var text = SubtitleEncoding.Decode(File.ReadAllBytes(path), language, encoding);
		return Parse(text);
	}

	/// <summary>Detects the format from the content, because extensions are sometimes wrong.</summary>
	public static IReadOnlyList<SubtitleCue> Parse(string text)
	{
		var trimmed = text.TrimStart('\uFEFF', ' ', '\r', '\n');
		var format = trimmed.StartsWith("WEBVTT", StringComparison.Ordinal) ? SubtitleFormat.WebVtt
			: AssEvents().IsMatch(text) ? SubtitleFormat.Ass
			: SubtitleFormat.Srt;
		return format == SubtitleFormat.Ass ? Tidy(ParseAss(text)) : Tidy(ParseTimedBlocks(text));
	}

	/// <summary>Removes the markup of one subtitle.</summary>
	public static string PlainText(string text, SubtitleFormat format)
	{
		if (format == SubtitleFormat.Ass)
		{
			if (Drawing().IsMatch(text)) return "";
			text = text.Replace("\\N", "\n").Replace("\\n", "\n").Replace("\\h", " ");
		}
		text = Markup().Replace(text, "");
		if (text.Contains('&')) text = WebUtility.HtmlDecode(text);
		var lines = text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Replace('\u00A0', ' ').Trim('\u200E', '\u200F', ' ', '\t'));
		return string.Join('\n', lines.Where(l => l.Length > 0));
	}

	/// <summary>Sorts, drops empty cues, and joins cues that only continue the previous text, as ASS effects and roll-up captions do.</summary>
	public static IReadOnlyList<SubtitleCue> Tidy(IEnumerable<SubtitleCue> cues)
	{
		var result = new List<SubtitleCue>();
		foreach (var cue in cues.Where(c => c.Text.Length > 0 && c.End > c.Start).OrderBy(c => c.Start))
		{
			var same = result.FindLastIndex(c => c.Text == cue.Text && c.End >= cue.Start - TimeSpan.FromMilliseconds(50));
			if (same >= 0) result[same] = result[same] with { End = cue.End > result[same].End ? cue.End : result[same].End };
			// Two people talking at once are one utterance.
			else if (result.Count > 0 && result[^1].Start == cue.Start && result[^1].End == cue.End) result[^1] = cue with { Text = $"{result[^1].Text}\n{cue.Text}" };
			else result.Add(cue);
		}
		return result;
	}

	/// <summary>SRT and WebVTT. Tolerates missing indexes and blank lines, and '.' as the millisecond separator.</summary>
	private static IEnumerable<SubtitleCue> ParseTimedBlocks(string content)
	{
		var lines = content.ReplaceLineEndings("\n").Split('\n');
		for (var i = 0; i < lines.Length; i++)
		{
			var timing = Timing().Match(lines[i]);
			if (!timing.Success) continue;

			var text = new List<string>();
			while (i + 1 < lines.Length && !Timing().IsMatch(lines[i + 1]))
			{
				i++;
				// A line directly before the next timing line, after a blank one or numeric, is the next cue's identifier.
				var isIdentifier = i + 1 < lines.Length && Timing().IsMatch(lines[i + 1])
					&& (int.TryParse(lines[i], out _) || (i > 0 && lines[i - 1].Trim().Length == 0));
				if (isIdentifier) break;
				// A blank line followed by a WebVTT comment or style block ends the cue.
				if (lines[i].Trim().Length == 0 && i + 1 < lines.Length && VttBlock().IsMatch(lines[i + 1])) break;
				text.Add(lines[i]);
			}
			yield return new SubtitleCue(ReadTime(timing, 1), ReadTime(timing, 5), PlainText(string.Join('\n', text), SubtitleFormat.Srt));
		}
	}

	private static IEnumerable<SubtitleCue> ParseAss(string content)
	{
		string[] fields = [];
		var inEvents = false;
		foreach (var raw in content.ReplaceLineEndings("\n").Split('\n'))
		{
			var line = raw.Trim();
			if (line.StartsWith('[')) inEvents = line.Equals("[Events]", StringComparison.OrdinalIgnoreCase);
			else if (inEvents && line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
				fields = [.. line[7..].Split(',').Select(f => f.Trim().ToLowerInvariant())];
			else if (inEvents && line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase) && fields.Length > 0)
			{
				var values = line[9..].Split(',', fields.Length);
				var (start, end, text) = (Array.IndexOf(fields, "start"), Array.IndexOf(fields, "end"), Array.IndexOf(fields, "text"));
				if (values.Length != fields.Length || start < 0 || end < 0 || text < 0) continue;
				if (!TimeSpan.TryParse(values[start], CultureInfo.InvariantCulture, out var from)) continue;
				if (!TimeSpan.TryParse(values[end], CultureInfo.InvariantCulture, out var to)) continue;
				yield return new SubtitleCue(from, to, PlainText(values[text], SubtitleFormat.Ass));
			}
		}
	}

	private static TimeSpan ReadTime(Match match, int group)
	{
		int Part(int offset) => match.Groups[group + offset] is { Success: true, Length: > 0 } g ? int.Parse(g.Value, CultureInfo.InvariantCulture) : 0;
		var millis = int.Parse(match.Groups[group + 3].Value.PadRight(3, '0'), CultureInfo.InvariantCulture);
		return new TimeSpan(0, Part(0), Part(1), Part(2), millis);
	}

	// Hours are optional in WebVTT.
	[GeneratedRegex(@"^\s*(?:(\d{1,3}):)?(\d{1,2}):(\d{1,2})[,.](\d{1,3})\s*-->\s*(?:(\d{1,3}):)?(\d{1,2}):(\d{1,2})[,.](\d{1,3})")]
	private static partial Regex Timing();

	[GeneratedRegex(@"</?[a-zA-Z][^>]*>|<\d[\d:.]*>|\{\\[^}]*\}")]
	private static partial Regex Markup();

	[GeneratedRegex(@"\{[^}]*\\p[1-9][^}]*\}")]
	private static partial Regex Drawing();

	[GeneratedRegex(@"^(NOTE|STYLE|REGION)(\s|$)")]
	private static partial Regex VttBlock();

	[GeneratedRegex(@"^\s*\[Events\]\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
	private static partial Regex AssEvents();
}
