# LanTransfer Buddy — Architecture and Design Notes

This document describes how the WPF desktop app in [`desktop/LanTransfer/`](../desktop/LanTransfer/) discovers peers, negotiates transfers, streams data, and verifies integrity. It also records the trade-offs and limitations that are intentional in version 1.0.

## Scope

Two Windows machines on the same local network exchange a file directly:

```text
[WPF UI] ──> [MainViewModel] ──┬──> [DiscoveryService]   UDP  :45678
                               ├──> [ControlService]     TCP  :40000–49999
                               ├──> [TransferService]    TCP  :50000–60000 (×4)
                               └──> [ChecksumHelper]     SHA-256 (streamed)
```

There is no central server, account system, or cloud relay. Each process owns one discovery service, one control listener, and creates a transfer service per transfer.

## Layer responsibilities

| Layer | File(s) | Responsibility |
|-------|---------|----------------|
| View | `Views/MainWindow.xaml(.cs)`, `Views/IncomingTransferDialog.xaml(.cs)` | Peer list, file picker, progress bar, activity log, accept/reject prompt. Code-behind is intentionally minimal. |
| ViewModel | `ViewModels/MainViewModel.cs` | Starts services, binds observable state, opens file dialog, dispatches UI updates, orchestrates send/receive and checksum verification. |
| Discovery | `Networking/DiscoveryService.cs` | Broadcasts and parses UDP heartbeats, maintains a thread-safe peer registry, evicts stale peers. |
| Control | `Networking/ControlService.cs` | Accepts TCP control connections, sends file requests, frames JSON envelopes, returns accept/reject. |
| Transfer | `Networking/TransferService.cs` | Splits a file into byte ranges, serves/reads those ranges over parallel TCP sockets, reports byte-level progress. |
| Protocol | `Protocol/MessageModels.cs` | JSON-serialized heartbeat and control payloads plus message-type constants. |
| Utilities | `Utils/ChecksumHelper.cs`, `Models/User.cs` | Streamed SHA-256/human-readable sizes; bindable peer model. |

## 1. Peer discovery

- **Transport:** UDP broadcast to `255.255.255.255:45678` using `UdpClient` with `EnableBroadcast`.
- **Heartbeat:** JSON with `name`, `ip`, `listeningPort`, and a per-process `uniqueSessionId` GUID, sent every **5 seconds**.
- **Registry:** `ConcurrentDictionary<Guid, User>` keyed by session GUID. A GUID that matches the local session is ignored, so two instances on one machine can discover each other while a process never sees itself. A heartbeat refreshes `LastSeen` and the advertised name/IP/port.
- **Expiry:** a sweep every 5 seconds removes peers whose `LastSeen` is older than **15 seconds** and raises `PeersChanged` so the UI can rebind the list.
- **Local IP:** the first non-loopback IPv4 address on an up interface is advertised; it falls back to `127.0.0.1`.

**Design note:** UDP broadcast is connectionless and best-effort. No discovery acknowledgement is expected; a peer is considered online purely from recent heartbeats. This keeps startup automatic but ties discovery to a shared broadcast domain.

## 2. Control channel

- The listener binds `IPAddress.Any` to a random port in **40000–49999**, announced in each heartbeat.
- Each control message is framed as: `[4-byte little-endian length][UTF-8 JSON]`. `ReadExactAsync` handles partial reads; frames over **10 MB** are rejected.
- The JSON envelope has `type` and `payload` (the payload is itself a JSON string). Types: `file_request`, `file_accept`, `file_reject`, `transfer_complete`, `error`.
- A `file_request` carries filename, size, SHA-256 hex, and the sender's chosen data port. The receiver shows a modal dialog; accept replies with a port, reject replies with a reason.
- `TCP_NODELAY` is enabled on data sockets; control connections use the default TCP behavior.

**Implementation caveat:** `ControlService` generates a receiver-side port in the `FileAcceptPayload`, but `MainViewModel` currently ignores that field. Both sides use `FileRequestPayload.TransferPort` for data: the sender listens there and the receiver connects there. The accept payload should be reconciled with this behavior in a future protocol revision.

## 3. Data transfer

