# ProLang Agent Guidelines

This repository implements **ProLang**, a statically typed programming language compiled by the **self-hosted native compiler (`prolangc`)** written in pure ProLang (`compiler/*.prl`, `std/runtime/*.prl`), targeting native **Windows x86-64 PE32+** (zero .NET, zero CRT), **COFF `.obj`**, **Linux ELF64 `.o`**, **WebAssembly 1.0 `.wasm`** (with WebGL `web` platform), and **MIPS32 / PlayStation Portable Allegrex ELF32** (plus a built-in MIPS VM).

> **Stage-0 Deprecation Notice:** The legacy C# / .NET Stage-0 compiler (`src/ProLang/`, `src/ProLang.Runtime/`, `src/ProLang.Tests/`, `std/GLHelper/`, `std/WinFormsHelper/`, and `examples/legacy-stage0/`) is **DEPRECATED and FROZEN**.
> - **Strictly work with the native compiler build (`artifacts/prolangc/prolangc-native.exe`)** for ALL compiler changes, standard library changes, IDE/LSP changes, example updates, and verification checks.
> - Do **NOT** modify `src/ProLang/` or run `dotnet build`/`dotnet test` for compiler or language work unless the user explicitly asks to touch legacy Stage-0 code.
> - Rebuild the compiler strictly via native self-hosting (`pwsh -NoProfile -File compiler/build.ps1`, verifying Stage-A === Stage-B SHA-256 fixpoint) and verify via `pwsh -NoProfile -File compiler/verify.ps1`.

Key references:
- Native compiler book (language + IR + backends): `docs/book/README.md`
- Native build & verification scripts: `compiler/build.ps1`, `compiler/verify.ps1`, `compiler/prolang.json`
- Architecture: `docs/architecture/native-ir.md`, `docs/architecture/build-system.md`, `docs/architecture/debugger.md`, `docs/architecture/networking.md`, `docs/architecture/json.md`, `docs/architecture/web.md`, `docs/architecture/time-and-logging.md`, `docs/architecture/gui.md`, `docs/architecture/profiler.md`
- Standard library: `std/prolang.json`, `std/README.md`, `std/runtime/gc.prl`, `std/runtime/string.prl`
- Examples: `examples/README.md`

---

## 1. Non-Negotiable Repository Rules

- **Do NOT commit changes.** Never run `git commit`, `git push`, or amend commits. Leave all changes uncommitted in the working tree.
- **Version Bumping:** Always bump semantic versions on any minor or significant change — `std/prolang.json`, `compiler/prolang.json` + `compiler/cli.prl` (`version()`), and `ide/prolang.json` + `ide/actions.prl` — and keep all active dependent `prolang.json` manifests (excluding frozen `examples/legacy-stage0/` and `src/`), docs, and C99 bootstrap in sync.
- **Native-First Compiler Workflow (No Stage-0):**
  - Always edit `compiler/*.prl`, `std/**/*.prl`, `ide/**/*.prl`, `tests/**/*.prl`, and `examples/**/*.prl` for the native `prolangc` compiler.
  - Always rebuild `artifacts/prolangc/prolangc-native.exe` strictly with `pwsh -NoProfile -File compiler/build.ps1` (native seed compiles Stage-A; Stage-A compiles Stage-B; `SHA256(Stage-A) === SHA256(Stage-B)`). On a fresh clone with no native binary on disk (or via `-FromBootstrapC`), `compiler/build.ps1` bootstraps automatically from the checked-in portable C99 artifact `compiler/bootstrap/prolangc_bootstrap.c` using any C99 compiler (`zig cc`, `clang`, `gcc`, `cc`, or MSVC `cl`). Refresh the checked-in C bootstrap after compiler changes with `pwsh -NoProfile -File compiler/build.ps1 -UpdateBootstrapC`. Never invoke `-FromStage0`.
  - Always verify compiler, stdlib, IDE, LSP, debugger, and example changes using `pwsh -NoProfile -File compiler/verify.ps1` (100% native, zero `.NET`).
- **No Measurements Out of Thin Air:** Never invent, extrapolate, or claim performance numbers, binary sizes, instruction counts, SHA-256 hashes, or test pass counts without running the actual reproducible command on this machine and recording the observed output.
- **Real Execution & Zero Fake Passes:** Compile and actually execute native PE32+ binaries, WebAssembly `.wasm` modules, MIPS VM programs, and pure-ProLang test suites (`tests/edit`, `tests/lsp`, `tests/ide`, `tests/debug`, `tests/gfx`, `tests/gui`, `tests/async`, `tests/net`, `tests/http`, `tests/xml`, `tests/soap`, `tests/os`, `tests/types`, `tests/json`, `tests/markdown`, `tests/profile`, `tests/runtime`, `tests/web`, `tests/compress`, `tests/switch`, `tests/names`, `tests/time`, `tests/log`, `tests/platforms`, `tests/wasm`, native `tests/std`). Never count skipped or build-only checks as executed passes.
- **No Reflection / Zero-CRT Purity:** Native executables emitted by `prolangc` depend solely on `kernel32.dll` (plus explicitly declared `@[extern]` native DLLs in `prolang.json`), with zero `.NET`, zero CRT, and zero reflection.
- **Clean-Room PSP / MIPS Purity:** Never depend on `pspsdk`, `psp-gcc`, or GPL-encumbered headers/libraries.
- **Priority Order:** Compiler/runtime correctness and binary/ABI safety -> self-hosting fixpoint determinism -> language/IR/backend cleanliness -> predictable GC/region/buffer lifetimes -> measured performance.
- **General-Purpose Solutions:** Implement the real algorithm for all valid inputs; never hard-code values to pass specific tests.
- **Clean Up Temporary Files:** Remove any temporary scripts or scratch binaries created during iteration before finishing.

