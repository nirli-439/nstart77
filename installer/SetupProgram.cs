using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NStart77Setup
{
    internal static class SetupProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool silent = false;
            bool noLaunch = false;
            string overrideDir = null;

            foreach (string raw in args)
            {
                string a = (raw ?? "").Trim();
                if (a.Equals("/S", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("--silent", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("-s", StringComparison.OrdinalIgnoreCase))
                {
                    silent = true;
                }
                else if (a.Equals("--no-launch", StringComparison.OrdinalIgnoreCase))
                {
                    noLaunch = true;
                }
                else if (a.StartsWith("/D=", StringComparison.OrdinalIgnoreCase))
                {
                    overrideDir = a.Substring(3).Trim('"');
                }
            }

            if (silent)
            {
                string dir = string.IsNullOrEmpty(overrideDir) ? GetDefaultInstallDir() : overrideDir;
                try
                {
                    InstallCore(dir, true, true, true, !noLaunch, null, null);
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.ToString());
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var form = new SetupForm(overrideDir, noLaunch))
            {
                Application.Run(form);
            }
            return 0;
        }

        internal static string GetAppVersion()
        {
            try
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                if (v != null)
                    return string.Format("{0}.{1}.{2}", v.Major, v.Minor, Math.Max(0, v.Build));
            }
            catch { }
            return "1.7.0";
        }

        internal static string GetDefaultInstallDir()
        {
            var programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
            // Upgrade an existing legacy install in place. New installs use the product name.
            var legacy = Path.Combine(programs, "nstart77");
            if (File.Exists(Path.Combine(legacy, "nstart77.exe")) && !Directory.Exists(Path.Combine(programs, "nLaunch")))
                return legacy;
            return Path.Combine(programs, "nLaunch");
        }

        internal static void InstallCore(
            string installDir,
            bool createStartMenu,
            bool createDesktop,
            bool enableAutorun,
            bool launchAfter,
            Action<int, string> reportProgress,
            IDictionary<string, bool> addons)
        {
            Action<int, string> progress = delegate(int pct, string msg)
            {
                if (reportProgress != null) reportProgress(pct, msg);
            };

            progress(5, "Stopping any running nLaunch process...");
            StopRunningInstances();

            progress(15, "Preparing install directory...");
            Directory.CreateDirectory(installDir);

            progress(25, "Extracting nLaunch files...");
            using (Stream res = Assembly.GetExecutingAssembly().GetManifestResourceStream("nstart77.payload.zip"))
            {
                if (res == null)
                    throw new InvalidOperationException("Embedded installer payload missing.");

                using (var archive = new ZipArchive(res, ZipArchiveMode.Read))
                {
                    int total = Math.Max(1, archive.Entries.Count);
                    int idx = 0;
                    foreach (var entry in archive.Entries)
                    {
                        idx++;
                        string destPath = Path.GetFullPath(Path.Combine(installDir, entry.FullName));
                        string fullRoot = Path.GetFullPath(installDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                        if (!destPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(destPath);
                        }
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(destPath));
                            entry.ExtractToFile(destPath, true);
                        }

                        if (idx % 10 == 0)
                        {
                            int pct = 25 + (idx * 50 / total);
                            progress(pct, string.Format("Extracting ({0}/{1})...", idx, total));
                        }
                    }
                }
            }

            string targetExe = Path.Combine(installDir, "nstart77.exe");
            if (!File.Exists(targetExe))
                throw new FileNotFoundException("nstart77.exe was not found after extraction.", targetExe);

            // Add-ons: nstart77 applies these "id=1|0" choices on its next start (AddonService.ApplySetupSelections)
            // and installs the checked companion apps itself. null (silent install) = keep the app's defaults.
            try
            {
                string legacyOptOut = Path.Combine(installDir, "downloadsstack.optout");
                if (File.Exists(legacyOptOut)) File.Delete(legacyOptOut);
                string selections = Path.Combine(installDir, "addons.setup");
                if (addons != null)
                {
                    var sb = new StringBuilder();
                    foreach (var kv in addons) sb.AppendLine(kv.Key + "=" + (kv.Value ? "1" : "0"));
                    File.WriteAllText(selections, sb.ToString());
                }
                else if (File.Exists(selections)) File.Delete(selections);
            }
            catch { }

            progress(80, "Writing uninstaller...");
            string uninstallCmd = WriteUninstallerScripts(installDir);

            progress(86, "Creating Start Menu & Desktop shortcuts...");
            const string description = "nLaunch — Personal Launcher & Task Switcher";
            if (createStartMenu)
            {
                string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                string startMenuDir = Path.Combine(programs, "nLaunch");
                string legacy = Path.Combine(programs, "nstart77");
                Directory.CreateDirectory(startMenuDir);
                CreateShortcut(Path.Combine(startMenuDir, "nLaunch.lnk"), Path.Combine(legacy, "nstart77.lnk"),
                    targetExe, installDir, description, targetExe);
                CreateShortcut(Path.Combine(startMenuDir, "Uninstall nLaunch.lnk"), Path.Combine(legacy, "Uninstall nstart77.lnk"),
                    uninstallCmd, installDir, "Uninstall nLaunch", targetExe);
                try { Directory.Delete(legacy, false); } catch { } // Only if empty.
            }

            if (createDesktop)
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                CreateShortcut(Path.Combine(desktop, "nLaunch.lnk"), Path.Combine(desktop, "nstart77.lnk"),
                    targetExe, installDir, description, targetExe);
            }

            progress(93, "Configuring boot autorun & Windows registry...");
            using (var runKey = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                if (runKey != null)
                {
                    if (enableAutorun)
                        runKey.SetValue("nstart77", string.Format("\"{0}\" --minimized", targetExe));
                    else
                        runKey.DeleteValue("nstart77", false);

                    runKey.DeleteValue("RaycastPersonal", false);
                }
            }

            long totalBytes = 0;
            try
            {
                foreach (string f in Directory.GetFiles(installDir, "*", SearchOption.AllDirectories))
                    totalBytes += new FileInfo(f).Length;
            }
            catch { }
            int estimatedKb = (int)Math.Max(1024, totalBytes / 1024);

            using (var uninstKey = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\nstart77"))
            {
                if (uninstKey != null)
                {
                    uninstKey.SetValue("DisplayName", "nLaunch");
                    uninstKey.SetValue("DisplayVersion", GetAppVersion());
                    uninstKey.SetValue("Publisher", "nirli-439");
                    uninstKey.SetValue("DisplayIcon", targetExe + ",0");
                    uninstKey.SetValue("InstallLocation", installDir);
                    uninstKey.SetValue("UninstallString", string.Format("\"{0}\"", uninstallCmd));
                    uninstKey.SetValue("URLInfoAbout", "https://github.com/nirli-439/nstart77");
                    uninstKey.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    uninstKey.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    uninstKey.SetValue("EstimatedSize", estimatedKb, RegistryValueKind.DWord);
                }
            }

            if (launchAfter)
            {
                progress(98, "Launching nLaunch...");
                Process.Start(new ProcessStartInfo
                {
                    FileName = targetExe,
                    WorkingDirectory = installDir,
                    UseShellExecute = true
                });
            }

            progress(100, "Installation complete!");
        }

        private static string WriteUninstallerScripts(string installDir)
        {
            string psPath = Path.Combine(installDir, "Uninstall-nstart77.ps1");
            string cmdPath = Path.Combine(installDir, "Uninstall-nstart77.cmd");

            string psBody = @"param([switch]$Quiet)
$ErrorActionPreference = 'SilentlyContinue'
Get-Process -Name 'nstart77', 'RaycastPersonal' | Stop-Process -Force
Start-Sleep -Milliseconds 400

$shell = New-Object -ComObject WScript.Shell
$programs = [Environment]::GetFolderPath('Programs')
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
function Remove-LauncherShortcut($Path, $Target, $Arguments = '') {
    if (Test-Path -LiteralPath $Path -PathType Leaf) {
        $shortcut = $shell.CreateShortcut($Path)
        if ($shortcut.TargetPath -eq (Join-Path $PSScriptRoot $Target) -and $shortcut.Arguments -eq $Arguments) {
            Remove-Item -LiteralPath $Path -Force
        }
    }
}
foreach ($brand in 'nLaunch', 'nstart77') {
    $smDir = Join-Path $programs $brand
    Remove-LauncherShortcut (Join-Path $smDir ($brand + '.lnk')) 'nstart77.exe'
    Remove-LauncherShortcut (Join-Path $smDir ('Uninstall ' + $brand + '.lnk')) 'Uninstall-nstart77.cmd'
    Remove-LauncherShortcut (Join-Path $desktop ($brand + '.lnk')) 'nstart77.exe'
    Remove-LauncherShortcut (Join-Path $programs ('Task Manager (' + $brand + ').lnk')) 'nstart77.exe' '--addon task-manager'
    Remove-LauncherShortcut (Join-Path $programs ('Clipboard Manager (' + $brand + ').lnk')) 'nstart77.exe' '--addon clipboard-manager'
    if ((Test-Path -LiteralPath $smDir) -and !(Get-ChildItem -LiteralPath $smDir -Force)) {
        [IO.Directory]::Delete($smDir, $false)
    }
}

Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'nstart77', 'RaycastPersonal'
Remove-Item -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\nstart77' -Recurse -Force

$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
Start-Process -FilePath 'cmd.exe' -ArgumentList ""/c ping -n 2 127.0.0.1 >nul & rmdir /s /q `""$dir`"""" -WindowStyle Hidden
if (-not $Quiet) {
    Add-Type -AssemblyName PresentationFramework
    [System.Windows.MessageBox]::Show('nLaunch has been uninstalled.', 'nLaunch Uninstaller', 'OK', 'Information') | Out-Null
}
";
            File.WriteAllText(psPath, psBody, new UTF8Encoding(false));

            string cmdBody = "@echo off\r\npowershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"%~dp0Uninstall-nstart77.ps1\" %*\r\n";
            File.WriteAllText(cmdPath, cmdBody, Encoding.ASCII);
            return cmdPath;
        }

        private static void StopRunningInstances()
        {
            string[] names = new string[] { "nstart77", "RaycastPersonal" };
            foreach (string name in names)
            {
                try
                {
                    foreach (var p in Process.GetProcessesByName(name))
                    {
                        try { p.Kill(); p.WaitForExit(3000); } catch { }
                    }
                }
                catch { }
            }
            Thread.Sleep(250);
        }

        private static void CreateShortcut(string lnkPath, string legacyPath, string targetPath, string workDir, string description, string iconExe)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return;
                dynamic shell = Activator.CreateInstance(t);
                if (shell == null) return;
                dynamic sc = shell.CreateShortcut(lnkPath);
                if (File.Exists(lnkPath) && (!string.Equals((string)sc.TargetPath, targetPath, StringComparison.OrdinalIgnoreCase) ||
                    !string.IsNullOrEmpty((string)sc.Arguments))) return;
                sc.TargetPath = targetPath;
                sc.WorkingDirectory = workDir;
                sc.Description = description;
                sc.IconLocation = iconExe + ",0";
                sc.Save();
                if (File.Exists(legacyPath))
                {
                    dynamic old = shell.CreateShortcut(legacyPath);
                    if (string.Equals((string)old.TargetPath, targetPath, StringComparison.OrdinalIgnoreCase) &&
                        string.IsNullOrEmpty((string)old.Arguments)) File.Delete(legacyPath);
                }
            }
            catch { }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly TextBox _dirBox;
        private readonly CheckBox _chkStartMenu;
        private readonly CheckBox _chkDesktop;
        private readonly CheckBox _chkAutorun;
        private readonly CheckBox _chkLaunch;
        private readonly CheckBox _chkDownloadsStack;
        private readonly CheckBox _chkTaskManager;
        private readonly CheckBox _chkClipboard;
        private readonly CheckBox _chkKeepAwake;
        private readonly CheckBox _chkMisterDm;
        private readonly ProgressBar _progress;
        private readonly Label _statusLabel;
        private readonly Button _installBtn;
        private readonly Button _cancelBtn;
        private readonly Button _browseBtn;
        private readonly bool _noLaunch;

        public SetupForm(string overrideDir, bool noLaunch)
        {
            _noLaunch = noLaunch;
            string ver = SetupProgram.GetAppVersion();

            Text = "nLaunch Setup v" + ver;
            ClientSize = new Size(490, 527);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 24, 28);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 76,
                BackColor = Color.FromArgb(32, 32, 38)
            };
            var titleLbl = new Label
            {
                Text = "Install nLaunch  v" + ver,
                Font = new Font("Segoe UI Semibold", 15f),
                ForeColor = Color.White,
                Location = new Point(22, 14),
                AutoSize = true
            };
            var subLbl = new Label
            {
                Text = "Personal Windows Launcher, Task Switcher, AppControl & Google Drive Search",
                Font = new Font("Segoe UI", 9f),
                ForeColor = Color.FromArgb(170, 175, 185),
                Location = new Point(24, 44),
                AutoSize = true
            };
            header.Controls.Add(titleLbl);
            header.Controls.Add(subLbl);
            Controls.Add(header);

            var pathLbl = new Label
            {
                Text = "Install Location",
                Location = new Point(24, 94),
                AutoSize = true,
                ForeColor = Color.FromArgb(200, 204, 212)
            };
            Controls.Add(pathLbl);

            _dirBox = new TextBox
            {
                Text = string.IsNullOrEmpty(overrideDir) ? SetupProgram.GetDefaultInstallDir() : overrideDir,
                Location = new Point(24, 118),
                Width = 352,
                BackColor = Color.FromArgb(38, 38, 46),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            Controls.Add(_dirBox);

            _browseBtn = new Button
            {
                Text = "Browse...",
                Location = new Point(384, 117),
                Size = new Size(82, 26),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(46, 46, 56),
                ForeColor = Color.White
            };
            _browseBtn.FlatAppearance.BorderColor = Color.FromArgb(72, 72, 86);
            _browseBtn.Click += delegate
            {
                using (var dlg = new FolderBrowserDialog())
                {
                    dlg.SelectedPath = _dirBox.Text;
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                        _dirBox.Text = Path.Combine(dlg.SelectedPath, "nLaunch");
                }
            };
            Controls.Add(_browseBtn);

            _chkStartMenu = MakeCheck("Create Start Menu shortcut", 164, true);
            _chkDesktop = MakeCheck("Create Desktop shortcut", 192, true);
            _chkAutorun = MakeCheck("Run automatically at Windows boot (minimized in tray)", 220, true);
            var addonsLbl = new Label
            {
                Text = "Add-ons  (change anytime in Settings > Add-ons)",
                Location = new Point(24, 254),
                AutoSize = true,
                ForeColor = Color.FromArgb(200, 204, 212)
            };
            Controls.Add(addonsLbl);
            _chkTaskManager = MakeCheck("Task Manager", 278, true);
            _chkClipboard = MakeCheck("Clipboard Manager", 278, true);
            _chkClipboard.Left = 250;
            _chkKeepAwake = MakeCheck("Keep Awake (no sleep)", 304, true);
            _chkDownloadsStack = MakeCheck("Downloads Stack", 304, true);
            _chkDownloadsStack.Left = 250;
            _chkMisterDm = MakeCheck("Mister Download Manager (installs with winget)", 330, false);
            var tips = new ToolTip();
            tips.SetToolTip(_chkTaskManager, "Its own window with live CPU and memory. Can replace Ctrl+Shift+Esc.");
            tips.SetToolTip(_chkClipboard, "Clipboard history in its own window. Can replace Win+V.");
            tips.SetToolTip(_chkKeepAwake, "Stops your PC from sleeping, from the tray or by typing \"awake 2h\".");
            tips.SetToolTip(_chkDownloadsStack, "Mac-style Downloads stack (Ctrl+Alt+D), from GitHub.");
            tips.SetToolTip(_chkMisterDm, "Fast, modern download manager by Ahmed Nefzaoui.");
            _chkLaunch = MakeCheck("Launch nLaunch after installation", 364, !_noLaunch);
            Controls.Add(_chkTaskManager);
            Controls.Add(_chkClipboard);
            Controls.Add(_chkKeepAwake);
            Controls.Add(_chkDownloadsStack);
            Controls.Add(_chkMisterDm);
            Controls.Add(_chkStartMenu);
            Controls.Add(_chkDesktop);
            Controls.Add(_chkAutorun);
            Controls.Add(_chkLaunch);

            _statusLabel = new Label
            {
                Text = "Ready to install nLaunch.",
                Location = new Point(24, 406),
                Size = new Size(442, 20),
                ForeColor = Color.FromArgb(175, 180, 190)
            };
            Controls.Add(_statusLabel);

            _progress = new ProgressBar
            {
                Location = new Point(24, 430),
                Size = new Size(442, 16),
                Minimum = 0,
                Maximum = 100
            };
            Controls.Add(_progress);

            _installBtn = new Button
            {
                Text = "Install",
                Location = new Point(282, 470),
                Size = new Size(92, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(255, 99, 99),
                ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 9.5f)
            };
            _installBtn.FlatAppearance.BorderSize = 0;
            _installBtn.Click += OnInstallClick;
            Controls.Add(_installBtn);

            _cancelBtn = new Button
            {
                Text = "Cancel",
                Location = new Point(382, 470),
                Size = new Size(84, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(46, 46, 56),
                ForeColor = Color.White
            };
            _cancelBtn.FlatAppearance.BorderColor = Color.FromArgb(72, 72, 86);
            _cancelBtn.Click += delegate { Close(); };
            Controls.Add(_cancelBtn);
        }

        private static CheckBox MakeCheck(string text, int y, bool checkedDefault)
        {
            return new CheckBox
            {
                Text = text,
                Location = new Point(24, y),
                AutoSize = true,
                Checked = checkedDefault,
                ForeColor = Color.White
            };
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            string targetDir = (_dirBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(targetDir))
            {
                MessageBox.Show(this, "Please choose an install folder.", "nLaunch Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _installBtn.Enabled = false;
            _browseBtn.Enabled = false;
            _cancelBtn.Enabled = false;
            _dirBox.Enabled = false;
            _chkStartMenu.Enabled = false;
            _chkDesktop.Enabled = false;
            _chkAutorun.Enabled = false;
            _chkLaunch.Enabled = false;
            _chkDownloadsStack.Enabled = false;
            _chkTaskManager.Enabled = false;
            _chkClipboard.Enabled = false;
            _chkKeepAwake.Enabled = false;
            _chkMisterDm.Enabled = false;

            bool sm = _chkStartMenu.Checked;
            bool desk = _chkDesktop.Checked;
            bool autorun = _chkAutorun.Checked;
            bool launch = _chkLaunch.Checked && !_noLaunch;
            var addons = new Dictionary<string, bool>
            {
                { "task-manager", _chkTaskManager.Checked },
                { "clipboard-manager", _chkClipboard.Checked },
                { "keep-awake", _chkKeepAwake.Checked },
                { "downloads-stack", _chkDownloadsStack.Checked },
                { "mister-dm", _chkMisterDm.Checked },
            };

            var worker = new Thread(delegate()
            {
                try
                {
                    SetupProgram.InstallCore(targetDir, sm, desk, autorun, launch, delegate(int pct, string msg)
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            _progress.Value = Math.Max(0, Math.Min(100, pct));
                            _statusLabel.Text = msg;
                        });
                    }, addons);

                    BeginInvoke((MethodInvoker)delegate
                    {
                        _progress.Value = 100;
                        _statusLabel.Text = "nLaunch installed successfully!";
                        _installBtn.Visible = false;
                        _cancelBtn.Text = "Finish";
                        _cancelBtn.Enabled = true;
                        AcceptButton = _cancelBtn;
                    });
                }
                catch (Exception ex)
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _statusLabel.Text = "Installation failed: " + ex.Message;
                        _installBtn.Enabled = true;
                        _cancelBtn.Enabled = true;
                        MessageBox.Show(this, ex.ToString(), "Installation Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
                }
            });
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }
    }
}
