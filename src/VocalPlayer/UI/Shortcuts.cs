using System.Windows.Input;
using VocalPlayer.Data;
using VocalPlayer.Localization;

namespace VocalPlayer.UI;

/// <summary>Something the user can do with a key.</summary>
public sealed record UserAction(string Id, string DefaultShortcut, Action Execute)
{
	public string NameKey => "Action_" + Id;
	public string Name => Localizer.Text(NameKey);
}

public readonly record struct Shortcut(Key Key, ModifierKeys Modifiers)
{
	private static readonly Dictionary<Key, string> Names = new()
	{
		[Key.OemOpenBrackets] = "[", [Key.OemCloseBrackets] = "]", [Key.OemComma] = "Comma", [Key.OemPeriod] = "Period",
		[Key.OemPlus] = "Plus", [Key.OemMinus] = "Minus", [Key.Next] = "PageDown", [Key.Prior] = "PageUp",
	};

	private static readonly HashSet<string> Translated = ["Space", "Left", "Right", "Up", "Down", "Comma", "Period", "Plus", "Minus", "PageUp", "PageDown"];

	/// <summary>Keys needed to move around and to leave fullscreen.</summary>
	public bool IsAllowed => Key is not (Key.None or Key.Tab or Key.Enter or Key.Escape or Key.System or Key.Apps or Key.LWin or Key.RWin
		or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
		or Key.ImeProcessed or Key.DeadCharProcessed) && !Modifiers.HasFlag(ModifierKeys.Windows) && !(Key == Key.F4 && Modifiers == ModifierKeys.Alt);

	public static Shortcut From(KeyEventArgs e) => new(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);

	public static bool TryParse(string? text, out Shortcut shortcut)
	{
		shortcut = default;
		if (string.IsNullOrWhiteSpace(text)) return false;
		var parts = text.Split('+');
		var modifiers = ModifierKeys.None;
		foreach (var part in parts[..^1])
		{
			switch (part)
			{
				case "Ctrl": modifiers |= ModifierKeys.Control; break;
				case "Shift": modifiers |= ModifierKeys.Shift; break;
				case "Alt": modifiers |= ModifierKeys.Alt; break;
				default: return false;
			}
		}
		var name = parts[^1];
		var key = Names.FirstOrDefault(n => n.Value == name).Key;
		if (key == Key.None && !(name.Length == 1 && char.IsDigit(name[0]) ? Enum.TryParse("D" + name, out key) : !int.TryParse(name, out _) && Enum.TryParse(name, out key))) return false;
		shortcut = new Shortcut(key, modifiers);
		return shortcut.IsAllowed;
	}

	/// <summary>For the settings file; the same in every language.</summary>
	public override string ToString()
	{
		if (Key == Key.None) return "";
		return WithModifiers(Names.TryGetValue(Key, out var known) ? known : Key is >= Key.D0 and <= Key.D9 ? ((int)(Key - Key.D0)).ToString() : Key.ToString());
	}

	/// <summary>For people. Keys without a translation, such as Insert, are called what is printed on them.</summary>
	public string DisplayName
	{
		get
		{
			var name = ToString().Split('+')[^1];
			return Key == Key.None ? ""
				: WithModifiers(Translated.Contains(name) ? Localizer.Text("Key_" + name)
				: Key is >= Key.NumPad0 and <= Key.NumPad9 ? Localizer.Text("Key_NumPad", Key - Key.NumPad0)
				: name.StartsWith("Oem", StringComparison.Ordinal) ? Native.KeyCharacter(Key) ?? name
				: name);
		}
	}

	private string WithModifiers(string name) =>
		(Modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (Modifiers.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") + (Modifiers.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + name;
}

/// <summary>The current key for each action. Only differences from the defaults are stored.</summary>
public sealed class Shortcuts(IReadOnlyList<UserAction> actions, AppSettings settings)
{
	public IReadOnlyList<UserAction> Actions => actions;

	public Shortcut? Get(UserAction action) =>
		Shortcut.TryParse(settings.Shortcuts.GetValueOrDefault(action.Id, action.DefaultShortcut), out var shortcut) ? shortcut : null;

	public UserAction? Find(Shortcut shortcut) => actions.FirstOrDefault(a => Get(a) == shortcut);

	/// <summary>A key does one thing, so it is taken from the action that had it.</summary>
	/// <returns>The action that lost its shortcut, if any.</returns>
	public UserAction? Set(UserAction action, Shortcut? shortcut)
	{
		var previous = shortcut is { } wanted ? actions.FirstOrDefault(a => a != action && Get(a) == wanted) : null;
		if (previous is not null) settings.Shortcuts[previous.Id] = "";
		var text = shortcut?.ToString() ?? "";
		if (text == action.DefaultShortcut) settings.Shortcuts.Remove(action.Id);
		else settings.Shortcuts[action.Id] = text;
		return previous;
	}

	public void Reset() => settings.Shortcuts.Clear();
}
