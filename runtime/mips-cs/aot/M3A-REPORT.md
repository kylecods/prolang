# M3a. Measured hot-path optimization

The M2 default still compiles the ten load-time classes to AOT and keeps all five hot classes in C. The unoptimized default assembly matched the M2 artifact after newline normalization. The changes below are opt-in with `-Optimize` or `-Profile`.

## Profile before optimization

I added four-instruction probes at native basic-block entries in the five hot classes. An entry probe also counts calls. The probes use reserved scratch registers and an in-memory counter array. The copied PSP host snapshots after frame 1 and after frame 600, then writes one CSV at exit. This measures frames 2–600. The analyzer joins block counts to the ELF disassembly, including delay slots and excluding the probe instructions. Direct stack accesses use `$sp` explicitly, so the totals are a lower bound for stack traffic through derived pointers. The analysis covers the linked hot AOT code. It excludes the guest JIT stream and C glue.

| Engine | Frames | Hot AOT calls/frame | Hot native instructions/frame | Direct stack accesses/frame |
| --- | ---: | ---: | ---: | ---: |
| JIT | 599 | 9,182 | 1,585,093 | 399,795 |
| Interpreter | 599 | 142,148 | 35,979,967 | 17,559,476 |

The profiler linked 3,346 blocks in 46 functions. Seven functions had been eliminated by the linker. Both instrumented 600-frame cube logs had the baseline guest instruction and call counts. Profiling itself raised p50 to 12,430 µs JIT and 218,036 µs interpreter. Those times are separate from the speed gates.

| Engine | Function | Calls/frame | Native instructions/frame | Direct stack accesses/frame |
| --- | --- | ---: | ---: | ---: |
| Interpreter | `Interpreter_ExecuteResolved` | 57,110 | 19,822,778 | 12,100,704 |
| Interpreter | `Interpreter_Invoke` | 3,683 | 10,030,625 | 3,057,543 |
| Interpreter | `Interpreter_Leave` | 3,683 | 1,343,003 | 97,384 |
| Interpreter | `Interpreter_Enter` | 3,683 | 1,067,465 | 387,150 |
| Interpreter | `Arithmetic_ExpectInt32` | 26,060 | 938,164 | 521,202 |
| Interpreter | `Arithmetic_MakeInt32` | 20,953 | 733,341 | 419,052 |
| JIT | `Objects_ValidateField` | 2,955 | 564,485 | 88,663 |
| JIT | `Objects_ValidateArray` | 3,162 | 290,933 | 66,409 |
| JIT | `Interpreter_Enter` | 226 | 174,348 | 60,510 |
| JIT | `Interpreter_Leave` | 226 | 155,307 | 8,327 |
| JIT | `Heap_Collect` | <1 | 107,924 | 24,981 |
| JIT | `Interpreter_ExecuteResolved` | 182 | 102,819 | 64,764 |

| Engine | Highest-cost block | Executions/frame | Native instructions/frame | Direct stack accesses/frame |
| --- | --- | ---: | ---: | ---: |
| Interpreter | `ExecuteResolved` entry (22) | 57,110 | 8,223,823 | 6,681,857 |
| Interpreter | `Invoke` at IL_004d (784) | 63,283 | 2,341,451 | 885,954 |
| Interpreter | `ExecuteResolved` at IL_0071 (40) | 57,110 | 799,538 | 456,879 |
| JIT | `ValidateField` entry (1105) | 2,955 | 62,064 | 35,465 |
| JIT | `Leave` at IL_002d (754) | 4,485 | 53,820 | 0 |
| JIT | `ValidateArray` entry (1057) | 3,162 | 50,597 | 28,461 |

M2's static comparison identified the interpreter's stack traffic. The executed M2 `ExecuteResolved` instructions are 61% direct stack accesses, and its entry alone accounts for 22.9% of all profiled interpreter instructions. `ExecuteResolved` and `Invoke` account for 83.0% together. On JIT, field and array validation account for 54.0% of profiled work. The profiler therefore points to prologue and value handling for the interpreter and repeated validation for JIT.

Recounting the M2 baseline over the full ELF symbol gives 4,965 instructions and 2,039 stack accesses. The M2 text parser skipped some no-operand lines and their successors. All static counts below use complete symbol ranges and include every delay slot.

To reproduce the counting workflow, build with the fifteen runtime classes and `-Optimize -Profile`. Run the cube with 600 frames on each engine and copy the two `aot-profile.csv` files to `jit.csv` and `interpreter.csv` beside `aot.json`, `mixed-objdump.txt`, and `sizes.txt`. Run `python runtime/mips-cs/aot/summarize-profile.py <capture-directory> jit` or pass `interpreter`. The pre-optimization captures and summaries for this report are in `artifacts/mips-cs/aot-m3a/profile/`.

## Optimization steps

