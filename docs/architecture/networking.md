# Networking: tasks, sockets, HTTP, SOAP

How a native ProLang program waits for many things at once, and what `std/net`, `std/http` and
`std/soap` build on that. Windows x86-64 only. The modules, from the bottom up:

| Module | Part |
| --- | --- |
| [`runtime/async`](../../std/runtime/async.prl) | the task scheduler behind `async` / `await`; loaded by the compiler, knows nothing of the system |
| [`os/aio`](../../std/os/aio.prl) | the one place a program waits: timers and an I/O completion port |
| [`async`](../../std/async.prl) | `sleep_async`, `AsyncEvent`, joining tasks |
| [`net/winsock`](../../std/net/winsock.prl), [`net/addr`](../../std/net/addr.prl) | Winsock externs and constants; addresses, name lookup, error texts |
| [`net/tcp`](../../std/net/tcp.prl) | `TcpStream`, `TcpListener`, `tcp_connect` |
| [`http/message`](../../std/http/message.prl), [`http/parse`](../../std/http/parse.prl) | requests and responses; the parser, which has no I/O in it |
| [`http/server`](../../std/http/server.prl) | `HttpServer` |
| [`xml/reader`](../../std/xml/reader.prl), [`xml/writer`](../../std/xml/writer.prl) | `XmlReader` and `XmlWriter`, for the bodies of SOAP requests and replies; have no I/O in them and need none of the above |
| [`soap/message`](../../std/soap/message.prl), [`soap/envelope`](../../std/soap/envelope.prl) | requests and replies in SOAP 1.1 and 1.2; reading and checking envelopes |
| [`soap/wsdl`](../../std/soap/wsdl.prl) | `WsdlDescription`, made into a WSDL 1.1 document; checking one written by hand |
| [`soap/service`](../../std/soap/service.prl) | `SoapService`: operations and their WSDL, served by a handler of `HttpServer` |

Runnable: [examples/34-tcp-sockets](../../examples/34-tcp-sockets/tcp_sockets.prl),
[examples/35-http-server](../../examples/35-http-server/http_server.prl),
[examples/36-xml-reader](../../examples/36-xml-reader/xml_reader.prl),
[examples/37-xml-writer](../../examples/37-xml-writer/xml_writer.prl) and
[examples/38-soap-server](../../examples/38-soap-server/soap_server.prl).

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

## XML

`XmlReader` is a pull parser over the bytes of the body. It holds positions, not copies: the names of
open elements, the attributes of the current tag and the namespace declarations in force. A name or
value becomes a string when it is asked for, and comparing one (`is`, `find_attr`) makes none.

It accepts what XML 1.0 (fifth edition) and Namespaces in XML 1.0 call well-formed, but for these:

- **Document type declarations are errors.** SOAP forbids them, and without them there are no entities
  to expand or fetch, so no input expands into something larger.
- **Encodings** are UTF-8, and UTF-16 with a byte order mark: those a SOAP receiver has to know.
- **Limits**, fields of `XmlReader`: `max_depth` 100, `max_attributes` 100, `max_namespaces` 200. They
  bound the searches among attributes and prefixes, and so the time a hostile document can take.

Text comes in pieces, split by comments and CDATA sections, and `read_text` joins them: taking the
first piece for the whole has let forged names past signature checks in other SOAP and SAML stacks.
Comments and processing instructions are checked and skipped; `instructions` counts the latter,
since SOAP does not want them.

`XmlWriter` writes into a `ByteBuffer`, such as the body of a response, as it is told: `start`, `attr`,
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

A `SoapService` has operations: async functions with a `SoapRequest` and a `SoapResponse`, as HTTP
handlers have theirs. It speaks SOAP 1.1 and SOAP 1.2 at the same address. A request is answered in
the version of its envelope; an operation need not know which that is.

**Reading.** An operation gets a request once all of it has been checked: well-formed to the last
byte, nothing in the envelope that does not belong there, every mandatory header block understood.
So it can act on what it reads as it reads it. That costs a second pass over the body, done by a copy
of the reader (`XmlReader.copy`). The operation's own reader stands at the body's first element.

**Dispatch** is by the name of that element, and by the action (`SOAPAction`, or the `action`
parameter in SOAP 1.2) only when no operation is registered for it. The action is a hint that nothing
ties to the message: a service that prefers it can be made to run another operation than the one a
gateway in front of it has checked.

**Header blocks.** `understand` is a promise that the operations heed a block. A mandatory block
nobody made that promise for is a `MustUnderstand` fault, as long as it is meant for this service:
for the last receiver, for the next node, or for one of `roles`. `SoapRequest.header` finds only
blocks that are meant for it.

**Replying.** `SoapResponse.body` gives a writer in the envelope's body, `header` one in its header.
Neither can end the elements it was put into (`XmlWriter.floor`). `fault` drops what has been
written, so an operation can change its mind at any time. An operation that does neither has no
reply, and the client gets 202.

| Fault | SOAP 1.1 | SOAP 1.2 |
| --- | --- | --- |
| The message is wrong (`SoapCode.SENDER`) | `Client`, 500 | `Sender`, 400 |
| The service failed (`SoapCode.RECEIVER`) | `Server`, 500 | `Receiver`, 500 |
| A header block is not understood | `MustUnderstand`, 500 | the same, with `NotUnderstood` header blocks |
| Another kind of envelope, or none | `VersionMismatch`, 500 | the same, with an `Upgrade` header block |
| An unknown `encodingStyle` | not checked | `DataEncodingUnknown`, 500 |
| A code of the service's own (`fault_as`) | in place of `Client` or `Server` | as `Subcode` |

What an operation gets wrong becomes a fault too, not a malformed reply: a character that XML does not
allow, an element that was not ended. The reason of a fault may contain anything (`xml_clean`).

The 400 is what SOAP 1.2 asks for, but the WCF client of the .NET Framework does not look into a reply
with that status: its caller gets a `WebException` instead of the fault. For such clients set
`SoapService.sender_status` to 500. WCF's SOAP 1.1 binding and the older ASMX proxies (`wsdl.exe`,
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

Client generators want a description of the service. Once `SoapService` has one, it answers a GET
for its path with `?wsdl` added, in any case. The route has to be for any method, `""`, then.

| | Where it comes from |
| --- | --- |
| `describe` | a `WsdlDescription` made by the program: types, elements, operations |
| `use_wsdl` | the bytes of a document written by hand, WSDL 1.1 in UTF-8 |

**Described.** Every operation has a request element of its name, and a reply element with
`Response` added: the style called document/literal wrapped, bound to SOAP 1.1 and to SOAP 1.2. All
elements are in the description's one namespace. `describe` refuses what does not hold together, such
as an unknown type or a name that is there twice, and also what the service would not keep: an
operation that is not registered, a header block of requests that is not understood. Then
`SoapService.error` says what it is. The description is not derived from the program's classes, since
they do not say which element a field is read from. Nor does the service check requests against it:
elements that a request lacks are for the operation to notice.

A description has elements that occur a number of times and XML Schema's own types. Enumerations,
attributes, choices, more than one namespace: write the document by hand for those.

**Addresses.** A description does not know where the service will run. Where the `location` of a SOAP
`address` is empty, the service fills in the address the client used: `http://`, the `Host` of the
request, the path. Behind a proxy that has TLS, or renames the host or the path, that is not the
address clients need, so set `SoapService.address`. A `location` that is not empty stays as it is. The
rest of a document written by hand is sent byte for byte.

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
