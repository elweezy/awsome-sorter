# Sorter Performance Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Increase default 100 GB-class sorter throughput by removing per-byte, per-line, and per-record overhead while preserving exact ordering and bounded memory.

**Architecture:** Keep external merge sort and its public API. Add an internal pooled block writer, use span-based input scanning, represent queue state as values, use a tournament tree for multiway merge, and move a single completed run directly to output.

**Tech Stack:** .NET 8, C# 12, xUnit, FluentAssertions, FsCheck, `ArrayPool<T>`, `FileStream`, `Span<T>`.

---

### Task 1: Lock Down Hot-Path Correctness

**Files:**
- Modify: `AwesomeSorter.Tests/ExternalSorterTests.cs`

- [ ] **Step 1: Add failing boundary tests**

Add tests that sort CRLF input, a line longer than the I/O buffer used by the test seam, records crossing block boundaries, an empty file, and a one-chunk overwrite run. Assert exact LF output, ordering, byte count, and cleanup.

```csharp
[Fact]
public async Task SortAsync_preserves_records_across_buffer_boundaries()
{
    string longValue = new('x', 8193);
    string[] input = [$"2. {longValue}", "1. Alpha", $"1. {longValue}"];
    string[] expected = ["1. Alpha", $"1. {longValue}", $"2. {longValue}"];
    await AssertSortAsync(input, expected, maxChunkBytes: 64);
}
```

- [ ] **Step 2: Run the focused tests**

Run: `dotnet test AwesomeSorter.Tests/AwesomeSorter.Tests.csproj -c Release --filter ExternalSorterTests`

Expected: existing implementation passes correctness cases; any newly exposed defect fails with an exact output mismatch before production edits.

- [ ] **Step 3: Add a reusable temporary sort assertion helper**

```csharp
private static async Task AssertSortAsync(string[] lines, string[] expected, long maxChunkBytes)
{
    // Create an isolated directory, sort, assert exact lines and empty temp parent, then delete it.
}
```

- [ ] **Step 4: Re-run focused tests**

Run: `dotnet test AwesomeSorter.Tests/AwesomeSorter.Tests.csproj -c Release --filter ExternalSorterTests`

Expected: all focused tests pass.

### Task 2: Add Pooled Block Output

**Files:**
- Create: `AwesomeSorter.Core/PooledFileWriter.cs`
- Create: `AwesomeSorter.Tests/PooledFileWriterTests.cs`
- Modify: `AwesomeSorter.Core/ExternalSorter.cs`

- [ ] **Step 1: Write failing writer tests**

Test writes that exactly fill the buffer, cross a flush boundary, include empty spans, and exceed buffer capacity. Assert exact bytes after disposal.

```csharp
await using PooledFileWriter writer = new(path, FileMode.CreateNew, bufferSize: 8);
await writer.WriteLineAsync("123456789"u8.ToArray(), CancellationToken.None);
await writer.WriteLineAsync("x"u8.ToArray(), CancellationToken.None);
```

- [ ] **Step 2: Verify RED**

Run: `dotnet test AwesomeSorter.Tests/AwesomeSorter.Tests.csproj -c Release --filter PooledFileWriterTests`

Expected: compilation fails because `PooledFileWriter` does not exist.

- [ ] **Step 3: Implement the pooled writer**

Implement `internal sealed class PooledFileWriter : IAsyncDisposable` with an `ArrayPool<byte>` buffer, `WriteLineAsync(ReadOnlyMemory<byte>, CancellationToken)`, `FlushAsync`, direct oversized writes, and guaranteed buffer return.

- [ ] **Step 4: Replace per-line writes**

Use `PooledFileWriter` in sorted-run creation and final merge. Append record bytes and LF in one buffered operation.

- [ ] **Step 5: Verify GREEN**

Run: `dotnet test AwesomeSorter.sln -c Release`

Expected: all tests pass with no warnings.

### Task 3: Scan Input In Blocks

**Files:**
- Modify: `AwesomeSorter.Core/ExternalSorter.cs`
- Modify: `AwesomeSorter.Tests/ExternalSorterTests.cs`

- [ ] **Step 1: Add a failing cancellation-granularity and block-boundary test seam**

Expose input buffer size as an internal constructor option visible to tests, then test newline positions before, at, and after the block boundary with final unterminated input.

