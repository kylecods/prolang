# Native ProLang Examples (`prolangc`)

Every example below is compiled and verified directly with the **self-hosted native compiler (`prolangc`)** — zero `.NET`, zero CRT, zero Stage-0 dependency.

```powershell
# Build a single-file example
artifacts\prolangc\prolangc-native.exe build examples\01-syntax-types\01_syntax_types.prl --target x86_64 -o out.exe
.\out.exe

# Build a package example (with prolang.json)
artifacts\prolangc\prolangc-native.exe build examples\32-packages\app -o pkg_demo.exe
.\pkg_demo.exe

# Build & launch the native WebAssembly + WebGL widget showcase with its ProLang web server
pwsh -NoProfile -File examples/46-web-widget-showcase/start.ps1
# Or build the ProLang server directly (rebuilds showcase.wasm, serves :8080, opens browser)
artifacts\prolangc\prolangc-native.exe build examples\46-web-widget-showcase\server.prl -o showcase_server.exe
.\showcase_server.exe

# Run the entire native verification suite (including all examples below)
pwsh -NoProfile -File compiler/verify.ps1
```

## Example Catalog by Language Feature

| # | Example | Features Demonstrated |
| --- | --- | --- |
| 01 | [01-syntax-types/01_syntax_types.prl](01-syntax-types/01_syntax_types.prl) | `let`, type inference, sized integers (`int8`..`uint64`), `f32`/`f64`, `bool`, `char`, `string`, `enum`, `global`, raw `"""` strings |
| 02 | [02-operators/02_operators.prl](02-operators/02_operators.prl) | Arithmetic, `%`, `+=`/`-=`, bitwise `&`/`\|`/`^`/`<<`/`>>`, comparisons, short-circuit `&&`/`\|\|`/`!`, `as` casts, float division |
| 03 | [03-control-flow/03_control_flow.prl](03-control-flow/03_control_flow.prl) | `if` / `elif` / `else`, `while`, inclusive `for (let i = a to b)`, `break`, `continue`, early `return` |
| 04 | [04-functions/04_functions.prl](04-functions/04_functions.prl) | Free functions, recursion, value `struct` returns (`sret`), mutable slice returns, first-class `func(...) : R` |
| 06 | [06-structs/structs.prl](06-structs/structs.prl) | Value `struct` (`imp` methods, copy semantics, `@[packed]`) vs. heap reference `class` (linked lists, shared mutation, `null`) |
| 07 | [07-strings/strings.prl](07-strings/strings.prl) | Managed UTF-8 strings (`.length()`, `.charAt()`, `.charCode()`, `.substring()`, `.indexOf()`), `string_from_chars`, `StringBuilder`, raw strings |
| 08 | [08-ring-buffer/ring-buffer.prl](08-ring-buffer/ring-buffer.prl) | Circular ring buffer with `class`, `mut [int]`, `slice_alloc<int>`, and `imp` methods |
| 09 | [09-json-parser/json-parser.prl](09-json-parser/json-parser.prl) | Strict RFC 8259 JSON parsing (`std/json`), arena tree traversal, file loading (`json-file-utils.prl`), assertions (`json-parser-tests.prl`) |
| 10 | [10-lox/lox.prl](10-lox/lox.prl) | Mini Lox-style lexer, parser, and interpreter using `List<T>` and `HashMap<string, int>` |
| 11 | [11-std/dynarray_demo.prl](11-std/dynarray_demo.prl) | Native standard library tour: `collections/list`, `text/builder`, `path`, `semver` |
| 12 | [12-snake/snake.prl](12-snake/snake.prl) | Interactive terminal Snake game (`console`, `class`, `mut [int]`, `enum`, `global`) |
| 14 | [14-chip-8/chip-8.prl](14-chip-8/chip-8.prl) | Complete CHIP-8 emulator (`--self-test` headless verification + interactive console mode + ROM loader) |
| 19 | [19-args/args-demo.prl](19-args/args-demo.prl) | Native CLI argument parsing via `main(args: [string])` (flags, options, subcommands) |
| 22 | [22-attributes/attributes.prl](22-attributes/attributes.prl) | Built-in attributes (`@[packed]`, `@[attribute_usage]`) + custom `attribute` schemas + compile-time folded & dynamic `has_attr` / `attr_count` / `attr_get*` queries (plus [generic_attributes.prl](22-attributes/generic_attributes.prl)) |
| 23 | [23-arrays-and-slices/arrays_and_slices.prl](23-arrays-and-slices/arrays_and_slices.prl) | Fixed arrays `[T; N]` (including constant-expression lengths `[int; 2 * 2]`), repeat `[0; 4]`, read-only `[T]` & mutable `mut [T]` slices, sub-slicing `[1..3]`, `[..]` |
| 24 | [24-generics-and-hashing/generics_and_hashing.prl](24-generics-and-hashing/generics_and_hashing.prl) | 1- and 2-parameter generics (`StackNode<T>`, `KeySlot<K, V>`, `imp<K, V>`, `first<T>`), structural `prolang_hash` / `prolang_equals`, custom `HashMap` keys |
| 25 | [25-ffi-pointers-allegrex/ffi_pointers_allegrex.prl](25-ffi-pointers-allegrex/ffi_pointers_allegrex.prl) | `@[extern]` Win32 FFI (`GetCurrentProcessId`), `@[psp_import]`, raw pointers (`*T`, `*mut T`, `&mut`, `p.*`, `*p`, arithmetic, casts), all 14 Allegrex intrinsics |
| 26 | [26-collections/collections_demo.prl](26-collections/collections_demo.prl) | `List<T>`, `Stack<T>`, `Deque<T>`, `HashMap<K, V>`, `HashSet<T>`, `ByteBuffer`, `slice_reverse` |
| 27 | [27-mips-disasm/mips_disasm_demo.prl](27-mips-disasm/mips_disasm_demo.prl) | Pure-ProLang MIPS32r1 + PSP Allegrex + COP1 FPU encoder, disassembler, and validator (`std/mips`) |
| 28 | [28-self-hosted-mips-compiler/self_hosted_mips_demo.prl](28-self-hosted-mips-compiler/self_hosted_mips_demo.prl) | Embedding `compiler/main.prl` to compile ProLang → MIPS/Allegrex ELF32 and run it in the built-in MIPS VM |
| 29 | [29-floats-and-callbacks/floats_and_callbacks.prl](29-floats-and-callbacks/floats_and_callbacks.prl) | Deterministic `f32`/`f64`, `f32_bits`/`f32_from_bits`/`f64_bits`/`f64_from_bits`, function values in structs, and live Win32 `EnumWindows` callback |
| 30 | [30-async-await/async_await.prl](30-async-await/async_await.prl) | `async func`, `await`, `Task<T>`, `async func main()`, `spawn`, `yield_now`, `task_ready`, `task_is_ready`, GC survival across `await`, and `std/async` |
| 31 | [31-memory-gc-and-regions/memory_gc_regions.prl](31-memory-gc-and-regions/memory_gc_regions.prl) | Conservative mark-and-sweep `gc_collect()`, atomic vs. traced slices, and opt-in `region_begin()` / `region_end()` arenas |
| 32 | [32-packages/app/main.prl](32-packages/app/main.prl) | Multi-package workspace (`prolang.json`), SemVer dependency `mathkit ^1.0.0`, native DLL binding, `prolangc deps` & `prolangc build` |
| 33 | [33-native-gui/main.prl](33-native-gui/main.prl) | Desktop GUI with widgets ProLang draws itself (`std/gui` `gui::Form`, docking layout, buttons, labels), a loop driven by the form (`Form.run`), and the same program without a screen (`--platform headless`) |
| 34 | [34-tcp-sockets/tcp_sockets.prl](34-tcp-sockets/tcp_sockets.prl) | `net::tcp_listen`, `accept`, `net::tcp_connect`, one task per connection, partial reads, read timeouts, errors as results (`std/net`) |
| 35 | [35-http-server/http_server.prl](35-http-server/http_server.prl) | HTTP/1.1 server (`std/http` `http::Server`): routes, async handlers, query values, JSON and text replies (`--self-test` serves itself a few requests) |
| 36 | [36-xml-reader/xml_reader.prl](36-xml-reader/xml_reader.prl) | Reading XML without a tree (`std/xml` `xml::Reader`): children, attributes, text, namespaces, errors with positions |
| 37 | [37-xml-writer/xml_writer.prl](37-xml-writer/xml_writer.prl) | Writing XML into a `ByteBuffer` (`std/xml` `xml::Writer`): escaping, namespaces and their prefixes, names in values, one check for errors at the end |
| 38 | [38-soap-server/soap_server.prl](38-soap-server/soap_server.prl) | SOAP 1.1 and 1.2 server (`std/soap` `soap::Service`): operations, header blocks, faults with a code and a detail, one-way requests, a WSDL at `?wsdl` (`--self-test` serves itself a few requests) |
| 39 | [39-http-streaming/http_streaming.prl](39-http-streaming/http_streaming.prl) | HTTP bodies in pieces (`route_stream`, `http::Request.read`, `http::Response.send`): uploads and replies of any size, server-sent events, refusing a request by its header (`--self-test` serves itself a few requests) |
| 40 | [40-http-files/http_files.prl](40-http-files/http_files.prl) | A store of files over HTTP (`std/os/file` `os::FileStream`, `os::file_move`): uploads and downloads of any size straight to and from the disk, replacing a file while others download it (`--self-test` serves itself a few requests) |
| 41 | [41-json/json.prl](41-json/json.prl) | Classes as JSON (`std/json/convert`): `json::text`, `json::read<T>`, errors with the way to the member, `@[json::Name]`, `@[json::Required]`, `@[json::Ignore]`, `json::read_into`, types with their own JSON, `json::Reader` and `json::Writer` |
| 42 | [42-web-api/web_api.prl](42-web-api/web_api.prl) | REST API and web::App (`std/web` `web::App`, `web::Group`, `web::Context`, `web::Html`): typed JSON routes (`get`, `post_json`, `put_json`, `delete`), `{id:int}` params, RFC 9457 Problem Details errors, bearer-auth & security middleware, CORS, HTML rendering, an OpenAPI description, logging, entity tags and compression (`--self-test` exercises all routes over loopback) |
| 43 | [43-web-workers/web_workers.prl](43-web-workers/web_workers.prl) | A web server in several processes on one port (`run_workers`), which replaces those that crash, with a folder of static files (`--self-test` runs two workers and asks them a few times) |
| 44 | [44-switch-and-namespaces/main.prl](44-switch-and-namespaces/main.prl) | Pattern matching with `switch` as a statement and a value (ranges, alternatives, struct and class patterns, guards, types), `namespace` for files and blocks, `using` |
| 45 | [45-logging-and-time/logging_and_time.prl](45-logging-and-time/logging_and_time.prl) | Dates and lengths of time (`std/time` `time::DateTime`, `time::Duration`), measuring with `time::Stopwatch`, timers (`time::every`, `time::after`, `time::Timer`), and logging (`std/log`): levels, fields, named loggers, JSON lines in a file, a function as an output |
| 46 | [46-web-widget-showcase/main.prl](46-web-widget-showcase/main.prl) | Interactive browser widget component showcase compiled natively to WebAssembly + WebGL (`--target wasm`, `web/prolang-web.js`, [index.html](46-web-widget-showcase/index.html)) and served by its own native ProLang `web::App` server ([server.prl](46-web-widget-showcase/server.prl) + [start.ps1](46-web-widget-showcase/start.ps1)): all 13 `std/gui` widget kinds, scrollable editor tabs, custom GPU canvas chart, and live switching across all 6 themes (also runs natively on Windows and `--platform headless --self-test`) |
| 47 | [47-fullstack-web-app/prolang.json](47-fullstack-web-app/prolang.json) | Full-stack ProLang web framework showcase (`"type": "web"`): shared models ([shared/models.prl](47-fullstack-web-app/shared/models.prl)), native `web::App->site()` API + zero-reflection HTML templates ([server/main.prl](47-fullstack-web-app/server/main.prl)), and WebGL WASM client calling live `/api/tasks` CRUD endpoints via `web/client` ([client/main.prl](47-fullstack-web-app/client/main.prl)) — built and served with `prolangc build` / `prolangc run` |
| 48 | [48-markdown/markdown_demo.prl](48-markdown/markdown_demo.prl) | Pure-ProLang CommonMark + GFM Markdown parser & XSS-safe HTML renderer (`std/markdown`): frontmatter metadata, deduplicated heading slug TOC, GFM tables/task lists/strikethrough/autolinks, reference links, and fenced code blocks |
| 49 | [49-profiler-jank-demo/main.prl](49-profiler-jank-demo/main.prl) | Interactive GUI jank & GC profiler demo (`std/profile` + automatic `gui::Form` frame tracking): smooth 60 FPS animation, on-demand CPU jank spikes, GC churn, 5-frame jank bursts, nested spans, and live visualization in the ProLang IDE (`Ctrl+Alt+F5`), plus `--self-test` |

> **Legacy Stage-0 Examples:** Historical `.NET`, WinForms, `GLHelper`, and Stage-0 `--emit-psp` examples have been moved to [legacy-stage0/](legacy-stage0/README.md).
