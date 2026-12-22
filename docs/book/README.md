# The ProLang Native Compiler Book

> **Scope and Ground Truth:** This book documents **every language feature, lowering rule, target-independent IR opcode, register-allocation pass, backend encoding, runtime subsystem, and binary container** implemented by the self-hosted native ProLang compiler (**`prolangc`**, source in `compiler/*.prl` and `std/runtime/*.prl`).
>
> Every IR listing, `.prldbg` debug map, `.prlir` dump, and x86-64 disassembly block in this book was captured verbatim by running the self-hosted `prolangc-native.exe` binary. Where the native compiler has target-specific behavior (such as Windows x86-64 PE vs. COFF/ELF64 object vs. MIPS32/Allegrex), or features not supported on MIPS32, those boundaries are documented explicitly.

---

## Compiler Pipeline at a Glance

```mermaid
flowchart LR
    Src["Source (.prl) & prolang.json"] --> Loader["Import & Package Loader (loader.prl)"]
    Loader --> Lex["Lexer (token.prl)"]
    Lex --> Parse["Recursive-Descent Parser (parser.prl)"]
    Parse --> AST["Arena AST: ScProgram (ast.prl)"]
    AST --> Attr["Attribute Validation & Metadata (attr_check.prl)"]
    Attr --> Lower["AST -> IR Lowering (ir_lower*.prl)"]
    Lower --> IR["Target-Independent IR: ScIrModule (ir.prl)"]
    IR -->|"--emit-ir / --listing"| TextIR["Textual IR (.prlir)"]
    IR --> RegAlloc["Linear-Scan RegAlloc (ir_regalloc.prl)"]
    IR -->|"--debug"| Live["Backward-DFS Liveness (ir_liveness.prl)"]
    RegAlloc --> X64["x86-64 Backend (x64_backend.prl)"]
    RegAlloc --> MIPS["MIPS32/Allegrex Backend (mips_backend.prl)"]
    Live --> X64
    X64 --> PE["PE32+ .exe (pe_writer.prl) + .prldbg"]
    X64 --> COFF["COFF .obj (coff_writer.prl)"]
    X64 --> ELF64["ELF64 .o (elf64_writer.prl)"]
    MIPS --> ELF32["ELF32-LE .o (elf_writer.prl)"]
    MIPS --> VM["Built-in MIPS VM (mips_vm.prl)"]
```

---

## Table of Contents

| Chapter | Title | What You Will Learn |
| --- | --- | --- |
| **1** | [Setup, Bootstrap & Toolchain](01-setup-and-toolchain.md) | Prerequisites, Stage-0 → Stage-1 → Stage-2 → Stage-3 SHA-256 fixpoint bootstrap, complete `prolangc` CLI, `prolang.json` packages, native dependencies, and multi-file/runtime loading. |
| **2** | [Lexical Structure, Grammar & Arena AST](02-lexical-and-syntax-structure.md) | Comments, integers, pure-integer deterministic IEEE-754 floats, strings & raw `"""` strings, ASCII `char`, all 27 keywords, operator precedence, nested generic `>>` splitting, parser limits, and `ScProgram` arenas. |
| **3** | [Types & Memory Layout](03-types-and-memory-layout.md) | All 19 `ScTypeKind`s + `Task<T>`, numeric promotion ranks, `enum`, natural vs. `@[packed]` `struct`, GC-allocated `class`, fixed arrays, slices, pointers, function values, managed strings, and real IR dumps. |
| **4** | [Expressions, Places & Control Flow](04-expressions-and-control-flow.md) | Places & `analyze_addr_taken`, `hold()` aliasing safety, short-circuit `&&`/`||`, `if`/`elif`/`else`, `while`, inclusive `for`, `break`/`continue`, cold trap blocks, and managed vs. object-mode string IR. |
| **5** | [Functions, Methods, Generics & FFI](05-functions-methods-generics-and-ffi.md) | `imp` methods, demand-driven monomorphization (`name$T`, `name$K$V`), `sret` & slice dual-return calling conventions, function pointers, `@[extern]`, `@[psp_import]`, inline `asm`, type arguments worked out from calls, questions about types, loops over fields, and all 57 builtins (x86-64 vs. MIPS). |
| **6** | [Attributes & Reflection-Free Metadata](06-attributes-and-metadata.md) | Built-in compiler attributes, declarative `attribute` definitions, `@[attribute_usage]`, compile-time constant evaluation, target/repeatability validation, and constant-folded vs. static-dispatch query IR. |
| **7** | [Async Functions & Stackless State Machines](07-async-and-state-machines.md) | `async func`, `await`, the uniform 24-byte `Task<T>` header, AST await-hoisting, heap frame layout & GC roots, forward-only `$poll` dispatchers, `async main()`, `block_on`/`spawn`/`yield_now`, the wake-driven scheduler, and `std/async`. |
| **8** | [Target-Independent Native IR Reference](08-native-ir-reference.md) | Exhaustive reference of all 53 `ScIrOp` opcodes (`0..52`), condition codes, extensions, traps, inline asm ops, debug markers, `vnorm` bitmask propagation, single-assignment retargeting, and textual `.prlir` formatting. |
| **9** | [Register Allocation & Debugger Liveness](09-register-allocation-and-liveness.md) | Four-pass target-independent linear-scan allocator (`temp_pool`, `callee_pool`, loop weights 1/8/64/512, loop interval extension, coalescing hints, spill slot reuse) and backward-DFS exact `--debug` liveness. |
| **10** | [Backends, Binary Containers & Native Runtime](10-backends-containers-and-runtime.md) | x86-64 Win64/SysV codegen, SSE2 floats, `__prl_chkstk`, zero-CRT Win64 runtime & `.data[0..255]`, pure-ProLang conservative mark-and-sweep GC & regions, MIPS32/Allegrex codegen & VM, and PE32+/COFF/ELF64/ELF32 writers. |
| **11** | [Debugging, Listings, Formatting & Running](11-debugging-listings-and-running.md) | Running PE32+ executables and the MIPS VM, `--disasm` & stream validators, `--debug` and `--listing`, complete `.prldbg` v2 and `.prlir` anatomy, `prolangc format`, and compiler diagnostics. |

