using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using VocalPlayer.Localization;

namespace VocalPlayer.Speech;

/// <summary>
/// Piper neural TTS in a separate worker process, which keeps its GPL code out of this process and
/// means a TTS crash cannot take playback down. The model stays loaded between requests.
/// </summary>
public sealed class PiperEngine : ITtsEngine
{
	private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

	private readonly string _python;
	private readonly string _model;
	private readonly SemaphoreSlim _gate = new(1, 1);
	private Process? _process;
	private string _lastError = "";
	private volatile bool _disposed;

	public PiperEngine(string runtimeDirectory, string voiceDirectory, string voice, string name)
	{
		_python = Path.Combine(runtimeDirectory, "python", "python.exe");
		_model = Path.Combine(voiceDirectory, voice + ".onnx");
		Name = name;
		// Voices keep their name when they are retrained, so the file is part of the identity.
		var file = new FileInfo(_model);
		CacheKey = file.Exists ? $"piper:{voice}:{file.Length}:{file.LastWriteTimeUtc.Ticks}" : $"piper:{voice}";
	}

	/// <summary>Bundled next to the application when distributed, otherwise installed by scripts/get-tts.ps1.</summary>
	public static string DefaultRuntimeDirectory
	{
		get
		{
			var bundled = Path.Combine(AppContext.BaseDirectory, "tts");
			return Directory.Exists(bundled)
				? bundled
				: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VocalPlayer", "tts");
		}
	}

	public string Name { get; }
	public string CacheKey { get; }
	public bool IsInstalled => File.Exists(_python) && File.Exists(_model);

	public async Task<SpeechAudio> SynthesizeAsync(string text, double speed)
	{
		await _gate.WaitAsync().ConfigureAwait(false);
		try
		{
			// One retry, because the worker may have died since the previous request.
			for (var attempt = 1; ; attempt++)
			{
				ObjectDisposedException.ThrowIf(_disposed, this);
				try
				{
					return await RequestAsync(text, speed).ConfigureAwait(false);
				}
				catch (Exception e) when (e is IOException or OperationCanceledException or JsonException)
				{
					StopWorker();
					if (attempt == 2) throw new UserException(new LocalizedText("ErrorPiperStopped"), new IOException(_lastError, e));
				}
			}
		}
		finally
		{
			_gate.Release();
		}
	}

	private async Task<SpeechAudio> RequestAsync(string text, double speed)
	{
		var process = _process ??= StartWorker();
		using var timeout = new CancellationTokenSource(RequestTimeout);

		// The default JSON encoder escapes everything outside ASCII, so no code page is involved.
		var request = JsonSerializer.Serialize(new { text, length_scale = 1 / speed });
		await process.StandardInput.BaseStream.WriteAsync(Encoding.ASCII.GetBytes(request + "\n"), timeout.Token).ConfigureAwait(false);
		await process.StandardInput.BaseStream.FlushAsync(timeout.Token).ConfigureAwait(false);

		var output = process.StandardOutput.BaseStream;
		var line = new List<byte>();
		var single = new byte[1];
		while (true)
		{
			await output.ReadExactlyAsync(single, timeout.Token).ConfigureAwait(false);
			if (single[0] == '\n') break;
			line.Add(single[0]);
		}

		using var header = JsonDocument.Parse(line.ToArray());
		if (header.RootElement.TryGetProperty("error", out var error)) throw new UserException("ErrorPiperFailed", error.GetString()?.Split(':')[0]); // the Python error type

		var pcm = new byte[header.RootElement.GetProperty("bytes").GetInt32()];
		await output.ReadExactlyAsync(pcm, timeout.Token).ConfigureAwait(false);
		return new SpeechAudio(MemoryMarshal.Cast<byte, short>(pcm).ToArray(), header.RootElement.GetProperty("rate").GetInt32());
	}

	private Process StartWorker()
	{
		if (!IsInstalled) throw new UserException("ErrorPiperMissing");
		var info = new ProcessStartInfo(_python)
		{
			ArgumentList = { "-B", Path.Combine(AppContext.BaseDirectory, "Speech", "piper_worker.py"), _model },
			CreateNoWindow = true, // -B above: Python must not write its cache into the application folder
			UseShellExecute = false,
			RedirectStandardInput = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
		};
		var process = Process.Start(info) ?? throw new UserException("ErrorPiperStart");
		process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) _lastError = e.Data; };
		process.BeginErrorReadLine();
		try
		{
			process.PriorityClass = ProcessPriorityClass.BelowNormal; // video decoding comes first
		}
		catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
		{
			// Already exited; the request that follows reports it.
		}
		return process;
	}

	private void StopWorker()
	{
		var process = Interlocked.Exchange(ref _process, null);
		if (process is null) return;
		try
		{
			process.Kill();
			process.WaitForExit(2000); // so that the voice's files can be removed
		}
		catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
		{
			// Already gone.
		}
		process.Dispose();
	}

	public void Dispose()
	{
		_disposed = true;
		StopWorker();
		// A request may just be starting its worker; stop that one too once the request ends.
		_gate.WaitAsync().ContinueWith(_ => StopWorker(), TaskScheduler.Default);
	}
}
