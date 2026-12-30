using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using VocalPlayer.Audio;
using VocalPlayer.Data;
using VocalPlayer.Localization;
using VocalPlayer.Playback;
using VocalPlayer.Speech;
using VocalPlayer.Subtitles;
using VocalPlayer.UI;

namespace VocalPlayer;

/// <param name="Key">The text to show, looked up each time because the language can change.</param>
public sealed record Choice<T>(T Value, string Key)
{
	/// <summary>What the list shows and screen readers say.</summary>
	public override string ToString() => Localizer.Text(Key);
}

/// <summary>A language in its own words, so that it can be found by someone who cannot read the current one.</summary>
public sealed record InterfaceLanguageChoice(string Code)
{
	public override string ToString() => CultureInfo.GetCultureInfo(Code) is var culture ? culture.TextInfo.ToUpper(culture.NativeName[0]) + culture.NativeName[1..] : Code;
}

public sealed record RecentMovie(string Path, string Name, string Details)
{
	public string ForgetName => Localizer.Text("ForgetMovie", Name);
}

/// <summary>Preferences, shortcuts, history and storage.</summary>
public sealed partial class MainViewModel
{
	private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(15);

	private readonly AppPaths _paths;
	private readonly MovieHistory _history;
	private readonly SpeechCache _cache;
	private readonly Voices _voices;
	private AppSettings _settings;
	private MoviePreferences _prefs;
	private bool _dirty;
	private bool _forgetMovie;
	private DateTime _saved = DateTime.UtcNow;
	private long? _cacheSize;

	public VoiceManagerViewModel VoiceManager { get; }

	// ---- This movie ----

	public double PlaybackSpeed
	{
		get => _prefs.PlaybackSpeed;
		set
		{
			_prefs.PlaybackSpeed = (int)Math.Clamp(value, 50, 200);
			_player.SetSpeed(_prefs.PlaybackSpeed / 100.0);
			SpeechChanged();
		}
	}

	/// <summary>Seconds; positive is later.</summary>
	public double SubtitleOffset
	{
		get => _prefs.SubtitleOffset / 1000.0;
		set
		{
			_prefs.SubtitleOffset = (int)Math.Round(Math.Clamp(value, -600, 600) * 1000);
			ApplyOffsets();
			Changed();
		}
	}

	/// <inheritdoc cref="SubtitleOffset"/>
	public double AudioOffset
	{
		get => _prefs.AudioOffset / 1000.0;
		set
		{
			_prefs.AudioOffset = (int)Math.Round(Math.Clamp(value, -3, 3) * 1000);
			ApplyOffsets();
			Changed();
		}
	}

	public Choice<string>[] Encodings { get; } = [new("", "Encoding_auto"), .. Subtitles.SubtitleEncoding.Choices.Select(c => new Choice<string>(c, "Encoding_" + c))];

	public string SubtitleEncoding
	{
		get => _prefs.SubtitleEncoding ?? "";
		set
		{
			if (value == SubtitleEncoding) return;
			_prefs.SubtitleEncoding = string.IsNullOrEmpty(value) ? null : value;
			Changed();
			if (_source.IsFile) _ = SelectSubtitlesAsync(_source, remember: true);
		}
	}

	// ---- Narration ----

	public bool Narrate
	{
		get => _prefs.Narrate;
		set
		{
			_prefs.Narrate = value;
			_narration.SetEnabled(value);
			Changed();
			Raise(nameof(NarrationText));
		}
	}

	public ObservableCollection<Voice> InstalledVoices { get; } = [];

	public Voice? SelectedVoice
	{
		get => InstalledVoices.FirstOrDefault(v => v.Id == _prefs.Voice) ?? _voices.Resolve(_prefs.Voice);
		set
		{
			if (value is null || value.Id == _prefs.Voice) return;
			_prefs.Voice = value.Id;
			SpeechChanged();
		}
	}

