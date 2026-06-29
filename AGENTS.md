# Agent Notes

## Workflow

- Use test-first development for behavior changes.
- Run `dotnet test AwesomeSorter.sln -c Release --no-build` after a Release build before claiming completion.
- Keep console apps thin; put behavior in `AwesomeSorter.Core`.
- Do not overwrite existing output files unless the user or CLI passes `--overwrite`.
- Do not delete a user-supplied temp directory. Create and clean a run-specific child directory inside it.
- Sorter reporting should emit only after the sort completes unless the user explicitly asks for live progress.

## Commands

```bash
dotnet build AwesomeSorter.sln -c Release
dotnet test AwesomeSorter.sln -c Release --no-build
dotnet run -c Release --no-build --project AwesomeSorter.Generator -- ./input.txt 10mb --seed 1
dotnet run -c Release --no-build --project AwesomeSorter.Sorter -- ./input.txt ./output.txt --chunk-bytes 1mb --sort-workers 2 --max-files-per-merge 8 --overwrite
```

## Code Expectations

- `RecordParser` and `SortRecordComparer` are the independently tested reference contract. Do not inject them into `ExternalSorter`; its optimized hot path implements the same ordering over raw bytes.
- Sort order is string part ordinal ascending, then ASCII unsigned 64-bit numeric prefix ascending, with plain string records before numbered records for equal string parts. Invalid and overflowing prefixes are plain lines; output line endings are LF.
- External sorting must remain streaming at file boundaries; avoid loading the whole input or all chunks during merge.
- Keep each chunk optimized for 100 GB-class files: avoid `StreamReader.ReadLineAsync()` in the sorter hot path, avoid per-line string/substring allocations, sort offset records over raw byte buffers, sort partitions in parallel, k-way merge partitions into a chunk file, merge chunk files in bounded groups, keep sequential file I/O, and preserve Server GC for the sorter.
- Scan input and merge files in contiguous blocks. Do not reintroduce byte-at-a-time chunk appends or cancellation checks inside the per-byte loop.
- Batch output through `PooledFileWriter`. Do not issue one or more `FileStream.WriteAsync` calls per normal record.
- Keep merge state allocation-free per record. Use `MergeTournament`; do not replace it with cursor/priority reference objects without allocation and throughput benchmarks.
- Preserve the one-chunk direct-move path and `merge_passes=0`; it avoids a full extra read/parse/write pass.
- Preserve explicit large I/O buffers and document that production large-file runs require fast SSD/NVMe storage and sufficient temporary disk capacity.
- Do not introduce memory-mapped files for the current variable-length text format without benchmarks showing an improvement; they are a better fit for fixed-width binary records.
- Keep CLI output concise: final summary plus slowest chunk is preferred over one line per chunk.
- Tests should cover parser edge cases, comparer invariants, chunked sorting, cleanup, and generator target-size behavior.

## Performance Gate

- Use a Release build and the deterministic 1 GiB generator workload (`--unique-strings 10000 --seed 123`). Warm up before recording results.
- The current Apple M4 Pro reference uses a 1 GiB chunk and 12 workers: generation 4.15 seconds, sorter time 11.38 seconds, wall time 12.48 seconds, and 90.01 MiB/s for 18,466,009 records.
- Report generation time, sorter time, wall time, phase timings, MiB/s, records/s, exact input/output counts, and full streaming order validation.
- Measure at least three post-warm-up runs for performance changes and compare their median with the current reference. Keep a change only when it improves the median or materially reduces allocation without meaningful throughput regression. Delete benchmark data after recording results.
