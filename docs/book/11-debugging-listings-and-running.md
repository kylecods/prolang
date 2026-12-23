# Chapter 11: Debugging, Listings, Formatting & Running

[← Chapter 10: Backends, Binary Containers & Native Runtime](10-backends-containers-and-runtime.md) | [Table of Contents](README.md)

---

## 11.1 Building & Running Programs

### Windows x86-64 Native Executables

```powershell
# Single file -> native PE32+ executable
artifacts\prolangc\prolangc-native.exe build hello.prl --target x86_64 -o hello.exe
.\hello.exe

# Package (uses prolang.json in <dir> or current directory)
artifacts\prolangc\prolangc-native.exe build path\to\pkg -o app.exe
.\app.exe
```

Before writing **any** binary, `cli::cmd_build` disassembles the entire emitted `.text` buffer (`x64::disasm_bytes` / `mips::disasm_bytes`) and runs the structural stream validator (`x64::validate_stream` / `mips::validate_stream`), aborting if a single unknown or malformed instruction exists.

### MIPS32 / Allegrex Objects & Built-in VM

```powershell
# Compile and execute immediately in the built-in MIPS VM
artifacts\prolangc\prolangc-native.exe build prog.prl --target mips -o prog.o --run

# Or run a .prl, ELF32 .o, or flat .bin directly
artifacts\prolangc\prolangc-native.exe run prog.prl
artifacts\prolangc\prolangc-native.exe run prog.o
```

### Standalone Disassembly & Validation (`prolangc disasm`)

`prolangc disasm` auto-detects PE32+ (`.exe`), AMD64 COFF (`.obj`), ELF64 x86-64 (`.o`), ELF32 MIPS (`.o`), flat binaries, or space-separated MIPS hex words:

```powershell
artifacts\prolangc\prolangc-native.exe disasm app.exe --validate
artifacts\prolangc\prolangc-native.exe disasm prog.o --validate
artifacts\prolangc\prolangc-native.exe disasm 0x2402002A 0x03E00008 0x00000000
```

---

## 11.2 `--debug` and `--listing`: Real End-to-End Walkthrough

Consider `08_dbg.prl`:

```prolang
global g_seed: int = 10

func add_one(x: int) : int
{
    let y: int = x + 1
    return y
}

func main()
{
    let r: int = add_one(g_seed)
    print(r)
}
```

Building with `--debug --listing`:

```powershell
artifacts\prolangc\prolangc-native.exe build 08_dbg.prl --target x86_64 --debug --listing -o 08_dbg.exe
```

Observed verbatim compiler output:

```text
wrote 16896 bytes (PE32+ x86_64 .exe) -> ...\08_dbg.exe
wrote 9726 bytes (debug info) -> ...\08_dbg.exe.prldbg
wrote 36018 bytes (IR) -> ...\08_dbg.exe.prlir
compiled ...\08_dbg.prl: 3340 x86_64 instructions (13257 bytes), 79 symbols, 17 imports, 0 validation errors
```

### What `--debug` Changes vs. `--listing` Alone

- **`--listing` alone:** Leaves the `.exe` machine code **byte-for-byte identical** to a plain build (`build plain` in `.prldbg`), while writing `<out>.prldbg` (function/line/IR-size maps) and `<out>.prlir` (textual IR of every lowered function).
- **`--debug`:** Sets `build debug`, keeps every parameter and named local in its own frame object (`in_memory` returns `true`), flushes cold trap blocks per statement (`dbg_flush_traps`), emits `IR_DBG` markers (`DBG_LINE`, `DBG_CONT`, `DBG_BODY`, `DBG_VAR_ON`, `DBG_VAR_OFF`), and runs backward-DFS vreg liveness (`ir_liveness.prl`).

### Captured `.prlir` Output (`08_dbg.exe.prlir`)

```text
func __prl_init_globals (params 0, vregs 2, frame objects 0)
    ; 08_dbg.prl:1
    const v0 = #10
    lea_data v1 = &data+256
    store [v1+0] = v0 (4)
    ret

func add_one (params 1, vregs 5, frame objects 2)
    param v0 = #0
    storef frame0+0 = v0 (4)
    ; x is in frame0
    ; parameters are in place
    ; 08_dbg.prl:5
    loadf v1 = frame0+0 (4)
    add v2 = v1, #1
    ext v3 = v2 sx32
    storef frame1+0 = v3 (4)
    ; y is in frame1
    ; 08_dbg.prl:6
    loadf v4 = frame1+0 (4)
    ret v4
    ; y goes out of scope
    ret

func main (params 0, vregs 5, frame objects 1)
    ; parameters are in place
    ; 08_dbg.prl:11
    lea_data v0 = &data+256
    load v1 = [v0+0] (4)
    call v2 = add_one(v1)
    storef frame0+0 = v2 (4)
    ; r is in frame0
    ; 08_dbg.prl:12
    loadf v3 = frame0+0 (4)
    call v4 = __prl_print_int(v3)
    ; r goes out of scope
    ret
```

