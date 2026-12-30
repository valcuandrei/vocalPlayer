using VocalPlayer.Subtitles;

namespace VocalPlayer.Playback;

public enum SyncMode
{
	/// <summary>Speak faster within a comfortable range, then pause the movie for what still does not fit.</summary>
	Adaptive,
	/// <summary>Speak as fast as needed to fit. The movie never pauses.</summary>
	Accelerate,
	/// <summary>Speak at the chosen pace and let later narration start late. The movie never pauses.</summary>
	Continue,
	/// <summary>Speak at the chosen pace and pause the movie until the narration has finished.</summary>
	PauseMovie,
}

/// <summary>How fast each cue is spoken.</summary>
/// <param name="BaseSpeed">The user's preferred pace.</param>
/// <param name="ComfortableSpeed">The fastest pace adaptive synchronization may use.</param>
/// <param name="MovieSpeed">A faster movie leaves less real time for each cue.</param>
public sealed record SpeechPlan(SyncMode Mode, double BaseSpeed = 1, double ComfortableSpeed = 1.35, double MovieSpeed = 1)
{
	/// <summary>Beyond this, voices stop being intelligible, so even accelerate mode lets the rest run over.</summary>
	public const double IntelligibleSpeed = 2.5;
	private const double NegligibleSpeedup = 1.03;
	private const double SpeedStep = 0.05;
	private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(80);
	private static readonly TimeSpan JoinTolerance = TimeSpan.FromSeconds(1);

	public bool MayPauseMovie => Mode is SyncMode.Adaptive or SyncMode.PauseMovie;

	/// <param name="duration">Length at <see cref="BaseSpeed"/>.</param>
	/// <param name="available">Movie time until the next cue.</param>
	public double ChooseSpeed(TimeSpan duration, TimeSpan available)
	{
		var limit = Mode switch
		{
			SyncMode.Adaptive => Math.Max(BaseSpeed, ComfortableSpeed),
			SyncMode.Accelerate => Math.Max(BaseSpeed, IntelligibleSpeed),
			_ => BaseSpeed,
		};
		var needed = available > TimeSpan.Zero ? duration.TotalSeconds * MovieSpeed / available.TotalSeconds : double.MaxValue;
		if (needed < NegligibleSpeedup) return BaseSpeed;
		// Whole steps let cached speech be reused after small timing changes.
		return Math.Min(Math.Ceiling(Math.Min(needed, 100) * BaseSpeed / SpeedStep - 0.001) * SpeedStep, limit);
	}

	/// <summary>Speech may use the silence after a cue, up to the start of the next one.</summary>
	public static TimeSpan Available(IReadOnlyList<SubtitleCue> cues, int index)
	{
		if (index + 1 >= cues.Count) return TimeSpan.MaxValue;
		var available = cues[index + 1].Start - cues[index].Start - Gap;
		return available > TimeSpan.Zero ? available : TimeSpan.Zero;
	}

	/// <summary>The first cue to narrate from a position. A cue that began well before it is not joined midway.</summary>
	public static int FirstCueAt(IReadOnlyList<SubtitleCue> cues, TimeSpan position)
	{
		for (var i = 0; i < cues.Count; i++)
			if (cues[i].Start >= position - JoinTolerance && cues[i].End > position) return i;
		return cues.Count;
	}
}
