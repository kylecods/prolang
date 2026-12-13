# M4. The PSP platform in C#

## Design

`build-hybrid.ps1 -Stage M4a` uses the new C# platform and a C adapter to the shared GU renderer. `-Stage M4b` uses the C# renderer as well. The build preserves the M2 partition. GCC compiles the translated bodies of `Interpreter`, `Objects`, `Arithmetic`, `Heap` and `Natives`. The AOT compiler emits the ten load-time classes and the platform. The existing build and test harnesses still serve the prior configurations.

The platform project lives under `aot/platform/` and includes the portable C# sources so the compiler sees the same types and internal fields as the C translation. Platform imports and intrinsics have throwing desktop bodies. `PspImport` names a PSP SDK, newlib or compiler-runtime symbol, while `PspExport` supplies the link name expected by the former C callers. Integer, reference and pointer words use the Allegrex EABI, including stack arguments after the eighth word. The variadic libc calls use only integer words and pointers. The SDK libraries still provide GU, GE, display, controller, kernel and libc code.

`PspModule` supplies the startup settings and produces the PRX module section with its linker relocations. It preserves the user/VFPU thread attributes, 512 KiB main stack and 12 MiB heap. `PspStorage` declares aligned native blocks and optional read-only bytes. The exit callback runs on the SDK callback thread. The assembly entry calls newlib's `setjmp` directly with a 92-byte aligned buffer. A platform failure logs through the same route, then unwinds via `longjmp`. The main thread closes the log and waits for the exit callback.

Scalar memory intrinsics implement little-endian reads and writes, symbol addresses, typed address conversion and an indirect two-argument call for generated MIPS. Array allocation uses zeroed libc storage with the existing 16-byte header, linked list and payload-only byte accounting. The input array survives reset. The hot C accessor remains one always-inline function. For translated `.Length`, its zero-size mode returns the address of the checked length field, which lets GCC fold the access without an AOT call. Element accesses use a positive `sizeof`. The checked array-length routine is also implemented in C# for platform callers.

Code publication keeps the fixed method table, 64-byte code alignment and explicit data-cache writeback and instruction-cache invalidation. JIT entry and exit helpers check native frame pointers before converting them to portable slot indices. The two element trampolines inline the existing portable validation at their AOT call sites. The standalone hot-class partition stays in C. The platform preserves file handling, UTF-16 surrogate replacement, real frame timing, the deterministic guest clock and the final-frame Start input.

M4b keeps the 8888 colour and float XYZ vertex format. The integer-to-float store intrinsic lowers to `mtc1`, `cvt.s.w` and `swc1`. Display lists and vertex pools live in aligned native storage or SDK-managed list memory until GE completion. The renderer preserves vblank pacing, buffer pre-clears, VRAM-relative offsets, Bresenham ordering and the console grid's scroll and repaint behavior. The grid stores only character cells because this bridge uses the default white console colour. Its font stores the horizontal runs from the shared 8×8 ASCII bitmap. Each glyph entry holds a count and offset, followed by packed row, start and end coordinates. BMP capture uses the GE transfer path in both stages to keep PPSSPP readback coherent with rendered frames.

## PSP gates

The all-C reference was rebuilt first. Both 600-frame cubes and 24 fixtures matched strict v3 at 26/26. The four first/last BMPs were archived from that build. Both engines produced identical first-frame hashes and identical last-frame hashes. P50 uses sorted `work_us` from frames 2–600, taking the floor percentile. The limits are 4,759 µs JIT and 40,422 µs interpreter.

| Build | Strict v3 | Pixel files matching | JIT p50 µs | Interpreter p50 µs | Speed gate |
| --- | ---: | ---: | ---: | ---: | --- |
| All-C reference | 26/26 | 4/4 | 4,712 | 40,022 | Reference |
| M4a template platform | 26/26 | 4/4 | 6,864 | 39,323 | Fail |
| M4a IR and small helper inlining | 26/26 | 4/4 | 5,905 | 39,169 | Fail |
| M4a checked header access and validation inlining | 26/26 | 4/4 | 5,483 | 38,574 | Fail |
| M4a terminal failure paths and folded offsets | 26/26 | 4/4 | 5,003 | 38,573 | Fail |
| M4a direct symbolic loads and dominated bounds checks | 26/26 | 4/4 | 4,796 | 38,573 | Fail |
| M4a argument moves and load delay slots | 26/26 | 4/4 | 4,673 | 38,573 | Pass |
| M4b C# renderer and controller | 26/26 | 4/4 | 4,561 | 38,460 | Pass |

