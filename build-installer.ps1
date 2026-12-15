$ErrorActionPreference = "Stop"

$dotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) {
    $dotnet = "dotnet"
}

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$stageDir = Join-Path $root "obj\installer_stage"
$appPayload = Join-Path $root "Installer\DropHoldApp.exe"
$distDir = Join-Path $root "dist"

if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
if (Test-Path $appPayload) { Remove-Item $appPayload -Force }
if (Test-Path $distDir) { Remove-Item $distDir -Recurse -Force }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null
New-Item -ItemType Directory -Path $distDir -Force | Out-Null

Write-Host "1/3 Publishing DropHold..."
& $dotnet publish (Join-Path $root "DropHold.csproj") -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $stageDir
if ($LASTEXITCODE -ne 0) { throw "DropHold publish failed." }

Write-Host "2/3 Embedding the DropHold app..."
Copy-Item -LiteralPath (Join-Path $stageDir "DropHold.exe") -Destination $appPayload -Force

Write-Host "3/3 Publishing single-file DropHoldSetup.exe..."
& $dotnet publish (Join-Path $root "Installer\DropHoldSetup.csproj") -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $distDir
if ($LASTEXITCODE -ne 0) { throw "DropHoldSetup publish failed." }

Write-Host "Done: $(Join-Path $distDir 'DropHoldSetup.exe')"
