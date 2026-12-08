using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace PodLab.Windows;

// All visuals are native WinForms/GDI+. There are no images to load, browser runtime, or idle paint timers.
internal static class PodLabVisuals
{
    private sealed record Palette(Color Canvas, Color Surface, Color Raised, Color Ink, Color Muted,
        Color Line, Color Accent, Color OnAccent, Color AccentSoft, Color Warning, bool HighContrast = false)
    {
        internal static Palette Read()
        {
            if (SystemInformation.HighContrast)
                return new(SystemColors.Window, SystemColors.Window, SystemColors.Control, SystemColors.WindowText,
                    SystemColors.WindowText, SystemColors.WindowText, SystemColors.Highlight, SystemColors.HighlightText,
                    SystemColors.Window, SystemColors.WindowText, true);
            bool dark = false;
            try
            {
                using var preferences = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                dark = preferences?.GetValue("AppsUseLightTheme") is int value && value == 0;
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
            static Color H(int hex) => Color.FromArgb(255, (hex >> 16) & 255, (hex >> 8) & 255, hex & 255);
            return dark ? new(H(0x1c1c20), H(0x27272c), H(0x33343a), H(0xf7f7fa), H(0xb8bac5),
                H(0x464752), H(0x83bcff), H(0x102c52), H(0x25405f), H(0xffb498))
                : new(H(0xeeeeF1), H(0xffffff), H(0xe8e9ef), H(0x20222c), H(0x555965),
                    H(0xd5d7df), H(0x0755aa), H(0xffffff), H(0xdeeaf8), H(0x9a392b));
        }
    }

    internal static Dashboard BuildDashboard(Form window, Label status, Button scan, Button settingsButton, FlowLayoutPanel modeRow)
        => new(window, status, scan, settingsButton, modeRow);

    internal sealed class Dashboard
    {
        private readonly Palette colors = Palette.Read();
        private readonly FlowLayoutPanel stack;
        private readonly Card batteryCard;
        private readonly Label nearbyLabel;
        private readonly Label batterySource;
        private readonly ComboBox picker;
        private readonly LevelTile[] tiles;
        private readonly TableLayoutPanel batteryGrid;
        private readonly FlowLayoutPanel modeRow;
        private readonly Label noiseOff;
        private readonly Label noiseState;
        private readonly Button scan;
        private (Battery Reading, short Signal)[] readings = [];
        private bool batteryEnabled = true;
        private readonly Label connectedLabel;
        private readonly Label automationLabel;
        private string? pairedName;

        internal Dashboard(Form window, Label status, Button scan, Button settingsButton, FlowLayoutPanel modeRow)
        {
            this.scan = scan;
            this.modeRow = modeRow;
            window.SuspendLayout();
            window.AutoScaleMode = AutoScaleMode.Font;
            window.Font = new Font("Segoe UI", 10);
            window.Text = "PodLab for Windows";
            window.BackColor = colors.Canvas;
            window.ForeColor = colors.Ink;
            window.ClientSize = new Size(482, 615);
            window.MinimumSize = new Size(420, 470);
            window.MaximizeBox = false;

            stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
                AutoScroll = true, WrapContents = false, Padding = new Padding(16, 10, 16, 14),
                BackColor = colors.Canvas };
            var header = new Panel { Height = 43, Margin = new Padding(0, 0, 0, 9) };
            var brand = L("PodLab", colors.Ink, 14, true);
            brand.Location = new Point(2, 8);
            automationLabel = L("Automatic", colors.Muted, 8.5f);
            automationLabel.Location = new Point(94, 13);
            header.Controls.AddRange([brand, automationLabel]);
            StyleButton(settingsButton, colors, false);
            settingsButton.Text = "Settings";
            settingsButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(settingsButton);
            void PlaceSettings() => settingsButton.Location = new Point(header.ClientSize.Width - settingsButton.Width, 4);
            header.SizeChanged += (_, _) => PlaceSettings();
            settingsButton.SizeChanged += (_, _) => PlaceSettings();
            PlaceSettings();

            batteryCard = new Card(colors) { Height = 358, Margin = new Padding(0, 0, 0, 12) };
            var hero = new Panel { Height = 216, Dock = DockStyle.Top, BackColor = Color.Transparent };
            var picture = new AirPodsMark(colors) { Size = new Size(211, 106), Top = 20 };
            nearbyLabel = L("AirPods", colors.Ink, 21, true);
            nearbyLabel.AutoSize = false;
            nearbyLabel.AutoEllipsis = true;
            nearbyLabel.TextAlign = ContentAlignment.MiddleCenter;
            nearbyLabel.Location = new Point(12, 132);
            nearbyLabel.Height = 38;
            connectedLabel = L("Checking paired devices…", colors.Muted, 9.5f);
            connectedLabel.AutoSize = false;
            connectedLabel.TextAlign = ContentAlignment.MiddleCenter;
            connectedLabel.Location = new Point(12, 173);
            connectedLabel.Height = 20;
            batterySource = L("Shows battery for connected AirPods", colors.Muted, 8.5f);
            batterySource.AutoSize = false;
            batterySource.TextAlign = ContentAlignment.MiddleCenter;
            batterySource.Location = new Point(12, 191);
            batterySource.Height = 20;
            hero.Controls.AddRange([picture, nearbyLabel, connectedLabel, batterySource]);
            void PlaceHero()
            {
                picture.Left = (hero.ClientSize.Width - picture.Width) / 2;
                nearbyLabel.Width = connectedLabel.Width = batterySource.Width = Math.Max(0, hero.ClientSize.Width - 24);
            }
            hero.SizeChanged += (_, _) => PlaceHero();
            PlaceHero();

            batteryGrid = new TableLayoutPanel { RowCount = 1, ColumnCount = 3, Height = 86, Dock = DockStyle.Top,
                Padding = new Padding(12, 0, 12, 0), Margin = Padding.Empty, BackColor = Color.Transparent };
            foreach (int i in new[] { 0, 1, 2 }) batteryGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
            tiles = [new(colors, "Left"), new(colors, "Right"), new(colors, "Case")];
            for (var i = 0; i < tiles.Length; i++) batteryGrid.Controls.Add(tiles[i], i, 0);

            var actions = new Panel { Height = 54, Dock = DockStyle.Top, BackColor = Color.Transparent };
            picker = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 8,
                AccessibleName = "Battery readings", Location = new Point(15, 21), Visible = false,
                ForeColor = colors.Ink, BackColor = colors.Raised, FlatStyle = FlatStyle.Flat };
            picker.SelectedIndexChanged += (_, _) => DrawReading();
            StyleButton(scan, colors, true);
            scan.MinimumSize = new Size(115, 34);
            scan.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            actions.Controls.AddRange([picker, scan]);
            void PlaceActions()
            {
                bool hasChoices = readings.Length > 1 && batteryEnabled;
                scan.Location = new Point(hasChoices ? actions.ClientSize.Width - scan.Width - 15
                    : (actions.ClientSize.Width - scan.Width) / 2, 10);
                picker.Top = 14;
                picker.Width = Math.Max(60, scan.Left - picker.Left - 12);
            }
            actions.SizeChanged += (_, _) => PlaceActions();
            picker.VisibleChanged += (_, _) => PlaceActions();
            scan.SizeChanged += (_, _) => PlaceActions();
            PlaceActions();
            batteryCard.Controls.AddRange([actions, batteryGrid, hero]);

            var noise = new Card(colors) { Height = 119, Margin = new Padding(0, 0, 0, 9) };
            var noiseLabel = L("Noise control", colors.Ink, 12, true);
            noiseLabel.Location = new Point(15, 12);
            noiseState = L("Off", colors.Muted, 9);
            noiseState.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            void PlaceNoiseState() => noiseState.Location = new Point(noise.ClientSize.Width - noiseState.Width - 15, 15);
            noise.SizeChanged += (_, _) => PlaceNoiseState();
            noiseState.SizeChanged += (_, _) => PlaceNoiseState();
            noiseOff = L("Enable noise control in Settings.", colors.Muted, 9);
            noiseOff.Location = new Point(15, 51);
            noiseOff.MaximumSize = new Size(300, 0);
            modeRow.Location = new Point(9, 43);
            modeRow.BackColor = colors.Surface;
            modeRow.WrapContents = false;
            modeRow.AutoSize = false;
            modeRow.Height = 64;
            var modeButtons = modeRow.Controls.OfType<Button>().ToArray();
            var order = new[] { "Off", "Transparency", "Adaptive", "ANC" };
            for (int i = 0; i < order.Length; i++)
                if (modeButtons.FirstOrDefault(button => button.Text == order[i]) is { } item)
                    modeRow.Controls.SetChildIndex(item, i);
            foreach (Button button in modeButtons)
            {
                StyleButton(button, colors, false);
                button.AutoSize = false;
                button.MinimumSize = Size.Empty;
                button.Height = 60;
                button.Margin = new Padding(2, 0, 2, 0);
                button.Padding = new Padding(0, 0, 0, 4);
                button.TextAlign = ContentAlignment.BottomCenter;
                button.Font = new Font("Segoe UI", 8.5f);
                button.Paint += (_, e) => DrawNoiseGlyph(e.Graphics, button, colors);
            }
            void PlaceNoise()
            {
                modeRow.Width = Math.Max(0, noise.ClientSize.Width - 18);
                foreach (var button in modeButtons)
                    button.Width = Math.Max(0, modeRow.Width / Math.Max(1, modeButtons.Length) - button.Margin.Horizontal);
            }
            noise.SizeChanged += (_, _) => PlaceNoise();
            PlaceNoise();
            noise.Controls.AddRange([noiseLabel, noiseState, noiseOff, modeRow]);
            PlaceNoiseState();

            status.AutoSize = true;
            status.Margin = new Padding(2, 3, 0, 2);
            status.ForeColor = colors.Muted;
            status.Font = new Font("Segoe UI", 9);
            status.AccessibleName = "PodLab status";
            stack.Controls.AddRange([header, batteryCard, noise, status]);
            window.Controls.Add(stack);
            void ResizeStack()
            {
                // Reserve a scrollbar gutter even when no scrollbar is shown so cards never cause horizontal overflow.
                int width = Math.Max(1, stack.ClientSize.Width - stack.Padding.Horizontal - 20);
                header.Width = batteryCard.Width = noise.Width = width;
                status.MaximumSize = new Size(width, 0);
            }
            stack.ClientSizeChanged += (_, _) => ResizeStack();
            ResizeStack();
            SetNoiseEnabled(false);
            window.ResumeLayout();
        }

