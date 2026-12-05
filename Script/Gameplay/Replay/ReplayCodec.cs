using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

/// <summary>
/// Compressed .qrf replays. The file starts with the usual "#Key: value" text header (readable, and enough for the
/// leaderboard), then a "#Data: qz1" line, then the inputs as a raw deflate stream (zlib wbits -15 in Python).
/// Files without the "#Data" line are the old all-text replays and are read the old way.
///
/// Deflate payload (all numbers are LEB128 varints; "zz" = zigzag for signed values):
///   version (1), flags (bit 0: Taiko / Tap! exact float times), event count N,
///   N tags:   zz(code) * 2 + hasPos
///   N times:  Mania: zz(Time - previous Time)
///             cursor sample (-3): zz(Time - previous cursor sample's Time)
///             else: zz(float bits of T - previous such event's bits)  (exact, positive floats sort like their bits)
///   positions of the non-cursor events that have one: zz(X bits - previous X bits), same for Y
///   cursor samples: X and Y in tenths (what the text format kept), each as zz(delta - previous delta)
/// Columns are kept apart because deflate packs each kind of number much better on its own.
/// Mirrored by Chikara's ppv2calc.py (decode_replay).
/// </summary>
public static class ReplayCodec
{
	public const string DataLine = "#Data: qz1";
	private const int Version = 1;
	private static readonly byte[] DataMarker = Encoding.ASCII.GetBytes(DataLine + "\n");

	/// <summary>Header text (each line ending in '\n') + the compressed inputs, as one .qrf file.</summary>
	public static byte[] Encode(string header, List<ReplayLegend> events, bool precise)
	{
		var tags = new MemoryStream();
		var times = new MemoryStream(events.Count * 2);
		var pos = new MemoryStream();
		var cursor = new MemoryStream();
		long prevTime = 0, prevBits = 0, prevCursorTime = 0, prevX = 0, prevY = 0;
		long cx = 0, cy = 0, cdx = 0, cdy = 0;
		foreach (var e in events)
		{
			if (!precise)
			{
				Write(tags, Zig(e.NoteTap) * 2);
				Write(times, Zig(e.Time - prevTime));
				prevTime = e.Time;
				continue;
			}
			if (e.NoteTap == Replay.CursorSample)
			{
				Write(tags, Zig(e.NoteTap) * 2 + 1);
				long t = (long)Math.Floor(e.T);
				Write(times, Zig(t - prevCursorTime));
				prevCursorTime = t;
				long x = Tenths(e.X), y = Tenths(e.Y);
				long dx = x - cx, dy = y - cy;
				Write(cursor, Zig(dx - cdx));
				Write(cursor, Zig(dy - cdy));
				(cx, cy, cdx, cdy) = (x, y, dx, dy);
				continue;
			}
			Write(tags, Zig(e.NoteTap) * 2 + (e.HasPos ? 1UL : 0UL));
			long bits = BitConverter.SingleToInt32Bits(e.T);
			Write(times, Zig(bits - prevBits));
			prevBits = bits;
			if (e.HasPos)
			{
				long bx = BitConverter.SingleToInt32Bits(e.X), by = BitConverter.SingleToInt32Bits(e.Y);
				Write(pos, Zig(bx - prevX));
				Write(pos, Zig(by - prevY));
				(prevX, prevY) = (bx, by);
			}
		}

		var file = new MemoryStream();
		var head = Encoding.UTF8.GetBytes(header);
		file.Write(head);
		file.Write(DataMarker);
		using (var z = new DeflateStream(file, CompressionLevel.SmallestSize, leaveOpen: true))
		{
			var top = new MemoryStream();
			Write(top, Version);
			Write(top, precise ? 1UL : 0UL);
			Write(top, (ulong)events.Count);
			top.WriteTo(z);
			tags.WriteTo(z);
			times.WriteTo(z);
			pos.WriteTo(z);
			cursor.WriteTo(z);
		}
		return file.ToArray();
	}

