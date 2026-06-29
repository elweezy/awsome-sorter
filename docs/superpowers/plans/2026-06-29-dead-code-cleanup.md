# Dead Code Cleanup Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Remove proven-unused code and duplicate configuration while preserving all sorter and generator behavior.

**Architecture:** Keep concrete application services and the independent parser/comparer contract tests. Remove interfaces with one concrete application-owned implementation, dead constructor dependencies, unused reader/result state, and duplicate runtime configuration.

**Tech Stack:** .NET 8, C# 12, xUnit, FluentAssertions, FsCheck.

---

### Task 1: Remove Obsolete Service Interfaces

**Files:**
- Delete: `AwesomeSorter.Core/IRecordParser.cs`
- Modify: `AwesomeSorter.Core/RecordParser.cs`
- Modify: `AwesomeSorter.Core/TestFileGenerator.cs`
- Modify: `AwesomeSorter.Core/ExternalSorter.cs`
- Modify: `AwesomeSorter.Sorter/Program.cs`
- Modify: `AwesomeSorter.Tests/ExternalSorterTests.cs`

- [ ] Run `dotnet test AwesomeSorter.sln -c Release --no-build` and require 23 passing tests.
- [ ] Remove `IRecordParser`, `IExternalSorter`, and `ITestFileGenerator` declarations and implementation clauses.
- [ ] Change `ExternalSorter` to a parameterless constructor and update every `new ExternalSorter(...)` caller.
- [ ] Run `rg -n "IRecordParser|IExternalSorter|ITestFileGenerator|new ExternalSorter\(" . --glob '*.cs'` and confirm only parameterless constructor calls remain and no removed interface names remain.
- [ ] Run `dotnet test AwesomeSorter.sln -c Release` and require all tests to pass.

### Task 2: Remove Dead Internal State And Duplicate Configuration

**Files:**
- Modify: `AwesomeSorter.Core/ExternalSorter.cs`
- Modify: `AwesomeSorter.Core/SortProgress.cs`
- Delete: `AwesomeSorter.Sorter/runtimeconfig.template.json`

- [ ] Remove the `chunkIndex` parameter, `ChunkIndex`, `Sequence`, and sequence increment from `ByteChunkReader`.
- [ ] Remove unused `MergeResult.MegabytesPerSecond`.
- [ ] Delete the duplicate runtime configuration file; retain GC and tiered compilation properties in `AwesomeSorter.Sorter.csproj`.
- [ ] Run `rg -n "ByteChunkReader\([^)]*,|Sequence|MergeResult.*MegabytesPerSecond|runtimeconfig.template" . -g '!bin/**' -g '!obj/**'` and require no obsolete references.
- [ ] Run `dotnet build AwesomeSorter.sln -c Release -p:TreatWarningsAsErrors=true` and require zero warnings and errors.

### Task 3: Documentation And Behavioral Verification

**Files:**
- Modify: `README.md`
- Modify: `AGENTS.md`

- [ ] Remove documentation claims that the core exposes obsolete service interfaces; state that parser/comparer types are the reference contract and the optimized sorter uses raw bytes.
- [ ] Run `dotnet test AwesomeSorter.sln -c Release --no-build` and require all tests to pass.
- [ ] Create a small input containing plain, numbered, duplicate-key, CRLF, and long records; sort with `--chunk-bytes 32 --max-files-per-merge 3` and compare exact expected output.
- [ ] Run `git diff --check` and repository-wide searches for all deleted names.
- [ ] Delete smoke-test data and report the exact files and lines removed.
