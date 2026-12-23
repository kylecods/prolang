# Chapter 6: Attributes & Reflection-Free Metadata

[← Chapter 5: Functions, Methods, Generics & FFI](05-functions-methods-generics-and-ffi.md) | [Table of Contents](README.md) | [Next: Chapter 7 — Async Functions & Stackless State Machines →](07-async-and-state-machines.md)

---

## 6.1 Attribute Syntax & Built-in Compiler Attributes

Attributes are attached before declarations using `@[...]` syntax (multiple attributes can be stacked or comma-separated inside one `@[A, B]` bracket). Both positional and named (`key = expr`) arguments are parsed into `Attr.args: List<AttrArg>` (`compiler/parser.prl`).

Attributes may appear on:
- `func`, `async func`, `extern func`, and `imp` methods
- `struct`, `class`, and their fields
- `enum` and enum members
- `global` declarations
- `imp` blocks
- Function parameters (`func f(@[NonNull] p: *int)`)
- `attribute` declarations themselves (e.g., `@[attribute_usage(...)]`)

### Built-in Compiler Attributes

| Attribute | Target | Effect in `prolangc` |
| --- | --- | --- |
| `@[packed]` | `struct` | Disables inter-field alignment and tail padding (`StructDecl.is_packed = true`). |
| `@[extern(lib = "...", symbol = "...")]` | `extern func` | Binds foreign DLL/library name (`str_arg1`) and exported symbol (`str_arg2`). Positional `(lib, symbol)` is also accepted. |
| `@[psp_import(module = "...", nid = 0x...)]` | `extern func` | Declares a PlayStation Portable firmware NID import (`u32_arg = nid`), emitting a `.sceNid.table` entry on MIPS and a local no-op stub on x86-64. |
| `@[gc_root]` | `global` | In a `runtime/` module only: has the garbage collector scan the global, which it otherwise does not do there (`global_is_gc_root` in `compiler/ir_lower.prl`). Globals of all other modules are always scanned. |
| `@[attribute_usage(targets = "...", repeatable = bool)]` | `attribute` | Configures valid targets and repeatability for a custom attribute schema. |
| `@[align(N)]`, `@[inline]`, `@[noinline]`, `@[cold]`, `@[hot]`, `@[deprecated]`, `@[export]`, `@[abi(...)]` | Various | Recognized as known compiler attributes by `sc_is_builtin_attr` (`compiler/attr_check.prl`) so they never trigger custom-attribute schema errors. |

---

## 6.2 Declarative Custom Attributes (`attribute`)

Custom attributes are declared at top level using the `attribute` keyword (`TokKind.KW_ATTRIBUTE = 34`):

```prolang
@[attribute_usage(targets = "func", repeatable = false)]
attribute Route(path: string, version: int = 1)

@[attribute_usage(targets = "func", repeatable = true)]
attribute Tag(name: string)
```

### Schema & `@[attribute_usage]` Rules (`compiler/attr_check.prl`)

- **Allowed parameter types:** `int`, `int8`, `int16`, `int64`, `uint8`, `uint16`, `uint32`, `uint64`, `bool`, `string`, `char`, `float32`/`f32`, `float64`/`f64`. (Enum values are passed as `int`.)
- **Defaults:** Optional parameters specify `= <const_expr>`. Required parameters must precede optional parameters.
- **Target bitmasks (`AttrTarget`):** If `@[attribute_usage]` is omitted, `valid_targets` defaults to `AT_ALL` (`511`) and `repeatable` defaults to `false`. The `targets` string accepts comma- or pipe-separated tokens:

| Token | `AttrTarget` Constant | Bit Value |
| --- | --- | --- |
| `func` / `function` | `AT_FUNC` | `1` |
| `struct` | `AT_STRUCT` | `2` |
| `class` | `AT_CLASS` | `4` |
| `field` | `AT_FIELD` | `8` |
| `enum` | `AT_ENUM` | `16` |
| `enum_member` | `AT_ENUM_MEMBER` | `32` |
| `global` | `AT_GLOBAL` | `64` |
| `imp` | `AT_IMP` | `128` |
| `param` / `parameter` | `AT_PARAM` | `256` |
| `attribute` | `AT_ATTRIBUTE` | `512` |
| `all` | `AT_ALL` | `511` |

### Compile-Time Validation & Constant Evaluation (`validate_and_collect_attrs`)

