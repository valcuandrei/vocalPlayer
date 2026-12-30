namespace VocalPlayer.Playback;

public interface IMoviePlayer
{
	TimeSpan Position { get; }
	/// <summary>Begins playback, also after the movie has ended.</summary>
	void Start(TimeSpan position);
	void Play();
	void Pause();
	void Seek(TimeSpan position);
	void SetSpeed(double speed);
}
