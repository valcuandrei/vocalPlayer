using System.Globalization;
using System.Runtime.InteropServices;
using VocalPlayer.Localization;

namespace VocalPlayer.Subtitles;

/// <summary>Language tags as found in movie files and file names: "ro", "ron", "rum", "ro-RO", "Romanian".</summary>
public static class Languages
{
	private static readonly CultureInfo[] Known = [.. CultureInfo.GetCultures(CultureTypes.NeutralCultures).Where(c => c.TwoLetterISOLanguageName.Length == 2 && c.Name.Length == 2)];

	// ISO 639-2 "bibliographic" codes, which Matroska uses and .NET does not know.
	private static readonly Dictionary<string, string> Bibliographic = new()
	{
		["alb"] = "sq", ["arm"] = "hy", ["baq"] = "eu", ["bur"] = "my", ["chi"] = "zh", ["cze"] = "cs", ["dut"] = "nl", ["fre"] = "fr",
		["geo"] = "ka", ["ger"] = "de", ["gre"] = "el", ["ice"] = "is", ["mac"] = "mk", ["may"] = "ms", ["per"] = "fa", ["rum"] = "ro",
		["slo"] = "sk", ["wel"] = "cy", ["nor"] = "no", ["nob"] = "no", ["nb"] = "no", ["nn"] = "no",
	};

	/// <returns>The two-letter code, or null when the tag is missing, undefined or not a language.</returns>
	public static string? Normalize(string? tag)
	{
		if (string.IsNullOrWhiteSpace(tag)) return null;
		var name = tag.Trim().ToLowerInvariant().Split('-', '_')[0];
		if (Bibliographic.TryGetValue(name, out var code)) return code;
		return Known.FirstOrDefault(c => c.Name == name || c.ThreeLetterISOLanguageName == name
			|| c.EnglishName.Equals(name, StringComparison.OrdinalIgnoreCase) || c.NativeName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Name;
	}

	/// <summary>The language's name in the language of the interface, or null when the tag is not a language.</summary>
	public static string? DisplayName(string? tag) => Normalize(tag) is { } code ? Icu(code, uloc_getDisplayLanguage) ?? CultureInfo.GetCultureInfo(code).EnglishName : null;

	/// <param name="locale">Language and country, such as "ro_RO".</param>
	public static string CountryName(string locale) => Icu(locale, uloc_getDisplayCountry) ?? locale;

	private delegate int IcuName(string locale, string displayLocale, [Out] char[] name, int capacity, out int error);

	/// <summary>Windows includes ICU, which knows these names in every language. CultureInfo only offers them in English and the language of Windows.</summary>
	private static string? Icu(string locale, IcuName function)
	{
		try
		{
			var name = new char[100];
			var length = function(locale, Localizer.Language, name, name.Length, out var error);
			return error <= 0 && length is > 0 and < 100 ? new string(name, 0, length) : null;
		}
		catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
		{
			return null;
		}
	}

	[DllImport("icu.dll", CharSet = CharSet.Unicode)]
	private static extern int uloc_getDisplayLanguage([MarshalAs(UnmanagedType.LPStr)] string locale, [MarshalAs(UnmanagedType.LPStr)] string displayLocale, [Out] char[] name, int capacity, out int error);

	[DllImport("icu.dll", CharSet = CharSet.Unicode)]
	private static extern int uloc_getDisplayCountry([MarshalAs(UnmanagedType.LPStr)] string locale, [MarshalAs(UnmanagedType.LPStr)] string displayLocale, [Out] char[] name, int capacity, out int error);
}
