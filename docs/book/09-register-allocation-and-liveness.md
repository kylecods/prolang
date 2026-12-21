# Chapter 9: Register Allocation & Debugger Liveness

[← Chapter 8: Target-Independent Native IR Reference](08-native-ir-reference.md) | [Table of Contents](README.md) | [Next: Chapter 10 — Backends, Binary Containers & Native Runtime →](10-backends-containers-and-runtime.md)

---

## 9.1 Target-Independent Linear-Scan Register Allocation (`compiler/ir_regalloc.prl`)

Both `x64_backend.prl` and `mips_backend.prl` share the exact same register allocator: **`ScIrRegAlloc`**. A backend constructs it with two disjoint register pools and the total machine register count:

| Target / ABI | `temp_pool` (Caller-Saved) | `callee_pool` (Callee-Saved) | Reserved Scratch & Arg Regs (Never Allocated) |
| --- | --- | --- | --- |
| **x86-64 Win64** | `R10`, `R11` | `RBX`, `RSI`, `RDI`, `R14`, `R15`, `R12`, `R13` | `RAX`, `RCX`, `RDX`, `R8`, `R9`, `RSP`, `RBP` |
| **x86-64 SysV** | `R10`, `R11` | `RBX`, `R14`, `R15`, `R12`, `R13` | `RAX`, `RCX`, `RDX`, `RSI`, `RDI`, `R8`, `R9`, `RSP`, `RBP` |
| **MIPS32 o32** | `$t0`–`$t7` (8 regs) | `$s0`–`$s7` (8 regs) | `$zero`, `$at`, `$v0`, `$v1`, `$a0`–`$a3`, `$t8`, `$t9`, `$sp`, `$ra` |

Because argument registers and scratch registers belong to **neither** pool, call argument setup and parameter homing require **zero parallel-move resolution**: no live vreg can ever occupy an argument register being written.

### The Four-Pass Interval Analysis (`ScIrRegAlloc.analyze`)

1. **Pass 1 — Labels, Back-Edges & Prefix Call Counts:** Scans `0..n-1`, recording `calls_before[p]` (cumulative count of `IR_CALL` and `IR_CALL_IND` before index `p`), every `IR_LABEL` position `label_pos[L]`, and every backward `IR_JMP`/`IR_BR` (where `label_pos[target] >= 0`) as a loop back-edge `(head, tail)`.
2. **Pass 2 — Loop Depth Prefix Sums:** For each loop `[head, tail]`, increments `depth_delta[head]` and decrements `depth_delta[tail + 1]`.
3. **Pass 3 — Weighted Occurrences:** Sweeps `0..n-1` maintaining current loop `depth` and assigning each occurrence a weight:
   - `depth == 0` → weight **`1`**
   - `depth == 1` → weight **`8`**
   - `depth == 2` → weight **`64`**
   - `depth >= 3` → weight **`512`**
   Every def and use updates `[v_start[v], v_end[v]]` and adds `w` to `v_weight[v]`; every read increments `v_uses[v]` (`v_uses == 0` identifies a dead definition whose result store after a call can be skipped).
4. **Pass 4 — Loop Live-Interval Extension:** Visits back-edges in increasing `tail` order (inner loops before outer loops so extensions cascade outward). For every vreg with `v_start < head` and `head <= v_end < tail`, extends `v_end = tail` so loop-invariant values stay alive across every iteration.

### Linear-Scan Allocation (`ScIrRegAlloc.allocate` & `alloc_vreg`)

Each virtual register receives **one fixed home for its entire lifetime** (either a physical register in `v_reg[v]` or an 8-byte / 4-byte stack spill slot in `v_slot[v]`):

1. **Call-crossing test:** A vreg `v` defined at `p` crosses a call iff `calls_before[v_end[v]] - calls_before[p + 1] > 0`.
   - Call-crossing values **must** take a register from `callee_pool` (or spill).
   - Non-crossing values try `temp_pool` first, then `callee_pool`.
2. **Coalescing hint:** When an instruction reads `a` (`sc_ir_reads_a(op)`), `hint = ins.a`. If `hint` lives in a register `hr`, dies right at `p` (`v_end[hint] <= p`), still owns `hr`, and `hr` is legal for `v`'s call-crossing constraint, `v` immediately reuses `hr` — eliminating most `mov` instructions.
3. **Weight-based eviction:** If no register is free (`v_end[owner] <= p`), the allocator searches the eligible pool(s) for the active `victim` with the **smallest `v_weight` strictly lower than `v_weight[v]`**:
   - If none is lighter than `v`, `v` spills to a frame slot.
   - Otherwise, `victim` is evicted to a spill slot and `v` takes `victim`'s register.
4. **Greedy spill-slot reuse (`assign_slot`):** Tracks `slot_busy[k]` = end of the last interval assigned to slot `k`. The first slot with `slot_busy[k] < v_start[v]` is reused; otherwise a new slot is allocated.
5. **Minimal prologue saves:** Only callee-saved registers with `reg_used[r] == 1` are saved in the function prologue and restored in the epilogue.

---

## 9.2 Exact Backward-DFS Liveness for `--debug` (`compiler/ir_liveness.prl`)

While a single interval `[v_start, v_end]` is sound for register allocation, it is **too coarse for a debugger**: an `if`/`else` where a temporary vreg is defined in the `then` branch and used later has a linear span covering the `else` branch even though the vreg is uninitialized there!

In `--debug` builds only, `x64_backend.prl` runs `ScIrLiveness` on every function after register allocation:

1. **`scan()`:** Builds reverse CFG edges (`from_head`/`from_pos`/`from_next` mapping each label to every `IR_JMP`/`IR_BR` targeting it), reverse use lists (`use_head`/`use_pos`/`use_next` for each vreg), and `ir_index[p]` (counting real IR instructions while excluding `IR_DBG` markers).
2. **`walk(v)`:** Starting from every read of `v`, performs a backward DFS worklist over CFG predecessors:
   - Falls through from `p - 1` unless `insts[p - 1]` is an unconditional terminator (`IR_JMP`, `IR_RET`, `IR_TRAP`).
   - At an `IR_LABEL`, follows every incoming jump edge from `from_head[label]`.
   - Stops propagating backward past any instruction that defines `v` (`flow_through`).
3. **`collect(v, reg, disp, out)`:** Converts the marked positions into maximal contiguous `[from_ir, to_ir]` stretches (`ScDbgLive`), **splitting whenever `v` is redefined** so the value stored in that location never changes mid-stretch.

These exact stretches are serialized as `live` records in `<output>.prldbg` (Chapter 11), allowing the debugger to show the exact machine register or `[rbp + disp]` holding every live intermediate virtual register at any IR instruction.

---

**Next:** [Chapter 10: Backends, Binary Containers & Native Runtime →](10-backends-containers-and-runtime.md)
