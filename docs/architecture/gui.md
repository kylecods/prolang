# The native UI: widgets, drawing and platforms

`std/gui` draws its widgets itself, the way GPUI or Flutter do: a button is rectangles, a coverage mask and glyphs, not a control of the operating system. This page is about how that is kept apart from the system underneath, so that the same widgets run on Windows, without a screen, and later in a browser. The code is in [`std/gui`](../../std/gui/form.prl) and [`std/gfx`](../../std/gfx/canvas.prl); [examples/33-native-gui](../../examples/33-native-gui/main.prl) is a small program.

[ui-toolkit.md](ui-toolkit.md) describes the older `std/ui` of the frozen Stage-0 compiler, which has nothing to do with this.

## Layers

| Layer | Modules | Knows the platform |
| --- | --- | --- |
| Widgets, layout, input, themes, menus | `gui/*`, `edit/*` | no |
| Batches, clips, atlas, glyph and icon cache, text | `gfx/canvas`, `gfx/font`, `gfx/vector` | no |
| Events, keys, cursors, pictures in memory | `gfx/event`, `gfx/image` | no |
| Window, clock and clipboard, typeface, drawing | `gfx/window`, `gfx/platform`, `gfx/typeface`, `gfx/device` | one version for each |

Nothing in `std/gui` may import `os/*` or a version of a module by its full name. `tests/gui` and `tests/gfx` run on two platforms in `compiler/verify.ps1`, so a slip does not go unnoticed: without a screen there is no `user32.dll`.

## Versions of a module

`prolangc build --platform <name>` says what a program is for. When `window.windows.prl` is beside `window.prl`, `import "gfx/window"` means the first in a program for `windows` and the second in every other one. A module with a version for each platform it is made for needs no plain file, and importing it on any other platform is an error that says so. This works the same in the standard library, in packages and for files imported by their name.

Without the option the platform follows the target: `windows` for x86-64 PE, `linux` for x86-64 ELF objects, `web` for WebAssembly (`--target wasm`), `mips` and `psp`. Any other name can be given, such as `headless`. The IDE shows the versions for Windows, and in a file that is itself a version, such as `native.headless.prl`, those for the same platform.

All versions of a module declare the same names. That is a convention the compiler checks only by using them: what is missing is an error in the program that needs it.

## What a platform provides

Four files, with the versions for Windows as the reference:

**`gfx/window`**, the class `Window`: `create`, `is_open`, `error`, `client_width`, `client_height`, `dpi`, `is_accelerated`, `renderer`, `make_current`, `present`, `set_title`, `set_cursor`, `capture_mouse`, `release_mouse`, `icon_size`, `set_icons`, `poll` and `close`. `poll` never waits; it translates what has happened into `gfx::Event`s. Keys are `gfx::Key`, whose numbers are those of both the Windows virtual-key codes and the `keyCode` of browsers. `hwnd` exists only on Windows.

**`gfx/platform`**: `now_ms` (a clock that never goes back), `double_click_ms`, `wait_events`, `run_loop`, `loop_end`, `clipboard_text` and `set_clipboard_text`.

**`gfx/typeface`**: the faces for texts and for code (`ui_face`, `code_face`) and the class `Typeface`, one face at one size: the metrics of a line, the `advance` of a character, and `rasterize`, which gives the coverage of one glyph. Measuring texts and caching are above it, in `gfx/font`.

**`gfx/device`**, the class `Device`: it keeps one atlas of coverage (`set_atlas`, `update_atlas`) and draws tinted rectangles cut out of it (`draw`), blended over what is there and within a clip (`set_clip`, `no_clip`); besides that, `begin`, `clear`, `read_pixel` and `max_atlas`. Solid rectangles, texts, icons, round corners and shadows are all made of this one operation. On Windows it is a texture and `glDrawArrays`; WebGL needs a shader of a few lines for the same.

| Platform | Window | Typeface | Device |
| --- | --- | --- | --- |
| `windows` | Win32 | GDI | OpenGL 1.1 |
| `web` | HTML `<canvas>` + DOM events (`web/prolang-web.js`) | Offscreen 2D `<canvas>` alpha rasteriser | WebGL 1.0 shader + `GL_ALPHA` coverage atlas |
| `headless` | a size, a title and a queue of events | built in, five by seven pixels, ASCII only | an array of pixels, whole numbers only |

## The loop

A program that owns its loop calls `form->update()`, which sleeps until there is something to do:

