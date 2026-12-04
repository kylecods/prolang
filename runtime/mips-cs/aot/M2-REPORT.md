# M2. Load-time AOT and hot-code experiment

The default mixed build compiles all ten load-time classes to Allegrex. `Interpreter`, `Objects`, `Arithmetic`, `Heap`, and `Natives` remain in C by default. The hot experiment compiles those five classes as well and is opt-in.

| Classes added in M2 | Methods | Static fields |
| --- | ---: | ---: |
| Jit | 43 | 14 |
| MipsAssembler | 12 | 19 |
| RegisterCache | 10 | 3 |
| Runtime | 3 | 0 |
| Added in M2 | 68 | 36 |
| Default mixed total, including M1 | 130 | 130 |

## Default mixed build

The host bridge table in [Abi.cs](compiler/Abi.cs) maps C# members to C symbols and specifies any implicit arguments. `Host.CodeReady` maps to `pvm_code_ready` with the current `Metadata_Image` pointer appended as the fifth argument. The IL verifier sees the four C# arguments. The generic native call emitter places all five arguments using the Allegrex ABI. The mixed build exposes the selected host functions in copied headers and keeps one definition of `Interpreter_Steps` when it crosses the boundary.

The first build passed strict v3 at 26/26, but JIT p50 rose to 4,921 µs. After the C body for `Runtime_Fail` moved to AOT, GCC saw an ordinary external call returning an integer and lost the terminal failure edge. Declaring the mixed C prototype `noreturn` preserves the contract of `Host_Fail`, which unwinds to `main`. The change brought JIT p50 down to 4,705 µs. All header and prototype changes happen in generated build copies.

`--verify-all` generated **183/183** method bodies. The final compiler build passed with zero warnings and errors, and the default and optimized assembly outputs were checked for byte equality with their respective tested builds.

### JIT word comparison

[compare-jit-mips.py](compare-jit-mips.py) slices each capture using the PSP log's `METHOD` order and byte counts. Portable's desktop `--jit-golden --words` capture identifies the address loads by their fixed markers. The comparer checks the native helper, counter, and method slot addresses against `psp-nm -an` symbol maps and one PRX base per EBOOT. The dynamically allocated global slots must share a heap base and the same eight-byte slot stride. The two PSP captures must have equal opcodes and registers at each address load and equal words everywhere else, including branches. Desktop branch distances can differ because fake addresses can use a single `lui`.

The default build matched **152 methods, 122,635 words, and 490,540 bytes**. There were **11,151 changed words**, all immediates in address loads. There were 2,684 counter, 8,207 helper, 218 method-slot, and 42 global-slot word changes. Both EBOOTs resolved to PRX base `0x08804000`. The VM globals moved with the heap base. The negative control changed the first prologue word of method 0, and the comparer rejected it as a difference outside an address load.

The input and output evidence is under `artifacts/mips-cs/aot-m2/`. Given those captures, the comparison is reproducible with:

```powershell
$evidence = 'artifacts/mips-cs/aot-m2'
python runtime/mips-cs/aot/compare-jit-mips.py "$evidence/all-c" "$evidence/cold" "$evidence/desktop-words.txt"
```

## Hot-code experiment

The opt-in `--optimize` path re-verifies transformed IL before emitting MIPS. It inlines small static methods in the selected compilation set, with a size and caller-growth cap. The final inliner leaves struct and by-ref parameters and locals out of line to limit temporary copies. It also propagates known integer locals within a basic block, folds wrapping integer operations and comparisons, and removes branches with constant outcomes.

The register allocator assigns up to eight callee-saved registers to frequently used scalar locals and evaluation slots. Address-taken locals, wider values, and aggregates keep frame storage. The final templates read and write register homes directly where possible, including scalar copies, calls, branches, and integer ops. The final build selected 421 inline sites, folded 177 values, and assigned 396 local and 483 evaluation register homes across 183 methods. No constant branches were exposed in the runtime. A separate four-method probe demonstrated two inline sites, three folds, and one constant branch removal.

To reproduce the opt-in build from the repository root:

```powershell
$classes = 'Metadata','TypeSystem','Decoder','Verifier','Planner','Loader',
    'Jit','MipsAssembler','RegisterCache','Runtime',
    'Interpreter','Objects','Arithmetic','Heap','Natives'
./runtime/mips-cs/aot/build-mixed.ps1 -Classes $classes -Optimize
```

### PSP results

Each configuration ran the 600-frame cube on both engines and passed all 12 fixtures on each engine. P50 is the floor percentile of `work_us` for frames 2–600. The instruction counts and heap statistics are the strict v3 log values.

