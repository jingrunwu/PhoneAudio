#requires -Version 7.0
<#
.SYNOPSIS
Narrow UI regression check for the accessibility names of status rows and the
start/stop button. It uses a temporary data directory, so it never touches the
user's settings. It refuses to run when another PhoneAudio (or legacy Linked)
instance exists, because the application is single-instance.

The check is split into:
  * initial status rows: their UI Automation Name must be the current value, not
    the caption (before the fix the captions replaced the values);
  * dynamic start/stop: the button's accessible Name must follow its visible
    label (before the fix it stayed "启用并接收" forever).

Exit codes: 0 = PASS, 1 = FAIL, 2 = cannot run (another instance or missing exe).
#>
[CmdletBinding()]
param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\src\Linked\bin\Release\net7.0-windows10.0.19041.0\PhoneAudio.exe'),
    [string]$DataDir,
    [int]$LaunchTimeoutSeconds = 30,
    [int]$DeviceWaitSeconds = 25,
    [int]$StopWaitSeconds = 60,
    [switch]$KeepData
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$failures = [System.Collections.Generic.List[string]]::new()
$proc = $null
$createdDataDir = $false

function Add-Failure([string]$message) {
    $script:failures.Add($message)
    Write-Output "FAIL: $message"
}

function Add-Note([string]$message) {
    Write-Output "NOTE: $message"
}

$Exe = [System.IO.Path]::GetFullPath($Exe)
Write-Output 'UI accessibility contract check'
Write-Output "Exe: $Exe"

if (-not (Test-Path -LiteralPath $Exe)) {
    Write-Output "FAIL: executable not found: $Exe"
    exit 2
}

$existing = @(Get-Process -Name PhoneAudio, Linked -ErrorAction SilentlyContinue)
if ($existing.Count -gt 0) {
    Write-Output "FAIL: PhoneAudio/Linked is already running (PID $($existing[0].Id), process '$($existing[0].ProcessName)'); stop it before this single-instance check."
    exit 2
}

if ([string]::IsNullOrWhiteSpace($DataDir)) {
    $DataDir = Join-Path ([System.IO.Path]::GetTempPath()) ('linked-ui-check-' + [Guid]::NewGuid().ToString('N'))
    $createdDataDir = $true
}
if (-not (Test-Path -LiteralPath $DataDir)) {
    New-Item -ItemType Directory -Path $DataDir -Force | Out-Null
    $createdDataDir = $true
}
$DataDir = (Resolve-Path -LiteralPath $DataDir).Path