- `ComputeChunks(fileSize)` creates **up to 4** contiguous ranges. The nominal chunk size is **8 MB**; the actual number of ranges is `min(4, ceil(size / 8 MB))` and each range is evenly sized with the remainder distributed to the first ranges.
- The sender listens on the agreed TCP port. Each accepted connection is assigned one range; the receiver opens all connections in parallel and seeks each `FileStream` to its range offset.
- I/O uses **256 KB buffers**, asynchronous `FileStream` reads/writes, and `Interlocked.Add` for a shared byte counter. Ranges do not overlap, so the pre-allocated destination file needs no locks per write.
- Socket send/receive buffers are **64 KB** and `NoDelay` is enabled.
- The receiver writes to `<destination>.tmp` with the final length pre-set, then deletes any existing destination and renames the temp file only after every stream completes. This avoids exposing a partially written file under the final name.
- The UI enforces a **5 GB** maximum file size.

**Design note:** parallel streams help saturate Wi-Fi links where a single TCP flow often underutilizes available bandwidth. The fixed geometry is predictable and easy to reason about; it is not adaptive to link speed or receiver disk performance.

## 4. Integrity verification

- The sender computes a streamed SHA-256 hash of the whole file before requesting the transfer.
- The hash travels in the `file_request` payload.
- After the rename, the receiver recomputes SHA-256 on the final file and compares it with the requested value. Success or mismatch is logged in the activity panel.
- Hashing uses 256 KB buffers and `System.Security.Cryptography.SHA256`, keeping memory usage constant even for 5 GB files.

SHA-256 here is an **accidental-corruption check**, not an authenticity guarantee: the request is unauthenticated, so an active attacker could replace both file and digest.

## 5. Threading and UI

- Discovery and control callbacks arrive on background threads. `MainViewModel` marshals peer-list, progress, status, and log changes through `Application.Current.Dispatcher`.
- Incoming requests show `IncomingTransferDialog` on the dispatcher and are awaited before replying to the control channel.
- Receiving runs in a background task so the UI stays responsive while progress is marshalled to the dispatcher.
- `RelayCommand` wraps an async delegate with `async void Execute`; WPF's `CommandManager.RequerySuggested` refreshes `CanSend`.

## Limitations

The following are **explicit scope decisions for v1.0**, not oversights:

1. **No encryption.** Control messages and file bytes travel as plaintext TCP. Do not use on untrusted or hostile networks.
2. **No resume.** There is no chunk manifest or offset checkpoint. An interrupted transfer restarts from byte zero; the `.tmp` file is not reused.
3. **Single transfer at a time in the UI.** `MainViewModel` uses a single `_isBusy` flag and one shared progress display, even though `TransferService` instances could technically run concurrently.
4. **Flat-LAN assumption.** Discovery uses limited broadcast and local IP addresses. It does not traverse routers, NAT, VPNs, or VLAN boundaries, and AP/client isolation will block peer visibility.
5. **No peer authentication.** A display name and GUID identify a session but do not prove identity; any peer on the LAN can request or accept transfers.
6. **Port-based discovery.** Random high ports must be allowed by host firewalls; there is no port negotiation fallback beyond the documented ranges.
7. **Failure cleanup is minimal.** If a transfer fails or the hash mismatches, the temporary/final file is left in place with a warning in the log rather than being automatically deleted.
8. **Name collisions** are handled by appending a timestamp to the destination filename, not by prompting the user.
9. **UI cancellation tokens are not wired.** Service APIs accept `CancellationToken`, but the current UI passes `CancellationToken.None`.
10. **Test coverage is limited.** The repository currently has only a Vitest smoke test for the documentation site; there are no automated tests for framing, chunking, or checksums.

## Performance reasoning

| Choice | Rationale | Cost |
|--------|-----------|------|
| 4 parallel TCP streams | Better utilization of shared wireless links | More sockets and out-of-order completion; no fairness control |
| 8 MB chunks | Enough work per stream to amortize connection setup | Small files create fewer streams; chunk size is not tuned to RTT |
| 256 KB buffers | Fewer syscalls than 4–8 KB buffers, modest memory per stream | ~1 MB of buffer memory across 4 streams |
| Pre-allocated destination | Avoids repeated file growth and fragmentation | Requires free space equal to the full file size, checked before accept |
| Streamed SHA-256 | Integrity without loading the file into RAM | Two full disk reads of the file per transfer (send + receive) |

## Future work

- `SslStream` encryption with a trust-on-first-use fingerprint or explicit pairing code
- Resumable transfers with per-chunk manifests and offset acknowledgement
- A transfer queue and per-transfer progress rows
- Adaptive chunk/stream counts from measured throughput
- Optional gzip compression for compressible file types
- A rendezvous service or mDNS for cross-subnet discovery
- Protocol/framing integration tests and simulated two-peer harness

For user-facing setup instructions, see the [repository README](../README.md) and the [desktop app README](../desktop/LanTransfer/README.md).
