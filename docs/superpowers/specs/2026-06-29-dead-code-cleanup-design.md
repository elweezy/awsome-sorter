# Dead Code Cleanup Design

## Goal

Remove unused runtime code, obsolete public abstractions, duplicate configuration, and stale metadata without changing CLI behavior, generated data, sort order, output bytes, reporting, cleanup, or measured hot-path performance.

## Removals

- Remove `IExternalSorter`; construct and call `ExternalSorter` directly.
- Remove `IRecordParser`; retain `RecordParser` as the tested reference implementation of the textual sort contract.
- Remove `ITestFileGenerator`; construct and call `TestFileGenerator` directly.
- Remove `IRecordParser` and parser/comparer constructor dependencies from `ExternalSorter`. The optimized sorter compares raw bytes and does not consume either object.
- Remove `ByteChunkReader.ChunkIndex`, `ByteChunkReader.Sequence`, their constructor parameter, and sequence increments.
- Remove `MergeResult.MegabytesPerSecond`, which has no consumers.
- Remove `AwesomeSorter.Sorter/runtimeconfig.template.json`; the same GC settings are already generated from the sorter project file.
- Remove stale documentation references to interfaces that no longer exist.

## Retained Code

Keep `RecordParser`, `SortRecord`, and `SortRecordComparer` because they specify and property-test the required ordering independently of the optimized byte implementation. Keep reporter interfaces because callers provide reporter implementations. Keep chunk paths, chunk indexes, timing fields, merge fan-in, and throughput properties that are consumed by orchestration, CLI output, or tests.

Do not consolidate the two small CLI programs merely to share size parsing or cancellation code. A shared CLI abstraction would add coupling and save too little code. Do not alter hot-path algorithms as part of this cleanup.

## Verification

Update all constructors and tests after each removal. Use repository-wide exact-name searches to prove deleted symbols have no references. Build Release with warnings as errors, run all tests, run `git diff --check`, and perform a small forced multi-chunk smoke sort with exact expected output. No large benchmark is required because the hot path is unchanged, but the completion summary must still report the same fields.
