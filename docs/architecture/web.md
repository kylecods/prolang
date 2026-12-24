# Web Framework (`std/web`)

How ProLang builds REST APIs and web applications on top of `std/http`, `std/json`, and `std/os/file`, how compile-time handler specialization eliminates boilerplate and reflection, and how it measures against ASP.NET Core 11. Windows x86-64 only. See [examples/42-web-api](../../examples/42-web-api/web_api.prl) for a complete runnable application, and [examples/43-web-workers](../../examples/43-web-workers/web_workers.prl) for one in several processes.

```prolang
import "json/convert"
import "web/app"

class Ping { status: string; }
class CreateUser { @[json::Required] name: string; @[json::Required] email: string; }
class User { id: int; name: string; email: string; }

func ping(ctx: web::Context) : Ping { return Ping { status: "ok" } }
func get_user(ctx: web::Context) : User { ... }
func create_user(ctx: web::Context, body: CreateUser) : User { ... }

async func main()
{
    let app: web::App = web::App->new()
    app->use_logging()
    app->use_cors(web::Cors->permissive())
    app->use_before(web::security_headers)
    app->get("/ping", ping)
    app->get("/users/{id:int}", get_user)
    app->post_json("/users", create_user)
    app->static_files("/static", "./wwwroot")
    await app->run("127.0.0.1", 8080)
}
```

## Modules

| Module | Part |
| --- | --- |
| [`web/router`](../../std/web/router.prl) | Pure segment-tree router without I/O: static paths, `{name}`, typed constraints (`:int`, `:uint`, `:int64`, `:bool`, `:alpha`), catch-alls (`{*path}`), priority & backtracking, `HEAD` -> `GET` fallback, and `405 Allow` |
| [`web/html`](../../std/web/html.prl) | XSS-safe HTML escaping (`web::html_escape`, `web::html_append`) and `web::Html`, a zero-copy builder writing straight into a `ByteBuffer` |
| [`web/static`](../../std/web/static.prl) | MIME detection, strict path sanitization (blocking `..`, encoded traversal, backslashes, NUL, Windows device names), files with a leading dot left out, async `os::FileStream` serving (buffered `<= 64 KB`, streamed in 64 KB chunks above), `ETag`, `Last-Modified`, 304, 412, and byte ranges |
| [`web/context`](../../std/web/context.prl) | `web::Context` (route/query/header/cookie/bearer/form/JSON binding, inline parameter spans for up to 8 params, direct `ByteBuffer` JSON writing, `web::Html` writer, RFC 9457 `application/problem+json` errors) |
| [`web/middleware`](../../std/web/middleware.prl) | `web::Next` async around-middleware, zero-Task synchronous `use_before` pre-middleware, `web::Cors`, `web::security_headers`, `web::access_log` for the requests of a single group |
| [`web/app`](../../std/web/app.prl) | `web::App`, `web::Group`, compile-time handler adapters, sync fast-path dispatch, in-memory `handle()` for socket-free unit tests |
| [`web/logging`](../../std/web/logging.prl) | what an application writes to the log about itself and each request (`web::Logging`) |
| [`web/encoding`](../../std/web/encoding.prl) | gzip for replies and files (`web::Compression`), entity tags for replies |
| [`web/openapi`](../../std/web/openapi.prl) | an OpenAPI 3.1 description made from the routes and the types of their handlers (`web::Route`, `web::OpenApi`, `web::schema<T>`) |
| [`web/template`](../../std/web/template.prl) | Zero-reflection HTML templates (`web::TemplateEngine`, `ctx->render`) binding any `class`/`struct` via `fields<T>()`, with auto-escaping `{{ }}`, raw `{{{ }}}`, `{% if %}`/`{% elif %}`/`{% else %}`, `{% for %}`, `{% include %}`, and `{% extends %}`/`{% block %}` |
| [`web/site`](../../std/web/site.prl) | Automatic web bundle discovery (`prolang-web.json`), responsive HTML5 + WebGL shell generation (`web::wasm_shell_html`), `web::App->site()`, `app->wasm_app()`, and `app->serve_site()` |
| [`web/client`](../../std/web/client.web.prl) | Platform-versioned browser HTTP/JSON `fetch` client (`web::fetch`, `web::fetch_get`, `web::fetch_post_json`, `web::decode_json`) bridged through `web/prolang-web.js`, with mockable Windows/headless parity for tests |
| [`compress/gzip`](../../std/compress/gzip.prl) | the compressor and decompressor themselves; no I/O |

## Zero-Reflection Handler Inference

