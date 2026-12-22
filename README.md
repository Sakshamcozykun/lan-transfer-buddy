# LAN Transfer Buddy

A small, zero-config peer-to-peer file transfer app for Windows, plus a Linux CLI, for moving files between computers on the same Wi-Fi, hotspot or LAN. No cloud, no accounts, no USB sticks. Showcase page: **[sakshamcozykun.github.io/lan-transfer-buddy](https://sakshamcozykun.github.io/lan-transfer-buddy/)**.

## Why I built it

I wanted to send big games to my friends in the hostel and share movies and large videos over my home Wi-Fi. Every option I tried got in the way: cloud drives were slow or capped, USB drives meant walking around, and existing LAN tools felt clunky or needed configuring every time. So I built the tool I wished existed — open it on both computers, see each other, pick a file, accept on the other side. LAN Transfer Buddy is that tool, and it is still how I move big files at home.

## What it does

- **Zero-config discovery** — UDP heartbeats on port `45678`; nearby devices appear automatically and drop off when they go away.
- **Pull-scheduled v2 engine (`LTB2`)** — the receiver pulls 1 MiB blocks over adaptive 4→8 persistent TCP streams (two requests in flight). Opt-in **Turbo** mode uses 8→16 streams with four in flight. Blocks are hashed inline while streaming, so there is no pre-hash pass.
- **Verified on both ends** — both sides build a Merkle root over all block hashes and compare it; a mismatch discards the file.
- **Resume after a drop** — failed receives keep `.ltbpart` + `.ltbmeta`; re-offer the same file and only missing or tampered blocks are fetched.
- **Safe by default** — sanitised file names, never overwrites (auto-renames), disk-space check before accepting, temp file moved into place only on success, 1 TiB max file size.
- **Two front ends, one engine** — a minimal Windows XP "Luna" WPF app in light and dark mode (display name, theme and Turbo mode under **Settings**), and an `ltb` CLI with the same features. They interoperate over the same protocol (2.0+).

## Screenshots

| Windows app — light | Windows app — dark |
|---|---|
| ![Main window in light mode](docs/screenshots/app-light.png) | ![Main window in dark mode](docs/screenshots/app-dark.png) |

| Incoming file prompt | Transfer complete — Merkle verified |
|---|---|
| <img src="docs/screenshots/app-incoming-dark.png" width="420" alt="Incoming file dialog in dark mode"/> | <img src="docs/screenshots/app-transfer-dark.png" width="420" alt="Completed transfer verified on both devices, in dark mode"/> |

| Settings — light | Settings — dark |
|---|---|
| <img src="docs/screenshots/app-settings.png" width="420" alt="Settings dialog in light mode"/> | <img src="docs/screenshots/app-settings-dark.png" width="420" alt="Settings dialog in dark mode"/> |

Landing page: [light](docs/screenshots/landing-light-full.png) · [dark](docs/screenshots/landing-dark-full.png)

## Download

Ready-made builds are on the **[Releases page](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest)** — no .NET, Visual Studio, Node or build tools needed.

| Download | Platform | Notes |
|---|---|---|
| **[LanTransferBuddy-Setup.exe](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransferBuddy-Setup.exe)** | Windows x64 | Recommended installer: Start Menu/Desktop shortcuts, firewall rule for private networks, uninstaller. |
| [LanTransfer.exe](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransfer.exe) | Windows x64 | Portable single file (~70 MB). Also zipped: [LanTransferBuddy-portable-win-x64.zip](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransferBuddy-portable-win-x64.zip). |
| [ltb-linux-x64](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/ltb-linux-x64) | Linux x64 | Self-contained CLI binary (~35 MB). Also packaged: [ltb-linux-x64.tar.gz](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/ltb-linux-x64.tar.gz). |

**Requirements:** 64-bit Windows 10 (1809+) or Windows 11, or 64-bit Linux for the CLI. Both computers must be on the same Wi-Fi, hotspot or LAN subnet and run **LAN Transfer Buddy 2.0 or newer** (protocol `LTB2`; the Windows app and Linux CLI talk to each other).

**Windows:** run it on both computers, pick a display name, allow it on **Private networks** if Windows Firewall asks, select the other computer under **Nearby devices**, click **Select file & send…**, and press **Accept** on the other side. Files are saved to **Downloads**. Builds are unsigned, so SmartScreen may say *"Windows protected your PC"* — click **More info → Run anyway**. Launching with `--name "Alice"` skips the name prompt.

**Linux CLI:**

```bash
chmod +x ltb-linux-x64

./ltb-linux-x64                                    # interactive shell: list, send <file>, accept offers, turbo on|off, name, settings, quit
./ltb-linux-x64 send movie.mkv --to Bob            # discover "Bob" and send, then wait for Merkle verification
./ltb-linux-x64 send movie.mkv --to 192.168.1.20:41234   # direct connection, no discovery needed
./ltb-linux-x64 receive --yes --out ~/Videos       # accept incoming files automatically
./ltb-linux-x64 peers                              # list nearby devices and exit
./ltb-linux-x64 settings --turbo on                # persist Turbo mode for incoming transfers
./ltb-linux-x64 --help
```

Incoming files go to `~/Downloads` by default (`--out <dir>` overrides for that run). Settings are saved in `~/.config/LanTransferBuddy/settings.json` (on Windows, `%APPDATA%\LanTransferBuddy\settings.json`). Allow **UDP 45678** and **TCP 40000–49999** through your firewall. `--turbo` / `--no-turbo` override Turbo for one run, and `--port <n>` pins the control port.

**Try it on one PC:** start a second instance as `LanTransfer.exe --name "Bob"` (or `./ltb --name Bob`) and send a file to yourself.

## Speed

Loopback benchmark (`tools/LanTransfer.Bench`; 6-core Ryzen 5 5625U, NVMe, Windows 11) — **loopback only**, so it measures the engine and TCP stack, not Wi-Fi or Ethernet:

| Version | Mode | File | Median | Best |
|---|---|---|---|---|
| v2.1+ | Standard 4→8 streams, pipeline 2 | 512 MiB | 1164 MiB/s | **1366 MiB/s** |
| v2.1+ | Turbo 8→16 streams, pipeline 4 | 512 MiB | 969 MiB/s | 1089 MiB/s |
| v2.1+ | Standard 4→8 streams, pipeline 2 | 1024 MiB | 946 MiB/s | **1234 MiB/s** |
| v2.1+ | Turbo 8→16 streams, pipeline 4 | 1024 MiB | 667 MiB/s | 692 MiB/s |

Standard beat Turbo on loopback in the same-session sweeps, so **Turbo is off by default**: it exists for high-latency or lossy Wi-Fi/Ethernet links, which could not be tested on the development machine. Rerun the benchmark on your own hardware before quoting a number. Full method, earlier versions and raw runs: [`docs/SPEED-v2.md`](docs/SPEED-v2.md).

## Build from source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (Windows app needs Windows to build/run; core, CLI, tests and benchmark are cross-platform):

```powershell
dotnet run --project src/lan-transfer-source                    # Windows app
dotnet run --project src/LanTransfer.Cli                        # CLI (ltb)
dotnet publish src/lan-transfer-source -c Release -r win-x64 -o release\publish
dotnet publish src/LanTransfer.Cli -c Release -r linux-x64 -o release\linux
.\build-release.ps1                                             # tests + Windows exe + Linux CLI (+ installer if Inno Setup 6 is installed)
dotnet run --project tests/LanTransfer.Tests -c Release         # 13 loopback test groups
dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 512 --runs 5 --turbo
```

```
src/LanTransfer.Core/       portable net8.0 engine: discovery, control, LTB2 sender/receiver, resume, Merkle, settings, rules
src/lan-transfer-source/    Windows WPF app (net8.0-windows) — UI and orchestration, references Core
src/LanTransfer.Cli/        cross-platform CLI (published as ltb) — references Core
src/pages/Index.tsx         landing page (React + Vite + Tailwind)
tests/LanTransfer.Tests/    13 loopback test groups over real sockets
tools/LanTransfer.Bench/    loopback throughput benchmark
installer/                  Inno Setup installer script
docs/                       speed notes and screenshots
.github/workflows/          CI: tests → Windows exe + installer + Linux CLI → Release; landing page → Pages
```

Pushing to `main` runs [`.github/workflows/release.yml`](.github/workflows/release.yml): core tests on Windows and Ubuntu, Linux CLI publish + loopback smoke test on Ubuntu, Windows single-file exe + installer, then creates or updates the `v<Version>` release from `LanTransfer.csproj` (bump `<Version>` to publish a new one). The landing page deploys through the Pages workflow.

## Tests & docs

- `tests/LanTransfer.Tests` runs real services over loopback — no mocks, no external packages (13 groups, ~20 s): SHA-256/Merkle vectors, block planning, control-channel accept/reject and version negotiation, transfers from 0 B to 33 MB, pipelining, Turbo preset, cancellation cleanup, garbage/silent connections, resume (including tampered blocks and changed sources), two-instance discovery and the full offer → accept → transfer → root → verdict flow.
- [`src/lan-transfer-source/README.md`](src/lan-transfer-source/README.md) — protocol walkthrough, firewall rules, architecture notes and known limitations.
- [`docs/SPEED-v2.md`](docs/SPEED-v2.md) — benchmark method and raw numbers.

## Notes

- Folder and namespace remain `LanTransfer` for compatibility; the product name is **LAN Transfer Buddy**.
- Transfers are **not encrypted or authenticated**. Every incoming offer requires explicit acceptance; only use it on networks you trust.
- Guest Wi-Fi networks with client/AP isolation block device-to-device traffic; use a phone hotspot or a normal home router instead.
- The WPF interface is Windows-only; the transfer engine and CLI are portable .NET 8 and run on Linux (published as `ltb-linux-x64`).
