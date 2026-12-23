# The ProLang standard library

Modules that ship beside the compiler and are imported by name, from anywhere:

```prolang
import "util"
import "ui/shape"
import "ui/theme"
```

An extensionless import is resolved against the `std/` directory next to the compiler executable,
not against the importing file. That is what makes these a library rather than files to copy: a
program in any directory gets the same modules, and there are no `../../` paths to keep correct.
A path with an extension — `import "tools.prl"` — still resolves relative to the importing file,
so an application's own modules and the library's never collide.

| Module | |
|---|---|
| `util` | integer helpers the ~25-function builtin library does not have: `util_abs`, `util_clamp`, `util_floor_div`, `util_pad_left`, `util_parse_int` |
| `char` | ASCII helpers for the `char` type: `char_is_digit`, `char_digit_value`, `char_is_alpha`, `char_to_upper`, `char_is_whitespace`, and friends |
| `intstack` | an explicit stack of ints, for algorithms that cannot recurse |
| `text` | umbrella module for `text/builder`, `text/reader` and `text/utf8` |
| `text/builder` | growable `StringBuilder` class: `append`, `append_char`, `append_int`, `append_line`, `append_repeat`, `truncate`, `to_string` — O(n) string assembly where repeated `+` is O(n²) |
| `text/reader` | sequential `TextReader` class over a string or a file: `peek`, `read`, `read_line` (`\n`, `\r\n` or `\r`), `read_chars`, `read_to_end`, `skip_whitespace`, `line_number` |
| `text/utf8` | code points in and out of a string's UTF-8 bytes: `utf8_decode`, `utf8_step`, `utf8_count`, `utf8_offset`, `utf8_is_valid`, `utf8_encode`, `utf8_append`, `utf8_sanitize` — strict (no overlong forms, no surrogates), byte offsets throughout |
| `json` | strict RFC 8259 parser: `json_parse` returns a `JsonDoc`, a node tree walked with `kind`, `text`, `member`, `at`, `first`/`next`, with the line and column of every node and of the first error; `json_quote` writes a string literal |
| `json/convert` | **native x86-64 only.** Whole classes to JSON and back, with code the compiler writes from their fields: `json_text`, `json_write`, `json_read<T>`, `json_read_bytes<T>`, `json_read_into`, `JsonResult<T>`, `JsonRaw`; `@[JsonName]`, `@[JsonRequired]`, `@[JsonIgnore]`; a type's own `to_json` and `from_json`; see [docs/architecture/json.md](../docs/architecture/json.md) |
| `json/reader` | **native x86-64 only.** JSON piece by piece without a tree: `JsonReader` (`begin_object`, `next_member`, `name_is`, `begin_list`, `next_item`, `read_text`, `read_int`, `read_float`, `skip_value`, …), strict, errors with path, line and column |
| `json/writer` | **native x86-64 only.** `JsonWriter` into a `ByteBuffer`: `begin_object`, `name`, `write_text`, `write_int`, `write_float`, … |
| `text/float` | **native x86-64 only.** The shortest text that gives the same `f64` or `f32` again (`float_text`, `float_put`), and the nearest number for a text (`float_parse`, `float_value`) |
| `text/digits` | **native x86-64 only.** Decimal digits written straight into a buffer: `digits_count`, `digits_put` |
| `text/base64` | **native x86-64 only.** Bytes as base64 text and back (RFC 4648, strict): `base64_text`, `base64_append`, `base64_read` |
| `path` | file paths as text: `path_normalize`, `path_join`, `path_dir_of`, `path_file_name`, `path_extension`, `path_is_absolute`, `path_is_within` — both separators in, `/` out |
| `semver` | semantic versions: `semver_parse`, `semver_compare`, and constraints (`^1.2.0`, `~1.2.0`, `>=1.0.0 <2.0.0`, `*`) with `semver_satisfies` and `semver_constraint_error` |
| `pkg/manifest` | reads and validates a package's `prolang.json`: `pkg_manifest_load`, `pkg_manifest_parse`, `PkgManifest`, `PkgDep` |
| `pkg/graph` | resolves a package and everything it depends on: `pkg_graph_resolve`, `PkgGraph` — missing packages, name and version mismatches, cycles, conflicting native libraries |
| `runtime/gc` | **native x86-64 only.** The allocator, conservative garbage collector and scoped regions every `prolangc` executable is built with (`__prl_alloc`, `__prl_region_begin`, …); loaded automatically, importable to call directly |
| `runtime/arena` | **native x86-64 only.** The memory of one request: `__prl_arena_begin`, `__prl_arena_end` take back at once what was allocated in between, unless something else has got hold of it; what `http/server` does around each request. See `docs/architecture/memory.md` |
| `runtime/arena_check` | **native x86-64 only.** Looks through all memory for whatever still refers to a request's before that is taken back, for tests: `arena_check_on`, `arena_check_misses` |
| `runtime/string` | **native x86-64 only.** The string runtime behind `==`, `+`, `substring`, `indexOf`, `prolang_hash` and `string(x)` (`__prl_str_eq`, `__prl_str_concat`, `__prl_str_hash`, …); loaded automatically, importable to call directly |
| `runtime/async` | **native x86-64 only.** The wake-driven task scheduler behind `async` / `await` (`__prl_async_wake`, `__prl_async_suspend`, `__prl_async_set_idle`, …); loaded automatically into programs that use async, importable to make something new awaitable |
| `async` | **native x86-64 only.** Waiting in tasks: `sleep_async`, `AsyncEvent` (`set`, `reset`, `wait`), `async_join_sum`, `async_all_int` |
| `os/aio` | **native x86-64 only.** Timers (`AioTimer`), overlapped operations on an I/O completion port (`AioOp`), system calls made on another thread (`AioOp.run`), waiting for processes and events (`AioOp.watch`) and a monotonic clock (`aio_now_us`): what `async`, `net/tcp` and `os/file` wait with |
| `os/file` | **native x86-64 only.** Files for async tasks: `FileStream` (`read`, `write`, `position`, `size`, `set_size`, `close`) reads and writes files of any size in pieces, opened with `file_open`, `file_create`, `file_create_new`, `file_update` or `file_append`; `file_move` replaces a file in one step, also while others read it, and `file_remove` deletes one. Failure is a result, and `code` its Win32 error code |
| `net/winsock` | **native x86-64 only.** Winsock 2 externs, constants and error codes (`ws2_*`) |
| `net/addr` | **native x86-64 only.** IPv4 and IPv6 addresses (`NetAddr`, `net_addr_parse`), blocking name lookup (`net_resolve`), error texts (`net_error_text`) |
| `net/tcp` | **native x86-64 only.** Awaitable TCP: `tcp_listen`, `TcpListener.accept`, `tcp_connect`, `TcpStream` (`read`, `write`, `write_both`, `write_parts`, `finish_writing`, `close`, `close_gently`), timeouts, errors as results; see `docs/architecture/networking.md` |
| `net/workers` | **native x86-64 only.** A server in several processes that accept on one port: `WorkerGroup` (`run`, `stop`, `on_end`) starts the program again for each and replaces those that crash; `workers_index`, `workers_listener`, `workers_ready`, `workers_stopped` are for the workers |
| `net/share` | **native x86-64 only.** How processes that accept on one socket share its connections evenly (`NetShare`) |
| `http/transfer` | **native x86-64 only.** Bodies on a connection, for `http/server`: `HttpBody`, `HttpChunks` (the chunked coding), `HttpOutput`, `HttpBudget` |
| `http/message` | **native x86-64 only.** `HttpRequest` (`read`, `read_all`, `limit_body`), `HttpResponse` (`send`, `flush`), `HttpHeaders`, percent-decoding, values with parameters (`http_parameter`), status texts |
| `http/parse` | **native x86-64 only.** Strict RFC 9112 request parsing without I/O: `http_find_head_end`, `http_parse_head` |
| `http/server` | **native x86-64 only.** HTTP/1.1 server with async handlers: `HttpServer` (`route`, `route_stream`, `listen`, `run`, `stop`), keep-alive, pipelining, chunked bodies, requests and replies in pieces, `100-continue`, size and time limits |
| `http/workers` | **native x86-64 only.** `HttpServer.run_workers`: the server in as many processes as there are processors |
| `http/conditional` | **native x86-64 only.** Conditional and partial requests without I/O: `http_precondition` (ETag, `If-None-Match`, `If-Match`, dates), `http_range`, `http_date_of`, `http_date_read` |
| `xml/chars` | **native x86-64 only.** What the two below share: character classes, names (`xml_is_name`), the namespace of `xml:` (`xml_XML_URI`), strings as bytes without a copy (`xml_bytes`) and back (`xml_string`), text of unknown origin made writable (`xml_clean`) |
| `xml/reader` | **native x86-64 only.** Namespace-aware XML pull parser over bytes without a tree: `XmlReader` (`next`, `next_child`, `read_text`, `skip`, `is`, `attr`, `namespace_of`), errors with line and column, no document type declarations, limits on nesting and attributes |
| `xml/writer` | **native x86-64 only.** Namespace-aware XML writer into a `ByteBuffer`: `XmlWriter` (`declaration`, `declare`, `start`, `attr`, `text`, `end`, `element`, `qualified`, `finish`), escaping, prefixes declared as needed, one error check at the end |
| `soap/message` | **native x86-64 only.** `SoapRequest` (`body`, `header`) and `SoapResponse` (`body`, `header`, `fault`, `fault_as`, `detail`), the same for SOAP 1.1 and 1.2 |
| `soap/envelope` | **native x86-64 only.** Reads and checks SOAP envelopes without I/O: `soap_read` |
| `soap/wsdl` | **native x86-64 only.** WSDL 1.1 without I/O: `WsdlDescription` (`type`, `element`, `text_element`, `operation`, `one_way`, `document`) makes a document/literal description for SOAP 1.1 and 1.2; `wsdl_read` checks one written by hand |
| `soap/service` | **native x86-64 only.** SOAP 1.1 and 1.2 over HTTP with async operations: `SoapService` (`on`, `on_action`, `understand`, `describe`, `use_wsdl`, `answer`), dispatch, `mustUnderstand`, faults and their status codes, the WSDL at `?wsdl`; see `docs/architecture/networking.md` |
| `web/app` | **native x86-64 only.** REST API and web application framework (`WebApp`, `WebGroup`): typed sync/async routes (`get`, `post`, `post_json`, `put_json`, `patch_json`, `delete`, `stream`), route groups, middleware, CORS, static files, compression, entity tags, OpenAPI, several processes (`run_workers`), and zero-Task synchronous dispatch; see [docs/architecture/web.md](../docs/architecture/web.md) |
| `web/router` | **native x86-64 only.** Zero-allocation segment-tree HTTP router (`WebRouter`, `WebMatch`): static paths, named and constrained parameters (`{id:int}`, `{id:uint}`, `{id:int64}`, `{flag:bool}`, `{slug:alpha}`), catch-alls (`{*path}`), `HEAD` -> `GET` fallback, and `405 Allow` |
| `web/context` | **native x86-64 only.** `WebContext` (`param`, `param_int`, `query`, `query_int`, `header`, `set_header`, `cookie`, `set_cookie`, `bearer_token`, `read_json`, `expect_json`, `read_form`, `json`, `created`, `no_content`, `check_version`, `html_writer`, `file`) and RFC 9457 `application/problem+json` error helpers (`problem`, `bad_request`, `unauthorized`, `not_found`, …) |
| `web/middleware` | **native x86-64 only.** Middleware pipeline (`WebNext`, `WebMiddleware`), `WebCors` (`web_apply_cors`), `web_security_headers`, and `web_access_log` |
| `web/static` | **native x86-64 only.** Async static file serving (`WebStaticMount`, `web_send_file`, `web_mime_type`, `web_safe_subpath`) over `std/os/file`, with ETag, 304, ranges and compression, streaming files larger than 64 KB in chunks |
| `web/html` | **native x86-64 only.** XSS-safe HTML escaping (`web_html_escape`, `web_html_append`) and `WebHtml`, a zero-copy HTML builder over a `ByteBuffer` |
| `web/encoding` | **native x86-64 only.** `WebCompression` for `WebApp.use_compression`: gzip for replies and files where it helps, large ones on another thread, files kept compressed; entity tags for replies (`WebApp.use_etags`) |
| `web/openapi` | **native x86-64 only.** An OpenAPI 3.1 description of an application, made from its routes and the types of their handlers: `WebApp.use_openapi`, `WebRoute` (`summary`, `query<T>`, `replies`, …), `WebOpenApi`, `web_schema<T>` |
| `compress/gzip` | **native x86-64 only.** `gzip_bytes`, `gunzip_bytes` with a limit, `crc32_of` |
| `compress/deflate` | **native x86-64 only.** The compressor behind it: `Deflater`, which allocates nothing while it works, `deflate_FAST` and `deflate_SMALL` |
| `compress/inflate` | **native x86-64 only.** The decompressor (`Inflater`): the data or an error, whatever the bytes are |
| `os/win32` | **native x86-64 only.** `kernel32`/`user32`/`gdi32` externs and constants, C-string helpers, and little-endian structure buffer readers/writers (`win32_*`) |
| `os/clipboard` | **native x86-64 only.** Windows `CF_UNICODETEXT` clipboard read/write helpers (`clipboard_get_text`, `clipboard_set_text`) |
| `os/fs` | **native x86-64 only.** Wide-string Win32 directory listing, path existence, directory creation, current working directory, executable path helpers, and calls that report failure instead of ending the process: `os_fs_write_file`, `os_fs_create_new_file` and `os_fs_create_new_dir` (Win32 error code, `os_fs_error_text`). All of them block the thread; async programs have `os/file` (`os_fs_*`, `OsDirEntry`) |
| `os/process` | **native x86-64 only.** Exact Windows `CommandLineToArgvW` quoting, the blocking deadlock-free stdout/stderr runner (`os_proc_run`, `OsProcessResult`), and the non-blocking `OsChildProcess` (`os_proc_start`, `poll` with a 64 KB per-pipe budget per call, Job Object process-tree `kill`, and `os_proc_start_with` for extra creation flags) |
| `gfx/gl11` | **native x86-64 only.** Integer/pointer-only OpenGL 1.1 and WGL bindings exported by `opengl32.dll` (`gl11_*`) |
| `gfx/f32` | pure-integer IEEE-754 single-precision bit-pattern encoder (`f32_from_ratio`, `f32_from_int`) with round-to-nearest-even |
| `gfx/window` | **native x86-64 only.** Native Win32 + OpenGL 1.1 window and event stream, keyboard focus changes included (`GfxWindow`, `GfxEvent`, `GfxEventKind`, `gfx_scale`) |
| `gfx/font` | **native x86-64 only.** GDI-rasterised font metrics and glyph bitmaps (`GfxFont`) |
| `gfx/vector` | **native x86-64 only** (uses `f32`). Pure-ProLang anti-aliased vector rasteriser (`gfx_vec_*`): absolute M/L/C/Z path flattening (`tools/lucide` converts other SVG commands), stroke and non-zero fill coverage masks, rounded-corner and soft-shadow masks |
| `gfx/canvas` | **native x86-64 only.** Batched 2D GPU canvas on OpenGL 1.1 (`GfxCanvas`: `clear`, `fill_rect`, `stroke_rect`, `draw_text`, nested clips, `read_pixel`, cached coverage masks, anti-aliased `fill_round_rect`/`stroke_round_rect`, alpha fills, `draw_shadow`, hairlines) |
| `gui/theme` | **native x86-64 only.** `GuiTheme` surface tiers (chrome, panel, editor, elevated), translucent state/selection colours, radii, DPI-scaled metrics, debugger marks (`breakpoint`, `exec_*`), and UI (Segoe UI) / code (Cascadia Code, Cascadia Mono, Consolas) fonts; 6 built-in themes: Catppuccin Mocha, Light, Nord, Monokai, Gruvbox, Tokyo Night |
| `gui/lucide` | Generated by `tools/lucide/generate.ps1`: pinned Lucide icon outlines (`GuiIcon`, `gui_lucide_path`, `gui_lucide_version`); ISC licence in `gui/LUCIDE-LICENSE.txt` |
| `gui/icons` | **native x86-64 only.** Anti-aliased Lucide icons rasterised once per (icon, size) and tinted from the canvas mask cache (`gui_draw_icon`, `gui_icon_for_file`), the vector ProLang logo, and 32-bit BGRA Win32 `HICON`s (`gui_create_logo_hicon`, `gui_set_window_icons`, `gui_window_icon_size`) |
| `gui/widget` | **native x86-64 only.** `GuiWidget`, `GuiKind`, `GuiDock`, `GuiEvent`, WinForms-style docking layout (with `gap` between docked siblings, and `shrink` children that give up width down to `min_w` so later siblings keep theirs), `gui_button_pad_x` button padding, per-widget/tab/list-item/tree-node `GuiIcon`s, dimmed labels and tree nodes (`dim`), a clickable mark column for `CODE` (`gutter_marks`, `GuiEventKind.GUTTER`) with a current line (`exec_line`, `GuiExecKind`), and scrollbar thumb geometry |
| `gui/paint` | **native x86-64 only.** Built-in widget rendering (`PANEL`, `LABEL`, `BUTTON`, `CHECKBOX`, `SCROLLBAR`, `LISTBOX`, `SPLITTER`, `CODE`, `TEXTBOX`, `TABS`, `TREE`) over `GfxCanvas` |
| `gui/menu` | **native x86-64 only.** Reusable menu bar model with labels that can change (`set_label`), mouse/keyboard routing (Alt, F10 unless the application registered it as a shortcut, mnemonics, one submenu level), title highlight state (`title_state`: only the open title while a menu is open), popup painting (`GuiMenuBar`), and context menus opened at a point with the same look and keys, flipped or shifted to stay inside the window (`add_context_menu`, `GuiForm.show_context_menu`) |
| `gui/input` | **native x86-64 only.** Per-event and per-widget input routing for `GuiForm` (menus first, tooltips, code hover dwell, Ctrl links, right click / Menu key / Shift+F10 on a `TREE` as `GuiEventKind.CONTEXT`) |
| `gui/treeedit` | **native x86-64 only.** Inline edit row in a `TREE` for naming something new: `gui_tree_begin_edit`, `gui_tree_edit_error` (message at the box), `gui_tree_end_edit`; reports `SUBMIT`, `CHANGE` and `EDIT_CANCEL` |
| `gui/codeview` | **native x86-64 only.** Syntax-highlighted `CODE` editor widget, its breakpoint column and current line, and proportional `TEXTBOX` widget over `std/edit` |
| `gui/form` | **native x86-64 only.** `GuiForm` window/canvas host, O(1) id map, shortcuts, focus/capture, idle-blocking `update()`, custom-paint iterator, menu bar, tooltips, and the code hover card |
| `edit/buffer` | pure-ProLang UTF-8 line buffer (`EditBuffer`, `EditPos`, `EditLineEnding`) with CRLF/LF preservation and tab-stop cell layout |
| `edit/history` | pure-ProLang undo/redo history (`EditHistory`) with single-character typing coalescing and saved-state tracking |
| `edit/marks` | pure-ProLang line marks (`EditMark`) that move with the text they are on, through edits, undo and redo |
| `edit/syntax` | pure-ProLang incremental ProLang syntax tokenizer (`EditSyntax`) with multi-line block comments and `"""` raw strings; `EditSyntax->for_lang` colours assembly and IR listings instead |
| `edit/editor` | pure-ProLang editor controller (`EditEditor`) with caret, selection, indentation, comments, search, line `marks`, a `revision` that goes up with every change of the text, and single-line mode |
| `lsp/protocol` | pure-ProLang LSP data types, `file:///` URI conversion, and `Content-Length` JSON-RPC framing (`lsp_uri_*`, `lsp_rpc_*`) |
| `lsp/index` | pure-ProLang workspace and per-file ProLang symbol, scope, doc comment, import, occurrence, and live diagnostic analyzer (`LspWorkspace`, `LspDocIndex`) |
| `lsp/service` | pure-ProLang language intelligence (`lsp_document_symbols`, `lsp_hover`, `lsp_definition`, `lsp_references`, `lsp_complete`, `lsp_signature_help`, `lsp_format_document`) |
| `collections` | umbrella module for generic collections (`List<T>`, `Stack<T>`, `Deque<T>`, `HashMap<K, V>`, `HashSet<T>`, `ByteBuffer`, `slice_*` helpers) |
| `collections/slice` | generic slice helpers (`slice_copy`, `slice_fill`, `slice_reverse`, `slice_equal`, `slice_index_of`, `slice_contains`, `slice_clone`) |
| `collections/list` | growable generic `List<T>` class backed by `mut [T]` |
| `collections/stack` | growable generic LIFO `Stack<T>` class |
| `collections/deque` | power-of-two ring-buffer `Deque<T>` class |
| `collections/hashmap` | open-addressing `HashMap<K, V>` using `prolang_hash` / `prolang_equals` |
| `collections/hashset` | open-addressing `HashSet<T>` using `prolang_hash` / `prolang_equals` |
| `collections/bytebuf` | growable little-endian `ByteBuffer` for binary encoding/decoding |
| `mips` | umbrella module for the pure-ProLang MIPS32r1 + PSP Allegrex + COP1 encoder, disassembler, and validator |
| `mips/inst` | `MipsInst`, `MipsOpKind`, `MipsFormat`, ABI register names, and hex formatting helpers |
| `mips/enc` | bit-exact MIPS32r1, PSP Allegrex (`ext`/`ins`/`rotr`/`seb`/`seh`/`wsbh`/`wsbw`/`bitrev`/`min`/`max`/`clz`/`clo`/`madd`/`msub`), and COP1 FPU encoder |
| `mips/disasm` | two-layer MIPS/Allegrex disassembler (`mips_decode`, `mips_format_inst`, `mips_format_line`, `mips_disasm_bytes`, `mips_validate_stream`) |
| `x64` | umbrella module for the pure-ProLang x86-64 encoder, disassembler, and validator |
| `x64/inst` | `X64Reg`, `X64Cc`, `X64OpKind`, `X64Inst`, Intel register & hex formatters |
| `x64/enc` | byte-exact x86-64 machine-code encoder (REX, ModR/M, SIB, RIP-relative, IAT calls) |
| `x64/disasm` | variable-length x86-64 decoder, Intel-syntax formatter, and stream validator |
| `debug/engine` | **native x86-64 only.** Source-level debugger for programs built with `prolangc build --debug`: `DbgSession` with `start`, a bounded non-blocking `poll`, breakpoints by file and line, `step_into`/`step_over`/`step_out`, `pause`, `stop`, and stops at crashes, failed checks and failed asserts; see `docs/architecture/debugger.md` |
| `debug/machine` | **native x86-64 only.** The part of `DbgSession` below the source: `step_inst_*` and `step_ir_*`, breakpoints at addresses, `pc_rva`, `registers` (`DbgRegisters`), and the live IR registers (`ir_values`) |
| `debug/listing` | IR and assembly listings of an executable built with `prolangc build --listing`, with source lines, labels and names (`dbg_listing_load`, `DbgListing`); one function per `advance` |
| `debug/inspect` | **native x86-64 only.** A stopped program's parameters, locals and globals as text (`DbgValue`), expanded one level per request with checked reads (`DbgInspector`) |
| `debug/stack` | **native x86-64 only.** Call stack of a stopped thread (`dbg_walk_stack`, `DbgFrame`), unwinding out of system libraries |
| `debug/target` | **native x86-64 only.** The debugged process: memory reads that hide breakpoints, code patches, thread registers, modules (`DbgTarget`, `DbgContext`) |
| `debug/info` | reads and searches the `.prldbg` file `--debug` and `--listing` write (`dbg_info_load`, `dbg_info_parse`, `DbgInfo`) |
| `debug/win32` | **native x86-64 only.** Win32 debug API externs, constants and structure offsets (`dbg_os_*`) |
| `dynarray` | legacy growable array on `array<T>` (superseded by `collections/list`) |
| `testing` | the test harness: a `TestRun` tally threaded through checks, failed by the `assert` builtin |
| `winforms` | the Windows Forms shim, a C# assembly rather than prolang |
| `gl` | OpenGL 3D graphics bindings and native windowing via `GLHelper` |
| `opengl` | alias for `gl` |

