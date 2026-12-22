# LAN Transfer Buddy — Windows WPF Application

A polished peer-to-peer file transfer app for Windows 10/11. Devices on the same Wi-Fi or LAN find each other automatically — no account, no server, no cloud — and files are streamed directly between them with a v2 pull-scheduled TCP engine (plus an opt-in **Turbo mode** for more persistent connections and deeper pipelining), resumed after drops, and verified on both ends with a Merkle root.

> Folder and namespace are still `LanTransfer` for compatibility; the product/UI name is **LAN Transfer Buddy**.

Since 2.2 the transfer engine lives in the portable **`src/LanTransfer.Core`** library (`net8.0`), shared by this WPF app and **`src/LanTransfer.Cli`** — a cross-platform `ltb` command-line client published for Linux x64 in the same GitHub Release. The CLI covers the same functionality: discovery, send, accept/decline, resume, Merkle verification, Turbo mode, cancel, speed diagnostics and saved settings (`~/.config/LanTransferBuddy/settings.json` on Linux). Run `ltb --help` or see the [root README](../../README.md#download) for usage.

---

## Screenshots

| Light mode | Dark mode |
|---|---|
| ![LAN Transfer Buddy in XP light mode](../../docs/screenshots/app-light.png) | ![LAN Transfer Buddy in minimal dark mode](../../docs/screenshots/app-dark.png) |

| Incoming file prompt | Transfer complete — Merkle verified |
|---|---|
| <img src="../../docs/screenshots/app-incoming-dark.png" width="420" alt="Incoming file prompt in dark mode"/> | <img src="../../docs/screenshots/app-transfer-dark.png" width="420" alt="Completed transfer verified on both devices, in dark mode"/> |

| Settings dialog — light | Settings dialog — dark |
|---|---|
| <img src="../../docs/screenshots/app-settings.png" width="420" alt="Settings dialog in light mode"/> | <img src="../../docs/screenshots/app-settings-dark.png" width="420" alt="Settings dialog in dark mode"/> |

More (including the landing page) in the [root README](../../README.md#screenshots).

---

## Features

- **Zero-config discovery** — UDP heartbeat broadcast every 2 s on port `45678`; peers expire after 15 s without a heartbeat. Directed subnet broadcasts are sent alongside `255.255.255.255`, and new peers trigger an immediate announcement so both sides see each other within a second. Two instances on the same PC also work.
- **Real-time device list** — names, IP addresses and ports update in place, so the selected device is never lost while heartbeats arrive.
- **Pull-scheduled block transfer (v2, protocol `LTB2`)** — the receiver pulls 1 MiB blocks by index with two pipelined requests in flight per connection, starting at 4 persistent TCP streams and ramping to 8 only while throughput still grows. Pooled buffers, positioned `RandomAccess` reads/writes, write + SHA-256 overlapped per block, no pre-hash pass, no per-chunk flushes. Sender connections hold two buffers so the next requested block is read from disk while the current one is written and hashed. Max file size 1 TiB.
- **Turbo mode (2.1, opt-in in Settings)** — widens the receiver to 8→16 persistent streams with four requests in flight per stream and a faster ramp (150 ms, +4 streams while throughput grows ≥ 10 %). Receiver-side only, so any 2.0+ sender serves it with no protocol change. Off by default: on loopback, Standard (4→8, pipeline 2) beat Turbo (median 1164 vs 969 MiB/s), and explicit socket buffers were dropped; Turbo targets high-latency or lossy Wi-Fi/Ethernet where per-flow windows limit throughput and still needs real-hardware validation. Logs note `in Turbo mode` when active.
- **Inline Merkle integrity** — every block is hashed while it streams; both sides compute `SHA-256(blockHash₀ ‖ blockHash₁ ‖ …)` and the sender sends a verdict only if the receiver's root matches its own. A mismatch discards the file and flags both sides.
- **Resume after interruption** — a failed receive keeps `.{name}.{fileId[..16]}.ltbpart` and `.ltbmeta` (per-block hashes). Re-offering the same file resumes: the receiver re-hashes its partial blocks, the sender re-hashes every claimed block in parallel and rejects the manifest if the source changed, then only missing blocks cross the network. Cancelling deletes the partial.
- **Safe by design** — every incoming request is validated; filenames are reduced to safe leaf names (no path traversal, no reserved device names, invalid characters replaced); existing files are never overwritten (auto-renamed `name (1).ext`); free disk space is checked before the prompt; downloads are written to a temporary file and moved into place only after all bytes arrive; corrupt files are discarded; cancelled transfers delete their partial data.
- **Protocol version negotiation** — `file_request` carries `ProtocolVersion = 2` and a `FileId`; `file_accept` echoes the version. Older senders are declined by a 2.0+ receiver and a newer sender refuses older receivers with a clear message, so both devices need 2.0 or newer (2.0 and 2.1 interoperate).
- **Windows XP minimal UI with light & dark mode** — custom XP "Luna" window frames and title bars, Tahoma typography, beveled buttons, classic segmented green progress bar, and a rounded group-box layout. Toggle themes from **Dark mode / Light mode** in the header, or open **Settings** to change your display name, theme (with live preview), **Turbo mode**, and see where received files and preferences are stored. The choices are remembered in `%APPDATA%\LanTransferBuddy\settings.json`, and dialogs update live. Includes a display-name dialog, an accept/decline dialog with sender and destination details, progress bar with live speed, status states, one-click Downloads folder, auto-scrolling activity log, and a Cancel button.
- **Easy to install** — one-click installer (shortcuts, firewall rule, uninstaller) or a single-file portable exe, both self-contained and published automatically to [GitHub Releases](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest). Custom app icon included.
- **Predictable concurrency** — one transfer at a time; other incoming requests while busy are politely declined with a reason.
- **Tested** — a dependency-free loopback test suite (13 groups) exercises discovery, the control protocol, block/Merkle math, transfers from 0 B to 33 MB, single-stream pipelining, the Turbo preset (16 streams, pipeline 4) plus settings persistence, cancellation cleanup, garbage connections, resume (normal, tampered partial, changed source) and a full end-to-end flow. `tools/LanTransfer.Bench` measures throughput on loopback and sweeps stream/pipeline/socket-buffer settings; numbers and method are in [`docs/SPEED-v2.md`](../../docs/SPEED-v2.md).

---

## Quick Start

### Install on any computer (no tools needed)

Grab a ready-made build from the [Releases page](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest). Both downloads are **self-contained** — they do not need .NET or anything else installed.

| | Installer (recommended) | Portable |
|---|---|---|
| **Download** | [LanTransferBuddy-Setup.exe](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransferBuddy-Setup.exe) | [LanTransfer.exe](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransfer.exe) (or [.zip](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransferBuddy-portable-win-x64.zip)) |
| **Setup** | Double-click the installer and follow the wizard (~20 s) | Nothing to install — save it anywhere (even a USB stick) and double-click |
| **Shortcuts** | Start Menu + Desktop | None |
| **Firewall** | Rule for private networks added automatically | Windows prompts on first launch — allow on **Private networks** |
| **Uninstall** | Settings → Apps → LAN Transfer Buddy → Uninstall (also removes the firewall rule) | Just delete the exe |

**Requirements:** 64-bit Windows 10 (version 1809 or newer) or Windows 11. Builds are unsigned, so SmartScreen may say *"Windows protected your PC"* — click **More info → Run anyway**.

To update, run the newer installer (it upgrades in place) or replace the portable exe.

### Using it

1. Run the app on two computers connected to the **same Wi-Fi network, hotspot or LAN subnet**.
2. Choose a display name (pre-filled from the last one used, or your Windows user name). Optionally open **Settings** and tick **Turbo mode** on the receiving PC for 8→16 streams and pipeline 4.
3. Within about 2–4 seconds each computer shows the other under **Nearby devices**.
4. On Machine A: select the other device, click **Select file & send…**, and pick a file.
5. On Machine B: the **Incoming file** dialog shows who is sending what, how big it is, and where it will be saved. Press **Enter / Accept** or **Decline / Esc**.
6. Progress appears on both machines with live speed and ETA. When finished, Machine B has the file in `Downloads`, both sides compare the Merkle root, and Machine A shows *Delivered ✓ — Merkle hash verified on both devices* while Machine B shows *Received ✓ — integrity verified*. If the link drops, send the same file again and it resumes from the last block.

### Trying it on one computer

Just launch the app twice (for example two shortcuts with `--name Alice` and `--name Bob`, or `LanTransfer.exe --name "Bob"` from a terminal). Both instances bind the discovery port with `SO_REUSEADDR`, discover each other, and can send files back and forth. This is a great way to test before using two machines.

### Build from source

To build it yourself you need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (or newer). Run these from the repository root:

```powershell
# Run directly from source
dotnet run --project src/lan-transfer-source

# Quick Release exe (framework-dependent; output in src/lan-transfer-source/bin/Release/net8.0-windows)
dotnet build src/lan-transfer-source -c Release

# Self-contained single-file exe (no .NET needed on target PCs)
# output: release\publish\LanTransfer.exe (~69 MB)
dotnet publish src/lan-transfer-source -c Release -r win-x64 -o release\publish

# Linux CLI: cross-platform build and self-contained linux-x64 binary
dotnet run --project src/LanTransfer.Cli -- --help
dotnet publish src/LanTransfer.Cli -c Release -r linux-x64 -o release\linux

# One-shot build: tests + single-file exe + portable zip + Linux CLI (+ installer if Inno Setup 6 is installed)
.\build-release.ps1

# Same, but fail if Inno Setup 6 (ISCC.exe) is missing so the installer is guaranteed
.\build-release.ps1 -Installer

# Loopback benchmark: Standard vs Turbo, or sweep tuning knobs
dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 512 --runs 5
dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 512 --runs 5 --turbo
dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 512 --runs 3 --streams 16 --pipeline 4
```

Publishing in Release with a runtime identifier (`-r win-x64`) automatically enables the single-file self-contained defaults in `LanTransfer.csproj` (compression, embedded native libraries, no loose files). The installer script is [`installer/LanTransferBuddy.iss`](../../installer/LanTransferBuddy.iss); it installs the self-contained exe, creates Start Menu/Desktop shortcuts, adds the Windows Firewall rule for private networks, and registers an uninstaller. GitHub Actions ([`.github/workflows/release.yml`](../../.github/workflows/release.yml)) runs the tests, builds the portable exe and installer on every push to `main`, and creates or updates the GitHub Release matching the `<Version>` in `LanTransfer.csproj` — bump that version to publish the next release.

`--name "Alice"` skips the startup name prompt (also works with the portable exe); change the display name or theme later from **Settings** in the header.

---

## Firewall Configuration

| Protocol | Port           | Purpose                                              |
|----------|----------------|------------------------------------------------------|
| UDP      | `45678`        | Peer discovery (broadcast heartbeats)                |
| TCP      | `40000–49999`  | Control channel (offer, accept/reject, verification) |
| TCP      | ephemeral      | Data streams — the sender binds an OS-assigned port and advertises it in the request |

The installer adds a Windows Firewall rule named **LAN Transfer Buddy** for the app on private networks, so an installed copy normally never sees a firewall prompt. With the portable exe (or a local build), Windows Defender Firewall asks on first launch — allow it on **Private networks**. To add rules manually (run PowerShell as Administrator):

```powershell
# Allow the program (recommended — covers discovery, control and the ephemeral data port)
New-NetFirewallRule -DisplayName "LAN Transfer Buddy" -Direction Inbound -Program "C:\path\to\LanTransfer.exe" -Action Allow -Profile Private

# Or allow by port instead
netsh advfirewall firewall add rule name="LAN Transfer Buddy - Discovery" dir=in action=allow protocol=UDP localport=45678
netsh advfirewall firewall add rule name="LAN Transfer Buddy - Control"   dir=in action=allow protocol=TCP localport=40000-49999
netsh advfirewall firewall add rule name="LAN Transfer Buddy - Data"      dir=in action=allow protocol=TCP localport=49152-65535
```

> Tip: college and guest Wi-Fi networks often enable *client/AP isolation*, which blocks device-to-device traffic entirely. If devices never see each other, try a phone hotspot or a normal home router — no app setting can bypass isolation.

---

## Testing

The test project lives outside the WPF project so it does not ship inside the app:

```powershell
dotnet run --project tests/LanTransfer.Tests -c Release
```

It runs the real services over loopback and prints a PASS/FAIL line per area:

- SHA-256 known vectors, streaming progress overload, size formatting
- 1 MiB block planning for 0 B … 1 TiB, and Merkle root determinism/change detection
- Control channel accept / reject, protocol version 2 negotiation and verification ack fields (`ControlPort`, `Checksum`, `ProtocolVersion`)
- Transfers at 0 B, 1 B, 513 B, 100 KB, 2 MiB, 2 MiB + 1, 8 MB, 8.01 MB and 33 MB — byte-exact comparison, progress reaching 100 %, sender and receiver Merkle roots equal
- Single-stream pipelined transfer
- Turbo preset: `EnableTurbo()` values (8→16, pipeline 4, OS socket buffers), a 40 MB transfer over 16 connections with matching Merkle roots, and `TurboMode` save/load round-trip
- Mid-transfer cancellation and pre-cancelled receives leave no files or partial leftovers
- Garbage and silent connections cannot corrupt or stall a transfer
- Resume: partial and metadata kept, claimed blocks validated by the sender, transfer completes byte-exact
- Resume with tampered partial blocks: the receiver re-hashes on disk and re-fetches them
- Resume after the source changed in the middle: the sender rejects the stale manifest and everything is re-fetched
- Two local discovery instances find each other, propagate a rename, and drop a peer after expiry
- Full end-to-end flow: offer → accept → transfer → Merkle root → sender verdict, plus busy rejection

The suite takes roughly 20 seconds (about 15 s of that is waiting for a disposed peer to expire).

---

## How It Works

```
Alice (sender)                                      Bob (receiver)
--------------                                      --------------
UDP broadcast heartbeat  ─────────────────────────▶  45678  (and Bob broadcasts too, both directions)
                                        ◀─────────

ControlService : listening ;  SendFileRequestAsync ──▶ ControlService : HandleClientAsync
  1. compute FileId (size, mtime, first/last 1 MB)        validate request (ProtocolVersion ≥ 2), ask user
  2. bind FileSender listener + StreamsUsed tracking      dialog shows sender/file/size/destination
  3. TCP file_request {name,size,protocolVersion,  ─▶
     fileId,dataPort,...}
                                       ◀──────────────  TCP file_accept {dataPort, protocolVersion}  or file_reject {reason}
  4. FileSender.SendAsync()                               FileReceiver.ReceiveAsync() (background)
       accept coordinator + workers                          coordinator: "LTB2" + manifest of blocks it already has
       validate resume manifest in parallel                  sender replies 0 (accepted) or 1 (rejected → fresh)
       serve requested blocks via positioned reads           workers: pull int32 blockIndex, 2 in flight each
       from pooled 1 MiB buffers with double-buffered  ──▶   (Turbo: 4 in flight); write at offset + hash inline
       read-ahead; hash while the block is written           adaptive 4→8 streams (Turbo: 8→16); .ltbpart/.ltbmeta
  5. senderRoot = its Merkle root                         receiverRoot = its Merkle root
                                       ◀──────────────  TCP transfer_complete {success, checksum: receiverRoot, controlPort}
  6. compare roots; reply verdict  ───────────────────▶   compare verdict; show verified or discard on mismatch
     UI: "Delivered ✓ — Merkle hash verified on both devices"   UI: "Received ✓ — integrity verified"
```

### Protocol

- **UDP discovery (`45678`)** — heartbeat JSON: `{ "name", "ip", "listeningPort", "uniqueSessionId" }`. Receivers ignore their own session id and trust the datagram's source address (with a bridge for the loopback copy Windows delivers on the same machine).
- **TCP control (`40000–49999`, random free port)** — 4-byte little-endian length prefix + UTF-8 JSON `{ "type", "payload" }`. Message types: `file_request`, `file_accept`, `file_reject`, `transfer_complete`, `error`. Control messages are capped at 1 MB and initial reads time out after 15 s. `file_request` carries `ProtocolVersion` and `FileId`; `file_accept` echoes `ProtocolVersion`; `transfer_complete` carries `Checksum` (Merkle root) and `ControlPort` so the peer can reply with a verdict. Absent/older `ProtocolVersion` values are rejected with an "update to 2.0" message.
- **Data channel (`LTB2`, ephemeral TCP bound by the sender before the offer)** — handshake `"LTB2"` + role byte (`0` coordinator, `1` worker); coordinator sends `int32 count` then `count × (int32 blockIndex, 32-byte SHA-256)` as its resume manifest; sender answers `0` (accepted) or `1` (rejected, start fresh). Every connection then loops `receiver → int32 blockIndex`, `sender → exact block bytes`. Blocks are 1 MiB and static per transfer. **Standard:** 2 pipelined requests per connection, 4 streams ramping by 2 up to 8 every 250 ms while throughput grows ≥ 5 %. **Turbo** (receiver-side preset, no wire change): 4 requests in flight, 8 streams ramping by 4 up to 16 every 150 ms while throughput grows ≥ 10 %, OS-managed socket buffers. The sender buffers two blocks per connection and reads the next already-requested block while the current one is written and hashed; out-of-range block indices drop that connection, a zero-entry manifest always starts fresh, and a non-empty resume manifest is accepted at most once per transfer.
- **Integrity** — `MerkleRoot = SHA-256(concat(per-block SHA-256 hashes))`; both ends compute it while streaming, the receiver reports it in `transfer_complete`, and the sender replies with a positive or negative verdict. A mismatch deletes the received file.
- **Resume files** — `.{safeName}.{first16OfFileId}.ltbpart` and `.ltbmeta` live next to the destination; the partial is renamed into place on completion and both are removed on success. Failed transfers keep them for the next offer of the same file; Cancelled transfers remove them.
- **Diagnostics** — `SpeedDiagnostics.Analyze` logs throughput as a percentage of the detected link speed with hints for 2.4 GHz Wi-Fi, under-used wired links and VPN adapters.

### Why the original version could not transfer

- `ControlService.OnFileRequestReceived` used invalid C# (`Func<string senderName, ...>`), so the project did not compile at all.
- The sender only started its data listener *after* the receiver had been told to accept, so the receiver normally connected before the listener existed and the transfer failed with connection refused. The listener is now bound **before** the offer is sent, and connections simply wait in the TCP backlog.
- The accepted port generated by the receiver was ignored by the sender; chunk streams had no way to identify their range, so a reordered connection corrupted the file. The receiver now sends a 4-byte chunk index on each stream and the sender serves exactly that range.
- The device list was cleared and re-added on every heartbeat, wiping the user's selection every couple of seconds.
- The receiver hosted the dialog callback on the control thread without a timeout and combined `Downloads` with an unsanitised peer-supplied path; paths and filenames are now validated and the UI work is marshalled to the dispatcher.

---

## Project Structure

```
src/LanTransfer.Core/                   Portable net8.0 transfer engine (shared by app, CLI, tests, bench)
├── LanTransfer.Core.csproj
├── Models/User.cs                      Peer model with avatar initials
├── Protocol/MessageModels.cs           Wire messages, JSON options, limits
├── Utils/
│   ├── ChecksumHelper.cs               Streaming SHA-256 + size formatting
│   ├── SpeedDiagnostics.cs             Post-transfer link/speed hints
│   ├── AppSettings.cs                  Display name, theme, Turbo flag in settings.json
│   └── TransferRules.cs                Shared filename sanitising, validation, unique names
└── Networking/
    ├── NetworkHelper.cs                Local IP choice + broadcast targets
    ├── DiscoveryService.cs             UDP heartbeat send/receive, expiry, rename
    ├── ControlService.cs               TCP control listener/client, framing
    ├── TransferProtocol.cs             LTB2 constants, block math, Merkle root, FileId, buffer pool
    ├── FileSender.cs                   Pull-based v2 sender: manifest validation, pipelined reads
    └── FileReceiver.cs                 Pull scheduler, adaptive streams, resume, Merkle root

src/lan-transfer-source/                Windows WPF app (net8.0-windows), references Core
├── LanTransfer.csproj                  WPF app + single-file publish defaults
├── Assets/app.ico                      App / installer icon
├── App.xaml / App.xaml.cs              Shared XP styles, startup and name prompt
├── Themes/Light.xaml, Dark.xaml        XP Luna light palette and minimal dark counterpart
├── Utils/ThemeManager.cs               Runtime swap between Light.xaml and Dark.xaml
├── ViewModels/MainViewModel.cs         MVVM orchestration, progress, incoming dialogs
└── Views/
    ├── MainWindow.xaml(.cs)            Main UI
    ├── NameDialog.xaml(.cs)            Startup / rename display-name dialog
    ├── SettingsDialog.xaml(.cs)        Display name, light/dark preview, Turbo mode, storage paths
    └── IncomingTransferDialog.xaml(.cs) Accept / decline incoming file

src/LanTransfer.Cli/                    Cross-platform CLI (net8.0), published as ltb
├── Program.cs                          Arg parsing, send/receive/peers/settings modes, interactive shell
├── CliSession.cs                       Transfers, offers, resume, Turbo, Merkle verdict handshake
└── ConsoleUi.cs                        Log output, progress line, prompts, optional ANSI color

tests/LanTransfer.Tests/                Console test harness, net8.0, no external packages
tools/LanTransfer.Bench/                Loopback throughput benchmark
installer/LanTransferBuddy.iss          Inno Setup installer script (shortcuts, firewall rule, uninstaller)
build-release.ps1                       Local release build: tests, exe, zip, Linux CLI, installer
.github/workflows/release.yml           CI: core tests on Windows + Ubuntu, exe + installer + Linux CLI, release
```

---

## Known Limitations

- One transfer at a time (incoming requests while busy are declined with a reason).
- **2.0 or newer on both ends** — protocol `LTB2` is not backward compatible with 1.x; mixed-version transfers are refused with a clear message. 2.0, 2.1 and 2.2 (including the Linux CLI) interoperate.
- No pause/resume buttons: resume happens when a failed/interrupted transfer is offered again. **Cancel** deletes the partial file.
- No transfer queue, multiple simultaneous transfers, folder drag-drop packing or live speed graph yet.
- **Turbo mode is opt-in and unverified on real hardware** — loopback benchmarks favored Standard, and explicit socket buffers were dropped; test Turbo on your own Wi-Fi/Ethernet link before relying on it.
- No transport encryption or authentication. Anyone on the same network can *offer* a file, and each offer requires explicit acceptance; only use it on networks you trust.
- Multipath local-address binding is present but only does anything on a receiver with multiple IPv4 addresses on the sender's subnet; it is untested on real dual-NIC hardware.
- Real Wi-Fi/LAN link-speed targets have not been benchmarked here — only loopback numbers are recorded in [`docs/SPEED-v2.md`](../../docs/SPEED-v2.md).
- Discovery works on a single broadcast domain (flat LAN / hotspot); there is no NAT traversal or cross-subnet routing.
- The WPF interface is Windows-only. The transfer engine is portable .NET 8 and ships as a Linux CLI (`ltb-linux-x64`, x64); macOS is not officially built or tested.

### Possible next steps

- Pause/Resume buttons, transfer queue with multiple simultaneous files, folder drag-drop packing
- Live speed graph and a benchmark comparison of Standard vs Turbo against `iperf3` on real Wi-Fi/Ethernet hardware
- Revisit zstd per-block compression and RaptorQ/FEC only if real hardware benchmarks show a win on lossy Wi-Fi
- Optional TLS (`SslStream`) with a short pairing code
- Tray notifications when a transfer finishes while the window is minimised
