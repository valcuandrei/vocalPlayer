using VocalPlayer.Speech;

namespace VocalPlayer.Audio;

/// <summary>A single narration voice: starting a clip replaces the previous one, so clips cannot overlap.</summary>
public interface INarrationOutput
{
	void Play(AudioClip clip);
	void Stop();
	bool Paused { get; set; }
	TimeSpan Remaining { get; }
}
