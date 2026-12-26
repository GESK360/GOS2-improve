param(
    [string]$SourceGameDir = "G:\game\Guns of Succubus 2",
    [string]$WorkspaceDir = "G:\game\GOS2 improve",
    [string]$BepInExDir = "G:\game\GOS2 improve\deps\bepinex",
    [string]$PluginDll = "G:\game\GOS2 improve\builds\GOS2Improve.dll"
)
$ErrorActionPreference = "Stop"

if (-not (Test-Path $PluginDll)) {
    throw "GOS2Improve.dll not found at $PluginDll. Run tools\build_plugin.ps1 first."
}

$coreExeFiles = @("Guns_of_Succubus2.exe", "UnityCrashHandler32.exe", "UnityPlayer.dll")
$coreDataFiles = @("app.info", "boot.config", "data.unity3d")
$coreDataDirs = @("Managed", "Plugins", "Resources")

function Copy-Or-Hardlink($src, $dst, [bool]$forceCopy = $false) {
    $parent = Split-Path -Parent $dst
    if (-not (Test-Path $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    if (Test-Path $dst) { Remove-Item -Force $dst }
    if (-not $forceCopy) {
        try {
            New-Item -ItemType HardLink -Path $dst -Target $src | Out-Null
            return
        } catch {
            # Fallback to regular copy if across volumes
        }
    }
    Copy-Item -Path $src -Destination $dst -Force
}

function Mirror-CleanGame($targetDir, [bool]$copyDataUnity3d = $false, [bool]$useDedupBundle = $false) {
    New-Item -ItemType Directory -Force -Path $targetDir | Out-Null

    foreach ($f in $coreExeFiles) {
        $src = Join-Path $SourceGameDir $f
        if (Test-Path $src) { Copy-Or-Hardlink $src (Join-Path $targetDir $f) $false }
    }

    # MonoBleedingEdge
    $monoSrc = Join-Path $SourceGameDir "MonoBleedingEdge"
    $monoDst = Join-Path $targetDir "MonoBleedingEdge"
    if (Test-Path $monoSrc) {
        Get-ChildItem -Path $monoSrc -Recurse -File | ForEach-Object {
            $rel = $_.FullName.Substring($monoSrc.Length).TrimStart('\')
            Copy-Or-Hardlink $_.FullName (Join-Path $monoDst $rel) $false
        }
    }

    # Guns_of_Succubus2_Data (only official runtime files, excluding unpacked/backup folders)
    $dataSrc = Join-Path $SourceGameDir "Guns_of_Succubus2_Data"
    $dataDst = Join-Path $targetDir "Guns_of_Succubus2_Data"
    New-Item -ItemType Directory -Force -Path $dataDst | Out-Null

    foreach ($f in $coreDataFiles) {
        $src = Join-Path $dataSrc $f
        $dst = Join-Path $dataDst $f
        if ($f -eq "data.unity3d" -and $useDedupBundle) {
            $dedupBundle = Join-Path $WorkspaceDir "builds\03-assets\Guns_of_Succubus2_Data\data.unity3d"
            if (Test-Path $dedupBundle) {
                if ((Resolve-Path $dedupBundle).Path -ne $dst) {
                    Copy-Or-Hardlink $dedupBundle $dst $false
                }
                continue
            }
        }
        if (Test-Path $src) {
            Copy-Or-Hardlink $src $dst ($copyDataUnity3d -and ($f -eq "data.unity3d"))
        }
    }
    Get-ChildItem -Path $dataSrc -Filter "*.resource" -File | ForEach-Object {
        Copy-Or-Hardlink $_.FullName (Join-Path $dataDst $_.Name) $false
    }
    foreach ($d in $coreDataDirs) {
        $subSrc = Join-Path $dataSrc $d
        $subDst = Join-Path $dataDst $d
        if (Test-Path $subSrc) {
            Get-ChildItem -Path $subSrc -Recurse -File | ForEach-Object {
                $rel = $_.FullName.Substring($subSrc.Length).TrimStart('\')
                Copy-Or-Hardlink $_.FullName (Join-Path $subDst $rel) $false
            }
        }
    }
}

function Install-BepInExAndConfig($targetDir, $stageName, [hashtable]$cfg) {
    # Copy BepInEx runtime files (winhttp.dll, doorstop_config.ini, BepInEx/)
    Copy-Item -Path (Join-Path $BepInExDir "winhttp.dll") -Destination $targetDir -Force
    Copy-Item -Path (Join-Path $BepInExDir "doorstop_config.ini") -Destination $targetDir -Force

    $bepSrc = Join-Path $BepInExDir "BepInEx"
    $bepDst = Join-Path $targetDir "BepInEx"
    New-Item -ItemType Directory -Force -Path (Join-Path $bepDst "plugins") | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $bepDst "config") | Out-Null
    Copy-Item -Path (Join-Path $bepSrc "core") -Destination $bepDst -Recurse -Force

    Copy-Item -Path $PluginDll -Destination (Join-Path $bepDst "plugins\GOS2Improve.dll") -Force

    $benchDir = Join-Path $WorkspaceDir "bench"
    $cfgContent = @"
[Stage0_Isolation]
EnableSaveIsolation = $($cfg.SaveIsolation)
IsolatedSaveSubdir = GOS2_IsolatedSave

[Stage0_Telemetry]
EnableTelemetry = $($cfg.Telemetry)
BuildTag = $stageName
CaseId = AUTO
OutputDir = $benchDir

[Stage1_StoryBoundary]
EnableStoryBoundaryFix = $($cfg.StoryBoundary)
FixScript00606Right2 = $($cfg.StoryBoundary)
FixScript00902OffMesageBacks = $($cfg.StoryBoundary)
TrimVectorWhitespace = $($cfg.StoryBoundary)

[Stage2_StoryCache]
EnableSpriteCache = $($cfg.SpriteCache)
EnablePreload = $($cfg.Preload)
SceneCacheBudgetMiB = 64
PreloadBudgetMiB = 16
PreloadLookaheadBlocks = 2
EnableTypewriterOpt = $($cfg.Typewriter)
TypewriterCharInterval = 0.03

[Stage2_SceneLoad]
EnableSceneLoadOpt = $($cfg.SceneLoad)
EnableOpPreloadIntro = $($cfg.OpPreload)
EnableTransitionSpeedOpt = $($cfg.FadeOpt)
TransitionSpeedMultiplier = 2.8

[Stage4_LogicOpt]
EnablePlayerOpt = $($cfg.LogicOpt)
EnableCollisionOpt = $($cfg.LogicOpt)
EnableCursorOpt = $($cfg.LogicOpt)
EnableBoss011Opt = $($cfg.LogicOpt)

[Stage4_GameplayQoL]
ShowPlayerHitbox = $($cfg.LogicOpt)
EnableShiftBurstFix = $($cfg.LogicOpt)
"@
    Set-Content -Path (Join-Path $bepDst "config\com.gos2improve.plugin.cfg") -Value $cfgContent -Encoding UTF8

    # Write stage manifest with input SHA-256 digests & rollback info
    $dllHash = (Get-FileHash -Algorithm SHA256 (Join-Path $targetDir "Guns_of_Succubus2_Data\Managed\Assembly-CSharp.dll")).Hash
    $pluginHash = (Get-FileHash -Algorithm SHA256 (Join-Path $bepDst "plugins\GOS2Improve.dll")).Hash
    $dataFile = Get-Item (Join-Path $targetDir "Guns_of_Succubus2_Data\data.unity3d")
    $manifest = [ordered]@{
        stage = $stageName
        created_at = (Get-Date).ToString("o")
        source_game_dir = $SourceGameDir
        assembly_csharp_sha256 = $dllHash
        plugin_dll_sha256 = $pluginHash
        data_unity3d_bytes = $dataFile.Length
        switches = $cfg
        rollback_instructions = "Remove winhttp.dll or delete BepInEx/plugins/GOS2Improve.dll to restore stock runtime behavior."
    }
    $manifest | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $targetDir "build_manifest.json") -Encoding UTF8
}

$stages = @(
    @{ Name = "baseline";  Dir = (Join-Path $WorkspaceDir "baseline");        CopyBundle = $false; UseDedup = $false; Cfg = @{ SaveIsolation="true"; Telemetry="true"; StoryBoundary="false"; SpriteCache="false"; Preload="false"; Typewriter="false"; SceneLoad="false"; OpPreload="false"; FadeOpt="false"; LogicOpt="false" } },
    @{ Name = "01-story";  Dir = (Join-Path $WorkspaceDir "builds\01-story"); CopyBundle = $false; UseDedup = $false; Cfg = @{ SaveIsolation="true"; Telemetry="true"; StoryBoundary="true";  SpriteCache="false"; Preload="false"; Typewriter="false"; SceneLoad="false"; OpPreload="false"; FadeOpt="false"; LogicOpt="false" } },
    @{ Name = "02-cache";  Dir = (Join-Path $WorkspaceDir "builds\02-cache"); CopyBundle = $false; UseDedup = $false; Cfg = @{ SaveIsolation="true"; Telemetry="true"; StoryBoundary="true";  SpriteCache="true";  Preload="true";  Typewriter="true";  SceneLoad="true";  OpPreload="false"; FadeOpt="true";  LogicOpt="false" } },
    @{ Name = "03-assets"; Dir = (Join-Path $WorkspaceDir "builds\03-assets");CopyBundle = $false; UseDedup = $true;  Cfg = @{ SaveIsolation="true"; Telemetry="true"; StoryBoundary="true";  SpriteCache="true";  Preload="true";  Typewriter="true";  SceneLoad="true";  OpPreload="false"; FadeOpt="true";  LogicOpt="false" } },
    @{ Name = "04-logic";  Dir = (Join-Path $WorkspaceDir "builds\04-logic"); CopyBundle = $false; UseDedup = $true;  Cfg = @{ SaveIsolation="true"; Telemetry="true"; StoryBoundary="true";  SpriteCache="true";  Preload="true";  Typewriter="true";  SceneLoad="true";  OpPreload="false"; FadeOpt="true";  LogicOpt="true"  } }
)

foreach ($s in $stages) {
    Write-Host "=== Setting up stage: $($s.Name) -> $($s.Dir) ==="
    Mirror-CleanGame $s.Dir $s.CopyBundle $s.UseDedup
    Install-BepInExAndConfig $s.Dir $s.Name $s.Cfg
}

Write-Host "All staged builds created successfully."
