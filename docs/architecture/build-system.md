# The package build system

The self-hosted compiler, `prolangc`, builds *packages*: directories described by a
`prolang.json` manifest that names the package, gives its version, and lists what it depends on —
other ProLang packages and native libraries. The build system is written in ProLang, lives in the
standard library, and is what the compiler itself is built with.

```
prolangc build <package-dir | manifest.json>   # build a package
prolangc build                                 # the package in the current directory
prolangc deps  <package-dir | manifest.json>   # print the resolved dependency graph
prolangc build file.prl ...                    # a single file, with no manifest: as before
```

## A package

```
editor/
  prolang.json
  src/
    main.prl
    buffer.prl
  vendor/
    sqlite3.dll
```

```json
{
  "name": "editor",
  "version": "1.4.0",
  "description": "A small text editor",
  "entry": "main.prl",
  "source": "src",
  "target": "x86_64",
  "output": "bin/editor.exe",
  "dependencies": {
    "textkit": { "path": "../textkit", "version": "^2.1.0" },
    "sqlite3": { "native": "sqlite3.dll", "path": "vendor/sqlite3.dll" },
    "user32":  { "native": "user32.dll" }
  }
}
```

| Field | Required | Meaning |
|---|---|---|
| `name` | yes | Lowercase letters, digits, `-` and `_`, starting with a letter, at most 64 characters. Not the name of a built-in module (`io`, `fs`, `string`, …). It is the first segment of every import that reaches into the package. |
| `version` | yes | A [semantic version](https://semver.org): `MAJOR.MINOR.PATCH`, optionally `-prerelease` and `+build`. |
| `description` | no | Free text. |
| `source` | no | The directory inside the package that holds its modules. Default: the package directory. |
| `entry` | no | A module under `source`. For a program, the file with `main`; for a library, what a bare `import "textkit"` loads. Required to build the package itself. |
| `target` | no | The target when `--target` is not given. A package without one builds for `x86_64`. |
| `format` | no | The output format when `--format` is not given. |
| `output` | no | Where the result goes, relative to the package directory. Default: `<name>.exe` (or `.obj`, `.o`, `.bin`, by format) in the package directory. Missing directories are created. |
| `dependencies` | no | What the package uses, by name. |

Anything else is an error, so a misspelt `dependancies` is reported rather than ignored. A
manifest is validated completely: every problem is reported, each with its line and column.

Options on the command line win over the manifest: `-o`, `--target`, `--format`, `--std`.

## Dependencies

Each entry of `dependencies` is one of two things.

**A ProLang package** — `{ "path": DIR, "version": CONSTRAINT }`. `path` is the package's
directory (or its manifest file), relative to the manifest that names it, or absolute. `version`
is optional; when present, the package found there must satisfy it:

| Constraint | Accepts |
|---|---|
| `1.2.3`, `=1.2.3` | exactly that version |
| `^1.2.3` | 1.2.3 and later with the leftmost non-zero number unchanged: below 2.0.0. `^0.2.3` is below 0.3.0, `^0.0.3` below 0.0.4 |
| `~1.2.3` | 1.2.3 and later patches: below 1.3.0 |
| `>=`, `>`, `<=`, `<` | ordered against that version |
| `*` | anything |
| `>=1.0.0 <2.0.0` | several, separated by spaces: all must hold |

Versions are written in full — `^1.2` is an error, not a guess.

The key must be the package's own name. Imports find a package by that name, so the two cannot
differ, and one name is one package: two dependencies anywhere in the graph that are both called
`textkit` but lead to different directories are an error.

**A native library** — `{ "native": FILE, "path": FILE-TO-SHIP }`. `native` is the file name
the program is bound to at run time, such as `user32.dll`. `path` is optional: a copy of the
library inside the package, which the build places beside the output under the `native` name. A
library that is part of the operating system has no `path`.

Dependencies are local. Nothing is downloaded and there is no registry, so there is no lock file
either: the manifests are the whole description of a build.

### What resolution checks

`prolangc build` and `prolangc deps` resolve the whole graph before anything is compiled, and
report every problem found:

- a dependency's directory has no manifest;
- the package found there has a different name than the dependency;
- the package does not satisfy the version constraint;
- packages depend on each other in a cycle (`dependency cycle: y -> z -> y`);
- two packages have the same name;
- a native library's `path` is not a file, or two packages ship different files under one
  library name.

## Imports

In a package build every source file belongs to a package: the one whose import reached it. That
decides what its imports mean.

| Import | Resolves to |
|---|---|
| `import "io"` | A built-in module, as always. |
| `import "buffer.prl"` | A file relative to the importing file, which must stay inside its package's `source` directory. |
| `import "textkit/wrap"` | `wrap.prl` in the `source` directory of `textkit` — when the importing file's own package lists `textkit` as a dependency. |
| `import "textkit"` | The `entry` module of `textkit`. |
| `import "collections/list"` | The standard library — any extensionless import whose first segment is not one of the package's dependencies. |

Only direct dependencies count. If `editor` depends on `textkit` and `textkit` on `unicode`,
`editor` cannot import `unicode/...` until its own manifest lists it; the error names the manifest
to add it to. A dependency whose name would shadow a standard library module actually imported
(`collections/list` with a dependency called `collections`) is reported as ambiguous rather than
resolved one way or the other.

A package is what is built and depended on; a namespace is what its names are in. The two are
declared apart, but a library package does well to put its modules in a namespace of its own name
(`namespace textkit`), so that a program writes `textkit::wrap` and nothing of it can collide with the
program's own names.

## Native libraries

Source code binds a native function with `@[extern]`:

```prolang
@[extern(lib = "sqlite3", symbol = "sqlite3_libversion_number")]
extern func db_version() : int32
```

When a package is built as an executable, each `@[extern]` function is held to the manifest of
the package it is in:

- `lib` must name a native dependency that package declares — by its key (`sqlite3`) or by its
  file name, with or without `.dll`, in any case. An undeclared library is an error naming the
  function, the library and the manifest.
- The function is bound to the file name the manifest gives. The source can say
  `lib = "sqlite3"` and the manifest decide that this means `winsqlite3.dll`.
- A function with no `lib` binds the C runtime, `ucrtbase.dll`; the package declares it as
  `"c": { "native": "ucrtbase.dll" }`.

After the executable is written, every native library in the graph that has a `path` is copied
beside it.

Native dependencies are libraries loaded at run time: on Windows, DLLs named in the executable's
import table. `prolangc` has no linker, so static libraries and object files cannot be
dependencies. For the same reason natives are bound only in executables — a relocatable object
(`--format coff`, `elf`) leaves its externs unresolved for whichever linker consumes it, and a
MIPS/PSP build resolves `@[psp_import]` functions through the firmware — so those builds neither
check nor ship them.

The imports the compiler's own startup and I/O code needs (`ExitProcess`, `WriteFile`, … from
`kernel32.dll`) are part of every executable and are not governed by any manifest.

