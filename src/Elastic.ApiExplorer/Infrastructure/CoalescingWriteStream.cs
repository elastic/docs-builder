// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Buffers;

namespace Elastic.ApiExplorer.Infrastructure;

/// <summary>
/// A write-only stream that gathers the small writes of a page renderer into a few large ones, so a page costs a
/// handful of file system calls and not one per few kilobytes. The buffer comes from the shared pool.
/// </summary>
internal sealed class CoalescingWriteStream(Stream inner, int bufferSize = CoalescingWriteStream.DefaultBufferSize) : Stream
{
	public const int DefaultBufferSize = 1 << 18;

	private byte[]? _buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
	private int _count;

	public override bool CanRead => false;
	public override bool CanSeek => false;
	public override bool CanWrite => true;
	public override long Length => throw new NotSupportedException();
	public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

	public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

	public override void Write(ReadOnlySpan<byte> source)
	{
		var buffer = _buffer ?? throw new ObjectDisposedException(nameof(CoalescingWriteStream));
		if (source.Length >= buffer.Length)
		{
			FlushBuffer();
			inner.Write(source);
			return;
		}

		if (_count + source.Length > buffer.Length)
			FlushBuffer();
		source.CopyTo(buffer.AsSpan(_count));
		_count += source.Length;
	}

	public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
		WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

	public override async ValueTask WriteAsync(ReadOnlyMemory<byte> source, CancellationToken cancellationToken = default)
	{
		var buffer = _buffer ?? throw new ObjectDisposedException(nameof(CoalescingWriteStream));
		if (source.Length >= buffer.Length)
		{
			await FlushBufferAsync(cancellationToken).ConfigureAwait(false);
			await inner.WriteAsync(source, cancellationToken).ConfigureAwait(false);
			return;
		}

		if (_count + source.Length > buffer.Length)
			await FlushBufferAsync(cancellationToken).ConfigureAwait(false);
		source.Span.CopyTo(buffer.AsSpan(_count));
		_count += source.Length;
	}

	public override void Flush()
	{
		FlushBuffer();
		inner.Flush();
	}

	public override async Task FlushAsync(CancellationToken cancellationToken)
	{
		await FlushBufferAsync(cancellationToken).ConfigureAwait(false);
		await inner.FlushAsync(cancellationToken).ConfigureAwait(false);
	}

	private void FlushBuffer()
	{
		if (_buffer is null || _count == 0)
			return;
		inner.Write(_buffer, 0, _count);
		_count = 0;
	}

	private async ValueTask FlushBufferAsync(CancellationToken cancellationToken)
	{
		if (_buffer is null || _count == 0)
			return;
		var count = _count;
		_count = 0;
		await inner.WriteAsync(_buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
	}

	public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
	public override void SetLength(long value) => throw new NotSupportedException();

	protected override void Dispose(bool disposing)
	{
		if (disposing && _buffer is { } buffer)
		{
			try
			{
				inner.Write(buffer, 0, _count);
			}
			finally
			{
				_buffer = null;
				ArrayPool<byte>.Shared.Return(buffer);
				inner.Dispose();
			}
		}
		base.Dispose(disposing);
	}

	public override async ValueTask DisposeAsync()
	{
		if (_buffer is { } buffer)
		{
			try
			{
				await FlushBufferAsync(CancellationToken.None).ConfigureAwait(false);
			}
			finally
			{
				_buffer = null;
				ArrayPool<byte>.Shared.Return(buffer);
				await inner.DisposeAsync().ConfigureAwait(false);
			}
		}
		await base.DisposeAsync().ConfigureAwait(false);
	}
}
