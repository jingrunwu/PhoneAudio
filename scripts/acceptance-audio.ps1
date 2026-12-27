<#
.SYNOPSIS
Collects objective acceptance evidence for the PhoneAudio iPhone -> PC audio path
(internal project/data-directory/log names remain Linked).

.DESCRIPTION
Records what the Windows default multimedia render endpoint is actually playing while the
already-running PhoneAudio app is streaming iPhone audio, analyzes the WAV, samples the app's
CPU/memory, and saves the app log window under runs\accept-<run-id>\.

This script does NOT start, restart, enable, or stop the PhoneAudio app. Be sure the app is connected
and the iPhone is playing (with the computer selected as the media output) before running it.

.EXAMPLE
pwsh -NoProfile -File scripts\acceptance-audio.ps1 -Seconds 60 -RunId quick-1
pwsh -NoProfile -File scripts\acceptance-audio.ps1 -Seconds 1800 -RunId long-1
#>
[CmdletBinding()]
param(
    [int]$Seconds = 60,
    [string]$RunId = '',
    [string]$DataDir = '',
    [int]$WaitForStreamingSeconds = 120,
    [int]$SampleIntervalSeconds = 5,
    [switch]$NoPrompt
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
if (-not $RunId) { $RunId = $stamp }
$runDir = Join-Path $root ("runs\accept-" + $RunId)
if (Test-Path -LiteralPath $runDir) { throw "Run directory already exists: $runDir" }

$appData = if ($DataDir) { $DataDir } else { Join-Path $env:LOCALAPPDATA 'Linked' }
$logDir = Join-Path $appData 'logs'
if (-not (Test-Path -LiteralPath $logDir)) { throw "Log directory not found: $logDir. Is the app running with this data directory?" }

function ConvertTo-IsoDto([string]$text) {
    return [DateTimeOffset]::Parse($text, [System.Globalization.CultureInfo]::InvariantCulture)
}

function Read-LogFiles([string]$pattern) {
    $files = @(Get-ChildItem -LiteralPath $logDir -Filter $pattern -File -ErrorAction SilentlyContinue | Sort-Object Name)
    foreach ($file in $files) {
        foreach ($line in [System.IO.File]::ReadLines($file.FullName)) {
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            try { $line | ConvertFrom-Json } catch { continue }
        }
    }
}

$app = Get-Process -Name PhoneAudio, Linked -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $app) { throw 'PhoneAudio is not running. Start it, connect the iPhone and click 启用并接收 first.' }
$appPid = $app.Id

$all = @(Read-LogFiles 'linked-*.jsonl')
if ($all.Count -eq 0) { throw "No linked-*.jsonl entries found in $logDir" }
$lastStart = $all | Where-Object { $_.kind -eq 'app-start' } | Select-Object -Last 1
if (-not $lastStart) { throw 'No app-start entry found in the app logs.' }
$session = [string]$lastStart.session
$sessionEntries = @($all | Where-Object { $_.session -eq $session })
$lastOpen = $sessionEntries | Where-Object { $_.kind -eq 'connection-opened' } | Select-Object -Last 1
$lastClosed = $sessionEntries | Where-Object { $_.kind -eq 'connection-closed' } | Select-Object -Last 1
$lastEngineStop = $sessionEntries | Where-Object { $_.kind -eq 'engine-stopped' } | Select-Object -Last 1
if (-not $lastOpen) {
    throw 'The receiver has not connected to the iPhone in this session. Enable the app and wait for 连接 (OpenAsync) = 已打开, then run again.'
}
$lastOpenTs = ConvertTo-IsoDto $lastOpen.ts
$closedAfterOpen = $lastClosed -and ((ConvertTo-IsoDto $lastClosed.ts) -ge $lastOpenTs)
$engineStoppedAfterOpen = $lastEngineStop -and ((ConvertTo-IsoDto $lastEngineStop.ts) -ge $lastOpenTs)
if ($closedAfterOpen -or $engineStoppedAfterOpen) {
    throw 'The receiver is not connected now. Reconnect the iPhone / click 启用并接收 and wait for 已打开, then run again.'
}

$lastStreamingEvent = $sessionEntries |
    Where-Object { $_.kind -in @('streaming-start', 'streaming-end') } |
    Where-Object { (ConvertTo-IsoDto $_.ts) -ge $lastOpenTs } |
    Select-Object -Last 1
$streamingNow = $lastStreamingEvent -and $lastStreamingEvent.kind -eq 'streaming-start'