## `ui/` — a toolkit for drawing interfaces

Everything under `ui/` except `ui/chrome` is pure prolang: it computes colours, sizes and pixels
and has no idea a window exists. That is why it is testable at all, and it is what makes
`tests/std/run_tests.prl` runnable under `dotnet test` on a machine with no Windows Desktop
runtime pack.

| Module | |
|---|---|
| `ui/color` | ARGB packing, unpacking, luma, hex formatting |
| `ui/document` | a pixel buffer: flat row-major ARGB plus its size, with scaling and alpha-weighted downsampling |
| `ui/raster` | pixel-exact primitives — Bresenham lines, rectangles, midpoint ellipses — that record every pixel they touch so a preview can be rewound |
| `ui/shape` | smooth primitives — discs, rings, arcs, round-capped strokes, convex polygons, rounded rectangles — by distance test rather than scan conversion, so overlapping shapes compose exactly |
| `ui/fill` | scanline flood fill with an explicit stack |
| `ui/view` | zoom and pan arithmetic for a canvas, in integers |
| `ui/history` | undo and redo, as a ring of whole-image snapshots in one flat buffer |
| `ui/palette` | the DawnBringer-16 palette and its swatch strip, with hit testing |
| `ui/theme` | four themes, as a colour per *role* rather than a struct of colours |
| `ui/icons` | 21 icons described as geometry on a 48-unit square, rasterised at any size |
| `ui/layout` | every size in an interface as a function of the display's scaling factor and the room available |
| `ui/chrome` | **talks to Windows Forms.** Blitting, canvas views, icon bitmaps, flat buttons, toolbars, program icons |

