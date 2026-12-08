using System.Text.Json;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace PodLab.Windows;

internal sealed class PodLabApp : ApplicationContext
{
    private readonly NotifyIcon tray;
    private readonly Form window = new();
    private readonly PodLabVisuals.Dashboard dashboard;
    private readonly Icon trayIcon;
    private readonly Label status = new();
    private readonly Button scan = new() { Text = "Check battery", AutoSize = true };
    private readonly List<Button> modes = [];
    private readonly ToolStripMenuItem trayScan;
    private readonly ToolStripMenuItem trayNoise = new("Noise control");
    private string? batteryTooltip;
    private CancellationTokenSource? batteryFallback;
    private readonly FlowLayoutPanel modeRow = new() { AutoSize = true, WrapContents = false };
    private TraySettings settings;
    private CancellationTokenSource? noiseRequest;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 10000 };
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
        scan.Click += (_, _) => StartScan();
        var settingsButton = new Button { Text = "Settings", AutoSize = true };
        settingsButton.Click += (_, _) => ShowSettings();
        foreach (var (label, mode) in new[] { ("ANC", "anc"), ("Transparency", "transparency"),
                    ("Adaptive", "adaptive"), ("Off", "off") })
        {
            var button = new Button { Text = label, AutoSize = true };
            button.Click += async (_, _) => await SetMode(mode);
            modeRow.Controls.Add(button);
            modes.Add(button);
        }
        status.AutoSize = true;
        status.MaximumSize = new Size(520, 0);
        status.Text = "Open your AirPods case nearby, then select Check battery.";
        dashboard = PodLabVisuals.BuildDashboard(window, status, scan, settingsButton, modeRow);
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
        trayIcon = PodLabVisuals.MakeIcon();
        window.Icon = trayIcon;
        PodLabVisuals.StyleTray(menu);
        tray = new NotifyIcon { Icon = trayIcon, Text = "PodLab for Windows", ContextMenuStrip = menu, Visible = true };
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
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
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
        var linux = new TextBox { Width = 320, PlaceholderText = "Linux user@host or WSL distro", Text = settings.Target, MaxLength = 290 };
        var address = new TextBox { Width = 320, PlaceholderText = "Linux-paired Bluetooth address", Text = settings.AirPods, MaxLength = 17 };
        var device = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320, AccessibleName = "Windows-paired AirPods" };
        const string automatic = "Automatic (paired AirPods)";
        device.Items.Add(automatic);
        device.SelectedIndex = 0;
        var all = new CheckBox { AutoSize = true, Text = "Show all paired devices (for renamed AirPods)" };
        var check = new Button { AutoSize = true, Text = "Check WPods connection" };
        var hint = new Label { AutoSize = true, MaximumSize = new Size(350, 0) };
        IReadOnlyList<PairedPod> paired = [];
        string? selectedAddress = settings.WPodsAirPods;
        void FillDevices() {
            device.BeginUpdate();
            try {
                device.Items.Clear();
                device.Items.Add(automatic);
                foreach (var pod in paired.Where(x => all.Checked || x.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase)
                    || x.Address.Equals(selectedAddress, StringComparison.OrdinalIgnoreCase))) device.Items.Add(pod);
                device.SelectedItem = device.Items.OfType<PairedPod>().FirstOrDefault(x => x.Address.Equals(selectedAddress, StringComparison.OrdinalIgnoreCase))
                    is { } saved ? saved : automatic;
            } finally { device.EndUpdate(); }
        }
        all.CheckedChanged += (_, _) => {
            selectedAddress = (device.SelectedItem as PairedPod)?.Address;
            FillDevices();
        };
        int revision = 0;
        async Task Refresh(bool checkService) {
            int snapshot = ++revision;
            bool wpods = backend.Text == "WPods", bridge = backend.Text is "SSH" or "WSL";
            linux.Visible = address.Visible = bridge;
            device.Visible = all.Visible = check.Visible = wpods;
            hint.Text = wpods ? "Looking up devices already paired in Windows…" :
                bridge ? "Uses your existing Linux bridge only when you press a noise button." :
                "Noise controls are off. No backend connections will be opened.";
            if (!wpods) return;
            check.Enabled = false;
            try {
                if (device.SelectedItem is PairedPod chosen) selectedAddress = chosen.Address;
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(scope.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(6));
                paired = await PairedPods.ListAsync(limit.Token);
                if (snapshot != revision || scope.IsCancellationRequested) return;
                FillDevices();
                string detected;
                try { detected = $"Target: {PairedSelection.Select(paired, (device.SelectedItem as PairedPod)?.Address)}."; }
                catch (IOException e) { detected = e.Message; }
                if (!checkService) {
                    hint.Text = detected + " WPods must already be running.";
                } else {
                    string service;
                    try { await WPodsNoise.RequireReadyAsync(limit.Token); service = "WPods service is ready."; }
                    catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { service = e.Message; }
                    if (snapshot == revision && !scope.IsCancellationRequested) hint.Text = service + " " + detected;
                }
            } catch (OperationCanceledException) {
                if (snapshot == revision && !scope.IsCancellationRequested) hint.Text = "Windows did not return paired devices in time. Try Check WPods connection.";
            } catch (Exception e) when (e is UnauthorizedAccessException or System.Runtime.InteropServices.COMException or IOException) {
                if (snapshot == revision && !scope.IsCancellationRequested) hint.Text = "Could not read Windows pairing. Check that Bluetooth is enabled.";
            } finally { if (snapshot == revision && !scope.IsCancellationRequested) check.Enabled = true; }
        }
        backend.SelectedIndexChanged += async (_, _) => await Refresh(false);
        check.Click += async (_, _) => await Refresh(true);
        dialog.Shown += async (_, _) => await Refresh(false);
        dialog.FormClosed += (_, _) => scope.Cancel();
        var save = new Button { Text = "Save", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true };
        buttons.Controls.AddRange([save, cancel]);
        stack.Controls.AddRange([battery, tooltip, keep, new Label { Text = "Noise-control backend", AutoSize = true },
            backend, linux, address, device, all, check, hint, buttons]);
        dialog.Controls.Add(stack);
        PodLabVisuals.StyleSettings(dialog);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        save.Click += (_, _) => {
            var next = new TraySettings(battery.Checked, keep.Checked, backend.Text == "Off" ? "None" : backend.Text, linux.Text.Trim(), address.Text.Trim(), tooltip.Checked,
                backend.Text == "WPods" ? (device.SelectedItem as PairedPod)?.Address : settings.WPodsAirPods);
            if (next.NoiseBackend != "None" && !next.ValidNoise) {
                MessageBox.Show(dialog, "Enter the Linux-paired AirPods address and a valid Linux target.", "Check settings");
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
            if (!next.Battery) { StopScan(); dashboard.SetReadings([]); batteryTooltip = null; }
            UpdateButtons();
            status.Text = "Settings saved.";
            dialog.Close();
        };
        dialog.ShowDialog(window);
    }

    private void UpdateButtons() {
        dashboard.SetNoiseEnabled(settings.ValidNoise);
        trayNoise.Visible = settings.ValidNoise;
        trayNoise.Enabled = !sending;
        UpdateTooltip();
        foreach (var b in modes) b.Enabled = !sending && settings.ValidNoise;
        dashboard.SetBatteryEnabled(settings.Battery);
        scan.Visible = trayScan.Visible = settings.Battery;
        scan.Enabled = trayScan.Enabled = settings.Battery && watcher is null && batteryFallback is null;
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
            if (current.NoiseBackend == "WPods") {
                await WPodsNoise.RequireReadyAsync(request.Token);
                using var lookup = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
                lookup.CancelAfter(TimeSpan.FromSeconds(5));
                PairedPod pod;
                try { pod = PairedSelection.Select(await PairedPods.ListAsync(lookup.Token), current.WPodsAirPods); }
                catch (OperationCanceledException) when (!request.IsCancellationRequested) {
                    throw new TimeoutException("Windows did not return its paired AirPods.");
                }
                if (!WPodsNoise.TryAddress(pod.Address, out ulong address))
                    throw new IOException("Windows returned an invalid paired device address.");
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
        if (!settings.Battery || watcher is not null || batteryFallback is not null) return;
        try {
            var candidate = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
            // Check the manufacturer section in Received; adapter-side payload filters can miss broadcasts.
            lock (gate) { found.Clear(); watcher = candidate; }
            candidate.Received += Received;
            candidate.Start();
            if (candidate.Status != BluetoothLEAdvertisementWatcherStatus.Started)
                throw new InvalidOperationException("Bluetooth scan didn’t start.");
            scan.Enabled = trayScan.Enabled = false;
            status.Text = "Listening for 10 seconds. Close and reopen the AirPods case nearby now.";
            timer.Start();
        } catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) {
            StopScan();
            _ = FinishBatteryAsync([], scanFailed: true);
        }
    }

    private void Received(BluetoothLEAdvertisementWatcher source, BluetoothLEAdvertisementReceivedEventArgs e) {
        foreach (var data in e.Advertisement.ManufacturerData) {
            if (data.CompanyId != Battery.Apple || data.Data.Length is < 9 or > 64) continue;
            using var reader = DataReader.FromBuffer(data.Data);
            var bytes = new byte[(int)data.Data.Length];
            reader.ReadBytes(bytes);
            var row = Battery.Parse(bytes);
            if (row is null || (row.Left is null && row.Right is null && row.Case is null && row.Overall is null)) continue;
            lock (gate) {
                if (!ReferenceEquals(watcher, source)) return;
                if (found.Count < 24 || found.ContainsKey(e.BluetoothAddress))
                    found[e.BluetoothAddress] = (row, e.RawSignalStrengthInDBm);
            }
        }
    }

    private void StopScan(bool showResults = false) {
        timer.Stop();
        if (!showResults) batteryFallback?.Cancel();
        (Battery Reading, short Signal)[] snapshot;
        BluetoothLEAdvertisementWatcher? stopped;
        lock (gate) { stopped = watcher; watcher = null; snapshot = found.Values.OrderByDescending(x => x.Signal).ToArray(); found.Clear(); }
        if (stopped is null) return;
        stopped.Received -= Received;
        bool failed = stopped.Status == BluetoothLEAdvertisementWatcherStatus.Aborted;
        if (stopped.Status == BluetoothLEAdvertisementWatcherStatus.Started) stopped.Stop();
        if (showResults) _ = FinishBatteryAsync(snapshot, failed);
        else UpdateButtons();
    }

    private async Task FinishBatteryAsync((Battery Reading, short Signal)[] rows, bool scanFailed) {
        if (rows.Length == 0) {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            batteryFallback = request;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            status.Text = "Checking whether Windows has a headset battery reading…";
            UpdateButtons();
            try {
                var pods = await PairedPods.ListAsync(timeout.Token);
                rows = (await Task.Run(() => WindowsBattery.Read(pods, timeout.Token), timeout.Token))
                    .Select(x => (Reading: x, Signal: short.MinValue)).ToArray();
            } catch (OperationCanceledException) { }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Runtime.InteropServices.COMException or IOException) { }
            finally {
                batteryFallback = null;
                if (!quitting) UpdateButtons();
            }
            if (quitting || !settings.Battery || request.IsCancellationRequested) return;
        }
        dashboard.SetReadings(rows);
        static string Pct(int? x) => x is { } v ? $"{v}%" : "—";
        batteryTooltip = rows is [var row]
            ? row.Reading.Overall is int total ? $"Last battery check: {total}%"
                : $"Last check: L {Pct(row.Reading.Left)} R {Pct(row.Reading.Right)} Case {Pct(row.Reading.Case)}"
            : null;
        UpdateTooltip();
        status.Text = rows.Length == 0
            ? scanFailed ? "Bluetooth scanning wasn’t available, and Windows had no battery value. Check Bluetooth and try again."
                : "No battery report received. Put the buds in the case, click Check battery, then close and reopen the lid near the PC."
            : rows[0].Signal == short.MinValue ? $"Checked at {DateTime.Now:t}. Windows reports the headset only, not separate buds or case."
                : $"Checked at {DateTime.Now:t}. Approximate readings from nearby AirPods, not a pairing check.";
    }

    protected override void ExitThreadCore() {
        quitting = true;
        lifetime.Cancel();
        StopScan();
        timer.Dispose();
        tray.Visible = false;
        tray.Dispose();
        window.Dispose();
        trayIcon.Dispose();
        lifetime.Dispose();
        base.ExitThreadCore();
    }
}
