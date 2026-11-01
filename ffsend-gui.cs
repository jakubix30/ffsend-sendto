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

public class SendServer
{
    public string Url { get; set; }
    public string HostName { get; set; }
    public long PingMs { get; set; }
    public bool IsAlive { get; set; }
    public int MaxDownloads { get; set; }
    public long MaxExpireSec { get; set; }
    public long MaxFileSize { get; set; }
    public string ErrorMessage { get; set; }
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
    private bool isFinished = false;
    private volatile bool isCancelled = false;

    // Curated high-availability instances (mirrored from timvisee/send-instances)
    private static readonly string[] DefaultInstances = new string[]
    {
        "https://send.turingpoint.de",
        "https://send.codespace.cz",
        "https://upload.nolog.cz",
        "https://send.hostnetwork.xyz",
        "https://drop.chapril.org",
        "https://send.vis.ee"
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
        this.ClientSize = new Size(480, 165);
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
        lblTitle.Size = new Size(402, 22);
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
        lblStatus.Size = new Size(402, 20);
        lblStatus.ForeColor = Color.FromArgb(100, 100, 100);
        lblStatus.Text = "Sprawdzanie połączenia...";
        lblStatus.AutoEllipsis = true;
        this.Controls.Add(lblStatus);

        progressBar = new ProgressBar();
        progressBar.Location = new Point(16, 70);
        progressBar.Size = new Size(448, 22);
        progressBar.Minimum = 0;
        progressBar.Maximum = 100;
        progressBar.Value = 0;
        progressBar.Style = ProgressBarStyle.Marquee;
        progressBar.MarqueeAnimationSpeed = 30;
        this.Controls.Add(progressBar);

        txtLink = new TextBox();
        txtLink.Location = new Point(16, 70);
        txtLink.Size = new Size(448, 23);
        txtLink.ReadOnly = true;
        txtLink.Visible = false;
        this.Controls.Add(txtLink);

        btnClose = new Button();
        btnClose.Location = new Point(374, 114);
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

    private List<string> LoadCandidateUrls()
    {
        List<string> list = new List<string>();
        string[] searchPaths = new string[]
        {
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "instances.txt"),
            @"C:\bin\instances.txt"
        };

        foreach (string p in searchPaths)
        {
            if (File.Exists(p))
            {
                try
                {
                    string[] lines = File.ReadAllLines(p);
                    foreach (string line in lines)
                    {
                        string trimmed = line.Trim();
                        if (!string.IsNullOrEmpty(trimmed) && !trimmed.StartsWith("#"))
                        {
                            if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                                !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                            {
                                trimmed = "https://" + trimmed;
                            }
                            trimmed = trimmed.TrimEnd('/');
                            if (!list.Contains(trimmed))
                            {
                                list.Add(trimmed);
                            }
                        }
                    }
                }
                catch { }
                break;
            }
        }

        // Fallback / supplement with default instances
        foreach (string def in DefaultInstances)
        {
            string clean = def.TrimEnd('/');
            if (!list.Contains(clean))
            {
                list.Add(clean);
            }
        }

        return list;
    }

    private List<SendServer> ProbeAllServers(List<string> urls, int timeoutMs)
    {
        try
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls;
            ServicePointManager.DefaultConnectionLimit = 20;
        }
        catch { }

        List<SendServer> results = new List<SendServer>();
        CountdownEvent cde = new CountdownEvent(urls.Count);

