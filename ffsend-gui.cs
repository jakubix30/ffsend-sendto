using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class NativeMethods
{
    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    public static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    public static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

    public static void ApplyDarkTitleBar(IntPtr hwnd, bool dark)
    {
        try
        {
            int val = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref val, sizeof(int));
        }
        catch { }
    }

    public static bool IsSystemDarkMode()
    {
        try
        {
            object v = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",
                1);
            if (v != null && Convert.ToInt32(v) == 0) return true;
        }
        catch { }
        return false;
    }

    public static double ResolveDpiScale(int dpiScalePercent)
    {
        if (dpiScalePercent >= 50)
        {
            return dpiScalePercent / 100.0;
        }
        try
        {
            IntPtr hdc = GetDC(IntPtr.Zero);
            if (hdc != IntPtr.Zero)
            {
                int dpi = GetDeviceCaps(hdc, 90); // LOGPIXELSY
                ReleaseDC(IntPtr.Zero, hdc);
                if (dpi > 0) return dpi / 96.0;
            }
        }
        catch { }
        return 1.0;
    }
}

public class AppConfig
{
    public string FfsendPath = "ffsend.exe";
    public string ArchiveFormat = "zip"; // zip, tar, tar.gz, 7z
    public string CompressionLevel = "store"; // store, fast, normal, ultra
    public string SevenZipPath = "7z.exe";
    public int DownloadLimit = 10;
    public int ExpiryDays = 2;
    public bool CheckPing = true;
    public bool CheckUptime = true;
    public int MinUptimePercent = 80;
    public bool UseGitHubDiscovery = true;
    public int AutoCloseMs = 1500;
    public string Theme = "system"; // system, light, dark
    public int DpiScalePercent = 0; // 0 = auto
    public int FontSize = 9;
    public List<string> ManualInstances = new List<string>(DefaultInstances);

    public static readonly string[] DefaultInstances = new string[]
    {
        "https://send.turingpoint.de",
        "https://send.codespace.cz",
        "https://upload.nolog.cz",
        "https://send.hostnetwork.xyz",
        "https://drop.chapril.org",
        "https://send.vis.ee"
    };

    public int GetCompressionLevelInt()
    {
        if (CompressionLevel == "fast") return 1;
        if (CompressionLevel == "normal") return 5;
        if (CompressionLevel == "ultra") return 9;
        return 0;
    }

    public bool ShouldUseDarkMode()
    {
        if (Theme == "dark") return true;
        if (Theme == "light") return false;
        return NativeMethods.IsSystemDarkMode();
    }

    public static string GetConfigPath()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ffsend-sendto");
        return Path.Combine(dir, "config.ini");
    }

    public static AppConfig Load()
    {
        AppConfig cfg = new AppConfig();
        string path = GetConfigPath();
        if (!File.Exists(path)) return cfg;

        List<string> parsedInstances = new List<string>();
        try
        {
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            bool inInstances = false;
            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("#") || line.StartsWith(";")) continue;
                if (line.Equals("[instances]", StringComparison.OrdinalIgnoreCase))
                {
                    inInstances = true;
                    continue;
                }
                if (line.StartsWith("["))
                {
                    inInstances = false;
                    continue;
                }

                if (inInstances)
                {
                    parsedInstances.Add(line);
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string val = line.Substring(eq + 1).Trim();

                int intVal;
                if (key == "ffsendpath") cfg.FfsendPath = val;
                else if (key == "archiveformat") cfg.ArchiveFormat = val.ToLowerInvariant();
                else if (key == "compressionlevel") cfg.CompressionLevel = val.ToLowerInvariant();
                else if (key == "sevenzippath") cfg.SevenZipPath = val;
                else if (key == "downloadlimit" && int.TryParse(val, out intVal)) cfg.DownloadLimit = Math.Max(1, Math.Min(1000, intVal));
                else if (key == "expirydays" && int.TryParse(val, out intVal)) cfg.ExpiryDays = Math.Max(1, Math.Min(30, intVal));
                else if (key == "checkping") cfg.CheckPing = (val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase));
                else if (key == "checkuptime") cfg.CheckUptime = (val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase));
                else if (key == "minuptimepercent" && int.TryParse(val, out intVal)) cfg.MinUptimePercent = Math.Max(0, Math.Min(100, intVal));
                else if (key == "usegithubdiscovery") cfg.UseGitHubDiscovery = (val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase));
                else if (key == "autoclosems" && int.TryParse(val, out intVal)) cfg.AutoCloseMs = Math.Max(0, Math.Min(60000, intVal));
                else if (key == "theme") cfg.Theme = val.ToLowerInvariant();
                else if (key == "dpiscalepercent" && int.TryParse(val, out intVal)) cfg.DpiScalePercent = Math.Max(0, Math.Min(300, intVal));
                else if (key == "fontsize" && int.TryParse(val, out intVal)) cfg.FontSize = Math.Max(7, Math.Min(24, intVal));
            }
        }
        catch { }

        if (parsedInstances.Count > 0)
        {
            cfg.ManualInstances = parsedInstances;
        }
        return cfg;
    }

    public void Save()
    {
        try
        {
            string path = GetConfigPath();
            string dir = Path.GetDirectoryName(path);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("[settings]");
            sb.AppendLine("ffsendPath=" + FfsendPath);
            sb.AppendLine("archiveFormat=" + ArchiveFormat);
            sb.AppendLine("compressionLevel=" + CompressionLevel);
            sb.AppendLine("sevenZipPath=" + SevenZipPath);
            sb.AppendLine("downloadLimit=" + DownloadLimit);
            sb.AppendLine("expiryDays=" + ExpiryDays);
            sb.AppendLine("checkPing=" + (CheckPing ? "true" : "false"));
            sb.AppendLine("checkUptime=" + (CheckUptime ? "true" : "false"));
            sb.AppendLine("minUptimePercent=" + MinUptimePercent);
            sb.AppendLine("useGitHubDiscovery=" + (UseGitHubDiscovery ? "true" : "false"));
            sb.AppendLine("autoCloseMs=" + AutoCloseMs);
            sb.AppendLine("theme=" + Theme);
            sb.AppendLine("dpiScalePercent=" + DpiScalePercent);
            sb.AppendLine("fontSize=" + FontSize);
            sb.AppendLine();
            sb.AppendLine("[instances]");
            foreach (string u in ManualInstances)
            {
                string trimmed = u.Trim();
                if (!string.IsNullOrEmpty(trimmed)) sb.AppendLine(trimmed);
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
        catch { }
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            AppConfig cfg = AppConfig.Load();

            if (args == null || args.Length == 0 || (args.Length == 1 && (args[0] == "--settings" || args[0] == "-s")))
            {
                Application.Run(new SettingsForm(cfg));
            }
            else
            {
                Application.Run(new UploadForm(args, cfg));
            }
        }
        catch { }
        finally
        {
            Environment.Exit(0);
        }
    }
}

