using System.Text.Json;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace PodLab.Windows;

internal sealed class PodLabApp : ApplicationContext
{
    private readonly NotifyIcon tray;
    private readonly Form window = new();
    private readonly DataGridView readings = new();
    private readonly Label status = new();
    private readonly Button scan = new() { Text = "Check battery", AutoSize = true };
    private readonly List<Button> modes = [];
    private readonly ToolStripMenuItem trayScan;
    private readonly ToolStripMenuItem trayNoise = new("Noise control");
    private string? batteryTooltip;
    private readonly FlowLayoutPanel modeRow = new() { AutoSize = true, WrapContents = false };
    private TraySettings settings;
    private CancellationTokenSource? noiseRequest;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 6500 };
    private readonly object gate = new();
    private readonly Dictionary<ulong, (Battery Reading, short Signal)> found = [];
    private readonly CancellationTokenSource lifetime = new();
    private BluetoothLEAdvertisementWatcher? watcher;
    private bool quitting;
    private bool sending;
    private readonly string config = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PodLab.Windows", "settings.json");

    public PodLabApp()
    {
        settings = Load();
        window.Text = "PodLab for Windows";
        window.StartPosition = FormStartPosition.CenterScreen;
        window.Size = new Size(616, 470);
        window.MinimumSize = new Size(570, 430);
        window.Font = new Font("Segoe UI", 10);
        window.FormClosing += (_, e) => { if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; StopScan(); if (settings.KeepInTray) window.Hide(); else ExitThread(); } };
        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, AutoScroll = true, Padding = new Padding(16) };
        window.Controls.Add(layout);
        layout.Controls.Add(new Label { AutoSize = true, Text = "PodLab", Font = new Font(window.Font.FontFamily, 20, FontStyle.Bold) });
        layout.Controls.Add(new Label { AutoSize = true, Text = "AirPods battery   /   Scans only when you ask" });
        readings.Width = 520;
        readings.Height = 116;
        readings.ReadOnly = true;
        readings.AllowUserToAddRows = false;
        readings.AllowUserToDeleteRows = false;
        readings.RowHeadersVisible = false;
        readings.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        string[] columns = ["Nearby device", "Left", "Right", "Case", "Signal"];
        foreach (var c in columns) readings.Columns.Add(c, c);
        readings.Columns[0].FillWeight = 188;
        layout.Controls.Add(readings);
        scan.Click += (_, _) => StartScan();
        layout.Controls.Add(scan);
        var settingsButton = new Button { Text = "Settings…", AutoSize = true };
        settingsButton.Click += (_, _) => ShowSettings();
        layout.Controls.Add(settingsButton);
        foreach (var (label, mode) in new[] { ("ANC", "anc"), ("Transparency", "transparency"),
                    ("Adaptive", "adaptive"), ("Off", "off") })
        {
            var button = new Button { Text = label, AutoSize = true };
            button.Click += async (_, _) => await SetMode(mode);
            modeRow.Controls.Add(button);
            modes.Add(button);
        }
        layout.Controls.Add(modeRow);
        status.AutoSize = true;
        status.MaximumSize = new Size(520, 0);
        status.Text = "Open your AirPods case nearby, then select Check battery.";
        layout.Controls.Add(status);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open PodLab", null, (_, _) => Show());
        trayScan = new ToolStripMenuItem("Check battery", null, (_, _) => { Show(); StartScan(); });
        menu.Items.Add(trayScan);
        foreach (var (label, mode) in new[] { ("ANC", "anc"), ("Transparency", "transparency"),
                    ("Adaptive", "adaptive"), ("Off", "off") })
            trayNoise.DropDownItems.Add(label, null, async (_, _) => { Show(); await SetMode(mode); });
        menu.Items.Add(trayNoise);
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        tray = new NotifyIcon { Icon = SystemIcons.Information, Text = "PodLab for Windows", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => Show();
        timer.Tick += (_, _) => StopScan(showResults: true);
        UpdateButtons();
        Show();
    }

    private void Show() { window.Show(); window.WindowState = FormWindowState.Normal; window.Activate(); }
    private TraySettings Load() {
        try {
            if (File.Exists(config)) return JsonSerializer.Deserialize<TraySettings>(File.ReadAllText(config)) ?? new();
            var legacy = JsonSerializer.Deserialize<Bridge>(File.ReadAllText(Path.Combine(Path.GetDirectoryName(config)!, "bridge.json")));
            return TraySettings.Migrate(legacy ?? new());
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    private void ShowSettings() {
        Show();
        using var dialog = new Form { Text = "PodLab Settings", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Font = window.Font };
        var stack = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14) };
        var battery = new CheckBox { Text = "Enable on-demand battery checks", AutoSize = true, Checked = settings.Battery };
        var tooltip = new CheckBox { Text = "Show last battery check in tray tooltip", AutoSize = true, Checked = settings.ShowTrayBattery };
        var keep = new CheckBox { Text = "Keep PodLab in the tray when I close the window", AutoSize = true, Checked = settings.KeepInTray };
        var backend = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        backend.Items.AddRange(["Off", "WPods", "SSH", "WSL"]);
        backend.SelectedItem = settings.NoiseBackend is "SSH" or "WSL" or "WPods" ? settings.NoiseBackend : "Off";
        var linux = new TextBox { Width = 300, PlaceholderText = "Linux user@host or WSL distro", Text = settings.Target, MaxLength = 290 };
        var address = new TextBox { Width = 300, PlaceholderText = "Paired AirPods address (AA:BB:CC:DD:EE:FF)", Text = settings.AirPods, MaxLength = 17 };
        var hint = new Label { AutoSize = true, MaximumSize = new Size(350, 0) };
        void Refresh() {
            linux.Enabled = backend.Text is "SSH" or "WSL";
            address.Enabled = backend.Text != "Off";
            hint.Text = backend.Text switch {
                "WPods" => "Uses the already-running WPods service only when you press a noise button. Turning this off does not stop or uninstall WPods.",
                "SSH" or "WSL" => "Uses your existing Linux bridge only when you press a noise button.",
                _ => "PodLab will not connect to a noise-control backend."
            };
        }
        backend.SelectedIndexChanged += (_, _) => Refresh();
        Refresh();
        var save = new Button { Text = "Save", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true };
        buttons.Controls.AddRange([save, cancel]);
        stack.Controls.AddRange([battery, tooltip, keep, new Label { Text = "Noise-control backend", AutoSize = true }, backend, linux, address, hint, buttons]);
        dialog.Controls.Add(stack);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        save.Click += (_, _) => {
            var next = new TraySettings(battery.Checked, keep.Checked, backend.Text == "Off" ? "None" : backend.Text, linux.Text.Trim(), address.Text.Trim(), tooltip.Checked);
            if (next.NoiseBackend != "None" && !next.ValidNoise) {
                MessageBox.Show(dialog, "Enter a valid paired AirPods address and, for Linux, a valid target.", "Check settings");
                return;
            }
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(config)!);
                string temporary = config + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(next));
                File.Move(temporary, config, overwrite: true);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                MessageBox.Show(dialog, "Could not save the settings.", "PodLab");
                return;
            }
            if (settings != next) noiseRequest?.Cancel();
            settings = next;
            if (!next.Battery) { StopScan(); readings.Rows.Clear(); batteryTooltip = null; }
            UpdateButtons();
            status.Text = "Settings saved.";
            dialog.Close();
        };
        dialog.ShowDialog(window);
    }

    private void UpdateButtons() {
        modeRow.Visible = trayNoise.Visible = settings.ValidNoise;
        trayNoise.Enabled = !sending;
        UpdateTooltip();
        foreach (var b in modes) b.Enabled = !sending && settings.ValidNoise;
        readings.Visible = settings.Battery;
        scan.Visible = trayScan.Visible = settings.Battery;
        scan.Enabled = trayScan.Enabled = settings.Battery && watcher is null;
    }
    private void UpdateTooltip() => tray.Text = settings.Battery && settings.ShowTrayBattery && batteryTooltip is { } value
        ? value : "PodLab for Windows";

    private async Task SetMode(string mode) {
        if (sending || !settings.ValidNoise) return;
        var current = settings;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        noiseRequest = request;
        sending = true; UpdateButtons();
        status.Text = current.NoiseBackend == "WPods" ? "Sending through WPods…" : "Sending through Linux…";
        try {
            string result;
            if (current.NoiseBackend == "WPods" && WPodsNoise.TryAddress(current.AirPods, out ulong address)) {
                using var device = await BluetoothDevice.FromBluetoothAddressAsync(address);
                request.Token.ThrowIfCancellationRequested();
                if (device?.DeviceInformation.Pairing.IsPaired != true)
                    throw new IOException("Enter the classic Bluetooth address of your Windows-paired AirPods.");
                result = await WPodsNoise.SendAsync(address, mode, request.Token);
            } else {
                result = await new Bridge(current.NoiseBackend, current.Target, current.AirPods).SendAsync(mode, request.Token);
            }
            if (!request.IsCancellationRequested) status.Text = result;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or TimeoutException or System.ComponentModel.Win32Exception or ArgumentException
            or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        { if (!request.IsCancellationRequested) status.Text = "Noise control unavailable: " + e.Message; }
        finally { noiseRequest = null; sending = false; if (!quitting) UpdateButtons(); }
    }

    private void StartScan() {
        if (!settings.Battery || watcher is not null) return;
        try {
            var candidate = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
            using var prefix = new DataWriter();
            prefix.WriteByte(7);
            candidate.AdvertisementFilter.Advertisement.ManufacturerData.Add(
                new BluetoothLEManufacturerData(Battery.Apple, prefix.DetachBuffer()));
            lock (gate) { found.Clear(); watcher = candidate; }
            candidate.Received += Received;
            candidate.Start();
            if (candidate.Status != BluetoothLEAdvertisementWatcherStatus.Started)
                throw new InvalidOperationException("Bluetooth scan didn’t start.");
            scan.Enabled = trayScan.Enabled = false;
            status.Text = "Listening for nearby AirPods for 6½ seconds…";
            timer.Start();
        } catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) {
            StopScan();
            status.Text = "Bluetooth scan unavailable. Check that Bluetooth is on.";
        }
    }

    private void Received(BluetoothLEAdvertisementWatcher source, BluetoothLEAdvertisementReceivedEventArgs e) {
        if (e.RawSignalStrengthInDBm < -84) return;
        foreach (var data in e.Advertisement.ManufacturerData) {
            if (data.CompanyId != Battery.Apple || data.Data.Length is < 9 or > 64) continue;
            using var reader = DataReader.FromBuffer(data.Data);
            var bytes = new byte[(int)data.Data.Length];
            reader.ReadBytes(bytes);
            var row = Battery.Parse(bytes);
            if (row is null) continue;
            lock (gate) {
                if (!ReferenceEquals(watcher, source)) return;
                if (found.Count < 24 || found.ContainsKey(e.BluetoothAddress))
                    found[e.BluetoothAddress] = (row, e.RawSignalStrengthInDBm);
            }
        }
    }

    private void StopScan(bool showResults = false) {
        timer.Stop();
        (Battery Reading, short Signal)[] snapshot;
        BluetoothLEAdvertisementWatcher? stopped;
        lock (gate) { stopped = watcher; watcher = null; snapshot = found.Values.OrderByDescending(x => x.Signal).ToArray(); found.Clear(); }
        if (stopped is null) return;
        stopped.Received -= Received;
        if (stopped.Status == BluetoothLEAdvertisementWatcherStatus.Started) stopped.Stop();
        scan.Enabled = trayScan.Enabled = settings.Battery;
        if (!showResults) return;
        readings.Rows.Clear();
        static string Pct(int? x) => x is { } v ? $"{v}%" : "—";
        foreach (var (b, signal) in snapshot)
            readings.Rows.Add(b.Model, Pct(b.Left), Pct(b.Right), Pct(b.Case), $"{signal} dBm");
        batteryTooltip = snapshot.Length == 1
            ? $"Last check: L {Pct(snapshot[0].Reading.Left)} R {Pct(snapshot[0].Reading.Right)} Case {Pct(snapshot[0].Reading.Case)}"
            : null;
        UpdateTooltip();
        status.Text = snapshot.Length == 0 ? "Nothing heard. Open the case close to the PC and try again."
            : $"Last check: {DateTime.Now:t}. Approximate readings from nearby devices, not a pairing check.";
    }

    protected override void ExitThreadCore() {
        quitting = true;
        lifetime.Cancel();
        StopScan();
        timer.Dispose();
        tray.Visible = false;
        tray.Dispose();
        window.Dispose();
        lifetime.Dispose();
        base.ExitThreadCore();
    }
}
