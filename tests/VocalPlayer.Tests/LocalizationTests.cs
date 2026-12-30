using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Net.Http;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using VocalPlayer.Audio;
using VocalPlayer.Data;
using VocalPlayer.Localization;
using VocalPlayer.Playback;
using VocalPlayer.Subtitles;
using VocalPlayer.UI;

namespace VocalPlayer.Tests;

public partial class TranslationTests
{
	private static readonly Dictionary<string, Dictionary<string, string>> Texts = Localizer.Supported.ToDictionary(l => l, Read);
	private static Dictionary<string, string> English => Texts["en"];

	public static TheoryData<string> Translations => [.. Localizer.Supported.Where(l => l != "en")];

	/// <summary>Only the texts of the language itself, without falling back to English.</summary>
	private static Dictionary<string, string> Read(string language)
	{
		var culture = language == "en" ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(language);
		var set = Localizer.Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
		Assert.NotNull(set);
		return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
	}

	private static string Sources([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(here, "..", "..", "..", "src", "VocalPlayer"));

	private static IEnumerable<(string Name, string Text)> SourceFiles(string pattern) => Directory.EnumerateFiles(Sources(), pattern, SearchOption.AllDirectories)
		.Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\")).Select(f => (Path.GetFileName(f), File.ReadAllText(f)));

	[Theory]
	[MemberData(nameof(Translations))]
	public void Every_text_is_translated(string language)
	{
		var texts = Texts[language];
		Assert.Empty(English.Keys.Except(texts.Keys));
		Assert.Empty(texts.Keys.Except(English.Keys));
		Assert.All(texts, t =>
		{
			Assert.False(string.IsNullOrWhiteSpace(t.Value), t.Key);
			// The same values must be filled in, or a message loses its content or fails to format.
			Assert.Equal(Values(English[t.Key]), Values(t.Value));
		});
		static IEnumerable<string> Values(string text) => Placeholder().Matches(text).Select(m => m.Value).Distinct().Order();
	}

	[Fact]
	public void Romanian_uses_the_right_letters_and_leaves_no_english()
	{
		var romanian = Texts["ro"];
		// Cedillas look similar, but are the wrong letters and are mispronounced by screen readers.
		Assert.DoesNotContain(romanian.Values, t => t.IndexOfAny(['ş', 'ţ', 'Ş', 'Ţ', 'ã', 'Ã']) >= 0);
		Assert.All("ăâîșț", letter => Assert.Contains(romanian.Values, t => t.Contains(letter)));
		string[] same = ["Encoding_utf-8", "ChannelsMono", "ChannelsStereo", "Key_Plus", "Key_Minus", "Key_PageUp", "Key_PageDown", "ShortcutChanged", "Ok"];
		Assert.Equal(same.Order(), romanian.Where(t => English[t.Key] == t.Value).Select(t => t.Key).Order());
	}

	[Fact]
	public void Every_text_used_by_the_application_exists()
	{
		var used = SourceFiles("*.cs").Concat(SourceFiles("*.xaml")).SelectMany(f => UsedKey().Matches(f.Text).Select(m => m.Groups[1].Value)).ToHashSet();
		Assert.True(used.Count > 100, "The pattern no longer matches the source code.");
		used.UnionWith(Enum.GetNames<SyncMode>().SelectMany(m => (string[])["Sync_" + m, "SyncHint_" + m]));
		used.UnionWith(Enum.GetNames<DuckingMode>().SelectMany(m => (string[])["Ducking_" + m, "DuckingHint_" + m]));
		used.UnionWith(SubtitleEncoding.Choices.Select(c => "Encoding_" + c));
		used.UnionWith(SourceFiles("MainViewModel.Settings.cs").SelectMany(f => ActionId().Matches(f.Text)).Select(m => "Action_" + m.Groups[1].Value));
		// Names that are put together, such as "Key_" + name.
		var prefixes = used.Where(k => k.EndsWith('_')).ToList();
		Assert.All(prefixes, p => Assert.Contains(English.Keys, k => k.StartsWith(p)));
		Assert.Empty(used.Except(prefixes).Except(English.Keys));
	}

	[Fact]
	public void No_text_is_written_directly_in_the_windows()
	{
		var literals = SourceFiles("*.xaml").SelectMany(f => Literal().Matches(f.Text).Select(m => $"{f.Name}: {m.Value}"))
			.Where(l => !l.EndsWith("\"Vocal Player\"") && !l.EndsWith("\"MB\"") && !l.EndsWith("\"ms\""));
		Assert.Empty(literals);
	}

	[Theory]
	[InlineData(null, "ro-RO", "ro")]
	[InlineData(null, "ro-MD", "ro")]
	[InlineData(null, "en-GB", "en")]
	[InlineData(null, "de-DE", "en")]
	[InlineData("ro", "en-US", "ro")]
	[InlineData("en", "ro-RO", "en")]
	[InlineData("klingon", "ro-RO", "ro")]
	public void The_choice_of_the_user_comes_before_windows(string? saved, string windows, string expected) =>
		Assert.Equal(expected, Localizer.Choose(saved, CultureInfo.GetCultureInfo(windows)));

	[Fact]
	public void Failures_are_explained_without_the_english_messages_of_dotnet()
	{
		Exception[] failures =
		[
			new FileNotFoundException("english"), new UnauthorizedAccessException("english"), new InvalidDataException("english"), new IOException("english"),
			new HttpRequestException("english"), new HttpRequestException("english", null, System.Net.HttpStatusCode.NotFound), new InvalidOperationException("english"),
		];
		Assert.All(failures, f =>
		{
			var reason = Errors.Describe(f);
			Assert.Contains(reason.Key, English.Keys);
			Assert.DoesNotContain("english", reason.ToString());
		});
		Assert.Equal("ErrorPiperStart", Errors.Describe(new UserException("ErrorPiperStart")).Key);
	}

	[GeneratedRegex(@"\{\d+\}")]
	private static partial Regex Placeholder();
	[GeneratedRegex("""(?:\bText\(|UserException\(|LocalizedText\(|\bShow\(|\bConfirm\(|_message = new\(|=> new\(|\? new\(|Update\(new\(|loc:Loc |(?<=Localizer\.Text\([^"\n]*(?:"\w+" : ))|(?<=Localizer\.Text\([^"\n]*\? ))"?([A-Z]\w+)(?=["}])""")]
	private static partial Regex UsedKey();
	[GeneratedRegex("""new\("(\w+)", "[^"]+", (?:\(\)|\w+\))""")]
	private static partial Regex ActionId();
	[GeneratedRegex("""(?<![\w.])(?:Text|Content|Header|Title|Label|Unit|ToolTip|AutomationProperties\.(?:Name|HelpText))="(?!\{)[^"]*[A-Za-z]{2}[^"]*"|StringFormat=[^"]*[A-Za-z]{2}[^"]*""")]
	private static partial Regex Literal();
}

/// <summary>The real windows, in both languages. They share the process-wide language, so they are one class.</summary>
public sealed class InterfaceLanguageTests : IDisposable
{
	private readonly TemporaryFolder _folder = new();
	public void Dispose() => _folder.Dispose();