`web::App` and `web::Group` route registration methods (`get`, `post`, `put`, `patch`, `delete`, `post_json`, `put_json`, `patch_json`, `stream`, `map`, `map_json`) are generic over the handler's return type `R` (and request body type `B` for `*_json`). The compiler infers `B` and `R` from the function pointer and specializes a tiny static adapter:

- `func(web::Context)` and `func(web::Context) : R` register as **synchronous** handlers.
- `async func(web::Context)` and `async func(web::Context) : Task<R>` register as **async** handlers.
- Returning a value writes `text/plain; charset=utf-8` for `string`, `404 application/problem+json` for a `null` class (when the handler hasn't already settled the reply), and `application/json; charset=utf-8` directly into `res.body` for any other JSON-serializable type.
- `post_json` / `put_json` / `patch_json` enforce a JSON `Content-Type` (`415` Problem Details otherwise), decode `B` directly from `req.body` bytes (`400` Problem Details with field path, line, and column on invalid JSON or missing `@[json::Required]`), and invoke the handler.
- `stream` starts before the request body is received so large uploads/downloads and SSE use constant memory (`ctx.req->limit_body`, `ctx.req->read`, `ctx->send`).

## Logging

```prolang
let logging: web::Logging = app->use_logging()
logging.slow_ms = 500
logging->ignore("/health")->ignore("/static/*")
```

```text
2026-12-23 14:03:40.123 INFO  [web] listening on http://127.0.0.1:8080
2026-12-23 14:03:41.318 INFO  [web] GET /users/42 status=200 ms=0.184
2026-12-23 14:03:44.870 WARN  [web] GET /report status=200 ms=731.052
2026-12-23 14:03:52.006 ERROR [web] POST /orders status=503 ms=12.771
2026-12-23 14:03:53.419 INFO  [web] refused a request status=400 ms=0.031
```

`app->use_logging()`, called before `run`, has the application say where it listens or why it cannot, when it
stops, and what became of each request. It uses the logger `web` of [`std/log`](time-and-logging.md#logging), so the program decides
where that goes: the console without further ado, or a file, as text or JSON, with `log::add_output`. The
`web::Logging` it returns changes what is written:

| Field | |
| --- | --- |
| `logger` | the logger, `log::named("web")` at first. One with fields of its own, `log::named("web")->with("site", "eu")`, has them in every record |
| `slow_ms` | requests that take at least this long are warnings. 0, as at first, is for none |
| `with_query` | adds what follows the `?`. Off, for there may be passwords and keys in it |
| `with_client` | adds the client's address as `client`; behind a proxy that is the proxy's. Off, for it is personal data in many countries |
| `ignore(path)` | leaves out requests for a path, or for all below it with `/*` at the end, unless they fail with a status from 500 on |

- A status from 500 on is an `ERROR`. One from 400 to 499 is not, for the server did what it should.
  `log::named("web")->set_level(log::Level.WARN)` leaves only what is slow or has failed.
- `ms` counts from the end of the request's header until the reply was complete: in memory, or sent when a
  handler sends it in pieces. `aborted=true` says that the client did not get all of it.
- Requests the server refuses before they reach the application are there too, without a method and a path. That is
  why this is not a middleware: `http::Server.on_reply` is told of every reply, whoever made it.
- With `run_workers` each record of a request has the `worker` it was made by, and the first process writes when one of
  them fails. All of them can write to the same file.
- Requests given to `app->handle` in a test are not logged, as there is no server.

`web::access_log` is a middleware that does this for one group: `group->use(web::access_log)`. As it goes on after the
handler, its routes do not take the fast path below. On the computer described below, with 16 requests in flight on
one connection, the client in the same process and the log in a file, a request took 10.8 µs without a log, 16.3 µs with
`use_logging` and 49.1 µs with `access_log` (medians of five rounds of 32,000).

## Not sending what the client has

A file from `static_files` has an `ETag` and a `Last-Modified`, and a request that knows either gets a 304.
By default it also says `Cache-Control: no-cache`, with which clients keep it but ask each time, so a new
version is seen at once. For files whose name changes with their content, set
`web::StaticMount.cache_control` to `public, max-age=31536000, immutable`. A `Range` gets a 206, which is how
players skip and downloads resume; several ranges in one request get the whole file.

Replies of handlers have two ways:

```prolang
app->use_etags()        // for every GET: a tag made from the reply, 304 when the client has the same

func get_doc(ctx: web::Context) : Doc
{
    // Without making the reply first
    if (!ctx->check_version(string(doc.revision))) { return null }
    return doc
}

func put_doc(ctx: web::Context, change: Doc)
{
    // 412 when the client's If-Match names another version: somebody else was faster
    if (!ctx->check_version(string(doc.revision))) { return }
    ...
}
```

`use_etags` saves sending, not work: the handler has run by the time there is something to compare.

## Compression

`app->use_compression()` compresses with gzip what gets smaller by it (text, JSON, XML, SVG, scripts, fonts
without compression of their own) for clients that ask for it, from 1 KB to 8 MB; the fields of the
`web::Compression` it returns change that. It leaves alone what is sent in pieces, what has a `Content-Encoding`, and
`Cache-Control: no-transform`. Up to 64 KB is compressed on the spot and more on another thread, so that
nobody has to wait for it. Files are compressed once, with more effort, and kept until they change or 64 MB
are full. The tag of a compressed reply is a weak one, since its bytes are others.

Do not compress replies that hold a secret next to something the client has a say in. Over TLS their size
tells a listener whether the two are alike (BREACH).

## OpenAPI

```prolang
app->get("/users/{id:int}", get_user)->summary("One user")
app->post_json("/users", create_user)->summary("Adds a user")->succeeds_with(201)
app->get("/users", list_users)->query<int>("limit", "How many at most")
app->use_openapi("/openapi.json", "Users", "1.0")
```

The parameters come from the pattern, and the compiler makes the schemas of bodies and replies from the
fields of the types, by the rules of `json/convert`: `@[json::Name]`, `@[json::Ignore]`, `@[json::Required]`, null for objects
that may be missing. A type with JSON of its own describes it with `json_schema`. What only a person knows
is added to the `web::Route` that each registration returns: `summary`, `describe`, `tag`, `named`, `query<T>`,
`needs_query<T>`, `replies`, `replies_with<T>`, `needs_bearer`, `hide`. None of it changes what the
route does. Routes for any method (`any`) are left out, for which the format has no word. `api->json()` gives the text without a
server, for a file in the repository or a test.

## Several processes

`app->run_workers("0.0.0.0", 8080, 0)` in place of `run` serves with as many processes as there are processors.
They share nothing but the port; see [networking.md](networking.md#several-processes) for what that means
for a program, and how crashes and stopping work.

## Performance Design

- **Zero-Task synchronous fast path:** `http::Server` exposes an optional per-instance `raw_sync_handler` / `raw_handler` hook (so multiple `web::App` instances run concurrently without global state). When a matched route and its middleware are synchronous and the fixed-length body (if any) has already arrived with the headers (`http::Request.try_take_ready`), the entire request executes synchronously with zero `Task` heap-frame allocations.
- **Zero-allocation routing & inline params:** `web::Router.match_into` matches path bytes directly against the segment tree into a reusable `web::Match`, and `web::Context` stores up to 8 parameter spans inline (`[int; 8]`). `ctx->param_int` parses digits straight out of `req.path` bytes.
- **Pipelined response coalescing & buffer reuse:** `http::serve` coalesces replies in `http::Connection.pending` while additional pipelined requests are already buffered in `conn.input`, flushes before any socket read/async wait/yield, uses synchronous `WSASend` fast paths when Winsock completes immediately, formats status/lengths directly via `text/digits`, and recycles the memory of per-connection buffers. A response gives that memory up once it is sent (`http::Response.detach`), so a task the handler left behind cannot write into the next reply.
- **No garbage from most requests:** what a handler allocates that does not wait for anything is taken back at once when the reply is sent, unless something was kept; see [memory.md](memory.md).

## Measured against ASP.NET Core 11

Two servers with the same endpoints and byte-identical bodies (.NET 11.0.101, `CreateSlimBuilder`, minimal APIs with
source-generated JSON, Release, server GC, warmed up), on a laptop with an Intel i5-10210U (4 cores, 8 logical
processors) under Windows 11. Server and load generator ran on processors of their own: the server on one
logical processor, or on four (two cores), and the generator on two other cores. It kept 32 connections busy with 16
requests in flight on each. Every figure is the median of three rounds in which the four servers took
turns: requests per second, and in brackets the microseconds of processor time one request took. Bold is
ahead by more than 5%.

| Request | Reply | ProLang, 1 processor | ASP.NET Core, 1 processor | ProLang, 4 workers | ASP.NET Core, 4 processors |
| --- | --- | ---: | ---: | ---: | ---: |
| `GET /ping` | 15 B JSON | **75.6k** (11.6) | 59.9k (13.6) | **156.6k** (15.2) | 132.6k (23.6) |
| `GET /users/42` | 81 B JSON | **68.1k** (12.2) | 54.0k (15.5) | **153.6k** (15.8) | 120.2k (25.5) |
| `GET /users?limit=20` | 1,614 B JSON | **31.4k** (26.9) | 29.4k (30.5) | **73.3k** (45.2) | 60.0k (51.2) |
| `POST /users` | JSON in, 79 B JSON out, 201 | **59.2k** (13.7) | 30.0k (27.1) | **129.6k** (26.0) | 86.3k (36.6) |
| `GET /` | 886 B HTML, escaped | **35.2k** (25.3) | 28.2k (31.6) | 72.1k (45.4) | **81.2k** (30.4) |
| `GET /static/app.js` | 4,096 B from disk | 2.7k (353) | **3.2k** (316) | **6.3k** (238) | 6.0k (199) |
| `GET /users?limit=200` | 16,677 B JSON | **5.4k** (193) | 4.9k (181) | **11.2k** (329) | 10.6k (328) |
| the same, gzip | ProLang 1,609 B, .NET 2,458 B | 3.0k (332) | **4.8k** (193) | 6.7k (550) | **10.3k** (343) |

- Small requests are where the framework itself counts, and ProLang needs less for them, most of all for
  JSON that comes in.
- With larger JSON both spend their time on writing it, and with files on opening them, and are close.
- .NET is ahead with gzip, by about a half. Its compressor is vectorized; ours makes the reply a third smaller.
- Four workers did 2.0 to 2.3 times what one did on a quarter of the processors.

Read ratios, not figures. The same server varied by a third from one round to the next. Without
requests in flight at the same time none of this can be seen on this machine: security software takes about a millisecond for each exchange over loopback (see [networking.md](networking.md)).

| | ProLang | ASP.NET Core 11 |
| --- | ---: | ---: |
| Start to first connection accepted (5 runs) | 25–54 ms | 228–313 ms |
| Start to first reply (5 runs) | 28–57 ms | 388–549 ms |
| Memory when idle (working set / private) | 5.1 / 7.3 MB | 46.3 / 20.0 MB |
| Memory after load, one process | 15.2 / 15.7 MB | 91.7 / 65.8 MB |
| To deploy | one 320 KB `.exe` | 101 KB and the ASP.NET Core runtime |

## Full-Stack Web Projects (`"type": "web"`) & Bundling

Setting `"type": "web"` in `prolang.json` enables automatic detection and bundling of client-only WebAssembly apps, server-rendered/API sites, and full-stack apps (shared models + native x86-64 server + WebAssembly WebGL client):

```json
{
  "name": "fullstack-taskboard",
  "version": "0.1.0",
  "type": "web",
  "web": {
    "title": "ProLang Full-Stack Taskboard",
    "client": "client/main.prl",
    "server": "server/main.prl",
    "public": "public",
    "templates": "templates",
    "wasm_mount": "/app",
    "out": "dist",
    "port": 8080
  },
  "dependencies": {
    "std": { "path": "../../std", "version": "^0.5.0" }
  }
}
```

- **`prolangc new <dir> [--template fullstack|wasm|ssr|api]`** scaffolds a ready-to-build project with `"type": "web"` and relative `std` wiring.
- **`prolangc build <pkg>`** automatically detects the mode (`client`, `server`, or `fullstack`), compiles `client` (`--target wasm --platform web`) to `_prolang/<wasm_file>`, copies `web/prolang-web.js`, `public/`, and `templates/`, generates a default `index.html` when needed, emits `prolang-web.json`, and compiles `server` to `dist/<name>.exe`.
- **`prolangc run <pkg>`** builds and launches the server (or compiles a cached static `web::App->site()` dev server for client-only WASM apps) and opens the browser (`--no-open` to stay headless, `--self-test` for automated loopback checks).
- **`prolangc build <file|pkg> --target wasm -o app.wasm`** remains completely unchanged and emits only the raw `.wasm` binary.
- See [examples/47-fullstack-web-app](../../examples/47-fullstack-web-app/prolang.json) for a complete runnable full-stack application.

## Limits

- **One thread per process:** a handler that computes for long stalls the other connections of its process. `run_workers` spreads connections over processes, not requests over threads.
- **No TLS / HTTP/2 / WebSockets:** put a reverse proxy (Caddy, nginx, Envoy) in front for TLS termination and HTTP/2.
- **gzip only:** no Brotli or Zstandard, and requests with a compressed body are not unpacked.
- **Static files are read from disk each time;** only their compressed form is kept in memory.
