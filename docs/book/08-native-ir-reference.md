# Chapter 8: Target-Independent Native IR Reference

[← Chapter 7: Async Functions & Stackless State Machines](07-async-and-state-machines.md) | [Table of Contents](README.md) | [Next: Chapter 9 — Register Allocation & Debugger Liveness →](09-register-allocation-and-liveness.md)

---

## 8.1 IR Design & Invariants (`compiler/ir.prl`)

`prolangc` lowers the entire ProLang AST into one linear, **non-SSA**, three-address virtual-register IR (`ScIrModule` → `List<ScIrFunc>` → `List<ScIrInst>`). Every `ScIrInst` is a fixed 7-integer value struct:

```prolang
struct ScIrInst { op: int; dst: int; a: int; b: int; imm: int; aux: int; aux2: int; }
```

### Core Structural Invariants

1. **One machine word per virtual register:** A vreg (`v0`, `v1`, ...) holds one 64-bit word on x86-64 or one 32-bit word on MIPS32. `-1` means "no register". Floating-point `f32`/`f64` values also travel in word-sized vregs as raw IEEE-754 bit patterns (`x64_backend.prl` moves them to/from `XMM0`/`XMM1` per SSE2 op).
2. **Register-or-immediate second operand:** For binary arithmetic, `IR_BR`, and `IR_SETCC`, `b >= 0` selects a vreg operand while `b == -1` selects the 32-bit signed immediate `imm`.
3. **Definitions precede uses, and every backward branch is a loop back-edge:** Both `ir_regalloc.prl` and async state-machine dispatch rely on this guarantee so linear-scan live intervals need no full dataflow fixpoint.
4. **Separate frame objects:** Stack aggregates, address-taken locals, and `--debug` variables live in `ScIrFunc.frame_sizes` (each rounded up to a multiple of 8 bytes, minimum 8 bytes) addressed by integer object ID via `IR_LEA_FRAME`, `IR_LOADF`, and `IR_STOREF`.
5. **Parallel source position tables:** `inst_files` and `inst_lines` run parallel to `insts` in every build (carrying `0` for synthetic/runtime code) without affecting machine code generation.

---

## 8.2 Complete Reference of All 53 `ScIrOp` Opcodes (`0..52`)

### Control Flow & Data Movement (`0..9`)

| ID | Enum Name | Mnemonic | Operands & Exact Semantics |
| --- | --- | --- | --- |
| 0 | `IR_NOP` | `nop` | No operation. |
| 1 | `IR_LABEL` | `L<aux2>:` | Binds basic-block label `aux2`. |
| 2 | `IR_JMP` | `jmp` | Unconditional jump to label `aux2`. |
| 3 | `IR_BR` | `br` | If `a <aux:ScIrCc> (b >= 0 ? b : imm)` then jump to label `aux2`. |
| 4 | `IR_CONST` | `const` | `dst = imm`. `aux = 0`: sign-extend 32→64; `aux = 1`: set bit 31 and zero-extend 32→64 (used for `uint32` literals `>= 0x80000000`). |
| 5 | `IR_MOV` | `mov` | `dst = a`. |
| 6 | `IR_PARAM` | `param` | `dst = incoming parameter slot imm` (ABI kind from `fn.param_kinds[imm]`). |
| 7 | `IR_LEA_FRAME` | `lea_frame` | `dst = &frame[aux] + imm`. |
| 8 | `IR_LEA_STR` | `lea_str` | `dst = address of mod.strings[aux]` in `.rdata`/`.rodata`. |
| 9 | `IR_LEA_DATA` | `lea_data` | `dst = &.data[imm]` (x86-64 only; MIPS rejects globals). |

### Integer Arithmetic, Bitwise, Shifts & Division (`10..26`)

| ID | Enum Name | Mnemonic | Operands & Exact Semantics |
| --- | --- | --- | --- |
| 10 | `IR_ADD` | `add` | `dst = a + (b\|imm)`. |
| 11 | `IR_SUB` | `sub` | `dst = a - (b\|imm)`. |
| 12 | `IR_MUL` | `mul` | `dst = a * (b\|imm)`. |
| 13 | `IR_AND` | `and` | `dst = a & (b\|imm)`. |
| 14 | `IR_OR` | `or` | `dst = a \| (b\|imm)`. |
| 15 | `IR_XOR` | `xor` | `dst = a ^ (b\|imm)`. |
| 16 | `IR_SHL` | `shl` | `dst = a << (b\|imm)`. `aux` = width (`4` or `8` bytes); shift count masked to width; 4-byte result zero-extended. |
| 17 | `IR_SHR` | `shr` | Logical right shift `a >>> (b\|imm)`, width `aux` (`4` or `8`). |
| 18 | `IR_SAR` | `sar` | Arithmetic right shift `a >> (b\|imm)`, width `aux` (`4` or `8`). |
| 19 | `IR_DIVS` | `divs` | Signed division `a / (b\|imm)`, width `aux` (`4` or `8`). Guarded beforehand by `div_zero` / `div_overflow` branches. |
| 20 | `IR_DIVU` | `divu` | Unsigned division `a / (b\|imm)`, width `aux` (`4` or `8`). |
| 21 | `IR_REMS` | `rems` | Signed remainder `a % (b\|imm)`, width `aux` (`4` or `8`). |
| 22 | `IR_REMU` | `remu` | Unsigned remainder `a % (b\|imm)`, width `aux` (`4` or `8`). |
| 23 | `IR_NEG` | `neg` | Two's-complement negation `dst = -a`. |
| 24 | `IR_NOT` | `not` | Bitwise NOT `dst = ~a`. |
| 25 | `IR_EXT` | `ext` | Width extension `dst = extend(a)` per `aux: ScIrExt`. |
| 26 | `IR_SETCC` | `setcc` | `dst = (a <aux:ScIrCc> (b\|imm)) ? 1 : 0`. |

