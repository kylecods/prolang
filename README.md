# ProLang

A statically typed, compiled systems and application programming language built by its **self-hosted native compiler (`prolangc`)** — targeting standalone **Windows x86-64 PE32+ executables** (zero .NET, zero CRT, zero external linker), **COFF `.obj`**, **Linux ELF64 `.o`**, and **MIPS32 / PlayStation Portable Allegrex** (with a built-in MIPS VM).

```prolang
import "io"

struct Point
{
    x: int;
    y: int;
}

imp Point
{
    func dist_sq(self: Point, other: Point) : int
    {
        let dx: int = self.x - other.x
        let dy: int = self.y - other.y
        return dx * dx + dy * dy
    }
}

func main()
{
    let origin: Point = Point { x: 0, y: 0 }
    let target: Point = Point { x: 3, y: 4 }
    print("squared distance = " + string(origin->dist_sq(target)))
}
```

## Quick Start (Native `prolangc`)

Build the self-hosted compiler from source (**zero `.NET` required**, **zero binary blobs in git**):

```powershell
pwsh -NoProfile -File compiler/build.ps1
```

On a fresh clone with no native binary yet, `compiler/build.ps1` automatically compiles the checked-in portable C99 bootstrap artifact (`compiler/bootstrap/prolangc_bootstrap.c`) with any available C99 compiler (`zig cc`, `clang`, `gcc`, `cc`, or MSVC `cl`), bootstraps native **Stage-A** and **Stage-B** PE32+ binaries, and verifies `SHA-256(Stage-A) === SHA-256(Stage-B)`. Subsequent builds self-host directly from `artifacts/prolangc/prolangc-native.exe`.

Refresh the portable C99 bootstrap artifact after compiler edits:

```powershell
pwsh -NoProfile -File compiler/build.ps1 -UpdateBootstrapC
```

Compile and run a ProLang program natively:

```powershell
artifacts\prolangc\prolangc-native.exe build examples\01-syntax-types\01_syntax_types.prl --target x86_64 -o hello.exe
.\hello.exe
```

Run the full native verification suite (fixpoint + native test suites + IDE + every native example):

```powershell
pwsh -NoProfile -File compiler/verify.ps1
```

## Installing `prolangc`