```csharp
ExternalSorter sorter = new(new RecordParser(), new SortRecordComparer(), streamBufferSize: 16);
```

- [ ] **Step 2: Verify RED**

Run: `dotnet test AwesomeSorter.Tests/AwesomeSorter.Tests.csproj -c Release --filter FullyQualifiedName~buffer_boundaries`

Expected: compilation fails because the buffer-size constructor does not exist.

- [ ] **Step 3: Implement span scanning**

Use `ReadOnlySpan<byte>.IndexOf((byte)'\n')` repeatedly over each read block, append contiguous slices with `Buffer.BlockCopy`/span copy, and check cancellation once per block and once per completed chunk.

- [ ] **Step 4: Verify GREEN**

Run: `dotnet test AwesomeSorter.sln -c Release`

Expected: all tests pass.

### Task 4: Remove Merge Allocations And Extra One-Chunk Pass

**Files:**
- Create: `AwesomeSorter.Core/MergeTournament.cs`
- Create: `AwesomeSorter.Tests/MergeTournamentTests.cs`
- Modify: `AwesomeSorter.Core/ExternalSorter.cs`

- [ ] **Step 1: Write failing tournament tests**

Test initial winner, replacement, exhausted leaves, equal-key stable tie-breaking, one leaf, and zero leaves through an index comparator.

```csharp
MergeTournament tree = new(3, (x, y) => values[x].CompareTo(values[y]));
tree.SetActive(0, true);
tree.SetActive(1, true);
tree.Build();
tree.Winner.Should().Be(1);
```

- [ ] **Step 2: Verify RED**

Run: `dotnet test AwesomeSorter.Tests/AwesomeSorter.Tests.csproj -c Release --filter MergeTournamentTests`

Expected: compilation fails because `MergeTournament` does not exist.

- [ ] **Step 3: Implement tournament tree**

Use arrays of run indexes and active flags. `Build()` computes winners bottom-up; `Replay(index)` updates one root path; comparisons use current reader records and run index as the deterministic tie-breaker. No operation allocates per record.

- [ ] **Step 4: Integrate the tree and value cursors**

Replace both `PriorityQueue` loops, remove `ByteRunCursor`, `MergeCursor`, `ByteRunPriority`, and `MergePriority`, and keep cancellation checks at bounded intervals.

- [ ] **Step 5: Add and implement one-chunk fast-path test**

Assert a one-chunk result has zero merge parse work and exact output. Move the temporary chunk to a staging path beside output, then atomically replace/create the destination according to overwrite policy; use buffered copy only on cross-device `IOException`.

- [ ] **Step 6: Verify GREEN**

Run: `dotnet test AwesomeSorter.sln -c Release`

Expected: all tests pass.

### Task 5: Benchmark, Retain Winners, And Document

**Files:**
- Modify: `README.md`
- Modify: `AGENTS.md`

- [ ] **Step 1: Build and run all tests**

Run: `dotnet build AwesomeSorter.sln -c Release && dotnet test AwesomeSorter.sln -c Release --no-build`

Expected: zero warnings, zero errors, all tests pass.

- [ ] **Step 2: Generate deterministic benchmark data**

Run: `dotnet run -c Release --no-build --project AwesomeSorter.Generator -- benchmark-1gb/input.txt 1gb --unique-strings 10000 --seed 123`

Expected: 1,073,741,836 bytes and 18,466,009 lines.

- [ ] **Step 3: Warm up and measure three runs**

Run the Release sorter once as warm-up and three times under `/usr/bin/time -p`, deleting only each prior output. Capture completion summaries and compute median sorter time, wall time, MiB/s, and records/s.

- [ ] **Step 4: Verify benchmark output**

Assert input/output line and byte counts match and stream through output with the production parser/comparer validator to prove nondecreasing order.

- [ ] **Step 5: Update documentation**

Document the final retained architecture, local baseline and optimized median, big-sorter's non-equivalent 2.25 million records/s reference, commands, disk requirements, and hot-path invariants.

- [ ] **Step 6: Delete benchmark data and run final verification**

Run: `rm -rf benchmark-1gb && dotnet test AwesomeSorter.sln -c Release --no-build`

Expected: benchmark files are absent and all tests pass.
