using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using HamsterWeazle.Models;

namespace HamsterWeazle.Services;

// Probe the executable we actually run. A version number alone does not tell
// us which optional codecs a development build or local installation contains.
public sealed record GwCapabilities(string[] Formats, bool Align, bool Reverse, bool SeekRetries)
{
    public static GwCapabilities Parse(string help, string commands)
    {
        var section = Regex.Match(help, @"(?s)FORMAT options:\s*(.+?)\s*Supported file suffixes:");
        var names = Regex.Matches(section.Groups[1].Value, @"\S+").Select(m => m.Value)
            .Where(s => Regex.IsMatch(s, @"^[a-zA-Z0-9_-]+\.[a-zA-Z0-9_.-]+$")).Distinct().ToArray();
        if (names.Length == 0) throw new InvalidDataException("The installed gw did not list any disk formats.");
        return new(names, Regex.IsMatch(commands, @"(?m)^\s*align\s+"), help.Contains("--reverse"), help.Contains("--seek-retries"));
    }

    public static async Task<GwCapabilities> InspectAsync(string exe)
    {
        var commands = await GwTools.QueryAsync(exe, "--help");
        var read = await GwTools.QueryAsync(exe, "read --help");
        return Parse(read, commands);
    }

    public IReadOnlyList<(string Vendor, IReadOnlyList<DiskFormat> Formats)> Menu(bool dmk)
    {
        IEnumerable<string> keys = dmk ? Formats.Append("tandy.dmk") : Formats;
        return keys.Distinct().Select(name =>
        {
            int dot = name.IndexOf('.');
            return new DiskFormat(CfgParser.VendorDisplayName(name[..dot]), name[(dot + 1)..], name);
        }).GroupBy(f => f.Vendor).OrderBy(g => g.Key)
            .Select(g => (g.Key, (IReadOnlyList<DiskFormat>)g.ToArray())).ToArray();
    }
}

public sealed record AlignmentSample(int Head, int Found, int Expected)
{
    public static AlignmentSample? Parse(string line)
    {
        var m = Regex.Match(line, @"^\s*T\d+\.([01])[^:]*:.*?\((\d+)/(\d+) sectors?\)");
        return m.Success && int.TryParse(m.Groups[2].Value, out var ok)
            && int.TryParse(m.Groups[3].Value, out var total) && total > 0 && ok <= total
            ? new(int.Parse(m.Groups[1].Value), ok, total) : null;
    }
}

public static class GwTools
{
    public const string PreviewVersion = "1.24.dev23+g623f6d369";
    public static string CurrentName(string name) => name switch
    {
        "zx.trdos.640" => "zx.trdos.ds80", "zx.quorum.800" => "zx.quorum.ds80", _ => name
    };

    public static bool IsWindowsPackage(string name, string tag) =>
        name.Equals($"greaseweazle-{tag.TrimStart('v')}-win64.zip", StringComparison.OrdinalIgnoreCase);

