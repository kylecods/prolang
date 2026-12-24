# Chapter 3: Types & Memory Layout

[← Chapter 2: Lexical Structure, Grammar & Arena AST](02-lexical-and-syntax-structure.md) | [Table of Contents](README.md) | [Next: Chapter 4 — Expressions, Places & Control Flow →](04-expressions-and-control-flow.md)

---

## 3.1 Complete Type System (`TypeKind`)

`compiler/ast.prl` defines 19 type kinds. Memory sizes come from `IrLower.type_byte_size` (`compiler/ir_lower.prl`), where `ptr_size` is **8 bytes on x86-64** and **4 bytes on MIPS32**.

| `TypeKind` | Source Syntax | Size (x86-64) | Size (MIPS32) | IR Value Representation |
| --- | --- | --- | --- | --- |
| `TY_VOID` (0) | `void` | — | — | No value |
| `TY_INT8` (15) | `int8` | 1 | 1 | Signed integer in 1 vreg (`sx8`) |
| `TY_UINT8` (4) | `uint8` / `byte` | 1 | 1 | Unsigned integer in 1 vreg (`zx8`) |
| `TY_BOOL` (3) | `bool` | 1 | 1 | `0` or `1` in 1 vreg (`zx8`) |
| `TY_CHAR` (14) | `char` | 1 | 1 | Single UTF-8 byte (`0..255`) in 1 vreg (`zx8`) |
| `TY_INT16` (5) | `int16` | 2 | 2 | Signed 16-bit integer in 1 vreg (`sx16`) |
| `TY_UINT16` (6) | `uint16` | 2 | 2 | Unsigned 16-bit integer in 1 vreg (`zx16`) |
| `TY_INT` (1) | `int` / `int32` | 4 | 4 | Signed 32-bit integer in 1 vreg (`sx32`) |
| `TY_UINT32` (2) | `uint32` / `uint` | 4 | 4 | Unsigned 32-bit integer in 1 vreg (`zx32`) |
| `TY_INT64` (11) | `int64` | 8 | *Error* | Signed 64-bit integer in 1 vreg (x86-64 only) |
| `TY_UINT64` (12) | `uint64` | 8 | *Error* | Unsigned 64-bit integer in 1 vreg (x86-64 only) |
| `TY_FLOAT32` (16) | `f32` / `float32` | 4 | *Unsupported* | IEEE-754 binary32 bit pattern in low 32 bits of 1 vreg |
| `TY_FLOAT64` (17) | `f64` / `float64` | 8 | *Unsupported* | IEEE-754 binary64 bit pattern in 1 vreg |
| `TY_STRING` (13) | `string` | 8 | 4 | Pointer to first UTF-8 byte (see §3.6) |
| `TY_POINTER` (10) | `*T` / `*mut T` | 8 | 4 | Raw machine address in 1 vreg |
| `TY_FUNC` (18) | `func(T1, ...) : R` | 8 | 4 | Code address (`IR_LEA_FUNC`) in 1 vreg |
| `TY_SLICE` (9) | `[T]` / `mut [T]` | 16 | 8 | Fat pointer: **two vregs** `(ptr, len)` |
| `TY_FIXED_ARRAY` (8) | `[T; N]` | `sizeof(T) * N` | `sizeof(T) * N` | Aggregate in stack frame / memory; expressions yield address |
| `TY_NAMED` (7) | `StructName` / `ClassName` / `Task<T>` | Struct: layout size; Class: `ptr_size` | Struct: layout size; Class: `ptr_size` | Value struct = aggregate in memory; Class / `Task<T>` = heap pointer in 1 vreg |

> **MIPS32 64-bit restriction:** On the 32-bit MIPS target (`ptr_size == 4`), `int64` and `uint64` report a lowering error (`"64-bit integers are not supported on this target"`). Floating-point IR ops (`IR_FADD..IR_F64_TO_F32`) and `Task<T>` are also x86-64 only.

---

## 3.2 Numeric Promotion Ranks & Conversions

When a binary arithmetic or comparison operator mixes two numeric types, `IrLower.wider_numeric_type` promotes both operands using `numeric_rank`:

| Rank | Type(s) |
| --- | --- |
| 8 | `float64` (`f64`) |
| 7 | `float32` (`f32`) |
| 6 | `*T` / `*mut T` (raw pointer) |
| 5 | `uint64` |
| 4 | `int64` |
| 3 | `uint32` |
| 2 | `int` |
| 1 | `int8`, `uint8`, `int16`, `uint16`, `bool`, `char` (sub-word types promote at least to `int` in binary arithmetic) |

