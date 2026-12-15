# Drop&Hold

Drop&Hold is a lightweight Windows desktop utility that gives you a temporary shelf at the top of the screen for files you are moving between apps. Drag files onto the shelf to stage them, then drag one file or a selection back out when you are ready to drop them elsewhere.

The shelf uses a frosted, blurred view of the desktop and collapses to a small pill after the files have been idle for a short time. This repository contains the application and installer source. Compiled installers are distributed separately through GitHub Releases and are not committed here.

## Features

- Uses Windows drag-image signals to reveal the shelf at the top of the monitor where a file drag is taking place.
- Stages multiple files, with selection controls for dragging one or several files back out.
- Offers copy and cut actions when dropping staged files. Cut removes the original through the Windows Recycle Bin.
- Collapses the shelf to a hover expandable pill when it is idle.
- Opens or hides the shelf with **Ctrl+Alt+D** or from the notification area icon.
- Includes Eco, Balanced, Ultra, and custom graphics settings for blur, tint, render scale, refresh rate, and shadow.
- Can start with Windows and create Start Menu and desktop shortcuts.
- Includes an installer with an install location picker and an uninstaller registered in Windows Installed Apps.
- Includes an in-app Fluent design guide with a live shelf toggle and a disposable file drag/copy/cut lab.

## Requirements

### To run a release

- Windows x64. The app is designed for Windows 11; its application manifest also declares compatibility with Windows 10.
- .NET 10 Desktop Runtime (x64) is required. If it is missing, the Windows .NET app host displays its runtime download prompt before the installer or app starts.

### To build from source

- Windows x64.
- .NET 10 SDK with the Windows desktop build components.
- Windows PowerShell to run `build-installer.ps1`.

The project uses the WPF and Windows Forms frameworks included with .NET. It has no third-party package references.

## Build the installer

From a PowerShell prompt in the repository root, run:

```powershell
./build-installer.ps1
```

The script publishes the app as a framework-dependent, single-file Windows x64 executable, embeds that app executable in the framework-dependent installer, and publishes:

```text
dist/DropHoldSetup.exe
```

That setup executable is the release artifact to upload to the repository's **Releases** page. The build script recreates `obj/installer_stage`, `Installer/DropHoldApp.exe`, and `dist/`; it deletes existing generated output at those paths before rebuilding. Do not keep hand-maintained files in those folders.

To run the application directly from source during development:

```powershell
dotnet run --project DropHold.csproj
```

To publish the application without the installer:

```powershell
dotnet publish DropHold.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist/app
```

## Install and use

1. Download `DropHoldSetup.exe` from a release and run it.
2. Choose the install folder and whether to enable startup, create a Start Menu shortcut, or create a desktop shortcut.
3. Use **Ctrl+Alt+D** or the Drop&Hold notification area icon to show or hide the shelf.
4. Drag files onto the shelf to stage them. Drag staged items back out to another app or folder. Use the shelf controls to select items, clear the shelf, or choose copy/cut when prompted.
5. Open **Graphics Settings...** from the notification area menu to adjust the visual quality and refresh rate.
6. Open **Fluent Design Guide...** from the notification area menu to browse the design tokens and try the safe file handoff lab.

The installer defaults to `%LOCALAPPDATA%\Programs\DropHold`. The application stores its graphics settings under `%LOCALAPPDATA%\DropHold`.

## Repository layout

```text
.
├── Installer/       WPF setup wizard, uninstaller entry point, and shortcut helper
├── Models/          Staged file and graphics settings models
├── Native/          Win32 interop declarations
├── Services/        Desktop glass renderer and global drag detector
├── App.xaml         Application and tray icon startup
├── MainWindow.xaml  File shelf interface
├── SettingsWindow.xaml
├── DropActionMenuWindow.xaml
└── build-installer.ps1
```

Generated build output, embedded app payloads, and executable files are excluded from source control. Release installers should be attached as assets to a GitHub Release rather than committed to the source repository.

## Notes

The project currently uses a global low-level mouse hook and only reveals the shelf when Windows exposes a drag-image window. This avoids opening for ordinary click-and-drag movement; unusual apps that do not create a system drag image may not trigger auto-reveal.

- The installer and app builds target `win-x64`. Other architectures are not configured.
- The installer currently sets the installed display version to `1.0.0`. Update that value and the installer artwork/version text when preparing a future release.
- Windows may display a security prompt for an unsigned executable. Sign release binaries with a trusted code-signing certificate if you have one.
- No `LICENSE` file is included. Add a license before publishing if you want to grant others explicit rights to use, modify, or redistribute the code.

## Contributing

Changes can be made directly in the WPF and C# source. Before publishing a release, build the installer on Windows and verify installation, startup options, tray controls, drag in/out, copy/cut behavior, and uninstallation on a Windows x64 machine.
