# The native debugger

`prolangc build --debug` writes a description of an x86-64 executable beside it, and the `std/debug` library uses that file and the Win32 debug API to stop a program, step it by source line and look at its variables. Both halves are ProLang source. The library has no user interface of its own: a caller drives it by calling `poll` in a loop.

```text
prolangc build app.prl -o app.exe --debug   writes app.exe and app.exe.prldbg
```

`--debug` accepts only x86-64 PE executables (`--target x86_64 --format pe`, which a single `.prl` file defaults to under `--debug`) and needs an output file. Any other combination is refused with one line and exit code 1. Without `--debug` the compiler's output is byte for byte what it is without this feature.

## What `--debug` changes in the code

| | Without | With `--debug` |
|---|---|---|
| Parameters and named locals | in registers where the allocator finds one | each in its own frame slot, addressed from `rbp`, for its whole scope |
| Consecutive source lines | may share an address when a line has no code | a `nop` keeps the addresses apart |
| Failed bounds, slice, string index and division checks | jump to one block per kind at the end of the function | jump to a block at the end of their statement, so the failure has the line and variables of the statement |
| Runtime modules (`std/runtime`) | | compiled as without `--debug` |

Every function the compiler generates starts with `push rbp; mov rbp, rsp` in both modes, so the frame chain needs no change. A few hand-written runtime routines have no frame; the metadata lists them as `leaf` (their return address is on top of the stack) or `entry` (`_start`, where the walk ends).

The markers that carry line and scope positions are IR instructions (`IR_DBG`) which only `--debug` emits, and which produce no code but the `nop` above.

## The `.prldbg` format, version 1

Text, one record per line, each ending in a line feed. Fields are separated by one space. A name is always the last field, because file and type names may contain spaces. The same input gives the same bytes: there is no timestamp, and the only absolute paths are those of the source files.

Addresses are RVAs (offsets from where the image is loaded) in lowercase hexadecimal without a prefix. All other numbers are decimal. Every table starts with its row count.

A small program, with most of the runtime's rows left out:

```text
prldbg 1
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
end
```

The records, in the order they appear:

`prldbg <version>`
: The first line. A reader refuses any version but its own.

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

`member <value> <name>`
: Follows an `enum`, once per member.

`field <offset> <type> <name>`
: Follows a `struct` or `class`, once per field, in order of declaration.

`globals <count>`, then `global <address> <type> <file> <line> <name>`
: File 0 marks a global of the runtime.

`funcs <count>`, then `func <start> <end> <body> <frame> <file> <line> <variables> <name>`
: In address order. `end` is the first address after the function and `body` the first after its prologue, where the parameters are in their slots. `frame` is `rbp`, `leaf` or `entry`. `line` is where the function is declared; file and line are 0 for functions of the runtime. `__prl_init_globals`, which runs the initialisers of the globals of every file, is also file 0 but does have line records. A generic function has one record per instance.

`var <role> <offset> <from> <to> <type> <name>`
: Follows a `func`, once per variable, in order of declaration. `role` is `param` or `local`. The variable is at `rbp + offset` and in scope from address `from` up to but not including `to`; a local's scope starts after its initialiser. An inner variable that hides an outer one of the same name comes after it.

`lines <count>`, then `line <address> <role> <file> <line>`
: In address order. A record covers the code up to the next one or the end of the function. `stmt` is the start of a statement, or of the condition of an `if`, `elif` or loop. `cont` is a place where execution returns to a line already begun, namely the increment of a `for`: stepping stops there, breakpoints do not.

`end`
: The last line. A file without it, or with a last line lacking its line feed, has been cut short.

`std/debug/info.prl` is the only reader. Its errors are:

| | |
|---|---|
| `no debug info: <file> does not exist (build with prolangc build --debug)` | |
| `not a ProLang debug info file` | the first word is wrong |
| `unsupported debug info version <n> (this debugger reads version 1)` | |
| `truncated debug info: the file ends after line <n>` | |
| `malformed debug info at line <n>: <what>` | a missing or invalid field, an unknown reference, or rows out of order |

## The library

| Module | |
|---|---|
| `debug/engine` | `DbgSession`: starting and ending, `poll`, breakpoints, stepping, and the way to everything below |
| `debug/inspect` | variables as text, and their children |
| `debug/stack` | the call stack |
| `debug/target` | the process: checked memory access, patches, thread registers, modules |
| `debug/info` | reads and searches the `.prldbg` file |
| `debug/win32` | the parts of the Win32 debug API used |

