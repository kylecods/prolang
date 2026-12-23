# Native IR (`compiler/ir*.prl`)

The self-hosted compiler (`prolangc`, `compiler/*.prl`) lowers every program to one
target-independent intermediate representation before any machine code is produced:

```
source -> token.prl -> parser.prl -> Program (untyped AST)
       -> ir_lower*.prl    (types, inference, generics, layout, diagnostics)   -> IrModule
       -> ir_regalloc.prl  (live intervals + linear scan, shared)
       -> x64_backend.prl  (x86-64 selection)            -> X64Output  -> PE / COFF / ELF64
       -> mips_backend.prl (MIPS32r1 / Allegrex selection) -> MipsOutput -> ELF32 / VM
```

Everything that depends on the *language* lives in the lowering (`ir_lower.prl`,
`ir_lower_expr.prl`, `ir_lower_call.prl` — one `IrLower` class split across three files)
exactly once. A backend only knows its registers, its ABI and how to encode ~40 IR operations,
so a language feature or a diagnostic is written once and every target gets it. There is no
other code generator: both targets are reached only through the IR.

`prolangc build <file> --emit-ir` prints the IR of a program for either target.

## Why

A code generator that walks the AST and emits machine code directly has to carry its own copy
of type inference, struct layout, monomorphization, bounds checks and diagnostics, and two of
them drift apart. Runtime helpers written as hand-assembled x86-64 have the same problem one
level down: a second target needs a second hand-written runtime. The IR removes the first
duplication, and compiling the runtime from ProLang source through the IR removes the second.

## The IR

A module (`IrModule`) is a list of functions plus read-only data, a global data layout and an
import table. A function (`IrFunc`) is a flat list of instructions over **virtual registers**.

- Every virtual register is one machine word (8 bytes on x86-64, 4 on MIPS32). There are no
  floats in `prolangc`.
- The IR is not SSA: a local variable is one virtual register that is assigned many times.
  Temporaries are assigned once.
- Control flow is `IR_LABEL` / `IR_JMP` / `IR_BR` (fused compare-and-branch). Definitions always
  precede uses in instruction order, and the only backward branches are loop back-edges, which is
  what lets the allocator use plain linear scan over live intervals.
- Aggregates never live in virtual registers. A value struct or fixed array is a **frame
  object** (`IR_LEA_FRAME`) and expressions of those types evaluate to its address. A slice is
  two virtual registers (pointer, length); in memory it is two words.
- Sub-word integers are kept *normalized* in their register (`int` sign-extended, `uint32`
  zero-extended, ...). Arithmetic is word-sized and followed by an explicit `IR_EXT`; lowering
  tracks which normalizations a value already satisfies and elides the `IR_EXT` when it can.
- Run-time failures are ordinary control flow: lowering emits the compare, branches to a cold
  per-function label and places an `IR_TRAP` there (bounds, slice bounds, string index, division
  by zero, division overflow, a `switch` without an arm for its value). x86-64 turns a trap into a jump to a runtime thunk that prints the
  message and exits 1; MIPS turns it into a `break` with the trap's code, which the VM reports.

| Group | Operations |
|---|---|
| Values | `IR_CONST`, `IR_MOV`, `IR_PARAM`, `IR_LEA_FRAME`, `IR_LEA_RDATA`, `IR_LEA_DATA` |
| Arithmetic | `IR_ADD SUB MUL AND OR XOR SHL SHR SAR`, `IR_DIVS DIVU REMS REMU`, `IR_NEG`, `IR_NOT`, `IR_EXT`, `IR_SETCC` |
| Memory | `IR_LOAD`, `IR_STORE` (size + signedness), `IR_COPY`, `IR_ZERO` (constant size) |
| Control | `IR_LABEL`, `IR_JMP`, `IR_BR`, `IR_CALL`, `IR_RET`, `IR_TRAP` |
| Target hooks | `IR_INTRIN` (the Allegrex bit-field intrinsics), `IR_ASM` (`nop`, `sync`, `int3` / `break`) |

The second operand of arithmetic, `IR_BR` and `IR_SETCC` is either a virtual register or a
32-bit immediate.

