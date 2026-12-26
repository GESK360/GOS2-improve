param(
    [string]$WorkspaceDir = "G:\game\GOS2 improve",
    [string]$OutExe = "G:\game\GOS2 improve\release\GOS2_Improve_Patcher.exe"
)
$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }

$staging = Join-Path $WorkspaceDir "builds\patcher_staging"
$bepDir = Join-Path $WorkspaceDir "deps\bepinex"
$pluginDll = Join-Path $WorkspaceDir "builds\GOS2Improve.dll"
$ufsPatch = Join-Path $staging "unityfs_patch.bin"

if (-not (Test-Path $pluginDll)) { throw "GOS2Improve.dll missing. Run tools\build_plugin.ps1 first." }
if (-not (Test-Path $ufsPatch))  { throw "unityfs_patch.bin missing. Run tools\build_patcher_payload.py first." }

# Stage clean payload_bepinex.zip (winhttp.dll + doorstop_config.ini + BepInEx/core/* + BepInEx/plugins/GOS2Improve.dll)
$zipRoot = Join-Path $staging "bep_payload"
if (Test-Path $zipRoot) { Remove-Item -Recurse -Force $zipRoot }
New-Item -ItemType Directory -Force -Path (Join-Path $zipRoot "BepInEx\core") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $zipRoot "BepInEx\plugins") | Out-Null

Copy-Item -Path (Join-Path $bepDir "winhttp.dll") -Destination $zipRoot -Force
Copy-Item -Path (Join-Path $bepDir "doorstop_config.ini") -Destination $zipRoot -Force
Get-ChildItem -Path (Join-Path $bepDir "BepInEx\core") -Filter "*.dll" | ForEach-Object {
    Copy-Item -Path $_.FullName -Destination (Join-Path $zipRoot "BepInEx\core") -Force
}
Copy-Item -Path $pluginDll -Destination (Join-Path $zipRoot "BepInEx\plugins\GOS2Improve.dll") -Force

$payloadZip = Join-Path $staging "payload_bepinex.zip"
if (Test-Path $payloadZip) { Remove-Item -Force $payloadZip }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($zipRoot, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

$outDir = Split-Path -Parent $OutExe
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$srcFile = Join-Path $WorkspaceDir "src\GOS2Patcher\Program.cs"
$argsList = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/platform:anycpu",
    "/out:$OutExe",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:System.IO.Compression.dll",
    "/r:System.IO.Compression.FileSystem.dll",
    "/resource:$payloadZip,payload_bepinex.zip",
    "/resource:$ufsPatch,unityfs_patch.bin",
    $srcFile
)

Write-Host "Compiling standalone one-click patcher EXE..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) { throw "csc.exe failed with exit code $LASTEXITCODE" }

$info = Get-Item $OutExe
$hash = (Get-FileHash -Algorithm SHA256 $OutExe).Hash
Write-Host ("SUCCESS: {0} ({1:N2} MiB, SHA256={2})" -f $OutExe, ($info.Length / 1MB), $hash)