Notice how `g_seed` sits at `&data+256` (immediately after the 256-byte runtime control block), and how `--debug` placed `x` in `frame0`, `y` in `frame1`, and `r` in `frame0` with explicit `; ... is in frameN` / `; ... goes out of scope` markers!

---

## 11.3 Anatomy of the `.prldbg` v2 Sidecar Format (`compiler/debug_writer.prl`)

Excerpt from the real captured `08_dbg.exe.prldbg` (all addresses/offsets are lowercase hex RVAs; counts, indices, lines, and stack displacements are decimal):

```text
prldbg 2
build debug
image 1000 1000 33c9 6000 188
files 1
file C:/.../08_dbg.prl
types 2
type int 4 -1 0 int
type uint 8 -1 0 uint64
globals 17
global 6100 0 1 1 g_seed
global 6108 1 0 35 __prl_rt_bump_cur
...
imports 17
import 5240 kernel32.dll!ExitProcess
...
funcs 79
func 1000 103c 1000 entry 0 0 0 _start
...
func 1d58 1d71 1d5c rbp 0 0 0 __prl_init_globals
func 1d71 1da0 1d80 rbp 1 3 2 add_one
var param -8 1d80 1da0 0 x
var local -16 1d8f 1d9b 0 y
func 1da0 1dd5 1da8 rbp 1 9 1 main
var local -8 1dc1 1dcd 0 r
...
lines 5
line 1d5c stmt 1 1
line 1d80 stmt 1 5
line 1d8f stmt 1 6
line 1da8 stmt 1 11
line 1dc1 stmt 1 12
irs 43
ir 36 1d5c 4 6 7 3 5
ir 37 1d79 9 3 4 4 4 3 4 4 8 5
ir 38 1da8 7 7 3 11 4 4 8 8
...
lives 3
live 36 2 0 10 1 2 1 11 2 2
live 37 5 0 10 1 1 1 10 3 3 2 10 4 4 3 10 5 5 4 10 7 7
live 38 4 0 10 1 1 1 10 2 2 2 10 3 3 3 10 5 5
end
```

### Section-by-Section Field Specification

| Record | Format | Meaning |
| --- | --- | --- |
| `prldbg` | `prldbg 2` | Format version (`dbg_format_version() == 2`). |
| `build` | `build debug\|plain` | Whether `--debug` was active. |
| `image` | `image <entry_rva> <text_rva> <text_size> <data_rva> <data_size>` | PE section layout (`text_rva = 0x1000`, `data_rva = 0x6000`). |
| `files` / `file` | `file <abs_normalized_path>` | 1-indexed source file table (`file 0` means runtime/none). |
| `types` / `type` | `type <kind> <size> <elem_id> <count> <name>` | Followed by `member <val> <name>` (enums) or `field <off> <type_id> <name>` (structs/classes). |
| `globals` / `global` | `global <rva> <type_id> <file> <line> <name>` | User globals (`g_seed` at `0x6100 = data_rva + 0x100`) followed by runtime globals (`__prl_rt_*` at `0x6108..`, `file = 0`). |
| `imports` / `import` | `import <iat_rva> <dll>!<symbol>` | Every PE IAT slot address. |
| `funcs` / `func` | `func <start> <end> <body> <frame_kind> <file> <line> <nvars> <name>` | `frame_kind` is `entry`, `rbp` (starts with `55 48 89 E5`), or `leaf`. Followed by `var param\|local <rbp_disp> <from_rva> <to_rva> <type_id> <name>`. |
| `lines` / `line` | `line <rva> stmt\|cont\|none <file> <line>` | Source line table in ascending RVA order. |
| `irs` / `ir` | `ir <func_idx> <start_rva> <n_insts> <byte_len_0> ...` | Exact x86-64 machine-code byte length of every non-marker IR instruction in `func_idx`. For `add_one` (func `37`), its 9 real IR instructions start at `0x1d79` and occupy `3, 4, 4, 4, 3, 4, 4, 8, 5` bytes! |
| `lives` / `live` | `live <func_idx> <n_stretches> (<vreg> <reg_or_disp> <from_ir> <to_ir>)...` | Exact backward-DFS liveness from `ir_liveness.prl`. Non-negative `<reg_or_disp>` is an x86-64 register ID (`10 = R10`, `11 = R11`); negative is an `rbp` displacement. |