| Build | Strict v3 | JIT p50 | Interpreter p50 | ELF `.text` |
| --- | ---: | ---: | ---: | ---: |
| All-C v3 | 26/26 | 4,715 µs | 40,144 µs | 234,976 bytes |
| Default mixed | 26/26 | 4,705 µs | 38,588 µs | 296,748 bytes |
| Naïve all-AOT control | 26/26 | 10,631 µs | 175,650 µs | 351,592 bytes |
| Initial optimized all-AOT trial | 26/26 | 11,148 µs | 189,082 µs | 430,020 bytes |
| Final optimized all-AOT experiment | 26/26 | 9,529 µs | 166,260 µs | 378,172 bytes |

The default mixed build is 0.21% faster on JIT and 3.88% faster on the interpreter, within the 1% no-regression gate on both engines. Its `psp-size` text column is 310,980 bytes versus 249,152 all-C. The default AOT object defines all 130 functions and 130 fields. The experimental object defines all 183 functions and 185 fields.

The final experiment is 2.02× the all-C JIT time and 4.14× the all-C interpreter time. It improved on naïve AOT by 10.37% on JIT and 5.35% on the interpreter. The first inliner increased stack traffic by cloning bodies with aggregate copies. Restricting those sites and emitting direct register operands improved both timings and reduced the optimized ELF’s `.text` size by 51,848 bytes. Both experimental variants' JIT words passed the same 152-method comparison. The final one had 11,163 changed address words, including 8,219 helper words. The naïve control had the same breakdown.

### Where the time goes

The emitted `Interpreter_ExecuteResolved` symbol shows the cost of the template approach. The figures below count static instructions in each ELF symbol. They include the code in all switch arms and do not measure the frequency of each arm.

| `Interpreter_ExecuteResolved` | All-C GCC | Default mixed GCC | Naïve AOT | Initial optimizer | Final optimizer |
| --- | ---: | ---: | ---: | ---: | ---: |
| Native instructions | 1,301 | 1,287 | 4,172 | 4,930 | 4,466 |
| Native stack loads and stores | 140 | 116 | 1,829 | 2,244 | 1,922 |
| Direct calls | 33 | 30 | 227 | 230 | 234 |

The final arithmetic dispatcher reduced its stack loads and stores from 201 to 47 relative to naïve AOT. The collector fell from 323 to 189. `Interpreter_ExecuteResolved` still holds many of its `Value` and plan operands in frame slots and performs repeated copies, checks, and calls. The JIT guest stream has exact non-address word parity, so its added runtime cost is in the native support paths. For example, the AOT `Interpreter_Enter` JIT callback target uses 118 static stack loads and stores compared with three in the GCC version. A dynamic native profile is still needed to apportion the cost among handlers, callbacks, and GC.

## Desktop and restoration

The Release `ProLang.Mips` build passed with zero warnings and errors. `test.ps1` passed 54 self-checks, all nine cases on each desktop engine, and the portable runtime checks. `golden.ps1 -Check -SkipBuild` passed 27/27 items.

The all-C EBOOT was rebuilt with the Ubuntu-24.04 SDK and retested. It passed both 600-frame cube runs, all 24 fixture/engine combinations, and strict v3 at **26/26**. Its SHA-256 is `181B4A466365A3291B8B59DE9690F2638323801FF6C05128AAFA82BEC7A317F0`, identical to the starting EBOOT. The restored JIT dump also matches the starting all-C dump byte-for-byte. Artifacts are in `artifacts/mips-cs/aot-m2/`, with the final compiler outputs in `artifacts/mips-cs/aot-m2-build/` and `artifacts/mips-cs/aot-m2-hot/`.

## Remaining work and estimate

The hot experiment ran within a 25-minute box. It establishes that the backend can emit all portable runtime bodies and that conservative scalar optimizations can improve the result. The measured hot gap makes compiler architecture and calling overhead the main remaining performance work.

| Work | Estimate |
| --- | --- |
| Hot-path performance | 3–6 engineer-weeks for block-level value/liveness analysis, aggregate scalarization, temporary and bounds-check elimination, costed inlining, cheaper call frames, and profiled rollout by class |
| C platform glue replacement | 2–4 engineer-weeks for C# PSP bindings and Allegrex adapters for startup, failures, allocation, code publication, callbacks, and the shared graphics and input APIs |
| Integration | 1–2 engineer-weeks for hardware measurements, packaging, and retirement of the C build path |

Total estimate **6–12 engineer-weeks**. The performance range depends on the native profile and how much of the hot gap can be closed before optimizing the platform boundary.

Changed files are `build-mixed.ps1` and `compiler/{Abi,CodeGenerator,Program}.cs`. New files are `compare-jit-mips.py`, `compiler/{Optimizer,RegisterAllocation}.cs`, and this report. All are under `runtime/mips-cs/aot/`.
