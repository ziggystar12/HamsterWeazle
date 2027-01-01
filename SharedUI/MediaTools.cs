using System.IO;
using System.Text.RegularExpressions;
using HamsterWeazle.Models;
using HamsterWeazle.Services;
#if WINDOWS
using System.Windows;
using System.Windows.Controls;
#else
using Avalonia.Controls;
using Avalonia.Interactivity;
#endif

namespace HamsterWeazle;

public partial class MainWindow
{
    private bool _previewTools;
    private bool _changingTools;
    private bool _flashing;
    private string? _inspectedPath;

    private static bool IsFiveInch(string format) => format is "ibm.1200" or "ibm.360" or "commodore.1541" or "commodore.1571"
        || format.StartsWith("apple2.") || format.StartsWith("atari.");

    private (string, string)[] AutoReadCandidates()
    {
        // Apple DOS and ProDOS 16-sector images differ only in file ordering.
        // Keep an explicit preference or use physical order without guessing.
        string apple = (CboFormat.SelectedItem as DiskFormat)?.FullName switch
        {
            "apple2.appledos.140" => "apple2.appledos.140",
            "apple2.prodos.140" => "apple2.prodos.140",
            _ => "apple2.nofs.140"
        };
        (string Format, string Name)[] candidates =
        [
            ("ibm.1440", "IBM PC 1.44 MB HD"), ("ibm.720", "IBM PC 720 KB DD"),
            ("ibm.1200", "IBM PC 1.2 MB HD 5.25\""), ("ibm.360", "IBM PC 360 KB DD 5.25\""),
            ("amiga.amigados", "Amiga 880 KB DD"), ("amiga.amigados_hd", "Amiga 1.76 MB HD"),
            ("atarist.720", "Atari ST 720 KB DS"), ("atarist.360", "Atari ST 360 KB SS"),
            ("commodore.1541", "Commodore 1541"), ("commodore.1571", "Commodore 1571"),
            ("commodore.1581", "Commodore 1581"), ("mac.800", "Apple Mac 800 KB"),
            ("mac.400", "Apple Mac 400 KB"), ("msx.2dd", "MSX 720 KB DD"),
            ("atari.90", "Atari 90 KB"), ("atari.130", "Atari 130 KB"),
            (apple, "Apple II 16-sector"), ("apple2.appledos.114", "Apple II 13-sector")
        ];
        var supported = _allFormats.SelectMany(v => v.Formats).Select(f => f.FullName).ToHashSet();
        return candidates.Where(c => supported.Contains(c.Format)).ToArray();
    }

    private async Task RefreshGwAsync()
    {
        string? exe = _runner.GwPath;
        if (_changingTools) return;
        _changingTools = true;
        BtnSwitchGw.IsEnabled = false;
        try
        {
            var capabilities = string.IsNullOrEmpty(exe) ? null : await GwCapabilities.InspectAsync(exe);
            if (exe == _runner.GwPath) ApplyCapabilities(exe, capabilities);
        }
        catch (Exception ex)
        {
            ApplyCapabilities(exe, null);
            AppendLog("[warn] Could not inspect gw. Using embedded formats. " + ex.Message);
        }
        finally { _changingTools = false; BtnSwitchGw.IsEnabled = true; }
    }

    private void ApplyCapabilities(string? exe, GwCapabilities? caps)
    {
        _inspectedPath = exe;
        _runner.Capabilities = caps;
        var current = (CboFormat.SelectedItem as DiskFormat)?.FullName;
        LoadFormats();
        if (current != null) SelectFormat(current);
        ChkReverse.IsEnabled = caps?.Reverse == true;
        CboSeek.IsEnabled = caps?.SeekRetries == true;
        if (!ChkReverse.IsEnabled) ChkReverse.IsChecked = false;
        if (!CboSeek.IsEnabled) CboSeek.SelectedIndex = 0;
        TxtGwCapabilities.Text = caps == null ? "Using embedded formats. Check the host tool path in Settings."
            : (_previewTools ? "Test tools" : "Configured tools") + $"   ·   {caps.Formats.Length} formats   ·   " +
              (caps.Align ? "Alignment available" : "Alignment needs preview tools") + "\n" +
              (caps.Formats.Contains("apple2.appledos.114") ? "Apple II 13 and 16 sectors" : "Apple II 16 sectors");
        BtnSwitchGw.Content = _previewTools ? "Return to configured tools" : "Use preview tools...";
        BtnUpdateFirmware.IsEnabled = !_previewTools;
        UpdateCommandPreview();
        UpdateWorkbench();
    }

