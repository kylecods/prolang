# Chapter 7: Async Functions & Stackless State Machines

[← Chapter 6: Attributes & Reflection-Free Metadata](06-attributes-and-metadata.md) | [Table of Contents](README.md) | [Next: Chapter 8 — Target-Independent Native IR Reference →](08-native-ir-reference.md)

---

## 7.1 Language Model & Target Scope

Native `prolangc` implements **stackless cooperative `async` / `await`** (`compiler/ir_lower_async.prl`) on the **x86-64 target** (calling `async` / `Task<T>` on MIPS32 reports `"async functions and Task<T> are supported on the x86_64 target"`):

- **`async func name(params...) : Task<T>`** (free functions, generic functions, and `imp` methods): declares an asynchronous function. If the return type is omitted (`async func foo()`), the parser synthesizes `Task<void>`. `async extern func` is a parse error.
- **`await expr`** (`TokKind.KW_AWAIT = 36`, prefix precedence `10`): suspends the enclosing `async func` until the `Task<T>` produced by `expr` completes, then yields `T` (or `void` for `Task<void>`). Using `await` outside an `async func` or on a non-`Task<T>` value is a compile-time error.
- **`async func main()` / `async func main(args: [string])`**: automatically renamed internally to `__prl_async_main` while the compiler synthesizes a synchronous `main` wrapper that calls `block_on(__prl_async_main(...))`.
- **Cooperative task builtins** (`ScBuiltinKind.BI_BLOCK_ON = 47` .. `BI_TASK_IS_READY = 51`):
  - `block_on(task: Task<T>) : T` — runs `task`, and every spawned task with it, until `task` has finished, and returns `T` (or `void`).
  - `spawn(task: Task<T>) : Task<T>` — enqueues `task` onto the FIFO cooperative task queue and returns the same handle so callers can `await` it later.
  - `yield_now() : Task<void>` — creates a 32-byte task that returns pending (`0`) once, yielding control to other queued tasks, then completes (`1`) on its next poll.
  - `task_ready<T>(value: T) : Task<T>` — creates an already-completed `Task<T>` (`__state = -1`, `__result = value`).
  - `task_is_ready(task: Task<T>) : bool` — returns `task.__state < 0` (`true` if completed).
- **`std/async.prl`:** Provides higher-level helpers built on top of these primitives: `sleep_async(ms: int) : Task<void>` (a timer of `std/os/aio`, which costs no processor time while it runs), `AsyncEvent` (`set`, `reset`, `await event->wait()`), `async_join_sum(a: Task<int>, b: Task<int>) : Task<int>`, and `async_all_int(tasks: [Task<int>]) : Task<mut [int]>`.

---

## 7.2 Uniform `Task<T>` Heap Frame Layout

Whenever a program references `Task` or declares an `async func`, `sc_ensure_task_decl(prog)` (`compiler/ast.prl`) injects a synthetic generic `class Task<T>`. Every `Task<T>` — whether created by an `async func`, `yield_now()`, or `task_ready<T>()` — begins with the **exact same 24-byte header**, followed by `__result` at offset `+24` and (for state machines) saved parameters, locals, loop state, and awaited child slots:

```text
Offset   Size     Field           Meaning
─────────────────────────────────────────────────────────────────────────
+0       8 bytes  __poll          Function pointer: func(frame: *mut uint8) : int
                                  Returns 0 = Pending, 1 = Ready
+8       4 bytes  __state         0 = initial, 1..K = suspended at await #k, -1 = completed
+12      4 bytes  __sched         0 = polled by whoever awaits it, else its scheduler state:
                                  1 = PARKED, 2 = QUEUED, 3 = RUNNING, 4 = WOKEN while running
+16      8 bytes  __link          __sched == 0: the scheduled task that awaits it
                                  otherwise:    list of the tasks waiting for it to finish
+24      sizeof(T) __result       Result storage (rounded to 8 bytes; reserved for Task<void> too)
+32..    varies   frame locals    Parameters, named locals, for-loop counters/bounds, child tasks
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
     - Otherwise → `call res = __prl_async_await(child)` (see 7.4); if `res != 0` jump to `L_done`, else return `0` (Pending).
  4. At `L_done:`, reads `child.__result` (scalar, slice pair, or value struct copy at `[child + 24]`).
- For `return expr`: stores the result into `[frame + 24]` (`__result`), stores `-1` into `[frame + 8]` (`__state`), and emits `ret #1` (Ready).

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

