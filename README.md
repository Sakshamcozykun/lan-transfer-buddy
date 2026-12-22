# LAN Transfer Buddy

A zero-config peer-to-peer file transfer app for Windows, plus this repository's project showcase / landing page — live at **[sakshamcozykun.github.io/lan-transfer-buddy](https://sakshamcozykun.github.io/lan-transfer-buddy/)**.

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
│   └── LanTransfer.Tests/        Dependency-free loopback test harness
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
| **Data channel** | Ephemeral TCP bound before the offer is sent, up to 4 streams, 8 MB target chunks |
| **Integrity** | Streaming SHA-256 on sender and receiver; corrupt downloads are discarded |
| **File safety** | Sanitised leaf names, no overwrites (auto-rename), disk-space check, `.part` temp file moved into place only on completion |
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
4. On the other computer, press **Accept** (or Enter) in the **Incoming file** dialog. The file is saved to **Downloads** and both sides verify the SHA-256 checksum.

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
```

The installer script is [`installer/LanTransferBuddy.iss`](installer/LanTransferBuddy.iss). Pushing to `main` runs [`.github/workflows/release.yml`](.github/workflows/release.yml), which runs the tests, builds the self-contained exe and installer, and creates or updates the GitHub Release for the `<Version>` in `LanTransfer.csproj` (bump it to publish a new version). Launching a local build with `--name "Alice"` skips the name prompt.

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
