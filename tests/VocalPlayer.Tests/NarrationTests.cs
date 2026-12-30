using VocalPlayer.Playback;
using VocalPlayer.Speech;
using VocalPlayer.Subtitles;
using static VocalPlayer.Tests.Cues;

namespace VocalPlayer.Tests;

public class SpeechPlanTests
{
	[Theory]
	[InlineData(SyncMode.Adaptive, 2.0, 3.0, 1.0)]
	[InlineData(SyncMode.Adaptive, 2.0, 1.98, 1.0)] // not worth changing the voice
	[InlineData(SyncMode.Adaptive, 2.4, 2.0, 1.2)]
	[InlineData(SyncMode.Adaptive, 9.0, 2.0, 1.35)]
	[InlineData(SyncMode.Adaptive, 1.0, 0.0, 1.35)]
	[InlineData(SyncMode.Accelerate, 4.0, 2.0, 2.0)]
	[InlineData(SyncMode.Accelerate, 9.0, 2.0, SpeechPlan.IntelligibleSpeed)]
	[InlineData(SyncMode.Continue, 9.0, 2.0, 1.0)]
	[InlineData(SyncMode.PauseMovie, 9.0, 2.0, 1.0)]
	public void Each_mode_speeds_up_only_as_it_should(SyncMode mode, double duration, double available, double expected) =>
		Assert.Equal(expected, new SpeechPlan(mode).ChooseSpeed(TimeSpan.FromSeconds(duration), TimeSpan.FromSeconds(available)), 3);

	[Fact]
	public void Respects_the_chosen_pace_and_the_movie_speed()
	{
		var two = TimeSpan.FromSeconds(2);
		Assert.Equal(1.5, new SpeechPlan(SyncMode.Adaptive, BaseSpeed: 1.5).ChooseSpeed(two * 2, two)); // already above the comfortable limit
		Assert.Equal(1.35, new SpeechPlan(SyncMode.Accelerate, BaseSpeed: 1.2).ChooseSpeed(two * 1.1, two), 3); // 1.32 in whole steps
		Assert.Equal(1.5, new SpeechPlan(SyncMode.Accelerate, MovieSpeed: 1.5).ChooseSpeed(two, two), 3);
		Assert.Equal(1, new SpeechPlan(SyncMode.Accelerate, MovieSpeed: 0.5).ChooseSpeed(two * 1.5, two), 3);
	}

	[Theory]
	[InlineData(0, 0)]
	[InlineData(10.5, 0)] // just started: still narrated
	[InlineData(12, 1)] // halfway through: skipped
	[InlineData(40, 2)]
	public void Finds_the_cue_for_a_position(double position, int expected) =>
		Assert.Equal(expected, SpeechPlan.FirstCueAt([Cue(10, 14, "a"), Cue(20, 24, "b")], TimeSpan.FromSeconds(position)));
}

public sealed class NarrationControllerTests : IDisposable
{
	private readonly FakeMovie _movie = new();
	private readonly FakeOutput _output = new();
	private readonly NarrationController _controller;

	public NarrationControllerTests() => _controller = new NarrationController(_movie, _output);
	public void Dispose() => _controller.Dispose();

	private static SpeechQueue Queue(ITtsEngine tts, SubtitleCue[] cues, SyncMode mode = SyncMode.Adaptive) => new(cues, tts, "ro", new SpeechPlan(mode), TimeSpan.FromSeconds(90));

	private void Load(ITtsEngine tts, params SubtitleCue[] cues) => Load(tts, SyncMode.Adaptive, cues);

	private void Load(ITtsEngine tts, SyncMode mode, params SubtitleCue[] cues)
	{
		_controller.Reset(TimeSpan.Zero);
		_controller.SetSubtitles(cues, Queue(tts, cues, mode), new SpeechPlan(mode).MayPauseMovie);
	}

	private void At(double seconds)
	{
		_movie.Position = TimeSpan.FromSeconds(seconds);
		_controller.Tick();
	}

	private async Task Until(Func<bool> condition)
	{
		var deadline = DateTime.UtcNow.AddSeconds(5);
		while (!condition())
		{
			Assert.True(DateTime.UtcNow < deadline, "Timed out.");
			await Task.Delay(5, TestContext.Current.CancellationToken);
			_controller.Tick();
		}
	}

