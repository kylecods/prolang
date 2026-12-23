# Memory model

ProLang has two kinds of user-defined aggregate, and they differ in exactly one way: whether a value
of that type *is* the data or *refers to* it.

```prolang
struct Point { x: int, y: int }     // a value — assigning copies it
class  Node  { value: int, next: Node }   // a reference — assigning aliases it
```

Everything else about them is the same. Same field syntax, same creation expression, same generics,
no methods on either.

## Which to reach for

Use `struct` by default. It is a plain aggregate with no allocation, no identity and no null, and it
is what every existing ProLang program is built from.

Use `class` when the data has *identity* — when two names should see each other's writes, or when a
type has to refer to itself:

- **Recursive shapes.** A struct cannot contain itself by value; that has no finite size and is a
  compile error naming the cycle. A linked list, a tree, an AST, an environment chain: all classes.
- **Shared mutable state.** A struct passed to a function is copied, so assigning to a scalar field
  of the parameter is invisible to the caller. This is the single most common ProLang trap, and it
  is why so much of `std/` keeps its counters in an `array<int>` — writes *through* an array
  reference are visible where writes to a scalar field are not. A class removes the need for that.

```prolang
func bump(c: Counter) : void {
    c.count = c.count + 1     // visible to the caller iff Counter is a class
}
```

## Aliasing is the trade

The cost of a class is that assignment no longer copies:

```prolang
let a = Counter { count: 1 }
let b = a
b.count = 5
// a.count is now 5
```

The only cue distinguishing that from the struct behaviour is the declaration keyword, which may be
in another file. Hover shows `class Counter` or `struct Counter` for this reason.

## `null`

A class variable may hold `null`, and a class field left unwritten starts as `null`. Dereferencing
one is a runtime failure, not a compile error — there is no definite-assignment analysis and no
non-nullable reference type.

`null` converts to a class type and to `any`. It deliberately does **not** convert to `string`,
`array<T>` or `map<K, V>`, even though all three are nullable underneath; those stay non-null so that
existing string- and array-heavy code keeps its guarantees. `let x = null` is an error, because there
is nothing to infer — write the type.

Comparing a value type against `null` is an error rather than a constant `false`, on the grounds that
it is always a mistake.

## Lifetime: the backends differ

This is the part to read before writing an allocation-heavy program.

| | `--emit-msil` (.NET) | `prolangc --target x86_64` (native Windows PE) | `--emit-c` / `--emit-psp` |
|---|---|---|---|
| where a `struct` lives | stack / inline value | stack / inline value (hidden `sret` for large returns) | stack / inline value |
| where a `class` / slice / string lives | the CLR heap | chunked `VirtualAlloc` bump heap + segregated free lists | the runtime arena, `native/prl_memory.h` |
| reclaimed automatically? | **yes**, by the CLR tracing GC | **yes**, by the non-moving conservative mark-and-sweep GC | **no**, never |
| opt-in scoped regions (`import "memory"`) | logical depth counter (CLR GC manages objects) | 4 MB linear scratch slab, O(1) bulk rewind on `region_end` | not yet wired |

### .NET (`--emit-msil`)

On .NET a class, string, or slice that becomes unreachable is collected by the CLR GC, and a program
may allocate indefinitely.

### Native x86-64 (`prolangc --target x86_64`)

The native x86-64 runtime ([std/runtime/gc.prl](../../std/runtime/gc.prl), [compiler/x64_gc.prl](../../compiler/x64_gc.prl) and [compiler/x64_runtime.prl](../../compiler/x64_runtime.prl)) combines three layers. The allocator, conservative mark-and-sweep GC, segregated free lists, and opt-in scoped regions are written in ProLang in the standard library (`runtime/gc`) and compiled into every PE32+ executable, leaving only a tiny register-spill trampoline (`__prl_gc_collect`) and low-level Win32/entry stubs in assembly:

1. **Allocate less by default.** Value `struct` literals stay on the stack (with hidden `sret`
   returns and inline small copies), and primitive-element slices and strings are flagged `ATOMIC`
   (pointer-free) so the collector skips scanning their payloads.
