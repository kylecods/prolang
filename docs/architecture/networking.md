# Networking: tasks, sockets, HTTP

How a native ProLang program waits for many things at once, and what `std/net` and `std/http` build
on that. Windows x86-64 only. The modules, from the bottom up:

| Module | Part |
| --- | --- |
| [`runtime/async`](../../std/runtime/async.prl) | the task scheduler behind `async` / `await`; loaded by the compiler, knows nothing of the system |
| [`os/aio`](../../std/os/aio.prl) | the one place a program waits: timers and an I/O completion port |
| [`async`](../../std/async.prl) | `sleep_async`, `AsyncEvent`, joining tasks |
| [`net/winsock`](../../std/net/winsock.prl), [`net/addr`](../../std/net/addr.prl) | Winsock externs and constants; addresses, name lookup, error texts |
| [`net/tcp`](../../std/net/tcp.prl) | `TcpStream`, `TcpListener`, `tcp_connect` |
| [`http/message`](../../std/http/message.prl), [`http/parse`](../../std/http/parse.prl) | requests and responses; the parser, which has no I/O in it |
| [`http/server`](../../std/http/server.prl) | `HttpServer` |

Runnable: [examples/34-tcp-sockets](../../examples/34-tcp-sockets/tcp_sockets.prl) and
[examples/35-http-server](../../examples/35-http-server/http_server.prl).

## One thread, many tasks

A program has one thread. Every connection is a task, written as plain sequential code, and an
`await` that cannot continue gives the thread to another task. There are therefore no locks and no
data races, and also no parallelism: a handler that computes for a second stops everyone for a
second. A server that needs more than one core runs as several processes.

The scheduler is *wake-driven*. A task that cannot go on is parked, in no list at all, until the
thing it waits for calls `__prl_async_wake`. A turn of the scheduler looks only at tasks that were
woken, so ten thousand idle connections do not slow down the one that is busy. When no task can run
the scheduler calls its idle function, which blocks in the operating system. (Before, `block_on`
polled every spawned task in turn, and `sleep_async` was a loop around `thread_sleep(1)`.)

`os/aio` is that idle function: it waits on the completion port, for no longer than the earliest
timer. If neither a timer nor an operation is pending, nothing can ever wake a task, and the program
ends with `async deadlock: every task is waiting and nothing can wake one` instead of hanging.

### What the collector must know

An overlapped operation is an address the operating system writes to later. Two rules keep that safe:

- The collector does not move objects, so the address of an `AioOp`, whose first four fields *are*
  the `OVERLAPPED` structure, stays valid.
- From `begin` until the system reports the operation finished, it is on the pending list, which
  holds the operation and its buffer. That is so even when the task that started it is gone, or its
  timeout has run out: a cancelled operation is still the system's until its completion arrives.

A parked task is reachable only from what will wake it. Handles of tasks are integers, so they must
be kept in a *class field*; the collector does not look inside slices and lists of integers.

## Sockets

- Every operation is overlapped. The system first tries it on the spot, and one that succeeds there
  is finished without a trip through the port (`FILE_SKIP_COMPLETION_PORT_ON_SUCCESS`).
- Failure is a result, never the end of the program: `ok`, `false`, `-1`, and `code` for the reason.
- Timeouts belong to the operation (`read_timeout_ms`, `write_timeout_ms`). Data is written in
  pieces of at most 256 KB that each get the whole timeout, so it measures progress, not size.
- `close_gently` ends a connection whose peer may still be sending. Closing with data unread makes
  the system reset the connection, which can destroy the reply just sent.

## HTTP

`http/parse` works on bytes and is tested without a socket. It follows RFC 9112 and is strict where
leniency is a known way to smuggle requests: a bare LF, a space before the colon, folded lines,
`Content-Length` together with `Transfer-Encoding`, a repeated or malformed length, a missing or
repeated `Host` are all refused with a 4xx, and the connection is closed, since where the next
request would begin is then unknown.

The server takes care of persistent and pipelined connections, fixed-length and chunked bodies,
`Expect: 100-continue`, `HEAD`, `Date`, and these limits, all fields of `HttpServer`:

| Field | Default | When exceeded |
| --- | --- | --- |
| `max_head_bytes` | 16 KB | 431, or 414 when it is the target that is too long |
| `max_fields` | 100 | 431 |
| `max_body_bytes` | 8 MB | 413, before the body is asked for or stored |
| `max_connections` | 10000 | further connections wait to be accepted |
| `idle_timeout_ms` | 60 s | closed without a reply |
| `head_timeout_ms` | 10 s for the whole header | 408 |
| `body_timeout_ms` | 30 s without a byte | 408 |
| `write_timeout_ms` | 30 s without progress | closed |

## Limits of what there is

- One thread, as above. Name lookup (`net_resolve`, so `tcp_connect` by name) blocks it.
- No TLS. Put a proxy that has it in front to face the internet. No UDP, no HTTP client.
- Request and response bodies are held in memory whole; there is no streaming of either.
- A failed `assert`, or an index out of range, in a handler ends the process, not just the request.
- The listen queue is what `SOMAXCONN` gives. A burst of more connections than that, faster than
  they are accepted, sees some refused. Winsock's `SOMAXCONN_HINT` allows a longer queue.

## Testing over loopback

`tests/net` and `tests/http` talk to themselves over 127.0.0.1. Security software that filters web
traffic sits in that path too. One such filter holds back a request with a usual method until its
header is complete, so the tests of unfinished headers use an extension method, which it lets
through. Keep connection counts modest in tests: such a filter may not cope with thousands.

## The way to SOAP

SOAP 1.1 and 1.2 over HTTP need nothing further from the layers above: a handler has the raw bytes
of the body, any header field (`SOAPAction` for 1.1, the `action` parameter of `Content-Type` for
1.2), and sets the status and `Content-Type` of the reply (`text/xml` or `application/soap+xml`).
What is missing, in the order it can be built:

1. **An XML reader** over `[uint8]`: a pull parser with namespaces that returns positions into the
   body rather than copies, as `HttpHeaders` does. No DTDs, which SOAP forbids and which are where
   the entity-expansion attacks are.
2. **An XML writer** onto a `ByteBuffer`, with escaping.
3. **The envelope**: both versions' namespaces, `Header` / `Body`, `mustUnderstand`, faults and the
   status codes that go with them, and dispatch on action or on the body's first element.
4. **WSDL**, served as a file first, generated from declarations later.
