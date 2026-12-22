using System.Globalization;
using System.Reflection;
using System.Text;
using System.Threading.Channels;
using LanTransfer.Models;
using LanTransfer.Networking;
using LanTransfer.Protocol;
using LanTransfer.Utils;

namespace LanTransfer.Cli;

internal static class Program
{
    private const string AppName = "LAN Transfer Buddy";

    private static readonly string Version =
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? typeof(Program).Assembly.GetName().Version?.ToString(3)
        ?? "2.2.0";

    private sealed class Options
    {
        public string? Name;
        public string? OutDir;
        public bool? TurboOverride;
        public int Port;
        public bool AutoAccept;
        public bool NoColor;
        public string? To;
        public double WaitSeconds = 10;
        public double TimeoutSeconds = 3;
        public string? File;
    }

    private enum CommandResult
    {
        Continue,
        Quit,
        Eof
    }

    private static async Task<int> Main(string[] args)
    {
        try
        {
            return await RunAsync(args).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ltb: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        string? first = args.Length > 0 ? args[0].ToLowerInvariant() : null;
        switch (first)
        {
            case "help":
            case "--help":
            case "-h":
                PrintHelp();
                return 0;
            case "version":
            case "--version":
            case "-v":
                Console.WriteLine($"{AppName} {Version} (Linux/CLI)");
                return 0;
        }

        string mode = "interactive";
        int start = 0;
        if (first == "send") { mode = "send"; start = 1; }
        else if (first is "receive" or "serve") { mode = "receive"; start = 1; }
        else if (first is "peers" or "list") { mode = "peers"; start = 1; }
        else if (first == "settings") { mode = "settings"; start = 1; }

        if (mode == "settings") return RunSettings(args, start);

        if (!TryParseOptions(args, start, mode, out Options opts, out string error))
        {
            if (error == "__help__")
            {
                PrintHelp();
                return 0;
            }
            Console.Error.WriteLine($"ltb: {error}");
            Console.Error.WriteLine("Run `ltb --help` for usage.");
            return 2;
        }

        if (mode == "send" && string.IsNullOrWhiteSpace(opts.To))
        {
            Console.Error.WriteLine("ltb: send needs --to <peer> (device name, IP, or ip:port).");
            return 2;
        }

        return mode switch
        {
            "send" => await RunSendAsync(opts).ConfigureAwait(false),
            "peers" => await RunPeersAsync(opts).ConfigureAwait(false),
            _ => await RunShellAsync(mode, opts).ConfigureAwait(false)
        };
    }

    // === Argument parsing ==================================================

    private static bool TryParseOptions(string[] args, int start, string mode, out Options options, out string error)
    {
        options = new Options();
        error = string.Empty;
        var positional = new List<string>();

        for (int i = start; i < args.Length; i++)
        {
            string arg = args[i];
            string? NextValue()
            {
                if (i + 1 >= args.Length) return null;
                return args[++i];
            }

            switch (arg)
            {
                case "-h":
                case "--help":
                    error = "__help__";
                    return false;
                case "--name":
                {
                    string? v = NextValue();
                    if (string.IsNullOrWhiteSpace(v))
                    {
                        error = "--name needs a value.";
                        return false;
                    }
                    options.Name = v.Trim().Trim('"');
                    break;
                }
                case "--out":
                {
                    string? v = NextValue();
                    if (string.IsNullOrWhiteSpace(v))
                    {
                        error = "--out needs a folder.";
                        return false;
                    }
                    options.OutDir = v;
                    break;
                }
                case "--turbo":
                    options.TurboOverride = true;
                    break;
                case "--no-turbo":
                    options.TurboOverride = false;
                    break;
                case "--no-color":
                    options.NoColor = true;
                    break;
                case "--port":
                {
                    string? v = NextValue();
                    if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port < 0 || port > 65535)
                    {
                        error = "--port must be a number from 0 to 65535.";
                        return false;
                    }
                    options.Port = port;
                    break;
                }
                case "--yes":
                case "-y":
                    options.AutoAccept = true;
                    break;
                case "--to":
                {
                    if (mode != "send")
                    {
                        error = "--to is only valid with send.";
                        return false;
                    }
                    string? v = NextValue();
                    if (string.IsNullOrWhiteSpace(v))
                    {
                        error = "--to needs a peer.";
                        return false;
                    }
                    options.To = v.Trim();
                    break;
                }
                case "--wait":
                {
                    if (mode != "send")
                    {
                        error = "--wait is only valid with send.";
                        return false;
                    }
                    string? v = NextValue();
                    if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) ||
                        seconds <= 0 || seconds > 3600)
                    {
                        error = "--wait must be a number of seconds (0-3600).";
                        return false;
                    }
                    options.WaitSeconds = seconds;
                    break;
                }
                case "--timeout":
                {
                    if (mode != "peers")
                    {
                        error = "--timeout is only valid with peers.";
                        return false;
                    }
                    string? v = NextValue();
                    if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) ||
                        seconds <= 0 || seconds > 3600)
                    {
                        error = "--timeout must be a number of seconds (0-3600).";
                        return false;
                    }
                    options.TimeoutSeconds = seconds;
                    break;
                }
                default:
                    if (arg.StartsWith("-", StringComparison.Ordinal) && arg != "-")
                    {
                        error = $"Unknown option: {arg}";
                        return false;
                    }
                    positional.Add(arg);
                    break;
            }
        }

        if (mode == "send")
        {
            if (positional.Count == 0)
            {
                error = "send needs a file path.";
                return false;
            }
            if (positional.Count > 1)
            {
                error = "send takes one file path (quote paths with spaces).";
                return false;
            }
            options.File = positional[0];
        }
        else if (positional.Count > 0)
        {
            error = $"Unexpected argument: {positional[0]}";
            return false;
        }

        return true;
    }

    private static int RunSettings(string[] args, int start)
    {
        string? newName = null;
        string? turboValue = null;
        bool noColor = false;
        for (int i = start; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--no-color":
                    noColor = true;
                    break;
                case "-h":
                case "--help":
                    PrintHelp();
                    return 0;
                case "--name":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("ltb: --name needs a value.");
                        return 2;
                    }
                    newName = args[++i];
                    break;
                case "--turbo":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("ltb: --turbo needs on or off.");
                        return 2;
                    }
                    turboValue = args[++i];
                    break;
                default:
                    Console.Error.WriteLine($"ltb: unknown settings option: {args[i]}");
                    return 2;
            }
        }

        if (newName != null)
        {
            string clean = TransferRules.NormalizeOwnDisplayName(newName);
            AppSettings.SaveDisplayName(clean);
            Console.WriteLine($"Display name set to \"{clean}\".");
        }

        if (turboValue != null)
        {
            if (!TryParseOnOff(turboValue, out bool on))
            {
                Console.Error.WriteLine("ltb: --turbo must be on or off.");
                return 2;
            }
            AppSettings.SaveTurboMode(on);
            Console.WriteLine($"Turbo mode {(on ? "enabled (8-16 streams, pipeline 4)" : "disabled (4-8 streams, pipeline 2)")}. Applies to incoming transfers.");
        }

        if (newName != null || turboValue != null) Console.WriteLine();
        PrintSettings(new ConsoleUi(noColor));
        return 0;
    }

    private static bool TryParseOnOff(string value, out bool on)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "on":
            case "true":
            case "1":
            case "yes":
                on = true;
                return true;
            case "off":
            case "false":
            case "0":
            case "no":
                on = false;
                return true;
            default:
                on = false;
                return false;
        }
    }

    // === Modes =============================================================

    private static async Task<int> RunPeersAsync(Options o)
    {
        var ui = new ConsoleUi(o.NoColor);
        string name = ResolveDisplayName(o.Name, save: o.Name != null);
        using var session = new CliSession(
            name, ResolveDownloadsDir(o.OutDir), o.TurboOverride, o.Port,
            AcceptMode.AutoDecline, ui, startDiscovery: true);
        using var shutdown = new CancellationTokenSource();
        var handler = InstallCancelHandler(session, ui, shutdown);
        try
        {
            ui.Info($"Listening as {session.DisplayName} on {session.LocalAddressText}. Searching for {o.TimeoutSeconds:0.#}s...");
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(o.TimeoutSeconds), shutdown.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                ui.WriteLine();
            }
            PrintPeers(session, ui);
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static async Task<int> RunSendAsync(Options o)
    {
        var ui = new ConsoleUi(o.NoColor);
        string name = ResolveDisplayName(o.Name, save: true);
        string downloads = ResolveDownloadsDir(o.OutDir);
        string selector = o.To!;
        bool direct = TryParseEndpoint(selector, out string directHost, out int directPort);

        using var session = new CliSession(
            name, downloads, o.TurboOverride, 0,
            AcceptMode.AutoDecline, ui, startDiscovery: !direct);
        using var shutdown = new CancellationTokenSource();
        var handler = InstallCancelHandler(session, ui, shutdown);
        try
        {
            var fi = new FileInfo(ExpandHome(o.File!));
            if (!fi.Exists)
            {
                ui.Error($"File not found: {fi.FullName}");
                return 1;
            }

            User? peer;
            if (direct)
            {
                peer = SyntheticPeer(directHost, directPort);
            }
            else
            {
                ui.Info($"Sending as {name}. Looking for \"{selector}\"...");
                peer = await ResolvePeerAsync(session, ui, selector, TimeSpan.FromSeconds(o.WaitSeconds), shutdown.Token).ConfigureAwait(false);
            }
            if (peer == null) return 1;

            bool ok = await session.SendFileAsync(fi, peer, shutdown.Token).ConfigureAwait(false);
            return ok ? 0 : 1;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static async Task<int> RunShellAsync(string mode, Options o)
    {
        var ui = new ConsoleUi(o.NoColor);
        bool autoAccept = o.AutoAccept;
        if (mode == "receive" && !autoAccept && Console.IsInputRedirected)
        {
            Console.Error.WriteLine("ltb: `ltb receive` needs a terminal to ask accept/decline. Pass --yes to accept incoming files automatically.");
            return 2;
        }

        string displayName = ResolveDisplayName(o.Name, save: true);
        string downloads = ResolveDownloadsDir(o.OutDir);
        var acceptMode = autoAccept ? AcceptMode.AutoAccept : AcceptMode.Prompt;
        using var session = new CliSession(displayName, downloads, o.TurboOverride, o.Port, acceptMode, ui, startDiscovery: true);
        using var shutdown = new CancellationTokenSource();
        var handler = InstallCancelHandler(session, ui, shutdown);
        try
        {
            PrintStartup(session, ui, mode);
            if (autoAccept) ui.Info("Auto-accepting incoming files (Ctrl+C to stop).");
            PrintShellHelp(ui);
            return await RunLoopAsync(session, ui, shutdown.Token, stayAliveOnEof: autoAccept).ConfigureAwait(false);
        }
        finally
        {
            Console.CancelKeyPress -= handler;
            session.Shutdown();
        }
    }

    // === Interactive / receive loop =======================================

    private static async Task<int> RunLoopAsync(CliSession session, ConsoleUi ui, CancellationToken shutdown, bool stayAliveOnEof)
    {
        var input = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true
        });

        var readerThread = new Thread(() =>
        {
            try
            {
                string? line;
                while ((line = Console.ReadLine()) != null) input.Writer.TryWrite(line);
            }
            catch
            {
                // stdin went away - treat as EOF
            }
            finally
            {
                input.Writer.TryComplete();
            }
        })
        {
            IsBackground = true,
            Name = "ltb-stdin"
        };
        readerThread.Start();

        bool eof = false;
        while (!shutdown.IsCancellationRequested)
        {
            var offer = session.PendingOffer;
            if (offer != null)
            {
                PrintOffer(ui, offer);
                bool got;
                string? answer = null;
                try
                {
                    (got, answer) = await ReadLineAsync(input.Reader, shutdown).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (!got)
                {
                    eof = true;
                    ui.WriteLine();
                    ui.Info("No input available - declining the incoming file.");
                    session.AnswerOffer(offer, false);
                    continue;
                }

                if (Console.IsInputRedirected)
                {
                    ui.WriteLine(answer ?? string.Empty);
                }
                session.AnswerOffer(offer, IsYes(answer));
                continue;
            }

            if (eof)
            {
                // Let an already running send/receive finish before exiting on stdin EOF.
                if (session.IsBusy)
                {
                    try { await Task.Delay(150, shutdown).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                    continue;
                }
                if (!stayAliveOnEof) break;
                try { await Task.Delay(150, shutdown).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                continue;
            }

            bool hasData = false;
            using (var waitCts = CancellationTokenSource.CreateLinkedTokenSource(shutdown))
            {
                waitCts.CancelAfter(150);
                try
                {
                    hasData = await input.Reader.WaitToReadAsync(waitCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    if (shutdown.IsCancellationRequested) break;
                    continue;
                }
            }

            if (!hasData)
            {
                eof = true;
                continue;
            }
            if (!input.Reader.TryRead(out string? rawLine)) continue;

            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0) continue;

            CommandResult result;
            try
            {
                result = await HandleCommandAsync(session, ui, trimmed, input.Reader, shutdown).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (result == CommandResult.Quit) break;
            if (result == CommandResult.Eof) eof = true;
        }

        return 0;
    }

    private static async Task<CommandResult> HandleCommandAsync(
        CliSession session, ConsoleUi ui, string line, ChannelReader<string> reader, CancellationToken shutdown)
    {
        var parts = SplitArgs(line);
        if (parts.Count == 0) return CommandResult.Continue;
        string cmd = parts[0].ToLowerInvariant();
        var args = parts.Skip(1).ToList();

        switch (cmd)
        {
            case "help":
            case "?":
                PrintShellHelp(ui);
                return CommandResult.Continue;

            case "list":
            case "peers":
            case "devices":
            case "l":
                PrintPeers(session, ui);
                return CommandResult.Continue;

            case "send":
            case "s":
                return await HandleSendCommandAsync(session, ui, args, reader, shutdown).ConfigureAwait(false);

            case "cancel":
                if (!session.CancelActive()) ui.Info("No transfer is active.");
                return CommandResult.Continue;

            case "status":
                PrintStatus(session, ui);
                return CommandResult.Continue;

            case "turbo":
                if (args.Count == 0)
                {
                    ui.WriteLine($"Turbo mode: {(session.EffectiveTurbo ? "on (8-16 streams, pipeline 4)" : "off (4-8 streams, pipeline 2)")}" +
                                 $"{(session.TurboOverridden ? " [overridden for this run]" : " [saved]")}");
                    return CommandResult.Continue;
                }
                if (!TryParseOnOff(args[0], out bool on))
                {
                    ui.WriteLine("Usage: turbo [on|off]");
                    return CommandResult.Continue;
                }
                session.SetPersistedTurbo(on);
                ui.Info(on
                    ? "Turbo mode enabled - 8 to 16 streams, pipeline 4. Applies to incoming transfers."
                    : "Turbo mode disabled - 4 to 8 streams, pipeline 2. Applies to incoming transfers.");
                return CommandResult.Continue;

            case "name":
                if (args.Count == 0)
                {
                    ui.WriteLine(session.DisplayName);
                    return CommandResult.Continue;
                }
                string requested = string.Join(" ", args);
                if (string.Equals(TransferRules.NormalizeOwnDisplayName(requested), session.DisplayName, StringComparison.Ordinal))
                {
                    ui.Info("Display name unchanged.");
                }
                else
                {
                    session.UpdateDisplayName(requested);
                }
                return CommandResult.Continue;

            case "downloads":
            case "folder":
                ui.WriteLine(session.DownloadsFolder);
                return CommandResult.Continue;

            case "settings":
            case "prefs":
                PrintSettings(ui, session.DisplayName, session.DownloadsFolder);
                return CommandResult.Continue;

            case "clear":
            case "cls":
                if (ui.IsTty)
                {
                    try { Console.Clear(); } catch { /* ignore */ }
                }
                return CommandResult.Continue;

            case "quit":
            case "exit":
            case "q":
                return CommandResult.Quit;

            default:
                ui.Warn($"Unknown command: {cmd}. Type `help` for the list.");
                return CommandResult.Continue;
        }
    }

    private static async Task<CommandResult> HandleSendCommandAsync(
        CliSession session, ConsoleUi ui, List<string> args, ChannelReader<string> reader, CancellationToken shutdown)
    {
        if (args.Count == 0)
        {
            ui.WriteLine("Usage: send <file> [peer]   (peer: device number, name, or ip[:port])");
            return CommandResult.Continue;
        }

        FileInfo? fi = null;
        string? selector = null;
        string firstTry = ExpandHome(args[0]);
        if (File.Exists(firstTry))
        {
            fi = new FileInfo(firstTry);
            if (args.Count > 1) selector = string.Join(" ", args.Skip(1));
        }
        else
        {
            string joined = ExpandHome(string.Join(" ", args));
            if (File.Exists(joined))
            {
                fi = new FileInfo(joined);
            }
        }

        if (fi == null)
        {
            if (Directory.Exists(firstTry))
                ui.Error($"\"{firstTry}\" is a folder. Only files can be sent.");
            else
                ui.Error($"File not found: {firstTry}");
            return CommandResult.Continue;
        }

        if (session.IsBusy)
        {
            ui.Warn("This device is busy with another transfer. Wait for it to finish or type `cancel`.");
            return CommandResult.Continue;
        }

        var peers = session.GetPeers();
        if (selector == null)
        {
            PrintPeers(session, ui);
            ui.Prompt("Send to (number, name, or ip[:port]): ");
            bool got;
            string? answer = null;
            try
            {
                (got, answer) = await ReadLineAsync(reader, shutdown).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return CommandResult.Quit;
            }
            if (!got)
            {
                ui.WriteLine();
                return CommandResult.Eof;
            }
            if (Console.IsInputRedirected) ui.WriteLine(answer ?? string.Empty);
            selector = (answer ?? string.Empty).Trim();
            if (selector.Length == 0)
            {
                ui.Info("Send cancelled.");
                return CommandResult.Continue;
            }
        }

        User? peer = ResolveInteractivePeer(peers, selector, ui);
        if (peer == null) return CommandResult.Continue;

        _ = session.SendFileAsync(fi, peer, shutdown);
        return CommandResult.Continue;
    }

    private static async Task<(bool GotLine, string? Line)> ReadLineAsync(ChannelReader<string> reader, CancellationToken ct)
    {
        bool has = await reader.WaitToReadAsync(ct).ConfigureAwait(false);
        if (!has) return (false, null);
        reader.TryRead(out string? line);
        return (true, line);
    }

    // === Peer selection ====================================================

    private static User? ResolveInteractivePeer(List<User> peers, string selector, ConsoleUi ui)
    {
        if (int.TryParse(selector, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
        {
            if (index >= 1 && index <= peers.Count) return peers[index - 1];
            ui.Error($"No device number {index}. Type `list` to refresh devices.");
            return null;
        }

        if (TryParseEndpoint(selector, out string host, out int port)) return SyntheticPeer(host, port);

        var matches = peers.Where(p =>
            string.Equals(p.Name, selector, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.IpAddress, selector, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 1) return matches[0];
        if (matches.Count > 1)
        {
            ui.Error($"More than one device matches \"{selector}\" ({string.Join(", ", matches.Select(p => p.ToString()))}). " +
                     "Use the device number or ip:port.");
            return null;
        }

        ui.Error($"No device matches \"{selector}\". Type `list` to see nearby devices, or use ip:port.");
        return null;
    }

    private static async Task<User?> ResolvePeerAsync(CliSession session, ConsoleUi ui, string selector, TimeSpan wait, CancellationToken ct)
    {
        if (TryParseEndpoint(selector, out string host, out int port)) return SyntheticPeer(host, port);

        DateTime deadline = DateTime.UtcNow + wait;
        bool announced = false;
        while (true)
        {
            var peers = session.GetPeers();
            var matches = peers.Where(p =>
                string.Equals(p.Name, selector, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.IpAddress, selector, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 1) return matches[0];
            if (matches.Count > 1)
            {
                ui.Error($"More than one device matches \"{selector}\": {string.Join(", ", matches.Select(p => $"{p.Name} ({p.IpAddress}:{p.ListeningPort})"))}. " +
                         "Pass an ip:port instead.");
                return null;
            }

            if (DateTime.UtcNow >= deadline)
            {
                ui.Error($"No device named \"{selector}\" was found within {wait.TotalSeconds:0.#}s. " +
                         "Try `ltb peers`, or pass ip:port for a direct connection.");
                return null;
            }

            if (!announced)
            {
                ui.Info($"Waiting up to {wait.TotalSeconds:0.#}s for \"{selector}\" (Ctrl+C to stop)...");
                announced = true;
            }

            try
            {
                await Task.Delay(200, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                ui.Info("Cancelled.");
                return null;
            }
        }
    }

    private static bool TryParseEndpoint(string selector, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        int idx = selector.LastIndexOf(':');
        if (idx <= 0 || idx == selector.Length - 1) return false;
        string h = selector.Substring(0, idx).Trim();
        string p = selector.Substring(idx + 1).Trim();
        if (h.StartsWith("[", StringComparison.Ordinal) && h.EndsWith("]", StringComparison.Ordinal))
            h = h.Substring(1, h.Length - 2);
        if (h.Length == 0 || h.Contains(':')) return false; // LTB discovery uses IPv4; IPv6 literals are not supported
        if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) || parsed < 1 || parsed > 65535)
            return false;
        host = h;
        port = parsed;
        return true;
    }

    private static User SyntheticPeer(string host, int port) => new()
    {
        Name = $"{host}:{port}",
        IpAddress = host,
        ListeningPort = port,
        UniqueSessionId = Guid.NewGuid(),
        LastSeen = DateTime.UtcNow
    };

    // === Output helpers ====================================================

    private static void PrintStartup(CliSession session, ConsoleUi ui, string mode)
    {
        ui.Headline($"{AppName} {Version} - Linux/CLI");
        ui.WriteLine($"You are {session.DisplayName} - {session.LocalAddressText}");
        ui.WriteLine($"Saving incoming files to {session.DownloadsFolder}");
        ui.WriteLine($"Turbo mode: {(session.EffectiveTurbo ? "on (8-16 streams, pipeline 4)" : "off (4-8 streams, pipeline 2)")}" +
                     $"{(session.TurboOverridden ? " [this run]" : string.Empty)}");
        if (mode == "receive") ui.WriteLine("Listening for incoming files...");
        ui.WriteLine();
    }

    private static void PrintSettings(ConsoleUi ui, string? overrideName = null, string? overrideDownloads = null)
    {
        string display = overrideName ??
                         AppSettings.LoadDisplayName() ??
                         Environment.UserName;
        display = TransferRules.NormalizeOwnDisplayName(display);
        bool turbo = AppSettings.LoadTurboMode();
        string downloads = overrideDownloads ?? ResolveDownloadsDir(null);

        ui.WriteLine($"{AppName} {Version} settings");
        ui.WriteLine($"  Display name : {display}");
        ui.WriteLine($"  Turbo mode   : {(turbo ? "on (8-16 streams, pipeline 4)" : "off (4-8 streams, pipeline 2)")}");
        ui.WriteLine($"  Downloads    : {downloads}");
        ui.WriteLine($"  Settings file: {AppSettings.SettingsFilePath}");
        ui.WriteLine($"  Theme        : {(AppSettings.LoadDarkTheme() ? "dark" : "light")} (Windows app only)");
    }

    private static void PrintStatus(CliSession session, ConsoleUi ui)
    {
        ui.WriteLine($"You          : {session.DisplayName} - {session.LocalAddressText}");
        ui.WriteLine($"Turbo mode   : {(session.EffectiveTurbo ? "on (8-16 streams, pipeline 4)" : "off (4-8 streams, pipeline 2)")}" +
                     $"{(session.TurboOverridden ? " [this run]" : string.Empty)}");
        ui.WriteLine($"Save folder  : {session.DownloadsFolder}");
        ui.WriteLine($"Devices      : {session.GetPeers().Count} online");
        ui.WriteLine($"Transfer     : {session.ActiveDescription ?? "idle"}");
    }

    private static void PrintPeers(CliSession session, ConsoleUi ui)
    {
        var peers = session.GetPeers();
        if (peers.Count == 0)
        {
            ui.Info("No nearby devices yet. Make sure both are on the same Wi-Fi/LAN and allow UDP 45678.");
            return;
        }

        ui.WriteLine($"Nearby devices ({peers.Count}):");
        for (int i = 0; i < peers.Count; i++)
        {
            ui.WriteLine($"  {i + 1}. {peers[i].Name}  {peers[i].IpAddress}:{peers[i].ListeningPort}");
        }
    }

    private static void PrintOffer(ConsoleUi ui, IncomingOffer offer)
    {
        ui.WriteLine();
        ui.WriteLine($"Incoming file from {offer.SenderLabel} ({offer.SenderIp})");
        ui.WriteLine($"  File: {offer.SafeName} ({ChecksumHelper.FormatFileSize(offer.FileSize)})");
        ui.WriteLine($"  Save: {offer.DestPath}");
        if (offer.PartialBytes > 0)
            ui.WriteLine($"  Resume: {ChecksumHelper.FormatFileSize(offer.PartialBytes)} already on disk will be validated and resumed");
        ui.Prompt("Accept? [y/N]: ");
    }

    private static void PrintShellHelp(ConsoleUi ui)
    {
        ui.WriteLine("Commands:");
        ui.WriteLine("  list, l                  Show nearby devices");
        ui.WriteLine("  send <file> [peer]       Offer a file (peer: number, name, or ip[:port])");
        ui.WriteLine("  cancel                   Cancel the active transfer");
        ui.WriteLine("  status                   Show this device and the active transfer");
        ui.WriteLine("  turbo [on|off]           Show or set Turbo mode for incoming transfers (saved)");
        ui.WriteLine("  name <new name>          Change your display name");
        ui.WriteLine("  downloads                Show where incoming files are saved");
        ui.WriteLine("  settings                 Show saved preferences and paths");
        ui.WriteLine("  help                     Show this help");
        ui.WriteLine("  quit, exit               Leave (Ctrl+C cancels a transfer, or exits when idle)");
        ui.WriteLine();
    }

    private static void PrintHelp()
    {
        Console.WriteLine($"{AppName} {Version} - Linux/CLI");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  ltb [options]                          Interactive: list devices, send files, accept incoming");
        Console.WriteLine("  ltb send <file> --to <peer> [options]   Send one file and wait for Merkle verification");
        Console.WriteLine("  ltb receive [options]                  Stay online for incoming files (accept/decline)");
        Console.WriteLine("  ltb peers [--timeout <sec>]            List nearby devices and exit");
        Console.WriteLine("  ltb settings [--name <n>] [--turbo on|off]");
        Console.WriteLine("  ltb --version | --help");
        Console.WriteLine();
        Console.WriteLine("Peer selector: device name or IP from `ltb peers`, or ip:port for a direct connection.");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --name <name>         Display name for this and future runs (saved in settings.json)");
        Console.WriteLine("  --out <dir>           Folder for incoming files (default ~/Downloads; this run only)");
        Console.WriteLine("  --turbo / --no-turbo  Override Turbo mode for this run (saved toggle: ltb settings --turbo on)");
        Console.WriteLine("  --port <n>            Control port to listen on (default: random 40000-49999)");
        Console.WriteLine("  --yes, -y             Auto-accept incoming files (receive/interactive)");
        Console.WriteLine("  --to <peer>           Target device for send");
        Console.WriteLine("  --wait <seconds>      How long send waits for a named peer (default 10)");
        Console.WriteLine("  --timeout <seconds>   How long peers listens for heartbeats (default 3)");
        Console.WriteLine("  --no-color            Disable ANSI colors");
        Console.WriteLine();
        Console.WriteLine("Examples:");
        Console.WriteLine("  ltb --name Alice                                  Interactive shell");
        Console.WriteLine("  ltb receive --yes --out ~/Videos                  Auto-accept incoming files");
        Console.WriteLine("  ltb send \"game.iso\" --to Bob --wait 15            Discover Bob and send");
        Console.WriteLine("  ltb send movie.mkv --to 192.168.1.20:41234        Direct connection, no discovery needed");
        Console.WriteLine("  ltb settings --turbo on                           Persist Turbo mode for incoming transfers");
        Console.WriteLine();
        Console.WriteLine("Network: UDP 45678 for discovery, TCP 40000-49999 (or --port) for control/data.");
        Console.WriteLine("Wire protocol LTB2 is unchanged, so the CLI interoperates with Windows app 2.0+.");
    }

    private static ConsoleCancelEventHandler InstallCancelHandler(CliSession session, ConsoleUi ui, CancellationTokenSource shutdown)
    {
        bool cancelRequested = false;
        ConsoleCancelEventHandler handler = (_, e) =>
        {
            e.Cancel = true;
            if (session.IsBusy && !cancelRequested)
            {
                cancelRequested = true;
                session.CancelActive();
            }
            else
            {
                ui.WriteLine();
                ui.Info("Shutting down...");
                shutdown.Cancel();
            }
        };
        Console.CancelKeyPress += handler;
        return handler;
    }

    // === Small helpers =====================================================

    private static string ResolveDisplayName(string? nameArg, bool save)
    {
        string? raw = nameArg ?? AppSettings.LoadDisplayName() ?? Environment.UserName;
        string display = TransferRules.NormalizeOwnDisplayName(raw);
        if (save) AppSettings.SaveDisplayName(display);
        return display;
    }

    private static string ResolveDownloadsDir(string? outArg)
    {
        if (!string.IsNullOrWhiteSpace(outArg)) return Path.GetFullPath(ExpandHome(outArg));

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home)) home = Environment.CurrentDirectory;
        return Path.GetFullPath(Path.Combine(home, "Downloads"));
    }

    private static string ExpandHome(string path)
    {
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
            {
                string rest = path.Length > 2 ? path.Substring(2) : string.Empty;
                return rest.Length == 0 ? home : Path.Combine(home, rest);
            }
        }
        return path;
    }

    private static bool IsYes(string? answer)
    {
        string a = (answer ?? string.Empty).Trim().ToLowerInvariant();
        return a is "y" or "yes";
    }

    private static List<string> SplitArgs(string line)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        char quote = '\0';
        bool hasContent = false;

        foreach (char c in line)
        {
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
                else
                {
                    sb.Append(c);
                }
            }
            else if (c == '"' || c == '\'')
            {
                quote = c;
                hasContent = true;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (sb.Length > 0 || hasContent)
                {
                    result.Add(sb.ToString());
                    sb.Clear();
                    hasContent = false;
                }
            }
            else
            {
                sb.Append(c);
            }
        }

        if (sb.Length > 0 || hasContent) result.Add(sb.ToString());
        return result;
    }
}
