# Web Framework (`std/web`)

How ProLang builds REST APIs and web applications on top of `std/http`, `std/json`, and `std/os/file`, how compile-time handler specialization eliminates boilerplate and reflection, and how it measures against ASP.NET Core 11. Windows x86-64 only. See [examples/42-web-api](../../examples/42-web-api/web_api.prl) for a complete runnable application.

```prolang
import "json/convert"
import "web/app"

class Ping { status: string; }
class CreateUser { @[JsonRequired] name: string; @[JsonRequired] email: string; }
class User { id: int; name: string; email: string; }

func ping(ctx: WebContext) : Ping { return Ping { status: "ok" } }
func get_user(ctx: WebContext) : User { ... }
func create_user(ctx: WebContext, body: CreateUser) : User { ... }

async func main()
{
    let app: WebApp = WebApp->new()
    app->use_cors(WebCors->permissive())
    app->use_before(web_security_headers)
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
| [`web/html`](../../std/web/html.prl) | XSS-safe HTML escaping (`web_html_escape`, `web_html_append`) and `WebHtml`, a zero-copy builder writing straight into a `ByteBuffer` |
| [`web/static`](../../std/web/static.prl) | MIME detection, strict path sanitization (blocking `..`, encoded traversal, backslashes, NUL, Windows device names), and async `FileStream` serving (buffered `<= 64 KB`, streamed in 64 KB chunks above) |
| [`web/context`](../../std/web/context.prl) | `WebContext` (route/query/header/cookie/bearer/form/JSON binding, inline parameter spans for up to 8 params, direct `ByteBuffer` JSON writing, `WebHtml` writer, RFC 9457 `application/problem+json` errors) |
| [`web/middleware`](../../std/web/middleware.prl) | `WebNext` async around-middleware, zero-Task synchronous `use_before` pre-middleware, `WebCors`, `web_security_headers`, `web_access_log` |
| [`web/app`](../../std/web/app.prl) | `WebApp`, `WebGroup`, compile-time handler adapters, sync fast-path dispatch, in-memory `handle()` for socket-free unit tests |

## Zero-Reflection Handler Inference

`WebApp` and `WebGroup` route registration methods (`get`, `post`, `put`, `patch`, `delete`, `post_json`, `put_json`, `patch_json`, `stream`, `map`, `map_json`) are generic over the handler's return type `R` (and request body type `B` for `*_json`). The compiler infers `B` and `R` from the function pointer and specializes a tiny static adapter:

- `func(WebContext)` and `func(WebContext) : R` register as **synchronous** handlers.
- `async func(WebContext)` and `async func(WebContext) : Task<R>` register as **async** handlers.
- Returning a value writes `text/plain; charset=utf-8` for `string`, `404 application/problem+json` for a `null` class (when the handler hasn't already settled the reply), and `application/json; charset=utf-8` directly into `res.body` for any other JSON-serializable type.
- `post_json` / `put_json` / `patch_json` enforce a JSON `Content-Type` (`415` Problem Details otherwise), decode `B` directly from `req.body` bytes (`400` Problem Details with field path, line, and column on invalid JSON or missing `@[JsonRequired]`), and invoke the handler.
- `stream` starts before the request body is received so large uploads/downloads and SSE use constant memory (`ctx.req->limit_body`, `ctx.req->read`, `ctx->send`).

## Performance Design

- **Zero-Task synchronous fast path:** `HttpServer` exposes an optional per-instance `raw_sync_handler` / `raw_handler` hook (so multiple `WebApp` instances run concurrently without global state). When a matched route and its middleware are synchronous and the fixed-length body (if any) has already arrived with the headers (`HttpRequest.try_take_ready`), the entire request executes synchronously with zero `Task` heap-frame allocations.
- **Zero-allocation routing & inline params:** `WebRouter.match_into` matches path bytes directly against the segment tree into a reusable `WebMatch`, and `WebContext` stores up to 8 parameter spans inline (`[int; 8]`). `ctx->param_int` parses digits straight out of `req.path` bytes.
- **Pipelined response coalescing & buffer reuse:** `http_serve` coalesces replies in `HttpConnection.pending` while additional pipelined requests are already buffered in `conn.input`, flushes before any socket read/async wait/yield, uses synchronous `WSASend` fast paths when Winsock completes immediately, formats status/lengths directly via `text/digits`, and recycles per-connection `ByteBuffer`s (guarded by `output.ended` so lingering tasks cannot touch recycled buffers).

## Benchmark vs. ASP.NET Core 11

Measured on Windows 11 (Intel i5-10210U, 4 cores / 8 logical processors) using the same raw-socket HTTP/1.1 keep-alive load generator (`NoDelay = true`, exact HTTP status and response byte-count verification, 0 errors across every run). Both servers implemented the exact same 6 endpoints returning identical response sizes:

- `GET /ping` -> 15 bytes (`{"status":"ok"}`)
- `GET /users/42` -> 114 bytes (parameterized `{id:int}` lookup + JSON class)
- `GET /users?limit=20` -> 2,271 bytes (query param + JSON list of 20 users)
- `POST /users` -> HTTP 201, 119 bytes (JSON body parse + validation + JSON reply + `Location`)
- `GET /` -> 1,354 bytes (HTML-escaped server-rendered user list)
- `GET /static/app.js` -> 4,114 bytes (static JS asset from disk, uncached on both servers)

> **Note on Windows loopback filtering:** As noted in [networking.md](networking.md), security software on this machine inspects unpipelined loopback HTTP exchanges (~1 ms overhead per request for both servers). Pipelined `16c p16` (16 connections × 16 pipelined requests) amortizes the loopback filter and isolates server throughput; unpipelined `16c` shows real-world local round-trip behavior on the same host. ProLang runs on **1 single thread**; ASP.NET Core 11 (`WebApplication.CreateSlimBuilder`, Release) was measured both pinned to 1 core (`DOTNET_PROCESSOR_COUNT=1`) and with all 8 logical cores enabled.

### Throughput (requests/sec, 16 connections)

| Workload | ProLang `std/web` (1 thread, run 1 / run 2) | ASP.NET Core 11 (1 core, Source-Gen) | ASP.NET Core 11 (All cores, Source-Gen) | ASP.NET Core 11 (All cores, Reflection) |
| --- | ---: | ---: | ---: | ---: |
| `GET /ping` (pipelined 16×) | **190.3k / 147.8k** | 72.0k | 92.1k | 89.7k |
| `GET /users/42` (pipelined 16×) | **181.0k / 127.6k** | 41.2k | 73.4k | 59.1k |
| `GET /users?limit=20` (pipelined 16×) | **82.9k / 69.2k** | 18.2k | 36.4k | 30.1k |
| `POST /users` (pipelined 16×) | **125.5k / 95.6k** | 25.5k | 68.0k | 55.7k |
| `GET /` HTML (pipelined 16×) | **69.8k / 77.4k** | 42.2k | **91.1k** | 81.9k |
| `GET /static/app.js` (pipelined 16×) | **6.25k / 6.41k** | 3.95k | 4.44k | 4.16k |
| `GET /ping` (unpipelined) | **4.62k / 3.79k** | 3.26k | 3.29k | 3.38k |
| `GET /users/42` (unpipelined) | **4.99k / 3.41k** | 3.05k | 3.07k | 2.74k |
| `POST /users` (unpipelined) | **4.74k / 3.53k** | 2.93k | 2.80k | 2.68k |
| `GET /static/app.js` (unpipelined) | **1.76k / 1.71k** | 1.36k | 1.35k | 0.95k |

With response-header middleware enabled (`app->use_before` vs `app.Use`): ProLang (1 thread) measured **173.9k** (`/ping`), **92.1k** (`/users/42`), **50.2k** (`/users?limit=20`), **46.7k** (`POST /users`), **64.0k** (`/` HTML), and **4.60k** (`/static/app.js`) vs ASP.NET Core (all cores) at **81.1k**, **43.1k**, **22.2k**, **37.0k**, **59.8k**, and **3.50k** respectively. Back-to-back runs on a laptop vary ~15–25% with thermal/turbo headroom, so compare ratios rather than exact trailing digits.

### Startup, Memory & Binary Size

| Metric | ProLang `std/web` | ASP.NET Core 11 (Source-Gen) |
| --- | ---: | ---: |
| Cold startup to listening (warm binary on disk, 3 runs) | **15.9–16.2 ms** | 136.9–201.3 ms |
| Cold startup to first HTTP 200 OK | **18.7–21.0 ms** | 738.7–822.3 ms |
| Idle Working Set | **4.8 MB** | 45.0 MB |
| Post-load Working Set | **17.1 MB** | 81.1 MB (89.7 MB reflection) |
| Deployment artifact | **221 KB** single `.exe` (zero .NET/CRT) | .NET 11 + ASP.NET Core shared runtime |

## Limits

- **Single-threaded:** Like `std/http`, `WebApp` runs on one event-loop thread. CPU-heavy handlers stall other connections; scale across cores by running multiple processes behind a reverse proxy.
- **No TLS / HTTP/2 / WebSockets:** Put a reverse proxy (Caddy, nginx, Envoy) in front for TLS termination and HTTP/2.
- **No automatic OpenAPI generation or template engine yet:** HTML rendering uses `WebHtml` (safe escaping, zero runtime parsing); structured API documentation can be layered on top of compile-time `fields<T>()` later.
- **Static files have no in-memory cache or byte-range (`206`) yet:** Files are opened and streamed fresh from disk via `std/os/file` on each request.
