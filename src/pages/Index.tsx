import { useEffect, useState, type ReactNode } from "react";
import {
  AlertTriangle,
  ArrowLeftRight,
  ArrowRight,
  Check,
  CheckCircle2,
  ChevronRight,
  Copy,
  Download,
  FileCode2,
  FileCog,
  FileText,
  Folder,
  FolderDown,
  Gauge,
  HardDrive,
  Minus,
  MonitorSmartphone,
  Moon,
  Network,
  Settings,
  ShieldCheck,
  Smartphone,
  Square,
  Sun,
  Terminal,
  Wifi,
  X,
  Zap,
} from "lucide-react";

/* ------------------------------------------------------------------ */
/* Content                                                             */
/* ------------------------------------------------------------------ */

const MENU_ITEMS = ["File", "Edit", "View", "Transfers", "Help"];

const REPO_URL = "https://github.com/Sakshamcozykun/lan-transfer-buddy";
const RELEASES_URL = `${REPO_URL}/releases/latest`;
const DOWNLOAD_BASE = `${REPO_URL}/releases/latest/download`;
const INSTALLER_URL = `${DOWNLOAD_BASE}/LanTransferBuddy-Setup.exe`;
const ANDROID_APK_URL = `${DOWNLOAD_BASE}/LanTransferBuddy-android.apk`;
const PORTABLE_URL = `${DOWNLOAD_BASE}/LanTransfer.exe`;
const PORTABLE_ZIP_URL = `${DOWNLOAD_BASE}/LanTransferBuddy-portable-win-x64.zip`;
const LINUX_CLI_URL = `${DOWNLOAD_BASE}/ltb-linux-x64`;
const LINUX_CLI_TAR_URL = `${DOWNLOAD_BASE}/ltb-linux-x64.tar.gz`;

const STATS = [
  { value: "4→16", label: "adaptive TCP streams" },
  { value: "1366 MiB/s", label: "best loopback benchmark*" },
  { value: "1 TiB", label: "max file size" },
  { value: "0", label: "servers or accounts" },
];

const FEATURES = [
  {
    icon: Wifi,
    title: "Zero-config discovery",
    body: "UDP heartbeats on port 45678 announce each device every two seconds. Peers appear within a second and expire after 15 s of silence, so the list stays honest when someone closes the lid.",
  },
  {
    icon: Zap,
    title: "Pull-scheduled block engine",
    body: "The receiver pulls 1 MiB blocks over 4→8 persistent TCP streams, two requests in flight per stream, ramping only while throughput still climbs. Optional Turbo mode widens that to 8→16 streams with four in flight. No pre-hash pass — bytes start moving immediately.",
  },
  {
    icon: ShieldCheck,
    title: "Merkle-verified on both ends",
    body: "Every block is hashed while it streams. Both ends build the same root over all block hashes and compare it before either reports success. A mismatch discards the file.",
  },
  {
    icon: FolderDown,
    title: "Resume after a drop",
    body: "A failed transfer keeps a .ltbmeta sidecar with per-block hashes. Offer the same file again and the sender re-validates every claimed block — only the missing blocks travel.",
  },
  {
    icon: HardDrive,
    title: "Safe by design",
    body: "Peer-supplied names are reduced to safe leaf names, reserved device names are escaped, existing files are never overwritten, and disk space is checked before the prompt. Downloads land in a temp file and are moved into place only on success.",
  },
  {
    icon: MonitorSmartphone,
    title: "Three front ends, one engine",
    body: "A Windows XP-style WPF app in light and dark, a .NET MAUI Android app with Clean, Paper LCD and Dot Matrix looks, and a Linux CLI all share the same LTB2 engine and interoperate. Phones get a live Wi-Fi link chip with hotspot access in one tap and link-aware Turbo.",
  },
];

const STEPS = [
  {
    title: "Both devices announce themselves",
    body: "Each instance broadcasts a heartbeat with its display name, LAN address and control port. Directed subnet broadcasts are sent alongside 255.255.255.255, and a new peer triggers an immediate announcement.",
    tag: "UDP 45678",
  },
  {
    title: "The sender offers a file",
    body: "Pick a device, choose a file. The app computes a cheap FileId (size, mtime, first and last megabyte), binds its data listener first — so the peer can connect immediately — then sends the version 2 offer.",
    tag: "TCP 40000–49999",
  },
  {
    title: "The receiver decides",
    body: "A dialog shows who is sending, the file name, its size and where it will be saved. Accepting starts the download in the background; declining returns the reason to the sender.",
    tag: "file_request → file_accept",
  },
  {
    title: "Streams pull blocks",
    body: "Over protocol LTB2 the receiver opens 4 streams (ramping to 8 while throughput climbs; Turbo: 8→16 with four requests in flight), sends its resume manifest, then asks for 1 MiB block indices. The sender answers with exact block bytes, hashing each block while it is on the wire; both sides hash inline.",
    tag: "LTB2 · ephemeral TCP",
  },
  {
    title: "Both roots must match",
    body: "Each side computes the root over all block hashes. The receiver reports its root, the sender replies with a verdict, and both windows show verified only when the roots match. A mismatch discards the file.",
    tag: "transfer_complete → verdict",
  },
];

const TREE = [
  { name: "src/LanTransfer.Core/", depth: 0, kind: "folder" as const },
  { name: "LanTransfer.Core.csproj", note: "net8.0 · portable engine", depth: 1, kind: "file" as const },
  { name: "Models/User.cs", note: "peer model, avatar initials", depth: 1, kind: "file" as const },
  { name: "Protocol/MessageModels.cs", note: "wire messages, JSON, limits", depth: 1, kind: "file" as const },
  { name: "Utils/ChecksumHelper.cs", note: "streaming SHA-256", depth: 1, kind: "file" as const },
  { name: "Utils/SpeedDiagnostics.cs", note: "post-transfer link hints", depth: 1, kind: "file" as const },
  { name: "Utils/AppSettings.cs", note: "name, theme, Turbo, UI style", depth: 1, kind: "file" as const },
  { name: "Utils/TransferRules.cs", note: "shared naming & validation", depth: 1, kind: "file" as const },
  { name: "Networking/DiscoveryService.cs", note: "UDP heartbeat, expiry, rename", depth: 1, kind: "file" as const },
  { name: "Networking/ControlService.cs", note: "TCP control channel", depth: 1, kind: "file" as const },
  { name: "Networking/TransferProtocol.cs", note: "LTB2 blocks + Merkle math", depth: 1, kind: "file" as const },
  { name: "Networking/FileSender.cs", note: "pull-based sender", depth: 1, kind: "file" as const },
  { name: "Networking/FileReceiver.cs", note: "scheduler, resume, Merkle root", depth: 1, kind: "file" as const },
  { name: "src/LanTransfer.App/", depth: 0, kind: "folder" as const },
  { name: "LanTransfer.App.csproj", note: "net8.0 · portable coordinator", depth: 1, kind: "file" as const },
  { name: "TransferCoordinator.cs", note: "discovery, offers, Turbo, cancel", depth: 1, kind: "file" as const },
  { name: "src/lan-transfer-source/", depth: 0, kind: "folder" as const },
  { name: "LanTransfer.csproj", note: "net8.0-windows · WPF", depth: 1, kind: "file" as const },
  { name: "App.xaml(.cs)", note: "theme resources, --name parsing", depth: 1, kind: "file" as const },
  { name: "ViewModels/MainViewModel.cs", note: "Windows orchestration", depth: 1, kind: "file" as const },
  { name: "Views/", note: "main window, name / settings / incoming dialogs", depth: 1, kind: "file" as const },
  { name: "src/LanTransfer.Mobile/", depth: 0, kind: "folder" as const },
  { name: "LanTransfer.Mobile.csproj", note: "net9.0-android · .NET MAUI", depth: 1, kind: "file" as const },
  { name: "MainPage.Clean.cs", note: "Clean look", depth: 1, kind: "file" as const },
  { name: "MainPage.Retro.cs", note: "Paper LCD look", depth: 1, kind: "file" as const },
  { name: "MainPage.DotMatrix.cs", note: "Dot Matrix look", depth: 1, kind: "file" as const },
  { name: "Ui/UiTheme.cs", note: "three themes, link presets", depth: 1, kind: "file" as const },
  { name: "src/LanTransfer.Cli/", depth: 0, kind: "folder" as const },
  { name: "LanTransfer.Cli.csproj", note: "net8.0 · published as ltb", depth: 1, kind: "file" as const },
  { name: "Program.cs", note: "shell + send / receive / peers / settings", depth: 1, kind: "file" as const },
  { name: "CliSession.cs", note: "transfers, offers, Turbo, resume", depth: 1, kind: "file" as const },
  { name: "tests/LanTransfer.Tests/", depth: 0, kind: "folder" as const },
  { name: "Program.cs", note: "13 loopback test groups", depth: 1, kind: "file" as const },
  { name: "tests/LanTransfer.App.Tests/", depth: 0, kind: "folder" as const },
  { name: "Program.cs", note: "6 coordinator tests", depth: 1, kind: "file" as const },
  { name: "tools/LanTransfer.Bench/", depth: 0, kind: "folder" as const },
  { name: "Program.cs", note: "loopback throughput benchmark", depth: 1, kind: "file" as const },
];

