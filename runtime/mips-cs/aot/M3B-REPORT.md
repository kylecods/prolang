# M3b. Value-based IR exit test

## Deterministic controller input

PSP `Host_Buttons` ignores the live controller when `test-frames.txt` has a positive count. It returns zero until `prl_frames >= prl_test_frames`, then returns Start (8). Interactive runs still call the shared host. The deterministic guest clock and real-clock timing fields keep their existing behavior.

I rebuilt all-C and ran the 600-frame cube on both engines and the 12 fixtures on each engine, twice, before changing the compiler. Both runs matched strict v3 **26/26** and had identical p50s of 4,712 µs JIT and 40,022 µs interpreter. The existing v3 logs remain the baseline. This report uses the task's reference p50s of **4,715** and **40,144** µs and the **50,180 µs** exit threshold.

## IR design

- The compiler stack-verifies IL before lowering. Each basic block takes virtual registers for the incoming evaluation stack and promotable locals. Edges carry the corresponding lanes. Struct values use word lanes, with ABI copies at calls that need them.
- The scalar replacement proof recognizes adjacent field access and full initialization of address-taken locals with no branch entry between the address and its use. Escaping and ambiguous addresses retain frame slots. The wider pass also promotes the eight-word `ColdOp` and removes eight eager zero stores from `ExecuteResolved`'s entry.
- The IR optimizer propagates single-value block parameters, discards dead definitions and their parameters, and eliminates common expressions using dominance. Memory loads are available in a block and along single-predecessor paths until a store, call, or allocation. The expanded pass tracks successful null and bounds checks over unchanged virtual operands separately from mutable header loads. The compiler checks definitions, dominance and edge arity again after rewriting.
- Inlining clones verified IR blocks and threads return values through a continuation. The M3a cube frequencies inform the helper cost thresholds. The wider pass includes the instruction-budget and collection-check paths in `Invoke`, and common arithmetic and object helpers. The final pass also clones the private `ExecuteResolved` body into `Invoke`, with remapped frame slots and return values. JIT slow-path callers keep the standalone entry.
- The register allocator computes liveness over the CFG. The first version uses live intervals and allocates a value that spans a call to a callee-saved register or spill. Exact interference coloring adds lifetime holes, phi affinity and shared spill slots. Emission preserves the PSP EABI, implements phi edge copies as parallel moves and uses smaller leaf frames when calls are terminal traps.
- The MIPS layout uses reverse postorder and prefers ordinary successors over failure paths for fallthrough. The scheduler fills delay slots with edge copies and, in the expanded pass, eligible argument moves/stores, return-value instructions and switch-index scaling.

The IR covers 14 methods in `Interpreter.ExecuteResolved`, `Interpreter.Invoke`, `Arithmetic` and small `Objects` helpers. Other methods follow the existing template path. The experimental EBOOT compiles all 15 classes and all 183 bodies to AOT. The default still compiles the M2 ten load-time classes and produced the same 130-method assembly as M3a after newline normalization. Compiler build and `--verify-all` passed with zero warnings/errors and 183/183 bodies.

## Measurements

P50 is the floor percentile over `work_us` on frames 2–600. Each strict gate is the two cube runs and all 24 fixture/engine combinations against v3. The static counts are machine instructions, direct `$sp` loads/stores, and direct `jal` calls from each linked ELF symbol, including delay slots.

| Build | Strict v3 | JIT p50 µs | Interpreter p50 µs | `ExecuteResolved` instructions / stack / calls | `Invoke` instructions / stack / calls |
| --- | ---: | ---: | ---: | ---: | ---: |
| All-C, deterministic input, both runs | 26/26 each | 4,712 | 40,022 | 1,324 / 152 / 33 | 220 / 46 / 9 |
| M3a all-AOT reference | 26/26 | 8,384 | 119,625 | 4,067 / 760 / 234 | 391 / 42 / 16 |
| IR, lane promotion, CSE and live intervals | 26/26 | 6,985 | 86,213 | 2,220 / 379 / 93 | 218 / 20 / 10 |
| Costed IR inlining and fallthrough layout | 26/26 | 6,823 | 82,891 | 2,308 / 346 / 90 | 218 / 18 / 9 |
| Interference coloring with phi affinity | 26/26 | 6,809 | 79,945 | 2,077 / 110 / 90 | 214 / 14 / 9 |
| Wider promotion, loop helpers and delay slots | 26/26 | 6,580 | 65,634 | 2,148 / 73 / 85 | 238 / 12 / 9 |
| Inline `ExecuteResolved` into the interpreter loop | 26/26 | **6,580** | **59,735** | 2,148 / 73 / 85 | 2,379 / 117 / 91 |

