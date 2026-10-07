using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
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
        this.ClientSize = new Size(430, 160);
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
        lblTitle.Size = new Size(350, 22);
        lblTitle.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        lblTitle.AutoEllipsis = true;

        if (fileArgs == null || fileArgs.Length == 0)
        {
            lblTitle.Text = "Nie wybrano pliku";
        }
        else if (fileArgs.Length == 1)
        {
            lblTitle.Text = Path.GetFileName(fileArgs[0]);
        }
        else
        {
            lblTitle.Text = string.Format("Wybrano {0} plików (archiwum)", fileArgs.Length);
        }
        this.Controls.Add(lblTitle);

        lblStatus = new Label();
        lblStatus.Location = new Point(62, 38);
        lblStatus.Size = new Size(350, 20);
        lblStatus.ForeColor = Color.FromArgb(100, 100, 100);
        lblStatus.Text = "Szyfrowanie i wysyłanie na Send...";
        this.Controls.Add(lblStatus);

        progressBar = new ProgressBar();
        progressBar.Location = new Point(16, 70);
        progressBar.Size = new Size(398, 22);
        progressBar.Style = ProgressBarStyle.Marquee;
        progressBar.MarqueeAnimationSpeed = 30;
        this.Controls.Add(progressBar);

        txtLink = new TextBox();
        txtLink.Location = new Point(16, 70);
        txtLink.Size = new Size(398, 23);
        txtLink.ReadOnly = true;
        txtLink.Visible = false;
        this.Controls.Add(txtLink);

        btnClose = new Button();
        btnClose.Location = new Point(324, 112);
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

    private void DoUpload()
    {
        string stdout = "";
        string stderr = "";
        int exitCode = -1;

        try
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = @"C:\bin\ffsend.exe";

            StringBuilder sbArgs = new StringBuilder("upload -c -y");
            foreach (string arg in fileArgs)
            {
                sbArgs.Append(" \"").Append(arg).Append("\"");
            }
            psi.Arguments = sbArgs.ToString();
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = Encoding.UTF8;

            uploadProcess = new Process();
            uploadProcess.StartInfo = psi;
            uploadProcess.Start();

            StringBuilder sbOut = new StringBuilder();
            StringBuilder sbErr = new StringBuilder();

            uploadProcess.OutputDataReceived += (s, ev) => { if (ev.Data != null) sbOut.AppendLine(ev.Data); };
            uploadProcess.ErrorDataReceived += (s, ev) => { if (ev.Data != null) sbErr.AppendLine(ev.Data); };

            uploadProcess.BeginOutputReadLine();
            uploadProcess.BeginErrorReadLine();

            uploadProcess.WaitForExit();

            stdout = sbOut.ToString();
            stderr = sbErr.ToString();
            exitCode = uploadProcess.ExitCode;
        }
        catch (Exception ex)
        {
            stderr = ex.Message;
            exitCode = -99;
        }

        if (!this.IsDisposed)
        {
            try
            {
                this.BeginInvoke((Action)(() => OnUploadCompleted(exitCode, stdout, stderr)));
            }
            catch { }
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