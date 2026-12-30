using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using VocalPlayer.Data;
using VocalPlayer.Localization;
using VocalPlayer.Subtitles;
using Windows.Media.SpeechSynthesis;

namespace VocalPlayer.Speech;

/// <summary>A downloadable voice. Every entry has a license that permits redistribution along its whole training chain.</summary>
public sealed record CatalogVoice(string Key, string License, string Source, string Path, long Size, string Model, string Config, string Card)
{
	/// <summary>Two letters.</summary>
	public string Language => Key[..2];
	/// <summary>Language and country, "ro_RO".</summary>
	public string Locale => Key.Split('-')[0];
}

/// <param name="Id">"piper:{key}" or "windows:{id}".</param>
/// <param name="Language">Two letters.</param>
/// <param name="Quality">Null for the usual quality.</param>
public sealed record Voice(string Id, string Name, string Language, string? Quality = null, bool IsNeural = true)
{
	/// <summary>Contains no words that need translating, except for the quality.</summary>
	public string ShortName => Quality is null ? Name : $"{Name}, {Localizer.Text("Quality_" + Quality)}";

	/// <summary>What screen readers say for a list item.</summary>
	public override string ToString() => IsNeural
		? Localizer.Text("VoiceNeural", $"{Localizer.Capitalize(Languages.DisplayName(Language) ?? Language)} - {ShortName}")
		: $"{Name} (Windows)";
}

/// <summary>Finds, downloads and removes voices, and creates the engine for one.</summary>
public sealed class Voices(AppPaths paths, SpeechCache cache)
{
	private const string PiperPrefix = "piper:";
	private const string WindowsPrefix = "windows:";
	private const string PreferredVoice = PiperPrefix + "ro_RO-mihai-medium";

	private sealed record CatalogFile(string Revision, CatalogVoice[] Voices);

	private static readonly CatalogFile CatalogData = LoadCatalog();
	private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

	public static IReadOnlyList<CatalogVoice> Catalog => CatalogData.Voices;

	/// <summary>Voices that can be used now: neural first, then Windows.</summary>
	public IReadOnlyList<Voice> Installed()
	{
		var neural = new[] { paths.Voices, Path.Combine(PiperEngine.DefaultRuntimeDirectory, "voices") }
			.Where(Directory.Exists)
			.SelectMany(Directory.EnumerateDirectories)
			.Where(d => IsComplete(d, Path.GetFileName(d)))
			.Select(d => Path.GetFileName(d))
			.Distinct()
			.Select(key => Neural(key));
		var windows = SpeechSynthesizer.AllVoices.Select(v => new Voice(WindowsPrefix + v.Id, $"{v.DisplayName} - {v.Language}", v.Language[..2].ToLowerInvariant(), IsNeural: false));
		return [.. neural.OrderBy(v => v.ToString()), .. windows.OrderBy(v => v.Name)];
	}

	/// <summary>The requested voice when it is still there, otherwise the best available one.</summary>
	public Voice? Resolve(string? id)
	{
		var installed = Installed();
		return installed.FirstOrDefault(v => v.Id == id) ?? installed.FirstOrDefault(v => v.Id == PreferredVoice) ?? installed.FirstOrDefault();
	}

	public ITtsEngine CreateEngine(Voice voice)
	{
		if (voice.Id.StartsWith(WindowsPrefix, StringComparison.Ordinal)) return new CachedTtsEngine(WindowsTtsEngine.ForVoice(voice.Id[WindowsPrefix.Length..]), cache);
		var key = voice.Id[PiperPrefix.Length..];
		var piper = new PiperEngine(PiperEngine.DefaultRuntimeDirectory, FindDirectory(key), key, voice.Name);
		return new FallbackTtsEngine(new CachedTtsEngine(piper, cache), () => new CachedTtsEngine(WindowsTtsEngine.ForLanguage(voice.Language), cache));
	}