### The widget toolkit

A second, higher-level way to build an interface: describe a tree of widgets and let it lay itself
out, rather than placing controls at pixel positions. It is additive — `ui/chrome` and the pixel
editor built on it are unchanged — and it is framework-independent, so the same widget code runs on
Windows Forms and on the PSP.

| Module | |
|---|---|
| `ui/widget` | the node arena and the open/close builder: `Ui->col`, `Ui->row`, `Ui->box`, `Ui->text`, `Ui->button`, `Ui->spacer`, `Ui->image`, `Ui->scene`, `Ui->end` |
| `ui/box` | layout — measure bottom-up, place top-down, divide leftover space between `flex:` children |
| `ui/hit` | hover, press and click, tracked across frames by a widget's id |
| `ui/draw` | flattens a laid-out tree into a display list: a flat `array<int>` of drawing commands |
| `ui/font` | character-width tables, so the layout pass can measure text without asking a window |
| `ui/fps` | a frame-rate counter, averaged over a window, with the worst frame of each window |
| `ui/host_winforms` | **imports `winforms`.** Opens a window and submits each frame in one interop call |
| `ui/host_gl` | **imports `gl`.** Hardware-accelerated OpenGL host for desktop UI widgets |
| `ui/host_psp` | **imports `psp`.** Executes the same display list through the GU, with a D-pad cursor |

