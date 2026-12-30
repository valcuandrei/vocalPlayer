using System.IO;
using System.Text;
using LibVLCSharp.Shared;
using VocalPlayer.Audio;
using VocalPlayer.Localization;
using VocalPlayer.Subtitles;

namespace VocalPlayer.Playback;

/// <param name="Index">Position among tracks of the same kind.</param>
public sealed record MovieTrack(int Id, int Index, string? Description, string? Language, string Codec, int Channels = 0)
{
	public string Label => string.Join(", ", ((string?[])
	[
		Languages.DisplayName(Language) is { } language ? Localizer.Capitalize(language) : Localizer.Text("TrackNumber", Index + 1),
		Description,
		Channels switch { 0 => null, 1 => Localizer.Text("ChannelsMono"), 2 => Localizer.Text("ChannelsStereo"), 6 => "5.1", 8 => "7.1", _ => Localizer.Text("ChannelsOther", Channels) },
	]).Where(p => !string.IsNullOrWhiteSpace(p)));

	/// <summary>What screen readers say for a list item.</summary>
	public override string ToString() => Label;
}

/// <summary>LibVLC decodes and renders video; its decoded audio goes to a <see cref="MovieAudioBuffer"/>.</summary>
public sealed class MoviePlayer : IMoviePlayer, IDisposable
{
	private const int NoTrack = -1;

	private readonly LibVLC _vlc;
	private readonly MediaClock _clock = new();
	private readonly MovieAudioBuffer _buffer = new();
	private readonly AudioOutput? _output;
	private string _path = "";
	private int? _audioTrack;
	private int? _subtitleTrack;
	private TimeSpan _audioOffset;
	private TimeSpan _subtitleOffset;
	private double _speed = 1;
	private volatile bool _active;
	private volatile bool _applyOnPlaying;

	// Native code holds these, so they must stay referenced.
	private readonly MediaPlayer.LibVLCAudioSetupCb _setup;
	private readonly MediaPlayer.LibVLCAudioCleanupCb _cleanup;
	private readonly MediaPlayer.LibVLCAudioPlayCb _play;
	private readonly MediaPlayer.LibVLCAudioPauseCb _pause;
	private readonly MediaPlayer.LibVLCAudioResumeCb _resume;
	private readonly MediaPlayer.LibVLCAudioFlushCb _flush;
	private readonly MediaPlayer.LibVLCAudioDrainCb _drain;

	/// <param name="openAudioDevice">False lets tests pull from <see cref="Mixer"/> themselves.</param>
	public MoviePlayer(bool openAudioDevice = true, params string[] vlcOptions)
	{
		Core.Initialize();
		List<string> options = ["--no-video-title-show", "--no-sub-autodetect-file", "--no-osd", .. vlcOptions];
		// Without its cache LibVLC loads every plugin at each start, which takes seconds. If the folder
		// is read-only the cache is simply not written.
		if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64", "plugins", "plugins.dat"))) options.Add("--reset-plugins-cache");
		_vlc = new LibVLC([.. options]);
		MediaPlayer = new MediaPlayer(_vlc) { EnableKeyInput = false, EnableMouseInput = false };

		_setup = OnSetup;
		_cleanup = _ => _buffer.Clear();
		_play = OnPlay;
		_pause = (_, at) => _buffer.Pause(at);
		_resume = (_, at) => _buffer.Resume(at);
		_flush = (_, _) => _buffer.Clear();
		_drain = _ => { };
		MediaPlayer.SetAudioFormatCallback(_setup, _cleanup);
		MediaPlayer.SetAudioCallbacks(_play, _pause, _resume, _flush, _drain);

		MediaPlayer.TimeChanged += (_, e) => _clock.Report(TimeSpan.FromMilliseconds(e.Time));
		MediaPlayer.Playing += (_, _) =>
		{
			_clock.SetRunning(true);
			if (!_applyOnPlaying) return;
			_applyOnPlaying = false;
			Task.Run(OnStarted); // not on LibVLC's thread
		};
		MediaPlayer.Paused += (_, _) => _clock.SetRunning(false);
		MediaPlayer.Stopped += (_, _) => _clock.SetRunning(false);
		MediaPlayer.EndReached += (_, _) =>
		{
			_clock.SetRunning(false);
			_active = false;
			Ended?.Invoke();
		};
		MediaPlayer.EncounteredError += (_, _) =>
		{
			_active = false;
			Failed?.Invoke();
		};

		Mixer = new AudioMixer(_buffer, () => _vlc.Clock + (_output?.PendingMicroseconds ?? 0), openAudioDevice ? AudioOutput.DetectChannels() : 2);
		if (openAudioDevice) _output = new AudioOutput(() => Mixer);
	}

