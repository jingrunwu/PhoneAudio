# Regression check for scripts\acceptance-audio.ps1 log-window handling.
#
# It runs the real acceptance helper for a few seconds with a fixture data directory
# (not a product audio acceptance run) and injects two app-log events while the
# recording is already in progress. The acceptance result must include those events
# and the technical verdict must mention the recorded streaming-end.
#
# Requires a running PhoneAudio process (the acceptance helper samples its PID).
# Does not start, stop, or change the real app instance.
[CmdletBinding()]
param(
    [string]$RunId = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $RunId) {
    $RunId = 'logwindow-reftest-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6)
}
$acceptRunDir = Join-Path $root ("runs\accept-" + $RunId)
if (Test-Path -LiteralPath $acceptRunDir) { throw "Run directory already exists: $acceptRunDir" }
$workDir = Join-Path $root (".dsh\runs\acceptance-" + $RunId)
if (Test-Path -LiteralPath $workDir) { throw "Work directory already exists: $workDir" }
$dataDir = Join-Path $workDir 'data'
$logDir = Join-Path $dataDir 'logs'
New-Item -ItemType Directory -Path $logDir -Force | Out-Null

$app = Get-Process -Name PhoneAudio, Linked -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $app) {
    throw 'PhoneAudio must be running: the acceptance helper requires a running app process.'
}

$session = 'logwindow-test-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$now = [DateTimeOffset]::Now
$fixture = @(
    [ordered]@{
        ts = $now.AddSeconds(-10).ToString('o'); seq = 1; session = $session
        level = 'info'; kind = 'app-start'; message = 'fixture app start'
        data = [ordered]@{ autoConnectOnLaunch = $false }
    },
    [ordered]@{
        ts = $now.AddSeconds(-8).ToString('o'); seq = 2; session = $session
        level = 'info'; kind = 'connection-opened'; message = 'fixture connection opened'
        data = [ordered]@{ status = 'Success' }
    },
    [ordered]@{
        ts = $now.AddSeconds(-5).ToString('o'); seq = 3; session = $session
        level = 'info'; kind = 'streaming-start'; message = 'fixture streaming start'
        data = [ordered]@{ capture = 'fixture' }
    }
)
$logPath = Join-Path $logDir ("linked-{0}.jsonl" -f (Get-Date -Format 'yyyyMMdd'))
$fixture | ForEach-Object { $_ | ConvertTo-Json -Compress -Depth 6 } |
    Set-Content -LiteralPath $logPath -Encoding utf8

$writerPath = Join-Path $workDir 'writer.ps1'
@'
param([string]$RunDir, [string]$LogPath, [string]$Session, [int]$DelayMs = 800)
$deadline = (Get-Date).AddSeconds(30)
while (-not (Test-Path -LiteralPath $RunDir)) {
    if ((Get-Date) -gt $deadline) { exit 3 }
    Start-Sleep -Milliseconds 25
}
Start-Sleep -Milliseconds $DelayMs
$events = @(
    [ordered]@{
        ts = (Get-Date).ToString('o'); seq = 9001; session = $Session
        level = 'info'; kind = 'capture-gap'; message = 'acceptance log-window regression capture-gap'
        data = [ordered]@{ gapMs = 321; bufferedMs = 30; capture = 'regression-fixture' }
    },
    [ordered]@{
        ts = (Get-Date).ToString('o'); seq = 9002; session = $Session
        level = 'info'; kind = 'streaming-end'; message = 'acceptance log-window regression streaming-end'
        data = [ordered]@{ capture = 'regression-fixture' }
    }
)
foreach ($event in $events) {
    Add-Content -LiteralPath $LogPath -Value ($event | ConvertTo-Json -Compress -Depth 6) -Encoding utf8
}
'@ | Set-Content -LiteralPath $writerPath -Encoding utf8

