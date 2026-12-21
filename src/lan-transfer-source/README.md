# LAN Transfer Buddy — Windows WPF Application

A polished peer-to-peer file transfer app for Windows 10/11. Devices on the same Wi-Fi or LAN find each other automatically — no account, no server, no cloud — and files are streamed directly between them over parallel TCP connections with SHA-256 verification on both ends.

> Folder and namespace are still `LanTransfer` for compatibility; the product/UI name is **LAN Transfer Buddy**.

---

## Screenshots

| Light mode | Dark mode |
|---|---|
| ![LAN Transfer Buddy in XP light mode](../../docs/screenshots/app-light.png) | ![LAN Transfer Buddy in minimal dark mode](../../docs/screenshots/app-dark.png) |

| Incoming file prompt | Transfer in progress |
|---|---|
| <img src="../../docs/screenshots/app-incoming-dark.png" width="420" alt="Incoming file prompt in dark mode"/> | <img src="../../docs/screenshots/app-transfer-dark.png" width="420" alt="Transfer in progress in dark mode"/> |

More (including the landing page) in the [root README](../../README.md#screenshots).

---

## Features

- **Zero-config discovery** — UDP heartbeat broadcast every 2 s on port `45678`; peers expire after 15 s without a heartbeat. Directed subnet broadcasts are sent alongside `255.255.255.255`, and new peers trigger an immediate announcement so both sides see each other within a second. Two instances on the same PC also work.
- **Real-time device list** — names, IP addresses and ports update in place, so the selected device is never lost while heartbeats arrive.
- **Parallel chunk transfer** — up to 4 TCP streams, balanced 8 MB target chunks, 256 KB I/O buffers, streaming I/O with constant memory use.
- **End-to-end integrity** — the sender hashes the file before offering it; the receiver hashes the saved file and reports the result back to the sender, so both sides show *checksum verified*.
- **Safe by design** — every incoming request is validated; filenames are reduced to safe leaf names (no path traversal, no reserved device names, invalid characters replaced); existing files are never overwritten (auto-renamed `name (1).ext`); free disk space is checked before the prompt; downloads are written to a `.part` file and moved into place only after all bytes arrive; cancelled or failed transfers delete partial data; corrupt files are discarded.
- **Windows XP minimal UI with light & dark mode** — custom XP "Luna" window frames and title bars, Tahoma typography, beveled buttons, classic segmented green progress bar, and a rounded group-box layout. Toggle themes from **Dark mode / Light mode** in the header; the choice is remembered, and dialogs update live. Includes a display-name dialog (remembered in `%APPDATA%\LanTransferBuddy\settings.json`), an accept/decline dialog with sender and destination details, progress bar with live speed, status states, one-click Downloads folder, auto-scrolling activity log, and a Cancel button.
- **Predictable concurrency** — one transfer at a time; other incoming requests while busy are politely declined with a reason.
- **Tested** — a dependency-free loopback test suite exercises discovery, the control protocol, transfers from 0 B to 33 MB, cancellation cleanup, garbage connections and a full end-to-end flow.

---

## Quick Start

### Prerequisites

- Windows 10 (1809+) or Windows 11, x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (includes the .NET 8 Desktop Runtime) — or just the .NET 8 Desktop Runtime to run a published build

### Run from source

From the repository root:

```powershell
dotnet run --project src/lan-transfer-source
```

Or build a Release executable:

```powershell
dotnet build src/lan-transfer-source -c Release
# output: src/lan-transfer-source/bin/Release/net8.0-windows/LanTransfer.exe
```

Other useful commands:

```powershell
# Change the display name on start (also available from the main window)
LanTransfer.exe --name "Alice"

# Framework-dependent single-file publish (needs .NET 8 Desktop Runtime on target PCs)
dotnet publish src/lan-transfer-source -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o release

# Fully self-contained single-file publish (larger, no runtime install needed)
dotnet publish src/lan-transfer-source -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o release-selfcontained
```

### Using it

1. Run the app on two computers connected to the **same Wi-Fi network, hotspot or LAN subnet**.
2. Choose a display name (pre-filled from the last one used, or your Windows user name).
3. Within about 2–4 seconds each computer shows the other under **Nearby devices**.
4. On Machine A: select the other device, click **Select file & send…**, and pick a file.
5. On Machine B: the **Incoming file** dialog shows who is sending what, how big it is, and where it will be saved. Press **Enter / Accept** or **Decline / Esc**.
6. Progress appears on both machines. When finished, Machine B has the file in `Downloads` and both sides verify the checksum. Machine A shows *Delivered ✓ — checksum verified by receiver*.

### Trying it on one computer

Just launch the app twice (for example two shortcuts with `--name Alice` and `--name Bob`). Both instances bind the discovery port with `SO_REUSEADDR`, discover each other, and can send files back and forth. This is a great way to test before using two machines.

---

## Firewall Configuration

| Protocol | Port           | Purpose                                              |
|----------|----------------|------------------------------------------------------|
| UDP      | `45678`        | Peer discovery (broadcast heartbeats)                |
| TCP      | `40000–49999`  | Control channel (offer, accept/reject, verification) |
| TCP      | ephemeral      | Data streams — the sender binds an OS-assigned port and advertises it in the request |

On first launch Windows Defender Firewall normally asks whether to allow the app. Allow it on **Private networks**. If you prefer to add rules manually (run PowerShell as Administrator):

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
- Chunk planning for 0 B … 100 GB (contiguous ranges, 1–4 streams)
- Control channel accept / reject / verification acknowledgement, including sender metadata
- Parallel transfers at 0 B, 1 B, 513 B, 100 KB, 8 MB, 8.01 MB and 33 MB — byte-exact comparison and progress reaching 100 %
- Mid-transfer cancellation and pre-cancelled receives leave no files or `.part` leftovers
- Bogus chunk indices and silent connections cannot corrupt or stall a transfer
- Two local discovery instances find each other, propagate a rename, and drop a peer after expiry
- Full end-to-end flow: offer → accept → transfer → verify → ack, plus busy rejection

The suite takes roughly 20 seconds (about 15 s of that is waiting for a disposed peer to expire).

---

## How It Works

```
Alice (sender)                                      Bob (receiver)
--------------                                      --------------
UDP broadcast heartbeat  ─────────────────────────▶  45678  (and Bob broadcasts too, both directions)
                                        ◀─────────

ControlService : listening ;  SendFileRequestAsync ──▶ ControlService : HandleClientAsync
  1. compute SHA-256                                      validate request, ask user
  2. bind FileSender listener (backlog ready!)            dialog shows sender/file/size/destination
  3. TCP file_request {name,size,sha256,dataPort,...} ─▶
                                       ◀──────────────  TCP file_accept {dataPort}  or file_reject {reason}
  4. FileSender.SendAsync()                               FileReceiver.ReceiveAsync() (background)
       accepts up to 4 connections                           connects up to 4 streams,
       each sends 4-byte chunk index                         each sends 4-byte chunk index
       streams that byte range  ────────────────────────▶    writes range via RandomAccess.WriteAsync
       closes connection when chunk done                     awaits all streams, flushes, moves .part → file
  5. waiting for verification                             hash saved file, compare with request checksum
                                       ◀──────────────  TCP transfer_complete {success, checksum, filename}
  6. UI: "Delivered ✓ — checksum verified by receiver"    UI: "Received ✓ — checksum verified" (or discard on mismatch)
```

### Protocol

- **UDP discovery (`45678`)** — heartbeat JSON: `{ "name", "ip", "listeningPort", "uniqueSessionId" }`. Receivers ignore their own session id and trust the datagram's source address (with a bridge for the loopback copy Windows delivers on the same machine).
- **TCP control (`40000–49999`, random free port)** — 4-byte little-endian length prefix + UTF-8 JSON `{ "type", "payload" }`. Message types: `file_request`, `file_accept`, `file_reject`, `transfer_complete`, `error`. Control messages are capped at 1 MB and initial reads time out after 15 s.

### Why the original version could not transfer

- `ControlService.OnFileRequestReceived` used invalid C# (`Func<string senderName, ...>`), so the project did not compile at all.
- The sender only started its data listener *after* the receiver had been told to accept, so the receiver normally connected before the listener existed and the transfer failed with connection refused. The listener is now bound **before** the offer is sent, and connections simply wait in the TCP backlog.
- The accepted port generated by the receiver was ignored by the sender; chunk streams had no way to identify their range, so a reordered connection corrupted the file. The receiver now sends a 4-byte chunk index on each stream and the sender serves exactly that range.
- The device list was cleared and re-added on every heartbeat, wiping the user's selection every couple of seconds.
- The receiver hosted the dialog callback on the control thread without a timeout and combined `Downloads` with an unsanitised peer-supplied path; paths and filenames are now validated and the UI work is marshalled to the dispatcher.

---

## Project Structure

```
src/lan-transfer-source/
├── LanTransfer.csproj
├── App.xaml / App.xaml.cs              Shared XP styles, startup and name prompt
├── Themes/
│   ├── Light.xaml                      XP Luna light palette, button gradients, progress blocks
│   └── Dark.xaml                       Minimal dark counterpart (same resource keys)
├── Models/
│   └── User.cs                         Peer model with avatar initials
├── Protocol/
│   └── MessageModels.cs                Wire messages, JSON options, limits
├── Utils/
│   ├── ChecksumHelper.cs               Streaming SHA-256 + size formatting
│   ├── AppSettings.cs                  Remember display name and theme in %APPDATA%
│   └── ThemeManager.cs                 Runtime swap between Light.xaml and Dark.xaml
├── Networking/
│   ├── NetworkHelper.cs                Local IP choice + broadcast targets
│   ├── DiscoveryService.cs             UDP heartbeat send/receive, expiry, rename
│   ├── ControlService.cs               TCP control listener/client, framing
│   └── TransferService.cs              TransferPlan, FileSender, FileReceiver
├── ViewModels/
│   └── MainViewModel.cs                MVVM orchestration, progress, validation
└── Views/
    ├── MainWindow.xaml(.cs)            Main UI
    ├── NameDialog.xaml(.cs)            Startup / rename display-name dialog
    └── IncomingTransferDialog.xaml(.cs) Accept / decline incoming file

tests/LanTransfer.Tests/                Console test harness (no external packages)
```

---

## Known Limitations

- One transfer at a time (incoming requests while busy are declined with a reason).
- No resume after interruption — a failed transfer must be restarted.
- No transport encryption or authentication. Anyone on the same network can *offer* a file, and each offer requires explicit acceptance; only use it on networks you trust.
- Discovery works on a single broadcast domain (flat LAN / hotspot); there is no NAT traversal or cross-subnet routing.
- Windows only (WPF) as written; the networking layer itself is portable .NET 8.

### Possible next steps

- Resume support using per-chunk progress tracking
- Optional TLS (`SslStream`) with a short pairing code
- Transfer queue for multiple simultaneous files
- Tray notifications when a transfer finishes while the window is minimised
