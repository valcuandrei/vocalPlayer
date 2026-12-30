using System.Text;

namespace VocalPlayer.Subtitles;

public static class SubtitleEncoding
{
	static SubtitleEncoding() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

	/// <summary>Encodings offered for files whose encoding is guessed wrong.</summary>
	public static readonly string[] Choices =
	[
		"utf-8", "windows-1250", "iso-8859-2", "windows-1251", "koi8-r", "windows-1252", "windows-1253", "windows-1254", "windows-1255", "windows-1256", "windows-1257", "windows-1258",
	];

	/// <summary>A BOM decides, then valid UTF-8, then the usual Windows code page of the language.</summary>
	public static string Decode(byte[] bytes, string language, string? encoding = null)
	{
		if (bytes is [0xEF, 0xBB, 0xBF, ..]) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
		if (bytes is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
		if (bytes is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
		if (!string.IsNullOrEmpty(encoding) && Choices.Contains(encoding)) return Encoding.GetEncoding(encoding).GetString(bytes);
		try
		{
			return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
		}
		catch (DecoderFallbackException)
		{
			return Encoding.GetEncoding(LegacyCodePage(language)).GetString(bytes);
		}
	}

	private static int LegacyCodePage(string language) => language switch
	{
		"ro" or "pl" or "cs" or "sk" or "hu" or "sl" or "hr" or "bs" or "sq" => 1250,
		"ru" or "uk" or "bg" or "mk" or "sr" or "be" or "kk" or "tt" => 1251,
		"el" => 1253,
		"tr" or "az" => 1254,
		"he" => 1255,
		"ar" or "fa" or "ur" => 1256,
		"et" or "lv" or "lt" => 1257,
		"vi" => 1258,
		_ => 1252,
	};
}