## The standard library is a package

`std/prolang.json` makes the standard library a package named `std`, with a version and the one
native library its runtime modules bind (`kernel32.dll`).

A manifest may list it like any dependency, which pins both where it is and which versions are
acceptable:

```json
"dependencies": {
  "std": { "path": "../std", "version": "^0.4.0" }
}
```

A package that does not list it gets the standard library the compiler finds for itself (see
[the native pipeline](native-ir.md#strings-and-the-runtime)); that copy joins the
graph too when it has a manifest. Either way its modules are imported without a prefix
(`import "collections/list"`); `import "std/collections/list"` also works where `std` is listed.
`--std <dir>` overrides the location in both cases.

## The compiler builds itself this way

`compiler/prolang.json`:

```json
{
  "name": "prolangc",
  "version": "0.3.0",
  "description": "The self-hosted ProLang compiler",
  "entry": "cli.prl",
  "target": "x86_64",
  "dependencies": {
    "std": { "path": "../std", "version": "^0.4.0" },
    "kernel32": { "native": "kernel32.dll" }
  }
}
```

`compiler/build.ps1` bootstraps in three steps. Stage-0, the C# compiler, compiles
`compiler/cli.prl` as a plain file — it knows nothing about manifests — into Stage-1. From there
on it is a package build: Stage-1 runs `prolangc build compiler` to produce the native Stage-2,
and Stage-2 runs the same command to produce Stage-3, which must be byte-identical to Stage-2.
The manifest supplies the entry module, the target and the standard library, so neither command
passes `--target` or `--std`.

Because Stage-0 still has to compile it, the compiler's own source imports only standard library
modules and its own files. That is all a package needs to remain compilable by both compilers;
`import "<dependency>/<module>"` is understood by `prolangc` only.

## Where the code is

| Module | |
|---|---|
| [`std/json.prl`](../../std/json.prl) | Strict RFC 8259 parser into a node arena (`json::Doc`); positions on every node. |
| [`std/path.prl`](../../std/path.prl) | Path text operations: normalize, join, directory, file name, extension, containment. |
| [`std/semver.prl`](../../std/semver.prl) | Versions, their ordering, and constraints. |
| [`std/pkg/manifest.prl`](../../std/pkg/manifest.prl) | Reads and validates one `prolang.json` (`pkg::Manifest`, `pkg::Dep`). |
| [`std/pkg/graph.prl`](../../std/pkg/graph.prl) | Resolves a manifest and everything it depends on (`pkg::Graph`). |
| [`compiler/loader.prl`](../../compiler/loader.prl) | Package-aware import resolution; binds `@[extern]` functions to native dependencies. |
| [`compiler/cli.prl`](../../compiler/cli.prl) | `build` for packages, `deps`, output defaults, shipping native libraries. |

The five `std` modules are ordinary library code: any program can `import "json"` or
`import "pkg/graph"`. They are tested by the package `tests/std` (`native.prl` runs `test_json`,
`test_path`, `test_semver` and `test_manifest`), which `compiler/verify.ps1` builds and runs with the
other suites. The frozen .NET compiler cannot build them any more, as they use `switch` and
`namespace`; what it still builds is run by `tests/std/run_tests.prl`.

## Limits

- Dependencies are directories on the local machine. There is no registry, no download, no
  git or URL source.
- Native dependencies are run-time libraries for Windows x86-64 executables. Nothing checks that
  a shipped file is a valid library, exports the symbols bound from it, or has any particular
  version.
- A package is built from source every time, together with all of its dependencies, into one
  program. There are no precompiled packages and no incremental builds.
- Manifests are a `prolangc` feature. The C# compiler (`prolang`) compiles files and ignores
  them.
- Paths are passed to Windows as bytes, as everywhere in `prolangc`; see the known limits of
  [the native pipeline](native-ir.md#known-limits) for what that means for non-ASCII paths.
