# LAN Transfer Buddy 2.0 — speed notes

This branch (`v2-speed`) replaces the v1 transfer data plane with a pull-scheduled,
pipelined TCP engine and adds resume plus inline Merkle verification. `main` (v1) is
untouched; the changes ship as **2.0.0** with protocol `LTB2`.

## What is measured here (and what is not)

All numbers below are **loopback (`127.0.0.1`) on one laptop**:

- AMD Ryzen 5 5625U, 6 cores / 12 threads, 2.3 GHz base
- SK hynix BC711 NVMe SSD, 512 GB
- Windows 11, .NET SDK 9.0.311, projects target `net8.0-windows`
- Sender and receiver run in the same process over TCP loopback; file source is a
  generated random file (so compression has nothing to exploit)

No real Wi-Fi, Ethernet, 2.5 GbE, 10 GbE or dual-NIC hardware was available for this
work. The plan's link-speed targets (fill 1 GbE, 2.5 GbE, 10 GbE, ≥90 % of `iperf3`
on Wi-Fi 6, etc.) are **not verified** by these numbers. Loopback measures the engine,
hashing cost, memory behaviour and the OS TCP stack only.

The machine was not isolated for benchmarking; run-to-run spread is large (see the v1
runs). Treat the numbers as ballpark, and rerun on your own hardware before quoting
them.

## How to reproduce

```powershell
# v2 benchmark (1024 MiB, 3 runs by default)
dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 1024 --runs 3

# smaller sweep
dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 512 --runs 5
```

The benchmark prints wall time, MiB/s, MB/s, process CPU % (one core = 100 %),
managed allocations, streams used and whether the sender and receiver Merkle roots
match. It also runs an `iperf3` loopback reference when `iperf3` is on `PATH`.

The v1 baseline was measured with a throw-away harness in the same environment that
compiles `main`'s `TransferService.cs` and `Program.cs` pair (old sender/receiver) with
the same 512 MiB random source file and the same timing method.

## Raw results

### v1 (`main` @ `1aed17c`), 512 MiB, 5 runs

| Run | Seconds | MiB/s | CPU % |
|---|---|---|---|
| 1 | 1.357 | 377.3 | 151 |
| 2 | 1.229 | 416.7 | 163 |
| 3 | 2.048 | 250.0 | 82 |
| 4 | 2.292 | 223.3 | 68 |
| 5 | 2.663 | 192.2 | 58 |

Earlier 3-run session on the same harness: 348.0, 391.8, 167.7 MiB/s. The spread is
the machine, not a code change; v1 always pays a full SHA-256 pre-hash pass before
the first byte moves.

### v2 (`v2-speed`), 512 MiB, 5 runs, 1 MiB blocks

| Run | Seconds | MiB/s | MB/s | CPU % | Alloc (MB) | Streams | Merkle OK |
|---|---|---|---|---|---|---|---|
| 1 | 1.099 | 465.9 | 488.5 | 327 | 19.1 | 8 | yes |
| 2 | 0.634 | 807.2 | 846.4 | 547 | 0.9 | 6 | yes |
| 3 | 0.999 | 512.3 | 537.2 | 374 | 0.9 | 8 | yes |
| 4 | 0.581 | 881.4 | 924.2 | 581 | 0.9 | 6 | yes |
| 5 | 1.454 | 352.1 | 369.2 | 212 | 4.0 | 8 | yes |

Median 512.3 MiB/s, best 881.4 MiB/s (924.2 MB/s).

### v2 (`v2-speed`), 1024 MiB, 3 runs, 1 MiB blocks

| Run | Seconds | MiB/s | MB/s | CPU % | Alloc (MB) | Streams | Merkle OK |
|---|---|---|---|---|---|---|---|
| 1 | 1.363 | 751.2 | 787.7 | 509 | 26.0 | 8 | yes |
| 2 | 1.518 | 674.4 | 707.1 | 474 | 1.9 | 8 | yes |
| 3 | 1.325 | 772.6 | 810.1 | 523 | 1.9 | 6 | yes |

Best 772.6 MiB/s (810.1 MB/s). Run 1 includes cold page-cache reads; managed
allocations settle at ~1–2 MB per run once the 32-buffer block pool is warm.

