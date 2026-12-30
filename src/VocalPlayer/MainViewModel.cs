using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using VocalPlayer.Audio;
using VocalPlayer.Data;
using VocalPlayer.Localization;
using VocalPlayer.Playback;
using VocalPlayer.Speech;
using VocalPlayer.Subtitles;
using VocalPlayer.UI;

namespace VocalPlayer;

/// <summary>The open movie: playback, subtitles and narration. The rest of this class is in MainViewModel.Settings.cs.</summary>
public sealed partial class MainViewModel : INotifyPropertyChanged, IDisposable
{
	private static readonly TimeSpan SeekStep = TimeSpan.FromSeconds(10);
	private static readonly TimeSpan LongSeekStep = TimeSpan.FromMinutes(1);

	private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
	private readonly DispatcherTimer _refresh;
	private readonly MoviePlayer _player = new();
	private readonly NarrationController _narration;
	private readonly SemaphoreSlim _opening = new(1, 1);
	private CancellationTokenSource _reading = new();
	private int _session;
	private string? _movie;
	private bool _finished;
	private SubtitleSource _source = SubtitleSources.None;
	private IReadOnlyList<SubtitleCue> _cues = [];
	private ITtsEngine? _engine;
	private Voice? _engineVoice;
	private SpeechQueue? _queue;
	private DateTime? _speechChanged;
	private bool _couldSeek;
	private LocalizedText? _message;
	private string _notice = "";
	private DateTime _noticeUntil;

