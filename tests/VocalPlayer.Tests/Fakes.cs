using VocalPlayer.Audio;
using VocalPlayer.Playback;
using VocalPlayer.Speech;
using VocalPlayer.Subtitles;

namespace VocalPlayer.Tests;

internal sealed class FakeMovie : IMoviePlayer
{
	public TimeSpan Position { get; set; }
	public bool Running { get; private set; }
	public double Speed { get; private set; } = 1;
	public void Start(TimeSpan position) => (Position, Running) = (position, true);
	public void Play() => Running = true;
	public void Pause() => Running = false;
	public void Seek(TimeSpan position) => Position = position;
	public void SetSpeed(double speed) => Speed = speed;
}

internal sealed class FakeOutput : INarrationOutput
{
	public List<AudioClip> Played { get; } = [];
	public bool Paused { get; set; }
	public TimeSpan Remaining { get; set; }

	public void Play(AudioClip clip)
	{
		Assert.Equal(TimeSpan.Zero, Remaining); // never talk over ourselves
		Played.Add(clip);
		Remaining = clip.Duration;
	}

	public void Stop() => Remaining = TimeSpan.Zero;
}

/// <summary>Speaks for as many tenths of a second as there are characters, divided by speed.</summary>
internal sealed class FakeTts : ITtsEngine
{
	private readonly TaskCompletionSource _released = new();
	public List<(string Text, double Speed)> Requests { get; } = [];
	public bool Blocked { get; init; }
	public string? FailOn { get; init; }
	public string Name => "Fake";
	public string CacheKey => "fake";
	public void Release() => _released.TrySetResult();

	public async Task<SpeechAudio> SynthesizeAsync(string text, double speed)
	{
		lock (Requests) Requests.Add((text, speed));
		if (Blocked) await _released.Task;
		if (text == FailOn) throw new InvalidOperationException("failed");
		// Not silent, because surrounding silence is trimmed.
		return new SpeechAudio([.. Enumerable.Repeat((short)8000, (int)(text.Length * AudioClip.SampleRate / 10 / speed))], AudioClip.SampleRate);
	}

	public void Dispose() { }
}

internal sealed class TemporaryFolder : IDisposable
{
	public string Path { get; } = Directory.CreateTempSubdirectory("VocalPlayer").FullName;

	/// <summary>A path in the folder. The file is only created when content is given.</summary>
	public string File(string name, string? content = null)
	{
		var path = System.IO.Path.Combine(Path, name);
		if (content is null) return path;
		Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
		System.IO.File.WriteAllText(path, content);
		return path;
	}

	public void Dispose() => Directory.Delete(Path, recursive: true);
}

internal static class Cues
{
	public static SubtitleCue Cue(double start, double end, string text) => new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end), text);
}