Before IR lowering begins (`IrLower.lower_program`), `validate_and_collect_attrs(prog, errors)` runs in two phases:
1. **Schema registration:** Checks duplicate `attribute` names, validates `@[attribute_usage]` on each `attribute` declaration, checks parameter types and default-value constant evaluation.
2. **Application checking & metadata collection:** Walks every declaration in `prog` (enums + items, structs/classes + fields, globals, `imp` blocks, attributes, functions + params). For each applied `@[Name(...)]`:
   - Undeclared ad-hoc attributes are still collected (preserving backward compatibility).
   - Declared custom attributes are strictly validated for:
     - **Target legality** (`(decl.valid_targets & target_mask) != 0`),
     - **Repeatability** (error on 2nd application when `decl.repeatable == false`),
     - **Argument binding** (positional before named, unknown parameter names, duplicate parameter assignments, too many positional arguments),
     - **Constant expression evaluation (`eval_attr_const`)** supporting integer/bool/string/char/float literals, unary `+`/`-`/`!`, binary `+`, `-`, `*`, `/`, `%`, `&`, `|`, `^`, `<<`, `>>`, `==`, `!=`, `<`, `<=`, `>`, `>=`, `&&`, `||`, string concatenation, and `EnumName.Member`,
     - **Type compatibility** and **default materialization** (recording every parameter's final value in `prog.attr_meta` as `AttrMeta` rows, with zero cascading "missing required" diagnostics when a parameter was already supplied with a mismatched type).

### Target Key Naming Convention (`AttrMeta.target_key`)

| Target Kind | `target_key` Format | Example |
| --- | --- | --- |
| Free function | `<func_name>` | `"health"` |
| `imp` method | `<OwnerType>.<method_name>` | `"Vec2.add"` |
| `struct` / `class` / `enum` / `global` / `attribute` | `<name>` | `"User"` |
| Struct/class field | `<TypeName>.<field_name>` | `"User.email"` |
| Enum member | `<EnumName>.<member_name>` | `"Mode.Run"` |
| Parameter | `<func_target_key>.<param_name>` | `"health.id"` |
| `imp` block | `imp:<OwnerType>` | `"imp:Vec2"` |

---

## 6.3 Reflection-Free Metadata Query Builtins

`prolangc` exposes six reflection-free metadata query builtins (`BuiltinKind.BI_HAS_ATTR = 41` .. `BI_ATTR_GET_BOOL = 46`), lowered in `lower_attr_query` (`compiler/ir_lower_call.prl`):

| Builtin | Signature | Return Type |
| --- | --- | --- |
| `has_attr` | `(target: string, attr: string)` | `bool` |
| `attr_count` | `(target: string, attr: string)` | `int` |
| `attr_get` | `(target: string, attr: string, field: string [, index: int])` | `string` |
| `attr_get_string` | `(target: string, attr: string, field: string [, index: int])` | `string` |
| `attr_get_int` | `(target: string, attr: string, field: string [, index: int])` | `int` |
| `attr_get_bool` | `(target: string, attr: string, field: string [, index: int])` | `bool` |

When the optional `index` argument is omitted, it defaults to `0` (first occurrence of a repeatable attribute).

### Two Lowering Strategies: Constant Folding vs. Generated Static Dispatchers

1. **Compile-time constant folding:** When **all** arguments to a query builtin are string/integer literals, `lower_attr_query` looks up `prog.attr_meta` directly at compile time and emits a single **`const`** or **`lea_str`** instruction — zero runtime cost, zero table emitted!
   This includes `f.key` in a loop over fields ([Chapter 5](05-functions-methods-generics-and-ffi.md)), so `if (has_attr(f.key, "json::Ignore")) { continue }` (the full name of the attribute, with its namespace) leaves nothing behind in the program, and a value that is joined to other literal text becomes one literal with it.
2. **On-demand static IR dispatchers:** When any argument is a runtime expression (such as `fn_name` or `idx`), `lower_attr_query` sets one of five flags (`need_attr_has`, `need_attr_count`, `need_attr_get_str`, `need_attr_get_int`, `need_attr_get_bool`) and calls the corresponding synthetic helper (`__prl_attr_has`, `__prl_attr_count`, `__prl_attr_get_str`, `__prl_attr_get_int`, `__prl_attr_get_bool`). At the end of `lower_program`, `emit_attr_helpers()` emits **only the helpers actually needed**, lowering the collected `prog.attr_meta` records into pure linear branch chains using `__prl_str_eq` — 100% reflection-free and AOT-clean.

---

## 6.4 Real IR Example: Folded vs. Dynamic Attribute Queries

Source (`06_attr.prl`):

```prolang
@[attribute_usage(targets = "func", repeatable = false)]
attribute Route(path: string, version: int = 1)

@[attribute_usage(targets = "func", repeatable = true)]
attribute Tag(name: string)

@[Route("/health")]
@[Tag("ops")]
@[Tag("public")]
func health() : int { return 200 }

func query_dyn(fn_name: string, idx: int) : string
{
    if (has_attr(fn_name, "Tag"))
    {
        return attr_get(fn_name, "Tag", "name", idx)
    }
    return ""
}

func main()
{
    let folded_ok: bool = has_attr("health", "Route")
    let folded_path: string = attr_get_string("health", "Route", "path")
    let folded_ver: int = attr_get_int("health", "Route", "version")
    let dyn: string = query_dyn("health", 1)
}
```

Exact IR emitted by `prolangc-native.exe build 06_attr.prl --target x86_64 --format obj --emit-ir`:

```text
func health (params 0, vregs 1, frame objects 0)
    ; 06_attr.prl:10
    const v0 = #200
    ret v0
    ret

func query_dyn (params 2, vregs 9, frame objects 0)
    param v0 = #0
    param v1 = #1
    ext v1 = v1 sx32
    ; 06_attr.prl:14
    lea_str v2 = "Tag"
    call v3 = __prl_attr_has(v0, v2)
    ext v4 = v3 zx8
    br v4 eq #0 -> L0
    ; 06_attr.prl:16
    lea_str v5 = "Tag"
    lea_str v6 = "name"
    call v7 = __prl_attr_get_str(v0, v5, v6, v1)
    ret v7
L0:
    ; 06_attr.prl:18
    lea_str v8 = ""
    ret v8
    ret

func main (params 0, vregs 10, frame objects 0)
    ; 06_attr.prl:23
    const v1 = #1
    ; 06_attr.prl:24
    lea_str v3 = "/health"
    ; 06_attr.prl:25
    const v5 = #1
    ; 06_attr.prl:26
    lea_str v6 = "health"
    const v7 = #1
    call v9 = query_dyn(v6, v7)
    ret

func __prl_attr_has (params 2, vregs 23, frame objects 0)
    param v0 = #0
    param v1 = #1
    lea_str v2 = "Route"
    call v3 = __prl_str_eq(v0, v2)
    br v3 eq #0 -> L0
    lea_str v4 = "attribute_usage"
    call v5 = __prl_str_eq(v1, v4)
    br v5 eq #0 -> L0
    const v6 = #1
    ret v6
L0:
    lea_str v7 = "Tag"
    call v8 = __prl_str_eq(v0, v7)
    br v8 eq #0 -> L1
    lea_str v9 = "attribute_usage"
    call v10 = __prl_str_eq(v1, v9)
    br v10 eq #0 -> L1
    const v11 = #1
    ret v11
L1:
    lea_str v12 = "health"
    call v13 = __prl_str_eq(v0, v12)
    br v13 eq #0 -> L2
    lea_str v14 = "Route"
    call v15 = __prl_str_eq(v1, v14)
    br v15 eq #0 -> L2
    const v16 = #1
    ret v16
L2:
    lea_str v17 = "health"
    call v18 = __prl_str_eq(v0, v17)
    br v18 eq #0 -> L3
    lea_str v19 = "Tag"
    call v20 = __prl_str_eq(v1, v19)
    br v20 eq #0 -> L3
    const v21 = #1
    ret v21
L3:
    const v22 = #0
    ret v22
    ret

func __prl_attr_get_str (params 4, vregs 61, frame objects 0)
    param v0 = #0
    param v1 = #1
    param v2 = #2
    param v3 = #3
    ...
L3:
    br v3 ne #0 -> L4
    lea_str v32 = "health"
    call v33 = __prl_str_eq(v0, v32)
    br v33 eq #0 -> L4
    lea_str v34 = "Route"
    call v35 = __prl_str_eq(v1, v34)
    br v35 eq #0 -> L4
    lea_str v36 = "path"
    call v37 = __prl_str_eq(v2, v36)
    br v37 eq #0 -> L4
    lea_str v38 = "/health"
    ret v38
L4:
    br v3 ne #0 -> L5
    lea_str v39 = "health"
    call v40 = __prl_str_eq(v0, v39)
    br v40 eq #0 -> L5
    lea_str v41 = "Route"
    call v42 = __prl_str_eq(v1, v41)
    br v42 eq #0 -> L5
    lea_str v43 = "version"
    call v44 = __prl_str_eq(v2, v43)
    br v44 eq #0 -> L5
    lea_str v45 = "1"
    ret v45
L5:
    br v3 ne #0 -> L6
    lea_str v46 = "health"
    call v47 = __prl_str_eq(v0, v46)
    br v47 eq #0 -> L6
    lea_str v48 = "Tag"
    call v49 = __prl_str_eq(v1, v48)
    br v49 eq #0 -> L6
    lea_str v50 = "name"
    call v51 = __prl_str_eq(v2, v50)
    br v51 eq #0 -> L6
    lea_str v52 = "ops"
    ret v52
L6:
    br v3 ne #1 -> L7
    lea_str v53 = "health"
    call v54 = __prl_str_eq(v0, v53)
    br v54 eq #0 -> L7
    lea_str v55 = "Tag"
    call v56 = __prl_str_eq(v1, v55)
    br v56 eq #0 -> L7
    lea_str v57 = "name"
    call v58 = __prl_str_eq(v2, v57)
    br v58 eq #0 -> L7
    lea_str v59 = "public"
    ret v59
L7:
    lea_str v60 = ""
    ret v60
    ret
```

Look at `main`:
- `has_attr("health", "Route")` folded completely to `const v1 = #1`.
- `attr_get_string("health", "Route", "path")` folded completely to `lea_str v3 = "/health"`.
- `attr_get_int("health", "Route", "version")` materialized the default `version = 1` and folded completely to `const v5 = #1`.
- Only `__prl_attr_has` and `__prl_attr_get_str` were synthesized (never `__prl_attr_count`, `__prl_attr_get_int`, or `__prl_attr_get_bool`), and `L5`/`L6` distinguish occurrence `0` (`"ops"`) from occurrence `1` (`"public"`).

---

**Next:** [Chapter 7: Async Functions & Stackless State Machines →](07-async-and-state-machines.md)
