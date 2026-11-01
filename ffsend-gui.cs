using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new UploadForm(args));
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
    public string Url { get; set; }
    public string Host { get; set; }
    public string Country { get; set; }
    public string Slug { get; set; }
    public double Uptime { get; set; }
    public long PingMs { get; set; }
    public bool IsAlive { get; set; }
    public int MaxDownloads { get; set; }
    public long MaxExpireSec { get; set; }
    public long MaxFileSize { get; set; }

    public SendInstance()
    {
        Uptime = 99.0;
        PingMs = 9999;
        MaxDownloads = 10;
        MaxExpireSec = 172800; // 2 days
        MaxFileSize = 2684354560L; // 2.5 GB
    }
}

public class UploadForm : Form
{
    private Label lblTitle;
    private Label lblStatus;
    private ProgressBar progressBar;
    private TextBox txtLink;
    private Button btnClose;
    private PictureBox picIcon;
    private System.Windows.Forms.Timer autoCloseTimer;
    private Process uploadProcess;
    private string[] fileArgs;
    private string shareUrl = "";
    private volatile bool isCancelled = false;

    // High-availability default instances closest to Poland (Czechia, Germany, Netherlands)
    private static readonly SendInstance[] BuiltInInstances = new SendInstance[]
    {
        new SendInstance { Url = "https://send.turingpoint.de", Host = "send.turingpoint.de", Country = "Germany 🇩🇪", Slug = "send-turingpoint-de", Uptime = 99.24 },
        new SendInstance { Url = "https://send.codespace.cz", Host = "send.codespace.cz", Country = "Czechia 🇨🇿", Slug = "send-codespace-cz", Uptime = 99.42 },
        new SendInstance { Url = "https://upload.nolog.cz", Host = "upload.nolog.cz", Country = "Czechia 🇨🇿", Slug = "upload-nolog-cz", Uptime = 99.93 },
        new SendInstance { Url = "https://drop.chapril.org", Host = "drop.chapril.org", Country = "Germany 🇩🇪", Slug = "drop-chapril-org", Uptime = 99.49 },
        new SendInstance { Url = "https://send.vis.ee", Host = "send.vis.ee", Country = "Netherlands 🇳🇱", Slug = "send-vis-ee", Uptime = 99.75 }
    };

    public UploadForm(string[] args)
    {
        fileArgs = args;
        InitializeComponents();
    }

