# LAN File Transfer — Windows WPF Application

A high-performance peer-to-peer file transfer application for Windows 10/11 college LANs.

## Features
- **UDP peer discovery** — automatic heartbeat broadcast every 5 s, 15 s expiry
- **TCP control channel** — JSON-framed request/accept/reject protocol
- **Parallel chunk transfer** — up to 4 TCP streams, 8 MB chunks, 256 KB I/O buffers
- **SHA-256 verification** — checksum computed before send and verified after receive
- **Files up to 5 GB** — streaming I/O, never loads entire file into memory
- **Clean WPF GUI** — MVVM pattern, real-time progress, activity log

---

## Build & Run

### Prerequisites
- Windows 10/11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Visual Studio 2022 (17.8+) with the **.NET desktop development** workload

### Steps

1. **Create the project folder** and copy all source files into it, preserving the directory structure:
   ```
   LanTransfer/
   ├── LanTransfer.csproj
   ├── App.xaml
   ├── App.xaml.cs
   ├── Models/
   │   └── User.cs
   ├── Networking/
   │   ├── DiscoveryService.cs
   │   ├── ControlService.cs
   │   └── TransferService.cs
   ├── Protocol/
   │   └── MessageModels.cs
   ├── Utils/
   │   └── ChecksumHelper.cs
   ├── ViewModels/
   │   └── MainViewModel.cs
   └── Views/
       ├── MainWindow.xaml
       ├── MainWindow.xaml.cs
       ├── IncomingTransferDialog.xaml
       └── IncomingTransferDialog.xaml.cs
   ```

2. **Open in Visual Studio** — double-click `LanTransfer.csproj` or open the folder.

3. **Build** — `Ctrl+Shift+B` or:
   ```bash
   dotnet build
   ```

4. **Run** — `F5` or:
   ```bash
   dotnet run
   ```

---

## Testing on Two Machines

1. Connect both machines to the **same WiFi / LAN subnet**.
2. Run the app on both machines — each enters a unique display name.
3. Within ~5 seconds, each machine should see the other in the "Online Users" list.
4. On Machine A: select Machine B in the list → click "Select File & Send" → pick a file.
5. On Machine B: an accept/reject dialog appears → click Accept.
6. Watch the progress bar on both machines. On completion, the file appears in Machine B's `Downloads` folder.

### Single-Machine Testing
Run two instances side by side. Both will discover each other via localhost broadcast.

---

## Firewall Configuration

The app uses these ports:
| Protocol | Port       | Purpose            |
|----------|------------|--------------------|
| UDP      | 45678      | Peer discovery     |
| TCP      | 40000-49999| Control channel    |
| TCP      | 50000-60000| Data transfer      |

### Windows Defender Firewall

```powershell
# Run as Administrator
netsh advfirewall firewall add rule name="LAN Transfer - Discovery" dir=in action=allow protocol=UDP localport=45678
netsh advfirewall firewall add rule name="LAN Transfer - Control"   dir=in action=allow protocol=TCP localport=40000-49999
netsh advfirewall firewall add rule name="LAN Transfer - Data"      dir=in action=allow protocol=TCP localport=50000-60000
```

Or allow the executable through Windows Firewall when prompted on first run.

---

## Architecture & Optimization Notes

### Architecture
- **DiscoveryService** — UDP broadcast + ConcurrentDictionary for thread-safe peer tracking
- **ControlService** — Length-prefixed TCP framing for reliable JSON message exchange
- **TransferService** — Parallel chunked streaming (4 connections × 8 MB chunks)
- **MainViewModel** — MVVM orchestrator; all UI updates via Dispatcher.Invoke

### Performance Considerations
- **256 KB I/O buffer** — balances syscall overhead vs memory usage
- **TCP_NODELAY** — reduces latency on control messages
- **64 KB socket buffers** — good default for WiFi; increase to 256 KB+ on gigabit LAN
- **Parallel streams** — saturates WiFi bandwidth better than single-stream TCP

### Potential Improvements
- **Adaptive chunk sizing** — adjust chunk size based on measured throughput
- **Resume support** — track chunk progress to resume interrupted transfers
- **Encryption** — wrap streams with SslStream for privacy on shared LANs
- **NAT traversal** — for cross-subnet transfers (not needed for flat college LANs)
- **Compression** — optional gzip for compressible file types
- **Multiple simultaneous transfers** — queue or parallelize at the application level

### Known Limitations
- WiFi throughput typically caps at 50-100 MB/s (802.11ac) — the app is not the bottleneck
- Single transfer at a time in the current UI (but services support concurrent use)
- No resume on interruption — transfer must restart from the beginning
