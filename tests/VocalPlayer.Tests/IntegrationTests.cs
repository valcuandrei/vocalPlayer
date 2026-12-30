using System.Diagnostics;
using VocalPlayer.Audio;
using VocalPlayer.Localization;
using VocalPlayer.Playback;
using VocalPlayer.Speech;

namespace VocalPlayer.Tests;

/// <summary>Real LibVLC decoding with a simulated sound card. Nothing here proves audible playback.</summary>
public abstract class PlaybackTestBase : IDisposable
{
	protected readonly MoviePlayer _player = new(openAudioDevice: false, "--vout=dummy");
	protected readonly List<(double Position, float[] Samples)> _heard = [];
	private readonly CancellationTokenSource _stop = new();
	private Thread? _pump;

	protected static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

	protected async Task Open(string fixture)
	{
		await _player.OpenAsync(Fixture(fixture));
		// Like a real sound card's thread. On an ordinary one, load makes it read in bursts and the player then rightly resynchronizes.
		_pump = new Thread(() =>
		{
			var clock = Stopwatch.StartNew();
			for (long block = 0; !_stop.IsCancellationRequested; block++)
			{
				while (clock.Elapsed.TotalMilliseconds < block * 10) Thread.Sleep(1);
				var samples = new float[960];
				_player.Mixer.Read(samples);
				lock (_heard) _heard.Add((_player.Position.TotalSeconds, samples));
			}
		}) { Priority = ThreadPriority.Highest, IsBackground = true };
		_pump.Start();
	}

	protected async Task<float[]> Listen(double seconds)
	{
		lock (_heard) _heard.Clear();
		await Task.Delay(TimeSpan.FromSeconds(seconds), TestContext.Current.CancellationToken);
		lock (_heard) return [.. _heard.SelectMany(h => h.Samples)];
	}

	protected async Task WaitForSound()
	{
		var deadline = DateTime.UtcNow.AddSeconds(10);
		while (Level(await Listen(0.1), 300) < 0.01) Assert.True(DateTime.UtcNow < deadline, "No sound from LibVLC.");
	}

	/// <summary>
	/// Amplitude of one frequency in the left channel. Measured in 50 ms pieces, because inaudible drift correction
	/// shifts the phase, which over a longer window looks like a lower level.
	/// </summary>
	protected static double Level(float[] stereo, double frequency) => stereo.Chunk(4800).Where(c => c.Length == 4800).Average(c => LevelOf(c, frequency));

	private static double LevelOf(float[] stereo, double frequency)
	{
		double re = 0, im = 0;
		var frames = stereo.Length / 2;
		for (var i = 0; i < frames; i++)
		{
			re += stereo[i * 2] * Math.Cos(2 * Math.PI * frequency * i / 48000);
			im += stereo[i * 2] * Math.Sin(2 * Math.PI * frequency * i / 48000);
		}
		return 2 * Math.Sqrt(re * re + im * im) / frames;
	}

	/// <summary>The movie position at which a tone is first heard. LibVLC may need a while to start, so there is no fixed listening time.</summary>
	protected async Task<double> Onset()
	{
		lock (_heard) _heard.Clear();
		var clock = Stopwatch.StartNew();
		while (true)
		{
			lock (_heard)
			{
				var tone = _heard.FindIndex(h => h.Samples.Any(s => Math.Abs(s) > 0.1f));
				if (tone >= 0) return _heard[tone].Position;
			}
			Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), "The tone was never heard.");
			await Task.Delay(20, TestContext.Current.CancellationToken);
		}
	}

	public void Dispose()
	{
		_stop.Cancel();
		_pump?.Join(1000);
		_player.Dispose();
		_stop.Dispose();
	}
}