	public Choice<SyncMode>[] SyncModes { get; } = [.. Enum.GetValues<SyncMode>().Select(m => new Choice<SyncMode>(m, $"Sync_{m}"))];
	public string SyncHint => Localizer.Text($"SyncHint_{_prefs.SyncMode}");

	public Choice<SyncMode> SelectedSyncMode
	{
		get => SyncModes.First(m => m.Value == _prefs.SyncMode);
		set
		{
			if (value is null) return;
			_prefs.SyncMode = value.Value;
			SpeechChanged();
			Raise(nameof(IsAdaptive));
			Raise(nameof(SyncHint));
		}
	}

	public bool IsAdaptive => _prefs.SyncMode == SyncMode.Adaptive;

	public double SpeechSpeed
	{
		get => _prefs.SpeechSpeed;
		set { _prefs.SpeechSpeed = (int)value; SpeechChanged(); }
	}

	public double MaximumSpeed
	{
		get => _prefs.MaximumSpeed;
		set { _prefs.MaximumSpeed = (int)value; SpeechChanged(); }
	}

	public double InitialBuffer
	{
		get => _settings.InitialBuffer;
		set
		{
			_settings.InitialBuffer = (int)value;
			_narration.InitialBuffer = TimeSpan.FromSeconds(value);
			SpeechChanged();
		}
	}

	public double Lookahead
	{
		get => _settings.Lookahead;
		set { _settings.Lookahead = (int)value; SpeechChanged(); }
	}

	// ---- Sound ----

	public double MovieVolume
	{
		get => _prefs.MovieVolume;
		set { _prefs.MovieVolume = (int)Math.Clamp(value, 0, 100); ApplySound(); Changed(); Raise(nameof(MovieVolumeText)); }
	}

	public string MovieVolumeText => Localizer.Text("MovieVolumeValue", MovieVolume);
	public string NarrationVolumeText => Localizer.Text("NarrationVolumeValue", NarrationVolume);

	public double NarrationVolume
	{
		get => _prefs.NarrationVolume;
		set { _prefs.NarrationVolume = (int)Math.Clamp(value, 0, 200); ApplySound(); Changed(); Raise(nameof(NarrationVolumeText)); }
	}

	public Choice<DuckingMode>[] DuckingModes { get; } = [new(DuckingMode.Intelligent, "Ducking_Intelligent"), new(DuckingMode.Conventional, "Ducking_Conventional"), new(DuckingMode.Off, "Ducking_Off")];
	public string DuckingHint => Localizer.Text($"DuckingHint_{_prefs.DuckingMode}");

	public Choice<DuckingMode> SelectedDuckingMode
	{
		get => DuckingModes.First(m => m.Value == _prefs.DuckingMode);
		set
		{
			if (value is null) return;
			_prefs.DuckingMode = value.Value;
			ApplySound();
			Changed();
			Raise(nameof(DuckingHint));
		}
	}

	public double DuckingStrength
	{
		get => _prefs.DuckingStrength;
		set { _prefs.DuckingStrength = (int)value; ApplySound(); Changed(); }
	}

	public double RestoreDelay
	{
		get => _prefs.RestoreDelay;
		set { _prefs.RestoreDelay = (int)value; ApplySound(); Changed(); }
	}

	// ---- Interface ----

	public InterfaceLanguageChoice[] InterfaceLanguages { get; } = [.. Localizer.Supported.Select(l => new InterfaceLanguageChoice(l))];

	/// <summary>Follows Windows until the user chooses. Independent of subtitles and voices.</summary>
	public string InterfaceLanguage
	{
		get => Localizer.Language;
		set
		{
			if (value is null || (value == _settings.Language && value == Localizer.Language)) return;
			_settings.Language = value;
			Localizer.Use(value);
			// These lists are sorted or composed in the interface language.
			LoadRecent();
			LoadVoices();
			VoiceManager.OnLanguageChanged();
			_dirty = true;
			Raise("");
			Raise();
		}
	}

