# Networking: tasks, sockets, files, HTTP, SOAP

How a native ProLang program waits for many things at once, and what `std/net`, `std/http` and
`std/soap` build on that. Windows x86-64 only. The modules, from the bottom up:

| Module | Part |
| --- | --- |
| [`runtime/async`](../../std/runtime/async.prl) | the task scheduler behind `async` / `await`; loaded by the compiler, knows nothing of the system |
| [`os/aio`](../../std/os/aio.prl) | the one place a program waits: timers, an I/O completion port, and system calls made on another thread |
| [`async`](../../std/async.prl) | `sleep_async`, `AsyncEvent`, joining tasks |
| [`net/winsock`](../../std/net/winsock.prl), [`net/addr`](../../std/net/addr.prl) | Winsock externs and constants; addresses, name lookup, error texts |
| [`net/tcp`](../../std/net/tcp.prl) | `net::TcpStream`, `net::TcpListener`, `net::tcp_connect` |
| [`net/workers`](../../std/net/workers.prl), [`net/share`](../../std/net/share.prl) | a server in several processes; how they share the connections |
| [`os/file`](../../std/os/file.windows.prl) | `os::FileStream`, files read and written in pieces; moving and removing files (Windows implementation in [`os/win32/file`](../../std/os/win32/file.prl)) |
| [`http/transfer`](../../std/http/transfer.prl) | bodies on a connection: reading one in pieces, the chunked coding, how far a reply has got |
| [`http/message`](../../std/http/message.prl), [`http/parse`](../../std/http/parse.prl) | requests and responses; the parser, which has no I/O in it |
| [`http/conditional`](../../std/http/conditional.prl) | entity tags, dates and ranges: what a client has already and which part it wants; no I/O either |
| [`http/server`](../../std/http/server.prl), [`http/workers`](../../std/http/workers.prl) | `http::Server`, in one process or several |
| [`xml/reader`](../../std/xml/reader.prl), [`xml/writer`](../../std/xml/writer.prl) | `xml::Reader` and `xml::Writer`, for the bodies of SOAP requests and replies; have no I/O in them and need none of the above |
| [`soap/message`](../../std/soap/message.prl), [`soap/envelope`](../../std/soap/envelope.prl) | requests and replies in SOAP 1.1 and 1.2; reading and checking envelopes |
| [`soap/wsdl`](../../std/soap/wsdl.prl) | `soap::WsdlDescription`, made into a WSDL 1.1 document; checking one written by hand |
| [`soap/service`](../../std/soap/service.prl) | `soap::Service`: operations and their WSDL, served by a handler of `http::Server` |

Runnable: [examples/34-tcp-sockets](../../examples/34-tcp-sockets/tcp_sockets.prl),
[examples/35-http-server](../../examples/35-http-server/http_server.prl),
[examples/36-xml-reader](../../examples/36-xml-reader/xml_reader.prl),
[examples/37-xml-writer](../../examples/37-xml-writer/xml_writer.prl),
[examples/38-soap-server](../../examples/38-soap-server/soap_server.prl),
[examples/39-http-streaming](../../examples/39-http-streaming/http_streaming.prl),
[examples/40-http-files](../../examples/40-http-files/http_files.prl) and
[examples/43-web-workers](../../examples/43-web-workers/web_workers.prl).

## One thread, many tasks

