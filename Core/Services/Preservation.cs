using HamsterWeazle.Models;

namespace HamsterWeazle.Services;

public static class Preservation
{
    public static readonly string[] OutputTypes = [".img", ".scp", ".hfe", ".adf", ".st", ".do", ".po", ".d13", ".d64", ".d71", ".d81", ".ima"];

    public static string NewImage(string directory, string label, string extension) =>
        Path.Combine(directory, $"{label}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}{extension}");

    private static string Quote(string path)
    {
        if (path.IndexOfAny(['"', '\r', '\n']) >= 0) throw new ArgumentException("Unsupported character in image path.");
        return "\"" + Path.GetFullPath(path) + "\"";
    }

    public static string CaptureCommand(string destination, string format, GwOptions options)
    {
        GwTools.ValidateName(format);
        var layout = DiskLayout.ForFormat(format)
            ?? throw new InvalidOperationException("Choose a format with known geometry for the physical capture. Other formats can be tried on the saved file.");
        if (!destination.EndsWith(".scp", StringComparison.OrdinalIgnoreCase) || File.Exists(destination))
            throw new IOException("Choose a new SCP destination.");
        // Always preserve physical order. Apply reverse only while decoding copies.
        int revs = Math.Clamp(options.Revs ?? 3, 3, 10);
        return $"read{GwTools.Drive(options.Drive)}{GwTools.Device(options.DevicePort)} --raw --no-clobber --revs {revs} "
             + $"--tracks c=0-{layout.Cylinders - 1}:h=0-{layout.Heads - 1} {Quote(destination)}";
    }

    public static string ConvertCommand(string source, string destination, string format, bool reverse)
    {
        GwTools.ValidateName(format);
        string ext = Path.GetExtension(destination).ToLowerInvariant();
        if (!OutputTypes.Contains(ext)) throw new ArgumentException("Choose a supported output type.");
        if (!File.Exists(source)) throw new FileNotFoundException("Choose an existing source image.", source);
        if (File.Exists(destination) || Path.GetFullPath(source).Equals(Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a new destination. The original and existing files are protected.");
        if (ext is not (".img" or ".ima" or ".scp" or ".hfe") && DiskImageFileTypes.PreferredExtension(format) != ext)
            throw new ArgumentException("Choose a matching output type for " + format + " or a raw .img copy.");
        return $"convert --no-clobber --format {format}" + (reverse ? " --reverse" : "") + $" {Quote(source)} {Quote(destination)}";
    }

    public static async Task<CaptureReport> RunAsync(GwRunner runner, string command, string destination, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (File.Exists(destination)) throw new IOException("The destination already exists.");
        int code = await runner.RunAsync(command, cancellationToken: token);
        var report = runner.LastReport;
        if (code != 0 || report == null || report.Fatal || report.ImageLength == 0 || report.ImagePath != Path.GetFullPath(destination))
            throw new IOException("The tool did not complete this image. Check the log. Any partial output was retained.");
        return report;
    }
}
