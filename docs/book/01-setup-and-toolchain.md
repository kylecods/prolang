# Chapter 1: Setup, Bootstrap & Toolchain

[← Table of Contents](README.md) | [Next: Chapter 2 — Lexical Structure, Grammar & Arena AST →](02-lexical-and-syntax-structure.md)

---

## 1.1 Prerequisites

To bootstrap the native ProLang compiler from a fresh checkout of the repository on Windows x86-64:

- **.NET 11 SDK** (`dotnet` on `PATH`) — required **only** to build the Stage-0 compiler (`src/ProLang/ProLang.csproj`) and compile Stage-1 (`prolangc.exe`).
- **PowerShell (`pwsh`)** — runs `compiler/build.ps1`.
- **Zero external C/C++ toolchain or linker:** Once Stage-2 (`prolangc-native.exe`) is built, it is a standalone native Windows PE32+ executable with **no .NET runtime, no CRT (`vcruntime`/`ucrtbase`), and no external linker**. Its sole runtime dependency is `kernel32.dll`.

---

## 1.2 The Four-Stage Self-Hosting Bootstrap

Running `compiler/build.ps1` executes a deterministic four-stage bootstrap and verifies a **bit-for-bit SHA-256 fixpoint** between Stage-2 and Stage-3:

```powershell
pwsh -NoProfile -File compiler/build.ps1
```

Optional parameters:
- `-Configuration Release|Debug` (default: `Release`)
- `-OutputDir <path>` (default: `artifacts\prolangc`)

```mermaid
flowchart TD
    S0["Stage-0: C# .NET 11 compiler (src/ProLang/ProLang.csproj)"] -->|"dotnet ProLang.dll compiler/cli.prl --apphost"| S1["Stage-1: prolangc.exe (.NET apphost)"]
    S0 -->|"dotnet ProLang.dll tools/mips-disasm/main.prl --apphost"| MD["mips-disasm.exe (.NET apphost)"]
    S1 -->|"prolangc.exe build compiler -o prolangc-native.exe"| S2["Stage-2: prolangc-native.exe (100% native Win64 PE32+)"]
    S2 -->|"prolangc-native.exe build compiler -o prolangc-stage3-verify.exe"| S3["Stage-3: prolangc-stage3-verify.exe"]
    S2 --> CMP{"SHA-256(Stage-2) == SHA-256(Stage-3)?"}
    S3 --> CMP
    CMP -->|"Match"| OK["Bootstrap Fixpoint Verified"]
    CMP -->|"Mismatch"| FAIL["Build Aborts"]
```

What each step in `compiler/build.ps1` does:

1. **Step `[1/4]`** compiles Stage-0 via `dotnet build -c Release src\ProLang\ProLang.csproj`.
2. **Step `[2/4]`** invokes Stage-0 to compile `compiler/cli.prl` with `--apphost` into `artifacts/prolangc/prolangc.exe` (Stage-1, still hosted on .NET).
3. **Step `[3/4]`** compiles `tools/mips-disasm/main.prl` into `artifacts/prolangc/mips-disasm.exe`.
4. **Step `[4/4]`** uses Stage-1 (`prolangc.exe build compiler -o artifacts\prolangc\prolangc-native.exe`) to compile the compiler package (`compiler/prolang.json`) into a standalone native PE32+ executable (**Stage-2**). It then invokes Stage-2 to compile `compiler/prolang.json` again into a temporary **Stage-3** binary, checks `Get-FileHash -Algorithm SHA256`, deletes the Stage-3 temporary file, and aborts if the hashes differ.

Why Stage-2 and Stage-3 are bit-for-bit identical:
- `compiler/pe_writer.prl` sets `TimeDateStamp = 0` and deterministic section/import layouts.
- `compiler/token.prl` implements pure-integer base-$2^{30}$ IEEE-754 decimal float parsing so Stage-1 (.NET UTF-16 host) and Stage-2 (native UTF-8 host) produce identical 32-bit and 64-bit float bit patterns.
- `compiler/ir.prl` encodes string literals to UTF-8 identically on UTF-16 and UTF-8 hosts via `sc_host_strings_are_utf16()` (probing `"é".length() == 1`).

---

## 1.3 Complete `prolangc` Command-Line Reference

Defined in `compiler/cli.prl`, `prolangc` reports version `0.2.0` (`prolangc 0.2.0 (targets: mipsel-allegrex, x86_64-windows-pe)`) and provides seven top-level commands:

| Command | Synopsis |
| --- | --- |
| `build` | `prolangc build [<input.prl>\|<package-dir>\|<manifest.json>] [options]` |
| `deps` | `prolangc deps [<package-dir>\|<manifest.json>] [--std <dir>]` |
| `format` | `prolangc format <file-or-dir...> [--check] [--stdout] [--indent <N>] [--tabs]` |
| `disasm` | `prolangc disasm <file.exe\|file.obj\|file.o\|file.bin\|HEX_WORD...> [--arch mips\|x64] [--base <HEX>] [--validate]` |
| `run` | `prolangc run <input.prl\|file.o\|file.bin> [--base <HEX>]` |
| `version` | `prolangc version` (also `--version`) |
| `help` | `prolangc help` (also `--help`, `-h`, or no arguments) |