A program has one thread. Every connection is a task, written as plain sequential code, and an
`await` that cannot continue gives the thread to another task. There are therefore no locks and no
data races, and also no parallelism: a handler that computes for a second stops everyone for a
second. A server that needs more than one core runs as [several processes](#several-processes).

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

- The collector does not move objects, so the address of an `os::AioOp`, whose first four fields *are*
  the `OVERLAPPED` structure, stays valid.
- From `begin` until the system reports the operation finished, it is on the pending list, which
  holds the operation and its buffer. That is so even when the task that started it is gone, or its
  timeout has run out: a cancelled operation is still the system's until its completion arrives.

Some system calls block and have no overlapped form. `os::AioOp.run` has one made by a thread of the
system's pool, which posts to the completion port when it is done, so the task that waits for it is woken
like any other. That is the one place where a second thread runs compiled code, and it holds because
of what the code there leaves alone: it makes system calls and touches the fields of one object, which
the pending list keeps alive. It never allocates, so the collector and the rest of the runtime stay the
business of one thread. This is not a way to compute on more than one core.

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

## Files

`os::FileStream` is to files what `net::TcpStream` is to connections: overlapped operations, one at a time, and
failure as a result. `read` fills its buffer unless the file ends first, and both `read` and `write` go on
from `position`, a plain field: to go elsewhere, set it.

- **Opening, closing, moving and removing** are made on another thread (`os::AioOp.run`). They look
  harmless, but security software looks through a new file while they last: closing and moving uploads
  of 60 to 800 MB took up to half a second on one machine, in which a server with one thread would have
  served nobody. Closing begins with the call even if it is not awaited. Await it before the file is
  opened again or moved.
- **Data that is in the system's cache** does not make a task wait, so a task that reads a lot of it
  steps aside after each megabyte.
- **Sharing** is strict, to keep contents of one piece. While a file is open through `os::file_open` nobody can
  write to it, so its size is a safe `http::Response.length`; while it is open for writing nobody else can
  open it. The exception is `os::file_append`: many can add to one file, and each `write` of up to 256 KB
  stays together.
- **To replace a file** that may be in use, write another one next to it, close it, and `os::file_move` it into
  place. That is one step, with the old file or the new one there at any time, and downloads of the old one go on
  to its end. It uses the rename with POSIX semantics that Windows 10 brought to NTFS. Where a file
  system lacks it, moving a file onto one that is open fails.
- **Names** from clients need care. `os/file` refuses names with a NUL in them and names of devices, such as
  `CON`, but it opens whatever else the program asks for. Allow what a name may contain, as
  example 40 does, instead of forbidding what it may not.

## HTTP

`http/parse` works on bytes and is tested without a socket. It follows RFC 9112 and is strict where
leniency is a known way to smuggle requests: a bare LF, a space before the colon, folded lines,
`Content-Length` together with `Transfer-Encoding`, a repeated or malformed length, a missing or
repeated `Host` are all refused with a 4xx, and the connection is closed, since where the next
request would begin is then unknown.

The server takes care of persistent and pipelined connections, fixed-length and chunked bodies,
`Expect: 100-continue`, `HEAD`, `Date`, and these limits, all fields of `http::Server`:

| Field | Default | When exceeded |
| --- | --- | --- |
| `max_head_bytes` | 16 KB | 431, or 414 when it is the target that is too long |
| `max_fields` | 100 | 431 |
| `max_body_bytes` | 8 MB for one request | 413, before the body is asked for or stored |
| `max_buffered_bytes` | 256 MB for all bodies held in memory at a time | 503 |
| `max_connections` | 10000 | further connections wait to be accepted |
| `idle_timeout_ms` | 60 s | closed without a reply |
| `head_timeout_ms` | 10 s for the whole header | 408 |
| `body_timeout_ms` | 30 s without a byte | 408 |
| `write_timeout_ms` | 30 s without progress | closed |

### Bodies in pieces

There are two kinds of route. The handler of a `route` starts when the request's body is there, in
`http::Request.body`, which is what most of them want. That of a `route_stream` starts right after the
header, before the server has asked for the body, and has these to choose from:

| Call | What it does |
| --- | --- |
| `limit_body` | sets how large this body may be, in place of `max_body_bytes`; `http::NO_LIMIT` for any size |
| `read` | the next piece, into the handler's own buffer; 0 at the end, -1 when the rest cannot be had |
| `read_all` | the rest at once, into `body`; false when that cannot be had |
| none of them | the server drops the body, or closes the connection when there is much of it |

They work on an ordinary route too, and on a request made from memory, so code that is given a request
need not know how it was routed. A layer above, one with its own routing for example, can take
everything with one `route_stream("", "/*", ...)`, look at the header, and only then decide whether to
read the body, how much of it, and in which way. `soap::Service.answer` can be called from either.

On any route a reply can be sent as it is made: `http::Response.send` sends a piece, and `flush` what has
been written to `body` since the last one. The header goes out with the first. Without a `length` set
before, the reply is chunked, or ends with the connection for an HTTP/1.0 client.

**Memory.** Both wait for the other side. A handler that is slow to read makes the client wait, and
one that sends to a slow client waits itself. So a connection costs the pieces and not the body: the
server moved bodies of 6 GB in either direction, and 30 of 100 MB at once, without its memory ever
going over 17 MB. Only bodies that are held whole count for `max_buffered_bytes`.

**When it breaks off.** A failed `read` is final, and the handler should return: what it has is not the
body. The server then replies with the reason (400, 408, 413, 503), unless the handler has set an error
status of its own. A reply that has begun cannot turn into an error any more. When its handler calls
`fail`, sends more or less than the `length` it gave, or could not read its request to the end, the
connection is cut without the mark that ends a reply, so that the client does not take it for a whole
one.

**What to look out for:**

- A reply that begins while the request's body is still coming needs a client that reads while it sends.
  Many do not, HTTP libraries among them. Once the system's buffers are full, after about 5 MB in our
  test, both sides wait until a timeout ends it. Read first and reply then, unless you know the client.
- One task at a time may read, and one send. Both are over once the handler has returned. A task it
  left behind is told so, by the -1 and the false they return, and cannot get into the next request on
  the connection. If it was in the middle of one of them, the connection is closed.
- A handler that goes on for ever, sending events say, keeps `http::Server.run` from returning after
  `stop`. It should look at `stopping`.
- An `xml::Writer` looks back at what it has written, so nothing may be flushed before its document is
  finished. The same goes for SOAP replies.

### Not sending what the client has

`http/conditional` reads the fields with which a client says what it knows already, without any I/O:

| Call | What it does |
| --- | --- |
| `http::precondition` | compares `If-Match`, `If-None-Match`, `If-Modified-Since` and `If-Unmodified-Since` with an entity tag and a time, in the order RFC 9110 gives: 0 to go on, 304, or 412 |
| `http::range` | which bytes a `Range` asks for, given that `If-Range` holds: 200 for all, 206, or 416. Several ranges at a time are answered with everything, which is allowed |
| `http::date_of`, `http::date_read` | the dates in fields, all three forms of them |

`web/static` does this for files, and `web::Context.check_version` for what a handler makes.

### Memory of a request

A handler that returns without having waited for anything leaves no garbage: the server puts an arena
around the request (`runtime/arena`) and takes back all that was allocated for it, unless something was
kept. Nothing has to be done or avoided for that. [memory.md](memory.md) says how it is known.

## Several processes

`http::Server.run_workers(host, port, count)`, and `web::App.run_workers` with it, runs the program several
times over, with one thread each; `count` is 0 for as many as there are processors. The first process
listens, starts the workers and serves nobody. Each worker is the same program with the same arguments, which
gets to `run_workers` in its turn and serves there. `net::workers_index()` is 0 in the first and tells the
others apart.

- **Sharing.** Workers have only the port in common. A list in memory exists once in each of them, and a
  client sees the one of the worker it is connected to. Data belongs in a file, a database or another service.
- **Which worker gets a connection.** Windows gives a new connection to the process that asked for one last,
  which is mostly the one that got the one before: of 40 connections made one after the other, a single worker
  got all 40. So the workers tell each other through a page of shared memory how many connections they
  have, and one with more than another that is waiting does not ask (`net/share`). A connection stays
  where it is, so a few busy ones can still end up in one place.
- **A crash** ends the connections of that worker. It is replaced after a tenth of a second, and with
  growing pauses, up to 5 seconds, if it keeps crashing. The port is open all the time, so clients that connect meanwhile wait
  and are not refused. When no worker ever gets as far as serving, `run_workers` returns false, and
  `error` says how they ended.
- **Stopping.** `stop`, in any of the processes, stops all of them. Each finishes the requests it is on,
  for up to `net::WorkerGroup.stop_timeout_ms` (10 seconds). When the first process is killed the workers end with it.

`net/workers` has the same for servers of other kinds: `net::WorkerGroup` for the first process, and
`net::workers_listener`, `net::workers_ready` and `net::workers_stopped` for the others. A worker tells its listener
when a connection is over (`one_is_over`); the HTTP server does that itself.

## XML

`xml::Reader` is a pull parser over the bytes of the body. It holds positions, not copies: the names of
open elements, the attributes of the current tag and the namespace declarations in force. A name or
value becomes a string when it is asked for, and comparing one (`is`, `find_attr`) makes none.

It accepts what XML 1.0 (fifth edition) and Namespaces in XML 1.0 call well-formed, but for these:

- **Document type declarations are errors.** SOAP forbids them, and without them there are no entities
  to expand or fetch, so no input expands into something larger.
- **Encodings** are UTF-8, and UTF-16 with a byte order mark: those a SOAP receiver has to know.
- **Limits**, fields of `xml::Reader`: `max_depth` 100, `max_attributes` 100, `max_namespaces` 200. They
  bound the searches among attributes and prefixes, and so the time a hostile document can take.

Text comes in pieces, split by comments and CDATA sections, and `read_text` joins them: taking the
first piece for the whole has let forged names past signature checks in other SOAP and SAML stacks.
Comments and processing instructions are checked and skipped; `instructions` counts the latter,
since SOAP does not want them.

`xml::Writer` writes into a `ByteBuffer`, such as the body of a response, as it is told: `start`, `attr`,
`text`, `end`. Names are a namespace and a name in it, as the reader reports them, and prefixes are
found or declared by the writer:

- An element whose namespace has no declaration in force declares it as the default one. An attribute
  cannot use a default namespace, so it gets a made-up prefix: `n1`, `n2`, ...
- `declare` chooses the prefix for the next element. Declaring at the root what is used all over
  keeps it from being declared again at every element.
- `qualified` gives a name with its prefix for use in a value, as in `xsi:type="xsd:int"` or the
  `faultcode` of SOAP 1.1.

Text and values are escaped so that a reader gets back exactly what was given, line ends included.
What XML cannot say is an error: control characters (there is no escape for them), bytes that are not
UTF-8, names that are none, tags that do not match up. The first one stays in `error`, nothing is
written after it, and `finish` returns false. By then part of the document is in the buffer, so a
handler has to clear it before it replies with something else.

## SOAP

A `soap::Service` has operations: async functions with a `soap::Request` and a `soap::Response`, as HTTP
handlers have theirs. It speaks SOAP 1.1 and SOAP 1.2 at the same address. A request is answered in
the version of its envelope; an operation need not know which that is.

**Reading.** An operation gets a request once all of it has been checked: well-formed to the last
byte, nothing in the envelope that does not belong there, every mandatory header block understood.
So it can act on what it reads as it reads it. That costs a second pass over the body, done by a copy
of the reader (`xml::Reader.copy`). The operation's own reader stands at the body's first element.

**Dispatch** is by the name of that element, and by the action (`SOAPAction`, or the `action`
parameter in SOAP 1.2) only when no operation is registered for it. The action is a hint that nothing
ties to the message: a service that prefers it can be made to run another operation than the one a
gateway in front of it has checked.

**Header blocks.** `understand` is a promise that the operations heed a block. A mandatory block
nobody made that promise for is a `MustUnderstand` fault, as long as it is meant for this service:
for the last receiver, for the next node, or for one of `roles`. `soap::Request.header` finds only
blocks that are meant for it.

**Replying.** `soap::Response.body` gives a writer in the envelope's body, `header` one in its header.
Neither can end the elements it was put into (`xml::Writer.floor`). `fault` drops what has been
written, so an operation can change its mind at any time. An operation that does neither has no
reply, and the client gets 202.

| Fault | SOAP 1.1 | SOAP 1.2 |
| --- | --- | --- |
| The message is wrong (`soap::Code.SENDER`) | `Client`, 500 | `Sender`, 400 |
| The service failed (`soap::Code.RECEIVER`) | `Server`, 500 | `Receiver`, 500 |
| A header block is not understood | `MustUnderstand`, 500 | the same, with `NotUnderstood` header blocks |
| Another kind of envelope, or none | `VersionMismatch`, 500 | the same, with an `Upgrade` header block |
| An unknown `encodingStyle` | not checked | `DataEncodingUnknown`, 500 |
| A code of the service's own (`fault_as`) | in place of `Client` or `Server` | as `Subcode` |

What an operation gets wrong becomes a fault too, not a malformed reply: a character that XML does not
allow, an element that was not ended. The reason of a fault may contain anything (`xml::clean`).

The 400 is what SOAP 1.2 asks for, but the WCF client of the .NET Framework does not look into a reply
with that status: its caller gets a `WebException` instead of the fault. For such clients set
`soap::Service.sender_status` to 500. WCF's SOAP 1.1 binding and the older ASMX proxies (`wsdl.exe`,
`New-WebServiceProxy`) read the faults as they are.

