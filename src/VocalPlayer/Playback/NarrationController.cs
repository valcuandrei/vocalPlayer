using VocalPlayer.Audio;
using VocalPlayer.Speech;
using VocalPlayer.Subtitles;

namespace VocalPlayer.Playback;

/// <summary>Why the movie is being held while the user wants it to play.</summary>
public enum HoldReason { None, InitialBuffering, WaitingForSpeech, FinishingNarration }

/// <summary>
/// Decides when each cue is spoken and when the movie has to wait. All user playback commands go through
/// here, so pausing or seeking always stops the narration that belonged to the old position.
/// </summary>
public sealed class NarrationController(IMoviePlayer movie, INarrationOutput output) : IDisposable
{
	/// <summary>Overruns shorter than this are absorbed; pausing for them would only look like a stutter.</summary>
	private static readonly TimeSpan OverrunTolerance = TimeSpan.FromMilliseconds(250);

	private readonly Lock _lock = new();
	private readonly CancellationTokenSource _stop = new();
	private IReadOnlyList<SubtitleCue> _cues = [];
	private SpeechQueue? _queue;
	private bool _mayPauseMovie = true;
	private int _next;
	private TimeSpan _startAt;
	private TimeSpan _offset;
	private bool _enabled = true;
	private bool _wantsPlay;
	private bool _movieRunning;
	private bool _started;
	private bool _ended;
	private bool _previewing;
	private HoldReason _hold = HoldReason.InitialBuffering;

	public HoldReason Hold { get { lock (_lock) return _wantsPlay ? _hold : HoldReason.None; } }
	public bool WantsPlay { get { lock (_lock) return _wantsPlay; } }

	/// <summary>How much movie time must have its narration ready before playback begins.</summary>
	public TimeSpan InitialBuffer { get; set; } = TimeSpan.FromSeconds(30);

	/// <summary>Where the movie is, or will start.</summary>
	public TimeSpan Position { get { lock (_lock) return _started ? movie.Position : _startAt; } }

	/// <summary>Position on the subtitle timeline.</summary>
	public TimeSpan SubtitlePosition { get { lock (_lock) return SubtitleTime; } }

	private TimeSpan SubtitleTime => (_started ? movie.Position : _startAt) - _offset;

	/// <summary>Prepares for a newly opened movie, which starts at the given position.</summary>
	public void Reset(TimeSpan startAt)
	{
		lock (_lock)
		{
			output.Stop();
			_wantsPlay = false;
			_movieRunning = false;
			_started = false;
			_ended = false;
			_startAt = startAt;
			_offset = TimeSpan.Zero;
			_hold = HoldReason.InitialBuffering;
			SetQueue([], null);
			MoveToCurrent();
		}
	}

	/// <summary>Changes what is narrated, from the current position. Takes ownership of the queue.</summary>
	public void SetSubtitles(IReadOnlyList<SubtitleCue> cues, SpeechQueue? queue, bool mayPauseMovie)
	{
		lock (_lock)
		{
			output.Stop();
			_mayPauseMovie = mayPauseMovie;
			SetQueue(cues, queue);
			MoveToCurrent();
			if (_started) _hold = HoldReason.None;
		}
	}

	/// <summary>Changes how the same cues are spoken. The sentence being spoken finishes, and none is repeated.</summary>
	public void ReplaceSpeech(SpeechQueue queue, bool mayPauseMovie)
	{
		lock (_lock)
		{
			_mayPauseMovie = mayPauseMovie;
			SetQueue(_cues, queue);
			queue.SetNext(_next);
		}
	}

	/// <summary>Positive values make subtitles and narration later.</summary>
	public void SetOffset(TimeSpan offset)
	{
		lock (_lock)
		{
			if (_offset == offset) return;
			var spokenUntil = _next;
			var later = offset > _offset;
			_offset = offset;
			MoveToCurrent();
			// Moving subtitles later must not repeat what has just been said.
			if (later && _started && _next < spokenUntil && spokenUntil - _next <= 2)
			{
				_next = spokenUntil;
				_queue?.SetNext(_next);
			}
		}
	}

	/// <summary>Turns speech off and on without touching the movie.</summary>
	public void SetEnabled(bool enabled)
	{
		lock (_lock)
		{
			if (_enabled == enabled) return;
			_enabled = enabled;
			output.Stop();
			MoveToCurrent();
		}
	}