1. **Elide dead zero initialization.** Search for a reachable read or address-taking operation before the first full store. The code generator emits the initial zero only if such a path exists. This removes 40 instructions from the `ExecuteResolved` body, including 32 direct stack accesses.
2. **Keep value pairs in registers.** Cache both `Value` words where possible, including in arguments, locals and evaluation slots. A wide evaluation slot can keep its first two words in registers and its tail in memory. Address-taken locals and arguments retain memory homes. The emitter materializes cached words at ABI calls that take the address of a by-value copy.
3. **Reuse checked element addresses.** Reuse a checked `staticArray[stableArgument]` address only when every incoming path has cached the same address. Calls and opaque stores kill availability. The pass removes 13 repeated checks, including two of three `Heap.HandleTable[handle]` lookups in `ValidateField`. The compiler re-verifies the rewritten IL.
4. **Use cheaper leaf frames.** Functions with no returning calls can use unused incoming argument registers as caller-saved homes. The PSP's terminal failure helpers unwind to `main`, so they do not force an RA save. A leaf with no remaining frame storage returns directly without creating a frame. General cross-call liveness remains future work.

Register placement, zero initialization and prologue selection lower verified IL without changing its instructions. The compiler verifies the output of the existing inliner and constant folder and verifies it again after address reuse.

| All-AOT step, cumulative | Strict v3 | JIT p50 µs | Interpreter p50 µs | `ExecuteResolved` instructions | Stack loads/stores | Direct calls |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| M2 starting point | 26/26 | 9,529 | 166,260 | 4,965 | 2,039 | 234 |
| Elide dead zero initialization, first run | 24/26 | 9,378 | 155,394 | 4,925 | 2,007 | 234 |
| Same initialization EBOOT, exact repeat | 26/26 | 9,378 | 155,394 | 4,925 | 2,007 | 234 |
| Register pairs | 26/26 | 9,147 | 121,762 | 4,067 | 760 | 234 |
| Checked element address reuse | 26/26 | 8,542 | 121,757 | 4,067 | 760 | 234 |
| Leaf frames and caller-saved homes | 26/26 | **8,384** | **119,625** | 4,067 | 760 | 234 |

P50 uses the floor percentile over frames 2–600. The first initialization run had +6 guest instructions on seven JIT and two interpreter cube frames. The JIT instruction stream matched except verified address immediates. The same EBOOT passed strict on repeat with the fixtures still fresh. The cause of the first discrepancy remains unconfirmed. Subsequent builds carrying the pass each passed the full gate.

The best all-AOT build improves on M2 by 12.0% on JIT and 28.1% on the interpreter. It is still 1.78× all-C JIT time and 2.98× all-C interpreter time. The all-C `ExecuteResolved` has 1,304 instructions, 140 direct stack accesses and 33 direct calls. All-AOT still has 3.12× the instructions and 7.09× the calls in that symbol. The leaf-frame build's JIT dump matched all 152 methods and 122,635 words apart from 11,163 verified address words. The final profiler also passed a two-frame smoke test and produced one measured frame with 3,265 linked blocks.

## Per-class gate

I tried adding only `Heap` to the ten load-time classes with `-Optimize`. It had JIT p50 **4,728 µs** (+0.28%) and interpreter p50 **43,690 µs** (+8.83%), versus all-C at 4,715 and 40,144 µs. It passed strict v3 at 26/26. The mixed GCC `ExecuteResolved` had 1,362 native instructions, 136 stack accesses and 31 direct calls. JIT p99 also rose from 8,200 to 23,292 µs. The candidate misses the interpreter gate. No hot class is proposed for the default, and the remaining classes were not tested individually.

## Restoration and next estimate

The all-C EBOOT was rebuilt through the normal Ubuntu-24.04 path. Both 600-frame cube runs and all 24 fixture and engine combinations passed, and strict v3 matched **26/26**. P50 returned to 4,715 µs JIT and 40,144 µs interpreter. The installed EBOOT is byte-identical to the starting build, with SHA-256 `181B4A466365A3291B8B59DE9690F2638323801FF6C05128AAFA82BEC7A317F0`.

The final compiler builds with zero warnings and errors and `--verify-all` reports 183/183. Per-stage EBOOTs, cube logs, disassembly and strict results are under `artifacts/mips-cs/aot-m3a/`. No tracked files outside `runtime/mips-cs/aot/` changed.

The last pass gained less than 2% on either engine, so I stopped the template experiments after the per-class check. The measured gap remains too large to forecast parity from more local tweaks. A broader value-based IR looks like a plausible route, with a first perf milestone on `ExecuteResolved` and `Invoke`, which together dominate the interpreter profile. It needs real cross-call liveness, scalarization of address-taken aggregates when proven safe, costed inlining, and fewer checks and copies across block boundaries. JIT also needs cheaper validation and callback paths. The next prototype should be measured in both engines before relying on whole-runtime parity.

| Remaining work | Estimate |
| --- | --- |
| Value-based IR and measured hot-path prototype | 2–4 engineer-weeks |
| Cross-call allocation, validation and callback optimization, hot-class rollout | 3–6 engineer-weeks |
| Remaining C glue, PSP hardware and packaging validation | 2–4 engineer-weeks |

Revised estimate **7–14 engineer-weeks**, with the upper end tied to how much of the gap the IR prototype can remove. This is an implementation range. Parity remains unproven.