The external array-length call forced GCC to spill and reload values in object validation. Routing C length reads through the inline checked accessor recovered much of that cost. The AOT compiler then pruned paths after the non-returning PSP failure routines, reused validated addresses and bounded indices, and folded signed offsets into memory operands. Leaf argument homes avoid entry moves. Delay slots can carry non-trapping arithmetic before a failure edge or the high half of a global address when the next block has only that predecessor. The verifier checks the CIL and the transformed IR. The platform-specific changes preserve the existing core compiler path.

## Negative controls

I patched `Host_Line` in build-only assembly copies to change the fifth EABI argument, the colour. Both 600-frame JIT cubes passed the normal geometry check and matched all 1,357 canonical v3 cube lines. Both first and last BMPs failed the pixel gate in each stage. The two renderers produced identical altered images. The first control, a clear-colour change, produced no image difference. Shifting a line endpoint was caught on frame 1 by the existing geometry gate, so the final control used line colour to exercise the pixel check directly.

## C inputs and linkage

The M4b make output compiles one C translation unit, `runtime.c`, and assembles `aot.s`. The repository-owned C dependency listing is `runtime.o: runtime.c hot-support.h aot.layout.h`.

| M4b C input | Lines | Purpose |
| --- | ---: | --- |
| `runtime.c` | 1,972 | cs-to-c output with the 53 hot method bodies, shared type declarations and data |
| `hot-support.h` | 48 | Checked inline `pvm_at`, array layout and C declarations for AOT exports |
| `aot.layout.h` | 81 | Generated compile-time ABI layout assertions |

M4a additionally compiles the 14-line `legacy-renderer.c` adapter against the shared 500-line `native/prl_psp.h` and its native dependencies. M4b retires the adapter from its link. It has no include dependency on the shared PSP headers `runtime/psp-v/host.h` and `native/prl_psp.h`. The build links the SDK libraries and PRX support object as prebuilt binaries.

The M4a and M4b objects contain 181 and 200 AOT methods, including 51 and 70 platform bodies respectively. Their symbol lists matched the compiler manifests plus PSP startup symbols. ELF `.text` was 300,244 bytes for M4a and 300,052 for M4b. The M4b JIT stream passed the relocation-aware comparison across 152 methods and 122,635 words. All 16,792 differences were expected addresses. The comparison used a symbol alias for the C# method slot table in the capture's symbol map.

## Desktop and evidence

Both stages passed the Release `ProLang.Mips` build with zero warnings and errors, `test.ps1`, and `golden.ps1 -Check -SkipBuild` at 27/27. `--verify-all` compiled 183/183 portable bodies, and the default M2 assembler output matched its pre-M4 file byte for byte.

`build-hybrid.ps1` selects M4b by default and accepts `-Stage M4a` to reproduce the transition. `test-hybrid.ps1` runs the existing PSP harness, records both cube logs and images, checks the speed and pixel gates, and compares strict v3. Baselines, captures, per-stage logs, `c-dependencies.txt`, `c-lines.txt`, disassemblies and symbol maps are under `artifacts/mips-cs/aot-m4/`.

PSP verification used PPSSPP. A physical PSP run and interactive controller validation remain outside this report's measurements. The experiment ends with the approved hybrid partition. The prior entry points still provide the default and all-C builds.

## Restoration

I rebuilt and reinstalled the all-C EBOOT and reran both 600-frame cubes and both fixture sets. The restored EBOOT passed strict v3 **26/26**, matched all **4/4** BMPs and returned to **4,712 µs JIT** and **40,022 µs interpreter**. Its SHA-256 is 4165771260A9B4E7D9393B2E2103E173600309A0986697B9854F9B3380F907F3.
