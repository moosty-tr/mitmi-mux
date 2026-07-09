# Architecture

## Scope

`mitmi-mux` is a Modbus TCP-aware multi-client multiplexer. It is intentionally
not a generic TCP relay or a diagnostics platform.

Each configured route is an isolated runtime:

```text
downstream sessions
       |
       v
bounded FIFO route channel
       |
       v
single route worker -> route-local cache
       |
       v
single persistent upstream TCP connection
```

A route owns its listener, client set, request channel, cache, pacing state,
and upstream connection. No mutable runtime state is shared between routes.

## Concurrency invariants

1. Each downstream session reads one complete request, enqueues it, waits for
   its response, writes that response, and only then reads the next request.
2. The bounded channel has capacity `maxClients`. Because each admitted client
   can enqueue at most one request, pending work is bounded without another
   queue-limit setting.
3. Exactly one worker reads the route channel and owns all access to the
   upstream connection. Therefore at most one upstream transaction is in
   flight.
4. Cache hits and locally rejected functions pass through the same channel.
   They cannot overtake a queued write or another request.
5. A downstream write failure does not cancel an upstream exchange. Once an
   upstream request has been sent, its response must be consumed or the
   upstream connection must be discarded to preserve stream synchronization.
6. Failure of a route's accept loop or request worker is fatal to the process.
   Continuing with a silently dead route would be operationally misleading.

The design accepts head-of-line blocking within one route. This is the intended
cost of protecting an upstream device that cannot safely process concurrent
requests. Routes remain independent.

## Framing

The mux owns MBAP parsing. It reads exactly the seven-byte header and then
exactly the number of remaining bytes declared by the MBAP length field. This
handles both fragmented TCP traffic and multiple ADUs already buffered by the
socket without assuming a correspondence between TCP reads and Modbus frames.

Accepted frames have:

- protocol identifier `0`;
- MBAP length from 2 through 254 bytes, including unit ID;
- at least a one-byte PDU;
- a maximum total ADU size of 260 bytes.

Malformed downstream frames close that client connection. There is not always
enough trustworthy request information to construct a Modbus exception.

## Transaction handling

The route permits one upstream request at a time, so forwarded requests can
retain the downstream transaction ID. An upstream response is accepted only if
its transaction ID, unit ID, and normal-or-exception function code match the
request. A mismatch closes the upstream connection and produces exception
`0x0B` downstream.

Cached entries contain only response PDUs. A cache hit creates a new ADU using
the current request's transaction ID and unit ID. Transaction IDs from earlier
clients are never replayed.

## Cache semantics

Each route has a separate cache. A read key is:

```text
unit ID + function code + start address + quantity
```

Route identity is not stored in the key because the cache itself is
route-scoped.

Only exact, structurally valid FC1-FC4 requests and successful responses with
the expected byte count are cached. Exceptions and failures are excluded.
Entries expire against a monotonic timestamp.

The route clears its complete cache before handling any non-FC1-FC4 request,
including a request that will be rejected because writes are disabled. Full
invalidation is intentionally preferred over address-range invalidation:
unknown functions may mutate state, and reliable overlap analysis becomes
device-specific quickly.

## Function policy

With writes disabled, the allowlist is FC1-FC4. All other function codes return
`Illegal Function` (`0x01`). This makes the setting a real mutation barrier;
rejecting only common write codes while forwarding unknown functions would not.

With writes enabled, non-cacheable functions are forwarded unchanged after
cache invalidation.

## Upstream lifecycle and errors

The worker opens the route's upstream connection lazily and reuses it. Any
timeout, disconnect, malformed response, or response mismatch closes it. The
next request attempts a fresh connection.

Requests are never retried automatically. A failed read can be repeated by the
client; a failed write has ambiguous completion and must not be duplicated by
the mux.

Failures are translated as follows:

| Condition | Modbus exception |
| --- | --- |
| Connection cannot be established | `0x0A` Gateway Path Unavailable |
| Established exchange times out, disconnects, or returns an invalid response | `0x0B` Gateway Target Device Failed to Respond |

The configured quiet interval is measured from completion of the previous
upstream exchange. Cache hits and local rejections do not reset it.

## Shutdown

Generic Host owns process signals and lifetime. Shutdown stops listeners,
cancels downstream reads and the route worker, completes request channels,
closes sockets, and cancels pending responses. Shutdown does not attempt to
drain queued writes because doing so would prolong or make process termination
unbounded.

## Dependency boundary

Production frame handling uses only the .NET networking APIs. NModbus is a test
dependency used to exercise the mux against an independent Modbus client and
server implementation. This keeps the production protocol and transaction
rules explicit while avoiding a home-grown integration simulator.

