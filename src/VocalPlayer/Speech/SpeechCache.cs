using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NAudio.Wave;

namespace VocalPlayer.Speech;

/// <summary>
/// Generated speech on disk, one WAV file per utterance. The name is a hash of everything that affects the sound, so
/// changed text, voice or speed simply misses. The least recently used files go first when the limit is reached.
/// </summary>
public sealed class SpeechCache(string directory, long limitBytes)
{
	/// <summary>Increase when the way speech is prepared changes.</summary>
	private const int Version = 1;
	private readonly Lock _lock = new();
	private long _size = -1;
	private long _limit = limitBytes;

	public long LimitBytes
	{
		get => Interlocked.Read(ref _limit);
		set
		{
			Interlocked.Exchange(ref _limit, value);
			lock (_lock) Trim();
		}
	}

	public long SizeBytes
	{
		get { lock (_lock) return Measure(); }
	}

	public SpeechAudio? Find(string voice, string text, double speed)
	{
		var path = PathOf(voice, text, speed);
		try
		{
			if (!File.Exists(path)) return null;
			SpeechAudio audio;
			using (var reader = new WaveFileReader(path))
			{
				var bytes = new byte[reader.Length];
				reader.ReadExactly(bytes);
				audio = new SpeechAudio(MemoryMarshal.Cast<byte, short>(bytes).ToArray(), reader.WaveFormat.SampleRate);
			}
			File.SetLastWriteTimeUtc(path, DateTime.UtcNow); // marks it as recently used
			return audio;
		}
		catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
		{
			TryDelete(path); // damaged: generate it again
			return null;
		}
	}

	/// <summary>Failing to store is not an error; the speech is generated again next time.</summary>
	public void Store(string voice, string text, double speed, SpeechAudio audio)
	{
		var path = PathOf(voice, text, speed);
		var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
		try
		{
			lock (_lock)
			{
				Measure();
				Directory.CreateDirectory(Path.GetDirectoryName(path)!);
				using (var writer = new WaveFileWriter(temporary, new WaveFormat(audio.SampleRate, 16, 1)))
					writer.Write(MemoryMarshal.AsBytes(audio.Samples.AsSpan()));
				if (File.Exists(path)) _size -= new FileInfo(path).Length;
				File.Move(temporary, path, overwrite: true);
				_size += new FileInfo(path).Length;
				Trim();
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			TryDelete(temporary);
		}
	}

	public void Clear()
	{
		lock (_lock)
		{
			foreach (var file in Files()) TryDelete(file.FullName);
			_size = -1;
		}
	}

	private long Measure()
	{
		if (_size < 0) _size = Files().Sum(f => f.Length);
		return _size;
	}

	/// <summary>Removes a little more than necessary so that it does not run for every new file.</summary>
	private void Trim()
	{
		var limit = LimitBytes;
		if (Measure() <= limit) return;
		foreach (var file in Files().OrderBy(f => f.LastWriteTimeUtc))
		{
			if (_size <= limit * 9 / 10) return;
			var length = file.Length;
			if (TryDelete(file.FullName)) _size -= length;
		}
	}

	/// <summary>Only files this class writes, in case the folder ever contains something else.</summary>
	private IEnumerable<FileInfo> Files()
	{
		var folder = new DirectoryInfo(directory);
		return folder.Exists ? folder.EnumerateFiles("*", SearchOption.AllDirectories).Where(f => f.Extension is ".wav" or ".tmp").ToList() : [];
	}

	private static bool TryDelete(string path)
	{
		try
		{
			File.Delete(path);
			return true;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	private string PathOf(string voice, string text, double speed)
	{
		var identity = FormattableString.Invariant($"{Version}\n{voice}\n{speed:F3}\n{text}");
		var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
		return Path.Combine(directory, hash[..2], hash + ".wav");
	}
}

public sealed class CachedTtsEngine(ITtsEngine engine, SpeechCache cache) : ITtsEngine
{
	public string Name => engine.Name;
	public string CacheKey => engine.CacheKey;

	public async Task<SpeechAudio> SynthesizeAsync(string text, double speed)
	{
		if (cache.Find(CacheKey, text, speed) is { } cached) return cached;
		var audio = await engine.SynthesizeAsync(text, speed).ConfigureAwait(false);
		cache.Store(CacheKey, text, speed, audio);
		return audio;
	}

	public void Dispose() => engine.Dispose();
}
