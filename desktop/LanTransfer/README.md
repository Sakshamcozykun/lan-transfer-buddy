# lantransfer desktop

this folder is the desktop app, `desktop/LanTransfer/` from the repo root.
it is windows 10/11, .NET 8 WPF, with no cloud, no accounts, and no server.
no NuGet packages either. the React/Vite docs site is in `src/`.

## what it is

the app finds peers on the same lan, asks before sending, then copies the file
in parallel. the gui is MVVM WPF. `MainViewModel` drives the online user list,
accept/reject dialog, progress bar, and activity log.

## try it

from the repo root

```bash
dotnet build desktop/LanTransfer/LanTransfer.csproj
dotnet run --project desktop/LanTransfer/LanTransfer.csproj
```

from this folder you can use `dotnet build LanTransfer.csproj`. visual studio
2022 works too, open `LanTransfer.csproj` and press F5. add `-c Release` if you
want the `bin/Release/net8.0-windows/` build. enter a display name at startup.

put it on two machines in the same lan or wifi subnet, with different names.
they should see each other in about 5s. send from one, accept on the other.
the file lands in `Downloads`, with a timestamp suffix if the name is used.
two instances on one machine work too, since each ignores its own session GUID.

## how it works

- udp heartbeat every 5s, 15s expiry, self filtered by session GUID
- tcp control channel, 4 byte length prefixed JSON, 10MB frame cap
- up to 4 parallel tcp streams, 8MB chunks, 256KB buffers
- sha-256 before send and after receive, logged in the activity log
- files up to 5GB, streamed from disk
- preallocated `.tmp` file, renamed only when all streams finish

`DiscoveryService` tracks peers in a `ConcurrentDictionary` keyed by session
GUID. `ControlService` does framing. `TransferService` writes the ranges.
256KB buffers keep overhead low, and `TCP_NODELAY` with 64KB socket buffers
suit a lan. wpf state updates go through the dispatcher.

## a few things to know

| traffic | port | note |
| --- | --- | --- |
| udp discovery | 45678 | in and out |
| tcp control | 40000-49999 | in on the receiver |
| tcp data | 50000-60000 | in on sender, out on receiver |

from an admin shell, if you want firewall rules

```powershell
netsh advfirewall firewall add rule name="LAN Transfer - Discovery" dir=in action=allow protocol=UDP localport=45678
netsh advfirewall firewall add rule name="LAN Transfer - Control"   dir=in action=allow protocol=TCP localport=40000-49999
netsh advfirewall firewall add rule name="LAN Transfer - Data"      dir=in action=allow protocol=TCP localport=50000-60000
```

or allow the exe when windows asks. limits are real. no encryption, no
authentication, no resume. the ui does one transfer at a time. this assumes a
flat lan, no router, vpn, or nat traversal.

more detail in [docs/architecture.md](../../docs/architecture.md) and the
[repo readme](../../README.md).

## license

MIT (c) 2026 Sakshamcozykun. see [LICENSE](../../LICENSE).