```prolang
while (form->is_open())
{
    form->update()
    ...
}
```

A browser does not allow that: it owns the loop, and a program must return to it. So a form can also call the program:

```prolang
func turn(form: gui::Form, state: uint64)
{
    let app: App = state as App
    while (form->has_event()) { app->handle(form->take_event()) }
    if (form->begin_paint()) { form->end_paint() }
}

form->run(turn, app as uint64)
```

`run` ends when the form is closed, so `turn` closes it on `gui::EventKind.CLOSE`. Where the system owns the loop, `run` returns at once and the turns come later; it is therefore the last thing a program does. Functions have no closures, which is why the state is passed along, as in the other callbacks of the library.

Underneath are three functions that never sleep: `step` handles everything that has happened and blinks the caret when it is time, `idle_ms` says how long there is nothing to do (0 for "go on", a negative number for "until an event"), and `inject` hands the form one event. `update` is `wait_events(idle_ms())` and `step()`.

## Without a screen

`--platform headless` needs no window, font or graphics card. Its windows are pictures in memory, their events are those that the program posts (`Window.post`, `Window.resize`), and time passes only while the program waits, at once. Every run therefore does and draws the same, pixel by pixel.

- Tests of a user interface run anywhere, and can check a double click after exactly 500 ms without waiting for it.
- It shows that nothing in the layers above needs Windows. An executable imports `kernel32.dll` for the runtime and nothing else.

`Canvas.read_pixel` reads the picture; `canvas.device.picture` has all of it.

## In a browser

`prolangc` compiles directly to standalone WebAssembly 1.0 (`.wasm`) via `--target wasm` (`compiler/wasm_backend.prl` and `std/runtime/gc_wasm.prl`), with zero external C compiler (`zig cc`, `clang`, or Emscripten). When `--platform` is omitted, `--target wasm` defaults to `web` and selects the four browser platform modules:

- [`std/gfx/device.web.prl`](../../std/gfx/device.web.prl): WebGL batched quad + `GL_ALPHA` coverage atlas shader, scissor clipping, and `read_pixel`.
- [`std/gfx/window.web.prl`](../../std/gfx/window.web.prl): HTML `<canvas>` window with HiDPI scaling, cursors, pointer capture, and exported `prolang_push_event`.
- [`std/gfx/typeface.web.prl`](../../std/gfx/typeface.web.prl): browser typography metrics and antialiased alpha coverage rasterisation via an offscreen 2D `<canvas>`.
- [`std/gfx/platform.web.prl`](../../std/gfx/platform.web.prl): `performance.now()` clock, paste-backed clipboard, event-driven `run_loop` (`prolang_tick`), and safe-point GC (`__prl_gc_maybe_collect()`) between turns when the WebAssembly stack is empty.

[`web/prolang-web.js`](../../web/prolang-web.js) is the zero-dependency browser host runtime that mounts any `--target wasm --platform web` module onto a `<canvas>`. [examples/46-web-widget-showcase](../../examples/46-web-widget-showcase/main.prl) demonstrates all 13 `std/gui` widget kinds live in a browser, served by its own native ProLang `std/web` server ([server.prl](../../examples/46-web-widget-showcase/server.prl)) that builds `showcase.wasm`, serves `/`, `/showcase.wasm`, and `/web/prolang-web.js`, and opens the browser automatically:

```powershell
pwsh -NoProfile -File examples/46-web-widget-showcase/start.ps1
# Or directly with prolangc:
artifacts\prolangc\prolangc-native.exe build examples\46-web-widget-showcase\server.prl -o showcase_server.exe
.\showcase_server.exe
```

The IDE itself stays desktop-only for file dialogs and the custom title bar, while pure `std/gui` applications run unchanged across Windows, `headless`, and WebGL in the browser. From the IDE, opening a WebAssembly / WebGL project (such as `examples/46-web-widget-showcase`) automatically selects the `WASM` target (toggleable via `Build > Switch Target` or the toolbar button): `F5` builds with `--target wasm --debug --listing` and debugs inside the built-in pure-ProLang WebAssembly 1.0 VM with a live desktop `std/gfx` preview window (`std/wasm/web_host.prl`), `Ctrl+F5` launches the project's `server.prl` for live browser preview, and `View > Assembly` (`Ctrl+Shift+A`) / `View > Binary` (`Ctrl+Shift+B`) inspect the WebAssembly disassembly and binary sections + hex/ASCII dump.
