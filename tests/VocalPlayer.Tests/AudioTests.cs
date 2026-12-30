using VocalPlayer.Audio;
using VocalPlayer.Speech;

namespace VocalPlayer.Tests;

public class MovieAudioBufferTests
{
	private const int Rate = 48000;
	private readonly MovieAudioBuffer _buffer = new();

	/// <summary>Writes a mono ramp whose value identifies the frame.</summary>
	private void Write(int firstFrame, int frames, long due) =>
		_buffer.Write(Enumerable.Range(firstFrame, frames).Select(i => (short)i).ToArray(), due);

	private float[] Read(int frames, double heardAt)
	{
		var output = new float[frames * MovieAudioBuffer.MaxChannels];
		_buffer.Read(output, frames, heardAt);
		return [.. output.Take(frames).Select(s => MathF.Round(s * 32768))];
	}

	public MovieAudioBufferTests() => _buffer.Configure(1);

	[Fact]
	public void Waits_until_audio_is_due()
	{
		Write(1, 480, due: 5_000);
		var output = Read(480, heardAt: 0);
		Assert.All(output[..240], s => Assert.Equal(0, s));
		Assert.Equal(1, output[240]);
		Assert.Equal(240, output[479]);
	}

	[Fact]
	public void Skips_audio_that_is_late()
	{
		Write(1, 9600, due: 0);
		Assert.Equal(4801, Read(10, heardAt: 100_000)[0]);
	}

	[Fact]
	public void Shifts_buffered_audio_by_the_length_of_a_pause()
	{
		Write(1, 9600, due: 0);
		Assert.Equal(1, Read(480, 0)[0]);
		_buffer.Pause(10_000);
		Assert.All(Read(480, 10_000), s => Assert.Equal(0, s));
		_buffer.Resume(2_010_000);
		Assert.Equal(481, Read(480, 2_010_000)[0]);
	}

	[Fact]
	public void Nothing_survives_a_flush()
	{
		Write(1, 9600, 0);
		_buffer.Clear();
		Assert.All(Read(480, 0), s => Assert.Equal(0, s));
	}

	[Fact]
	public void Corrects_slow_drift_without_jumps()
	{
		// The sound card clock runs 0.1% fast for 60 s, which would accumulate 60 ms without correction.
		double heardAt = 0, worst = 0;
		for (var block = 0; block < 6000; block++)
		{
			_buffer.Write(new short[480], block * 10_000L);
			if (block < 20) continue;
			Read(480, heardAt);
			heardAt += 10_000 * 1.001;
			worst = Math.Max(worst, Math.Abs(_buffer.DriftMicroseconds));
		}
		Assert.InRange(worst, 5_000, 12_000);
	}
}

public class AudioMixerTests
{
	private const int Rate = 48000;
	private const int Center = 4;
	private readonly MovieAudioBuffer _buffer = new();
	private double _time;

	/// <summary>Plays constant levels per channel for one second and returns the last stereo frame.</summary>
	private (float Left, float Right) Run(AudioMixer mixer, float[] levels, bool narrate)
	{
		if (narrate) mixer.Play(new AudioClip(new float[Rate * 2])); // silent narration isolates the movie level
		var output = new float[960];
		for (var block = 0; block < 100; block++)
		{
			var samples = Enumerable.Range(0, 480 * levels.Length).Select(i => (short)(levels[i % levels.Length] * 32768)).ToArray();
			_buffer.Write(samples, (long)_time);
			mixer.Read(output);
			_time += 10_000;
		}
		return (output[^2], output[^1]);
	}

	private AudioMixer Mixer(int channels, DuckingMode mode)
	{
		_buffer.Configure(channels);
		return new AudioMixer(_buffer, () => _time, 2) { DuckingMode = mode, DuckingStrength = 0.75f };
	}

