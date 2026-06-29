using AwesomeSorter.Core;
using FluentAssertions;

namespace AwesomeSorter.Tests;

public sealed class TestFileGeneratorTests
{
    [Fact]
    public async Task GenerateAsync_creates_file_at_or_above_target_size_with_repeated_strings()
    {
        string path = Path.Combine(Path.GetTempPath(), $"awesome-sorter-generator-{Guid.NewGuid():N}.txt");
        try
        {
            TestFileGenerator generator = new();

            await generator.GenerateAsync(path, new TestFileGeneratorOptions(TargetBytes: 4096, UniqueStringCount: 3, Seed: 123));

            FileInfo file = new(path);
            file.Length.Should().BeGreaterThanOrEqualTo(4096);

            string[] stringParts = File.ReadLines(path)
                .Select(line => new RecordParser().Parse(line).StringPart)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            stringParts.Should().HaveCountLessThanOrEqualTo(3);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
