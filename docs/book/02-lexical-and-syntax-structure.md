# Chapter 2: Lexical Structure, Grammar & Arena AST

[← Chapter 1: Setup, Bootstrap & Toolchain](01-setup-and-toolchain.md) | [Table of Contents](README.md) | [Next: Chapter 3 — Types & Memory Layout →](03-types-and-memory-layout.md)

---

## 2.1 Lexer (`compiler/token.prl`)

The lexer (`sc_lex(source, errors)`) scans the source string in a single pass and returns `List<ScToken>` terminated by `TokKind.EOF`. Each `ScToken` holds `{ kind: int, text: string, int_val: uint32, line: int }`.

### Whitespace & Comments

- Whitespace: ASCII space (`' '`), tab (`'\t'`), carriage return (`'\r'`), and newline (`'\n'`, which increments `line`).
- Line comments: `// ...` until `\n` or EOF.
- Block comments: `/* ... */` (non-nesting; tracks embedded `\n` for line numbers; reports `unterminated block comment` at EOF).

### Identifiers & All 27 Keywords

Identifiers begin with `[A-Za-z_]` and continue with `[A-Za-z0-9_]`. Exactly **27** words are reserved as keywords in `sc_keyword_kind`:

| `TokKind` | Keyword | Value | Role |
| --- | --- | --- | --- |
| `KW_FUNC` | `func` | 10 | Function / method / function-type declaration |
| `KW_EXTERN` | `extern` | 11 | Foreign function declaration (also allowed as attribute name `@[extern(...)]`) |
| `KW_LET` | `let` | 12 | Local variable binding & `for` counter binding |
| `KW_STRUCT` | `struct` | 13 | Value-type composite declaration |
| `KW_CLASS` | `class` | 14 | Heap-allocated reference-type composite declaration |
| `KW_IMP` | `imp` | 15 | Method implementation block (`imp T` / `imp<T> Box<T>`) |
| `KW_IF` | `if` | 16 | Conditional branch |
| `KW_ELSE` | `else` | 17 | Alternative branch (and `else if`) |
| `KW_WHILE` | `while` | 18 | Pre-test loop |
| `KW_FOR` | `for` | 19 | Inclusive counting loop |
| `KW_TO` | `to` | 20 | Upper bound separator in `for (let i = a to b)` |
| `KW_RETURN` | `return` | 21 | Function return |
| `KW_BREAK` | `break` | 22 | Exit innermost `while` / `for` |
| `KW_CONTINUE` | `continue` | 23 | Jump to next iteration of innermost `while` / `for` |
| `KW_TRUE` | `true` | 24 | Boolean literal `1` |
| `KW_FALSE` | `false` | 25 | Boolean literal `0` |
| `KW_NULL` | `null` | 26 | Null pointer / null reference (`0`) |
| `KW_MUT` | `mut` | 27 | Mutable slice (`mut [T]`), pointer (`*mut T`), or address-of (`&mut x`) |
| `KW_AS` | `as` | 28 | Explicit type conversion (`expr as Type`) |
| `KW_ASM` | `asm` | 29 | Inline assembly statement |
| `KW_GLOBAL` | `global` | 30 | File-scope mutable global variable |
| `KW_IMPORT` | `import` | 31 | Module/file import directive |
| `KW_ENUM` | `enum` | 32 | Integer enumeration declaration |
| `KW_ELIF` | `elif` | 33 | Compact else-if arm |
| `KW_ATTRIBUTE` | `attribute` | 34 | Custom attribute schema declaration |
| `KW_ASYNC` | `async` | 35 | Async state-machine function modifier |
| `KW_AWAIT` | `await` | 36 | Prefix suspension operator on `Task<T>` |

Primitive type names (`int`, `uint32`, `int64`, `uint64`, `int8`, `uint8`, `int16`, `uint16`, `bool`, `char`, `string`, `f32`/`float32`, `f64`/`float64`, `void`) are **contextual identifiers** recognized by `parse_type_inner`, not reserved keywords.

### Literals

#### Integer Literals (`TokKind.INT_LIT`)
- **Decimal:** digits `[0-9]+`, checked against the signed 32-bit maximum `2147483647` (`0x7FFFFFFF`); larger values report `integer literal overflow`.
- **Hexadecimal:** `0x...` or `0X...` with 1 or more hex digits, checked against `0xFFFFFFFF` (32-bit unsigned). `0x` with no digits reports `invalid integer literal`.
- Negative integers are parsed as unary `-` applied to `EX_INT` (with special-case folding for `-2147483648` during lowering and constant evaluation).