	public void Play()
	{
		lock (_lock)
		{
			if (_previewing) output.Stop();
			_previewing = false;
			_wantsPlay = true;
			output.Paused = false;
			Apply();
		}
	}

	public void Pause()
	{
		lock (_lock)
		{
			_wantsPlay = false;
			output.Paused = true;
			Apply();
		}
	}

	public void Seek(TimeSpan position)
	{
		lock (_lock)
		{
			output.Stop();
			if (_ended)
			{
				_ended = false;
				_started = false;
				_movieRunning = false;
			}
			if (_started) movie.Seek(position);
			else _startAt = position;
			_next = SpeechPlan.FirstCueAt(_cues, position - _offset);
			_queue?.SetNext(_next);
			if (_started) _hold = HoldReason.None;
			Apply();
		}
	}

	/// <summary>Speaks a sample. The movie pauses, because both use the one narration voice.</summary>
	public void Preview(AudioClip clip)
	{
		lock (_lock)
		{
			_wantsPlay = false;
			_previewing = true;
			Apply();
			output.Paused = false;
			output.Play(clip);
		}
	}

	/// <summary>The movie reached its end. Narration that is running late is still spoken; playing again then starts over.</summary>
	public void OnEnded()
	{
		lock (_lock)
		{
			if (!_started) return;
			_ended = true;
			if (!_wantsPlay || !IsCueDue) Finish();
		}
	}

	private bool IsCueDue => _enabled && _queue is not null && _next < _cues.Count && _cues[_next].Start <= SubtitleTime;

	private void Finish()
	{
		_ended = false;
		_wantsPlay = false;
		_movieRunning = false;
		_started = false;
		_startAt = TimeSpan.Zero;
		_hold = HoldReason.InitialBuffering;
		MoveToCurrent();
	}

	/// <summary>Runs the schedule until disposed.</summary>
	public async Task RunAsync()
	{
		using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(15));
		try
		{
			while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false)) Tick();
		}
		catch (OperationCanceledException)
		{
			// Disposed.
		}
	}

	public void Tick()
	{
		lock (_lock)
		{
			if (!_wantsPlay) return;
			if (_ended)
			{
				Advance();
				if (!IsCueDue) Finish();
				return;
			}
			_hold = Advance();
			Apply();
		}
	}

	private HoldReason Advance()
	{
		if (!_enabled || _queue is null || _next >= _cues.Count) return HoldReason.None;
		if (!_started) return _queue.IsReadyThrough(SubtitleTime + InitialBuffer) ? HoldReason.None : HoldReason.InitialBuffering;
		if (SubtitleTime < _cues[_next].Start) return HoldReason.None;

		// The next cue is due. When the movie may not pause, the cue simply starts late.
		var remaining = output.Remaining;
		if (remaining > OverrunTolerance) return _mayPauseMovie ? HoldReason.FinishingNarration : HoldReason.None;
		if (remaining > TimeSpan.Zero) return _mayPauseMovie ? _hold : HoldReason.None;
		if (!_queue.TryGet(_next, out var clip)) return _mayPauseMovie ? HoldReason.WaitingForSpeech : HoldReason.None;

		if (clip.Samples.Length > 0) output.Play(clip);
		_next++;
		_queue.SetNext(_next);
		return HoldReason.None;
	}

	private void Apply()
	{
		var run = _wantsPlay && _hold == HoldReason.None;
		if (run == _movieRunning) return;
		_movieRunning = run;
		if (!run)
		{
			movie.Pause();
		}
		else if (_started)
		{
			movie.Play();
		}
		else
		{
			movie.Start(_startAt);
			_started = true;
		}
	}

	private void MoveToCurrent()
	{
		_next = SpeechPlan.FirstCueAt(_cues, SubtitleTime);
		_queue?.SetNext(_next);
	}

	private void SetQueue(IReadOnlyList<SubtitleCue> cues, SpeechQueue? queue)
	{
		if (!ReferenceEquals(_queue, queue)) _queue?.Dispose();
		_queue = queue;
		_cues = cues;
	}

	public void Dispose()
	{
		_stop.Cancel();
		lock (_lock)
		{
			output.Stop();
			_wantsPlay = false;
			SetQueue([], null);
		}
	}
}