---

## Source Map of `compiler/`

| File | Responsibility |
| --- | --- |
| `compiler/cli.prl` | Entry point `main(args: [string])` and subcommands (`build`, `deps`, `format`, `disasm`, `run`, `version`, `help`). |
| `compiler/main.prl` | Single-file MIPS pipeline runner (`sc_run_pipeline`) used by `prolangc run <file.prl>`. |
| `compiler/loader.prl` | Recursive `import` resolver, package boundary enforcement, native dependency binding, deferred `runtime/` loading. |
| `compiler/target.prl` | Target architecture parsing and `.text` extractors for PE32+, AMD64 COFF, ELF64 x86-64, and ELF32 MIPS. |
| `compiler/token.prl` | Lexer (`sc_lex`) and pure-integer base-$2^{30}$ IEEE-754 decimal float parser. |
| `compiler/ast.prl` | Flat arena AST (`ScProgram`), 19 `ScTypeKind`s, 57 `ScBuiltinKind`s, type validation, and `Task<T>` synthesis. |
| `compiler/parser.prl` | Recursive-descent and precedence-climbing parser with nesting depth (256) and `elif` (4096) guards. |
| `compiler/attr_check.prl` | Custom `attribute` validation, constant expression evaluator, and metadata collection (`ScAttrMeta`). |
| `compiler/ir.prl` | Target-independent IR (`ScIrOp` 0..52, `ScIrModule`, `ScIrFunc`), textual dumper (`sc_ir_dump_module`), UTF-8 literal byte encoder. |
| `compiler/ir_lower.prl` | Core AST → IR lowering: types, layout, type inference, `vnorm` elision, globals, functions, statements. |
| `compiler/ir_lower_expr.prl` | Expression lowering, place addressing, `analyze_addr_taken`, `hold()`, binary/comparison/short-circuit/string ops. |
| `compiler/ir_lower_call.prl` | Direct/indirect/method/static calls, monomorphization queue, all 57 builtins, attribute query folding & dispatchers. |
| `compiler/ir_lower_async.prl` | AST await-hoisting, stackless `Task<T>` state-machine synthesis, `async main()` wrapper, calls into the scheduler `std/runtime/async.prl`. |
| `compiler/ir_lower_debug.prl` | `--debug` frame-housed locals, per-statement trap flushing, `IR_DBG` markers, and debug type/symbol registration. |
| `compiler/ir_regalloc.prl` | Target-independent linear-scan register allocator (`ScIrRegAlloc`). |
| `compiler/ir_liveness.prl` | Backward-DFS per-vreg exact liveness for `--debug` `.prldbg` output (`ScIrLiveness`). |
| `compiler/x64_backend.prl` | x86-64 instruction selection, Win64 & SysV ABIs, SSE2 floats, RIP-relative patching, and `.prldbg` code offsets. |
| `compiler/x64_runtime.prl` | Zero-CRT Windows x64 assembly runtime (`_start`, `__prl_chkstk`, traps, console/file I/O, argv parser) and `.data` offsets. |
| `compiler/x64_gc.prl` | Minimal Win64 callee-saved register-spill trampoline `__prl_gc_collect` into `std/runtime/gc.prl`. |
| `compiler/mips_backend.prl` | MIPS32r1 + PSP Allegrex instruction selection, o32 ABI, delay slots, and PSP NID stubs. |
| `compiler/mips_vm.prl` | Pure-ProLang MIPS32r1 + Allegrex instruction-set simulator (`ScMipsVm`). |
| `compiler/pe_writer.prl` | Direct Windows PE32+ executable writer (`.text`, `.rdata`, `.data`, `.reloc`, zero external linker). |
| `compiler/coff_writer.prl` | AMD64 COFF `.obj` relocatable object writer. |
| `compiler/elf64_writer.prl` | ELF64-LE `EM_X86_64` `.o` relocatable object writer (System V ABI). |
| `compiler/elf_writer.prl` | ELF32-LE `EM_MIPS` `.o` relocatable object writer with `.sceNid.table`. |
| `compiler/debug_info.prl` | In-memory debug metadata records (`ScDebugInfo`). |
| `compiler/debug_writer.prl` | `.prldbg` v2 sidecar text renderer (`sc_dbg_render`). |

---

**Start reading:** [Chapter 1: Setup, Bootstrap & Toolchain →](01-setup-and-toolchain.md)
