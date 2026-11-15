import type { LucideIcon } from "lucide-react";
import {
  ArrowRight,
  Check,
  ChevronRight,
  Download,
  FileCheck2,
  Layers,
  Monitor,
  Network,
  Radio,
  ShieldCheck,
  Terminal,
  Wifi,
  Zap,
} from "lucide-react";

type Feature = {
  icon: LucideIcon;
  title: string;
  description: string;
  tag: string;
};

type Step = {
  number: string;
  icon: LucideIcon;
  title: string;
  description: string;
  port: string;
};

const features: Feature[] = [
  {
    icon: Radio,
    title: "Automatic peer discovery",
    description:
      "UDP heartbeats every 5 seconds populate a live peer list. Stale peers expire after 15 seconds — no IP addresses to type in.",
    tag: "Zero config",
  },
  {
    icon: Network,
    title: "Reliable control channel",
    description:
      "JSON request, accept, and reject messages are framed with a 4-byte length prefix over TCP, so messages never bleed together.",
    tag: "TCP framing",
  },
  {
    icon: Layers,
    title: "Parallel chunk streaming",
    description:
      "Up to 4 TCP streams move contiguous 8 MB chunks with 256 KB buffers, saturating links that choke a single connection.",
    tag: "4 streams",
  },
  {
    icon: ShieldCheck,
    title: "SHA-256 verification",
    description:
      "The sender hashes the file before transfer; the receiver hashes it again afterwards and reports the result in the activity log.",
    tag: "Integrity",
  },
  {
    icon: Download,
    title: "Files up to 5 GB",
    description:
      "Streaming I/O and a pre-allocated temporary file keep memory flat. The final name appears only once every byte has arrived.",
    tag: "Large files",
  },
  {
    icon: Monitor,
    title: "MVVM WPF interface",
    description:
      "A clean Windows desktop UI with an online-user list, accept/reject dialog, live progress, and a timestamped activity log.",
    tag: "Windows app",
  },
];

const steps: Step[] = [
  {
    number: "01",
    icon: Wifi,
    title: "Discover",
    description:
      "Each app broadcasts its name, IP, and control port. Peers appear automatically.",
    port: "UDP 45678",
  },
  {
    number: "02",
    icon: Network,
    title: "Negotiate",
    description:
      "The sender asks permission with filename, size, hash, and data port. The receiver accepts or rejects.",
    port: "TCP 40000–49999",
  },
  {
    number: "03",
    icon: Zap,
    title: "Transfer",
    description:
      "Up to four connections write non-overlapping byte ranges into a pre-allocated file.",
    port: "TCP 50000–60000",
  },
  {
    number: "04",
    icon: FileCheck2,
    title: "Verify",
    description:
      "After the temp file is renamed, SHA-256 is recomputed and compared with the request.",
    port: "SHA-256",
  },
];

const firewallRows = [
  { protocol: "UDP", ports: "45678", direction: "Inbound + outbound", purpose: "Peer discovery heartbeats" },
  { protocol: "TCP", ports: "40000–49999", direction: "Inbound on receiver", purpose: "Control messages and transfer negotiation" },
  { protocol: "TCP", ports: "50000–60000", direction: "Inbound on sender", purpose: "Parallel file data streams" },
];

const navLinks = [
  { label: "Features", href: "#features" },
  { label: "Architecture", href: "#architecture" },
  { label: "Quick start", href: "#quick-start" },
  { label: "Firewall", href: "#firewall" },
];

