# ProLang Agent Guidelines

This repository implements **ProLang**, a statically typed programming language and compiler targeting .NET 11 MSIL, C99, and PlayStation Portable (PSP) via **ZeroPsp.Sdk** (`kylecods/zeropsp` — clean-room Zero C# + NativeAOT-LLVM `ilc` + LLVM/Zig `clang` + `ld.lld` + `ZeroPsp.Tools`) as well as the portable MIPS-C# runtime (`runtime/mips-cs/`).

Key references:
- Solution & package management: `ProLang.slnx`, `Directory.Build.props`, `Directory.Packages.props`
- Architecture: `docs/architecture/dotnet-backend.md`, `docs/architecture/language-server.md`, `docs/architecture/ui-toolkit.md`, `docs/architecture/psp-runtime.md`, `docs/architecture/memory.md`, `docs/architecture/build-system.md`
- Standard library rules: `std/README.md`
- Contributing: `docs/contributing/adding-a-builtin.md`
- Performance baseline: `docs/perf/baseline-2026-08-15.md`

---

## 1. Non-Negotiable Repository Rules

- **Do NOT commit changes.** Never run `git commit`, `git push`, or amend commits. Leave all changes uncommitted in the working tree.
- **No Measurements Out of Thin Air:** Never invent, extrapolate, or claim performance numbers, allocation counts, throughput, PPSSPP boot outcomes, binary sizes, or test/compatibility percentages without running an actual reproducible benchmark or test on this machine and recording the exact command, environment, SDK/runtime, and observed output.
- **Clean-Room PSP Purity (`ZeroPsp.Sdk`):** Never depend on `pspsdk`, `psp-gcc`, or GPL-encumbered headers/libraries in ProLang's PSP compiler target (`--emit-psp`). Target `ZeroPsp.Sdk` (`ZeroPsp.Core`, `ZeroPsp.Gu`, `ZeroPsp.Sys`, `ZeroPsp.Generators`, `ZeroPsp.Tools`, `ZeroPsp.Build`, `crt0.s`, `psp.ld`, NativeAOT-LLVM `ilc`, LLVM/Zig `clang` + `ld.lld`). Resolve the SDK via `ZeroPspSdkPath` (defaulting to the sibling `../csharp-psp-sdk` checkout when present, or a `ZeroPsp.Sdk` package override).
- **Test Against Real Execution & Oracle Suites for Accuracy:** Validate compiler, IL emission, LSP, runtime, and PSP output behavior against the real xUnit test suite (`src/ProLang.Tests`), IL snapshots, `.NET` execution oracles, real `ZeroPsp.Sdk` `EBOOT.PBP` builds / PPSSPP runs, and `runtime/mips-cs` golden suites. Never assume emitted IL, Zero C#, or runtime behavior; run and verify against actual execution. Never count skipped or unsupported cases as passing.
- **No Reflection Fallback / No AOT Warning Suppression:**
  - Never suppress a trimming or Native AOT warning. No `UnconditionalSuppressMessage`, no `#pragma` for `IL*` warnings, and no `<NoWarn>` for trim/AOT diagnostics in runtime libraries, generated Zero C# code, or AOT-compatible code.
  - No reflection-based dispatch, `MethodInfo.Invoke`, `DynamicInvoke`, or runtime code emission fallback in `ProLang.Runtime`, emitted ZeroPsp code, or `runtime/mips-cs/`. (Compile-time `.NET` metadata/reflection discovery is confined to `src/ProLang/Interop/` and `src/ProLang/CodeGen/DotNet/`.)
- **Priority Order:** Compiler/runtime correctness and binary/ABI safety -> clean-room PSP purity -> language and backend compatibility -> predictable memory/arena/buffer lifetimes -> Native AOT / Zero C# portability -> measured performance.
- **General-Purpose Solutions:** Implement the real algorithm for all valid inputs; never hard-code values to pass specific tests.
- **Clean Up Temporary Files:** Remove any temporary scripts or scratch files created during iteration before finishing.

---

## 2. C# 15 & .NET 11 Coding Guidelines

- **Always use .NET 11 (`net11.0` / `net11.0-windows`) and C# 15** (`<LangVersion>15</LangVersion>`) for compiler, runtime, helper, benchmark, and test projects, managed centrally via `ProLang.slnx`, `Directory.Build.props`, and `Directory.Packages.props`.
  - Exception: `runtime/mips-cs/portable/` is translated to C by `runtime/mips-cs/cs-to-c/` and must stay within the C# subset supported by that translator.
  - Exception: Roslyn incremental source generators/analyzers targeting `netstandard2.0` must stay within the `netstandard2.0`-compatible C# subset.
- **Prefer modern C# 15 syntax where clearer:**
  - Collection expressions (`[]`), pattern matching, switch expressions, range expressions, `params` collections, `field` keyword on properties when it removes a manual backing field, `extension` members where appropriate, and UTF-8 string literals (`"..."u8`).
- **Nullability & Argument Validation:**
  - Nullable reference types enabled everywhere (`<Nullable>enable</Nullable>`).
  - Declare variables non-nullable and validate at public/internal entry points.
  - Always use `is null` or `is not null` instead of `== null` or `!= null`.
  - Trust C# null annotations; do not add redundant null checks when the type system guarantees non-null.
  - Always prefer `string.IsNullOrWhiteSpace(...)` over `string.IsNullOrEmpty(...)` (except where whitespace is meaningful source/text data).
  - Always prefer `ArgumentException.ThrowIfNullOrWhiteSpace(...)` for string parameter checks.
  - Always prefer `ArgumentNullException.ThrowIfNull(...)` for reference parameter checks.
- **Defense-in-Depth & Fail-First:** Validate all failure modes (bounds, alignment, binary headers, null/empty, malformed source/metadata, runtime/hardware limits) before executing work or allocating proportional to untrusted input.
- **Avoid Unnecessary Abstractions:** Do not generate interfaces for dependency injection unless strictly necessary.

---

## 3. Formatting & Code Organization

All C# code must conform to `.editorconfig`:

- **Namespaces & Usings:**
  - Prefer **normal block-scoped namespace declarations** (`namespace ProLang.Compiler { ... }`), **NOT** file-scoped namespaces.
  - Use single-line `using` directives, sorted with `System.*` first and groups separated.
- **Braces & Returns:**
  - Always insert a **newline before the opening curly brace** (Allman style) of any code block (`if`, `for`, `while`, `foreach`, `using`, `try`, classes, methods, namespaces, etc.).
  - Ensure that the **final `return` statement** of a method is on its own line.
- **Member Organization (`#region`):**
  - Organize class/struct members into `#region` blocks in this exact order:
    1. `#region Fields`
    2. `#region Properties`
    3. `#region Constructors`
    4. `#region Public Methods`
    5. `#region Protected Methods` (when present)
    6. `#region Internal Methods` (when present)
    7. `#region Private Methods`
  - Surround `#region` and `#endregion` directives with blank lines.
  - Order members by visibility: `public` first, then `protected`, `internal`, `private`.
  - Order fields, properties, and methods **alphabetically** within their visibility group.
- **Idioms & Names:**
  - Use `nameof(...)` instead of string literals when referring to member names.
  - Use explicit types (`var` disabled per `.editorconfig`).
- **XML Documentation Comments:**
  - Write extensive XML doc comments for all public and significant internal APIs.
  - Include `<example>` and `<code>` blocks where applicable.
  - Only `<param>` tags should be on the same line as their content.
  - Place `<remarks>` as the **last** XML doc tag before the member declaration.
  - Document what exists now, not removed/historical behavior.

---

## 4. High-Performance .NET Rules

- **Safe C# Only:** Prefer safe, managed C# (`Span<T>`, `ReadOnlySpan<T>`, `Memory<T>`, `IBufferWriter<byte>`, `MemoryMarshal`, `BinaryPrimitives`, `BitOperations`, `SearchValues<T>`). Avoid `unsafe` code unless strictly justified by an ADR and measured benchmark (and keep emitted Zero C# PSP user code safe, delegating hardware/VRAM/GE work to `ZeroPsp.Core`, `ZeroPsp.Gu`, and `ZeroPsp.Sys`).
- **Avoid Unnecessary Allocations & String Churn:** Operate on `ReadOnlySpan<char>` / `ReadOnlySpan<byte>`, `SearchValues<T>`, and `TryParse`/`TryFormat` on lexing, parsing, LSP JSON-RPC, and binary/metadata hot paths instead of allocating intermediate substrings.
- **Ordinal Comparisons Only:** Always use `StringComparison.Ordinal` / `StringComparer.Ordinal` (or span `SequenceEqual`). Never use culture-sensitive string comparisons for keywords, identifiers, symbols, diagnostics, or metadata names.
- **Build-Once, Read-Many Lookups:** Use `FrozenDictionary` / `FrozenSet` for immutable keyword tables, builtin/intrinsic registries, and operator tables; use `GetAlternateLookup<ReadOnlySpan<char>>()` where string keys are matched from spans.
- **Cache Fields & Avoid Closures:**
  - Cache array/field references in locals inside hot loops to enable JIT bounds-check elimination.
  - Use `static` lambdas and state-passing overloads; avoid closure allocations.
  - Use RVA-backed spans (`static ReadOnlySpan<byte> ... => ...`) for constant binary headers/tables.
  - Use `System.Threading.Lock` instead of `object` for locks; avoid shared-state contention and false sharing.
- **Buffer Ownership:**
  - Every rented buffer has an explicit single owner and deterministic `finally`-safe return.
  - Never return a buffer to a different pool; track logical length separately from rented capacity.
- **Measure First, Profile Real Workloads:**
  - Profile with `BenchmarkDotNet` (`src/ProLang.Benchmarks`), `dotnet-counters`, or `dotnet-trace` before optimizing.
  - Verify 0-byte allocation claims with `GC.GetAllocatedBytesForCurrentThread()` tests.
  - Never use `AggressiveOptimization` blindly or overuse `AggressiveInlining` without measured evidence.

---

## 5. Testing & Verification Rules

- **Always specify `-c Release` or `-c Debug`** on every `dotnet` build/test/run command.
- **No Mocking:** Do not use mocking frameworks in tests. Use real compiler/runtime implementations, real IL emission and execution, real LSP message streams, real ZeroPsp binary/project verification, and explicit fakes/stubs against frozen contracts.
- **No Arrange/Act/Assert Comments:** Do not emit `// Arrange`, `// Act`, or `// Assert` comments.
- **Exact Assertions:**
  - Assert complete expected values (exact string, exact IL snapshot, exact byte sequence, exact binary layout/offsets, exact diagnostic/exception type and message).
  - Do not use weak partial checks (`.Contain(...)`, `.StartWith(...)`, `.EndWith(...)`, or length-only checks) when the complete expected output is known.
  - Prefer `.NotBeNullOrWhiteSpace()` over `.NotBeNullOrEmpty()`.
- **Corpus, Snapshot & Honest Environment Reporting:**
  - Maintain `src/ProLang.Tests/Infrastructure/TestCorpus.cs` and IL/output snapshots honestly.
  - Report passed, failed, skipped, and untested counts separately. Never manipulate denominators or relax fixture expectations to get a green build.
  - If native external tools (such as `ilc`, `clang`, `zig`, `ld.lld`, or `PPSSPP`) are unavailable on the host, never fake or skip-as-pass their execution; test all C#/MSBuild/generator/binary logic deterministically and explicitly note unavailable host tools.
- **No Coverage-Only Tests:** Every test must verify real caller-visible behavior or an internal precondition (in `*InternalsTests`).
- **Real Backend / AOT / PSP Verification:** Verify compiled MSIL assemblies by running them, Native AOT outputs by publishing and executing the real native binary, ZeroPsp outputs by compiling to `EBOOT.PBP` and verifying structure/PPSSPP execution when tools are present, and `runtime/mips-cs` changes via `runtime/mips-cs/test.ps1` and `runtime/mips-cs/golden.ps1 -Check`.

---

## 6. Windows Build & Shell Notes

- **NEVER redirect output to `nul` on Windows.** Use `> $null` in PowerShell or `> NUL` in cmd.
- Always specify `-c Release` or `-c Debug` on `dotnet` commands.
- Keep work strictly within your assigned files/work package when running alongside other agents.

---

## 7. ProLang Compiler & Language Quick Reference

### Build, Compile, and Test Commands

```powershell
# Build entire solution (.NET 11 / .slnx)
dotnet build -c Release ProLang.slnx

# Run xUnit suites
dotnet test -c Release src/ProLang.Tests/ProLang.Tests.csproj
dotnet test -c Release src/WinFormsHelper.Tests/WinFormsHelper.Tests.csproj

# Compile and run a ProLang program on .NET 11
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/hello/hello.prl -o hello.dll
dotnet hello.dll

# Emit a clean-room ZeroPsp.Sdk Zero C# PSP project (no pspsdk / psp-gcc)
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/15-psp-demo/psp_demo.prl --emit-psp

# Portable MIPS-C# runtime tests and goldens
pwsh -NoProfile -File runtime/mips-cs/test.ps1
pwsh -NoProfile -File runtime/mips-cs/golden.ps1 -Check
```

### Architecture & Layout

Pipeline: `Source (.prl)` -> `Parse/Lexer` -> `Parse/Parser` -> `Intermediate/Binder` (+ `BindingRecorder` for LSP) -> `Lowering/Lowerer` -> `Compiler/Emitter` (.NET 11 MSIL), `Compiler/CEmitter` (`--emit-c`), or `CodeGen/ZeroPsp` (`--emit-psp` Zero C# targeting `ZeroPsp.Sdk`).

- `ProLang.slnx` — Root .NET 11 XML solution (`/src/`, `/std/`, `/runtime/`, `/tests/`)
- `Directory.Build.props` & `Directory.Packages.props` — Shared C# 15 / .NET 11 settings and Central Package Management
- `src/ProLang/` — Compiler CLI (`Program.cs`), pipeline (`Compiler/ProLangCompilation.cs`), `Parse/`, `Syntax/`, `Intermediate/`, `Lowering/`, `CodeGen/DotNet/`, `CodeGen/CSharp/`, `CodeGen/ZeroPsp/`, `Symbols/`, `Interop/`, `Lsp/`, `Cli/`
- `src/ProLang.Runtime/` — Managed runtime shipped beside compiled programs
- `src/ProLang.Tests/` & `src/WinFormsHelper.Tests/` — xUnit suites (IL snapshots, execution, IL validity, LSP, corpus, ZeroPsp emission)
- `src/ProLang.Benchmarks/` — BenchmarkDotNet suite
- `runtime/mips-cs/` — Portable MIPS-C# runtime, `cs-to-c` translator, MIPS AOT compiler, and PSP host
- `native/` — C99 desktop runtime headers (`prl_memory.h`, `arena.h`, `prolang_runtime.h`)
- `std/` — Standard library (`std/**/*.prl`), `std/GLHelper/`, `std/WinFormsHelper/`
- `tests/std/` — Standard library ProLang test suite

### Key Language & Packaging Invariants

- **Entry point & globals:** Executables require an explicit `main()` (optionally `main(args: array<string>)`). Top-level statements are disallowed; file-scope mutable state uses `global`. `print()` output is buffered and flushed on normal exit or before `assert` failure.
- **Flat global namespace & `std/`:** Extensionless `import "mod"` resolves under `std/` beside the compiler; extensioned `import "file.prl"` resolves relative to the importing file. All imported files share one flat global namespace, so every module needs a unique prefix. Register new `tests/std/` files in `src/ProLang.Tests/Infrastructure/TestCorpus.cs`, and keep WinForms imports isolated in `ui/chrome`.
- **ProLang language traps:** `struct` is a value type (scalar mutations on parameters do not escape; use `array<T>` fields or return the struct); `class` is a reference type; `for (let i = a to b)` is **inclusive** at both ends; function values capture nothing; `time_millis()` is a wrapping 32-bit monotonic int (always subtract two readings).
- **AppHost & Icons:** `--apphost` byte-patches the .NET SDK apphost template (`src/ProLang/Compiler/AppHost.cs`). `--icon` embeds `RT_ICON` resources and a **14-byte-per-entry** `RT_GROUP_ICON` (`src/ProLang/Compiler/IconEmbedder.cs`, verified byte-for-byte by `IconEmbedderTests`). Installers/packers must ship `std/`, `runtime/`, and `lib/` beside the compiler.
- **Packages (`prolangc` only):** `prolangc build <dir>` builds the package described by `<dir>/prolang.json` (name, version, entry, dependencies on ProLang packages by path and on native libraries); `prolangc deps <dir>` prints the resolved graph. The build system is ProLang source in `std/` (`json`, `path`, `semver`, `pkg/manifest`, `pkg/graph`) and must keep compiling under both Stage-0 and `prolangc`. `compiler/build.ps1` builds Stage-2/Stage-3 from `compiler/prolang.json`; changes there or in `std/prolang.json` must keep Stage-2 === Stage-3 and `src/ProLang.Tests/Compiler/PackageBuildTests.cs` green. Stage-0 ignores manifests.
- **LSP:** `prolang lsp --stdio` queries `BindingRecorder` directly; changes to binding must keep `src/ProLang.Tests/Lsp/` green.
- **PSP (`ZeroPsp.Sdk`):** `--emit-psp` emits clean-room Zero C# targeting `ZeroPsp.Core`, `ZeroPsp.Gu`, and `ZeroPsp.Sys` (`PspCallbacks`, `GuContext`, `DebugScreen`/`BitmapFont8x8`, `GamePad`, `VramAllocator`, `SceDisplay`, `SceCtrl`, `SceRtc`, `ThreadManForUser`, `LoadExecForUser`) compiled via NativeAOT-LLVM (`ilc`) + LLVM/Zig (`clang` + `ld.lld`) + `ZeroPsp.Tools` (`prxgen`, `mksfo`, `pack-pbp`) with zero `pspsdk` dependency.