const COMMANDS = [
  { label: "Run from source", command: "dotnet run --project src/lan-transfer-source" },
  { label: "Release build", command: "dotnet build src/lan-transfer-source -c Release" },
  {
    label: "Single-file publish",
    command: "dotnet publish src/lan-transfer-source -c Release -r win-x64 -o release/publish",
  },
  {
    label: "Linux CLI publish",
    command: "dotnet publish src/LanTransfer.Cli -c Release -r linux-x64 -o release/linux",
  },
  {
    label: "Android build",
    command: "dotnet build src/LanTransfer.Mobile -c Release -f net9.0-android",
  },
  { label: "Send from the Linux CLI", command: "./ltb send movie.mkv --to Bob" },
  { label: "One-shot release build", command: ".\\build-release.ps1" },
  { label: "Run the core tests", command: "dotnet run --project tests/LanTransfer.Tests -c Release" },
  { label: "Coordinator tests", command: "dotnet run --project tests/LanTransfer.App.Tests -c Release" },
  {
    label: "Throughput benchmark",
    command: "dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 1024 --runs 3",
  },
  {
    label: "Turbo benchmark",
    command: "dotnet run --project tools/LanTransfer.Bench -c Release -- --mb 512 --runs 5 --turbo",
  },
];

const CHECKLIST = [
  "Install the Windows app or sideload the Android APK (about 20 seconds)",
  "Open the app on devices on the same Wi-Fi, hotspot or LAN",
  "Pick the other device, send a file, and accept it on the other side",
];

const CHECKS = [
  "SHA-256 vectors, size formatting, 1 MiB block math and Merkle roots",
  "Control channel accept / reject and protocol version 2 negotiation",
  "Transfers from 0 B to 33 MB — byte-exact, matching Merkle roots",
  "Single-stream pipelining, Turbo preset (16 streams, pipeline 4) and cancelled-receive cleanup",
  "Garbage and silent connections cannot stall a transfer",
  "Resume: partial kept, blocks validated, tampered and changed sources re-fetched",
  "Two local discovery instances find each other and drop after expiry",
  "Full offer → accept → transfer → Merkle root → verdict flow",
  "Coordinator tests: settings, discovery, verified transfer, link-aware Turbo, decline and cancel",
  "Linux CLI: core suite runs on Ubuntu, then the published binary sends and verifies a file over loopback in CI",
];

const ENGINEERING_NOTES = [
  {
    title: "Services are testable",
    body: "Discovery, control and transfer classes run headless, so the loopback suite exercises real sockets rather than mocks. A second suite drives the shared coordinator used by Android.",
  },
  {
    title: "One operation at a time",
    body: "An atomic gate rejects a second transfer with a clear reason instead of interleaving progress, files and cancellation tokens.",
  },
  {
    title: "UI thread discipline",
    body: "Every property change from a socket thread is marshalled to the UI dispatcher on Windows and Android, so progress and dialogs never race the interface.",
  },
];

const LIMITS = [
  "One transfer at a time; busy peers decline with a reason.",
  "Both devices need 2.0 or newer (protocol LTB2); older versions are refused with a clear message.",
  "No pause/resume buttons yet — re-offer a failed file to resume; Cancel discards the partial.",
  "No transfer queue, folder packing or live speed graph in 2.2.",
  "Desktop and CLI Turbo mode is opt-in in Settings. On loopback, Standard beat Turbo (4→8 streams, pipeline 2); Turbo targets high-latency or lossy links. Android auto-selects Turbo for incoming receives on 5/6 GHz or wired links and stays on Standard on 2.4 GHz.",
  "Single broadcast domain; no NAT traversal or cross-subnet routing.",
  "*1366 MiB/s is the best of 5 loopback runs on the development laptop in Standard mode (tools/LanTransfer.Bench; Turbo measured 1089 MiB/s best in the same session). Real Wi-Fi/LAN numbers depend on the link and are not tested in CI.",
  "The Android APK is arm64 and debug-signed for sideloading (not a Play Store build); the WPF UI is Windows-only; the transfer engine is portable .NET 8 and also ships as a Linux CLI (ltb-linux-x64, x64).",
];

/* ------------------------------------------------------------------ */
/* Theme hook                                                          */
/* ------------------------------------------------------------------ */

type Theme = "light" | "dark";
const THEME_KEY = "lan-buddy-theme";

function readInitialTheme(): Theme {
  try {
    const query = new URLSearchParams(window.location.search).get("theme");
    if (query === "light" || query === "dark") return query;
  } catch {
    /* ignore malformed URLs */
  }
  try {
    const stored = window.localStorage.getItem(THEME_KEY);
    if (stored === "light" || stored === "dark") return stored;
  } catch {
    /* storage may be blocked */
  }
  return window.matchMedia?.("(prefers-color-scheme: dark)").matches ? "dark" : "light";
}

function useTheme(): [Theme, () => void] {
  const [theme, setTheme] = useState<Theme>(readInitialTheme);

  useEffect(() => {
    const root = document.documentElement;
    root.classList.toggle("dark", theme === "dark");
    root.style.colorScheme = theme;
    try {
      window.localStorage.setItem(THEME_KEY, theme);
    } catch {
      /* ignore */
    }
  }, [theme]);

  return [theme, () => setTheme((current) => (current === "dark" ? "light" : "dark"))];
}

/* ------------------------------------------------------------------ */
/* XP building blocks                                                  */
/* ------------------------------------------------------------------ */

function TitleBar({ title, icon, variant = "window" }: { title: string; icon?: ReactNode; variant?: "window" | "dialog" }) {
  return (
    <div className="xp-titlebar">
      {icon}
      <span className="truncate">{title}</span>
      <div className="ml-auto flex shrink-0 items-center gap-[2px]">
        {variant === "window" && (
          <>
            <span className="xp-title-btn" aria-hidden="true">
              <Minus className="h-3 w-3" strokeWidth={2.6} />
            </span>
            <span className="xp-title-btn" aria-hidden="true">
              <Square className="h-2.5 w-2.5" strokeWidth={2.4} />
            </span>
          </>
        )}
        <span className="xp-title-btn xp-title-btn--close" aria-hidden="true">
          <X className="h-3 w-3" strokeWidth={2.8} />
        </span>
      </div>
    </div>
  );
}

interface XPWindowProps {
  title: string;
  icon?: ReactNode;
  variant?: "window" | "dialog";
  className?: string;
  children: ReactNode;
}

function XPWindow({ title, icon, variant = "window", className = "", children }: XPWindowProps) {
  return (
    <section className={`xp-window ${variant === "dialog" ? "xp-window--compact" : ""} ${className}`}>
      <TitleBar title={title} icon={icon} variant={variant} />
      {children}
    </section>
  );
}

function CopyButton({ text }: { text: string }) {
  const [copied, setCopied] = useState(false);

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(text);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 1600);
    } catch {
      /* clipboard blocked — command remains selectable */
    }
  };

  return (
    <button type="button" onClick={copy} className="xp-btn xp-btn--sm shrink-0" aria-label="Copy command">
      {copied ? <Check className="h-3 w-3" /> : <Copy className="h-3 w-3" />}
      {copied ? "Copied" : "Copy"}
    </button>
  );
}

