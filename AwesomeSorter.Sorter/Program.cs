using AwesomeSorter.Core;
using System.Globalization;

if (args.Length == 1 && args[0] is "--help" or "-h")
{
    PrintUsage();
    return 0;
}

if (args.Length < 2)
{
    PrintUsage();
    return 2;
}

try
{
    string inputPath = args[0];
    string outputPath = args[1];
    string? tempDirectory = null;
    long maxChunkBytes = ExternalSorterDefaults.MaxChunkBytes;
    int sortWorkerCount = 0;
    int maxFilesPerMerge = ExternalSorterDefaults.MaxFilesPerMerge;
    bool overwrite = false;
    bool quiet = false;

    for (int i = 2; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--temp-dir":
                tempDirectory = RequireValue(args, ref i, "--temp-dir");
                break;
            case "--chunk-bytes":
                maxChunkBytes = ParseSize(RequireValue(args, ref i, args[i]));
                break;
            case "--sort-workers":
                sortWorkerCount = int.Parse(RequireValue(args, ref i, "--sort-workers"), CultureInfo.InvariantCulture);
                break;
            case "--max-files-per-merge":
                maxFilesPerMerge = int.Parse(RequireValue(args, ref i, "--max-files-per-merge"), CultureInfo.InvariantCulture);
                break;
            case "--overwrite":
                overwrite = true;
                break;
            case "--quiet":
                quiet = true;
                break;
            case "--help":
            case "-h":
                PrintUsage();
                return 0;
            default:
                throw new ArgumentException($"Unknown argument: {args[i]}");
        }
    }

    ExternalSorter sorter = new();
    await sorter.SortAsync(
        inputPath,
        outputPath,
        new ExternalSorterOptions(tempDirectory, maxChunkBytes, overwrite, quiet ? null : new ConsoleSortReporter(), sortWorkerCount, maxFilesPerMerge),
        ConsoleCancel.Token);

    return 0;
}
catch (Exception ex) when (ex is not OperationCanceledException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static string RequireValue(string[] args, ref int index, string option)
{
    if (index + 1 >= args.Length)
    {
        throw new ArgumentException($"{option} requires a value.");
    }

    index++;
    return args[index];
}

static long ParseSize(string value)
{
    string trimmed = value.Trim();
    long multiplier = 1;
    if (trimmed.EndsWith("kb", StringComparison.OrdinalIgnoreCase))
    {
        multiplier = 1024;
        trimmed = trimmed[..^2];
    }
    else if (trimmed.EndsWith("mb", StringComparison.OrdinalIgnoreCase))
    {
        multiplier = 1024 * 1024;
        trimmed = trimmed[..^2];
    }
    else if (trimmed.EndsWith("gb", StringComparison.OrdinalIgnoreCase))
    {
        multiplier = 1024L * 1024 * 1024;
        trimmed = trimmed[..^2];
    }

    return long.Parse(trimmed) * multiplier;
}

static void PrintUsage()
{
    Console.Error.WriteLine("Usage: AwesomeSorter.Sorter <input-file> <output-file> [--temp-dir DIR] [--chunk-bytes N|kb|mb|gb] [--sort-workers N] [--max-files-per-merge N] [--overwrite] [--quiet] [--help|-h]");
}

internal sealed class ConsoleSortReporter : IExternalSortReporter
{
    public void SortCompleted(ExternalSortResult result)
    {
        ChunkSortResult? slowestChunk = result.Chunks.OrderByDescending(chunk => chunk.TotalElapsed).FirstOrDefault();

        Console.Error.WriteLine(string.Format(
            CultureInfo.InvariantCulture,
            "completed input={0} output={1} lines={2} bytes={3} chunks={4} merge_passes={5} max_files_per_merge={6} total_ms={7:F1} read_parse_ms={8:F1} sort_ms={9:F1} write_ms={10:F1} merge_ms={11:F1} mbps={12:F2} avg_chunk_mbps={13:F2}",
            result.InputPath,
            result.OutputPath,
            result.LineCount,
            result.ByteCount,
            result.ChunkCount,
            result.Merge.PassCount,
            result.Merge.MaxFilesPerMerge,
            result.TotalElapsed.TotalMilliseconds,
            result.ReadParseElapsed.TotalMilliseconds,
            result.SortElapsed.TotalMilliseconds,
            result.WriteElapsed.TotalMilliseconds,
            result.Merge.Elapsed.TotalMilliseconds,
            result.MegabytesPerSecond,
            result.AverageChunkMegabytesPerSecond));

        if (slowestChunk is not null)
        {
            Console.Error.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "slowest_chunk={0} lines={1} bytes={2} sort_workers={3} total_ms={4:F1} read_parse_ms={5:F1} sort_ms={6:F1} write_ms={7:F1} mbps={8:F2}",
                slowestChunk.ChunkIndex,
                slowestChunk.LineCount,
                slowestChunk.ByteCount,
                slowestChunk.SortWorkerCount,
                slowestChunk.TotalElapsed.TotalMilliseconds,
                slowestChunk.ReadParseElapsed.TotalMilliseconds,
                slowestChunk.SortElapsed.TotalMilliseconds,
                slowestChunk.WriteElapsed.TotalMilliseconds,
                slowestChunk.MegabytesPerSecond));
        }
    }
}

internal static class ConsoleCancel
{
    private static readonly CancellationTokenSource Source = new();

    static ConsoleCancel()
    {
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Source.Cancel();
        };
    }

    public static CancellationToken Token => Source.Token;
}