```prolang
import "ui/host_winforms"

let host: Host = hostw_open("Counter", 480, 300)
let fonts: FontSet = hostw_font("Segoe UI", 10)
let ui: Ui = Ui->new(256)

while (hostw_running(host)) {
    hostw_begin(host, ui)

    ui->col(pad: 16, gap: 8)
        ui->text("Count: " + count[0])
        ui->button("Increment", action: 1, bg: 4473924, fg: 0 - 1, pad: 8)
    ui->end()

    if (hostw_present(host, ui, fonts) == 1) { count[0] = count[0] + 1 }
}
```

`examples/17-widgets/` is the worked example, and
[`docs/architecture/ui-toolkit.md`](../docs/architecture/ui-toolkit.md) explains the design — why
the tree is an arena of ints, why the builder opens and closes rather than nesting, and what a
backend has to implement.

### The line at `ui/chrome` and `ui/host_winforms`

Importing either pulls in `winforms`, which makes a program need the Windows Desktop runtime pack.
A test suite must not import them, or the suite stops being runnable under `dotnet test` — the
whole import graph compiles into one assembly, so a single reference is enough.

That is why the toolkit is split where it is: `ui/widget`, `ui/box`, `ui/hit`, `ui/draw` and
`ui/font` are pure prolang and carry the whole of `tests/std/run_tests.prl`'s coverage of the
toolkit, while the two host modules have none — each of their functions hands an already-computed
result to a backend and does no arithmetic of its own.

