# Chapter 7: Async Functions & Stackless State Machines

[← Chapter 6: Attributes & Reflection-Free Metadata](06-attributes-and-metadata.md) | [Table of Contents](README.md) | [Next: Chapter 8 — Target-Independent Native IR Reference →](08-native-ir-reference.md)

---

## 7.1 Language Model & Target Scope

Native `prolangc` implements **stackless cooperative `async` / `await`** (`compiler/ir_lower_async.prl`) on the **x86-64 target** (calling `async` / `Task<T>` on MIPS32 reports `"async functions and Task<T> are supported on the x86_64 target"`):

- **`async func name(params...) : Task<T>`** (free functions, generic functions, and `imp` methods): declares an asynchronous function. If the return type is omitted (`async func foo()`), the parser synthesizes `Task<void>`. `async extern func` is a parse error.
- **`await expr`** (`TokKind.KW_AWAIT = 36`, prefix precedence `10`): suspends the enclosing `async func` until the `Task<T>` produced by `expr` completes, then yields `T` (or `void` for `Task<void>`). Using `await` outside an `async func` or on a non-`Task<T>` value is a compile-time error.
- **`async func main()` / `async func main(args: [string])`**: automatically renamed internally to `__prl_async_main` while the compiler synthesizes a synchronous `main` wrapper that calls `block_on(__prl_async_main(...))`.
- **Cooperative task builtins** (`ScBuiltinKind.BI_BLOCK_ON = 47` .. `BI_TASK_IS_READY = 51`):
  - `block_on(task: Task<T>) : T` — drives `task` and any spawned background tasks to completion and returns `T` (or `void`).
  - `spawn(task: Task<T>) : Task<T>` — enqueues `task` onto the FIFO cooperative task queue and returns the same handle so callers can `await` it later.
  - `yield_now() : Task<void>` — creates a 24-byte task that returns pending (`0`) once, yielding control to other queued tasks, then completes (`1`) on its next poll.
  - `task_ready<T>(value: T) : Task<T>` — creates an already-completed `Task<T>` (`__state = -1`, `__result = value`).
  - `task_is_ready(task: Task<T>) : bool` — returns `task.__state < 0` (`true` if completed).
- **`std/async.prl`:** Provides higher-level helpers built on top of these primitives: `sleep_async(ms: int) : Task<void>` (polls Win32 `GetTickCount64` + `yield_now()` + `thread_sleep(1)`), `async_join_sum(a: Task<int>, b: Task<int>) : Task<int>`, and `async_all_int(tasks: [Task<int>]) : Task<mut [int]>`.

---

## 7.2 Uniform `Task<T>` Heap Frame Layout

Whenever a program references `Task` or declares an `async func`, `sc_ensure_task_decl(prog)` (`compiler/ast.prl`) injects a synthetic generic `class Task<T>`. Every `Task<T>` — whether created by an `async func`, `yield_now()`, or `task_ready<T>()` — begins with the **exact same 16-byte header**, followed by `__result` at offset `+16` and (for state machines) saved parameters, locals, loop state, and awaited child slots:

```text
Offset   Size     Field           Meaning
─────────────────────────────────────────────────────────────────────────
+0       8 bytes  __poll          Function pointer: func(frame: *mut uint8) : int
                                  Returns 0 = Pending, 1 = Ready
+8       4 bytes  __state         0 = initial, 1..K = suspended at await #k, -1 = completed
+12      4 bytes  __spawned       0 = owned by awaiting parent, 1 = enqueued in FIFO run queue
+16      sizeof(T) __result       Result storage (0 bytes for Task<void>, rounded to 8 bytes)
+24..    varies   frame locals    Parameters, named locals, for-loop counters/bounds, child tasks
```

All allocations use non-atomic `__prl_alloc(frame_size)` (from `std/runtime/gc.prl`) so the conservative garbage collector **traces every pointer, string, class, slice, and child `Task<T>` stored inside a suspended frame** — surviving `gc_collect()` across suspension points!

---

## 7.3 Compilation Pipeline Inside `compiler/ir_lower_async.prl`

Lowering an `async func foo(p0, ...)` splits it into **two IR functions**:

```mermaid
flowchart TD
    AST["async func foo AST"] --> Hoist["1. AST Await-Hoisting (async_hoist_stmt / async_hoist_expr)"]
    Hoist --> Poll["2. State Machine Function: foo$poll(frame)"]
    Hoist --> Ctor["3. Constructor Function: foo(p0, ...) -> Task<T>"]
    Poll --> Splice["4. Splice Forward-Only Entry Dispatcher after param v0 = #0"]
```

### Phase 1: AST Await-Hoisting (`async_hoist_stmt`, `async_hoist_expr`)

