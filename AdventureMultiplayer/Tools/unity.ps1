<#
.SYNOPSIS
    Unity command-line wrapper for Rush Champions (batch mode — the Editor must be CLOSED).

.EXAMPLE
    .\Tools\unity.ps1 compile                   # import + compile scripts, fail on errors
    .\Tools\unity.ps1 build                     # Windows 64-bit build -> Builds/Win64
    .\Tools\unity.ps1 build -Target WebGL -Dev  # development WebGL build
    .\Tools\unity.ps1 test                      # EditMode tests -> Logs/TestResults-EditMode.xml
    .\Tools\unity.ps1 test -TestPlatform PlayMode
    .\Tools\unity.ps1 routes                    # generate bot routes in race scenes that have none
    .\Tools\unity.ps1 routes -Scenes "Assets/RC/Scenes/DeathRunL2.unity" -Force
#>
param(
    [Parameter(Position = 0)]
    [ValidateSet('compile', 'build', 'test', 'routes')]
    [string]$Command = 'compile',

    [string]$Scenes,
    [switch]$Force,

    [ValidateSet('Win64', 'Android', 'WebGL')]
    [string]$Target = 'Win64',

    [ValidateSet('EditMode', 'PlayMode')]
    [string]$TestPlatform = 'EditMode',

    [string]$Output,
    [switch]$Dev,
    [string]$UnityPath
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

# ── Locate the Editor matching ProjectVersion.txt ──────────────────────────
if (-not $UnityPath) {
    $version = (Select-String -Path "$root\ProjectSettings\ProjectVersion.txt" -Pattern '^m_EditorVersion:\s*(\S+)').Matches[0].Groups[1].Value
    $installRoots = @("$env:ProgramFiles\Unity\Hub\Editor")
    $secondary = "$env:APPDATA\UnityHub\secondaryInstallPath.json"
    if (Test-Path $secondary) {
        $p = (Get-Content $secondary -Raw | ConvertFrom-Json)
        if ($p) { $installRoots = @($p) + $installRoots }
    }
    foreach ($r in $installRoots) {
        $candidate = Join-Path $r "$version\Editor\Unity.exe"
        if (Test-Path $candidate) { $UnityPath = $candidate; break }
    }
    if (-not $UnityPath) { throw "Unity $version not found in: $($installRoots -join ', '). Pass -UnityPath." }
}

# ── Batch mode can't open a project the Editor already has open ─────────────
if (Test-Path "$root\Temp\UnityLockfile") {
    try {
        $fs = [System.IO.File]::Open("$root\Temp\UnityLockfile", 'Open', 'ReadWrite', 'None'); $fs.Close()
    } catch {
        throw 'The Unity Editor has this project open. Close it first (batch mode needs exclusive access).'
    }
}

$logDir = "$root\Logs"
New-Item -ItemType Directory -Force $logDir | Out-Null
$log = "$logDir\cli-$Command.log"

$unityArgs = @('-batchmode', '-nographics', '-projectPath', "`"$root`"", '-logFile', "`"$log`"")

switch ($Command) {
    'compile' {
        $unityArgs += '-quit'
    }
    'build' {
        if (-not $Output) { $Output = "Builds\$Target" }
        $unityArgs += @('-quit', '-executeMethod', 'AdventureMultiplayer.Editor.CommandLineBuild.Build',
                        '-rcTarget', $Target, '-rcOutput', "`"$Output`"")
        if ($Dev) { $unityArgs += '-rcDevelopment' }
    }
    'routes' {
        $unityArgs += @('-quit', '-executeMethod', 'AdventureMultiplayer.Editor.BotRouteBatch.Generate')
        if ($Scenes) { $unityArgs += @('-rcScenes', "`"$Scenes`"") }
        if ($Force)  { $unityArgs += '-rcForce' }
    }
    'test' {
        $results = "$logDir\TestResults-$TestPlatform.xml"
        # -runTests quits on its own; adding -quit would exit before tests run.
        $unityArgs += @('-runTests', '-testPlatform', $TestPlatform, '-testResults', "`"$results`"")
    }
}

Write-Host "Unity : $UnityPath"
Write-Host "Run   : $Command  (log: $log)"
$sw = [Diagnostics.Stopwatch]::StartNew()
$proc = Start-Process -FilePath $UnityPath -ArgumentList $unityArgs -NoNewWindow -Wait -PassThru
$code = $proc.ExitCode
Write-Host ("Done  : exit {0} in {1:mm\:ss}" -f $code, $sw.Elapsed)

if ($Command -eq 'test' -and (Test-Path $results)) {
    $run = ([xml](Get-Content $results -Raw)).'test-run'
    Write-Host "Tests : $($run.passed) passed, $($run.failed) failed, $($run.skipped) skipped  ($results)"
}

if ($code -ne 0) {
    Write-Host "`n--- errors from log ---" -ForegroundColor Red
    Select-String -Path $log -Pattern 'error CS\d+|\[CommandLineBuild\] FAILED|\[BotRouteBatch\].*FAILED|Scripts have compiler errors|Exception' |
        Select-Object -First 30 | ForEach-Object { Write-Host $_.Line -ForegroundColor Red }
}
exit $code
