using System.Text;

namespace AwesomeSorter.Core;

public sealed record TestFileGeneratorOptions(long TargetBytes, int UniqueStringCount = 10_000, int? Seed = null);

public sealed class TestFileGenerator
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly string[] Words =
    [
        "alpha", "bravo", "charlie", "delta", "echo", "foxtrot", "golf", "hotel",
        "india", "juliet", "kilo", "lima", "mike", "november", "oscar", "papa",
        "quebec", "romeo", "sierra", "tango", "uniform", "victor", "whiskey", "xray",
        "yankee", "zulu"
    ];

    public async Task GenerateAsync(string outputPath, TestFileGeneratorOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        if (options.TargetBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Target size must be non-negative.");
        }

        if (options.UniqueStringCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Unique string count must be positive.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);

        Random random = options.Seed is { } seed ? new Random(seed) : new Random();
        string[] strings = Enumerable.Range(0, options.UniqueStringCount)
            .Select(index => CreateStringPart(random, index))
            .ToArray();

        await using FileStream stream = new(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1024 * 1024, useAsync: true);
        await using StreamWriter writer = new(stream, Utf8NoBom, bufferSize: 1024 * 1024);

        long written = 0;
        while (written < options.TargetBytes)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string line = $"{random.NextInt64(0, long.MaxValue)}. {strings[random.Next(strings.Length)]}";
            await writer.WriteLineAsync(line.AsMemory(), cancellationToken);
            written += Utf8NoBom.GetByteCount(line) + Environment.NewLine.Length;
        }
    }

    private static string CreateStringPart(Random random, int index)
    {
        int wordCount = random.Next(2, 8);
        string[] words = new string[wordCount + 1];
        for (int i = 0; i < wordCount; i++)
        {
            words[i] = Words[random.Next(Words.Length)];
        }

        words[^1] = index.ToString("D8");
        return string.Join(' ', words);
    }
}
