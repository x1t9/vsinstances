using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VSLauncher
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            // Force modern TLS 1.2 / TLS 1.3 for Microsoft update endpoints
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288 | SecurityProtocolType.Tls12;
                ServicePointManager.ServerCertificateValidationCallback = (sender, cert, chain, sslPolicyErrors) => true;
            }
            catch { }

            // Ensure running as Administrator
            if (!IsAdministrator())
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = Application.ExecutablePath,
                        UseShellExecute = true,
                        Verb = "runas"
                    };
                    Process.Start(psi);
                    return;
                }
                catch
                {
                    MessageBox.Show(
                        "Administrator privileges are required to run VS Launcher.\nPlease approve the administrator prompt to continue.",
                        "Elevation Required",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning
                    );
                    return;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            MainForm mainForm;
            try
            {
                mainForm = new MainForm();
            }
            catch (IOException ex)
            {
                MessageBox.Show("Could not prepare isolated VS Code data: " + ex.Message, "Startup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            catch (UnauthorizedAccessException ex)
            {
                MessageBox.Show("Could not prepare isolated VS Code data: " + ex.Message, "Startup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            catch (System.Security.SecurityException ex)
            {
                MessageBox.Show("Could not prepare isolated VS Code data: " + ex.Message, "Startup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            Application.Run(mainForm);
        }

        private static bool IsAdministrator()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                WindowsPrincipal principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
        }
    }

    public class InstanceInfo
    {
        public string Name { get; set; }
        public string DirectoryPath { get; set; }
        public string CoreMode { get; set; } // "Shared Core" or "Separate VS Code"
        public string ExtensionMode { get; set; }
        public string BatPath { get; set; }
        public string JsonPath { get; set; }
        public long UserDataSize { get; set; }
        public long ExtensionsSize { get; set; }
        public DateTime LastModified { get; set; }

        public InstanceInfo()
        {
            UserDataSize = -1;
            ExtensionsSize = -1;
        }

        public override string ToString()
        {
            return Name;
        }
    }

    public class MainForm : Form
    {
        private string rootDir;
        private string vscodeDir;
        private string codeExePath;
        private string sharedExtDir;

        private string currentVersion = null;
        private string latestVersion = null;
        private string latestDownloadUrl = null;
        private string coreDiskSizeStr = "Calculating...";
        private int coreExtensionCount = 0;
        private bool isCheckingUpdate = false;
        private bool isBusy = false;

        // Header controls
        private Label lblTitle;
        private Label lblSubtitle;
        private Panel pnlHeaderLeft;
        private Panel pnlHeaderRight;
        private Label lblCoreTitle;
        private Label lblCoreDetails;
        private Button btnOpenMain;
        private Button btnUpdate;

        // Instance list controls
        private ListView lvInstances;
        private Button btnLaunch;
        private Button btnOpenFolder;
        private Button btnShortcut;
        private Button btnDelete;
        private Button btnRefresh;
        private Button btnRename;

        // Create Instance controls
        private TextBox txtNewName;
        private RadioButton rbTypeSharedExt;
        private RadioButton rbTypeSharedEmpty;
        private RadioButton rbTypeSeparate;
        private CheckBox chkLaunchNow;
        private CheckBox chkCreateShortcut;
        private Button btnCreate;

        // Status controls
        private StatusStrip statusStrip;
        private ToolStripStatusLabel lblStatus;
        private ToolStripProgressBar progressBar;
        private ToolStripStatusLabel lblRoot;
        private ToolStripStatusLabel lblAbout;

        private Icon appIcon;

        public MainForm()
        {
            rootDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            vscodeDir = Path.Combine(rootDir, "vscode");
            codeExePath = Path.Combine(vscodeDir, "Code.exe");
            sharedExtDir = Path.Combine(rootDir, "extensions");

            PrepareIsolatedUserData();

            InitializeUI();
            LoadIcon();
            RefreshCoreHeaderStats();
            RefreshInstances();

            // Background tasks: calculate core disk size and check online version
            CalculateCoreStatsAsync();
            CheckOnlineVersion(false);
        }

        private void InitializeUI()
        {
            this.Text = "VS Launcher v1.6.0 (Administrator)";
            this.Size = new Size(930, 550);
            this.MinimumSize = new Size(840, 480);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
            this.BackColor = Color.FromArgb(246, 247, 249);

            // Header Panel (Black background)
            Panel pnlHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 62,
                BackColor = Color.FromArgb(30, 30, 30),
                Padding = new Padding(14, 0, 14, 0)
            };

            // Header Left: App Title and Subtitle
            pnlHeaderLeft = new Panel
            {
                Dock = DockStyle.Left,
                Width = 240,
                BackColor = Color.FromArgb(30, 30, 30)
            };

            lblTitle = new Label
            {
                Text = "VS Launcher v1.6.0",
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 13F, FontStyle.Bold),
                Location = new Point(0, 9),
                AutoSize = true
            };

            lblSubtitle = new Label
            {
                Text = "Portable Multi-Instance Manager",
                ForeColor = Color.FromArgb(160, 160, 160),
                Font = new Font("Segoe UI", 8F),
                Location = new Point(2, 34),
                AutoSize = true
            };

            pnlHeaderLeft.Controls.Add(lblTitle);
            pnlHeaderLeft.Controls.Add(lblSubtitle);

            // Header Right: Floating summary details & actions
            pnlHeaderRight = new Panel
            {
                Dock = DockStyle.Right,
                Width = 630,
                BackColor = Color.FromArgb(30, 30, 30)
            };

            // Buttons pinned to the right
            btnUpdate = new Button
            {
                Text = "🔄 Update",
                ForeColor = Color.White,
                BackColor = Color.FromArgb(55, 55, 55),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(526, 15),
                Size = new Size(96, 30),
                Cursor = Cursors.Hand
            };
            btnUpdate.FlatAppearance.BorderSize = 0;
            btnUpdate.Click += (s, e) => HandleUpdateOrInstallClick();

            btnOpenMain = new Button
            {
                Text = "▶ Open Main",
                ForeColor = Color.White,
                BackColor = Color.FromArgb(0, 122, 204),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(426, 15),
                Size = new Size(94, 30),
                Cursor = Cursors.Hand
            };
            btnOpenMain.FlatAppearance.BorderSize = 0;
            btnOpenMain.Click += (s, e) => LaunchMainVSCode();

            // Floating right text summary
            lblCoreTitle = new Label
            {
                Text = "VS Code Core: Detecting...",
                ForeColor = Color.FromArgb(78, 201, 176),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Location = new Point(0, 9),
                Size = new Size(418, 20),
                TextAlign = ContentAlignment.MiddleRight
            };

            lblCoreDetails = new Label
            {
                Text = "Checking extensions and size...",
                ForeColor = Color.FromArgb(170, 170, 170), // Slightly grey text as summary
                Font = new Font("Segoe UI", 8.25F, FontStyle.Regular),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Location = new Point(0, 31),
                Size = new Size(418, 18),
                TextAlign = ContentAlignment.MiddleRight
            };

            pnlHeaderRight.Controls.Add(lblCoreTitle);
            pnlHeaderRight.Controls.Add(lblCoreDetails);
            pnlHeaderRight.Controls.Add(btnOpenMain);
            pnlHeaderRight.Controls.Add(btnUpdate);

            pnlHeader.Controls.Add(pnlHeaderLeft);
            pnlHeader.Controls.Add(pnlHeaderRight);
            this.Controls.Add(pnlHeader);

            // Status Strip
            statusStrip = new StatusStrip { BackColor = Color.FromArgb(238, 239, 242), ShowItemToolTips = true };
            lblStatus = new ToolStripStatusLabel { Text = "Ready", Spring = false };
            progressBar = new ToolStripProgressBar { Visible = false, Width = 130, Height = 14 };
            lblRoot = new ToolStripStatusLabel { Text = rootDir, Spring = true, TextAlign = ContentAlignment.MiddleRight, ForeColor = Color.Gray };
            lblAbout = new ToolStripStatusLabel
            {
                Text = "(i)",
                IsLink = true,
                ToolTipText = "Vibe coded by x1t9",
                ForeColor = Color.FromArgb(0, 102, 204),
                Padding = new Padding(6, 0, 4, 0)
            };
            lblAbout.Click += (s, e) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo("https://github.com/x1t9/vsinstances") { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Could not open the VS Launcher repository: " + ex.Message, "Open Repository", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            statusStrip.Items.AddRange(new ToolStripItem[] { lblStatus, progressBar, lblRoot, lblAbout });
            this.Controls.Add(statusStrip);

            // Main Content Area
            Panel pnlMain = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 10, 10, 6)
            };
            this.Controls.Add(pnlMain);
            pnlMain.BringToFront();

            // Right Panel (Compact New Instance)
            Panel pnlRight = new Panel
            {
                Dock = DockStyle.Right,
                Width = 295,
                Padding = new Padding(6, 0, 0, 0)
            };
            pnlMain.Controls.Add(pnlRight);

            GroupBox gbCreate = new GroupBox
            {
                Text = " New Instance ",
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(30, 30, 30),
                Padding = new Padding(10, 8, 10, 8)
            };
            pnlRight.Controls.Add(gbCreate);

            Panel pnlCreateContent = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular)
            };
            gbCreate.Controls.Add(pnlCreateContent);

            int y = 4;
            Label lblNamePrompt = new Label
            {
                Text = "Instance Name:",
                Location = new Point(2, y),
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold)
            };
            pnlCreateContent.Controls.Add(lblNamePrompt);
            y += 18;

            txtNewName = new TextBox
            {
                Location = new Point(2, y),
                Size = new Size(255, 23),
                Font = new Font("Segoe UI", 9F, FontStyle.Regular)
            };
            pnlCreateContent.Controls.Add(txtNewName);
            y += 28;

            GroupBox gbInstanceType = new GroupBox
            {
                Text = "Instance Type",
                Location = new Point(2, y),
                Size = new Size(255, 146),
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 102, 204)
            };
            pnlCreateContent.Controls.Add(gbInstanceType);

            rbTypeSharedExt = new RadioButton
            {
                Text = "Shared core + shared extensions",
                Location = new Point(8, 18),
                AutoSize = true,
                Checked = true,
                Font = new Font("Segoe UI", 8F, FontStyle.Regular),
                ForeColor = Color.FromArgb(30, 30, 30)
            };
            Label lblDescSharedExt = new Label
            {
                Text = "Links core; uses the shared extensions folder.",
                Location = new Point(24, 34),
                AutoSize = true,
                ForeColor = Color.FromArgb(120, 120, 120),
                Font = new Font("Segoe UI", 7.5F)
            };

            rbTypeSharedEmpty = new RadioButton
            {
                Text = "Shared core + empty extensions",
                Location = new Point(8, 56),
                AutoSize = true,
                Font = new Font("Segoe UI", 8F, FontStyle.Regular),
                ForeColor = Color.FromArgb(30, 30, 30)
            };
            Label lblDescSharedEmpty = new Label
            {
                Text = "Links core; each instance starts with no extensions.",
                Location = new Point(24, 72),
                AutoSize = true,
                ForeColor = Color.FromArgb(120, 120, 120),
                Font = new Font("Segoe UI", 7.5F)
            };

            rbTypeSeparate = new RadioButton
            {
                Text = "Fully separate (copy main)",
                Location = new Point(8, 94),
                AutoSize = true,
                Font = new Font("Segoe UI", 8F, FontStyle.Regular),
                ForeColor = Color.FromArgb(30, 30, 30)
            };
            Label lblDescSeparate = new Label
            {
                Text = "Copies core, extensions, and settings. No sharing.",
                Location = new Point(24, 110),
                AutoSize = true,
                ForeColor = Color.FromArgb(120, 120, 120),
                Font = new Font("Segoe UI", 7.5F)
            };

            gbInstanceType.Controls.Add(rbTypeSharedExt);
            gbInstanceType.Controls.Add(lblDescSharedExt);
            gbInstanceType.Controls.Add(rbTypeSharedEmpty);
            gbInstanceType.Controls.Add(lblDescSharedEmpty);
            gbInstanceType.Controls.Add(rbTypeSeparate);
            gbInstanceType.Controls.Add(lblDescSeparate);

            y += 152;

            chkLaunchNow = new CheckBox
            {
                Text = "Launch on creation",
                Checked = true,
                Location = new Point(4, y),
                AutoSize = true
            };
            pnlCreateContent.Controls.Add(chkLaunchNow);
            y += 20;

            chkCreateShortcut = new CheckBox
            {
                Text = "Create Desktop shortcut",
                Checked = false,
                Location = new Point(4, y),
                AutoSize = true
            };
            pnlCreateContent.Controls.Add(chkCreateShortcut);
            y += 26;

            btnCreate = new Button
            {
                Text = "➕ Create Instance",
                BackColor = Color.FromArgb(0, 122, 204),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Location = new Point(2, y),
                Size = new Size(255, 32),
                Cursor = Cursors.Hand
            };
            btnCreate.FlatAppearance.BorderSize = 0;
            btnCreate.Click += (s, e) => CreateInstance();
            pnlCreateContent.Controls.Add(btnCreate);

            // Left Panel (Instances List & Management)
            Panel pnlLeft = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 0, 6, 0)
            };
            pnlMain.Controls.Add(pnlLeft);

            GroupBox gbInstances = new GroupBox
            {
                Text = " Instances ",
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(30, 30, 30),
                Padding = new Padding(8, 6, 8, 8)
            };
            pnlLeft.Controls.Add(gbInstances);

            // Action buttons row below list
            Panel pnlListActions = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 68,
                Padding = new Padding(0, 4, 0, 0)
            };
            gbInstances.Controls.Add(pnlListActions);

            btnLaunch = new Button
            {
                Text = "▶ Launch",
                BackColor = Color.FromArgb(46, 125, 50),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Size = new Size(95, 30),
                Location = new Point(0, 4),
                Cursor = Cursors.Hand
            };
            btnLaunch.FlatAppearance.BorderSize = 0;
            btnLaunch.Click += (s, e) => LaunchSelectedInstance();

            btnOpenFolder = new Button
            {
                Text = "📁 Folder",
                Size = new Size(80, 30),
                Location = new Point(100, 4),
                FlatStyle = FlatStyle.System,
                Cursor = Cursors.Hand
            };
            btnOpenFolder.Click += (s, e) => OpenSelectedFolder();

            btnShortcut = new Button
            {
                Text = "🔗 Shortcut",
                Size = new Size(90, 30),
                Location = new Point(185, 4),
                FlatStyle = FlatStyle.System,
                Cursor = Cursors.Hand
            };
            btnShortcut.Click += (s, e) => CreateSelectedShortcut();

            btnDelete = new Button
            {
                Text = "🗑️ Delete",
                Size = new Size(75, 30),
                Location = new Point(280, 4),
                FlatStyle = FlatStyle.System,
                Cursor = Cursors.Hand
            };
            btnDelete.Click += (s, e) => DeleteSelectedInstance();

            btnRefresh = new Button
            {
                Text = "↻ Refresh",
                Size = new Size(75, 30),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(480, 4),
                FlatStyle = FlatStyle.System,
                Cursor = Cursors.Hand
            };
            btnRefresh.Click += (s, e) =>
            {
                CalculateCoreStatsAsync();
                RefreshInstances();
                CheckOnlineVersion(true);
            };

            btnRename = new Button
            {
                Text = "Rename Selected",
                Size = new Size(125, 28),
                Location = new Point(0, 36),
                FlatStyle = FlatStyle.System,
                Cursor = Cursors.Hand
            };
            btnRename.Click += (s, e) => RenameSelectedInstance();

            pnlListActions.Controls.AddRange(new Control[] {
                btnLaunch, btnOpenFolder, btnShortcut, btnDelete, btnRefresh,
                btnRename
            });

            // Compact ListView
            lvInstances = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                MultiSelect = false,
                HideSelection = false,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular)
            };
            lvInstances.Columns.Add("Name", 125);
            lvInstances.Columns.Add("VS Code Core", 130);
            lvInstances.Columns.Add("User Data", 80);
            lvInstances.Columns.Add("Ext Size", 75);
            lvInstances.Columns.Add("Last Modified", 115);

            lvInstances.DoubleClick += (s, e) => LaunchSelectedInstance();
            lvInstances.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { LaunchSelectedInstance(); e.Handled = true; }
                else if (e.KeyCode == Keys.F5) { RefreshInstances(); e.Handled = true; }
                else if (e.KeyCode == Keys.Delete) { DeleteSelectedInstance(); e.Handled = true; }
            };

            gbInstances.Controls.Add(lvInstances);
            lvInstances.BringToFront();
        }

        private void LoadIcon()
        {
            try
            {
                if (File.Exists(Path.Combine(rootDir, "app.ico")))
                {
                    appIcon = new Icon(Path.Combine(rootDir, "app.ico"));
                    this.Icon = appIcon;
                }
                else if (File.Exists(codeExePath))
                {
                    appIcon = Icon.ExtractAssociatedIcon(codeExePath);
                    this.Icon = appIcon;
                }
            }
            catch { }
        }

        private void CalculateCoreStatsAsync()
        {
            Task.Run(() =>
            {
                if (File.Exists(codeExePath))
                {
                    // Count extensions
                    int count = 0;
                    if (Directory.Exists(sharedExtDir))
                    {
                        try
                        {
                            count = Directory.GetDirectories(sharedExtDir).Length;
                        }
                        catch { }
                    }
                    coreExtensionCount = count;

                    // Calculate total size of vscode folder
                    long totalBytes = 0;
                    try
                    {
                        foreach (string file in Directory.EnumerateFiles(vscodeDir, "*.*", SearchOption.AllDirectories))
                        {
                            try { totalBytes += new FileInfo(file).Length; } catch { }
                        }
                    }
                    catch { }

                    coreDiskSizeStr = FormatBytes(totalBytes);
                }
                else
                {
                    coreExtensionCount = 0;
                    coreDiskSizeStr = "0 B";
                }

                if (!this.IsDisposed && this.IsHandleCreated)
                {
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        RefreshCoreHeaderStats();
                    });
                }
            });
        }

        public void RefreshCoreHeaderStats()
        {
            if (File.Exists(codeExePath))
            {
                try
                {
                    FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(codeExePath);
                    currentVersion = fvi.ProductVersion ?? fvi.FileVersion ?? "Installed";
                }
                catch
                {
                    currentVersion = "Installed";
                }

                btnOpenMain.Visible = true;
                btnOpenMain.Enabled = true;
                btnOpenMain.Location = new Point(426, 15);
                btnUpdate.Location = new Point(526, 15);
                btnUpdate.Size = new Size(96, 30);
                lblCoreTitle.Size = new Size(418, 20);
                lblCoreDetails.Size = new Size(418, 18);

                // Update status indicator
                string statusText = "";
                Color titleColor = Color.FromArgb(78, 201, 176);

                if (!string.IsNullOrEmpty(latestVersion))
                {
                    if (currentVersion.Equals(latestVersion, StringComparison.OrdinalIgnoreCase))
                    {
                        statusText = "● Up to date";
                        titleColor = Color.FromArgb(78, 201, 176);
                        btnUpdate.Text = "🔄 Update";
                        btnUpdate.BackColor = Color.FromArgb(55, 55, 55);
                    }
                    else
                    {
                        statusText = string.Format("● Update Available: v{0}", latestVersion);
                        titleColor = Color.FromArgb(255, 215, 0); // Gold
                        btnUpdate.Text = "🔄 Update Now";
                        btnUpdate.BackColor = Color.FromArgb(0, 122, 204);
                    }
                }
                else
                {
                    statusText = isCheckingUpdate ? "● Checking update..." : "● Installed";
                    titleColor = Color.FromArgb(78, 201, 176);
                    btnUpdate.Text = "🔄 Update";
                    btnUpdate.BackColor = Color.FromArgb(55, 55, 55);
                }

                lblCoreTitle.Text = string.Format("VS Code v{0}  {1}", currentVersion, statusText);
                lblCoreTitle.ForeColor = titleColor;

                // Slightly grey text as summary: extensions count & size from hard drive
                lblCoreDetails.Text = string.Format("Extensions: {0} installed  •  Size: {1}", coreExtensionCount, coreDiskSizeStr);
                lblCoreDetails.ForeColor = Color.FromArgb(175, 175, 175);
            }
            else
            {
                currentVersion = null;
                btnOpenMain.Visible = false;

                lblCoreTitle.Text = "VS Code Core: Not Installed";
                lblCoreTitle.ForeColor = Color.FromArgb(240, 160, 40);

                lblCoreDetails.Text = "Portable installation missing in vscode\\ folder";
                lblCoreDetails.ForeColor = Color.FromArgb(170, 170, 170);

                // Adjust Install button position & styling
                btnUpdate.Text = "⬇ Install VS Code";
                btnUpdate.BackColor = Color.FromArgb(46, 125, 50); // Green
                btnUpdate.Size = new Size(136, 30);
                btnUpdate.Location = new Point(486, 15);
                lblCoreTitle.Size = new Size(478, 20);
                lblCoreDetails.Size = new Size(478, 18);
            }
        }

        private void CheckOnlineVersion(bool showPromptIfLatest)
        {
            if (isCheckingUpdate || isBusy) return;
            isCheckingUpdate = true;
            RefreshCoreHeaderStats();

            Task.Run(() =>
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288 | SecurityProtocolType.Tls12;
                    string updateUrl = "https://update.code.visualstudio.com/latest/win32-x64-archive/stable";
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(updateUrl);
                    req.Method = "HEAD";
                    req.AllowAutoRedirect = false;
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) VS-Launcher";
                    req.Timeout = 10000;

                    string loc = "";
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        loc = resp.GetResponseHeader("Location");
                    }

                    if (!string.IsNullOrEmpty(loc))
                    {
                        latestDownloadUrl = loc;
                        Match m = Regex.Match(loc, @"VSCode-win32-x64-([0-9.]+)\.zip", RegexOptions.IgnoreCase);
                        if (m.Success)
                        {
                            latestVersion = m.Groups[1].Value;
                        }
                    }

                    this.Invoke((MethodInvoker)delegate
                    {
                        isCheckingUpdate = false;
                        RefreshCoreHeaderStats();

                        if (showPromptIfLatest && File.Exists(codeExePath))
                        {
                            if (currentVersion != null && currentVersion.Equals(latestVersion, StringComparison.OrdinalIgnoreCase))
                            {
                                MessageBox.Show(string.Format("Your portable VS Code core is already up-to-date (v{0}).", currentVersion), "Up to Date", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }
                        }
                    });
                }
                catch (Exception ex)
                {
                    this.Invoke((MethodInvoker)delegate
                    {
                        isCheckingUpdate = false;
                        RefreshCoreHeaderStats();
                        if (showPromptIfLatest)
                        {
                            MessageBox.Show("Could not check for online updates: " + ex.Message, "Check Failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    });
                }
            });
        }

        public void RefreshInstances()
        {
            lvInstances.Items.Clear();

            if (!Directory.Exists(rootDir)) return;

            string[] dirs = Directory.GetDirectories(rootDir);
            int count = 0;
            int nextIndex = 1;

            List<InstanceInfo> instances = new List<InstanceInfo>();
            List<string> layoutErrors = new List<string>();

            foreach (string dir in dirs)
            {
                string dirName = Path.GetFileName(dir);
                string lower = dirName.ToLowerInvariant();
                if (lower == "vscode" || lower == "_template" || lower.StartsWith(".") || lower == "$recycle.bin" || lower == "vscode_update_temp")
                    continue;

                string batPath = Path.Combine(dir, "launch.bat");
                string jsonPath = Path.Combine(dir, "instance.json");

                bool hasBat = File.Exists(batPath);
                bool hasJson = File.Exists(jsonPath);

                if (!hasBat && !hasJson) continue;

                count++;
                if (lower.StartsWith("instance"))
                {
                    int idx;
                    if (int.TryParse(lower.Substring(8), out idx) && idx >= nextIndex)
                        nextIndex = idx + 1;
                }

                string instanceName = dirName;
                string detectedJsonMode = "shared";
                string coreMode = "Shared Core";
                string detectedCoreMode = "shared";
                string batContent = hasBat ? ReadAllTextSafe(batPath) : null;

                if (hasJson)
                {
                    try
                    {
                        string json = File.ReadAllText(jsonPath);
                        Match nameMatch = Regex.Match(json, "\"name\"\\s*:\\s*\"([^\"\\\\]*)\"");
                        if (nameMatch.Success && !string.IsNullOrWhiteSpace(nameMatch.Groups[1].Value))
                            instanceName = nameMatch.Groups[1].Value;

                        if (Regex.IsMatch(json, "\"coreMode\"\\s*:\\s*\"separate\"", RegexOptions.IgnoreCase))
                        {
                            coreMode = "Separate VS Code";
                            detectedCoreMode = "separate";
                        }

                        if (json.Contains("\"isolated-copy\"")) detectedJsonMode = "isolated-copy";
                        else if (json.Contains("\"isolated-empty\"")) detectedJsonMode = "isolated-empty";
                        else if (json.Contains("\"isolated\"")) detectedJsonMode = "isolated";
                        else if (json.Contains("\"shared\"")) detectedJsonMode = "shared";
                    }
                    catch { }
                }
                else if (hasBat)
                {
                    detectedJsonMode = IsSharedExtensionsScript(batContent) ? "shared" : "isolated-empty";
                    try
                    {
                        string genJson = string.Format("{{\r\n  \"name\": \"{0}\",\r\n  \"extensionMode\": \"{1}\",\r\n  \"createdAt\": \"{2}\"\r\n}}\r\n",
                            dirName, detectedJsonMode, DateTime.UtcNow.ToString("o"));
                        File.WriteAllText(jsonPath, genJson);
                        hasJson = true;
                    }
                    catch { }
                }

                string extMode = ExtensionModeLabel(detectedJsonMode);
                bool useSharedExtensions = IsSharedExtensionsMode(detectedJsonMode);
                try
                {
                    EnsureInstancePortableLayout(dir, detectedJsonMode, detectedCoreMode);
                }
                catch (Exception ex)
                {
                    layoutErrors.Add(dirName + ": " + ex.Message);
                }

                string canonicalBat = BuildLaunchScript(useSharedExtensions);

                try
                {
                    if (!hasBat || !ScriptUsesExpectedIsolation(batContent, useSharedExtensions))
                    {
                        File.WriteAllText(batPath, canonicalBat, new UTF8Encoding(false));
                        batContent = canonicalBat;
                        hasBat = true;
                    }
                }
                catch { }

                DateTime lastMod = Directory.GetLastWriteTime(dir);

                InstanceInfo info = new InstanceInfo
                {
                    Name = instanceName,
                    DirectoryPath = dir,
                    CoreMode = coreMode,
                    ExtensionMode = extMode,
                    BatPath = batPath,
                    JsonPath = jsonPath,
                    LastModified = lastMod
                };
                instances.Add(info);

                ListViewItem item = new ListViewItem(info.Name);
                item.SubItems.Add(info.CoreMode);
                item.SubItems.Add("...");
                item.SubItems.Add("...");
                item.SubItems.Add(info.LastModified.ToString("yyyy-MM-dd HH:mm"));
                item.Tag = info;

                lvInstances.Items.Add(item);
            }

            txtNewName.Text = "instance" + nextIndex;
            lblStatus.Text = string.Format("{0} instance(s) found.", count);

            Task.Run(() => CalculateSizes(instances));

            if (layoutErrors.Count > 0)
            {
                lblStatus.Text = "Some instance files could not be prepared.";
                MessageBox.Show("Could not prepare these portable instance folders:\r\n\r\n"
                    + string.Join("\r\n", layoutErrors.ToArray()),
                    "Instance Setup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void CalculateSizes(List<InstanceInfo> instances)
        {
            foreach (var inst in instances)
            {
                long udSize = 0;
                string udDir = Path.Combine(inst.DirectoryPath, "data", "user-data");
                if (Directory.Exists(udDir))
                    udSize = GetDirectorySize(udDir);

                long extSize = 0;
                string localExtDir = Path.Combine(inst.DirectoryPath, "data", "extensions");
                if (Directory.Exists(localExtDir))
                    extSize = GetDirectorySize(localExtDir);
                else if (inst.ExtensionMode.StartsWith("Shared"))
                {
                    extSize = -2;
                }

                if (!this.IsDisposed && this.IsHandleCreated)
                {
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        foreach (ListViewItem item in lvInstances.Items)
                        {
                            if (item.Tag == inst)
                            {
                                item.SubItems[2].Text = FormatBytes(udSize);
                                item.SubItems[3].Text = (extSize == -2) ? "Shared" : FormatBytes(extSize);
                                break;
                            }
                        }
                    });
                }
            }
        }

        private long GetDirectorySize(string path)
        {
            long size = 0;
            try
            {
                var files = Directory.EnumerateFiles(path, "*.*", SearchOption.AllDirectories);
                foreach (var f in files)
                {
                    try { size += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return size;
        }

        private string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 B";
            string[] suffixes = { "B", "KB", "MB", "GB" };
            int i = 0;
            double d = bytes;
            while (d >= 1024 && i < suffixes.Length - 1)
            {
                d /= 1024;
                i++;
            }
            return string.Format("{0:0.#} {1}", d, suffixes[i]);
        }

        private void LaunchMainVSCode()
        {
            if (!File.Exists(codeExePath))
            {
                DialogResult dr = MessageBox.Show("VS Code core not found. Would you like to download and install it now?", "VS Code Missing", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (dr == DialogResult.Yes)
                {
                    DownloadAndSetupVSCode();
                }
                return;
            }

            try
            {
                EnsureIsolatedVSCodeDataReady();
                string mainUserData = Path.Combine(rootDir, "user-data");
                LaunchVSCodeProfile(codeExePath, vscodeDir, mainUserData, sharedExtDir);
                lblStatus.Text = "Main VS Code launched.";
            }
            catch (Exception ex)
            {
                MessageBox.Show("Failed to launch main VS Code: " + ex.Message, "Launch Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LaunchSelectedInstance()
        {
            if (lvInstances.SelectedItems.Count == 0)
            {
                MessageBox.Show("Please select an instance to launch.", "No Selection", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!File.Exists(codeExePath))
            {
                DialogResult dr = MessageBox.Show("VS Code core executable not found in vscode\\Code.exe.\n\nWould you like to download and setup core VS Code now?", "Core Missing", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (dr == DialogResult.Yes)
                {
                    DownloadAndSetupVSCode();
                }
                return;
            }

            InstanceInfo info = lvInstances.SelectedItems[0].Tag as InstanceInfo;
            if (info == null || !File.Exists(info.BatPath))
            {
                MessageBox.Show("Launcher script not found for this instance.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                EnsureIsolatedVSCodeDataReady();
                EnsureInstancePortableLayout(info.DirectoryPath, info.ExtensionMode, info.CoreMode == "Separate VS Code" ? "separate" : "shared");
                bool useSharedExtensions = info.ExtensionMode == "Shared";
                string userDataDir = Path.Combine(info.DirectoryPath, "data", "user-data");
                string extensionsDir = useSharedExtensions
                    ? sharedExtDir
                    : Path.Combine(info.DirectoryPath, "data", "extensions");

                string canonicalBat = BuildLaunchScript(useSharedExtensions);
                string currentBat = ReadAllTextSafe(info.BatPath);
                if (!ScriptUsesExpectedIsolation(currentBat, useSharedExtensions))
                    File.WriteAllText(info.BatPath, canonicalBat, new UTF8Encoding(false));

                LaunchVSCodeProfile(Path.Combine(info.DirectoryPath, "Code.exe"), info.DirectoryPath, userDataDir, extensionsDir);
                lblStatus.Text = string.Format("Launched: {0}", info.Name);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Failed to launch instance: " + ex.Message, "Launch Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenSelectedFolder()
        {
            if (lvInstances.SelectedItems.Count == 0) return;
            InstanceInfo info = lvInstances.SelectedItems[0].Tag as InstanceInfo;
            if (info != null && Directory.Exists(info.DirectoryPath))
            {
                Process.Start("explorer.exe", info.DirectoryPath);
            }
        }

        private void CreateSelectedShortcut()
        {
            if (lvInstances.SelectedItems.Count == 0)
            {
                MessageBox.Show("Please select an instance to create a shortcut.", "No Selection", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            InstanceInfo info = lvInstances.SelectedItems[0].Tag as InstanceInfo;
            if (info != null)
            {
                CreateShortcutForInstance(info.Name, info.BatPath, info.DirectoryPath);
                MessageBox.Show(string.Format("Shortcut created on Desktop for '{0}'!", info.Name), "Shortcut Created", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void DeleteSelectedInstance()
        {
            if (lvInstances.SelectedItems.Count == 0) return;
            InstanceInfo info = lvInstances.SelectedItems[0].Tag as InstanceInfo;
            if (info == null) return;

            DialogResult res = MessageBox.Show(
                string.Format("Are you sure you want to permanently delete instance '{0}' and its user data?\n\nFolder: {1}", info.Name, info.DirectoryPath),
                "Confirm Delete",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2
            );

            if (res == DialogResult.Yes)
            {
                try
                {
                    Directory.Delete(info.DirectoryPath, true);
                    lblStatus.Text = string.Format("Deleted instance '{0}'.", info.Name);
                    RefreshInstances();
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Failed to delete instance: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void RenameSelectedInstance()
        {
            if (lvInstances.SelectedItems.Count == 0)
            {
                MessageBox.Show("Please select an instance to rename.", "No Selection", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            InstanceInfo info = lvInstances.SelectedItems[0].Tag as InstanceInfo;
            if (info == null) return;

            string newName = PromptForInstanceName(info.Name);
            if (newName == null || newName.Equals(info.Name, StringComparison.Ordinal)) return;

            if (string.IsNullOrWhiteSpace(newName) || newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || newName.IndexOfAny(new char[] { '"', '\\', '\r', '\n' }) >= 0)
            {
                MessageBox.Show("Instance name contains invalid characters.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            foreach (ListViewItem item in lvInstances.Items)
            {
                InstanceInfo other = item.Tag as InstanceInfo;
                if (other != null && other != info && other.Name.Equals(newName, StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show("Another instance already uses that name.", "Name Already Exists", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            try
            {
                string json = File.ReadAllText(info.JsonPath);
                File.WriteAllText(info.JsonPath, ReplaceJsonStringProperty(json, "name", newName), new UTF8Encoding(false));
                lblStatus.Text = string.Format("Renamed instance to '{0}'.", newName);
                RefreshInstances();
                SelectInstanceByName(newName);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Failed to rename instance: " + ex.Message, "Rename Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private string PromptForInstanceName(string currentName)
        {
            using (Form dialog = new Form())
            using (TextBox nameBox = new TextBox())
            using (Button okButton = new Button())
            using (Button cancelButton = new Button())
            {
                dialog.Text = "Rename Instance";
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.ClientSize = new Size(340, 96);
                dialog.MaximizeBox = false;
                dialog.MinimizeBox = false;
                dialog.ShowInTaskbar = false;

                nameBox.Text = currentName;
                nameBox.Location = new Point(12, 12);
                nameBox.Size = new Size(316, 23);
                nameBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

                okButton.Text = "Rename";
                okButton.DialogResult = DialogResult.OK;
                okButton.Location = new Point(168, 52);
                okButton.Size = new Size(76, 28);

                cancelButton.Text = "Cancel";
                cancelButton.DialogResult = DialogResult.Cancel;
                cancelButton.Location = new Point(252, 52);
                cancelButton.Size = new Size(76, 28);

                dialog.Controls.Add(nameBox);
                dialog.Controls.Add(okButton);
                dialog.Controls.Add(cancelButton);
                dialog.AcceptButton = okButton;
                dialog.CancelButton = cancelButton;
                nameBox.SelectAll();

                return dialog.ShowDialog(this) == DialogResult.OK ? nameBox.Text.Trim() : null;
            }
        }

        private void SelectInstanceByName(string name)
        {
            foreach (ListViewItem item in lvInstances.Items)
            {
                if (item.Text.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    item.Selected = true;
                    item.EnsureVisible();
                    break;
                }
            }
        }

        private string ReplaceJsonStringProperty(string json, string propertyName, string value)
        {
            Regex property = new Regex("\"" + Regex.Escape(propertyName) + "\"\\s*:\\s*\"(?:\\\\.|[^\"\\\\])*\"");
            if (!property.IsMatch(json))
                throw new InvalidDataException("Instance metadata does not contain the '" + propertyName + "' field.");

            return property.Replace(json, delegate(Match match)
            {
                return "\"" + propertyName + "\": \"" + EscapeJsonString(value) + "\"";
            }, 1);
        }

        private string EscapeJsonString(string value)
        {
            StringBuilder escaped = new StringBuilder();
            foreach (char character in value)
            {
                switch (character)
                {
                    case '"': escaped.Append("\\\""); break;
                    case '\\': escaped.Append("\\\\"); break;
                    case '\b': escaped.Append("\\b"); break;
                    case '\f': escaped.Append("\\f"); break;
                    case '\n': escaped.Append("\\n"); break;
                    case '\r': escaped.Append("\\r"); break;
                    case '\t': escaped.Append("\\t"); break;
                    default:
                        if (character < 0x20)
                            escaped.AppendFormat("\\u{0:x4}", (int)character);
                        else
                            escaped.Append(character);
                        break;
                }
            }
            return escaped.ToString();
        }

        private string BuildLaunchScript(bool useSharedExtensions)
        {
            string extensionsDirectory = useSharedExtensions
                ? @"%~dp0..\extensions"
                : @"%~dp0data\extensions";
            return "@echo off\r\n"
                + "if not exist \"%~dp0Code.exe\" (\r\n"
                + "  echo Portable VS Code files are missing. Open VS Launcher to repair this instance.\r\n"
                + "  exit /b 1\r\n"
                + ")\r\n"
                + "if not exist \"%~dp0data\\user-data\" mkdir \"%~dp0data\\user-data\"\r\n"
                + "if not exist \"%~dp0data\\shared-data\" mkdir \"%~dp0data\\shared-data\"\r\n"
                + "if not exist \"" + extensionsDirectory + "\" mkdir \"" + extensionsDirectory + "\"\r\n"
                + "set \"VSCODE_PORTABLE=%~dp0data\"\r\n"
                + "start \"\" \"%~dp0Code.exe\" --user-data-dir \"%~dp0data\\user-data\" --extensions-dir \"" + extensionsDirectory + "\" --shared-data-dir \"%~dp0data\\shared-data\" --new-window %*\r\n";
        }

        private void EnsureInstancePortableLayout(string instanceDir, string extensionMode, string coreMode)
        {
            string instanceDataDir = Path.Combine(instanceDir, "data");
            string instanceUserDataDir = Path.Combine(instanceDataDir, "user-data");
            string instanceExtensionsDir = Path.Combine(instanceDataDir, "extensions");
            string nestedVscodeDir = Path.Combine(instanceDir, "vscode");
            string nestedDataDir = Path.Combine(nestedVscodeDir, "data");
            string legacyUserDataDir = Path.Combine(instanceDir, "user-data");
            string legacyExtensionsDir = Path.Combine(instanceDir, "extensions");

            if (Directory.Exists(instanceDataDir)
                && (File.GetAttributes(instanceDataDir) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("The instance data folder must not be a symbolic link.");

            Directory.CreateDirectory(instanceDataDir);

            if (!Directory.Exists(instanceUserDataDir))
            {
                if (Directory.Exists(legacyUserDataDir))
                    Directory.Move(legacyUserDataDir, instanceUserDataDir);
            }
            if (Directory.Exists(Path.Combine(nestedDataDir, "user-data")))
                CopyDirectoryContentsIfMissing(Path.Combine(nestedDataDir, "user-data"), instanceUserDataDir);

            if (!Directory.Exists(instanceExtensionsDir))
            {
                if (Directory.Exists(legacyExtensionsDir))
                    Directory.Move(legacyExtensionsDir, instanceExtensionsDir);
            }
            if (Directory.Exists(Path.Combine(nestedDataDir, "extensions")))
                CopyDirectoryContentsIfMissing(Path.Combine(nestedDataDir, "extensions"), instanceExtensionsDir);

            Directory.CreateDirectory(instanceUserDataDir);
            Directory.CreateDirectory(instanceExtensionsDir);
            Directory.CreateDirectory(Path.Combine(instanceDataDir, "shared-data"));

            if (Directory.Exists(nestedVscodeDir))
            {
                FileAttributes nestedAttributes = File.GetAttributes(nestedVscodeDir);
                if ((nestedAttributes & FileAttributes.ReparsePoint) != 0)
                    Directory.Delete(nestedVscodeDir, false);
                else
                    DeleteDirectoryWithoutFollowingLinks(nestedVscodeDir);
            }

            bool copyMainExtensions = string.Equals(extensionMode, "isolated-copy", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extensionMode, "Isolated (Copy)", StringComparison.OrdinalIgnoreCase);
            if (copyMainExtensions
                && Directory.GetFileSystemEntries(instanceExtensionsDir).Length == 0
                && Directory.Exists(sharedExtDir))
                CopyDirectoryRecursive(sharedExtDir, instanceExtensionsDir);

            string instanceCodePath = Path.Combine(instanceDir, "Code.exe");
            if (Directory.Exists(vscodeDir) && File.Exists(codeExePath))
            {
                if (string.Equals(coreMode, "separate", StringComparison.OrdinalIgnoreCase))
                {
                    bool needsSeparateCore = !File.Exists(instanceCodePath)
                        || (File.GetAttributes(instanceCodePath) & FileAttributes.ReparsePoint) != 0;
                    bool separateCoreUpdated = !needsSeparateCore && IsCodeExecutableOutOfDate(codeExePath, instanceCodePath);
                    if (needsSeparateCore || separateCoreUpdated)
                        CopyCorePayload(vscodeDir, instanceDir);
                    else
                        CopyMissingCorePayload(vscodeDir, instanceDir);
                }
                else
                {
                    foreach (string sourceDir in Directory.GetDirectories(vscodeDir))
                    {
                        if (Path.GetFileName(sourceDir).Equals("data", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string linkPath = Path.Combine(instanceDir, Path.GetFileName(sourceDir));
                        EnsureCoreSymbolicLink(linkPath, sourceDir, true);
                    }

                    foreach (string sourceFile in Directory.GetFiles(vscodeDir))
                    {
                        if (Path.GetFileName(sourceFile).Equals("Code.exe", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string linkPath = Path.Combine(instanceDir, Path.GetFileName(sourceFile));
                        EnsureCoreSymbolicLink(linkPath, sourceFile, false);
                    }
                }

                CopyCodeExecutable(codeExePath, instanceCodePath);
            }

            bool useSharedExtensions = IsSharedExtensionsMode(extensionMode);
            if (useSharedExtensions)
                Directory.CreateDirectory(sharedExtDir);
            else
                Directory.CreateDirectory(instanceExtensionsDir);

            string expectedBat = BuildLaunchScript(useSharedExtensions);
            string batPath = Path.Combine(instanceDir, "launch.bat");
            if (!string.Equals(ReadAllTextSafe(batPath), expectedBat, StringComparison.Ordinal))
                File.WriteAllText(batPath, expectedBat, new UTF8Encoding(false));
        }

        private void CopyCorePayload(string sourceDir, string targetDir)
        {
            foreach (string sourceDirEntry in Directory.GetDirectories(sourceDir))
            {
                string directoryName = Path.GetFileName(sourceDirEntry);
                if (directoryName.Equals("data", StringComparison.OrdinalIgnoreCase))
                    continue;

                string targetPath = Path.Combine(targetDir, directoryName);
                RemoveReparsePoint(targetPath);
                CopyDirectoryRecursive(sourceDirEntry, targetPath);
            }

            foreach (string sourceFile in Directory.GetFiles(sourceDir))
            {
                if (Path.GetFileName(sourceFile).Equals("Code.exe", StringComparison.OrdinalIgnoreCase))
                    continue;

                string targetPath = Path.Combine(targetDir, Path.GetFileName(sourceFile));
                RemoveReparsePoint(targetPath);
                File.Copy(sourceFile, targetPath, true);
            }
        }

        private void CopyMissingCorePayload(string sourceDir, string targetDir)
        {
            foreach (string sourceDirEntry in Directory.GetDirectories(sourceDir))
            {
                string directoryName = Path.GetFileName(sourceDirEntry);
                if (directoryName.Equals("data", StringComparison.OrdinalIgnoreCase))
                    continue;

                string targetPath = Path.Combine(targetDir, directoryName);
                if (!PathEntryExists(targetPath))
                    CopyDirectoryRecursive(sourceDirEntry, targetPath);
            }

            foreach (string sourceFile in Directory.GetFiles(sourceDir))
            {
                string fileName = Path.GetFileName(sourceFile);
                if (fileName.Equals("Code.exe", StringComparison.OrdinalIgnoreCase))
                    continue;

                string targetPath = Path.Combine(targetDir, fileName);
                if (!PathEntryExists(targetPath))
                    File.Copy(sourceFile, targetPath);
            }
        }

        private bool IsCodeExecutableOutOfDate(string sourcePath, string targetPath)
        {
            FileInfo source = new FileInfo(sourcePath);
            FileInfo target = new FileInfo(targetPath);
            return source.Length != target.Length || source.LastWriteTimeUtc != target.LastWriteTimeUtc;
        }

        private void RemoveReparsePoint(string path)
        {
            if (!PathEntryExists(path))
                return;

            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) == 0)
                return;

            if ((attributes & FileAttributes.Directory) != 0)
                Directory.Delete(path, false);
            else
                File.Delete(path);
        }

        private void EnsureCoreSymbolicLink(string linkPath, string targetPath, bool isDirectory)
        {
            if (PathEntryExists(linkPath))
            {
                FileAttributes attributes = File.GetAttributes(linkPath);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    return;

                if ((attributes & FileAttributes.Directory) != 0)
                    DeleteDirectoryWithoutFollowingLinks(linkPath);
                else
                    File.Delete(linkPath);
            }

            CreateSymbolicLink(linkPath, targetPath, isDirectory);
        }

        private void DeleteDirectoryWithoutFollowingLinks(string directoryPath)
        {
            foreach (string filePath in Directory.GetFiles(directoryPath))
                File.Delete(filePath);

            foreach (string childDirectory in Directory.GetDirectories(directoryPath))
            {
                FileAttributes attributes = File.GetAttributes(childDirectory);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    Directory.Delete(childDirectory, false);
                else
                    DeleteDirectoryWithoutFollowingLinks(childDirectory);
            }

            Directory.Delete(directoryPath, false);
        }

        private void CopyCodeExecutable(string sourcePath, string targetPath)
        {
            FileInfo source = new FileInfo(sourcePath);
            if (File.Exists(targetPath)
                && (File.GetAttributes(targetPath) & FileAttributes.ReparsePoint) == 0)
            {
                FileInfo target = new FileInfo(targetPath);
                if (target.Length == source.Length && target.LastWriteTimeUtc == source.LastWriteTimeUtc)
                    return;
            }

            RemoveReparsePoint(targetPath);
            File.Copy(sourcePath, targetPath, true);
            File.SetLastWriteTimeUtc(targetPath, source.LastWriteTimeUtc);
        }

        private static bool PathEntryExists(string path)
        {
            try
            {
                File.GetAttributes(path);
                return true;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                return false;
            }
        }

        private static void CreateSymbolicLink(string linkPath, string targetPath, bool isDirectory)
        {
            uint flags = (isDirectory ? 1u : 0u) | 2u;
            if (!CreateSymbolicLinkNative(linkPath, targetPath, flags))
            {
                flags = isDirectory ? 1u : 0u;
                if (!CreateSymbolicLinkNative(linkPath, targetPath, flags))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),
                        "Could not link portable VS Code file '" + linkPath + "' to '" + targetPath + "'.");
            }
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateSymbolicLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateSymbolicLinkNative(string linkPath, string targetPath, uint flags);

        private void LaunchVSCodeProfile(string executablePath, string workingDirectory, string userDataDir, string extensionsDir)
        {
            string fullUserDataDir = Path.GetFullPath(userDataDir);
            string profileRoot = Path.GetDirectoryName(fullUserDataDir);
            string sharedDataDir = Path.Combine(profileRoot, "shared-data");

            Directory.CreateDirectory(fullUserDataDir);
            Directory.CreateDirectory(extensionsDir);
            Directory.CreateDirectory(sharedDataDir);

            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = BuildVSCodeArguments(fullUserDataDir, extensionsDir, sharedDataDir),
                WorkingDirectory = workingDirectory,
                UseShellExecute = false
            };

            // Force portable mode for this process only. Without this, a shared-core
            // instance resolves the real path of the linked "resources" folder and
            // disables portable mode, so VS Code falls back to the machine-wide
            // %USERPROFILE%\.vscode-shared database (which holds the auth token).
            psi.EnvironmentVariables["VSCODE_PORTABLE"] = profileRoot;

            Process.Start(psi);
        }

        private string BuildVSCodeArguments(string userDataDir, string extensionsDir, string sharedDataDir)
        {
            return string.Format("--user-data-dir \"{0}\" --extensions-dir \"{1}\" --shared-data-dir \"{2}\" --new-window",
                Path.GetFullPath(userDataDir), Path.GetFullPath(extensionsDir), Path.GetFullPath(sharedDataDir));
        }

        private string ReadAllTextSafe(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch
            {
                return null;
            }
        }

        private bool IsSharedExtensionsScript(string batContent)
        {
            if (string.IsNullOrEmpty(batContent)) return true;

            if (batContent.IndexOf(@"vscode\data\extensions", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            if (Regex.IsMatch(batContent, @"--extensions-dir\s+""?%~dp0\.\.[\\/]extensions""?", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(batContent, @"--extensions-dir\s+""?\.\.[\\/]extensions""?", RegexOptions.IgnoreCase))
                return true;

            if (Regex.IsMatch(batContent, @"--extensions-dir\s+""?%~dp0extensions""?", RegexOptions.IgnoreCase))
                return false;

            return false;
        }

        private bool ScriptUsesExpectedIsolation(string batContent, bool useSharedExtensions)
        {
            if (string.IsNullOrEmpty(batContent)) return false;
            if (!Regex.IsMatch(batContent, @"--user-data-dir\s+""?%~dp0data[\\/]user-data""?", RegexOptions.IgnoreCase)) return false;
            if (batContent.IndexOf("--new-window", StringComparison.OrdinalIgnoreCase) < 0) return false;
            if (batContent.IndexOf("%~dp0Code.exe", StringComparison.OrdinalIgnoreCase) < 0) return false;
            if (batContent.IndexOf("--shared-data-dir", StringComparison.OrdinalIgnoreCase) < 0) return false;
            if (!Regex.IsMatch(batContent, @"--shared-data-dir\s+""?%~dp0data[\\/]shared-data""?", RegexOptions.IgnoreCase)) return false;
            if (!Regex.IsMatch(batContent, @"set\s+""?VSCODE_PORTABLE=%~dp0data""?", RegexOptions.IgnoreCase)) return false;

            if (useSharedExtensions)
                return Regex.IsMatch(batContent, @"--extensions-dir\s+""?%~dp0\.\.[\\/]extensions""?", RegexOptions.IgnoreCase);
            return Regex.IsMatch(batContent, @"--extensions-dir\s+""?%~dp0data[\\/]extensions""?", RegexOptions.IgnoreCase);
        }

        private static bool IsSharedExtensionsMode(string extensionMode)
        {
            if (string.IsNullOrEmpty(extensionMode)) return false;
            return string.Equals(extensionMode, "Shared", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extensionMode, "shared", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeExtensionMode(string extensionMode)
        {
            if (string.Equals(extensionMode, "isolated-copy", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extensionMode, "Isolated (Copy)", StringComparison.OrdinalIgnoreCase))
                return "isolated-copy";
            if (string.Equals(extensionMode, "isolated-empty", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extensionMode, "Isolated (Empty)", StringComparison.OrdinalIgnoreCase))
                return "isolated-empty";
            if (string.Equals(extensionMode, "isolated", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extensionMode, "Isolated (Custom)", StringComparison.OrdinalIgnoreCase))
                return "isolated";
            return "shared";
        }

        private static string ExtensionModeLabel(string extensionMode)
        {
            string mode = NormalizeExtensionMode(extensionMode);
            if (mode == "isolated-copy") return "Isolated (Copy)";
            if (mode == "isolated-empty") return "Isolated (Empty)";
            if (mode == "isolated") return "Isolated (Custom)";
            return "Shared";
        }

        private void EnsureIsolatedVSCodeDataReady()
        {
            PrepareIsolatedUserData();
            string portableDataDir = Path.Combine(vscodeDir, "data");
            if (Directory.Exists(portableDataDir))
                throw new IOException("Portable VS Code data folder still exists at '" + portableDataDir + "'. Close all VS Code windows and retry so each instance can keep a separate login/session.");
        }

        private void PrepareIsolatedUserData()
        {
            string portableDataDir = Path.Combine(vscodeDir, "data");
            string mainUserDataDir = Path.Combine(rootDir, "user-data");
            Directory.CreateDirectory(mainUserDataDir);
            Directory.CreateDirectory(sharedExtDir);
            Directory.CreateDirectory(Path.Combine(rootDir, "shared-data"));

            if (Directory.Exists(portableDataDir))
            {
                string legacyUserDataDir = Path.Combine(portableDataDir, "user-data");
                string legacyExtensionsDir = Path.Combine(portableDataDir, "extensions");
                if (Directory.Exists(legacyUserDataDir))
                    CopyDirectoryContentsIfMissing(legacyUserDataDir, mainUserDataDir);
                if (Directory.Exists(legacyExtensionsDir))
                    CopyDirectoryContentsIfMissing(legacyExtensionsDir, sharedExtDir);

                string backupDir = Path.Combine(rootDir, ".vscode-data-legacy-backup");
                int suffix = 1;
                while (Directory.Exists(backupDir) || File.Exists(backupDir))
                {
                    backupDir = Path.Combine(rootDir, ".vscode-data-legacy-backup-" + suffix);
                    suffix++;
                }
                Directory.Move(portableDataDir, backupDir);
            }

            string oldSharedExtensionPath = @"%~dp0..\vscode\data\extensions";
            string newSharedExtensionPath = @"%~dp0..\extensions";
            foreach (string instanceDir in Directory.GetDirectories(rootDir))
            {
                string launchScript = Path.Combine(instanceDir, "launch.bat");
                if (!File.Exists(launchScript)) continue;

                try
                {
                    string contents = File.ReadAllText(launchScript);
                    string updatedContents = Regex.Replace(contents, Regex.Escape(oldSharedExtensionPath),
                        newSharedExtensionPath, RegexOptions.IgnoreCase);
                    if (!contents.Equals(updatedContents, StringComparison.Ordinal))
                        File.WriteAllText(launchScript, updatedContents, new UTF8Encoding(false));
                }
                catch { }
            }
        }

        private void CopyDirectoryContentsIfMissing(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = "robocopy.exe",
                Arguments = string.Format("\"{0}\" \"{1}\" /E /COPY:DAT /DCOPY:DAT /R:1 /W:1 /XJ /XC /XN /XO /NFL /NDL /NJH /NJS /NP", sourceDir, targetDir),
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            Process copyProcess;
            try
            {
                copyProcess = Process.Start(psi);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                throw new IOException("Could not start Robocopy to migrate VS Code data.", ex);
            }

            using (Process process = copyProcess)
            {
                if (process == null)
                    throw new InvalidOperationException("Could not start Robocopy to migrate VS Code data.");

                process.WaitForExit();
                if (process.ExitCode >= 8)
                    throw new IOException(string.Format("Robocopy could not migrate '{0}' to '{1}' (exit code {2}).", sourceDir, targetDir, process.ExitCode));
            }
        }

        private void CreateInstance()
        {
            string name = txtNewName.Text.Trim();
            if (string.IsNullOrEmpty(name))
            {
                MessageBox.Show("Please enter an instance name.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtNewName.Focus();
                return;
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            if (name.IndexOfAny(invalid) >= 0)
            {
                MessageBox.Show("Instance name contains invalid characters.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string targetDir = Path.Combine(rootDir, name);
            if (Directory.Exists(targetDir))
            {
                MessageBox.Show(string.Format("Folder '{0}' already exists.", name), "Already Exists", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnCreate.Enabled = false;
            lblStatus.Text = string.Format("Creating instance '{0}'...", name);

            string coreMode = rbTypeSeparate.Checked ? "separate" : "shared";
            string extMode = rbTypeSharedExt.Checked ? "shared" : rbTypeSharedEmpty.Checked ? "isolated-empty" : "isolated-copy";
            bool cloneProfile = rbTypeSeparate.Checked;

            bool launchNow = chkLaunchNow.Checked;
            bool makeShortcut = chkCreateShortcut.Checked;

            Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(targetDir);
                    string dataDir = Path.Combine(targetDir, "data");
                    Directory.CreateDirectory(dataDir);
                    string userDataDir = Path.Combine(dataDir, "user-data");
                    Directory.CreateDirectory(userDataDir);

                    Directory.CreateDirectory(Path.Combine(dataDir, "shared-data"));
                    Directory.CreateDirectory(Path.Combine(dataDir, "extensions"));
                    string batContent = BuildLaunchScript(IsSharedExtensionsMode(extMode));

                    string batPath = Path.Combine(targetDir, "launch.bat");
                    File.WriteAllText(batPath, batContent);

                    // Metadata JSON
                    string json = string.Format("{{\r\n  \"name\": \"{0}\",\r\n  \"coreMode\": \"{1}\",\r\n  \"extensionMode\": \"{2}\",\r\n  \"createdAt\": \"{3}\"\r\n}}\r\n",
                        name, coreMode, extMode, DateTime.UtcNow.ToString("o"));
                    File.WriteAllText(Path.Combine(targetDir, "instance.json"), json);
                    EnsureInstancePortableLayout(targetDir, extMode, coreMode);

                    // The fully separate preset starts from the main profile's settings,
                    // but never copies authentication/session storage.
                    if (cloneProfile)
                    {
                        string mainUserData = Path.Combine(rootDir, "user-data");
                        if (Directory.Exists(mainUserData))
                            CopyProfilePreferences(mainUserData, userDataDir);
                    }

                    if (makeShortcut)
                    {
                        CreateShortcutForInstance(name, batPath, targetDir);
                    }

                    this.Invoke((MethodInvoker)delegate
                    {
                        lblStatus.Text = string.Format("Instance '{0}' created.", name);
                        btnCreate.Enabled = true;
                        RefreshInstances();

                        foreach (ListViewItem item in lvInstances.Items)
                        {
                            if (item.Text.Equals(name, StringComparison.OrdinalIgnoreCase))
                            {
                                item.Selected = true;
                                item.EnsureVisible();
                                break;
                            }
                        }

                        if (launchNow)
                        {
                            if (File.Exists(codeExePath))
                            {
                                bool useSharedExtensions = IsSharedExtensionsMode(extMode);
                                string extensionsDir = useSharedExtensions
                                    ? sharedExtDir
                                    : Path.Combine(targetDir, "data", "extensions");
                                LaunchVSCodeProfile(Path.Combine(targetDir, "Code.exe"), targetDir, userDataDir, extensionsDir);
                            }
                            else
                            {
                                MessageBox.Show("Instance created! However, VS Code core is not yet downloaded. Click 'Install VS Code' in the top bar.", "Notice", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }
                        }
                    });
                }
                catch (Exception ex)
                {
                    this.Invoke((MethodInvoker)delegate
                    {
                        btnCreate.Enabled = true;
                        MessageBox.Show("Failed to create instance: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        lblStatus.Text = "Error creating instance.";
                    });
                }
            });
        }

        private void CopyDirectoryRecursive(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            foreach (string file in Directory.GetFiles(sourceDir))
            {
                string dest = Path.Combine(targetDir, Path.GetFileName(file));
                File.Copy(file, dest, true);
            }
            foreach (string subDir in Directory.GetDirectories(sourceDir))
            {
                string dest = Path.Combine(targetDir, Path.GetFileName(subDir));
                CopyDirectoryRecursive(subDir, dest);
            }
        }

        private void CopyProfilePreferences(string sourceUserDataDir, string targetUserDataDir)
        {
            string sourceUserDir = Path.Combine(sourceUserDataDir, "User");
            string targetUserDir = Path.Combine(targetUserDataDir, "User");
            string[] preferenceFiles = { "settings.json", "keybindings.json", "tasks.json" };

            foreach (string fileName in preferenceFiles)
            {
                string sourceFile = Path.Combine(sourceUserDir, fileName);
                if (!File.Exists(sourceFile)) continue;

                Directory.CreateDirectory(targetUserDir);
                File.Copy(sourceFile, Path.Combine(targetUserDir, fileName), true);
            }

            string sourceSnippetsDir = Path.Combine(sourceUserDir, "snippets");
            if (Directory.Exists(sourceSnippetsDir))
                CopyDirectoryRecursive(sourceSnippetsDir, Path.Combine(targetUserDir, "snippets"));
        }

        private void CreateShortcutForInstance(string instanceName, string batPath, string workingDir)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                dynamic shell = Activator.CreateInstance(shellType);
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string shortcutPath = Path.Combine(desktop, string.Format("{0} (VS Code).lnk", instanceName));
                dynamic shortcut = shell.CreateShortcut(shortcutPath);
                shortcut.TargetPath = batPath;
                shortcut.WorkingDirectory = workingDir;
                if (File.Exists(codeExePath))
                {
                    shortcut.IconLocation = codeExePath + ",0";
                }
                shortcut.WindowStyle = 7;
                shortcut.Save();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Shortcut creation error: " + ex.Message);
            }
        }

        private void HandleUpdateOrInstallClick()
        {
            if (isBusy) return;

            if (!File.Exists(codeExePath))
            {
                DownloadAndSetupVSCode();
            }
            else
            {
                if (!string.IsNullOrEmpty(latestDownloadUrl) && !string.IsNullOrEmpty(latestVersion))
                {
                    PromptAndPerformUpdate(latestDownloadUrl, latestVersion);
                }
                else
                {
                    btnUpdate.Enabled = false;
                    lblStatus.Text = "Checking latest version...";
                    Task.Run(() =>
                    {
                        try
                        {
                            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288 | SecurityProtocolType.Tls12;
                            string updateUrl = "https://update.code.visualstudio.com/latest/win32-x64-archive/stable";
                            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(updateUrl);
                            req.Method = "HEAD";
                            req.AllowAutoRedirect = false;
                            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) VS-Launcher";
                            req.Timeout = 10000;

                            string loc = "";
                            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                            {
                                loc = resp.GetResponseHeader("Location");
                            }

                            string remoteVer = "Latest";
                            Match m = Regex.Match(loc, @"VSCode-win32-x64-([0-9.]+)\.zip", RegexOptions.IgnoreCase);
                            if (m.Success) remoteVer = m.Groups[1].Value;

                            this.Invoke((MethodInvoker)delegate
                            {
                                btnUpdate.Enabled = true;
                                latestDownloadUrl = loc;
                                latestVersion = remoteVer;
                                PromptAndPerformUpdate(loc, remoteVer);
                            });
                        }
                        catch (Exception ex)
                        {
                            this.Invoke((MethodInvoker)delegate
                            {
                                btnUpdate.Enabled = true;
                                MessageBox.Show("Check update failed: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            });
                        }
                    });
                }
            }
        }

        private void PromptAndPerformUpdate(string downloadUrl, string remoteVer)
        {
            string prompt = "";
            if (currentVersion != null && currentVersion.Equals(remoteVer, StringComparison.OrdinalIgnoreCase))
            {
                prompt = string.Format("Your VS Code core is already up-to-date (v{0}).\n\nDo you want to re-download and reinstall anyway?", currentVersion);
            }
            else
            {
                prompt = string.Format("New version available!\n\nCurrent: v{0}\nLatest: v{1}\n\nDo you want to update now?", currentVersion ?? "None", remoteVer);
            }

            DialogResult dr = MessageBox.Show(prompt, "VS Code Update", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (dr == DialogResult.Yes)
            {
                ExecuteDownloadAndExtract(downloadUrl, remoteVer, isFreshInstall: false);
            }
        }

        private void DownloadAndSetupVSCode()
        {
            DialogResult dr = MessageBox.Show(
                "VS Code core was not found in 'vscode\\'.\n\nWould you like VS Launcher to download the official Windows x64 portable archive and set it up automatically?",
                "Install VS Code Core",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question
            );

            if (dr != DialogResult.Yes) return;

            string targetUrl = !string.IsNullOrEmpty(latestDownloadUrl)
                ? latestDownloadUrl
                : "https://update.code.visualstudio.com/latest/win32-x64-archive/stable";

            ExecuteDownloadAndExtract(targetUrl, latestVersion ?? "Latest", isFreshInstall: true);
        }

        private void ExecuteDownloadAndExtract(string downloadUrl, string verString, bool isFreshInstall)
        {
            Process[] procs = Process.GetProcessesByName("Code");
            if (procs.Length > 0)
            {
                DialogResult dr = MessageBox.Show(
                    "VS Code is currently running.\n\nPlease close all open VS Code instances before continuing.\n\nClick OK once closed, or Cancel to abort.",
                    "VS Code Running",
                    MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Warning
                );
                if (dr != DialogResult.OK)
                {
                    lblStatus.Text = "Cancelled.";
                    return;
                }
            }

            isBusy = true;
            btnUpdate.Enabled = false;
            btnOpenMain.Enabled = false;
            progressBar.Visible = true;
            progressBar.Value = 0;
            lblStatus.Text = (isFreshInstall ? "Downloading VS Code Core..." : "Downloading update...");

            string tempZip = Path.Combine(rootDir, "vscode_portable_temp.zip");
            string tempExtract = Path.Combine(rootDir, "vscode_update_temp");

            WebClient client = new WebClient();
            client.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) VS-Launcher");

            client.DownloadProgressChanged += (s, e) =>
            {
                this.BeginInvoke((MethodInvoker)delegate
                {
                    progressBar.Value = Math.Min(100, e.ProgressPercentage);
                    lblStatus.Text = string.Format("Downloading ({0}%): {1} / {2}",
                        e.ProgressPercentage, FormatBytes(e.BytesReceived), FormatBytes(e.TotalBytesToReceive));
                });
            };

            client.DownloadFileCompleted += (s, e) =>
            {
                if (e.Error != null)
                {
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        isBusy = false;
                        progressBar.Visible = false;
                        CalculateCoreStatsAsync();
                        lblStatus.Text = "Download failed: " + e.Error.Message;
                        MessageBox.Show("Download failed: " + e.Error.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
                    return;
                }

                Task.Run(() =>
                {
                    try
                    {
                        this.Invoke((MethodInvoker)delegate { lblStatus.Text = "Extracting VS Code archive..."; });

                        if (Directory.Exists(tempExtract)) Directory.Delete(tempExtract, true);
                        Directory.CreateDirectory(tempExtract);

                        bool extracted = false;
                        try
                        {
                            ProcessStartInfo psi = new ProcessStartInfo
                            {
                                FileName = "tar.exe",
                                Arguments = string.Format("-xf \"{0}\" -C \"{1}\"", tempZip, tempExtract),
                                CreateNoWindow = true,
                                UseShellExecute = false
                            };
                            using (Process p = Process.Start(psi))
                            {
                                p.WaitForExit();
                                if (p.ExitCode == 0) extracted = true;
                            }
                        }
                        catch { }

                        if (!extracted)
                        {
                            ZipFile.ExtractToDirectory(tempZip, tempExtract);
                        }

                        this.Invoke((MethodInvoker)delegate { lblStatus.Text = "Configuring portable directories..."; });

                        Directory.CreateDirectory(vscodeDir);

                        CopyUpdateFilesSafe(tempExtract, vscodeDir);

                        Directory.CreateDirectory(sharedExtDir);
                        Directory.CreateDirectory(Path.Combine(rootDir, "user-data"));
                        PrepareIsolatedUserData();

                        try { File.Delete(tempZip); } catch { }
                        try { Directory.Delete(tempExtract, true); } catch { }

                        this.Invoke((MethodInvoker)delegate
                        {
                            isBusy = false;
                            progressBar.Visible = false;
                            LoadIcon();
                            CalculateCoreStatsAsync();
                            RefreshInstances();
                            string msg = isFreshInstall
                                ? "VS Code core successfully installed and configured in portable mode!"
                                : string.Format("VS Code core successfully updated to v{0}!\nAll extensions and instance data preserved.", verString);
                            lblStatus.Text = isFreshInstall ? "Core installed successfully." : "Update completed.";
                            MessageBox.Show(msg, "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        });
                    }
                    catch (Exception ex)
                    {
                        this.Invoke((MethodInvoker)delegate
                        {
                            isBusy = false;
                            progressBar.Visible = false;
                            CalculateCoreStatsAsync();
                            lblStatus.Text = "Extraction error: " + ex.Message;
                            MessageBox.Show("Failed to complete setup: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        });
                    }
                });
            };

            try
            {
                client.DownloadFileAsync(new Uri(downloadUrl), tempZip);
            }
            catch (Exception ex)
            {
                isBusy = false;
                progressBar.Visible = false;
                CalculateCoreStatsAsync();
                MessageBox.Show("Download start error: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void CopyUpdateFilesSafe(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);

            foreach (string file in Directory.GetFiles(sourceDir))
            {
                string fileName = Path.GetFileName(file);
                string destFile = Path.Combine(targetDir, fileName);
                File.Copy(file, destFile, true);
            }

            foreach (string dir in Directory.GetDirectories(sourceDir))
            {
                string dirName = Path.GetFileName(dir);
                if (dirName.Equals("data", StringComparison.OrdinalIgnoreCase)) continue;

                string destDir = Path.Combine(targetDir, dirName);
                CopyUpdateFilesSafe(dir, destDir);
            }
        }
    }
}
