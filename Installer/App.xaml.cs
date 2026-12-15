using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace DropHoldSetup;

public partial class App : System.Windows.Application
{
    internal const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DropHold";
    internal const string AppRegistryName = "DropHold";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            RunUninstall();
            Shutdown();
            return;
        }

        var win = new MainWindow();
        win.Show();
    }

    private static void RunUninstall()
    {
        var answer = System.Windows.MessageBox.Show(
            "Are you sure you want to uninstall Drop&Hold from your computer?",
            "Uninstall Drop&Hold",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes) return;

        try
        {
            foreach (var proc in Process.GetProcessesByName("DropHold"))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                }
                catch { }
            }

            string? installLocation = null;
            using (var uninstKey = Registry.CurrentUser.OpenSubKey(UninstallKeyPath, writable: false))
            {
                installLocation = uninstKey?.GetValue("InstallLocation") as string;
            }

            using (var runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true))
            {
                runKey?.DeleteValue(AppRegistryName, throwOnMissingValue: false);
            }

            Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, throwOnMissingSubKey: false);

            string startMenuLnk = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                "Programs",
                "Drop&Hold.lnk");
            if (File.Exists(startMenuLnk)) File.Delete(startMenuLnk);

            string desktopLnk = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                "Drop&Hold.lnk");
            if (File.Exists(desktopLnk)) File.Delete(desktopLnk);

            if (!string.IsNullOrWhiteSpace(installLocation) && Directory.Exists(installLocation))
            {
                // Schedule self-deletion of install directory after Uninstall.exe exits
                var psi = new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{installLocation}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                Process.Start(psi);
            }

            System.Windows.MessageBox.Show(
                "Drop&Hold has been uninstalled.",
                "Uninstall Drop&Hold",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Uninstall encountered an error: {ex.Message}",
                "Uninstall Drop&Hold",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}