	public double InterfaceScale
	{
		get => _settings.InterfaceScale;
		set { _settings.InterfaceScale = (int)value; Changed(); Raise(nameof(ScaleFactor)); }
	}

	public double ScaleFactor => _settings.InterfaceScale / 100.0;

	public bool ShowSubtitles
	{
		get => _settings.ShowSubtitles;
		set { _settings.ShowSubtitles = value; Changed(); }
	}

	public double SubtitleSize
	{
		get => _settings.SubtitleSize;
		set { _settings.SubtitleSize = (int)value; Changed(); }
	}

	public bool ResumePlayback
	{
		get => _settings.ResumePlayback;
		set { _settings.ResumePlayback = value; Changed(); }
	}

	private List<UserAction> CreateActions() =>
	[
		new("PlayPause", "Space", PlayPause),
		new("Back", "Left", () => Skip(-SeekStep)),
		new("Forward", "Right", () => Skip(SeekStep)),
		new("BackMinute", "Ctrl+Left", () => Skip(-LongSeekStep)),
		new("ForwardMinute", "Ctrl+Right", () => Skip(LongSeekStep)),
		new("Fullscreen", "F", () => FullscreenCommand.Execute(null)),
		new("MovieLouder", "Up", () => { MovieVolume += 5; Notify(MovieVolumeText); }),
		new("MovieQuieter", "Down", () => { MovieVolume -= 5; Notify(MovieVolumeText); }),
		new("NarrationLouder", "Ctrl+Up", () => { NarrationVolume += 5; Notify(NarrationVolumeText); }),
		new("NarrationQuieter", "Ctrl+Down", () => { NarrationVolume -= 5; Notify(NarrationVolumeText); }),
		new("Narration", "N", ToggleNarration),
		new("ShowSubtitles", "S", () => { ShowSubtitles = !ShowSubtitles; Notify(Localizer.Text(ShowSubtitles ? "SubtitlesShown" : "SubtitlesHidden")); }),
		new("NextSubtitles", "Shift+S", NextSubtitles),
		new("NextAudio", "A", NextAudioTrack),
		new("Slower", "[", () => ChangeSpeed(-10)),
		new("Faster", "]", () => ChangeSpeed(10)),
		new("SubtitlesEarlier", "Z", () => { SubtitleOffset -= 0.1; Notify(Localizer.Text("SubtitleTimingValue", $"{SubtitleOffset:+0.0;-0.0;0}")); }),
		new("SubtitlesLater", "X", () => { SubtitleOffset += 0.1; Notify(Localizer.Text("SubtitleTimingValue", $"{SubtitleOffset:+0.0;-0.0;0}")); }),
		new("AudioEarlier", "Shift+Z", () => { AudioOffset -= 0.05; Notify(Localizer.Text("SoundTimingValue", $"{AudioOffset:+0.00;-0.00;0}")); }),
		new("AudioLater", "Shift+X", () => { AudioOffset += 0.05; Notify(Localizer.Text("SoundTimingValue", $"{AudioOffset:+0.00;-0.00;0}")); }),
		new("OpenMovie", "Ctrl+O", OpenMovie),
		new("OpenSubtitles", "Ctrl+L", () => { if (HasMovie) OpenSubtitles(); }),
		new("Settings", "F2", () => SettingsRequested?.Invoke()),
	];

	private void ToggleNarration()
	{
		Narrate = !Narrate;
		Notify(NarrationText);
	}

	private void ChangeSpeed(int step)
	{
		PlaybackSpeed += step;
		Notify(Localizer.Text("MovieSpeedValue", PlaybackSpeed));
	}

	private void NextSubtitles()
	{
		if (!HasMovie) return;
		SelectedSubtitles = SubtitleSourceList[(SubtitleSourceList.IndexOf(_source) + 1) % SubtitleSourceList.Count];
		Notify(_source.Label);
	}