That constraint is why the split is drawn where it is rather than somewhere more convenient, and
why `ui/chrome` is the one module with no tests. Each of its functions hands an already-computed
result to the shim and does no arithmetic of its own, so there is nothing in it a test would catch
that a glance would not.

### Program icons

A Windows icon is not one image but several, so the system can pick the right one for each place it
appears — 16 pixels in a title bar, 32 in Alt-Tab, 256 on the desktop. Handing it one image and
letting it rescale is exactly what produces the blurry application icons that give away a program
nobody finished.

That is a problem for image files and not for this library: everything under `ui/` is described in
units, so drawing the same artwork at six resolutions costs six calls.

```prolang
let sizes: array<int> = chrome_icon_sizes()
let bitmaps: array<int> = array_new(sizes.length())

let i: int = 0
while (i < sizes.length()) {
    let oversized: Document = Document->new(sizes[i] * 4, sizes[i] * 4, 0)
    my_icon_draw(oversized)                                    // your artwork, any ui/shape calls
    bitmaps[i] = chrome_bitmap_downsampled(oversized, sizes[i], 4)
    i = i + 1
}

chrome_save_icon("bin/app.ico", bitmaps)                       // for prolang --icon=...
chrome_window_icon(form, bitmaps)                              // for the running window
chrome_free_bitmaps(bitmaps)
```