The first three IR stages eliminated 17 repeated checks. Splitting null checks from the length loads was sound in the expanded run and still eliminated 17 checks. The expanded inliner reached 65 sites and the scheduler filled 178 static delay slots, up from 28 sites and six slots in the preceding build. Loop inlining grew the linked .text from 340,424 to 348,988 bytes.

## What still runs hot

The final profile covers 599 frames and 3,574 linked native blocks in 46 functions. The counts exclude the instrumentation, C glue and guest JIT code. Direct stack traffic counts instructions with an explicit `$sp` operand.

| Engine | Hot AOT calls/frame | Native instructions/frame | Direct stack accesses/frame |
| --- | ---: | ---: | ---: |
| JIT | 9,182 | 896,889 | 53,393 |
| Interpreter | 21,215 | 12,906,533 | 900,493 |

`Invoke`, now including `ExecuteResolved`, accounts for 10.31 million instructions per interpreter frame (79.9% of profiled work). They include 2.02 million branches, 1.82 million NOPs, 1.59 million non-stack memory operations and 664,230 direct stack accesses. The checked plan lookup at IL_0046 costs 1.08 million instructions per frame. The fused kernel's entry, including two remaining eager zero stores and plan-field loads, costs 0.97 million. `Leave` and `Enter` still run on the template path and together cost another 2.17 million instructions per frame. The original M3a profile attributed 35.98 million native instructions and 17.56 million direct stack accesses per interpreter frame to the hot classes before its optimization steps.

On JIT, `ValidateField` and `ValidateArray` together account for 355,774 instructions per frame (39.7%) and zero direct stack accesses. Their emitted checks account for most of their branches. `Enter` and `Leave` contribute another 293,180 instructions per frame. The final build's JIT stream comparison passed across 152 methods and 122,635 words. All 11,163 word differences resolve to expected runtime addresses. Both instrumented cube logs matched canonical strict v3, including heap and guest counts. Instrumented p50s are excluded from the speed test.

## Exit test and estimate

**FAIL. Keep the M2 hybrid.** The best all-AOT interpreter p50 is **59,735 µs**, or **1.49×** the 40,144 µs reference. It misses the 50,180 µs threshold by **9,555 µs** and needs a further **16.0%** reduction from this build to pass. JIT p50 is **6,580 µs**, or **1.40×** all-C. Strict v3 passed **26/26** at every measured stage. The prototype halved interpreter time versus M3a's best all-AOT build.

The remaining gap is concentrated in plan and value accesses, checks and branches. Direct evaluation-stack traffic has fallen sharply. The next hot-code attempt would need loop-aware check and load elimination that proves when plan and memory references stay valid across calls, profile-guided branch layout and scheduling beyond the simple delay-slot patterns, and cheaper entry and exit helpers. The current analysis flushes available loads at opaque calls and conservatively drops them at control-flow joins.

| Work | Revised estimate |
| --- | --- |
| Continue the hybrid and replace the remaining PSP platform glue, including hardware and packaging checks | 2–4 engineer-weeks |
| If reopening hot AOT, build and measure the loop, scheduling, and helper improvements to make a new parity decision | 5–9 additional engineer-weeks |
| If that meets the speed gate, validate hot classes in the default configuration | 1–2 additional engineer-weeks |

This gives 2–4 engineer-weeks for the hybrid route and 8–15 for a renewed hot-AOT attempt through conditional rollout. A second speed gate is needed before estimating parity.

## Reproduction and restoration

The five experiment switches are cumulative. The default PowerShell invocation still selects the ten M2 classes. Build the fastest measured configuration with the command below.

```powershell
$classes = 'Metadata','TypeSystem','Decoder','Verifier','Planner','Loader','Jit',
    'MipsAssembler','RegisterCache','Runtime','Interpreter','Objects','Arithmetic','Heap','Natives'
./runtime/mips-cs/aot/build-mixed.ps1 -Classes $classes -Optimize -Ir -IrTune -IrColor -IrHot -IrLoop
```

Add `-Profile` for block counters and use `summarize-profile.py` on each engine's capture. Per-stage builds, raw logs, strict results, disassembly and profiles are under `artifacts/mips-cs/aot-m3b/`. The desktop runtime built with zero warnings or errors, `test.ps1 -SkipBuild` passed, and `golden.ps1 -Check -SkipBuild` matched all 27 items.

I rebuilt and installed the all-C EBOOT, repeated both 600-frame cube runs and all 24 fixture and engine combinations, and matched strict v3 **26/26**. P50 returned to **4,712 µs JIT** and **40,022 µs interpreter**. The installed EBOOT is byte-identical to the deterministic-input baseline build.