$pwsh = (Get-Command pwsh).Source
$writer = Start-Process -FilePath $pwsh -ArgumentList @(
    '-NoProfile', '-File', $writerPath, '-RunDir', $acceptRunDir,
    '-LogPath', $logPath, '-Session', $session, '-DelayMs', '800'
) -WindowStyle Hidden -PassThru

try {
    $acceptOut = & $pwsh -NoProfile -File (Join-Path $root 'scripts\acceptance-audio.ps1') `
        -Seconds 6 -RunId $RunId -DataDir $dataDir -NoPrompt -SampleIntervalSeconds 1 2>&1 | Out-String
    $acceptExit = $LASTEXITCODE
    if ($writer -and -not $writer.HasExited) {
        Wait-Process -Id $writer.Id -Timeout 10 -ErrorAction SilentlyContinue
    }

    $resultPath = Join-Path $acceptRunDir 'result.json'
    if (-not (Test-Path -LiteralPath $resultPath)) {
        $acceptOut | Out-Host
        throw "acceptance helper did not produce result.json (exit $acceptExit)."
    }
    $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
    $windowPath = Join-Path $acceptRunDir 'app-log-window.jsonl'
    $windowExists = Test-Path -LiteralPath $windowPath
    $windowEvents = @()
    if ($windowExists) {
        $windowText = Get-Content -LiteralPath $windowPath -Raw
        if ($windowText.Trim()) {
            $windowEvents = @(
                $windowText -split "`r?`n" |
                    Where-Object { $_.Trim() } |
                    ForEach-Object { $_ | ConvertFrom-Json }
            )
        }
    }
    $fixtureCapture = @($windowEvents | Where-Object {
            $_.kind -eq 'capture-gap' -and $_.data -and $_.data.gapMs -eq 321
        })
    $fixtureStreamingEnd = @($windowEvents | Where-Object { $_.kind -eq 'streaming-end' })

    $failures = New-Object System.Collections.Generic.List[string]
    if ($result.appLogWindow.captureGapEvents -ne 1) {
        $failures.Add("result.appLogWindow.captureGapEvents=$($result.appLogWindow.captureGapEvents), expected 1")
    }
    if ($result.appLogWindow.streamingEndEvents -ne 1) {
        $failures.Add("result.appLogWindow.streamingEndEvents=$($result.appLogWindow.streamingEndEvents), expected 1")
    }
    if (-not $windowExists) { $failures.Add('app-log-window.jsonl was not created') }
    if ($fixtureCapture.Count -ne 1) { $failures.Add("window fixture capture-gap events=$($fixtureCapture.Count), expected 1") }
    if ($fixtureStreamingEnd.Count -ne 1) { $failures.Add("window fixture streaming-end events=$($fixtureStreamingEnd.Count), expected 1") }
    $failText = @($result.technicalFailReasons) -join '; '
    if ($failText -notmatch 'streaming ended during recording') {
        $failures.Add("technicalFailReasons did not include 'streaming ended during recording'")
    }

    "acceptanceExit=$acceptExit"
    "acceptRunDir=$acceptRunDir"
    "captureGapEvents=$($result.appLogWindow.captureGapEvents) streamingEndEvents=$($result.appLogWindow.streamingEndEvents)"
    "windowExists=$windowExists windowEvents=$($windowEvents.Count) fixtureCapture=$($fixtureCapture.Count) fixtureStreamingEnd=$($fixtureStreamingEnd.Count)"
    "technicalVerdict=$($result.technicalVerdict)"
    "technicalFailReasons=$failText"
    if ($failures.Count -gt 0) {
        $failures | ForEach-Object { "FAIL: $_" }
        'RESULT: FAIL'
        exit 1
    }
    'RESULT: PASS'
    exit 0
}
finally {
    if ($writer -and -not $writer.HasExited) {
        try { Stop-Process -Id $writer.Id -Force -ErrorAction SilentlyContinue } catch { }
    }
}