        foreach (string rawUrl in urls)
        {
            string url = rawUrl;
            ThreadPool.QueueUserWorkItem(state =>
            {
                SendServer server = new SendServer();
                server.Url = url;
                try
                {
                    server.HostName = new Uri(url).Host;
                }
                catch
                {
                    server.HostName = url;
                }
                server.MaxDownloads = 10;
                server.MaxExpireSec = 172800;
                server.MaxFileSize = 2684354560L;

                Stopwatch sw = Stopwatch.StartNew();
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url + "/config");
                    req.Method = "GET";
                    req.Timeout = timeoutMs;
                    req.ReadWriteTimeout = timeoutMs;
                    req.UserAgent = "ffsend-gui";

                    using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                    {
                        sw.Stop();
                        server.PingMs = sw.ElapsedMilliseconds;

                        if (res.StatusCode == HttpStatusCode.OK)
                        {
                            using (StreamReader sr = new StreamReader(res.GetResponseStream()))
                            {
                                string json = sr.ReadToEnd();
                                Match mDown = Regex.Match(json, @"""MAX_DOWNLOADS""\s*:\s*(\d+)");
                                if (mDown.Success) server.MaxDownloads = int.Parse(mDown.Groups[1].Value);

                                Match mExp = Regex.Match(json, @"""MAX_EXPIRE_SECONDS""\s*:\s*(\d+)");
                                if (mExp.Success) server.MaxExpireSec = long.Parse(mExp.Groups[1].Value);

                                Match mSize = Regex.Match(json, @"""MAX_FILE_SIZE""\s*:\s*(\d+)");
                                if (mSize.Success) server.MaxFileSize = long.Parse(mSize.Groups[1].Value);

                                server.IsAlive = true;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    server.PingMs = sw.ElapsedMilliseconds;
                    server.IsAlive = false;
                    server.ErrorMessage = ex.Message;
                }
                finally
                {
                    lock (results)
                    {
                        results.Add(server);
                    }
                    cde.Signal();
                }
            });
        }

        cde.Wait(timeoutMs + 500);
        return results;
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

    private void DoUpload()
    {
        string tempZipPath = null;
        string activeServerHostName = "";

        try
        {
            long totalInputSize = CalculateTotalInputSize();

            // STEP 1: Test connection and ping instances BEFORE compression
            if (!this.IsDisposed)
            {
                this.BeginInvoke((Action)(() =>
                {
                    lblStatus.Text = "Sprawdzanie połączenia i test pingu serwerów Send...";
                }));
            }

            List<string> candidateUrls = LoadCandidateUrls();
            List<SendServer> probedServers = ProbeAllServers(candidateUrls, 2500);

            if (isCancelled) return;

            List<SendServer> allAlive = new List<SendServer>();
            long maxLimitAcrossAll = 0;
            foreach (SendServer s in probedServers)
            {
                if (s.IsAlive)
                {
                    allAlive.Add(s);
                    if (s.MaxFileSize > maxLimitAcrossAll) maxLimitAcrossAll = s.MaxFileSize;
                }
            }

            if (allAlive.Count == 0)
            {
                if (!this.IsDisposed)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        lblStatus.Text = "Błąd: Brak połączenia z serwerami Send (sprawdź internet).";
                        lblStatus.ForeColor = Color.Red;
                        progressBar.Visible = false;
                        btnClose.Text = "Zamknij";
                    }));
                }
                return;
            }

            // Check if estimated raw size already exceeds the largest server
            if (totalInputSize > 0 && maxLimitAcrossAll > 0 && totalInputSize > maxLimitAcrossAll)
            {
                if (!this.IsDisposed)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        lblStatus.Text = string.Format("Błąd: Rozmiar plików ({0}) przekracza maksymalny limit serwerów ({1}).",
                            FormatBytes(totalInputSize), FormatBytes(maxLimitAcrossAll));
                        lblStatus.ForeColor = Color.Red;
                        progressBar.Visible = false;
                        btnClose.Text = "Zamknij";
                    }));
                }
                return;
            }

            // Filter alive servers that can handle the estimated size
            List<SendServer> aliveServers = new List<SendServer>();
            foreach (SendServer s in allAlive)
            {
                if (totalInputSize <= 0 || s.MaxFileSize <= 0 || s.MaxFileSize >= totalInputSize)
                {
                    aliveServers.Add(s);
                }
            }
            if (aliveServers.Count == 0) aliveServers.AddRange(allAlive);
            aliveServers.Sort((a, b) => a.PingMs.CompareTo(b.PingMs));

            SendServer selectedServer = aliveServers[0];
            activeServerHostName = selectedServer.HostName;

            // STEP 2: Compression (only executed after verified working connection)
            string targetFileToUpload;
            bool needZip = (fileArgs.Length > 1) || (fileArgs.Length == 1 && Directory.Exists(fileArgs[0]));

            if (needZip)
            {
                if (!this.IsDisposed)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        lblStatus.Text = string.Format("{0} (ping: {1} ms) • Pakowanie ZIP (bez kompresji)...", selectedServer.HostName, selectedServer.PingMs);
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

            // STEP 2.5: Verify ACTUAL packed file size on disk after compression
            long actualPackedSize = 0;
            try
            {
                if (File.Exists(targetFileToUpload))
                {
                    actualPackedSize = new FileInfo(targetFileToUpload).Length;
                }
            }
            catch { }

            // Filter servers that can definitely accept the final packed file size
            List<SendServer> eligibleServers = new List<SendServer>();
            foreach (SendServer s in aliveServers)
            {
                if (actualPackedSize <= 0 || s.MaxFileSize <= 0 || s.MaxFileSize >= actualPackedSize)
                {
                    eligibleServers.Add(s);
                }
            }

            // If none of the initial subset fits, re-evaluate against all alive servers
            if (eligibleServers.Count == 0)
            {
                long biggestLimit = 0;
                foreach (SendServer s in allAlive)
                {
                    if (s.MaxFileSize > biggestLimit) biggestLimit = s.MaxFileSize;
                    if (actualPackedSize <= 0 || s.MaxFileSize <= 0 || s.MaxFileSize >= actualPackedSize)
                    {
                        eligibleServers.Add(s);
                    }
                }

                if (eligibleServers.Count == 0)
                {
                    if (!this.IsDisposed)
                    {
                        this.BeginInvoke((Action)(() =>
                        {
                            string zipNote = needZip ? "paczki ZIP " : "";
                            lblStatus.Text = string.Format("Błąd: Rozmiar {0}({1}) przekracza limit serwerów (maks. {2}).",
                                zipNote, FormatBytes(actualPackedSize), FormatBytes(biggestLimit));
                            lblStatus.ForeColor = Color.Red;
                            progressBar.Visible = false;
                            btnClose.Text = "Zamknij";
                        }));
                    }
                    return;
                }
                eligibleServers.Sort((a, b) => a.PingMs.CompareTo(b.PingMs));
            }

            aliveServers = eligibleServers;

            // STEP 3: Upload with automatic fallback to backup instances
            int finalExitCode = -1;
            string finalStdout = "";
            string finalStderr = "";

            for (int i = 0; i < aliveServers.Count; i++)
            {
                if (isCancelled) return;

                SendServer currentServer = aliveServers[i];
                activeServerHostName = currentServer.HostName;

                if (!this.IsDisposed)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        if (i > 0)
                        {
                            lblStatus.Text = string.Format("Przełączono na zapasowy: {0} ({1} ms) • Wysyłanie...", currentServer.HostName, currentServer.PingMs);
                        }
                        else
                        {
                            lblStatus.Text = string.Format("{0} (ping: {1} ms) • Szyfrowanie i wysyłanie...", currentServer.HostName, currentServer.PingMs);
                        }
                        progressBar.Style = ProgressBarStyle.Marquee;
                    }));
                }

                int targetDownloads = Math.Min(10, currentServer.MaxDownloads > 0 ? currentServer.MaxDownloads : 10);
                long desiredExpireSec = 2L * 86400L;
                long effectiveExpireSec = (currentServer.MaxExpireSec > 0 && currentServer.MaxExpireSec < desiredExpireSec)
                    ? currentServer.MaxExpireSec
                    : desiredExpireSec;
                string expireParam = (effectiveExpireSec >= 86400) ? (effectiveExpireSec / 86400) + "d" : (effectiveExpireSec / 3600) + "h";

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = @"C:\bin\ffsend.exe";
                psi.Arguments = string.Format("upload --host \"{0}\" -f -d {1} -e {2} -c -y \"{3}\"",
                    currentServer.Url, targetDownloads, expireParam, targetFileToUpload);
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
                                        ParseAndReportProgress(currentServer.HostName, line);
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
                                ParseAndReportProgress(currentServer.HostName, line);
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

                // Check if successful
                string extractedUrl = ExtractShareUrl(stdout);
                if (finalExitCode == 0 && !string.IsNullOrEmpty(extractedUrl))
                {
                    shareUrl = extractedUrl;
                    break;
                }

                // If failed and more servers exist, announce fallback and continue
                if (i < aliveServers.Count - 1)
                {
                    SendServer nextServer = aliveServers[i + 1];
                    if (!this.IsDisposed)
                    {
                        this.BeginInvoke((Action)(() =>
                        {
                            lblStatus.Text = string.Format("Błąd na {0}! Przełączanie na zapasowy serwer: {1} ({2} ms)...",
                                currentServer.HostName, nextServer.HostName, nextServer.PingMs);
                        }));
                    }
                    Thread.Sleep(500);
                }
            }

            if (!this.IsDisposed)
            {
                this.BeginInvoke((Action)(() => OnUploadCompleted(activeServerHostName, finalExitCode, finalStdout, finalStderr)));
            }
        }
        catch (Exception ex)
        {
            if (!this.IsDisposed)
            {
                this.BeginInvoke((Action)(() => OnUploadCompleted(activeServerHostName, -99, "", ex.Message)));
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
        isFinished = true;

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
