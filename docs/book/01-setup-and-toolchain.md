# Chapter 1: Setup, Bootstrap & Toolchain

[← Table of Contents](README.md) | [Next: Chapter 2 — Lexical Structure, Grammar & Arena AST →](02-lexical-and-syntax-structure.md)

---

## 1.1 Prerequisites

Building and verifying the native ProLang compiler from a fresh checkout requires **zero `.NET` SDK and zero checked-in binary blobs**:

- **PowerShell (`pwsh`)** — runs `compiler/build.ps1` and `compiler/verify.ps1`.
- **First-time cold-start build only:** Any C99 compiler (`zig cc`, `clang`, `gcc`, `cc`, or MSVC `cl`) to compile the checked-in portable C99 bootstrap artifact (`compiler/bootstrap/prolangc_bootstrap.c`, generated via `prolangc build compiler --format c`).
- **Subsequent builds:** Self-host directly using `artifacts/prolangc/prolangc-native.exe` with **zero C compiler, zero linker, zero `.NET`, and zero CRT** (`kernel32.dll` only).

---

## 1.2 Self-Hosting & Portable C99 Bootstrap (`compiler/build.ps1`)

Running `compiler/build.ps1` executes a **100% zero-`.NET` build** and verifies a **bit-for-bit SHA-256 fixpoint** between Stage-A and Stage-B:

```powershell
pwsh -NoProfile -File compiler/build.ps1
```

Optional parameters:
- `-OutputDir <path>` (default: `artifacts\prolangc`)
- `-SeedCompiler <path>` (explicit native seed path)
- `-FromBootstrapC` (force cold-start compilation from `compiler/bootstrap/prolangc_bootstrap.c`)
- `-UpdateBootstrapC` (regenerate `compiler/bootstrap/prolangc_bootstrap.c` after Stage-A === Stage-B succeeds)

```mermaid
flowchart TD
    BootC["Portable C99 Artifact (compiler/bootstrap/prolangc_bootstrap.c)"] -->|"Fresh clone: zig cc / clang / gcc / cl"| CSeed["Temporary C Seed"]
    CSeed -->|"build compiler/prolang.json"| SA["Stage-A: Native Win64 PE32+"]
    Seed["Existing Native Seed (prolangc-native.exe)"] -->|"Subsequent builds"| SA
    SA -->|"build compiler/prolang.json"| SB["Stage-B: Native Win64 PE32+"]
    SA --> CMP{"SHA-256(Stage-A) == SHA-256(Stage-B)?"}
    SB --> CMP
    CMP -->|"Match"| OK["Promote Stage-A -> prolangc-native.exe"]
    OK -->|"build tools/mips-disasm/main.prl"| MD["Native mips-disasm.exe"]
    CMP -->|"Mismatch"| FAIL["Build Aborts"]
```

What each step in `compiler/build.ps1` does:

1. **Step `[0/3]` (fresh clone or `-FromBootstrapC` only):** Compiles `compiler/bootstrap/prolangc_bootstrap.c` into a temporary C seed executable.
2. **Step `[1/3]`:** Invokes the seed (native or C bootstrap) to compile `compiler/prolang.json` into a temporary **Stage-A** native PE32+ executable.
3. **Step `[2/3]`:** Invokes **Stage-A** to compile `compiler/prolang.json` into **Stage-B**, verifies `SHA-256(Stage-A) === SHA-256(Stage-B)`, deletes Stage-B (and any temporary C seed), and promotes Stage-A to `artifacts/prolangc/prolangc-native.exe`.
4. **Step `[3/3]`:** Invokes the verified `prolangc-native.exe` to compile `tools/mips-disasm/main.prl` natively into `artifacts/prolangc/mips-disasm.exe`. With `-UpdateBootstrapC`, also emits the refreshed `compiler/bootstrap/prolangc_bootstrap.c` via `--format c`.

Why Stage-A and Stage-B are bit-for-bit identical:
- `compiler/pe_writer.prl` sets `TimeDateStamp = 0` and deterministic section/import layouts.
- `compiler/token.prl` implements pure-integer base-$2^{30}$ IEEE-754 decimal float parsing so float bit patterns are deterministic across hosts and stages.
- `compiler/ir.prl` encodes string literals deterministically to UTF-8 bytes (`push_literal_bytes`).

---

## 1.3 Complete `prolangc` Command-Line Reference

Defined in `compiler/cli.prl`, `prolangc` reports version `0.4.0` (`prolangc 0.4.0 (targets: mipsel-allegrex, x86_64-windows-pe, wasm32)`) and provides eight top-level commands:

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

