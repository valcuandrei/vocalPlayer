using System.ComponentModel;
using System.Globalization;
using System.Resources;
using System.Windows.Data;
using System.Windows.Markup;

namespace VocalPlayer.Localization;

/// <summary>
/// The language of the interface. It has nothing to do with the language of subtitles or voices.
/// The texts are in Strings.resx (English) and Strings.{code}.resx. To add a language, add its file and its code to <see cref="Supported"/>.
/// </summary>
public sealed class Localizer : INotifyPropertyChanged
{
	public static readonly string[] Supported = ["en", "ro"];

	internal static readonly ResourceManager Resources = new("VocalPlayer.Localization.Strings", typeof(Localizer).Assembly);
	private static readonly CultureInfo Windows = CultureInfo.CurrentUICulture;
	private static CultureInfo _culture = CultureInfo.GetCultureInfo(Choose(null, Windows));

	private Localizer() { }

	public static Localizer Instance { get; } = new();

	/// <summary>XAML binds to this, see <see cref="LocExtension"/>.</summary>
	public string this[string key] => Text(key);

	public static string Language => _culture.Name;

	/// <summary>Tells screen readers and fonts which language the windows are in.</summary>
	public XmlLanguage XmlLanguage => XmlLanguage.GetLanguage(_culture.Name);

	public event PropertyChangedEventHandler? PropertyChanged;

	/// <param name="saved">What the user chose. Without a supported choice the Windows display language decides.</param>
	public static string Choose(string? saved, CultureInfo windows) =>
		Supported.Contains(saved) ? saved! : Supported.FirstOrDefault(l => l == windows.TwoLetterISOLanguageName) ?? Supported[0];

	/// <summary>Changes the language at once. Call it on the interface thread.</summary>
	public static void Use(string? saved)
	{
		_culture = CultureInfo.GetCultureInfo(Choose(saved, Windows));
		CultureInfo.DefaultThreadCurrentUICulture = _culture;
		Instance.PropertyChanged?.Invoke(Instance, new PropertyChangedEventArgs(Binding.IndexerName));
		Instance.PropertyChanged?.Invoke(Instance, new PropertyChangedEventArgs(nameof(XmlLanguage)));
	}

	/// <summary>A text missing from a translation appears in English.</summary>
	public static string Text(string key) => Resources.GetString(key, _culture) ?? key;

	/// <summary>Numbers and dates follow the Windows regional settings.</summary>
	public static string Text(string key, params object?[] values) => string.Format(CultureInfo.CurrentCulture, Text(key), values);

	/// <summary>"română" becomes "Română", for names that stand alone.</summary>
	public static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], _culture) + text[1..];
}

/// <summary>A message that is still correct after the language changes, because it is only looked up when shown.</summary>
public sealed class LocalizedText(string key, params object?[] values)
{
	public string Key => key;
	public override string ToString() => values.Length == 0 ? Localizer.Text(key) : Localizer.Text(key, values);
}

/// <summary>{ui:Loc Key} in XAML. Changes with the language.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class LocExtension(string key) : MarkupExtension
{
	public override object ProvideValue(IServiceProvider provider) =>
		new Binding($"[{key}]") { Source = Localizer.Instance, Mode = BindingMode.OneWay }.ProvideValue(provider);
}

/// <summary>Shows an item's ToString in a list and refreshes it when the language changes.</summary>
public sealed class ItemTextConverter : IMultiValueConverter
{
	public object Convert(object[] values, Type target, object parameter, CultureInfo culture) => values[0]?.ToString() ?? "";
	public object[] ConvertBack(object value, Type[] targets, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
