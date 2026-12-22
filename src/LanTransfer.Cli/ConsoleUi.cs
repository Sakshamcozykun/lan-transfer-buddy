using System;
using System.Threading;
using LanTransfer.Utils;

namespace LanTransfer.Cli;

/// <summary>
/// Thread-safe console output: timestamped log lines, optional ANSI color on a terminal,
/// and an in-place progress line on TTYs (plain sparse lines when redirected).
/// </summary>
internal sealed class ConsoleUi
{
    private readonly object _sync = new();
    private readonly bool _color;
    private int _progressLen;

    public bool IsTty { get; }

    public ConsoleUi(bool noColor)
    {
        IsTty = !Console.IsOutputRedirected;
        _color = !noColor && IsTty && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));
    }

    public void Write(string text)
    {
        lock (_sync)
        {
            ClearInline();
            Console.Write(text);
            Console.Out.Flush();
        }
    }

    public void WriteLine(string text = "")
    {
        lock (_sync)
        {
            ClearInline();
            Console.WriteLine(text);
        }
    }

    /// <summary>Writes a question prompt. On non-TTY output (pipes, logs) it ends the line so scripts can read it.</summary>
    public void Prompt(string text)
    {
        if (IsTty) Write(text);
        else WriteLine(text);
    }

    public void Info(string message) => WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");

    public void Success(string message) => WriteLine(Paint("32", $"[{DateTime.Now:HH:mm:ss}] {message}"));

    public void Warn(string message) => WriteLine(Paint("33", $"[{DateTime.Now:HH:mm:ss}] {message}"));

    public void Error(string message) => WriteLine(Paint("31", $"[{DateTime.Now:HH:mm:ss}] {message}"));

    public void Dim(string message) => WriteLine(Paint("2", message));

    public void Headline(string message) => WriteLine(Paint("1;36", message));

    public void Progress(string label, long done, long total, double bytesPerSecond)
    {
        double pct = total > 0 ? Math.Clamp((double)done / total * 100.0, 0, 100) : 100;
        string doneText = ChecksumHelper.FormatFileSize(done);
        string totalText = ChecksumHelper.FormatFileSize(total);
        string speed = bytesPerSecond > 0 ? ChecksumHelper.FormatFileSize((long)bytesPerSecond) + "/s" : string.Empty;
        string eta = string.Empty;
        if (bytesPerSecond > 0 && total > done)
        {
            double secondsLeft = (total - done) / bytesPerSecond;
            if (secondsLeft > 0 && secondsLeft < 86_400) eta = "ETA " + FormatEta(secondsLeft);
        }

        if (IsTty)
        {
            const int width = 24;
            int filled = (int)Math.Round(pct / 100.0 * width);
            string bar = new string('#', Math.Clamp(filled, 0, width)) + new string('-', Math.Clamp(width - filled, 0, width));
            string text = $"{label} [{bar}] {pct,3:0}%  {doneText} / {totalText}";
            if (speed.Length > 0) text += "  " + speed;
            if (eta.Length > 0) text += "  " + eta;

            lock (_sync)
            {
                ClearInline();
                int max = SafeWindowWidth();
                if (text.Length > max) text = text.Substring(0, Math.Max(10, max - 1));
                Console.Write(text);
                Console.Out.Flush();
                _progressLen = text.Length;
            }
        }
        else
        {
            string text = $"{label} {pct:0}% ({doneText} / {totalText})";
            if (speed.Length > 0) text += " " + speed;
            WriteLine(text);
        }
    }

    public void ClearProgress()
    {
        lock (_sync)
        {
            ClearInline();
        }
    }

    public static string FormatEta(double seconds)
    {
        if (seconds < 60) return $"{Math.Max(1, (int)Math.Ceiling(seconds))}s";
        if (seconds < 3600) return $"{(int)(seconds / 60)}m {(int)(seconds % 60):00}s";
        return $"{(int)(seconds / 3600)}h {(int)(seconds % 3600 / 60):00}m";
    }

    private void ClearInline()
    {
        if (!IsTty || _progressLen <= 0) return;
        Console.Write('\r');
        Console.Write(new string(' ', _progressLen));
        Console.Write('\r');
        Console.Out.Flush();
        _progressLen = 0;
    }

    private string Paint(string code, string text) => _color ? $"\x1b[{code}m{text}\x1b[0m" : text;

    private static int SafeWindowWidth()
    {
        try
        {
            int w = Console.WindowWidth;
            return w > 20 ? w - 1 : 100;
        }
        catch
        {
            return 100;
        }
    }
}