2. **Chunked bump allocation + non-moving conservative mark-and-sweep GC.** Small allocations
   (`<= 512 KB`) bump-allocate out of 4 MB `VirtualAlloc` chunks with 16-byte object headers and a
   32 KB per-chunk granule start bitmap (enabling O(1) interior-pointer lookup for strings and
   sub-slices). Allocations larger than 512 KB get dedicated 64 KB-aligned chunks. When bytes
   allocated since the last cycle reach the adaptive threshold (`max(8 MB, 2 * live_bytes)`), the
   collector spills callee-saved registers onto the stack, conservatively scans the stack, user
   globals, and any active region slab, drains an 8,192-entry mark stack (with full-heap overflow
   rescan fallback), and coalesces dead blocks onto 16 segregated free lists. New objects then go
   into these runs the same way as into a new chunk: a piece of up to 32 KB is zeroed and becomes
   the open area, from which objects are taken by moving its start. Dead large chunks go back to the
   OS via `VirtualFree`, and so do empty normal ones beyond what is allocated until the next cycle;
   the others are kept, as getting them anew costs a page fault for every 4 KB.
3. **Opt-in scoped bump regions (`import "memory"`).** Per-frame hot paths that want zero GC
   pressure can wrap temporary work in `let m: int = region_begin()` ... `region_end(m)`. While a
   region is open, small allocations bump directly out of a lazily allocated 4 MB linear scratch
   slab (falling back to the GC heap if the slab fills), and `region_end(m)` rewinds and zeroes the
   rewound slice in bulk. **Safety rule:** never let a reference allocated inside a region escape
   past its matching `region_end(m)`; use normal GC allocation for anything that outlives the scope.
   Calling `gc_collect()` triggers an explicit collection cycle on both native x86-64 and .NET.
4. **Arenas around requests (`runtime/arena`).** What a server allocates for a reply is garbage once
   that is sent, but the collector has to look at everything the program keeps to find that out. The
   HTTP server puts an arena around each request that is answered without waiting: its objects lie in
   one stretch of the open area, and afterwards the start of that is simply moved back.

Unlike a region, an arena is safe for any code. A program that has arenas (one that serves HTTP; others
are not changed at all) checks its stores: `compiler/ir_arena.prl` marks those that might put the address
of a heap object somewhere it outlives the function, leaving out constants, numbers, the function's own
frame and small objects it has just made, and the backend adds a compare for each. The first one that
puts an address from the arena outside of it ends the arena. Nothing is moved or copied: the objects are
ordinary ones, with headers, and the collector takes over. So a handler that adds to a global list costs
what it did before, and all others leave no garbage.

The memory is also kept when a request allocates more than the open area has room for, when a collection
happens meanwhile, and when the handler waits for something: what it has allocated by then is referred
to by its task. `runtime/arena_check` is the check on all this. With `arena_check_on()` every piece of
memory is searched for references to an arena before it is taken back, which is far too slow for use but
does not rely on the compiler; `tests/runtime`, `tests/http`, `tests/web` and `tests/soap` run with it.

What it is good for is a program that keeps a lot. With one million objects kept, the longest reply to
`GET /ping` took 20 ms with arenas and 178 to 216 ms without, since that is how long a collection takes.
With little on the heap a collection is short, and throughput was the same either way.

### C and PSP (`--emit-c` / `--emit-psp`)

On the C and PSP backends every allocation comes from one process-lifetime bump arena and nothing is
ever freed — `Arena_Pop_To` exists in `native/arena.h` and has no callers.

When that arena runs out, the program aborts with a message naming the limit rather than returning
null and crashing later somewhere unrelated. `DEFAULT_RESERVE` in `native/arena.h` sets the size:
16MB on desktop, 4MB on the PSP, whose whole heap is 8MB. On the PSP (8 MB total heap, 32-bit
addresses), scoped arena resets remain the planned reclamation path rather than a collector.

## What a class costs

Every class literal is a heap allocation where a struct would have been a stack value. For something
like the UI display list, which builds one flat `array<int>` per frame and touches no other memory,
that is a real regression: one allocation per node instead of one per frame. `std/ui` is written
around an integer arena for that reason and stays that way.

Classes are justified by expressiveness — by the programs that could not be written at all — not by
performance.

## Emission

`TypeEmitter.EmitStruct` is the one place that decides value versus reference. A struct becomes a
sealed `System.ValueType` with `SequentialLayout`; a class becomes a sealed `System.Object` with a
parameterless constructor and no layout attribute, because pinning field order would stop the runtime
packing reference fields. Everything downstream — boxing, default values, field assignment, casts,
array element access — reads the Cecil flag rather than a ProLang symbol, so it follows from that one
choice.

On the C backend a class is `Name*`, allocated by a generated `prl_new_Name(...)` that calls
`prl_alloc_zero`, and reached with `->`. The struct definition C emits is identical for both kinds;
only naming, passing and member access differ.

## Related

- `docs/architecture/boxing.md` — why `any` boxes, and why reference types were not the fix for it
- `docs/architecture/ui-toolkit.md` — the integer arena, and why it stays
- `docs/architecture/dotnet-backend.md` — the rest of the type mapping