public sealed class PlaybackTests : PlaybackTestBase
{
	[Fact]
	public async Task Ducks_only_the_center_of_a_real_surround_track()
	{
		await Open("surround.mkv"); // left 300 Hz, center 500 Hz, back left 700 Hz
		_player.Start(TimeSpan.Zero);
		await WaitForSound();
		var before = await Listen(0.5);
		_player.Mixer.Play(new AudioClip(new float[AudioClip.SampleRate * 3]));
		await Listen(0.4);
		var during = await Listen(0.5);

		Assert.Equal(6, _player.Mixer.MovieChannels);
		Assert.Equal(DuckingMode.Intelligent, _player.Mixer.EffectiveDucking);
		Assert.InRange(Level(before, 300), 0.08, 0.12);
		Assert.InRange(Level(before, 500), 0.055, 0.085);
		Assert.InRange(Level(during, 300) / Level(before, 300), 0.9, 1.1);
		Assert.InRange(Level(during, 700) / Level(before, 700), 0.9, 1.1);
		Assert.InRange(Level(during, 500) / Level(before, 500), 0.2, 0.3);
	}

	[Fact]
	public async Task Movie_audio_matches_the_reported_position()
	{
		await Open("stereo-burst.mkv"); // tone from 4.0 s to 4.5 s
		_player.Start(TimeSpan.Zero);
		await Task.Delay(1000, TestContext.Current.CancellationToken);
		_player.Pause();
		await Task.Delay(700, TestContext.Current.CancellationToken);
		_player.Play();
		Assert.InRange(await Onset(), 3.9, 4.1);

		await Listen(0.8); // until the tone is over, because sound already on its way is still heard for a moment after a seek
		_player.Seek(TimeSpan.FromSeconds(3));
		Assert.InRange(await Onset(), 3.9, 4.1);
	}

	[Fact]
	public async Task Pausing_silences_the_movie_but_not_narration()
	{
		await Open("surround.mkv");
		_player.Start(TimeSpan.Zero);
		await WaitForSound();
		_player.Pause();
		await Task.Delay(300, TestContext.Current.CancellationToken);
		Assert.InRange(Level(await Listen(0.3), 300), 0, 0.001);

		var tone = Enumerable.Range(0, AudioClip.SampleRate).Select(i => 0.2f * MathF.Sin(2 * MathF.PI * 1000 * i / AudioClip.SampleRate));
		_player.Mixer.Play(new AudioClip([.. tone]));
		Assert.InRange(Level(await Listen(0.5), 1000), 0.15, 0.25);
		_player.Play();
		await WaitForSound();
	}

	[Fact]
	public async Task Opening_another_movie_replaces_the_audio_format()
	{
		await Open("surround.mkv");
		_player.Start(TimeSpan.Zero);
		await WaitForSound();
		await _player.OpenAsync(Fixture("stereo-burst.mkv"));
		Assert.Equal(TimeSpan.Zero, _player.Position);
		_player.Start(TimeSpan.Zero);
		await Listen(1);
		Assert.InRange(_player.Position.TotalSeconds, 0.5, 1.5);
		Assert.Equal(2, _player.Mixer.MovieChannels);
		Assert.Equal(DuckingMode.Conventional, _player.Mixer.EffectiveDucking);
	}

	[Fact]
	public async Task Switches_audio_and_image_subtitle_tracks()
	{
		await Open("tracks.mkv"); // 300 Hz stereo, 900 Hz surround; subtitles: text, text, images
		Assert.Equal(["en", "fr"], _player.AudioTracks.Select(t => t.Language));
		Assert.Equal(["ro", "en", "de"], _player.SubtitleTracks.Select(t => t.Language));
		_player.Start(TimeSpan.Zero);
		await WaitForSound();
		Assert.Equal(_player.AudioTracks[0].Id, _player.CurrentAudioTrack);
		Assert.Equal(-1, _player.MediaPlayer.Spu); // text is never drawn by LibVLC

		_player.SetAudioTrack(_player.AudioTracks[1].Id);
		_player.SetSubtitleTrack(_player.SubtitleTracks[2].Id);
		await Listen(1.5);
		var sound = await Listen(0.3);
		Assert.InRange(Level(sound, 300), 0, 0.005);
		Assert.True(Level(sound, 900) > 0.01);
		Assert.Equal(6, _player.Mixer.MovieChannels);
		Assert.Equal(_player.SubtitleTracks[2].Id, _player.MediaPlayer.Spu);
		_player.SetSubtitleTrack(null);
		Assert.Equal(-1, _player.MediaPlayer.Spu);

		// Remembered choices apply from the start of a new playback too.
		_player.SetSubtitleTrack(_player.SubtitleTracks[2].Id);
		_player.Start(TimeSpan.FromSeconds(1));
		await Listen(1.5);
		Assert.Equal(_player.SubtitleTracks[2].Id, _player.MediaPlayer.Spu);
		Assert.True(Level(await Listen(0.3), 900) > 0.01);
	}