	[Fact]
	public Task Changing_the_language_is_immediate_remembered_and_changes_nothing_else() => Desktop.Run(() =>
	{
		var paths = new AppPaths(_folder.Path);
		using (var viewModel = new MainViewModel(paths))
		{
			viewModel.InterfaceLanguage = "en";
			var settings = new SettingsWindow(viewModel);
			var bar = new ControlBar(viewModel);
			var mode = viewModel.SelectedSyncMode;
			var voice = viewModel.SelectedVoice;
			var voiceLanguage = viewModel.VoiceManager.Language;
			viewModel.OpenFiles(["C:\\film.srt"]);
			Assert.Equal("Open a movie first, then its subtitles.", viewModel.Status);
			Desktop.Settle();
			Assert.Equal("Settings - Vocal Player", settings.Title);

			viewModel.InterfaceLanguage = "ro";
			Desktop.Settle();
			Assert.Equal("Setări - Vocal Player", settings.Title);
			Assert.Equal("Redare", bar.PlayPause.Content);
			Assert.Equal("Deschideți mai întâi filmul, apoi subtitrările.", viewModel.Status); // also a message already on screen
			Assert.Equal("Adaptare automată (recomandat)", mode.ToString());
			Assert.Equal("Fără subtitrări", viewModel.SelectedSubtitles.ToString());
			Assert.Equal("Spațiu", viewModel.Shortcuts.Get(viewModel.Shortcuts.Actions[0])!.Value.DisplayName);
			Assert.Equal(["English", "Română"], viewModel.InterfaceLanguages.Select(l => l.ToString()));
			Assert.Equal((mode, voice, voiceLanguage), (viewModel.SelectedSyncMode, viewModel.SelectedVoice, viewModel.VoiceManager.Language));
			settings.Close();
		}
		Assert.Equal("ro", AppSettings.Load(paths.Settings).Language);
		Localizer.Use("en");
		using var restarted = new MainViewModel(paths);
		Assert.Equal("ro", restarted.InterfaceLanguage);
		Assert.Equal("Redare", restarted.PlayPauseText);
	});

