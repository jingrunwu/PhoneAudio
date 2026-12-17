#requires -Version 7.0
<#
.SYNOPSIS
Verification-only harness for the PhoneAudio desktop app (internal project name: Linked).

.DESCRIPTION
Drives the running PhoneAudio window through Windows UI Automation. It launches
the app with an isolated data directory, records which process it started, and
only ever tears down that recorded process. Single-instance note: PhoneAudio uses
a named mutex, and legacy Linked builds use the same mutex, so verification must
run while no PhoneAudio or Linked instance is open.

Actions:
  launch     start PhoneAudio with an empty data directory and record its PID
  doctor     read-only check that the recorded instance is alive and usable
  status     print the current values of the status controls
  snapshot   write all AutomationId-bearing controls to a JSON file
  screenshot capture the app window to a PNG file
  click      invoke the control with -Id
  toggle     toggle a checkbox-style control with -Id (TogglePattern)
  start      click the receiver button and wait for its "stop" label
  stop       click the receiver button and wait for its "start" label
  cleanup    stop only the recorded PID, remove scratch state and data

Exit codes: 0 success, 1 assertion/protocol failure, 2 cannot run.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('launch', 'doctor', 'status', 'snapshot', 'screenshot', 'click', 'toggle', 'start', 'stop', 'cleanup')]
    [string]$Action,

    [string]$Exe = (Join-Path $PSScriptRoot '..\src\Linked\bin\Release\net7.0-windows10.0.19041.0\PhoneAudio.exe'),
    [string]$DataDir,
    [string]$StateFile = (Join-Path $PSScriptRoot '..\.dsh\runs\linked-ui-state.json'),
    [string]$Out,
    [string]$Id = 'startButton',
    [int]$TimeoutSeconds = 30,
    [switch]$KeepData
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$Exe = [System.IO.Path]::GetFullPath($Exe)
$StateFile = [System.IO.Path]::GetFullPath($StateFile)

function Write-CannotRun([string]$message) {
    Write-Output "CANNOT RUN: $message"
    exit 2
}

function Read-State {
    if (-not (Test-Path -LiteralPath $StateFile)) { return $null }
    try {
        return Get-Content -LiteralPath $StateFile -Raw | ConvertFrom-Json
    }
    catch {
        return $null
    }
}

function Save-State([object]$state) {
    $parent = Split-Path -Parent $StateFile
    if ($parent -and -not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    $state | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $StateFile -Encoding utf8
}

function Get-OwnedProcess {
    $state = Read-State
    if ($null -eq $state) { return $null }
    $process = Get-Process -Id ([int]$state.pid) -ErrorAction SilentlyContinue
    if ($null -eq $process) { return $null }
    try {
        # Compare process creation ticks rather than an ISO string: ConvertFrom-Json
        # may materialize ISO date strings as DateTime values, which breaks a string
        # comparison and can lose sub-second precision.
        if ($null -eq $state.startTimeUtcTicks) { return $null }
        $expectedTicks = [long]$state.startTimeUtcTicks
        if ($process.StartTime.ToUniversalTime().Ticks -ne $expectedTicks) { return $null }
        if ($process.Path -and ($process.Path -ne [string]$state.exe)) { return $null }
    }
    catch {
        return $null
    }
    return $process
}

function Get-Root([System.Diagnostics.Process]$process) {
    $process.Refresh()
    if ($process.HasExited) { throw [System.InvalidOperationException]::new('process-exited') }
    if ($process.MainWindowHandle -eq [IntPtr]::Zero) { throw [System.InvalidOperationException]::new('no-window') }
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    if ($null -eq $root) { throw [System.InvalidOperationException]::new('no-ui-root') }
    return $root
}

function Find-ById($root, [string]$automationId) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $automationId)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Get-NameOrMissing($element) {
    if ($null -eq $element) { return '<missing>' }
    return $element.Current.Name
}

function Get-OwnedRoot {
    $process = Get-OwnedProcess
    if ($null -eq $process) {
        Write-CannotRun "no live instance is recorded in $StateFile (single-instance; do not attach to an unowned instance)"
    }
    try {
        $root = Get-Root $process
    }
    catch {
        Write-CannotRun "the recorded process has no usable main window ($($_.Exception.Message)); if it is hidden to the tray, stop this run with cleanup and relaunch"
    }
    return @{ Process = $process; Root = $root; State = (Read-State) }
}