	[Fact]
	public async Task Rejects_files_that_are_not_movies()
	{
		var path = Path.GetTempFileName();
		try
		{
			await File.WriteAllBytesAsync(path, new byte[5000], TestContext.Current.CancellationToken);
			await Assert.ThrowsAsync<UserException>(() => _player.OpenAsync(path));
		}
		finally
		{
			File.Delete(path);
		}
	}
}

/// <summary>Separate only so that it runs at the same time as the tests above.</summary>
public sealed class PlaybackTimingTests : PlaybackTestBase
{
	[Theory]
	[InlineData(1.5, 0)]
	[InlineData(0.75, 0)]
	[InlineData(1, 300)]
	[InlineData(1, -300)]
	public async Task Sound_stays_in_sync_at_other_speeds_and_follows_its_offset(double speed, int offset)
	{
		await Open("stereo-burst.mkv"); // tone from 4.0 s
		_player.SetSpeed(speed);
		_player.SetOffsets(TimeSpan.FromMilliseconds(offset), TimeSpan.Zero);
		_player.Start(TimeSpan.FromSeconds(2.5)); // as when resuming
		Assert.InRange(await Onset(), 3.9 + offset / 1000.0, 4.12 + offset / 1000.0);
	}
}

public class SpeechEngineTests
{
	private const string Text = "Știi foarte bine că nu mă întorc în țară până la toamnă.";

	private static async Task SpeaksRomanian(ITtsEngine engine)
	{
		var normal = AudioClip.FromSpeech(await engine.SynthesizeAsync(Text, 1));
		var fast = AudioClip.FromSpeech(await engine.SynthesizeAsync(Text, 1.35));
		Assert.InRange(normal.Duration.TotalSeconds, 2, 7);
		Assert.InRange(fast.Duration / normal.Duration, 0.6, 0.9);
		Assert.True(normal.Samples.Max() > 0.05f);
	}

	[Fact]
	public async Task Piper_speaks_romanian()
	{
		using var piper = new PiperEngine(PiperEngine.DefaultRuntimeDirectory, Path.Combine(PiperEngine.DefaultRuntimeDirectory, "voices", "ro_RO-mihai-medium"), "ro_RO-mihai-medium", "Mihai");
		Assert.SkipUnless(piper.IsInstalled, "Run scripts/get-tts.ps1 first.");
		await SpeaksRomanian(piper);
	}

	[Fact]
	public async Task Windows_speaks_romanian()
	{
		Assert.SkipUnless(Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices.Any(v => v.Language.StartsWith("ro")), "No Romanian Windows voice.");
		using var windows = WindowsTtsEngine.ForLanguage("ro");
		await SpeaksRomanian(windows);
	}

	[Fact]
	public async Task Missing_piper_falls_back_to_windows()
	{
		Assert.SkipUnless(Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices.Any(v => v.Language.StartsWith("ro")), "No Romanian Windows voice.");
		using var engine = new FallbackTtsEngine(new PiperEngine(Path.Combine(Path.GetTempPath(), "missing"), "missing", "x", "x"), () => WindowsTtsEngine.ForLanguage("ro"));
		Assert.True((await engine.SynthesizeAsync("Bună ziua.", 1)).Samples.Length > 0);
		Assert.Equal("ErrorPiperMissing", engine.PrimaryFailure?.Key);
	}
}