Stricter or laxer than the specifications:

- An element after the Body is refused in SOAP 1.1 as well, which allows it, but the Basic Profile
  does not. So is a processing instruction, in both versions.
- `mustUnderstand="true"` is accepted in SOAP 1.1, which has only `0` and `1`.
- The media type has to be `text/xml` or `application/soap+xml`, but need not be that of the
  envelope's version. Anything else, compressed bodies and other character sets included, is a 415.
- A missing `SOAPAction` is not an error.

Not there: SOAP's encoding of object graphs (`href`, `enc:ref`, arrays), which the Basic Profile
forbids; attachments (MTOM); WS-Addressing and WS-Security; being an intermediary; clients.

### WSDL

Client generators want a description of the service. Once `soap::Service` has one, it answers a GET
for its path with `?wsdl` added, in any case. The route has to be for any method, `""`, then.

| | Where it comes from |
| --- | --- |
| `describe` | a `soap::WsdlDescription` made by the program: types, elements, operations |
| `use_wsdl` | the bytes of a document written by hand, WSDL 1.1 in UTF-8 |

**Described.** Every operation has a request element of its name, and a reply element with
`Response` added: the style called document/literal wrapped, bound to SOAP 1.1 and to SOAP 1.2. All
elements are in the description's one namespace. `describe` refuses what does not hold together, such
as an unknown type or a name that is there twice, and also what the service would not keep: an
operation that is not registered, a header block of requests that is not understood. Then
`soap::Service.error` says what it is. The description is not derived from the program's classes, since
they do not say which element a field is read from. Nor does the service check requests against it:
elements that a request lacks are for the operation to notice.

