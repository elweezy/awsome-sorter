# 3dEYE Large File Sorter

.NET 8 solution for generating and sorting very large text files whose lines normally look like:

```text
415. Apple
30432. Something something something
```

Sorting is by the string part first using ordinal comparison, then by the numeric prefix ascending. Lines that do not match `^\d+\. ` are treated as plain strings; their number is `null`, so a plain string sorts before a numbered line with the same string part.

## Projects

- `AwesomeSorter.Core` contains parsing, comparison, test-data generation, and external merge sort.
- `AwesomeSorter.Generator` creates target-size input files with repeated string parts.
- `AwesomeSorter.Sorter` sorts files with bounded memory by sorting chunks and k-way merging them.
- `AwesomeSorter.Tests` contains xUnit, FluentAssertions, and FsCheck coverage.

`RecordParser` and `SortRecordComparer` are the readable reference implementation of the required ordering and are tested independently. The performance sorter implements the same contract directly over raw bytes; it does not inject or call those string-based types in its hot path.

## Algorithm

The sorter reads the input in blocks and scans for newlines without allocating strings or checking cancellation once per byte. Each bounded chunk stores raw line bytes once and sorts lightweight offset records. The records are split into partitions, sorted in parallel with `Array.Sort`, and combined with an allocation-free tournament tree into a pooled buffered temporary writer. Sorted chunk files are merged through the same tournament-tree and block-I/O path in bounded groups controlled by `--max-files-per-merge`; merge passes repeat until the final sorted output is produced.

When the input produces one chunk, the completed sorted run is moved directly to the destination instead of being parsed and copied a second time. This reports `merge_passes=0`. Multi-chunk inputs use a `O(n log k)` k-way merge, where `k` is bounded by `--max-files-per-merge`.

Temp files are always created inside a generated child directory. If `--temp-dir` is supplied, the supplied directory is used as the parent and is not deleted.

The default `--chunk-bytes` value is 1 GB for 100 GB-class files, and the default `--max-files-per-merge` value is 64. The external sorter avoids `StreamReader.ReadLineAsync()`, per-line strings, per-line file writes, and per-record merge allocations. It uses 4 MB pooled buffers, contiguous span copies, offset-based records, parallel in-chunk sorting, grouped k-way merge passes, sequential-scan file streams, Server GC, and tiered PGO by default.

For maximum throughput, place the input file, temp directory, and output file on fast SSD/NVMe storage with enough free capacity for the input, temporary chunks/intermediate merge files, and final output. Separate fast drives for temp data and input/output can reduce I/O contention.

The sorter uses explicit 4 MB file and pooled read buffers, which are substantially larger than the common 64 KB recommendation. Memory-mapped files are not used because records are variable-length newline-delimited UTF-8 text; mapping is more suitable for fixed-width binary records and would not remove the need to discover line boundaries.

## Commands

Build and test:

```bash
dotnet build AwesomeSorter.sln
dotnet test AwesomeSorter.sln
```

Generate a file:

```bash
dotnet run -c Release --no-build --project AwesomeSorter.Generator -- ./input.txt 1gb --unique-strings 10000 --seed 123
```

Sort a file with the default 1 GB chunk budget:

```bash
dotnet run -c Release --project AwesomeSorter.Sorter -- ./input.txt ./output.txt --temp-dir ./tmp
```

Use `--sort-workers N` to override the automatic CPU-count sort partitioning. Use `--max-files-per-merge N` to cap how many sorted files are opened in one merge group. Use `--overwrite` to replace an existing output file. After the sort finishes, the sorter prints a compact execution summary to stderr. Use `--quiet` to disable this output.

Capture the final execution summary for a large run:

```bash
dotnet run -c Release --no-build --project AwesomeSorter.Sorter -- ./large.txt ./large-sorted.txt --temp-dir ./sort-temp 2> sort-summary.log
```

The summary includes total bytes, line count, chunk count, total elapsed time, read/parse time, sort time, temp-write time, merge time, throughput, and the slowest chunk:

```text
completed input=./large.txt output=./large-sorted.txt lines=1483921130 bytes=107374182400 chunks=100 merge_passes=2 max_files_per_merge=64 total_ms=2700000.0 read_parse_ms=520000.0 sort_ms=1600000.0 write_ms=310000.0 merge_ms=270000.0 mbps=37.91 avg_chunk_mbps=39.20
slowest_chunk=42 lines=14839113 bytes=1073741824 sort_workers=10 total_ms=29500.0 read_parse_ms=6100.0 sort_ms=19800.0 write_ms=3600.0 mbps=34.71
```

## Performance Results

Local measurements on June 29, 2026 used the deterministic generator command above, a Release build, a 1 GiB file containing 18,466,009 records, one warm-up, and three measured runs. The machine had 12 logical sort workers. Times vary with CPU load, filesystem cache, storage, and temp/output placement.

| Configuration | Median sorter time | Median wall time | Throughput | Records/second |
| --- | ---: | ---: | ---: | ---: |
| Previous implementation, 1 GiB chunk | 21.47 s | 23.31 s | 47.69 MiB/s | 0.86 million |
| Optimized implementation, 1 GiB chunk | 9.75 s | 10.84 s | 105.02 MiB/s | 1.89 million |
| Optimized implementation, four 256 MiB chunks | 11.75 s | 12.87 s | 87.15 MiB/s | 1.57 million |

The optimized one-chunk median is 2.20 times the previous throughput and reduces sorter time by 54.6%. The four-chunk check includes a 3.15-second real external merge pass. A streaming validator checked all 18,466,009 output records after the measured runs.

[big-sorter](https://github.com/davidmoten/big-sorter) publishes 444.549 seconds for one billion integer records, approximately 2.25 million records/second. That is a useful directional reference, not a direct comparison: its records, comparator, serialization, Java runtime, hardware, and benchmark conditions differ from this variable-length compound-key workload.

Benchmark with both the default path and a forced multi-chunk path:

```bash
dotnet run -c Release --no-build --project AwesomeSorter.Sorter -- ./input.txt ./output.txt --temp-dir ./tmp --overwrite
dotnet run -c Release --no-build --project AwesomeSorter.Sorter -- ./input.txt ./output.txt --temp-dir ./tmp --chunk-bytes 256mb --overwrite
```

## Sample

Input:

```text
415. Apple
30432. Something something something
1. Apple
32. Cherry is the best
2. Banana is yellow
Plain
11. Banana is yellow
Apple
```

Output:

```text
Apple
1. Apple
415. Apple
2. Banana is yellow
11. Banana is yellow
32. Cherry is the best
Plain
30432. Something something something
```

## Assumptions

- Target framework is `.NET 8`.
- Numeric prefixes are unsigned 64-bit integers followed by dot-space.
- The optimized external sorter compares UTF-8/ASCII line bytes ordinally. This is equivalent to ordinal string comparison for the assignment's ASCII-style generated data.
- The memory budget is approximate because record arrays, partition merge queues, file buffers, and oversized lines add runtime allocation beyond raw input bytes.
- The fastest chunk size is hardware and workload dependent. Leave enough RAM for offset records, sort partitions, pooled I/O buffers, the runtime, and filesystem cache; avoid configuring the raw chunk size close to total physical RAM.