	private void NextAudioTrack()
	{
		if (!HasMovie || AudioTracks.Count == 0) return;
		var current = SelectedAudioTrack?.Index ?? 0;
		SelectedAudioTrack = AudioTracks[(current + 1) % AudioTracks.Count];
		Notify(Localizer.Text("SoundTrackValue", SelectedAudioTrack?.Label));
	}

	// ---- Applying ----

	private void ApplyPreferences()
	{
		ApplySound();
		ApplyOffsets();
		_player.SetSpeed(_prefs.PlaybackSpeed / 100.0);
		_narration.InitialBuffer = TimeSpan.FromSeconds(_settings.InitialBuffer);
		_narration.SetEnabled(_prefs.Narrate);
	}

	private void ApplySound()
	{
		var mixer = _player.Mixer;
		mixer.MovieVolume = _prefs.MovieVolume / 100f;
		mixer.NarrationVolume = _prefs.NarrationVolume / 100f;
		mixer.DuckingMode = _prefs.DuckingMode;
		mixer.DuckingStrength = _prefs.DuckingStrength / 100f;
		mixer.RestoreDelay = TimeSpan.FromMilliseconds(_prefs.RestoreDelay);
	}

	private void ApplyOffsets()
	{
		var subtitles = TimeSpan.FromMilliseconds(_prefs.SubtitleOffset);
		_narration.SetOffset(subtitles);
		_player.SetOffsets(TimeSpan.FromMilliseconds(_prefs.AudioOffset), subtitles);
	}

	/// <summary>Regenerates narration shortly, so that holding a button does not start it over at every step.</summary>
	private void SpeechChanged([CallerMemberName] string? property = null)
	{
		_speechChanged = DateTime.UtcNow;
		Changed(property);
	}

	private void Changed([CallerMemberName] string? property = null)
	{
		_dirty = true;
		Raise(property);
	}

	/// <summary>Call after voices were installed or removed.</summary>
	internal void LoadVoices()
	{
		var installed = _voices.Installed();
		InstalledVoices.Clear();
		foreach (var voice in installed) InstalledVoices.Add(voice);
		Raise(nameof(SelectedVoice));
	}

	internal void OnVoicesChanged()
	{
		LoadVoices();
		_message = null;
		if (HasMovie) RebuildSpeech(newSubtitles: false);
	}

	/// <summary>Stops using a voice so that its files can be deleted.</summary>
	internal void ReleaseVoices()
	{
		_queue = null;
		_narration.SetSubtitles(_cues, null, mayPauseMovie: false);
		_engine?.Dispose();
		_engine = null;
	}

	// ---- Storage ----

	public ObservableCollection<RecentMovie> RecentMovies { get; } = [];
	public bool HasRecentMovies => RecentMovies.Count > 0;
	public ICommand ForgetMovieCommand { get; private set; } = null!;
	public ICommand ClearHistoryCommand { get; private set; } = null!;
	public ICommand ClearCacheCommand { get; private set; } = null!;
	public ICommand ClearEverythingCommand { get; private set; } = null!;

	public string DataFolderText => Localizer.Text("DataFolder", _paths.Root);
	public string CacheSizeText => _cacheSize is { } bytes ? Localizer.Text("CacheSize", $"{bytes / 1048576.0:N0}") : "";
	private long CacheLimitBytes => _settings.CacheLimitMegabytes * 1024L * 1024;

	public double CacheLimit
	{
		get => _settings.CacheLimitMegabytes;
		set
		{
			_settings.CacheLimitMegabytes = (int)value;
			var limit = CacheLimitBytes;
			Task.Run(() => _cache.LimitBytes = limit);
			Changed();
		}
	}

