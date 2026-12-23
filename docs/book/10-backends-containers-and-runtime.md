# Chapter 10: Backends, Binary Containers & Native Runtime

[← Chapter 9: Register Allocation & Debugger Liveness](09-register-allocation-and-liveness.md) | [Table of Contents](README.md) | [Next: Chapter 11 — Debugging, Listings, Formatting & Running →](11-debugging-listings-and-running.md)

---

## 10.1 x86-64 Backend (`compiler/x64_backend.prl`)

`X64Backend` consumes `IrModule` and emits raw x86-64 machine bytes into `X64Output.code` via `std/x64/enc.prl` without any external assembler.

### Calling Conventions Supported

| Property | Windows x64 (`ABI_WIN64`) | System V AMD64 (`ABI_SYSV`) |
| --- | --- | --- |
| Integer/Pointer Args | `RCX`, `RDX`, `R8`, `R9`, then `[RSP+32+8*(i-4)]` | `RDI`, `RSI`, `RDX`, `RCX`, `R8`, `R9`, then `[RSP+8*k]` |
| Float Args (`f32`/`f64`) | Positional `XMM0`–`XMM3` (slot `i` uses `XMMi` via `movd`/`movq`), stack beyond 4 | Separate counter `XMM0`–`XMM7`, stack beyond 8; `RAX` = XMM count for `CALL_EXTERN` |
| Return Values | `RAX` (and `RDX` for slice length); `XMM0` for `f32`/`f64` | `RAX` (and `RDX` for slice length); `XMM0` for `f32`/`f64` |
| Shadow Space | 32 bytes allocated whenever function has any `IR_CALL`, `IR_CALL_IND`, or `IR_TRAP` | 0 bytes |
| Callee-Saved Pool | `RBX`, `RSI`, `RDI`, `R14`, `R15`, `R12`, `R13` | `RBX`, `R14`, `R15`, `R12`, `R13` |

### Stack Frame Layout & Guard-Page Probing (`__prl_chkstk`)

Every x86-64 function establishes a standard `RBP` frame (`push rbp; mov rbp, rsp`), growing downward from `RBP`:

```text
  [rbp + 8]    return address
  [rbp + 0]    saved caller rbp
  [rbp - 8 ..] saved callee-saved registers (only those with reg_used[r] == 1)
  ...          frame objects (structs, fixed arrays, address-taken / --debug locals)
  ...          linear-scan spill slots (8 bytes each, starting at -spill_base - 8)
  ...          outgoing stack arguments (+ 32-byte Win64 shadow space)
  [rsp]        16-byte aligned before every call
```

In PE executables, whenever `frame_size >= 4096` bytes, the prologue loads `RAX = frame_size` and calls `__prl_chkstk` (`compiler/x64_runtime.prl`), which probes every 4 KB guard page downward (`sub r10, 4096; mov rax, [r10]`) before executing `sub rsp, rax` — preventing silent stack-overflow crashes on Windows!

### Instruction Selection Highlights

- **Strength reduction:** `IR_ADD` with non-zero immediate into a different destination register emits `lea rd, [ra + imm]`; `IR_MUL` by $2^k$ emits `shl rd, k`; `IR_BR` against `#0` emits `test ra, ra`.
- **Division by constants:** `IR_DIVS`/`IR_DIVU`/`IR_REMS`/`IR_REMU` with an immediate above 1 never divide (`emit_divide_const`). Powers of two become shifts and masks; for every other `d` the quotient is the upper part of a product with a number just above $2^p / d$ (Granlund and Montgomery), computed bit by bit in the compiler by `x64_reciprocal`. `tests/runtime` compares the results with the processor's own division.
- **SSE2 floating-point:** Because vregs are general-purpose words, each float op moves operands into `XMM0`/`XMM1` via `movd`/`movq`, runs scalar SSE2 (`addss`/`addsd`, `subss`/`subsd`, `mulss`/`mulsd`, `divss`/`divsd`, `ucomiss`/`ucomisd`, `cvtsi2ss`/`cvtsi2sd`, `cvttss2si`/`cvttsd2si`, `cvtss2sd`/`cvtsd2ss`), and moves the result bit pattern back via `movd`/`movq`.
- **Two-pass relocation patching:** Internal label jumps (`PATCH_LABEL`), internal calls (`PATCH_CALL`), and function pointers (`PATCH_FUNC_RIP`) are patched immediately at the end of `emit_module`. External IAT calls (`PATCH_IAT`), `.rdata` string references (`PATCH_RDATA`), and `.data` global references (`PATCH_DATA`) are patched by `pe_writer.prl` (or emitted as COFF/ELF64 relocations by `coff_writer.prl`/`elf64_writer.prl`).

---

