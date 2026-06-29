# Large File Sorter

.NET 8 solution for generating and sorting very large text files whose lines normally look like:

```text
415. Apple
30432. Something something something
```

Sorting is by the string part first using ordinal comparison, then by the numeric prefix ascending. Lines that do not match `^[0-9]+\. ` with a value in the unsigned 64-bit range are treated as plain strings; their number is `null`, so a plain string sorts before a numbered line with the same string part.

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

The default `--chunk-bytes` value is 1 GiB for 100 GB-class files, and the default `--max-files-per-merge` value is 64. The external sorter avoids `StreamReader.ReadLineAsync()`, per-line strings, per-line file writes, and per-record merge allocations. It uses 4 MiB pooled buffers, contiguous span copies, offset-based records, parallel in-chunk sorting, grouped k-way merge passes, sequential-scan file streams, Server GC, and tiered PGO by default.

For maximum throughput, place the input file, temp directory, and output file on fast SSD/NVMe storage with enough free capacity for the input, temporary chunks/intermediate merge files, and final output. Separate fast drives for temp data and input/output can reduce I/O contention.

The sorter uses explicit 4 MiB file and pooled read buffers, which are substantially larger than the common 64 KiB recommendation. Memory-mapped files are not used because records are variable-length newline-delimited UTF-8 text; mapping is more suitable for fixed-width binary records and would not remove the need to discover line boundaries.

## Commands

Build and test:

```bash
dotnet build AwesomeSorter.sln -c Release
dotnet test AwesomeSorter.sln -c Release --no-build
```

Generate a file:

```bash
dotnet run -c Release --no-build --project AwesomeSorter.Generator -- ./input.txt 1gb --unique-strings 10000 --seed 123
```

Sort a file with the default 1 GiB chunk budget:

```bash
dotnet run -c Release --no-build --project AwesomeSorter.Sorter -- ./input.txt ./output.txt --temp-dir ./tmp
```

Generator options are `--unique-strings N`, `--seed N`, and `--help`/`-h`. Target sizes accept raw bytes or the binary `kb`, `mb`, and `gb` suffixes.

Sorter options are `--temp-dir DIR`, `--chunk-bytes N|kb|mb|gb`, `--sort-workers N`, `--max-files-per-merge N`, `--overwrite`, `--quiet`, and `--help`/`-h`. Size suffixes use binary multipliers. A worker count of `0` uses all available processors. `--overwrite` is required to replace an existing output file. After sorting finishes, the sorter prints one compact execution summary and one slowest-chunk line to stderr; `--quiet` disables both lines.

Capture the final execution summary for a large run:

```bash
dotnet run -c Release --no-build --project AwesomeSorter.Sorter -- ./large.txt ./large-sorted.txt --temp-dir ./sort-temp 2> sort-summary.log
```

The summary includes total bytes, line count, chunk count, total elapsed time, read/parse time, sort time, temp-write time, merge time, throughput, and the slowest chunk:

```text
completed input=./input.txt output=./output.txt lines=18466009 bytes=1073741836 chunks=1 merge_passes=0 max_files_per_merge=64 total_ms=11376.8 read_parse_ms=2884.0 sort_ms=1777.8 write_ms=6497.0 merge_ms=0.5 mbps=90.01 avg_chunk_mbps=91.77
slowest_chunk=0 lines=18466009 bytes=1073741836 sort_workers=12 total_ms=11158.7 read_parse_ms=2884.0 sort_ms=1777.8 write_ms=6497.0 mbps=91.77
```

## Performance Results

Latest validated measurement on June 29, 2026:

- Machine: Apple M4 Pro, 12 CPU cores, 24 GiB RAM, internal SSD.
- Input: 1,073,741,836 bytes and 18,466,009 records.
- Generator: 4.15 seconds wall time.
- Sorter: 11.38 seconds reported time and 12.48 seconds wall time.
- Throughput: 90.01 MiB/s and approximately 1.62 million records/second.
- Phases: 2.88 seconds read/parse, 1.78 seconds sort, 6.50 seconds temporary output, and less than 0.01 seconds final move.
- Configuration: one 1 GiB chunk, 12 sort workers, merge fan-in 64.
- Combined generation and sort wall time: 16.63 seconds.
- Validation: all 18,466,009 output records were ordered; input and output byte and line counts matched exactly.

The 1 GiB chunk fits this machine's memory and produces one sorted run, so no external merge pass is required. Results vary with CPU load, filesystem cache, storage, and temp/output placement.

Reproduce the measured configuration:

```bash
dotnet run -c Release --no-build --project AwesomeSorter.Generator -- ./input.txt 1gb --unique-strings 10000 --seed 123
dotnet run -c Release --no-build --project AwesomeSorter.Sorter -- ./input.txt ./output.txt --temp-dir ./tmp --chunk-bytes 1gb --sort-workers 12 --max-files-per-merge 64 --overwrite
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
- Numeric prefixes are ASCII unsigned 64-bit integers followed by dot-space. Invalid or overflowing prefixes are treated as part of a plain line.
- The optimized external sorter compares UTF-8/ASCII line bytes ordinally. This is equivalent to ordinal string comparison for the assignment's ASCII-style generated data.
- Output uses LF line endings; CRLF input is normalized during sorting.
- The memory budget is approximate because offset-record arrays, partition tournament state, file buffers, and oversized lines add runtime allocation beyond raw input bytes.
- The fastest chunk size is hardware and workload dependent. Leave enough RAM for offset records, sort partitions, pooled I/O buffers, the runtime, and filesystem cache; avoid configuring the raw chunk size close to total physical RAM.