function Wait-ForButtonName($root, [string]$expectedName, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    do {
        $button = Find-ById $root 'startButton'
        if ($null -ne $button -and $button.Current.Name -eq $expectedName) { return $true }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    return $false
}

try {
    switch ($Action) {
        'launch' {
            if (-not (Test-Path -LiteralPath $Exe)) {
                Write-CannotRun "executable not found: $Exe (build with: dotnet build 'src\Linked\Linked.csproj' -c Release --nologo)"
            }

            $existingState = Read-State
            if ($null -ne $existingState) {
                $existingProcess = Get-OwnedProcess
                if ($null -ne $existingProcess) {
                    Write-CannotRun "a verification instance is already recorded (PID $($existingProcess.Id)); run cleanup first"
                }
                Remove-Item -LiteralPath $StateFile -Force -ErrorAction SilentlyContinue
            }

            $running = @(Get-Process -Name PhoneAudio, Linked -ErrorAction SilentlyContinue)
            if ($running.Count -gt 0) {
                Write-CannotRun "PhoneAudio is already running (PID $($running[0].Id); process '$($running[0].ProcessName)'). PhoneAudio is single-instance (legacy Linked builds share its mutex); close the user's instance before verification."
            }

            $createdDataDir = $false
            if ([string]::IsNullOrWhiteSpace($DataDir)) {
                $leaf = 'linked-ui-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + ([Guid]::NewGuid().ToString('N').Substring(0, 6))
                $DataDir = Join-Path $repoRoot (Join-Path '.dsh\runs' (Join-Path $leaf 'data'))
            }
            else {
                $DataDir = [System.IO.Path]::GetFullPath($DataDir)
            }
            if (-not (Test-Path -LiteralPath $DataDir)) {
                New-Item -ItemType Directory -Path $DataDir -Force | Out-Null
                $createdDataDir = $true
            }

            $process = $null
            try {
                $process = Start-Process -FilePath $Exe -ArgumentList @('--data-dir', ('"' + $DataDir + '"')) -PassThru -WorkingDirectory $repoRoot
                $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
                do {
                    Start-Sleep -Milliseconds 250
                    $process.Refresh()
                } while (-not $process.HasExited -and $process.MainWindowHandle -eq [IntPtr]::Zero -and (Get-Date) -lt $deadline)

                if ($process.HasExited) {
                    throw [System.InvalidOperationException]::new("PhoneAudio exited during startup with code $($process.ExitCode)")
                }
                if ($process.MainWindowHandle -eq [IntPtr]::Zero) {
                    throw [System.InvalidOperationException]::new("the main window did not appear within $TimeoutSeconds seconds")
                }

                $root = Get-Root $process
                $startedAt = $process.StartTime.ToUniversalTime().ToString('o')
                $state = [ordered]@{
                    pid                 = $process.Id
                    startTimeUtc        = $startedAt
                    startTimeUtcTicks   = $process.StartTime.ToUniversalTime().Ticks
                    exe                 = $Exe
                    dataDir         = $DataDir
                    createdDataDir  = $createdDataDir
                    stateFile       = $StateFile
                    launchedAtUtc   = (Get-Date).ToUniversalTime().ToString('o')
                }
                Save-State $state

                $deadline = (Get-Date).AddSeconds(10)
                $startButton = $null
                do {
                    $startButton = Find-ById $root 'startButton'
                    if ($null -ne $startButton) { break }
                    Start-Sleep -Milliseconds 250
                } while ((Get-Date) -lt $deadline)
                if ($null -eq $startButton) {
                    throw [System.InvalidOperationException]::new('the window appeared but the startButton control was not ready')
                }

                Write-Output 'launch OK'
                Write-Output "pid=$($process.Id)"
                Write-Output "window='$($root.Current.Name)'"
                Write-Output "exe=$Exe"
                Write-Output "dataDir=$DataDir"
                Write-Output "createdDataDir=$createdDataDir"
                Write-Output "stateFile=$StateFile"
                exit 0
            }
            catch {
                if ($null -ne $process) {
                    try {
                        $process.Refresh()
                        if (-not $process.HasExited) {
                            Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
                        }
                    }
                    catch { }
                }
                Remove-Item -LiteralPath $StateFile -Force -ErrorAction SilentlyContinue
                if ($createdDataDir -and (Test-Path -LiteralPath $DataDir)) {
                    Remove-Item -LiteralPath $DataDir -Recurse -Force -ErrorAction SilentlyContinue
                }
                throw
            }
        }

        'doctor' {
            $owned = Get-OwnedRoot
            $state = $owned.State
            $exeInfo = Get-Item -LiteralPath ([string]$state.exe) -ErrorAction SilentlyContinue
            if ($null -eq $exeInfo) { throw [System.InvalidOperationException]::new('recorded executable no longer exists') }
            if ($owned.Root.Current.Name -notlike 'PhoneAudio*' -and $owned.Root.Current.Name -notlike 'Linked*') {
                throw [System.InvalidOperationException]::new("unexpected window title '$($owned.Root.Current.Name)'")
            }
            Write-Output 'doctor OK'
            Write-Output "pid=$($owned.Process.Id)"
            Write-Output "window='$($owned.Root.Current.Name)'"
            Write-Output "exe=$($state.exe)"
            Write-Output "fileVersion=$($exeInfo.VersionInfo.FileVersion)"
            Write-Output "productVersion=$($exeInfo.VersionInfo.ProductVersion)"
            Write-Output "dataDir=$($state.dataDir)"
            $started = [DateTime]::new([long]$state.startTimeUtcTicks, [DateTimeKind]::Utc).ToString('o')
            Write-Output "startedAtUtc=$started"
            exit 0
        }

        'status' {
            $owned = Get-OwnedRoot
            Write-Output "pid=$($owned.Process.Id)"
            Write-Output "window='$($owned.Root.Current.Name)'"
            foreach ($name in 'deviceCombo', 'startButton', 'statusValue0', 'statusValue1', 'statusValue2', 'statusValue3', 'statusValue5', 'outputValue', 'autoReconnectCheck', 'autoConnectCheck', 'startWithWindowsCheck', 'refreshButton', 'logsButton', 'hideButton') {
                $element = Find-ById $owned.Root $name
                Write-Output "$name=$(Get-NameOrMissing $element)"
                if ($name -eq 'startButton' -and $null -ne $element) {
                    Write-Output "startButtonEnabled=$($element.Current.IsEnabled)"
                }
                if ($null -ne $element) {
                    try {
                        $toggleState = $element.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
                        Write-Output "${name}Toggle=$toggleState"
                    }
                    catch { }
                }
            }
            exit 0
        }

        'snapshot' {
            if ([string]::IsNullOrWhiteSpace($Out)) { Write-CannotRun 'snapshot requires -Out <path.json>' }
            $owned = Get-OwnedRoot
            $controls = [System.Collections.Generic.List[object]]::new()
            $all = $owned.Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
            foreach ($element in $all) {
                try {
                    $automationId = $element.Current.AutomationId
                    if ([string]::IsNullOrWhiteSpace($automationId)) { continue }
                    $controls.Add([ordered]@{
                        automationId = $automationId
                        name         = $element.Current.Name
                        controlType  = $element.Current.ControlType.ProgrammaticName
                        enabled      = $element.Current.IsEnabled
                    })
                }
                catch { }
            }
            $document = [ordered]@{
                capturedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
                pid           = $owned.Process.Id
                windowTitle   = $owned.Root.Current.Name
                controls      = $controls
            }
            $fullOut = [System.IO.Path]::GetFullPath($Out)
            $outDir = Split-Path -Parent $fullOut
            if ($outDir -and -not (Test-Path -LiteralPath $outDir)) {
                New-Item -ItemType Directory -Path $outDir -Force | Out-Null
            }
            $document | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $fullOut -Encoding utf8
            Write-Output "snapshot=$fullOut"
            Write-Output "controls=$($controls.Count)"
            exit 0
        }

        'screenshot' {
            if ([string]::IsNullOrWhiteSpace($Out)) { Write-CannotRun 'screenshot requires -Out <path.png>' }
            $owned = Get-OwnedRoot
            $owned.Process.Refresh()
            $handle = $owned.Process.MainWindowHandle
            Add-Type -AssemblyName System.Drawing
            Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class LinkedUiNative {
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
}
'@
            $rect = New-Object LinkedUiNative+RECT
            if (-not [LinkedUiNative]::GetWindowRect($handle, [ref]$rect)) {
                throw [System.InvalidOperationException]::new('GetWindowRect failed')
            }
            $width = $rect.Right - $rect.Left
            $height = $rect.Bottom - $rect.Top
            if ($width -le 0 -or $height -le 0) {
                throw [System.InvalidOperationException]::new("invalid window rectangle $width x $height")
            }
            $fullOut = [System.IO.Path]::GetFullPath($Out)
            $outDir = Split-Path -Parent $fullOut
            if ($outDir -and -not (Test-Path -LiteralPath $outDir)) {
                New-Item -ItemType Directory -Path $outDir -Force | Out-Null
            }
            $bitmap = New-Object System.Drawing.Bitmap($width, $height)
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.CopyFromScreen($rect.Left, $rect.Top, 0, 0, (New-Object System.Drawing.Size($width, $height)))
                $bitmap.Save($fullOut, [System.Drawing.Imaging.ImageFormat]::Png)
            }
            finally {
                $graphics.Dispose()
                $bitmap.Dispose()
            }
            Write-Output "screenshot=$fullOut"
            Write-Output "size=${width}x${height}"
            exit 0
        }

        'click' {
            $owned = Get-OwnedRoot
            $element = Find-ById $owned.Root $Id
            if ($null -eq $element) { throw [System.InvalidOperationException]::new("automation element not found: $Id") }
            if (-not $element.Current.IsEnabled) { throw [System.InvalidOperationException]::new("automation element is disabled: $Id") }
            $name = $element.Current.Name
            $invoke = $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
            $invoke.Invoke()
            Start-Sleep -Milliseconds 500
            Write-Output "clicked id=$Id name='$name'"
            exit 0
        }

        'toggle' {
            $owned = Get-OwnedRoot
            $element = Find-ById $owned.Root $Id
            if ($null -eq $element) { throw [System.InvalidOperationException]::new("automation element not found: $Id") }
            if (-not $element.Current.IsEnabled) { throw [System.InvalidOperationException]::new("automation element is disabled: $Id") }
            $name = $element.Current.Name
            $toggle = $element.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
            $stateBefore = $toggle.Current.ToggleState
            $toggle.Toggle()
            Start-Sleep -Milliseconds 500
            $stateAfter = $toggle.Current.ToggleState
            Write-Output "toggled id=$Id name='$name' state=$stateBefore->$stateAfter"
            exit 0
        }

        'start' {
            $owned = Get-OwnedRoot
            $root = $owned.Root
            $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
            $button = $null
            do {
                $button = Find-ById $root 'startButton'
                if ($null -ne $button -and $button.Current.IsEnabled) { break }
                Start-Sleep -Milliseconds 300
            } while ((Get-Date) -lt $deadline)
            if ($null -eq $button -or -not $button.Current.IsEnabled) {
                throw [System.InvalidOperationException]::new('startButton did not become enabled (no bonded iPhone A2DP Sink?)')
            }
            if ($button.Current.Name -eq '停止接收') {
                Write-Output 'startButton is already in the stop state; nothing clicked'
                exit 0
            }
            $nameBefore = $button.Current.Name
            $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            if (-not (Wait-ForButtonName $root '停止接收' 20)) {
                throw [System.InvalidOperationException]::new('startButton did not switch to 停止接收 after the click')
            }
            Write-Output "started name before='$nameBefore' after='停止接收'"
            exit 0
        }

        'stop' {
            $owned = Get-OwnedRoot
            $root = $owned.Root
            $button = Find-ById $root 'startButton'
            if ($null -eq $button) { throw [System.InvalidOperationException]::new('startButton not found') }
            if ($button.Current.Name -ne '停止接收') {
                Write-Output "startButton is not in the stop state (name='$($button.Current.Name)'); nothing clicked"
                exit 0
            }
            $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            if (-not (Wait-ForButtonName $root '启用并接收' 60)) {
                throw [System.InvalidOperationException]::new('startButton did not switch back to 启用并接收 within 60 seconds')
            }
            Write-Output "stopped name='启用并接收'"
            exit 0
        }

        'cleanup' {
            $state = Read-State
            if ($null -eq $state) {
                Write-Output 'cleanup OK: no verification state file; nothing owned to stop'
                exit 0
            }
            $process = Get-OwnedProcess
            if ($null -ne $process) {
                Stop-Process -Id $process.Id -Force -ErrorAction Stop
                $deadline = (Get-Date).AddSeconds(10)
                do {
                    Start-Sleep -Milliseconds 250
                    $process = Get-Process -Id ([int]$state.pid) -ErrorAction SilentlyContinue
                } while ($null -ne $process -and (Get-Date) -lt $deadline)
                if ($null -ne $process) {
                    throw [System.InvalidOperationException]::new("recorded PID $($state.pid) did not exit")
                }
                Write-Output "stopped pid=$($state.pid)"
            }
            else {
                Write-Output "owned process not running; no other PhoneAudio/Linked instance was touched"
            }
            if ($state.createdDataDir -and -not $KeepData) {
                $dataPath = [System.IO.Path]::GetFullPath([string]$state.dataDir)
                if (Test-Path -LiteralPath $dataPath) {
                    Remove-Item -LiteralPath $dataPath -Recurse -Force
                    Write-Output "removed dataDir=$dataPath"
                }
            }
            elseif ($state.createdDataDir) {
                Write-Output "kept dataDir=$($state.dataDir)"
            }
            else {
                Write-Output "left caller's dataDir in place: $($state.dataDir)"
            }
            Remove-Item -LiteralPath $StateFile -Force -ErrorAction SilentlyContinue
            Write-Output "removed stateFile=$StateFile"
            Write-Output 'cleanup OK'
            exit 0
        }
    }
}
catch {
    Write-Output "ERROR: $($_.Exception.Message)"
    exit 1
}
