namespace VocalPlayer.Audio;

/// <summary>
/// Holds decoded movie audio between LibVLC, which delivers it about a second early with a due time, and
/// the sound card. LibVLC cannot correct drift through its callback output, so reading aligns the samples
/// to their due time here: large errors by skipping or waiting, small ones by reading imperceptibly faster or slower.
/// All times are microseconds on the LibVLC clock.
/// </summary>
public sealed class MovieAudioBuffer
{
	public const int MaxChannels = 8;
	private const int SampleRate = 48000;
	private const double FramesPerMicrosecond = SampleRate / 1_000_000.0;
	private const int Capacity = SampleRate * 4;
	private const double CoarseError = 60_000;
	private const double WriteGapTolerance = 20_000;
	private const double FineErrorStart = 8_000;
	private const double FineErrorStop = 1_000;
	private const double FineStep = 0.004;

	private readonly Lock _lock = new();
	private readonly float[] _ring = new float[Capacity * MaxChannels];
	private int _channels = 2;
	private int _head;
	private int _count;
	private double _fraction;
	private double _headDue;
	private double _smoothedError;
	private double _step = 1;
	private bool _aligned;
	private bool _paused;
	private long _pausedAt;

	public int Channels { get { lock (_lock) return _channels; } }

	/// <summary>Smoothed lateness of what is being heard; zero is perfect sync.</summary>
	public double DriftMicroseconds { get { lock (_lock) return _smoothedError; } }

	public void Configure(int channels)
	{
		lock (_lock)
		{
			ArgumentOutOfRangeException.ThrowIfGreaterThan(channels, MaxChannels);
			_channels = channels;
			Reset();
			_paused = false;
		}
	}

	public void Clear()
	{
		lock (_lock) Reset();
	}

	public void Pause(long at)
	{
		lock (_lock)
		{
			if (_paused) return;
			_paused = true;
			_pausedAt = at;
		}
	}

	/// <summary>LibVLC moves later due times by the length of the pause; do the same for what is already buffered.</summary>
	public void Resume(long at)
	{
		lock (_lock)
		{
			if (!_paused) return;
			_paused = false;
			_headDue += at - _pausedAt;
			_aligned = false;
		}
	}

	public void Write(ReadOnlySpan<short> samples, long due)
	{
		lock (_lock)
		{
			var frames = samples.Length / _channels;
			if (_count == 0)
			{
				_head = 0;
				_fraction = 0;
				_headDue = due;
				_aligned = false;
			}
			else
			{
				var gap = due - (_headDue + (_count - _fraction) / FramesPerMicrosecond);
				if (Math.Abs(gap) > 1_000_000)
				{
					Reset();
					_headDue = due;
				}
				else if (gap > WriteGapTolerance)
				{
					AppendSilence((int)(gap * FramesPerMicrosecond));
				}
				else if (gap < -WriteGapTolerance)
				{
					var skip = Math.Min(frames, (int)(-gap * FramesPerMicrosecond));
					samples = samples[(skip * _channels)..];
					frames -= skip;
				}
			}

			var overflow = _count + frames - Capacity;
			if (overflow > 0) Advance(Math.Min(overflow, _count));
			for (var i = 0; i < frames; i++)
			{
				var slot = (_head + _count) % Capacity * MaxChannels;
				for (var c = 0; c < _channels; c++) _ring[slot + c] = samples[i * _channels + c] / 32768f;
				_count++;
			}
		}
	}

	/// <summary>Fills interleaved frames. Anything not available or not yet due is silence.</summary>
	/// <param name="heardAt">When the first of these frames will leave the speakers.</param>
	/// <returns>The channel count of the frames written.</returns>
	public int Read(Span<float> output, int frames, double heardAt)
	{
		lock (_lock)
		{
			output[..(frames * _channels)].Clear();
			if (_paused || _count == 0) return _channels;

			var error = heardAt - _headDue;
			var start = 0;
			if (!_aligned || Math.Abs(error) > CoarseError)
			{
				_step = 1;
				_smoothedError = 0;
				if (error < 0)
				{
					start = (int)Math.Min(frames, -error * FramesPerMicrosecond);
					if (start == frames) return _channels;
				}
				else
				{
					Advance((int)Math.Min(_count, error * FramesPerMicrosecond));
				}
				_aligned = true;
			}
			else
			{
				_smoothedError += (error - _smoothedError) * 0.05;
				if (Math.Abs(_smoothedError) > FineErrorStart) _step = 1 + Math.Sign(_smoothedError) * FineStep;
				else if (Math.Abs(_smoothedError) < FineErrorStop) _step = 1;
			}

			for (var i = start; i < frames && _count > 1; i++)
			{
				var a = _head * MaxChannels;
				var b = (_head + 1) % Capacity * MaxChannels;
				var f = (float)_fraction;
				for (var c = 0; c < _channels; c++) output[i * _channels + c] = _ring[a + c] + (_ring[b + c] - _ring[a + c]) * f;

				_fraction += _step;
				_headDue += _step / FramesPerMicrosecond;
				var whole = (int)_fraction;
				_fraction -= whole;
				_head = (_head + whole) % Capacity;
				_count = Math.Max(0, _count - whole);
			}
			return _channels;
		}
	}

	private void Reset()
	{
		_count = 0;
		_head = 0;
		_fraction = 0;
		_step = 1;
		_smoothedError = 0;
		_aligned = false;
	}

	private void Advance(int frames)
	{
		_head = (_head + frames) % Capacity;
		_count -= frames;
		_headDue += frames / FramesPerMicrosecond;
	}

	private void AppendSilence(int frames)
	{
		for (var i = 0; i < frames && _count < Capacity; i++, _count++)
			Array.Clear(_ring, (_head + _count) % Capacity * MaxChannels, MaxChannels);
	}
}