### 1.3.1 `prolangc build` Options

| Flag | Default | Exact Behavior in `cli_cmd_build` |
| --- | --- | --- |
| `-o <output>` | None (or manifest `output` / `<name><ext>` for packages) | Output binary path. For packages, missing parent directories are created via `cli_make_dirs` (`CreateDirectoryA`). |
| `--target <name>` | `mips` for single `.prl`; `x86_64` for packages and for single-file `--debug`/`--listing` | Accepted values in `sc_parse_target`: MIPS (`mips`, `mips32`, `mipsel`, `allegrex`, `psp`) or x86-64 (`x86_64`, `x64`, `amd64`, `x86-64`, `x86_64-windows`, `x86_64-linux`, `x86_64-elf`). |
| `--format <fmt>` | Inferred from target & output extension | x86-64: `pe` (`.exe`), `coff`/`obj` (`.obj`), `elf`/`elf64` (`.o`), `bin` (flat `.text`). MIPS: `elf` (`.o`, default), `bin` (flat `.text`). |
| `--abi <abi>` | `win64` (or `sysv` when format is `elf`/`elf64` or target is `x86_64-linux`/`x86_64-elf`) | Selects `ScX64Abi.ABI_WIN64` or `ScX64Abi.ABI_SYSV`. |
| `--std <dir>` | Auto-discovered (`sc_loader_find_std_dir`) | Overrides standard library directory. |
| `--base <HEX>` | `0x08900000` (MIPS PSP user base) | Base PC for MIPS codegen, disassembly, and VM execution. |
| `--emit-ir` | `false` | Lowers the program to target-independent IR and prints `sc_ir_dump_module` to stdout, then exits without emitting machine code. |
| `--disasm` / `--emit-asm` | `false` | Prints disassembled instructions of the emitted `.text` stream to stdout. |
| `--run` | `false` | MIPS target only: runs emitted machine code in the built-in MIPS VM (`sc_vm_run`, 200,000-step cap) and prints `vm result: $v0=... (<steps> steps)`. |
| `--debug` | `false` | x86-64 PE only (requires `-o`). Keeps all locals/params in frame slots, emits `IR_DBG` markers, computes backward-DFS vreg liveness, and writes `<output>.prldbg`. |
| `--listing` | `false` | x86-64 PE only (requires `-o`). Emits byte-identical machine code to a plain build (unless combined with `--debug`), writes `<output>.prldbg` and `<output>.prlir`. |

#### Format Auto-Detection Rules (`cli_x64_format`)

When `--format` is omitted on an x86-64 build:
1. If `--target` is `x86_64-linux` or `x86_64-elf`, or `-o` ends with `.o` → `elf` (`ELF64-LE`, SysV ABI, `MODE_OBJ`).
2. Else if `-o` ends with `.obj` → `coff` (`AMD64 COFF`, Win64 ABI, `MODE_OBJ`).
3. Otherwise → `pe` (`PE32+ .exe`, Win64 ABI, `MODE_PE_EXE`).

Notice an important interaction: **only `MODE_PE_EXE` loads `std/runtime/gc.prl` and `std/runtime/string.prl`**. Passing `--format obj` or `--format elf` omits the native runtime and switches `ScIrTarget.managed_strings` and `ScIrTarget.is_exe` to `false`. That is why `--emit-ir` with `--format obj` shows only your functions, while `--emit-ir` with `--format pe` includes the lowered runtime helpers too.

### 1.3.2 `prolangc format` Options

Implemented in `cli_cmd_format` using `std/format.prl`:
- Accepts one or more `.prl` files or directories (walked recursively in deterministic case-insensitive sorted order).
- Automatically skips directories named `.git`, `.prolang`, `.vs`, `artifacts`, `bin`, `node_modules`, `obj`, `out`.
- Preserves UTF-8 BOM (`EF BB BF`) when formatting files in place.
- `--check`: reports `needs formatting: <path>` and exits non-zero if any file would change.
- `--stdout`: requires exactly one file; writes formatted bytes directly to stdout via Win32 `WriteFile` without BOM.
- `--indent <N>` / `--indent=<N>` / `--indent-size <N>`: positive integer up to 1000 (default `4`).
- `--tabs`: indent with tab characters instead of spaces.

---

## 1.4 Packages, Manifests (`prolang.json`) & Native Dependencies

A **package** is a directory containing `prolang.json` (parsed by `std/pkg/manifest.prl` and resolved by `std/pkg/graph.prl`). Running `prolangc build` or `prolangc deps` with no path inspects `prolang.json` in the current working directory.

