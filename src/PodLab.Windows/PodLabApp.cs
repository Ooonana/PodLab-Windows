using System.Text.Json;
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
    private readonly ComboBox transport = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    private readonly TextBox target = new() { Width = 170, PlaceholderText = "user@host or WSL distro", MaxLength = 290 };
    private readonly TextBox address = new() { Width = 155, PlaceholderText = "Paired AirPods address", MaxLength = 17 };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 6500 };
    private readonly object gate = new();
    private readonly Dictionary<ulong, (Battery Reading, short Signal)> found = [];
    private readonly CancellationTokenSource lifetime = new();
    private BluetoothLEAdvertisementWatcher? watcher;
    private bool quitting;
    private bool sending;
    private readonly string config = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PodLab.Windows", "bridge.json");

    public PodLabApp()
    {
        var settings = Load();
        window.Text = "PodLab for Windows";
        window.StartPosition = FormStartPosition.CenterScreen;
        window.Size = new Size(616, 470);
        window.MinimumSize = new Size(570, 430);
        window.Font = new Font("Segoe UI", 10);
        window.FormClosing += (_, e) => { if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; StopScan(); window.Hide(); } };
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
        layout.Controls.Add(new Label { AutoSize = true, Text = "Noise controls   /   Optional Linux bridge" });
        var settingsRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        transport.Items.AddRange(["None", "SSH", "WSL"]);
        transport.SelectedItem = settings.Valid ? settings.Transport : "None";
        target.Text = settings.Target;
        address.Text = settings.AirPods;
        settingsRow.Controls.AddRange([transport, target, address]);
        var save = new Button { Text = "Save", AutoSize = true };
        settingsRow.Controls.Add(save);
        save.Click += (_, _) => Save();
        layout.Controls.Add(settingsRow);
        var modeRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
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
        transport.SelectedIndexChanged += (_, _) => UpdateButtons();
        target.TextChanged += (_, _) => UpdateButtons();
        address.TextChanged += (_, _) => UpdateButtons();
        UpdateButtons();
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open PodLab", null, (_, _) => Show());
        menu.Items.Add("Check battery", null, (_, _) => { Show(); StartScan(); });
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        tray = new NotifyIcon { Icon = SystemIcons.Information, Text = "PodLab for Windows", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => Show();
        timer.Tick += (_, _) => StopScan(showResults: true);
        Show();
    }

    private void Show() { window.Show(); window.WindowState = FormWindowState.Normal; window.Activate(); }
    private Bridge Current() => new(transport.Text, target.Text.Trim(), address.Text.Trim());
    private Bridge Load() {
        try { return JsonSerializer.Deserialize<Bridge>(File.ReadAllText(config)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    private void Save() {
        var settings = Current();
        if (settings.Transport == "None") settings = new();
        else if (!settings.Valid) { status.Text = "Enter a valid Linux target and paired AirPods address."; return; }
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(config)!);
            File.WriteAllText(config, JsonSerializer.Serialize(settings));
            status.Text = settings.Valid ? "Bridge settings saved. No connection runs in the background." : "Bridge off.";
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Text = "Could not save the bridge settings."; }
    }
    private void UpdateButtons() {
        var enabled = !sending && Current().Valid;
        foreach (var b in modes) b.Enabled = enabled;
        target.Enabled = address.Enabled = transport.Text != "None";
    }
    private async Task SetMode(string mode) {
        if (sending) return;
        sending = true; UpdateButtons();
        status.Text = "Sending through Linux…";
        try { status.Text = await Current().SendAsync(mode, lifetime.Token); }
        catch (OperationCanceledException) when (quitting) { }
        catch (Exception e) when (e is IOException or TimeoutException or System.ComponentModel.Win32Exception or ArgumentException)
        { status.Text = "Noise control unavailable: " + e.Message; }
        finally { sending = false; if (!quitting) UpdateButtons(); }
    }

    private void StartScan() {
        if (watcher is not null) return;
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
            scan.Enabled = false;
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
        scan.Enabled = true;
        if (!showResults) return;
        readings.Rows.Clear();
        static string Pct(int? x) => x is { } v ? $"{v}%" : "—";
        foreach (var (b, signal) in snapshot)
            readings.Rows.Add(b.Model, Pct(b.Left), Pct(b.Right), Pct(b.Case), $"{signal} dBm");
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
