using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace VocalPlayer.Subtitles;

/// <summary>
/// The small part of Matroska and WebM needed for text subtitles. Uses the file's index when it covers the track,
/// which most tools write, so that a large movie does not have to be scanned.
/// </summary>
internal sealed class MatroskaSubtitles : ISubtitleContainer
{
	private const uint Segment = 0x18538067, SeekHead = 0x114D9B74, Seek = 0x4DBB, SeekId = 0x53AB, SeekPosition = 0x53AC;
	private const uint Info = 0x1549A966, TimecodeScale = 0x2AD7B1;
	private const uint TrackList = 0x1654AE6B, TrackEntry = 0xAE, TrackNumber = 0xD7, TrackType = 0x83, CodecId = 0x86;
	private const uint Encodings = 0x6D80, Encoding1 = 0x6240, Compression = 0x5034, CompressionAlgorithm = 0x4254, CompressionSettings = 0x4255, Encryption = 0x5035;
	private const uint CueList = 0x1C53BB6B, CuePoint = 0xBB, CuePositions = 0xB7, CueTrack = 0xF7, CueCluster = 0xF1, CueRelative = 0xF0;
	private const uint Cluster = 0x1F43B675, Timecode = 0xE7, BlockGroup = 0xA0, Block = 0xA1, SimpleBlock = 0xA3, BlockDuration = 0x9B;
	private const long Unknown = -1;

	private readonly Stream _stream;
	private readonly long _segmentStart;
	private readonly long _segmentEnd;
	private readonly List<ContainerTrack> _tracks = [];
	private readonly Dictionary<int, (bool Zlib, byte[] Prefix)> _compression = [];
	private long _scale = 1_000_000;
	private long _firstCluster = Unknown;
	private long _cues = Unknown;

	private readonly record struct Element(uint Id, long Start, long End);

	public MatroskaSubtitles(Stream stream)
	{
		_stream = stream;
		_segmentEnd = stream.Length;
		while (Next(stream.Length) is { } element)
		{
			if (element.Id != Segment)
			{
				stream.Position = element.End;
				continue;
			}
			_segmentStart = element.Start;
			_segmentEnd = element.End;
			ReadHeaders();
			return;
		}
		throw new InvalidDataException("the file has no Matroska segment.");
	}

	public IReadOnlyList<ContainerTrack> Tracks => _tracks;

	public IEnumerable<RawCue> Read(ContainerTrack track, CancellationToken cancellation)
	{
		var index = ReadIndex(track.Number);
		if (index.Count > 0)
		{
			foreach (var group in index.GroupBy(i => i.Cluster))
			{
				cancellation.ThrowIfCancellationRequested();
				_stream.Position = _segmentStart + group.Key;
				if (Next(_segmentEnd) is not { Id: Cluster } cluster) continue;
				foreach (var cue in ReadCluster(cluster, track, group.Any(g => g.Relative < 0) ? null : [.. group.Select(g => g.Relative).Distinct()])) yield return cue;
			}
			yield break;
		}

		if (_firstCluster < 0) yield break;
		_stream.Position = _firstCluster;
		while (Next(_segmentEnd) is { } element)
		{
			cancellation.ThrowIfCancellationRequested();
			if (element.Id == Cluster)
			{
				foreach (var cue in ReadCluster(element, track, null)) yield return cue;
			}
			else
			{
				_stream.Position = element.End;
			}
		}
	}

	private void ReadHeaders()
	{
		long tracks = Unknown;
		while (Next(_segmentEnd) is { } element)
		{
			if (element.Id == Cluster)
			{
				_firstCluster = _stream.Position = Header(element);
				break;
			}
			switch (element.Id)
			{
				case SeekHead:
					foreach (var seek in Children(element).Where(c => c.Id == Seek))
					{
						uint id = 0;
						long position = Unknown;
						foreach (var part in Children(seek))
						{
							if (part.Id == SeekId) id = (uint)Unsigned(part);
							else if (part.Id == SeekPosition) position = Unsigned(part);
						}
						if (id == CueList) _cues = _segmentStart + position;
						if (id == TrackList) tracks = _segmentStart + position;
					}
					break;
				case Info:
					foreach (var part in Children(element).Where(c => c.Id == TimecodeScale)) _scale = Unsigned(part);
					break;
				case TrackList: ReadTracks(element); break;
				case CueList: _cues = Header(element); break;
			}
			_stream.Position = element.End;
		}

		if (_tracks.Count == 0 && tracks >= 0)
		{
			_stream.Position = tracks;
			if (Next(_segmentEnd) is { Id: TrackList } late) ReadTracks(late);
		}
	}