Installs the native `prolangc.exe`, `mips-disasm.exe`, and `std\` into `%LOCALAPPDATA%\Programs\ProLang` and adds it to your user `PATH` (no admin rights, no .NET runtime):

```powershell
.\install.ps1
# Uninstall:
.\install.ps1 -Uninstall
```

## Compiler Commands (`prolangc`)

| Command | Description |
| --- | --- |
| `prolangc build <file.prl\|pkg-dir> [-o out] [flags]` | Compile a single `.prl` file or `prolang.json` package (`--target x86_64\|x86_64-linux\|mips\|psp`, `--format pe\|coff\|elf\|bin`, `--abi win64\|sysv`, `--emit-ir`, `--disasm`, `--debug`, `--listing`, `--run`) |
| `prolangc deps [pkg-dir]` | Resolve and print the package dependency graph from `prolang.json` |
| `prolangc format <file-or-dir...> [--check] [--stdout] [--indent N] [--tabs]` | Format ProLang source files using the lexer-driven formatter |
| `prolangc disasm <file.exe\|.obj\|.o\|.bin\|HEX...> [--validate]` | Disassemble and structurally validate x86-64 or MIPS/Allegrex machine code |
| `prolangc run <file.prl\|file.o\|file.bin>` | Compile/load and execute MIPS32/Allegrex code in the built-in VM |
| `prolangc version` / `prolangc help` | Print version or command reference |

## Language Highlights (Native `prolangc`)

- **Namespaces:** `namespace web` for a file or a block, `web::App` for a name in it, `using` to leave the prefix out; undefined names are reported with the namespace that has them.
- **Pattern Matching:** `switch` as a statement and as an expression, with constants, ranges (`'a' to 'z'`), alternatives (`1 | 2`), struct and class patterns (`Point { x: 0, y }`), guards, a check that every value is covered, and constants searched for by halves.
- **Types & Memory:** Sized integers (`int8`..`uint64`), deterministic IEEE-754 floats (`f32`, `f64`, `f32_bits`/`f64_bits`), `bool`, UTF-8 single-byte `char`, length-prefixed NUL-terminated `string`, value `struct` (`@[packed]` supported), GC-managed reference `class`, `enum`, fixed arrays `[T; N]`, slices `[T]` / `mut [T]` (`slice_alloc<T>`), raw pointers `*T` / `*mut T`, and non-capturing function values `func(T1, ...) : R` (usable directly as Win32 callbacks).
- **Generics & Methods:** `imp Type` / `imp<T> Box<T>` / `imp<K, V> Map<K, V>` with demand-driven monomorphization, structural `prolang_hash` / `prolang_equals`.
- **Declarative Custom Attributes:** `attribute Route(path: string, version: int = 1)` with `@[attribute_usage(targets = "...", repeatable = ...)]`, compile-time validation, and reflection-free `has_attr` / `attr_count` / `attr_get*` queries.
- **Stackless Async / Await:** `async func` returning `Task<T>`, `await`, `async func main()`, `spawn`, `yield_now`, `block_on`, `task_ready`, `task_is_ready`, and `std/async`.
- **Sockets & HTTP (Windows x86-64):** Awaitable TCP on an I/O completion port (`std/net`) and an HTTP/1.1 server with async handlers (`std/http`), which read and send bodies of any size in pieces, also straight to and from files (`std/os/file`), in one process or several that share a port; see [docs/architecture/networking.md](docs/architecture/networking.md).
- **REST APIs & web applications (Windows x86-64):** `std/web` makes routes out of plain functions (`app->get("/users/{id:int}", get_user)`), with JSON from the fields of classes, middleware, static files with caching and ranges, gzip, and an OpenAPI description of it all; see [docs/architecture/web.md](docs/architecture/web.md).
- **Dates, timers & logging (Windows x86-64):** `import "time"` has `time::DateTime` with calendar arithmetic, formats and local time, `time::Duration`, `time::Stopwatch` and timers for async programs; `import "log"` has levels, fields, named loggers, and outputs to the console and to plain, rolling and daily files, as text or JSON lines; see [docs/architecture/time-and-logging.md](docs/architecture/time-and-logging.md).
- **Desktop UI (Windows x86-64):** `std/gui` has windows with docked panels, buttons, lists, trees, tabs, menus and a code editor, all drawn by ProLang itself on a batched canvas (`std/gfx`). What it needs of the system is in four modules with a version for each platform; without a screen (`--platform headless`) the same program draws into memory. See [docs/architecture/gui.md](docs/architecture/gui.md).
- **XML:** A namespace-aware pull parser over bytes and a writer into them (`std/xml`).
- **SOAP (Windows x86-64):** SOAP 1.1 and 1.2 services over the HTTP server (`std/soap`): async operations, header blocks, faults, and a WSDL 1.1 description for client generators.
- **FFI, Inline `asm` & Intrinsics:** `@[extern(lib = "...", symbol = "...")]`, `@[psp_import(module = "...", nid = 0x...)]`, inline `asm`, and all 14 PSP Allegrex bit-manipulation intrinsics.
- **Zero-CRT Native Runtime:** Pure-ProLang bump/freelist allocator, conservative mark-and-sweep GC (`gc_collect`), opt-in scoped regions (`region_begin` / `region_end`), and managed string runtime (`std/runtime/gc.prl`, `std/runtime/string.prl`).
- **Packages (`prolang.json`):** Local SemVer package graphs and native DLL dependency binding & shipping (`docs/architecture/build-system.md`).
- **Native IDE & Debugger:** Built-in Win32/OpenGL IDE (`prolangc build ide` → `ide/ide.exe`) with integrated LSP (`std/lsp/`), formatting, Back/Forward navigation, and `.prldbg`/`.prlir` source-level debugging (`--debug`, `--listing`).

## Documentation & Examples

- **The ProLang Native Compiler Book:** [docs/book/README.md](docs/book/README.md) — 11 chapters documenting every language feature, exact native IR opcode (`0..52`), register allocation, backends, runtime, and debugging strictly from `compiler/*.prl`.
- **Examples:** [examples/README.md](examples/README.md) — runnable native examples covering every language feature from basics to custom attributes, floats & callbacks, async/await, packages, MIPS/Allegrex, and native Win32/OpenGL GUI (`std/gfx` / `std/gui`).
- **Architecture Docs:** [docs/architecture/native-ir.md](docs/architecture/native-ir.md), [docs/architecture/build-system.md](docs/architecture/build-system.md), [docs/architecture/debugger.md](docs/architecture/debugger.md), [docs/architecture/gui.md](docs/architecture/gui.md).

## Deprecated Stage-0 Compiler (`.NET` / C99 / WinForms)

The original C# / .NET Stage-0 bootstrap compiler (`src/ProLang/`, `src/ProLang.Runtime/`, `std/GLHelper/`, `std/WinFormsHelper/`, and `examples/legacy-stage0/`) is **deprecated and frozen**. All active compiler development, examples, and verification use the self-hosted native `prolangc` compiler exclusively. If a machine has no native seed binary on disk, `compiler/build.ps1 -FromStage0` remains available strictly as a cold-start recovery escape hatch.
