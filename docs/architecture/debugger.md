# The native debugger

`prolangc build --debug` writes a description of an x86-64 executable beside it, and the `std/debug` library uses that file and the Win32 debug API to stop a program, step it by source line, IR instruction or machine instruction, and look at its variables and registers. `prolangc build --listing` writes the same kind of description of a normal build, from which the library makes IR and assembly listings. Both halves are ProLang source. The library has no user interface of its own: a caller drives it by calling `poll` in a loop.

```text
prolangc build app.prl -o app.exe --debug                writes app.exe and app.exe.prldbg
prolangc build app.prl -o app.exe --listing              writes app.exe, app.exe.prldbg and app.exe.prlir
prolangc build app.prl --target wasm -o app.wasm --debug --listing
                                                         writes app.wasm, app.wasm.prldbg and app.wasm.prlir
```

The options can be combined, for the IR of a debug build. `--listing` never changes a byte of the executable.

Both work on x86-64 PE executables (`--target x86_64 --format pe`, which a single `.prl` file defaults to with either) and WebAssembly 1.0 modules (`--target wasm`), and need an output file. Any other combination is refused with one line and exit code 1. Without `--debug` the output is byte for byte what it is without this feature.

## What `--debug` changes in the code

| | Without | With `--debug` |
|---|---|---|
| Parameters and named locals | in registers where the allocator finds one | each in its own frame slot, addressed from `rbp`, for its whole scope |
| Consecutive source lines | may share an address when a line has no code | a `nop` keeps the addresses apart |
| Failed bounds, slice, string index and division checks | jump to one block per kind at the end of the function | jump to a block at the end of their statement, so the failure has the line and variables of the statement |
| Runtime modules (`std/runtime`) | | compiled as without `--debug` |

Every function the compiler generates starts with `push rbp; mov rbp, rsp` in both modes, so the frame chain needs no change. A few hand-written runtime routines have no frame; the metadata lists them as `leaf` (their return address is on top of the stack) or `entry` (`_start`, where the walk ends).

The markers that carry line and scope positions are IR instructions (`IR_DBG`) which only `--debug` emits, and which produce no code but the `nop` above.

## The `.prlir` file

The IR of every function compiled from IR, as text: a heading, one instruction per line, labels, and as comments (`; app.prl:12`) where source lines begin, which variable is in which frame object, and where scopes end.

```text
func clamp (params 3, vregs 7, frame objects 0)
    param v0 = #0
    param v1 = #1
    param v2 = #2
    ; listed.prl:10
    br v2 ule #1 -> L0
    load v4 = [v1+4] (4)
    ; listed.prl:11
    br v0 le v4 -> L1
    ret v4
```

It is the IR the backend consumes, not a copy made earlier: `ir_dump_module` runs after the last pass over it, and code generation reads the same instruction lists. Names are the compiler's own, so the method `Cart->add` is `Cart__add` here. Quotes in a string literal are escaped.

## The `.prldbg` format, version 2

Text, one record per line, each ending in a line feed. Fields are separated by one space. A name is always the last field, because file and type names may contain spaces. The same input gives the same bytes: there is no timestamp, and the only absolute paths are those of the source files.

Addresses are RVAs (offsets from where the image is loaded) in lowercase hexadecimal without a prefix. All other numbers are decimal. Every table starts with its row count.

A small program, with most of the runtime's rows left out:

```text
prldbg 2
build debug
image 1000 1000 344f 6000 188
files 2
file D:/work/small.prl
file D:/work/other.prl
types 4
type int 4 -1 0 int
type uint 8 -1 0 uint64
type enum 4 -1 2 Level
member 1 LOW
member 9 HIGH
type class 16 -1 2 Item
field 0 0 level
field 8 3 next
globals 17
global 6100 0 1 15 limit
...
imports 17
...
funcs 79
func 1000 103c 1000 entry 0 0 0 _start
func 103c 1044 103c leaf 0 0 0 __prl_slice_alloc
...
func 1d71 1e15 1d7d rbp 1 17 4 main
var local -16 1d87 1e0c 2 level
var local -24 1daa 1e0c 3 item
...
lines 11
line 1d5c stmt 1 15
line 1dd2 stmt 1 24
line 1def cont 1 22
...
irs 43
ir 36 1d5c 4 6 7 3 5
...
lives 3
live 36 2 0 10 1 2 1 11 2 2
...
end
```

