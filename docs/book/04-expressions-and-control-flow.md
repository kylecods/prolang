# Chapter 4: Expressions, Places & Control Flow

[← Chapter 3: Types & Memory Layout](03-types-and-memory-layout.md) | [Table of Contents](README.md) | [Next: Chapter 5 — Functions, Methods, Generics & FFI →](05-functions-methods-generics-and-ffi.md)

---

## 4.1 Places, Address-Taking & `analyze_addr_taken`

Before lowering a function body (`compiler/ir_lower.prl`), the compiler runs `analyze_addr_taken` across its AST to find every local variable whose address is taken via `&x` or `&mut x`:

- **Ordinary scalar locals** live directly in one virtual register (`IrLocal.vreg`), or two virtual registers `(vreg, vreg2)` for a slice.
- **Address-taken scalar/slice locals**, **all value structs**, **all fixed arrays**, and **every named local in `--debug` builds** (`in_memory(name)`) live in stack **frame objects** (`IrLocal.slot`), addressed by `IR_LOADF` / `IR_STOREF` / `IR_LEA_FRAME`.
- **Async locals** (inside `async func`) live at fixed byte offsets inside the heap-allocated `Task<T>` state-machine frame (`IrLocal.async_off`), addressed via `[async_frame_vreg + offset]` (see [Chapter 7](07-async-and-state-machines.md)).

### Place Abstraction (`IrAddr`)

Every addressable memory location (`x`, `arr[i]`, `s.field`, `p.*`, `g_global`) lowers to an `IrAddr`:
- `kind = 0`: `[vreg base + off]` → accessed with `IR_LOAD` / `IR_STORE`
- `kind = 1`: `frame[base] + off` → accessed with `IR_LOADF` / `IR_STOREF`

When lowering a struct literal or struct-returning call directly into a local variable or field, `IrLower` passes a destination hint (`hint_kind`, `hint_base`, `hint_off`) so the value is constructed **in place** without an intermediate stack copy.

---

## 4.2 Evaluation Order, `hold()` & Aliasing Safety

In a non-SSA IR where mutable scalar locals reuse the same virtual register (`vlocal[v] == 1`), evaluating `lhs + rhs` when `rhs` assigns to a local referenced in `lhs` (for example `x + (x = 5)`) would overwrite `x`'s vreg before the `add` runs.

`compiler/ir_lower_expr.prl` prevents this with two memoized helpers:
- `expr_may_assign(expr_idx)`: walks `expr_idx` iteratively and caches `1` (no `EX_ASSIGN`) or `2` (contains `EX_ASSIGN`) in `assign_flags`.
- `hold(v, later_expr)`: if `vlocal[v] == 1` **and** `expr_may_assign(later_expr)` is true, copies `v` into a fresh temporary vreg `t` (`mov t = v`) preserving `vnorm[t] = vnorm[v]`. Otherwise it returns `v` with zero extra instructions.

---

## 4.3 Indexing, Slicing, Pointers & Bounds Traps

### Real IR Example: Fixed Arrays, Repeat Loops, Slicing, `slice_alloc`, `for` & `&mut`

Source (`03_mem.prl`):

```prolang
func slice_sum(s: [int]) : int
{
    let acc: int = 0
    for (let i = 0 to s.len - 1)
    {
        acc = acc + s[i]
    }
    return acc
}

func ptr_bump(p: *mut int)
{
    p.* = p.* + 1
}

func main()
{
    let arr: [int; 4] = [10, 20, 30, 40]
    let sub: [int] = arr[1..3]
    let rep: [int; 3] = [5; 3]
    let dyn: mut [int] = slice_alloc<int>(2)
    dyn[0] = slice_sum(sub)
    dyn[1] = rep[0]
    let x: int = 41
    ptr_bump(&mut x)
}
```

Exact IR emitted by `prolangc-native.exe build 03_mem.prl --target x86_64 --format obj --emit-ir`:

```text
func slice_sum (params 2, vregs 14, frame objects 0)
    param v0 = #0
    param v1 = #1
    ; 03_mem.prl:3
    const v3 = #0
    ; 03_mem.prl:4
    const v5 = #0
    sub v7 = v1, #1
    ext v6 = v7 sx32
L0:
    br v5 gt v6 -> L2
    ; 03_mem.prl:6
    br v5 uge v1 -> L3
    shl v9 = v5, #2 (8)
    add v10 = v0, v9
    load v11 = [v10+0] (4)
    add v12 = v3, v11
    ext v3 = v12 sx32
L1:
    ; 03_mem.prl:4
    add v5 = v5, #1
    jmp L0
L2:
    ; 03_mem.prl:8
    ret v3
    ret
    ; no source line
L3:
    trap bounds

func ptr_bump (params 1, vregs 4, frame objects 0)
    param v0 = #0
    ; 03_mem.prl:13
    load v1 = [v0+0] (4)
    add v2 = v1, #1
    ext v3 = v2 sx32
    store [v0+0] = v3 (4)
    ret

func main (params 0, vregs 28, frame objects 3)
    ; 03_mem.prl:18
    const v0 = #10
    storef frame0+0 = v0 (4)
    const v1 = #20
    storef frame0+4 = v1 (4)
    const v2 = #30
    storef frame0+8 = v2 (4)
    const v3 = #40
    storef frame0+12 = v3 (4)
    ; 03_mem.prl:19
    lea_frame v4 = &frame0+0
    const v5 = #4
    const v6 = #1
    const v7 = #3
    br v7 ugt v5 -> L0
    br v6 ugt v7 -> L0
    shl v8 = v6, #2 (8)
    add v9 = v4, v8
    sub v10 = v7, v6
    mov v11 = v9
    mov v12 = v10
    ; 03_mem.prl:20
    const v13 = #5
    lea_frame v15 = &frame1+0
    mov v14 = v15
    const v16 = #3
L1:
    store [v14+0] = v13 (4)
    add v14 = v14, #4
    sub v16 = v16, #1
    br v16 ne #0 -> L1
    ; 03_mem.prl:21
    const v17 = #2
    const v18 = #4
    call v19, v20 = __prl_slice_alloc_atomic(v17, v18)
    mov v21 = v19
    mov v22 = v20
    ; 03_mem.prl:22
    br v22 ule #0 -> L2
    call v23 = slice_sum(v11, v12)
    store [v21+0] = v23 (4)
    ; 03_mem.prl:23
    br v22 ule #1 -> L2
    loadf v24 = frame1+0 (4)
    store [v21+4] = v24 (4)
    ; 03_mem.prl:24
    const v25 = #41
    storef frame2+0 = v25 (4)
    ; 03_mem.prl:25
    lea_frame v26 = &frame2+0
    call v27 = ptr_bump(v26)
    ret
    ; no source line
L2:
    trap bounds
L0:
    trap slice
```

Walk through every lowered idiom in `03_mem.ir.txt`:
1. **Slice parameter passing (`slice_sum`):** `s: [int]` arrives as **two** parameter slots: `v0 = ptr` (`#0`) and `v1 = len` (`#1`).
2. **Inclusive `for (let i = 0 to s.len - 1)`:** Evaluates the upper bound once (`v6 = s.len - 1`) before `L0`, tests `br v5 gt v6 -> L2` (so both endpoints are included, and an empty slice `len == 0` has `v6 = -1` and exits immediately), places `L1:` as the `continue` target before `add v5 = v5, #1; jmp L0`, and `L2:` as the `break`/exit target.
3. **Single-comparison unsigned bounds check:** `s[i]` emits one unsigned branch `br v5 uge v1 -> L3`, catching both `i < 0` (huge unsigned) and `i >= len` simultaneously. Constant indices on `dyn[0]` / `dyn[1]` emit `br v22 ule #0 -> L2` and `br v22 ule #1 -> L2` and fold the byte offset (`+0`, `+4`) straight into the `store` displacement.
4. **Power-of-two stride scaling:** `sizeof(int) == 4` lowers to `shl v9 = v5, #2 (8)` instead of `mul`.
5. **Sub-slice `arr[1..3]`:** Validates `hi <= len` (`br v7 ugt v5 -> L0`) and `lo <= hi` (`br v6 ugt v7 -> L0`) against cold `L0: trap slice`, then produces `(ptr + lo*4, hi - lo)`.
6. **Array repeat `[5; 3]`:** Initializes `frame1` via a counted loop (`L1: store [v14+0] = v13 (4); add v14, #4; sub v16, #1; br v16 ne #0 -> L1`).
7. **Atomic slice allocation:** Because `int` contains no pointers, `slice_alloc<int>(2)` emits a dual-result call `call v19, v20 = __prl_slice_alloc_atomic(v17, v18)`.
8. **Address-taken local (`&mut x`):** `analyze_addr_taken` detects `&mut x`, so `x` is placed in `frame2` instead of a vreg (`storef frame2+0 = v25 (4)`), and `&mut x` emits `lea_frame v26 = &frame2+0`.