### Memory, Bulk Operations, Calls, Traps & Intrinsics (`27..40`)

| ID | Enum Name | Mnemonic | Operands & Exact Semantics |
| --- | --- | --- | --- |
| 27 | `IR_LOAD` | `load` | `dst = mem[a + imm]`, byte width `aux` (`1/2/4/8`), `aux2 = 1` for sign-extension. |
| 28 | `IR_STORE` | `store` | `mem[a + imm] = b`, byte width `aux` (`1/2/4/8`). `aux2 = 1`, shown as ` guarded`: `b` may be the address of an object in a request's arena and `[a]` outside of it, so the x86-64 backend checks (set by `ir_arena.prl`, only in programs with arenas). |
| 29 | `IR_LOADF` | `loadf` | `dst = frame[a] + imm`, byte width `aux`, `aux2 = 1` for sign-extension. Note `a` is a **frame object ID**, not a vreg! |
| 30 | `IR_STOREF` | `storef` | `frame[a] + imm = b`, byte width `aux`. `a` is a frame object ID; `b` is a vreg. |
| 31 | `IR_COPY` | `copy` | Copy `imm` bytes from `[b]` to `[a]`. `aux2 = 1`, shown as ` guarded`: as for `IR_STORE`, for each 8 bytes. |
| 32 | `IR_ZERO` | `zero` | Zero `imm` bytes at `[a]`. |
| 33 | `IR_CALL` | `call` | Call `fn.calls[aux]`; primary result in `dst` (or `-1`), optional second result (slice length) in `aux2` (or `-1`). |
| 34 | `IR_RET` | `ret` | Return `a` (and optional second word `b`); `a == -1` returns 0/void. |
| 35 | `IR_TRAP` | `trap` | Noreturn runtime trap `aux: ScIrTrap`. |
| 36 | `IR_INTRIN` | `intrin` | `dst = intrinsic aux (ScBuiltinKind)` over `imm` vreg args at `fn.args[aux2 .. aux2 + imm - 1]`; `b` holds packed literal operands (not a vreg) or `-1`. |
| 37 | `IR_ASM` | `asm` | Target inline instruction `aux: ScIrAsm`. |
| 38 | `IR_CONST64` | `const64` | `dst = mod.const64s[aux]` (64-bit IEEE-754 float or 64-bit constant; x86-64 only). |
| 39 | `IR_LEA_FUNC` | `lea_func` | `dst = &mod.func_refs[aux]` (RIP-relative function address; x86-64 only). |
| 40 | `IR_CALL_IND` | `call_ind` | Indirect call through function pointer vreg `a`, signature in `fn.calls[aux]`, results in `dst` and optional `aux2` (x86-64 only). |

### IEEE-754 Floating-Point & Debug Markers (`41..52`)

| ID | Enum Name | Mnemonic | Operands & Exact Semantics (x86-64 SSE2 only except `IR_DBG`) |
| --- | --- | --- | --- |
| 41 | `IR_FADD` | `fadd` | `dst = a + b` (`aux = 1`: `f32` `addss`; `aux = 2`: `f64` `addsd`). |
| 42 | `IR_FSUB` | `fsub` | `dst = a - b` (`subss` / `subsd`). |
| 43 | `IR_FMUL` | `fmul` | `dst = a * b` (`mulss` / `mulsd`). |
| 44 | `IR_FDIV` | `fdiv` | `dst = a / b` (`divss` / `divsd`). |
| 45 | `IR_FNEG` | `fneg` | `dst = -a` (XOR sign bit: `0x80000000` for `f32`, `0x8000000000000000` for `f64`). |
| 46 | `IR_FCMP` | `fcmp` | `dst = (a <aux:ScIrCc> b) ? 1 : 0` (`aux2 = 1`: `ucomiss`; `aux2 = 2`: `ucomisd`; NaN-safe ordering). |
| 47 | `IR_I2F` | `i2f` | `dst = (f32\|f64)(int64)a` (`cvtsi2ss` / `cvtsi2sd`, `aux = 1\|2`). |
| 48 | `IR_U2F` | `u2f` | `dst = (f32\|f64)(uint64)a` (`aux = 1\|2`). |
| 49 | `IR_F2I` | `f2i` | `dst = (int64)(f32\|f64)a` (`cvttss2si` / `cvttsd2si`, `aux = 1\|2`). |
| 50 | `IR_F32_TO_F64` | `f32_to_f64` | `dst = (f64)a` (`cvtss2sd`). |
| 51 | `IR_F64_TO_F32` | `f64_to_f32` | `dst = (f32)a` (`cvtsd2ss`). |
| 52 | `IR_DBG` | `dbg` | Zero-cost debug marker (`aux: ScIrDbg`), emitted only in `--debug` builds. |