---

## 2. Native ProLang Compiler & Verification Commands

```powershell
# Rebuild native prolangc + mips-disasm (strictly native, verifies Stage-A === Stage-B SHA-256)
pwsh -NoProfile -File compiler/build.ps1

# Run full zero-.NET native verification (fixpoint + native test suites + IDE + all native examples)
pwsh -NoProfile -File compiler/verify.ps1

# Compile and run a single ProLang program natively on Windows x86-64
artifacts\prolangc\prolangc-native.exe build examples\01-syntax-types\01_syntax_types.prl --target x86_64 -o hello.exe
.\hello.exe

# Build a package (reads prolang.json)
artifacts\prolangc\prolangc-native.exe build ide
artifacts\prolangc\prolangc-native.exe deps compiler

# Inspect target-independent IR, disassembly, or debug/listing sidecars
artifacts\prolangc\prolangc-native.exe build prog.prl --target x86_64 --emit-ir
artifacts\prolangc\prolangc-native.exe build prog.prl --target x86_64 --debug --listing -o prog.exe
artifacts\prolangc\prolangc-native.exe disasm prog.exe --validate

# Compile and run on the built-in MIPS32/Allegrex VM
artifacts\prolangc\prolangc-native.exe build prog.prl --target mips -o prog.o --run

# Format ProLang source files natively
artifacts\prolangc\prolangc-native.exe format --check compiler\ std\ examples\
```

---

## 3. Native Compiler Architecture & Layout

Pipeline: `Source (.prl)` + `prolang.json` -> `loader.prl` -> `token.prl` -> `parser.prl` -> `ast.prl` (`Program`) -> `names.prl` (namespaces) -> `attr_check.prl` -> `ir_lower*.prl` (`IrModule`, 53 opcodes) -> `ir_regalloc.prl` (+ `ir_liveness.prl` for `--debug`) -> `x64_backend.prl` / `wasm_backend.prl` / `mips_backend.prl` -> `pe_writer.prl` / `coff_writer.prl` / `elf64_writer.prl` / `elf_writer.prl`.

- `compiler/` — Self-hosted compiler (`cli.prl`, `loader.prl`, `token.prl`, `parser.prl`, `ast.prl`, `names.prl`, `attr_check.prl`, `ir.prl`, `ir_lower*.prl`, `ir_regalloc.prl`, `ir_liveness.prl`, `x64_*.prl`, `mips_*.prl`, `pe_writer.prl`, `coff_writer.prl`, `elf64_writer.prl`, `elf_writer.prl`, `debug_*.prl`, `prolang.json`)
- `std/` — Native standard library package (`std/prolang.json`): `runtime/` (`gc`, `arena`, `string`, `async`), `collections/` (`list`, `hashmap`, `hashset`, `stack`, `deque`, `bytebuf`), `text/`, `pkg/`, `json`, `markdown`, `profile/`, `path`, `semver`, `format`, `async`, `time/`, `log` (`log/`), `console`, `os/`, `net/`, `http/`, `xml/`, `soap/`, `web/`, `compress/`, `gfx/`, `gui/`, `edit/`, `lsp/`, `debug/`, `mips/`, `x64/`
- `ide/` — Native Win32/OpenGL ProLang IDE built directly with `prolangc build ide` (`ide/ide.exe`)
- `tests/` — Native pure-ProLang test packages (`tests/edit`, `tests/lsp`, `tests/ide`, `tests/debug`, `tests/gfx`, `tests/gui`, `tests/async`, `tests/net`, `tests/http`, `tests/xml`, `tests/soap`, `tests/os`, `tests/console`, `tests/types`, `tests/json`, `tests/markdown`, `tests/profile`, `tests/runtime`, `tests/web`, `tests/compress`, `tests/switch`, `tests/names`, `tests/time`, `tests/log`, `tests/platforms`, `tests/wasm`, and `tests/std` with `native.prl`)
- `examples/` — Native language & application examples (see `examples/README.md`); deprecated Stage-0 `.NET`/WinForms/PSP-transpiler examples live in `examples/legacy-stage0/`
- `docs/book/` — Comprehensive 11-chapter native compiler book covering every feature and IR opcode
- `src/ProLang/` *(DEPRECATED / FROZEN)* — Historical Stage-0 C#/.NET bootstrap compiler