	private readonly Dictionary<long, long> _headers = [];
	private long Header(Element element) => _headers[element.Start];

	private void ReadTracks(Element list)
	{
		foreach (var entry in Children(list).Where(c => c.Id == TrackEntry))
		{
			int number = 0, type = 0;
			var codec = "";
			var readable = true;
			(bool, byte[])? compression = null;
			foreach (var part in Children(entry))
			{
				switch (part.Id)
				{
					case TrackNumber: number = (int)Unsigned(part); break;
					case TrackType: type = (int)Unsigned(part); break;
					case CodecId: codec = Encoding.ASCII.GetString(Bytes(part)).TrimEnd('\0'); break;
					case Encodings:
						foreach (var encoding in Children(part).Where(c => c.Id == Encoding1))
						{
							foreach (var kind in Children(encoding))
							{
								if (kind.Id == Encryption) readable = false;
								if (kind.Id != Compression) continue;
								long algorithm = 0;
								byte[] settings = [];
								foreach (var value in Children(kind))
								{
									if (value.Id == CompressionAlgorithm) algorithm = Unsigned(value);
									else if (value.Id == CompressionSettings) settings = Bytes(value);
								}
								readable &= algorithm is 0 or 3 && compression is null;
								compression = (algorithm == 0, settings);
							}
						}
						break;
				}
			}
			if (type != 0x11) continue;
			SubtitleFormat? format = codec switch
			{
				"S_TEXT/UTF8" or "S_TEXT/ASCII" => SubtitleFormat.Srt,
				"S_TEXT/ASS" or "S_TEXT/SSA" or "S_ASS" or "S_SSA" => SubtitleFormat.Ass,
				"S_TEXT/WEBVTT" or "D_WEBVTT/SUBTITLES" or "D_WEBVTT/CAPTIONS" => SubtitleFormat.WebVtt,
				_ => null,
			};
			if (compression is { } c) _compression[number] = c;
			_tracks.Add(new ContainerTrack(number, readable ? format : null));
		}
	}

	private List<(long Cluster, long Relative)> ReadIndex(int track)
	{
		var result = new List<(long, long)>();
		if (_cues < 0) return result;
		_stream.Position = _cues;
		if (Next(_segmentEnd) is not { Id: CueList } list) return result;
		foreach (var point in Children(list).Where(c => c.Id == CuePoint))
		{
			foreach (var positions in Children(point).Where(c => c.Id == CuePositions))
			{
				long number = 0, cluster = Unknown, relative = Unknown;
				foreach (var part in Children(positions))
				{
					if (part.Id == CueTrack) number = Unsigned(part);
					else if (part.Id == CueCluster) cluster = Unsigned(part);
					else if (part.Id == CueRelative) relative = Unsigned(part);
				}
				if (number == track && cluster >= 0) result.Add((cluster, relative));
			}
		}
		return result;
	}

	/// <param name="offsets">Where the wanted blocks are, or null to look at every block.</param>
	private IEnumerable<RawCue> ReadCluster(Element cluster, ContainerTrack track, long[]? offsets)
	{
		long time = 0;
		foreach (var element in Children(cluster))
		{
			if (element.Id == Timecode)
			{
				time = Unsigned(element);
				if (offsets is not null) break;
			}
			else if (offsets is null && ReadBlock(element, track, time) is { } cue)
			{
				yield return cue;
			}
		}

		foreach (var offset in offsets ?? [])
		{
			_stream.Position = cluster.Start + offset;
			if (Next(cluster.End) is { } element && ReadBlock(element, track, time) is { } cue) yield return cue;
		}
		_stream.Position = cluster.End;
	}

