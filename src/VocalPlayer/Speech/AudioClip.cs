using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace VocalPlayer.Speech;

/// <summary>Mono speech at the mixer's sample rate.</summary>
public sealed class AudioClip(float[] samples)
{
	public const int SampleRate = 48000;
	private const float SilenceThreshold = 0.004f;

	public float[] Samples { get; } = samples;
	public TimeSpan Duration => TimeSpan.FromSeconds((double)Samples.Length / SampleRate);

	public static AudioClip FromSpeech(SpeechAudio speech) => FromMono(Array.ConvertAll(speech.Samples, s => s / 32768f), speech.SampleRate);

	/// <summary>Trims surrounding silence, so that it does not consume subtitle time, and resamples.</summary>
	public static AudioClip FromMono(float[] source, int sampleRate)
	{
		var first = Array.FindIndex(source, s => Math.Abs(s) > SilenceThreshold);
		if (first < 0) return new AudioClip([]);
		var margin = sampleRate / 50;
		first = Math.Max(0, first - margin);
		var last = Math.Min(source.Length, Array.FindLastIndex(source, s => Math.Abs(s) > SilenceThreshold) + margin);
		var trimmed = source[first..last];
		if (sampleRate == SampleRate) return new AudioClip(trimmed);

		var output = new float[(int)((long)trimmed.Length * SampleRate / sampleRate)];
		var resampler = new WdlResamplingSampleProvider(new ArrayProvider(trimmed, sampleRate), SampleRate);
		for (var done = 0; done < output.Length;)
		{
			var read = resampler.Read(output.AsSpan(done));
			if (read == 0) break;
			done += read;
		}
		return new AudioClip(output);
	}

	/// <summary>Supplies trailing silence forever so that the resampler can flush its filter.</summary>
	private sealed class ArrayProvider(float[] data, int rate) : ISampleProvider
	{
		private int _position;
		public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(rate, 1);

		public int Read(Span<float> buffer)
		{
			var count = Math.Min(buffer.Length, data.Length - _position);
			data.AsSpan(_position, count).CopyTo(buffer);
			buffer[count..].Clear();
			_position += count;
			return buffer.Length;
		}
	}
}