        internal void SetBatteryEnabled(bool enabled)
        {
            batteryEnabled = enabled;
            batteryCard.Height = enabled ? 358 : 218;
            batteryGrid.Visible = enabled;
            scan.Visible = enabled;
            batterySource.Visible = enabled;
            picker.Visible = enabled && readings.Length > 1;
        }

        internal void SetDevice(string? name, bool? connected)
        {
            pairedName = string.IsNullOrWhiteSpace(name) ? null : name;
            connectedLabel.Text = connected == true ? "Connected" : pairedName is null ? "No AirPods connected"
                : connected == false ? "Paired, not connected" : "Paired with Windows";
            connectedLabel.ForeColor = connected == true ? colors.Accent : colors.Muted;
            DrawReading();
        }

        internal void SetAutomation(bool enabled)
            => automationLabel.Text = enabled ? "Auto battery" : "Manual battery";

        internal void SetNoiseEnabled(bool enabled)
        {
            modeRow.Visible = enabled;
            noiseOff.Visible = !enabled;
            noiseState.Text = enabled ? "On demand" : "Off";
        }

        internal void SetReadings(IEnumerable<(Battery Reading, short Signal)> results)
        {
            readings = results.ToArray();
            picker.BeginUpdate();
            try
            {
                picker.Items.Clear();
                for (int i = 0; i < readings.Length; i++)
                {
                    var (reading, signal) = readings[i];
                    picker.Items.Add(signal == short.MinValue
                        ? $"{i + 1}. {reading.Model} (Windows)"
                        : $"{i + 1}. {reading.Model} ({signal} dBm)");
                }
                if (picker.Items.Count > 0) picker.SelectedIndex = 0;
            }
            finally { picker.EndUpdate(); }
            picker.Visible = batteryEnabled && readings.Length > 1;
            DrawReading();
        }

