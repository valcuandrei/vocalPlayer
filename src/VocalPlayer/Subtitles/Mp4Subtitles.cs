using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace VocalPlayer.Subtitles;

/// <summary>The small part of MP4 needed for 3GPP timed text ("mov_text") and WebVTT tracks.</summary>
internal sealed class Mp4Subtitles : ISubtitleContainer
{
	private readonly Stream _stream;
	private readonly List<ContainerTrack> _tracks = [];
	private readonly List<Box> _trackBoxes = [];
	private readonly uint _movieScale = 1;

	private readonly record struct Box(string Type, long Start, long End);

	public Mp4Subtitles(Stream stream)
	{
		_stream = stream;
		foreach (var movie in Boxes(0, stream.Length).Where(b => b.Type == "moov"))
		{
			if (Find(movie, "mvhd") is { } header) _movieScale = Math.Max(1, ReadTimescale(header));
			foreach (var track in Boxes(movie).Where(b => b.Type == "trak"))
			{
				if (Find(track, "mdia", "hdlr") is not { } handler) continue;
				if (ReadText(handler.Start + 8, 4) is not ("sbtl" or "subt" or "text" or "subp" or "clcp")) continue;
				var codec = Find(track, "mdia", "minf", "stbl", "stsd") is { } description ? ReadText(description.Start + 12, 4) : "";
				_tracks.Add(new ContainerTrack(_trackBoxes.Count, codec switch { "tx3g" => SubtitleFormat.Srt, "wvtt" => SubtitleFormat.WebVtt, _ => null }));
				_trackBoxes.Add(track);
			}
		}
	}

	public IReadOnlyList<ContainerTrack> Tracks => _tracks;

	public IEnumerable<RawCue> Read(ContainerTrack track, CancellationToken cancellation)
	{
		var box = _trackBoxes[track.Number];
		if (Find(box, "mdia", "mdhd") is not { } mediaHeader || Find(box, "mdia", "minf", "stbl") is not { } table) yield break;
		var scale = Math.Max(1, ReadTimescale(mediaHeader));
		var offset = ReadStartOffset(box, scale);
		var sizes = ReadSizes(table);
		var positions = ReadPositions(table, sizes);
		var durations = ReadTable(table, "stts", 2);

		long time = 0;
		var (run, used) = (0, 0u);
		for (var i = 0; i < sizes.Length && i < positions.Count; i++)
		{
			cancellation.ThrowIfCancellationRequested();
			while (run < durations.Length && used >= durations[run][0]) (run, used) = (run + 1, 0);
			long duration = run < durations.Length ? durations[run][1] : 0;
			used++;
			var text = sizes[i] is > 2 and < 1 << 20 ? ReadSample(positions[i], (int)sizes[i], track.Format == SubtitleFormat.WebVtt) : "";
			if (text.Length > 0) yield return new RawCue(TimeSpan.FromSeconds((double)time / scale) + offset, TimeSpan.FromSeconds((double)duration / scale), text);
			time += duration;
		}
	}