	[Fact]
	public void Conventional_ducking_lowers_everything_and_restores()
	{
		var mixer = Mixer(2, DuckingMode.Conventional);
		Assert.Equal(0.4f, Run(mixer, [0.4f, 0.4f], narrate: false).Left, 2);
		Assert.Equal(0.1f, Run(mixer, [0.4f, 0.4f], narrate: true).Left, 2);
		mixer.Stop();
		Assert.Equal(0.4f, Run(mixer, [0.4f, 0.4f], narrate: false).Left, 2);
	}

	[Fact]
	public void Intelligent_ducking_lowers_only_the_center()
	{
		var mixer = Mixer(6, DuckingMode.Intelligent);
		float[] frontAndCenter = [0.2f, 0, 0, 0, 0.4f, 0];
		var before = Run(mixer, frontAndCenter, narrate: false);
		var during = Run(mixer, frontAndCenter, narrate: true);
		Assert.Equal(DuckingMode.Intelligent, mixer.EffectiveDucking);
		Assert.Equal((0.483f, 0.283f), (MathF.Round(before.Left, 3), MathF.Round(before.Right, 3)));
		Assert.Equal((0.271f, 0.071f), (MathF.Round(during.Left, 3), MathF.Round(during.Right, 3)));
	}

	[Theory]
	[InlineData(1)] // mono
	[InlineData(2)] // stereo
	[InlineData(6)] // 5.1 whose center is empty
	public void Intelligent_ducking_falls_back_when_there_is_no_usable_center(int channels)
	{
		var mixer = Mixer(channels, DuckingMode.Intelligent);
		var levels = new float[channels];
		levels[0] = 0.4f;
		Assert.Equal(0.1f, Run(mixer, levels, narrate: true).Left, 2);
		Assert.Equal(DuckingMode.Conventional, mixer.EffectiveDucking);
	}

	[Fact]
	public void Off_leaves_the_movie_alone()
	{
		Assert.Equal(0.4f, Run(Mixer(2, DuckingMode.Off), [0.4f, 0.4f], narrate: true).Left, 2);
	}

	[Fact]
	public void Volumes_are_independent()
	{
		var mixer = Mixer(2, DuckingMode.Off);
		mixer.MovieVolume = 0.5f;
		mixer.NarrationVolume = 0.25f;
		mixer.Play(new AudioClip([.. Enumerable.Repeat(0.4f, Rate * 2)]));
		Assert.Equal(0.2f + 0.1f, Run(mixer, [0.4f, 0.4f], narrate: false).Left, 2);
	}

	[Fact]
	public void Loud_mixes_are_limited_instead_of_clipped()
	{
		var mixer = Mixer(6, DuckingMode.Off);
		Assert.InRange(Run(mixer, [0.9f, 0.9f, 0.9f, 0.9f, 0.9f, 0.9f], narrate: false).Left, 0.9f, 0.981f);
	}

	[Fact]
	public void Paused_narration_continues_where_it_stopped()
	{
		var mixer = Mixer(2, DuckingMode.Off);
		mixer.Play(new AudioClip(new float[Rate]));
		mixer.Read(new float[9600]);
		mixer.Paused = true;
		mixer.Read(new float[9600]);
		Assert.Equal(0.9, mixer.Remaining.TotalSeconds, 3);
	}

	[Theory]
	[InlineData(6, false, Center)]
	[InlineData(6, true, 2)]
	[InlineData(8, false, 6)]
	[InlineData(8, true, 2)]
	[InlineData(5, false, 4)]
	public void Knows_where_the_center_is(int channels, bool wavePcm, int expected) =>
		Assert.Equal(expected, Array.IndexOf(ChannelLayout.FromLibVlc(channels, wavePcm), Speaker.Center));

	[Fact]
	public void Surround_output_keeps_channels_separate()
	{
		var layout = ChannelLayout.FromLibVlc(6, wavePcm: false);
		var matrix = ChannelLayout.Matrix(layout, 6);
		int[] waveOrder = [0, 1, 4, 5, 2, 3]; // FL FR BL BR FC LFE -> FL FR FC LFE BL BR
		for (var source = 0; source < 6; source++)
			Assert.Equal(1, matrix[source * 6 + waveOrder[source]]);
		Assert.Equal(6, matrix.Sum());
	}
}