### Tuning notes

- Block size was benchmarked at 2 MiB, 4 MiB and 1 MiB on 512 MiB. 1 MiB won
  (best 665 vs 630 vs 639 MiB/s) and gives finer resume granularity, so it stayed.
- Initial streams 4, ramp by 2 up to 8 every 250 ms while throughput grows ≥ 5 %:
  best runs used 6–8 streams. CPU sits around 3–6 cores, mostly SHA-256 on both
  ends plus copies in the loopback stack; a single-core SHA-256 microbenchmark on this
  machine did ~787 MiB/s, so hashing is a real but not sole cost (identical block
  hashes are computed independently on both sides).
- `iperf3` was not installed on this machine, so no loopback `iperf3` reference is
  included.

## Protocol summary (`LTB2`)

- Control channel (unchanged framing, JSON over TCP `40000–49999`): `file_request`
  now carries `ProtocolVersion = 2` and a cheap `FileId` (SHA-256 of size, mtime,
  first 1 MB and last 1 MB); `file_accept` echoes `ProtocolVersion = 2`. A v2 receiver
  rejects older offers and a v2 sender refuses older receivers with a clear message.
- Data channel (ephemeral TCP owned by the sender, bound before the offer):
  - handshake `"LTB2"` + role byte (`0` coordinator, `1` worker)
  - coordinator sends the resume manifest: `int32 count`, then
    `count × (int32 blockIndex, 32-byte SHA-256)`; sender answers one byte
    (`0` accepted, `1` rejected → receiver restarts fresh)
  - every connection then loops: receiver sends `int32 blockIndex`, sender replies
    with the exact bytes of that block (`BlockLength`, no framing)
  - 1 MiB blocks, 2 pipelined requests in flight per connection, adaptive 4→8 streams
- Integrity: both sides hash every block while streaming and compute
  `MerkleRoot = SHA-256(concat(block hashes))`. The receiver sends
  `transfer_complete { success, checksum: receiverRoot, controlPort }`; the sender
  compares with its own root and replies with a verdict to the receiver's control
  port. Mismatch discards the file on the receiver.
- Resume: receiver writes `.{name}.{fileId[..16]}.ltbpart` + `.ltbmeta` (JSON with
  file id, name, size, block size and per-block hashes), saved every 500 ms and on
  failure. Before claiming blocks the receiver re-hashes them on disk; the sender
  re-hashes every claimed block in parallel and rejects the manifest if any differs
  (source changed). Rejected manifests restart cleanly; failed receives keep the
  partial, user-cancelled receives delete it.
- Limits: max file size lifted from 100 GB to 1 TiB; block count fits `int` for that
  size (1,048,576 blocks).

## Phase status

| Phase | Item | Status |
|---|---|---|
| 0 | Benchmark harness (`tools/LanTransfer.Bench`), old baseline recorded | Done |
| 1 | Pull-based block scheduler, adaptive streams, pipelined positioned I/O, pooled buffers, inline per-block SHA-256 + Merkle root, no pre-hash pass, 1 TiB cap, version negotiation | Done |
| 2 | Resumable transfers, pause-on-failure with partial retention, ETA in progress text, post-transfer `SpeedDiagnostics` | Done |
| 2 | Pause/Resume buttons, transfer queue, multiple simultaneous transfers, folder drag-drop packing, live speed graph | **Not implemented** (deferred; one transfer at a time, Cancel still discards partial) |
| 3 | App-layer multipath: worker connections bound round-robin to distinct local IPv4 addresses when the receiver has ≥2 on the sender's /24 | Scaffold done; no-op on single-NIC/loopback, unverified on dual-NIC hardware |
| 3 | Wi-Fi Direct/Mobile Hotspot "Turbo", zstd per-block compression, RaptorQ/FEC over UDP | **Dropped for 2.0** (need real multi-NIC/Wi-Fi hardware to benchmark; not justified for LAN by the research reviewed) |
| 4 | Version 2.0.0, docs, installer default, loopback tests for scheduler/resume/integrity (12 groups) in CI | Done on branch |

The CI workflow `.github/workflows/release.yml` runs the full 12-group loopback suite
before publishing, so the scheduler, resume and Merkle checks gate every release.
