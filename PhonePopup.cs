using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PcDoctor
{
    internal sealed class PhonePopup : Form
    {
        private static readonly Color Frame = Color.FromArgb(77, 68, 73);
        private static readonly Color Bezel = Color.FromArgb(10, 8, 11);
        private static readonly Color Glass = Color.FromArgb(18, 15, 19);
        private static readonly Color Message = Color.FromArgb(38, 30, 34);
        private static readonly Color Secondary = Color.FromArgb(219, 202, 197);
        private static readonly Color ClockInk = Color.FromArgb(255, 241, 230);
        private static readonly Color Copper = Color.FromArgb(243, 171, 124);
        private static readonly Color CardBorder = Color.FromArgb(100, 69, 64);
        private const int PhoneWidth = 406;
        private const int PhoneHeight = 716;
        private readonly Timer statusTimer = new Timer { Interval = 1000 };
        private readonly ToolTip statusTip = new ToolTip();
        private readonly Label time = Theme.Label("", 54, ClockInk, true);
        private readonly Label date = Theme.Label("", 12, Secondary, true);
        private readonly BatteryIndicator battery = new BatteryIndicator();
        private readonly TableLayoutPanel layout;
        private DateTime lastBatteryRead = DateTime.MinValue;
        private Size preferredSize;
        private bool compact;

        public PhonePopup(IList<Update> updates, bool example, Action inbox, Action settings)
        {
            Text = example ? "PC Doctor phone preview" : "PC Doctor update messages";
            AccessibleName = Text;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.Dpi;
            KeyPreview = true;
            ShowInTaskbar = false;
            TopMost = true;
            ClientSize = new Size(PhoneWidth, PhoneHeight);
            BackColor = Frame;
            Padding = new Padding(13, 11, 13, 11);
            DoubleBuffered = true;

            var glass = new PhoneGlass { Dock = DockStyle.Fill, BackColor = Glass };
            layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8,
                BackColor = Color.Transparent, Padding = new Padding(18, 6, 18, 7), Margin = new Padding(0) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 49));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 14));

            var status = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
                BackColor = Color.Transparent, Margin = new Padding(2, 0, 2, 0) };
            status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            status.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 63));
            status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            string machineName = DeviceName();
            var device = Theme.Label(machineName, 9, ClockInk, true);
            device.TextAlign = ContentAlignment.MiddleLeft;
            device.AutoEllipsis = true;
            device.AccessibleName = "Windows device name: " + machineName;
            statusTip.SetToolTip(device, machineName);
            status.Controls.Add(device, 0, 0);
            status.Controls.Add(new StatusCapsule { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(0) }, 1, 0);
            status.Controls.Add(battery, 2, 0);
            layout.Controls.Add(status, 0, 0);

            date.TextAlign = ContentAlignment.MiddleCenter;
            time.TextAlign = ContentAlignment.MiddleCenter;
            time.AccessibleName = "Current Windows time";
            layout.Controls.Add(date, 0, 1);
            layout.Controls.Add(time, 0, 2);

            var heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                BackColor = Color.Transparent, Padding = new Padding(2, 0, 2, 7), Margin = new Padding(0) };
            heading.RowStyles.Add(new RowStyle(SizeType.Percent, 61));
            heading.RowStyles.Add(new RowStyle(SizeType.Percent, 39));
            heading.Controls.Add(Theme.Label(example ? "Update preview" : "Update messages", 18, Theme.Ink, true), 0, 0);
            heading.Controls.Add(Theme.Label(example ? "Sample notifications" : updates.Count +
                (updates.Count == 1 ? " newly found update" : " newly found updates"), 10, Secondary), 0, 1);
            layout.Controls.Add(heading, 0, 4);

            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.Transparent,
                Margin = new Padding(0, 4, 0, 6), AccessibleName = "Update notifications" };
            var messages = Theme.Stack();
            messages.BackColor = Color.Transparent;
            foreach (Update update in updates)
                Theme.Add(messages, Notification(update), 0, 9);
            scroll.Controls.Add(messages);
            layout.Controls.Add(scroll, 0, 5);

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                Margin = new Padding(0), Padding = new Padding(0, 1, 0, 0), BackColor = Color.Transparent };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
            var open = Theme.Button(example ? "Open update inbox" : "Open Windows Update",
                delegate { Close(); if (example) inbox(); else settings(); }, true);
            open.Dock = DockStyle.Fill;
            open.MinimumSize = Size.Empty;
            open.Margin = new Padding(0, 0, 8, 5);
            open.BackColor = Copper;
            open.FlatAppearance.BorderColor = Copper;
            open.FlatAppearance.MouseOverBackColor = Color.FromArgb(255, 197, 155);
            footer.Controls.Add(open, 0, 0);
            var dismiss = Theme.Button("Dismiss", Close);
            dismiss.Dock = DockStyle.Fill;
            dismiss.MinimumSize = Size.Empty;
            dismiss.Margin = new Padding(0, 0, 0, 5);
            dismiss.BackColor = Message;
            dismiss.FlatAppearance.BorderColor = CardBorder;
            dismiss.FlatAppearance.MouseOverBackColor = CardBorder;
            footer.Controls.Add(dismiss, 1, 0);
            layout.Controls.Add(footer, 0, 6);
            layout.Controls.Add(new ScreenHandle { Dock = DockStyle.Fill, Margin = new Padding(0), BackColor = Color.Transparent }, 0, 7);
            glass.Controls.Add(layout);
            Controls.Add(glass);

            SetHandsetShape();
            SizeChanged += delegate { SetHandsetShape(); };
            SetShape(glass, CornerSize(glass.Width, 69));
            glass.SizeChanged += delegate { SetShape(glass, CornerSize(glass.Width, 69)); };
            UpdateStatus();
            statusTimer.Tick += delegate { UpdateStatus(); };
            Shown += delegate
            {
                UpdateStatus(true);
                statusTimer.Start();
            };
            KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode == Keys.Escape) { args.Handled = true; Close(); }
            };
        }

        internal void PlaceIn(Rectangle workArea)
        {
            const int inset = 18;
            if (preferredSize.IsEmpty) preferredSize = Size;
            int availableWidth = Math.Max(1, workArea.Width - inset * 2);
            int availableHeight = Math.Max(1, workArea.Height - inset * 2);
            compact = availableHeight < preferredSize.Height;
            float scale = preferredSize.Width / (float)PhoneWidth;
            layout.RowStyles[2].Height = (compact ? 62 : 88) * scale;
            layout.RowStyles[3].Height = (compact ? 7 : 31) * scale;
            layout.RowStyles[4].Height = (compact ? 51 : 58) * scale;
            Size = new Size(Math.Min(preferredSize.Width, availableWidth), Math.Min(preferredSize.Height, availableHeight));
            UpdateStatus();
            Location = new Point(workArea.Right - Width - inset, workArea.Bottom - Height - inset);
        }

        private Rectangle HandsetBody
        {
            get
            {
                int keys = Math.Max(3, Padding.Left / 3);
                return new Rectangle(keys, 0, Math.Max(1, ClientSize.Width - keys * 2), ClientSize.Height);
            }
        }

        private static int CornerSize(int width, int diameter)
        {
            return Math.Max(1, (int)Math.Round(width * diameter / (double)PhoneWidth));
        }

        private static Rectangle[] SideButtons(Rectangle body)
        {
            int depth = Math.Max(2, body.Left);
            return new[]
            {
                new Rectangle(body.Left - depth, body.Height * 18 / 100, depth + 3, body.Height * 4 / 100),
                new Rectangle(body.Left - depth, body.Height * 26 / 100, depth + 3, body.Height * 6 / 100),
                new Rectangle(body.Left - depth, body.Height * 34 / 100, depth + 3, body.Height * 6 / 100),
                new Rectangle(body.Right - 3, body.Height * 28 / 100, depth + 3, body.Height * 11 / 100)
            };
        }

        private void SetHandsetShape()
        {
            Rectangle body = HandsetBody;
            if (body.Width <= 1 || body.Height <= 1) return;
            using (var path = Rounded(body, CornerSize(body.Width, 90)))
            {
                var silhouette = new Region(path);
                foreach (Rectangle button in SideButtons(body))
                    using (var key = Rounded(button, 5))
                        silhouette.Union(key);
                Region prior = Region;
                Region = silhouette;
                if (prior != null) prior.Dispose();
            }
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            PaintHandset(e.Graphics);
        }

        private void PaintHandset(Graphics graphics)
        {
            Rectangle body = HandsetBody;
            if (body.Width < 24 || body.Height < 24) return;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            foreach (Rectangle button in SideButtons(body))
            {
                if (button.Width <= 0 || button.Height <= 0) continue;
                using (var key = Rounded(button, 5))
                using (var metal = new LinearGradientBrush(button, Color.FromArgb(164, 133, 118),
                    Color.FromArgb(54, 42, 45), 0f))
                    graphics.FillPath(metal, key);
            }

            int corner = CornerSize(body.Width, 90);
            int rim = Math.Max(3, Padding.Top / 2);
            Rectangle lip = Rectangle.Inflate(body, -1, -1);
            Rectangle bezel = Rectangle.Inflate(body, -rim, -rim);
            using (var outer = Rounded(body, corner))
            using (var shell = new LinearGradientBrush(body, Frame, Color.FromArgb(151, 116, 102), 0f))
            using (var lipPath = Rounded(lip, corner - 2))
            using (var polish = new LinearGradientBrush(lip, Color.FromArgb(191, 166, 163),
                Color.FromArgb(80, 60, 64), 65f))
            using (var highlight = new Pen(polish))
            using (var glassBed = Rounded(bezel, corner - rim * 2))
            using (var matte = new SolidBrush(Bezel))
            {
                shell.InterpolationColors = new ColorBlend
                {
                    Positions = new[] { 0f, .015f, .055f, .5f, .94f, .985f, 1f },
                    Colors = new[]
                    {
                        Color.FromArgb(83, 63, 69), Color.FromArgb(154, 119, 113), Frame,
                        Color.FromArgb(95, 72, 75), Color.FromArgb(68, 57, 68), Color.FromArgb(140, 112, 111),
                        Color.FromArgb(67, 54, 66)
                    }
                };
                graphics.FillPath(shell, outer);
                graphics.DrawPath(highlight, lipPath);
                graphics.FillPath(matte, glassBed);
            }
        }

        private static string DeviceName()
        {
            try
            {
                string name = Environment.MachineName.Trim();
                return name.Length == 0 ? "This PC" : name;
            }
            catch (InvalidOperationException) { return "This PC"; }
        }

        private void UpdateStatus(bool freshBattery = false)
        {
            DateTime now = DateTime.Now;
            string localTime = now.ToString("t", CultureInfo.CurrentCulture);
            if (time.Text != localTime)
                time.Text = localTime;
            string localDate = now.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
            if (date.Text != localDate)
                date.Text = localDate;

            float points = compact ? 39 : 54;
            int width = Math.Max(100, layout.ClientSize.Width - layout.Padding.Horizontal);
            while (points > 20)
            {
                Size text = TextRenderer.MeasureText(localTime, Theme.Font(points, true));
                if (text.Width <= width && text.Height <= layout.RowStyles[2].Height) break;
                points -= 2;
            }
            time.Font = Theme.Font(points, true);

            if (freshBattery || now < lastBatteryRead || now - lastBatteryRead >= TimeSpan.FromSeconds(5))
            {
                battery.SetReading(Diagnostics.ReadBatteryStatus());
                lastBatteryRead = now;
            }
        }

        private static TableLayoutPanel Notification(Update update)
        {
            var bubble = Theme.Stack();
            bubble.BackColor = Message;
            bubble.Padding = new Padding(13, 10, 13, 10);
            var sender = Theme.Label("Windows Update", 9, Copper, true);
            var title = Theme.Label(update.Title, 11, Theme.Ink, true);
            var detail = Theme.Label(update.Detail, 9, Secondary);
            title.AutoSize = true;
            detail.AutoSize = true;
            Action fit = delegate
            {
                int width = Math.Max(80, bubble.ClientSize.Width - bubble.Padding.Horizontal - 5);
                title.MaximumSize = new Size(width, 0);
                detail.MaximumSize = new Size(width, 0);
                SetShape(bubble, 25);
            };
            Theme.Add(bubble, sender, 20);
            Theme.Add(bubble, title, 0, 5);
            Theme.Add(bubble, detail);
            bubble.SizeChanged += delegate { fit(); };
            fit();
            return bubble;
        }

        private static GraphicsPath Rounded(Rectangle bounds, int diameter)
        {
            var path = new GraphicsPath();
            diameter = Math.Min(diameter, Math.Min(bounds.Width, bounds.Height));
            if (diameter < 2)
            {
                path.AddRectangle(bounds);
                return path;
            }
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void SetShape(Control control, int diameter)
        {
            if (control.Width <= 0 || control.Height <= 0) return;
            using (var path = Rounded(control.ClientRectangle, diameter))
            {
                Region previous = control.Region;
                control.Region = new Region(path);
                if (previous != null) previous.Dispose();
            }
        }

        private sealed class PhoneGlass : Panel
        {
            public PhoneGlass() { DoubleBuffered = true; ResizeRedraw = true; }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                Rectangle bounds = ClientRectangle;
                if (bounds.Width == 0 || bounds.Height == 0) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var screen = Rounded(bounds, CornerSize(bounds.Width, 69)))
                using (var background = new LinearGradientBrush(bounds, Color.FromArgb(48, 37, 41), Glass, 72f))
                using (var haze = new LinearGradientBrush(bounds, Color.Transparent, Color.FromArgb(123, 13, 10, 14), 90f))
                {
                    var handset = Parent as PhonePopup;
                    if (handset != null)
                    {
                        GraphicsState frameState = g.Save();
                        using (var opening = new Region(screen))
                            g.ExcludeClip(opening);
                        g.TranslateTransform(-Left, -Top);
                        handset.PaintHandset(g);
                        g.Restore(frameState);
                    }
                    g.FillPath(background, screen);
                    GraphicsState state = g.Save();
                    g.SetClip(screen, CombineMode.Intersect);
                    float w = bounds.Width, h = bounds.Height;
                    PaintOrbit(g, new RectangleF(-.64f * w, -.37f * h, 1.91f * w, .87f * h),
                        Color.FromArgb(86, 213, 104, 58), Color.FromArgb(32, 202, 137, 105));
                    PaintOrbit(g, new RectangleF(.24f * w, .26f * h, 1.53f * w, .83f * h),
                        Color.FromArgb(102, 194, 85, 42), Color.FromArgb(50, 240, 141, 84));
                    g.FillPath(haze, screen);
                    g.Restore(state);
                }
            }

            private static void PaintOrbit(Graphics g, RectangleF oval, Color edge, Color center)
            {
                using (var ellipse = new GraphicsPath())
                {
                    ellipse.AddEllipse(oval);
                    using (var tone = new PathGradientBrush(ellipse))
                    {
                        tone.CenterColor = center;
                        tone.SurroundColors = new[] { edge };
                        g.FillPath(tone, ellipse);
                    }
                    using (var halo = new Pen(Color.FromArgb(45, 249, 135, 74), 7f))
                        g.DrawPath(halo, ellipse);
                    using (var rim = new Pen(Color.FromArgb(180, 244, 150, 96), 1.7f))
                        g.DrawPath(rim, ellipse);
                }
            }
        }

        private sealed class StatusCapsule : Control
        {
            public StatusCapsule()
            {
                SetStyle(ControlStyles.SupportsTransparentBackColor, true);
                TabStop = false;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                int width = Math.Max(10, Width - 5);
                var bounds = new Rectangle((Width - width) / 2, (Height - 19) / 2, width, 19);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var capsule = Rounded(bounds, 19))
                using (var dark = new SolidBrush(Color.FromArgb(230, 13, 10, 15)))
                using (var outline = new Pen(Color.FromArgb(117, 113, 84, 77)))
                using (var light = new SolidBrush(Copper))
                using (var slit = new SolidBrush(Color.FromArgb(109, 81, 77)))
                {
                    e.Graphics.FillPath(dark, capsule);
                    e.Graphics.DrawPath(outline, capsule);
                    e.Graphics.FillRectangle(slit, bounds.Left + width / 2 - 11, bounds.Top + 9, 15, 2);
                    e.Graphics.FillEllipse(light, bounds.Left + width / 2 + 10, bounds.Top + 8, 4, 4);
                }
            }
        }

        private sealed class ScreenHandle : Control
        {
            public ScreenHandle() { SetStyle(ControlStyles.SupportsTransparentBackColor, true); }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Rounded(new Rectangle((Width - 72) / 2, (Height - 3) / 2, 72, 3), 3))
                using (var brush = new SolidBrush(Secondary))
                    e.Graphics.FillPath(brush, path);
            }
        }

        private sealed class BatteryIndicator : Control
        {
            private BatteryReading reading;

            public BatteryIndicator()
            {
                SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer, true);
                BackColor = Color.Transparent;
                Dock = DockStyle.Fill;
                Font = Theme.Font(9, true);
                Margin = new Padding(0);
                AccessibleRole = AccessibleRole.StaticText;
            }

            public void SetReading(BatteryReading status)
            {
                reading = status;
                AccessibleName = "PC battery: " + status.StatusText + (status.Charging ? " charging" : "");
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (reading == null) return;
                string text = reading.Percent.HasValue ? "PC  " + reading.StatusText :
                    reading.NoBattery ? "No PC battery" : "Unavailable";
                int iconWidth = reading.Percent.HasValue ? 34 : 0;
                Rectangle textBounds = new Rectangle(0, 0, Width - iconWidth, Height);
                TextRenderer.DrawText(e.Graphics, text, Font, textBounds, ClockInk,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                if (!reading.Percent.HasValue) return;
                int x = Width - 29, y = (Height - 13) / 2;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var outline = Rounded(new Rectangle(x, y, 24, 13), 7))
                using (var stroke = new Pen(Secondary, 1f))
                    e.Graphics.DrawPath(stroke, outline);
                using (var terminal = new SolidBrush(Secondary))
                    e.Graphics.FillRectangle(terminal, x + 26, y + 4, 2, 5);
                int level = (int)Math.Round(18 * reading.Percent.Value / 100d);
                if (level > 0)
                    using (var fill = Rounded(new Rectangle(x + 3, y + 3, level, 7), 3))
                    using (var brush = new SolidBrush(reading.Percent.Value <= 20 && !reading.Charging ? Copper : Theme.Mint))
                        e.Graphics.FillPath(brush, fill);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                statusTimer.Dispose();
                statusTip.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override bool ShowWithoutActivation { get { return true; } }
    }
}