---

## 4.4 Control Flow, Short-Circuit Conditions & Cold Trap Blocks

### Branch-Driven Condition Lowering (`lower_cond`)

Condition expressions inside `if`, `elif`, `while`, `&&`, `||`, and `!` do **not** materialize a `0/1` boolean via `setcc` unless the boolean value itself is needed (e.g., stored in a variable or returned). Instead, `lower_cond(expr, target_label, jump_on_true)` lowers directly into conditional branches:
- `a && b` with `jump_on_true = false`: branches immediately to `false_label` if `a` is false, then tests `b`.
- `a || b` with `jump_on_true = true`: branches immediately to `true_label` if `a` is true, then tests `b`.
- `!e`: flips `jump_on_true`.
- Relational comparisons (`==`, `!=`, `<`, `<=`, `>`, `>=`): emits a single `IR_BR` (signed `lt/le/gt/ge` or unsigned `ult/ule/ugt/uge` according to the promoted operand type, or `fcmp` + `br` for floats).

### Cold Trap Blocks (`emit_traps`)

In normal builds, each function allocates at most **one shared cold trap label per trap kind** (`bounds_fail_label`, `slice_fail_label`, `str_index_fail_label`, `div_zero_label`, `div_ovf_label`, `no_arm_label`) and emits them after the final `ret` (under `; no source line`).

In `--debug` builds (`ir_lower_debug.prl`), `dbg_flush_traps()` flushes any trap labels created by a statement **immediately before the next statement's `DBG_LINE` marker** (jumping over them), so a runtime trap inside the debugger resolves to the exact failing source line and active local variable scope!

---

## 4.5 Pattern Matching with `switch` (`compiler/ir_lower_switch.prl`)

`switch` evaluates a value once and goes to the first arm that fits it. It is one construct with two uses. As a statement it does something:

```prolang
switch (event.kind)
{
    EventKind.CLOSE => return
    EventKind.KEY if (event.key == 27) => return
    EventKind.KEY => type_key(event.key)
    EventKind.MOUSE | EventKind.WHEEL =>
    {
        hide_card()
        move_to(event.x, event.y)
    }
}
```

As an expression it is a value:

```prolang
let name: string = switch (code)
{
    200 => "OK"
    400 to 499 => "the client's fault"
    500 to 599 => "the server's fault"
    _ => "code " + string(code)
}
```

An arm is `pattern => result`, or `pattern if (guard) => result`. The result is an expression, a block, or `return`, `break` or `continue`. Arms stand on lines of their own or have commas between them. Nothing falls through to the next arm, so `break` is not needed to leave one and means the loop around the `switch`.

### Patterns

| Pattern | Fits |
| --- | --- |
| `_` | everything |
| `5`, `-1`, `'a'`, `"text"`, `true`, `null`, `Color.RED` | this value |
| `'a' to 'z'` | the values from the first to the last, both included |
| `1 \| 2 \| 3` | what one of them fits; none of them may name a variable |
| `name` | everything, and `name` is the value in the guard and the result |
| `Point { x: 0, y }` | a struct whose fields fit; for a class, an object that is not null. A field alone is a variable of its name, and fields that are not listed can be anything |

Patterns can be put together: `Line { from: Point { x: 0, y: 0 }, to }`. A name that is a global is refused as a pattern, as it would look like a comparison with the global and be a new variable; write `x if (x == limit)`.