public class SendInstance
{
    public string Url;
    public string Host;
    public string Country;
    public string Slug;
    public double Uptime = 99.0;
    public long PingMs = 9999;
    public bool IsAlive;
    public int MaxDownloads = 10;
    public long MaxExpireSec = 172800;
    public long MaxFileSize = 2684354560L;
}

static class ToolFinder
{
    public static string FindInPath(string exeName)
    {
        if (string.IsNullOrEmpty(exeName)) return null;
        if (File.Exists(exeName)) return Path.GetFullPath(exeName);

        string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        string[] dirs = pathEnv.Split(';');
        foreach (string d in dirs)
        {
            string dir = d.Trim();
            if (string.IsNullOrEmpty(dir)) continue;
            try
            {
                string candidate = Path.Combine(dir, exeName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }

    public static string ResolveFfsend(AppConfig cfg)
    {
        string p = FindInPath(cfg.FfsendPath);
        if (p != null) return p;
        p = FindInPath("ffsend.exe");
        if (p != null) return p;
        if (File.Exists(@"C:\bin\ffsend.exe")) return @"C:\bin\ffsend.exe";
        return null;
    }

    public static string Resolve7z(AppConfig cfg)
    {
        string p = FindInPath(cfg.SevenZipPath);
        if (p != null) return p;
        p = FindInPath("7z.exe");
        if (p != null) return p;
        string[] common = new string[] { @"C:\Program Files\7-Zip\7z.exe", @"C:\Program Files (x86)\7-Zip\7z.exe" };
        foreach (string c in common)
        {
            if (File.Exists(c)) return c;
        }
        return null;
    }

    public static string ResolveTar()
    {
        string p = FindInPath("tar.exe");
        if (p != null) return p;
        if (File.Exists(@"C:\Windows\System32\tar.exe")) return @"C:\Windows\System32\tar.exe";
        return null;
    }
}

public class SettingsForm : Form
{
    private AppConfig cfg;
    private TextBox txtFfsend;
    private ComboBox cbFormat;
    private ComboBox cbCompression;
    private TextBox txt7z;
    private NumericUpDown numDl;
    private NumericUpDown numDays;
    private CheckBox chkPing;
    private CheckBox chkUptime;
    private CheckBox chkGitHub;
    private NumericUpDown numMinUptime;
    private NumericUpDown numAutoClose;
    private ComboBox cbTheme;
    private NumericUpDown numDpi;
    private NumericUpDown numFont;
    private TextBox txtInstances;

    public SettingsForm(AppConfig config)
    {
        cfg = config;
        BuildUi();
    }

    private void BuildUi()
    {
        bool dark = cfg.ShouldUseDarkMode();
        double sc = NativeMethods.ResolveDpiScale(cfg.DpiScalePercent);

        Color bg = dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(248, 249, 250);
        Color fg = dark ? Color.FromArgb(240, 240, 240) : Color.FromArgb(25, 25, 25);
        Color ctrlBg = dark ? Color.FromArgb(45, 45, 45) : Color.White;

        Func<int, int> S = px => (int)Math.Round(px * sc);

        this.Text = "Send (ffsend) — Ustawienia";
        this.FormBorderStyle = FormBorderStyle.FixedDialog;
        this.MaximizeBox = false;
        this.StartPosition = FormStartPosition.CenterScreen;
        this.ClientSize = new Size(S(460), S(560));
        this.Font = new Font("Segoe UI", (float)cfg.FontSize);
        this.BackColor = bg;
        this.ForeColor = fg;

        try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        NativeMethods.ApplyDarkTitleBar(this.Handle, dark);

        int y = S(14);
        Action<string, Control> addRow = (label, ctrl) =>
        {
            Label lbl = new Label();
            lbl.Text = label;
            lbl.Location = new Point(S(16), y + S(3));
            lbl.Size = new Size(S(190), S(22));
            lbl.ForeColor = fg;
            this.Controls.Add(lbl);

            ctrl.Location = new Point(S(210), y);
            ctrl.Size = new Size(S(230), S(24));
            if (ctrl is TextBox || ctrl is ComboBox || ctrl is NumericUpDown)
            {
                ctrl.BackColor = ctrlBg;
                ctrl.ForeColor = fg;
            }
            this.Controls.Add(ctrl);
            y += S(30);
        };

        txtFfsend = new TextBox { Text = cfg.FfsendPath };
        addRow("Ścieżka do ffsend.exe:", txtFfsend);

        cbFormat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        cbFormat.Items.AddRange(new object[] { "zip", "tar", "tar.gz", "7z" });
        cbFormat.SelectedItem = cfg.ArchiveFormat;
        if (cbFormat.SelectedIndex < 0) cbFormat.SelectedIndex = 0;
        addRow("Format archiwum:", cbFormat);

        cbCompression = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        cbCompression.Items.AddRange(new object[] { "store", "fast", "normal", "ultra" });
        cbCompression.SelectedItem = cfg.CompressionLevel;
        if (cbCompression.SelectedIndex < 0) cbCompression.SelectedIndex = 0;
        addRow("Poziom kompresji:", cbCompression);

        txt7z = new TextBox { Text = cfg.SevenZipPath };
        addRow("Ścieżka do 7z.exe:", txt7z);

        numDl = new NumericUpDown { Minimum = 1, Maximum = 1000, Value = cfg.DownloadLimit };
        addRow("Limit pobrań:", numDl);

        numDays = new NumericUpDown { Minimum = 1, Maximum = 30, Value = cfg.ExpiryDays };
        addRow("Ważność (dni):", numDays);

        numMinUptime = new NumericUpDown { Minimum = 0, Maximum = 100, Value = cfg.MinUptimePercent };
        addRow("Min. uptime (%):", numMinUptime);

        numAutoClose = new NumericUpDown { Minimum = 0, Maximum = 60000, Increment = 250, Value = cfg.AutoCloseMs };
        addRow("Auto-zamknięcie (ms):", numAutoClose);

        cbTheme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        cbTheme.Items.AddRange(new object[] { "system", "light", "dark" });
        cbTheme.SelectedItem = cfg.Theme;
        if (cbTheme.SelectedIndex < 0) cbTheme.SelectedIndex = 0;
        addRow("Motyw okna:", cbTheme);

        numDpi = new NumericUpDown { Minimum = 0, Maximum = 300, Increment = 25, Value = cfg.DpiScalePercent };
        addRow("Skala DPI % (0 = auto):", numDpi);

        numFont = new NumericUpDown { Minimum = 7, Maximum = 24, Value = cfg.FontSize };
        addRow("Rozmiar czcionki (pt):", numFont);

        chkPing = new CheckBox { Text = "Testuj ping serwerów (szybki early-exit)", Checked = cfg.CheckPing, Location = new Point(S(16), y), Size = new Size(S(424), S(22)), ForeColor = fg };
        this.Controls.Add(chkPing); y += S(24);

        chkUptime = new CheckBox { Text = "Sprawdzaj uptime na GitHub", Checked = cfg.CheckUptime, Location = new Point(S(16), y), Size = new Size(S(424), S(22)), ForeColor = fg };
        this.Controls.Add(chkUptime); y += S(24);

        chkGitHub = new CheckBox { Text = "Zapasowe wyszukiwanie instancji z GitHub", Checked = cfg.UseGitHubDiscovery, Location = new Point(S(16), y), Size = new Size(S(424), S(22)), ForeColor = fg };
        this.Controls.Add(chkGitHub); y += S(28);

        Label lblInst = new Label { Text = "Lista instancji (jedna na linię):", Location = new Point(S(16), y), Size = new Size(S(424), S(20)), ForeColor = fg };
        this.Controls.Add(lblInst); y += S(22);

        txtInstances = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Location = new Point(S(16), y),
            Size = new Size(S(424), S(88)),
            BackColor = ctrlBg,
            ForeColor = fg,
            Text = string.Join("\r\n", cfg.ManualInstances.ToArray())
        };
        this.Controls.Add(txtInstances); y += S(96);

        Button btnSave = new Button { Text = "Zapisz", Location = new Point(S(260), y), Size = new Size(S(85), S(30)), BackColor = ctrlBg, ForeColor = fg, FlatStyle = FlatStyle.Flat };
        btnSave.Click += (s, e) =>
        {
            cfg.FfsendPath = txtFfsend.Text.Trim();
            cfg.ArchiveFormat = cbFormat.SelectedItem.ToString();
            cfg.CompressionLevel = cbCompression.SelectedItem.ToString();
            cfg.SevenZipPath = txt7z.Text.Trim();
            cfg.DownloadLimit = (int)numDl.Value;
            cfg.ExpiryDays = (int)numDays.Value;
            cfg.MinUptimePercent = (int)numMinUptime.Value;
            cfg.AutoCloseMs = (int)numAutoClose.Value;
            cfg.Theme = cbTheme.SelectedItem.ToString();
            cfg.DpiScalePercent = (int)numDpi.Value;
            cfg.FontSize = (int)numFont.Value;
            cfg.CheckPing = chkPing.Checked;
            cfg.CheckUptime = chkUptime.Checked;
            cfg.UseGitHubDiscovery = chkGitHub.Checked;

            List<string> instList = new List<string>();
            foreach (string line in txtInstances.Lines)
            {
                string t = line.Trim();
                if (!string.IsNullOrEmpty(t) && !t.StartsWith("#")) instList.Add(t);
            }
            if (instList.Count == 0) instList.AddRange(AppConfig.DefaultInstances);
            cfg.ManualInstances = instList;

            cfg.Save();
            MessageBox.Show("Ustawienia zapisane.", "Send (ffsend)", MessageBoxButtons.OK, MessageBoxIcon.Information);
            this.Close();
        };
        this.Controls.Add(btnSave);

        Button btnClose = new Button { Text = "Anuluj", Location = new Point(S(355), y), Size = new Size(S(85), S(30)), BackColor = ctrlBg, ForeColor = fg, FlatStyle = FlatStyle.Flat };
        btnClose.Click += (s, e) => this.Close();
        this.Controls.Add(btnClose);
    }
}

public class UploadForm : Form
{
    private Label lblTitle;
    private Label lblStatus;
    private ProgressBar progressBar;
    private TextBox txtLink;
    private Button btnClose;
    private Button btnSettings;
    private PictureBox picIcon;
    private System.Windows.Forms.Timer autoCloseTimer;
    private Process uploadProcess;
    private string[] fileArgs;
    private AppConfig cfg;
    private string shareUrl = "";
    private volatile bool isCancelled = false;
    private bool isDark;

    public UploadForm(string[] args, AppConfig config)
    {
        fileArgs = args;
        cfg = config;
        isDark = cfg.ShouldUseDarkMode();
        InitializeComponents();
    }

    private void InitializeComponents()
    {
        double sc = NativeMethods.ResolveDpiScale(cfg.DpiScalePercent);
        Func<int, int> S = px => (int)Math.Round(px * sc);

        Color bg = isDark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(248, 249, 250);
        Color fg = isDark ? Color.FromArgb(242, 242, 242) : Color.FromArgb(25, 25, 25);
        Color muted = isDark ? Color.FromArgb(185, 185, 185) : Color.FromArgb(100, 100, 100);
        Color ctrlBg = isDark ? Color.FromArgb(45, 45, 45) : Color.White;

        this.Text = "Send (ffsend)";
        this.FormBorderStyle = FormBorderStyle.FixedDialog;
        this.MaximizeBox = false;
        this.MinimizeBox = false;
        this.StartPosition = FormStartPosition.CenterScreen;
        this.ClientSize = new Size(S(500), S(165));
        this.Font = new Font("Segoe UI", (float)cfg.FontSize);
        this.BackColor = bg;
        this.ForeColor = fg;

        NativeMethods.ApplyDarkTitleBar(this.Handle, isDark);

        picIcon = new PictureBox();
        picIcon.Location = new Point(S(16), S(16));
        picIcon.Size = new Size(S(36), S(36));
        picIcon.SizeMode = PictureBoxSizeMode.Zoom;

        try
        {
            Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            this.Icon = appIcon;
            picIcon.Image = appIcon.ToBitmap();
        }
        catch { }
        this.Controls.Add(picIcon);

        lblTitle = new Label();
        lblTitle.Location = new Point(S(62), S(14));
        lblTitle.Size = new Size(S(422), S(24));
        lblTitle.Font = new Font("Segoe UI", (float)(cfg.FontSize + 1.5), FontStyle.Bold);
        lblTitle.ForeColor = fg;
        lblTitle.AutoEllipsis = true;
        lblTitle.Text = GetInitialTitle();
        this.Controls.Add(lblTitle);

        lblStatus = new Label();
        lblStatus.Location = new Point(S(62), S(40));
        lblStatus.Size = new Size(S(422), S(22));
        lblStatus.ForeColor = muted;
        lblStatus.Text = "Sprawdzanie połączenia...";
        lblStatus.AutoEllipsis = true;
        this.Controls.Add(lblStatus);

        progressBar = new ProgressBar();
        progressBar.Location = new Point(S(16), S(72));
        progressBar.Size = new Size(S(468), S(22));
        progressBar.Minimum = 0;
        progressBar.Maximum = 100;
        progressBar.Style = ProgressBarStyle.Marquee;
        progressBar.MarqueeAnimationSpeed = 30;
        this.Controls.Add(progressBar);

        txtLink = new TextBox();
        txtLink.Location = new Point(S(16), S(72));
        txtLink.Size = new Size(S(468), S(24));
        txtLink.ReadOnly = true;
        txtLink.Visible = false;
        txtLink.BackColor = ctrlBg;
        txtLink.ForeColor = fg;
        this.Controls.Add(txtLink);

        btnSettings = new Button();
        btnSettings.Location = new Point(S(16), S(114));
        btnSettings.Size = new Size(S(105), S(32));
        btnSettings.Text = "Ustawienia";
        btnSettings.BackColor = ctrlBg;
        btnSettings.ForeColor = fg;
        btnSettings.FlatStyle = FlatStyle.Flat;
        btnSettings.Click += (s, e) =>
        {
            using (SettingsForm sf = new SettingsForm(AppConfig.Load()))
            {
                sf.ShowDialog(this);
            }
        };
        this.Controls.Add(btnSettings);

        btnClose = new Button();
        btnClose.Location = new Point(S(394), S(114));
        btnClose.Size = new Size(S(90), S(32));
        btnClose.Text = "Anuluj";
        btnClose.BackColor = ctrlBg;
        btnClose.ForeColor = fg;
        btnClose.FlatStyle = FlatStyle.Flat;
        btnClose.Click += (s, e) => { isCancelled = true; this.Close(); };
        this.Controls.Add(btnClose);

        this.CancelButton = btnClose;

        autoCloseTimer = new System.Windows.Forms.Timer();
        autoCloseTimer.Interval = cfg.AutoCloseMs > 0 ? cfg.AutoCloseMs : 1500;
        autoCloseTimer.Tick += (s, e) => { autoCloseTimer.Stop(); this.Close(); };

        this.Shown += (s, e) =>
        {
            Thread t = new Thread(DoUpload);
            t.IsBackground = true;
            t.Start();
        };
        this.FormClosing += (s, e) =>
        {
            isCancelled = true;
            try { if (uploadProcess != null && !uploadProcess.HasExited) uploadProcess.Kill(); } catch { }
        };
    }

    private string GetInitialTitle()
    {
        if (fileArgs.Length == 1 && !Directory.Exists(fileArgs[0])) return Path.GetFileName(fileArgs[0]);
        string ext = (cfg.ArchiveFormat == "tar") ? ".tar" : (cfg.ArchiveFormat == "tar.gz") ? ".tar.gz" : (cfg.ArchiveFormat == "7z") ? ".7z" : ".zip";
        if (fileArgs.Length == 1) return Path.GetFileName(fileArgs[0].TrimEnd('\\', '/')) + ext;
        return Path.GetFileNameWithoutExtension(fileArgs[0]) + "_paczka" + ext;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024L * 1024L) return string.Format("{0:0.##} GB", bytes / (1024.0 * 1024.0 * 1024.0));
        if (bytes >= 1024L * 1024L) return string.Format("{0:0.##} MB", bytes / (1024.0 * 1024.0));
        if (bytes >= 1024L) return string.Format("{0:0.##} KB", bytes / 1024.0);
        return bytes + " B";
    }

    private long CalculateTotalSize()
    {
        long total = 0;
        foreach (string item in fileArgs)
        {
            try
            {
                if (File.Exists(item)) total += new FileInfo(item).Length;
                else if (Directory.Exists(item))
                {
                    foreach (FileInfo fi in new DirectoryInfo(item).GetFiles("*", SearchOption.AllDirectories)) total += fi.Length;
                }
            }
            catch { }
        }
        return total;
    }

    private List<SendInstance> DiscoverInstances(bool includeGitHub)
    {
        List<SendInstance> list = new List<SendInstance>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        Action<string, string, string, double> add = (url, country, slug, up) =>
        {
            string clean = url.Trim().TrimEnd('/');
            if (string.IsNullOrEmpty(clean)) return;
            if (!clean.StartsWith("http://") && !clean.StartsWith("https://")) clean = "https://" + clean;
            if (seen.Add(clean))
            {
                string host = clean;
                try { host = new Uri(clean).Host; } catch { }
                if (string.IsNullOrEmpty(slug)) slug = host.Replace('.', '-');
                list.Add(new SendInstance { Url = clean, Host = host, Country = country, Slug = slug, Uptime = up });
            }
        };

        foreach (string u in cfg.ManualInstances) add(u, "Manual", "", 99.0);
        add("https://send.turingpoint.de", "Germany", "send-turingpoint-de", 99.24);
        add("https://send.codespace.cz", "Czechia", "send-codespace-cz", 99.42);
        add("https://upload.nolog.cz", "Czechia", "upload-nolog-cz", 99.93);
        add("https://drop.chapril.org", "Germany", "drop-chapril-org", 99.49);
        add("https://send.vis.ee", "Netherlands", "send-vis-ee", 99.75);

        if (includeGitHub)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://raw.githubusercontent.com/timvisee/send-instances/master/README.md");
                req.Timeout = 1500;
                req.UserAgent = "ffsend-gui";
                using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(res.GetResponseStream()))
                {
                    string md = sr.ReadToEnd();
                    MatchCollection mc = Regex.Matches(md, @"<img[^>]+>\s*(?<url>https?://[^\s\|]+)\s*\|[^\|]+\|[^\|]+\|[^\|]+\|[^\|]*\|\s*(?<country>[^\|]+)\|.*?api%2F(?<slug>[^%]+)%2Fuptime\.json");
                    foreach (Match m in mc)
                    {
                        add(m.Groups["url"].Value, m.Groups["country"].Value.Trim(), m.Groups["slug"].Value.Trim(), 99.0);
                    }
                }
            }
            catch { }
        }
        return list;
    }

    private List<SendInstance> EvaluateInstances(List<SendInstance> candidates, long totalSize)
    {
        try
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls;
            ServicePointManager.DefaultConnectionLimit = 30;
        }
        catch { }

        if (!cfg.CheckPing)
        {
            foreach (SendInstance inst in candidates)
            {
                if (isCancelled) break;
                if (ProbeConfig(inst))
                {
                    if (cfg.CheckUptime) ProbeUptime(inst);
                    bool okSize = (totalSize <= 0 || inst.MaxFileSize <= 0 || inst.MaxFileSize >= totalSize);
                    bool okUp = (!cfg.CheckUptime || inst.Uptime >= cfg.MinUptimePercent);
                    if (okSize && okUp) return new List<SendInstance> { inst };
                }
            }
            return new List<SendInstance>();
        }

        int totalTasks = candidates.Count * (cfg.CheckUptime ? 2 : 1);
        int remaining = totalTasks;
        int aliveEligible = 0;

        foreach (SendInstance c in candidates)
        {
            SendInstance item = c;
            ThreadPool.QueueUserWorkItem(s =>
            {
                try
                {
                    if (ProbeConfig(item))
                    {
                        bool okSize = (totalSize <= 0 || item.MaxFileSize <= 0 || item.MaxFileSize >= totalSize);
                        bool okUp = (!cfg.CheckUptime || item.Uptime >= cfg.MinUptimePercent);
                        if (okSize && okUp) Interlocked.Increment(ref aliveEligible);
                    }
                }
                finally { Interlocked.Decrement(ref remaining); }
            });
            if (cfg.CheckUptime)
            {
                ThreadPool.QueueUserWorkItem(s =>
                {
                    try { ProbeUptime(item); }
                    finally { Interlocked.Decrement(ref remaining); }
                });
            }
        }

        Stopwatch sw = Stopwatch.StartNew();
        long firstAliveMs = -1;
        while (!isCancelled)
        {
            if (Volatile.Read(ref remaining) <= 0) break;
            if (Volatile.Read(ref aliveEligible) > 0)
            {
                if (firstAliveMs < 0) firstAliveMs = sw.ElapsedMilliseconds;
                if (sw.ElapsedMilliseconds - firstAliveMs >= 180) break;
            }
            if (sw.ElapsedMilliseconds >= 1800) break;
            Thread.Sleep(20);
        }

        List<SendInstance> result = new List<SendInstance>();
        foreach (SendInstance c in candidates)
        {
            if (c.IsAlive && (!cfg.CheckUptime || c.Uptime >= cfg.MinUptimePercent))
            {
                if (totalSize <= 0 || c.MaxFileSize <= 0 || c.MaxFileSize >= totalSize) result.Add(c);
            }
        }
        result.Sort((a, b) => a.PingMs.CompareTo(b.PingMs));
        return result;
    }

    private bool ProbeConfig(SendInstance item)
    {
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(item.Url + "/config");
            req.Timeout = 1500;
            req.ReadWriteTimeout = 1500;
            req.UserAgent = "ffsend-gui";
            using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
            {
                sw.Stop();
                item.PingMs = sw.ElapsedMilliseconds;
                if (res.StatusCode == HttpStatusCode.OK)
                {
                    using (StreamReader sr = new StreamReader(res.GetResponseStream()))
                    {
                        string json = sr.ReadToEnd();
                        Match mDown = Regex.Match(json, @"""MAX_DOWNLOADS""\s*:\s*(\d+)");
                        if (mDown.Success) item.MaxDownloads = int.Parse(mDown.Groups[1].Value);
                        Match mExp = Regex.Match(json, @"""MAX_EXPIRE_SECONDS""\s*:\s*(\d+)");
                        if (mExp.Success) item.MaxExpireSec = long.Parse(mExp.Groups[1].Value);
                        Match mSize = Regex.Match(json, @"""MAX_FILE_SIZE""\s*:\s*(\d+)");
                        if (mSize.Success) item.MaxFileSize = long.Parse(mSize.Groups[1].Value);
                        item.IsAlive = true;
                        return true;
                    }
                }
            }
        }
        catch { sw.Stop(); item.PingMs = sw.ElapsedMilliseconds; }
        return false;
    }

    private void ProbeUptime(SendInstance item)
    {
        if (string.IsNullOrEmpty(item.Slug)) return;
        try
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://raw.githubusercontent.com/tdulcet/send-instances-status/HEAD/api/" + item.Slug + "/uptime.json");
            req.Timeout = 1200;
            req.UserAgent = "ffsend-gui";
            using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(res.GetResponseStream()))
            {
                string json = sr.ReadToEnd();
                Match mVal = Regex.Match(json, @"""message""\s*:\s*""([\d\.]+)%""");
                double up;
                if (mVal.Success && double.TryParse(mVal.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out up)) item.Uptime = up;
                Match mCol = Regex.Match(json, @"""color""\s*:\s*""([^""]+)""");
                if (mCol.Success && mCol.Groups[1].Value == "red") item.Uptime = 30.0;
            }
        }
        catch { }
    }

    private static void AddFolderToZip(ZipArchive archive, string folderPath, string relativePath, CompressionLevel level)
    {
        DirectoryInfo di = new DirectoryInfo(folderPath);
        foreach (FileInfo file in di.GetFiles())
        {
            string entryName = Path.Combine(relativePath, file.Name).Replace('\\', '/');
            archive.CreateEntryFromFile(file.FullName, entryName, level);
        }
        foreach (DirectoryInfo subDir in di.GetDirectories())
        {
            AddFolderToZip(archive, subDir.FullName, Path.Combine(relativePath, subDir.Name), level);
        }
    }

    private bool RunPacker(string exe, string arguments)
    {
        ProcessStartInfo psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        uploadProcess = Process.Start(psi);
        uploadProcess.WaitForExit();
        int code = uploadProcess.ExitCode;
        uploadProcess = null;
        return !isCancelled && code == 0;
    }

    private void DoUpload()
    {
        string tempPath = null;
        string activeHost = "";
        try
        {
            string ffsendExe = ToolFinder.ResolveFfsend(cfg);
            if (ffsendExe == null)
            {
                FinishUi(false, "", -1, "Nie znaleziono ffsend.exe", "Ustaw ścieżkę w Ustawieniach lub dodaj ffsend.exe do PATH.");
                return;
            }

            long totalSize = CalculateTotalSize();
            SetStatus(cfg.CheckPing ? "Szybki test serwerów Send (ping)..." : "Sprawdzanie połączenia...");

            List<SendInstance> candidates = DiscoverInstances(false);
            if (isCancelled) return;
            List<SendInstance> eligible = EvaluateInstances(candidates, totalSize);
            if (isCancelled) return;

            if (eligible.Count == 0 && cfg.UseGitHubDiscovery)
            {
                SetStatus("Szukanie zapasowych serwerów na GitHub...");
                candidates = DiscoverInstances(true);
                if (isCancelled) return;
                eligible = EvaluateInstances(candidates, totalSize);
                if (isCancelled) return;
            }

            if (eligible.Count == 0)
            {
                FinishUi(false, "", -1, "Brak połączenia z serwerami Send", "Sprawdź internet lub listę instancji w Ustawieniach.");
                return;
            }

            SendInstance best = eligible[0];
            string targetFile;
            bool needArchive = (fileArgs.Length > 1) || (fileArgs.Length == 1 && Directory.Exists(fileArgs[0]));

            if (needArchive)
            {
                string fmt = cfg.ArchiveFormat;
                int lvl = cfg.GetCompressionLevelInt();
                string archiveName = GetInitialTitle();
                tempPath = Path.Combine(Path.GetTempPath(), archiveName);
                if (File.Exists(tempPath)) { try { File.Delete(tempPath); } catch { } }

                SetStatus(string.Format("{0} ({1} ms) • Pakowanie {2}...", best.Host, best.PingMs, fmt.ToUpperInvariant()));

                bool ok = false;
                if (fmt == "7z")
                {
                    string z7 = ToolFinder.Resolve7z(cfg);
                    if (z7 == null) { FinishUi(false, "", -1, "Brak 7z.exe", "Zainstaluj 7-Zip lub ustaw ścieżkę w Ustawieniach."); return; }
                    StringBuilder sb = new StringBuilder(string.Format("a -t7z -mx={0} -y \"{1}\"", lvl, tempPath));
                    foreach (string it in fileArgs) sb.Append(" \"").Append(it).Append("\"");
                    ok = RunPacker(z7, sb.ToString()) && File.Exists(tempPath);
                }
                else if (fmt == "tar" || fmt == "tar.gz")
                {
                    string tar = ToolFinder.ResolveTar();
                    if (tar == null) { FinishUi(false, "", -1, "Brak tar.exe", "Nie znaleziono systemowego tar.exe."); return; }
                    StringBuilder sb = new StringBuilder();
                    if (fmt == "tar.gz") sb.Append(string.Format("-czf \"{0}\" --options gzip:compression-level={1}", tempPath, lvl <= 0 ? 1 : lvl));
                    else sb.Append(string.Format("-cf \"{0}\"", tempPath));
                    foreach (string it in fileArgs)
                    {
                        string parent = Path.GetDirectoryName(it.TrimEnd('\\', '/')) ?? ".";
                        string name = Path.GetFileName(it.TrimEnd('\\', '/'));
                        sb.Append(string.Format(" -C \"{0}\" \"{1}\"", parent, name));
                    }
                    ok = RunPacker(tar, sb.ToString()) && File.Exists(tempPath);
                }
                else if (lvl > 0)
                {
                    string z7 = ToolFinder.Resolve7z(cfg);
                    if (z7 != null)
                    {
                        StringBuilder sb = new StringBuilder(string.Format("a -tzip -mx={0} -y \"{1}\"", lvl, tempPath));
                        foreach (string it in fileArgs) sb.Append(" \"").Append(it).Append("\"");
                        ok = RunPacker(z7, sb.ToString()) && File.Exists(tempPath);
                    }
                    else
                    {
                        string tar = ToolFinder.ResolveTar();
                        StringBuilder sb = new StringBuilder(string.Format("-a -c -f \"{0}\"", tempPath));
                        foreach (string it in fileArgs)
                        {
                            string parent = Path.GetDirectoryName(it.TrimEnd('\\', '/')) ?? ".";
                            string name = Path.GetFileName(it.TrimEnd('\\', '/'));
                            sb.Append(string.Format(" -C \"{0}\" \"{1}\"", parent, name));
                        }
                        ok = (tar != null) && RunPacker(tar, sb.ToString()) && File.Exists(tempPath);
                    }
                }
                else
                {
                    using (ZipArchive archive = ZipFile.Open(tempPath, ZipArchiveMode.Create))
                    {
                        foreach (string item in fileArgs)
                        {
                            if (File.Exists(item)) archive.CreateEntryFromFile(item, Path.GetFileName(item), CompressionLevel.NoCompression);
                            else if (Directory.Exists(item)) AddFolderToZip(archive, item, Path.GetFileName(item.TrimEnd('\\', '/')), CompressionLevel.NoCompression);
                        }
                    }
                    ok = File.Exists(tempPath);
                }

                if (!ok) { FinishUi(false, "", -1, "Błąd pakowania", "Nie udało się utworzyć archiwum."); return; }
                targetFile = tempPath;
            }
            else
            {
                targetFile = fileArgs[0];
            }

            if (isCancelled) return;

            int finalCode = -1;
            string lastErr = "";
            for (int i = 0; i < eligible.Count; i++)
            {
                if (isCancelled) return;
                SendInstance cur = eligible[i];
                activeHost = cur.Host;

                int dl = Math.Min(cfg.DownloadLimit, cur.MaxDownloads > 0 ? cur.MaxDownloads : cfg.DownloadLimit);
                long desiredExp = (long)cfg.ExpiryDays * 86400L;
                long effExp = (cur.MaxExpireSec > 0 && cur.MaxExpireSec < desiredExp) ? cur.MaxExpireSec : desiredExp;
                string expArg = (effExp >= 86400) ? (effExp / 86400) + "d" : Math.Max(1, effExp / 3600) + "h";

                SetStatus(string.Format("{0} ({1} ms) • Szyfrowanie i wysyłanie...", cur.Host, cur.PingMs));
                SetMarquee(true);

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = ffsendExe,
                    Arguments = string.Format("upload --host \"{0}\" -f -d {1} -e {2} -c -y \"{3}\"", cur.Url, dl, expArg, targetFile),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                };

                uploadProcess = new Process { StartInfo = psi };
                uploadProcess.Start();

                StringBuilder sbErr = new StringBuilder();
                Thread errThread = new Thread(() =>
                {
                    try
                    {
                        using (StreamReader reader = uploadProcess.StandardError)
                        {
                            StringBuilder lineBuf = new StringBuilder();
                            int c;
                            while ((c = reader.Read()) != -1)
                            {
                                if (c == '\r' || c == '\n')
                                {
                                    if (lineBuf.Length > 0)
                                    {
                                        string line = lineBuf.ToString();
                                        lineBuf.Length = 0;
                                        sbErr.AppendLine(line);
                                        ReportProgress(cur.Host, line);
                                    }
                                }
                                else lineBuf.Append((char)c);
                            }
                        }
                    }
                    catch { }
                });
                errThread.IsBackground = true;
                errThread.Start();

                string stdout = uploadProcess.StandardOutput.ReadToEnd();
                uploadProcess.WaitForExit();
                errThread.Join(2000);
                finalCode = uploadProcess.ExitCode;
                lastErr = sbErr.ToString();

                foreach (string l in stdout.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string t = l.Trim();
                    if (finalCode == 0 && (t.StartsWith("http://") || t.StartsWith("https://")))
                    {
                        shareUrl = t;
                        break;
                    }
                }
                if (!string.IsNullOrEmpty(shareUrl)) break;
            }

            if (!string.IsNullOrEmpty(shareUrl))
            {
                FinishUi(true, activeHost, 0, string.Format("✓ Wysłano na {0}! Link skopiowany do schowka.", activeHost), shareUrl);
            }
            else
            {
                FinishUi(false, activeHost, finalCode, string.Format("Błąd wysyłania (kod {0})", finalCode), lastErr.Trim());
            }
        }
        catch (Exception ex)
        {
            FinishUi(false, activeHost, -99, "Nieoczekiwany błąd", ex.Message);
        }
        finally
        {
            if (!string.IsNullOrEmpty(tempPath) && File.Exists(tempPath)) { try { File.Delete(tempPath); } catch { } }
        }
    }

    private void ReportProgress(string host, string line)
    {
        Match m = Regex.Match(line, @"Encrypt & Upload\s+(?<up>[^/]+?)\s*/\s*(?<total>[^\[]+?)\s*\[.*?\]\s*(?<pct>[\d\.]+)\s*%(?:\s+(?<speed>[0-9\.]+\s+[A-Za-z/]+))?(?:\s+(?<eta>[0-9]+[a-z]+))?");
        double pct;
        if (m.Success && double.TryParse(m.Groups["pct"].Value.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out pct))
        {
            int intPct = (int)Math.Min(100, Math.Max(0, Math.Round(pct)));
            string txt = string.Format("{0} • {1} / {2} ({3}%)", host, m.Groups["up"].Value.Trim(), m.Groups["total"].Value.Trim(), intPct);
            if (!string.IsNullOrEmpty(m.Groups["speed"].Value.Trim())) txt += " • " + m.Groups["speed"].Value.Trim();
            if (!string.IsNullOrEmpty(m.Groups["eta"].Value.Trim())) txt += " • ok. " + m.Groups["eta"].Value.Trim();
            SafeUi(() =>
            {
                progressBar.Style = ProgressBarStyle.Blocks;
                progressBar.Value = intPct;
                lblStatus.Text = txt;
            });
        }
    }

    private void SetStatus(string text) { SafeUi(() => lblStatus.Text = text); }
    private void SetMarquee(bool on) { SafeUi(() => progressBar.Style = on ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks); }

    private void FinishUi(bool ok, string host, int code, string status, string linkOrErr)
    {
        SafeUi(() =>
        {
            if (ok && !string.IsNullOrEmpty(linkOrErr))
            {
                for (int i = 0; i < 10; i++)
                {
                    try { Clipboard.SetDataObject(linkOrErr, true, 5, 50); break; }
                    catch { Thread.Sleep(50); }
                }
                lblStatus.ForeColor = isDark ? Color.FromArgb(76, 209, 118) : Color.FromArgb(0, 140, 60);
                if (cfg.AutoCloseMs > 0) autoCloseTimer.Start();
            }
            else
            {
                lblStatus.ForeColor = isDark ? Color.FromArgb(255, 105, 105) : Color.FromArgb(200, 30, 30);
            }
            lblStatus.Text = status;
            progressBar.Visible = false;
            txtLink.Text = linkOrErr;
            txtLink.Visible = true;
            btnClose.Text = "Zamknij";
        });
    }

    private void SafeUi(Action a)
    {
        if (!this.IsDisposed && this.IsHandleCreated)
        {
            try { this.BeginInvoke(a); } catch { }
        }
    }
}
