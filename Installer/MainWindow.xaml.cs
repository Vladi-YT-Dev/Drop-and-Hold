using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace DropHoldSetup;

public partial class MainWindow : Window
{
    private enum WizardStep
    {
        Welcome,
        Options,
        Installing,
        Finish
    }

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private WizardStep _step = WizardStep.Welcome;
    private string _installedExePath = string.Empty;

    public MainWindow()
    {
        InitializeComponent();

        InstallPathBox.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "DropHold");

        ShowStep(WizardStep.Welcome);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        int dark = IsSystemDarkTheme() ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
    }

    private static bool IsSystemDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int v) return v == 0;
        }
        catch { }
        return true;
    }

    private void ShowStep(WizardStep step)
    {
        _step = step;

        WelcomePage.Visibility = step == WizardStep.Welcome ? Visibility.Visible : Visibility.Collapsed;
        OptionsPage.Visibility = step == WizardStep.Options ? Visibility.Visible : Visibility.Collapsed;
        InstallingPage.Visibility = step == WizardStep.Installing ? Visibility.Visible : Visibility.Collapsed;
        FinishPage.Visibility = step == WizardStep.Finish ? Visibility.Visible : Visibility.Collapsed;

        switch (step)
        {
            case WizardStep.Welcome:
                BackButton.Visibility = Visibility.Collapsed;
                PrimaryButton.Content = "Next >";
                PrimaryButton.IsEnabled = true;
                CancelButton.Visibility = Visibility.Visible;
                CancelButton.IsEnabled = true;
                break;

            case WizardStep.Options:
                BackButton.Visibility = Visibility.Visible;
                BackButton.IsEnabled = true;
                PrimaryButton.Content = "Install";
                PrimaryButton.IsEnabled = true;
                CancelButton.Visibility = Visibility.Visible;
                CancelButton.IsEnabled = true;
                break;

            case WizardStep.Installing:
                BackButton.Visibility = Visibility.Collapsed;
                PrimaryButton.Content = "Install";
                PrimaryButton.IsEnabled = false;
                CancelButton.IsEnabled = false;
                break;

            case WizardStep.Finish:
                BackButton.Visibility = Visibility.Collapsed;
                PrimaryButton.Content = "Finish";
                PrimaryButton.IsEnabled = true;
                CancelButton.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new Forms.FolderBrowserDialog
        {
            Description = "Select folder to install Drop&Hold",
            SelectedPath = Directory.Exists(InstallPathBox.Text)
                ? InstallPathBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            UseDescriptionForTitle = true
        };

        if (dlg.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            string selected = dlg.SelectedPath;
            if (!selected.EndsWith("DropHold", StringComparison.OrdinalIgnoreCase))
            {
                selected = Path.Combine(selected, "DropHold");
            }
            InstallPathBox.Text = selected;
        }
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (_step == WizardStep.Options)
        {
            ShowStep(WizardStep.Welcome);
        }
    }

    private async void PrimaryButton_Click(object sender, RoutedEventArgs e)
    {
        switch (_step)
        {
            case WizardStep.Welcome:
                ShowStep(WizardStep.Options);
                break;

            case WizardStep.Options:
                await RunInstallationAsync();
                break;

            case WizardStep.Finish:
                if (LaunchNowCheckBox.IsChecked == true && File.Exists(_installedExePath))
                {
                    Process.Start(new ProcessStartInfo(_installedExePath)
                    {
                        WorkingDirectory = Path.GetDirectoryName(_installedExePath) ?? string.Empty,
                        UseShellExecute = true
                    });
                }
                Close();
                break;
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private async Task RunInstallationAsync()
    {
        string targetDir = InstallPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            System.Windows.MessageBox.Show("Please enter a valid install directory.", "Drop&Hold Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        bool startAtBoot = StartAtBootCheckBox.IsChecked == true;
        bool createStartMenu = StartMenuCheckBox.IsChecked == true;
        bool createDesktop = DesktopShortcutCheckBox.IsChecked == true;

        ShowStep(WizardStep.Installing);

        try
        {
            await Task.Run(async () =>
            {
                ReportProgress(15, "Stopping any running Drop&Hold instance...", targetDir);
                foreach (var proc in Process.GetProcessesByName("DropHold"))
                {
                    try
                    {
                        proc.Kill(entireProcessTree: true);
                        proc.WaitForExit(3000);
                    }
                    catch { }
                }
                await Task.Delay(250);

                ReportProgress(35, "Extracting Drop&Hold files...", $"Installing to {targetDir}");
                Directory.CreateDirectory(targetDir);

                _installedExePath = Path.Combine(targetDir, "DropHold.exe");
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("DropHoldApp.exe")
                    ?? throw new InvalidOperationException("Embedded DropHoldApp.exe was not found."))
                using (var output = new FileStream(_installedExePath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    await stream.CopyToAsync(output);
                }

                if (!File.Exists(_installedExePath))
                {
                    throw new FileNotFoundException("DropHold.exe was not found after extraction.", _installedExePath);
                }

                ReportProgress(65, "Registering uninstaller...", "Adding Drop&Hold to Windows Installed Apps");
                string uninstallerPath = Path.Combine(targetDir, "Uninstall.exe");
                string? selfExe = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(selfExe) && File.Exists(selfExe))
                {
                    File.Copy(selfExe, uninstallerPath, overwrite: true);
                }

                using (var uninstKey = Registry.CurrentUser.CreateSubKey(App.UninstallKeyPath))
                {
                    uninstKey.SetValue("DisplayName", "Drop&Hold");
                    uninstKey.SetValue("DisplayVersion", "1.0.0");
                    uninstKey.SetValue("Publisher", "Drop&Hold");
                    uninstKey.SetValue("InstallLocation", targetDir);
                    uninstKey.SetValue("DisplayIcon", _installedExePath);
                    uninstKey.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall");
                    uninstKey.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    uninstKey.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                }

                ReportProgress(80, "Configuring startup at Windows boot...", startAtBoot ? "Enabled in Windows Startup" : "Disabled");
                using (var runKey = Registry.CurrentUser.CreateSubKey(App.RunKeyPath))
                {
                    if (startAtBoot)
                    {
                        runKey.SetValue(App.AppRegistryName, $"\"{_installedExePath}\"");
                    }
                    else
                    {
                        runKey.DeleteValue(App.AppRegistryName, throwOnMissingValue: false);
                    }
                }

                ReportProgress(92, "Creating shortcuts...", string.Empty);
                if (createStartMenu)
                {
                    string programsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs");
                    Directory.CreateDirectory(programsDir);
                    ShellShortcut.Create(
                        Path.Combine(programsDir, "Drop&Hold.lnk"),
                        _installedExePath,
                        targetDir,
                        "Drop&Hold — Top-edge frosted file shelf");
                }

                if (createDesktop)
                {
                    string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    ShellShortcut.Create(
                        Path.Combine(desktopDir, "Drop&Hold.lnk"),
                        _installedExePath,
                        targetDir,
                        "Drop&Hold — Top-edge frosted file shelf");
                }

                await Task.Delay(250);
                ReportProgress(100, "Installation complete!", targetDir);
            });

            FinishSummaryText.Text =
                $"Drop&Hold has been installed to:\n{targetDir}\n\n" +
                (startAtBoot ? "Drop&Hold is configured to start automatically when Windows boots." : "Automatic startup at boot is disabled (you can enable it anytime from the tray icon).");

            ShowStep(WizardStep.Finish);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Installation failed:\n{ex.Message}",
                "Drop&Hold Setup",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            ShowStep(WizardStep.Options);
        }
    }

    private void ReportProgress(int percent, string status, string details)
    {
        Dispatcher.Invoke(() =>
        {
            InstallProgressBar.Value = percent;
            InstallStatusText.Text = status;
            InstallDetailsText.Text = details;
        });
    }
}
