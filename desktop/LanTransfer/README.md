# LanTransfer — Windows WPF Application

The desktop application for **LanTransfer Buddy**: a peer-to-peer file transfer tool for Windows machines on the same LAN. It uses no cloud service, no account, and no external packages.

The project is located at `desktop/LanTransfer/` in the repository; this README is written for that path.

## Features

- **UDP peer discovery** — heartbeat broadcast every 5 s, 15 s expiry, self filtered by session GUID
- **TCP control channel** — 4-byte length-prefixed JSON request / accept / reject protocol
- **Parallel chunk transfer** — up to 4 TCP streams, 8 MB chunks, 256 KB I/O buffers
- **SHA-256 verification** — checksum computed before send and verified after receive
- **Files up to 5 GB** — streaming I/O, never loads the whole file into memory
- **MVVM WPF GUI** — online user list, accept/reject dialog, live progress, activity log

---

## Build & Run

### Prerequisites

- Windows 10/11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Optional: Visual Studio 2022 (17.8+) with the **.NET desktop development** workload

### From the repository root

```bash
dotnet build desktop/LanTransfer/LanTransfer.csproj
dotnet run --project desktop/LanTransfer/LanTransfer.csproj
```

For a Release build:

```bash
dotnet build desktop/LanTransfer/LanTransfer.csproj -c Release
```

### From this directory

```bash
cd desktop/LanTransfer
dotnet build LanTransfer.csproj
dotnet run --project LanTransfer.csproj
```

Alternatively, double-click `LanTransfer.csproj` to open it in Visual Studio and press **F5**. The SDK-style project uses default file globs, so no files need to be copied or manually added to the project.

Enter a display name when the main window prompts at startup.

---

## Source layout

```text
desktop/LanTransfer/
├── LanTransfer.csproj
├── App.xaml / App.xaml.cs
├── Models/User.cs
├── Networking/
│   ├── DiscoveryService.cs
│   ├── ControlService.cs
│   └── TransferService.cs
├── Protocol/MessageModels.cs
├── Utils/ChecksumHelper.cs
├── ViewModels/MainViewModel.cs
└── Views/
    ├── MainWindow.xaml / MainWindow.xaml.cs
    └── IncomingTransferDialog.xaml / IncomingTransferDialog.xaml.cs
```

---

## Testing on two machines

1. Connect both machines to the **same WiFi / LAN subnet**; broadcast traffic must be permitted between them.
2. Run the app on both machines and enter a unique display name at each.
3. Within ~5 seconds, each machine should see the other in the **Online Users** list.
4. On machine A: select machine B → **Select File & Send** → pick a file.
5. On machine B: accept or reject the incoming transfer dialog.
6. Watch the progress bar on both machines. On completion, the file appears in machine B's `Downloads` folder (with a timestamp suffix if the name already exists) and the checksum result is logged.

Two instances can also run on one machine for a quick smoke test; each ignores its own session GUID during discovery.

---

## Firewall configuration

| Protocol | Port | Purpose |
|----------|------|---------|
| UDP | 45678 | Peer discovery |
| TCP | 40000–49999 | Control channel |
| TCP | 50000–60000 | Data transfer |

```powershell
# Run as Administrator
netsh advfirewall firewall add rule name="LAN Transfer - Discovery" dir=in action=allow protocol=UDP localport=45678
netsh advfirewall firewall add rule name="LAN Transfer - Control"   dir=in action=allow protocol=TCP localport=40000-49999
netsh advfirewall firewall add rule name="LAN Transfer - Data"      dir=in action=allow protocol=TCP localport=50000-60000
```

Or allow the executable through Windows Firewall when prompted on first run.

---

## Design notes and limitations

- `DiscoveryService` — UDP broadcast plus a `ConcurrentDictionary` keyed by session GUID; thread-safe peer tracking.
- `ControlService` — length-prefixed JSON framing (4-byte little-endian length, 10 MB frame cap) over TCP.
- `TransferService` — parallel contiguous byte ranges written to a pre-allocated `.tmp` file, then atomically renamed.
- `MainViewModel` — MVVM orchestrator; observable state is updated on the WPF dispatcher.
- **256 KB I/O buffers** balance syscall overhead against memory usage; `TCP_NODELAY` and 64 KB socket buffers favor low-latency LAN links.

Current limitations: **no encryption**, **no resume**, **one transfer at a time** in the UI, and a **flat-LAN assumption** (no routing/NAT traversal). See [`../../docs/architecture.md`](../../docs/architecture.md) for details and the [repository README](../../README.md) for the roadmap.

---

## License

MIT © 2026 Sakshamcozykun. See [`../../LICENSE`](../../LICENSE).