---

## 4. Native ProLang Coding Rules & Invariants

- **Entry point & globals:** Executables require `main()` or `main(args: [string])`, or `async func main()`. File-scope mutable state uses `global`. The globals of a file get their values after those of the files it imports.
- **Namespaces & packages:** Every module declares the namespace of its folder or file right after its imports (`namespace web`, `namespace json`; the compiler is `prolangc`, its command line `prolangc::cli`), and its names carry no prefix. Other modules write the full name (`json::parse`, `web::App`); `using a` is for a file that leans on one other module heavily. Outside any namespace are only the core everything uses (`List`, `HashMap`, `StringBuilder`, `ByteBuffer`, `TextReader`, `std/runtime`, `std/async.prl`, `std/testing.prl` with `t_*`) and what the frozen Stage-0 code still imports (`util_*`, `char_*`, `std/ui`). A name in a string has to be the full one: `has_attr(key, "json::Name")`. Package manifests (`prolang.json`) enforce direct dependencies and native DLL bindings on x86-64 executables.
- **Versions of a module for a platform:** `window.windows.prl` beside `window.headless.prl` are both `import "gfx/window"`; `prolangc build --platform <name>` picks one (by default that of the target). What a user interface needs of the system is only in such versions, in `std/gfx`: nothing in `std/gui` may import `os/*`, and `tests/gui` and `tests/gfx` run with `--platform headless` as well. All file operations live strictly in the `os` namespace (`import "os/fs"`, `import "os/file"`), versioned per platform (`fs.windows.prl`, `file.windows.prl`, with no plain fallback) and with Windows implementations strictly under `std/os/win32/` (`kernel.prl`, `gui.prl`, `fs.prl`, `file.prl`).
- **Native data types:** Use `[T; N]` for stack-allocated fixed arrays (implicitly coercible to `[T]` / `mut [T]` or sliced via `arr[..]`), `[T]` / `mut [T]` with heap literals (`[e0, e1]`, `[]`), dynamic repeat (`[0; n]`, `[val; n]`), or `slice_alloc<T>(n)` (for generic `T`) for slices, `$"..."` for interpolated strings (`{{`/`}}` for literal braces), `List<T>` / `HashMap<K, V>` for growable collections, `struct` for value types, `class` for GC-managed reference types, `*T` / `*mut T` for raw pointers, `f32`/`f64` for IEEE-754 floats, `func(...) : R` for non-capturing function pointers, `attribute` for declarative custom attributes, and `async func` / `await` / `Task<T>` for cooperative async state machines. (Legacy Stage-0 `array<T>`, `map<K, V>`, and `any` do **not** exist in native `prolangc`.)
- **`switch`:** Use it where one value is compared with several others. `switch (v) { pattern if (guard) => result }` is a statement or an expression; arms stand on lines of their own without commas, longer alternatives are wrapped with a leading `|`, and blocks have Allman braces. As an expression it has to cover every value. A field or a `global` is not a pattern: write `x if (x == limit)`.
- **Parser & language traps:**
  - `struct` is a value type (scalar mutations on parameters do not escape; pass `*mut T`, return the struct, or use `class`).
  - `for (let i = a to b)` is **inclusive** at both ends, and so is the pattern `a to b`.
  - Enums are not types: a parameter that takes one is an `int`.
  - `break` in an arm of a `switch` leaves the loop around it, not the `switch`.
  - Unary `-`, `+`, `!` have precedence `6` in `compiler/parser.prl`, lower than `+`/`-`/`*`/`/` (`8`/`9`): parenthesize `(-a) + b` when negating only the left operand!
  - `runtime/` globals (`std/runtime/gc.prl`) are laid out after `user_data_end` and are NOT scanned as GC roots, unless marked `@[gc_root]` (like the async run queue in `std/runtime/async.prl`). Task handles (`uint64`) belong in class fields, never in slices or lists of integers, which the GC does not look inside.
  - Inside `compiler/ir_lower*.prl`, preserve the IR invariant that definitions precede uses and backward branches are strictly loop back-edges (required by `ir_regalloc.prl`).

---

## 5. Windows Shell Notes

- **NEVER redirect output to `nul` on Windows.** Always use `> $null` in PowerShell or `> NUL` in cmd.
- Keep work strictly within your assigned files when running alongside other agents.

---

## 6. Legacy C# Rules (Only If Explicitly Asked to Touch Frozen `src/` or `runtime/mips-cs/`)

- Keep `.NET 11` / C# 15 (`-c Release` or `-c Debug`), `.editorconfig` Allman braces, block-scoped namespaces, explicit types, `#region` ordering, no mocking, no reflection fallback, and no AOT warning suppression.
