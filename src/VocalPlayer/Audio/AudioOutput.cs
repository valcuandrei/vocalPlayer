using NAudio.CoreAudioApi;
using NAudio.Wave;
using VocalPlayer.Localization;

namespace VocalPlayer.Audio;

/// <summary>Shared-mode WASAPI output that follows the default device and recovers when the device fails.</summary>
public sealed class AudioOutput : IDisposable
{
	private const int LatencyMilliseconds = 60;
	private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

	private readonly CancellationTokenSource _stop = new();
	private readonly Task _loop;
	private volatile WasapiPlayer? _player;
	private CountingProvider? _source;

	public AudioOutput(Func<ISampleProvider> createSource) => _loop = Task.Run(() => RunAsync(createSource));

	/// <summary>Null while audio works.</summary>
	public LocalizedText? Error { get; private set; }

	/// <summary>5.1 when Windows is configured for at least that, otherwise stereo.</summary>
	public static int DetectChannels()
	{
		try
		{
			using var enumerator = new MMDeviceEnumerator();
			using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
			using var client = device.CreateAudioClient();
			return client.MixFormat.Channels >= 6 ? 6 : 2;
		}
		catch (Exception)
		{
			return 2; // no device yet; stereo works on all of them
		}
	}

	/// <summary>Microseconds until a sample handed over now is heard.</summary>
	public double PendingMicroseconds
	{
		get
		{
			const double nominal = LatencyMilliseconds * 1000.0;
			if (_player is not { } player || _source is not { } source) return nominal;
			var format = source.WaveFormat;
			var pending = (source.BytesRead - player.GetPosition()) * 1_000_000.0 / format.AverageBytesPerSecond;
			return pending is >= 0 and < 1_000_000 ? pending : nominal;
		}
	}

	private async Task RunAsync(Func<ISampleProvider> createSource)
	{
		while (!_stop.IsCancellationRequested)
		{
			var stopped = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
			WasapiPlayer? player = null;
			try
			{
				player = await new WasapiPlayerBuilder()
					.WithDefaultDeviceStreamRouting()
					.WithLatency(LatencyMilliseconds)
					.WithMmcssThreadPriority("Audio")
					.BuildAsync().ConfigureAwait(false);
				player.PlaybackStopped += (_, e) => stopped.TrySetResult(e.Exception);
				_source = new CountingProvider(createSource());
				player.Init(_source);
				_player = player;
				player.Play();
				Error = null;
				var failure = await stopped.Task.WaitAsync(_stop.Token).ConfigureAwait(false);
				Error = failure is null ? new LocalizedText("ErrorSoundStopped") : Errors.Describe(failure);
			}
			catch (OperationCanceledException)
			{
				// Disposing.
			}
			catch (Exception e)
			{
				Error = Errors.Describe(e);
			}
			finally
			{
				_player = null;
				if (player is not null) await player.DisposeAsync().ConfigureAwait(false);
			}

			try
			{
				await Task.Delay(RetryDelay, _stop.Token).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				return;
			}
		}
	}

	public void Dispose()
	{
		_stop.Cancel();
		_loop.Wait(TimeSpan.FromSeconds(2));
	}

	private sealed class CountingProvider(ISampleProvider source) : IWaveProvider
	{
		private long _bytesRead;
		public long BytesRead => Interlocked.Read(ref _bytesRead);
		public WaveFormat WaveFormat => source.WaveFormat;

		public int Read(Span<byte> buffer)
		{
			var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer);
			var bytes = source.Read(samples) * sizeof(float);
			Interlocked.Add(ref _bytesRead, bytes);
			return bytes;
		}
	}
}