```prolang
let s: DbgSession = dbg_session_new("app.exe")
s->set_breakpoint("D:/work/app.prl", 12)
s->start(List<string>->new(), "")
while (s->poll())
{
    if (s.state == DbgState.STOPPED)
    {
        let frames: List<DbgFrame> = s->stack()
        let locals: List<DbgValue> = s->locals(frames->get(0))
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

A breakpoint is an `int3` over the first byte of a statement. `set_breakpoint` works in any state and returns a `DbgBreakpoint` whose `bound_line` is the line it stops at: the one asked for, or else the next one with code in the same function. It is 0 when there is none, and the breakpoint is kept but never hit. The initialisers of globals only bind on their own lines.

To run on from a breakpoint, the original byte is put back, the thread runs that one instruction with the trap flag set, and the `int3` returns. The library remembers every byte it replaced and puts it into whatever memory it returns, so no caller ever sees the patch.

### Runtime failures

A failed check, a failed `assert` and running out of memory are not exceptions: the program calls a runtime routine that prints a message and exits with code 1. The library keeps an `int3` of its own at the start of each such routine, which no breakpoint list shows. When one is hit, `failure` says what happened and `failure_text` says it in words:

| `DbgFailure` | Runtime routine | `failure_text` |
|---|---|---|
| `BOUNDS` | `__prl_bounds_fail` | `index out of range` |
| `SLICE_BOUNDS` | `__prl_slice_fail` | `slice bounds out of range` |
| `STRING_INDEX` | `__prl_str_index_fail` | `string index out of range` |
| `DIVISION_BY_ZERO` | `__prl_div_zero` | `division by zero` |
| `DIVISION_OVERFLOW` | `__prl_div_overflow` | `arithmetic overflow` |
| `ASSERTION` | `__prl_fail`, jumped to by `__prl_assert` | `assertion failed: <message>`, or `assertion failed` when it has none |
| `RUNTIME` | `__prl_fail` and `__prl_fail2`, called by the runtime | the runtime's message, as in `memory allocation failed` or `failed to read file: a.txt` |

At most 500 bytes of a message are read. `stack` leaves out the runtime's own frames, so the first frame is the function that failed. A statement over several lines is reported at its first line.

### Stepping

`step_into` and `step_over` run the current line one instruction at a time, but never enter a call that way. A call runs at full speed up to a temporary breakpoint:

* after the call; or
* for `step_into`, at `body` of the function called, when that function has line records. Calls into the runtime and into libraries have none and are stepped over.

The breakpoint after a call only counts when the stack pointer has the value it had before the call, so a recursive call that returns to the same place in a deeper frame does not end the step.

A step ends at the first `line` record with another line number, or on return to the caller. It then stops in the middle of the caller's line, with the value of the call not yet used. Stepping again finishes that line. `step_out` runs to the return address with the caller's stack pointer. A breakpoint on the way ends any step. When a step leaves the last function with source lines, by returning from `main` or from a callback, the program runs on.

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
| null reference | `null` |
| memory that cannot be read | `<unreadable 0x1000>` |

`children` expands one value by one level: fields, elements, or what a pointer points to, at most 256 per request. Nothing is followed that was not asked for, so cyclic objects need no special care.

### Pausing and ending

`pause` asks Windows to start a thread in the program that runs into a breakpoint. When that arrives, the session stops and reports the program's main thread.

`stop` ends the process from any state and returns once it is gone. The process also runs in a Job Object that is closed with the debugger, so nothing outlives it.

### The CONTEXT structure

`GetThreadContext` fails unless its 1232-byte structure starts at a multiple of 16. `DbgContext` allocates 16 bytes more than that and begins at the first aligned address inside. The collector does not move objects, so it stays aligned.

## In the IDE

`ide/debug.prl` runs one session from the IDE's event loop. What it shows is worked out in two modules without a window or a process, which `tests/ide` checks directly: `ide/breakpoints.prl` and `ide/debug_model.prl`.

* A debug build goes to `debug/<name>` under the usual output directory, so it never replaces what Build and Run produce.
* The loop calls `poll` once per pass and waits for window messages in between: 1 ms while a step or a pause is on its way, 15 ms while the program runs, 250 ms while it is stopped. A step has 150 ms before the panels are cleared as for a running program, so stepping does not flicker.
* Breakpoints are marks in the editor (`std/edit/marks`) and move with the text. The session keeps using the lines of the source it was built from. `ide_line_map` compares that text with the edited one, and gives the line to show for a stop and the line to set for a new breakpoint. A breakpoint on a line that is not in the program is drawn hollow. Breakpoints last as long as the IDE does; they are not saved.
* The Locals panel reads a value's children when it is opened, 100 at a time. What was open stays open after a step. The hover card reads one value and at most five children.
* While a modal dialog is open the loop does not run, so a program that causes a debug event then waits until the dialog is closed.

## Limits

* An enum cannot be named as a type in `prolangc`, so only variables declared without a type and initialised with a member (`let c = Color.GREEN`) are known to be enums. Parameters, fields and annotated variables are `int`. All enums are in the file, and `find_type` with `enum_member` names a value.
* A function's closing `}` is not a stop.
* Only the stepping thread is stopped precisely. While one thread runs the instruction under a breakpoint, another thread could pass the same breakpoint unseen.
* `pause` depends on the program being able to start a thread. If it is stuck while loading a library, the pause arrives when that is over.

## Tests

`tests/debug` debugs the programs in `tests/debug/targets`. They are built with `--debug` into one directory, whose path is the test program's argument:

```powershell
$cc = "artifacts/prolangc/prolangc-native.exe"
New-Item -ItemType Directory -Force artifacts/debug-tests | Out-Null
foreach ($t in "flow", "values", "split", "crash", "exit_code", "spin", "failures")
{
    & $cc build "tests/debug/targets/$t.prl" -o "artifacts/debug-tests/$t.exe" --debug
}
& $cc build tests/debug -o artifacts/debug-tests/debug-tests.exe
artifacts/debug-tests/debug-tests.exe artifacts/debug-tests
```

`src/ProLang.Tests/Compiler/DebugNativeTests.cs` does the same under xUnit, and asserts the complete `.prldbg` text of a small program. That text contains the address of every runtime function, so a change to the runtime or to code generation needs it updated:

```powershell
dotnet test -c Release src/ProLang.Tests/ProLang.Tests.csproj --filter "FullyQualifiedName~DebugNativeTests"
```
