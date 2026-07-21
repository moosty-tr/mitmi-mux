# mitmi-mux

`mitmi-mux` allows multiple Modbus TCP clients to safely share one or more
Modbus TCP devices by serializing upstream requests and optionally serving
repeated reads from a short-lived cache.

```text
Multiple Modbus TCP clients -> mitmi-mux -> one Modbus TCP device per route
```

Many gateways, meters, I/O modules, PLC adapters, and embedded Modbus devices
either reject concurrent clients or become unreliable under aggressive
polling. Each `mitmi-mux` route presents a downstream Modbus TCP endpoint,
maintains one upstream connection, and permits only one upstream transaction
at a time.

## When to use it

Use `mitmi-mux` when:

- several Modbus TCP clients need to share a device with limited connection
  capacity;
- requests must be serialized to protect an upstream device;
- a small read cache can reduce repeated FC1-FC4 polling;
- independent listen-to-upstream mappings should run in one process.

Do not use it as:

- a transparent or generic TCP port forwarder;
- a Modbus RTU/TCP converter;
- an authentication or network-security boundary;
- a diagnostic capture, CSV export, HTTP API, or GUI.

## Requirements

- .NET 10 SDK to build and test.
- A Modbus TCP client and server/device for end-to-end use.

## Status

The current v0.1 service is implemented, simulator/integration-tested, and
packaged as a local Windows x64 release archive. Validate writes only with a
simulator or an approved device/address where mutation is known to be safe.

## Configuration

By default, `mitmi-mux` reads `mitmi-mux.json` from the current directory. Use
`--config` to select a different file.

```json
{
  "routes": [
    {
      "name": "device-50",
      "listen": {
        "host": "0.0.0.0",
        "port": 1502
      },
      "upstream": {
        "host": "192.168.1.50",
        "port": 502,
        "timeoutMs": 3000
      },
      "cache": {
        "enabled": true,
        "ttlMs": 500
      },
      "limits": {
        "maxClients": 10,
        "minDelayBetweenUpstreamRequestsMs": 20
      },
      "writes": {
        "enabled": true
      }
    }
  ]
}
```

See [the complete example](examples/mitmi-mux.example.json).

Configuration is validated before any listener starts. Route names and listen
endpoints must be unique. Listen hosts must be IP addresses; upstream hosts may
be IP addresses or DNS names. Unknown JSON properties are rejected to catch
configuration mistakes.

Defaults are deliberately conservative:

| Setting | Default |
| --- | ---: |
| `upstream.port` | `502` |
| `upstream.timeoutMs` | `3000` |
| `cache.enabled` | `false` |
| `cache.ttlMs` | `500` |
| `limits.maxClients` | `10` |
| `limits.minDelayBetweenUpstreamRequestsMs` | `0` |
| `writes.enabled` | `false` |

`minDelayBetweenUpstreamRequestsMs` is a quiet interval: after one upstream
response or failed exchange completes, the route waits for the remaining
interval before sending another request upstream.

## Run

```powershell
Copy-Item examples/mitmi-mux.example.json mitmi-mux.json
dotnet run --project src/Mitmi.Mux -- --config mitmi-mux.json
```

Point each Modbus TCP client at the configured route listener, such as
`127.0.0.1:1502`, instead of at the upstream device. Stop the process with
Ctrl+C.

## Cache behavior

Caching is route-local and applies only to exact FC1, FC2, FC3, and FC4
requests. A key contains unit ID, function code, zero-based start address, and
quantity. Overlapping ranges are not combined.

The cache stores validated response PDUs, not complete Modbus TCP ADUs. Every
cache hit is rebuilt with the requesting client's transaction ID and unit ID.
Modbus exception responses, timeouts, connection failures, and malformed
responses are never cached.

Every non-read request clears the entire route cache before it is forwarded or
rejected. This conservative rule avoids stale reads after writes and after
unknown function codes that might mutate device state.

## Write and function-code behavior

When `writes.enabled` is `false`, only FC1-FC4 are accepted. Every other
function returns Modbus exception `Illegal Function` (`0x01`) without reaching
the upstream device.

When `writes.enabled` is `true`, non-cacheable functions are serialized and
forwarded. The mux does not automatically retry failed operations because a
write may have completed before an upstream disconnect became visible.

An upstream connection failure returns `Gateway Path Unavailable` (`0x0A`).
An invalid, disconnected, or timed-out established upstream exchange returns
`Gateway Target Device Failed to Respond` (`0x0B`).

## Test

```powershell
dotnet test MitmiMux.slnx
.\scripts\Invoke-ReleaseSmokeTest.ps1
```

The suite contains codec and policy tests, a small protocol-level test server
adapted from `mitmi-csv`, and an NModbus client/server integration test. It
checks fragmented TCP reads, concurrent downstream clients, upstream
serialization, transaction IDs on cache hits, cache invalidation, pacing, and
gateway exceptions.

For a manual check:

1. Start a Modbus TCP simulator or approved test device.
2. Configure a route whose upstream points to it.
3. Point two Modbus clients at the route's listen endpoint.
4. Confirm both clients can read while the device sees one serialized request
   stream.
5. If caching is enabled, repeat an identical read within the TTL and verify
   that the upstream request count does not increase.
6. Validate writes only against a simulator or a device where the selected
   address is known to be safe.

Build a local Windows x64 release archive:

```powershell
.\scripts\Publish-Release.ps1 -Version 0.1.0
```

The release script creates `artifacts/release/mitmi-mux-v0.1.0-win-x64.zip`.
By default the archive is self-contained and includes `mitmi-mux.exe`, the
README, Apache-2.0 license, third-party notices, and the example configuration.

## MVP limitations

- One in-flight request is processed per downstream connection. Additional
  bytes remain under TCP backpressure until the response is sent.
- A slow upstream request blocks later requests on that route, including cache
  hits. Other routes remain independent.
- Configuration is loaded once at startup; there is no hot reload.
- Idle downstream connections have no application-level idle timeout and
  continue to occupy a `maxClients` slot.
- There are no automatic retries, persistent cache, TLS, authentication,
  metrics endpoint, GUI, HTTP endpoint, or diagnostic capture.
- Only Modbus TCP protocol identifier `0` and ADUs up to 260 bytes are accepted.

The internal concurrency and protocol invariants are documented in
[docs/architecture.md](docs/architecture.md).

## License

Licensed under the [Apache License 2.0](LICENSE).