#### Floating-Point Literals (`TokKind.FLOAT32_LIT`, `TokKind.FLOAT64_LIT`)
A numeric token becomes a float literal when digits are followed by either `.` + digit (e.g., `1.5`, so `0..10` stays an integer followed by `..`) or `e`/`E` + optional `+`/`-` + digit (e.g., `1e-5`).
- Default type: `float64` (`f64`).
- Suffixes: `f`, `F`, `f32`, `F32` → `FLOAT32_LIT`; `f64`, `F64` → `FLOAT64_LIT`.
- **Deterministic conversion:** The parser converts decimal float text to exact IEEE-754 binary32/binary64 bit patterns via `sc_parse_f32_bits` / `sc_parse_f64_bits` in `compiler/token.prl`, implemented using **pure-integer base-$2^{30}$ arbitrary-precision arithmetic** (exact tie-to-even rounding, subnormals, overflow to infinity, zero underflow). The resulting `uint64` bit pattern is appended to `ScProgram.float_consts`, and `EX_FLOAT` stores its index in `u32_val` and width flag in `op` (`1` = `f32`, `2` = `f64`).

#### String Literals (`TokKind.STR_LIT`)
- **Single-line `"..."`:** Cannot span an unescaped newline. Escape sequences remain undecoded in `ScToken.text` until codegen or constant evaluation, where `sc_push_literal_bytes` decodes `\n`, `\r`, `\t`, `\0`, and `\<any other char>` → `<char>`.
- **Multi-line raw strings (`"""`):** Triggered when `"""` is followed only by spaces/tabs up to a line break. Closed by a line containing optional indentation + `"""`. The closing delimiter's leading indentation is stripped from every content line (de-indenting the block cleanly), and literal backslashes/quotes are preserved.

#### Character Literals (`TokKind.CHAR_LIT`)
- `'c'` or `'\n'`, `'\r'`, `'\t'`, `'\0'`, `'\\'` (any `\x` yields ASCII `x`).
- **UTF-8 single-byte rule:** `char` is strictly one 8-bit UTF-8 code unit (ASCII `< 0x80`). Non-ASCII characters inside `'...'` emit:
  `character literal is not a single byte; a char is one UTF-8 code unit, use a string for non-ASCII text`.

### Punctuation & Operators

Two-character tokens (longest match): `@[`, `->`, `..`, `.*`, `==`, `!=`, `<=`, `>=`, `<<`, `>>`, `&&`, `||`, `+=`, `-=`.
Single-character tokens: `(`, `)`, `{`, `}`, `[`, `]`, `,`, `:`, `;`, `.`, `+`, `-`, `*`, `/`, `%`, `&`, `|`, `^`, `!`, `=`, `<`, `>`.

---

## 2.2 Grammar, Precedence & Nesting Rules (`compiler/parser.prl`)

The parser (`sc_parse_into(prog, source)`) is a hand-written recursive-descent parser with precedence climbing for expressions.

### Safety Limits

- **Maximum nesting depth:** `256` (`enter_depth()` guards `parse_type`, `parse_block`, `parse_stmt`, `parse_assign`, `parse_binary`, `parse_postfix`, and `parse_primary`). Exceeding 256 emits `maximum nesting depth exceeded` and fast-forwards to `EOF`.
- **`else if` / `elif` arm limit:** `4096` chained arms (`trigger_elif_limit_exceeded`), parsed iteratively to avoid host stack overflow.

### Top-Level Declarations (`parse_program`)

A ProLang file consists of any sequence of:
1. `import "<module-or-file>"`
2. Optional attributes `@[...]` followed by:
   - `attribute Name(param: Type [= default], ...)`
   - `enum Name { Item [= expr], ... }`
   - `struct Name[<T [, U]>] { field: Type; ... }`
   - `class Name[<T [, U]>] { field: Type; ... }`
   - `imp[<T [, U]>] TypeName[<T [, U]>] { func ...; async func ... }`
   - `global name: Type [= expr]`
   - `extern func name(params...) [: RetType]`
   - `[async] func name[<T [, U]>](params...) [: RetType] { ... }`

Top-level executable statements are rejected. Semicolons after statements, struct fields, and imports are optional (consumed via `match_tok(TokKind.SEMI)`).

### Nested Generic `>>` Splitting (`expect_gt`)

Because `>>` is lexed as a single `TokKind.SHR`, nested generic types and calls such as `List<Task<int>>` or `slice_alloc<Task<int>>(3)` are handled by `expect_gt()` and `lookahead_is_generic_call_or_struct()`:
- When `expect_gt()` encounters `TokKind.SHR`, it rewrites that token slot **in place** to `TokKind.GT` without advancing `self.pos`, leaving the second `>` for the outer generic parser.
- Lookahead balances `<` (`depth += 1`), `>` (`depth -= 1`), and `>>` (`depth -= 2`).