The constructor allocates `async_frame_size` bytes via `__prl_alloc`, stores `&foo$poll` at `[frame+0]`, `0` at `[frame+8]` (`__state`), `0` at `[frame+12]` (`__sched`) and `[frame+16]` (`__link`), stores every incoming parameter (scalars, slice pairs, or copied value structs) into its preassigned frame offset, and returns `frame`.

---

## 7.4 Scheduler & GC-Rooted Run Queue (`std/runtime/async.prl`)

The scheduler is ordinary ProLang. For every x86-64 program that uses async (`sc_program_uses_async`), objects included, the loader adds `std/runtime/async.prl`, and generated code calls it by name:

- **`__prl_async_block_on(root)`:** Schedules `root` and runs scheduled tasks, oldest first, until `root.__state < 0`. When none can run it calls the idle function, and if there is nothing to wait for either, fails with `async deadlock: every task is waiting and nothing can wake one`.
- **`__prl_async_spawn(task)`:** Puts `task` in the run queue unless it is null, finished, or scheduled already.
- **`__prl_async_await(task)`:** An `await` whose task is not finished. A task nobody scheduled is polled in place, so a chain of nested calls is *one* scheduled task. For a scheduled one the current task is added to its waiters. Returns `1` if the task has finished now, `0` to suspend.
- **`__prl_async_yield_poll(frame)`:** The poll function of `yield_now()`: wakes the current task and returns `0` (Pending) the first time, `1` (Ready) the second.

**Tasks run only when woken.** A suspended task is `PARKED`, in no list, until `__prl_async_wake(task)` puts it back in the queue: when a task it awaits finishes, or when library code calls it. That is how `std/async` and `std/os/aio` wait for timers and I/O without polling: they record `__prl_async_current()` in a class field, `await __prl_async_suspend()`, and check their condition again once woken. `__prl_async_set_idle(f)` installs the function that waits in the operating system while no task can run. See [networking.md](../architecture/networking.md).

The run queue is a ring buffer whose address is a global of that module. Globals of `runtime/` modules are not GC roots; the two that hold tasks (`__prl_async_queue`, `__prl_async_running`) are marked **`@[gc_root]`**, which makes `layout_globals()` place them before `mod.user_data_end`, inside `[RT_GC_GLOBALS_START, RT_GC_GLOBALS_END)`. A popped slot is zeroed so that finished tasks are not kept alive.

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

The program's own functions in the exact IR emitted by `prolangc-native.exe build 07_async.prl --target x86_64 --format obj --emit-ir`:

