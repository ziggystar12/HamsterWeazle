using System.IO;
using HamsterWeazle.Models;
using HamsterWeazle.Services;
#if WINDOWS
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ControlBase = System.Windows.FrameworkElement;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ControlBase = Avalonia.Controls.Control;
using FontWeights = Avalonia.Media.FontWeight;
#endif

namespace HamsterWeazle;

internal sealed class MediaToolsDialog : Window
{
    private sealed record Choice(DiskFormat Format)
    {
        public override string ToString() => Format.Vendor + "   /   " + Format.DisplayName;
    }
    private readonly string _mode, _exe, _inbox;
    private readonly GwOptions _options;
    private readonly GwRunner _runner;
    private readonly StackPanel _optionsPanel = new();
    private readonly ComboBox _formats = new() { Width = 410 };
    private readonly ComboBox _target = new() { Width = 100 };
    private readonly ComboBox _side = new() { Width = 75, ItemsSource = new[] { "0", "1" }, SelectedIndex = 0 };
    private readonly TextBox _cylinder = new() { Width = 66, Text = "15" };
    private readonly TextBox _reads = new() { Width = 66, Text = "10" };
    private readonly CheckBox _reverse = new() { Content = "Reverse track data when decoding (flippy disk)" };
    private readonly TextBlock _summary = Label("");
    private readonly TextBlock _details = Label("");
    private readonly TextBlock _source = Label("Choose a disk image to convert.");
    private readonly TextBox _log = new() { AcceptsReturn = true, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 88 };
    private readonly StackPanel _graph = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Height = 82 };
    private readonly List<AlignmentSample> _samples = [];
    private readonly List<string> _additional = [];
    private readonly Button _run, _stop = ImageToolsDialog.MakeButton("Stop");
    private CancellationTokenSource? _cts;
    private string? _input;
    public CaptureReport? LastCapture => _runner.LastReport;
    private string Selected => (_formats.SelectedItem as Choice)?.Format.FullName ?? throw new InvalidOperationException("Select a format.");

    public MediaToolsDialog(string mode, string exe, GwCapabilities? caps, DiskFormat[] formats, string? selected,
        GwOptions options, string inbox, bool preview)
    {
        _mode = mode; _exe = exe; _options = options; _inbox = inbox;
        _runner = new GwRunner { GwPath = exe, Capabilities = caps };
        Title = mode switch { "align" => "Drive alignment", "doctor" => "Drive Doctor", "preserve" => "Preserve disk", _ => "Convert image" };
        Width = 750; Height = 600; MinWidth = 665; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
#if WINDOWS
        SetResourceReference(BackgroundProperty, "Win.Panel");
        SetResourceReference(ForegroundProperty, "Win.Text");
        SetResourceReference(FontFamilyProperty, "Win.FontMain");
        _log.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
#else
        if (Application.Current!.TryGetResource("Win.Panel", null, out var bg) && bg is IBrush background) Background = background;
        if (Application.Current.TryGetResource("Win.Text", null, out var fg) && fg is IBrush foreground) Foreground = foreground;
#endif
        var root = new DockPanel();
        var frame = new Border { Padding = new Thickness(20), Child = root };
#if WINDOWS
        frame.SetResourceReference(BackgroundProperty, "Win.Panel");
        _reverse.SetResourceReference(ForegroundProperty, "Win.Text");
#else
        frame.Background = Background;
        _reverse.Foreground = Foreground;
#endif
        Content = frame;
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        var title = Label(Title + (preview ? "    ·    TEST TOOLS" : ""));
        title.FontSize = 20; title.FontWeight = FontWeights.Bold;
        top.Children.Add(title);
        string device = $"Device  {options.DevicePort ?? "Auto"}     ·     Drive  {options.Drive ?? "Auto"}";
        if (mode != "convert") top.Children.Add(Label(device));
        top.Children.Add(Label(mode switch
        {
            "doctor" => "Insert a known-good disk to measure spindle speed. Checks the board, USB bandwidth and current timing without changing the settings.",
            "align" => "Use a known-good reference disk. Each bar shows how many sectors decoded on one pass. Read quality alone cannot certify mechanical alignment.",
            "preserve" => "Capture one raw SCP in the Inbox, then decode separate copies. Choose the physical layout first. Extra decoders use only the saved tracks.",
            _ => "Convert a file offline. Choose the format describing its tracks and a new destination. Existing files are protected."
        }));
        top.Children.Add(_optionsPanel);
        if (mode == "convert")
        {
            var choose = ImageToolsDialog.MakeButton("Open source...");
            choose.Click += async (_, _) =>
            {
                try
                {
                    string? path = await ImageToolsDialog.PickOpenAsync(this, "Choose an image", DiskImageFileTypes.SupportedExtensions.Select(ext => "*" + ext).ToArray());
                    if (path == null) return;
                    _input = path; _source.Text = Path.GetFileName(path);
                    if (FormatGuesser.Guess(path) is { } hint) ChooseFormat(hint);
                }
                catch (Exception ex) { _summary.Text = ex.Message; }
            };
            _source.MaxWidth = 470;
            _optionsPanel.Children.Add(Row(choose, _source));
        }
        if (mode != "doctor")
        {
            _formats.ItemsSource = formats.Select(f => new Choice(f)).ToArray();
            _formats.SelectedIndex = 0;
            ChooseFormat(selected);
            var row = Row(Label(mode == "preserve" ? "Layout" : "Format"), _formats);
            if (mode == "convert")
            {
                _target.ItemsSource = Preservation.OutputTypes.Where(x => x != ".d13" || caps?.Formats.Contains("apple2.appledos.114") == true).ToArray();
                _target.SelectedIndex = 0;
                row.Children.Add(Label("Output")); row.Children.Add(_target);
            }
            _optionsPanel.Children.Add(row);
            _reverse.Margin = new Thickness(0, 4, 0, 4);
            _reverse.IsChecked = options.Reverse; _reverse.IsEnabled = caps?.Reverse == true;
            _optionsPanel.Children.Add(_reverse);
        }
        if (mode == "preserve")
        {
            var more = new ComboBox { Width = 365, ItemsSource = _formats.ItemsSource, SelectedIndex = _formats.SelectedIndex };
            var add = ImageToolsDialog.MakeButton("Add decoder");
            var clear = ImageToolsDialog.MakeButton("Clear extras");
            add.Click += (_, _) =>
            {
                if (more.SelectedItem is not Choice c || _additional.Contains(c.Format.FullName)) return;
                if (_additional.Count >= 5) { _summary.Text = "Choose up to five additional formats per capture."; return; }
                _additional.Add(c.Format.FullName); UpdateDetails();
            };
            clear.Click += (_, _) => { _additional.Clear(); UpdateDetails(); };
            _optionsPanel.Children.Add(Row(more, add, clear));
            _optionsPanel.Children.Add(_details);
            _formats.SelectionChanged += (_, _) => UpdateDetails();
        }
        if (mode == "align")
        {
            _optionsPanel.Children.Add(Row(Label("Cylinder"), _cylinder, Label("Side"), _side, Label("Samples"), _reads));
            var plot = new Border { Child = _graph, Padding = new Thickness(6, 3, 6, 0), CornerRadius = new CornerRadius(4) };
#if WINDOWS
            plot.SetResourceReference(BackgroundProperty, "Win.Input.BG");
#else
            if (Application.Current!.TryGetResource("Win.Input.BG", null, out var fill) && fill is IBrush brush) plot.Background = brush;
#endif
            top.Children.Add(plot);
            top.Children.Add(Row(Key(Brushes.SeaGreen, "Complete"), Key(Brushes.DarkOrange, "Partial"), Key(Brushes.Firebrick, "No sectors")));
        }
        _run = ImageToolsDialog.MakeButton(mode switch { "doctor" => "Run checks", "align" => "Read track", "preserve" => "Capture and decode", _ => "Save new image..." });
        _run.MinWidth = 120;
        _run.Height = 36;
#if WINDOWS
        _run.SetResourceReference(StyleProperty, "PrimaryBtn");
#else
        _run.Classes.Remove("ghost");
        _run.Classes.Add("primary");
#endif
        if (mode == "preserve") UpdateDetails();
        _run.Click += async (_, _) => await ExecuteAsync();
        _stop.IsEnabled = false;
        _stop.Click += (_, _) => _cts?.Cancel();
        var close = ImageToolsDialog.MakeButton("Close");
        close.Click += (_, _) => Close();
        top.Children.Add(Row(_run, _stop, close));
        _summary.FontWeight = FontWeights.Bold;
        top.Children.Add(_summary);
        root.Children.Add(_log);
        Closing += (_, args) =>
        {
            if (_cts == null) return;
            args.Cancel = true; _cts.Cancel(); _summary.Text = "Stopping. Any partial files will be kept.";
        };
    }

    private void ChooseFormat(string? name)
    {
        if (name != null) foreach (var item in _formats.ItemsSource!.OfType<Choice>())
            if (item.Format.FullName == name) { _formats.SelectedItem = item; break; }
    }

    private void UpdateDetails()
    {
        var layout = DiskLayout.ForFormat(Selected);
        _details.Text = layout == null ? "Choose a format with a known track layout."
            : $"{layout.Cylinders} cylinders   ·   {layout.Heads} side(s)   ·   {Math.Clamp(_options.Revs ?? 3, 3, 10)} revolutions   ·   " +
              "Decode " + string.Join(", ", _additional.Prepend(Selected).Distinct());
        _run.IsEnabled = layout != null;
    }

    private static TextBlock Label(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 8, 6), VerticalAlignment = VerticalAlignment.Center };
    private static StackPanel Key(
#if WINDOWS
        Brush color,
#else
        IBrush color,
#endif
        string text) => Row(new Border { Width = 10, Height = 10, Background = color, CornerRadius = new CornerRadius(2) }, Label(text));
    private static StackPanel Row(params ControlBase[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 6) };
        foreach (var item in items) { item.Margin = new Thickness(0, 0, 9, 0); row.Children.Add(item); }
        return row;
    }

    private void Log(string line)
    {
#if WINDOWS
        _log.AppendText(line + Environment.NewLine);
        _log.ScrollToEnd();
#else
        string log = _log.Text ?? "";
        _log.Text = (log.Length > 20000 ? log[^16000..] : log) + line + "\n";
        _log.CaretIndex = _log.Text.Length;
#endif
        if (_mode != "align" || AlignmentSample.Parse(line) is not { } sample) return;
        _samples.Add(sample);
        var bar = new Border { Height = Math.Max(3, 78.0 * sample.Found / sample.Expected), Width = Math.Min(32, 530.0 / _sampleCount),
            Background = sample.Found == sample.Expected ? Brushes.SeaGreen : sample.Found == 0 ? Brushes.Firebrick : Brushes.DarkOrange,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(1, 0, 1, 0) };
        string tip = $"Pass {_samples.Count} · Side {sample.Head} · {sample.Found}/{sample.Expected} sectors";
#if WINDOWS
        bar.ToolTip = tip;
#else
        ToolTip.SetTip(bar, tip);
#endif
        _graph.Children.Add(bar);
        _summary.Text = $"{_samples.Count}/{_sampleCount} passes   ·   {_samples.Count(s => s.Found == s.Expected)} complete   ·   Last pass {sample.Found}/{sample.Expected} sectors";
    }

    private int _sampleCount;

    private async Task ExecuteAsync()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _optionsPanel.IsEnabled = _run.IsEnabled = false; _stop.IsEnabled = true;
        _log.Text = ""; _graph.Children.Clear(); _samples.Clear(); _summary.Text = "Preparing...";
        var progress = new Progress<string>(line => { if (_cts?.Token == token) Log(line); });
        void Line(string line) => ((IProgress<string>)progress).Report(line);
        _runner.OutputReceived += Line;
        try
        {
            var opts = _options with { Reverse = _reverse.IsChecked == true };
            if (_mode == "doctor")
            {
                int failures = 0;
                string? info = null;
                foreach (var cmd in GwTools.Diagnostics(opts))
                {
                    token.ThrowIfCancellationRequested();
                    Log("$ gw " + cmd);
                    try
                    {
                        if (cmd.StartsWith("rpm ") && opts.Drive == "3" && !GwTools.SupportsDs3(info ?? ""))
                            throw new InvalidOperationException("DS3 requires firmware 1.7 or newer.");
                        string output = await GwTools.QueryAsync(_exe, cmd, token, Line, 30);
                        if (cmd.StartsWith("info"))
                        {
                            info = output;
                            if (!output.Contains("Firmware:")) throw new IOException("No board detected. Check the USB connection and selected port.");
                        }
                        if (cmd.StartsWith("rpm "))
                        {
                            Log(GwTools.SpeedSummary(output));
                            if (!output.Contains(" rpm", StringComparison.OrdinalIgnoreCase)) failures++;
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException) { failures++; Log(ex.Message); }
                }
                _summary.Text = failures == 0 ? "All four checks returned data." : $"{failures} checks need attention. See the log.";
            }
            else if (_mode == "align")
            {
                if (!int.TryParse(_cylinder.Text, out int c) || !int.TryParse(_reads.Text, out _sampleCount))
                    throw new ArgumentException("Enter whole numbers for cylinder and sample count.");
                string command = GwTools.Align(Selected, opts, c, _side.SelectedIndex, _sampleCount);
                if (opts.Drive == "3") await GwTools.RequireDs3Async(_exe, opts.DevicePort, token);
                _summary.Text = "Reading reference track...";
                Log("$ gw " + command);
                string output = await GwTools.QueryAsync(_exe, command, token, Line, 150);
                await Task.Yield();
                if (!output.Split('\n').Any(l => AlignmentSample.Parse(l) != null))
                    _summary.Text = "No sector counts reported. Inspect the raw output or choose a decoded format.";
            }
            else if (_mode == "convert")
            {
                if (_input == null) throw new InvalidOperationException("Choose a source image first.");
                string name = Path.GetFileNameWithoutExtension(_input) + "-converted" + _target.SelectedItem;
                string? path = await ImageToolsDialog.PickSaveAsync(this, "Save a new converted image", name);
                if (path == null) { _summary.Text = "No file selected."; return; }
                _summary.Text = "Converting...";
                var report = await ConvertAsync(_input, path, Selected, opts.Reverse, token);
                _summary.Text = "Saved " + Path.GetFileName(path) + " · " + report.Summary();
            }
            else
            {
                string raw = Preservation.NewImage(_inbox, Selected, ".scp");
                string cmd = Preservation.CaptureCommand(raw, Selected, opts);
                Log("$ gw " + cmd); _summary.Text = "Capturing original flux...";
                var master = await Preservation.RunAsync(_runner, cmd, raw, token);
                Log("Original " + raw + "\nSHA-256 " + master.ImageSha256);
                int saved = 0, failed = 0;
                foreach (string fmt in _additional.Prepend(Selected).Distinct())
                {
                    token.ThrowIfCancellationRequested();
                    _summary.Text = "Decoding " + fmt + " from the saved SCP...";
                    string path = Path.ChangeExtension(raw, null) + "-" + fmt + DiskImageFileTypes.PreferredExtension(fmt);
                    try { await ConvertAsync(raw, path, fmt, opts.Reverse, token); saved++; }
                    catch (Exception ex) when (ex is not OperationCanceledException) { failed++; Log(fmt + " · " + ex.Message); }
                }
                _summary.Text = $"Original SCP kept in Inbox   ·   {saved} copies saved   ·   {failed} failed. Check sector counts below.";
            }
        }
        catch (OperationCanceledException) { _summary.Text = "Stopped. Any original and partial files have been kept."; }
        catch (Exception ex) { _summary.Text = "Could not complete this operation."; Log(ex.Message); }
        finally
        {
            _runner.OutputReceived -= Line;
            _cts.Dispose(); _cts = null;
            _optionsPanel.IsEnabled = _run.IsEnabled = true; _stop.IsEnabled = false;
        }
    }

    private async Task<CaptureReport> ConvertAsync(string source, string path, string fmt, bool reverse, CancellationToken token)
    {
        string cmd = Preservation.ConvertCommand(source, path, fmt, reverse);
        Log("$ gw " + cmd);
        var result = await Preservation.RunAsync(_runner, cmd, path, token);
        Log(Path.GetFileName(path) + " · " + result.Summary());
        return result;
    }
}
