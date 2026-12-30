using NAudio.Wave;
using VocalPlayer.Speech;

namespace VocalPlayer.Audio;

public enum DuckingMode { Off, Conventional, Intelligent }

/// <summary>
/// Produces the single output stream: movie audio, ducked and mapped to the output channels, plus narration.
/// One stream means movie and narration can never compete for the device or drift apart.
/// </summary>
public sealed class AudioMixer(MovieAudioBuffer movie, Func<double> heardAt, int outputChannels) : ISampleProvider, INarrationOutput
{
	private const int BlockFrames = 480;
	/// <summary>Around -50 dBFS: above codec noise, below any real dialogue.</summary>
	private const float AudibleLevel = 0.003f;
	private const float FadeDownSeconds = 0.12f;
	private const float FadeUpSeconds = 0.35f;

	private readonly Lock _lock = new();
	private readonly float[] _movieBlock = new float[BlockFrames * MovieAudioBuffer.MaxChannels];
	private Speaker[] _layout = [];
	private float[] _matrix = [];
	private int _center = -1;
	private bool _centerHeard;
	private bool _wavePcm;

	private AudioClip? _clip;
	private int _clipPosition;
	private bool _narrationPaused;
	private int _holdFrames;
	private float _duck = 1;
	private float _movieGain = 1;
	private float _narrationGain = 1;
	private float _limiter = 1;

	public WaveFormat WaveFormat { get; } = outputChannels > 2
		? new WaveFormatExtensible(AudioClip.SampleRate, 32, outputChannels)
		: WaveFormat.CreateIeeeFloatWaveFormat(AudioClip.SampleRate, outputChannels);

	public volatile float MovieVolume = 1;
	public volatile float NarrationVolume = 1;
	public volatile DuckingMode DuckingMode = DuckingMode.Intelligent;
	/// <summary>0 leaves the movie untouched, 1 silences the ducked channels.</summary>
	public volatile float DuckingStrength = 0.75f;
	public TimeSpan RestoreDelay { get; set; } = TimeSpan.FromMilliseconds(400);

	/// <summary>What ducking does right now, after any fallback.</summary>
	public DuckingMode EffectiveDucking =>
		DuckingMode == DuckingMode.Intelligent && !(_center >= 0 && _layout.Length > 2 && _centerHeard) ? DuckingMode.Conventional : DuckingMode;

	public int MovieChannels => _layout.Length;

	/// <summary>Call when a new audio stream starts.</summary>
	public void ResetMovieFormat()
	{
		lock (_lock)
		{
			_layout = [];
			_centerHeard = false;
		}
	}

	/// <summary>Set when the source track is uncompressed PCM, whose channel order differs.</summary>
	public void SetWavePcm(bool value)
	{
		lock (_lock)
		{
			if (_wavePcm == value) return;
			_wavePcm = value;
			_layout = [];
			_centerHeard = false;
		}
	}

	public void Play(AudioClip clip)
	{
		lock (_lock)
		{
			_clip = clip;
			_clipPosition = 0;
		}
	}

	public void Stop()
	{
		lock (_lock)
		{
			_clip = null;
			_holdFrames = 0;
		}
	}

	public bool Paused
	{
		get { lock (_lock) return _narrationPaused; }
		set { lock (_lock) _narrationPaused = value; }
	}

	public TimeSpan Remaining
	{
		get { lock (_lock) return _clip is null ? TimeSpan.Zero : TimeSpan.FromSeconds((double)(_clip.Samples.Length - _clipPosition) / AudioClip.SampleRate); }
	}

	public int Read(Span<float> buffer)
	{
		var due = heardAt();
		var frames = buffer.Length / outputChannels;
		lock (_lock)
		{
			for (var done = 0; done < frames;)
			{
				var count = Math.Min(BlockFrames, frames - done);
				MixBlock(buffer.Slice(done * outputChannels, count * outputChannels), count, due + done * 1_000_000.0 / AudioClip.SampleRate);
				done += count;
			}
		}
		return frames * outputChannels;
	}

	private void MixBlock(Span<float> output, int frames, double due)
	{
		output.Clear();
		var channels = movie.Read(_movieBlock, frames, due);
		if (channels != _layout.Length)
		{
			_layout = ChannelLayout.FromLibVlc(channels, _wavePcm);
			_matrix = ChannelLayout.Matrix(_layout, outputChannels);
			_center = Array.IndexOf(_layout, Speaker.Center);
			_centerHeard = false;
		}

		if (!_centerHeard && _center >= 0)
		{
			for (var i = _center; i < frames * channels; i += channels)
			{
				if (Math.Abs(_movieBlock[i]) > AudibleLevel) { _centerHeard = true; break; }
			}
		}

		var mode = EffectiveDucking;
		var ducked = 1 - Math.Clamp(DuckingStrength, 0, 1);
		var holdFrames = (int)(RestoreDelay.TotalSeconds * AudioClip.SampleRate);
		const float volumeSmoothing = 0.002f;

		for (var i = 0; i < frames; i++)
		{
			var speech = 0f;
			if (_clip is { } clip && !_narrationPaused)
			{
				if (_clipPosition < clip.Samples.Length)
				{
					speech = clip.Samples[_clipPosition++];
					_holdFrames = holdFrames;
				}
				else
				{
					_clip = null;
				}
			}
			else if (_holdFrames > 0 && !_narrationPaused)
			{
				_holdFrames--;
			}

			var target = _holdFrames > 0 && mode != DuckingMode.Off ? ducked : 1;
			_duck = _duck > target
				? Math.Max(target, _duck - 1 / (FadeDownSeconds * AudioClip.SampleRate))
				: Math.Min(target, _duck + 1 / (FadeUpSeconds * AudioClip.SampleRate));
			_movieGain += (MovieVolume - _movieGain) * volumeSmoothing;
			_narrationGain += (NarrationVolume - _narrationGain) * volumeSmoothing;

			var frame = output.Slice(i * outputChannels, outputChannels);
			for (var c = 0; c < channels; c++)
			{
				var sample = _movieBlock[i * channels + c] * _movieGain;
				if (mode != DuckingMode.Intelligent || c == _center) sample *= _duck;
				for (var o = 0; o < outputChannels; o++) frame[o] += sample * _matrix[c * outputChannels + o];
			}

			speech *= _narrationGain;
			if (outputChannels > 2)
			{
				frame[2] += speech;
			}
			else
			{
				for (var o = 0; o < outputChannels; o++) frame[o] += speech;
			}

			Limit(frame);
		}
	}

	/// <summary>Downmixing and adding narration can exceed full scale; turn down instead of clipping.</summary>
	private void Limit(Span<float> frame)
	{
		var peak = 0f;
		foreach (var sample in frame) peak = Math.Max(peak, Math.Abs(sample));
		_limiter = Math.Min(1, _limiter + 0.5f / AudioClip.SampleRate);
		if (peak * _limiter > 0.98f) _limiter = 0.98f / peak;
		foreach (ref var sample in frame) sample *= _limiter;
	}
}