        private void DrawReading()
        {
            var index = picker.SelectedIndex;
            Battery? selected = index >= 0 && index < readings.Length ? readings[index].Reading : null;
            bool headphones = selected?.Model.StartsWith("AirPods Max", StringComparison.Ordinal) == true;
            bool windows = index >= 0 && index < readings.Length && readings[index].Signal == short.MinValue;
            bool split = !headphones && !windows;
            batteryGrid.SuspendLayout();
            nearbyLabel.Text = pairedName ?? selected?.Model ?? "AirPods";
            batterySource.Text = windows ? "Overall headset battery" : selected is not null
                ? "Battery reported by AirPods" : "Battery not reported yet";
            tiles[0].SetLevel(windows ? "Headset" : headphones ? "Headphones" : "Left", selected?.Overall ?? selected?.Left);
            tiles[1].SetLevel("Right", selected?.Right);
            tiles[2].SetLevel("Case", selected?.Case);
            tiles[1].Visible = tiles[2].Visible = split;
            batteryGrid.SetColumnSpan(tiles[0], split ? 1 : 3);
            batteryGrid.ResumeLayout(performLayout: true);
        }
    }

    internal static void StyleSettings(Form dialog)
    {
        var colors = Palette.Read();
        dialog.SuspendLayout();
        dialog.AutoScaleMode = AutoScaleMode.Font;
        dialog.BackColor = colors.Canvas;
        dialog.ForeColor = colors.Ink;
        if (dialog.Controls.OfType<FlowLayoutPanel>().FirstOrDefault() is { } stack)
        {
            stack.Padding = new Padding(22, 16, 22, 16);
            var title = L("Settings", colors.Ink, 20, true);
            var intro = L("Choose what PodLab does and when it stays open.", colors.Muted, 9);
            title.Margin = new Padding(0, 0, 0, 2);
            intro.Margin = new Padding(0, 0, 0, 13);
            stack.Controls.Add(title);
            stack.Controls.Add(intro);
            stack.Controls.SetChildIndex(title, 0);
            stack.Controls.SetChildIndex(intro, 1);
        }
        StyleChildren(dialog, colors);
        dialog.ResumeLayout(performLayout: true);
    }

    private static void StyleChildren(Control root, Palette colors)
    {
        foreach (Control item in root.Controls)
        {
            item.ForeColor = colors.Ink;
            switch (item)
            {
                case Button button: StyleButton(button, colors, button.Text.StartsWith("Save", StringComparison.OrdinalIgnoreCase)); break;
                case CheckBox check:
                    StyleSwitch(check, colors);
                    break;
                case ComboBox combo:
                    combo.BackColor = colors.Surface;
                    combo.ForeColor = colors.Ink;
                    combo.FlatStyle = FlatStyle.Flat;
                    combo.Margin = new Padding(1, 2, 1, 7);
                    break;
                case TextBox input:
                    input.BackColor = colors.Surface;
                    input.ForeColor = colors.Ink;
                    input.BorderStyle = BorderStyle.FixedSingle;
                    input.Margin = new Padding(1, 2, 1, 7);
                    break;
            }
            if (item.HasChildren) StyleChildren(item, colors);
        }
    }

    internal static Icon MakeIcon()
    {
        const int extent = 32;
        var colors = Palette.Read();
        using var bitmap = new Bitmap(extent, extent, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var disk = Rounded(new RectangleF(1, 1, 30, 30), 8);
            using var background = new SolidBrush(colors.Accent);
            using var mark = new SolidBrush(colors.OnAccent);
            g.FillPath(background, disk);
            foreach (bool mirrored in new[] { false, true })
            {
                var state = g.Save();
                if (mirrored) { g.TranslateTransform(extent, 0); g.ScaleTransform(-1, 1); }
                using var stem = Rounded(new RectangleF(10, 12, 4.7f, 12), 2.1f);
                g.FillPath(mark, stem);
                g.FillEllipse(mark, 6.8f, 8, 8.5f, 7.5f);
                g.Restore(state);
            }
        }
        IntPtr handle = bitmap.GetHicon();
        try
        {
            using var shared = Icon.FromHandle(handle);
            return (Icon)shared.Clone();
        }
        finally { DestroyIcon(handle); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);

    internal static void StyleTray(ContextMenuStrip menu)
    {
        var colors = Palette.Read();
        if (colors.HighContrast) return;
        menu.Renderer = new ToolStripProfessionalRenderer(new TrayColorTable(colors)) { RoundedEdges = false };
        void Apply(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                item.ForeColor = colors.Ink;
                if (item is ToolStripDropDownItem submenu) Apply(submenu.DropDownItems);
            }
        }
        Apply(menu.Items);
    }

    private sealed class TrayColorTable(Palette palette) : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => palette.Surface;
        public override Color ImageMarginGradientBegin => palette.Surface;
        public override Color ImageMarginGradientMiddle => palette.Surface;
        public override Color ImageMarginGradientEnd => palette.Surface;
        public override Color MenuItemSelected => palette.Raised;
        public override Color MenuItemBorder => palette.Line;
        public override Color MenuBorder => palette.Line;
        public override Color SeparatorDark => palette.Line;
    }

    private static Label L(string text, Color ink, float size, bool bold = false) => new()
    {
        Text = text, AutoSize = true, ForeColor = ink,
        Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular)
    };

    private static void StyleSwitch(CheckBox check, Palette colors)
    {
        check.BackColor = colors.Canvas;
        check.Margin = new Padding(1, 3, 1, 5);
        if (colors.HighContrast) return;
        check.AutoSize = false;
        check.Size = new Size(350, 32);
        check.Appearance = Appearance.Button;
        check.FlatStyle = FlatStyle.Flat;
        check.FlatAppearance.BorderSize = 0;
        check.FlatAppearance.MouseOverBackColor = colors.Surface;
        check.FlatAppearance.CheckedBackColor = colors.Surface;
        check.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var card = Rounded(new RectangleF(.5f, .5f, check.Width - 1f, check.Height - 1f), 8);
            using var surface = new SolidBrush(colors.Surface);
            g.Clear(colors.Canvas);
            g.FillPath(surface, card);
            var text = new Rectangle(10, 0, Math.Max(0, check.Width - 59), check.Height);
            TextRenderer.DrawText(g, check.Text, check.Font, text, check.Enabled ? colors.Ink : colors.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            const int width = 34, height = 16;
            float x = check.ClientSize.Width - width - 9, y = (check.ClientSize.Height - height) / 2f;
            using var path = Rounded(new RectangleF(x, y, width, height), 8);
            using var fill = new SolidBrush(check.Checked && check.Enabled ? colors.Accent : colors.Raised);
            using var border = new Pen(check.Checked && check.Enabled ? colors.Accent : colors.Muted, 1);
            using var knob = new SolidBrush(check.Checked && check.Enabled ? colors.OnAccent : colors.Muted);
            g.FillPath(fill, path);
            g.DrawPath(border, path);
            g.FillEllipse(knob, x + (check.Checked ? 20 : 3), y + 3, 10, 10);
            if (check.Focused) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(check.ClientRectangle, -2, -2), colors.Ink, colors.Surface);
        };
        check.CheckedChanged += (_, _) => check.Invalidate();
        check.EnabledChanged += (_, _) => check.Invalidate();
    }

    private static void StyleButton(Button button, Palette colors, bool primary)
    {
        button.AutoSize = true;
        button.MinimumSize = new Size(primary ? 94 : 62, 34);
        button.Padding = new Padding(7, 2, 7, 2);
        button.Margin = new Padding(3);
        button.BackColor = primary ? colors.Accent : colors.Raised;
        button.ForeColor = primary ? colors.OnAccent : colors.Ink;
        if (colors.HighContrast)
        {
            button.UseVisualStyleBackColor = true;
            return;
        }
        button.FlatStyle = FlatStyle.Flat;
        button.UseVisualStyleBackColor = false;
        button.FlatAppearance.BorderColor = primary ? colors.Accent : colors.Line;
        button.FlatAppearance.MouseOverBackColor = primary ? Blend(colors.Accent, colors.OnAccent, .10f) : colors.AccentSoft;
        button.FlatAppearance.MouseDownBackColor = primary ? Blend(colors.Accent, colors.OnAccent, .17f) : Blend(colors.Raised, colors.Accent, .16f);
        button.EnabledChanged += (_, _) =>
        {
            button.BackColor = !button.Enabled ? colors.Raised : primary ? colors.Accent : colors.Raised;
            button.ForeColor = !button.Enabled ? colors.Muted : primary ? colors.OnAccent : colors.Ink;
            button.FlatAppearance.BorderColor = button.Enabled && primary ? colors.Accent : colors.Line;
        };
    }

    private static Color Blend(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    private static GraphicsPath Rounded(RectangleF bounds, float requested)
    {
        var path = new GraphicsPath();
        float d = Math.Max(1, Math.Min(requested * 2, Math.Min(bounds.Width, bounds.Height)));
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class Card(Palette colors) : Panel
    {
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            if (Width < 4 || Height < 4) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var outline = Rounded(new RectangleF(.5f, .5f, Width - 1, Height - 1), 15);
            using var fill = new SolidBrush(colors.Surface);
            using var pen = new Pen(colors.Line);
            e.Graphics.FillPath(fill, outline);
            e.Graphics.DrawPath(pen, outline);
        }

        // Inset child backgrounds so the card outline and radiused corners stay visible.
        protected override Padding DefaultPadding => new(1, 1, 1, 1);
    }

    private static void DrawNoiseGlyph(Graphics g, Button button, Palette colors)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float x = button.ClientSize.Width / 2f;
        const float y = 22;
        using var disc = new SolidBrush(colors.Surface);
        using var ink = new Pen(button.Enabled ? colors.Ink : colors.Muted, 1.7f)
        { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.FillEllipse(disc, x - 13, y - 13, 26, 26);
        var circle = new RectangleF(x - 6.8f, y - 6.8f, 13.6f, 13.6f);
        switch (button.Text)
        {
            case "Off":
                g.DrawEllipse(ink, circle);
                g.DrawLine(ink, x - 4.7f, y + 4.7f, x + 4.7f, y - 4.7f);
                break;
            case "Transparency":
                ink.DashStyle = DashStyle.Dot;
                g.DrawEllipse(ink, circle);
                break;
            case "Adaptive":
                using (var fill = new SolidBrush(ink.Color)) g.FillPie(fill, circle.X, circle.Y, circle.Width, circle.Height, -90, 180);
                g.DrawEllipse(ink, circle);
                break;
            default:
                g.DrawEllipse(ink, circle);
                g.DrawEllipse(ink, x - 3.7f, y - 3.7f, 7.4f, 7.4f);
                break;
        }
        g.Restore(state);
    }

    private sealed class AirPodsMark(Palette colors) : Control
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width < 5 || Height < 5) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var state = g.Save();
            g.ScaleTransform(Width / 218f, Height / 106f);
            using var shell = new SolidBrush(colors.HighContrast ? colors.Surface : Color.FromArgb(246, 247, 249));
            using var bezel = new SolidBrush(colors.HighContrast ? colors.Raised : Color.FromArgb(213, 217, 224));
            using var shadow = new SolidBrush(Color.FromArgb(colors.Canvas.GetBrightness() < .4f ? 85 : 43, colors.Muted));
            using var stroke = new Pen(colors.HighContrast ? colors.Ink : Color.FromArgb(137, 143, 155), 1.35f) { LineJoin = LineJoin.Round };
            using var vent = new Pen(colors.HighContrast ? colors.Ink : Color.FromArgb(61, 66, 77), 2.8f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.FillEllipse(shadow, 53, 90, 112, 9);
            g.FillEllipse(shadow, 15, 91, 27, 5);
            g.FillEllipse(shadow, 176, 91, 27, 5);
            using var box = Rounded(new RectangleF(60, 24, 98, 66), 21);
            g.FillPath(shell, box);
            g.DrawPath(stroke, box);
            g.DrawLine(stroke, 60.5f, 49, 157.5f, 49);
            g.DrawLine(vent, 108, 67, 110, 67);
            foreach (var left in new[] { true, false })
            {
                var budState = g.Save();
                if (!left) { g.TranslateTransform(218, 0); g.ScaleTransform(-1, 1); }
                using var stem = new GraphicsPath();
                stem.AddBezier(23, 42, 25, 37, 38, 36, 41, 42);
                stem.AddLine(41, 42, 35, 81);
                stem.AddBezier(35, 81, 34, 91, 20, 89, 20, 81);
                stem.CloseFigure();
                g.FillPath(shell, stem);
                g.DrawPath(stroke, stem);
                g.FillEllipse(bezel, 7, 22, 27, 25);
                g.DrawEllipse(stroke, 7, 22, 27, 25);
                g.FillEllipse(shell, 13, 16, 39, 36);
                g.DrawEllipse(stroke, 13, 16, 39, 36);
                g.DrawLine(vent, 35, 23, 41, 24);
                g.FillEllipse(bezel, 20.5f, 78.5f, 14, 9);
                g.DrawEllipse(stroke, 20.5f, 78.5f, 14, 9);
                g.Restore(budState);
            }
            g.Restore(state);
        }
    }

    private sealed class LevelTile : Panel
    {
        private readonly Palette colors;
        private readonly Label label;
        private readonly Label output;
        private int? level;
        internal LevelTile(Palette colors, string name)
        {
            this.colors = colors;
            Margin = new Padding(3, 0, 3, 0);
            Dock = DockStyle.Fill;
            BackColor = Color.Transparent;
            label = L(name, colors.Muted, 9);
            label.AutoSize = false;
            label.TextAlign = ContentAlignment.MiddleCenter;
            label.Location = new Point(0, 58);
            label.Height = 20;
            output = L("—", colors.Ink, 10, true);
            output.AutoSize = false;
            output.TextAlign = ContentAlignment.MiddleCenter;
            output.BackColor = Color.Transparent;
            output.Location = new Point(0, 21);
            output.Height = 22;
            Controls.AddRange([label, output]);
            SizeChanged += (_, _) =>
            {
                label.Width = Width;
                output.Width = 39;
                output.Left = (Width - output.Width) / 2;
                Invalidate();
            };
            SetLevel(name, null);
        }

        internal void SetLevel(string name, int? value)
        {
            level = value;
            label.Text = name;
            output.Text = value is int pct ? $"{pct}%" : "—";
            AccessibleName = $"{name} battery: {(value is int v ? $"{v} percent" : "not reported")}";
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width < 55 || Height < 60) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var ring = new RectangleF((Width - 50) / 2f, 6, 50, 50);
            using var track = new Pen(colors.Line, 3.7f);
            e.Graphics.DrawEllipse(track, ring);
            if (level is not > 0) return;
            using var progress = new Pen(level <= 20 ? colors.Warning : colors.Accent, 3.7f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
            e.Graphics.DrawArc(progress, ring, -90, Math.Min(100, level.Value) * 3.6f);
        }
    }
}
