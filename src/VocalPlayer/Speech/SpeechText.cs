using System.Text.RegularExpressions;

namespace VocalPlayer.Speech;

/// <summary>Turns displayed subtitle text into text suitable for a speech engine.</summary>
public static partial class SpeechText
{
	/// <returns>An empty string when nothing in the cue can be spoken.</returns>
	public static string FromSubtitle(string text, string language)
	{
		var lines = text.Split('\n').Select(l => DialogueDash().Replace(l, "").Trim('♪', '♫', '#', ' '));
		var spoken = string.Join(' ', lines.Where(l => l.Length > 0));
		if (language.StartsWith("ro", StringComparison.OrdinalIgnoreCase))
		{
			// Legacy encodings only had the cedilla forms.
			spoken = spoken.Replace('ş', 'ș').Replace('Ş', 'Ș').Replace('ţ', 'ț').Replace('Ţ', 'Ț');
		}
		return spoken.Any(char.IsLetterOrDigit) ? spoken : "";
	}

	[GeneratedRegex(@"^\s*[-–—]\s*")]
	private static partial Regex DialogueDash();
}