### What the Compiler Checks

- A pattern has to be of the type of the value, and an arm that can never be reached is an error, as after `_` or a second `5`.
- A `switch` used as a value has to have an arm for every value: all members of an enum, `true` and `false`, or `_`. Otherwise the error names what is missing. As a statement, a value without an arm is passed over.
- An enum is a number while the program runs. If a `switch` over all of its members, used as a value, meets a number that is none of them, the program ends with `no arm of the switch fits the value`.
- In an expression, the last expression of a block is the value of the arm: `x => { let y: int = x * 2; y + 1 }`. An arm that has no value has to leave with `return`, `break` or `continue`.
- A `switch` on a question about types (`switch (type_kind<T>())`) is settled while compiling. Only the arm that fits is compiled, as with an `if` on such a question.

### Real IR Example: `04_switch.prl`

```prolang
func size_class(n: int) : int
{
    return switch (n)
    {
        0 => 0
        1 to 9 => 1
        10 | 20 | 30 => 2
        _ => 3
    }
}
```

```text
func size_class (params 1, vregs 7, frame objects 0)
    param v0 = #0
    ; 04_switch.prl:8
    br v0 lt #10 -> L5
    br v0 eq #10 -> L3
    br v0 eq #20 -> L3
    br v0 eq #30 -> L3
    jmp L4
L5:
    br v0 eq #0 -> L1
    sub v2 = v0, #1
    br v2 ule #8 -> L2
    jmp L4
L1:
    ; 04_switch.prl:10
    const v1 = #0
    jmp L0
L2:
    ; 04_switch.prl:11
    const v1 = #1
    jmp L0
L3:
    ; 04_switch.prl:12
    const v1 = #2
    jmp L0
    ; 04_switch.prl:8
L4:
    ; 04_switch.prl:13
    const v1 = #3
L6:
    ; 04_switch.prl:8
L0:
    ret v1
    ret
```

- **Constants are searched for.** Leading arms that are plain numbers without a guard are not tested one after the other once they make five ranges or more: `br v0 lt #10` halves them. A range is one subtraction and one unsigned comparison. Strings are told apart by their length first, and only those of the right length are compared.
- **Everything else is tested in order**, each test jumping to the next arm when it does not fit. A variable of a pattern gets its value once the whole pattern fits.
- **All branches go forward**, as the register allocator needs it, and every arm of an expression leaves its value in the same register (`v1`).

---

## 4.6 String Operations & Interpolation (`$"..."`)

ProLang strings support `+` concatenation (with `string`, `int`, `bool`, or `char` on either side), `==` / `!=`, string interpolation `$"..."`, and four built-in dot methods: `.length()`, `.charCode(i)`, `.substring(start, end)`, and `.indexOf(needle)`.

### String Interpolation (`$"..."`)

An interpolated string `$"test: {varx}, sum={a + b}"` embeds arbitrary balanced ProLang expressions inside `{...}` holes:
- Every scalar type supported by `string(x)` (`int`, `int8`/`uint8`/`int16`/`uint16`, `uint32`, `int64`, `uint64`, `bool`, `char`, `f32`/`f64`) is converted automatically (`__prl_int_to_str`, `__prl_u32_to_str`, `__prl_u64_to_str`, `__prl_bool_to_str`, `__prl_char_to_str`, `__prl_f32_to_str`, `__prl_f64_to_str`); `string` expressions pass through directly without conversion; unsupported types (`void`, structs, classes, slices, pointers) are rejected at compile time.
- Adjacent compile-time string segments (including those produced inside `for (let f in fields<T>())`) are folded into a single literal; `$"plain"` and `$""` emit plain `EX_STR` with no runtime concatenation.
- `{{` and `}}` produce literal `{` and `}`, and `hold()` preserves the running accumulator across holes that mutate locals. Inside `async func`, `await` expressions inside `{...}` are hoisted cleanly across suspension points.

### Real IR Comparison: `04_flow_str.prl`

Source (`04_flow_str.prl`):

