# Chapter 5: Functions, Methods, Generics & FFI

[← Chapter 4: Expressions, Places & Control Flow](04-expressions-and-control-flow.md) | [Table of Contents](README.md) | [Next: Chapter 6 — Attributes & Reflection-Free Metadata →](06-attributes-and-metadata.md)

---

## 5.1 Functions & `imp` Methods

Top-level functions (`func name(params...) : RetType`) and methods inside `imp Type { ... }` / `imp<T> Box<T> { ... }` all live in `Program.funcs`.

- **Method name mangling:** `func get(self: Box<T>)` inside `imp<T> Box<T>` is parsed as `FuncDecl { name: "Box__get", owner_type: "Box", type_param: "T", ... }`.
- **Instance method calls (`x->m(args)`):** Lowers as a call to `OwnerType__m(x, args...)`.
- **Static / associated calls (`Type->new(args)` or `List<int>->new()`):** Lowers as a call to `Type__new(args...)`, monomorphizing when generic type arguments are provided.
- **No implicit `self`:** Instance methods explicitly declare `self: OwnerType` as parameter 0.

---

## 5.2 Demand-Driven Monomorphization (1 and 2 Type Parameters)

`prolangc` supports generic `struct`, `class`, `imp`, and `func` declarations with **1 or 2 type parameters** (`<T>` or `<K, V>`).

Monomorphization is **demand-driven** (`compiler/ir_lower.prl` and `compiler/ir_lower_call.prl`):
1. Unspecialized generic functions are skipped during the initial top-level lowering loop (`fn.type_param != ""`).
2. Whenever a call instantiates a generic function or method with concrete type arguments `(c1, c2)`, `request_mono` computes a deterministic mangled symbol name using `type_mangle`:
   - 1 type parameter: `name + "$" + mangle(c1)` (e.g., `id$int`, `Box__get$int`, `List__push$str`)
   - 2 type parameters: `name + "$" + mangle(c1) + "$" + mangle(c2)` (e.g., `HashMap__set$str$int`)
3. If `mono_seen` has not seen that mangled name yet, an `IrMonoReq` is pushed onto `mono_queue`.
4. After all non-generic functions are lowered, `lower_program` drains `mono_queue` in FIFO order until empty — so generic functions calling other generic functions (or instantiating nested generic types like `List<Task<int>>`) are monomorphized transitively.

### Type Arguments Worked Out from a Call

Type arguments can be left out where the arguments of the call say what they are, for functions as for methods with type parameters of their own:

```prolang
func largest<T>(items: [T], better: func(T, T) : bool) : T { ... }

largest(numbers, int_above)             // T = int, from `items` and from `better`
largest<int>(numbers, int_above)        // the same, written out
reader->read<Person>()                  // nothing in the arguments says it, so it has to be written
```

A type parameter that neither the call nor its arguments determine is an error (`the call does not say what 'T' is`). `show<int>` without a call is the function for `int` as a value, and `T->new()` calls the static method of whatever `T` is.

### Asking About Types (`compiler/ir_lower_types.prl`)

Generic code can ask what its type parameters are. The compiler answers while it compiles, so nothing of it is left in the program:

| Question | Answer |
| --- | --- |
| `type_name<T>()` | `"List<int>"` |
| `type_kind<T>()` | `"class"`, `"struct"`, `"slice"`, `"array"`, `"pointer"`, `"func"`, or the basic type: `"int"`, `"float64"`, `"string"`, … |
| `type_base<T>()` | the name without type arguments: `"List"`, with its namespace: `"web::Page"` |
| `has_method<T>("name")` | whether the type has a method of that name |

The first three also take a value: `type_kind(x)`. An `if` whose condition rests on such a question (or on an attribute query, [Chapter 6](06-attributes-and-metadata.md)) keeps only the branch that is taken. The other is not compiled for this `T`, so it may hold what would be wrong for it. `compile_error("text")` in a branch turns reaching it into an error that names the type and who asked for it.

`for (let f in fields<T>())` repeats its body for each field of a class or struct, in the order of their declaration. Inside, `value[f]` is that field of a value of type `T`, `f.name` its name, `f.index` its number from 0, and `f.key` the key for attribute queries (`"Person.name"`). `T { }` is the value of any type in which nothing is set.

```prolang
func describe<T>(value: T) : string
{
    let text: string = ""
    if (type_kind<T>() == "class")
    {
        for (let f in fields<T>())
        {
            if (has_attr(f.key, "Hidden")) { continue }
            text = text + f.name + "=" + describe(value[f]) + " "
        }
    }
    else { text = string(value) }       // never compiled for a class
    return text
}
```

