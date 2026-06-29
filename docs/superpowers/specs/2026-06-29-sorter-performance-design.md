# Sorter Performance Design

## Goal

Improve the default throughput of the 100 GB-class text sorter without changing its input format, output format, sort order, bounded-memory behavior, cleanup guarantees, or completion-only reporting.

## Baseline And Benchmark Contract

The local baseline is the existing deterministic 1 GiB generator workload (`--unique-strings 10000 --seed 123`): 18,466,009 records sorted in 21.47 seconds of reported sorter time, or 47.69 MiB/s and approximately 0.86 million records/s.

The external reference is big-sorter's published result of one billion integer records in 444.549 seconds, approximately 2.25 million records/s. It is directional only because its integer records, comparator, hardware, runtime, and file representation differ from this sorter's variable-length records and compound key.

Every benchmark must use a Release build, the same generated input, the same chunk and worker configuration, and at least three measured runs after one warm-up. Report median wall time, sorter time, MiB/s, records/s, CPU time when available, and output correctness. Keep an optimization only if it improves the median or materially reduces allocations without a meaningful throughput regression.

## Architecture

Keep external merge sort: form bounded in-memory runs, sort their offset records, write temporary sorted runs, and perform bounded multiway merge passes. This remains the appropriate algorithm for files larger than RAM.

Refactor the monolithic hot path into focused internal components only where needed for measurement and testing. Public interfaces and CLI arguments remain stable.

## Optimizations

### Parsing And Chunk Formation

Scan each input block for newlines with span operations and copy contiguous ranges into the chunk buffer. Do not call cancellation checks or append methods once per byte. Parse numeric prefixes directly from chunk bytes and keep one raw byte copy plus offset metadata per record.

### Sorting

Retain parallel `Array.Sort` partitions because the runtime implementation is optimized and the measured sort phase is not the dominant baseline cost. Remove heap allocations from partition merge cursors and priorities. Preserve deterministic tie-breaking.

### Buffered Output

Introduce a pooled contiguous output buffer. Append complete records and newline bytes to it and flush in large blocks. Oversized records bypass or flush the buffer safely. Use this writer for temporary-run creation and final merge output, replacing two asynchronous writes per line.

### Multiway Merge

Use an allocation-free loser/tournament tree over active run indexes instead of allocating cursor and priority objects for every output record. Updating one run replays comparisons along one tree path. Readers continue to use bounded pooled buffers and hold only one current line per run.

### One-Chunk Fast Path

When run formation creates exactly one sorted temporary file, move it to the destination on the same filesystem when possible. Fall back to a buffered copy when a cross-device move is required. Do not parse and merge every line again.

### I/O And Memory

Retain sequential access hints, Server GC, tiered PGO, and configurable chunk size and merge fan-in. Pool temporary I/O buffers and return them in all success, failure, and cancellation paths. The chunk-byte option remains an approximate raw-input budget and documentation must state total memory overhead.

## Correctness And Failure Handling

The sort key remains ordinal byte ordering of the string part followed by nullable unsigned 64-bit numeric prefix, with plain lines before numbered lines for equal text. CRLF input is normalized to LF as before. Empty input, final lines without newline, long lines, duplicate keys, grouped merge passes, overwrite refusal, cancellation, and temporary cleanup must remain covered.

The destination must not be partially replaced when overwrite is disabled. Run-specific temporary directories are always removed. User-provided parent directories are never removed.

## Testing

Use test-first changes for each behavior-bearing component. Add focused tests for buffered writes across flush boundaries and oversized lines, loser-tree ordering and exhaustion, one-chunk output and overwrite behavior, block boundaries, CRLF, and grouped multi-pass merging. Run the complete xUnit/FsCheck suite after each optimization.

After correctness verification, benchmark the prior implementation and optimized implementation with the benchmark contract above. Independently verify output line count, byte count, and sorted order. Delete generated benchmark data after results are captured.

## Documentation

Update `README.md` with the final algorithm, benchmark command and measured results, realistic comparison caveats, memory/disk requirements, and tuning controls. Update `AGENTS.md` with the benchmark gate and hot-path invariants so future changes do not reintroduce per-byte checks, per-line writes, or per-record merge allocations.