const Index = () => (
  <div className="min-h-screen bg-slate-950 text-slate-100 antialiased">
    {/* Navigation */}
    <header className="sticky top-0 z-50 border-b border-white/10 bg-slate-950/80 backdrop-blur">
      <div className="mx-auto flex h-16 max-w-6xl items-center justify-between px-5">
        <a href="#top" className="flex items-center gap-3">
          <span className="flex h-9 w-9 items-center justify-center rounded-lg bg-sky-500/15 text-sky-300 ring-1 ring-sky-400/30">
            <Radio className="h-5 w-5" />
          </span>
          <span className="text-sm font-semibold tracking-tight sm:text-base">
            LanTransfer <span className="text-sky-400">Buddy</span>
          </span>
        </a>
        <nav className="hidden items-center gap-7 text-sm text-slate-400 md:flex">
          {navLinks.map((link) => (
            <a
              key={link.href}
              href={link.href}
              className="transition-colors hover:text-white"
            >
              {link.label}
            </a>
          ))}
        </nav>
        <a
          href="#quick-start"
          className="inline-flex items-center gap-2 rounded-lg bg-sky-500 px-4 py-2 text-sm font-semibold text-slate-950 transition-colors hover:bg-sky-400"
        >
          Get started
          <ArrowRight className="h-4 w-4" />
        </a>
      </div>
    </header>

    <main id="top">
      {/* Hero */}
      <section className="relative overflow-hidden border-b border-white/5">
        <div className="pointer-events-none absolute -top-40 left-1/2 h-96 w-[52rem] -translate-x-1/2 rounded-full bg-sky-500/10 blur-3xl" />
        <div className="relative mx-auto grid max-w-6xl gap-12 px-5 py-20 lg:grid-cols-2 lg:items-center lg:py-28">
          <div>
            <div className="inline-flex items-center gap-2 rounded-full border border-sky-400/30 bg-sky-400/10 px-3 py-1 text-xs font-medium text-sky-300">
              <span className="h-1.5 w-1.5 rounded-full bg-sky-400" />
              Windows · .NET 8 · WPF · MIT licensed
            </div>
            <h1 className="mt-6 text-4xl font-bold leading-[1.1] tracking-tight sm:text-5xl lg:text-6xl">
              Move files across your LAN
              <span className="block text-sky-400">without the cloud.</span>
            </h1>
            <p className="mt-6 max-w-xl text-base leading-relaxed text-slate-400 sm:text-lg">
              LanTransfer Buddy finds other computers on your network automatically and sends
              files up to 5 GB through four parallel TCP streams — with SHA-256 checking at the
              other end. No accounts, no uploads, no configuration.
            </p>
            <div className="mt-8 flex flex-wrap items-center gap-3">
              <a
                href="#quick-start"
                className="inline-flex items-center gap-2 rounded-lg bg-sky-500 px-5 py-3 text-sm font-semibold text-slate-950 transition-colors hover:bg-sky-400"
              >
                Build the desktop app
                <ArrowRight className="h-4 w-4" />
              </a>
              <a
                href="#architecture"
                className="inline-flex items-center gap-2 rounded-lg border border-white/15 px-5 py-3 text-sm font-semibold text-slate-200 transition-colors hover:border-white/30 hover:bg-white/5"
              >
                See how it works
                <ChevronRight className="h-4 w-4" />
              </a>
            </div>
            <div className="mt-12 grid max-w-lg grid-cols-2 gap-px overflow-hidden rounded-xl border border-white/10 bg-white/10 sm:grid-cols-4">
              {[
                { value: "4", label: "parallel streams" },
                { value: "8 MB", label: "per chunk" },
                { value: "256 KB", label: "I/O buffer" },
                { value: "5 GB", label: "max file" },
              ].map((stat) => (
                <div key={stat.label} className="bg-slate-950 px-3 py-4 text-center">
                  <div className="text-lg font-semibold text-white">{stat.value}</div>
                  <div className="mt-1 text-[11px] uppercase tracking-wide text-slate-500">
                    {stat.label}
                  </div>
                </div>
              ))}
            </div>
          </div>

          {/* Terminal-style transfer panel */}
          <div className="relative">
            <div className="absolute -inset-4 rounded-3xl bg-gradient-to-br from-sky-500/10 to-transparent blur-2xl" />
            <div className="relative overflow-hidden rounded-2xl border border-white/10 bg-slate-900/90 shadow-2xl shadow-black/40">
              <div className="flex items-center justify-between border-b border-white/10 px-5 py-3">
                <div className="flex items-center gap-1.5">
                  <span className="h-2.5 w-2.5 rounded-full bg-rose-400/70" />
                  <span className="h-2.5 w-2.5 rounded-full bg-amber-400/70" />
                  <span className="h-2.5 w-2.5 rounded-full bg-emerald-400/70" />
                </div>
                <div className="flex items-center gap-2 text-xs text-slate-500">
                  <Terminal className="h-3.5 w-3.5" />
                  PowerShell — LAN session
                </div>
              </div>
              <div className="space-y-4 p-5 font-mono text-xs leading-relaxed sm:p-6 sm:text-sm">
                <div>
                  <p className="text-slate-500"># build the WPF app from the repo root</p>
                  <p className="mt-1 text-slate-200">
                    <span className="text-sky-400">$</span> dotnet build desktop/LanTransfer/LanTransfer.csproj
                  </p>
                </div>
                <div>
                  <p className="text-slate-500"># start it on both machines</p>
                  <p className="mt-1 text-slate-200">
                    <span className="text-sky-400">$</span> dotnet run --project desktop/LanTransfer/LanTransfer.csproj
                  </p>
                </div>
                <div className="rounded-lg border border-white/10 bg-slate-950/70 p-4">
                  <p className="text-slate-500">[11:42:03] Started as &quot;studio-pc&quot; on port 42117</p>
                  <p className="text-slate-500">[11:42:08] Peer found: lab-laptop (192.168.1.24)</p>
                  <p className="text-slate-300">[11:42:19] Peer accepted. Sending 2.4 GB…</p>
                  <p className="text-slate-300">[11:42:47] Progress: 1.8 GB / 2.4 GB (75.0%)</p>
                  <p className="text-emerald-400">[11:43:01] Received — checksum verified ✓</p>
                </div>
                <div className="flex items-center gap-2 text-slate-500">
                  <Check className="h-4 w-4 text-emerald-400" />
                  Direct peer-to-peer. Nothing leaves the LAN.
                </div>
              </div>
            </div>
          </div>
        </div>
      </section>

      {/* Features */}
      <section id="features" className="mx-auto max-w-6xl px-5 py-20 sm:py-24">
        <div className="max-w-2xl">
          <p className="text-xs font-semibold uppercase tracking-[0.2em] text-sky-400">
            Why LanTransfer Buddy
          </p>
          <h2 className="mt-3 text-3xl font-bold tracking-tight sm:text-4xl">
            Built for the way labs and classrooms actually share files
          </h2>
          <p className="mt-4 text-slate-400">
            A small, focused protocol with sensible defaults: automatic discovery, parallel
            streaming, and verification you can see in the log.
          </p>
        </div>
        <div className="mt-12 grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
          {features.map((feature) => {
            const Icon = feature.icon;
            return (
              <article
                key={feature.title}
                className="group rounded-2xl border border-white/10 bg-white/[0.03] p-6 transition-colors hover:border-sky-400/40 hover:bg-white/[0.06]"
              >
                <div className="flex items-start justify-between">
                  <span className="flex h-11 w-11 items-center justify-center rounded-xl bg-sky-500/10 text-sky-300 ring-1 ring-sky-400/20">
                    <Icon className="h-5 w-5" />
                  </span>
                  <span className="rounded-full border border-white/10 px-2.5 py-1 text-[10px] font-medium uppercase tracking-wide text-slate-400">
                    {feature.tag}
                  </span>
                </div>
                <h3 className="mt-5 text-base font-semibold text-white">{feature.title}</h3>
                <p className="mt-2 text-sm leading-relaxed text-slate-400">
                  {feature.description}
                </p>
              </article>
            );
          })}
        </div>
      </section>

      {/* Architecture */}
      <section id="architecture" className="border-y border-white/5 bg-slate-900/40">
        <div className="mx-auto max-w-6xl px-5 py-20 sm:py-24">
          <div className="flex flex-col gap-4 sm:flex-row sm:items-end sm:justify-between">
            <div className="max-w-2xl">
              <p className="text-xs font-semibold uppercase tracking-[0.2em] text-sky-400">
                Architecture
              </p>
              <h2 className="mt-3 text-3xl font-bold tracking-tight sm:text-4xl">
                Four stages, one direct connection
              </h2>
            </div>
            <p className="max-w-md text-sm leading-relaxed text-slate-400">
              Every stage has a single responsibility, so failures are easy to spot in the
              activity log and no component needs a central server.
            </p>
          </div>

          <div className="mt-12 grid gap-4 md:grid-cols-4">
            {steps.map((step, index) => {
              const Icon = step.icon;
              return (
                <div key={step.number} className="relative">
                  <div className="h-full rounded-2xl border border-white/10 bg-slate-950/60 p-5">
                    <div className="flex items-center justify-between">
                      <span className="font-mono text-xs text-slate-500">{step.number}</span>
                      <Icon className="h-5 w-5 text-sky-300" />
                    </div>
                    <h3 className="mt-5 text-lg font-semibold text-white">{step.title}</h3>
                    <p className="mt-2 min-h-[4.5rem] text-sm leading-relaxed text-slate-400">
                      {step.description}
                    </p>
                    <span className="mt-4 inline-block rounded-md bg-white/5 px-2.5 py-1 font-mono text-[11px] text-sky-300">
                      {step.port}
                    </span>
                  </div>
                  {index < steps.length - 1 && (
                    <ChevronRight className="absolute -right-3 top-1/2 hidden h-5 w-5 -translate-y-1/2 text-slate-600 md:block" />
                  )}
                </div>
              );
            })}
          </div>

          <div className="mt-10 flex flex-wrap items-center gap-x-6 gap-y-2 rounded-xl border border-white/10 bg-white/[0.02] px-5 py-4 text-sm text-slate-400">
            <span className="text-slate-200">Wire path</span>
            <span className="font-mono text-xs">WPF View → MainViewModel → Discovery / Control / Transfer services</span>
            <span className="hidden h-4 w-px bg-white/10 sm:block" />
            <span className="font-mono text-xs">SHA-256 before send · SHA-256 after receive</span>
          </div>
        </div>
      </section>

      {/* Quick start */}
      <section id="quick-start" className="mx-auto max-w-6xl px-5 py-20 sm:py-24">
        <div className="max-w-2xl">
          <p className="text-xs font-semibold uppercase tracking-[0.2em] text-sky-400">
            Quick start
          </p>
          <h2 className="mt-3 text-3xl font-bold tracking-tight sm:text-4xl">
            From clone to first transfer
          </h2>
          <p className="mt-4 text-slate-400">
            Requirements: Windows 10/11, the .NET 8 SDK, and two machines on the same LAN.
            Visual Studio 2022 is optional. Node.js is only needed for this documentation site.
          </p>
        </div>

        <div className="mt-12 grid gap-6 lg:grid-cols-2">
          <div className="rounded-2xl border border-white/10 bg-white/[0.03] p-6">
            <div className="flex items-center gap-2 text-sm font-semibold text-white">
              <Terminal className="h-4 w-4 text-sky-300" />
              Desktop app — command line
            </div>
            <ol className="mt-5 space-y-3 text-sm text-slate-400">
              {[
                "Clone the repository and open a terminal in its root folder.",
                "Build the SDK-style project directly — no file copying or NuGet restore steps.",
                "Run one instance on each machine and enter a different display name.",
                "Select the peer, choose a file, and accept the request on the other machine.",
              ].map((item, index) => (
                <li key={item} className="flex gap-3">
                  <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-sky-500/15 font-mono text-[10px] text-sky-300">
                    {index + 1}
                  </span>
                  <span>{item}</span>
                </li>
              ))}
            </ol>
            <div className="mt-6 overflow-x-auto rounded-xl border border-white/10 bg-slate-950 p-4 font-mono text-xs leading-6 text-slate-300">
              <p className="text-slate-500"># from the repository root</p>
              <p><span className="text-sky-400">$</span> dotnet build desktop/LanTransfer/LanTransfer.csproj -c Release</p>
              <p><span className="text-sky-400">$</span> dotnet run --project desktop/LanTransfer/LanTransfer.csproj</p>
            </div>
          </div>

          <div className="rounded-2xl border border-white/10 bg-white/[0.03] p-6">
            <div className="flex items-center gap-2 text-sm font-semibold text-white">
              <Monitor className="h-4 w-4 text-sky-300" />
              Visual Studio &amp; this docs site
            </div>
            <div className="mt-5 space-y-5 text-sm text-slate-400">
              <div>
                <h3 className="font-medium text-slate-200">Visual Studio 2022</h3>
                <p className="mt-1">
                  Open <code className="rounded bg-white/5 px-1.5 py-0.5 font-mono text-xs text-sky-300">desktop/LanTransfer/LanTransfer.csproj</code>,
                  select Debug or Release, and press <kbd className="rounded border border-white/15 px-1.5 py-0.5 font-mono text-[11px]">F5</kbd>.
                  The .NET desktop development workload is required.
                </p>
              </div>
              <div>
                <h3 className="font-medium text-slate-200">Documentation site</h3>
                <p className="mt-1">
                  This React/Vite page is optional. It uses existing Tailwind and lucide-react
                  dependencies only.
                </p>
              </div>
            </div>
            <div className="mt-6 overflow-x-auto rounded-xl border border-white/10 bg-slate-950 p-4 font-mono text-xs leading-6 text-slate-300">
              <p><span className="text-sky-400">$</span> npm install</p>
              <p><span className="text-sky-400">$</span> npm run dev</p>
              <p><span className="text-sky-400">$</span> npm test</p>
            </div>
            <div className="mt-6 rounded-lg border border-amber-400/20 bg-amber-400/5 p-4 text-xs leading-relaxed text-amber-200/80">
              Scope note: discovery uses LAN broadcast, data is unencrypted, there is no resume,
              and the UI runs one transfer at a time. See the architecture docs before using it
              on an untrusted network.
            </div>
          </div>
        </div>
      </section>

      {/* Firewall */}
      <section id="firewall" className="border-y border-white/5 bg-slate-900/40">
        <div className="mx-auto max-w-6xl px-5 py-20 sm:py-24">
          <div className="max-w-2xl">
            <p className="text-xs font-semibold uppercase tracking-[0.2em] text-sky-400">
              Networking
            </p>
            <h2 className="mt-3 text-3xl font-bold tracking-tight sm:text-4xl">
              Firewall ports
            </h2>
            <p className="mt-4 text-slate-400">
              Allow these ports on both machines. Control and data ports are chosen randomly
              inside their documented ranges at startup.
            </p>
          </div>

          <div className="mt-10 overflow-x-auto rounded-2xl border border-white/10">
            <table className="w-full min-w-[640px] text-left text-sm">
              <thead className="bg-white/5 text-xs uppercase tracking-wide text-slate-400">
                <tr>
                  <th className="px-5 py-4 font-medium">Protocol</th>
                  <th className="px-5 py-4 font-medium">Port(s)</th>
                  <th className="px-5 py-4 font-medium">Direction</th>
                  <th className="px-5 py-4 font-medium">Purpose</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-white/5">
                {firewallRows.map((row) => (
                  <tr key={row.ports} className="text-slate-300">
                    <td className="px-5 py-4 font-mono text-sky-300">{row.protocol}</td>
                    <td className="px-5 py-4 font-mono">{row.ports}</td>
                    <td className="px-5 py-4 text-slate-400">{row.direction}</td>
                    <td className="px-5 py-4 text-slate-400">{row.purpose}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <div className="mt-6 overflow-x-auto rounded-xl border border-white/10 bg-slate-950 p-4 font-mono text-xs leading-6 text-slate-400">
            <p className="text-slate-500"># Windows Defender Firewall — run as Administrator</p>
            <p>netsh advfirewall firewall add rule name=&quot;LAN Transfer - Discovery&quot; dir=in action=allow protocol=UDP localport=45678</p>
            <p>netsh advfirewall firewall add rule name=&quot;LAN Transfer - Control&quot; dir=in action=allow protocol=TCP localport=40000-49999</p>
            <p>netsh advfirewall firewall add rule name=&quot;LAN Transfer - Data&quot; dir=in action=allow protocol=TCP localport=50000-60000</p>
          </div>
        </div>
      </section>

      {/* Closing CTA */}
      <section className="mx-auto max-w-6xl px-5 py-20 sm:py-24">
        <div className="relative overflow-hidden rounded-3xl border border-sky-400/20 bg-gradient-to-br from-sky-500/10 via-slate-900 to-slate-900 px-6 py-12 text-center sm:px-12">
          <h2 className="text-3xl font-bold tracking-tight sm:text-4xl">
            Your LAN is already fast enough
          </h2>
          <p className="mx-auto mt-4 max-w-xl text-sm leading-relaxed text-slate-400 sm:text-base">
            Skip the upload, the sign-in, and the size limit. Build the desktop app and send the
            file directly to the person sitting across the room.
          </p>
          <a
            href="#quick-start"
            className="mt-8 inline-flex items-center gap-2 rounded-lg bg-sky-500 px-5 py-3 text-sm font-semibold text-slate-950 transition-colors hover:bg-sky-400"
          >
            Start the quick guide
            <ArrowRight className="h-4 w-4" />
          </a>
        </div>
      </section>
    </main>

    <footer className="border-t border-white/10">
      <div className="mx-auto flex max-w-6xl flex-col gap-3 px-5 py-8 text-sm text-slate-500 sm:flex-row sm:items-center sm:justify-between">
        <div className="flex items-center gap-2">
          <Radio className="h-4 w-4 text-sky-400" />
          <span className="text-slate-300">LanTransfer Buddy</span>
          <span>· MIT © 2026 Sakshamcozykun</span>
        </div>
        <div className="flex flex-wrap gap-5">
          {navLinks.map((link) => (
            <a key={link.href} href={link.href} className="transition-colors hover:text-slate-200">
              {link.label}
            </a>
          ))}
        </div>
      </div>
    </footer>
  </div>
);

export default Index;