	public MainViewModel(AppPaths paths)
	{
		_paths = paths;
		_settings = AppSettings.Load(paths.Settings);
		Localizer.Use(_settings.Language ?? paths.InstallerLanguage);
		_history = new MovieHistory(paths.History);
		_cache = new SpeechCache(paths.SpeechCache, CacheLimitBytes);
		_voices = new Voices(paths, _cache);
		_prefs = _settings.Defaults.ForNewMovie();
		VoiceManager = new VoiceManagerViewModel(this, _voices);

		_narration = new NarrationController(_player, _player.Mixer);
		_ = _narration.RunAsync();
		_player.Ended += () => _dispatcher.BeginInvoke(() =>
		{
			_finished = true;
			_narration.OnEnded();
		});
		_player.Failed += () => _dispatcher.BeginInvoke(() =>
		{
			_message = new("MovieFailed");
			_narration.Pause();
		});

		OpenMovieCommand = new RelayCommand(OpenMovie);
		OpenRecentCommand = new RelayCommand(movie => _ = OpenAsync(((RecentMovie)movie!).Path, null));
		OpenSubtitlesCommand = new RelayCommand(OpenSubtitles, () => HasMovie);
		PlayPauseCommand = new RelayCommand(PlayPause, () => HasMovie);
		BackCommand = new RelayCommand(() => Skip(-SeekStep), () => HasMovie);
		ForwardCommand = new RelayCommand(() => Skip(SeekStep), () => HasMovie);
		ToggleNarrationCommand = new RelayCommand(ToggleNarration);
		FullscreenCommand = new RelayCommand(() => FullscreenRequested?.Invoke(), () => HasMovie);
		SettingsCommand = new RelayCommand(() => SettingsRequested?.Invoke());
		PreviewCommand = new RelayCommand(() => _ = PreviewAsync());
		InitializeStorageCommands();

		Shortcuts = new Shortcuts(CreateActions(), _settings);
		LoadVoices();
		LoadRecent();
		ApplyPreferences();
		_refresh = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Normal, (_, _) => Refresh(), _dispatcher);
	}

	public event PropertyChangedEventHandler? PropertyChanged;
	public event Action? FullscreenRequested;
	public event Action? SettingsRequested;

	public ICommand OpenMovieCommand { get; }
	public ICommand OpenRecentCommand { get; }
	public ICommand OpenSubtitlesCommand { get; }
	public ICommand PlayPauseCommand { get; }
	public ICommand BackCommand { get; }
	public ICommand ForwardCommand { get; }
	public ICommand ToggleNarrationCommand { get; }
	public ICommand FullscreenCommand { get; }
	public ICommand SettingsCommand { get; }
	public ICommand PreviewCommand { get; }

	public Shortcuts Shortcuts { get; }
	public LibVLCSharp.Shared.MediaPlayer MediaPlayer => _player.MediaPlayer;

	public bool HasMovie => _movie is not null;
	public string Title => _movie is null ? "Vocal Player" : $"{Path.GetFileName(_movie)} - Vocal Player";
	public bool IsPlaying => _narration.WantsPlay;
	public string PlayPauseText => Localizer.Text(IsPlaying ? "Pause" : "Play");
	public string PlayPauseSymbol => IsPlaying ? "\uE769" : "\uE768";
	public string NarrationText => Localizer.Text(_prefs.Narrate ? "NarrationOn" : "NarrationOff");
	public double DurationSeconds => Math.Max(1, _player.Duration.TotalSeconds);
	public string TimeText => $"{_narration.Position:h\\:mm\\:ss} / {_player.Duration:h\\:mm\\:ss}";

	/// <summary>Setting this seeks, so only user input may do so.</summary>
	public double PositionSeconds
	{
		get => _narration.Position.TotalSeconds;
		set => SeekTo(TimeSpan.FromSeconds(value));
	}

	public string SubtitleText
	{
		get
		{
			if (!_settings.ShowSubtitles || !HasMovie) return "";
			var now = _narration.SubtitlePosition;
			return string.Join('\n', _cues.TakeWhile(c => c.Start <= now).TakeLast(8).Where(c => c.End > now).Select(c => c.Text));
		}
	}

	/// <summary>A short confirmation of what a key just did.</summary>
	public string Notice => DateTime.UtcNow < _noticeUntil ? _notice : "";

	public bool IsBuffering => _narration.Hold is HoldReason.InitialBuffering or HoldReason.WaitingForSpeech;
	public double BufferProgress => 100 * (_queue?.ProgressTo(_narration.SubtitlePosition + (_narration.Hold == HoldReason.WaitingForSpeech ? TimeSpan.FromSeconds(1) : _narration.InitialBuffer)) ?? 1);

	/// <summary>Announced by screen readers when it changes, so it contains nothing that changes continuously.</summary>
	public string Status
	{
		get
		{
			if (_player.AudioError is not null) return Localizer.Text("SoundDeviceProblem");
			if (_message is not null) return _message.ToString();
			if (!HasMovie) return "";
			return Localizer.Text(_narration.Hold switch
			{
				HoldReason.InitialBuffering => "PreparingNarration",
				HoldReason.WaitingForSpeech => "WaitingForNarration",
				HoldReason.FinishingNarration => "FinishingNarration",
				_ => IsPlaying ? "Playing" : "Paused",
			});
		}
	}

	/// <summary>Technical state, shown in settings only.</summary>
	public string Details
	{
		get
		{
			var mixer = _player.Mixer;
			List<string> details = [Localizer.Text("DetailVoice", _engine?.Name ?? Localizer.Text("DetailNoVoice"))];
			if (mixer.MovieChannels > 0) details.Add(Localizer.Text("DetailChannels", mixer.MovieChannels, mixer.WaveFormat.Channels));
			if (mixer.MovieChannels > 0) details.Add(Localizer.Text("DetailDucking", DuckingModes.First(m => m.Value == mixer.EffectiveDucking)));
			if (_queue is not null) details.Add(_queue.ReadyUntil is { } ready ? Localizer.Text("DetailReadyUntil", $"{ready:h\\:mm\\:ss}") : Localizer.Text("DetailReadyToEnd"));
			if ((_engine as FallbackTtsEngine)?.PrimaryFailure is { } failure) details.Add(Localizer.Text("DetailNeuralFailed", failure));
			if (_queue?.LastError is { } error) details.Add(Localizer.Text("DetailNarrationError", error));
			if (_player.AudioError is { } sound) details.Add(Localizer.Text("DetailSoundError", sound));
			return string.Join('\n', details);
		}
	}

	public ObservableCollection<SubtitleSource> SubtitleSourceList { get; } = [SubtitleSources.None];

	public SubtitleSource SelectedSubtitles
	{
		get => _source;
		set
		{
			if (value is null || value == _source) return;
			_ = SelectSubtitlesAsync(value, remember: true);
		}
	}

	public IReadOnlyList<MovieTrack> AudioTracks => _player.AudioTracks;

	public MovieTrack? SelectedAudioTrack
	{
		get => AudioTracks.FirstOrDefault(t => t.Id == _player.CurrentAudioTrack);
		set
		{
			if (value is null || value.Id == _player.CurrentAudioTrack) return;
			_prefs.AudioTrack = value.Id;
			_player.SetAudioTrack(value.Id);
			Changed();
		}
	}

	/// <summary>Opens a movie, or subtitles for the current one, from dropped or given files.</summary>
	public void OpenFiles(string[] files)
	{
		var movie = files.FirstOrDefault(f => !SubtitleParser.IsSubtitleFile(f));
		var subtitles = files.FirstOrDefault(SubtitleParser.IsSubtitleFile);
		if (movie is not null) _ = OpenAsync(movie, subtitles);
		else if (subtitles is not null && HasMovie) _ = LoadSubtitleFileAsync(subtitles);
		else if (subtitles is not null) _message = new("OpenMovieFirst");
	}

	public async Task OpenAsync(string movie, string? subtitles)
	{
		var session = ++_session;
		SaveMovie();
		_reading.Cancel();
		_narration.Reset(TimeSpan.Zero);
		_movie = null;
		_queue = null;
		_cues = [];
		_message = new("OpeningMovie");
		SetSources([]);
		Raise("");

		await _opening.WaitAsync();
		try
		{
			if (session != _session) return;
			movie = Path.GetFullPath(movie);
			await _player.OpenAsync(movie);
			var readable = await Task.Run(() => ListReadableTracks(movie));
			var files = await Task.Run(() => SubtitleSources.FindFiles(movie));
			if (session != _session) return;

			var record = _history.Find(movie);
			_movie = movie;
			_forgetMovie = false;
			_finished = false;
			_prefs = record?.Preferences ?? _settings.Defaults.ForNewMovie();
			_message = null;
			_narration.Reset(ResumePosition(record));
			if (_prefs.AudioTrack is { } track && AudioTracks.All(t => t.Id != track)) _prefs.AudioTrack = null;
			_player.SetAudioTrack(_prefs.AudioTrack);
			ApplyPreferences();
			SetSources([.. files, .. SubtitleSources.FromTracks(_player.SubtitleTracks, readable)]);

			var source = subtitles is not null ? AddFile(Path.GetFullPath(subtitles)) : RememberedSubtitles() ?? SubtitleSources.Choose(SubtitleSourceList, SelectedVoice?.Language);
			Raise("");
			await SelectSubtitlesAsync(source ?? SubtitleSources.None, remember: subtitles is not null);
			if (session != _session) return;

			if (source is null) _message = new("NoSubtitlesFound");
			else if (_message is null || _cues.Count > 0 || !source.CanNarrate) _narration.Play();
			SaveMovie();
			LoadRecent();
		}
		catch (Exception e) when (e is not OutOfMemoryException)
		{
			if (session != _session) return;
			_movie = null;
			_message = new("MovieNotOpened", Errors.Describe(e));
		}
		finally
		{
			_opening.Release();
			Raise("");
			CommandManager.InvalidateRequerySuggested();
		}
	}

	private static IReadOnlyList<bool> ListReadableTracks(string movie)
	{
		try
		{
			return EmbeddedSubtitles.ListReadable(movie);
		}
		catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException)
		{
			return []; // LibVLC can still display them
		}
	}

	private TimeSpan ResumePosition(MovieRecord? record) =>
		_settings.ResumePlayback && record is not null && record.Position > TimeSpan.FromSeconds(10) && record.Position < _player.Duration * 0.97
			? record.Position - TimeSpan.FromSeconds(3) // a little context helps after a break
			: TimeSpan.Zero;

	private SubtitleSource? RememberedSubtitles()
	{
		if (_prefs.Subtitles is not { } id) return null;
		if (SubtitleSourceList.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } known) return known;
		if (!id.StartsWith("embedded:", StringComparison.Ordinal) && File.Exists(id)) return AddFile(id);
		_prefs.Subtitles = null;
		return null;
	}

	private void SetSources(IEnumerable<SubtitleSource> sources)
	{
		_source = SubtitleSources.None;
		SubtitleSourceList.Clear();
		SubtitleSourceList.Add(SubtitleSources.None);
		foreach (var source in sources) SubtitleSourceList.Add(source);
	}

	private SubtitleSource AddFile(string path)
	{
		if (SubtitleSourceList.FirstOrDefault(s => s.Id.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } known) return known;
		var source = SubtitleSources.FromFile(path, _movie);
		SubtitleSourceList.Add(source);
		return source;
	}

	private async Task LoadSubtitleFileAsync(string path)
	{
		var source = AddFile(path);
		await SelectSubtitlesAsync(source, remember: true);
		// The user was told to load subtitles before playing.
		if (_cues.Count > 0 && _source == source && !CanSeek) _narration.Play();
	}

	private bool CanSeek => HasMovie && _narration.Position > TimeSpan.Zero;

	private async Task SelectSubtitlesAsync(SubtitleSource source, bool remember)
	{
		_reading.Cancel();
		var reading = _reading = new CancellationTokenSource();
		_source = source;
		if (remember)
		{
			_prefs.Subtitles = source.Id;
			_dirty = true;
		}
		_message = null;
		_cues = [];
		_player.SetSubtitleTrack(source is { Track: { } track, CanNarrate: false } ? track.Id : null);
		RebuildSpeech(newSubtitles: true);
		Raise(nameof(SelectedSubtitles));
		if (source == SubtitleSources.None) return;
		if (!source.CanNarrate)
		{
			_message = new("SubtitlesNotReadable");
			return;
		}

		try
		{
			var movie = _movie!;
			var encoding = _prefs.SubtitleEncoding;
			var language = source.Language ?? SelectedVoice?.Language ?? "ro";
			_message = new("ReadingSubtitles");
			var cues = await Task.Run(() => source.Track is { } embedded
				? EmbeddedSubtitles.Read(movie, embedded.Index, reading.Token)
				: SubtitleParser.Load(source.Id, language, encoding));
			if (reading.IsCancellationRequested) return;
			if (cues.Count == 0) throw new UserException("ErrorNoSubtitles");
			_cues = cues;
			_message = null;
			RebuildSpeech(newSubtitles: true);
			if (_message is null && source.Language is not null && _engineVoice is { } voice && voice.Language != source.Language)
				Notify(Localizer.Text("LanguageMismatch", Languages.DisplayName(source.Language), Languages.DisplayName(voice.Language) ?? Localizer.Text("AnotherLanguage")), seconds: 8);
		}
		catch (OperationCanceledException)
		{
			// Something else was selected.
		}
		catch (Exception e) when (e is UserException or IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException)
		{
			if (!reading.IsCancellationRequested) _message = new("SubtitlesNotLoaded", Errors.Describe(e));
		}
	}

	/// <summary>Starts generating narration for the current subtitles, voice and settings, reusing cached speech.</summary>
	private void RebuildSpeech(bool newSubtitles)
	{
		_speechChanged = null;
		var retired = _engine;
		var voice = _voices.Resolve(_prefs.Voice);
		if (_engine is null || voice != _engineVoice)
		{
			try
			{
				_engine = voice is null ? null : _voices.CreateEngine(voice);
			}
			catch (UserException e)
			{
				_engine = null;
				_message = new("VoiceNotPlayed", e.Reason);
			}
			_engineVoice = voice;
		}

		var plan = new SpeechPlan(_prefs.SyncMode, _prefs.SpeechSpeed / 100.0, _prefs.MaximumSpeed / 100.0, _prefs.PlaybackSpeed / 100.0);
		_queue = _engine is null || _cues.Count == 0 ? null : new SpeechQueue(_cues, _engine, voice!.Language, plan, TimeSpan.FromSeconds(Math.Max(_settings.Lookahead, _settings.InitialBuffer)));
		if (newSubtitles || _queue is null) _narration.SetSubtitles(_cues, _queue, plan.MayPauseMovie);
		else _narration.ReplaceSpeech(_queue, plan.MayPauseMovie);
		if (_cues.Count > 0 && voice is null) _message = new("NoVoiceInstalled");
		if (!ReferenceEquals(retired, _engine)) retired?.Dispose();
	}

	/// <summary>Speaks a short sample with the current voice and speed. Pauses the movie.</summary>
	private async Task PreviewAsync()
	{
		try
		{
			if (_speechChanged is not null || _engine is null) RebuildSpeech(newSubtitles: false);
			if (_engine is null || _engineVoice is null) return;
			var text = _engineVoice.Language switch
			{
				"ro" => "Bună ziua. Așa vor suna subtitrările filmului.",
				"en" => "Hello. This is how the subtitles will sound.",
				_ => "1, 2, 3, 4, 5.", // read in the voice's own language
			};
			var speech = await _engine.SynthesizeAsync(text, _prefs.SpeechSpeed / 100.0);
			_narration.Preview(AudioClip.FromSpeech(speech));
		}
		catch (Exception e)
		{
			Notify(Localizer.Text("VoiceNotPlayed", Errors.Describe(e)), seconds: 8);
		}
	}

	private void OpenMovie()
	{
		var dialog = new OpenFileDialog
		{
			Title = Localizer.Text("OpenMovie"),
			Filter = $"{Localizer.Text("FilterMovies")}|*.mkv;*.mp4;*.avi;*.mov;*.m4v;*.ts;*.m2ts;*.mts;*.webm;*.wmv;*.mpg;*.mpeg;*.vob;*.flv;*.ogv;*.3gp;*.divx|{Localizer.Text("FilterAllFiles")}|*.*",
		};
		if (dialog.ShowDialog() == true) _ = OpenAsync(dialog.FileName, null);
	}

	private void OpenSubtitles()
	{
		var dialog = new OpenFileDialog { Title = Localizer.Text("LoadSubtitles"), Filter = $"{Localizer.Text("FilterSubtitles")}|*.srt;*.ass;*.ssa;*.vtt|{Localizer.Text("FilterAllFiles")}|*.*", InitialDirectory = Path.GetDirectoryName(_movie) };
		if (dialog.ShowDialog() == true) _ = LoadSubtitleFileAsync(dialog.FileName);
	}

	private void PlayPause()
	{
		if (!HasMovie) return;
		_message = null;
		if (IsPlaying)
		{
			_narration.Pause();
			_dirty = true;
		}
		else
		{
			_finished = false;
			_narration.Play();
		}
	}

	private void SeekTo(TimeSpan position)
	{
		if (!HasMovie) return;
		// Seeking exactly to the end would finish the movie at once.
		var last = _player.Duration - TimeSpan.FromSeconds(1);
		if (last > TimeSpan.Zero && position > last) position = last;
		_finished = false;
		_narration.Seek(position > TimeSpan.Zero ? position : TimeSpan.Zero);
	}

	private void Skip(TimeSpan step)
	{
		if (!HasMovie) return;
		SeekTo(_narration.Position + step);
		Notify(TimeText);
	}

	private void Notify(string text, double seconds = 2)
	{
		_notice = text;
		_noticeUntil = DateTime.UtcNow.AddSeconds(seconds);
		Raise(nameof(Notice));
	}

	private void Refresh()
	{
		if (_speechChanged is { } changed && DateTime.UtcNow - changed > TimeSpan.FromMilliseconds(400)) RebuildSpeech(newSubtitles: false);
		SaveWhenDue();
		foreach (var property in (string[])[nameof(PositionSeconds), nameof(TimeText), nameof(SubtitleText), nameof(Notice), nameof(Status), nameof(Details),
			nameof(IsPlaying), nameof(PlayPauseText), nameof(PlayPauseSymbol), nameof(IsBuffering), nameof(BufferProgress), nameof(SelectedAudioTrack)])
			Raise(property);

		Native.KeepScreenOn(IsPlaying);
		// WPF only re-evaluates commands on input.
		if (_couldSeek == HasMovie) return;
		_couldSeek = HasMovie;
		CommandManager.InvalidateRequerySuggested();
	}

	/// <summary>An empty name refreshes everything.</summary>
	private void Raise([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

	public void Dispose()
	{
		_refresh.Stop();
		SaveMovie();
		SaveSettings();
		_reading.Cancel();
		VoiceManager.Dispose();
		_narration.Dispose();
		_player.Dispose();
		_engine?.Dispose();
		_history.Dispose();
	}
}