	[Fact]
	public Task Language_names_follow_the_interface() => Desktop.Run(() =>
	{
		Localizer.Use("ro");
		Assert.Equal(("română", "neerlandeză", "norvegiană", "Statele Unite ale Americii"),
			(Languages.DisplayName("rum"), Languages.DisplayName("nl"), Languages.DisplayName("nb"), Languages.CountryName("en_US")));
		Assert.Equal("Franceză, Comentarii, 3 canale", new MovieTrack(1, 0, "Comentarii", "fr", "", 3).Label);
		Localizer.Use("en");
		Assert.Equal("Romanian", Languages.DisplayName("ro"));
	});

	/// <summary>Sizes are what the screen leaves for the window, so the last one is a small laptop.</summary>
	[Theory]
	[InlineData("en", 1900, 1000)]
	[InlineData("ro", 1900, 1000)]
	[InlineData("ro", 1280, 680)]
	public Task Nothing_is_cut_off_at_any_size(string language, double screenWidth, double screenHeight) => Desktop.Run(() =>
	{
		var viewModel = new MainViewModel(new AppPaths(_folder.Path)) { InterfaceLanguage = language };
		var start = new MainWindow(viewModel); // disposes the view model when it closes
		viewModel.InterfaceScale = 100;
		var problems = new List<string>();
		foreach (var scale in (int[])[100, 130, 160, 200, 250])
		{
			viewModel.InterfaceScale = scale;
			Desktop.ShowOffScreen(start, screenWidth, screenHeight, new Size(640, 480), scale); // the smallest the user can make it
			problems.AddRange(Layout.Check(start).Select(p => $"{scale}% start: {p}"));
			var settings = new SettingsWindow(viewModel);
			Desktop.ShowOffScreen(settings, screenWidth, screenHeight, new Size(520, 400), scale);
			foreach (TabItem tab in settings.Tabs.Items)
			{
				tab.IsSelected = true;
				Desktop.Settle();
				problems.AddRange(Layout.Check(settings).Select(p => $"{scale}% {tab.Header}: {p}"));
			}
			settings.Close();

			var bar = new Window { Content = new ControlBar(viewModel) { LayoutTransform = new ScaleTransform(scale / 100.0, scale / 100.0) } };
			Desktop.ShowOffScreen(bar, screenWidth, screenHeight, new Size(640, 480), scale);
			problems.AddRange(Layout.Check(bar).Select(p => $"{scale}% controls: {p}"));
			bar.Close();

			var question = new MessageWindow(Localizer.Text("ConfirmClearEverything"), question: true, scale / 100.0) { MaxWidth = screenWidth, MaxHeight = screenHeight };
			Desktop.ShowOffScreen(question);
			problems.AddRange(Layout.Check(question).Select(p => $"{scale}% question: {p}"));
			question.Close();
		}
		start.Close();
		Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct()));
	});
}