Because a suspension point (`await`) must save every intermediate value live across it into the heap frame, `async_hoist_stmt` rewrites nested `await` expressions into fresh temporary locals (`__aw_tmp_N`) **before** IR emission:
- Evaluates operands strictly left-to-right (e.g., `foo(await a(), await b())` hoists `a()` then `b()`).
- Preserves short-circuit semantics for `&&` and `||` by expanding them into `if` statements when the RHS contains an `await`.
- Transforms `while (cond_with_await)` into `while (true) { let c = ...; if (!c) { break } ... }`.
- Protects L-value evaluation order for `arr[i] = await f()` (hoisting `i` before `await f()`).

### Phase 2: Heap-Backed Locals & Suspension Emission (`lower_await_expr`)

Inside `foo$poll(frame)`:
- Every parameter, named local, `for`-loop counter/bound, and awaited child `Task<U>` is allocated a slot in `frame` (`async_alloc_field(size)`, 8-byte aligned).
- For each `await child_expr`:
  1. Allocates an 8-byte `child_off` in `frame`, evaluates `child_expr`, and stores the child task pointer into `[frame + child_off]`.
  2. Stores the next resume state ID `k` (`1, 2, ...`) into `[frame + 8]` (`__state`).
  3. Emits resume label `L_resume_k:` and checks the child task:
     - If `child.__state < 0` → already done, jump straight to `L_done`.
     - If `child.__spawned != 0` → child is polled by the run queue; return `0` (Pending) without double-polling.
     - Otherwise → load `child.__poll`, invoke `call_ind res = (poll)(child)`; if `res != 0` jump to `L_done`, else return `0` (Pending).
  4. At `L_done:`, reads `child.__result` (scalar, slice pair, or value struct copy at `[child + 16]`).
- For `return expr`: stores the result into `[frame + 16]` (`__result`), stores `-1` into `[frame + 8]` (`__state`), and emits `ret #1` (Ready).

### Phase 3: Forward-Only Entry Dispatcher Splice

Once `foo$poll`'s body is lowered, `lower_async_function` knows all `K` resume labels `L_resume_0 .. L_resume_K`. It splices a linear entry dispatch block **immediately after `param v0 = #0`** (also shifting `inst_files` and `inst_lines` in lockstep):

```text
    load vS = [v0+8] (4)
    br vS eq #0 -> L0
    br vS eq #1 -> L1
    ...
    const vDone = #1
    ret vDone
```

Because every dispatch jump targets strictly forward labels (`L0`, `L1`, ...), **no spurious backward edges are introduced** — preserving `ir_regalloc.prl`'s invariant that every backward branch is a genuine loop back-edge!

### Phase 4: Constructor Function `foo(p0, ...)`

The constructor allocates `async_frame_size` bytes via `__prl_alloc`, stores `&foo$poll` at `[frame+0]`, `0` at `[frame+8]` (`__state`), `0` at `[frame+12]` (`__spawned`), stores every incoming parameter (scalars, slice pairs, or copied value structs) into its preassigned frame offset, and returns `frame`.

---

## 7.4 Cooperative Executor & GC-Rooted Run Queue

When `program_uses_async()` is true, `layout_globals()` reserves 24 bytes in `.data` **strictly before `mod.user_data_end`** (`async_q_ptr_off`, `async_q_len_off`, `async_q_cap_off`). Because these 24 bytes sit inside `[RT_GC_GLOBALS_START, RT_GC_GLOBALS_END)`, the conservative GC automatically traces the heap-allocated queue buffer (`__prl_alloc(cap * 8)`) and every spawned task pointer inside it!

On demand, `emit_async_runtime_helpers()` emits three pure-IR runtime functions:
- **`__prl_async_yield_poll(frame)`:** State `0 → 1` returns `0` (Pending); state `1 → -1` returns `1` (Ready).
- **`__prl_async_spawn(task)`:** Ignores null, already-completed (`__state < 0`), or already-spawned (`__spawned != 0`) tasks; sets `__spawned = 1`; grows the queue (`16`, then doubling) via `__prl_alloc`; appends `task`.
- **`__prl_async_block_on(root)`:** Loops until `root.__state < 0`. Each tick polls `root` directly (unless `root.__spawned != 0`), then walks the FIFO queue `0..q_len-1`: completed or null entries are compacted left and the vacated tail slot is **zeroed** so completed tasks are not retained by the GC.

---

## 7.5 Real IR Example: Complete Async State Machine & Executor

Source (`07_async.prl`):

```prolang
async func compute(x: int) : Task<int>
{
    let a: int = x + 1
    await yield_now()
    return a * 2
}

async func main()
{
    let t: Task<int> = spawn(compute(20))
    let r: int = await t
    print(r)
}
```

Exact IR emitted by `prolangc-native.exe build 07_async.prl --target x86_64 --format obj --emit-ir`:

```text
func compute$poll (params 1, vregs 26, frame objects 0)
    param v0 = #0
    load v24 = [v0+8] (4)
    br v24 eq #0 -> L0
    br v24 eq #1 -> L1
    const v25 = #1
    ret v25
L0:
    load v1 = [v0+24] (4)
    add v2 = v1, #1
    ext v3 = v2 sx32
    store [v0+32] = v3 (4)
    const v4 = #24
    call v5 = __prl_alloc(v4)
    lea_func v6 = &__prl_async_yield_poll
    store [v5+0] = v6 (8)
    const v7 = #0
    store [v5+8] = v7 (4)
    const v8 = #0
    store [v5+12] = v8 (4)
    store [v0+40] = v5 (8)
    const v9 = #1
    store [v0+8] = v9 (4)
L1:
    load v10 = [v0+40] (8)
    load v11 = [v10+8] (4)
    br v11 lt #0 -> L2
    load v12 = [v10+12] (4)
    br v12 ne #0 -> L3
    load v13 = [v10+0] (8)
    call_ind v14 = (v13)(v10)
    br v14 ne #0 -> L2
L3:
    const v15 = #0
    ret v15
L2:
    const v16 = #0
    load v17 = [v0+32] (4)
    mul v18 = v17, #2
    ext v19 = v18 sx32
    store [v0+16] = v19 (4)
    const v20 = #-1
    store [v0+8] = v20 (4)
    const v21 = #1
    ret v21
    const v22 = #-1
    store [v0+8] = v22 (4)
    const v23 = #1
    ret v23

func compute (params 1, vregs 7, frame objects 0)
    param v0 = #0
    const v1 = #48
    call v2 = __prl_alloc(v1)
    lea_func v3 = &compute$poll
    store [v2+0] = v3 (8)
    const v4 = #0
    store [v2+8] = v4 (4)
    const v5 = #0
    store [v2+12] = v5 (4)
    ext v6 = v0 sx32
    store [v2+24] = v6 (4)
    ret v2

func __prl_async_main$poll (params 1, vregs 20, frame objects 0)
    param v0 = #0
    load v18 = [v0+8] (4)
    br v18 eq #0 -> L0
    br v18 eq #1 -> L1
    const v19 = #1
    ret v19
L0:
    const v1 = #20
    call v2 = compute(v1)
    call v3 = __prl_async_spawn(v2)
    store [v0+24] = v3 (8)
    load v4 = [v0+24] (8)
    store [v0+40] = v4 (8)
    const v5 = #1
    store [v0+8] = v5 (4)
L1:
    load v6 = [v0+40] (8)
    load v7 = [v6+8] (4)
    br v7 lt #0 -> L2
    load v8 = [v6+12] (4)
    br v8 ne #0 -> L3
    load v9 = [v6+0] (8)
    call_ind v10 = (v9)(v6)
    br v10 ne #0 -> L2
L3:
    const v11 = #0
    ret v11
L2:
    load v12 = [v0+40] (8)
    load v13 = [v12+16] (4)
    store [v0+32] = v13 (4)
    load v14 = [v0+32] (4)
    call v15 = __prl_print_int(v14)
    const v16 = #-1
    store [v0+8] = v16 (4)
    const v17 = #1
    ret v17

func __prl_async_main (params 0, vregs 5, frame objects 0)
    const v0 = #48
    call v1 = __prl_alloc(v0)
    lea_func v2 = &__prl_async_main$poll
    store [v1+0] = v2 (8)
    const v3 = #0
    store [v1+8] = v3 (4)
    const v4 = #0
    store [v1+12] = v4 (4)
    ret v1

func main (params 0, vregs 2, frame objects 0)
    call v0 = __prl_async_main()
    call v1 = __prl_async_block_on(v0)
    ret
```

Trace the 48-byte `compute` frame directly in `compute` and `compute$poll`:
- `[v0+0]`: `&compute$poll`, `[v0+8]`: `__state`, `[v0+12]`: `__spawned`, `[v0+16]`: `__result` (`int`)
- `[v0+24]`: parameter `x` (written by `compute`, read at `L0`)
- `[v0+32]`: local `a = x + 1` (written at `L0`, survives suspension, read at `L2`)
- `[v0+40]`: child `Task<void>` returned by `yield_now()` (polled via `call_ind` at `L1`)
- In `__prl_async_main$poll`, `t` was passed through `__prl_async_spawn` (`__spawned == 1`), so `L1` sees `v8 != 0` and jumps straight to `L3` (returning `0` / Pending) while `__prl_async_block_on` advances `t` on the FIFO queue until `t.__state < 0`, at which point `L2` loads `t.__result` from `[v12+16]` and prints `42`!

---

**Next:** [Chapter 8: Target-Independent Native IR Reference →](08-native-ir-reference.md)