A description has elements that occur a number of times and XML Schema's own types. Enumerations,
attributes, choices, more than one namespace: write the document by hand for those.

**Addresses.** A description does not know where the service will run. Where the `location` of a SOAP
`address` is empty, the service fills in the address the client used: `http://`, the `Host` of the
request, the path. Behind a proxy that has TLS, or renames the host or the path, that is not the
address clients need, so set `soap::Service.address`. A `location` that is not empty stays as it is. The
rest of a document written by hand is sent byte for byte.

## Limits of what there is

- One thread in each process, as above. Name lookup (`net::resolve`, so `net::tcp_connect` by name) blocks it.
- No TLS. Put a proxy that has it in front to face the internet. No UDP, no HTTP client.
- SOAP requests and replies are held in memory whole. An operation starts when all of its request
  has been checked, and a fault can take the place of a reply that is half written; bodies in pieces
  would give up both.
- `std/os/fs` blocks the one thread; that includes listing a folder, which has no counterpart in
  `std/os/file`. So can a write that makes a file longer, while the system finds room for it.
- `std/os/file` does not force data to the disk: after a power failure the last seconds may be missing.
- A failed `assert`, or an index out of range, in a handler ends the process, not just the request.
- The listen queue is what `SOMAXCONN` gives. A burst of more connections than that, faster than
  they are accepted, sees some refused. Winsock's `SOMAXCONN_HINT` allows a longer queue.

## Testing over loopback

`tests/net` and `tests/http` talk to themselves over 127.0.0.1. Security software that filters web
traffic sits in that path too. One such filter holds back a request with a usual method until its
header is complete, so the tests of unfinished headers use an extension method, which it lets
through. Keep connection counts modest in tests: such a filter may not cope with thousands. It also
dominates timings: where a request with an extension method took 55 microseconds there and back, one
with POST took 900. Measure with both before blaming the server.

`tests/soap` compares WSDL documents with what they should be to the byte, which does not show whether
client generators like them. Windows has some to ask. In Windows PowerShell 5.1, with example 38
running:

```powershell
$shop = New-WebServiceProxy http://127.0.0.1:8080/shop?wsdl
$shop.GetPrice('PEN')
```

`System.Web.Services.Description.WebServicesInteroperability.CheckConformance` checks a document
against the Basic Profile, and `System.ServiceModel.Description.WsdlImporter` makes WCF clients.