	private Task Start(ITtsEngine tts, params SubtitleCue[] cues) => Start(tts, SyncMode.Adaptive, cues);

	private async Task Start(ITtsEngine tts, SyncMode mode, params SubtitleCue[] cues)
	{
		Load(tts, mode, cues);
		_controller.Play();
		await Until(() => _movie.Running);
	}

	[Fact]
	public async Task Buffers_before_starting()
	{
		var tts = new FakeTts { Blocked = true };
		Load(tts, Cue(1, 2, "Unu"));
		_controller.Play();
		_controller.Tick();
		Assert.False(_movie.Running);
		Assert.Equal(HoldReason.InitialBuffering, _controller.Hold);

		tts.Release();
		await Until(() => _movie.Running);
		Assert.Equal(HoldReason.None, _controller.Hold);
	}

	[Fact]
	public async Task Speaks_each_cue_once_when_due()
	{
		await Start(new FakeTts(), Cue(1, 2, "Unu"), Cue(5, 6, "Doi"));
		At(0.9);
		Assert.Empty(_output.Played);
		At(1);
		At(1.1);
		Assert.Single(_output.Played);
		_output.Remaining = TimeSpan.Zero;
		At(5);
		Assert.Equal(2, _output.Played.Count);
		Assert.True(_movie.Running);
	}

	[Fact]
	public async Task Accelerates_then_pauses_the_movie_until_long_narration_ends()
	{
		var tts = new FakeTts();
		await Start(tts, Cue(1, 2, new string('a', 40)), Cue(3, 4, "Doi")); // 4 s of speech for 2 s
		Assert.Contains((new string('a', 40), 1.35), tts.Requests);

		At(1);
		At(2.9);
		Assert.True(_movie.Running);
		_output.Remaining = TimeSpan.FromSeconds(1);
		At(3);
		Assert.False(_movie.Running);
		Assert.Equal(HoldReason.FinishingNarration, _controller.Hold);

		_output.Remaining = TimeSpan.Zero;
		_controller.Tick();
		Assert.True(_movie.Running);
		Assert.Equal(2, _output.Played.Count);
	}

	[Fact]
	public async Task Small_overruns_do_not_pause()
	{
		await Start(new FakeTts(), Cue(1, 2, "Unu"), Cue(3, 4, "Doi"));
		At(1);
		_output.Remaining = TimeSpan.FromMilliseconds(150);
		At(3);
		Assert.True(_movie.Running);
		Assert.Single(_output.Played);
	}

	[Fact]
	public async Task Waits_for_late_speech_after_a_seek()
	{
		var tts = new FakeTts { Blocked = true };
		Load(tts, Cue(100, 102, "Unu"));
		_controller.Play();
		await Until(() => _movie.Running); // nothing to say in the initial window
		_controller.Seek(TimeSpan.FromSeconds(99.9));
		At(100);
		Assert.False(_movie.Running);
		Assert.Equal(HoldReason.WaitingForSpeech, _controller.Hold);

		tts.Release();
		await Until(() => _output.Played.Count == 1);
		Assert.True(_movie.Running);
	}

	[Fact]
	public async Task Seeking_drops_narration_and_releases_an_automatic_pause()
	{
		await Start(new FakeTts(), Cue(1, 2, new string('a', 40)), Cue(3, 4, "Doi"), Cue(20, 21, "Trei"));
		At(1);
		_output.Remaining = TimeSpan.FromSeconds(2);
		At(3);
		Assert.False(_movie.Running);

		_controller.Seek(TimeSpan.FromSeconds(10));
		Assert.Equal(TimeSpan.Zero, _output.Remaining);
		Assert.True(_movie.Running);
		At(10.1);
		Assert.Single(_output.Played); // "Doi" is not spoken late
		At(20);
		Assert.Equal(2, _output.Played.Count);

		_controller.Seek(TimeSpan.Zero);
		At(1);
		Assert.Equal(3, _output.Played.Count); // and is spoken again after going back
	}

