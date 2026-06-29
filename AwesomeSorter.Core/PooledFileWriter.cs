using System.Buffers;

namespace AwesomeSorter.Core;

internal sealed class PooledFileWriter : IAsyncDisposable
{
    private readonly FileStream _stream;
    private readonly byte[] _buffer;
    private int _length;
    private bool _disposed;

    public PooledFileWriter(string path, FileMode mode, int bufferSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferSize);
        _buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
        _stream = new FileStream(path, new FileStreamOptions
        {
            Access = FileAccess.Write,
            BufferSize = 1,
            Mode = mode,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
            Share = FileShare.None
        });
    }

    public async ValueTask WriteLineAsync(ReadOnlyMemory<byte> line, CancellationToken cancellationToken)
    {
        int required = checked(line.Length + 1);
        if (required > _buffer.Length)
        {
            await FlushAsync(cancellationToken);
            await _stream.WriteAsync(line, cancellationToken);
            await _stream.WriteAsync("\n"u8.ToArray(), cancellationToken);
            return;
        }

        if (_length + required > _buffer.Length)
        {
            await FlushAsync(cancellationToken);
        }

        line.Span.CopyTo(_buffer.AsSpan(_length));
        _length += line.Length;
        _buffer[_length++] = (byte)'\n';
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await FlushAsync(CancellationToken.None);
            await _stream.DisposeAsync();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(_buffer);
            _disposed = true;
        }
    }

    private async ValueTask FlushAsync(CancellationToken cancellationToken)
    {
        if (_length == 0)
        {
            return;
        }

        await _stream.WriteAsync(_buffer.AsMemory(0, _length), cancellationToken);
        _length = 0;
    }
}
