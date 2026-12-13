# M1. Cold runtime IL to Allegrex

The mixed build selects six classes comprising 62 methods and 94 static fields. The host, interpreter, object and heap operations, arithmetic, native dispatch, and JIT remain C. A separate compilation assembled all five `Arithmetic` methods, including the four M0 replacements.

| Class | Methods | Static fields |
| --- | ---: | ---: |
| Metadata | 23 | 21 |
| TypeSystem | 8 | 11 |
| Decoder | 10 | 12 |
| Verifier | 4 | 0 |
| Planner | 3 | 13 |
| Loader | 14 | 37 |

## Compiler and ABI

- [IlReader.cs](compiler/IlReader.cs) reads CIL with `PEReader`, resolves metadata tokens, and normalizes short opcodes.
- [StackVerifier.cs](compiler/StackVerifier.cs) propagates typed evaluation stacks over the control-flow graph. It validates branch targets, merges compatible reference and null states, and rejects incompatible join depths and types. Unreachable instructions have no entry state.
- [TypeLayout.cs](compiler/TypeLayout.cs) computes the PSP sizes, alignment, and offsets. Every mixed build compiles 80 PSP GCC assertions covering all nine `Model.cs` structs, their 60 fields, and the array header.
- [Abi.cs](compiler/Abi.cs) maps symbols and assigns EABI registers and stack arguments. The [M1 probe](abi-m1.c) confirms that GCC passes the result buffer as the first argument for `MethodSignature` and returns the same pointer in `$2`. A 64-bit argument uses an even register pair or moves entirely onto the stack when a pair would straddle the register boundary. The M0 probes cover by-value `Value` arguments, two-word returns, and narrow return values.
- [CodeGenerator.cs](compiler/CodeGenerator.cs) uses fixed frame slots for CIL values and EABI arguments. It lowers struct and by-reference operations, array accesses, narrow storage and conversions, 32- and 64-bit integer operations, signed and unsigned branches, and calls across the C boundary. MIPS add and subtract wrap, 32-bit shifts use the CPU mask, and the 64-bit shift template masks to six bits. Division uses the existing source guards.
- [AssemblyWriter.cs](compiler/AssemblyWriter.cs) emits per-function sections, jump tables, NUL-terminated ASCII strings, and static fields.

[build-mixed.ps1](build-mixed.ps1) runs the standard C generator, removes only the selected bodies in a build copy, and retains their prototypes. It replaces the selected field definitions with extern declarations and substitutes literal values into the remaining C expressions. It exposes only the C fields and helpers named by the generated assembly. The mixed build runs separately under `artifacts/mips-cs/aot-m1-build` and installs the validated EBOOT at the usual PSP artifact path.

Array checks use the length word at data pointer minus 16 and report the C diagnostics. Allocation and release use `pvm_array`, `Host_ReleaseInts`, and `Host_ReleaseOps`, so both languages update the same heap accounting. String length and indexing call the existing checked PSP helpers.

## Coverage

```powershell
dotnet run --project runtime/mips-cs/aot/compiler/Aot.csproj -c Release -- runtime/mips-cs/portable/bin/Release/net10.0/Portable.dll --verify-all
```

**182/183 bodies generated (99.45%).** The one failure is a host calling convention gap. At IL_0056 in `Jit.CompileMethod`, the C macro for `Host.CodeReady` supplies an extra argument, `Metadata_Image`, to `pvm_code_ready`. The compiler reports that missing bridge and returns status 1. Generating a method establishes opcode and type coverage. The PSP gates exercise the 62 linked load-time methods.

## Verification

Each cumulative build ran all 12 JIT fixtures and the 600-frame JIT cube. These staged runs used the original real-time guest clock. The exact-count column compares instruction and call counts with v2.

| Last class added | AOT methods | AOT fields | JIT fixtures | JIT cube p50 | Exact cube count frames |
| --- | ---: | ---: | ---: | ---: | ---: |
| Metadata | 23 | 21 | 12/12 | 4,701 µs | 580/600 |
| TypeSystem | 31 | 32 | 12/12 | 4,701 µs | 580/600 |
| Decoder | 41 | 44 | 12/12 | 4,702 µs | 580/600 |
| Verifier | 45 | 44 | 12/12 | 4,702 µs | 590/600 |
| Planner | 48 | 57 | 12/12 | 4,696 µs | 590/600 |
| Loader | 62 | 94 | 12/12 | 4,708 µs | 590/600 |

The complete build with the original clock passed all four PSP runs and matched 24/26 logs strictly against v2. The JIT cube had 10 frames differing by −7 guest instructions. The interpreter cube had 59 frames differing by ±7, and its p50 was 38,590 µs against the 39,825 µs all-C rebuild. The old symmetric ±1% timing gate failed for the interpreter. All cube call counts, heap lines, JIT sizes, drawing counts, and geometry matched in that comparison.

### Deterministic test clock and v3 baseline

With a positive `test-frames.txt` count, `runtime/mips-cs/psp/host.h` now returns `prl_frames * 17` from `Host_Millis`. This matches the desktop clock. Interactive guest time, `time_ms`, and `work_us` still use the real clock. The shared V host was untouched.

The four new all-C runs matched the original `refactor-baseline` on all 26 non-strict comparisons, including geometry, draw counts, output, and `METHOD code_bytes`. The fixed clock shifts when the FPS display starts allocating text, changing live bytes, blocks, or collection counts on 574/601 JIT and 592/601 interpreter cube records relative to v2. These legacy differences were accepted because all v2 peak values and the `psp_api` heap line are unchanged, and strict v3 checks require exact heap records.