if (-not $streamingNow) {
    Write-Host ''
    Write-Host '请确认：'
    Write-Host '  1. iPhone 已连接电脑蓝牙，并正在播放音乐/视频（不要暂停、不要切歌）。'
    Write-Host '  2. iPhone 控制中心 -> 音频输出 -> 已选中这台电脑（YELLOW）。'
    Write-Host '  3. 电脑当前媒体默认输出设备是你要用来听声音的耳机。'
    Write-Host ''
    if (-not $NoPrompt) {
        Read-Host "准备好后按 Enter；脚本会等待最多 $WaitForStreamingSeconds 秒让应用检测到音频流" | Out-Null
    }
    $waitStart = Get-Date
    while ($true) {
        Start-Sleep -Seconds 1
        $newEvents = @(Read-LogFiles 'linked-*.jsonl') |
            Where-Object { $_.session -eq $session -and $_.kind -eq 'streaming-start' -and ((ConvertTo-IsoDto $_.ts) -ge $waitStart) }
        if ($newEvents) { break }
        if (((Get-Date) - $waitStart).TotalSeconds -ge $WaitForStreamingSeconds) {
            throw "没有看到新的 streaming-start（等待 ${WaitForStreamingSeconds}s）。请确认 iPhone 正在播放且输出选中了电脑，或者应用的连接仍然为已打开。"
        }
    }
    Write-Host '已检测到音频流，开始录音。'
}

$python = Get-Command python -ErrorAction SilentlyContinue
if (-not $python) { throw 'Python not found in PATH. Install Python 3 and numpy, or run the WAV analysis manually.' }

New-Item -ItemType Directory -Path $runDir -Force | Out-Null
$toolDll = Join-Path $root 'tools\LoopRec\bin\Release\net7.0-windows10.0.19041.0\LoopRec.dll'
if (-not (Test-Path -LiteralPath $toolDll)) {
    Write-Host 'Building tracks acceptance tool...'
    & dotnet build (Join-Path $root 'tools\LoopRec\LoopRec.csproj') -c Release --nologo | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Could not build tools\LoopRec.' }
}