	private RawCue? ReadBlock(Element element, ContainerTrack track, long clusterTime)
	{
		var block = element;
		long duration = 0;
		if (element.Id == BlockGroup)
		{
			block = default;
			foreach (var part in Children(element))
			{
				if (part.Id == Block)
				{
					block = part;
					// Check the track before looking further: nearly all blocks are video and audio.
					_stream.Position = part.Start;
					if (VariableInt(keepMarker: false) != track.Number) return null;
				}
				else if (part.Id == BlockDuration) duration = Unsigned(part);
			}
		}
		if (block.Id is not (Block or SimpleBlock)) return null;

		_stream.Position = block.Start;
		if (VariableInt(keepMarker: false) != track.Number) return null;
		Span<byte> header = stackalloc byte[3];
		_stream.ReadExactly(header);
		var data = new byte[block.End - _stream.Position];
		_stream.ReadExactly(data);
		if (_compression.TryGetValue(track.Number, out var compression)) data = Decompress(data, compression.Zlib, compression.Prefix);

		var text = Encoding.UTF8.GetString(data).TrimEnd('\0');
		if (track.Format == SubtitleFormat.Ass)
		{
			// ReadOrder, Layer, Style, Name, MarginL, MarginR, MarginV, Effect, Text
			var fields = text.Split(',', 9);
			text = fields.Length == 9 ? fields[8] : "";
		}
		var start = clusterTime + BinaryPrimitives.ReadInt16BigEndian(header);
		return new RawCue(Time(start), Time(duration), text);
	}

	private TimeSpan Time(long units) => TimeSpan.FromTicks(units * _scale / 100);

	private static byte[] Decompress(byte[] data, bool zlib, byte[] prefix)
	{
		if (!zlib) return [.. prefix, .. data];
		using var output = new MemoryStream();
		using (var input = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress)) input.CopyTo(output);
		return output.ToArray();
	}

	private IEnumerable<Element> Children(Element parent)
	{
		_stream.Position = parent.Start;
		while (Next(parent.End) is { } child)
		{
			// Clusters of unknown size end where the next top-level element begins.
			if (parent.Id == Cluster && child.Id is Cluster or CueList)
			{
				_stream.Position = Header(child);
				yield break;
			}
			yield return child;
			_stream.Position = child.End;
		}
	}

	private Element? Next(long end)
	{
		var header = _stream.Position;
		if (header >= end) return null;
		var id = VariableInt(keepMarker: true);
		var size = VariableInt(keepMarker: false);
		if (id < 0 || size == long.MinValue) return null;
		var start = _stream.Position;
		if (id is Cluster or CueList or TrackList) _headers[start] = header;
		var elementEnd = size == Unknown ? end : Math.Min(start + size, end);
		return new Element((uint)id, start, elementEnd);
	}

	/// <returns><see cref="Unknown"/> for the reserved "unknown size" value, <see cref="long.MinValue"/> at the end of the file.</returns>
	private long VariableInt(bool keepMarker)
	{
		var first = _stream.ReadByte();
		if (first <= 0) return long.MinValue;
		var length = System.Numerics.BitOperations.LeadingZeroCount((uint)first) - 23;
		long value = keepMarker ? first : first & (0xFF >> length);
		var allOnes = !keepMarker && value == 0xFF >> length;
		for (var i = 1; i < length; i++)
		{
			var next = _stream.ReadByte();
			if (next < 0) return long.MinValue;
			value = value << 8 | (uint)next;
			allOnes &= next == 0xFF;
		}
		return allOnes ? Unknown : value;
	}

	private long Unsigned(Element element) => Bytes(element).Aggregate(0L, (value, b) => value << 8 | b);

	private byte[] Bytes(Element element)
	{
		if (element.End - element.Start > 1 << 20) throw new InvalidDataException("the file is damaged.");
		_stream.Position = element.Start;
		var data = new byte[element.End - element.Start];
		_stream.ReadExactly(data);
		return data;
	}
}