`std/json/convert.prl` is written this way: the code that reads or writes a class is the same as one would write by hand for it.

### Mangled Names

`type_mangle` codes: `int`, `u32`, `i64`, `u64`, `bool`, `i8`, `u8`, `char`, `i16`, `u16`, `str`, `f32`, `f64`, `fn`, `ptr_<T>`, `slice_<T>`, `<Name>[_<T1>][_<T2>]`. A name keeps its namespace (`json::parse`, `List__push$shop::Item`); the symbols of an object file have `__` for `::`.

---

## 5.3 Target-Independent IR Calling Convention

Every function call in the IR obeys four uniform rules (`compiler/ir_lower_call.prl`), leaving physical register mapping to each backend:

1. **Scalar, pointer, string, class, float, and `func` arguments:** 1 IR word slot each (`arg_kinds` tags each slot as `0` = int/ptr, `1` = `f32`, `2` = `f64`).
2. **Slices (`[T]` / `mut [T]`):** Passed as **2 consecutive IR word slots** `(ptr, len)` and returned via **2 result vregs** (`IR_CALL dst, aux2 = ...` / `IR_RET a, b`).
3. **Value structs and fixed arrays as parameters:** Passed by address (1 pointer slot), and the **callee's prologue allocates a private frame object and emits `IR_COPY`** so callee mutations never escape.
4. **Value struct return (`sret`):** The caller reserves a destination address (often the target local's frame object via destination hinting) and passes it as **hidden parameter `#0`** (`self.sret_vreg`). The callee writes fields directly into `[v0 + off]` and returns `v0`.

---

## 5.4 Function Values & Indirect Calls

ProLang supports first-class non-capturing function values (`func(T1, T2) : R`):
- Referencing a declared function name as a value emits `IR_LEA_FUNC dst = &func_name` (recording the symbol in `IrModule.func_refs`).
- Calling a function-typed variable or expression (`EX_CALL_EXPR`) emits `IR_CALL_IND dst = (v_callee)(args...)` with full `arg_kinds` and `ret_kind` ABI metadata.
- Because `IR_LEA_FUNC` yields a real native Win64/SysV code address (patched RIP-relatively on x86-64 via `PATCH_FUNC_RIP`), function values can be passed directly as Win32 C callbacks (e.g., `WNDPROC` in GUI apps).

> **MIPS32 note:** `mips_backend.prl` does not emit `IR_LEA_FUNC` or `IR_CALL_IND` (though lowering emits them into IR).

---

## 5.5 Foreign Function Interface (`@[extern]`, `@[psp_import]`) & Inline `asm`

### `@[extern]`

```prolang
@[extern(lib = "kernel32.dll", symbol = "GetCurrentProcessId")]
extern func os_pid() : uint32
```

- On x86-64 PE executables: registers an import in `IrModule.externs` → `X64Output.imports` → PE32+ IAT (`call qword ptr [rip + disp32]`). If `lib` is omitted or `"c"`, `normalize_dll_name` defaults to `"ucrtbase.dll"`; a missing `.dll` suffix is appended automatically.
- On x86-64 COFF/ELF64 objects: emits `call rel32` with an external symbol relocation (`IMAGE_REL_AMD64_REL32` or `R_X86_64_PLT32`). On SysV ELF64, `RAX` is automatically set to the number of XMM float arguments before calling external variadic-compatible C symbols.
- On MIPS32 ELF32: emits `jal` with an `R_MIPS_26` relocation against an `SHN_UNDEF` symbol.

### `@[psp_import]`

```prolang
@[psp_import(module = "sceDisplay", nid = 0x984C27E7)]
extern func sceDisplayWaitVblankStart() : int
```

- On MIPS32 (`psp_stubs = false`): records a symbol with `is_psp_import = true` and emits a `jr $ra; nop` stub plus an 8-byte `(nid, offset)` entry in the ELF32 `.sceNid.table` section.
- On x86-64 (`psp_stubs = true`): emits a local no-op stub returning `0` so cross-platform code compiles cleanly on desktop.

### Inline `asm` (`ST_ASM`)

`asm { "nop" }` or `asm("nop")` lowers each string line (`compiler/ir_lower.prl:2022–2035`) to `IR_ASM` with strictly validated target mnemonics:

| Inline `asm` String | `IrAsm` Opcode | x86-64 Encoding | MIPS32 Encoding |
| --- | --- | --- | --- |
| `"nop"` | `ASM_NOP` (1) | `90` (`nop`) | `00000000` (`nop`) |
| `"sync"` | `ASM_SYNC` (2) | `0F AE F0` (`mfence`) | `sync` |
| `"mfence"` (x86-64 only) | `ASM_SYNC` (2) | `0F AE F0` (`mfence`) | *Error* |
| `"int3"` (x86-64 only) | `ASM_INT3` (3) | `CC` (`int3`) | *Error* |
| `"break"` (MIPS only) | `ASM_INT3` (3) | *Error* | `break 0` |

Any other string emits `unsupported inline asm instruction '<ins>'`.

---

## 5.6 All 57 Compiler Builtins (`BuiltinKind`)

Defined in `compiler/ast.prl` and lowered in `compiler/ir_lower_call.prl`:

| Group | Builtins (`BuiltinKind` IDs) | Lowering |
| --- | --- | --- |
| **Core I/O & Strings** | `print` (1), `string` (2), `assert` (3), `string_from_chars` (36) | Calls `__prl_print_str`/`__prl_print_int`, `__prl_*_to_str`, `__prl_assert`, `__prl_str_from_bytes` |
| **Memory & Hashing** | `slice_alloc<T>` (4), `prolang_hash` (5), `prolang_equals` (6), `gc_collect` (33), `region_begin` (34), `region_end` (35) | Calls `__prl_slice_alloc` / `__prl_slice_alloc_atomic`, `__prl_str_hash` / value hash, `__prl_str_eq` / value eq, `__prl_gc_collect`, `__prl_region_begin`/`__prl_region_end` |
| **Filesystem** | `fileExists` (7), `readFile` (8), `readFileBytes` (9), `writeFileBytes` (10) | Calls `__prl_file_exists`, `__prl_read_file_bytes` + `__prl_str_from_bytes`, `__prl_write_file_bytes` |
| **Console & Threading** | `console_write` (11), `console_hide_cursor` (12), `console_set_cursor` (13), `console_set_color` (14), `console_reset_color` (15), `console_key_available` (16), `console_read_key` (17), `thread_sleep` (18) | Calls `__prl_console_*` and `__prl_thread_sleep` (Win32 `kernel32.dll` wrappers) |
| **Float Bitcasts** | `f32_bits` (37), `f32_from_bits` (38), `f64_bits` (39), `f64_from_bits` (40) | Zero-cost bit reinterpretation (`zx32` for `f32_bits`) — floats already live in word-sized vregs! |
| **Allegrex Bit Ops** | `allegrex_ext` (19), `allegrex_ins` (20), `allegrex_rotr` (21), `allegrex_wsbw` (22), `allegrex_wsbh` (23), `allegrex_seb` (24), `allegrex_seh` (25), `allegrex_min` (26), `allegrex_max` (27), `allegrex_clz` (28), `allegrex_clo` (29), `allegrex_bitrev` (30), `allegrex_madd` (31), `allegrex_msub` (32) | On **MIPS**: single `IR_INTRIN` → hardware Allegrex opcode (`ext`, `ins`, `rotr`/`rotrv`, `wsbw`, `wsbh`, `seb`, `seh`, `min`, `max`, `clz`, `clo`, `bitrev`, `madd`, `msub`). On **x86-64**: most lower directly into portable shift/mask/select IR (`shr` + `and`), while `clz`/`clo`/`wsbw`/`bitrev` emit `IR_INTRIN` (`bsr`/`bswap`/bit-reverse loop in `x64_backend.prl`). |
| **Attribute Metadata** | `has_attr` (41), `attr_count` (42), `attr_get` (43), `attr_get_string` (44), `attr_get_int` (45), `attr_get_bool` (46) | Constant-folded or lowered to `__prl_attr_*` ([Chapter 6](06-attributes-and-metadata.md)) |
| **Types** | `type_name` (52), `type_kind` (53), `type_base` (54), `has_method` (55), `compile_error` (56) | Answered while compiling (§5.2, `ir_lower_types.prl`); a program's own function of the same name comes first |
| **Wide Multiplication** | `mul_high(a, b)` (57) | The upper 64 bits of the product of two `uint64`: `IR_INTRIN` → `mul` on x86-64; not available on MIPS32 |
| **Async / Tasks** | `block_on` (47), `spawn` (48), `yield_now` (49), `task_ready` (50), `task_is_ready` (51) | Lowered in `ir_lower_async.prl` ([Chapter 7](07-async-and-state-machines.md)) |

---

## 5.7 Real IR Comparison: Generics, Callbacks, FFI & Intrinsics (x86-64 vs. MIPS)

Source (`05_gen_ffi.prl`):

```prolang
struct Box<T> { val: T; }

imp<T> Box<T>
{
    func get(self: Box<T>) : T { return self.val }
}

func id<T>(x: T) : T { return x }

func inc(n: int) : int { return n + 1 }

func apply(f: func(int) : int, x: int) : int { return f(x) }

@[extern(lib = "kernel32.dll", symbol = "GetCurrentProcessId")]
extern func os_pid() : uint32

func bit_ops(v: uint32) : uint32
{
    asm { "nop" }
    return allegrex_ext(v, 4, 8) + allegrex_clz(v)
}

func main()
{
    let b: Box<int> = Box<int> { val: id<int>(41) }
    let r: int = apply(inc, b->get())
    let p: uint32 = os_pid()
    let u: uint32 = bit_ops(p)
}
```

### x86-64 IR (`prolangc-native.exe build 05_gen_ffi.prl --target x86_64 --format obj --emit-ir`)

```text
func inc (params 1, vregs 3, frame objects 0)
    param v0 = #0
    ext v0 = v0 sx32
    ; 05_gen_ffi.prl:10
    add v1 = v0, #1
    ext v2 = v1 sx32
    ret v2
    ret

func apply (params 2, vregs 3, frame objects 0)
    param v0 = #0
    param v1 = #1
    ext v1 = v1 sx32
    ; 05_gen_ffi.prl:12
    call_ind v2 = (v0)(v1)
    ret v2
    ret

func bit_ops (params 1, vregs 6, frame objects 0)
    param v0 = #0
    ; 05_gen_ffi.prl:19
    asm #0 [1, 0]
    ; 05_gen_ffi.prl:20
    shr v1 = v0, #4 (4)
    and v2 = v1, #255
    intrin v3 = #1 [28, 0]
    add v4 = v2, v3
    ext v5 = v4 zx32
    ret v5
    ret

func main (params 0, vregs 12, frame objects 1)
    ; 05_gen_ffi.prl:25
    const v0 = #41
    call v1 = id$int(v0)
    storef frame0+0 = v1 (4)
    ; 05_gen_ffi.prl:26
    lea_func v2 = &inc
    lea_frame v3 = &frame0+0
    call v4 = Box__get$int(v3)
    call v6 = apply(v2, v4)
    ; 05_gen_ffi.prl:27
    call v7 = os_pid()
    ext v9 = v7 zx32
    ; 05_gen_ffi.prl:28
    call v11 = bit_ops(v9)
    ret

func id$int (params 1, vregs 1, frame objects 0)
    param v0 = #0
    ext v0 = v0 sx32
    ; 05_gen_ffi.prl:8
    ret v0
    ret

func Box__get$int (params 1, vregs 3, frame objects 1)
    param v0 = #0
    lea_frame v1 = &frame0+0
    copy [v1] = [v0] (8)
    ; 05_gen_ffi.prl:5
    loadf v2 = frame0+0 (4)
    ret v2
    ret
```

### MIPS32/Allegrex IR (`prolangc-native.exe build 05_gen_ffi.prl --target mips --emit-ir`)

```text
func bit_ops (params 1, vregs 4, frame objects 0)
    param v0 = #0
    ; 05_gen_ffi.prl:19
    asm #0 [1, 0]
    ; 05_gen_ffi.prl:20
    intrin v1 =, v2052 #1 [19, 0]
    intrin v2 = #1 [28, 1]
    add v3 = v1, v2
    ret v3
    ret
```

Compare `bit_ops` across targets:
- On **x86-64** (`ptr_size = 8`), `allegrex_ext(v, 4, 8)` expands into `shr v1 = v0, #4 (4)` + `and v2 = v1, #255`, and `allegrex_clz(v)` emits `intrin v3 = #1 [28, 0]` (`aux = 28 = BI_ALLEGREX_CLZ`, `imm = 1` arg at `args[0]`). Notice every 32-bit operation ends with `ext ... sx32` / `zx32`.
- On **MIPS32** (`ptr_size = 4`), `ext sx32`/`zx32` vanishes completely (registers are natively 32-bit!), and `allegrex_ext(v, 4, 8)` stays a single hardware intrinsic `intrin v1 =, v2052 #1 [19, 0]` where `b = 2052 = 4 + (8 * 256)` encodes `(pos=4, size=8)` and `aux = 19 = BI_ALLEGREX_EXT`! (Because `ir_format_inst` generically prints any `ins.b >= 0` as `v<b_val>`, the literal packed bitfield `2052` renders as `, v2052` in the text dump.)

---

**Next:** [Chapter 6: Attributes & Reflection-Free Metadata →](06-attributes-and-metadata.md)
