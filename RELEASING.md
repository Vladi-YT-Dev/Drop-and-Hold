# Releasing Drop&Hold

This repository keeps source code separate from compiled release binaries. Attach the installer to a GitHub Release; do not commit it to the repository.

1. Update the version shown in `Installer/MainWindow.xaml` and the `DisplayVersion` value in `Installer/MainWindow.xaml.cs`.
2. Build on Windows x64 with the .NET 10 SDK by running `./build-installer.ps1` from the repository root.
3. Confirm that `dist/DropHoldSetup.exe` was created and that it installs, launches, and uninstalls correctly on a Windows x64 system.
4. Create a GitHub Release with a version tag such as `v1.0.0` and attach `dist/DropHoldSetup.exe` as a release asset.
5. Include concise release notes describing user-visible changes and any known issues.

The release installer is framework-dependent for Windows x64 and requires the .NET 10 Desktop Runtime. If the runtime is missing, the app host presents its download prompt before setup can start.
