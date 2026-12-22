# LAN Transfer Buddy

A zero-config peer-to-peer file transfer app for Windows, plus this repository's project showcase / landing page — live at **[sakshamcozykun.github.io/lan-transfer-buddy](https://sakshamcozykun.github.io/lan-transfer-buddy/)**.

Devices on the same Wi-Fi, hotspot or LAN subnet find each other automatically over UDP, offer files over a small TCP control channel, then stream **v2** with a pull-scheduled, pipelined engine: the receiver pulls 1 MiB blocks over an adaptive 4→8 TCP streams, every block is hashed while it streams, and both ends compare a Merkle root at the end. Interrupted transfers resume from the last block already on disk. No cloud, no accounts, no cables.

---

## Screenshots

### Windows app — XP light & dark

Both modes ship in the app; switch any time from **Dark mode / Light mode** in the header.

| Light mode | Dark mode |
|---|---|
| ![Main window in light mode](docs/screenshots/app-light.png) | ![Main window in dark mode](docs/screenshots/app-dark.png) |

| Incoming file prompt | Transfer complete — Merkle verified |
|---|---|
| <img src="docs/screenshots/app-incoming-dark.png" width="420" alt="Incoming file dialog in dark mode"/> | <img src="docs/screenshots/app-transfer-dark.png" width="420" alt="Completed transfer verified on both devices, in dark mode"/> |

| Settings dialog — light | Settings dialog — dark |
|---|---|
| <img src="docs/screenshots/app-settings.png" width="420" alt="Settings dialog in light mode"/> | <img src="docs/screenshots/app-settings-dark.png" width="420" alt="Settings dialog in dark mode"/> |

### Landing page — XP desktop, light & dark

