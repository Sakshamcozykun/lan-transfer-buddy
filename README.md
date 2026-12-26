# LAN Transfer Buddy

A small, zero-config peer-to-peer file transfer app for Windows and Android, plus a Linux CLI, for moving files between devices on the same Wi-Fi, hotspot or LAN. No cloud, no accounts, no USB sticks. Showcase page: **[sakshamcozykun.github.io/lan-transfer-buddy](https://sakshamcozykun.github.io/lan-transfer-buddy/)**.

## Why I built it

I wanted to send big games to my friends in the hostel and share movies and large videos over my home Wi-Fi. Every option I tried got in the way: cloud drives were slow or capped, USB drives meant walking around, and existing LAN tools felt clunky or needed configuring every time. So I built the tool I wished existed — open it on both computers, see each other, pick a file, accept on the other side. LAN Transfer Buddy is that tool, and it is still how I move big files at home.

## What it does

- **Zero-config discovery** — UDP heartbeats on port `45678`; nearby devices appear automatically and drop off when they go away.
- **Pull-scheduled v2 engine (`LTB2`)** — the receiver pulls 1 MiB blocks over adaptive 4→8 persistent TCP streams (two requests in flight). Opt-in **Turbo** mode uses 8→16 streams with four in flight. Blocks are hashed inline while streaming, so there is no pre-hash pass.
- **Verified on both ends** — both sides build a Merkle root over all block hashes and compare it; a mismatch discards the file.
- **Resume after a drop** — failed receives keep `.ltbpart` + `.ltbmeta`; re-offer the same file and only missing or tampered blocks are fetched.
- **Safe by default** — sanitised file names, never overwrites (auto-renames), disk-space check before accepting, temp file moved into place only on success, 1 TiB max file size.
- **Three front ends, one engine** — a minimal Windows XP "Luna" WPF app in light and dark mode, a .NET MAUI Android app with three looks (Clean, Paper LCD and Dot Matrix), and an `ltb` CLI with the same features. They interoperate over the same protocol (2.0+).
- **Mobile UI** — **Clean** (plain dark, soft rounded cards and bottom sheets), **Retro · Paper LCD** (beige pixel handheld with hard shadows) or **Retro · Dot Matrix** (Nothing-style black glass, Doto dot-matrix type, Signal-red live accents), switchable in Settings. Same discovery, send/accept, Turbo, resume and Merkle verification as the desktop app, plus a live Wi-Fi link chip that warns on 2.4 GHz and links straight to hotspot settings.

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

Ready-made builds are on the **[Releases page](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest)** — no .NET, Visual Studio, Node or build tools needed. The Windows, Android and Linux downloads are attached to the latest GitHub Release; executable files are not stored in the repository tree.

| Download | Platform | Notes |
|---|---|---|
| **[LanTransferBuddy-Setup.exe](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransferBuddy-Setup.exe)** | Windows x64 | Recommended installer: Start Menu/Desktop shortcuts, firewall rule for private networks, uninstaller. |
| [LanTransfer.exe](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransfer.exe) | Windows x64 | Portable single file (~70 MB). Also zipped: [LanTransferBuddy-portable-win-x64.zip](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransferBuddy-portable-win-x64.zip). |
| **[LanTransferBuddy-android.apk](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransferBuddy-android.apk)** | Android 10+ (arm64) | Prebuilt APK (~16 MB), debug-signed for sideloading. Enable "install unknown apps" for your browser/file manager, open the APK and install it. |
| [ltb-linux-x64](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/ltb-linux-x64) | Linux x64 | Self-contained CLI binary (~35 MB). Also packaged: [ltb-linux-x64.tar.gz](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/ltb-linux-x64.tar.gz). |

**Requirements:** 64-bit Windows 10 (1809+) or Windows 11, Android 10+ (arm64), or 64-bit Linux for the CLI. All devices must be on the same Wi-Fi, hotspot or LAN subnet and run **LAN Transfer Buddy 2.0 or newer** (protocol `LTB2`; the Windows app, Android app and Linux CLI all talk to each other).

**Windows:** run it on both computers, pick a display name, allow it on **Private networks** if Windows Firewall asks, select the other computer under **Nearby devices**, click **Select file & send…**, and press **Accept** on the other side. Files are saved to **Downloads**. Builds are unsigned, so SmartScreen may say *"Windows protected your PC"* — click **More info → Run anyway**. Launching with `--name "Alice"` skips the name prompt.

**Android:** download `LanTransferBuddy-android.apk` from Releases and open it on the phone (allow installs from unknown sources when prompted). It is arm64-only and debug-signed, so it is meant for sideloading rather than Play Store distribution. Pick **Clean**, **Paper LCD** or **Dot Matrix** under **Settings → Interface**; incoming files are saved to **Downloads/LAN Transfer Buddy**.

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

## Android app

The .NET MAUI app (`src/LanTransfer.Mobile`) is a full mobile client for phones and tablets running Android 10 (API 29) or newer. It reuses the same `LanTransfer.Core` engine through the portable `LanTransfer.App` coordinator, so it talks to the Windows app and Linux CLI with no protocol changes. A prebuilt arm64 APK (`LanTransferBuddy-android.apk`, ~16 MB) is attached to the [latest Release](https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest); build it yourself with the steps below if you need another ABI or your own signing key.

- **Same features** — nearby-device discovery, pick a file and send, accept/decline incoming offers with a sender/size/resume prompt, multi-stream `LTB2` with link-aware Turbo mode, resume of interrupted receives, Merkle verification on both ends, cancel, progress/speed/ETA, display name, activity log, and a first-run name prompt.
- **Three looks (Settings → Interface)** —
  - **Clean**: dark surface, rounded cards, segmented rounded progress bar, bottom sheets, Manrope type.
  - **Retro**: two screens, persisted under the `retro` style.
    - **Paper LCD**: square pixel panels with hard offset shadows, blocky segmented meter, VT323 / Press Start 2P / Space Mono type, terminal-style log.
    - **Dot Matrix** (Nothing-phone inspired, stored under the legacy `crt` key): pure-black glass with a sparse dot grid, Doto dot-matrix display type (bundled OFL), Space Mono labels, pill controls and rounded outline cards with Signal-red live dots, badges and warnings.
  - The choice is persisted in `settings.json` alongside the name and Turbo flag.
- **Link status + faster receives** — the hero card shows a live chip with the active Wi-Fi band, generation and negotiated link rate (refreshed every few seconds and on network changes; wired and mobile-data links are labelled too). On a 2.4 GHz link the chip turns red, explains that the band caps speed and opens the phone's hotspot settings in one tap. Incoming transfers pick a link-aware preset automatically: Turbo (8–16 streams, 4 blocks in flight) engages on 5 GHz / 6 GHz / wired links even with the Turbo toggle off, while 2.4 GHz links stay on the lighter Standard preset; turning the Turbo toggle on forces Turbo for every incoming receive. The Settings sheet repeats the link status and hotspot shortcut under **Connection**.
- **Where files go** — verified files are published to **Downloads/LAN Transfer Buddy** via MediaStore (no storage permission needed on Android 10+), with **Share** and **Open** actions on the last received file. Unfinished parts stay in the app's private workspace so the next offer of the same file resumes instead of restarting.
- **Background behaviour** — a foreground service (`dataSync`) with an ongoing "ready to receive" notification keeps UDP discovery alive while the app is open; Wi-Fi multicast and, only during an active transfer, a high-performance Wi-Fi lock and partial CPU wake lock are held. The notification switches to "Transfer in progress" while busy. On Android 13+ the app asks for notification permission on first launch. Wi-Fi is preferred over cellular in discovery; Android 15 edge-to-edge insets are handled.
- **Outgoing files** are picked with the system document picker and streamed to a cache copy when a provider only exposes a content URI.

### Building the Android app

On Windows, install the .NET 9 SDK, the `maui-android` workload, JDK 17 and the Android SDK (platform 35, build-tools 35.0.0, platform-tools):

```powershell
dotnet workload install maui-android
dotnet build src/LanTransfer.Mobile -c Debug -f net9.0-android
dotnet build src/LanTransfer.Mobile -c Release -f net9.0-android
dotnet build src/LanTransfer.Mobile -t:Run -f net9.0-android      # deploy to a connected device/emulator
```

The Release build produces a debug-signed `com.sakshamcozykun.lantransferbuddy-Signed.apk` under `src/LanTransfer.Mobile/bin/Release/net9.0-android/`. Point MSBuild at a custom SDK/JDK with `-p:AndroidSdkDirectory=<sdk> -p:JavaHome=<jdk17>` if they are not in the default locations. To install on a phone, enable USB debugging and use `adb install -r <apk>` (or copy the APK to the phone and allow installing from unknown sources).

**iOS:** the project also targets `net9.0-ios` when built on a Mac, with `NSLocalNetworkUsageDescription` and Files-app document sharing configured in `Platforms/iOS/Info.plist`. iOS is not build-verified in this repository and background receiving is limited by iOS suspension, so Android is the supported mobile target for now.

Fonts (Manrope, Space Mono, VT323, Press Start 2P and Doto) are bundled under `src/LanTransfer.Mobile/Resources/Fonts` with their SIL Open Font License texts in `Resources/Fonts/Licenses`.

## Speed

Loopback benchmark (`tools/LanTransfer.Bench`; 6-core Ryzen 5 5625U, NVMe, Windows 11) — **loopback only**, so it measures the engine and TCP stack, not Wi-Fi or Ethernet:

| Version | Mode | File | Median | Best |
|---|---|---|---|---|
| v2.1+ | Standard 4→8 streams, pipeline 2 | 512 MiB | 1164 MiB/s | **1366 MiB/s** |
| v2.1+ | Turbo 8→16 streams, pipeline 4 | 512 MiB | 969 MiB/s | 1089 MiB/s |
| v2.1+ | Standard 4→8 streams, pipeline 2 | 1024 MiB | 946 MiB/s | **1234 MiB/s** |
| v2.1+ | Turbo 8→16 streams, pipeline 4 | 1024 MiB | 667 MiB/s | 692 MiB/s |

Standard beat Turbo on loopback in the same-session sweeps, so on the desktop app **Turbo is off by default**: it exists for high-latency or lossy Wi-Fi/Ethernet links. On mobile, incoming receives auto-select Turbo on 5 GHz / 6 GHz / wired links and Standard on 2.4 GHz. Rerun the benchmark on your own hardware before quoting a number. Full method, earlier versions and raw runs: [`docs/SPEED-v2.md`](docs/SPEED-v2.md).

Real Wi-Fi transfers are capped by the radio link, not the engine. A 2.4 GHz hotspot typically negotiates 144 Mbps (802.11n), which tops out around 15 MB/s; switching the host phone's hotspot to 5 GHz (or using a 5/6 GHz router) is what unlocks faster transfers. The mobile app's link chip shows the live rate so the bottleneck is visible.

## Build from source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) for the Windows app, CLI, core, tests and benchmark (Windows app needs Windows to build/run; core, CLI, tests and benchmark are cross-platform). The Android app additionally needs the .NET 9 SDK, the `maui-android` workload, JDK 17 and the Android SDK — see [Building the Android app](#building-the-android-app):

```powershell
dotnet run --project src/lan-transfer-source                    # Windows app
dotnet run --project src/LanTransfer.Cli                        # CLI (ltb)
dotnet publish src/lan-transfer-source -c Release -r win-x64 -o release\publish
dotnet publish src/LanTransfer.Cli -c Release -r linux-x64 -o release\linux
dotnet build src/LanTransfer.Mobile -c Release -f net9.0-android # Android app (needs .NET 9 + maui-android)
.\build-release.ps1                                             # tests + Windows exe + Linux CLI (+ installer if Inno Setup 6 is installed)
dotnet run --project tests/LanTransfer.Tests -c Release         # 13 loopback test groups
dotnet run --project tests/LanTransfer.App.Tests -c Release     # 6 coordinator tests used by the mobile app
dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 512 --runs 5 --turbo
```

```
src/LanTransfer.Core/       portable net8.0 engine: discovery, control, LTB2 sender/receiver, resume, Merkle, settings, rules
src/LanTransfer.App/        portable net8.0 coordinator extracted from the WPF view model (used by the mobile app + tests)
src/LanTransfer.Mobile/     .NET MAUI app (Android first; iOS target on macOS) — Clean + Paper LCD + Dot Matrix UI, reuses Core
src/lan-transfer-source/    Windows WPF app (net8.0-windows) — UI and orchestration, references Core
src/LanTransfer.Cli/        cross-platform CLI (published as ltb) — references Core
src/pages/Index.tsx         landing page (React + Vite + Tailwind)
tests/LanTransfer.Tests/    13 loopback test groups over real sockets
tests/LanTransfer.App.Tests/ 6 coordinator tests (settings, discovery, verified transfer, Turbo auto, decline, cancel)
tools/LanTransfer.Bench/    loopback throughput benchmark
installer/                  Inno Setup installer script
docs/                       speed notes and screenshots
.github/workflows/          CI: tests → Windows exe + installer + Linux CLI → Release; landing page → Pages
```

Pushing to `main` runs [`.github/workflows/release.yml`](.github/workflows/release.yml): core tests on Windows and Ubuntu, Linux CLI publish + loopback smoke test on Ubuntu, Windows single-file exe + installer, then creates or updates the `v<Version>` release from `LanTransfer.csproj` (bump `<Version>` to publish a new one). The landing page deploys through the Pages workflow. The Android APK is built locally with the steps in [Building the Android app](#building-the-android-app) and attached to the release separately.

## Tests & docs

- `tests/LanTransfer.Tests` runs real services over loopback — no mocks, no external packages (13 groups, ~20 s): SHA-256/Merkle vectors, block planning, control-channel accept/reject and version negotiation, transfers from 0 B to 33 MB, pipelining, Turbo preset, cancellation cleanup, garbage/silent connections, resume (including tampered blocks and changed sources), two-instance discovery and the full offer → accept → transfer → root → verdict flow.
- `tests/LanTransfer.App.Tests` drives the shared `TransferCoordinator` directly (6 tests): settings persistence (name, Turbo, UI style, retro screen), discovery, verified transfer, link-aware Turbo auto-selection on fast and slow links, decline and incoming-offer cancel.
- [`src/lan-transfer-source/README.md`](src/lan-transfer-source/README.md) — protocol walkthrough, firewall rules, architecture notes and known limitations.
- [`docs/SPEED-v2.md`](docs/SPEED-v2.md) — benchmark method and raw numbers.

## Notes

- Folder and namespace remain `LanTransfer` for compatibility; the product name is **LAN Transfer Buddy**.
- Transfers are **not encrypted or authenticated**. Every incoming offer requires explicit acceptance; only use it on networks you trust.
- Guest Wi-Fi networks with client/AP isolation block device-to-device traffic; use a phone hotspot or a normal home router instead.
- The WPF interface is Windows-only; the Android app is .NET MAUI (Android 10+, arm64 APK, debug-signed); the transfer engine and CLI are portable .NET 8 and run on Linux (published as `ltb-linux-x64`).