	private void InitializeStorageCommands()
	{
		ForgetMovieCommand = new RelayCommand(movie => Forget(((RecentMovie)movie!).Path));
		ClearHistoryCommand = new RelayCommand(() => { if (Confirm("ConfirmClearHistory")) ClearHistory(); });
		ClearCacheCommand = new RelayCommand(() => _ = ClearCacheAsync());
		ClearEverythingCommand = new RelayCommand(() =>
		{
			if (Confirm("ConfirmClearEverything")) ClearEverything();
		});
	}

	private bool Confirm(string question) => MessageWindow.Show(Localizer.Text(question), question: true, ScaleFactor);

	private void Forget(string path)
	{
		if (path.Equals(_movie, StringComparison.OrdinalIgnoreCase)) _forgetMovie = true;
		Store(() => _history.Remove(path));
		LoadRecent();
	}

	private void ClearHistory()
	{
		_forgetMovie = true; // the open movie must not come back when it is closed
		Store(_history.Clear);
		LoadRecent();
	}

	private async Task ClearCacheAsync()
	{
		await Task.Run(_cache.Clear);
		await UpdateCacheSizeAsync();
	}

	private void ClearEverything()
	{
		ClearHistory();
		_ = ClearCacheAsync();
		Shortcuts.Reset();
		// The shortcut table keeps using this dictionary. Another interface language could leave the user unable to read it.
		var fresh = new AppSettings { Shortcuts = _settings.Shortcuts, Language = _settings.Language };
		_settings = fresh;
		_cache.LimitBytes = CacheLimitBytes;
		_prefs = new MoviePreferences { AudioTrack = _prefs.AudioTrack, Subtitles = _prefs.Subtitles };
		ApplyPreferences();
		SpeechChanged();
		SaveSettings();
		Raise("");
		ShortcutsReset?.Invoke();
	}

	/// <summary>Raised when shortcuts changed other than through the shortcut list.</summary>
	public event Action? ShortcutsReset;

	public async Task UpdateCacheSizeAsync()
	{
		_cacheSize = await Task.Run(() => _cache.SizeBytes);
		Raise(nameof(CacheSizeText));
	}

	internal void OnShortcutsChanged() => _dirty = true;

	private void LoadRecent()
	{
		RecentMovies.Clear();
		Store(() =>
		{
			foreach (var movie in _history.Recent(30))
			{
				var position = movie.Position > TimeSpan.FromSeconds(10) ? Localizer.Text("MovieProgress", $"{movie.Position:h\\:mm\\:ss}", $"{movie.Duration:h\\:mm\\:ss}") : $"{movie.Duration:h\\:mm\\:ss}";
				RecentMovies.Add(new RecentMovie(movie.Path, Path.GetFileNameWithoutExtension(movie.Path), $"{position}, {movie.LastPlayed.LocalDateTime:d}"));
			}
		});
		Raise(nameof(HasRecentMovies));
	}

	private void SaveWhenDue()
	{
		var age = DateTime.UtcNow - _saved;
		if (_dirty ? age < TimeSpan.FromSeconds(1) : !IsPlaying || age < SaveInterval) return;
		SaveMovie();
		if (_dirty) SaveSettings();
		_dirty = false;
	}

	private void SaveMovie()
	{
		_saved = DateTime.UtcNow;
		if (_movie is null || _forgetMovie) return;
		var position = _finished ? TimeSpan.Zero : _narration.Position;
		Store(() => _history.Save(new MovieRecord(_movie, position, _player.Duration, DateTimeOffset.UtcNow, _prefs)));
	}

	private void SaveSettings()
	{
		_settings.Defaults = _prefs.ForNewMovie();
		Store(() => _settings.Save(_paths.Settings));
	}

	/// <summary>Not being able to remember something must never interrupt a movie.</summary>
	private void Store(Action action)
	{
		try
		{
			action();
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or SqliteException)
		{
			Notify(Localizer.Text("NotSaved", Errors.Describe(e)), seconds: 6);
		}
	}
}
