param(
    [string]$GameDir = "G:\game\Guns of Succubus 2",
    [string]$BepInExCore = "$PSScriptRoot\..\deps\bepinex\BepInEx\core",
    [string]$OutDll = "$PSScriptRoot\..\builds\GOS2Improve.dll"
)
$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

$managed = Join-Path $GameDir "Guns_of_Succubus2_Data\Managed"
$bepCore = (Resolve-Path $BepInExCore).Path
$outDir = Split-Path -Parent $OutDll
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$refs = @(
    (Join-Path $managed "Assembly-CSharp.dll"),
    (Join-Path $managed "Assembly-CSharp-firstpass.dll"),
    (Join-Path $managed "netstandard.dll"),
    (Join-Path $managed "UnityEngine.dll"),
    (Join-Path $managed "UnityEngine.CoreModule.dll"),
    (Join-Path $managed "UnityEngine.UI.dll"),
    (Join-Path $managed "UnityEngine.UIModule.dll"),
    (Join-Path $managed "UnityEngine.AnimationModule.dll"),
    (Join-Path $managed "UnityEngine.Physics2DModule.dll"),
    (Join-Path $managed "UnityEngine.InputLegacyModule.dll"),
    (Join-Path $managed "UnityEngine.TextRenderingModule.dll"),
    (Join-Path $managed "Unity.TextMeshPro.dll"),
    (Join-Path $bepCore "BepInEx.dll"),
    (Join-Path $bepCore "0Harmony.dll"),
    "System.dll",
    "System.Core.dll"
)

$sources = Get-ChildItem -Path "$PSScriptRoot\..\src\GOS2Improve" -Filter "*.cs" -Recurse | Select-Object -ExpandProperty FullName

$argsList = @(
    "/nologo",
    "/target:library",
    "/optimize+",
    "/platform:x86",
    "/out:$OutDll"
)
foreach ($r in $refs) {
    $argsList += "/r:$r"
}
foreach ($s in $sources) {
    $argsList += $s
}

Write-Host "Compiling GOS2Improve.dll with csc.exe..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe compilation failed with exit code $LASTEXITCODE"
}
$hash = (Get-FileHash -Algorithm SHA256 $OutDll).Hash
Write-Host "SUCCESS: $OutDll (SHA256=$hash)"
