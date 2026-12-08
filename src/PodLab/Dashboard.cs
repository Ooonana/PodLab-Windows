using System.Text.Json;

namespace PodLab.Windows;

internal sealed record Preferences(bool AutoRefresh = true, bool RefreshInTray = true, bool NoiseEnabled = true,
    string PreferredDevice = "");

internal sealed class PodLabApp : ApplicationContext
{
    private readonly Form window = new() { StartPosition = FormStartPosition.CenterScreen };
    private readonly Label status = new() { Text = "Looking for connected AirPods…" };
    private readonly Button refresh = new() { Text = "Refresh battery" };
    private readonly FlowLayoutPanel modes = new();
    private readonly NotifyIcon tray;
    private readonly Icon icon;
    private readonly ToolStripMenuItem trayRefresh;
    private readonly ToolStripMenuItem trayNoise = new("Noise control");
    private readonly PodLabVisuals.Dashboard view;
    private readonly System.Windows.Forms.Timer timer = new();
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? operation;
    private IReadOnlyList<PairedPod> visiblePods = [];
    private Preferences preferences;
    private bool quitting;
    private bool busy;
    private bool refreshAfterCurrent;
    private PairedPod? current;
    private readonly string config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PodLab.Connected", "settings.json");

    public PodLabApp()
    {
        preferences = Load();
        var settingsButton = new Button { Text = "Settings" };
        settingsButton.Click += (_, _) => ShowSettings();
        refresh.Click += async (_, _) => await RefreshAsync();
        foreach (var (label, mode) in new[] { ("Off", "off"), ("Transparency", "transparency"),
                     ("Adaptive", "adaptive"), ("ANC", "anc") })
        {
            var button = new Button { Text = label };
            button.Click += async (_, _) => await RefreshAsync(mode);
            modes.Controls.Add(button);
            trayNoise.DropDownItems.Add(label, null, async (_, _) => await RefreshAsync(mode));
        }

        view = PodLabVisuals.BuildDashboard(window, status, refresh, settingsButton, modes);
        icon = PodLabVisuals.MakeIcon();
        window.Icon = icon;
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open PodLab", null, (_, _) => ShowWindow());
        trayRefresh = new ToolStripMenuItem("Refresh battery", null, async (_, _) => await RefreshAsync());
        menu.Items.Add(trayRefresh);
        menu.Items.Add(trayNoise);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        PodLabVisuals.StyleTray(menu);
        tray = new NotifyIcon { Icon = icon, Text = "PodLab for Windows", Visible = true, ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => ShowWindow();
        window.FormClosing += (_, e) => {
            if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; window.Hide(); }
        };
        window.VisibleChanged += (_, _) => Schedule();
        window.Shown += async (_, _) => { if (preferences.AutoRefresh) await RefreshAsync(); else status.Text = "Select Refresh battery to check your AirPods."; };
        timer.Tick += async (_, _) => await RefreshAsync(automatic: true);
        UpdateControls();
        window.Show();
    }

    private void ShowWindow()
    {
        bool hidden = !window.Visible;
        window.Show();
        window.WindowState = FormWindowState.Normal;
        window.Activate();
        if (hidden && preferences.AutoRefresh)
            _ = RefreshAsync(automatic: true);
    }

    private void Schedule()
    {
        timer.Stop();
        if (quitting || busy || !preferences.AutoRefresh || (!window.Visible && !preferences.RefreshInTray)) return;
        timer.Interval = window.Visible ? 90_000 : 300_000;
        timer.Start();
    }

    private void UpdateControls()
    {
        refresh.Enabled = trayRefresh.Enabled = !busy;
        view.SetAutomation(preferences.AutoRefresh);
        view.SetNoiseEnabled(preferences.NoiseEnabled);
        trayNoise.Visible = preferences.NoiseEnabled;
        trayNoise.Enabled = !busy && current is not null;
        foreach (Control c in modes.Controls) c.Enabled = preferences.NoiseEnabled && !busy && current is not null;
    }