    private void InitializeComponents()
    {
        this.Text = "Send (ffsend)";
        this.FormBorderStyle = FormBorderStyle.FixedDialog;
        this.MaximizeBox = false;
        this.MinimizeBox = false;
        this.StartPosition = FormStartPosition.CenterScreen;
        this.ClientSize = new Size(500, 165);
        this.Font = new Font("Segoe UI", 9F);
        this.BackColor = Color.FromArgb(248, 249, 250);

        picIcon = new PictureBox();
        picIcon.Location = new Point(16, 16);
        picIcon.Size = new Size(36, 36);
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
        lblTitle.Location = new Point(62, 14);
        lblTitle.Size = new Size(422, 22);
        lblTitle.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        lblTitle.AutoEllipsis = true;

        if (fileArgs == null || fileArgs.Length == 0)
        {
            lblTitle.Text = "Nie wybrano pliku";
        }
        else if (fileArgs.Length == 1)
        {
            if (Directory.Exists(fileArgs[0]))
            {
                lblTitle.Text = Path.GetFileName(fileArgs[0].TrimEnd('\\', '/')) + ".zip";
            }
            else
            {
                lblTitle.Text = Path.GetFileName(fileArgs[0]);
            }
        }
        else
        {
            string firstBase = Path.GetFileNameWithoutExtension(fileArgs[0]);
            lblTitle.Text = string.Format("{0}_paczka.zip", firstBase);
        }
        this.Controls.Add(lblTitle);

        lblStatus = new Label();
        lblStatus.Location = new Point(62, 38);
        lblStatus.Size = new Size(422, 20);
        lblStatus.ForeColor = Color.FromArgb(100, 100, 100);
        lblStatus.Text = "Wyszukiwanie serwerów Send...";
        lblStatus.AutoEllipsis = true;
        this.Controls.Add(lblStatus);

        progressBar = new ProgressBar();
        progressBar.Location = new Point(16, 70);
        progressBar.Size = new Size(468, 22);
        progressBar.Minimum = 0;
        progressBar.Maximum = 100;
        progressBar.Value = 0;
        progressBar.Style = ProgressBarStyle.Marquee;
        progressBar.MarqueeAnimationSpeed = 30;
        this.Controls.Add(progressBar);

        txtLink = new TextBox();
        txtLink.Location = new Point(16, 70);
        txtLink.Size = new Size(468, 23);
        txtLink.ReadOnly = true;
        txtLink.Visible = false;
        this.Controls.Add(txtLink);

        btnClose = new Button();
        btnClose.Location = new Point(394, 114);
        btnClose.Size = new Size(90, 32);
        btnClose.Text = "Anuluj";
        btnClose.UseVisualStyleBackColor = true;
        btnClose.Click += BtnClose_Click;
        this.Controls.Add(btnClose);

        this.CancelButton = btnClose;

        autoCloseTimer = new System.Windows.Forms.Timer();
        autoCloseTimer.Interval = 1500;
        autoCloseTimer.Tick += (s, e) => { autoCloseTimer.Stop(); this.Close(); };

        this.Shown += UploadForm_Shown;
        this.FormClosing += UploadForm_FormClosing;
    }