	[Fact]
	public async Task User_pause_wins_over_automatic_resume()
	{
		await Start(new FakeTts(), Cue(1, 2, new string('a', 40)), Cue(3, 4, "Doi"));
		At(1);
		_output.Remaining = TimeSpan.FromSeconds(1);
		At(3);
		_controller.Pause();
		Assert.True(_output.Paused);
		_output.Remaining = TimeSpan.Zero;
		_controller.Tick();
		Assert.False(_movie.Running);
		Assert.Single(_output.Played);

		_controller.Seek(TimeSpan.FromSeconds(3));
		Assert.False(_movie.Running); // seeking while paused stays paused
		_controller.Play();
		_controller.Tick();
		Assert.False(_output.Paused);
		Assert.True(_movie.Running);
		Assert.Equal(2, _output.Played.Count);
	}

	[Fact]
	public async Task A_failed_cue_is_skipped()
	{
		await Start(new FakeTts { FailOn = "Unu" }, Cue(1, 2, "Unu"), Cue(3, 4, "Doi"));
		At(1);
		Assert.Empty(_output.Played);
		At(3);
		Assert.Single(_output.Played);
	}

	[Fact]
	public async Task Plays_again_from_the_start_after_the_end()
	{
		await Start(new FakeTts(), Cue(1, 2, "Unu"));
		At(1);
		_output.Remaining = TimeSpan.Zero;
		_controller.OnEnded();
		_movie.Position = TimeSpan.Zero;
		_controller.Play();
		_controller.Tick();
		At(1);
		Assert.Equal(2, _output.Played.Count);
	}

	[Theory]
	[InlineData(SyncMode.Continue)]
	[InlineData(SyncMode.Accelerate)]
	public async Task Modes_that_never_pause_let_narration_start_late(SyncMode mode)
	{
		await Start(new FakeTts(), mode, Cue(1, 2, new string('a', 90)), Cue(3, 4, "Doi"));
		At(1);
		_output.Remaining = TimeSpan.FromSeconds(1);
		At(3);
		At(3.9);
		Assert.True(_movie.Running);
		Assert.Single(_output.Played);
		_output.Remaining = TimeSpan.Zero;
		At(4.5); // the cue is over, but its narration was only delayed
		Assert.Equal(2, _output.Played.Count);
	}

	[Fact]
	public async Task Pause_mode_keeps_the_natural_pace()
	{
		var tts = new FakeTts();
		await Start(tts, SyncMode.PauseMovie, Cue(1, 2, new string('a', 90)), Cue(3, 4, "Doi"));
		Assert.All(tts.Requests, r => Assert.Equal(1, r.Speed));
		At(1);
		At(3);
		Assert.False(_movie.Running);
	}

	[Fact]
	public async Task Late_narration_is_spoken_after_the_movie_ends()
	{
		await Start(new FakeTts(), SyncMode.Continue, Cue(1, 2, "Unu"), Cue(3, 4, "Doi"));
		At(1);
		At(4);
		_controller.OnEnded();
		Assert.True(_controller.WantsPlay);
		_output.Remaining = TimeSpan.Zero;
		_controller.Tick();
		Assert.Equal(2, _output.Played.Count);
		Assert.False(_controller.WantsPlay);
		Assert.Equal(TimeSpan.Zero, _controller.Position);
	}

	[Fact]
	public async Task Starts_from_a_remembered_position()
	{
		SubtitleCue[] cues = [Cue(1, 2, "Unu"), Cue(50, 51, "Doi")];
		_controller.Reset(TimeSpan.FromSeconds(40));
		_controller.SetSubtitles(cues, Queue(new FakeTts(), cues), mayPauseMovie: true);
		_controller.Play();
		await Until(() => _movie.Running);
		Assert.Equal(40, _movie.Position.TotalSeconds);
		Assert.Empty(_output.Played);
		At(50);
		Assert.Single(_output.Played);
	}

	[Fact]
	public async Task Changing_speech_settings_neither_interrupts_nor_repeats()
	{
		SubtitleCue[] cues = [Cue(1, 4, "Unu"), Cue(5, 6, "Doi")];
		await Start(new FakeTts(), cues);
		At(1);
		var remaining = _output.Remaining;
		_controller.ReplaceSpeech(Queue(new FakeTts(), cues), mayPauseMovie: true);
		At(1.2);
		Assert.Single(_output.Played);
		Assert.Equal(remaining, _output.Remaining);
		_output.Remaining = TimeSpan.Zero;
		_movie.Position = TimeSpan.FromSeconds(5);
		await Until(() => _output.Played.Count == 2);
	}

