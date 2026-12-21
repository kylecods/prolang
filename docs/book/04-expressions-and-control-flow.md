# Chapter 4: Expressions, Places & Control Flow

[← Chapter 3: Types & Memory Layout](03-types-and-memory-layout.md) | [Table of Contents](README.md) | [Next: Chapter 5 — Functions, Methods, Generics & FFI →](05-functions-methods-generics-and-ffi.md)

---

## 4.1 Places, Address-Taking & `analyze_addr_taken`

Before lowering a function body (`compiler/ir_lower.prl`), the compiler runs `analyze_addr_taken` across its AST to find every local variable whose address is taken via `&x` or `&mut x`:

- **Ordinary scalar locals** live directly in one virtual register (`ScIrLocal.vreg`), or two virtual registers `(vreg, vreg2)` for a slice.
- **Address-taken scalar/slice locals**, **all value structs**, **all fixed arrays**, and **every named local in `--debug` builds** (`in_memory(name)`) live in stack **frame objects** (`ScIrLocal.slot`), addressed by `IR_LOADF` / `IR_STOREF` / `IR_LEA_FRAME`.
- **Async locals** (inside `async func`) live at fixed byte offsets inside the heap-allocated `Task<T>` state-machine frame (`ScIrLocal.async_off`), addressed via `[async_frame_vreg + offset]` (see [Chapter 7](07-async-and-state-machines.md)).

### Place Abstraction (`ScIrAddr`)

Every addressable memory location (`x`, `arr[i]`, `s.field`, `p.*`, `g_global`) lowers to an `ScIrAddr`:
- `kind = 0`: `[vreg base + off]` → accessed with `IR_LOAD` / `IR_STORE`
- `kind = 1`: `frame[base] + off` → accessed with `IR_LOADF` / `IR_STOREF`

When lowering a struct literal or struct-returning call directly into a local variable or field, `ScIrLower` passes a destination hint (`hint_kind`, `hint_base`, `hint_off`) so the value is constructed **in place** without an intermediate stack copy.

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

In normal builds, each function allocates at most **one shared cold trap label per trap kind** (`bounds_fail_label`, `slice_fail_label`, `str_index_fail_label`, `div_zero_label`, `div_ovf_label`) and emits them after the final `ret` (under `; no source line`).

In `--debug` builds (`ir_lower_debug.prl`), `dbg_flush_traps()` flushes any trap labels created by a statement **immediately before the next statement's `DBG_LINE` marker** (jumping over them), so a runtime trap inside the debugger resolves to the exact failing source line and active local variable scope!

---

## 4.5 String Operations: Managed PE Mode vs. Object/MIPS Mode

ProLang strings support `+` concatenation (with `string`, `int`, `bool`, or `char` on either side), `==` / `!=`, and four built-in dot methods: `.length()`, `.charCode(i)`, `.substring(start, end)`, and `.indexOf(needle)`.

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
