using VocalPlayer.Localization;
using VocalPlayer.Playback;
using VocalPlayer.Subtitles;

namespace VocalPlayer.Speech;

/// <summary>Generates narration ahead of playback, nearest cue first, and keeps only what is close to it.</summary>
public sealed class SpeechQueue : IDisposable
{
	private const int KeepBehind = 5;
	private const int MinimumAhead = 5;

	private readonly IReadOnlyList<SubtitleCue> _cues;
	private readonly ITtsEngine _engine;
	private readonly string _language;
	private readonly SpeechPlan _plan;
	private readonly TimeSpan _lookahead;
	private readonly Lock _lock = new();
	private readonly Dictionary<int, AudioClip> _clips = [];
	private readonly SemaphoreSlim _wake = new(0);
	private readonly CancellationTokenSource _stop = new();
	private readonly Task _loop;
	private int _next;

	public SpeechQueue(IReadOnlyList<SubtitleCue> cues, ITtsEngine engine, string language, SpeechPlan plan, TimeSpan lookahead)
	{
		_cues = cues;
		_engine = engine;
		_language = language;
		_plan = plan;
		_lookahead = lookahead;
		_loop = Task.Run(RunAsync);
	}

	/// <summary>The most recent failure. A cue that fails is skipped rather than blocking the movie.</summary>
	public LocalizedText? LastError { get; private set; }

	/// <summary>Moves generation to a new position, for normal progress and for seeking alike.</summary>
	public void SetNext(int index)
	{
		lock (_lock)
		{
			_next = index;
			foreach (var stale in _clips.Keys.Where(k => k < index - KeepBehind || k > LastWanted()).ToList()) _clips.Remove(stale);
		}
		_wake.Release();
	}

	/// <returns>False while the clip is still being generated. Cues with nothing to say yield an empty clip.</returns>
	public bool TryGet(int index, out AudioClip clip)
	{
		lock (_lock) return _clips.TryGetValue(index, out clip!);
	}

	public bool IsReadyThrough(TimeSpan position)
	{
		lock (_lock)
		{
			for (var i = _next; i < _cues.Count && _cues[i].Start <= position; i++)
				if (!_clips.ContainsKey(i)) return false;
			return true;
		}
	}

	/// <summary>How much of the speech up to a position is generated, 0 to 1.</summary>
	public double ProgressTo(TimeSpan position)
	{
		lock (_lock)
		{
			int wanted = 0, ready = 0;
			for (var i = _next; i < _cues.Count && _cues[i].Start <= position; i++)
			{
				wanted++;
				if (_clips.ContainsKey(i)) ready++;
			}
			return wanted == 0 ? 1 : (double)ready / wanted;
		}
	}

	/// <summary>Playback can reach this position before speech is missing. Null when everything to the end is ready.</summary>
	public TimeSpan? ReadyUntil
	{
		get
		{
			lock (_lock)
			{
				for (var i = _next; i < _cues.Count; i++)
					if (!_clips.ContainsKey(i)) return _cues[i].Start;
				return null;
			}
		}
	}

	private int LastWanted()
	{
		var last = Math.Min(_cues.Count, _next + MinimumAhead) - 1;
		while (last + 1 < _cues.Count && _cues[last + 1].Start <= _cues[_next].Start + _lookahead) last++;
		return last;
	}

	private int? FindMissing()
	{
		lock (_lock)
		{
			for (var i = _next; i <= LastWanted(); i++)
				if (!_clips.ContainsKey(i)) return i;
			return null;
		}
	}

	private async Task RunAsync()
	{
		while (!_stop.IsCancellationRequested)
		{
			if (FindMissing() is not { } index)
			{
				try
				{
					await _wake.WaitAsync(_stop.Token).ConfigureAwait(false);
				}
				catch (OperationCanceledException)
				{
					return;
				}
				continue;
			}

			AudioClip clip;
			try
			{
				clip = await CreateAsync(index).ConfigureAwait(false);
			}
			catch (Exception e)
			{
				if (_stop.IsCancellationRequested) return;
				LastError = Errors.Describe(e);
				clip = new AudioClip([]);
			}
			lock (_lock) _clips[index] = clip;
		}
	}

	private async Task<AudioClip> CreateAsync(int index)
	{
		var text = SpeechText.FromSubtitle(_cues[index].Text, _language);
		if (text.Length == 0) return new AudioClip([]);
		var clip = AudioClip.FromSpeech(await _engine.SynthesizeAsync(text, _plan.BaseSpeed).ConfigureAwait(false));
		var speed = _plan.ChooseSpeed(clip.Duration, SpeechPlan.Available(_cues, index));
		return speed > _plan.BaseSpeed ? AudioClip.FromSpeech(await _engine.SynthesizeAsync(text, speed).ConfigureAwait(false)) : clip;
	}

	/// <summary>Does not own the engine. An utterance already in progress is abandoned.</summary>
	public void Dispose() => _stop.Cancel();
}
