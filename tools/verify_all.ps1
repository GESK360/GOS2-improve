param(
    [string]$SourceGameDir = "G:\game\Guns of Succubus 2",
    [string]$WorkspaceDir = "G:\game\GOS2 improve"
)
$ErrorActionPreference = "Stop"

$expectedDataSha = "5359CB4FC7098F395849A33EE7205769C4CDC693B809597AA197E4CD5C1E10C7"
$expectedDllSha  = "F69B97F99FDD27C01D9422D7476C0DC9A7D9DE26F93DA1467D1ABB456EF025EF"

Write-Host "=== 1. Verifying Read-Only Original Game Integrity (R01) ==="
$actualDataSha = (Get-FileHash -Algorithm SHA256 (Join-Path $SourceGameDir "Guns_of_Succubus2_Data\data.unity3d")).Hash
$actualDllSha  = (Get-FileHash -Algorithm SHA256 (Join-Path $SourceGameDir "Guns_of_Succubus2_Data\Managed\Assembly-CSharp.dll")).Hash

if ($actualDataSha -ne $expectedDataSha) { throw "Original data.unity3d SHA-256 mismatch! Got $actualDataSha" }
if ($actualDllSha  -ne $expectedDllSha)  { throw "Original Assembly-CSharp.dll SHA-256 mismatch! Got $actualDllSha" }
Write-Host "  [PASS] Original data.unity3d SHA-256 unchanged ($actualDataSha)"
Write-Host "  [PASS] Original Assembly-CSharp.dll SHA-256 unchanged ($actualDllSha)"

Write-Host "=== 2. Verifying Staged Build Directories & Manifests ==="
$stageDirs = @(
    (Join-Path $WorkspaceDir "baseline"),
    (Join-Path $WorkspaceDir "builds\01-story"),
    (Join-Path $WorkspaceDir "builds\02-cache"),
    (Join-Path $WorkspaceDir "builds\03-assets"),
    (Join-Path $WorkspaceDir "builds\04-logic")
)
foreach ($d in $stageDirs) {
    $m = Join-Path $d "build_manifest.json"
    $p = Join-Path $d "BepInEx\plugins\GOS2Improve.dll"
    $c = Join-Path $d "BepInEx\config\com.gos2improve.plugin.cfg"
    $e = Join-Path $d "Guns_of_Succubus2.exe"
    if (-not ((Test-Path $m) -and (Test-Path $p) -and (Test-Path $c) -and (Test-Path $e))) {
        throw "Incomplete staged build at $d"
    }
    Write-Host "  [PASS] $d (manifest + exe + BepInEx plugin + stage config present)"
}

Write-Host "=== 3. Verifying Offline Reports ==="
foreach ($rep in @("s06_validation_report.json", "stage3_delta_pilot_report.json", "stage3_assets_report.json")) {
    $rp = Join-Path $WorkspaceDir "bench\$rep"
    if (Test-Path $rp) {
        Write-Host "  [PASS] bench\$rep exists ($((Get-Item $rp).Length) bytes)"
    } else {
        Write-Host "  [WARN] bench\$rep not found yet"
    }
}

Write-Host "All integrity checks PASSED."