$stdout = Join-Path $runDir 'looprec.console.log'
$stderr = Join-Path $runDir 'looprec.stderr.log'
$dotnetArgs = '"{0}" {1} "{2}"' -f $toolDll, $Seconds.ToString([System.Globalization.CultureInfo]::InvariantCulture), $runDir
$rec = Start-Process -FilePath 'dotnet' -ArgumentList $dotnetArgs -WorkingDirectory $root `
    -RedirectStandardOutput $stdout -RedirectStandardError $stderr -WindowStyle Hidden -PassThru

$samples = New-Object System.Collections.Generic.List[object]
$started = Get-Date
$lastSample = $started
$lastCpu = (Get-Process -Id $appPid).TotalProcessorTime.TotalSeconds
$cores = [Environment]::ProcessorCount
$fail = $null
try {
    while (-not $rec.HasExited) {
        Start-Sleep -Milliseconds 500
        $now = Get-Date
        if (($now - $lastSample).TotalSeconds -ge $SampleIntervalSeconds) {
            $p = Get-Process -Id $appPid -ErrorAction SilentlyContinue
            if (-not $p) { $fail = 'PhoneAudio exited during recording.'; break }
            $cpu = $p.TotalProcessorTime.TotalSeconds
            $elapsed = ($now - $lastSample).TotalSeconds
            [void]$samples.Add([pscustomobject]@{
                ts = $now.ToString('O')
                elapsed_s = [math]::Round(($now - $started).TotalSeconds, 1)
                cpu_s = $cpu
                pct_one_core = [math]::Round((($cpu - $lastCpu) / $elapsed) * 100, 1)
                pct_all_cores = [math]::Round((($cpu - $lastCpu) / $elapsed) * 100 / $cores, 2)
                working_set_mb = [math]::Round($p.WorkingSet64 / 1MB, 1)
                private_mb = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
                threads = $p.Threads.Count
            })
            $lastSample = $now
            $lastCpu = $cpu
        }
        if (((Get-Date) - $started).TotalSeconds -gt ($Seconds + 60)) {
            $fail = 'LoopRec did not finish in time.'
            break
        }
    }
}
finally {
    if (-not $rec.HasExited) {
        try { Stop-Process -Id $rec.Id -Force -ErrorAction SilentlyContinue } catch { }
    }
}
if ($fail) { throw $fail }

$rec.Refresh()
$summaryPath = Join-Path $runDir 'looprec-summary.json'
if (-not (Test-Path -LiteralPath $summaryPath)) {
    throw "LoopRec did not write its summary. See $stdout and $stderr."
}
$recSummary = Get-Content -LiteralPath $summaryPath -Raw | ConvertFrom-Json
if (-not $samples.Count) {
    $p = Get-Process -Id $appPid -ErrorAction SilentlyContinue
    if ($p) {
        [void]$samples.Add([pscustomobject]@{
            ts = (Get-Date).ToString('O'); elapsed_s = [math]::Round(($Seconds), 1)
            cpu_s = $p.TotalProcessorTime.TotalSeconds; pct_one_core = $null; pct_all_cores = $null
            working_set_mb = [math]::Round($p.WorkingSet64 / 1MB, 1); private_mb = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
            threads = $p.Threads.Count
        })
    }
}
$samples | Export-Csv -LiteralPath (Join-Path $runDir 'proc-sample.csv') -NoTypeInformation -Encoding utf8

$wavPath = Join-Path $runDir 'loopback-default.wav'
$analysisPath = Join-Path $runDir 'analysis.json'
$analysisErr = Join-Path $runDir 'analysis.stderr.txt'
$analysisText = & python (Join-Path $root 'tools\analyze_loopback.py') $wavPath 2> $analysisErr
$analysisExit = $LASTEXITCODE
$analysisText | Set-Content -LiteralPath $analysisPath -Encoding utf8
if ($analysisExit -ne 0) {
    throw "WAV analysis failed (exit $analysisExit). See $analysisErr"
}
$analysis = $analysisText | ConvertFrom-Json

$recStart = ConvertTo-IsoDto $recSummary.startedAt
$recEnd = ConvertTo-IsoDto $recSummary.endedAt
$winStart = $recStart.AddSeconds(-2)
$winEnd = $recEnd.AddSeconds(2)
# Re-read the logs now: $all was captured before recording, so using it here would
# omit every streaming-end/capture-gap/error event that occurred while recording.
$recorded = @(Read-LogFiles 'linked-*.jsonl')
$window = @($recorded | Where-Object {
        $_.session -eq $session -and
        (ConvertTo-IsoDto $_.ts) -ge $winStart -and
        (ConvertTo-IsoDto $_.ts) -le $winEnd
    })
# Always materialize the window file, including the empty case. A pipeline with no
# input never invokes Set-Content and used to leave the result's file link dangling.
$windowPath = Join-Path $runDir 'app-log-window.jsonl'
$windowLines = @($window | ForEach-Object { $_ | ConvertTo-Json -Compress -Depth 10 })
[System.IO.File]::WriteAllLines($windowPath, [string[]]$windowLines, [System.Text.UTF8Encoding]::new($false))

$errors = @($window | Where-Object { $_.level -eq 'error' })
$failedOpens = @($window | Where-Object { $_.kind -eq 'open-result' -and $_.data -and $_.data.status -and $_.data.status -ne 'Success' })
$streamingEnds = @($window | Where-Object { $_.kind -eq 'streaming-end' })
$closedEvents = @($window | Where-Object { $_.kind -eq 'connection-closed' -or $_.kind -eq 'engine-stopped' })
$captureGaps = @($window | Where-Object { $_.kind -eq 'capture-gap' })

$gaps = @($analysis.silentGaps100msAfter)
foreach ($gap in $gaps) {
    $gapWall = $recStart.AddSeconds([double]$gap.start)
    $near = $captureGaps | Where-Object {
        $ts = ConvertTo-IsoDto $_.ts
        $ts -ge $gapWall.AddSeconds(-1.5) -and $ts -le $recStart.AddSeconds([double]$gap.end).AddSeconds(1.5)
    }
    $nearCount = @($near).Count
    $gap | Add-Member -NotePropertyName nearCaptureGapLogCount -NotePropertyValue $nearCount -Force
}

function Get-Median([double[]]$values) {
    if (-not $values -or $values.Count -eq 0) { return $null }
    $sorted = $values | Sort-Object
    $mid = [int][math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2 -eq 1) { return $sorted[$mid] }
    return ($sorted[$mid - 1] + $sorted[$mid]) / 2.0
}

$cpuRows = @($samples | Where-Object { $_.pct_one_core -ne $null })
$cpuValues = @($cpuRows | ForEach-Object { [double]$_.pct_one_core })
$cpuMedian = Get-Median $cpuValues
$cpuMax = if ($cpuValues.Count) { ($cpuValues | Measure-Object -Maximum).Maximum } else { $null }
$wsValues = @($samples | ForEach-Object { [double]$_.working_set_mb })
$wsMedian = Get-Median $wsValues

$technicalPass = $true
$failReasons = @()
if ([math]::Abs([double]$analysis.durationSec - [double]$Seconds) -gt 3.0) { $technicalPass = $false; $failReasons += "recording duration $($analysis.durationSec)s does not match requested ${Seconds}s" }
if ([double]$analysis.peakDb -le -50.0) { $technicalPass = $false; $failReasons += "recording is silent (peak $($analysis.peakDb) dBFS)" }
if ($errors.Count -gt 0) { $technicalPass = $false; $failReasons += "$($errors.Count) error log entries" }
if ($failedOpens.Count -gt 0) { $technicalPass = $false; $failReasons += "$($failedOpens.Count) failed OpenAsync results" }
if ($closedEvents.Count -gt 0) { $technicalPass = $false; $failReasons += 'connection closed or engine stopped during recording' }
if ($streamingEnds.Count -gt 0) { $technicalPass = $false; $failReasons += 'streaming ended during recording (source paused or stopped)' }
if ($recSummary.loopError) { $technicalPass = $false; $failReasons += "LoopRec error: $($recSummary.loopError)" }

$result = [ordered]@{
    runId = $RunId
    capturedAt = (Get-Date).ToString('O')
    requestedSeconds = $Seconds
    app = [ordered]@{
        pid = $appPid
        session = $session
        dataDir = $appData
        logDir = $logDir
        exe = $app.Path
        version = $app.FileVersion
    }
    recording = [ordered]@{
        startedAt = $recSummary.startedAt; endedAt = $recSummary.endedAt; seconds = $recSummary.seconds
        endpointName = $recSummary.endpointName; endpointId = $recSummary.endpointId; mixFormat = $recSummary.mixFormat
        wavBytes = $recSummary.wavBytes; dataCallbacks = $recSummary.dataCallbacks; silentCallbacks = $recSummary.silentCallbacks
        peak = $recSummary.peak; loopError = $recSummary.loopError
    }
    audio = [ordered]@{
        durationSec = $analysis.durationSec; peakDb = $analysis.peakDb; rmsDb = $analysis.rmsDb
        clippedSamples = $analysis.clippedSamples; dc = $analysis.dc; channels = $analysis.channels; sampleRate = $analysis.sampleRate
        lrCorrelation = $analysis.lrCorrelation; silentGapCount100ms = $gaps.Count
        longestQuietRun50msSec = $analysis.longestQuietRun50msSec; audibleFrameCount50ms = $analysis.audibleFrameCount50ms
        silentGaps100msAfter = $gaps
        rmsDbPer2s = $analysis.rmsDbPer2s
    }
    appLogWindow = [ordered]@{
        errorEntries = $errors.Count; failedOpenResults = $failedOpens.Count
        streamingEndEvents = $streamingEnds.Count; connectionClosedOrStopped = $closedEvents.Count
        captureGapEvents = $captureGaps.Count
        captureGapDetails = @($captureGaps | ForEach-Object { $_.data })
        streamingActiveAtStart = $streamingNow
    }
    resources = [ordered]@{
        sampleCount = $samples.Count; cpuOneCorePctMedian = $cpuMedian; cpuOneCorePctMax = $cpuMax
        workingSetMbMedian = $wsMedian
    }
    technicalVerdict = if ($technicalPass) { 'PASS' } else { 'FAIL' }
    technicalFailReasons = $failReasons
    manualNotes = @(
        '脚本不能验证人耳是否听到声音，也不能区分内容本身的停顿与桥接掉音。',
        '请对照 record 的静音段与应用日志 capture-gap、以及当时的切歌/暂停操作，在验收记录中给出结论。'
    )
    files = [ordered]@{
        wav = $wavPath
        looprecSummary = $summaryPath
        analysis = $analysisPath
        appLogWindow = (Join-Path $runDir 'app-log-window.jsonl')
        procSample = (Join-Path $runDir 'proc-sample.csv')
        looprecConsole = $stdout
        looprecStderr = $stderr
    }
}

$resultPath = Join-Path $runDir 'result.json'
$result | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $resultPath -Encoding utf8

Write-Host ''
Write-Host "验收录音完成：$runDir"
Write-Host ("  录制：{0:N2}s  peak={1} dBFS  RMS={2} dBFS  clipped={3}  L/R corr={4}" -f $analysis.durationSec, $analysis.peakDb, $analysis.rmsDb, $analysis.clippedSamples, $analysis.lrCorrelation)
Write-Host ("  静音段(>100ms, <-70dBFS)：{0} 个；最长低于 -60dBFS 连续：{1}s" -f $gaps.Count, $analysis.longestQuietRun50msSec)
Write-Host ("  CPU：中位 {0}% 单核，峰值 {1}%；工作集中位 {2} MB（{3} 个样本）" -f $cpuMedian, $cpuMax, $wsMedian, $samples.Count)
Write-Host ("  应用日志（录音窗口）：error={0} failedOpen={1} streamingEnd={2} connectionClosed={3} captureGapLog={4}" -f $errors.Count, $failedOpens.Count, $streamingEnds.Count, $closedEvents.Count, $captureGaps.Count)
Write-Host ("  技术判定：{0}" -f $(if ($technicalPass) { 'PASS' } else { 'FAIL - ' + ($failReasons -join '; ') }))
Write-Host "  注意：听感/内容停顿需要人工确认；不要把本结果单独当作“无断音”证明。"
Write-Host "  结果文件：$resultPath"