The all-C logs with the new clock were recorded in `artifacts/mips-cs/refactor-baseline-v3/`. A second full set of all-C runs matched v3 strictly, 26/26. The mixed build and the restored all-C build each also matched v3 strictly, 26/26. The mixed cube preserves both engines’ instruction and call counts in 600/600 frames, every heap record including the terminal frame, and all 152 JIT method sizes and the 490,540-byte JIT total.

| Gate | v3 all-C | v3 mixed |
| --- | --- | --- |
| JIT and interpreter cube | PASS, 600/600 frames each | PASS, 600/600 frames each |
| JIT and interpreter fixtures | PASS, 12/12 each | PASS, 12/12 each |
| Strict comparison | PASS, 26/26 on repeat and after restoration | PASS, 26/26 |
| JIT p50 work, frames 2–600 | 4,715 µs | PASS, 4,705 µs (0.21% faster) |
| Interpreter p50 work, frames 2–600 | 40,144 µs | PASS, 38,588 µs (3.88% faster) |
| ELF `.text` section | 234,976 bytes | 273,660 bytes (+38,684) |
| ELF `psp-size` text column, the M0 metric | 249,152 bytes | 287,924 bytes (+38,772 against v3, +38,896 against 249,028) |
| Model layout | — | PASS, 80 compile-time assertions |
| Object symbols | — | PASS, 156/156. [PSP nm output](M1-SYMBOLS.txt) |

P50 uses `floor((n-1)*0.5)` on frames 2–600. The printed PSP harness median includes the terminal frame and gives 38,585 µs for the mixed interpreter.

The desktop golden cube's count pairs match the PSP interpreter in 599/600 frames. At frame 600 the PSP logs 63,336 instructions and 3,686 calls. The desktop logs 63,343 instructions and 3,686 calls. The desktop harness injects Start at `limit - 1` presents and the PSP injects it at `limit`. The PSP JIT's count pairs match the desktop interpreter in 0/600 frames.

The negative control made `Metadata_ReadU16` return zero in an assembly copy. The JIT smoke fixture failed at load with `expected MZ` and `PROLANG FAIL`. The unmodified mixed EBOOT was restored byte-for-byte before the subsequent all-C rebuild.

The final desktop Release build passed with zero errors and warnings. `test.ps1` passed its 54 self-checks, all nine cases on each of the three engines, and the portable loader, value, collector, plan, ABI, repeat-run, and three local fixture checks. `golden.ps1 -Check -SkipBuild` matched all 27 items.

The installed EBOOT is the all-C v3 build. Its SHA-256 is `181B4A466365A3291B8B59DE9690F2638323801FF6C05128AAFA82BEC7A317F0`, identical to the v3 recording build. The v3 mixed EBOOT and all 26 logs are archived under `artifacts/mips-cs/aot-m1-v3-mixed/`. Per-stage logs, the legacy comparison, the IPA inlining dumps, and the all-C controls are under `artifacts/mips-cs/aot-m1-stages/`. The full mixed assembly, disassembly, and manifest are under `artifacts/mips-cs/aot-m1-build/`.

## Problems and revised estimate

The mixed make command uses an explicitly assembled object and marks it up to date for the forced build. The make built-in for `.s` otherwise runs the linker on the assembly file in isolation. The ABI templates keep outgoing scratch registers clear of `$8`–`$11`, which the assembler also names `$t0`–`$t3`.

PSP GCC's unit-growth inlining budget explains the interpreter speedup. Under v3 GCC reported estimated unit growth of 17,235 to 23,805 in all-C and 12,829 to 17,373 in the mixed build. Its all-C dump reports `--param inline-unit-growth limit reached` for calls from `Interpreter_ExecuteResolved` to `Objects_Deref` and `Objects_RequireHandle` at the generated call sites marked `Interpreter.cs:225`. The mixed dump records inlining at both sites and at additional hot sites. The cold C removal changes which functions compete for the inliner budget. The v3 measurements compare the same guest work and heap traces on both builds.

The original implementation, ABI probe, staged tests, and restoration took about 30 minutes of wall time. The v3 update added a separate recording and three more rounds of the four PSP runs. The 182/183 coverage confirms that the known remaining opcode and type work is small. The principal risks for the follow-on are native hot performance and reimplementing the hardware boundary. Estimate **5–9 engineer-weeks for M2–M4**.

| Milestone | Estimate | Basis |
| --- | --- | --- |
| M2 | 1–2 weeks | Close the code-ready ABI gap and establish an AOT performance approach for incremental hot migration. |
| M3 | 2–4 weeks | Migrate the hot classes, verify their native performance at each boundary, and replace the C platform glue behind the same PSP SDK libraries. |
| M4 | 2–3 weeks | Exercise PSP hardware, remove the C build path, and verify performance, heap, JIT output, and packaging. |

The AOT changes are under `runtime/mips-cs/aot/`. The changed files there are `build-mixed.ps1` and `compiler/Program.cs`. New files there are `abi-m1.c`, `M1-REPORT.md`, `M1-SYMBOLS.txt`, and `compiler/{Abi,AssemblyWriter,CodeGenerator,IlReader,StackVerifier,TypeLayout}.cs`. The approved clock follow-up changed `runtime/mips-cs/psp/host.h`, `runtime/mips-cs/README.md`, `docs/architecture/psp-runtime.md`, and the header comments in `runtime/mips-cs/compare-psp-logs.ps1`.