For shifts (`<<`, `>>`), the result type stays the left operand's type if it is `int64`, `uint64`, or `uint32`; otherwise it promotes to `int`.

### Explicit Casts (`expr as TargetType`)

- Integer ↔ integer narrows/widens via `IR_EXT` (`sx8`, `sx16`, `sx32`, `zx8`, `zx16`, `zx32`), elided whenever `vnorm` already proves the vreg satisfies the extension mask.
- Integer → float emits `IR_I2F` (signed) or `IR_U2F` (unsigned) with `aux = 1` (`f32`) or `aux = 2` (`f64`).
- Float → integer emits `IR_F2I` followed by integer normalization if narrowing.
- `f32` ↔ `f64` emits `IR_F32_TO_F64` or `IR_F64_TO_F32`.
- Pointer ↔ integer (`uint64` / `int64` / `*T` / `*mut T`) is a zero-cost bit-preserving value transfer (used heavily inside `std/runtime/gc.prl` and `std/runtime/string.prl`).

### Real IR Example: Primitives, Division Traps & Floats

Source (`01_prim.prl`):

```prolang
func demo_arith(a: int, b: uint32, c: int64, x: f32, y: f64) : f64
{
    let sum_i: int = a + (b as int)
    let div_i: int = sum_i / a
    let wide: f64 = (x as f64) + y + (c as f64)
    if (wide > 10.0)
    {
        return wide + (div_i as f64)
    }
    return wide
}
func main() { let r: f64 = demo_arith(2, 5, 10, 1.5f, 2.25) }
```

Exact IR emitted by `prolangc-native.exe build 01_prim.prl --target x86_64 --format obj --emit-ir`:

```text
func demo_arith (params 5, vregs 20, frame objects 0)
    param v0 = #0
    param v1 = #1
    param v2 = #2
    param v3 = #3
    param v4 = #4
    ext v0 = v0 sx32
    ; 01_prim.prl:3
    ext v5 = v1 sx32
    add v6 = v0, v5
    ext v8 = v6 sx32
    ; 01_prim.prl:4
    br v0 eq #0 -> L0
    br v0 ne #-1 -> L1
    br v8 ne #-2147483648 -> L1
    jmp L2
L1:
    divs v10 = v8, v0 (4)
    ; 01_prim.prl:5
    f32_to_f64 v11 = v3 #0
    fadd v12 = v11, v4 #0 [2, 0]
    i2f v13 = v2 #0 [2, 0]
    fadd v15 = v12, v13 #0 [2, 0]
    ; 01_prim.prl:6
    const64 v16 = #0
    fcmp v17 = v15, v16 #0 [4, 2]
    br v17 eq #0 -> L3
    ; 01_prim.prl:8
    i2f v18 = v10 #0 [2, 0]
    fadd v19 = v15, v18 #0 [2, 0]
    ret v19
L3:
    ; 01_prim.prl:10
    ret v15
    ret
    ; no source line
L0:
    trap div_zero
L2:
    trap div_overflow

func main (params 0, vregs 7, frame objects 0)
    ; 01_prim.prl:12
    const v0 = #2
    const v1 = #5
    const v2 = #10
    const64 v3 = #0 [1, 0]
    const64 v4 = #0 [2, 0]
    call v6 = demo_arith(v0, v1, v2, v3, v4)
    ret
```

Key observations from the real dump:
- Because `--format obj` sets `is_exe = false`, `demo_arith` normalizes incoming 32-bit signed `a` (`ext v0 = v0 sx32`) in case an external C caller left junk in the upper 32 bits of `RCX`. In `MODE_PE_EXE`, callers are guaranteed to pass normalized values, so entry normalization is elided.
- Signed 32-bit division `sum_i / a` guards against both `a == 0` (`L0: trap div_zero`) and `INT32_MIN / -1` (`L2: trap div_overflow`), then emits `divs v10 = v8, v0 (4)` (width 4 bytes).
- Float instructions print `[aux, aux2]`: `fadd ... [2, 0]` means `aux = 2` (`f64`); `fcmp ... [4, 2]` means `aux = 4` (`CC_GT`) and `aux2 = 2` (`f64`).
- `const64 v3 = #0 [1, 0]` loads `mod.const64s[1]` (`1.5f` = `0x3FC00000`) and `const64 v4 = #0 [2, 0]` loads `mod.const64s[2]` (`2.25` = `0x4002000000000000`), while `const64 v16 = #0` loads `mod.const64s[0]` (`10.0` = `0x4024000000000000`, where `[0, 0]` is omitted by `ir_format_inst`).

---

## 3.3 Enums

