using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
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
    private bool isFinished = false;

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
        this.ClientSize = new Size(460, 160);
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
        lblTitle.Size = new Size(382, 22);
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
        lblStatus.Size = new Size(382, 20);
        lblStatus.ForeColor = Color.FromArgb(100, 100, 100);
        lblStatus.Text = "Przygotowywanie...";
        lblStatus.AutoEllipsis = true;
        this.Controls.Add(lblStatus);

        progressBar = new ProgressBar();
        progressBar.Location = new Point(16, 70);
        progressBar.Size = new Size(428, 22);
        progressBar.Minimum = 0;
        progressBar.Maximum = 100;
        progressBar.Value = 0;
        progressBar.Style = ProgressBarStyle.Marquee;
        progressBar.MarqueeAnimationSpeed = 30;
        this.Controls.Add(progressBar);

        txtLink = new TextBox();
        txtLink.Location = new Point(16, 70);
        txtLink.Size = new Size(428, 23);
        txtLink.ReadOnly = true;
        txtLink.Visible = false;
        this.Controls.Add(txtLink);

        btnClose = new Button();
        btnClose.Location = new Point(354, 112);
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
        string stdout = "";
        string stderrCombined = "";
        int exitCode = -1;
        string tempZipPath = null;

        try
        {
            string targetFileToUpload;
            bool needZip = (fileArgs.Length > 1) || (fileArgs.Length == 1 && Directory.Exists(fileArgs[0]));

            if (needZip)
            {
                if (!this.IsDisposed)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        lblStatus.Text = "Tworzenie paczki ZIP (bez kompresji)...";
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
                        lblStatus.Text = "Rozpoczynanie wysyłania...";
                    }));
                }
            }
            else
            {
                targetFileToUpload = fileArgs[0];
                if (!this.IsDisposed)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        lblStatus.Text = "Rozpoczynanie wysyłania...";
                    }));
                }
            }

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = @"C:\bin\ffsend.exe";
            psi.Arguments = "upload -f -d 10 -e 2d -c -y \"" + targetFileToUpload + "\"";
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = Encoding.UTF8;

            uploadProcess = new Process();
            uploadProcess.StartInfo = psi;
            uploadProcess.Start();

            StringBuilder sbErr = new StringBuilder();

            // Background reader for real-time stderr progress updates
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
                                    ParseAndReportProgress(line);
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
                            ParseAndReportProgress(line);
                        }
                    }
                }
                catch { }
            });
            errThread.IsBackground = true;
            errThread.Start();

            stdout = uploadProcess.StandardOutput.ReadToEnd();
            uploadProcess.WaitForExit();
            errThread.Join(2000);

            stderrCombined = sbErr.ToString();
            exitCode = uploadProcess.ExitCode;
        }
        catch (Exception ex)
        {
            stderrCombined = ex.Message;
            exitCode = -99;
        }
        finally
        {
            if (!string.IsNullOrEmpty(tempZipPath) && File.Exists(tempZipPath))
            {
                try { File.Delete(tempZipPath); } catch { }
            }
        }

        if (!this.IsDisposed)
        {
            try
            {
                this.BeginInvoke((Action)(() => OnUploadCompleted(exitCode, stdout, stderrCombined)));
            }
            catch { }
        }
    }

    private void ParseAndReportProgress(string line)
    {
        // Example: Encrypt & Upload 583.85 KB / 5.00 MB [==>----------------] 11.40 % 1.37 MB/s 3s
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

                string statusText = string.Format("{0} / {1} ({2}%)", up, total, intPct);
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

    private void OnUploadCompleted(int exitCode, string stdout, string stderr)
    {
        isFinished = true;

        if (exitCode == 0)
        {
            string[] lines = stdout.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string l in lines)
            {
                string t = l.Trim();
                if (t.StartsWith("http://") || t.StartsWith("https://"))
                {
                    shareUrl = t;
                    break;
                }
            }

            if (!string.IsNullOrEmpty(shareUrl))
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
            }

            lblStatus.Text = "✓ Gotowe! Link skopiowany do schowka.";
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
        this.Close();
    }

    private void UploadForm_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (!isFinished && uploadProcess != null && !uploadProcess.HasExited)
        {
            try { uploadProcess.Kill(); } catch { }
        }
    }
}