# lantransfer buddy

a small windows app for moving files between machines on the same lan.

i made it because i wanted the simple thing. a file on one laptop, the same
file on another laptop, no upload, no account, no shared folder to babysit.

## what it is

LanTransfer Buddy is a Windows 10/11 app built with .NET 8 WPF. the desktop
source is in `desktop/LanTransfer/`. there is also an optional React/Vite docs
site in `src/`, but it is only docs. you do not need node or npm to transfer
files. that part needs Node.js 20+ and npm if you want to run it.

there is no cloud, no accounts, and no server in the middle. the traffic goes
over the local network between the two machines.

## why i made it

i kept needing to move one file across a room. cloud drives felt like the wrong
tool. usb sticks got lost. network shares were fine, but always more setup than
i wanted for a quick copy.

so i made a tiny tool that does a few things on purpose. it finds peers, asks
before sending, copies in parallel, and checks the file at the end. that is
basically the whole idea.

## try it

you need

- windows 10 or 11 on both machines
- the .NET 8 SDK
- both machines on the same lan or wifi subnet
- the firewall ports allowed on both machines

from the repo root

```bash
dotnet build desktop/LanTransfer/LanTransfer.csproj
```

then run

```bash
dotnet run --project desktop/LanTransfer/LanTransfer.csproj
```

for a Release build, add `-c Release`. the exe then lands in
`desktop/LanTransfer/bin/Release/net8.0-windows/`.

if you want to look at the docs site

```bash
npm install
npm run dev
```

to test it, start the app on both machines and use different display names.
within about 5s each one should show up in the other's Online Users list.
pick the other machine, choose Select File & Send, then accept on the other
side. progress shows on both. when it finishes, the file is in `Downloads`.
if that name is already there, a timestamp gets added.

two instances on one machine work too. each one ignores its own session GUID,
so they can see each other. it is a nice way to check the ui without dragging
a second laptop over.

## how it works

discovery is udp. every app sends a heartbeat every 5s with its display name,
ipv4 address, control port, and session GUID. a peer that stays quiet for 15s
is dropped. the GUID filter is why an app does not discover itself. no setup,
just broadcast on the lan.

the control channel is tcp and length prefixed JSON. there is a 4 byte little
endian length in front of each frame, with a 10MB cap. that channel carries
request, accept, reject, and the file details like size, name, and SHA-256.

after accept, the data side starts. up to 4 parallel tcp streams copy ranges
of the file. the sender uses 8MB chunks and 256KB buffers. the receiver writes
into a preallocated `.tmp` file, then renames it once all streams are done.

SHA-256 is computed before sending and after receiving. a mismatch is written
to the activity log. files up to 5GB are streamed from disk, so the whole
file never sits in memory.

the gui is MVVM WPF. `MainViewModel` holds the state and commands. the window
has the online peer list, the accept/reject dialog, progress, and a timestamped
log.

if you want the deeper version, it is in
[docs/architecture.md](docs/architecture.md).

## a few things to know

firewall ports are simple. allow these on both machines.

| traffic | port | note |
| --- | --- | --- |
| udp discovery | 45678 | in and out |
| tcp control | 40000-49999 | in on the receiver |
| tcp data | 50000-60000 | in on sender, out on receiver |

windows defender rules, from an admin shell

```powershell
netsh advfirewall firewall add rule name="LAN Transfer - Discovery" dir=in action=allow protocol=UDP localport=45678
netsh advfirewall firewall add rule name="LAN Transfer - Control"   dir=in action=allow protocol=TCP localport=40000-49999
netsh advfirewall firewall add rule name="LAN Transfer - Data"      dir=in action=allow protocol=TCP localport=50000-60000
```

you can also allow the exe when windows asks on first run. third party
firewalls and ap client isolation still need to allow local subnet traffic.

the honest limits

- no encryption, so do not send anything sensitive on a network you do not trust
- no resume, an interrupted copy starts over and the `.tmp` file is not reused
- one transfer at a time in the ui
- flat lan only, it assumes broadcast works and does not cross routers, vpn, or nat

someday i may add peer trust with SSLStream, resume manifests, a transfer
queue, adaptive chunk sizes and stream counts, compression, and cross subnet
discovery. for now i like that it is small.

## license

MIT (c) 2026 Sakshamcozykun. see [LICENSE](LICENSE).