The two are different things and both are worth setting. `chrome_save_icon` writes the file that
`prolang --icon=` embeds into the executable, which is what Explorer and the Start Menu read;
`chrome_window_icon` sets what the title bar, taskbar button and Alt-Tab show while the program
runs. The second can follow a theme change, which the first — fixed at build time — cannot.

`chrome_window_icon_sizes()` is the shorter list for the second case: a window never shows an icon
above 48 pixels, and drawing a 256-pixel one at start-up costs more than all the others together.

### Two rasterisers, on purpose

`ui/raster` and `ui/shape` overlap and neither replaces the other.

`ui/raster` draws into an image a user is editing. It is one-pixel-exact and reproducible — the
same endpoints always paint the same pixels, including when a line is dragged back and forth — and
it records the flat index of every pixel it writes, so a shape tool can undo its preview by
restoring exactly those.

`ui/shape` draws interfaces. It has none of that and wants the opposite: smooth edges at whatever
size the display happens to be. It writes only solid pixels; smoothness comes from drawing several
times oversized and averaging down through `Document->downsample_into`, which is why `ui/icons` looks
right at 100%, 150% and 200% from one description.

## Writing an application against it

```prolang
import "io"
import "ui/shape"
import "ui/document"
import "ui/color"

func main()
{
    let canvas: Document = Document->new(32, 32, 0)
    shape_disc(canvas, 16, 16, 10, color_rgb(255, 0, 0))

    print("painted " + (canvas->pixel_count() - canvas->count_colour(0)) + " pixels")
}
```