/// <summary>One interface thread with the application's styles, because WPF allows a single Application per process.</summary>
internal static class Desktop
{
	private static readonly Lazy<Dispatcher> Thread = new(() =>
	{
		var ready = new TaskCompletionSource<Dispatcher>();
		var thread = new Thread(() =>
		{
			try
			{
				new App { ShutdownMode = ShutdownMode.OnExplicitShutdown }.LoadTheme();
				ready.SetResult(Dispatcher.CurrentDispatcher);
			}
			catch (Exception e)
			{
				ready.SetException(e);
				return;
			}
			Dispatcher.Run();
		}) { IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		return ready.Task.Result;
	});

	public static Task Run(Action test) => Thread.Value.InvokeAsync(test).Task;

	/// <summary>Runs bindings, layout and rendering that are waiting.</summary>
	public static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

	public static void ShowOffScreen(Window window, double screenWidth, double screenHeight, Size normal, int scale)
	{
		window.MinWidth = window.MinHeight = 0;
		window.Width = Math.Min(normal.Width * scale / 100, screenWidth);
		window.Height = Math.Min(normal.Height * scale / 100, screenHeight);
		ShowOffScreen(window);
	}

	public static void ShowOffScreen(Window window)
	{
		(window.WindowStartupLocation, window.Left, window.Top) = (WindowStartupLocation.Manual, -20000, -20000);
		(window.ShowActivated, window.ShowInTaskbar) = (false, false);
		window.Show();
		Settle();
	}
}

/// <summary>Finds texts and controls that are cut off, outside the window or on top of each other.</summary>
internal static class Layout
{
	public static IEnumerable<string> Check(Window window)
	{
		var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
		var elements = Descendants(root).OfType<FrameworkElement>().Where(e => e.IsVisible && e.ActualWidth > 0).ToList();
		foreach (var text in elements.OfType<TextBlock>().Where(t => t.Text.Length > 0))
		{
			for (DependencyObject? e = text; e is not (null or Window or ScrollContentPresenter); e = VisualTreeHelper.GetParent(e))
			{
				if (e is not FrameworkElement part || LayoutInformation.GetLayoutClip(part) is not { } clip) continue;
				var bounds = text.TransformToAncestor(part) is var place ? place.TransformBounds(new Rect(text.RenderSize)) : default;
				if (!Contains(clip.Bounds, bounds) || e == text) yield return $"text cut off: {text.Text}";
			}
		}

		var leaves = elements.Where(e => e is ButtonBase or Selector and not TabControl or TextBoxBase or Slider or TabItem || (e is TextBlock { Text.Length: > 0 } && !IsInsideControl(e)))
			.Where(e => !IsInsideControl(e)).Select(e => (Element: e, Bounds: e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize)))).ToList();
		foreach (var (element, bounds) in leaves)
		{
			var scroll = Ancestors(element).OfType<ScrollContentPresenter>().FirstOrDefault();
			var visible = scroll is null ? new Rect(root.RenderSize) : scroll.TransformToAncestor(root).TransformBounds(new Rect(scroll.RenderSize));
			// Vertically a scrolled page may be longer than its view. Nothing scrolls sideways.
			if (bounds.Left < visible.Left - 1 || bounds.Right > visible.Right + 1 || (scroll is null && bounds.Bottom > visible.Bottom + 1)) yield return $"outside the window: {Name(element)}";
			if (scroll is not null && visible.Height < 96) yield return $"only {visible.Height:0} left to scroll: {Name(element)}";
		}
		for (var i = 0; i < leaves.Count; i++)
		{
			for (var j = i + 1; j < leaves.Count; j++)
			{
				if (Ancestors(leaves[i].Element).OfType<ScrollContentPresenter>().FirstOrDefault() != Ancestors(leaves[j].Element).OfType<ScrollContentPresenter>().FirstOrDefault()) continue;
				var overlap = Rect.Intersect(leaves[i].Bounds, leaves[j].Bounds);
				if (!overlap.IsEmpty && overlap is { Width: > 2, Height: > 2 }) yield return $"overlap: {Name(leaves[i].Element)} and {Name(leaves[j].Element)}";
			}
		}
	}

	private static bool Contains(Rect outer, Rect inner)
	{
		outer.Inflate(1.5, 1.5);
		return outer.Contains(inner);
	}

	private static bool IsInsideControl(FrameworkElement element) => Ancestors(element).Any(a => a is ButtonBase or ComboBox or TextBoxBase or Slider or TabItem);
	private static string Name(FrameworkElement e) => e is TextBlock text ? text.Text : $"{e.GetType().Name} {System.Windows.Automation.AutomationProperties.GetName(e)}{(e as ContentControl)?.Content}";

	private static IEnumerable<DependencyObject> Ancestors(DependencyObject element)
	{
		for (var e = VisualTreeHelper.GetParent(element); e is not null; e = VisualTreeHelper.GetParent(e)) yield return e;
	}

	private static IEnumerable<DependencyObject> Descendants(DependencyObject element)
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
		{
			var child = VisualTreeHelper.GetChild(element, i);
			yield return child;
			foreach (var e in Descendants(child)) yield return e;
		}
	}
}