/* ------------------------------------------------------------------ */
/* Hero app mockup                                                     */
/* ------------------------------------------------------------------ */

function AppMockup() {
  return (
    <div className="relative mx-auto w-full max-w-[440px]">
      {/* Main app window */}
      <XPWindow
        title="LAN Transfer Buddy"
        variant="dialog"
        className="w-[96%]"
        icon={<ArrowLeftRight className="h-3.5 w-3.5 shrink-0" strokeWidth={2.6} />}
      >
        <div className="space-y-2.5 p-3">
          {/* app header */}
          <div className="flex items-center gap-2.5 border-b border-[color:var(--xp-border-soft)] pb-2.5">
            <span className="inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-[4px] bg-[color:var(--xp-accent)] text-white">
              <ArrowLeftRight className="h-4 w-4 -translate-y-px" strokeWidth={2.6} />
            </span>
            <div className="min-w-0 flex-1">
              <p className="text-[12.5px] font-bold leading-tight">LAN Transfer Buddy</p>
              <p className="truncate text-[10.5px] text-[color:var(--xp-muted)]">
                You are <span className="font-bold text-[color:var(--xp-text)]">Alice</span> ·
                192.168.0.104:40508
              </p>
            </div>
          </div>

          {/* nearby devices */}
          <fieldset className="xp-group px-2.5 py-2">
            <legend className="!text-[11px]">
              Nearby devices
              <span className="ml-1 rounded-[2px] border border-[color:var(--xp-border)] bg-[color:var(--xp-face-2)] px-1.5 py-px text-[9.5px] font-bold text-[color:var(--xp-accent)]">
                1 online
              </span>
            </legend>
            <div className="flex items-center gap-2 rounded-[2px] bg-[color:var(--xp-select)] px-2 py-1.5 text-white">
              <span className="inline-flex h-7 w-7 shrink-0 items-center justify-center rounded-full border border-white/40 bg-white/15 text-[10.5px] font-bold">
                BO
              </span>
              <div className="min-w-0 flex-1">
                <p className="text-[11.5px] font-bold leading-tight">Bob</p>
                <p className="truncate text-[9.5px] opacity-80">192.168.0.104:45520</p>
              </div>
              <span className="flex items-center gap-1 text-[9.5px]">
                <span className="h-1.5 w-1.5 rounded-full bg-[#86efac]" />
                Online
              </span>
            </div>
          </fieldset>

          {/* transfer */}
          <fieldset className="xp-group px-2.5 py-2">
            <legend className="!text-[11px]">Transfer</legend>
            <p className="truncate text-[11px] font-bold">Sending “report.pdf” to Bob…</p>
            <div className="xp-progress mt-2 h-[16px]">
              <div className="xp-progress__bar w-[62%]" />
            </div>
            <div className="mt-1.5 flex items-center justify-between text-[9.5px] text-[color:var(--xp-muted)]">
              <span>6.2 MB of 10 MB · 62% · 3.4 MB/s</span>
              <span className="font-mono">8 streams · Turbo</span>
            </div>
            <div className="mt-2 flex justify-end gap-1.5">
              <span className="xp-btn xp-btn--sm pointer-events-none">Cancel</span>
              <span className="xp-btn xp-btn--sm xp-btn--primary pointer-events-none">Send file…</span>
            </div>
          </fieldset>

          {/* activity log */}
          <div>
            <p className="mb-1 text-[10.5px] font-bold">Activity</p>
            <div className="xp-field space-y-0.5 px-2 py-1.5 font-mono text-[9.5px] leading-relaxed text-[color:var(--xp-muted)]">
              <p>[14:45:30] Ready as “Alice” — listening on 192.168.0.104:40508</p>
              <p>[14:45:30] Discovered Bob (192.168.0.104)</p>
              <p>[14:46:02] Offering “report.pdf” (10 MB) to Bob…</p>
              <p className="text-[color:var(--xp-green)]">[14:46:22] Receiver verified “report.pdf” ✓</p>
            </div>
          </div>
        </div>
      </XPWindow>

      {/* Incoming dialog, layered in front */}
      <XPWindow
        title="Incoming file"
        variant="dialog"
        className="relative z-10 -mt-1 ml-auto w-[82%]"
        icon={<Download className="h-3.5 w-3.5 shrink-0" strokeWidth={2.6} />}
      >
        <div className="p-3">
          <div className="flex gap-2.5">
            <span className="inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-full border border-[color:var(--xp-border)] bg-[color:var(--xp-accent-soft)] text-[color:var(--xp-accent)]">
              <ArrowLeftRight className="h-4 w-4" strokeWidth={2.6} />
            </span>
            <p className="text-[11px] leading-relaxed">
              <span className="font-bold">Alice</span> wants to send{" "}
              <span className="font-bold">“report.pdf”</span> (10 MB) to your Downloads folder.
            </p>
          </div>
          <div className="mt-2.5 flex justify-end gap-1.5">
            <span className="xp-btn xp-btn--sm pointer-events-none">Decline</span>
            <span className="xp-btn xp-btn--sm xp-btn--primary pointer-events-none">Accept</span>
          </div>
        </div>
      </XPWindow>
    </div>
  );
}

/* ------------------------------------------------------------------ */
/* Android looks                                                       */
/* ------------------------------------------------------------------ */

type MobileLookId = "clean" | "paper" | "dot";

const MOBILE_LOOKS: { id: MobileLookId; name: string; tag: string; body: string }[] = [
  {
    id: "clean",
    name: "Clean",
    tag: "soft dark",
    body: "Plain dark surface, rounded cards and bottom sheets, a quiet lime accent and Manrope type. Segmented progress and the same one-handed send / accept flow as the desktop app.",
  },
  {
    id: "paper",
    name: "Paper LCD",
    tag: "retro handheld",
    body: "Beige pixel handheld with square panels, hard offset shadows and blocky type. VT323, Press Start 2P and Space Mono carry the terminal-style log and segmented meter.",
  },
  {
    id: "dot",
    name: "Dot Matrix",
    tag: "Nothing-style glass",
    body: "Pure-black glass, a sparse dot grid and Doto dot-matrix display type with Signal-red live dots, badges and pill controls. Built for dark rooms and very large files.",
  },
];