```text
func compute$poll (params 1, vregs 25, frame objects 0)
    param v0 = #0
    load v23 = [v0+8] (4)
    br v23 eq #0 -> L0
    br v23 eq #1 -> L1
    const v24 = #1
    ret v24
L0:
    load v1 = [v0+32] (4)
    add v2 = v1, #1
    ext v3 = v2 sx32
    store [v0+40] = v3 (4)
    const v4 = #32
    call v5 = __prl_alloc(v4)
    lea_func v6 = &__prl_async_yield_poll
    store [v5+0] = v6 (8)
    const v7 = #0
    store [v5+8] = v7 (4)
    const v8 = #0
    store [v5+12] = v8 (4)
    const v9 = #0
    store [v5+16] = v9 (8)
    store [v0+48] = v5 (8)
    const v10 = #1
    store [v0+8] = v10 (4)
L1:
    load v11 = [v0+48] (8)
    load v12 = [v11+8] (4)
    br v12 lt #0 -> L2
    call v13 = __prl_async_await(v11)
    br v13 ne #0 -> L2
    const v14 = #0
    ret v14
L2:
    const v15 = #0
    load v16 = [v0+40] (4)
    mul v17 = v16, #2
    ext v18 = v17 sx32
    store [v0+24] = v18 (4)
    const v19 = #-1
    store [v0+8] = v19 (4)
    const v20 = #1
    ret v20
    const v21 = #-1
    store [v0+8] = v21 (4)
    const v22 = #1
    ret v22

func compute (params 1, vregs 8, frame objects 0)
    param v0 = #0
    const v1 = #56
    call v2 = __prl_alloc(v1)
    lea_func v3 = &compute$poll
    store [v2+0] = v3 (8)
    const v4 = #0
    store [v2+8] = v4 (4)
    const v5 = #0
    store [v2+12] = v5 (4)
    const v6 = #0
    store [v2+16] = v6 (8)
    ext v7 = v0 sx32
    store [v2+32] = v7 (4)
    ret v2

func __prl_async_main$poll (params 1, vregs 18, frame objects 0)
    param v0 = #0
    load v16 = [v0+8] (4)
    br v16 eq #0 -> L0
    br v16 eq #1 -> L1
    const v17 = #1
    ret v17
L0:
    const v1 = #20
    call v2 = compute(v1)
    call v3 = __prl_async_spawn(v2)
    store [v0+32] = v3 (8)
    load v4 = [v0+32] (8)
    store [v0+48] = v4 (8)
    const v5 = #1
    store [v0+8] = v5 (4)
L1:
    load v6 = [v0+48] (8)
    load v7 = [v6+8] (4)
    br v7 lt #0 -> L2
    call v8 = __prl_async_await(v6)
    br v8 ne #0 -> L2
    const v9 = #0
    ret v9
L2:
    load v10 = [v0+48] (8)
    load v11 = [v10+24] (4)
    store [v0+40] = v11 (4)
    load v12 = [v0+40] (4)
    call v13 = __prl_print_int(v12)
    const v14 = #-1
    store [v0+8] = v14 (4)
    const v15 = #1
    ret v15

func __prl_async_main (params 0, vregs 6, frame objects 0)
    const v0 = #56
    call v1 = __prl_alloc(v0)
    lea_func v2 = &__prl_async_main$poll
    store [v1+0] = v2 (8)
    const v3 = #0
    store [v1+8] = v3 (4)
    const v4 = #0
    store [v1+12] = v4 (4)
    const v5 = #0
    store [v1+16] = v5 (8)
    ret v1

func main (params 0, vregs 2, frame objects 0)
    call v0 = __prl_async_main()
    call v1 = __prl_async_block_on(v0)
    ret
```

Trace the 56-byte `compute` frame directly in `compute` and `compute$poll`:
- `[v0+0]`: `&compute$poll`, `[v0+8]`: `__state`, `[v0+12]`: `__sched`, `[v0+16]`: `__link`, `[v0+24]`: `__result` (`int`)
- `[v0+32]`: parameter `x` (written by `compute`, read at `L0`)
- `[v0+40]`: local `a = x + 1` (written at `L0`, survives suspension, read at `L2`)
- `[v0+48]`: child `Task<void>` returned by `yield_now()` (polled by `__prl_async_await` at `L1`)
- In `__prl_async_main$poll`, `t` was passed through `__prl_async_spawn`, so it is scheduled on its own: `__prl_async_await(v6)` at `L1` registers the main task as waiting for it and returns `0`, and the main task is parked. When `t` finishes the scheduler wakes it; `L1` then sees `t.__state < 0`, and `L2` loads `t.__result` from `[v10+24]` and prints `42`!

---

**Next:** [Chapter 8: Target-Independent Native IR Reference →](08-native-ir-reference.md)