```prolang
func str_and_flow(a: string, b: string, flag: bool) : int
{
    let n: int = a.length()
    if (flag && n > 0 && a.charCode(0) == 'h')
    {
        let joined: string = a + b
        if (joined == "hi!")
        {
            return joined.indexOf("!")
        }
    }
    elif (n == 0)
    {
        return 0
    }
    let k: int = 0
    while (k < n)
    {
        k = k + 1
        if (k == 2) { continue }
        if (k == 4) { break }
    }
    return k
}
func main() { let r: int = str_and_flow("hi", "!", true) }
```

#### 1. PE Executable Mode (`managed_strings = true`)

Captured via `prolangc-native.exe build 04_flow_str.prl --target x86_64 --format pe --emit-ir`:

```text
func str_and_flow (params 3, vregs 21, frame objects 0)
    param v0 = #0
    param v1 = #1
    param v2 = #2
    ; 04_flow_str.prl:3
    const v3 = #0
    br v0 eq #0 -> L0
    load v3 = [v0+-8] (8)
L0:
    mov v4 = v3
    ; 04_flow_str.prl:4
    br v2 eq #0 -> L2
    br v4 le #0 -> L2
    const v5 = #0
    br v0 eq #0 -> L3
    load v6 = [v0+-8] (8)
    br v5 uge v6 -> L3
    add v8 = v0, v5
    load v7 = [v8+0] (1)
    br v7 ne #104 -> L2
    ; 04_flow_str.prl:6
    call v10 = __prl_str_concat(v0, v1)
    ; 04_flow_str.prl:7
    lea_str v11 = "hi!"
    call v12 = __prl_str_eq(v10, v11)
    br v12 eq #0 -> L4
    ; 04_flow_str.prl:9
    lea_str v13 = "!"
    call v14 = __prl_str_index_of(v10, v13)
    ext v15 = v14 sx32
    ret v15
L4:
    jmp L1
L2:
    ; 04_flow_str.prl:12
    br v4 ne #0 -> L1
    ; 04_flow_str.prl:14
    const v16 = #0
    ret v16
L1:
    ; 04_flow_str.prl:16
    const v18 = #0
L5:
    ; 04_flow_str.prl:17
    br v18 ge v4 -> L6
    ; 04_flow_str.prl:19
    add v19 = v18, #1
    ext v18 = v19 sx32
    ; 04_flow_str.prl:20
    br v18 ne #2 -> L7
    jmp L5
L7:
    ; 04_flow_str.prl:21
    br v18 ne #4 -> L8
    jmp L6
L8:
    jmp L5
L6:
    ; 04_flow_str.prl:23
    ret v18
    ret
    ; no source line
L3:
    trap str_index
```

#### 2. Object / MIPS Mode (`managed_strings = false`)

Captured via `prolangc-native.exe build 04_flow_str.prl --target x86_64 --format obj --emit-ir`:

```text
func str_and_flow (params 3, vregs 19, frame objects 0)
    param v0 = #0
    param v1 = #1
    param v2 = #2
    ; 04_flow_str.prl:3
    call v4 = __prl_strlen(v0)
    ; 04_flow_str.prl:4
    br v2 eq #0 -> L1
    br v4 le #0 -> L1
    const v5 = #0
    call v6 = __prl_str_charcode(v0, v5)
    br v6 ne #104 -> L1
    ; 04_flow_str.prl:6
    call v8 = __prl_str_concat(v0, v1)
    ...
```

Notice how:
- In PE mode, `a.length()` inlines to a null check + `load v3 = [v0+-8] (8)`, and `a.charCode(0)` inlines to a null check + header length check + unsigned bounds branch to `L3: trap str_index` + 1-byte load `[v8+0] (1)`!
- `flag && n > 0 && a.charCode(0) == 'h'` short-circuits directly to `L2` (`elif`) with zero intermediate boolean values; `'h'` is ASCII `104`.
- `continue` jumps straight to the loop header `L5`, and `break` jumps straight to loop exit `L6`.

---

**Next:** [Chapter 5: Functions, Methods, Generics & FFI →](05-functions-methods-generics-and-ffi.md)