The records, in the order they appear:

`prldbg <version>`
: The first line. A reader refuses any version but its own.

`build <kind>`
: `debug` for a `--debug` build, `plain` for one with only `--listing`. A plain one has no `var` rows, and its `line` rows are only good for a listing: they say where the code of a line begins, not where it can be stopped at. The debugger refuses it.

`image <entry> <text> <text size> <data> <data size>`
: The entry point, and the RVA and size of the code and data sections.

`files <count>`, then `file <path>`
: Source files as absolute paths with `/` separators. Records refer to them by number, from 1; 0 stands for the runtime's own source, which is not listed.

`types <count>`, then `type <kind> <size> <element> <count> <name>`
: Records refer to types by number, from 0. `element` is a type number, or -1 when the kind has none.

| kind | size | element | count |
|---|---|---|---|
| `int`, `uint`, `float` | 1, 2, 4 or 8 | -1 | 0 |
| `bool`, `char` | 1 | -1 | 0 |
| `string` | 8, the reference; the characters' length is the 8 bytes before the first | -1 | 0 |
| `enum` | 4 | -1 | members |
| `struct` | bytes, stored in place | -1 | fields |
| `class` | bytes of the object; a variable holds an 8-byte reference | -1 | fields |
| `slice` | 16: address, then length as 8 bytes | element type | 0 |
| `array` | bytes, stored in place | element type | elements |
| `pointer` | 8 | type pointed to | 0 |
| `func` | 8, the address of the code | -1 | 0 |
| `task` | 8, pointer to the heap `Task<T>` frame | result type, or -1 for `Task<void>` | 0 |

`member <value> <name>`
: Follows an `enum`, once per member.

`field <offset> <type> <name>`
: Follows a `struct` or `class`, once per field, in order of declaration.

`globals <count>`, then `global <address> <type> <file> <line> <name>`
: File 0 marks a global of the runtime.

`imports <count>`, then `import <address> <library>!<function>`
: In address order: the slots of the import table, through which calls to other modules go.

