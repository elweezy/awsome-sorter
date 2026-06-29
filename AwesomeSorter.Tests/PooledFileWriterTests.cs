using System.Text;
using AwesomeSorter.Core;
using FluentAssertions;

namespace AwesomeSorter.Tests;

public sealed class PooledFileWriterTests
{
    [Fact]
    public async Task WriteLineAsync_flushes_boundaries_and_writes_oversized_lines_exactly()
    {
        string path = Path.Combine(Path.GetTempPath(), $"awesome-writer-{Guid.NewGuid():N}.txt");
        try
        {
            await using (PooledFileWriter writer = new(path, FileMode.CreateNew, bufferSize: 8))
            {
                await writer.WriteLineAsync("1234567"u8.ToArray(), CancellationToken.None);
                await writer.WriteLineAsync(ReadOnlyMemory<byte>.Empty, CancellationToken.None);
                await writer.WriteLineAsync("123456789"u8.ToArray(), CancellationToken.None);
                await writer.WriteLineAsync("x"u8.ToArray(), CancellationToken.None);
            }

            string content = await File.ReadAllTextAsync(path, Encoding.UTF8);
            content.Should().Be("1234567\n\n123456789\nx\n");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
