// RibbonFeed: a slim always-on-top news ribbon. It reads RSS and Atom feeds and runs their
// headlines from right to left, docked to the top or bottom of the screen or Free, wherever you drag it.
// Part of OpusGrade, a sibling of LaunchWick: same themes, same settings layout.
// Builds with the C# compiler that ships with Windows: run "Build RibbonFeed.bat".

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml.Linq;
using Microsoft.Win32;

namespace RibbonFeed
{
    static class Program
    {
        public const string Name = "RibbonFeed";

        // Set by a newer copy or the uninstaller to ask the running ribbon to close cleanly,
        // so it hands its reserved strip of the screen back to Windows
        public const string QuitSignal = "Local\\AntreasRibbonFeedQuit";

        [STAThread]
        static void Main()
        {
            string[] args = Environment.GetCommandLineArgs();
            Native.DpiAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Contains("--quit")) { Installer.CloseRunning(); return; }
            if (args.Contains("--uninstall")) { State u = State.Load(); Look.Load(u.Theme, u.TextSize); Installer.Uninstall(); return; }

            // Run from anywhere but its install folder, the exe installs or updates itself
            if (!Installer.IsInstalledCopy && !args.Contains("--portable"))
            {
                State s = State.Load();
                Look.Load(s.Theme, s.TextSize);
                UI.Tips = new ToolTip();
                InstallDialog d = new InstallDialog(Installer.IsInstalled);
                if (d.ShowDialog() != DialogResult.OK) return;
                try { Installer.Install(d.StartWithWindows); }
                catch (Exception e) { MessageBox.Show("RibbonFeed was not installed: " + e.Message, Name); return; }
                Process.Start(Installer.Exe);
                return;
            }

