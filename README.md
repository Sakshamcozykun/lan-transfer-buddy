# LAN Transfer Buddy

A zero-config peer-to-peer file transfer app for Windows, plus this repository's project showcase / landing page.

Devices on the same Wi-Fi, hotspot or LAN subnet find each other automatically over UDP, offer files over a small TCP control channel, stream the bytes over up to four parallel TCP connections, and verify the result with SHA-256 on both ends. No cloud, no accounts, no cables.

---

## Screenshots

### Windows app — XP light & dark

Both modes ship in the app; switch any time from **Dark mode / Light mode** in the header.

| Light mode | Dark mode |
|---|---|
| ![Main window in light mode](docs/screenshots/app-light.png) | ![Main window in dark mode](docs/screenshots/app-dark.png) |

| Incoming file prompt | Transfer in progress |
|---|---|
| <img src="docs/screenshots/app-incoming-dark.png" width="420" alt="Incoming file dialog in dark mode"/> | <img src="docs/screenshots/app-transfer-dark.png" width="420" alt="Transfer in progress in dark mode"/> |

### Landing page — XP desktop, light & dark

The showcase page matches the app and has its own taskbar theme toggle.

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
│   └── LanTransfer.Tests/        Dependency-free loopback test harness
├── index.html · package.json     Landing page entry & scripts
├── docs/screenshots/             App + landing page captures (light & dark)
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
| **Data channel** | Ephemeral TCP bound before the offer is sent, up to 4 streams, 8 MB target chunks |
| **Integrity** | Streaming SHA-256 on sender and receiver; corrupt downloads are discarded |
| **File safety** | Sanitised leaf names, no overwrites (auto-rename), disk-space check, `.part` temp file moved into place only on completion |
| **Look & feel** | Minimal Windows XP "Luna" UI, Tahoma, segmented green progress bar — light and dark mode (toggle in the header, remembered in `%APPDATA%\LanTransferBuddy\settings.json`) |

### Run it

```powershell
# From the repository root
dotnet run --project src/lan-transfer-source

# Release executable
dotnet build src/lan-transfer-source -c Release
# -> src/lan-transfer-source/bin/Release/net8.0-windows/LanTransfer.exe

# Start with a preset display name (or rename from the window)
.\LanTransfer.exe --name "Alice"

# Self-contained single-file publish
dotnet publish src/lan-transfer-source -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o release
```

Launch it on two devices on the same network, or twice on one computer (`--name Alice` and `--name Bob`) to try it out. On first launch, allow the app on **Private networks** in the Windows Firewall prompt.

See [`src/lan-transfer-source/README.md`](src/lan-transfer-source/README.md) for the protocol walkthrough, firewall rules, architecture notes and known limitations.

---

## Tests

```powershell
dotnet run --project tests/LanTransfer.Tests -c Release
```

Runs the real services over loopback — no mocks, no external packages:

- SHA-256 known vectors, progress overload and size formatting
- Chunk planning from 0 B to 100 GB
- Control channel accept / reject / verification ack
- Transfers at 0 B, 1 B, 513 B, 100 KB, 8 MB, 8.01 MB and 33 MB, byte-exact
- Cancelled receives leave no partial files
- Garbage connections cannot stall a transfer
- Two local discovery instances find each other, propagate a rename and expire a disposed peer
- End-to-end offer → accept → transfer → verify → ack, plus busy rejection

---

## Landing page

The showcase page lives in `src/pages/Index.tsx` (Vite + React + TypeScript + Tailwind). It wears the same **minimal Windows XP "Luna"** look as the app: XP window frames and title bars, a menu bar, classic beveled buttons, a segmented green progress bar, group boxes, an Explorer-style project tree, a Notepad-style protocol note, and a fixed XP taskbar with a live clock.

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
