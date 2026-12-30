using System.Windows.Input;
using VocalPlayer.Data;
using VocalPlayer.Playback;
using VocalPlayer.Speech;
using VocalPlayer.UI;

namespace VocalPlayer.Tests;

public sealed class SettingsAndHistoryTests : IDisposable
{
	private readonly TemporaryFolder _folder = new();
	public void Dispose() => _folder.Dispose();

	[Fact]
	public void Settings_survive_a_restart()
	{
		var path = _folder.File("settings.json");
		var settings = new AppSettings { InitialBuffer = 60, Defaults = { SyncMode = SyncMode.Continue, Voice = "piper:x" }, Shortcuts = { ["PlayPause"] = "P" } };
		settings.Save(path);
		var loaded = AppSettings.Load(path);
		Assert.Equal((60, SyncMode.Continue, "piper:x", "P"), (loaded.InitialBuffer, loaded.Defaults.SyncMode, loaded.Defaults.Voice, loaded.Shortcuts["PlayPause"]));
	}

	[Theory]
	[InlineData("{ broken")]
	[InlineData("{ \"Defaults\": null, \"Shortcuts\": null, \"InterfaceScale\": 9000 }")]
	[InlineData("null")]
	public void Bad_settings_never_prevent_starting(string json)
	{
		var settings = AppSettings.Load(_folder.File("settings.json", json));
		Assert.InRange(settings.InterfaceScale, 100, 250);
		Assert.NotNull(settings.Defaults);
		Assert.NotNull(settings.Shortcuts);
	}

	[Fact]
	public void The_portable_version_keeps_its_data_beside_it()
	{
		var redirected = _folder.File("elsewhere");
		_folder.File(@"installed\language.txt", "ro\r\n");
		_folder.File(@"portable\portable.txt", "");
		var portable = AppPaths.For(_folder.File("portable"), null);
		Assert.Equal((_folder.File(@"portable\Data"), null), (portable.Root, portable.InstallerLanguage));
		var installed = AppPaths.For(_folder.File("installed"), redirected);
		Assert.Equal((redirected, "ro"), (installed.Root, installed.InstallerLanguage));
	}

	[Fact]
	public void New_movies_inherit_taste_but_not_timing_or_tracks()
	{
		var next = new MoviePreferences { Voice = "v", MovieVolume = 50, SubtitleOffset = 300, AudioOffset = 20, AudioTrack = 2, Subtitles = "x", PlaybackSpeed = 120 }.ForNewMovie();
		Assert.Equal(("v", 50), (next.Voice, next.MovieVolume));
		Assert.Equal((0, 0, null, null, 100), (next.SubtitleOffset, next.AudioOffset, next.AudioTrack, next.Subtitles, next.PlaybackSpeed));
	}

	[Fact]
	public void History_remembers_updates_and_forgets()
	{
		var path = _folder.File("history.db");
		var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
		using (var history = new MovieHistory(path))
		{
			history.Save(new MovieRecord(@"D:\Știință.mkv", TimeSpan.FromSeconds(5), TimeSpan.FromHours(1), now, new() { SubtitleOffset = 250 }));
			history.Save(new MovieRecord(@"D:\b.mkv", TimeSpan.Zero, TimeSpan.FromHours(1), now.AddMinutes(1), new()));
			history.Save(new MovieRecord(@"D:\Știință.mkv", TimeSpan.FromSeconds(90), TimeSpan.FromHours(1), now.AddMinutes(2), new() { SubtitleOffset = 500 }));
		}
		using (var history = new MovieHistory(path))
		{
			Assert.Equal([@"D:\Știință.mkv", @"D:\b.mkv"], history.Recent(10).Select(m => m.Path));
			var movie = history.Find(@"D:\Știință.mkv")!;
			Assert.Equal((90, 500), (movie.Position.TotalSeconds, movie.Preferences!.SubtitleOffset));
			history.Remove(@"D:\Știință.mkv");
			Assert.Null(history.Find(@"D:\Știință.mkv"));
			history.Clear();
			Assert.Empty(history.Recent(10));
		}
		Assert.DoesNotContain("b.mkv", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path)));
	}

	[Fact]
	public void A_damaged_history_is_set_aside()
	{
		var path = _folder.File("history.db", new string('x', 5000));
		using var history = new MovieHistory(path);
		Assert.Empty(history.Recent(1));
		Assert.True(File.Exists(path + ".invalid"));
	}
}

public sealed class SpeechCacheTests : IDisposable
{
	private readonly TemporaryFolder _folder = new();
	private static readonly SpeechAudio Audio = new([1, -2, 300, short.MinValue, short.MaxValue], 22050);
	public void Dispose() => _folder.Dispose();

	private SpeechCache Cache(long limit = 1_000_000) => new(_folder.File("cache"), limit);

