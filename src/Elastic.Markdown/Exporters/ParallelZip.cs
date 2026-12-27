// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Elastic.Markdown.Exporters;

/// <summary>One file for an archive: the name it has inside and how to read its bytes.</summary>
internal readonly record struct ZipSource(string EntryName, Func<byte[]> Read);

/// <summary>
/// Writes a zip archive whose entries are deflated on all cores at once. <see cref="ZipArchive"/> compresses them one
/// after the other, which is most of the time of an archive of tens of thousands of small files. The entries come out
/// in the order given, deflated at the optimal level, so a reader sees what <see cref="ZipArchive"/> would write.
/// </summary>
internal static class ParallelZip
{
	/// <summary>Beyond this many entries or bytes the archive needs the zip64 records, which this writer does not write.</summary>
	public const int MaxEntries = 0xFFFE;

	private const int BatchSize = 256;
	private const long MaxArchiveBytes = 0xFFFF_0000L;
	private const ushort Utf8Flag = 0x0800;
	private const ushort DeflateMethod = 8;
	private const ushort StoredMethod = 0;

	private sealed record Entry(
		byte[] Name,
		ushort Flags,
		ushort Method,
		uint Crc,
		byte[] Data,
		int Length,
		int UncompressedSize,
		uint Offset
	);

	/// <summary>Whether <see cref="WriteAsync"/> can write this many entries.</summary>
	public static bool Fits(int entryCount) => entryCount <= MaxEntries;

	public static async Task WriteAsync(Stream output, IReadOnlyList<ZipSource> sources, Cancel ctx)
	{
		if (!Fits(sources.Count))
			throw new ArgumentOutOfRangeException(nameof(sources), "Too many entries for an archive without zip64 records.");

		var (time, date) = DosTimestamp(DateTime.Now);
		var written = new List<Entry>(sources.Count);
		long position = 0;

		for (var start = 0; start < sources.Count; start += BatchSize)
		{
			var count = Math.Min(BatchSize, sources.Count - start);
			var batch = new Entry[count];
			_ = Parallel.For(0, count, new ParallelOptions { CancellationToken = ctx }, i => batch[i] = Compress(sources[start + i]));

			foreach (var compressed in batch)
			{
				var entry = compressed with { Offset = checked((uint)position) };
				var header = LocalHeader(entry, time, date);
				await output.WriteAsync(header, ctx).ConfigureAwait(false);
				await output.WriteAsync(entry.Data.AsMemory(0, entry.Length), ctx).ConfigureAwait(false);
				position += header.Length + entry.Length;
				if (position > MaxArchiveBytes)
					throw new InvalidOperationException("The archive is too large for one without zip64 records.");
				written.Add(entry);
			}
		}

		var directory = new MemoryStream();
		foreach (var entry in written)
			directory.Write(CentralHeader(entry, time, date));
		var directoryStart = checked((uint)position);
		await output.WriteAsync(directory.GetBuffer().AsMemory(0, (int)directory.Length), ctx).ConfigureAwait(false);
		await output.WriteAsync(EndRecord(written.Count, (uint)directory.Length, directoryStart), ctx).ConfigureAwait(false);
	}

	private static Entry Compress(ZipSource source)
	{
		var name = Encoding.UTF8.GetBytes(source.EntryName);
		var flags = name.Any(static b => b > 0x7F) ? Utf8Flag : (ushort)0;
		var bytes = source.Read();
		var crc = Crc32.Compute(bytes);
		if (bytes.Length == 0)
			return new Entry(name, flags, StoredMethod, crc, bytes, 0, 0, 0);

		using var compressed = new MemoryStream((bytes.Length / 2) + 64);
		using (var deflate = new DeflateStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
			deflate.Write(bytes);
		return new Entry(name, flags, DeflateMethod, crc, compressed.GetBuffer(), (int)compressed.Length, bytes.Length, 0);
	}

	private static byte[] LocalHeader(Entry entry, ushort time, ushort date)
	{
		var header = new byte[30 + entry.Name.Length];
		BinaryPrimitives.WriteUInt32LittleEndian(header, 0x04034b50);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), 20);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), entry.Flags);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), entry.Method);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10), time);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), date);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(14), entry.Crc);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(18), (uint)entry.Length);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(22), (uint)entry.UncompressedSize);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(26), (ushort)entry.Name.Length);
		entry.Name.CopyTo(header.AsSpan(30));
		return header;
	}

	private static byte[] CentralHeader(Entry entry, ushort time, ushort date)
	{
		var header = new byte[46 + entry.Name.Length];
		BinaryPrimitives.WriteUInt32LittleEndian(header, 0x02014b50);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), 20);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), 20);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), entry.Flags);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10), entry.Method);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), time);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(14), date);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), entry.Crc);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), (uint)entry.Length);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), (uint)entry.UncompressedSize);
		BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(28), (ushort)entry.Name.Length);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(42), entry.Offset);
		entry.Name.CopyTo(header.AsSpan(46));
		return header;
	}

	private static byte[] EndRecord(int entries, uint directorySize, uint directoryStart)
	{
		var record = new byte[22];
		BinaryPrimitives.WriteUInt32LittleEndian(record, 0x06054b50);
		BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(8), (ushort)entries);
		BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(10), (ushort)entries);
		BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(12), directorySize);
		BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(16), directoryStart);
		return record;
	}

	private static (ushort Time, ushort Date) DosTimestamp(DateTime now)
	{
		var year = Math.Clamp(now.Year, 1980, 2107);
		var date = (ushort)(((year - 1980) << 9) | (now.Month << 5) | now.Day);
		var time = (ushort)((now.Hour << 11) | (now.Minute << 5) | (now.Second / 2));
		return (time, date);
	}
}

/// <summary>The CRC-32 the zip format stores for each entry.</summary>
internal static class Crc32
{
	private static readonly uint[] Table = BuildTable();

	public static uint Compute(ReadOnlySpan<byte> data)
	{
		var crc = 0xFFFFFFFFu;
		foreach (var b in data)
			crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
		return ~crc;
	}

	private static uint[] BuildTable()
	{
		var table = new uint[256];
		for (uint n = 0; n < 256; n++)
		{
			var c = n;
			for (var k = 0; k < 8; k++)
				c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
			table[n] = c;
		}
		return table;
	}
}
