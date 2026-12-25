# Profiler & Jank Visualizer (`std/profile` + `ide/profiler`)

ProLang includes a built-in native application profiler, frame jank detector, GC pause tracker, external CPU call-stack sampler, and GPU-accelerated visualizer inside the ProLang IDE.

## Overview

Profiling works in two complementary layers with near-zero overhead when inactive:

1. **In-Process Instrumentation (`std/profile` + automatic `gui::Form` + `runtime/gc` telemetry):**
   - `std/runtime/gc.prl` measures exact microsecond GC pause durations inside `__prl_gc_collect_impl` using `QueryPerformanceCounter` (`__prl_rt_gc_pause_us`, `__prl_rt_gc_last_pause_us`, `__prl_rt_gc_max_pause_us`, `__prl_rt_gc_count`, `__prl_rt_gc_live_bytes`).
   - `std/gui/form.prl` automatically measures every rendered frame's phases — **App / Events (`step_us`)**, **Layout (`layout_us`)**, **Paint / Draw (`paint_us`)**, **Present / VSync (`present_us`)**, and per-frame **GC pause delta (`gc_us`, `gc_count`, `heap_kb`)** — with a single boolean check when profiling is off.
   - Any program can also add nested spans (`profile::begin` / `profile::begin_cat` / `profile::end`), instant markers (`profile::mark`), or manual frames (`profile::begin_frame` / `profile::end_frame`).
   - Setting `PROLANG_PROFILE=<path.prlprof>` auto-activates streaming NDJSON trace emission on Windows x86-64 without modifying application code.
   - Platform-versioned runtime (`runtime.windows.prl`, `runtime.headless.prl`, `runtime.web.prl`) keeps `std/gui` strictly OS-free so `--platform headless` and `--target wasm` continue to work unchanged.

2. **External CPU Call-Stack Sampler (`std/profile/sampler.prl`):**
   - When profiling from the IDE, the target executable is compiled at **full release speed** with `--listing` (producing byte-identical optimized code plus `<exe>.prldbg` symbol tables, without `--debug` traps).
   - `profile::Sampler` discovers the target's base address and loaded DLL unwind tables via `CreateToolhelp32Snapshot` / `Module32FirstW`, then samples the main thread (~125–160 Hz) via `SuspendThread` -> `GetThreadContext` -> `debug::walk_stack` -> `ResumeThread` (`kernel32.dll` only).
   - Timestamps are synchronized to the child's QPC epoch (`"epoch"` in the `.prlprof` meta line), correlating every external CPU sample directly against janky frame intervals.

## Jank Detection & Root-Cause Attribution (`std/profile/trace.prl`)

Each `FrameRecord` is classified against the active FPS budget (`60 FPS = 16.7ms`, `120 FPS = 8.3ms`, `30 FPS = 33.3ms`):

- **`OK`**: `total_us <= budget_us`
- **`JANK`**: `budget_us < total_us <= 2 * budget_us`
- **`SEVERE`**: `total_us > 2 * budget_us`

For every janky frame, `classify_frame` computes `dropped_frames` and attributes the primary `JankCause`:
- **`GC_PAUSE`**: GC pauses accounted for at least one third of frame time (or exceeded all individual UI phases).
- **`LAYOUT`**, **`PAINT`**, **`PRESENT`**, or **`APP_LOGIC`**: The dominant phase accounted for at least 45% of total frame time.
- **`MIXED`**: Multiple phases contributed without a single dominant cause.

`Trace.analyze()` computes exact frame-time percentiles (`p50`, `p90`, `p95`, `p99`, `max`), average FPS, jank percentage, dropped frames, longest consecutive jank streak, GC totals, peak heap, span rollups (`calls`, `avg`, `p95`, `max`, `total`), and CPU hot functions ranked by self/inclusive samples and jank-correlated hits.

## `.prlprof` NDJSON Trace Format

Each line is a self-contained UTF-8 JSON object:

```json
{"k":"meta","app":"profiler-jank-demo.exe","fps":60,"epoch":12345678900}
{"k":"frame","i":0,"t":410,"tot":14200,"step":6100,"lay":800,"pnt":5900,"prs":1400,"gc":0,"gcc":0,"heap":1024}
{"k":"span","n":"simulate_heavy_physics","c":"app","t":21050,"d":31400,"dep":0,"f":1}
{"k":"sample","t":24200,"fn":"simulate_heavy_physics","file":"examples/49-profiler-jank-demo/main.prl","line":48,"st":["simulate_heavy_physics","main"]}
{"k":"mark","t":25000,"n":"gc_spike","m":"gc"}
```

## ProLang IDE Visualizer (`ide/profiler*.prl`)

- **Start Profiling:** Click **Profile** in the toolbar, choose **Debug > Profile**, or press **`Ctrl+Alt+F5`**.
- **Toggle Profiler View:** Choose **View > Profiler** or press **`Ctrl+Shift+P`**, or click any `.prlprof` file in the Explorer.
- **Stop Profiling:** Press **`Shift+F5`** or click **Stop**. All collected frames, spans, and samples are finalized and the worst jank frame is selected automatically.
- **Interactive Visualization (`ide/profiler_view.prl`):**
  - **KPI Summary Strip:** Frame Rate, Jank & Drops (with longest streak), Tail Latency (`p95`/`p99`/`max`), GC Impact & Peak Heap, and CPU Samples & Spans.
  - **Stacked Frame-Time Timeline:** Stacked phase bars (App, Layout, Paint, Present) with purple GC pause caps, `1x` budget and `2x` severe threshold lines, wheel scrolling, hover metrics, `[Jank Only]` filter, clickable `60 / 120 / 30 FPS` budget switcher, and `[Worst Frame]` jump.
  - **Selected Frame Breakdown & Span Waterfall:** Proportional phase bar, root-cause badge, and nested span timeline for the selected frame.
  - **Hot Functions & Slowest Spans / Worst Jank Frames:** Clicking any hot function row navigates directly to `file:line` in the IDE code editor.

See [examples/49-profiler-jank-demo/main.prl](../../examples/49-profiler-jank-demo/main.prl) for an interactive demo.