`compiler/ir_arena.prl` is a pass over finished functions that marks an `IR_STORE` or `IR_COPY` as
guarded (`aux2 = 1`). The x86-64 backend runs it only for programs that contain `__prl_arena_begin`, and
then emits a check that ends the current arena when an address in it is stored outside; see
[memory.md](memory.md). Every other program and target gets the code it would without it.

`IR_INTRIN` is the one place a target shows through. Lowering emits it only when the operation
maps to a single instruction on the target (MIPS/Allegrex `ext`, `ins`, `rotr`, `seb`, `clz`,
...; x86-64 `bsr` for count-leading-zeros) and carries literal operands — a bit-field position
and size, a rotate amount — as a payload rather than as registers. Everywhere else, including
`allegrex_ext` / `allegrex_ins` with a position or size only known at run time, the same
intrinsic is lowered to ordinary shifts and masks, so both targets compute the same value.

### Calling convention as seen by the IR

A call passes word-sized arguments in order; the backend maps argument *i* to the target ABI
(Win64, System V or MIPS o32). Lowering makes the language-level conventions explicit so
backends never see them:

- a slice argument is two arguments (pointer, length); a slice result is two results;
- a value struct argument is passed by address and copied by the callee;
- a value struct result is written through a hidden first argument (sret).

## Register allocation (`ir_regalloc.prl`)

`IrRegAlloc` is shared by both backends. A backend describes its registers — a pool that
survives calls and a pool that does not — and gets back a register or a frame slot for every
virtual register. It computes one live interval per virtual register (extended across loop
back-edges), then runs linear scan:

- intervals that cross a call get a callee-saved register;
- intervals that do not cross a call prefer the caller-saved temporaries;
- a value is steered towards the register its operand already occupies, which removes most moves;
- everything else is spilled to a frame slot, lowest loop-weighted use count first, and slots
  are reused once their interval ends.

A location is fixed for the whole life of a virtual register, so no code is needed at block
boundaries.

## Backends

| | x86-64 (`x64_backend.prl`) | MIPS32 / Allegrex (`mips_backend.prl`) |
|---|---|---|
| Callee-saved pool | `RBX RSI RDI R12..R15` (Win64), `RBX R12..R15` (System V) | `$s0..$s7` |
| Temporaries | `R10 R11` | `$t0..$t7` |
| Selector scratch, never allocated | `RAX RCX RDX R8 R9` | `$v0 $v1 $at $t8 $t9` |
| Arguments | ABI registers, then stack | `$a0..$a3`, then `4*i($sp)` |
| Frame | `RBP`-based; frames of 4096 bytes or more are probed through `__prl_chkstk` | `$sp`-relative, no frame pointer |

In both, allocatable registers and argument registers are disjoint, so argument set-up and
parameter homing need no parallel-move resolution, and the frame size is known before the first
instruction is emitted.

On x86-64 the conservative GC scans the stack and the callee-saved registers spilled by the
`__prl_gc_collect` trampoline, which is exactly the set of places a live managed pointer can be
at a call.

MIPS specifics:

- Plain code is MIPS32r1; Allegrex-only instructions appear only for the `allegrex_*`
  intrinsics. Every branch and call has its delay slot filled with `nop`, except the return,
  whose slot restores `$sp`.
- `IR_COPY` and `IR_ZERO` use `lwl`/`lwr`/`swl`/`swr` because an aggregate's alignment is not
  known to the backend. Scalar `IR_LOAD`/`IR_STORE` assume natural alignment; a misaligned
  field of a packed struct would fault on real hardware.
- A machine word is 32 bits, so `int64`/`uint64` are rejected (`64-bit integer types are not
  supported on a 32-bit target`), as are `global` variables (there is no data section in the
  emitted object yet).
- There is no heap or string runtime for MIPS yet. Calls to `__prl_*` helpers become imports
  from `prolang_rt` with `R_MIPS_26` relocations; `string_from_chars` is rejected outright.

## Strings and the runtime

