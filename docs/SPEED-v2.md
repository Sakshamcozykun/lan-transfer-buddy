# LAN Transfer Buddy 2.0 / 2.1 — speed notes

The `v2-speed` work replaced the v1 transfer data plane with a pull-scheduled,
pipelined TCP engine and added resume plus inline Merkle verification; it shipped as
**2.0.0** with protocol `LTB2`. The `v2-turbo` follow-up ships as **2.1.0** and adds
sender read-ahead/overlap plus an opt-in receiver-side **Turbo mode** (8→16 streams,
pipeline 4). Protocol and integrity checks are unchanged. **2.2.0** adds the Linux CLI
and moves the engine unchanged into the portable `LanTransfer.Core` library; the
numbers below were recorded on Windows before that split and apply to the same engine
code used by the CLI.

> Note: the benchmark's "Streams" column counts authenticated data connections,
> including the coordinator connection (so Standard's 4 workers + coordinator shows 5+).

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

# 2.1: Turbo preset and tuning knobs
dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 512 --runs 5 --turbo
dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 512 --runs 3 --streams 16 --pipeline 4
dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 512 --runs 3 --streams 8 --pipeline 4 --sockbuf 2
```

Tuning flags: `--turbo` applies the preset, then `--streams N` (fixed N streams),
`--init N`, `--max N`, `--pipeline N` and `--sockbuf MB` (0 = OS default) override it.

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

### v2.1 (`v2-turbo`), 512 MiB, 5 runs, Standard (4→8, pipeline 2, sender overlap)

| Run | Seconds | MiB/s | MB/s | CPU % | Alloc (MB) | Streams | Merkle OK |
|---|---|---|---|---|---|---|---|
| 1 | 0.487 | 1052.3 | 1103.4 | 527 | 21.9 | 6 | yes |
| 2 | 0.440 | 1163.7 | 1220.2 | 582 | 0.8 | 6 | yes |
| 3 | 0.375 | 1365.6 | 1431.9 | 696 | 0.8 | 6 | yes |
| 4 | 0.403 | 1271.5 | 1333.2 | 718 | 0.8 | 6 | yes |
| 5 | 0.569 | 900.0 | 943.7 | 533 | 2.9 | 6 | yes |

Median 1163.7 MiB/s, best 1365.6 MiB/s (1431.9 MB/s).

### v2.1 (`v2-turbo`), 512 MiB, 5 runs, Turbo (8→16, pipeline 4, OS socket buffers)

| Run | Seconds | MiB/s | MB/s | CPU % | Alloc (MB) | Streams | Merkle OK |
|---|---|---|---|---|---|---|---|
| 1 | 0.528 | 968.9 | 1015.9 | 668 | 48.0 | 12 | yes |
| 2 | 0.529 | 968.1 | 1015.2 | 665 | 0.9 | 12 | yes |
| 3 | 0.470 | 1088.9 | 1141.8 | 807 | 2.0 | 12 | yes |
| 4 | 0.473 | 1082.6 | 1135.1 | 799 | 1.0 | 12 | yes |
| 5 | 0.966 | 530.2 | 555.9 | 401 | 1.0 | 12 | yes |

Median 968.9 MiB/s, best 1088.9 MiB/s (1141.8 MB/s). These two tables were measured
back-to-back in the same session; the machine was in a fast phase, so compare them
with each other, not with the earlier 2.0 table above.

### v2.1 (`v2-turbo`), 1024 MiB, 3 runs each

| Mode | Runs (MiB/s) | Median | Best | CPU % | Streams | Merkle OK |
|---|---|---|---|---|---|---|
| Standard (4→8, pipeline 2) | 946.4, 860.9, 1234.3 | 946.4 | **1234.3** | 523–650 | 6–8 | yes |
| Turbo (8→16, pipeline 4) | 692.1, 667.1, 399.0 | 667.1 | 692.1 | 259–486 | 12 | yes |

Same ordering as 512 MiB: Standard stays ahead on loopback, Turbo is the opt-in
preset for links where per-flow windows, not the local CPU, are the limit. Run 3 of
the Turbo set hit a slow phase of the shared laptop, which is a good illustration of
why a single run should not be trusted here.

### v2.1 A/B: sender read-ahead/overlap vs 2.0.0

Same session, 512 MiB, warm runs (2nd run of each invocation), alternating 2.0.0
(`main` @ `c3a5a4d`) and 2.1.0 Standard:

| Build | Warm runs (MiB/s) | Median |
|---|---|---|
| 2.0.0 | 1157.4, 1134.0, 1026.4, 1304.2 | 1157.4 |
| 2.1.0 Standard | 958.7, 799.7, 1170.0, 1327.6 | 1170.0 |

The sender's double-buffered read-ahead and overlapped hashing (applied to both
modes) is neutral on cached loopback, as expected; it is kept because it removes the
read→write→hash serialisation on disk-backed and high-latency links and costs no
throughput on loopback.

### v2.1 tuning sweeps and what Turbo became

Interleaved same-session sweeps (warm 512 MiB runs, 3 rounds per config):

| Config | Warm runs (MiB/s) | Median |
|---|---|---|
| Standard default (4→8 adaptive, p2, OS buffers) | 1099.1, 1313.5, 1369.3 | **1313.5** |
| Fixed 8 / p2 / OS | 1030.6, 1186.8, 1196.0 | 1186.8 |
| Turbo with explicit 2 MiB buffers | 1077.5, 1063.9, 1043.1 | 1063.9 |
| Turbo with OS buffers (8→16, p4) | 961.2, 1082.4, 1030.3 | 1030.3 |
| Fixed 16 / p4 / OS | 509.4, 599.0, 586.8 | 586.8 |

A second interleaved session agreed: Standard default median 1165.1, fixed 10
(994.9), fixed 12 (1023.9), fixed 8 / p4 (1032.6), adaptive 8→12 / p4 (806.2), Turbo
(837.4). Fixed 24 and 32 stream runs were worse still in the first matrix (for example
fixed 32 median 568.3, with some runs at 180–360 MiB/s). Explicit `--sockbuf 2`
results were noisy and never beat the OS default in matched pairs (fixed 8 / p4: 521,
284, 917 with 2 MiB buffers vs 828, 1145, 617 with OS buffers).

Decisions taken from those numbers:

- **Sender overlap kept** (neutral on loopback, structural win elsewhere).
- **Explicit socket buffers removed from Turbo**: no reproducible loopback gain, and
  setting a fixed `SO_RCVBUF` on Windows can disable receive-window autotuning. The
  `SocketBufferBytes` option remains for benchmarking only (0 = OS default everywhere).
- **Turbo kept as an opt-in preset** (Settings, default off): 8 initial → 16 max
  streams, pipeline 4, ramp every 150 ms by 4 while throughput grows ≥ 10 %, pool
  retention raised from 32 to 64 blocks. It lost to Standard on loopback and is
  intended for high-RTT or lossy Wi-Fi/Ethernet links where per-flow TCP windows
  cap throughput; that cannot be validated without real hardware, so Standard stays
  the default and Turbo is clearly labelled as unverified on real links.
- Fixed 16–32 stream counts are **not** used as a default or preset.

### Tuning notes (2.0 baseline)

- Block size was benchmarked at 2 MiB, 4 MiB and 1 MiB on 512 MiB. 1 MiB won
  (best 665 vs 630 vs 639 MiB/s) and gives finer resume granularity, so it stayed.
- Initial streams 4, ramp by 2 up to 8 every 250 ms while throughput grows ≥ 5 %:
  best runs used 6–8 connections (including the coordinator). CPU sits around 3–6
  cores, mostly SHA-256 on both ends plus copies in the loopback stack; a single-core
  SHA-256 microbenchmark on this machine did ~787 MiB/s, so hashing is a real but
  not sole cost (identical block hashes are computed independently on both sides).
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
  - 1 MiB blocks; Standard uses 2 pipelined requests in flight per connection and
    adaptive 4→8 streams; Turbo (receiver-side only) uses pipeline 4 and adaptive
    8→16 streams. The sender double-buffers each connection: while a block is written
    and hashed, the next already-arrived request's block is read from disk into the
    spare buffer. No wire change between 2.0 and 2.1.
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
| 3 | **Turbo mode (2.1):** opt-in receiver preset — 8→16 persistent streams, pipeline 4, faster ramp, sender read-ahead/overlap, Settings toggle persisted in `settings.json` | **Done as opt-in** (default off; lost to Standard on loopback, explicit socket buffers dropped; needs real Wi-Fi/Ethernet validation) |
| 3 | Wi-Fi Direct/Mobile Hotspot single-hop Turbo, zstd per-block compression, RaptorQ/FEC over UDP | **Dropped** (need real multi-NIC/Wi-Fi hardware to benchmark; not justified for LAN by the research reviewed) |
| 4 | Version 2.0.0 → **2.1.0**, docs, installer default, loopback tests for scheduler/resume/integrity/Turbo (13 groups) in CI | Done |

The CI workflow `.github/workflows/release.yml` runs the full 13-group loopback suite
before publishing, so the scheduler, resume, Merkle and Turbo checks gate every release.