	public bool IsInstalled(CatalogVoice voice) => IsComplete(FindDirectory(voice.Key), voice.Key);

	/// <summary>Voices shipped with the application cannot be removed.</summary>
	public bool CanRemove(CatalogVoice voice) => IsComplete(Path.Combine(paths.Voices, voice.Key), voice.Key);

	/// <summary>Every file is verified, and the voice appears only once it is complete.</summary>
	public async Task DownloadAsync(CatalogVoice voice, IProgress<double> progress, CancellationToken cancellation)
	{
		var target = Path.Combine(paths.Voices, voice.Key);
		var staging = target + ".partial";
		if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
		Directory.CreateDirectory(staging);
		try
		{
			var source = $"https://huggingface.co/rhasspy/piper-voices/resolve/{CatalogData.Revision}/{Uri.EscapeDataString(voice.Path).Replace("%2F", "/")}/";
			await DownloadFileAsync(source + "MODEL_CARD", Path.Combine(staging, "MODEL_CARD"), voice.Card, null, cancellation);
			await DownloadFileAsync($"{source}{Uri.EscapeDataString(voice.Key)}.onnx.json", Path.Combine(staging, voice.Key + ".onnx.json"), voice.Config, null, cancellation);
			await DownloadFileAsync($"{source}{Uri.EscapeDataString(voice.Key)}.onnx", Path.Combine(staging, voice.Key + ".onnx"), voice.Model,
				bytes => progress.Report((double)bytes / voice.Size), cancellation);
			if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
			Directory.Move(staging, target);
		}
		finally
		{
			if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
		}
	}

	public void Remove(CatalogVoice voice)
	{
		if (CanRemove(voice)) Directory.Delete(Path.Combine(paths.Voices, voice.Key), recursive: true);
	}

	private static async Task DownloadFileAsync(string url, string path, string sha256, Action<long>? progress, CancellationToken cancellation)
	{
		using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellation);
		response.EnsureSuccessStatusCode();
		await using var input = await response.Content.ReadAsStreamAsync(cancellation);
		await using var output = File.Create(path);
		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		var buffer = new byte[1 << 16];
		long total = 0;
		while (true)
		{
			// A stalled connection must not leave the download hanging forever.
			using var stalled = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
			stalled.CancelAfter(TimeSpan.FromSeconds(30));
			int read;
			try
			{
				read = await input.ReadAsync(buffer, stalled.Token);
			}
			catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
			{
				throw new UserException("ErrorStalled");
			}
			if (read == 0) break;
			hash.AppendData(buffer, 0, read);
			await output.WriteAsync(buffer.AsMemory(0, read), cancellation);
			progress?.Invoke(total += read);
		}
		if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(sha256, StringComparison.OrdinalIgnoreCase))
			throw new UserException("ErrorDownload");
	}

	private string FindDirectory(string key)
	{
		var own = Path.Combine(paths.Voices, key);
		return IsComplete(own, key) ? own : Path.Combine(PiperEngine.DefaultRuntimeDirectory, "voices", key);
	}

	private static bool IsComplete(string directory, string key) =>
		File.Exists(Path.Combine(directory, key + ".onnx")) && File.Exists(Path.Combine(directory, key + ".onnx.json"));

	/// <summary>"ro_RO-mihai-high" becomes "Mihai" with a quality, which is left out when it is the usual one.</summary>
	public static Voice Neural(string key)
	{
		var parts = key.Split('-');
		var name = parts.ElementAtOrDefault(1) is { Length: > 0 } speaker ? speaker.Replace('_', ' ') : key;
		var quality = parts.ElementAtOrDefault(2) is "high" or "low" or "x_low" ? parts[2] : null;
		return new Voice(PiperPrefix + key, char.ToUpperInvariant(name[0]) + name[1..], key[..2], quality);
	}

	private static CatalogFile LoadCatalog()
	{
		using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("voices.json")!;
		return JsonSerializer.Deserialize<CatalogFile>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
	}
}