## 10.2 Zero-CRT Windows x64 Runtime (`x64_runtime.prl`, `x64_gc.prl`, `std/runtime/`)

Every PE32+ executable emitted by `prolangc` is **100% self-contained** against `kernel32.dll` (17 baseline imports: `ExitProcess`, `GetStdHandle`, `WriteFile`, `VirtualAlloc`, `VirtualFree`, `CreateFileA`, `ReadFile`, `GetFileSizeEx`, `CloseHandle`, `GetFileAttributesA`, `GetCommandLineA`, `Sleep`, `SetConsoleCursorInfo`, `SetConsoleCursorPosition`, `SetConsoleTextAttribute`, `PeekConsoleInputA`, `ReadConsoleInputA`).

### Reserved `.data[0..255]` Runtime Control Block (`X64RtDataOff`)

```text
Offset   Field                   Used By
─────────────────────────────────────────────────────────────────────────
0..40    Legacy/reserved bump & heap range slots
48       RT_GC_STACK_TOP         Written by _start with initial RSP
56       RT_GC_GLOBALS_START     Written by _start with &.data[256]
64       RT_GC_GLOBALS_END       Written by _start with &.data[user_data_end]
72..120  Reserved GC/region slots
128..255 RT_GC_FREELISTS         16 segregated free-list heads (16 × 8 bytes)
256..    User globals            Scanned as conservative GC roots
         (then runtime globals marked @[gc_root]: the async run queue)
user_data_end..  Other runtime globals (`std/runtime/*.prl`) — NOT scanned as GC roots!
```

### Startup Sequence (`_start`)

1. Aligns `RSP` (`sub rsp, 40`).
2. Stores `RSP` → `.data[48]`, `&.data[256]` → `.data[56]`, `&.data[user_data_end]` → `.data[64]`.
3. Calls `__prl_init_globals` (if the program has globals with initializers).
4. If `main` accepts `args: [string]`, calls `__prl_parse_argv` (parsing `GetCommandLineA` with quote handling into a managed slice `(RCX = ptr, RDX = len)`).
5. Calls `main`, moves return code to `RCX`, invokes `kernel32.dll!ExitProcess`, and ends with `int3`.

### Pure-ProLang Allocator, Conservative GC & Scoped Regions (`std/runtime/gc.prl` + `x64_gc.prl`)

Almost the entire memory manager is written in ordinary ProLang inside `std/runtime/gc.prl` and compiled through the same IR pipeline:
- **4 MB normal chunks (`CHUNK_SIZE = 4194304`):** `VirtualAlloc` header (64 bytes) + 32 KB granule start-bit bitmap (1 bit per 16-byte granule, enabling $O(1)$ interior-pointer resolution!) + objects starting at `+32832`.
- **16-byte object header (`[payload - 16]`):** `[hdr+0] = total_block_size | flags` (`MARK=1`, `FREE=2`, `LARGE=4`, `ATOMIC=8`); `[hdr+8] = next_free`.
- **The open area:** small objects are taken from one stretch of zeroed memory by moving its start (`__prl_rt_bump_cur`), without searching or counting. It is a new chunk, or a piece of up to 32 KB of a run of dead objects, zeroed when it is opened. What is left of it is closed with a free block before the heap is walked.
- **16 segregated free lists** (`.data[128..255]`): buckets for `32, 48, 64, 96, 128, 192, 256, 384, 512, 1024, 2048, 4096, 8192, 16384, 32768, >32768` bytes; allocations `>= 512 KB` (`LARGE_THRESHOLD`) get dedicated `VirtualAlloc` chunks freed back via `VirtualFree` on sweep.
- **Assembly trampoline (`compiler/x64_gc.prl`):** Only `__prl_gc_collect` stays in assembly (~20 instructions) because it must push Win64 callee-saved registers (`RBX, RSI, RDI, R12..R15, RBP`) onto the stack and pass `RCX = RSP` (`stack_low`) and `RDX = &.data[0]` to `__prl_gc_collect_impl`.
- **Conservative mark-and-sweep:** Scans `[stack_low, RT_GC_STACK_TOP)`, `[RT_GC_GLOBALS_START, RT_GC_GLOBALS_END)`, and any active scoped region slab; skips payload scanning on `OBJ_FLAG_ATOMIC` objects (strings, primitive slices); sweeps unmarked blocks onto coalesced free lists. Chunks without a living object stay as far as the memory allocated until the next collection needs them (`max(8 MB, 2 * live bytes)`); the others go back to Windows.
- **Scoped regions (`region_begin()` / `region_end()`):** Fast arena bump allocation released in bulk on `region_end()`.
- **Request arenas (`std/runtime/arena.prl`, `compiler/ir_arena.prl`):** `__prl_arena_begin` notes where the open area starts, `__prl_arena_end` moves it back there. In a program that has them, every `IR_STORE` and `IR_COPY` that may put a heap address into memory that outlives the function gets a compare with the arena's bounds; the first address that leaves it calls `__prl_arena_stored` / `__prl_arena_copied` (`x64_gc.prl`), which ends the arena, so that everything in it stays for the collector. See [memory.md](../architecture/memory.md).

---

## 10.3 MIPS32 / PSP Allegrex Backend (`mips_backend.prl`) & Built-in VM (`mips_vm.prl`)

### MIPS32 Backend

- Emits pure **MIPS32r1** instructions for general code plus **PSP Allegrex** opcodes (`ext`, `ins`, `rotr`, `rotrv`, `wsbw`, `wsbh`, `seb`, `seh`, `bitrev`, `clz`, `clo`, `min`, `max`, `madd`, `msub`) solely for `IR_INTRIN`.
- **o32 ABI:** `$a0`–`$a3` + caller stack `[4*i($sp)]`, return in `$v0` (`$v1` for slice length), `$t0`–`$t7` temps, `$s0`–`$s7` callee-saved, `$ra` saved only when `has_call` is true.
- Every branch/jump is followed by a `nop` delay slot except epilogue `jr $ra`, whose delay slot adjusts `$sp`.
- Unaligned struct copies (`IR_COPY`/`IR_ZERO`) use `lwl`/`lwr` + `swl`/`swr`.
- Runtime traps emit `break <code>`: `1` = bounds, `2` = slice, `3` = str_index, `4` = no_arm, `6` = div_overflow, `7` = div_zero (`0` = inline `asm { "break" }`).

### Explicit MIPS32 Backend Boundaries (Documented Strictly from Source)

Unlike the x86-64 backend, `mips_backend.prl` currently:
- Does **not** support mutable `global` variables (`IR_LEA_DATA` reports an error).
- Does **not** support 64-bit integers (`int64` / `uint64`), floating-point IR (`IR_FADD..IR_F64_TO_F32`), `IR_CONST64`, `IR_LEA_FUNC`, `IR_CALL_IND`, `IR_DBG`, or `async` / `Task<T>`.
- Does **not** load `std/runtime/gc.prl` or `std/runtime/string.prl`.

### Built-in MIPS/Allegrex VM (`compiler/mips_vm.prl`)

`MipsVm` executes emitted MIPS32 + Allegrex machine code directly via `std/mips/disasm.prl`:
- 32 GPRs (`$sp = $fp = 0x0000F000`, `$ra = 0xFFFFFFFC` halt sentinel), `HI`/`LO`, 64 KB simulated RAM, `.rodata` mapped at `base_pc + 0x00100000`, accurate branch delay-slot execution, and a 200,000-step safety limit.

---

## 10.4 Binary Container Writers

| Container | Writer File | Sections & Key Details |
| --- | --- | --- |
| **Windows PE32+ `.exe`** | `pe_writer.prl` | DOS header (`e_lfanew = 0x80`), PE32+ Optional Header (`0x020B`, `ImageBase = 0x140000000`, `Subsystem = CUI (3)`, ASLR/DEP flags `0x0160`, `8 MB` stack reserve), `.text` (`0x1000`), `.rdata` (strings + IAT + ILT + IDT + DLL names + Hint/Names), optional `.data` (zero-filled on disk, populated by `__prl_init_globals`), `.reloc` (12-byte minimal ASLR block). |
| **Windows COFF `.obj`** | `coff_writer.prl` | AMD64 (`0x8664`), 2 sections (`.text`, `.rdata` — no `.data`), `IMAGE_REL_AMD64_REL32` (type `4`) with in-place `.rdata` addends, 18-byte symbol records + long-name string table. |
| **Linux ELF64 `.o`** | `elf64_writer.prl` | `ET_REL`, `EM_X86_64` (`62`), 8 sections: null, `.text`, `.rodata`, `.rela.text`, `.symtab` (locals before globals, `sh_info = first_global_idx`), `.strtab`, `.shstrtab`, `.note.GNU-stack` (non-executable stack). No `.data`. |
| **MIPS ELF32 `.o`** | `elf_writer.prl` | `ET_REL`, `EM_MIPS` (`8`), `EF_MIPS_ARCH_32R2 \| EF_MIPS_ABI_O32 \| EF_MIPS_NOREORDER` (`0x70001001`), `.text`, `.rel.text` (`R_MIPS_26`), `.shstrtab`, `.symtab`, `.strtab`, `.sceNid.table` (8-byte `(nid, offset)` PSP import table), and optional `.rodata`. |

---

**Next:** [Chapter 11: Debugging, Listings, Formatting & Running →](11-debugging-listings-and-running.md)