```powershell
prolang app.prl --target=console --apphost -o bin/app.dll
./bin/app.exe
```

`examples/16-pixel-editor/` is the worked example. After the library was extracted it keeps four
files — `tools.prl`, `render.prl`, `app.prl`, `main.prl` — and everything else it needs comes from
here.

## The one flat namespace

ProLang has a single global namespace across every imported file, so every function and struct in a
program must have a unique name. The per-module prefix is not a style choice: `doc_`, `raster_`,
`shape_`, `theme_`, `icon_`, `layout_`, `chrome_` are what keep the library from colliding with the
application using it.

It also matters more than it looks. An unqualified call that matches nothing falls back to
searching the loaded .NET assemblies, so a name clash or a typo can bind to an arbitrary BCL method
instead of reporting that the function does not exist.

## Adding a module

1. Put it under `std/` (or `std/ui/`) with a prefix nothing else uses.
2. Import library modules by name, applications' modules never.
3. Add tests to `tests/std/`, import them from `tests/std/run_tests.prl`, and classify both files
   in `src/ProLang.Tests/Infrastructure/TestCorpus.cs` — the corpus integrity test fails the whole
   suite otherwise. Files under `std/` itself are not scanned.
4. If it touches Windows Forms it belongs in `ui/chrome` or `ui/host_winforms`, or the test suite
   stops being runnable.
