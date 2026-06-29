using AwesomeSorter.Core;
using FluentAssertions;

namespace AwesomeSorter.Tests;

public sealed class ExternalSorterTests
{
    [Fact]
    public async Task SortAsync_sorts_file_using_multiple_chunks()
    {
        string root = Path.Combine(Path.GetTempPath(), $"awesome-sorter-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string input = Path.Combine(root, "input.txt");
        string output = Path.Combine(root, "output.txt");
        string temp = Path.Combine(root, "chunks");

        await File.WriteAllLinesAsync(input,
        [
            "415. Apple",
            "30432. Something something something",
            "1. Apple",
            "32. Cherry is the best",
            "2. Banana is yellow",
            "Plain",
            "11. Banana is yellow",
            "Apple"
        ]);

        try
        {
            ExternalSorter sorter = new();

            await sorter.SortAsync(input, output, new ExternalSorterOptions(temp, MaxChunkBytes: 32));

            File.ReadAllLines(output).Should().Equal(
                "Apple",
                "1. Apple",
                "415. Apple",
                "2. Banana is yellow",
                "11. Banana is yellow",
                "32. Cherry is the best",
                "Plain",
                "30432. Something something something");

            Directory.Exists(temp).Should().BeTrue();
            Directory.GetFileSystemEntries(temp).Should().BeEmpty();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task SortAsync_reports_one_summary_after_sort_completes()
    {
        string root = Path.Combine(Path.GetTempPath(), $"awesome-sorter-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string input = Path.Combine(root, "input.txt");
        string output = Path.Combine(root, "output.txt");
        RecordingReporter reporter = new();

        await File.WriteAllLinesAsync(input,
        [
            "5. Zebra",
            "4. Yak",
            "3. Xray",
            "2. Whiskey",
            "1. Victor"
        ]);

        try
        {
            ExternalSorter sorter = new();

            await sorter.SortAsync(input, output, new ExternalSorterOptions(Path.Combine(root, "chunks"), MaxChunkBytes: 16, Reporter: reporter));

            reporter.Result.Should().NotBeNull();
            reporter.Result!.Chunks.Should().HaveCountGreaterThan(1);
            reporter.Result.Chunks.Should().OnlyContain(chunk => chunk.LineCount > 0);
            reporter.Result.Chunks.Should().OnlyContain(chunk => chunk.ByteCount > 0);
            reporter.Result.Chunks.Select(chunk => chunk.ChunkIndex).Should().BeInAscendingOrder();
            reporter.Result.ChunkCount.Should().Be(reporter.Result.Chunks.Count);
            reporter.Result.LineCount.Should().Be(5);
            reporter.Result.TotalElapsed.Should().BeGreaterThan(TimeSpan.Zero);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SortAsync_sorts_chunk_correctly_when_parallel_sort_workers_are_enabled()
    {
        string root = Path.Combine(Path.GetTempPath(), $"awesome-sorter-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string input = Path.Combine(root, "input.txt");
        string output = Path.Combine(root, "output.txt");
        RecordingReporter reporter = new();

        await File.WriteAllLinesAsync(input,
        [
            "9. Same",
            "3. Same",
            "7. Alpha",
            "1. Same",
            "2. Beta",
            "1. Alpha",
            "5. Beta",
            "4. Same"
        ]);

        try
        {
            ExternalSorter sorter = new();

            await sorter.SortAsync(
                input,
                output,
                new ExternalSorterOptions(Path.Combine(root, "chunks"), MaxChunkBytes: 1024, Reporter: reporter, SortWorkerCount: 2));

            File.ReadAllLines(output).Should().Equal(
                "1. Alpha",
                "7. Alpha",
                "2. Beta",
                "5. Beta",
                "1. Same",
                "3. Same",
                "4. Same",
                "9. Same");
            reporter.Result.Should().NotBeNull();
            reporter.Result!.Chunks.Should().ContainSingle();
            reporter.Result.Chunks[0].SortWorkerCount.Should().Be(2);
            reporter.Result.Merge.PassCount.Should().Be(0);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SortAsync_handles_crlf_and_lines_larger_than_small_chunks()
    {
        string root = Path.Combine(Path.GetTempPath(), $"awesome-sorter-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string input = Path.Combine(root, "input.txt");
        string output = Path.Combine(root, "output.txt");
        string longValue = new('x', 8193);
        await File.WriteAllTextAsync(input, $"2. {longValue}\r\n1. Alpha\r\n1. {longValue}");

        try
        {
            ExternalSorter sorter = new();
            await sorter.SortAsync(input, output, new ExternalSorterOptions(Path.Combine(root, "chunks"), MaxChunkBytes: 64));

            (await File.ReadAllTextAsync(output)).Should().Be($"1. Alpha\n1. {longValue}\n2. {longValue}\n");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SortAsync_uses_grouped_merge_when_chunk_count_exceeds_max_files_per_merge()
    {
        string root = Path.Combine(Path.GetTempPath(), $"awesome-sorter-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string input = Path.Combine(root, "input.txt");
        string output = Path.Combine(root, "output.txt");
        RecordingReporter reporter = new();

        await File.WriteAllLinesAsync(input,
        [
            "10. K",
            "9. I",
            "8. H",
            "7. G",
            "6. F",
            "5. E",
            "4. D",
            "3. C",
            "2. B",
            "1. A"
        ]);

        try
        {
            ExternalSorter sorter = new();

            await sorter.SortAsync(
                input,
                output,
                new ExternalSorterOptions(
                    Path.Combine(root, "chunks"),
                    MaxChunkBytes: 8,
                    Reporter: reporter,
                    SortWorkerCount: 2,
                    MaxFilesPerMerge: 3));

            File.ReadAllLines(output).Should().Equal(
                "1. A",
                "2. B",
                "3. C",
                "4. D",
                "5. E",
                "6. F",
                "7. G",
                "8. H",
                "9. I",
                "10. K");
            reporter.Result.Should().NotBeNull();
            reporter.Result!.ChunkCount.Should().BeGreaterThan(3);
            reporter.Result.Merge.PassCount.Should().BeGreaterThan(1);
            reporter.Result.Merge.MaxFilesPerMerge.Should().Be(3);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SortAsync_refuses_to_overwrite_output_unless_enabled()
    {
        string root = Path.Combine(Path.GetTempPath(), $"awesome-sorter-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string input = Path.Combine(root, "input.txt");
        string output = Path.Combine(root, "output.txt");

        await File.WriteAllTextAsync(input, "1. B");
        await File.WriteAllTextAsync(output, "existing");

        try
        {
            ExternalSorter sorter = new();

            Func<Task> act = () => sorter.SortAsync(input, output, new ExternalSorterOptions(Path.Combine(root, "chunks")));

            await act.Should().ThrowAsync<IOException>();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SortAsync_treats_overflowing_numeric_prefix_as_plain_text()
    {
        string root = Path.Combine(Path.GetTempPath(), $"awesome-sorter-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string input = Path.Combine(root, "input.txt");
        string output = Path.Combine(root, "output.txt");
        await File.WriteAllLinesAsync(input, ["18446744073709551616. Apple", "1. Zebra"]);

        try
        {
            await new ExternalSorter().SortAsync(
                input,
                output,
                new ExternalSorterOptions(Path.Combine(root, "chunks"), MaxChunkBytes: 16));

            File.ReadAllLines(output).Should().Equal("18446744073709551616. Apple", "1. Zebra");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class RecordingReporter : IExternalSortReporter
    {
        public ExternalSortResult? Result { get; private set; }

        public void SortCompleted(ExternalSortResult result) => Result = result;
    }
}