    public static string? CheckAppleContainer(string path, string format, GwCapabilities? caps)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".d13" or ".d16" or ".do" or ".po")) return null;
        if (ext is ".d13" or ".d16" && caps?.Formats.Contains("apple2.appledos.114") != true)
            return "This file requires newer Greaseweazle tools. Choose Tools → Use preview tools. For 16-sector DOS with stable tools, use .do.";
        string required = ext switch { ".po" => "apple2.prodos.140", ".d13" => "apple2.appledos.114", _ => "apple2.appledos.140" };
        return format == required ? null : $"Choose {required} for {ext} images or save a .img copy in the selected order.";
    }

    public static string Device(string? device)
    {
        if (string.IsNullOrWhiteSpace(device)) return "";
        if (!Regex.IsMatch(device, @"^[a-zA-Z0-9_./:+-]+$") || device.StartsWith('-'))
            throw new ArgumentException("Select a valid device port.");
        return " --device " + device;
    }

    public static string Drive(string? drive) => drive switch
    {
        null or "" => "", "A" or "B" or "0" or "1" or "2" or "3" => " --drive=" + drive,
        _ => throw new ArgumentException("Select a valid drive.")
    };

    public static bool SupportsDs3(string info)
    {
        var m = Regex.Match(info, @"(?im)^\s*Firmware:\s*(\d+\.\d+)(?:\.\d+)?\s*$");
        return m.Success && Version.TryParse(m.Groups[1].Value, out var version) && version >= new Version(1, 7);
    }

    public static async Task RequireDs3Async(string exe, string? port, CancellationToken token = default)
    {
        if (!SupportsDs3(await QueryAsync(exe, "info" + Device(port), token)))
            throw new InvalidOperationException("Shugart DS3 requires confirmed firmware 1.7 or newer. Select DS0–DS2 or a PC drive.");
    }

    public static async Task<string> QueryAsync(string exe, string arguments, CancellationToken token = default,
        Action<string>? output = null, int seconds = 15)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(token);
        timer.CancelAfter(TimeSpan.FromSeconds(seconds));
        var psi = new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        // Stream Python's track updates even when stdout is a pipe.
        psi.Environment["PYTHONUNBUFFERED"] = "1";
        using var p = Process.Start(psi) ?? throw new IOException("Cannot start Greaseweazle.");
        async Task<string> Read(StreamReader stream)
        {
            var result = new System.Text.StringBuilder();
            while (await stream.ReadLineAsync() is { } line) { result.AppendLine(line); output?.Invoke(line); }
            return result.ToString();
        }
        var stdout = Read(p.StandardOutput);
        var stderr = Read(p.StandardError);
        try { await p.WaitForExitAsync(timer.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await p.WaitForExitAsync();
            await Task.WhenAll(stdout, stderr);
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("Greaseweazle did not respond in time.");
        }
        string result = await stdout + await stderr;
        // Both 1.23 and 1.24.dev23 return 1 for the top-level usage screen.
        bool usage = arguments == "--help" && p.ExitCode == 1 && result.Contains("Actions:");
        if ((!usage && p.ExitCode != 0) || Regex.IsMatch(result, @"(?im)^\s*(?:Command Failed:|Error:|\*\* FATAL ERROR)"))
            throw new IOException(result.Trim() is { Length: > 0 } msg ? msg : $"Greaseweazle exited with code {p.ExitCode}.");
        return result;
    }

    public static string[] Diagnostics(GwOptions opts)
    {
        var port = Device(opts.DevicePort);
        return ["info" + port, "bandwidth" + port, "delays" + port, "rpm --nr 5" + port + Drive(opts.Drive)];
    }

    public static string SpeedSummary(string output)
    {
        var speeds = Regex.Matches(output, @"(?i)\b(\d{3}(?:\.\d+)?)\s*RPM\b").Select(m =>
            double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToArray();
        return speeds.Length == 0 ? "No RPM samples. Check the disk and index signal."
            : $"Mean {speeds.Average():F1} RPM   ·   Range {speeds.Min():F1}–{speeds.Max():F1}   ·   {speeds.Length} samples";
    }

    public static string Align(string format, GwOptions opts, int cylinder, int head, int reads)
    {
        ValidateName(format);
        var layout = DiskLayout.ForFormat(format);
        if (cylinder < 0 || cylinder >= (layout?.Cylinders ?? 80) || head < 0 || head >= (layout?.Heads ?? 2)
            || reads is < 2 or > 60) throw new ArgumentException("Choose a valid cylinder, side and 2–60 samples for this format.");
        return $"align --format {format} --tracks c={cylinder}:h={head} --reads {reads} --revs 3"
            + Device(opts.DevicePort) + Drive(opts.Drive) + (opts.Reverse ? " --reverse" : "");
    }

    public static void ValidateName(string name)
    {
        if (name == "tandy.dmk" || !Regex.IsMatch(name, @"^[a-zA-Z0-9_-]+\.[a-zA-Z0-9_.-]+$"))
            throw new ArgumentException("Choose a Greaseweazle disk format.");
    }
}