	public MediaPlayer MediaPlayer { get; }
	public AudioMixer Mixer { get; }
	public TimeSpan Position => _clock.Now;
	public TimeSpan Duration { get; private set; }
	public IReadOnlyList<MovieTrack> AudioTracks { get; private set; } = [];
	public IReadOnlyList<MovieTrack> SubtitleTracks { get; private set; } = [];
	/// <summary>The track being heard. Null until playback starts, unless one was chosen.</summary>
	public int? CurrentAudioTrack { get; private set; }
	public double AudioDriftMilliseconds => _buffer.DriftMicroseconds / 1000;
	public LocalizedText? AudioError => _output?.Error;

	/// <summary>Raised on a LibVLC thread; do not call back into the player from it.</summary>
	public event Action? Ended;
	/// <inheritdoc cref="Ended"/>
	public event Action? Failed;

	/// <summary>Stops the current movie and reads the new one's tracks. Playback begins with <see cref="Start"/>.</summary>
	public async Task OpenAsync(string path)
	{
		await Task.Run(Stop).ConfigureAwait(false);
		if (!File.Exists(path)) throw new FileNotFoundException(null, path);

		using var media = new Media(_vlc, path, FromType.FromPath);
		var parsed = await media.Parse(MediaParseOptions.ParseLocal).ConfigureAwait(false);
		// That completes on a LibVLC thread. Leave it: calling or releasing LibVLC from there can deadlock.
		await Task.Yield();
		if (parsed != MediaParsedStatus.Done || media.Tracks.Length == 0) throw new UserException("ErrorNotMovie");

		_path = path;
		_audioTrack = null;
		CurrentAudioTrack = null;
		_subtitleTrack = null;
		_audioOffset = _subtitleOffset = TimeSpan.Zero;
		SetSpeed(1);
		_clock.Seek(TimeSpan.Zero);
		Duration = TimeSpan.FromMilliseconds(Math.Max(0, media.Duration));
		AudioTracks = Describe(media, TrackType.Audio);
		SubtitleTracks = Describe(media, TrackType.Text);
	}

	public void Stop()
	{
		_active = false;
		MediaPlayer.Stop();
		_clock.SetRunning(false);
	}

	public void Start(TimeSpan position)
	{
		MediaPlayer.Stop(); // LibVLC only restarts finished media after an explicit stop
		using var media = new Media(_vlc, _path, FromType.FromPath);
		var audio = AudioTracks.FirstOrDefault(t => t.Id == _audioTrack) ?? AudioTracks.FirstOrDefault();
		if (audio is not null && _audioTrack is not null) media.AddOption($":audio-track={audio.Index}");
		// An index that does not exist keeps LibVLC from showing text subtitles, which the application displays itself.
		media.AddOption($":sub-track={SubtitleTracks.FirstOrDefault(t => t.Id == _subtitleTrack)?.Index ?? 1000}");
		if (position > TimeSpan.Zero) media.AddOption(FormattableString.Invariant($":start-time={position.TotalSeconds:F3}"));

		Mixer.SetWavePcm(IsWavePcm(audio));
		_clock.SetRunning(false);
		_clock.Seek(position);
		_applyOnPlaying = true;
		_active = true;
		MediaPlayer.Play(media);
		MediaPlayer.SetRate((float)_speed);
	}