            bool created;
            using (Mutex mutex = new Mutex(true, "Local\\AntreasRibbonFeed", out created))
            {
                // A start right after an update waits for the old ribbon to close
                bool owned = created;
                if (!owned) { try { owned = mutex.WaitOne(5000); } catch (AbandonedMutexException) { owned = true; } }
                if (!owned) return;
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                try { Application.Run(new Ribbon()); }
                catch (Exception e) { MessageBox.Show("RibbonFeed stopped: " + e.Message, Name); }
                finally { try { mutex.ReleaseMutex(); } catch { } }
            }
        }
    }

    static class Native
    {
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern uint RegisterWindowMessage(string name);
        [DllImport("shell32.dll")] static extern uint SHAppBarMessage(uint message, ref AppBarData data);

        [StructLayout(LayoutKind.Sequential)]
        public struct Rect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct AppBarData
        {
            public int Size;
            public IntPtr Window;
            public uint CallbackMessage;
            public uint Edge;
            public Rect Bounds;
            public IntPtr Param;
        }

        const uint AbmNew = 0, AbmRemove = 1, AbmQueryPos = 2, AbmSetPos = 3;
        public const uint EdgeTop = 1, EdgeBottom = 3;
        public const int PosChanged = 1;
        public const int FullScreenApp = 2;

        public static void DpiAware() { try { SetProcessDPIAware(); } catch { } }

        public static void Drag(Form form) { try { ReleaseCapture(); SendMessage(form.Handle, 0xA1, 2, 0); } catch { } }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);

        // Windows 11 rounds the window and draws its thin border, as it does for LaunchWick; square when docked to an edge
        public static void Corners(IntPtr handle, bool round)
        {
            try { int corner = round ? 2 : 1; DwmSetWindowAttribute(handle, 33, ref corner, 4); } catch { }
        }

        static AppBarData Data(IntPtr window, uint callback)
        {
            AppBarData d = new AppBarData();
            d.Size = Marshal.SizeOf(typeof(AppBarData));
            d.Window = window;
            d.CallbackMessage = callback;
            return d;
        }

        public static void AppBarAdd(IntPtr window, uint callback)
        {
            AppBarData d = Data(window, callback);
            SHAppBarMessage(AbmNew, ref d);
        }

        public static void AppBarRemove(IntPtr window)
        {
            AppBarData d = Data(window, 0);
            SHAppBarMessage(AbmRemove, ref d);
        }

        // Asks Windows for a strip along the edge, then reserves it so maximised windows stop above or below it
        public static Rectangle AppBarPlace(IntPtr window, uint edge, Rectangle screen, int height)
        {
            AppBarData d = Data(window, 0);
            d.Edge = edge;
            d.Bounds.Left = screen.Left;
            d.Bounds.Right = screen.Right;
            d.Bounds.Top = edge == EdgeTop ? screen.Top : screen.Bottom - height;
            d.Bounds.Bottom = edge == EdgeTop ? screen.Top + height : screen.Bottom;
            SHAppBarMessage(AbmQueryPos, ref d);
            if (edge == EdgeTop) d.Bounds.Bottom = d.Bounds.Top + height;
            else d.Bounds.Top = d.Bounds.Bottom - height;
            SHAppBarMessage(AbmSetPos, ref d);
            return Rectangle.FromLTRB(d.Bounds.Left, d.Bounds.Top, d.Bounds.Right, d.Bounds.Bottom);
        }
    }

    // ---------- look ----------

    static class Look
    {
        // Base, raised, line, text, muted text, accent, warning, changes. The same themes as LaunchWick.
        public static readonly string[][] Themes =
        {
            new[] { "Default", "#0B0E14", "#141924", "#2C3340", "#E8E8F0", "#9AA1AD", "#53D2C7", "#FF8A80", "#E8B04B" },
            new[] { "Darcula (JetBrains)", "#2B2B2B", "#3C3F41", "#515658", "#A9B7C6", "#808080", "#CC7832", "#FF6B68", "#FFC66D" },
            new[] { "Dark Modern (VS Code)", "#181818", "#1F1F1F", "#3C3C3C", "#CCCCCC", "#9D9D9D", "#0078D4", "#F85149", "#CCA700" },
            new[] { "Dracula", "#282A36", "#44475A", "#6272A4", "#F8F8F2", "#A4ABCB", "#BD93F9", "#FF5555", "#FFB86C" },
            new[] { "Nord", "#2E3440", "#3B4252", "#4C566A", "#ECEFF4", "#A5ADBB", "#88C0D0", "#BF616A", "#EBCB8B" },
            new[] { "Catppuccin Mocha", "#1E1E2E", "#313244", "#45475A", "#CDD6F4", "#A6ADC8", "#94E2D5", "#F38BA8", "#F9E2AF" },
            new[] { "Solarized Light", "#FDF6E3", "#EEE8D5", "#93A1A1", "#586E75", "#839496", "#268BD2", "#DC322F", "#B58900" },
        };

        public static Color Paper, Paper2, Line, Ink, Muted, Accent, Danger, Amber;
        public static readonly Color CloseHover = Color.FromArgb(196, 43, 28);
        public static Font Body, Bold, Small, Icon, IconSmall, IconMark, Dot, Headline, Source;

        // Text sizes in points for the headlines; the ribbon grows with them
        public static readonly string[] SizeNames = { "Small", "Normal", "Large", "Larger", "Largest" };
        public static readonly float[] SizePoints = { 9f, 10f, 12f, 14f, 17f };
        public static float Scale = 1f;

        public static void Load(string theme, string size)
        {
            string[] t = Themes.FirstOrDefault(x => x[0] == theme) ?? Themes[0];
            Color[] c = t.Skip(1).Select(h => ColorTranslator.FromHtml(h)).ToArray();
            Paper = c[0]; Paper2 = c[1]; Line = c[2]; Ink = c[3]; Muted = c[4]; Accent = c[5]; Danger = c[6]; Amber = c[7];

            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;

            // Windows 11 icon font, with the Windows 10 one as fallback
            string iconFamily = "Segoe MDL2 Assets";
            using (InstalledFontCollection fonts = new InstalledFontCollection())
                if (fonts.Families.Any(f => f.Name == "Segoe Fluent Icons")) iconFamily = "Segoe Fluent Icons";

            Body = new Font("Segoe UI", 9f);
            Bold = new Font("Segoe UI Semibold", 9f);
            Small = new Font("Segoe UI Semibold", 8f);
            Icon = new Font(iconFamily, 9f);
            IconSmall = new Font(iconFamily, 7f);
            IconMark = new Font(iconFamily, 11f);
            Dot = new Font("Segoe UI", 8f);
            float points = SizePoints[Math.Max(0, Array.IndexOf(SizeNames, size))];
            Headline = new Font("Segoe UI", points, FontStyle.Italic);
            Source = new Font("Segoe UI Semibold", points * 0.85f);
        }

        public static int S(int px) { return (int)Math.Round(px * Scale); }

        // The height of a one-line text box, which dropdowns and text buttons match
        static int inputHeight;
        public static int InputHeight
        {
            get
            {
                if (inputHeight == 0)
                    using (TextBox t = new TextBox { Font = Body, BorderStyle = BorderStyle.FixedSingle }) inputHeight = Math.Max(t.PreferredHeight, new ComboBox { Font = Body }.PreferredHeight);
                return inputHeight;
            }
        }
        public static Padding P(int l, int t, int r, int b) { return new Padding(S(l), S(t), S(r), S(b)); }
    }

    static class Glyph
    {
        public const string Settings = "\uE713", Close = "\uE8BB", Left = "\uE76B", Right = "\uE76C";
    }

    // Menus in the theme colours
    // Menus in the theme colours
    class ThemedRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Look.Paper2); }
        // The strip for check marks and icons, in the menu colour instead of Windows white
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Look.Paper2)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (Pen p = new Pen(Look.Line)) e.Graphics.DrawRectangle(p, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            using (SolidBrush b = new SolidBrush(Look.Line)) e.Graphics.FillRectangle(b, 2, 0, e.Item.Width - 4, e.Item.Height);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (Pen p = new Pen(Look.Line)) e.Graphics.DrawLine(p, 4, y, e.Item.Width - 4, y);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Look.Ink : Look.Muted;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, "\uE73E", Look.IconSmall, e.ImageRectangle, Look.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Look.Muted;
            base.OnRenderArrow(e);
        }
    }

    static class UI
    {
        public static ToolTip Tips;

        public static Button IconButton(string glyph, string tip)
        {
            Button b = new Button();
            b.Text = glyph;
            b.Font = Look.Icon;
            b.ForeColor = Look.Muted;
            b.BackColor = Look.Paper;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Look.Paper;
            b.FlatAppearance.MouseOverBackColor = Look.Line;
            b.Size = new Size(Look.S(30), Look.S(26));
            b.Margin = Look.P(1, 0, 1, 0);
            b.Padding = Padding.Empty;
            b.Cursor = Cursors.Hand;
            b.TabStop = false;
            b.UseCompatibleTextRendering = false;
            if (tip != null) Tips.SetToolTip(b, tip);
            return b;
        }

        public static Button TextButton(string text, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.Font = Look.Body;
            b.ForeColor = primary ? Look.Paper : Look.Ink;
            b.BackColor = primary ? Look.Accent : Look.Paper2;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = primary ? Look.Accent : Look.Line;
            b.FlatAppearance.MouseOverBackColor = primary ? ControlPaint.Light(Look.Accent, 0.2f) : Look.Line;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            // As tall as the text boxes and dropdowns next to it
            b.MinimumSize = new Size(0, Look.InputHeight);
            b.MaximumSize = new Size(0, Look.InputHeight);
            b.Padding = Look.P(12, 0, 12, 0);
            b.Margin = Look.P(0, 0, 6, 0);
            b.Cursor = Cursors.Hand;
            return b;
        }

        public static Label Text(string text, Font font, Color color)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = font;
            l.ForeColor = color;
            l.AutoSize = true;
            return l;
        }

        public static FlowLayoutPanel Strip(FlowDirection direction)
        {
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.FlowDirection = direction;
            f.WrapContents = false;
            f.AutoSize = true;
            f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            f.Margin = Padding.Empty;
            f.Padding = Padding.Empty;
            return f;
        }

        public static ContextMenuStrip Menu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Renderer = new ThemedRenderer();
            m.ShowImageMargin = false;
            m.Font = Look.Body;
            m.ForeColor = Look.Ink;
            m.BackColor = Look.Paper2;
            return m;
        }

        public static void Style(ComboBox c, int width)
        {
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.FlatStyle = FlatStyle.Flat;
            c.BackColor = Look.Paper2;
            c.ForeColor = Look.Ink;
            c.Width = Look.S(width);
            c.IntegralHeight = false;
        }

        public static void Say(IWin32Window owner, string text)
        {
            MessageBox.Show(owner, text, Program.Name);
        }
    }

    // ---------- brand ----------

    static class Brand
    {
        public const string Version = "0.2.2";
        public const string Author = "Antreas Kouloumis";
        public const string Site = "https://www.antreaskouloumis.com";

        // The AK logo, the same paths as the portfolio site
        public static readonly RectangleF MarkBox = new RectangleF(43.75f, 33.16f, 112.5f, 133.68f);
        public static readonly string[] MarkPaths =
        {
            "M58.75,162.82l-15,4.02s15-4.02,15.01-107.55l7.54,12.85c14.7,25.06,32.58,79.93-7.54,90.68Z",
            "M83.62,101.66s14.18,24.28,5.13,42.76l24.87-50.8-14.21-24.21-15.79,32.25Z",
            "M141.25,37.18c-52.5,14.07-35.18,43.04-27.63,56.44,27.63-56.44,42.63-60.46,42.63-60.46l-15,4.02Z",
            "M141.25 140.71 88.75 51.25 58.75 59.29 111.25 148.75 141.25 140.71Z",
        };

        // A small SVG path reader: M, L, H, V, C, S and Z, absolute and relative
        public static GraphicsPathEx Path(string d)
        {
            GraphicsPathEx path = new GraphicsPathEx();
            List<string> t = Regex.Matches(d, "[A-Za-z]|-?(?:\\d+\\.?\\d*|\\.\\d+)(?:[eE][-+]?\\d+)?").Cast<Match>().Select(m => m.Value).ToList();
            int i = 0;
            char cmd = 'M', last = ' ';
            PointF cur = PointF.Empty, start = PointF.Empty, ctrl = PointF.Empty;
            Func<float> num = () => float.Parse(t[i++], System.Globalization.CultureInfo.InvariantCulture);
            while (i < t.Count)
            {
                if (char.IsLetter(t[i][0]))
                {
                    cmd = t[i][0];
                    i++;
                    if (cmd == 'Z' || cmd == 'z') { path.Inner.CloseFigure(); cur = start; last = 'Z'; continue; }
                }
                bool rel = char.IsLower(cmd);
                Func<PointF> point = () => { float x = num(), y = num(); return rel ? new PointF(cur.X + x, cur.Y + y) : new PointF(x, y); };
                switch (char.ToUpper(cmd))
                {
                    case 'M':
                        cur = start = point();
                        path.Inner.StartFigure();
                        cmd = rel ? 'l' : 'L';
                        break;
                    case 'L': { PointF p = point(); path.Inner.AddLine(cur, p); cur = p; break; }
                    case 'H': { float x = num(); PointF p = new PointF(rel ? cur.X + x : x, cur.Y); path.Inner.AddLine(cur, p); cur = p; break; }
                    case 'V': { float y = num(); PointF p = new PointF(cur.X, rel ? cur.Y + y : y); path.Inner.AddLine(cur, p); cur = p; break; }
                    case 'C':
                    {
                        PointF c1 = point(), c2 = point(), p = point();
                        path.Inner.AddBezier(cur, c1, c2, p);
                        ctrl = c2; cur = p;
                        break;
                    }
                    case 'S':
                    {
                        PointF c1 = (last == 'C' || last == 'S') ? new PointF(2 * cur.X - ctrl.X, 2 * cur.Y - ctrl.Y) : cur;
                        PointF c2 = point(), p = point();
                        path.Inner.AddBezier(cur, c1, c2, p);
                        ctrl = c2; cur = p;
                        break;
                    }
                    default: i++; break;
                }
                last = char.ToUpper(cmd);
            }
            return path;
        }

        // Draws the AK logo filling the given rectangle, keeping its proportions
        public static void DrawMark(Graphics g, Rectangle r, Color color)
        {
            float scale = Math.Min(r.Width / MarkBox.Width, r.Height / MarkBox.Height);
            float ox = r.X + (r.Width - MarkBox.Width * scale) / 2, oy = r.Y + (r.Height - MarkBox.Height * scale) / 2;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(color))
            using (System.Drawing.Drawing2D.Matrix m = new System.Drawing.Drawing2D.Matrix())
            {
                m.Translate(ox, oy);
                m.Scale(scale, scale);
                m.Translate(-MarkBox.X, -MarkBox.Y);
                foreach (string d in MarkPaths)
                    using (GraphicsPathEx p = Path(d)) { p.Inner.Transform(m); g.FillPath(b, p.Inner); }
            }
        }

        // The app icon, built into the exe from assets/icon.png
        static Image appIcon;
        static bool appIconTried;
        public static Image AppIcon
        {
            get
            {
                if (!appIconTried)
                {
                    appIconTried = true;
                    try
                    {
                        using (Stream s = typeof(Brand).Assembly.GetManifestResourceStream("icon.png"))
                            if (s != null) using (Image i = Image.FromStream(s)) appIcon = new Bitmap(i);
                    }
                    catch { appIcon = null; }
                }
                return appIcon;
            }
        }

        static bool DrawAppIcon(Graphics g, float x0, float y0, float S)
        {
            Image i = AppIcon;
            if (i == null) return false;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(i, x0, y0, S, S);
            return true;
        }

        // The RibbonFeed icon, or the drawn ribbon when the icon is missing
        public static void DrawRibbon(Graphics g, Rectangle r, Color band, Color text)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float S = Math.Min(r.Width, r.Height), x0 = r.X + (r.Width - S) / 2, y0 = r.Y + (r.Height - S) / 2;
            if (DrawAppIcon(g, x0, y0, S)) return;
            Func<float, PointF> mid = t => new PointF(x0 + (0.16f + 0.68f * t) * S, y0 + (0.5f - 0.09f * (float)Math.Sin(2 * Math.PI * t)) * S);
            const int n = 48;
            // One shape in one colour, the same ribbon as the app icon
            PointF[] shape = new PointF[2 * (n + 1)];
            for (int i = 0; i <= n; i++)
            {
                PointF p = mid(i / (float)n);
                shape[i] = new PointF(p.X, p.Y - 0.13f * S);
                shape[2 * n + 1 - i] = new PointF(p.X, p.Y + 0.13f * S);
            }
            using (SolidBrush b = new SolidBrush(band)) g.FillPolygon(b, shape);
        }
    }

    // Keeps the GraphicsPath name free for the System.Drawing type
    class GraphicsPathEx : IDisposable
    {
        public readonly System.Drawing.Drawing2D.GraphicsPath Inner = new System.Drawing.Drawing2D.GraphicsPath(System.Drawing.Drawing2D.FillMode.Winding);
        public void Dispose() { Inner.Dispose(); }
    }

    // A control that paints the RibbonFeed mark or the AK logo in the theme colours
    class Emblem : Control
    {
        readonly bool ribbon;
        public Emblem(bool ribbon, int size)
        {
            this.ribbon = ribbon;
            // Opaque on purpose: a see-through control repaints the ribbon behind it, headlines included
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Look.Paper;
            Size = new Size(Look.S(size), Look.S(size));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Look.Paper);
            if (ribbon) Brand.DrawRibbon(e.Graphics, ClientRectangle, Look.Accent, Look.Ink);
            else Brand.DrawMark(e.Graphics, ClientRectangle, Look.Ink);
        }
    }

    class Dialog : Form
    {
        public FlowLayoutPanel Body;

        public Dialog(string title)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Look.Paper;
            ForeColor = Look.Ink;
            Font = Look.Body;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = Look.P(0, 0, 20, 20);
            // A dialog gets its own tooltips: sharing the panel's would tie them to this window, and they would stop working once it closes
            ToolTip outer = UI.Tips;
            UI.Tips = new ToolTip { ShowAlways = true, InitialDelay = 300, ReshowDelay = 100 };
            FormClosed += (s, e) => { ToolTip mine = UI.Tips; UI.Tips = outer; if (mine != outer) mine.Dispose(); };
            Body = UI.Strip(FlowDirection.TopDown);
            Body.Location = new Point(Look.S(20), Look.S(16));
            Controls.Add(Body);
        }

        public Label Heading(string text, bool first)
        {
            Label h = UI.Text(text, Look.Small, Look.Muted);
            h.Margin = Look.P(0, first ? 0 : 16, 0, 6);
            return h;
        }

        public FlowLayoutPanel Buttons(params Button[] buttons)
        {
            FlowLayoutPanel row = UI.Strip(FlowDirection.LeftToRight);
            row.Margin = Look.P(0, 18, 0, 0);
            row.Controls.AddRange(buttons);
            return row;
        }
    }

    // ---------- settings and feeds ----------

    class State
    {
        public List<Feed> Feeds = Feed.Standard();
        public string TextSize = "Normal";
        public string Dock = "Bottom";       // Top, Bottom or Free
        public string Fold = "Right";        // the side the ribbon folds to: Left or Right
        public bool Folded;
        public bool ReserveSpace = true;     // Top and Bottom only: maximised windows stop at the ribbon
        public int Left = 100, Top = 100, Width = 720;
        public int Speed = 70;               // pixels per second
        public int RefreshMinutes = 10;
        public int PerFeed = 8;
        public string Theme = "Default";

        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RibbonFeed");
        static readonly string file = Path.Combine(Dir, "state.json");

        public static State Load()
        {
            State s = new State();
            if (!File.Exists(file)) return s;
            try
            {
                Dictionary<string, object> d = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(file)) as Dictionary<string, object>;
                if (d == null) return s;
                object v;
                if (d.TryGetValue("feeds", out v) && v is object[]) s.Feeds = Feed.Merge((object[])v);
                if (d.TryGetValue("textSize", out v) && v is string) s.TextSize = (string)v;
                if (d.TryGetValue("dock", out v) && v is string) s.Dock = (string)v;
                if (d.TryGetValue("fold", out v) && v is string) s.Fold = (string)v == "Left" ? "Left" : "Right";
                if (d.TryGetValue("folded", out v) && v is bool) s.Folded = (bool)v;
                if (d.TryGetValue("reserveSpace", out v) && v is bool) s.ReserveSpace = (bool)v;
                if (d.TryGetValue("theme", out v) && v is string) s.Theme = (string)v == "Launchwick" ? "Default" : (string)v;
                s.Left = Int(d, "left", s.Left);
                s.Top = Int(d, "top", s.Top);
                s.Width = Int(d, "width", s.Width);
                s.Speed = Int(d, "speed", s.Speed);
                s.RefreshMinutes = Int(d, "refreshMinutes", s.RefreshMinutes);
                s.PerFeed = Int(d, "perFeed", s.PerFeed);
            }
            catch { }
            return s;
        }

        static int Int(Dictionary<string, object> d, string key, int fallback)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null ? Convert.ToInt32(v) : fallback;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["feeds"] = Feeds.Select(f => f.ToData()).ToList();
                d["textSize"] = TextSize;
                d["dock"] = Dock;
                d["fold"] = Fold;
                d["folded"] = Folded;
                d["reserveSpace"] = ReserveSpace;
                d["left"] = Left;
                d["top"] = Top;
                d["width"] = Width;
                d["speed"] = Speed;
                d["refreshMinutes"] = RefreshMinutes;
                d["perFeed"] = PerFeed;
                d["theme"] = Theme;
                File.WriteAllText(file, new JavaScriptSerializer().Serialize(d));
            }
            catch { }
        }
    }

    // A feed in the list. Standard feeds ship with the app and can be hidden but not removed.
    // Hidden feeds stay in the list, switched off, until you show them again.
    class Feed
    {
        public string Name, Url;
        public bool Shown = true, IsStandard;

        static Feed Make(string name, string url, bool standard)
        {
            Feed f = new Feed();
            f.Name = name;
            f.Url = url;
            f.IsStandard = standard;
            return f;
        }

        public static List<Feed> Standard()
        {
            return new List<Feed>
            {
                Make("General news", "https://feeds.bbci.co.uk/news/world/rss.xml", true),
                Make("Tech news", "https://arstechnica.com/feed/", true),
                Make("Crypto news", "https://www.coindesk.com/arc/outboundfeeds/rss/?outputType=xml", true),
                Make("Investment news", "https://www.cnbc.com/id/15839069/device/rss/rss.html", true),
            };
        }

        public static Feed Custom(string name, string url) { return Make(name, url, false); }

        // The standard feeds always come back, with their saved on or off; your own feeds follow
        public static List<Feed> Merge(object[] saved)
        {
            List<Feed> list = Standard();
            foreach (object o in saved)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                string url = d != null ? Convert.ToString(d.ContainsKey("url") ? d["url"] : "") : Convert.ToString(o);
                if (string.IsNullOrWhiteSpace(url)) continue;
                bool shown = d == null || !d.ContainsKey("shown") || !(d["shown"] is bool) || (bool)d["shown"];
                Feed match = list.FirstOrDefault(f => string.Equals(f.Url, url, StringComparison.OrdinalIgnoreCase));
                if (match != null) { match.Shown = shown; continue; }
                string name = d != null && d.ContainsKey("name") ? Convert.ToString(d["name"]) : "";
                Feed custom = Custom(string.IsNullOrWhiteSpace(name) ? HostOf(url) : name, url);
                custom.Shown = shown;
                list.Add(custom);
            }
            return list;
        }

        public Dictionary<string, object> ToData()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["name"] = Name;
            d["url"] = Url;
            d["shown"] = Shown;
            return d;
        }

        public static string HostOf(string url)
        {
            Uri u;
            return Uri.TryCreate(url, UriKind.Absolute, out u) ? u.Host.Replace("www.", "") : url;
        }
    }

    static class Startup
    {
        const string key = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

        public static bool IsOn
        {
            get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key)) return k != null && k.GetValue(Program.Name) != null; }
        }

        public static void Set(bool on) { Set(on, Application.ExecutablePath); }

        public static void Set(bool on, string exe)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key, true))
            {
                if (k == null) return;
                if (on) k.SetValue(Program.Name, "\"" + exe + "\"");
                else k.DeleteValue(Program.Name, false);
            }
        }
    }

    // ---------- install ----------

    static class Installer
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "RibbonFeed");
        public static string Exe { get { return Path.Combine(Dir, "RibbonFeed.exe"); } }
        const string uninstallKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\RibbonFeed";
        static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "RibbonFeed.lnk"); } }

        public static bool IsInstalledCopy
        {
            get { return string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase); }
        }

        public static bool IsInstalled { get { return File.Exists(Exe); } }

        // Copies this exe into the user's programs folder and registers it like any installed app
        public static void Install(bool startup)
        {
            CloseRunning();
            Directory.CreateDirectory(Dir);
            File.Copy(Application.ExecutablePath, Exe, true);

            MakeShortcut(Shortcut, Exe);
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(uninstallKey))
            {
                k.SetValue("DisplayName", "RibbonFeed");
                k.SetValue("DisplayVersion", Brand.Version);
                k.SetValue("Publisher", Brand.Author);
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Dir);
                k.SetValue("URLInfoAbout", Brand.Site);
                k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord);
            }
            Startup.Set(startup, Exe);
        }

        public static void Uninstall()
        {
            if (MessageBox.Show("Remove RibbonFeed from this PC?", Program.Name, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            bool settings = MessageBox.Show("Also delete RibbonFeed's settings (feeds, theme, position)?", Program.Name, MessageBoxButtons.YesNo) == DialogResult.Yes;
            CloseRunning();
            Startup.Set(false, Exe);
            try { File.Delete(Shortcut); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(uninstallKey, false); } catch { }
            if (settings) try { Directory.Delete(State.Dir, true); } catch { }
            // The exe cannot delete its own folder while it runs, so a short-lived console does it after
            Process.Start(new ProcessStartInfo("cmd.exe", "/c timeout /t 2 /nobreak >nul & rmdir /s /q \"" + Dir + "\"") { CreateNoWindow = true, UseShellExecute = false });
        }

        // Asks a running ribbon to close itself first, so its reserved screen strip is released; forces it only if it does not answer
        public static void CloseRunning()
        {
            try
            {
                EventWaitHandle quit;
                if (EventWaitHandle.TryOpenExisting(Program.QuitSignal, out quit)) using (quit) quit.Set();
            }
            catch { }
            foreach (Process p in Process.GetProcessesByName("RibbonFeed"))
            {
                if (p.Id == Process.GetCurrentProcess().Id) continue;
                try { if (!p.WaitForExit(3000)) { p.Kill(); p.WaitForExit(2000); } } catch { }
            }
        }

        static void MakeShortcut(string path, string target)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(shellType);
                object link = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { path });
                Type t = link.GetType();
                t.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { target });
                t.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { Path.GetDirectoryName(target) });
                t.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { "Stay in the loop without leaving your work" });
                t.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, link, null);
            }
            catch { }
        }
    }

    class InstallDialog : Dialog
    {
        CheckBox startup;
        public bool StartWithWindows { get { return startup.Checked; } }

        public InstallDialog(bool update) : base(update ? "Update RibbonFeed" : "Install RibbonFeed")
        {
            FlowLayoutPanel top = UI.Strip(FlowDirection.LeftToRight);
            Emblem ribbon = new Emblem(true, 40);
            ribbon.Margin = Look.P(0, 0, 12, 0);
            FlowLayoutPanel words = UI.Strip(FlowDirection.TopDown);
            Label name = UI.Text("RibbonFeed " + Brand.Version, new Font("Segoe UI Semibold", 13f), Look.Ink);
            Label line = UI.Text("Stay in the loop without leaving your work", Look.Body, Look.Muted);
            words.Controls.AddRange(new Control[] { name, line });
            top.Controls.AddRange(new Control[] { ribbon, words });
            Body.Controls.Add(top);

            startup = new CheckBox { Text = "Start with Windows", AutoSize = true, ForeColor = Look.Ink, Checked = update ? Startup.IsOn : true, Margin = Look.P(0, 16, 0, 0) };
            Body.Controls.Add(startup);
            Label where = UI.Text("Installs for you only, into " + Installer.Dir + ". No admin rights needed.", Look.Body, Look.Muted);
            where.Margin = Look.P(0, 12, 0, 0);
            Body.Controls.Add(where);

            Button install = UI.TextButton(update ? "Update" : "Install", true);
            install.DialogResult = DialogResult.OK;
            Button cancel = UI.TextButton("Cancel", false);
            cancel.DialogResult = DialogResult.Cancel;
            Body.Controls.Add(Buttons(install, cancel));
            AcceptButton = install;
            CancelButton = cancel;
        }
    }

    class Headline
    {
        public string Source, Title, Link;
        public DateTime Published;
        public int SourceWidth, TitleWidth;
    }

    static class Feeds
    {
        // Reads every feed, keeps the newest few of each, and deals them out in turn so no feed hides the others
        public static List<Headline> Fetch(IList<string> urls, int perFeed, out List<string> errors)
        {
            List<List<Headline>> lists = new List<List<Headline>>();
            List<string> failed = new List<string>();
            foreach (string url in urls)
            {
                try { lists.Add(Read(url).OrderByDescending(h => h.Published).Take(Math.Max(1, perFeed)).ToList()); }
                catch (Exception e) { failed.Add(url + ": " + e.Message); }
            }
            errors = failed;

            List<Headline> all = new List<Headline>();
            for (int i = 0; lists.Any(l => i < l.Count); i++)
                foreach (List<Headline> l in lists)
                    if (i < l.Count) all.Add(l[i]);
            return all;
        }

        static List<Headline> Read(string url)
        {
            string xml;
            using (WebClient web = new WebClient())
            {
                web.Encoding = Encoding.UTF8;
                web.Headers[HttpRequestHeader.UserAgent] = "RibbonFeed/" + Brand.Version;
                xml = web.DownloadString(url);
            }

            XElement root = XDocument.Parse(xml).Root;
            List<Headline> result = new List<Headline>();
            if (root == null) return result;

            if (root.Name.LocalName == "feed")
            {
                // Atom
                string source = Text(Child(root, "title"));
                foreach (XElement entry in Children(root, "entry"))
                {
                    XElement link = Children(entry, "link").FirstOrDefault(l => (string)l.Attribute("rel") == null || (string)l.Attribute("rel") == "alternate");
                    Add(result, source, Text(Child(entry, "title")), link == null ? null : (string)link.Attribute("href"),
                        Text(Child(entry, "published")) ?? Text(Child(entry, "updated")));
                }
            }
            else
            {
                // RSS 2.0, and RSS 1.0 where items sit next to the channel
                XElement channel = Child(root, "channel") ?? root;
                string source = Text(Child(channel, "title"));
                IEnumerable<XElement> items = Children(channel, "item").Concat(Children(root, "item")).Distinct();
                foreach (XElement item in items)
                    Add(result, source, Text(Child(item, "title")), Text(Child(item, "link")),
                        Text(Child(item, "pubDate")) ?? Text(Child(item, "date")));
            }
            return result;
        }

        static void Add(List<Headline> list, string source, string title, string link, string date)
        {
            if (string.IsNullOrWhiteSpace(title)) return;
            Headline h = new Headline();
            h.Source = Clean(source ?? "");
            h.Title = Clean(title);
            h.Link = link == null ? null : link.Trim();
            h.Published = ParseDate(date);
            list.Add(h);
        }

        static string Clean(string text)
        {
            return System.Text.RegularExpressions.Regex.Replace(WebUtility.HtmlDecode(text), "\\s+", " ").Trim();
        }

        static DateTime ParseDate(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return DateTime.MinValue;
            DateTimeOffset d;
            string t = text.Trim();
            if (DateTimeOffset.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out d)) return d.UtcDateTime;
            // RSS dates often end in a zone name such as "GMT" or "EST", which .NET does not read
            string noZone = System.Text.RegularExpressions.Regex.Replace(t, "\\s+[A-Z]{2,4}$", "");
            if (DateTimeOffset.TryParse(noZone, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out d)) return d.UtcDateTime;
            return DateTime.MinValue;
        }

        static XElement Child(XElement e, string name) { return e.Elements().FirstOrDefault(x => x.Name.LocalName == name); }
        static IEnumerable<XElement> Children(XElement e, string name) { return e.Elements().Where(x => x.Name.LocalName == name); }
        static string Text(XElement e) { return e == null ? null : e.Value; }
    }

    // ---------- the ribbon ----------

    class Ribbon : Form
    {
        State state;
        List<Headline> headlines = new List<Headline>();
        string message = "Loading headlines...";
        float offset;
        bool paused, hovering, appBar, refreshing, refreshAgain;
        readonly Stopwatch clock = Stopwatch.StartNew();
        double lastTick;
        readonly System.Windows.Forms.Timer frame = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer refresh = new System.Windows.Forms.Timer();
        bool fullScreen;
        readonly uint appBarMessage = Native.RegisterWindowMessage("RibbonFeedAppBar");
        Point pressAt;
        bool pressed;
        ContextMenuStrip menu;
        ToolStripMenuItem pauseItem, feedsItem;
        Emblem mark;
        Label title;
        FlowLayoutPanel tools;
        Button settingsButton, foldButton, closeButton;

        int Gap { get { return Look.S(36); } }
        // Folded, the tab keeps one size at every text size, shared with a collapsed LaunchWick
        int FoldedHeight { get { return Look.S(32); } }
        int RibbonHeight { get { return Math.Max(Look.S(32), TextRenderer.MeasureText("Ag", Look.Headline).Height + Look.S(10)); } }
        // Docked and unfolded, the ribbon has an edge line toward the screen; folded or Free, it is a rounded window
        bool EdgeLine { get { return !state.Folded && state.Dock != "Free"; } }
        int LineTop { get { return EdgeLine && state.Dock == "Bottom" ? 1 : 0; } }
        int Inner { get { return EdgeLine ? Height - 1 : Height; } }

        int LaneLeft { get { return mark == null ? Look.S(10) : mark.Right + Look.S(10); } }
        int LaneRight { get { return tools == null ? Width : tools.Left - Look.S(6); } }

        public Ribbon()
        {
            state = State.Load();
            Look.Load(state.Theme, state.TextSize);
            UI.Tips = new ToolTip { ShowAlways = true, InitialDelay = 300, ReshowDelay = 100 };

            Text = Program.Name;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            frame.Interval = 15;
            frame.Tick += delegate { Step(); };
            refresh.Tick += delegate { RefreshFeeds(); };
            BuildChrome();
            ListenForQuit();
        }

        // A newer copy, the uninstaller or "RibbonFeed.exe --quit" sets this signal; the ribbon then closes like it would from its X
        void ListenForQuit()
        {
            EventWaitHandle quit = new EventWaitHandle(false, EventResetMode.AutoReset, Program.QuitSignal);
            Thread waiter = new Thread(() =>
            {
                quit.WaitOne();
                try { BeginInvoke(new Action(Close)); } catch { }
            });
            waiter.IsBackground = true;
            waiter.Start();
        }

        // The mark on the left and the settings and close buttons on the right, in the theme colours
        void BuildChrome()
        {
            SuspendLayout();
            foreach (Control c in Controls.Cast<Control>().ToList()) { Controls.Remove(c); c.Dispose(); }
            BackColor = Look.Paper;
            Height = RibbonHeight;

            mark = new Emblem(true, 20);
            mark.Cursor = Cursors.SizeAll;
            mark.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) DragRibbon(); };
            UI.Tips.SetToolTip(mark, "Drag to move the ribbon");

            settingsButton = UI.IconButton(Glyph.Settings, "Settings");
            settingsButton.Visible = !state.Folded;
            settingsButton.Click += delegate { ShowSettings(); };
            foldButton = UI.IconButton(FoldGlyph, FoldTip);
            foldButton.Click += delegate { SetFolded(!state.Folded); };
            closeButton = UI.IconButton(Glyph.Close, "Close RibbonFeed");
            closeButton.FlatAppearance.MouseOverBackColor = Look.CloseHover;
            closeButton.Click += delegate { Close(); };
            tools = UI.Strip(FlowDirection.LeftToRight);
            tools.Controls.AddRange(new Control[] { settingsButton, foldButton, closeButton });

            // Folded, the tab reads like LaunchWick's collapsed header: mark, name, then the buttons
            title = UI.Text(Program.Name, Look.Bold, Look.Ink);
            title.Visible = state.Folded;
            title.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) DragRibbon(); };

            Controls.Add(mark);
            Controls.Add(title);
            Controls.Add(tools);

            menu = UI.Menu();
            menu.Items.Add("Refresh now", null, delegate { RefreshFeeds(); });
            pauseItem = new ToolStripMenuItem(paused ? "Resume" : "Pause", null, delegate { paused = !paused; pauseItem.Text = paused ? "Resume" : "Pause"; });
            menu.Items.Add(pauseItem);
            feedsItem = new ToolStripMenuItem("Feeds");
            feedsItem.DropDown.Renderer = new ThemedRenderer();
            ToolStripDropDownMenu feedsMenu = (ToolStripDropDownMenu)feedsItem.DropDown;
            feedsMenu.ShowImageMargin = false;
            feedsMenu.ShowCheckMargin = true;
            feedsMenu.BackColor = Look.Paper2;
            feedsMenu.ForeColor = Look.Ink;
            feedsMenu.Font = Look.Body;
            feedsItem.DropDownItems.Add("(none)");
            menu.Items.Add(feedsItem);
            menu.Opening += delegate { FillFeedsMenu(); };
            menu.Items.Add("Settings", null, delegate { ShowSettings(); });
            menu.Items.Add(state.Folded ? "Unfold" : "Fold", null, delegate { SetFolded(!state.Folded); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Close RibbonFeed", null, delegate { Close(); });
            ContextMenuStrip = menu;
            mark.ContextMenuStrip = menu;

            ResumeLayout();
            ArrangeChrome();
        }

        // The mark and the buttons grow with the ribbon, and stay clear of its edge line
        void ArrangeChrome()
        {
            if (mark == null) return;
            if (state.Folded)
            {
                // The same padding and button size as LaunchWick's panel: 16 on the left, 14 on the right, 30 by 26 buttons
                mark.Size = new Size(Look.S(20), Look.S(20));
                mark.Location = new Point(Look.S(16), (Height - mark.Height) / 2);
                title.Location = new Point(mark.Right + Look.S(3), (Height - title.PreferredHeight) / 2);
                foreach (Button b in new[] { settingsButton, foldButton, closeButton })
                {
                    b.Size = new Size(Look.S(30), Look.S(26));
                    b.Margin = Look.P(1, 0, 1, 0);
                }
                tools.BackColor = Look.Paper;
                tools.PerformLayout();
                tools.Location = new Point(Width - tools.PreferredSize.Width - Look.S(14), (Height - tools.PreferredSize.Height) / 2);
                Invalidate();
                return;
            }
            int top = LineTop, h = Inner;
            int side = Math.Max(Look.S(16), h - Look.S(10));
            mark.Size = new Size(side, side);
            mark.Location = new Point(Look.S(10), top + (h - side) / 2);
            // In a rounded window the buttons keep clear of the curved corners
            int inset = EdgeLine ? 0 : Look.S(4), bh = h - 2 * inset;
            foreach (Button b in new[] { settingsButton, foldButton, closeButton })
            {
                b.Size = new Size(Math.Max(Look.S(34), bh), bh);
                b.Margin = Padding.Empty;
            }
            tools.BackColor = Look.Paper;
            tools.PerformLayout();
            tools.Location = new Point(Width - tools.PreferredSize.Width - inset, top + inset);
            Invalidate();
        }

        // Folded, the ribbon keeps only its mark and buttons, as a small tab at the chosen side, like LaunchWick with its buttons hidden.
        // The arrow points the way the ribbon will go.
        string FoldGlyph { get { return state.Folded ? (state.Fold == "Left" ? Glyph.Right : Glyph.Left) : (state.Fold == "Left" ? Glyph.Left : Glyph.Right); } }
        string FoldTip { get { return state.Folded ? "Unfold" : "Fold"; } }

        void SetFolded(bool folded)
        {
            state.Folded = folded;
            state.Save();
            BuildChrome();
            Place();
        }

        // Folded, the tab is just as wide as its mark, name, unfold and close buttons, with LaunchWick's padding
        int FoldedWidth
        {
            get
            {
                int name = TextRenderer.MeasureText(Program.Name, Look.Bold).Width;
                return Look.S(16 + 20 + 3) + name + Look.S(8) + 2 * Look.S(32) + Look.S(14);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ArrangeChrome();
        }

        // A tool window stays out of Alt+Tab and the taskbar.
        protected override CreateParams CreateParams
        {
            // Clip children too, so headlines are never painted under the mark or the buttons
            get { CreateParams p = base.CreateParams; p.ExStyle |= 0x80; p.Style |= 0x02000000; return p; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Place();
            frame.Start();
            refresh.Interval = Math.Max(1, state.RefreshMinutes) * 60000;
            refresh.Start();
            RefreshFeeds();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            LeaveAppBar();
            state.Save();
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (appBar && m.Msg == (int)appBarMessage)
            {
                if ((int)m.WParam == Native.PosChanged) Place();
                // Windows tells app bars when a full-screen app opens or closes; the taskbar hides then,
                // so the folded tab rounds all four corners instead of sitting on an edge that is gone
                else if ((int)m.WParam == Native.FullScreenApp) { fullScreen = m.LParam != IntPtr.Zero; ShapeWindow(); }
            }
            base.WndProc(ref m);
        }

        // ---- position ----

        void Place()
        {
            PlaceWindow();
            ShapeWindow();
        }

        // Docked and folded, the tab sits on the strip's edge like a tab on the taskbar:
        // rounded on the side away from the screen edge, square against it. Free, Windows rounds all four corners.
        void ShapeWindow()
        {
            bool tab = state.Folded && state.Dock != "Free" && !fullScreen;
            Native.Corners(Handle, state.Dock == "Free" || (state.Folded && fullScreen));
            if (!tab) { Region = null; return; }
            int d = Look.S(16);
            System.Drawing.Drawing2D.GraphicsPath path = TabPath(Width, Height, d);
            Region = new Region(path);
            Invalidate();
        }

        System.Drawing.Drawing2D.GraphicsPath TabPath(int w, int h, int d)
        {
            System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath();
            if (state.Dock == "Bottom")
            {
                p.AddLine(0, h, 0, d / 2);
                p.AddArc(0, 0, d, d, 180, 90);
                p.AddArc(w - d, 0, d, d, 270, 90);
                p.AddLine(w, d / 2, w, h);
            }
            else
            {
                p.AddLine(w, 0, w, h - d / 2);
                p.AddArc(w - d, h - d, d, d, 0, 90);
                p.AddArc(0, h - d, d, d, 90, 90);
                p.AddLine(0, h - d / 2, 0, 0);
            }
            p.CloseFigure();
            return p;
        }

        void PlaceWindow()
        {
            Rectangle screen = Screen.FromPoint(new Point(state.Left + 10, state.Top + 10)).Bounds;
            Height = RibbonHeight;

            if (state.Folded)
            {
                int w = FoldedWidth, m = Look.S(16), h = FoldedHeight;
                if (state.Dock != "Free" && state.ReserveSpace)
                {
                    // Folded, the ribbon keeps its strip, so other windows and panels still stop above or below it;
                    // the tab sits in the strip with the same 16 pixel margin LaunchWick keeps from the screen corner
                    uint side = state.Dock == "Top" ? Native.EdgeTop : Native.EdgeBottom;
                    if (!appBar) { Native.AppBarAdd(Handle, appBarMessage); appBar = true; }
                    Rectangle strip = Native.AppBarPlace(Handle, side, screen, h);
                    Bounds = new Rectangle(state.Fold == "Left" ? strip.Left + m : strip.Right - w - m, strip.Top, w, strip.Height);
                }
                else
                {
                    LeaveAppBar();
                    Rectangle work = Screen.FromPoint(new Point(state.Left + 10, state.Top + 10)).WorkingArea;
                    int x = state.Dock == "Free" ? state.Left : state.Fold == "Left" ? work.Left + m : work.Right - w - m;
                    int y = state.Dock == "Top" ? work.Top : state.Dock == "Bottom" ? work.Bottom - h : state.Top;
                    Bounds = new Rectangle(x, y, w, h);
                }
                ArrangeChrome();
                return;
            }

            if (state.Dock == "Free")
            {
                LeaveAppBar();
                Bounds = new Rectangle(state.Left, state.Top, Math.Max(Look.S(320), state.Width), RibbonHeight);
                ArrangeChrome();
                return;
            }

            uint edge = state.Dock == "Top" ? Native.EdgeTop : Native.EdgeBottom;
            if (state.ReserveSpace)
            {
                if (!appBar) { Native.AppBarAdd(Handle, appBarMessage); appBar = true; }
                Bounds = Native.AppBarPlace(Handle, edge, screen, RibbonHeight);
            }
            else
            {
                LeaveAppBar();
                Rectangle area = Screen.FromPoint(new Point(state.Left + 10, state.Top + 10)).WorkingArea;
                Bounds = new Rectangle(area.Left, edge == Native.EdgeTop ? area.Top : area.Bottom - RibbonHeight, area.Width, RibbonHeight);
            }
            ArrangeChrome();
        }

        void LeaveAppBar()
        {
            if (!appBar) return;
            Native.AppBarRemove(Handle);
            appBar = false;
            fullScreen = false;
        }

        // ---- feeds ----

        // Ticking a feed here shows or hides it right away; it stays in the list either way
        void FillFeedsMenu()
        {
            feedsItem.DropDownItems.Clear();
            foreach (Feed f in state.Feeds)
            {
                Feed feed = f;
                ToolStripMenuItem item = new ToolStripMenuItem(feed.Name);
                item.Checked = feed.Shown;
                item.Click += delegate
                {
                    feed.Shown = !feed.Shown;
                    state.Save();
                    headlines = new List<Headline>();
                    message = "Loading headlines...";
                    RefreshFeeds();
                    Invalidate();
                };
                feedsItem.DropDownItems.Add(item);
            }
        }

        void RefreshFeeds()
        {
            if (refreshing) { refreshAgain = true; return; }
            refreshing = true;
            List<string> urls = state.Feeds.Where(f => f.Shown).Select(f => f.Url).ToList();
            int perFeed = state.PerFeed;
            Task.Factory.StartNew(() =>
            {
                List<string> errors;
                List<Headline> fresh = Feeds.Fetch(urls, perFeed, out errors);
                return Tuple.Create(fresh, errors);
            }).ContinueWith(t =>
            {
                refreshing = false;
                if (IsDisposed) return;
                if (refreshAgain) { refreshAgain = false; RefreshFeeds(); return; }
                List<Headline> fresh = t.Exception == null ? t.Result.Item1 : new List<Headline>();
                List<string> errors = t.Exception == null ? t.Result.Item2 : new List<string> { t.Exception.GetBaseException().Message };
                if (fresh.Count > 0)
                {
                    Measure(fresh);
                    headlines = fresh;
                    message = null;
                }
                else if (headlines.Count == 0)
                {
                    message = urls.Count == 0 ? "Every feed is hidden. Right-click and tick one under Feeds." : "No headlines. " + (errors.Count > 0 ? errors[0] : "The feeds are empty.");
                }
                Invalidate();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void Measure(List<Headline> list)
        {
            foreach (Headline h in list)
            {
                h.SourceWidth = h.Source.Length == 0 ? 0 : TextRenderer.MeasureText(h.Source, Look.Source, Size.Empty, TextFormatFlags.NoPadding).Width + Look.S(8);
                h.TitleWidth = TextRenderer.MeasureText(h.Title, Look.Headline, Size.Empty, TextFormatFlags.NoPadding).Width;
            }
        }

        int ItemWidth(Headline h) { return h.SourceWidth + h.TitleWidth + Gap; }

        // ---- motion ----

        void Step()
        {
            double now = clock.Elapsed.TotalSeconds;
            double dt = Math.Min(0.1, now - lastTick);
            lastTick = now;
            if (paused || hovering || state.Folded || headlines.Count == 0) return;

            int total = headlines.Sum(h => ItemWidth(h));
            offset -= (float)(state.Speed * dt);
            if (total > 0 && offset <= -total) offset += total;
            Invalidate(new Rectangle(LaneLeft, 0, Math.Max(0, LaneRight - LaneLeft), Height));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Look.Paper);
            if (EdgeLine)
                using (Pen line = new Pen(Look.Line))
                {
                    int y = state.Dock == "Bottom" ? 0 : Height - 1;
                    g.DrawLine(line, 0, y, Width, y);
                }

            if (state.Folded)
            {
                // The tab draws its own thin border, since its shape is its own
                if (state.Dock != "Free" && !fullScreen)
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using (System.Drawing.Drawing2D.GraphicsPath edge = TabPath(Width - 1, Height - 1, Look.S(16)))
                    using (Pen pen = new Pen(Look.Line))
                        g.DrawPath(pen, edge);
                }
                return;
            }
            Rectangle lane = new Rectangle(LaneLeft, 0, Math.Max(0, LaneRight - LaneLeft), Height);
            g.IntersectClip(lane);
            if (message != null)
            {
                TextRenderer.DrawText(g, message, Look.Body, lane, Look.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);
            }
            else
            {
                int total = headlines.Sum(h => ItemWidth(h));
                float x = lane.Left + Width + offset;
                // Start one full loop back so the ribbon is never empty while it wraps
                while (x > lane.Left) x -= total;
                int i = 0;
                while (x < lane.Right && total > 0)
                {
                    Headline h = headlines[i % headlines.Count];
                    int w = ItemWidth(h);
                    if (x + w > lane.Left) Draw(g, h, (int)x);
                    x += w;
                    i++;
                }
            }
            g.ResetClip();

            // The strips behind the mark and the buttons stay plain, whatever the lane drew
            int edgeTop = LineTop, inner = Inner;
            using (SolidBrush paper = new SolidBrush(Look.Paper))
            {
                g.FillRectangle(paper, 0, edgeTop, LaneLeft, inner);
                g.FillRectangle(paper, LaneRight, edgeTop, Width - LaneRight, inner);
            }
        }

        void Draw(Graphics g, Headline h, int x)
        {
            // TextRenderer ignores the clip unless told to keep it, which let headlines run under the mark and the buttons
            TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
            if (h.SourceWidth > 0)
                TextRenderer.DrawText(g, h.Source, Look.Source, new Rectangle(x, 0, h.SourceWidth, Height), Look.Accent, flags);
            TextRenderer.DrawText(g, h.Title, Look.Headline, new Rectangle(x + h.SourceWidth, 0, h.TitleWidth + Look.S(4), Height), Look.Ink, flags);
        }

        Headline HeadlineAt(int px)
        {
            if (message != null || headlines.Count == 0 || px < LaneLeft || px >= LaneRight) return null;
            int total = headlines.Sum(h => ItemWidth(h));
            float x = LaneLeft + Width + offset;
            while (x > LaneLeft) x -= total;
            for (int i = 0; x < LaneRight; i++)
            {
                Headline h = headlines[i % headlines.Count];
                int w = ItemWidth(h);
                if (px >= x && px < x + w - Gap) return h;
                x += w;
            }
            return null;
        }

        // ---- mouse: click opens, drag moves, hovering pauses ----

        protected override void OnMouseEnter(EventArgs e) { hovering = true; base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovering = false; Cursor = Cursors.Default; base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            pressed = true;
            pressAt = e.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (pressed && (Math.Abs(e.X - pressAt.X) > Look.S(5) || Math.Abs(e.Y - pressAt.Y) > Look.S(5)))
            {
                pressed = false;
                DragRibbon();
                return;
            }
            Headline h = HeadlineAt(e.X);
            Cursor = h != null && h.Link != null ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!pressed || e.Button != MouseButtons.Left) return;
            pressed = false;
            Headline h = HeadlineAt(e.X);
            if (h != null && h.Link != null && (h.Link.StartsWith("http://") || h.Link.StartsWith("https://")))
                try { Process.Start(h.Link); } catch { }
        }

        // Dropped near the top or bottom of the screen it docks there; anywhere else it is Free
        void DragRibbon()
        {
            LeaveAppBar();
            if (state.Dock != "Free" && !state.Folded) Width = Math.Max(Look.S(320), state.Width);
            Native.Drag(this);

            Rectangle area = Screen.FromControl(this).WorkingArea;
            int snap = Look.S(40);
            state.Left = Left;
            state.Top = Top;
            if (Top - area.Top < snap) state.Dock = "Top";
            else if (area.Bottom - Bottom < snap) state.Dock = "Bottom";
            else { state.Dock = "Free"; if (!state.Folded) state.Width = Width; }
            // A folded tab sits at the side of the screen it was dropped on
            if (state.Folded && state.Dock != "Free") state.Fold = Left + Width / 2 < area.Left + area.Width / 2 ? "Left" : "Right";
            state.Save();
            Place();
        }

        // ---- settings ----

        void ShowSettings()
        {
            string theme = state.Theme, size = state.TextSize;
            using (SettingsDialog d = new SettingsDialog(state))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
            }
            state.Save();
            if (theme != state.Theme || size != state.TextSize)
            {
                Look.Load(state.Theme, state.TextSize);
                BuildChrome();
            }
            headlines = new List<Headline>();
            message = "Loading headlines...";
            refresh.Interval = Math.Max(1, state.RefreshMinutes) * 60000;
            Place();
            RefreshFeeds();
            Invalidate();
        }
    }

    // ---------- settings ----------

    // Laid out like LaunchWick's settings: feeds on the left, the ribbon on the right, who made it at the bottom
    class SettingsDialog : Dialog
    {
        readonly State state;
        readonly List<Feed> feeds;
        readonly ListView list;
        readonly TextBox newName, newUrl;
        readonly Button remove;
        readonly ComboBox dock, theme, size;
        readonly NumericUpDown speed, minutes, perFeed;
        readonly CheckBox reserve, startup;

        public SettingsDialog(State s) : base(Program.Name + " settings")
        {
            state = s;
            // Edits go to a copy, so Cancel leaves the feeds as they were
            feeds = s.Feeds.Select(f => { Feed c = f.IsStandard ? Feed.Standard().First(x => x.Url == f.Url) : Feed.Custom(f.Name, f.Url); c.Shown = f.Shown; return c; }).ToList();

            TableLayoutPanel columns = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = Padding.Empty };
            FlowLayoutPanel leftCol = UI.Strip(FlowDirection.TopDown);
            FlowLayoutPanel rightCol = UI.Strip(FlowDirection.TopDown);
            leftCol.Margin = Look.P(0, 0, 28, 0);
            columns.Controls.Add(leftCol, 0, 0);
            columns.Controls.Add(rightCol, 1, 0);
            Body.Controls.Add(columns);

            // Left: the feeds. Ticked ones run on the ribbon, unticked ones wait in the list.
            leftCol.Controls.Add(Heading("Feeds", true));
            list = new ListView
            {
                View = View.Details, CheckBoxes = true, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable,
                BorderStyle = BorderStyle.FixedSingle, BackColor = Look.Paper2, ForeColor = Look.Ink, Size = new Size(Look.S(420), Look.S(170))
            };
            list.Columns.Add("Feed", Look.S(130));
            list.Columns.Add("Type", Look.S(70));
            list.Columns.Add("Address", Look.S(200));
            FillList();
            list.ItemChecked += (o, e) => { Feed f = e.Item.Tag as Feed; if (f != null) f.Shown = e.Item.Checked; };
            list.SelectedIndexChanged += delegate { UpdateRemove(); };
            leftCol.Controls.Add(list);

            Label hint = UI.Text("Untick a feed to hide it for now. Standard feeds can only be hidden; your own can be removed too.", Look.Body, Look.Muted);
            hint.MaximumSize = new Size(Look.S(420), 0);
            hint.Margin = Look.P(0, 6, 0, 0);
            leftCol.Controls.Add(hint);

            leftCol.Controls.Add(Heading("Add a feed", false));
            FlowLayoutPanel addRow = UI.Strip(FlowDirection.LeftToRight);
            newName = Input(120);
            newUrl = Input(200);
            UI.Tips.SetToolTip(newName, "A short name, such as Gaming news");
            UI.Tips.SetToolTip(newUrl, "The feed's full address, starting with https://");
            Button add = UI.TextButton("Add", false);
            add.Click += delegate { AddFeed(); };
            addRow.Controls.AddRange(new Control[] { newName, newUrl, add });
            leftCol.Controls.Add(addRow);
            remove = UI.TextButton("Remove selected feed", false);
            remove.Margin = Look.P(0, 8, 0, 0);
            remove.Click += delegate { RemoveFeed(); };
            leftCol.Controls.Add(remove);
            UpdateRemove();

            // Right: the ribbon itself
            rightCol.Controls.Add(Heading("Position", true));
            dock = Combo(Positions, PositionName(s));
            rightCol.Controls.Add(dock);
            reserve = Check("Keep other windows clear of it (Top and Bottom)", s.ReserveSpace);
            rightCol.Controls.Add(reserve);

            rightCol.Controls.Add(Heading("Text size", false));
            size = Combo(Look.SizeNames, s.TextSize);
            rightCol.Controls.Add(size);

            rightCol.Controls.Add(Heading("Theme", false));
            theme = Combo(Look.Themes.Select(t => t[0]).ToArray(), s.Theme);
            rightCol.Controls.Add(theme);

            rightCol.Controls.Add(Heading("Headlines", false));
            TableLayoutPanel numbers = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = Padding.Empty };
            speed = Number(20, 300, s.Speed);
            minutes = Number(1, 240, s.RefreshMinutes);
            perFeed = Number(1, 50, s.PerFeed);
            AddNumber(numbers, "Speed, pixels per second", speed);
            AddNumber(numbers, "Refresh every, minutes", minutes);
            AddNumber(numbers, "Headlines per feed", perFeed);
            rightCol.Controls.Add(numbers);

            rightCol.Controls.Add(Heading("Windows", false));
            startup = Check("Start with Windows", Startup.IsOn);
            rightCol.Controls.Add(startup);

            // Footer: who made it on the left, the buttons on the right
            Button save = UI.TextButton("Save", true);
            save.Click += delegate { Apply(); DialogResult = DialogResult.OK; };
            Button cancel = UI.TextButton("Cancel", false);
            cancel.DialogResult = DialogResult.Cancel;
            TableLayoutPanel footer = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Look.P(0, 22, 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            FlowLayoutPanel brand = UI.Strip(FlowDirection.LeftToRight);
            Emblem logo = new Emblem(false, 26);
            logo.Margin = Look.P(0, 0, 8, 0);
            FlowLayoutPanel credit = UI.Strip(FlowDirection.TopDown);
            Label made = UI.Text(Program.Name + " " + Brand.Version + " by " + Brand.Author, Look.Body, Look.Ink);
            LinkLabel site = new LinkLabel { Text = "antreaskouloumis.com", AutoSize = true, LinkColor = Look.Accent, ActiveLinkColor = Look.Accent, LinkBehavior = LinkBehavior.HoverUnderline, Margin = Padding.Empty };
            site.LinkClicked += (o, e) => Process.Start(Brand.Site);
            credit.Controls.AddRange(new Control[] { made, site });
            brand.Controls.AddRange(new Control[] { logo, credit });
            FlowLayoutPanel actions = UI.Strip(FlowDirection.LeftToRight);
            actions.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            actions.Controls.AddRange(new Control[] { save, cancel });
            footer.Controls.Add(brand, 0, 0);
            footer.Controls.Add(actions, 1, 0);
            Body.Controls.Add(footer);
            CancelButton = cancel;
        }

        // Where the ribbon sits, and the side its arrow folds it to
        static readonly string[] Positions = { "Top, folds to the left", "Top, folds to the right", "Bottom, folds to the left", "Bottom, folds to the right", "Free, folds in place" };

        static string PositionName(State s)
        {
            if (s.Dock == "Free") return Positions[4];
            return s.Dock + ", folds to the " + s.Fold.ToLowerInvariant();
        }

        void FillList()
        {
            list.Items.Clear();
            foreach (Feed f in feeds)
            {
                ListViewItem item = new ListViewItem(new[] { f.Name, f.IsStandard ? "Standard" : "Mine", f.Url });
                item.Tag = f;
                item.Checked = f.Shown;
                list.Items.Add(item);
            }
        }

        void UpdateRemove()
        {
            Feed f = list.SelectedItems.Count == 1 ? list.SelectedItems[0].Tag as Feed : null;
            remove.Enabled = f != null && !f.IsStandard;
        }

        void AddFeed()
        {
            string url = newUrl.Text.Trim();
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https"))
            {
                UI.Say(this, "Enter the feed's full address, starting with https://");
                return;
            }
            if (feeds.Any(f => string.Equals(f.Url, url, StringComparison.OrdinalIgnoreCase)))
            {
                UI.Say(this, "That feed is already in the list.");
                return;
            }
            string name = newName.Text.Trim();
            feeds.Add(Feed.Custom(name.Length > 0 ? name : Feed.HostOf(url), url));
            newName.Text = "";
            newUrl.Text = "";
            FillList();
        }

        void RemoveFeed()
        {
            Feed f = list.SelectedItems.Count == 1 ? list.SelectedItems[0].Tag as Feed : null;
            if (f == null || f.IsStandard) return;
            feeds.Remove(f);
            FillList();
            UpdateRemove();
        }

        void Apply()
        {
            state.Feeds = feeds;
            string position = (string)dock.SelectedItem;
            state.Dock = position.StartsWith("Top") ? "Top" : position.StartsWith("Bottom") ? "Bottom" : "Free";
            state.Fold = position.EndsWith("left") ? "Left" : "Right";
            state.TextSize = (string)size.SelectedItem;
            state.Theme = (string)theme.SelectedItem;
            state.Speed = (int)speed.Value;
            state.RefreshMinutes = (int)minutes.Value;
            state.PerFeed = (int)perFeed.Value;
            state.ReserveSpace = reserve.Checked;
            try { Startup.Set(startup.Checked); } catch { }
        }

        static TextBox Input(int width)
        {
            TextBox t = new TextBox { BorderStyle = BorderStyle.FixedSingle, BackColor = Look.Paper2, ForeColor = Look.Ink, Width = Look.S(width) };
            t.Margin = Look.P(0, 0, 6, 0);
            return t;
        }

        static ComboBox Combo(string[] items, string selected)
        {
            ComboBox c = new ComboBox();
            UI.Style(c, 200);
            c.Items.AddRange(items);
            c.SelectedItem = items.Contains(selected) ? selected : items[0];
            return c;
        }

        static NumericUpDown Number(int min, int max, int value)
        {
            NumericUpDown n = new NumericUpDown { Minimum = min, Maximum = max, BorderStyle = BorderStyle.FixedSingle, BackColor = Look.Paper2, ForeColor = Look.Ink, Width = Look.S(70) };
            n.Value = Math.Max(min, Math.Min(max, value));
            n.Margin = Look.P(0, 2, 0, 2);
            return n;
        }

        static void AddNumber(TableLayoutPanel table, string label, NumericUpDown field)
        {
            Label l = UI.Text(label, Look.Body, Look.Ink);
            l.Margin = Look.P(0, 5, 12, 0);
            table.Controls.Add(l);
            table.Controls.Add(field);
        }

        static CheckBox Check(string text, bool on)
        {
            return new CheckBox { Text = text, Checked = on, AutoSize = true, ForeColor = Look.Ink, Margin = Look.P(0, 6, 0, 0) };
        }
    }
}