    private async void SwitchGw_Click(object? sender, RoutedEventArgs e)
    {
        if (_driveIsRunning || _changingTools) return;
        if (_previewTools)
        {
            _runner.GwPath = _settings.GwPath;
            _previewTools = false;
            await RefreshGwAsync();
            return;
        }
        _changingTools = true;
        PanelTools.IsEnabled = WorkbenchRail.IsEnabled = UpdateBanner.IsEnabled = DiskLibrary.IsEnabled = false;
        try
        {
#if WINDOWS
            string? path = Path.Combine(AppContext.BaseDirectory, "gw-preview", "gw.exe");
            if (!File.Exists(path)) path = await ImageToolsDialog.PickOpenAsync(this, "Select the trusted preview gw.exe", ["gw.exe"]);
#else
            string? path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local", "bin", "gw-hw-preview");
            if (!File.Exists(path)) path = await ImageToolsDialog.PickOpenAsync(this, "Select a trusted preview gw executable", ["gw", "*"]);
#endif
            if (string.IsNullOrEmpty(path)) return;
            if (!await ImageToolsDialog.ConfirmAsync(this, "Use experimental Greaseweazle tools for this session?\n\n" +
                path + "\n\nFor testing only. Use scratch media for writes. Restart to return to the configured tools.")) return;
            var caps = await GwCapabilities.InspectAsync(path);
            if (!caps.Align && !caps.Formats.Contains("apple2.appledos.114"))
                throw new InvalidDataException("This executable offers neither alignment nor Apple II 13-sector support.");
            _runner.GwPath = path;
            _previewTools = true;
            ApplyCapabilities(path, caps);
        }
        catch (Exception ex) { await ImageToolsDialog.ShowTextAsync(this, "Preview unavailable", ex.Message); }
        finally
        {
            PanelTools.IsEnabled = WorkbenchRail.IsEnabled = UpdateBanner.IsEnabled = DiskLibrary.IsEnabled = true;
            _changingTools = false;
        }
    }

    private async Task<bool> CheckDs3Async()
    {
        try
        {
            if (_runner.GwPath == null) throw new IOException("Configure Greaseweazle before selecting DS3.");
            await GwTools.RequireDs3Async(_runner.GwPath, _settings.DevicePort);
            return true;
        }
        catch (Exception ex) { AppendLog("[error] " + ex.Message); return false; }
    }

    private async Task MaintenanceAsync(string action)
    {
        if (_driveIsRunning || _runner.GwPath is not { } exe) return;
        if (action == "update" && _previewTools) return;
        SetRunning(true);
        try
        {
            string port = GwTools.Device(_settings.DevicePort);
            if (action == "update")
            {
                string info = await GwTools.QueryAsync(exe, "info" + port);
                var target = Regex.Match(info, @"(?im)^\s*Port:\s*(\S+)");
                if (!target.Success) throw new IOException("Could not identify a connected board. Check Device first.");
                port = GwTools.Device(target.Groups[1].Value);
                if (!await ImageToolsDialog.ConfirmAsync(this, $"Check and update the main firmware on {target.Groups[1].Value}?\n\nKeep the device connected until the operation finishes. The bootloader is unchanged.")) return;
                _flashing = true;
                BtnCancel.IsEnabled = false;
            }
            AppendLog("$ gw " + action + port);
            await _runner.RunAsync(action + port);
            _detectedDriveFamily = null;
#if WINDOWS
            ApplyDriveProfile(updateDriveSelection: false);
#else
            ApplyDriveProfile();
#endif
        }
        catch (OperationCanceledException) { AppendLog("[cancelled]"); }
        catch (Exception ex) { AppendLog("[error] " + ex.Message); }
        finally { _flashing = false; SetRunning(false); }
    }

    private async void MediaTool_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode } || _driveIsRunning || _changingTools) return;
        if (_runner.GwPath == null) { AppendLog("[error] Configure Greaseweazle in Settings."); return; }
        if (mode == "align" && _runner.Capabilities?.Align != true)
        {
            await ImageToolsDialog.ShowTextAsync(this, "Drive alignment", "Choose Tools → Use preview tools to enable gw align.\nYour configured gw does not advertise this command.");
            return;
        }
        try
        {
            var formats = _allFormats.SelectMany(v => v.Formats).Where(f => f.FullName != "tandy.dmk").ToArray();
            var dialog = new MediaToolsDialog(mode, _runner.GwPath, _runner.Capabilities, formats,
                (CboFormat.SelectedItem as DiskFormat)?.FullName, BuildCurrentOptions(), GetInboxDir(), _previewTools);
#if WINDOWS
            dialog.Owner = this;
            dialog.ShowDialog();
#else
            await dialog.ShowDialog(this);
#endif
            if (dialog.LastCapture != null) { _capture = dialog.LastCapture; _mapDirty = true; }
            RefreshInbox();
        }
        catch (Exception ex) { AppendLog("[error] " + ex.Message); }
    }
}