### Operator Precedence Table

From lowest precedence to highest (`parse_assign`, `bin_prec`, `unary_prec`, `parse_binary_inner`, `parse_postfix`):

| Level | Operators | Associativity | Notes |
| --- | --- | --- | --- |
| 0 (lowest) | `=`, `+=`, `-=` | Right | `parse_assign`; target must be ident, index, field, or deref |
| 1 | `\|\|` | Left | Short-circuit logical OR |
| 2 | `&&` | Left | Short-circuit logical AND |
| 3 | `\|` | Left | Bitwise OR |
| 4 | `^` | Left | Bitwise XOR |
| 5 | `&` | Left | Bitwise AND |
| 6 | `==`, `!=`, `<`, `<=`, `>`, `>=`, prefix `+`, `-`, `!` | Left (binary) / Prefix | `unary_prec` returns `6`; see subtle binding rule below |
| 7 | `<<`, `>>` | Left | Bitwise shifts |
| 8 | `+`, `-` | Left | Add, subtract, string concatenation |
| 9 | `*`, `/`, `%` | Left | Multiply, divide, remainder |
| 10 | `&`, `&mut`, `*` (prefix deref), `await` | Prefix | `parse_binary(10)`; tighter than all binary operators |
| 10+ | `as Type` (postfix cast) | Left | Consumed unconditionally inside `parse_binary`'s loop (binds tighter than prefix `await`/`&`/`*` and all binary operators) |
| 11 (tightest) | `(args)`, `[i]`, `[lo..hi]`, `.field`, `.method()`, `->method()`, `.*` | Postfix | Chained in `parse_postfix` |

> **Important Parser Precedence Subtlety (`compiler/parser.prl:995–1105`):**
> Because `unary_prec` for `+`, `-`, and `!` is **`6`**, `parse_binary(6)` continues consuming any binary operator whose precedence is strictly greater than `6` (`<<`, `>>`, `+`, `-`, `*`, `/`, `%`):
> - `-a + b` parses as `-(a + b)` and `-1 * 2` parses as `-(1 * 2)`. Parenthesize `(-a) + b` when you want negation only on `a`.
> - Relational, bitwise, and logical operators (`<= 6`) stop the operand parse, so `!a && b` parses as `(!a) && b` and `-a == b` parses as `(-a) == b`.
> - `as Type` is checked unconditionally in `parse_binary`'s loop before comparing `parent_prec`, so `await expr as T` parses as `await (expr as T)` and `(await expr) as T` requires parentheses.

---

## 2.3 Flat Arena AST (`compiler/ast.prl`)

Instead of heap-allocating recursive AST objects with virtual dispatch, `ScProgram` stores every node in parallel flat `List<T>` arenas referenced by 32-bit integer indices (`-1` means absent):

| Arena Field in `ScProgram` | Element Type | Purpose |
| --- | --- | --- |
| `types` | `ScTypeNode` | All parsed and synthesized type nodes (19 `ScTypeKind`s) |
| `exprs` | `ScExprNode` | All 29 expression kinds (`EX_INT = 1` .. `EX_AWAIT = 29`) |
| `stmts` | `ScStmtNode` | All 10 statement kinds (`ST_BLOCK = 1` .. `ST_ASM = 10`) |
| `expr_lists` | `ScIntList` | Call arguments, array/struct literal elements, `TY_FUNC` parameter type lists |
| `stmt_lists` | `ScIntList` | Statement lists inside `ST_BLOCK` |
| `str_lists` | `ScStrList` | Assembly instruction strings inside `ST_ASM` |
| `float_consts` | `uint64` | Exact IEEE-754 bit patterns for `EX_FLOAT` nodes |
| `enums`, `structs`, `funcs`, `globals` | Declarations | Top-level declarations (methods live in `funcs` with `name = "Owner__method"` and `owner_type = "Owner"`) |
| `attr_decls`, `imp_attrs`, `attr_meta` | Attribute tables | Declarative `attribute` schemas, attributes on `imp` blocks, and validated metadata records |
| `source_files`, `stmt_lines`, `func_files`, `func_lines`, `global_files`, `global_lines` | Position side tables | File IDs (`1..N`, `0` = runtime/none) and 1-based line numbers for listings and `--debug` |

Before lowering begins, `sc_validate_program_types(prog, errors)` checks that every named type reference resolves to a declared `struct`/`class`, an in-scope generic type parameter (`type_param`/`type_param2`), or `Task<T>` (automatically injected by `sc_ensure_task_decl` when async/Task is used), and checks arity of generic type arguments.

---

**Next:** [Chapter 3: Types & Memory Layout →](03-types-and-memory-layout.md)