    private async Task RefreshAsync(string? mode = null, bool automatic = false)
    {
        if (quitting || busy || (mode is not null && !preferences.NoiseEnabled)
            || (automatic && (!preferences.AutoRefresh || (!window.Visible && !preferences.RefreshInTray)))) return;
        busy = true;
        timer.Stop();
        UpdateControls();
        if (!automatic || current is null)
            status.Text = mode is null ? "Checking connected AirPods…" : "Sending noise-control setting…";
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        operation = request;
        try
        {
            visiblePods = (await ConnectedPods.ListAsync(request.Token))
                .Where(p => p.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase)).ToArray();
            request.Token.ThrowIfCancellationRequested();
            var connected = visiblePods.Where(p => p.Connected).ToArray();
            var selected = connected.FirstOrDefault(p => DeviceKey(p) == preferences.PreferredDevice)
                ?? (connected.Length == 1 ? connected[0] : null);
            if (selected is null)
            {
                current = null;
                view.SetReadings([]);
                var preferred = visiblePods.FirstOrDefault(p => DeviceKey(p) == preferences.PreferredDevice);
                view.SetDevice(preferred?.Name ?? (visiblePods.Count == 1 ? visiblePods[0].Name : null), false);
                tray.Text = "PodLab for Windows";
                status.Text = connected.Length > 1 ? "Multiple AirPods connected. Choose a pair in Settings."
                    : "Connect your AirPods in Windows Bluetooth settings, then refresh.";
                return;
            }
            if (current is null || DeviceKey(current) != DeviceKey(selected))
            {
                view.SetReadings([]);
                tray.Text = "PodLab for Windows";
            }
            current = selected;
            view.SetDevice(selected.Name, true);
            var result = await ConnectedPods.QueryAsync(selected, mode, request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (result.Battery is { } battery)
            {
                view.SetReadings([(battery, (short)0)]);
                static string Pct(int? number) => number is int n ? $"{n}%" : "—";
                tray.Text = battery.Overall is int overall ? $"PodLab · Battery {overall}%"
                    : $"PodLab · L {Pct(battery.Left)}  R {Pct(battery.Right)}  Case {Pct(battery.Case)}";
            }
            status.Text = result.Status;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException)
        {
            if (!quitting && !request.IsCancellationRequested)
                status.Text = (mode is null ? "Battery unavailable: " : "Noise control unavailable: ") + e.Message;
        }
        finally
        {
            operation = null;
            busy = false;
            if (!quitting)
            {
                UpdateControls();
                Schedule();
                if (refreshAfterCurrent)
                {
                    refreshAfterCurrent = false;
                    _ = RefreshAsync();
                }
            }
        }
    }

    private static string DeviceKey(PairedPod pod) => pod.Address.ToString() ?? "";

    private void ShowSettings()
    {
        if (!window.Visible) ShowWindow();
        using var dialog = new Form
        {
            Text = "PodLab Settings", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.FixedDialog, Font = window.Font
        };
        var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true };
        var automatic = new CheckBox { Text = "Refresh battery automatically", Checked = preferences.AutoRefresh };
        var background = new CheckBox { Text = "Refresh battery while in the tray", Checked = preferences.RefreshInTray, Enabled = automatic.Checked };
        var noise = new CheckBox { Text = "Enable noise controls", Checked = preferences.NoiseEnabled };
        automatic.CheckedChanged += (_, _) => background.Enabled = automatic.Checked;
        var options = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 350, AccessibleName = "Preferred AirPods" };
        options.Items.Add("Automatic (one connected pair)");
        var all = visiblePods.ToArray();
        foreach (var pod in all)
            options.Items.Add(pod.Connected ? pod.Name + " (connected)" : pod.Name);
        int preferredIndex = Array.FindIndex(all, p => DeviceKey(p) == preferences.PreferredDevice);
        options.SelectedIndex = preferredIndex + 1;
        var tip = new Label { Text = "Refresh battery to see the latest paired devices. No listening-mode commands run in the background.",
            AutoSize = true, MaximumSize = new Size(350, 0) };
        var save = new Button { Text = "Save", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var row = new FlowLayoutPanel { AutoSize = true };
        row.Controls.AddRange([save, cancel]);
        panel.Controls.AddRange([automatic, background, noise, new Label { Text = "Preferred AirPods", AutoSize = true },
            options, tip, row]);
        dialog.Controls.Add(panel);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        save.Click += (_, _) =>
        {
            string chosen = options.SelectedIndex > 0 ? DeviceKey(all[options.SelectedIndex - 1]) : "";
            var next = new Preferences(automatic.Checked, background.Checked, noise.Checked, chosen);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(config)!);
                var temporary = config + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(next));
                File.Move(temporary, config, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(dialog, "Could not save preferences.", "PodLab");
                return;
            }
            bool changedPair = next.PreferredDevice != preferences.PreferredDevice;
            bool newlyAutomatic = next.AutoRefresh && !preferences.AutoRefresh;
            bool cancelActive = preferences.NoiseEnabled && !next.NoiseEnabled;
            preferences = next;
            if (changedPair) { current = null; view.SetReadings([]); tray.Text = "PodLab for Windows"; }
            if (busy && (changedPair || cancelActive))
            {
                refreshAfterCurrent = changedPair || newlyAutomatic;
                operation?.Cancel();
            }
            UpdateControls();
            Schedule();
            dialog.Close();
            if (!busy && (changedPair || newlyAutomatic)) _ = RefreshAsync();
        };
        PodLabVisuals.StyleSettings(dialog);
        dialog.ShowDialog(window);
    }

    private Preferences Load()
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(config)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    protected override void ExitThreadCore()
    {
        if (quitting) return;
        quitting = true;
        lifetime.Cancel();
        timer.Dispose();
        tray.Visible = false;
        tray.ContextMenuStrip?.Dispose();
        tray.Dispose();
        window.Dispose();
        icon.Dispose();
        lifetime.Dispose();
        base.ExitThreadCore();
    }
}