try {
    $proc = Start-Process -FilePath $Exe -ArgumentList @('--data-dir', ('"' + $DataDir + '"')) -PassThru
    $deadline = (Get-Date).AddSeconds($LaunchTimeoutSeconds)
    do {
        Start-Sleep -Milliseconds 250
        $proc.Refresh()
    } while (-not $proc.HasExited -and $proc.MainWindowHandle -eq [IntPtr]::Zero -and (Get-Date) -lt $deadline)

    if ($proc.HasExited) {
        Add-Failure "PhoneAudio exited during startup with code $($proc.ExitCode)."
        throw 'startup-exit'
    }
    if ($proc.MainWindowHandle -eq [IntPtr]::Zero) {
        Add-Failure "Main window did not appear within $LaunchTimeoutSeconds seconds."
        throw 'no-window'
    }

    $root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
    if ($null -eq $root) {
        Add-Failure 'Could not obtain the UI Automation root.'
        throw 'no-root'
    }
    Write-Output "Launched PID=$($proc.Id) window='$($root.Current.Name)' data='$DataDir'"

    function Find-ById([string]$id) {
        $cond = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
        return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    }

    function Get-NameOrMissing($element) {
        if ($null -eq $element) { return '<missing>' }
        return $element.Current.Name
    }

    # Let the Shown handler and the first device scan run.
    Start-Sleep -Seconds 2

    $sink = Find-ById 'statusValue1'
    $conn = Find-ById 'statusValue2'
    $stream = Find-ById 'statusValue3'
    $capture = Find-ById 'statusValue5'
    $output = Find-ById 'outputValue'
    $start = Find-ById 'startButton'

    $checks = @(
        @{ Label = 'statusValue1 (StartAsync)'; Expected = '未启用'; Actual = (Get-NameOrMissing $sink) },
        @{ Label = 'statusValue2 (OpenAsync)'; Expected = '未打开'; Actual = (Get-NameOrMissing $conn) },
        @{ Label = 'statusValue3 (streaming)'; Expected = '无音频流'; Actual = (Get-NameOrMissing $stream) },
        @{ Label = 'statusValue5 (capture)'; Expected = '—'; Actual = (Get-NameOrMissing $capture) }
    )
    foreach ($check in $checks) {
        if ($check.Actual -ne $check.Expected) {
            Add-Failure "$($check.Label) accessibility Name is '$($check.Actual)', expected '$($check.Expected)'. " +
                         'The caption text must not replace the current value.'
        }
        else {
            Write-Output "PASS: $($check.Label) Name = '$($check.Actual)'"
        }
    }

    $outputName = Get-NameOrMissing $output
    if ([string]::IsNullOrWhiteSpace($outputName) -or $outputName -eq '实际输出端点') {
        Add-Failure "outputValue accessibility Name is '$outputName'; expected the current output text, not the caption."
    }
    else {
        Write-Output "PASS: outputValue Name = '$outputName'"
    }

    if ($null -eq $start) {
        Add-Failure 'startButton was not found.'
    }
    else {
        Write-Output "startButton Name='$($start.Current.Name)' Enabled=$($start.Current.IsEnabled)"
    }

    if ($failures.Count -eq 0) {
        $enabled = $false
        if ($null -ne $start) {
            $deadline = (Get-Date).AddSeconds($DeviceWaitSeconds)
            while ((Get-Date) -lt $deadline) {
                if ($start.Current.IsEnabled) { $enabled = $true; break }
                Start-Sleep -Milliseconds 300
            }
        }

        if (-not $enabled) {
            Add-Note 'SKIPPED dynamic start/stop name check: startButton is not enabled (no bonded iPhone A2DP Sink found).'
        }
        else {
            $invoke = $start.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
            $invoke.Invoke()
            $started = $false
            $deadline = (Get-Date).AddSeconds(20)
            while ((Get-Date) -lt $deadline) {
                Start-Sleep -Milliseconds 200
                if ($start.Current.Name -eq '停止接收') { $started = $true; break }
            }
            if ($started) {
                Write-Output "PASS: startButton Name became '停止接收' after click."
            }
            else {
                Add-Failure "startButton Name after click is '$($start.Current.Name)'; expected '停止接收'. " +
                            'The accessible Name must follow the visible button label.'
            }

            if ($started) {
                $invoke = $start.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
                $invoke.Invoke()
                $stopped = $false
                $deadline = (Get-Date).AddSeconds($StopWaitSeconds)
                while ((Get-Date) -lt $deadline) {
                    Start-Sleep -Milliseconds 250
                    if ($start.Current.Name -eq '启用并接收') { $stopped = $true; break }
                }
                if ($stopped) {
                    Write-Output "PASS: startButton Name returned to '启用并接收' after stop."
                }
                else {
                    Add-Failure "startButton Name after stop is '$($start.Current.Name)'; expected '启用并接收'."
                }
            }
        }
    }
    else {
        Add-Note 'Dynamic start/stop name check skipped because the initial accessibility checks failed.'
    }
}
catch {
    if ($_.Exception.Message -notin @('startup-exit', 'no-window', 'no-root')) {
        Add-Failure "Unhandled check error: $($_.Exception.Message)"
    }
}
finally {
    if ($null -ne $proc) {
        try {
            $proc.Refresh()
            if (-not $proc.HasExited) {
                Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
                Start-Sleep -Milliseconds 500
            }
        }
        catch { }
    }
    if ($createdDataDir -and -not $KeepData) {
        try { Remove-Item -LiteralPath $DataDir -Recurse -Force -ErrorAction SilentlyContinue } catch { }
    }
}

if ($failures.Count -gt 0) {
    Write-Output "RESULT: FAIL ($($failures.Count) check(s) failed)"
    exit 1
}
Write-Output 'RESULT: PASS'
exit 0