A ProLang string is an immutable sequence of bytes that holds UTF-8. `length()` counts bytes,
`charCode(i)` / `charAt(i)` read one byte, `substring` and `indexOf` work in byte offsets, and a
`char` is one byte — a UTF-8 code unit. Code points are a library concern
([`std/text/utf8`](../../std/text/utf8.prl): decode, step, count, validate, encode, sanitize).

- A string literal means the UTF-8 bytes of its text whichever stage compiled it
  (`push_literal_bytes` in `ir.prl`). A native stage already holds the source as bytes; the
  Stage-1 build running on .NET holds UTF-16 code units and encodes them, so Stage-1 and
  Stage-2 emit byte-identical output for the same source.
- A `char` literal must be a single byte; a non-ASCII character between single quotes is a
  parse error on every stage.
- Natively a managed string is a pointer to its first byte, with the byte length in the 8 bytes
  before it and a NUL after the payload. `.length()`, `.charCode()` and `.charAt()` are inlined
  by the lowering as a load from that header and a checked byte load.

The runtime an executable carries is ProLang source wherever it can be, and that source is part
of the standard library:

| Source | What |
|---|---|
| [`std/runtime/gc.prl`](../../std/runtime/gc.prl) | allocator, conservative mark-and-sweep GC, scoped regions |
| [`std/runtime/string.prl`](../../std/runtime/string.prl) | strings: equality, concatenation, `substring`, `indexOf`, hashing, and the `string(x)` conversions for `int`, `uint32`, `uint64`, `bool` and `char` |
| [`std/runtime/async.prl`](../../std/runtime/async.prl) | the scheduler behind `async` / `await`, in programs that use them |
| `compiler/x64_runtime.prl`, `compiler/x64_gc.prl` (machine code) | the entry point, operating-system calls (console, files, arguments, sleep), the failure path and trap thunks, the stack probe, the `__prl_gc_collect` register-spill trampoline, and the helpers that assembly itself calls (`__prl_memcpy`, `__prl_str_alloc`, `__prl_strlen`, the C-string and byte-slice string constructors) |

For an x86-64 executable the loader (`compiler/loader.prl`) adds `runtime/gc` and
`runtime/string` to the program as if it had imported them, and the backend compiles them
through the IR like user code. A program may import them itself and call the `__prl_*`
functions directly. Two rules make that safe:

- `runtime/` modules are always parsed after everything else, however early they are imported,
  and `Program.runtime_globals_from` records where their globals start. Globals from there on
  are laid out after the program's and are not scanned as GC roots, so the collector never
  mistakes its own bookkeeping for live data. `@[gc_root]` on such a global has it scanned after
  all; the scheduler marks the ones that hold tasks.
- An object file (COFF, ELF64) and MIPS output carry no runtime, so nothing is added for them, but
  for `runtime/async` in x86-64 objects that use async.

Because the runtime is in `std/`, `prolangc` has to find the standard library to build any
executable. `--std <dir>` names it; otherwise the compiler looks for `std/` beside its own
executable and up to two directories above it (the repository layout), then in the working
directory and around the entry file. The copy next to the compiler is preferred because the
runtime and the code the compiler generates call into each other and must match. When no
standard library is found the build stops with `standard library not found: the runtime modules
'runtime/gc' and 'runtime/string' are not in '<dir>' (pass --std <dir>)`.

A package build can pin the standard library instead: a `prolang.json` that lists
`"std": { "path": ... }` among its dependencies names the directory, and optionally the versions
it accepts. See [the package build system](build-system.md).

## Known limits

- Console output and file paths are passed to Windows as bytes: non-ASCII text prints correctly
  only when the console's code page is UTF-8 (65001), and a non-ASCII path is interpreted in the
  process's ANSI code page.
- The .NET reference compiler keeps strings as UTF-16, so a program that looks inside non-ASCII
  text sees different lengths and units there. `std/text/utf8` reads and writes one byte per
  unit on both, which is what its tests rely on, but a non-ASCII literal or file is UTF-16
  units on .NET and UTF-8 bytes natively.
- The remaining machine-code helpers in `x64_runtime.prl` and a 32-bit runtime for MIPS are the
  parts of the runtime not yet written in ProLang.
