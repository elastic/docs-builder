// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.ApiExplorer.Infrastructure;

namespace Elastic.ApiExplorer.Tests.Infrastructure;

public class CoalescingWriteStreamTests
{
	private sealed class CountingStream : Stream
	{
		private readonly MemoryStream _bytes = new();

		public List<int> Writes { get; } = [];

		public byte[] ToArray() => _bytes.ToArray();

		public override bool CanRead => false;
		public override bool CanSeek => false;
		public override bool CanWrite => true;
		public override long Length => _bytes.Length;
		public override long Position { get => _bytes.Position; set => throw new NotSupportedException(); }

		public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

		public override void Write(ReadOnlySpan<byte> buffer)
		{
			Writes.Add(buffer.Length);
			_bytes.Write(buffer);
		}

		public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
		{
			Write(buffer.Span);
			return ValueTask.CompletedTask;
		}

		public override void Flush() { }
		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
	}

	private static byte[] Pattern(int length) => [.. Enumerable.Range(0, length).Select(i => (byte)(i % 251))];

	[Test]
	public async Task WriteAsync_SmallPieces_ReachTheInnerStreamInFewWrites()
	{
		var inner = new CountingStream();
		var data = Pattern(100_000);
		await using (var stream = new CoalescingWriteStream(inner, 32 * 1024))
		{
			for (var offset = 0; offset < data.Length; offset += 4096)
				await stream.WriteAsync(data.AsMemory(offset, Math.Min(4096, data.Length - offset)));
		}

		_ = inner.ToArray().Should().Equal(data);
		_ = inner.Writes.Count.Should().BeLessThanOrEqualTo(5);
	}

	[Test]
	public async Task WriteAsync_PieceLargerThanTheBuffer_KeepsTheOrderOfTheBytes()
	{
		var inner = new CountingStream();
		var first = Pattern(1000);
		var big = Pattern(70_000);
		var last = Pattern(10);
		await using (var stream = new CoalescingWriteStream(inner, 32 * 1024))
		{
			await stream.WriteAsync(first);
			await stream.WriteAsync(big);
			await stream.WriteAsync(last);
		}

		_ = inner.ToArray().Should().Equal([.. first, .. big, .. last]);
	}

	[Test]
	public void Write_SmallPieces_AreGatheredAndFlushedOnDispose()
	{
		var inner = new CountingStream();
		var data = Pattern(10_000);
		using (var stream = new CoalescingWriteStream(inner, 32 * 1024))
		{
			for (var offset = 0; offset < data.Length; offset += 100)
				stream.Write(data, offset, 100);
			_ = inner.Writes.Should().BeEmpty();
		}

		_ = inner.ToArray().Should().Equal(data);
		_ = inner.Writes.Should().ContainSingle();
	}

	[Test]
	public async Task DisposeAsync_WithNothingWritten_WritesNothing()
	{
		var inner = new CountingStream();
		await using (new CoalescingWriteStream(inner))
		{ }

		_ = inner.Writes.Should().BeEmpty();
	}
}
