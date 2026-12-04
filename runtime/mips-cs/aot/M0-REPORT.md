# M0: CIL-to-MIPS mixed-mode spike

## Decision

**Conditional go for M1**, not for shipping the current compiler. Five methods compiled from CIL replace the translated C bodies in a real EBOOT, execute on both engines, and survive all four PSP test runs; deliberately corrupting one AOT operation makes a PSP gate fail. The interpreter is substantially slower and strict interpreter-cube comparison fails on instruction and call counts, so the timing analysis and the limits below must remain visible in the decision. This is a feasibility result for incremental linking, not a proof of whole-runtime coverage or full CIL correctness.

A very rough revised planning range is **8–16 engineer-weeks for M1–M4**, excluding hardware-specific performance surprises: M1 (2–4) verified typed stack/ABI and a larger safe opcode core; M2 (2–4) structs, by-ref, checked arrays and all integer widths; M3 (2–5) external shims and replacement of the remaining runtime classes; M4 (2–3) PSP regression, performance and C-path removal. These are assumed milestone scopes, not a measured production forecast: this spike samples five of 183 IL bodies and has no throughput evidence for the unimplemented features. Re-estimate after one larger class migration.

## IL inventory

The complete per-opcode counts, fields/locals/signature types, external call targets, all `ldelema`, `ldflda`, `switch`, `newarr`, and `ldstr` sites, and by-ref parameter/local sites are in [IL-INVENTORY.txt](IL-INVENTORY.txt). `Inventory.csproj` and `Program.cs` regenerate it from Release Portable.dll using `System.Reflection.Metadata` for method bodies and Reflection for resolved signatures. It excludes Host and desktop test/entry types; the type-selection assumption should be checked against the explicit build-psp source list before treating this inventory as a gate. It reports 183 methods with IL, 190 `ldelema`, 6 `ldflda`, 12 `switch`, 31 `newarr` and 178 `ldstr` instructions. `ldloca.s`, `ldind.i4`, `stind.i4`, `ldobj`, and `initobj` also carry address/value semantics. 64-bit operations and unsigned types occur even where individual declaration types do not show every intermediate stack type.

Runtime support needed includes checked array allocation/access/length, interior addresses and struct copies, strings and the BCL String indexer/length, Host shims, integer division/remainder fault behavior, 64-bit arithmetic, static fields, and failure reporting. The inventory is not reachability analysis and does not perform stack-type verification.

## ABI and layout evidence

`probe.c` uses the generated runtime struct declarations and `offsetof`; `probe.s`, `abi2.c`, and `abi2.s` show PSP GCC 15.2 output for the probes. `make -Bn` with the actual `Makefile.psp` and SDK build.mak gave `-I. -I$PSPDEV/psp/include -I$PSPDEV/psp/sdk/include -O3 -G0 -std=gnu11 -fwrapv -ffunction-sections -fdata-sections -fno-strict-aliasing -I<runtime/mips-cs/psp> -D_PSP_FW_VERSION=600`; those flags and `-S` were used for the probes. Generated assembly marks eabi32 and arch=allegrex.

- Integer arguments 1–8 are in `$4`–`$11`; the ninth is at `0($sp)` on entry. Observed frames are multiples of 8 bytes. GCC saves and restores `$16`–`$23` and `$30` when clobbered, plus `$31` when it calls; `$28` is reserved as the PIC register, and a clobber probe was rejected. The probes do not establish every special-register rule.
- `Value` arguments are passed through a pointer to a caller-owned copy; an 8-byte `Value` return comes back as two words in `$2` and `$3`. Ref parameters and arrays are pointers. The callee zero-extends byte and ushort returns and normalizes bool to 0 or 1; callers consume those results directly.
- Sizes in bytes: `Value` 8, `HeapObject` 40, `ByteReader` 12, `MethodBody` 56, `PlanOp` 24, `ColdOp` 32, `DecodedOp` 48. Fields appear in generated declaration order at four-byte offsets: `Value` 0,4; `HeapObject` 0..36; `ByteReader` 0,4,8; `MethodBody` 0..52; `PlanOp` 0..20; `ColdOp` 0..24; `DecodedOp` 0..40; `Literal` occupies 8 bytes. `probe_offsets` identifies each field.
- `pvm_array_header` is 16 bytes with its length at offset 0, hence length is at data pointer minus 16. The array pointer addresses the first element, not the header.

## Compiler and build

