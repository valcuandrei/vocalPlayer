using System.IO;
using NAudio.Wave;
using VocalPlayer.Localization;
using Windows.Media.SpeechSynthesis;

namespace VocalPlayer.Speech;

/// <summary>Voices installed with Windows. Offline and always present, but not every language is installed.</summary>
public sealed class WindowsTtsEngine : ITtsEngine
{
	private readonly SpeechSynthesizer _synthesizer;
	private readonly SemaphoreSlim _gate = new(1, 1);

	private WindowsTtsEngine(VoiceInformation voice)
	{
		_synthesizer = new SpeechSynthesizer { Voice = voice };
		Name = $"{voice.DisplayName} (Windows)";
		CacheKey = voice.Id;
	}

	public static WindowsTtsEngine ForLanguage(string language) => new(
		SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Language.StartsWith(language, StringComparison.OrdinalIgnoreCase))
		?? throw new UserException("ErrorNoWindowsVoice", language));

	public static WindowsTtsEngine ForVoice(string id) => new(
		SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Id == id)
		?? throw new UserException("ErrorWindowsVoiceGone"));

	public string Name { get; }
	public string CacheKey { get; }

	public async Task<SpeechAudio> SynthesizeAsync(string text, double speed)
	{
		await _gate.WaitAsync().ConfigureAwait(false);
		try
		{
			_synthesizer.Options.SpeakingRate = Math.Clamp(speed, 0.5, 6);
			using var stream = await _synthesizer.SynthesizeTextToStreamAsync(text).AsTask().ConfigureAwait(false);
			using var reader = new WaveFileReader(stream.AsStreamForRead());
			var provider = reader.ToSampleProvider().ToMono();
			var samples = new List<short>();
			var buffer = new float[4096];
			for (int read; (read = provider.Read(buffer.AsSpan())) > 0;)
				for (var i = 0; i < read; i++) samples.Add((short)(Math.Clamp(buffer[i], -1f, 1f) * short.MaxValue));
			return new SpeechAudio([.. samples], reader.WaveFormat.SampleRate);
		}
		finally
		{
			_gate.Release();
		}
	}

	public void Dispose() => _synthesizer.Dispose();
}