	[Fact]
	public void Returns_exactly_what_was_stored_and_only_for_the_same_request()
	{
		Cache().Store("voice", "Bună", 1, Audio);
		var cache = Cache(); // as after a restart
		var found = cache.Find("voice", "Bună", 1)!;
		Assert.Equal(Audio.Samples, found.Samples);
		Assert.Equal(22050, found.SampleRate);
		Assert.Null(cache.Find("voice", "Buna", 1));
		Assert.Null(cache.Find("voice", "Bună", 1.05));
		Assert.Null(cache.Find("other", "Bună", 1));
	}

	[Fact]
	public void Removes_the_least_recently_used_first()
	{
		var cache = Cache(limit: 100_000);
		var large = new SpeechAudio(new short[15_000], 22050); // 30 kB
		foreach (var text in (string[])["a", "b", "c"])
		{
			cache.Store("v", text, 1, large);
			Thread.Sleep(20);
		}
		Assert.NotNull(cache.Find("v", "a", 1));
		Thread.Sleep(20);
		cache.Store("v", "d", 1, large);
		Assert.Null(cache.Find("v", "b", 1));
		Assert.NotNull(cache.Find("v", "a", 1));
		Assert.NotNull(cache.Find("v", "d", 1));
		Assert.InRange(cache.SizeBytes, 1, 100_000);
		cache.LimitBytes = 40_000;
		Assert.InRange(cache.SizeBytes, 1, 40_000);
		cache.Clear();
		Assert.Equal(0, cache.SizeBytes);
	}

	[Fact]
	public void Damaged_files_are_generated_again()
	{
		var cache = Cache();
		cache.Store("v", "a", 1, Audio);
		var file = Directory.GetFiles(_folder.Path, "*.wav", SearchOption.AllDirectories).Single();
		File.WriteAllText(file, "damaged");
		Assert.Null(cache.Find("v", "a", 1));
		Assert.False(File.Exists(file));
	}

	[Fact]
	public async Task The_engine_runs_once_per_utterance()
	{
		var tts = new FakeTts();
		using var engine = new CachedTtsEngine(tts, Cache());
		var first = await engine.SynthesizeAsync("Unu", 1);
		var second = await engine.SynthesizeAsync("Unu", 1);
		Assert.Single(tts.Requests);
		Assert.Equal(first.Samples.Length, second.Samples.Length);
	}
}

public class VoiceCatalogTests
{
	[Fact]
	public void Every_voice_is_complete_and_verifiable()
	{
		Assert.Contains(Voices.Catalog, v => v.Key == "ro_RO-mihai-medium");
		Assert.All(Voices.Catalog, v =>
		{
			Assert.All((string[])[v.Model, v.Config, v.Card], hash => Assert.Equal(64, hash.Length));
			Assert.NotEmpty(v.License);
			Assert.NotEmpty(v.Source);
			Assert.True(v.Size > 1_000_000);
			// Keys become folder names.
			Assert.Equal(-1, v.Key.IndexOfAny(Path.GetInvalidFileNameChars()));
			Assert.NotEmpty(Voices.Neural(v.Key).ShortName);
		});
	}
}

public class ShortcutTests
{
	private static readonly UserAction Play = new("Play", "Space", () => { });
	private static readonly UserAction Slower = new("Slower", "[", () => { });
	private readonly AppSettings _settings = new();
	private readonly Shortcuts _shortcuts;

	public ShortcutTests() => _shortcuts = new Shortcuts([Play, Slower], _settings);

	[Theory]
	[InlineData("Space")]
	[InlineData("Ctrl+Shift+Left")]
	[InlineData("[")]
	[InlineData("5")]
	[InlineData("Ctrl+Comma")]
	[InlineData("F11")]
	public void Text_round_trips(string text)
	{
		Assert.True(Shortcut.TryParse(text, out var shortcut));
		Assert.Equal(text, shortcut.ToString());
	}

	[Theory]
	[InlineData("")]
	[InlineData("Tab")]
	[InlineData("Escape")]
	[InlineData("Alt+F4")]
	[InlineData("Banana")]
	[InlineData("12")]
	public void Rejects_reserved_and_unknown_keys(string text) => Assert.False(Shortcut.TryParse(text, out _));

	[Fact]
	public void A_key_moves_to_the_action_it_is_given_to()
	{
		var space = new Shortcut(Key.Space, ModifierKeys.None);
		Assert.Equal(Play, _shortcuts.Find(space));
		Assert.Equal(Play, _shortcuts.Set(Slower, space));
		Assert.Equal(Slower, _shortcuts.Find(space));
		Assert.Null(_shortcuts.Get(Play));
		_shortcuts.Reset();
		Assert.Equal(Play, _shortcuts.Find(space));
		Assert.Empty(_settings.Shortcuts);
	}

	[Fact]
	public void An_unreadable_shortcut_only_disables_itself()
	{
		_settings.Shortcuts["Play"] = "Nonsense";
		Assert.Null(_shortcuts.Get(Play));
		Assert.NotNull(_shortcuts.Get(Slower));
	}
}
