using System.Diagnostics;

namespace VocalPlayer.Playback;

/// <summary>Smooth movie position. LibVLC only reports it about four times a second.</summary>
public sealed class MediaClock(Func<TimeSpan>? wallClock = null)
{
	private static readonly long Epoch = Stopwatch.GetTimestamp();
	private static readonly TimeSpan SeekSettleTime = TimeSpan.FromSeconds(3);
	private readonly Func<TimeSpan> _wall = wallClock ?? (() => Stopwatch.GetElapsedTime(Epoch));
	private readonly Lock _lock = new();
	private TimeSpan _position;
	private TimeSpan _reportedAt;
	private double _speed = 1;
	private bool _running;
	private TimeSpan? _seekStarted;

	public TimeSpan Now
	{
		get { lock (_lock) return Current(); }
	}

	/// <summary>A position from LibVLC.</summary>
	public void Report(TimeSpan position)
	{
		lock (_lock)
		{
			// Positions from before a seek can still arrive after it.
			if (_seekStarted is { } started)
			{
				if ((position - _position).Duration() > TimeSpan.FromSeconds(1) && _wall() - started < SeekSettleTime) return;
				_seekStarted = null;
			}
			_position = position;
			_reportedAt = _wall();
		}
	}

	public void SetRunning(bool running)
	{
		lock (_lock)
		{
			Settle();
			_running = running;
		}
	}

	public void SetSpeed(double speed)
	{
		lock (_lock)
		{
			Settle();
			_speed = speed;
		}
	}

	/// <summary>Holds at the target until LibVLC reports from there.</summary>
	public void Seek(TimeSpan target)
	{
		lock (_lock)
		{
			_position = target;
			_reportedAt = _wall();
			_seekStarted = _reportedAt;
		}
	}

	private void Settle()
	{
		_position = Current();
		_reportedAt = _wall();
	}

	private TimeSpan Current() => _running && _seekStarted is null ? _position + (_wall() - _reportedAt) * _speed : _position;
}
