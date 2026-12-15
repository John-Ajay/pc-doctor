using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("PC Doctor")]
[assembly: System.Reflection.AssemblyProduct("PC Doctor")]
[assembly: System.Reflection.AssemblyVersion("0.4.0.0")]

namespace PcDoctor
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Dashboard());
        }
    }

    internal static class Theme
    {
        public static readonly Color Background = Color.FromArgb(13, 20, 30);
        public static readonly Color Sidebar = Color.FromArgb(16, 25, 38);
        public static readonly Color Surface = Color.FromArgb(25, 37, 53);
        public static readonly Color Border = Color.FromArgb(48, 66, 83);
        public static readonly Color Ink = Color.FromArgb(240, 247, 252);
        public static readonly Color Muted = Color.FromArgb(173, 192, 210);
        public static readonly Color Mint = Color.FromArgb(116, 235, 197);
        public static readonly Color Amber = Color.FromArgb(255, 213, 150);
        private static readonly Dictionary<string, Font> Fonts = new Dictionary<string, Font>();

        public static Font Font(float points, bool bold = false)
        {
            string key = points.ToString() + bold;
            Font font;
            if (!Fonts.TryGetValue(key, out font))
            {
                font = new Font("Segoe UI", points, bold ? FontStyle.Bold : FontStyle.Regular);
                Fonts.Add(key, font);
            }
            return font;
        }

        public static Label Label(string text, float size = 11, Color? color = null, bool bold = false)
        {
            return new Label { Text = text, Font = Font(size, bold), ForeColor = color ?? Ink, AutoEllipsis = false,
                UseMnemonic = false, BackColor = Color.Transparent, Dock = DockStyle.Fill, Margin = new Padding(0) };
        }

        public static Button Button(string text, Action action, bool primary = false)
        {
            var button = new Button { Text = text, Font = Font(10, true), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(94, 36), FlatStyle = FlatStyle.Flat, Padding = new Padding(9, 1, 9, 1),
                BackColor = primary ? Mint : Surface, ForeColor = primary ? Background : Ink,
                Margin = new Padding(0, 0, 9, 8), Cursor = Cursors.Hand, UseVisualStyleBackColor = false };
            button.FlatAppearance.BorderColor = primary ? Mint : Border;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(152, 250, 219) : Border;
            button.Click += delegate { action(); };
            return button;
        }

        public static Panel Scroll()
        {
            return new Panel { Dock = DockStyle.Fill, BackColor = Background, AutoScroll = true };
        }

        public static void Clear(Control control)
        {
            while (control.Controls.Count > 0) control.Controls[0].Dispose();
        }

        public static TableLayoutPanel Stack()
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, RowCount = 0,
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0), Padding = new Padding(0) };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return panel;
        }

        public static void Add(TableLayoutPanel stack, Control control, int height = 0, int margin = 0)
        {
            int row = stack.RowCount++;
            stack.RowStyles.Add(height == 0 ? new RowStyle(SizeType.AutoSize) : new RowStyle(SizeType.Absolute, height));
            control.Dock = DockStyle.Fill;
            control.Margin = new Padding(0, 0, 0, margin);
            stack.Controls.Add(control, 0, row);
        }
    }

    internal sealed class Dashboard : Form
    {
        private readonly Panel content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(28, 24, 28, 20) };
        private readonly Label sidebarStatus = Theme.Label("Background checks off", 9, Theme.Muted);
        private readonly Dictionary<string, Button> navigation = new Dictionary<string, Button>();
        private readonly Timer schedule = new Timer { Interval = 60 * 60 * 1000 };
        private readonly NotifyIcon tray;
        private readonly HashSet<string> seen = new HashSet<string>();
        private readonly List<KeyValuePair<string, string>> conversation = new List<KeyValuePair<string, string>>();
        private string page = "Overview";
        private Snapshot snapshot;
        private List<Update> updates;
        private Inspection inspection;
        private bool background, reading, checking, inspecting;
        private string scanStatus = "Ready to read this PC's hardware.";
        private string updateStatus = "No update check yet.";
        private string inspectorStatus = "Select a local installer before you run it.";
        private string lastQuestion = "";
        private PhonePopup popup;
        private readonly string settings = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "PC Doctor", "automatic-checks.txt");

        public Dashboard()
        {
            Text = "PC Doctor";
            BackColor = Theme.Background;
            ForeColor = Theme.Ink;
            Font = Theme.Font(10);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1030, 680);
            MinimumSize = new Size(800, 565);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = SystemIcons.Information;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(root);
            root.Controls.Add(BuildSidebar(), 0, 0);
            root.Controls.Add(content, 1, 0);

            var trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("Open PC Doctor", null, delegate { Restore(); });
            trayMenu.Items.Add("Exit", null, delegate { Close(); });
            tray = new NotifyIcon { Icon = Icon, Text = "PC Doctor", ContextMenuStrip = trayMenu };
            tray.DoubleClick += delegate { Restore(); };
            schedule.Tick += async delegate { if (background) await CheckUpdates(true); };
            Resize += delegate
            {
                if (background && WindowState == FormWindowState.Minimized) Hide();
            };
            Shown += async delegate
            {
                try { background = File.Exists(settings) && File.ReadAllText(settings).Trim() == "on"; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                ApplyBackground();
                Render();
                Task read = RefreshSpecs();
                if (background) await CheckUpdates(true);
                await read;
            };
            FormClosed += delegate
            {
                schedule.Dispose();
                tray.Dispose();
                trayMenu.Dispose();
                if (popup != null) popup.Close();
            };
            conversation.Add(new KeyValuePair<string, string>("PC Doctor",
                "Ask about your battery, hardware, storage, Windows updates, or an installer you checked."));
            Render();
        }

        private Panel BuildSidebar()
        {
            var panel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Sidebar, Padding = new Padding(15, 20, 15, 12), Margin = new Padding(0) };
            var stack = Theme.Stack();
            var brand = Theme.Label("PC Doctor", 17, Theme.Mint, true);
            brand.Padding = new Padding(7, 2, 0, 0);
            Theme.Add(stack, brand, 48);
            foreach (string name in new[] { "Overview", "Update inbox", "Ask PC Doctor", "Installer check" })
            {
                string selected = name;
                var button = Theme.Button(name, delegate { Navigate(selected); });
                button.TextAlign = ContentAlignment.MiddleLeft;
                navigation.Add(name, button);
                Theme.Add(stack, button, 45, 7);
            }
            sidebarStatus.Dock = DockStyle.Bottom;
            sidebarStatus.Height = 29;
            sidebarStatus.Padding = new Padding(7, 0, 0, 0);
            panel.Controls.Add(stack);
            panel.Controls.Add(sidebarStatus);
            return panel;
        }

        private void Restore()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void Navigate(string target)
        {
            page = target;
            Render();
        }

        private void Render()
        {
            content.SuspendLayout();
            try
            {
                Theme.Clear(content);
                foreach (var entry in navigation)
                {
                    bool active = entry.Key == page;
                    entry.Value.BackColor = active ? Theme.Border : Theme.Sidebar;
                    entry.Value.ForeColor = active ? Theme.Mint : Theme.Ink;
                    entry.Value.FlatAppearance.BorderColor = active ? Theme.Border : Theme.Sidebar;
                }
                if (page == "Ask PC Doctor") BuildChat();
                else
                {
                    var scroll = Theme.Scroll();
                    var stack = Theme.Stack();
                    scroll.Controls.Add(stack);
                    content.Controls.Add(scroll);
                    switch (page)
                    {
                        case "Overview": BuildOverview(stack); break;
                        case "Update inbox": BuildUpdates(stack); break;
                        case "Installer check": BuildInspector(stack); break;
                    }
                }
            }
            finally { content.ResumeLayout(true); }
        }

        private static void Heading(TableLayoutPanel stack, string title, string subtitle)
        {
            Theme.Add(stack, Theme.Label(title, 29, Theme.Ink, true), 56);
            Theme.Add(stack, Theme.Label(subtitle, 11, Theme.Muted), 36, 8);
        }

        private static FlowLayoutPanel Actions()
        {
            return new FlowLayoutPanel { WrapContents = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0), FlowDirection = FlowDirection.LeftToRight };
        }

        private static TableLayoutPanel Card(string title)
        {
            var panel = Theme.Stack();
            panel.BackColor = Theme.Surface;
            panel.Padding = new Padding(16, 13, 16, 13);
            Theme.Add(panel, Theme.Label(title, 12, Theme.Mint, true), 28);
            return panel;
        }

        private static void TextRow(TableLayoutPanel panel, string text, int minimum = 27, Color? color = null, bool bold = false)
        {
            var label = Theme.Label(text, 11, color, bold);
            label.AutoSize = true;
            label.MinimumSize = new Size(0, minimum);
            // The row width changes as the window resizes, so cap wrapped text to the actual column.
            panel.ClientSizeChanged += delegate
            {
                label.MaximumSize = new Size(Math.Max(160, panel.ClientSize.Width - panel.Padding.Horizontal - 5), 0);
            };
            label.MaximumSize = new Size(Math.Max(160, panel.ClientSize.Width - panel.Padding.Horizontal - 5), 0);
            Theme.Add(panel, label);
        }

        private static void Line(TableLayoutPanel panel, string name, string value)
        {
            TextRow(panel, name, 20, Theme.Muted, true);
            TextRow(panel, value, 30);
        }

        private void BuildOverview(TableLayoutPanel stack)
        {
            Heading(stack, "PC overview", "Hardware, battery and storage readings from Windows.");
            var actions = Actions();
            var refresh = Theme.Button(reading ? "Reading specs…" : "Refresh specs", async delegate { await RefreshSpecs(); }, true);
            refresh.Enabled = !reading;
            actions.Controls.Add(refresh);
            Theme.Add(stack, actions);
            TextRow(stack, scanStatus, 30, Theme.Muted);
            if (snapshot == null) return;

            var columns = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, Margin = new Padding(0) };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
            var hardware = Card("Hardware & Windows");
            Line(hardware, "Model", snapshot.Model);
            Line(hardware, "Windows", snapshot.Windows + " · " + snapshot.Architecture);
            Line(hardware, "Processor", snapshot.Processor);
            Line(hardware, "Graphics", snapshot.Graphics);
            Line(hardware, "Memory", snapshot.Memory);
            Line(hardware, "Motherboard", snapshot.Board);
            Line(hardware, "BIOS", snapshot.Bios);
            hardware.Margin = new Padding(0, 0, 12, 0);
            columns.Controls.Add(hardware, 0, 0);

            var right = Theme.Stack();
            var battery = Card("Battery health");
            TextRow(battery, snapshot.Battery, 29, Theme.Ink, true);
            TextRow(battery, snapshot.BatteryDetail);
            Line(battery, "Current charge", snapshot.Charge);
            Theme.Add(right, battery, 0, 12);
            var storage = Card("Storage");
            TextRow(storage, snapshot.Storage);
            Theme.Add(right, storage);
            columns.Controls.Add(right, 1, 0);
            Theme.Add(stack, columns);
        }

        private void BuildUpdates(TableLayoutPanel stack)
        {
            Heading(stack, "Update inbox", "Available updates reported by Windows Update.");
            var controls = Actions();
            var check = Theme.Button(checking ? "Checking…" : "Check now", async delegate { await CheckUpdates(); }, true);
            check.Enabled = !checking;
            controls.Controls.Add(check);
            controls.Controls.Add(Theme.Button("Preview popup", delegate
            {
                ShowPhone(new[]
                {
                    new Update { Title = "Windows security update", Detail = "May require a restart after installation" },
                    new Update { Title = "Microsoft Defender platform update", Detail = "No restart expected" }
                }, true);
            }));
            Theme.Add(stack, controls);
            var preference = Card("Automatic checks");
            var toggle = new CheckBox { Checked = background, Text = "Check for updates in the background",
                Font = Theme.Font(11, true), ForeColor = Theme.Ink, AutoSize = true };
            toggle.CheckedChanged += async delegate { await SetBackground(toggle.Checked); };
            Theme.Add(preference, toggle, 29);
            TextRow(preference, "When enabled, checks run on launch and hourly while PC Doctor is open. Minimize to keep it in the tray. Exit to stop.",
                38, Theme.Muted);
            Theme.Add(stack, preference, 0, 11);
            TextRow(stack, updateStatus, 30, Theme.Muted);
            if (updates == null || updates.Count == 0) return;
            foreach (Update update in updates)
            {
                var message = Card("Windows Update");
                TextRow(message, update.Title, 27, Theme.Ink, true);
                TextRow(message, update.Detail, 24, Theme.Muted);
                Theme.Add(stack, message, 0, 9);
            }
            var actions = Actions();
            actions.Controls.Add(Theme.Button("Open Windows Update", delegate { OpenSettings("ms-settings:windowsupdate"); }));
            Theme.Add(stack, actions);
        }

        private void BuildInspector(TableLayoutPanel stack)
        {
            Heading(stack, "Installer check", "Inspect a local EXE or MSI before opening it.");
            var actions = Actions();
            var choose = Theme.Button(inspecting ? "Inspecting…" : "Choose installer", async delegate { await PickInstaller(); }, true);
            choose.Enabled = !inspecting;
            actions.Controls.Add(choose);
            actions.Controls.Add(Theme.Button("Open Windows Security", delegate { OpenSettings("windowsdefender:"); }));
            Theme.Add(stack, actions);
            TextRow(stack, inspectorStatus, 32, Theme.Muted);
            var limits = Card("What this check can tell you");
            TextRow(limits, "Architecture is one part of compatibility. The publisher's Windows and hardware requirements still apply.");
            TextRow(limits, "A signature and Defender history can show warning signs. They cannot rule out a keylogger. Use your antivirus to scan the file before running it.",
                42, Theme.Amber);
            Theme.Add(stack, limits, 0, 11);
            if (inspection == null) return;
            var result = Card(inspection.Name);
            Line(result, "Architecture", inspection.Compatibility);
            Line(result, "Signature", inspection.Signature);
            Line(result, "Microsoft Defender history", inspection.Defender);
            Theme.Add(stack, result);
        }

        private void BuildChat()
        {
            var layout = new TableLayoutPanel { RowCount = 5, ColumnCount = 1, Dock = DockStyle.Fill, Margin = new Padding(0) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
            layout.Controls.Add(Theme.Label("Ask PC Doctor", 29, Theme.Ink, true), 0, 0);
            layout.Controls.Add(Theme.Label("Offline assistant · Uses this session's diagnostic readings", 11, Theme.Mint), 0, 1);
            var transcript = Theme.Scroll();
            transcript.AccessibleName = "Chat transcript";
            transcript.Margin = new Padding(0, 0, 0, 9);
            var messages = Theme.Stack();
            transcript.Controls.Add(messages);
            layout.Controls.Add(transcript, 0, 2);
            var composer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            composer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            composer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var input = new TextBox { Dock = DockStyle.Fill, Multiline = true, Height = 38, MaxLength = 500,
                BackColor = Theme.Surface, ForeColor = Theme.Ink, BorderStyle = BorderStyle.FixedSingle, Font = Theme.Font(11),
                AccessibleName = "Your question", Margin = new Padding(0, 0, 9, 8) };
            Action showConversation = delegate
            {
                messages.SuspendLayout();
                try
                {
                    Theme.Clear(messages);
                    messages.RowStyles.Clear();
                    messages.RowCount = 0;
                    foreach (var line in conversation)
                    {
                        var bubble = Card(line.Key);
                        if (line.Key == "You") bubble.BackColor = Theme.Sidebar;
                        TextRow(bubble, line.Value);
                        Theme.Add(messages, bubble, 0, 9);
                    }
                }
                finally { messages.ResumeLayout(true); }
                transcript.AutoScrollPosition = new Point(0, Math.Max(0, messages.Height - transcript.ClientSize.Height));
            };
            Action send = delegate
            {
                string question = input.Text.Trim();
                if (question.Length == 0) return;
                conversation.Add(new KeyValuePair<string, string>("You", question));
                conversation.Add(new KeyValuePair<string, string>("PC Doctor",
                    OfflineChat.Answer(question, snapshot, updates, inspection, lastQuestion)));
                lastQuestion = question;
                input.Clear();
                showConversation();
                input.Focus();
            };
            input.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; send(); }
            };
            composer.Controls.Add(input, 0, 0);
            composer.Controls.Add(Theme.Button("Send", send, true), 1, 0);
            layout.Controls.Add(composer, 0, 3);
            var prompts = Actions();
            foreach (string question in new[] { "Battery health?", "My PC specs?", "Updates available?" })
            {
                string prompt = question;
                prompts.Controls.Add(Theme.Button(prompt, delegate { input.Text = prompt; send(); }));
            }
            layout.Controls.Add(prompts, 0, 4);
            content.Controls.Add(layout);
            showConversation();
        }

        private async Task RefreshSpecs()
        {
            if (reading) return;
            reading = true;
            scanStatus = "Reading hardware and battery information…";
            if (page == "Overview") Render();
            try
            {
                snapshot = await Task.Run(() => Diagnostics.Read());
                scanStatus = "Last read " + snapshot.Captured.ToString("g");
            }
            catch (Exception ex) { scanStatus = "Could not refresh the readings. " + Describe(ex); }
            finally
            {
                reading = false;
                if (!IsDisposed && page == "Overview") Render();
            }
        }

        private async Task SetBackground(bool enabled)
        {
            background = enabled;
            ApplyBackground();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settings));
                File.WriteAllText(settings, enabled ? "on" : "off");
            }
            catch (IOException) { ReportUnsaved(); }
            catch (UnauthorizedAccessException) { ReportUnsaved(); }
            if (enabled) await CheckUpdates(true);
        }

        private void ReportUnsaved()
        {
            MessageBox.Show(this, "The setting changed for this session, but PC Doctor could not save it for next launch.",
                "PC Doctor", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ApplyBackground()
        {
            sidebarStatus.Text = background ? "Background checks on" : "Background checks off";
            tray.Visible = background;
            schedule.Enabled = background;
        }

        private async Task CheckUpdates(bool automatic = false)
        {
            if (checking) return;
            checking = true;
            updateStatus = "Searching through Windows Update…";
            if (page == "Update inbox") Render();
            try
            {
                var available = await Task.Run(() => Diagnostics.CheckUpdates());
                if (IsDisposed) return;
                updates = available;
                var fresh = updates.Where(item => seen.Add(item.Key)).ToArray();
                updateStatus = (updates.Count == 0 ? "Windows Update reported no available updates." :
                    updates.Count + (updates.Count == 1 ? " update available." : " updates available.")) +
                    " Checked " + DateTime.Now.ToString("g");
                if (fresh.Length > 0 && (!automatic || background)) ShowPhone(fresh, false);
            }
            catch (Exception ex)
            {
                updateStatus = "Update check failed. " + Describe(ex) +
                    (updates == null ? "" : " Showing the previous results.");
            }
            finally
            {
                checking = false;
                if (!IsDisposed && page == "Update inbox") Render();
            }
        }

        private async Task PickInstaller()
        {
            if (inspecting) return;
            string path;
            using (var picker = new OpenFileDialog { Filter = "Windows installers (*.exe;*.msi)|*.exe;*.msi",
                Title = "Choose an installer to inspect", CheckFileExists = true, RestoreDirectory = true,
                DereferenceLinks = false, AddExtension = false })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                path = picker.FileName;
            }
            inspecting = true;
            inspection = null;
            inspectorStatus = "Inspecting " + Path.GetFileName(path) + "…";
            Render();
            try
            {
                inspection = await Task.Run(() => Diagnostics.Inspect(path));
                inspectorStatus = "Inspection complete. The installer has not been run.";
            }
            catch (Exception ex) { inspectorStatus = "Could not inspect the installer. " + Describe(ex); }
            finally
            {
                inspecting = false;
                if (!IsDisposed && page == "Installer check") Render();
            }
        }

        private static string Describe(Exception ex)
        {
            return ex is COMException ? "Windows returned 0x" + ex.HResult.ToString("X8") + "." :
                ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException ?
                    ex.Message : "Windows could not provide the requested information.";
        }

        private void ShowPhone(IList<Update> fresh, bool example)
        {
            if (popup != null) popup.Close();
            popup = new PhonePopup(fresh, example, delegate { Restore(); Navigate("Update inbox"); },
                delegate { OpenSettings("ms-settings:windowsupdate"); });
            popup.FormClosed += delegate { popup = null; };
            Rectangle area = Screen.FromControl(this).WorkingArea;
            popup.Load += delegate { popup.PlaceIn(area); };
            popup.Show();
        }

        private void OpenSettings(string uri)
        {
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(this, "Windows could not open that settings page.", "PC Doctor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

}