| Flag | Default | Exact Behavior in `cli::cmd_build` |
| --- | --- | --- |
| `-o <output>` | None (or manifest `output` / `<name><ext>` for packages) | Output binary path. For packages, missing parent directories are created via `cli::make_dirs` (`CreateDirectoryA`). |
| `--target <name>` | `mips` for single `.prl`; `x86_64` for packages and for single-file `--debug`/`--listing` | Accepted values in `parse_target`: MIPS (`mips`, `mips32`, `mipsel`, `allegrex`, `psp`) or x86-64 (`x86_64`, `x64`, `amd64`, `x86-64`, `x86_64-windows`, `x86_64-linux`, `x86_64-elf`). |
| `--format <fmt>` | Inferred from target & output extension | x86-64: `pe` (`.exe`), `coff`/`obj` (`.obj`), `elf`/`elf64` (`.o`), `bin` (flat `.text`). MIPS: `elf` (`.o`, default), `bin` (flat `.text`). |
| `--abi <abi>` | `win64` (or `sysv` when format is `elf`/`elf64` or target is `x86_64-linux`/`x86_64-elf`) | Selects `X64Abi.ABI_WIN64` or `X64Abi.ABI_SYSV`. |
| `--std <dir>` | Auto-discovered (`loader_find_std_dir`) | Overrides standard library directory. |
| `--platform <name>` | `windows` for x86-64, `linux` when the format is `elf`/`elf64`, `psp` for `--target psp`/`allegrex`, else `mips` | Picks the version of every module that has several (section 1.5): `<module>.<name>.prl` before `<module>.prl`. Any name of letters, digits, `-` and `_`. |
| `--base <HEX>` | `0x08900000` (MIPS PSP user base) | Base PC for MIPS codegen, disassembly, and VM execution. |
| `--emit-ir` | `false` | Lowers the program to target-independent IR and prints `ir_dump_module` to stdout, then exits without emitting machine code. |
| `--disasm` / `--emit-asm` | `false` | Prints disassembled instructions of the emitted `.text` stream to stdout. |
| `--run` | `false` | MIPS target only: runs emitted machine code in the built-in MIPS VM (`vm_run`, 200,000-step cap) and prints `vm result: $v0=... (<steps> steps)`. |
| `--debug` | `false` | x86-64 PE only (requires `-o`). Keeps all locals/params in frame slots, emits `IR_DBG` markers, computes backward-DFS vreg liveness, and writes `<output>.prldbg`. |
| `--listing` | `false` | x86-64 PE only (requires `-o`). Emits byte-identical machine code to a plain build (unless combined with `--debug`), writes `<output>.prldbg` and `<output>.prlir`. |

#### Format Auto-Detection Rules (`cli::x64_format`)

When `--format` is omitted on an x86-64 build:
1. If `--target` is `x86_64-linux` or `x86_64-elf`, or `-o` ends with `.o` → `elf` (`ELF64-LE`, SysV ABI, `MODE_OBJ`).
2. Else if `-o` ends with `.obj` → `coff` (`AMD64 COFF`, Win64 ABI, `MODE_OBJ`).
3. Otherwise → `pe` (`PE32+ .exe`, Win64 ABI, `MODE_PE_EXE`).

Notice an important interaction: **only `MODE_PE_EXE` loads `std/runtime/gc.prl` and `std/runtime/string.prl`**. Passing `--format obj` or `--format elf` omits the native runtime and switches `IrTarget.managed_strings` and `IrTarget.is_exe` to `false`. That is why `--emit-ir` with `--format obj` shows only your functions (and the task scheduler, `std/runtime/async.prl`, which every x86-64 program that uses `async` carries, objects included), while `--emit-ir` with `--format pe` includes the lowered runtime helpers too.

### 1.3.2 `prolangc format` Options

