// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Compression;
using System.Text;
using AwesomeAssertions;
using Elastic.Markdown.Exporters;

namespace Elastic.Markdown.Tests.Exporters;

public class ParallelZipTests
{
	private static ZipSource Source(string name, byte[] bytes) => new(name, () => bytes);

	private static async Task<MemoryStream> WriteAsync(IReadOnlyList<ZipSource> sources)
	{
		var stream = new MemoryStream();
		await ParallelZip.WriteAsync(stream, sources, TestContext.Current!.Execution.CancellationToken);
		stream.Position = 0;
		return stream;
	}

	[Test]
	public async Task WriteAsync_ManyEntries_ReadsBackInOrderWithTheSameBytes()
	{
		var random = new Random(7);
		var sources = Enumerable
			.Range(0, 700)
			.Select(i =>
			{
				var bytes = i % 3 == 0
					? Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat($"# Page {i}\n\nSome text, repeated.\n", 20 + i)))
					: random.GetBytes(500 + i);
				return Source($"guide/section-{i / 50}/page-{i}.md", bytes);
			})
			.ToArray();

		await using var stream = await WriteAsync(sources);
		using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

		archive.Entries.Select(e => e.FullName).Should().Equal(sources.Select(s => s.EntryName));
		for (var i = 0; i < sources.Length; i++)
		{
			await using var entry = archive.Entries[i].Open();
			using var copy = new MemoryStream();
			await entry.CopyToAsync(copy);
			copy.ToArray().Should().Equal(sources[i].Read());
		}
	}

	[Test]
	public async Task WriteAsync_EmptyFileAndNonAsciiName_RoundTrip()
	{
		var sources = new[] { Source("llms.txt", []), Source("héllo/wörld.md", "# Grüße\n"u8.ToArray()) };

		await using var stream = await WriteAsync(sources);
		using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

		archive.Entries.Select(e => e.FullName).Should().Equal("llms.txt", "héllo/wörld.md");
		archive.Entries[0].Length.Should().Be(0);
		using var reader = new StreamReader(archive.Entries[1].Open());
		(await reader.ReadToEndAsync()).Should().Be("# Grüße\n");
	}

	[Test]
	public void Fits_MoreEntriesThanTheFormatCountsWithoutZip64_IsFalse()
	{
		ParallelZip.Fits(ParallelZip.MaxEntries).Should().BeTrue();
		ParallelZip.Fits(ParallelZip.MaxEntries + 1).Should().BeFalse();
	}

	[Test]
	public void Compute_KnownInput_IsTheStandardCrc32() => Crc32.Compute("123456789"u8).Should().Be(0xCBF43926u);
}

internal static class RandomExtensions
{
	public static byte[] GetBytes(this Random random, int length)
	{
		var bytes = new byte[length];
		random.NextBytes(bytes);
		return bytes;
	}
}