---

## 11.4 Real x86-64 Disassembly of `_start` & Runtime Stubs

Captured verbatim via `prolangc-native.exe disasm 08_dbg.exe`:

```text
00001000: 48 81 ec 28 00 00 00  sub rsp, 40
00001007: 4c 8d 05 f2 4f 00 00  lea r8, [rip + 20466] ; 0x00006000
0000100e: 49 89 60 30           mov qword ptr [r8 + 48], rsp
00001012: 48 8d 05 e7 50 00 00  lea rax, [rip + 20711] ; 0x00006100
00001019: 49 89 40 38           mov qword ptr [r8 + 56], rax
0000101d: 48 8d 05 e4 50 00 00  lea rax, [rip + 20708] ; 0x00006108
00001024: 49 89 40 40           mov qword ptr [r8 + 64], rax
00001028: e8 2b 0d 00 00        call 0x00001d58        ; __prl_init_globals
0000102d: e8 6e 0d 00 00        call 0x00001da0        ; main
00001032: 48 89 c1              mov rcx, rax
00001035: ff 15 05 42 00 00     call qword ptr [rip + 16901] ; 0x00005240 (ExitProcess)
0000103b: cc                    int3
```

Every single address lines up with `08_dbg.exe.prldbg`:
- `0x6000` is `.data[0]` (`RT_GC_STACK_TOP` stored at `+48`),
- `0x6100` (`RT_GC_GLOBALS_START` at `+56`) is `g_seed`,
- `0x6108` (`RT_GC_GLOBALS_END` at `+64`) stops **right before** `__prl_rt_bump_cur`,
- `0x1d58` is `__prl_init_globals`, `0x1da0` is `main`, and `0x5240` is `kernel32.dll!ExitProcess`!

---

## 11.5 Formatting Code (`prolangc format`)

```powershell
# Format a file or directory tree in place
artifacts\prolangc\prolangc-native.exe format src/

# CI check (exits non-zero without modifying files if any file needs formatting)
artifacts\prolangc\prolangc-native.exe format --check compiler/ std/

# Preview one file on stdout with 2-space indent or tabs
artifacts\prolangc\prolangc-native.exe format --stdout --indent 2 hello.prl
artifacts\prolangc\prolangc-native.exe format --stdout --tabs hello.prl
```

---

## 11.6 Common Native Compiler Diagnostics Reference

| Stage | Diagnostic Pattern | Cause |
| --- | --- | --- |
| **Loader** | `source file contains NUL byte: <path>` | Binary/UTF-16 file passed as `.prl` source. |
| **Loader** | `package '<p>': extern func '<f>' binds the native library '<lib>', which <manifest> does not declare as a dependency` | Missing `"native"` entry in `prolang.json`. |
| **Lexer** | `character literal is not a single byte; a char is one UTF-8 code unit, use a string for non-ASCII text` | Non-ASCII character inside `'...'`. |
| **Parser** | `maximum nesting depth exceeded` / `too many 'else if' arms (limit 4096)` | Exceeded parser recursion or `elif` arm cap. |
| **Parser** | `'async extern func' is not supported` | `async` modifier placed on an `extern func`. |
| **Attr Check** | `attribute '<A>' is not valid on <target>` / `attribute '<A>' is not repeatable` / `attribute '<A>' missing required argument '<p>'` | Custom `attribute` schema violation (`compiler/attr_check.prl`). |
| **Lowering** | `'await' can only be used inside an 'async func'` / `'await' requires a Task<T> expression` | Invalid `await` usage. |
| **Lowering** | `async functions and Task<T> are supported on the x86_64 target` | Attempting to compile `async`/`Task<T>` with `--target mips`. |
| **Lowering** | `64-bit integer types are not supported on a 32-bit target` | Using `int64`/`uint64` with `--target mips`. |
| **Lowering** | `unsupported inline asm instruction '<ins>'` | Instruction not in target's allowed `asm` set (`nop`, `sync`/`mfence`, `int3`/`break`). |
| **Runtime Trap** | `index out of bounds` / `slice bounds out of range` / `string index out of bounds` / `division by zero` / `arithmetic overflow` / `no arm of the switch fits the value` / `memory allocation failed` | Triggered at runtime via `__prl_*_fail` (x86-64 stderr + `ExitProcess(1)`) or `break <code>` (MIPS). |

---

[← Return to Table of Contents](README.md)