	[Fact]
	public async Task Offset_moves_narration_without_repeating_it()
	{
		await Start(new FakeTts(), Cue(10, 14, "Unu"), Cue(20, 24, "Doi"));
		_controller.SetOffset(TimeSpan.FromSeconds(2));
		At(10.5);
		Assert.Empty(_output.Played);
		At(12);
		Assert.Single(_output.Played);
		_output.Remaining = TimeSpan.Zero;
		_controller.SetOffset(TimeSpan.FromSeconds(2.5));
		At(12.6);
		Assert.Single(_output.Played);
		_controller.SetOffset(TimeSpan.FromSeconds(-1));
		At(19);
		Assert.Equal(2, _output.Played.Count);
	}

	[Fact]
	public async Task Narration_can_be_turned_off_and_on()
	{
		await Start(new FakeTts(), Cue(1, 4, "Unu"), Cue(5, 6, "Doi"), Cue(9, 10, "Trei"));
		At(1);
		_controller.SetEnabled(false);
		Assert.Equal(TimeSpan.Zero, _output.Remaining);
		At(5);
		Assert.True(_movie.Running);
		At(8);
		_controller.SetEnabled(true);
		At(9);
		Assert.Equal(2, _output.Played.Count); // "Doi" is not caught up
	}

	[Fact]
	public async Task A_preview_pauses_the_movie_and_does_not_leak_into_it()
	{
		await Start(new FakeTts(), Cue(1, 4, "Unu"));
		_controller.Preview(new AudioClip(new float[AudioClip.SampleRate]));
		Assert.False(_movie.Running);
		Assert.Single(_output.Played);
		_controller.Play();
		_controller.Tick();
		Assert.Equal(TimeSpan.Zero, _output.Remaining);
		Assert.True(_movie.Running);
	}

	[Fact]
	public async Task Movie_without_subtitles_just_plays()
	{
		_controller.Reset(TimeSpan.Zero);
		_controller.Play();
		await Until(() => _movie.Running);
	}
}

public class FallbackTtsTests
{
	[Fact]
	public async Task Switches_once_and_stays()
	{
		var primary = new FakeTts { FailOn = "x" };
		var fallback = new FakeTts();
		using var engine = new FallbackTtsEngine(primary, () => fallback);
		await engine.SynthesizeAsync("a", 1);
		await engine.SynthesizeAsync("x", 1);
		await engine.SynthesizeAsync("b", 1);
		Assert.Equal(["a", "x"], primary.Requests.Select(r => r.Text));
		Assert.Equal(["x", "b"], fallback.Requests.Select(r => r.Text));
		Assert.Equal("ErrorUnexpected", engine.PrimaryFailure?.Key);
	}
}

public class MediaClockTests
{
	private TimeSpan _wall;

	[Fact]
	public void Interpolates_holds_and_ignores_stale_positions_after_a_seek()
	{
		var clock = new MediaClock(() => _wall);
		clock.Report(TimeSpan.FromSeconds(10));
		_wall += TimeSpan.FromSeconds(1);
		Assert.Equal(10, clock.Now.TotalSeconds);
		clock.SetRunning(true);
		_wall += TimeSpan.FromSeconds(1);
		Assert.Equal(11, clock.Now.TotalSeconds);

		clock.Seek(TimeSpan.FromSeconds(100));
		clock.Report(TimeSpan.FromSeconds(11.2));
		_wall += TimeSpan.FromMilliseconds(200);
		Assert.Equal(100, clock.Now.TotalSeconds);
		clock.Report(TimeSpan.FromSeconds(100.1));
		_wall += TimeSpan.FromMilliseconds(100);
		Assert.Equal(100.2, clock.Now.TotalSeconds, 3);
		clock.SetRunning(false);
		_wall += TimeSpan.FromSeconds(5);
		Assert.Equal(100.2, clock.Now.TotalSeconds, 3);
		clock.SetSpeed(1.5);
		clock.SetRunning(true);
		_wall += TimeSpan.FromSeconds(2);
		Assert.Equal(103.2, clock.Now.TotalSeconds, 3);
	}
}