---

## 8.3 Supporting IR Enums

| Enum | Values |
| --- | --- |
| `ScIrCc` | `0=eq`, `1=ne`, `2=lt`, `3=le`, `4=gt`, `5=ge`, `6=ult`, `7=ule`, `8=ugt`, `9=uge` |
| `ScIrExt` | `1=sx8`, `2=sx16`, `3=sx32`, `4=zx8`, `5=zx16`, `6=zx32` |
| `ScIrTrap` | `1=bounds`, `2=slice`, `3=div_zero`, `4=div_overflow`, `5=str_index` |
| `ScIrAsm` | `1=nop`, `2=sync`, `3=int3` |
| `ScIrDbg` | `1=DBG_LINE` (`aux2=file`, `imm=line`), `2=DBG_CONT`, `3=DBG_BODY`, `4=DBG_VAR_ON` (`aux2=var_id`, `imm=frame_obj`), `5=DBG_VAR_OFF` (`aux2=var_id`) |

---

## 8.4 Lowering Optimizations Built Into IR Construction

### 1. Redundant Extension Elision (`vnorm` Bitmask)

`ScIrLower` tracks a 6-bit mask `vnorm[v]` for every vreg (`bit 0 = sx8`, `bit 1 = sx16`, `bit 2 = sx32`, `bit 3 = zx8`, `bit 4 = zx16`, `bit 5 = zx32`):
- `sc_ir_const_mask(val)`: e.g., `0..127` satisfies all 6 masks (`63`), `0..255` satisfies `62`, `-128..-1` satisfies `sx8|sx16|sx32` (`7`).
- `IR_SETCC` sets `vnorm = 63`; `IR_AND` with non-negative `imm` sets `sc_ir_const_mask(imm)`; 4-byte `IR_DIVS`/`IR_REMS` sets `4` (`sx32`) and 4-byte shifts/unsigned divs set `32` (`zx32`); known runtime calls (`rt_result_mask`) set `36`, `62`, or `63`.
- Before emitting `IR_EXT`, `ext_to(v, kind)` checks `(vnorm[v] & sc_ir_ext_bit(kind)) != 0` and skips the instruction whenever already satisfied (and always skips `sx32`/`zx32` on 32-bit MIPS).

### 2. Single-Assignment Destination Retargeting (`assign_var`)

When assigning a fresh temporary `src` (`vlocal[src] == 0`) to a local variable `dst_var`, `assign_var` checks whether the immediately preceding IR instruction produced `src` with a retargetable opcode (`sc_ir_can_retarget`). If so, it rewrites `last.dst = dst_var` in place instead of emitting `mov dst_var = src` — keeping the IR compact and reducing live-range pressure.

---

## 8.5 Reading Textual IR (`--emit-ir` and `.prlir`)

`sc_ir_dump_module` (`compiler/ir.prl:531`) emits one header per function (`func <name> (params P, vregs V, frame objects F)`) followed by one line per IR instruction:
- Lines beginning with `;` after indentation are comments: either source positions (`; file.prl:12` or `; no source line`) or formatted `IR_DBG` markers (`; x is in frame0`, `; parameters are in place`, `; y goes out of scope`).
- Because debug markers render as comments, the $n$-th non-comment line inside a function corresponds **1-to-1** to the $n$-th IR instruction indexed by the `ir` and `live` records of a `.prldbg` file!
- Note on fallback formatting in `sc_ir_format_inst`: opcodes without a dedicated branch (`const64`, `fadd..f64_to_f32`, `intrin`, `asm`) use the generic footer `... #<imm> [<aux>, <aux2>]` (omitting `[0, 0]`). Therefore, `const64 v3 = #0 [1, 0]` means `mod.const64s[1]` (`aux = 1`), and `fcmp v17 = v15, v16 #0 [4, 2]` means `CC_GT` (`aux = 4`) on `f64` (`aux2 = 2`).

---

**Next:** [Chapter 9: Register Allocation & Debugger Liveness →](09-register-allocation-and-liveness.md)