	private string ReadSample(long position, int size, bool webVtt)
	{
		if (webVtt)
		{
			var lines = new List<string>();
			foreach (var cue in Boxes(position, position + size).Where(b => b.Type == "vttc"))
				if (Find(cue, "payl") is { } payload) lines.Add(Encoding.UTF8.GetString(ReadBytes(payload.Start, (int)(payload.End - payload.Start))));
			return string.Join('\n', lines);
		}
		var data = ReadBytes(position, size);
		var length = Math.Min(BinaryPrimitives.ReadUInt16BigEndian(data), data.Length - 2);
		var text = data.AsSpan(2, length);
		return text.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) ? Encoding.BigEndianUnicode.GetString(text[2..]) : Encoding.UTF8.GetString(text);
	}

	/// <summary>Edit lists delay a track with an empty edit, or skip its beginning.</summary>
	private TimeSpan ReadStartOffset(Box track, uint scale)
	{
		if (Find(track, "edts", "elst") is not { } list) return TimeSpan.Zero;
		var wide = ReadBytes(list.Start, 1)[0] == 1;
		var count = ReadUInt32(list.Start + 4);
		var result = TimeSpan.Zero;
		for (var i = 0; i < Math.Min(count, 16); i++)
		{
			var entry = list.Start + 8 + i * (wide ? 20 : 12);
			var duration = wide ? ReadInt64(entry) : ReadUInt32(entry);
			var mediaTime = wide ? ReadInt64(entry + 8) : (int)ReadUInt32(entry + 4);
			if (mediaTime >= 0) return result - TimeSpan.FromSeconds((double)mediaTime / scale);
			result += TimeSpan.FromSeconds((double)duration / _movieScale);
		}
		return result;
	}

	private uint[] ReadSizes(Box table)
	{
		if (Find(table, "stsz") is not { } box) return [];
		var common = ReadUInt32(box.Start + 4);
		var count = (int)Math.Min(ReadUInt32(box.Start + 8), 1_000_000);
		if (common != 0) return [.. Enumerable.Repeat(common, count)];
		var data = ReadBytes(box.Start + 12, count * 4);
		return [.. Enumerable.Range(0, count).Select(i => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i * 4)))];
	}

	private List<long> ReadPositions(Box table, uint[] sizes)
	{
		var chunks = Find(table, "stco") is not null
			? ReadTable(table, "stco", 1).Select(r => (long)r[0]).ToArray()
			: [.. ReadTable(table, "co64", 2).Select(r => (long)r[0] << 32 | r[1])];
		var layout = ReadTable(table, "stsc", 3);
		var positions = new List<long>();
		var entry = 0;
		for (var chunk = 0; chunk < chunks.Length; chunk++)
		{
			while (entry + 1 < layout.Length && layout[entry + 1][0] <= chunk + 1) entry++;
			var position = chunks[chunk];
			for (var i = 0; entry < layout.Length && i < layout[entry][1] && positions.Count < sizes.Length; i++)
			{
				var size = sizes[positions.Count];
				positions.Add(position);
				position += size;
			}
		}
		return positions;
	}

	private uint[][] ReadTable(Box table, string type, int columns)
	{
		if (Find(table, type) is not { } box) return [];
		var count = (int)Math.Min(ReadUInt32(box.Start + 4), (box.End - box.Start - 8) / (columns * 4));
		var data = ReadBytes(box.Start + 8, count * columns * 4);
		return [.. Enumerable.Range(0, count).Select(row => Enumerable.Range(0, columns).Select(c => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan((row * columns + c) * 4))).ToArray())];
	}

	private uint ReadTimescale(Box header) => ReadUInt32(header.Start + (ReadBytes(header.Start, 1)[0] == 1 ? 20 : 12));

	private Box? Find(Box parent, params string[] path)
	{
		foreach (var type in path)
		{
			var child = Boxes(parent).Where(b => b.Type == type).Cast<Box?>().FirstOrDefault();
			if (child is null) return null;
			parent = child.Value;
		}
		return parent;
	}

	private IEnumerable<Box> Boxes(Box parent) => Boxes(parent.Start, parent.End);

	private IEnumerable<Box> Boxes(long start, long end)
	{
		while (start + 8 <= end)
		{
			long size = ReadUInt32(start);
			var type = ReadText(start + 4, 4);
			var header = 8;
			if (size == 1) (size, header) = (ReadInt64(start + 8), 16);
			else if (size == 0) size = end - start;
			if (size < header || start + size > end) yield break;
			yield return new Box(type, start + header, start + size);
			start += size;
		}
	}

	private string ReadText(long position, int length) => Encoding.Latin1.GetString(ReadBytes(position, length));
	private uint ReadUInt32(long position) => BinaryPrimitives.ReadUInt32BigEndian(ReadBytes(position, 4));
	private long ReadInt64(long position) => BinaryPrimitives.ReadInt64BigEndian(ReadBytes(position, 8));

	private byte[] ReadBytes(long position, int count)
	{
		_stream.Position = position;
		var data = new byte[count];
		_stream.ReadExactly(data);
		return data;
	}
}