Live at **[https://sakshamcozykun.github.io/lan-transfer-buddy/](https://sakshamcozykun.github.io/lan-transfer-buddy/)**. The showcase page matches the app, has its own taskbar theme toggle, and links straight to the latest installer and portable exe.

![Landing page in light mode](docs/screenshots/landing-light.png)

![Landing page in dark mode](docs/screenshots/landing-dark.png)

Full-page captures: [light](docs/screenshots/landing-light-full.png) · [dark](docs/screenshots/landing-dark-full.png)

---

## Repository layout

```
LanTransfer/
├── src/
│   ├── lan-transfer-source/      Windows WPF app (C# · .NET 8 · net8.0-windows)
│   └── pages/Index.tsx           Project landing page (React + Vite + Tailwind)
├── tests/
│   └── LanTransfer.Tests/        Dependency-free loopback test harness (12 groups)
├── tools/
│   └── LanTransfer.Bench/        Loopback throughput benchmark (MiB/s, CPU, streams)
├── installer/
│   ├── LanTransferBuddy.iss      Inno Setup installer (shortcuts, firewall rule, uninstaller)
│   └── installer-notes.txt       Plain-language notes shown during setup
├── .github/workflows/
│   ├── release.yml               CI: tests → single-file exe + installer → GitHub Release
│   └── pages.yml                 CI: landing page tests → build → GitHub Pages
├── build-release.ps1             One-command local release build
├── docs/screenshots/             App + landing page captures (light & dark)
├── index.html · package.json     Landing page entry & scripts
└── src/lan-transfer-source/README.md   Full app documentation
```

---

## The app

| | |
|---|---|
| **Platform** | Windows 10 (1809+) / Windows 11, x64 |
| **Stack** | C# 12 · .NET 8 · WPF (`net8.0-windows`) |
| **Discovery** | UDP broadcast heartbeat on `45678` every 2 s, expiry 15 s |
| **Control channel** | TCP `40000–49999` (falls back to an OS-assigned port), length-prefixed JSON |
| **Data channel** | Ephemeral TCP bound before the offer is sent; receiver-pulled 1 MiB blocks, pipelined requests, adaptive 4→8 streams, no wait for a full pre-hash |
| **Integrity** | Per-block SHA-256 computed inline while streaming; a Merkle root over all block hashes is compared on both ends before either side reports success; corrupt downloads are discarded |
| **Resume** | Failed receives keep a `.ltbpart` + `.ltbmeta` sidecar; re-offering the same file resumes after the sender validates every claimed block against its source |
| **File safety** | Sanitised leaf names, no overwrites (auto-rename), disk-space check, temp file moved into place only on completion, cancelled transfers remove partial data |
| **Size limit** | 1 TiB per file (v1 stopped at 100 GB) |
| **Look & feel** | Minimal Windows XP "Luna" UI, Tahoma, segmented green progress bar — light and dark mode, plus a **Settings** dialog for display name, theme and storage paths (saved in `%APPDATA%\LanTransferBuddy\settings.json`) |
| **Distribution** | One-click installer or single-file portable exe from [Releases](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest) — self-contained, nothing else to install |

### Install on any PC

Ready-made builds are published on the [Releases page](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest). You do **not** need .NET, Visual Studio, Node or any build tools.

**Option A — Installer (recommended)**

1. Download **[LanTransferBuddy-Setup.exe](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransferBuddy-Setup.exe)**.
2. Double-click it and click through the wizard (about 20 seconds).
3. Launch **LAN Transfer Buddy** from the Start Menu or the new Desktop shortcut.

The installer copies the app into Program Files, adds Start Menu and Desktop shortcuts, adds the Windows Firewall rule for private networks, and registers an uninstaller (which also removes the firewall rule).

**Option B — Portable, nothing to install**

Download **[LanTransfer.exe](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransfer.exe)** (one self-contained file, ~69 MB), save it anywhere and double-click it. Also available zipped: [LanTransferBuddy-portable-win-x64.zip](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransferBuddy-portable-win-x64.zip).

**Then, to send a file**

1. Run LAN Transfer Buddy on **both** computers connected to the same Wi-Fi, hotspot or LAN subnet.
2. On each computer, choose a display name when asked. Later, click **Settings** in the app header to change your display name, switch between **Light** and **Dark**, or see where received files and preferences are saved.
3. On the sending computer, select the other computer under **Nearby devices**, click **Select file & send…** and pick a file.
4. On the other computer, press **Accept** (or Enter) in the **Incoming file** dialog. The file is saved to **Downloads**; both sides independently compute the same Merkle root over the block hashes and show *verified* only when they match. If a transfer is interrupted, send the same file again — it resumes where it stopped.

> Both devices need **LAN Transfer Buddy 2.0** (protocol `LTB2`). A 2.0 sender refuses to send to an older receiver with a clear message, and a 2.0 receiver declines offers from older senders.

**Requirements:** 64-bit Windows 10 (version 1809 or newer) or Windows 11. Both computers must be on the same Wi-Fi, hotspot or LAN subnet.

**Good to know**

- Builds are not code-signed, so SmartScreen may show *"Windows protected your PC"* — click **More info → Run anyway**.
- If Windows Firewall asks for permission (most likely with the portable exe), allow the app on **Private networks**.
- **Settings:** click **Settings** in the top-right of the app window to edit your display name and appearance. The **Dark mode / Light mode** link next to it is a one-click quick toggle.
- **Update:** run the newer installer (it upgrades in place) or replace the portable exe.
- **Uninstall:** Settings → Apps → Installed apps → **LAN Transfer Buddy** → Uninstall (or the Start Menu shortcut).
- **Try it on one PC:** launch it twice — the second instance with `LanTransfer.exe --name "Bob"` — and send a file to yourself.

### Build from source

For development you need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (or newer). From the repository root:

```powershell
dotnet run --project src/lan-transfer-source

# Quick Release exe (framework-dependent; needs .NET 8 Desktop Runtime on target PCs)
dotnet build src/lan-transfer-source -c Release

# Self-contained single-file exe in release\publish\LanTransfer.exe (no .NET needed to run)
dotnet publish src/lan-transfer-source -c Release -r win-x64 -o release\publish

# One-shot release build: tests + single-file exe + portable zip (+ installer when Inno Setup 6 is installed)
.\build-release.ps1

# Fail unless the installer is also built (install Inno Setup 6 first: https://jrsoftware.org/isdl.php)
.\build-release.ps1 -Installer

# Throughput benchmark over loopback (default 1024 MiB, 3 runs; use --mb / --runs)
dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 1024 --runs 3
```

### Speed (v2 engine)

Measured with `tools/LanTransfer.Bench` on the development laptop (6-core Ryzen 5 5625U, NVMe SSD, Windows 11, .NET 9 runtime), **loopback only** so it measures the engine and memory/TCP stack, not Wi-Fi or Ethernet:

| Version | File | Runs | MiB/s (MB/s) | Median | Best | CPU (process, one core = 100%) |
|---|---|---|---|---|---|---|
| v1 (`main`) | 512 MiB | 5 | 192–417 (201–437) | 250 | 417 | 58–163% |
| v2 (`v2-speed`) | 512 MiB | 5 | 352–881 (369–924) | 512 | **881** | 212–581% |
| v2 (`v2-speed`) | 1024 MiB | 3 | 674–773 (707–810) | 751 | **773** | ~474–523% |

**Read this honestly:** this is a shared laptop, and run-to-run spread is large (thermal/background load pushed even v1 down to 192 MiB/s on the fifth run), so treat these as ballpark figures, not a controlled lab result. On every matched run v2 was substantially faster — roughly **1.5–2.1×** — and its best runs were 2.1× (512 MiB) and 1.9× (1 GiB, versus v1's best 512 MiB run) the v1 engine. Full method, raw runs and caveats: [`docs/SPEED-v2.md`](docs/SPEED-v2.md).

Real Wi-Fi/LAN numbers depend on the link and the two radios; the engine is built to keep a gigabit link busy and to ramp stream count only while throughput is actually still rising. Rerun the benchmark on your own hardware before quoting a number — and if SMB or `iperf3` is much faster on your link, please open an issue with the comparison.

What changed in v2:

- **Pull-based scheduler** — the receiver requests each 1 MiB block by index and keeps two requests in flight per stream, so a slow disk or a stalled socket never leaves the sender idle.
- **Adaptive streams** — starts with 4 connections and adds 2 at a time (up to 8) only while throughput is still growing, instead of a fixed 4-stream split.
- **Pipelined, positioned I/O** — pooled block buffers, `RandomAccess` reads/writes at block offsets, write and SHA-256 hash overlapped per block, no per-chunk flushes, no fixed 256 KB socket buffers.
- **No pre-hash pass** — v1 read the whole file to compute SHA-256 before offering it; v2 starts sending immediately and hashes inline. Both sides compute a Merkle root = SHA-256 of the concatenated per-block SHA-256s and exchange it over the control channel.
- **Resume** — `.ltbpart` + `.ltbmeta` (file id, block size, per-block hashes) saved during the transfer; the sender re-hashes the receiver's claimed blocks against its own file and rejects the manifest if anything changed. The receiver also re-hashes its own partial blocks before claiming them.
- **Multipath scaffold** — when the receiver has several local IPv4 addresses on the sender's subnet, worker connections are bound round-robin to distinct local addresses. On single-NIC machines this is a no-op.

Benchmark-gated experiments that were **not** kept or not built because the evidence did not justify them on LAN: QUIC/iroh, MPTCP, UDT, zstd per-block compression (random/office/media data rarely compresses enough to pay for the CPU), Wi-Fi Direct "Turbo" and RaptorQ/FEC (only useful on lossy links or multicast; both need real multi-NIC/Wi-Fi hardware to benchmark). Pause/resume buttons, a transfer queue and folder packing are not in 2.0 yet.

The installer script is [`installer/LanTransferBuddy.iss`](installer/LanTransferBuddy.iss). Pushing to `main` runs [`.github/workflows/release.yml`](.github/workflows/release.yml), which runs the tests, builds the self-contained exe and installer, and creates or updates the GitHub Release for the `<Version>` in `LanTransfer.csproj` (bump it to publish a new version). Launching a local build with `--name "Alice"` skips the name prompt.

See [`src/lan-transfer-source/README.md`](src/lan-transfer-source/README.md) for the protocol walkthrough, firewall rules, architecture notes and known limitations.

---

## Tests

```powershell
dotnet run --project tests/LanTransfer.Tests -c Release
```

Runs the real services over loopback — no mocks, no external packages (12 groups, ~20 s):

- SHA-256 known vectors, progress overload and size formatting
- 1 MiB block planning from 0 B to 1 TiB, plus Merkle root determinism/change detection
- Control channel accept / reject, protocol version 2 negotiation and verification ack fields
- Transfers at 0 B, 1 B, 513 B, 100 KB, 2 MiB, 2 MiB + 1, 8 MB, 8.01 MB and 33 MB — byte-exact, sender and receiver Merkle roots equal
- Single-stream pipelined transfer
- Cancelled receives leave no partial files
- Garbage and silent connections cannot stall a transfer
- Resume: partial + metadata kept, claimed blocks validated, file completed byte-exact
- Resume with tampered partial blocks: bad blocks are re-fetched
- Resume after the source changed: sender rejects the stale manifest and the transfer restarts
- Two local discovery instances find each other, propagate a rename and expire a disposed peer
- End-to-end offer → accept → transfer → Merkle root → sender verdict, plus busy rejection

`tests/LanTransfer.Tests` runs in the release pipeline; `tools/LanTransfer.Bench` is a local benchmark. See [`docs/SPEED-v2.md`](docs/SPEED-v2.md) for the benchmark method and numbers.

---

## Landing page

The showcase page lives in `src/pages/Index.tsx` (Vite + React + TypeScript + Tailwind) and is published to GitHub Pages at **<https://sakshamcozykun.github.io/lan-transfer-buddy/>** by [`.github/workflows/pages.yml`](.github/workflows/pages.yml) on every relevant push to `main`. Its **Download installer** / **Portable .exe** buttons point at the latest GitHub Release assets.

It wears the same **minimal Windows XP "Luna"** look as the app: XP window frames and title bars, a menu bar, classic beveled buttons, a segmented green progress bar, group boxes, an Explorer-style project tree, a Notepad-style protocol note, and a fixed XP taskbar with a live clock.

- **Light & dark mode** — toggle from the taskbar tray (**Dark** / **Light**); the choice is saved in `localStorage["lan-buddy-theme"]`, otherwise the page follows the OS `prefers-color-scheme`. Force a mode for screenshots or sharing with `?theme=light` or `?theme=dark`.
- Theme tokens and all `xp-*` classes live in `src/index.css`.

```powershell
npm install
npm run dev       # local preview
npm run build     # production bundle in dist/
npm test          # vitest: landing page render + theme toggle/restore
```

---

## Notes

- Folder and namespace remain `LanTransfer` for compatibility; the product name is **LAN Transfer Buddy**.
- Transfers are **not encrypted or authenticated**. Every incoming offer requires explicit acceptance, but only use the app on networks you trust.
- Guest Wi-Fi networks with client/AP isolation block device-to-device traffic; use a phone hotspot or a normal home router instead.