For example, the compiler's own manifest (`compiler/prolang.json`):

```json
{
  "name": "prolangc",
  "version": "0.2.0",
  "description": "The self-hosted ProLang compiler",
  "entry": "cli.prl",
  "target": "x86_64",
  "dependencies": {
    "std": { "path": "../std", "version": "^0.2.0" },
    "kernel32": { "native": "kernel32.dll" }
  }
}
```

### Manifest Fields Consumed by `cli_cmd_build`

- `name`, `version`, `description`: package identity and SemVer version.
- `entry`: entry `.prl` file relative to the package's source directory (required for `build`; optional for library-only packages).
- `target`, `format`, `output`: defaults used when the corresponding CLI flags are omitted (if `target` is also omitted in the manifest, package builds default to `x86_64`, unlike single-file builds which default to `mips`).
- `dependencies`:
  - **ProLang package dependency:** `{ "path": "../other", "version": "^1.0.0" }` (checked with `std/semver.prl`).
  - **Native library dependency:** `{ "native": "foo.dll" }` or `{ "native": "foo.dll", "path": "bin/foo.dll" }`.

### Native Library Verification & Shipping

For x86-64 executable package builds (`bind_natives = true` in `sc_load_package`):
1. Every `extern func` inside a package (except `@[psp_import]`) is checked by `ScLoader.bind_native`: the library named in `@[extern(lib = "...")]` (or `"ucrtbase.dll"` when `lib` is omitted or `"c"`) **must** be declared in that package's `dependencies`.
2. The compiler rewrites `ScAttr.str_arg1` to the exact `dep.library` filename from the manifest, allowing source code to write `@[extern(lib = "sqlite3")]` while the manifest maps `"sqlite3"` to `"sqlite3.dll"`.
3. If a native dependency specifies `"path"`, `cli_ship_natives` copies that DLL alongside the built `.exe` after compilation.

Inspecting a package graph:

```powershell
artifacts\prolangc\prolangc-native.exe deps compiler
```

---

## 1.5 Multi-File Import Loader & Deferred Runtime Phase

`compiler/loader.prl` merges all reachable `.prl` files into **one flat `ScProgram`** (one global namespace for functions, structs/classes, enums, globals, and attributes). Every file is deduplicated by case-insensitive normalized path (`path_ascii_lower(path_normalize(file_path))`). Files containing a raw NUL byte (`0x00`) are rejected before lexing.

### Import Resolution Rules (`ScLoader.resolve`)

| Import Syntax | Resolution Rule |
| --- | --- |
| Built-in module name (`"io"`, `"fs"`, `"test"`, `"math"`, `"time"`, `"console"`, `"memory"`, `"string"`) | Handled natively by compiler builtins; no `.prl` file is opened (`sc_loader_is_builtin_mod`). |
| Ends with `.prl` (case-insensitive) | Resolved relative to the importing file's directory. In a package build, escaping the owning package's source directory is an error. |
| Extensionless `"pkg"` or `"pkg/sub"` (in a package build) | If `pkg` matches a **direct** dependency of the importing file's package, `"pkg"` resolves to that dependency's `entry` file and `"pkg/sub"` to `<dep source_dir>/sub.prl`. Transitive dependencies are not visible. Ambiguity with `std/` is an error. |
| Extensionless `"mod"` (otherwise) | Resolved to `<std_dir>/<mod>.prl`. |

### Standard Library Discovery (`sc_loader_find_std_dir`)

1. Explicit `--std <dir>` wins.
2. Directory of the running compiler executable (`GetModuleFileNameA`), checking `std/collections/list.prl`, `../std/...`, and `../../std/...` (covers `artifacts/prolangc/`).
3. Current working directory (`std/`), then around the entry file (`./std`, `../std`, `../../std`).

### Deferred `runtime/` Loading & `runtime_globals_from`

For x86-64 executables (`with_runtime = true`), the loader appends `std/runtime/gc.prl` and `std/runtime/string.prl`. Any module whose import path starts with `"runtime/"` is **deferred** until every user and library file has been parsed:

1. All user/library files are parsed with `prog.cur_file` numbered `1..N` in `prog.source_files`.
2. Right before parsing deferred `runtime/` modules, the loader records `prog.runtime_globals_from = prog.globals->len()`.
3. Deferred `runtime/` modules are parsed with `prog.cur_file = 0` (so runtime helpers carry no user source lines in `--debug` builds).
4. During lowering (`layout_globals`), only globals with index `< prog.runtime_globals_from` fall before `mod.user_data_end`, ensuring the conservative garbage collector **never scans its own bookkeeping globals as roots**.

---

**Next:** [Chapter 2: Lexical Structure, Grammar & Arena AST →](02-lexical-and-syntax-structure.md)
