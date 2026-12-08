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
            return dark ? new(H(0x131a18), H(0x1c2521), H(0x26332d), H(0xf3f8f4), H(0xb6c8bc),
                H(0x37483e), H(0xa2e7bd), H(0x123421), H(0x233a2d), H(0xffb498))
                : new(H(0xf0f4f1), H(0xffffff), H(0xe8efea), H(0x172922), H(0x4e675b),
                    H(0xd2dfd7), H(0x146644), H(0xffffff), H(0xe2f3e9), H(0x9a392b));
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
            window.ClientSize = new Size(560, 552);
            window.MinimumSize = new Size(450, 470);
            window.MaximizeBox = false;

            stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
                AutoScroll = true, WrapContents = false, Padding = new Padding(22, 14, 22, 16),
                BackColor = colors.Canvas };
            var header = new Panel { Height = 62, Margin = new Padding(0, 0, 0, 12) };
            var brand = L("PodLab", colors.Ink, 22, true);
            brand.Location = new Point(0, 0);
            var tagline = L("AirPods on Windows", colors.Muted, 9);
            tagline.Location = new Point(1, 37);
            header.Controls.AddRange([brand, tagline]);
            StyleButton(settingsButton, colors, false);
            settingsButton.Text = "Settings";
            settingsButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(settingsButton);
            void PlaceSettings() => settingsButton.Location = new Point(header.ClientSize.Width - settingsButton.Width, 12);
            header.SizeChanged += (_, _) => PlaceSettings();
            settingsButton.SizeChanged += (_, _) => PlaceSettings();
            PlaceSettings();

            batteryCard = new Card(colors) { Height = 231, Margin = new Padding(0, 0, 0, 12) };
            var hero = new Panel { Height = 99, Dock = DockStyle.Top, BackColor = Color.Transparent };
            var picture = new AirPodsMark(colors) { Location = new Point(14, 13), Size = new Size(76, 69) };
            nearbyLabel = L("AirPods battery", colors.Ink, 16, true);
            nearbyLabel.AutoSize = false;
            nearbyLabel.AutoEllipsis = true;
            nearbyLabel.Location = new Point(104, 17);
            nearbyLabel.Height = 34;
            nearbyLabel.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            batterySource = L("Check nearby AirPods on demand", colors.Muted, 9);
            batterySource.Location = new Point(105, 54);
            hero.Controls.AddRange([picture, nearbyLabel, batterySource]);
            hero.SizeChanged += (_, _) => nearbyLabel.Width = Math.Max(80, hero.ClientSize.Width - 120);

            batteryGrid = new TableLayoutPanel { RowCount = 1, ColumnCount = 3, Height = 65, Dock = DockStyle.Top,
                Padding = new Padding(12, 0, 12, 0), Margin = Padding.Empty, BackColor = Color.Transparent };
            foreach (int i in new[] { 0, 1, 2 }) batteryGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
            tiles = [new(colors, "Left"), new(colors, "Right"), new(colors, "Case")];
            for (var i = 0; i < tiles.Length; i++) batteryGrid.Controls.Add(tiles[i], i, 0);

            var actions = new Panel { Height = 60, Dock = DockStyle.Top, BackColor = Color.Transparent };
            picker = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 8,
                AccessibleName = "Nearby device results", Location = new Point(15, 21), Visible = false,
                ForeColor = colors.Ink, BackColor = colors.Raised, FlatStyle = FlatStyle.Flat };
            picker.SelectedIndexChanged += (_, _) => DrawReading();
            StyleButton(scan, colors, true);
            scan.MinimumSize = new Size(115, 34);
            scan.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            actions.Controls.AddRange([picker, scan]);
            void PlaceActions()
            {
                scan.Location = new Point(actions.ClientSize.Width - scan.Width - 15, 15);
                picker.Width = Math.Max(60, scan.Left - picker.Left - 12);
            }
            actions.SizeChanged += (_, _) => PlaceActions();
            scan.SizeChanged += (_, _) => PlaceActions();
            PlaceActions();
            batteryCard.Controls.AddRange([actions, batteryGrid, hero]);

            var noise = new Card(colors) { Height = 112, Margin = new Padding(0, 0, 0, 9) };
            var noiseLabel = L("Noise control", colors.Ink, 12, true);
            noiseLabel.Location = new Point(15, 12);
            noiseState = L("Off", colors.Muted, 9);
            noiseState.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            void PlaceNoiseState() => noiseState.Location = new Point(noise.ClientSize.Width - noiseState.Width - 15, 15);
            noise.SizeChanged += (_, _) => PlaceNoiseState();
            noiseState.SizeChanged += (_, _) => PlaceNoiseState();
            noiseOff = L("Choose a noise-control backend in Settings to enable it.", colors.Muted, 9);
            noiseOff.Location = new Point(15, 51);
            noiseOff.MaximumSize = new Size(300, 0);
            modeRow.Location = new Point(11, 48);
            modeRow.BackColor = colors.Surface;
            modeRow.WrapContents = true;
            modeRow.AutoSize = false;
            modeRow.Height = 58;
            modeRow.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            noise.SizeChanged += (_, _) => modeRow.Width = Math.Max(0, noise.ClientSize.Width - 22);
            foreach (Button button in modeRow.Controls.OfType<Button>()) StyleButton(button, colors, false);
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
            batteryCard.Visible = enabled;
            scan.Visible = enabled;
            picker.Visible = enabled && readings.Length > 1;
        }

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
            nearbyLabel.Text = selected?.Model ?? "AirPods battery";
            batterySource.Text = windows ? "Overall level reported by Windows" : selected is not null
                ? "Approximate level from nearby AirPods" : "Check nearby AirPods on demand";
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
                    check.BackColor = colors.Canvas;
                    check.Margin = new Padding(1, 3, 1, 5);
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

    private sealed class AirPodsMark(Palette colors) : Control
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width < 5 || Height < 5) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var state = g.Save();
            g.ScaleTransform(Width / 76f, Height / 69f);
            using var badge = Rounded(new RectangleF(0, 0, 76, 69), 16);
            using var tint = new SolidBrush(colors.AccentSoft);
            using var white = new SolidBrush(colors.Surface);
            using var stroke = new Pen(colors.Accent, 1.6f) { LineJoin = LineJoin.Round };
            g.FillPath(tint, badge);
            foreach (var left in new[] { true, false })
            {
                var budState = g.Save();
                if (!left) { g.TranslateTransform(76, 0); g.ScaleTransform(-1, 1); }
                using var pod = new GraphicsPath();
                pod.StartFigure();
                pod.AddBezier(32, 16, 39, 18, 39, 26, 35, 30);
                pod.AddLine(35, 30, 32, 32);
                pod.AddLine(32, 32, 30, 52);
                pod.AddBezier(30, 52, 29, 58, 21, 57, 21, 51);
                pod.AddLine(21, 51, 23, 35);
                pod.AddBezier(23, 35, 10, 33, 14, 20, 22, 17);
                pod.AddBezier(22, 17, 26, 15, 29, 15, 32, 16);
                pod.CloseFigure();
                g.FillPath(white, pod);
                g.DrawPath(stroke, pod);
                g.DrawLine(stroke, 21, 26, 26, 26);
                g.DrawLine(stroke, 24, 50, 27, 50);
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
            BackColor = colors.Raised;
            label = L(name, colors.Muted, 9);
            label.Location = new Point(10, 5);
            output = L("—", colors.Ink, 16, true);
            output.Location = new Point(8, 23);
            Controls.AddRange([label, output]);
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
            int width = Width - 20;
            if (width < 4 || Height < 7) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var track = Rounded(new RectangleF(10, Height - 9, width, 3), 1.5f);
            using var line = new SolidBrush(colors.Line);
            e.Graphics.FillPath(line, track);
            if (level is not > 0) return;
            using var bar = Rounded(new RectangleF(10, Height - 9, Math.Max(2, width * Math.Min(100, level.Value) / 100f), 3), 1.5f);
            using var fill = new SolidBrush(level <= 20 ? colors.Warning : colors.Accent);
            e.Graphics.FillPath(fill, bar);
        }
    }
}