`compiler/Aot.csproj` reads Portable.dll method bodies using System.Reflection.Metadata and emits GNU assembly with a simple stack-machine template for `Arithmetic.MakeInt32`, `Arithmetic.IsTruthy`, `Arithmetic.ExpectInt32`, `Metadata.ReadU8`, and hot `Arithmetic.Binary`. It supports only their current opcode/type shapes; it uses wrapping unsigned MIPS add/sub, masked shifts, explicit IL division guards, checked byte-array access, and `Runtime_Fail` with the source messages. Literals are NUL-terminated ASCII in rodata. The 256-byte frame limits max IL stack to 54 words, parameters to eight and locals to one. It does not verify stack joins, general stack types, every signature/type change, or whole-runtime semantics, and it is not a general-purpose CIL compiler.

`build-mixed.ps1` invokes the normal GenerateOnly step, assembles the AOT object, removes the five generated C definitions with balanced braces while retaining their existing prototypes, exposes the generated `Metadata_Image` static field for its AOT reader, and links `runtime.o` and `aot.o` using the normal PSP Makefile. This is a generated-file change only. Initial attempts exposed two probe-prefix truncations, fixed by copying the complete struct declaration, and make's default `.s` rule tried to link an executable instead of assembling an object; the script now compiles assembly explicitly. One build reported clock skew from WSL/Windows timestamps; the runtime and assembly compile commands and link were nevertheless observed.

`nm.txt` shows all five symbols defined by `aot.o`. `objdump-excerpt.txt` shows `Interpreter_ExecuteResolved` issuing `jal` to `Arithmetic_MakeInt32` at dc0c, `Arithmetic_ExpectInt32` at dcc8, and `Arithmetic_Binary` at dcf4; other hot caller sites and Metadata_ReadU8 calls are also visible; the full disassembly is retained at `artifacts/mips-cs/aot-m0-mixed/mixed-objdump.txt`. This and body removal show that the compiled methods actually participate in execution.

## Verification and timing

| Mixed EBOOT check | Result |
| --- | --- |
| 600-frame JIT cube | PASS, p50 4931 us |
| 600-frame interpreter cube | PASS, p50 52739 us |
| JIT fixtures | PASS |
| Interpreter fixtures | PASS |
| Strict comparison | **FAIL**, interpreter/cube only; 25 other logs including JIT cube and every fixture match strictly |
| Non-strict comparison | PASS, all 26 logs |
| ELF `psp-size` text | 253676 bytes |
| Desktop `golden.ps1 -Check -SkipBuild` | PASS, all 27 items |

Compared with the supplied all-C baseline (interpreter 39825 us, JIT 4716 us, text 249028 bytes), the mixed p50s are 32.4% and 4.6% slower and text grew by 4648 bytes. Timings use the requested floor((n-1)*0.5) percentile over frames 2–600. The prior all-C 6%-slower build mentioned by the coordinator drifted instructions on 69 frames; it is context, not a matched benchmark of this build.

The mixed strict comparison fails first at interpreter frame 8: baseline `instructions=63174 calls=3679`, mixed `instructions=63236 calls=3680`. All 600 frames have identical geometry and line/rect/text counts, and non-strict comparison including guest output matches. A saved mixed run at `artifacts/mips-cs/aot-m0-mixed/` can be re-analyzed with `python runtime/mips-cs/aot/frame-drift.py <mixed-interpreter-cube-runtime.log>`. The 255 differing frames have call deltas of zero on 253 frames and +1 on frames 8 and 9; no other call deltas occur. Instruction deltas are -50 (40 frames), -43 (5), -7 (75), +7 (74), +19 (1), +50 (59), and +62 (1).

The baseline `time_ms` is about 50 ms/frame and mixed is about 66–67 ms/frame. `Fps.tick` calls `time_millis`, and `Fps.sample` takes an extra branch and updates counters/text on a 500 ms window: recurring +/-50 instruction differences occur near multiples of ten baseline frames or eight mixed frames. That timing relationship, the tiny call deltas and strictly matching other logs support a clock-dependent explanation, but do not prove it; strict remains a measured failure, and a semantic discrepancy is not mathematically excluded.

The negative control replaced the generated AOT Binary add instruction `addu` with `subu`, reassembled and linked, and ran the interpreter fixtures: the first smoke gate exited nonzero with `array index out of bounds` and `PROLANG FAIL`. The original AOT assembly was restored and relinked, after which a 120-frame interpreter cube passed. The all-C EBOOT was then rebuilt; final all-C verification is recorded below.

Final restoration: `build-psp.ps1 -Distro Ubuntu-24.04` PASS; normal JIT 600-frame cube PASS (p50 4716 us); normal interpreter cube PASS (p50 39825 us); both normal fixture sets PASS; refreshed strict comparison PASS, all 26 logs match. Normal ELF text is 249028 bytes. No tracked files were modified, and the final EBOOT is the all-C build. For the archived mixed logs, run compare-psp-logs.ps1 with `-Actual artifacts/mips-cs/aot-m0-mixed -AllowStale`; they are intentionally older than the restored EBOOT.
