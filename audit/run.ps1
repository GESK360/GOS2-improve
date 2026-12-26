param([string]$PythonPath = "$env:USERPROFILE\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe")
$ErrorActionPreference = "Stop"
$oldPythonPath = $env:PYTHONPATH
$oldUtf = $env:PYTHONUTF8
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $env:PYTHONPATH = "$PSScriptRoot\lib"
    $env:PYTHONUTF8 = "1"
    foreach ($script in "assets", "il", "detail", "check") {
        Write-Output "Running $script.py"
        & $PythonPath "$PSScriptRoot\$script.py"
        if ($LASTEXITCODE -ne 0) { throw "$script.py failed" }
    }
} finally {
    $env:PYTHONPATH = $oldPythonPath
    $env:PYTHONUTF8 = $oldUtf
    Pop-Location
}