Implemented in `cli::cmd_format` using `std/format.prl`:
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
  "version": "0.4.0",
  "description": "The self-hosted ProLang compiler",
  "entry": "cli.prl",
  "target": "x86_64",
  "dependencies": {
    "std": { "path": "../std", "version": "^0.7.0" }
  }
}
```

### Manifest Fields Consumed by `cli::cmd_build`

- `name`, `version`, `description`: package identity and SemVer version.
- `entry`: entry `.prl` file relative to the package's source directory (required for `build`; optional for library-only packages).
- `target`, `format`, `output`: defaults used when the corresponding CLI flags are omitted (if `target` is also omitted in the manifest, package builds default to `x86_64`, unlike single-file builds which default to `mips`).
- `dependencies`:
  - **ProLang package dependency:** `{ "path": "../other", "version": "^1.0.0" }` (checked with `std/semver.prl`).
  - **Native library dependency:** `{ "native": "foo.dll" }` or `{ "native": "foo.dll", "path": "bin/foo.dll" }`.

### Native Library Verification & Shipping

For x86-64 executable package builds (`bind_natives = true` in `load_package`):
1. Every `extern func` inside a package (except `@[psp_import]`) is checked by `Loader.bind_native`: the library named in `@[extern(lib = "...")]` (or `"ucrtbase.dll"` when `lib` is omitted or `"c"`) **must** be declared in that package's `dependencies`.
2. The compiler rewrites `Attr.str_arg1` to the exact `dep.library` filename from the manifest, allowing source code to write `@[extern(lib = "sqlite3")]` while the manifest maps `"sqlite3"` to `"sqlite3.dll"`.
3. If a native dependency specifies `"path"`, `cli::ship_natives` copies that DLL alongside the built `.exe` after compilation.

Inspecting a package graph:

```powershell
artifacts\prolangc\prolangc-native.exe deps compiler
```

---

## 1.5 Multi-File Import Loader & Deferred Runtime Phase

`compiler/loader.prl` merges all reachable `.prl` files into **one flat `Program`**. Namespaces keep the declarations of different files apart ([Chapter 2](02-lexical-and-syntax-structure.md), section 2.4). Every file is deduplicated by case-insensitive normalized path (`path::ascii_lower(path::normalize(file_path))`). Files containing a raw NUL byte (`0x00`) are rejected before lexing.

### Import Resolution Rules (`Loader.resolve`)

| Import Syntax | Resolution Rule |
| --- | --- |
| Built-in module name (`"io"`, `"test"`, `"math"`, `"time"`, `"console"`, `"memory"`, `"string"`) | Handled natively by compiler builtins; no `.prl` file is opened (`loader_is_builtin_mod`). For x86-64 `"time"` is `<std_dir>/time.prl` as well, the dates and timers of the standard library. File operations live in `std/os/fs` (`import "os/fs"`) and `std/os/file` (`import "os/file"`), versioned per platform. |
| Ends with `.prl` (case-insensitive) | Resolved relative to the importing file's directory. In a package build, escaping the owning package's source directory is an error. |
| Extensionless `"pkg"` or `"pkg/sub"` (in a package build) | If `pkg` matches a **direct** dependency of the importing file's package, `"pkg"` resolves to that dependency's `entry` file and `"pkg/sub"` to `<dep source_dir>/sub.prl`. Transitive dependencies are not visible. Ambiguity with `std/` is an error. |
| Extensionless `"mod"` (otherwise) | Resolved to `<std_dir>/<mod>.prl`. |

**Versions for a platform (`Loader.for_platform`).** Whatever file `<module>.prl` a rule arrives at, `<module>.<platform>.prl` beside it is loaded instead when it exists, where the platform is that of `--platform` or of the target. A module with a version for each platform it is made for needs no plain file:

```text
gfx/window.windows.prl      import "gfx/window" in a program for Windows
gfx/window.headless.prl     the same import with --platform headless
```

When there is neither, the error names both: `import file not found: std/gfx/window.prl (nor window.linux.prl, for the platform 'linux')`. [docs/architecture/gui.md](../architecture/gui.md) shows what this is used for.

### Standard Library Discovery (`loader_find_std_dir`)

1. Explicit `--std <dir>` wins.
2. Directory of the running compiler executable (`os::exe_path()`), checking `std/collections/list.prl`, `../std/...`, and `../../std/...` (covers `artifacts/prolangc/`).
3. Current working directory (`std/`), then around the entry file (`./std`, `../std`, `../../std`).

### Deferred `runtime/` Loading & `runtime_globals_from`

For x86-64 executables (`with_runtime = true`), the loader appends `std/runtime/gc.prl` and `std/runtime/string.prl`, and for any x86-64 output that uses `async` also `std/runtime/async.prl`. Any module whose import path starts with `"runtime/"` is **deferred** until every user and library file has been parsed:

1. All user/library files are parsed with `prog.cur_file` numbered `1..N` in `prog.source_files`.
2. Right before parsing deferred `runtime/` modules, the loader records `prog.runtime_globals_from = prog.globals->len()`.
3. Deferred `runtime/` modules are parsed with `prog.cur_file = 0` (so runtime helpers carry no user source lines in `--debug` builds).
4. During lowering (`layout_globals`), only globals with index `< prog.runtime_globals_from`, and runtime globals marked `@[gc_root]`, fall before `mod.user_data_end`, ensuring the conservative garbage collector **never scans its own bookkeeping globals as roots**.

---

**Next:** [Chapter 2: Lexical Structure, Grammar & Arena AST →](02-lexical-and-syntax-structure.md)