`enum Mode { Idle = 0, Run = 2 }` declares compile-time integer constants (`0`, `1`, ... auto-incrementing when omitted). In `prolangc`:
- An enum cannot be used as a type annotation; enum values have type `int`.
- Reading `Mode.Run` emits a single `const v = #2` instruction.
- In `--debug` builds only, `dbg_declared_type` records the enum's debug type for variables initialized directly from an enum member without an explicit type annotation, and `dbg_globals` registers every enum in `.prldbg` so a debugger can display symbolic member names.

---

## 3.4 Structs (Value Types) vs. Classes (Heap Reference Types)

### Natural Alignment vs. `@[packed]` (`struct_layout_size` & `struct_field_offset`)

For every `struct` or `class`:
1. Fields are laid out in declaration order starting at offset `0`.
2. Unless `@[packed]` is present, each field of byte size `fsz` is aligned to `min(fsz, 8)` bytes, and the total size is rounded up to `max_align`.
3. Every struct or class object size has a **minimum floor of 8 bytes** (`if (off < 8) { return 8 }`).
4. For `@[packed]` structs, padding between fields and trailing padding are skipped (though the 8-byte object floor still applies to `struct_layout_size`).

### Storage Semantics

- **`struct` (value type):** Lives in a stack frame object (`frameN`), in a global `.data` slot, or embedded inline inside another struct/array. Passing a `struct` to a function passes its address and the **callee copies it into a private frame object** so mutations to the parameter do not escape to the caller. Returning a `struct` uses hidden **`sret`** (parameter `#0` is the caller's destination address).
- **`class` (reference type):** A class variable holds a single pointer-sized vreg (`8` bytes on x86-64). Constructing `Node { id: 2, next: null }` calls `__prl_alloc(object_size)` (from `std/runtime/gc.prl` in PE executables), initializes every field through `[ptr + offset]`, and returns the heap pointer.

### Real IR Example: Enum, `@[packed]` Struct, Aligned Struct (`sret`) & Heap Class

Source (`02_types.prl`):

```prolang
enum Mode { Idle = 0, Run = 2 }

@[packed]
struct PackedHdr { tag: uint8; val: int; }

struct Vec2 { x: int; y: int; }

class Node { id: int; next: Node; }

imp Vec2
{
    func add(self: Vec2, other: Vec2) : Vec2
    {
        return Vec2 { x: self.x + other.x, y: self.y + other.y }
    }
}

func main()
{
    let a: Vec2 = Vec2 { x: 1, y: 2 }
    let b: Vec2 = Vec2 { x: 3, y: 4 }
    let c: Vec2 = a->add(b)
    let n: Node = Node { id: Mode.Run, next: null }
    let h: PackedHdr = PackedHdr { tag: 7, val: c.x + n.id }
}
```

Exact IR emitted by `prolangc-native.exe build 02_types.prl --target x86_64 --format obj --emit-ir`:

```text
func Vec2__add (params 3, vregs 13, frame objects 2)
    param v0 = #0
    param v1 = #1
    param v2 = #2
    lea_frame v3 = &frame0+0
    copy [v3] = [v1] (8)
    lea_frame v4 = &frame1+0
    copy [v4] = [v2] (8)
    ; 02_types.prl:14
    loadf v5 = frame0+0 (4)
    loadf v6 = frame1+0 (4)
    add v7 = v5, v6
    ext v8 = v7 sx32
    store [v0+0] = v8 (4)
    loadf v9 = frame0+4 (4)
    loadf v10 = frame1+4 (4)
    add v11 = v9, v10
    ext v12 = v11 sx32
    store [v0+4] = v12 (4)
    ret v0
    ret

func main (params 0, vregs 18, frame objects 4)
    ; 02_types.prl:20
    const v0 = #1
    storef frame0+0 = v0 (4)
    const v1 = #2
    storef frame0+4 = v1 (4)
    ; 02_types.prl:21
    const v2 = #3
    storef frame1+0 = v2 (4)
    const v3 = #4
    storef frame1+4 = v3 (4)
    ; 02_types.prl:22
    lea_frame v4 = &frame0+0
    lea_frame v5 = &frame1+0
    lea_frame v6 = &frame2+0
    call v7 = Vec2__add(v6, v4, v5)
    ; 02_types.prl:23
    const v8 = #16
    call v9 = __prl_alloc(v8)
    const v10 = #2
    store [v9+0] = v10 (4)
    const v11 = #0
    store [v9+8] = v11 (8)
    mov v12 = v9
    ; 02_types.prl:24
    const v13 = #7
    storef frame3+0 = v13 (1)
    loadf v14 = frame2+0 (4)
    load v15 = [v12+0] (4)
    add v16 = v14, v15
    ext v17 = v16 sx32
    storef frame3+1 = v17 (4)
    ret
```

Trace every layout detail in that dump:
1. **`Vec2__add`:** Takes 3 IR parameter slots — `v0` is hidden `sret` (`&frame2` in `main`), `v1` is `&a`, `v2` is `&b`. The prologue copies `8` bytes of `self` and `other` into `frame0` and `frame1`, then writes the returned `Vec2` fields directly into `[v0+0]` and `[v0+4]` (zero extra copy thanks to `sret` destination hinting!).
2. **`Node` (class):** `id: int` (4 bytes at offset `+0`), padded 4 bytes for 8-byte pointer alignment, `next: Node` (8 bytes at offset `+8`) → total size **`16` bytes** (`const v8 = #16; call v9 = __prl_alloc(v8)`). `Mode.Run` folds directly to `const v10 = #2`.
3. **`PackedHdr` (`@[packed]`):** `tag: uint8` at `frame3+0` (1 byte), and `val: int` immediately at **`frame3+1`** (4 bytes, zero padding!).

---

## 3.5 Fixed Arrays, Slices & Pointers

- **Fixed array `[T; N]`:** Stored inline as `N * sizeof(T)` contiguous bytes in a frame object, struct field, or global (zero heap allocation). Array literals `[e0, e1, ...]` store each element at `frame + i*stride`; repeat literals `[val; N]` require a constant integer count `N` and emit a counted store loop. Fixed arrays coerce implicitly to `[T]` and `mut [T]` as a stack-backed `(addr, N)` view, and support sub-slicing (`arr[..]`, `arr[lo..]`, `arr[..hi]`, `arr[lo..hi]`) yielding a mutable slice aliasing the underlying array.
- **Slice `[T]` / `mut [T]`:** Two machine words `(ptr, len)` occupying two vregs when held in locals/params/returns, or `2 * ptr_size` bytes when stored in memory/struct fields.
  - **Heap slice literals (`[e0, e1, ...]`, `[]`) & dynamic repeat literals (`[val; count_expr]`):** Whenever a slice type `[T]` or `mut [T]` is expected (or when a literal is inferred without a fixed-array annotation), `[e0, e1, ...]` allocates a GC-managed slice via `__prl_slice_alloc_atomic` (for primitive scalars) or `__prl_slice_alloc` (for pointer-bearing/composite types) and initializes each element. `[val; count_expr]` evaluates `count_expr` at runtime; when `val` is a compile-time zero (`0`, `0.0`, `false`, `'\0'`, `null`), the fill loop is elided because the allocator already zeroes the backing memory (identical codegen to `slice_alloc<T>(n)`).
  - **`slice_alloc<T>(n)`:** Still available as the low-level primitive (notably in generic containers such as `List<T>` / `HashMap<K, V>` where `T` has no concrete zero literal).
  - `s.len` reads the length half directly; `arr.len` on `[T; N]` folds to `const #N`.
- **Pointers `*T` / `*mut T`:** Single machine word (`ptr_size`). Supports `&x`, `&mut x`, dereference `p.*` (or prefix `*p`), and C-style pointer indexing `p[i]` (unchecked offset `p + i * sizeof(T)`).

---

## 3.6 Managed Strings (`std/runtime/string.prl` & `x64_runtime.prl`)

On x86-64 executables (`MODE_PE_EXE`), every `string` value (both literals in `.rdata` and heap-allocated strings from `__prl_rt_str_new`) shares one uniform memory layout (`X64StrLayout`):

```text
  [ptr - 8 .. ptr - 1]   : uint64 / int64 byte length L (excluding NUL)
  [ptr + 0 .. ptr + L-1] : L bytes of immutable UTF-8 data
  [ptr + L]              : 0x00 trailing NUL terminator
```

Because `ptr` points to the first payload byte and ends with `0x00`:
- Passing a `string` directly to Win32 `extern` functions expecting `LPCSTR` (`*uint8`) requires zero conversion.
- `s.length()` is an $O(1)$ inline load `[ptr - 8]` (with a null guard returning `0`).
- `s.charCode(i)` checks `s != null` and unsigned `i < [s - 8]`, trapping with `str_index` on failure, then loads `[s + i]` (1 byte).
- All string heap allocations use `__prl_alloc_atomic(len + 9)` so the GC never scans string payload bytes for pointers.

In object mode (`MODE_OBJ`) and on MIPS32 (`managed_strings == false`), string literals are plain NUL-terminated strings and `.length()`/`.charCode()` call external helpers `__prl_strlen` / `__prl_str_charcode` instead of loading `[ptr - 8]`.

---

**Next:** [Chapter 4: Expressions, Places & Control Flow →](04-expressions-and-control-flow.md)