	public void Play()
	{
		if (_active) MediaPlayer.SetPause(false);
	}

	public void Pause()
	{
		if (_active) MediaPlayer.SetPause(true);
	}

	public void Seek(TimeSpan position)
	{
		if (!_active) return;
		_clock.Seek(position);
		MediaPlayer.Time = (long)position.TotalMilliseconds;
	}

	public void SetSpeed(double speed)
	{
		_speed = speed;
		_clock.SetSpeed(speed);
		MediaPlayer.SetRate((float)speed);
	}

	/// <param name="id">Null leaves the choice to LibVLC.</param>
	public void SetAudioTrack(int? id)
	{
		_audioTrack = id;
		CurrentAudioTrack = id;
		if (!_active || id is null) return;
		Mixer.SetWavePcm(IsWavePcm(AudioTracks.FirstOrDefault(t => t.Id == id)));
		MediaPlayer.SetAudioTrack(id.Value);
	}

	/// <summary>Lets LibVLC draw a subtitle track. Used for image-based tracks only.</summary>
	public void SetSubtitleTrack(int? id)
	{
		_subtitleTrack = id;
		if (_active) MediaPlayer.SetSpu(id ?? NoTrack);
	}

	/// <summary>Positive values make the sound, or the subtitles LibVLC draws, later.</summary>
	public void SetOffsets(TimeSpan audio, TimeSpan subtitles)
	{
		_audioOffset = audio;
		_subtitleOffset = subtitles;
		if (_active) ApplyOffsets();
	}

	private void OnStarted()
	{
		CurrentAudioTrack = MediaPlayer.AudioTrack;
		Mixer.SetWavePcm(IsWavePcm(AudioTracks.FirstOrDefault(t => t.Id == CurrentAudioTrack)));
		ApplyOffsets();
	}

	private void ApplyOffsets()
	{
		if (MediaPlayer.AudioDelay != Microseconds(_audioOffset)) MediaPlayer.SetAudioDelay(Microseconds(_audioOffset));
		if (MediaPlayer.SpuDelay != Microseconds(_subtitleOffset)) MediaPlayer.SetSpuDelay(Microseconds(_subtitleOffset));
	}

	private static long Microseconds(TimeSpan time) => (long)time.TotalMicroseconds;

	private static List<MovieTrack> Describe(Media media, TrackType type)
	{
		var result = new List<MovieTrack>();
		foreach (var track in media.Tracks.Where(t => t.TrackType == type))
		{
			var codec = Encoding.ASCII.GetString(BitConverter.GetBytes(track.Codec));
			result.Add(new MovieTrack(track.Id, result.Count, track.Description, Languages.Normalize(track.Language), codec, type == TrackType.Audio ? (int)track.Data.Audio.Channels : 0));
		}
		return result;
	}

	private static bool IsWavePcm(MovieTrack? track) =>
		track?.Codec is "araw" or "pcm " or "s16l" or "s24l" or "s32l" or "f32l" or "f64l" or "u8  ";

	private int OnSetup(ref IntPtr opaque, ref IntPtr format, ref uint rate, ref uint channels)
	{
		rate = Speech.AudioClip.SampleRate;
		channels = (uint)ChannelLayout.Requested((int)channels);
		_buffer.Configure((int)channels);
		Mixer.ResetMovieFormat();
		return 0;
	}

	private unsafe void OnPlay(IntPtr opaque, IntPtr samples, uint count, long due) =>
		_buffer.Write(new ReadOnlySpan<short>((void*)samples, (int)count * _buffer.Channels), due);

	public void Dispose()
	{
		Stop();
		_output?.Dispose();
		MediaPlayer.Dispose();
		_vlc.Dispose();
		GC.KeepAlive((_setup, _cleanup, _play, _pause, _resume, _flush));
		GC.KeepAlive(_drain);
	}
}
