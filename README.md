# LanTransfer Buddy

[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![Windows](https://img.shields.io/badge/Windows-10%2F11-0078D4?logo=windows&logoColor=white)](https://www.microsoft.com/windows)
[![Transport](https://img.shields.io/badge/transport-UDP%20%2B%20TCP-blue)](#architecture)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

**A fast, dependency-free peer-to-peer file transfer tool for Windows machines on the same LAN — discover peers automatically, send files over parallel TCP streams, and verify every byte with SHA-256.**

The WPF desktop app lives in [`desktop/LanTransfer/`](desktop/LanTransfer/). This repository also hosts a small React/Vite [documentation site](#documentation-site) in `src/`; it describes the product but is not required to run transfers.

---

## Features

- **Zero-configuration discovery** — UDP heartbeat broadcasts every **5 seconds**, with peers expiring after **15 seconds** of silence; self-discovery is filtered by a per-session GUID.
- **Reliable control plane** — a length-prefixed (4-byte little-endian header) TCP channel carries JSON request / accept / reject messages with a 10 MB frame cap.
- **Parallel data plane** — up to **4 simultaneous TCP streams**, each transferring a contiguous range of an **8 MB chunk** with **256 KB I/O buffers** for high throughput on Wi-Fi and gigabit LAN.
- **End-to-end integrity check** — SHA-256 is computed before sending and again after receiving; mismatches are reported in the activity log.
- **Large-file support** — files up to **5 GB** are streamed from disk with constant memory usage; the receiver writes to a pre-allocated `.tmp` file and renames it only after all streams finish.
- **Clean MVVM desktop UI** — a WPF GUI with an online-peer list, accept/reject dialog, live progress bar, and timestamped activity log.
- **No cloud, no accounts, no server** — traffic stays on the local network between the two machines.

---

## Architecture

```mermaid
flowchart LR
    subgraph A["Machine A — sender"]
        UI1["WPF MainWindow<br/>(MVVM)"]
        VM1["MainViewModel"]
        D1["DiscoveryService<br/>UDP :45678"]
        C1["ControlService<br/>TCP :40000–49999"]
        T1["TransferService<br/>TCP :50000–60000"]
        H1["ChecksumHelper<br/>SHA-256"]
        UI1 <--> VM1
        VM1 --> D1
        VM1 --> C1
        VM1 --> T1
        VM1 --> H1
    end

    subgraph B["Machine B — receiver"]
        UI2["WPF MainWindow<br/>(MVVM)"]
        VM2["MainViewModel"]
        D2["DiscoveryService<br/>UDP :45678"]
        C2["ControlService<br/>TCP :40000–49999"]
        T2["TransferService<br/>TCP :50000–60000"]
        H2["ChecksumHelper<br/>SHA-256"]
        UI2 <--> VM2
        VM2 --> D2
        VM2 --> C2
        VM2 --> T2
        VM2 --> H2
    end

    D1 -. "heartbeat JSON / 5 s" .-> D2
    D2 -. "heartbeat JSON / 5 s" .-> D1
    C1 <-->|"length-prefixed JSON:<br/>file_request → file_accept / file_reject"| C2
    T1 -->|"up to 4 parallel streams<br/>8 MB chunks · 256 KB buffers"| T2
```

**Transfer sequence**

1. `DiscoveryService` broadcasts a heartbeat containing display name, IPv4 address, control port, and session GUID. Peers missing for more than 15 seconds are evicted.
2. `MainViewModel` sends a `file_request` (filename, size, SHA-256, chosen data port) over the peer's control port and waits for `file_accept` or `file_reject`.
3. On acceptance, the sender's `TransferService` listens on the agreed data port. The receiver opens up to 4 TCP connections and writes each byte range into a non-overlapping region of a pre-allocated temporary file.
4. After all streams complete, the temporary file is renamed to its final name in `Downloads`, and the receiver recomputes SHA-256 to confirm the request checksum.

> Detailed protocol notes and known limitations: [`docs/architecture.md`](docs/architecture.md).

---

## Prerequisites

### Desktop app

- **Windows 10 or 11** (WPF is Windows-only)
- [**.NET 8 SDK**](https://dotnet.microsoft.com/download/dotnet/8.0)
- Optional: **Visual Studio 2022** (17.8+) with the **.NET desktop development** workload for IDE debugging
- Both machines on the same LAN / broadcast domain, with the firewall ports below allowed

### Documentation site (optional)

- **Node.js 20+** and npm

---

## Build and run

### Command line

From the repository root:

```bash
dotnet build desktop/LanTransfer/LanTransfer.csproj -c Release
dotnet run --project desktop/LanTransfer/LanTransfer.csproj
```

The built executable is written to `desktop/LanTransfer/bin/Release/net8.0-windows/`.

### Visual Studio 2022

1. Open `desktop/LanTransfer/LanTransfer.csproj`.
2. Select a configuration (Debug or Release) and press **F5**.
3. Enter a display name in the prompt shown at startup.

No NuGet packages, code generation, or file copying are required — the SDK-style project uses default globs for its source files.

### Documentation site

```bash
npm install
npm run dev      # local preview
npm test         # Vitest smoke test
npm run build    # production bundle in dist/
```

---

## Testing on two machines

1. Connect both computers to the **same Wi-Fi network or LAN subnet** (broadcast traffic must reach both hosts).
2. Allow the firewall ports in the table below on both machines.
3. Start the app on each machine and enter a **different display name**.
4. Within roughly **5 seconds**, each peer should appear in the other's **Online Users** list with its IP and control port.
5. On machine A: select machine B → **Select File & Send** → choose a file (max 5 GB).
6. On machine B: accept the incoming request in the modal dialog.
7. Watch progress on both apps. When complete, the file appears in machine B's `Downloads` folder (a timestamp is appended if a file with that name already exists), and the activity log confirms SHA-256 verification.

**Single-machine smoke test:** launch two instances side by side with different names. Each ignores its own session GUID, so the instances discover each other and can exchange a file. This is useful for verifying the UI and protocol without a second computer.

---

## Firewall configuration

| Protocol | Port(s) | Direction | Purpose |
|----------|---------|-----------|---------|
| UDP | `45678` | Inbound + outbound | Peer discovery heartbeats |
| TCP | `40000–49999` | Inbound on receiver | Length-prefixed control messages |
| TCP | `50000–60000` | Inbound on sender / outbound on receiver | Parallel chunk data streams |

Windows Defender Firewall (run as Administrator):

```powershell
netsh advfirewall firewall add rule name="LAN Transfer - Discovery" dir=in action=allow protocol=UDP localport=45678
netsh advfirewall firewall add rule name="LAN Transfer - Control"   dir=in action=allow protocol=TCP localport=40000-49999
netsh advfirewall firewall add rule name="LAN Transfer - Data"      dir=in action=allow protocol=TCP localport=50000-60000
```

Alternatively, allow the executable through Windows Firewall when prompted on first run. Third-party firewalls and AP/client isolation must also permit local subnet traffic.

---

## Project structure

```text
lan-transfer-buddy/
├── desktop/
│   └── LanTransfer/                 # WPF application (.NET 8, Windows)
│       ├── App.xaml / App.xaml.cs   # Application entry point
│       ├── LanTransfer.csproj
│       ├── Models/User.cs           # Discovered peer + INotifyPropertyChanged
│       ├── Networking/
│       │   ├── DiscoveryService.cs  # UDP broadcast, peer registry, expiry
│       │   ├── ControlService.cs    # TCP framing, request/accept/reject
│       │   └── TransferService.cs   # Parallel chunked streaming
│       ├── Protocol/MessageModels.cs# JSON message envelopes and constants
│       ├── Utils/ChecksumHelper.cs  # Streamed SHA-256, size formatting
│       ├── ViewModels/MainViewModel.cs # MVVM orchestrator and commands
│       ├── Views/                   # MainWindow + incoming transfer dialog
│       └── README.md                # Desktop-specific guide
├── docs/
│   └── architecture.md              # Protocol design, trade-offs, limitations
├── src/                             # React/Vite documentation site (Tailwind + lucide-react)
│   ├── pages/Index.tsx              # Product landing / documentation page
│   └── test/                        # Vitest smoke test
├── index.html
├── package.json
├── LICENSE                          # MIT
└── README.md                        # This file
```

---

## Trade-offs and roadmap

**Deliberate trade-offs**

- **LAN-only broadcast discovery** keeps setup at zero configuration but assumes a flat, single-layer broadcast domain; it does not cross routers or VPNs.
- **Unencrypted TCP** minimizes overhead and dependencies, but payloads are visible to others on the same network and there is no peer authentication.
- **Fixed chunk geometry** (4 streams × 8 MB chunks) is predictable and simple; throughput on fast wired links could improve with adaptive sizing.
- **One active transfer at a time** in the UI keeps the progress model unambiguous, even though the underlying services can be instantiated concurrently.
- **No resume** — an interrupted transfer restarts from the beginning; the pre-allocated `.tmp` file is not reused.

**Roadmap ideas**

- `SslStream`-based encryption with explicit peer trust / fingerprint confirmation
- Resume via per-chunk offsets and manifest files
- A transfer queue supporting multiple simultaneous peers
- Adaptive chunk size and stream count based on measured throughput
- Optional compression for compressible files
- Cross-subnet discovery through a small rendezvous service; protocol-level integration tests

See [`docs/architecture.md`](docs/architecture.md) for the full rationale and limitations.

---

## License

Released under the [MIT License](LICENSE). Copyright © 2026 Sakshamcozykun.