function CleanPhone() {
  return (
    <div className="phone-shell phone-shell--clean" aria-hidden="true">
      <div className="phone-screen phone-screen--clean font-manrope">
        <div className="flex items-center justify-between text-[8px] font-bold text-[#939792]">
          <span>9:41</span>
          <span className="flex items-center gap-1">
            <span className="h-1.5 w-1.5 rounded-full bg-[#BFE38A]" />
            Wi-Fi 6 · 92%
          </span>
        </div>

        <div className="mt-2.5 flex items-center gap-2">
          <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-full bg-[#DDE8B3] text-[10px] font-extrabold text-[#12150F]">
            HP
          </span>
          <div className="min-w-0 flex-1">
            <p className="text-[7px] font-bold uppercase tracking-[0.18em] text-[#939792]">
              LAN Transfer Buddy
            </p>
            <p className="truncate text-[11px] font-semibold text-[#F4F0E4]">Private transfers on Wi-Fi</p>
          </div>
          <Settings className="h-4 w-4 shrink-0 text-[#939792]" strokeWidth={2} />
        </div>

        <div className="mt-3 rounded-[18px] border border-[#272B2E] bg-[#15181A] p-3">
          <div className="flex items-start justify-between gap-2">
            <div>
              <p className="text-[7.5px] font-bold uppercase tracking-[0.14em] text-[#939792]">You are</p>
              <p className="mt-0.5 text-[22px] font-extrabold leading-none text-[#F4F0E4]">HP</p>
            </div>
            <span className="inline-flex items-center gap-1 rounded-full border border-[#DDE8B3]/30 bg-[#1B211A] px-2 py-1 text-[7px] font-semibold text-[#DDE8B3]">
              <span className="h-1 w-1 rounded-full bg-[#BFE38A]" />
              5 GHz · 866 Mbps
            </span>
          </div>
          <p className="mt-2.5 text-[9px] leading-snug text-[#939792]">
            Ready to receive from nearby devices.
          </p>
          <div className="mt-3 flex items-center justify-between gap-2">
            <span className="rounded-full border border-[#272B2E] px-2.5 py-1 text-[8px] font-semibold text-[#939792]">
              Turbo auto
            </span>
            <span className="rounded-full bg-[#DDE8B3] px-3.5 py-1.5 text-[8.5px] font-extrabold text-[#12150F]">
              Send file
            </span>
          </div>
        </div>

        <div className="mt-2.5 rounded-[16px] border border-[#272B2E] bg-[#101214] p-2.5">
          <div className="flex items-center justify-between text-[7.5px] font-bold uppercase tracking-[0.12em] text-[#939792]">
            <span>Nearby devices</span>
            <span>1 online</span>
          </div>
          <div className="mt-2 flex items-center gap-2 rounded-[12px] border border-[#DDE8B3]/50 bg-[#1B211A] px-2 py-1.5">
            <span className="flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-[#262A2D] text-[8px] font-bold text-[#F4F0E4]">
              BO
            </span>
            <div className="min-w-0 flex-1">
              <p className="text-[9.5px] font-bold text-[#F4F0E4]">Bob</p>
              <p className="truncate text-[7.5px] text-[#939792]">Windows · 10.68.234.210</p>
            </div>
            <span className="h-1.5 w-1.5 rounded-full bg-[#BFE38A]" />
          </div>
        </div>

        <div className="mt-2.5">
          <div className="flex items-center justify-between text-[8px] text-[#939792]">
            <span className="font-bold text-[#F4F0E4]">report.pdf</span>
            <span>62% · 3.4 MB/s</span>
          </div>
          <div className="mt-1.5 flex gap-0.5">
            {Array.from({ length: 12 }).map((_, index) => (
              <span
                key={index}
                className={`h-1.5 flex-1 rounded-full ${index < 7 ? "bg-[#DDE8B3]" : "bg-[#262A2D]"}`}
              />
            ))}
          </div>
        </div>
      </div>
    </div>
  );
}

function PaperPhone() {
  return (
    <div className="phone-shell phone-shell--paper" aria-hidden="true">
      <div className="phone-screen phone-screen--paper">
        <div className="flex items-center justify-between font-pixel text-[5.5px] leading-none text-[#5C6150]">
          <span>LTB/02</span>
          <span>5 GHZ</span>
        </div>

        <div className="mt-2.5 flex items-start gap-2">
          <span className="flex h-7 w-7 shrink-0 items-center justify-center bg-[#23261D] font-pixel text-[7px] text-[#EFEBD8]">
            HP
          </span>
          <div className="min-w-0 flex-1">
            <p className="font-pixel text-[7.5px] leading-[1.5] text-[#1F2318]">LAN TRANSFER</p>
            <p className="mt-1 font-mono2 text-[6px] font-bold uppercase tracking-[0.12em] text-[#5C6150]">
              Private / Local / Verified
            </p>
          </div>
        </div>

        <div className="mt-3 border-2 border-[#23261D] bg-[#E6E2CD] p-2.5 shadow-[3px_3px_0_#23261D]">
          <div className="flex items-center justify-between gap-2">
            <p className="font-pixel text-[6px] leading-none text-[#23261D]">YOU ARE HP</p>
            <span className="border border-[#23261D] bg-[#D3DFAD] px-1.5 py-0.5 font-mono2 text-[6px] font-bold text-[#1B2114]">
              5 GHz
            </span>
          </div>
          <p className="mt-2 font-vt323 text-[21px] leading-none text-[#1F2318]">READY TO RECEIVE</p>
          <p className="mt-1 font-mono2 text-[7px] leading-snug text-[#5C6150]">
            866 Mbps link · Turbo auto
          </p>
          <div className="mt-2.5 flex items-center justify-between gap-2">
            <span className="border border-[#23261D] px-2 py-1 font-pixel text-[5.5px] leading-none text-[#23261D]">
              TURBO
            </span>
            <span className="border-2 border-[#23261D] bg-[#23261D] px-2.5 py-1.5 font-pixel text-[6px] leading-none text-[#EFEBD8]">
              SEND FILE
            </span>
          </div>
        </div>

        <div className="mt-3">
          <div className="flex items-center justify-between font-mono2 text-[6.5px] font-bold uppercase tracking-[0.12em] text-[#5C6150]">
            <span>Nearby · 1 online</span>
            <span>Sending</span>
          </div>
          <div className="mt-1.5 flex items-center gap-2 border-2 border-[#23261D] bg-[#E6E2CD] px-2 py-1.5">
            <span className="flex h-6 w-6 shrink-0 items-center justify-center border border-[#23261D] bg-[#23261D] font-pixel text-[6px] text-[#EFEBD8]">
              BO
            </span>
            <div className="min-w-0 flex-1">
              <p className="font-mono2 text-[8.5px] font-bold text-[#1F2318]">Bob</p>
              <p className="truncate font-mono2 text-[6px] text-[#5C6150]">Windows · 10.68.234.210</p>
            </div>
            <span className="h-2 w-2 bg-[#2F5A2A]" />
          </div>
          <div className="mt-2 flex items-center justify-between font-mono2 text-[7px] font-bold text-[#1F2318]">
            <span>REPORT.PDF</span>
            <span>62%</span>
          </div>
          <div className="mt-1 flex gap-0.5">
            {Array.from({ length: 12 }).map((_, index) => (
              <span
                key={index}
                className={`h-2.5 flex-1 border border-[#23261D] ${
                  index < 7 ? "bg-[#23261D]" : "bg-[#B5B09A]"
                }`}
              />
            ))}
          </div>
          <p className="mt-1 font-vt323 text-[13px] leading-none text-[#5C6150]">
            3.4 MB/s · MERKLE ON
          </p>
        </div>
      </div>
    </div>
  );
}

function DotPhone() {
  return (
    <div className="phone-shell phone-shell--dot" aria-hidden="true">
      <div className="phone-screen phone-screen--dot font-mono2">
        <div className="flex items-center justify-between text-[6.5px] uppercase tracking-[0.16em] text-[#8B8B90]">
          <span>(LTB) 00:41</span>
          <span>Wi-Fi 6</span>
        </div>

        <div className="mt-2.5 flex items-start justify-between gap-2">
          <div className="min-w-0">
            <div className="flex items-center gap-1.5">
              <span className="h-2 w-2 shrink-0 rounded-full bg-[#FF3B30]" />
              <p className="font-doto text-[24px] font-black leading-none tracking-tight text-[#F5F5F2]">
                LAN
              </p>
            </div>
            <p className="mt-1 text-[6px] font-bold uppercase tracking-[0.18em] text-[#8B8B90]">
              Private / Local / Verified
            </p>
          </div>
          <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-full bg-[#F5F5F2] font-doto text-[13px] font-black text-[#0A0A0A]">
            HP
          </span>
        </div>

        <div className="mt-3 rounded-[18px] border border-[#2B2B2F] bg-[#0B0B0C] p-3">
          <div className="flex items-start justify-between gap-2">
            <div>
              <p className="text-[6.5px] font-bold uppercase tracking-[0.2em] text-[#8B8B90]">You are</p>
              <p className="mt-0.5 font-doto text-[28px] font-black leading-none text-[#F5F5F2]">HP</p>
            </div>
            <span className="inline-flex items-center gap-1 rounded-full border border-[#FF3B30]/50 px-2 py-1 text-[6.5px] font-bold text-[#FF7A70]">
              <span className="h-1 w-1 rounded-full bg-[#FF3B30]" />
              5 GHz · 866
            </span>
          </div>
          <p className="mt-2 text-[7.5px] leading-relaxed text-[#8B8B90]">
            Ready to receive from nearby devices.
          </p>
          <div className="mt-2.5 flex items-center justify-between gap-2">
            <span className="rounded-full border border-[#2B2B2F] px-2.5 py-1 text-[6.5px] font-bold uppercase tracking-[0.12em] text-[#8B8B90]">
              Turbo auto
            </span>
            <span className="rounded-full bg-[#F5F5F2] px-3 py-1.5 text-[6.5px] font-bold uppercase tracking-[0.12em] text-[#0A0A0A]">
              Send file
            </span>
          </div>
        </div>

        <div className="mt-2.5 rounded-[16px] border border-[#2B2B2F] p-2.5">
          <div className="flex items-center justify-between text-[6.5px] font-bold uppercase tracking-[0.14em] text-[#8B8B90]">
            <span>Nearby devices</span>
            <span className="inline-flex items-center gap-1 text-[#F5F5F2]">
              <span className="h-1 w-1 rounded-full bg-[#FF3B30]" />1 online
            </span>
          </div>
          <div className="mt-2 flex items-center gap-2 rounded-[12px] border border-[#F5F5F2]/30 px-2 py-1.5">
            <span className="flex h-6 w-6 shrink-0 items-center justify-center rounded-full border border-[#2B2B2F] font-doto text-[10px] font-bold text-[#F5F5F2]">
              BO
            </span>
            <div className="min-w-0 flex-1">
              <p className="font-doto text-[13px] font-bold leading-none text-[#F5F5F2]">Bob</p>
              <p className="mt-0.5 truncate text-[6px] text-[#8B8B90]">Windows · 10.68.234.210</p>
            </div>
            <span className="h-1.5 w-1.5 rounded-full bg-[#FF3B30]" />
          </div>
        </div>

        <div className="mt-2.5">
          <div className="flex items-center justify-between text-[6.5px] text-[#8B8B90]">
            <span className="font-doto text-[12px] font-bold text-[#F5F5F2]">report.pdf</span>
            <span>62% · 3.4 MB/s</span>
          </div>
          <div className="mt-1.5 flex gap-0.5">
            {Array.from({ length: 12 }).map((_, index) => (
              <span
                key={index}
                className={`h-1.5 flex-1 rounded-full ${
                  index < 6 ? "bg-[#F5F5F2]" : index === 6 ? "bg-[#FF3B30]" : "bg-[#222225]"
                }`}
              />
            ))}
          </div>
        </div>
      </div>
    </div>
  );
}

function MobileShowcase() {
  return (
    <section id="mobile" className="scroll-mt-6">
      <XPWindow
        title="Android app"
        icon={<Smartphone className="h-4 w-4 shrink-0" strokeWidth={2.4} />}
      >
        <div className="p-5 sm:p-6">
          <div className="max-w-3xl">
            <h2 className="text-[20px] font-bold tracking-tight">Three looks. Same engine on your phone.</h2>
            <p className="mt-1.5 text-[12.5px] leading-relaxed text-[color:var(--xp-muted)]">
              The Android app is a full client, not a companion: discovery, send and accept, resume, Merkle
              verification and Turbo all run on the same portable engine. Pick <span className="font-bold text-[color:var(--xp-text)]">Clean</span>,{" "}
              <span className="font-bold text-[color:var(--xp-text)]">Paper LCD</span> or{" "}
              <span className="font-bold text-[color:var(--xp-text)]">Dot Matrix</span> under{" "}
              <span className="font-bold text-[color:var(--xp-text)]">Settings → Interface</span>.
            </p>
          </div>

          <div className="mt-5 grid gap-3.5 lg:grid-cols-3">
            {MOBILE_LOOKS.map((look) => (
              <div key={look.id} className="xp-group flex flex-col">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <h3 className="text-[12.5px] font-bold">{look.name}</h3>
                  <span className="rounded-[2px] border border-[color:var(--xp-border-soft)] bg-[color:var(--xp-face-2)] px-1.5 py-0.5 text-[10px] font-semibold text-[color:var(--xp-muted)]">
                    {look.tag}
                  </span>
                </div>
                <div className="mt-3 flex flex-1 items-start justify-center">
                  {look.id === "clean" ? <CleanPhone /> : look.id === "paper" ? <PaperPhone /> : <DotPhone />}
                </div>
                <p className="mt-3 text-[12px] leading-relaxed text-[color:var(--xp-muted)]">{look.body}</p>
              </div>
            ))}
          </div>

          <div className="mt-4 flex flex-col gap-2.5 sm:flex-row sm:items-center sm:justify-between">
            <p className="text-[11.5px] leading-relaxed text-[color:var(--xp-muted)]">
              Android 10+ · arm64 APK · ~16 MB · sideload with “install unknown apps” enabled. Incoming files
              land in <span className="font-mono text-[10.5px]">Downloads/LAN Transfer Buddy</span>. On 5/6
              GHz or wired links, incoming receives pick Turbo automatically; on 2.4 GHz the live link chip
              warns you and opens hotspot settings in one tap.
            </p>
            <a
              href={ANDROID_APK_URL}
              target="_blank"
              rel="noreferrer"
              className="xp-btn xp-btn--primary shrink-0 self-start sm:self-auto"
            >
              <Download className="h-3.5 w-3.5" />
              Download Android APK
            </a>
          </div>
        </div>
      </XPWindow>
    </section>
  );
}

/* ------------------------------------------------------------------ */
/* Taskbar                                                             */
/* ------------------------------------------------------------------ */

function WindowsFlag() {
  return (
    <svg viewBox="0 0 16 16" className="h-4 w-4 shrink-0" aria-hidden="true">
      <path d="M1.4 3.1 7 2.3v5.2H1.4z" fill="#F25022" />
      <path d="M7.9 2.2 14.6 1.3v6.2H7.9z" fill="#7FBA00" />
      <path d="M1.4 8.5H7v5.2l-5.6-.8z" fill="#00A4EF" />
      <path d="M7.9 8.5h6.7v6.2l-6.7-.9z" fill="#FFB900" />
    </svg>
  );
}

function Taskbar({ theme, onToggleTheme }: { theme: Theme; onToggleTheme: () => void }) {
  const [now, setNow] = useState(() => new Date());

  useEffect(() => {
    const id = window.setInterval(() => setNow(new Date()), 20_000);
    return () => window.clearInterval(id);
  }, []);

  const time = now.toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
  const nextTheme = theme === "dark" ? "light" : "dark";

  return (
    <footer className="xp-taskbar" aria-label="Taskbar">
      <div className="xp-start" aria-hidden="true">
        <WindowsFlag />
        start
      </div>

      <span className="mx-0.5 hidden h-6 w-px bg-black/25 sm:block" aria-hidden="true" />

      <div className="xp-task hidden sm:inline-flex" aria-hidden="true">
        <span className="inline-flex h-4 w-4 items-center justify-center rounded-[2px] bg-[#0054e3] text-white">
          <ArrowLeftRight className="h-2.5 w-2.5" strokeWidth={3} />
        </span>
        LAN Transfer Buddy
      </div>

      <div className="xp-tray">
        <button
          type="button"
          onClick={onToggleTheme}
          className="xp-tray-btn"
          aria-label={`Switch to ${nextTheme} mode`}
          title={`Switch to ${nextTheme} mode`}
        >
          {theme === "dark" ? <Sun className="h-3.5 w-3.5" /> : <Moon className="h-3.5 w-3.5" />}
          {theme === "dark" ? "Light" : "Dark"}
        </button>
        <span className="hidden text-[12px] tabular-nums sm:inline" aria-label="Current time">
          {time}
        </span>
      </div>
    </footer>
  );
}

/* ------------------------------------------------------------------ */
/* Page                                                                */
/* ------------------------------------------------------------------ */

const Index = () => {
  const [theme, toggleTheme] = useTheme();

  return (
    <div className="xp-desktop pb-[58px]">
      <main className="mx-auto w-full max-w-6xl space-y-10 px-3 pb-10 pt-7 sm:px-6 sm:pt-10">
        {/* ============================== HERO ============================== */}
        <XPWindow
          title="LAN Transfer Buddy"
          icon={<ArrowLeftRight className="h-4 w-4 shrink-0" strokeWidth={2.6} />}
        >
          {/* decorative menu bar */}
          <div className="xp-menubar" aria-hidden="true">
            {MENU_ITEMS.map((item) => (
              <span key={item}>{item}</span>
            ))}
          </div>

          <div className="grid items-center gap-9 p-5 sm:p-8 lg:grid-cols-[1.02fr_1fr] lg:gap-10">
            <div>
              <span className="inline-flex items-center gap-2 rounded-[2px] border border-[color:var(--xp-border)] bg-[color:var(--xp-face-2)] px-2 py-1 text-[11px] font-bold text-[color:var(--xp-muted)]">
                <span className="h-1.5 w-1.5 rounded-full bg-[color:var(--xp-green-bright)]" />
                Windows 10/11 · Android 10+ · Linux CLI · no .NET required
              </span>

              <h1 className="mt-4 text-[30px] font-bold leading-[1.12] tracking-tight sm:text-[38px]">
                Send files straight across
                <span className="block text-[color:var(--xp-accent)]">your own network.</span>
              </h1>

              <p className="mt-4 max-w-xl text-[13px] leading-relaxed text-[color:var(--xp-muted)]">
                LAN Transfer Buddy is a small Windows app, Android app and Linux CLI that move files between
                phones and computers on the same Wi-Fi or LAN — no cloud, no accounts, no cables. Devices find
                each other automatically, transfers run over a receiver-pulled block engine with adaptive
                streams (plus link-aware Turbo), both ends verify the same Merkle root, and an interrupted
                transfer picks up where it stopped.
              </p>

              <div className="mt-6 flex flex-wrap items-center gap-2.5">
                <a href={INSTALLER_URL} target="_blank" rel="noreferrer" className="xp-btn xp-btn--primary">
                  <Download className="h-3.5 w-3.5" />
                  Download installer
                </a>
                <a href={ANDROID_APK_URL} target="_blank" rel="noreferrer" className="xp-btn xp-btn--primary">
                  <Smartphone className="h-3.5 w-3.5" />
                  Android APK
                </a>
                <a href={PORTABLE_URL} target="_blank" rel="noreferrer" className="xp-btn">
                  Portable .exe
                </a>
                <a href={LINUX_CLI_URL} target="_blank" rel="noreferrer" className="xp-btn">
                  <Terminal className="h-3.5 w-3.5" />
                  Linux CLI
                </a>
                <a href="#how-it-works" className="xp-btn">
                  How it works
                  <ChevronRight className="h-3.5 w-3.5" />
                </a>
              </div>
              <p className="mt-2.5 text-[11px] text-[color:var(--xp-muted)]">
                Free and open source · Windows 10 (1809+) or 11 · Android 10+ (arm64) · Linux CLI (x64) · nothing else to install
              </p>

              <dl className="mt-8 grid max-w-lg grid-cols-2 gap-x-4 gap-y-4 sm:grid-cols-4">
                {STATS.map((stat) => (
                  <div key={stat.label}>
                    <dt className="whitespace-nowrap text-[19px] font-bold leading-none tracking-tight text-[color:var(--xp-accent)]">
                      {stat.value}
                    </dt>
                    <dd className="mt-1.5 text-[11px] leading-snug text-[color:var(--xp-muted)]">
                      {stat.label}
                    </dd>
                  </div>
                ))}
              </dl>
            </div>

            <AppMockup />
          </div>

          {/* status bar */}
          <div className="xp-statusbar" aria-hidden="true">
            <span className="xp-statusbar__panel">Ready</span>
            <span className="xp-statusbar__panel hidden sm:inline">UDP 45678 · TCP 40000–49999</span>
            <span className="xp-statusbar__panel hidden md:inline">SHA-256 verified</span>
            <span className="xp-statusbar__panel ml-auto">No cloud</span>
          </div>
        </XPWindow>

        {/* ============================== FEATURES ============================== */}
        <section id="features" className="scroll-mt-6">
          <XPWindow
            title="Features"
            icon={<Zap className="h-4 w-4 shrink-0" strokeWidth={2.4} />}
          >
            <div className="p-5 sm:p-6">
              <div className="mb-5 max-w-2xl">
                <h2 className="text-[20px] font-bold tracking-tight">Small app, careful engineering</h2>
                <p className="mt-1.5 text-[12.5px] leading-relaxed text-[color:var(--xp-muted)]">
                  Everything you need for a reliable transfer between two machines, and nothing you don’t.
                  No service to install, no pairing codes, no upload step in the middle.
                </p>
              </div>

              <div className="grid gap-3.5 md:grid-cols-2 lg:grid-cols-3">
                {FEATURES.map((feature) => (
                  <fieldset key={feature.title} className="xp-group">
                    <legend>
                      <feature.icon className="h-4 w-4 text-[color:var(--xp-accent)]" strokeWidth={2.4} />
                      {feature.title}
                    </legend>
                    <p className="text-[12px] leading-relaxed text-[color:var(--xp-muted)]">{feature.body}</p>
                  </fieldset>
                ))}
              </div>
            </div>
          </XPWindow>
        </section>

        {/* ============================== MOBILE ============================== */}
        <MobileShowcase />

        {/* ============================== HOW IT WORKS ============================== */}
        <section id="how-it-works" className="scroll-mt-6">
          <XPWindow
            title="How it works"
            icon={<Network className="h-4 w-4 shrink-0" strokeWidth={2.4} />}
          >
            <div className="grid gap-7 p-5 sm:p-6 lg:grid-cols-[0.95fr_1.05fr]">
              <div>
                <h2 className="text-[20px] font-bold tracking-tight">Five steps, one connection each way</h2>
                <p className="mt-2 text-[12.5px] leading-relaxed text-[color:var(--xp-muted)]">
                  Discovery is a tiny UDP heartbeat. Everything else is plain TCP: length-prefixed JSON
                  control messages, then raw 1 MiB blocks pulled by the receiver over protocol LTB2.
                </p>

                {/* Notepad-style protocol sheet */}
                <div className="xp-field mt-5 overflow-hidden">
                  <div className="flex items-center justify-between border-b border-[color:var(--xp-border-soft)] bg-[color:var(--xp-face-2)] px-3 py-1.5 text-[11px]">
                    <span className="font-bold">protocol.txt</span>
                    <span className="text-[color:var(--xp-muted)]">Notepad</span>
                  </div>
                  <div className="space-y-2.5 px-3 py-3 text-[11.5px] leading-relaxed">
                    <p>
                      <span className="font-bold text-[color:var(--xp-green)]">UDP :45678</span>{" "}
                      <span className="text-[color:var(--xp-muted)]">
                        heartbeat {"{"} name, ip, port, sessionId {"}"}
                      </span>
                    </p>
                    <p>
                      <span className="font-bold text-[color:var(--xp-accent)]">TCP :40000–49999</span>{" "}
                      <span className="text-[color:var(--xp-muted)]">
                        file_request {"{"} name, size, version: 2, fileId, dataPort {"}"}
                      </span>
                    </p>
                    <p className="pl-[7.4rem] text-[color:var(--xp-muted)]">
                      → file_accept | file_reject {"{"} reason {"}"}
                    </p>
                    <p>
                      <span className="font-bold text-[color:var(--xp-muted)]">LTB2 handshake</span>{" "}
                      <span className="text-[color:var(--xp-muted)]">
                        resume manifest {"{"} blockIndex, sha256 {"}"} ×N → ack 0/1
                      </span>
                    </p>
                    <p>
                      <span className="font-bold text-[color:var(--xp-amber)]">TCP ephemeral ×N</span>{" "}
                      <span className="text-[color:var(--xp-muted)]">
                        [int32 blockIndex] → [1 MiB block bytes]
                      </span>
                    </p>
                    <p>
                      <span className="font-bold text-[color:var(--xp-green)]">TCP control</span>{" "}
                      <span className="text-[color:var(--xp-muted)]">
                        transfer_complete {"{"} success, merkleRoot, controlPort {"}"} → verdict
                      </span>
                    </p>
                  </div>
                </div>
              </div>

              <ol className="space-y-3">
                {STEPS.map((step, index) => (
                  <li key={step.title} className="flex gap-3">
                    <span className="xp-numbox mt-0.5 shrink-0">{index + 1}</span>
                    <div className="min-w-0 flex-1 border-b border-dashed border-[color:var(--xp-border-soft)] pb-3 last:border-0 last:pb-0">
                      <div className="flex flex-wrap items-center gap-x-2.5 gap-y-1">
                        <h3 className="text-[13px] font-bold">{step.title}</h3>
                        <code className="rounded-[2px] border border-[color:var(--xp-border-soft)] bg-[color:var(--xp-face-2)] px-1.5 py-px text-[10px] text-[color:var(--xp-muted)]">
                          {step.tag}
                        </code>
                      </div>
                      <p className="mt-1 text-[12px] leading-relaxed text-[color:var(--xp-muted)]">{step.body}</p>
                    </div>
                  </li>
                ))}
              </ol>
            </div>
          </XPWindow>
        </section>

        {/* ============================== PROJECT ============================== */}
        <section id="project" className="scroll-mt-6">
          <XPWindow
            title="LAN Transfer Buddy — Explorer"
            icon={<Folder className="h-4 w-4 shrink-0 text-[#fcd34d]" strokeWidth={2.4} />}
          >
            {/* address bar */}
            <div className="flex items-center gap-2 border-b border-[color:var(--xp-border-soft)] bg-[color:var(--xp-face-2)] px-3 py-2 text-[11.5px]">
              <span className="hidden text-[color:var(--xp-muted)] sm:inline">Address</span>
              <div className="xp-field flex min-w-0 flex-1 items-center gap-1.5 px-2 py-1 font-mono text-[11px]">
                <Folder className="h-3.5 w-3.5 shrink-0 text-[color:var(--xp-accent)]" />
                <span className="truncate">{"C:\\LanTransfer\\src"}</span>
              </div>
            </div>

            <div className="grid lg:grid-cols-[1.08fr_0.92fr]">
              {/* tree pane */}
              <div className="max-h-[460px] overflow-auto border-b border-[color:var(--xp-border-soft)] p-3 lg:border-b-0 lg:border-r">
                {TREE.map((entry, i) => (
                  <div
                    key={`${entry.name}-${i}`}
                    className="flex items-center gap-1.5 whitespace-nowrap py-[3px] text-[11.5px]"
                    style={{ paddingLeft: entry.depth * 16 }}
                  >
                    {entry.kind === "folder" ? (
                      <Folder className="h-3.5 w-3.5 shrink-0 fill-[#fcd34d] text-[#b8850b]" />
                    ) : entry.name.endsWith(".xaml") || entry.name.includes(".xaml") ? (
                      <FileCode2 className="h-3.5 w-3.5 shrink-0 text-violet-600 dark:text-violet-400" />
                    ) : entry.name.endsWith(".cs") ? (
                      <FileCode2 className="h-3.5 w-3.5 shrink-0 text-sky-600 dark:text-sky-400" />
                    ) : entry.name.endsWith(".csproj") ? (
                      <FileCog className="h-3.5 w-3.5 shrink-0 text-[color:var(--xp-muted)]" />
                    ) : (
                      <FileText className="h-3.5 w-3.5 shrink-0 text-[color:var(--xp-muted)]" />
                    )}
                    <span className={`font-mono ${entry.kind === "folder" ? "font-bold" : ""}`}>{entry.name}</span>
                    {entry.note && (
                      <span className="ml-auto hidden pl-4 text-[10.5px] text-[color:var(--xp-muted)] sm:inline">
                        {entry.note}
                      </span>
                    )}
                  </div>
                ))}
              </div>

              {/* details pane */}
              <div className="p-4 sm:p-5">
                <h2 className="text-[20px] font-bold tracking-tight">A small, readable codebase</h2>
                <p className="mt-2 text-[12.5px] leading-relaxed text-[color:var(--xp-muted)]">
                  Networking, protocol and UI are separated cleanly: <span className="font-mono">LanTransfer.Core</span>{" "}
                  owns sockets, framing, validation and settings, while the portable{" "}
                  <span className="font-mono">LanTransfer.App</span> coordinator — shared by the Android app and
                  its tests — plus the Windows view model and Linux CLI session orchestrate it. The same engine
                  therefore runs unchanged on Windows, Android and Linux.
                </p>

                <div className="mt-4 space-y-3">
                  {ENGINEERING_NOTES.map((item) => (
                    <div key={item.title} className="flex gap-2.5">
                      <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-[color:var(--xp-green)]" />
                      <div>
                        <p className="text-[12.5px] font-bold">{item.title}</p>
                        <p className="mt-0.5 text-[12px] leading-relaxed text-[color:var(--xp-muted)]">
                          {item.body}
                        </p>
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            </div>
          </XPWindow>
        </section>

        {/* ============================== DOWNLOAD ============================== */}
        <section id="download" className="scroll-mt-6">
          <XPWindow title="Download &amp; run" icon={<Download className="h-4 w-4 shrink-0" strokeWidth={2.4} />}>
            <div className="p-5 sm:p-6">
              <div className="flex items-start gap-3.5">
                <span className="hidden h-10 w-10 shrink-0 items-center justify-center rounded-[4px] border border-[color:var(--xp-border)] bg-[color:var(--xp-accent-soft)] text-[color:var(--xp-accent)] sm:inline-flex">
                  <Download className="h-5 w-5" />
                </span>
                <div>
                  <h2 className="text-[20px] font-bold tracking-tight">Download and run in under a minute</h2>
                  <p className="mt-1.5 max-w-3xl text-[12.5px] leading-relaxed text-[color:var(--xp-muted)]">
                    Grab a ready-made build from GitHub Releases. All downloads are self-contained —
                    no .NET, no Visual Studio and no build tools. Install the app on the devices connected
                    to the same Wi-Fi, hotspot or LAN. The Windows app, Android app and Linux CLI all
                    talk to each other over the same LTB2 protocol.
                  </p>
                </div>
              </div>

              <div className="mt-5 grid gap-3.5 md:grid-cols-2">
                <fieldset className="xp-group">
                  <legend>
                    <Download className="h-4 w-4 text-[color:var(--xp-accent)]" strokeWidth={2.4} />
                    Installer (recommended)
                  </legend>
                  <p className="text-[12px] leading-relaxed text-[color:var(--xp-muted)]">
                    Installs LAN Transfer Buddy for everyone on the PC, adds Start Menu and Desktop
                    shortcuts, adds the firewall rule for private networks and registers an uninstaller.
                  </p>
                  <p className="mt-2 font-mono text-[11px] text-[color:var(--xp-muted)]">
                    LanTransferBuddy-Setup.exe · ~67 MB
                  </p>
                  <div className="mt-3 flex flex-wrap items-center gap-2">
                    <a
                      href={INSTALLER_URL}
                      target="_blank"
                      rel="noreferrer"
                      className="xp-btn xp-btn--primary"
                    >
                      <Download className="h-3.5 w-3.5" />
                      Download installer
                    </a>
                  </div>
                </fieldset>

                <fieldset className="xp-group">
                  <legend>
                    <Smartphone className="h-4 w-4 text-[color:var(--xp-accent)]" strokeWidth={2.4} />
                    Android app (APK)
                  </legend>
                  <p className="text-[12px] leading-relaxed text-[color:var(--xp-muted)]">
                    A full Android 10+ client in three switchable looks — Clean, Paper LCD and Dot Matrix.
                    Sideload the arm64 APK; it shares the same discovery, resume, Merkle checks and
                    link-aware Turbo as the desktop app.
                  </p>
                  <p className="mt-2 font-mono text-[11px] text-[color:var(--xp-muted)]">
                    LanTransferBuddy-android.apk · ~16 MB · debug-signed
                  </p>
                  <div className="mt-3 flex flex-wrap items-center gap-2">
                    <a
                      href={ANDROID_APK_URL}
                      target="_blank"
                      rel="noreferrer"
                      className="xp-btn xp-btn--primary"
                    >
                      <Download className="h-3.5 w-3.5" />
                      Download Android APK
                    </a>
                  </div>
                </fieldset>

                <fieldset className="xp-group">
                  <legend>
                    <HardDrive className="h-4 w-4 text-[color:var(--xp-accent)]" strokeWidth={2.4} />
                    Portable exe
                  </legend>
                  <p className="text-[12px] leading-relaxed text-[color:var(--xp-muted)]">
                    One self-contained file. Save it anywhere — even a USB stick — and double-click it.
                    Nothing to install; just delete the file to remove it.
                  </p>
                  <p className="mt-2 font-mono text-[11px] text-[color:var(--xp-muted)]">
                    LanTransfer.exe · ~72 MB
                  </p>
                  <div className="mt-3 flex flex-wrap items-center gap-2">
                    <a
                      href={PORTABLE_URL}
                      target="_blank"
                      rel="noreferrer"
                      className="xp-btn xp-btn--primary"
                    >
                      <Download className="h-3.5 w-3.5" />
                      Download portable exe
                    </a>
                    <a href={PORTABLE_ZIP_URL} target="_blank" rel="noreferrer" className="xp-btn">
                      .zip
                    </a>
                  </div>
                </fieldset>

                <fieldset className="xp-group">
                  <legend>
                    <Terminal className="h-4 w-4 text-[color:var(--xp-accent)]" strokeWidth={2.4} />
                    Linux CLI (x64)
                  </legend>
                  <p className="text-[12px] leading-relaxed text-[color:var(--xp-muted)]">
                    The same engine and features in one self-contained binary: discovery, send, accept or
                    decline, resume, Merkle verification, Turbo mode and saved settings. Run{" "}
                    <code>./ltb</code> for the interactive shell, or script{" "}
                    <code>ltb send / receive / peers / settings</code>.
                  </p>
                  <p className="mt-2 font-mono text-[11px] text-[color:var(--xp-muted)]">
                    ltb-linux-x64 · ~35 MB · chmod +x first
                  </p>
                  <div className="mt-3 flex flex-wrap items-center gap-2">
                    <a
                      href={LINUX_CLI_URL}
                      target="_blank"
                      rel="noreferrer"
                      className="xp-btn xp-btn--primary"
                    >
                      <Download className="h-3.5 w-3.5" />
                      Download Linux CLI
                    </a>
                    <a href={LINUX_CLI_TAR_URL} target="_blank" rel="noreferrer" className="xp-btn">
                      .tar.gz
                    </a>
                  </div>
                </fieldset>
              </div>

              <ul className="mt-5 grid gap-1.5 text-[12px] sm:grid-cols-3">
                {CHECKLIST.map((item) => (
                  <li key={item} className="flex items-start gap-2 text-[color:var(--xp-muted)]">
                    <Check className="mt-0.5 h-3.5 w-3.5 shrink-0 text-[color:var(--xp-green)]" strokeWidth={2.8} />
                    {item}
                  </li>
                ))}
              </ul>

              <div className="xp-field mt-5 space-y-1.5 px-3 py-2.5 text-[11.5px] leading-relaxed text-[color:var(--xp-muted)]">
                <p>
                  <span className="font-bold text-[color:var(--xp-text)]">Windows first run:</span> pick a display
                  name, and allow the app on <span className="font-bold">Private networks</span> if Windows
                  Firewall asks. Builds are unsigned, so SmartScreen may say “Windows protected your PC” —
                  click <span className="font-bold">More info → Run anyway</span>. Received files are saved to
                  Downloads and verified with a Merkle root on both ends. Name, theme and Turbo mode live under{" "}
                  <span className="font-bold">Settings</span> in the app header.
                </p>
                <p>
                  <span className="font-bold text-[color:var(--xp-text)]">Android:</span> open the APK, allow
                  installs from unknown sources and notifications, then choose Clean, Paper LCD or Dot Matrix
                  under <span className="font-bold">Settings → Interface</span>. Incoming files go to{" "}
                  <span className="font-bold">Downloads/LAN Transfer Buddy</span>.
                </p>
                <p>
                  <span className="font-bold text-[color:var(--xp-text)]">Linux CLI:</span>{" "}
                  <code>chmod +x ltb-linux-x64 &amp;&amp; ./ltb-linux-x64 --help</code>. Incoming files go to{" "}
                  <code>~/Downloads</code> (override with <code>--out</code>); settings are saved in{" "}
                  <code>~/.config/LanTransferBuddy/settings.json</code>. Allow UDP 45678 and TCP 40000–49999 in
                  your firewall.
                </p>
              </div>

              <div className="mt-4 flex flex-wrap items-center gap-2">
                <a href={RELEASES_URL} target="_blank" rel="noreferrer" className="xp-btn xp-btn--sm">
                  All releases
                </a>
                <a href={REPO_URL} target="_blank" rel="noreferrer" className="xp-btn xp-btn--sm">
                  Source on GitHub
                </a>
              </div>
            </div>
          </XPWindow>
        </section>

        {/* ============================== BUILD FROM SOURCE ============================== */}
        <section id="quick-start" className="scroll-mt-6">
          <XPWindow title="Build from source" icon={<Terminal className="h-4 w-4 shrink-0" strokeWidth={2.4} />}>
            <div className="p-5 sm:p-6">
              <h2 className="text-[20px] font-bold tracking-tight">For developers</h2>
              <p className="mt-1.5 max-w-3xl text-[12.5px] leading-relaxed text-[color:var(--xp-muted)]">
                You need the .NET 8 SDK for the Windows app, CLI and core tests. The Android app also needs
                the .NET 9 SDK, the <code>maui-android</code> workload, JDK 17 and the Android SDK (platform 35).
                Every push to <code>main</code> runs the loopback tests and publishes fresh Windows and Linux
                downloads through GitHub Actions.
              </p>

              <div className="mt-5 space-y-2.5">
                {COMMANDS.map((item) => (
                  <div key={item.label} className="flex flex-col gap-1.5 sm:flex-row sm:items-center sm:gap-2.5">
                    <span className="w-40 shrink-0 text-[12px] font-bold">{item.label}</span>
                    <code className="xp-field min-w-0 flex-1 overflow-x-auto whitespace-nowrap px-2.5 py-1.5 text-[11.5px]">
                      {item.command}
                    </code>
                    <CopyButton text={item.command} />
                  </div>
                ))}
              </div>
            </div>
          </XPWindow>
        </section>

        {/* ============================== TESTS & NOTES ============================== */}
        <section className="scroll-mt-6">
          <XPWindow
            title="Tests &amp; notes"
            icon={<ShieldCheck className="h-4 w-4 shrink-0" strokeWidth={2.4} />}
          >
            <div className="grid gap-4 p-5 sm:p-6 lg:grid-cols-2">
              <fieldset className="xp-group lg:row-span-2">
                <legend>
                  <CheckCircle2 className="h-4 w-4 text-[color:var(--xp-green)]" strokeWidth={2.4} />
                  Verified over real sockets
                </legend>
                <p className="mb-3 text-[11px] text-[color:var(--xp-muted)]">
                  13 loopback groups + 6 coordinator tests · no test packages · real services over loopback
                </p>
                <ul className="space-y-2">
                  {CHECKS.map((check) => (
                    <li key={check} className="flex items-start gap-2.5 text-[12px] leading-relaxed text-[color:var(--xp-muted)]">
                      <Check className="mt-0.5 h-3.5 w-3.5 shrink-0 text-[color:var(--xp-green)]" strokeWidth={2.8} />
                      {check}
                    </li>
                  ))}
                </ul>
              </fieldset>

              <fieldset className="xp-group">
                <legend>
                  <AlertTriangle className="h-4 w-4 text-[color:var(--xp-amber)]" strokeWidth={2.4} />
                  Security model
                </legend>
                <p className="text-[12px] leading-relaxed text-[color:var(--xp-muted)]">
                  Traffic is <span className="font-bold text-[color:var(--xp-text)]">not encrypted or authenticated</span>.
                  Anyone on the same network can <em>offer</em> a file, and every offer needs an explicit
                  accept — but use it on networks you trust. Client isolation on guest Wi-Fi blocks
                  device-to-device traffic entirely; a phone hotspot is the usual workaround.
                </p>
              </fieldset>

              <fieldset className="xp-group">
                <legend>
                  <Gauge className="h-4 w-4 text-[color:var(--xp-accent)]" strokeWidth={2.4} />
                  Known limits
                </legend>
                <ul className="space-y-1.5 text-[12px] leading-relaxed text-[color:var(--xp-muted)]">
                  {LIMITS.map((limit) => (
                    <li key={limit}>• {limit}</li>
                  ))}
                </ul>
              </fieldset>
            </div>
          </XPWindow>
        </section>

        {/* small end note */}
        <div className="space-y-1 px-2 text-center text-[11px] text-white/85 drop-shadow-[0_1px_1px_rgba(0,0,0,0.45)]">
          <p>LAN Transfer Buddy — peer-to-peer file transfer for Windows, Android and Linux. UDP 45678 · TCP 40000–49999</p>
          <p>
            <a href={RELEASES_URL} target="_blank" rel="noreferrer" className="underline hover:text-white">
              Releases
            </a>
            {" · "}
            <a href={REPO_URL} target="_blank" rel="noreferrer" className="underline hover:text-white">
              Source on GitHub
            </a>
          </p>
        </div>
      </main>

      <Taskbar theme={theme} onToggleTheme={toggleTheme} />
    </div>
  );
};

export default Index;
