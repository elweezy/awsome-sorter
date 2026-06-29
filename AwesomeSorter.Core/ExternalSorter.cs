using System.Buffers;
using System.Diagnostics;

namespace AwesomeSorter.Core;

public sealed record ExternalSorterOptions(
    string? TempDirectory = null,
    long MaxChunkBytes = ExternalSorterDefaults.MaxChunkBytes,
    bool OverwriteOutput = false,
    IExternalSortReporter? Reporter = null,
    int SortWorkerCount = 0,
    int MaxFilesPerMerge = ExternalSorterDefaults.MaxFilesPerMerge);

public static class ExternalSorterDefaults
{
    public const long MaxChunkBytes = 1024L * 1024 * 1024;

    public const int MaxFilesPerMerge = 64;

    public static int SortWorkerCount => Math.Max(1, Environment.ProcessorCount);
}

public sealed class ExternalSorter
{
    private const int StreamBufferSize = 4 * 1024 * 1024;
    private const int CancellationCheckInterval = 4096;

    public async Task SortAsync(string inputPath, string outputPath, ExternalSorterOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        if (!File.Exists(inputPath))
        {
            throw new FileNotFoundException("Input file does not exist.", inputPath);
        }

        if (File.Exists(outputPath) && !options.OverwriteOutput)
        {
            throw new IOException($"Output file already exists: {outputPath}");
        }

        if (options.MaxChunkBytes <= 0 || options.MaxChunkBytes > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Chunk size must be between 1 byte and 2 GB.");
        }

        if (options.SortWorkerCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Sort worker count cannot be negative.");
        }

        if (options.MaxFilesPerMerge < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Max files per merge must be at least 2.");
        }

        string tempParent = options.TempDirectory ?? Path.GetTempPath();
        string tempRoot = Path.Combine(tempParent, $"awesome-sorter-{Guid.NewGuid():N}");
        if (Directory.Exists(tempRoot))
        {
            Directory.Delete(tempRoot, recursive: true);
        }

        Directory.CreateDirectory(tempRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);

        Stopwatch totalTimer = Stopwatch.StartNew();
        try
        {
            int sortWorkerCount = NormalizeSortWorkerCount(options.SortWorkerCount);
            ChunkCreationResult chunks = await CreateSortedChunksAsync(inputPath, tempRoot, (int)options.MaxChunkBytes, sortWorkerCount, cancellationToken);
            MergeResult merge = await MergeAllChunksAsync(
                chunks.Paths,
                tempRoot,
                outputPath,
                options.OverwriteOutput,
                options.MaxFilesPerMerge,
                chunks.Results.Sum(chunk => chunk.LineCount),
                chunks.Results.Sum(chunk => chunk.ByteCount),
                cancellationToken);
            totalTimer.Stop();

            options.Reporter?.SortCompleted(new ExternalSortResult(chunks.Results, merge, totalTimer.Elapsed, inputPath, outputPath));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private async Task<ChunkCreationResult> CreateSortedChunksAsync(
        string inputPath,
        string tempRoot,
        int maxChunkBytes,
        int sortWorkerCount,
        CancellationToken cancellationToken)
    {
        List<string> chunkPaths = [];
        List<ChunkSortResult> chunkResults = [];
        ChunkBuffer chunk = new(Math.Min(maxChunkBytes + StreamBufferSize, StreamBufferSize * 2));
        byte[] readBuffer = ArrayPool<byte>.Shared.Rent(StreamBufferSize);
        long chunkBytes = 0;
        long chunkLines = 0;
        Stopwatch readParseTimer = Stopwatch.StartNew();

        try
        {
            await using FileStream input = new(inputPath, new FileStreamOptions
            {
                Access = FileAccess.Read,
                BufferSize = StreamBufferSize,
                Mode = FileMode.Open,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
                Share = FileShare.Read
            });

            int bytesRead;
            while ((bytesRead = await input.ReadAsync(readBuffer.AsMemory(0, readBuffer.Length), cancellationToken)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int blockOffset = 0;
                while (blockOffset < bytesRead)
                {
                    int newlineIndex = Array.IndexOf(readBuffer, (byte)'\n', blockOffset, bytesRead - blockOffset);
                    if (newlineIndex < 0)
                    {
                        chunk.Append(readBuffer.AsSpan(blockOffset, bytesRead - blockOffset));
                        break;
                    }

                    chunk.Append(readBuffer.AsSpan(blockOffset, newlineIndex - blockOffset));
                    AddLine(chunk, ref chunkBytes, ref chunkLines);
                    blockOffset = newlineIndex + 1;

                    if (chunkBytes >= maxChunkBytes && chunk.Records.Count > 0)
                    {
                        readParseTimer.Stop();
                        ChunkSortResult result = await WriteChunkAsync(chunk, tempRoot, chunkPaths.Count, chunkLines, chunkBytes, readParseTimer.Elapsed, sortWorkerCount, cancellationToken);
                        chunkPaths.Add(result.ChunkPath);
                        chunkResults.Add(result);
                        chunk.Reset();
                        chunkBytes = 0;
                        chunkLines = 0;
                        readParseTimer.Restart();
                    }
                }
            }

            if (chunk.PendingLineLength > 0 || (chunk.Records.Count == 0 && chunkPaths.Count == 0))
            {
                AddLine(chunk, ref chunkBytes, ref chunkLines);
            }

            readParseTimer.Stop();
            if (chunk.Records.Count > 0 || chunkPaths.Count == 0)
            {
                ChunkSortResult result = await WriteChunkAsync(chunk, tempRoot, chunkPaths.Count, chunkLines, chunkBytes, readParseTimer.Elapsed, sortWorkerCount, cancellationToken);
                chunkPaths.Add(result.ChunkPath);
                chunkResults.Add(result);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(readBuffer);
        }

        return new ChunkCreationResult(chunkPaths, chunkResults);
    }

    private static void AddLine(ChunkBuffer chunk, ref long chunkBytes, ref long chunkLines)
    {
        int lineStart = chunk.PendingLineStart;
        int lineLength = chunk.PendingLineLength;
        if (lineLength > 0 && chunk.Bytes[lineStart + lineLength - 1] == (byte)'\r')
        {
            lineLength--;
            chunk.Length--;
        }

        ByteSortRecord record = ParseRecord(chunk.Bytes, lineStart, lineLength);
        chunk.Records.Add(record);
        chunkBytes += lineLength + 1;
        chunkLines++;
        chunk.PendingLineStart = chunk.Length;
    }

    private async Task<ChunkSortResult> WriteChunkAsync(
        ChunkBuffer chunk,
        string tempRoot,
        int index,
        long lineCount,
        long byteCount,
        TimeSpan readParseElapsed,
        int sortWorkerCount,
        CancellationToken cancellationToken)
    {
        ByteSortRecord[] records = chunk.Records.ToArray();
        int effectiveSortWorkerCount = Math.Min(sortWorkerCount, Math.Max(1, records.Length));

        Stopwatch sortTimer = Stopwatch.StartNew();
        ByteSortedRun[] sortedRuns = SortChunk(records, chunk.Bytes, effectiveSortWorkerCount, cancellationToken);
        sortTimer.Stop();

        string path = Path.Combine(tempRoot, $"chunk-{index:D8}.txt");
        Stopwatch writeTimer = Stopwatch.StartNew();

        await using PooledFileWriter writer = new(path, FileMode.CreateNew, StreamBufferSize);

        foreach (ByteSortRecord record in MergeSortedRuns(sortedRuns, chunk.Bytes, cancellationToken))
        {
            await writer.WriteLineAsync(chunk.Bytes.AsMemory(record.LineStart, record.LineLength), cancellationToken);
        }

        writeTimer.Stop();
        return new ChunkSortResult(index, lineCount, byteCount, readParseElapsed, sortTimer.Elapsed, writeTimer.Elapsed, path, sortedRuns.Length);
    }

    private static ByteSortedRun[] SortChunk(ByteSortRecord[] records, byte[] chunkBytes, int sortWorkerCount, CancellationToken cancellationToken)
    {
        if (records.Length == 0)
        {
            return [new ByteSortedRun([], 0, 0)];
        }

        ByteRecordComparer comparer = new(chunkBytes);
        if (sortWorkerCount <= 1 || records.Length < sortWorkerCount * 2)
        {
            Array.Sort(records, comparer);
            return [new ByteSortedRun(records, 0, records.Length)];
        }

        int partitionCount = Math.Min(sortWorkerCount, records.Length);
        int partitionSize = (records.Length + partitionCount - 1) / partitionCount;
        ByteSortedRun[] runs = new ByteSortedRun[partitionCount];

        Parallel.For(
            0,
            partitionCount,
            new ParallelOptions { MaxDegreeOfParallelism = partitionCount, CancellationToken = cancellationToken },
            partitionIndex =>
            {
                int start = partitionIndex * partitionSize;
                int count = Math.Min(partitionSize, records.Length - start);
                Array.Sort(records, start, count, comparer);
                runs[partitionIndex] = new ByteSortedRun(records, start, count);
            });

        return runs;
    }

    private static IEnumerable<ByteSortRecord> MergeSortedRuns(IReadOnlyList<ByteSortedRun> runs, byte[] chunkBytes, CancellationToken cancellationToken)
    {
        int[] offsets = new int[runs.Count];
        MergeTournament tournament = new(runs.Count, (leftIndex, rightIndex) =>
        {
            ByteSortedRun leftRun = runs[leftIndex];
            ByteSortedRun rightRun = runs[rightIndex];
            ByteSortRecord left = leftRun.Records[leftRun.Start + offsets[leftIndex]];
            ByteSortRecord right = rightRun.Records[rightRun.Start + offsets[rightIndex]];
            int comparison = ByteRecordComparer.Compare(left, chunkBytes, right, chunkBytes);
            return comparison != 0 ? comparison : leftIndex.CompareTo(rightIndex);
        });
        for (int i = 0; i < runs.Count; i++)
        {
            tournament.SetActive(i, runs[i].Count > 0);
        }

        tournament.Build();
        int emitted = 0;
        while (tournament.Winner >= 0)
        {
            if ((emitted++ & (CancellationCheckInterval - 1)) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            int runIndex = tournament.Winner;
            ByteSortedRun run = runs[runIndex];
            ByteSortRecord record = run.Records[run.Start + offsets[runIndex]];
            yield return record;

            offsets[runIndex]++;
            if (offsets[runIndex] >= run.Count)
            {
                tournament.SetActive(runIndex, false);
            }

            tournament.Replay(runIndex);
        }
    }

    private static async Task<MergeResult> MergeAllChunksAsync(
        IReadOnlyList<string> chunks,
        string tempRoot,
        string outputPath,
        bool overwriteOutput,
        int maxFilesPerMerge,
        long totalLineCount,
        long totalByteCount,
        CancellationToken cancellationToken)
    {
        if (chunks.Count == 1)
        {
            return MoveSingleChunk(chunks[0], outputPath, overwriteOutput, totalLineCount, totalByteCount, maxFilesPerMerge);
        }

        if (chunks.Count <= maxFilesPerMerge)
        {
            return await MergeChunksAsync(chunks, outputPath, overwriteOutput, passCount: 1, maxFilesPerMerge, cancellationToken);
        }

        List<string> current = [.. chunks];
        int pass = 0;
        while (current.Count > maxFilesPerMerge)
        {
            pass++;
            List<string> next = [];
            for (int groupStart = 0; groupStart < current.Count; groupStart += maxFilesPerMerge)
            {
                IReadOnlyList<string> group = current
                    .Skip(groupStart)
                    .Take(maxFilesPerMerge)
                    .ToArray();
                string intermediate = Path.Combine(tempRoot, $"merge-pass-{pass:D4}-{next.Count:D8}.txt");
                await MergeChunksAsync(group, intermediate, overwriteOutput: false, passCount: pass, maxFilesPerMerge, cancellationToken);
                next.Add(intermediate);
            }

            foreach (string path in current)
            {
                File.Delete(path);
            }

            current = next;
        }

        pass++;
        MergeResult final = await MergeChunksAsync(current, outputPath, overwriteOutput, pass, maxFilesPerMerge, cancellationToken);
        foreach (string path in current)
        {
            File.Delete(path);
        }

        return final;
    }

    private static MergeResult MoveSingleChunk(
        string chunkPath,
        string outputPath,
        bool overwriteOutput,
        long lineCount,
        long byteCount,
        int maxFilesPerMerge)
    {
        Stopwatch timer = Stopwatch.StartNew();
        try
        {
            File.Move(chunkPath, outputPath, overwriteOutput);
        }
        catch (IOException)
        {
            File.Copy(chunkPath, outputPath, overwriteOutput);
            File.Delete(chunkPath);
        }

        timer.Stop();
        return new MergeResult(lineCount, byteCount, timer.Elapsed, 0, maxFilesPerMerge);
    }

    private static async Task<MergeResult> MergeChunksAsync(
        IReadOnlyList<string> chunks,
        string outputPath,
        bool overwriteOutput,
        int passCount,
        int maxFilesPerMerge,
        CancellationToken cancellationToken)
    {
        FileMode outputMode = overwriteOutput ? FileMode.Create : FileMode.CreateNew;
        List<ByteChunkReader> readers = [];
        long mergedLines = 0;
        long mergedBytes = 0;
        Stopwatch mergeTimer = Stopwatch.StartNew();

        try
        {
            for (int i = 0; i < chunks.Count; i++)
            {
                ByteChunkReader reader = new(chunks[i]);
                readers.Add(reader);
                await reader.ReadNextAsync(cancellationToken);
            }

            MergeTournament tournament = new(readers.Count, (leftIndex, rightIndex) =>
            {
                ByteChunkReader left = readers[leftIndex];
                ByteChunkReader right = readers[rightIndex];
                int comparison = ByteRecordComparer.Compare(left.CurrentRecord, left.LineBuffer, right.CurrentRecord, right.LineBuffer);
                return comparison != 0 ? comparison : leftIndex.CompareTo(rightIndex);
            });
            for (int index = 0; index < readers.Count; index++)
            {
                tournament.SetActive(index, readers[index].HasCurrentRecord);
            }

            tournament.Build();
            await using PooledFileWriter output = new(outputPath, outputMode, StreamBufferSize);

            while (tournament.Winner >= 0)
            {
                if ((mergedLines & (CancellationCheckInterval - 1)) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                int readerIndex = tournament.Winner;
                ByteChunkReader reader = readers[readerIndex];
                await output.WriteLineAsync(reader.LineBuffer.AsMemory(0, reader.LineLength), cancellationToken);
                mergedLines++;
                mergedBytes += reader.LineLength + 1;

                if (!await reader.ReadNextAsync(cancellationToken))
                {
                    tournament.SetActive(readerIndex, false);
                }

                tournament.Replay(readerIndex);
            }

            mergeTimer.Stop();
            return new MergeResult(mergedLines, mergedBytes, mergeTimer.Elapsed, passCount, maxFilesPerMerge);
        }
        finally
        {
            foreach (ByteChunkReader reader in readers)
            {
                await reader.DisposeAsync();
            }
        }
    }

    private static ByteSortRecord ParseRecord(byte[] bytes, int lineStart, int lineLength)
    {
        int dotIndex = -1;
        int lineEnd = lineStart + lineLength - 1;
        for (int i = lineStart; i < lineEnd; i++)
        {
            if (bytes[i] == (byte)'.' && bytes[i + 1] == (byte)' ')
            {
                dotIndex = i;
                break;
            }
        }

        if (dotIndex <= lineStart)
        {
            return new ByteSortRecord(lineStart, lineLength, lineStart, lineLength, null);
        }

        ulong number = 0;
        for (int i = lineStart; i < dotIndex; i++)
        {
            byte value = bytes[i];
            if (value < (byte)'0' || value > (byte)'9')
            {
                return new ByteSortRecord(lineStart, lineLength, lineStart, lineLength, null);
            }

            ulong digit = (ulong)(value - (byte)'0');
            if (number > (ulong.MaxValue - digit) / 10)
            {
                return new ByteSortRecord(lineStart, lineLength, lineStart, lineLength, null);
            }

            number = number * 10 + digit;
        }

        int keyStart = dotIndex + 2;
        int keyLength = lineStart + lineLength - keyStart;
        return new ByteSortRecord(lineStart, lineLength, keyStart, keyLength, number);
    }

    private sealed class ChunkBuffer(int initialCapacity)
    {
        public byte[] Bytes = new byte[Math.Max(1, initialCapacity)];

        public int Length { get; set; }

        public int PendingLineStart { get; set; }

        public int PendingLineLength => Length - PendingLineStart;

        public List<ByteSortRecord> Records { get; } = [];

        public void Append(ReadOnlySpan<byte> bytes)
        {
            EnsureCapacity(Length + bytes.Length);
            bytes.CopyTo(Bytes.AsSpan(Length));
            Length += bytes.Length;
        }

        public void Reset()
        {
            Length = 0;
            PendingLineStart = 0;
            Records.Clear();
        }

        private void EnsureCapacity(int required)
        {
            if (required <= Bytes.Length)
            {
                return;
            }

            int next = Bytes.Length;
            while (next < required)
            {
                next *= 2;
            }

            Array.Resize(ref Bytes, next);
        }
    }

    private sealed class ByteChunkReader : IAsyncDisposable
    {
        private readonly FileStream _stream;
        private readonly byte[] _readBuffer = ArrayPool<byte>.Shared.Rent(StreamBufferSize);
        private int _readOffset;
        private int _readLength;

        public ByteChunkReader(string path)
        {
            LineBuffer = new byte[1024];
            _stream = new FileStream(path, new FileStreamOptions
            {
                Access = FileAccess.Read,
                BufferSize = StreamBufferSize,
                Mode = FileMode.Open,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
                Share = FileShare.Read
            });
        }

        public byte[] LineBuffer;

        public int LineLength { get; private set; }

        public bool HasCurrentRecord { get; private set; }

        public ByteSortRecord CurrentRecord { get; private set; }

        public async Task<bool> ReadNextAsync(CancellationToken cancellationToken)
        {
            LineLength = 0;

            while (true)
            {
                if (_readOffset >= _readLength)
                {
                    _readLength = await _stream.ReadAsync(_readBuffer.AsMemory(0, _readBuffer.Length), cancellationToken);
                    _readOffset = 0;
                    if (_readLength == 0)
                    {
                        if (LineLength == 0)
                        {
                            HasCurrentRecord = false;
                            return false;
                        }

                        FinishLine();
                        return true;
                    }
                }

                int newlineIndex = Array.IndexOf(_readBuffer, (byte)'\n', _readOffset, _readLength - _readOffset);
                if (newlineIndex >= 0)
                {
                    Append(_readBuffer.AsSpan(_readOffset, newlineIndex - _readOffset));
                    _readOffset = newlineIndex + 1;
                    FinishLine();
                    return true;
                }

                Append(_readBuffer.AsSpan(_readOffset, _readLength - _readOffset));
                _readOffset = _readLength;
            }
        }

        public async ValueTask DisposeAsync()
        {
            ArrayPool<byte>.Shared.Return(_readBuffer);
            await _stream.DisposeAsync();
        }

        private void FinishLine()
        {
            if (LineLength > 0 && LineBuffer[LineLength - 1] == (byte)'\r')
            {
                LineLength--;
            }

            CurrentRecord = ParseRecord(LineBuffer, 0, LineLength);
            HasCurrentRecord = true;
        }

        private void Append(ReadOnlySpan<byte> bytes)
        {
            int required = LineLength + bytes.Length;
            if (required > LineBuffer.Length)
            {
                int capacity = LineBuffer.Length;
                while (capacity < required)
                {
                    capacity *= 2;
                }

                Array.Resize(ref LineBuffer, capacity);
            }

            bytes.CopyTo(LineBuffer.AsSpan(LineLength));
            LineLength += bytes.Length;
        }
    }

    private readonly record struct ByteSortRecord(int LineStart, int LineLength, int KeyStart, int KeyLength, ulong? Number);

    private sealed record ByteSortedRun(ByteSortRecord[] Records, int Start, int Count);

    private sealed class ByteRecordComparer(byte[]? bytes = null) : IComparer<ByteSortRecord>
    {
        private readonly byte[]? _bytes = bytes;

        public int Compare(ByteSortRecord x, ByteSortRecord y)
        {
            byte[] source = _bytes ?? throw new InvalidOperationException("A byte source is required.");
            return Compare(x, source, y, source);
        }

        public static int Compare(ByteSortRecord x, byte[] xBytes, ByteSortRecord y, byte[] yBytes)
        {
            int keyComparison = xBytes.AsSpan(x.KeyStart, x.KeyLength).SequenceCompareTo(yBytes.AsSpan(y.KeyStart, y.KeyLength));
            if (keyComparison != 0)
            {
                return keyComparison;
            }

            return CompareNullableNumber(x.Number, y.Number);
        }

        private static int CompareNullableNumber(ulong? x, ulong? y)
        {
            if (x == y)
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            if (y is null)
            {
                return 1;
            }

            return x.Value.CompareTo(y.Value);
        }
    }

    private sealed record ChunkCreationResult(List<string> Paths, List<ChunkSortResult> Results);

    private static int NormalizeSortWorkerCount(int configuredSortWorkerCount) =>
        configuredSortWorkerCount == 0 ? ExternalSorterDefaults.SortWorkerCount : configuredSortWorkerCount;
}