	/// <summary>
	/// Where the compressed inputs start (just past the "#Data" line), or -1 for an old text replay.
	/// <paramref name="headerEnd"/> is where the "#" header ends (for a text replay: the first input line).
	/// </summary>
	public static int FindData(byte[] file, out int headerEnd)
	{
		int p = file.Length >= 3 && file[0] == 0xEF && file[1] == 0xBB && file[2] == 0xBF ? 3 : 0; // UTF-8 BOM
		while (p < file.Length && file[p] == (byte)'#')
		{
			int nl = Array.IndexOf(file, (byte)'\n', p);
			int end = nl < 0 ? file.Length : nl;
			int len = end - p;
			if (len > 0 && file[end - 1] == '\r') len--;
			if (len == DataLine.Length && file.AsSpan(p, len).SequenceEqual(DataMarker.AsSpan(0, len)))
			{
				headerEnd = p;
				return nl < 0 ? file.Length : nl + 1;
			}
			if (nl < 0) { p = file.Length; break; }
			p = nl + 1;
		}
		headerEnd = p;
		return -1;
	}

	/// <summary>Reads the inputs straight out of the deflate stream (no text in between).</summary>
	public static List<ReplayLegend> Decode(byte[] file, int dataStart, out bool precise)
	{
		using var z = new DeflateStream(new MemoryStream(file, dataStart, file.Length - dataStart, writable: false), CompressionMode.Decompress);
		using var s = new BufferedStream(z, 1 << 16);
		ulong version = Read(s);
		if (version != Version) throw new InvalidDataException($"Unknown replay data version {version} (made by a newer Qlute?)");
		precise = (Read(s) & 1) != 0;
		ulong count = Read(s);
		if (count > 50_000_000) throw new InvalidDataException("Replay data is damaged (input count).");
		int n = (int)count;

		var codes = new int[n];
		var hasPos = new bool[n];
		for (int i = 0; i < n; i++)
		{
			ulong tag = Read(s);
			codes[i] = (int)Unzig(tag >> 1);
			hasPos[i] = (tag & 1) != 0;
		}
		var events = new List<ReplayLegend>(n);
		long prevTime = 0, prevBits = 0, prevCursorTime = 0;
		for (int i = 0; i < n; i++)
		{
			long d = Unzig(Read(s));
			if (!precise)
			{
				prevTime += d;
				events.Add(new ReplayLegend { Time = (int)prevTime, NoteTap = codes[i] });
			}
			else if (codes[i] == Replay.CursorSample)
			{
				prevCursorTime += d;
				events.Add(new ReplayLegend { Time = (int)prevCursorTime, NoteTap = codes[i], T = prevCursorTime, HasPos = true });
			}
			else
			{
				prevBits += d;
				float t = BitConverter.Int32BitsToSingle((int)prevBits);
				events.Add(new ReplayLegend { Time = (int)Math.Floor(t), NoteTap = codes[i], T = t });
			}
		}
		if (precise)
		{
			long px = 0, py = 0;
			for (int i = 0; i < n; i++)
			{
				if (!hasPos[i] || codes[i] == Replay.CursorSample) continue;
				px += Unzig(Read(s));
				py += Unzig(Read(s));
				var e = events[i];
				e.X = BitConverter.Int32BitsToSingle((int)px);
				e.Y = BitConverter.Int32BitsToSingle((int)py);
				e.HasPos = true;
			}
			long cx = 0, cy = 0, cdx = 0, cdy = 0;
			for (int i = 0; i < n; i++)
			{
				if (codes[i] != Replay.CursorSample) continue;
				cdx += Unzig(Read(s)); cdy += Unzig(Read(s));
				cx += cdx; cy += cdy;
				// Same floats as parsing the text format's "146.2": both are the nearest float to tenths / 10.
				events[i].X = cx / 10f;
				events[i].Y = cy / 10f;
			}
		}
		return events;
	}

	private static long Tenths(float v) => (long)Math.Round((double)v * 10, MidpointRounding.AwayFromZero);
	private static ulong Zig(long v) => (ulong)((v << 1) ^ (v >> 63));
	private static long Unzig(ulong v) => (long)(v >> 1) ^ -(long)(v & 1);

	private static void Write(Stream s, ulong v)
	{
		while (v >= 0x80) { s.WriteByte((byte)(v | 0x80)); v >>= 7; }
		s.WriteByte((byte)v);
	}
	private static void Write(Stream s, int v) => Write(s, (ulong)v);

	private static ulong Read(Stream s)
	{
		ulong v = 0;
		for (int shift = 0; shift < 64; shift += 7)
		{
			int b = s.ReadByte();
			if (b < 0) throw new EndOfStreamException("Replay data is cut short.");
			v |= (ulong)(b & 0x7F) << shift;
			if (b < 0x80) return v;
		}
		throw new InvalidDataException("Replay data is damaged (varint).");
	}
}