`funcs <count>`, then `func <start> <end> <body> <frame> <file> <line> <variables> <name>`
: In address order. `end` is the first address after the function and `body` the first after its prologue, where the parameters are in their slots. `frame` is `rbp`, `leaf`, `entry`, or `wasm` (for WebAssembly modules, where addresses are file byte offsets inside the Code section and `var` displacements are offsets inside the function's shadow-stack frame). `line` is where the function is declared; file and line are 0 for functions of the runtime. `__prl_init_globals`, which runs the initialisers of the globals of every file, is also file 0 but does have line records. A generic function has one record per instance.

`var <role> <offset> <from> <to> <type> <name>`
: Follows a `func`, once per variable, in order of declaration. `role` is `param` or `local` for stack variables at `rbp + offset`. For an `async func`'s poll function, `aframe` gives the `rbp + offset` slot holding the heap `Task` frame pointer, and `aparam` / `alocal` give positive byte offsets inside that heap frame. A variable is in scope from address `from` up to but not including `to`; a local's scope starts after its initialiser. An inner variable that hides an outer one of the same name comes after it.

`lines <count>`, then `line <address> <role> <file> <line>`
: In address order. A record covers the code up to the next one or the end of the function. `stmt` is the start of a statement, or of the condition of an `if`, `elif` or loop. `cont` is a place where execution returns to a line already begun, namely the increment of a `for`: stepping stops there, breakpoints do not.

`irs <count>`, then `ir <function> <address> <count> <size>...`
: One row per function compiled from IR; the runtime routines written in machine code have none. `function` is the number of the `func` record, from 0. The first IR instruction has its code at `address`, and each `size` is the number of bytes of one instruction, in the order of the `.prlir` text. The code of the instructions follows on without gaps. A size is 0 when an instruction became part of another or needs no code. Comments and labels are not instructions.

`lives <count>`, then `live <function> <count> (<register> <place> <from> <to>)...`
: Where the virtual registers of a function are, for the functions of a debug build outside the runtime modules (`lives 0` in a plain build). A value of virtual register `register` that is still going to be read is in `place` whenever one of the IR instructions `from` to `to` is about to run. `place` is the number of a machine register, or, when it is negative, an offset from `rbp`.

`end`
: The last line. A file without it, or with a last line lacking its line feed, has been cut short.

`std/debug/info.prl` is the only reader. Its errors are:

| | |
|---|---|
| `no debug info: <file> does not exist (build with prolangc build --debug)` | |
| `not a ProLang debug info file` | the first word is wrong |
| `unsupported debug info version <n> (this debugger reads version 2)` | |
| `truncated debug info: the file ends after line <n>` | |
| `malformed debug info at line <n>: <what>` | a missing or invalid field, an unknown reference, or rows out of order |

## The library

| Module | |
|---|---|
| `debug/engine` | `debug::Session`: starting and ending, `poll`, breakpoints, stepping, and the way to everything below |
| `debug/machine` | the part of `debug::Session` below the source: steps and breakpoints by instruction, registers, IR registers |
| `debug/listing` | IR, assembly (x86-64 or WebAssembly) and binary (headers, sections and hex/ASCII dump) listings; needs no session |
| `debug/inspect` | variables as text, and their children |
| `debug/stack` | the call stack |
| `debug/target` | the process or WASM linear memory: checked memory access, patches, thread registers, modules |
| `debug/info` | reads and searches the `.prldbg` file |
| `debug/win32` | the parts of the Win32 debug API used |
| `wasm/module`, `wasm/disasm`, `wasm/vm`, `wasm/web_host` | pure-ProLang WebAssembly 1.0 decoder, disassembler, Binary formatter, debug VM, and `std/gfx` host bridge for `--platform web` modules |

```prolang
let s: debug::Session = debug::session_new("app.exe")
s->set_breakpoint("D:/work/app.prl", 12)
s->start(List<string>->new(), "")
while (s->poll())
{
    if (s.state == debug::State.STOPPED)
    {
        let frames: List<debug::Frame> = s->stack()
        let locals: List<debug::Value> = s->locals(frames->get(0))
        s->step_over()
    }
}
```

Windows ties a debuggee to the thread that started it, so all calls must come from one thread.

### States

`IDLE` until `start`, then `RUNNING`. A breakpoint, the end of a step or `pause` gives `STOPPED`, an unhandled exception gives `CRASHED`, a runtime failure gives `FAILED`, and the end of the program gives `EXITED`. `reason` tells the kinds of stop apart. While `STOPPED`, `CRASHED` or `FAILED` the program is frozen and its stack and variables can be read; `is_stopped` covers all three. Only a `STOPPED` program can be stepped. `resume` after a crash lets the exception end the program, and after a failure it lets the runtime print its message and exit. A session that has ended can be started again with the same breakpoints.

### `poll`

`poll` handles the debug events that have arrived and moves output into `out_lines`, `err_lines` and `debug_lines` (what the program passed to `OutputDebugString`). It stops taking events after 256 of them or once 8 ms have gone by, whichever is first, and reads at most 16 KB from each pipe. Nothing the program does makes it wait: a program that computes causes no events at all, and `poll` returns at once.

There is one short wait. While a thread runs a single instruction for a step, or to get past a breakpoint, `poll` waits up to 1 ms for the event that instruction is about to cause. Otherwise a line would take as many polls as it has instructions.

### Breakpoints

A breakpoint is an `int3` over the first byte of a statement. `set_breakpoint` works in any state and returns a `debug::Breakpoint` whose `bound_line` is the line it stops at: the one asked for, or else the next one with code in the same function. It is 0 when there is none, and the breakpoint is kept but never hit. The initialisers of globals only bind on their own lines.

To run on from a breakpoint, the original byte is put back, the thread runs that one instruction with the trap flag set, and the `int3` returns. The library remembers every byte it replaced and puts it into whatever memory it returns, so no caller ever sees the patch.

### Runtime failures

A failed check, a failed `assert` and running out of memory are not exceptions: the program calls a runtime routine that prints a message and exits with code 1. The library keeps an `int3` of its own at the start of each such routine, which no breakpoint list shows. When one is hit, `failure` says what happened and `failure_text` says it in words:

| `debug::Failure` | Runtime routine | `failure_text` |
|---|---|---|
| `BOUNDS` | `__prl_bounds_fail` | `index out of range` |
| `SLICE_BOUNDS` | `__prl_slice_fail` | `slice bounds out of range` |
| `STRING_INDEX` | `__prl_str_index_fail` | `string index out of range` |
| `DIVISION_BY_ZERO` | `__prl_div_zero` | `division by zero` |
| `DIVISION_OVERFLOW` | `__prl_div_overflow` | `arithmetic overflow` |
| `NO_ARM` | `__prl_no_arm` | `no arm of the switch fits the value` |
| `ASSERTION` | `__prl_fail`, jumped to by `__prl_assert` | `assertion failed: <message>`, or `assertion failed` when it has none |
| `RUNTIME` | `__prl_fail` and `__prl_fail2`, called by the runtime | the runtime's message, as in `memory allocation failed` or `failed to read file: a.txt` |

At most 500 bytes of a message are read. `stack` leaves out the runtime's own frames, so the first frame is the function that failed. A statement over several lines is reported at its first line.

### Stepping

`step_into` and `step_over` run the current line one instruction at a time, but never enter a call that way. A call runs at full speed up to a temporary breakpoint:

* after the call; or
* for `step_into`, at `body` of the function called, when that function has line records. Calls into the runtime and into libraries have none and are stepped over.

The breakpoint after a call only counts when the stack pointer has the value it had before the call, so a recursive call that returns to the same place in a deeper frame does not end the step.

A step ends at the first `line` record with another line number, or on return to the caller. It then stops in the middle of the caller's line, with the value of the call not yet used. Stepping again finishes that line. `step_out` runs to the return address with the caller's stack pointer. A breakpoint on the way ends any step. When a step leaves the last function with source lines, by returning from `main` or from a callback, the program runs on.

For `async func` code, the debugger tracks the active heap `Task` frame pointer (`aframe`):

* `step_into` on `await` or `block_on` enters the awaited task's poll function when it is unfinished and has source lines.
* `step_over` across a suspending `await` parks at the poll function's `body` conditioned on the same task frame, so concurrent tasks running the same function do not steal the step.
* `step_out` (and completion returns) wait until the task's state is finished (`< 0`) and return to its inline awaiter, parked waiter task, or synchronous `block_on` caller.

### Stepping by instruction

`step_inst_into`, `step_inst_over` and `step_inst_out` step by machine instruction. *Into* enters every function of the executable, those of the runtime included. A call into a library is run as a whole, as every call is for *over*. *Out* runs until the function the program is really in has returned, whether or not it has source lines.

`step_ir_into`, `step_ir_over` and `step_ir_out` step by IR instruction, in functions that were compiled from IR. A step ends when the program is in the code of another IR instruction. That is at its beginning, except after a return: then the program is in the middle of the call that has returned.

`set_addr_breakpoint` sets a breakpoint at the instruction with a given RVA. It is separate from those by line, may share an address with one, and ends any step like them.

`pc_rva` is the address of the next instruction, whether it has a source line or not. `registers` gives the 16 general registers, `rip`, the flags, and the low 8 bytes of `xmm0` to `xmm3`, the only ones compiled code uses. `ir_values` gives the virtual registers of the innermost function that hold a value still to be read, with the place each is in.

### Listings

```prolang
let l: debug::Listing = debug::listing_load("app.exe", debug::ListingKind.ASSEMBLY)
l->begin("C:/work/app", "C:/prolang/std", false, true)
while (l->advance()) { }
```

`begin` takes the program's folder, the folder in it that does not count (the library, when it is there), whether to list all functions or only those whose source is in the program's folder, and whether to show instruction bytes. `advance` lists one function. The IR is the text of the `.prlir` file and the instructions are formatted by `x64/disasm`. The module adds headings with source positions, source lines, labels, and the names of functions, imports and globals:

```text
with_tax:  ; main.prl:28
  00001dc2  55                              push rbp
  ; main.prl:32  let tax: int = amount * sales_tax / 100
  00001dd1  4c 8d 1d 28 53 00 00            lea r11, [sales_tax]
```

Every line knows its address, IR instruction and source line, so the same object finds the line of an address, of an IR instruction or of a source line. `include` adds a function that is outside the chosen scope.

`debug::ListingKind.BINARY` formats structured binary metadata (WebAssembly 1.0 magic/version/sections/imports/exports/memory or PE32+ headers/sections) followed by an incremental 16-byte hex + ASCII dump, mapping RVAs and WASM file offsets bidirectionally (`line_of_rva` / `code_at`). On the CLI, `prolangc disasm <file.wasm> [--validate]` also disassembles WebAssembly 1.0 modules directly.

### WebAssembly debugging

When `debug::session_new("app.wasm")` loads a `.prldbg` whose functions use `frame = "wasm"`, `debug::Session` runs the module inside the built-in pure-ProLang WebAssembly 1.0 debug VM (`std/wasm/vm.prl`) instead of Win32 `DebugActiveProcess`:

* Source breakpoints, address breakpoints, Step Over / Into / Out (by source line, IR instruction, or WASM instruction), Pause, Continue, Stop, Call Stack, and live Locals/Globals/Structs/Classes/Strings/Slices all work identically — `debug::Target.read_raw` reads straight from the VM's linear memory so `debug/inspect` requires zero target-specific code.
* Modules compiled with `--platform web` (such as `examples/46-web-widget-showcase`) automatically bind all `web.*` imports through `std/wasm/web_host.prl` to `std/gfx`, opening an interactive desktop GPU preview window while debugging (or running in memory when `session.wasm_headless = true`).
* `registers()` exposes the WASM program counter (file byte offset), operand stack depth, runtime globals (`$sp`, `$ret_b`, data bounds, init flag), linear memory pages/bytes, step count, and the top operand stack values.

### The call stack

Frames are found through the `rbp` chain, from the innermost to `main` or `__prl_init_globals`, at most 1000 of them. When the thread is inside a system library, the library's own unwind tables lead back to the program, and all of it shows as one frame named `[external code]`. The walk ends at a return address outside the program, so in a callback the stack begins at the callback.

### Values

| Type | Text |
|---|---|
| integers, `float32`, `float64` | as `string()` gives |
| `bool`, `char` | `true`, `'q'`, `'\n'` |
| `string` | `"text"` with escapes, the first 200 bytes followed by `...` when it is longer |
| enum | the member's name, or the number when no member has it |
| struct, class | `{...}` |
| slice, fixed array | `[length]` |
| pointer | the address |
| function value | the function's name |
| `Task<T>` | `pending`, `ready` (with a `result` child when `T` is not `void`), or `null` |
| null reference | `null` |
| memory that cannot be read | `<unreadable 0x1000>` |

`children` expands one value by one level: fields, elements, or what a pointer points to, at most 256 per request. Nothing is followed that was not asked for, so cyclic objects need no special care.

### Pausing and ending

`pause` asks Windows to start a thread in the program that runs into a breakpoint. When that arrives, the session stops and reports the program's main thread.

`stop` ends the process from any state and returns once it is gone. The process also runs in a Job Object that is closed with the debugger, so nothing outlives it.

### The CONTEXT structure

`GetThreadContext` fails unless its 1232-byte structure starts at a multiple of 16. `debug::Context` allocates 16 bytes more than that and begins at the first aligned address inside. The collector does not move objects, so it stays aligned.

## In the IDE

`ide/debug.prl` runs one session from the IDE's event loop. What it shows is worked out in two modules without a window or a process, which `tests/ide` checks directly: `ide/breakpoints.prl` and `ide/debug_model.prl`.

* A debug build goes to `debug/<name>` under the usual output directory, so it never replaces what Build and Run produce.
* The loop calls `poll` once per pass and waits for window messages in between: 1 ms while a step or a pause is on its way, 15 ms while the program runs, 250 ms while it is stopped. A step has 150 ms before the panels are cleared as for a running program, so stepping does not flicker.
* Breakpoints are marks in the editor (`std/edit/marks`) and move with the text. The session keeps using the lines of the source it was built from. `ide::line_map` compares that text with the edited one, and gives the line to show for a stop and the line to set for a new breakpoint. A breakpoint on a line that is not in the program is drawn hollow. Breakpoints last as long as the IDE does; they are not saved.
* The Locals panel reads a value's children when it is opened, 100 at a time. What was open stays open after a step. The hover card reads one value and at most five children.
* View > IR (`Ctrl+Shift+I`), View > Assembly (`Ctrl+Shift+A`, x86-64 or WebAssembly 1.0) and View > Binary (`Ctrl+Shift+B`, structured headers/sections + hex/ASCII dump) (`ide/listing.prl`, with `ide/listing_model.prl` for what needs no window) show listings in read-only tabs. Clicking a `.wasm`, `.exe`, `.dll`, `.obj` or `.o` file in Explorer also opens it in a read-only Binary Inspector tab. A listing belongs to one build: the project's normal one, or during a session the debug build, which the IDE always makes with `--debug --listing`. An edit in one of its files marks it as out of date, and the next build replaces it, at the same place of the same function.
* Build > Switch Target (or the `x86-64` / `WASM` toolbar button) switches the active project between native x86-64 and WebAssembly; projects with `index.html` (such as `examples/46-web-widget-showcase`) or `"target": "wasm"` default to `WASM`. In `WASM` mode, `F5` debugs inside the built-in WebAssembly VM (with a live GPU preview window for `--platform web` apps), and `Ctrl+F5` launches `server.prl` when present or opens the Binary view of the built `.wasm`.
* The active tab decides what a step is: a source line in a file, a machine/WASM instruction in Assembly or Binary, an IR instruction in IR. The status bar says so. `F9` or a click in the gutter of a listing sets an address breakpoint. In IR an address breakpoint in the middle of an instruction is drawn hollow. These breakpoints last as long as the session, because addresses belong to one build.
* Call Stack starts at the function the program is really in, also in the runtime. The source tab shows the innermost function with source.
* Registers marks the values that have changed since the last stop. While the IR tab is active, Locals begins with the IR registers of the innermost function.
* While a modal dialog is open the loop does not run, so a program that causes a debug event then waits until the dialog is closed.

## Limits

* An enum cannot be named as a type in `prolangc`, so only variables declared without a type and initialised with a member (`let c = Color.GREEN`) are known to be enums. Parameters, fields and annotated variables are `int`. All enums are in the file, and `find_type` with `enum_member` names a value.
* A function's closing `}` is not a stop.
* An IR register is only shown where the compiler's liveness analysis says its value is still to be read. The rest are not in any known place.
* Only the stepping thread is stopped precisely. While one thread runs the instruction under a breakpoint, another thread could pass the same breakpoint unseen.
* `pause` depends on the program being able to start a thread. If it is stuck while loading a library, the pause arrives when that is over.

## Tests

`tests/debug` debugs the programs in `tests/debug/targets`. They are built with `--debug` (`listed` with `--listing`) into one directory, whose path is the test program's argument:

```powershell
$cc = "artifacts/prolangc/prolangc-native.exe"
New-Item -ItemType Directory -Force artifacts/debug-tests | Out-Null
foreach ($t in "flow", "values", "split", "crash", "exit_code", "spin", "failures")
{
    & $cc build "tests/debug/targets/$t.prl" -o "artifacts/debug-tests/$t.exe" --debug
}
& $cc build tests/debug/targets/listed.prl -o artifacts/debug-tests/listed.exe --listing
& $cc build tests/debug -o artifacts/debug-tests/debug-tests.exe
artifacts/debug-tests/debug-tests.exe artifacts/debug-tests
```

`src/ProLang.Tests/Compiler/DebugNativeTests.cs` does the same under xUnit, and asserts the complete `.prldbg` text of a small program, and that `--listing` leaves executables unchanged. That text contains the address of every runtime function, so a change to the runtime or to code generation needs it updated:

```powershell
dotnet test -c Release src/ProLang.Tests/ProLang.Tests.csproj --filter "FullyQualifiedName~DebugNativeTests"
```
