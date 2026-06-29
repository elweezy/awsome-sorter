namespace AwesomeSorter.Core;

public interface IExternalSortReporter
{
    void SortCompleted(ExternalSortResult result);
}

public sealed record ExternalSortResult(
    IReadOnlyList<ChunkSortResult> Chunks,
    MergeResult Merge,
    TimeSpan TotalElapsed,
    string InputPath,
    string OutputPath)
{
    public int ChunkCount => Chunks.Count;

    public long LineCount => Merge.LineCount;

    public long ByteCount => Merge.ByteCount;

    public TimeSpan ReadParseElapsed => TimeSpan.FromTicks(Chunks.Sum(chunk => chunk.ReadParseElapsed.Ticks));

    public TimeSpan SortElapsed => TimeSpan.FromTicks(Chunks.Sum(chunk => chunk.SortElapsed.Ticks));

    public TimeSpan WriteElapsed => TimeSpan.FromTicks(Chunks.Sum(chunk => chunk.WriteElapsed.Ticks));

    public double MegabytesPerSecond => ByteCount <= 0 || TotalElapsed.TotalSeconds <= 0
        ? 0
        : ByteCount / 1024d / 1024d / TotalElapsed.TotalSeconds;

    public double AverageChunkMegabytesPerSecond => Chunks.Count == 0
        ? 0
        : Chunks.Average(chunk => chunk.MegabytesPerSecond);
}

public sealed record ChunkSortResult(
    int ChunkIndex,
    long LineCount,
    long ByteCount,
    TimeSpan ReadParseElapsed,
    TimeSpan SortElapsed,
    TimeSpan WriteElapsed,
    string ChunkPath,
    int SortWorkerCount)
{
    public TimeSpan TotalElapsed => ReadParseElapsed + SortElapsed + WriteElapsed;

    public double MegabytesPerSecond => ByteCount <= 0 || TotalElapsed.TotalSeconds <= 0
        ? 0
        : ByteCount / 1024d / 1024d / TotalElapsed.TotalSeconds;
}

public sealed record MergeResult(
    long LineCount,
    long ByteCount,
    TimeSpan Elapsed,
    int PassCount,
    int MaxFilesPerMerge);