    private void UploadForm_Shown(object sender, EventArgs e)
    {
        if (fileArgs == null || fileArgs.Length == 0)
        {
            lblStatus.Text = "Brak pliku do wysłania.";
            lblStatus.ForeColor = Color.Red;
            progressBar.Visible = false;
            btnClose.Text = "Zamknij";
            return;
        }

        Thread t = new Thread(DoUpload);
        t.IsBackground = true;
        t.Start();
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024L * 1024L)
        {
            return string.Format("{0:0.##} GB", (double)bytes / (1024.0 * 1024.0 * 1024.0));
        }
        if (bytes >= 1024L * 1024L)
        {
            return string.Format("{0:0.##} MB", (double)bytes / (1024.0 * 1024.0));
        }
        if (bytes >= 1024L)
        {
            return string.Format("{0:0.##} KB", (double)bytes / 1024.0);
        }
        return bytes + " B";
    }

    private long CalculateTotalInputSize()
    {
        long total = 0;
        if (fileArgs == null) return 0;
        foreach (string item in fileArgs)
        {
            try
            {
                if (File.Exists(item))
                {
                    total += new FileInfo(item).Length;
                }
                else if (Directory.Exists(item))
                {
                    DirectoryInfo di = new DirectoryInfo(item);
                    foreach (FileInfo fi in di.GetFiles("*", SearchOption.AllDirectories))
                    {
                        total += fi.Length;
                    }
                }
            }
            catch { }
        }
        return total;
    }

    private List<SendInstance> DiscoverInstances()
    {
        List<SendInstance> list = new List<SendInstance>();
        HashSet<string> seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Add built-in proven instances first
        foreach (var inst in BuiltInInstances)
        {
            if (seenUrls.Add(inst.Url))
            {
                list.Add(new SendInstance
                {
                    Url = inst.Url,
                    Host = inst.Host,
                    Country = inst.Country,
                    Slug = inst.Slug,
                    Uptime = inst.Uptime
                });
            }
        }

        // Attempt live discovery from GitHub timvisee/send-instances (1.5s timeout)
        try
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://raw.githubusercontent.com/timvisee/send-instances/master/README.md");
            req.Method = "GET";
            req.Timeout = 1500;
            req.ReadWriteTimeout = 1500;
            req.UserAgent = "ffsend-gui";

            using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(res.GetResponseStream()))
            {
                string md = sr.ReadToEnd();
                string pattern = @"<img[^>]+>\s*(?<url>https?://[^\s\|]+)\s*\|[^\|]+\|[^\|]+\|[^\|]+\|[^\|]*\|\s*(?<country>[^\|]+)\|.*?api%2F(?<slug>[^%]+)%2Fuptime\.json";
                MatchCollection matches = Regex.Matches(md, pattern);

                foreach (Match m in matches)
                {
                    string url = m.Groups["url"].Value.Trim().TrimEnd('/');
                    string country = m.Groups["country"].Value.Trim();
                    string slug = m.Groups["slug"].Value.Trim();

                    if (seenUrls.Add(url))
                    {
                        string host = url;
                        try { host = new Uri(url).Host; } catch { }

                        list.Add(new SendInstance
                        {
                            Url = url,
                            Host = host,
                            Country = country,
                            Slug = slug
                        });
                    }
                }
            }
        }
        catch { }

        return list;
    }

    private List<SendInstance> EvaluateInstances(List<SendInstance> candidates, long totalInputSize)
    {
        try
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls;
            ServicePointManager.DefaultConnectionLimit = 30;
        }
        catch { }

        CountdownEvent cde = new CountdownEvent(candidates.Count * 2);

        foreach (var candidate in candidates)
        {
            var item = candidate;

            // 1. Probe /config and measure ping
            ThreadPool.QueueUserWorkItem(s =>
            {
                Stopwatch sw = Stopwatch.StartNew();
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(item.Url + "/config");
                    req.Method = "GET";
                    req.Timeout = 2000;
                    req.ReadWriteTimeout = 2000;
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
                            }
                        }
                    }
                }
                catch
                {
                    sw.Stop();
                    item.PingMs = sw.ElapsedMilliseconds;
                }
                finally
                {
                    cde.Signal();
                }
            });

            // 2. Fetch live Uptime from GitHub status API
            ThreadPool.QueueUserWorkItem(s =>
            {
                try
                {
                    string uptimeUrl = "https://raw.githubusercontent.com/tdulcet/send-instances-status/HEAD/api/" + item.Slug + "/uptime.json";
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(uptimeUrl);
                    req.Method = "GET";
                    req.Timeout = 1800;
                    req.ReadWriteTimeout = 1800;
                    req.UserAgent = "ffsend-gui";

                    using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(res.GetResponseStream()))
                    {
                        string json = sr.ReadToEnd();
                        Match mVal = Regex.Match(json, @"""message""\s*:\s*""([\d\.]+)%""");
                        if (mVal.Success)
                        {
                            double up;
                            if (double.TryParse(mVal.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out up))
                            {
                                item.Uptime = up;
                            }
                        }

                        Match mCol = Regex.Match(json, @"""color""\s*:\s*""([^""]+)""");
                        if (mCol.Success && mCol.Groups[1].Value == "red")
                        {
                            item.Uptime = 30.0; // Penalty for red/degraded status
                        }
                    }
                }
                catch { }
                finally
                {
                    cde.Signal();
                }
            });
        }

        cde.Wait(2200);

        List<SendInstance> eligible = new List<SendInstance>();
        foreach (var c in candidates)
        {
            // Must be responsive, uptime >= 80%, and able to hold the uncompressed file size
            if (c.IsAlive && c.Uptime >= 80.0)
            {
                if (totalInputSize <= 0 || c.MaxFileSize <= 0 || c.MaxFileSize >= totalInputSize)
                {
                    eligible.Add(c);
                }
            }
        }

        // Sort by lowest ping (nearest geographical distance and highest network responsiveness)
        eligible.Sort((a, b) => a.PingMs.CompareTo(b.PingMs));

        return eligible;
    }

    private static void AddFolderToZip(ZipArchive archive, string folderPath, string relativePath)
    {
        DirectoryInfo di = new DirectoryInfo(folderPath);
        foreach (FileInfo file in di.GetFiles())
        {
            string entryName = Path.Combine(relativePath, file.Name).Replace('\\', '/');
            archive.CreateEntryFromFile(file.FullName, entryName, CompressionLevel.NoCompression);
        }
        foreach (DirectoryInfo subDir in di.GetDirectories())
        {
            AddFolderToZip(archive, subDir.FullName, Path.Combine(relativePath, subDir.Name));
        }
    }

    private void DoUpload()
    {
        string tempZipPath = null;
        string activeServerHost = "";

        try
        {
            // 1. Calculate uncompressed size (since ZIP uses NoCompression, this is accurate)
            long totalInputSize = CalculateTotalInputSize();

            if (!this.IsDisposed)
            {
                this.BeginInvoke((Action)(() =>
                {
                    lblStatus.Text = "Sprawdzanie serwerów z GitHub (uptime i ping)...";
                }));
            }

            // 2. Discover instances from GitHub + built-in fallback
            List<SendInstance> candidates = DiscoverInstances();

            if (isCancelled) return;

            // 3. Evaluate connection, limits, uptime, and ping
            List<SendInstance> eligibleServers = EvaluateInstances(candidates, totalInputSize);

            if (isCancelled) return;

            if (eligibleServers.Count == 0)
            {
                // Check if any server was alive but the file was too large
                long maxFoundLimit = 0;
                bool anyAlive = false;
                foreach (var c in candidates)
                {
                    if (c.IsAlive)
                    {
                        anyAlive = true;
                        if (c.MaxFileSize > maxFoundLimit) maxFoundLimit = c.MaxFileSize;
                    }
                }

                if (!this.IsDisposed)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        if (anyAlive && totalInputSize > maxFoundLimit && maxFoundLimit > 0)
                        {
                            lblStatus.Text = string.Format("Błąd: Rozmiar ({0}) przekracza limit największego serwera ({1}).",
                                FormatBytes(totalInputSize), FormatBytes(maxFoundLimit));
                        }
                        else
                        {
                            lblStatus.Text = "Błąd: Brak połączenia z serwerami Send (sprawdź internet).";
                        }
                        lblStatus.ForeColor = Color.Red;
                        progressBar.Visible = false;
                        btnClose.Text = "Zamknij";
                    }));
                }
                return;
            }

            SendInstance bestServer = eligibleServers[0];
            activeServerHost = bestServer.Host;

            // 4. Compression (only runs after size and server are confirmed)
            string targetFileToUpload;
            bool needZip = (fileArgs.Length > 1) || (fileArgs.Length == 1 && Directory.Exists(fileArgs[0]));

            if (needZip)
            {
                if (!this.IsDisposed)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        lblStatus.Text = string.Format("{0} (ping: {1} ms • Uptime: {2:0.0}%) • Pakowanie ZIP...",
                            bestServer.Host, bestServer.PingMs, bestServer.Uptime);
                    }));
                }

                string zipName;
                if (fileArgs.Length == 1)
                {
                    zipName = Path.GetFileName(fileArgs[0].TrimEnd('\\', '/')) + ".zip";
                }
                else
                {
                    string firstBase = Path.GetFileNameWithoutExtension(fileArgs[0]);
                    zipName = string.Format("{0}_paczka.zip", firstBase);
                }

                tempZipPath = Path.Combine(Path.GetTempPath(), zipName);
                if (File.Exists(tempZipPath))
                {
                    try { File.Delete(tempZipPath); } catch { }
                }

                using (ZipArchive archive = ZipFile.Open(tempZipPath, ZipArchiveMode.Create))
                {
                    foreach (string item in fileArgs)
                    {
                        if (isCancelled) return;

                        if (File.Exists(item))
                        {
                            archive.CreateEntryFromFile(item, Path.GetFileName(item), CompressionLevel.NoCompression);
                        }
                        else if (Directory.Exists(item))
                        {
                            string dirName = Path.GetFileName(item.TrimEnd('\\', '/'));
                            AddFolderToZip(archive, item, dirName);
                        }
                    }
                }

                targetFileToUpload = tempZipPath;

                if (!this.IsDisposed)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        lblTitle.Text = zipName;
                    }));
                }
            }
            else
            {
                targetFileToUpload = fileArgs[0];
            }

            if (isCancelled) return;

            // 5. Upload with automatic fallback to backup instances
            int finalExitCode = -1;
            string finalStdout = "";
            string finalStderr = "";

            for (int i = 0; i < eligibleServers.Count; i++)
            {
                if (isCancelled) return;

                SendInstance current = eligibleServers[i];
                activeServerHost = current.Host;

                if (!this.IsDisposed)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        if (i > 0)
                        {
                            lblStatus.Text = string.Format("Zapasowy: {0} ({1} ms • Uptime: {2:0.0}%) • Wysyłanie...",
                                current.Host, current.PingMs, current.Uptime);
                        }
                        else
                        {
                            lblStatus.Text = string.Format("{0} ({1} ms • {2}) • Szyfrowanie i wysyłanie...",
                                current.Host, current.PingMs, current.Country);
                        }
                        progressBar.Style = ProgressBarStyle.Marquee;
                    }));
                }

                int targetDownloads = Math.Min(10, current.MaxDownloads > 0 ? current.MaxDownloads : 10);
                long desiredExpireSec = 2L * 86400L;
                long effectiveExpireSec = (current.MaxExpireSec > 0 && current.MaxExpireSec < desiredExpireSec)
                    ? current.MaxExpireSec
                    : desiredExpireSec;
                string expireParam = (effectiveExpireSec >= 86400) ? (effectiveExpireSec / 86400) + "d" : (effectiveExpireSec / 3600) + "h";

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = @"C:\bin\ffsend.exe";
                psi.Arguments = string.Format("upload --host \"{0}\" -f -d {1} -e {2} -c -y \"{3}\"",
                    current.Url, targetDownloads, expireParam, targetFileToUpload);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.UTF8;

                uploadProcess = new Process();
                uploadProcess.StartInfo = psi;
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
                                        ParseAndReportProgress(current.Host, line);
                                    }
                                }
                                else
                                {
                                    lineBuf.Append((char)c);
                                }
                            }
                            if (lineBuf.Length > 0)
                            {
                                string line = lineBuf.ToString();
                                sbErr.AppendLine(line);
                                ParseAndReportProgress(current.Host, line);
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

                finalExitCode = uploadProcess.ExitCode;
                finalStdout = stdout;
                finalStderr = sbErr.ToString();

                string extractedUrl = ExtractShareUrl(stdout);
                if (finalExitCode == 0 && !string.IsNullOrEmpty(extractedUrl))
                {
                    shareUrl = extractedUrl;
                    break;
                }

                // If failed, notify about fallback
                if (i < eligibleServers.Count - 1)
                {
                    SendInstance next = eligibleServers[i + 1];
                    if (!this.IsDisposed)
                    {
                        this.BeginInvoke((Action)(() =>
                        {
                            lblStatus.Text = string.Format("Błąd na {0}! Przełączanie na: {1} ({2} ms)...",
                                current.Host, next.Host, next.PingMs);
                        }));
                    }
                    Thread.Sleep(500);
                }
            }

            if (!this.IsDisposed)
            {
                this.BeginInvoke((Action)(() => OnUploadCompleted(activeServerHost, finalExitCode, finalStdout, finalStderr)));
            }
        }
        catch (Exception ex)
        {
            if (!this.IsDisposed)
            {
                this.BeginInvoke((Action)(() => OnUploadCompleted(activeServerHost, -99, "", ex.Message)));
            }
        }
        finally
        {
            if (!string.IsNullOrEmpty(tempZipPath) && File.Exists(tempZipPath))
            {
                try { File.Delete(tempZipPath); } catch { }
            }
        }
    }

    private static string ExtractShareUrl(string stdout)
    {
        if (string.IsNullOrEmpty(stdout)) return null;
        string[] lines = stdout.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string l in lines)
        {
            string t = l.Trim();
            if (t.StartsWith("http://") || t.StartsWith("https://"))
            {
                return t;
            }
        }
        return null;
    }

    private void ParseAndReportProgress(string hostName, string line)
    {
        Match m = Regex.Match(line, @"Encrypt & Upload\s+(?<up>[^/]+?)\s*/\s*(?<total>[^\[]+?)\s*\[.*?\]\s*(?<pct>[\d\.]+)\s*%(?:\s+(?<speed>[0-9\.]+\s+[A-Za-z/]+))?(?:\s+(?<eta>[0-9]+[a-z]+))?");
        if (m.Success)
        {
            string up = m.Groups["up"].Value.Trim();
            string total = m.Groups["total"].Value.Trim();
            string pctStr = m.Groups["pct"].Value.Trim();
            string speed = m.Groups["speed"].Value.Trim();
            string eta = m.Groups["eta"].Value.Trim();

            double pct;
            if (double.TryParse(pctStr, NumberStyles.Any, CultureInfo.InvariantCulture, out pct))
            {
                int intPct = (int)Math.Min(100, Math.Max(0, Math.Round(pct)));

                string statusText = string.Format("{0} • {1} / {2} ({3}%)", hostName, up, total, intPct);
                if (!string.IsNullOrEmpty(speed))
                {
                    statusText += " • " + speed;
                }
                if (!string.IsNullOrEmpty(eta))
                {
                    statusText += " • ok. " + eta;
                }

                if (!this.IsDisposed)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        if (progressBar.Style != ProgressBarStyle.Blocks)
                        {
                            progressBar.Style = ProgressBarStyle.Blocks;
                        }
                        progressBar.Value = intPct;
                        lblStatus.Text = statusText;
                    }));
                }
            }
        }
    }

    private void OnUploadCompleted(string hostName, int exitCode, string stdout, string stderr)
    {
        if (exitCode == 0 && !string.IsNullOrEmpty(shareUrl))
        {
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    Clipboard.SetDataObject(shareUrl, true, 5, 50);
                    break;
                }
                catch { Thread.Sleep(50); }
            }
            txtLink.Text = shareUrl;

            lblStatus.Text = string.Format("✓ Wysłano na {0}! Link skopiowany do schowka.", hostName);
            lblStatus.ForeColor = Color.FromArgb(0, 140, 60);
            progressBar.Style = ProgressBarStyle.Blocks;
            progressBar.Value = 100;
            progressBar.Visible = false;
            txtLink.Visible = true;
            btnClose.Text = "Zamknij";

            autoCloseTimer.Start();
        }
        else
        {
            lblStatus.Text = string.Format("Błąd wysyłania (kod {0})", exitCode);
            lblStatus.ForeColor = Color.Red;
            progressBar.Visible = false;
            txtLink.Visible = true;
            txtLink.Text = (!string.IsNullOrEmpty(stderr) ? stderr : stdout).Trim();
            btnClose.Text = "Zamknij";
        }
    }

    private void BtnClose_Click(object sender, EventArgs e)
    {
        isCancelled = true;
        try
        {
            if (uploadProcess != null && !uploadProcess.HasExited)
            {
                uploadProcess.Kill();
            }
        }
        catch { }
        this.Close();
    }

    private void UploadForm_FormClosing(object sender, FormClosingEventArgs e)
    {
        isCancelled = true;
        try
        {
            if (uploadProcess != null && !uploadProcess.HasExited)
            {
                uploadProcess.Kill();
            }
        }
        catch { }
    }
}
