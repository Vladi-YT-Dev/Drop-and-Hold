using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows;
using DropHold.Models;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace DropHold;

public partial class App : System.Windows.Application
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "DropHold";

    private Mutex? _singleInstanceMutex;
    private Forms.NotifyIcon? _trayIcon;
    private Forms.ToolStripMenuItem? _startupMenuItem;
    private MainWindow? _mainWindow;
    private SettingsWindow? _settingsWindow;
    private DesignGuideWindow? _designGuideWindow;
    private GraphicsSettings _graphicsSettings = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstanceMutex = new Mutex(true, "Local\\DropHold_Fluent_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        base.OnStartup(e);

        _graphicsSettings = GraphicsSettings.Load();
        _mainWindow = new MainWindow(_graphicsSettings);
        InitializeTrayIcon();

        if (e.Args.Any(a => string.Equals(a, "--design-guide", StringComparison.OrdinalIgnoreCase)))
        {
            OpenDesignGuide();
        }
    }

    private void InitializeTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Show Drop&Hold (Ctrl+Alt+D)", null, (_, _) => _mainWindow?.ToggleOrExpandFromUser());
        menu.Items.Add("Graphics Settings...", null, (_, _) => OpenGraphicsSettings());
        menu.Items.Add("Fluent Design Guide...", null, (_, _) => OpenDesignGuide());

        _startupMenuItem = new Forms.ToolStripMenuItem("Start at Boot")
        {
            Checked = IsRunAtBootEnabled(),
            CheckOnClick = false
        };
        _startupMenuItem.Click += (_, _) => ToggleRunAtBoot();
        menu.Items.Add(_startupMenuItem);

        menu.Items.Add("Clear Staged Files", null, (_, _) => _mainWindow?.ClearAllFiles());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApplication());

        _trayIcon = new Forms.NotifyIcon
        {
            Text = "Drop&Hold — Drag files to the top of the screen",
            Icon = CreateTrayFolderIcon(),
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                _mainWindow?.ToggleOrExpandFromUser();
            }
        };
    }

    private void OpenGraphicsSettings()
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_graphicsSettings, updated =>
        {
            _mainWindow?.ApplyGraphicsSettings(updated);
        });
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    private void OpenDesignGuide()
    {
        if (_designGuideWindow != null)
        {
            _designGuideWindow.Activate();
            return;
        }

        _designGuideWindow = new DesignGuideWindow(_mainWindow!);
        _designGuideWindow.Closed += (_, _) => _designGuideWindow = null;
        _designGuideWindow.Show();
    }

    private static Icon CreateTrayFolderIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var backBrush = new SolidBrush(Color.FromArgb(224, 150, 0));
            using var frontBrush = new SolidBrush(Color.FromArgb(250, 196, 48));

            g.FillRectangle(backBrush, 3, 6, 11, 6);
            g.FillRectangle(backBrush, 3, 9, 26, 17);
            g.FillRectangle(frontBrush, 3, 12, 26, 14);
        }

        IntPtr hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    private static bool IsRunAtBootEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(RunValueName) is string val && !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    private void ToggleRunAtBoot()
    {
        try
        {
            bool enable = !IsRunAtBootEnabled();
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (enable)
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(RunValueName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }

            if (_startupMenuItem != null)
            {
                _startupMenuItem.Checked = IsRunAtBootEnabled();
            }
        }
        catch
        {
            // Ignore registry errors
        }
    }

    private void ExitApplication()
    {
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _settingsWindow?.Close();
        _designGuideWindow?.Close();
        _mainWindow?.PrepareForExit();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
