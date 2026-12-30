namespace VocalPlayer.Audio;

public enum Speaker { FrontLeft, FrontRight, Center, Lfe, BackLeft, BackRight, BackCenter, SideLeft, SideRight }

/// <summary>Channel orders and downmixing. The LibVLC orders were measured, see .docs/ARCHITECTURE.md.</summary>
public static class ChannelLayout
{
	private const float Minus3Db = 0.7071f;

	/// <summary>
	/// The channel count to request from LibVLC. For 3 or 4 channels its callback output assumes 2.1 or
	/// quadraphonic and silently loses a center channel, so those are requested as 5.1.
	/// </summary>
	public static int Requested(int sourceChannels) => sourceChannels is 3 or 4 ? 6 : Math.Min(sourceChannels, 8);

	/// <param name="wavePcm">LibVLC passes uncompressed PCM through in WAVE order instead of its own order.</param>
	public static Speaker[] FromLibVlc(int channels, bool wavePcm) => (channels, wavePcm) switch
	{
		(1, _) => [Speaker.Center],
		(5, false) => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.BackLeft, Speaker.BackRight, Speaker.Center],
		(6, false) => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.BackLeft, Speaker.BackRight, Speaker.Center, Speaker.Lfe],
		(7, false) => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.SideLeft, Speaker.SideRight, Speaker.BackCenter, Speaker.Center, Speaker.Lfe],
		(8, false) => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.SideLeft, Speaker.SideRight, Speaker.BackLeft, Speaker.BackRight, Speaker.Center, Speaker.Lfe],
		(5, true) => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.Center, Speaker.BackLeft, Speaker.BackRight],
		(6, true) => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.Center, Speaker.Lfe, Speaker.BackLeft, Speaker.BackRight],
		(7, true) => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.Center, Speaker.Lfe, Speaker.BackCenter, Speaker.SideLeft, Speaker.SideRight],
		(8, true) => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.Center, Speaker.Lfe, Speaker.BackLeft, Speaker.BackRight, Speaker.SideLeft, Speaker.SideRight],
		_ => [Speaker.FrontLeft, Speaker.FrontRight],
	};

	/// <summary>Output is stereo, or 5.1 in WAVE order: FL FR FC LFE BL BR.</summary>
	/// <returns>Gains indexed [source * outputChannels + output].</returns>
	public static float[] Matrix(Speaker[] source, int outputChannels)
	{
		var matrix = new float[source.Length * outputChannels];
		for (var i = 0; i < source.Length; i++)
		{
			void Route(int output, float gain) => matrix[i * outputChannels + output] = gain;
			var surround = outputChannels == 6;
			switch (source[i])
			{
				case Speaker.FrontLeft: Route(0, 1); break;
				case Speaker.FrontRight: Route(1, 1); break;
				case Speaker.Center when surround && source.Length > 1: Route(2, 1); break;
				case Speaker.Center:
					// Mono plays at full level from both sides.
					Route(0, source.Length == 1 ? 1 : Minus3Db);
					Route(1, source.Length == 1 ? 1 : Minus3Db);
					break;
				case Speaker.Lfe: if (surround) Route(3, 1); break;
				case Speaker.BackLeft or Speaker.SideLeft: Route(surround ? 4 : 0, surround ? 1 : Minus3Db); break;
				case Speaker.BackRight or Speaker.SideRight: Route(surround ? 5 : 1, surround ? 1 : Minus3Db); break;
				case Speaker.BackCenter:
					Route(surround ? 4 : 0, surround ? Minus3Db : 0.5f);
					Route(surround ? 5 : 1, surround ? Minus3Db : 0.5f);
					break;
			}
		}
		return matrix;
	}
}
