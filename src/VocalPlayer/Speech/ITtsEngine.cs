using VocalPlayer.Localization;

namespace VocalPlayer.Speech;

/// <summary>Mono speech exactly as an engine produced it.</summary>
public sealed record SpeechAudio(short[] Samples, int SampleRate);

public interface ITtsEngine : IDisposable
{
	string Name { get; }

	/// <summary>Identifies the voice and its version. Different values never share cached speech.</summary>
	string CacheKey { get; }

	/// <param name="speed">1.0 is the voice's natural pace; 1.3 is 30% faster.</param>
	Task<SpeechAudio> SynthesizeAsync(string text, double speed);
}

/// <summary>Uses the primary engine until it fails, then stays on the fallback.</summary>
public sealed class FallbackTtsEngine(ITtsEngine primary, Func<ITtsEngine> createFallback) : ITtsEngine
{
	private readonly Lock _lock = new();
	private ITtsEngine? _fallback;

	public string Name => (_fallback ?? primary).Name;
	public string CacheKey => (_fallback ?? primary).CacheKey;

	/// <summary>Why the primary engine was abandoned, if it was.</summary>
	public LocalizedText? PrimaryFailure { get; private set; }

	public async Task<SpeechAudio> SynthesizeAsync(string text, double speed)
	{
		if (_fallback is null)
		{
			try
			{
				return await primary.SynthesizeAsync(text, speed).ConfigureAwait(false);
			}
			catch (Exception e) when (e is not ObjectDisposedException)
			{
				lock (_lock)
				{
					PrimaryFailure ??= Errors.Describe(e);
					_fallback ??= createFallback();
				}
			}
		}
		return await _fallback.SynthesizeAsync(text, speed).ConfigureAwait(false);
	}

	public void Dispose()
	{
		primary.Dispose();
		_fallback?.Dispose();
	}
}
