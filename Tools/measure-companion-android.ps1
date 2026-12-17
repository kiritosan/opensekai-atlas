#Requires -Version 7.0
<#
Run with the game open. Enable test mode and the performance panel for frame windows.
Example: pwsh -File Tools/measure-companion-android.ps1 -Scenario switching -Duration 120
#>
[CmdletBinding()]
param(
    [ValidateSet('switching','idle','song','baseline')][string]$Scenario = 'song',
    [ValidateRange(5,1800)][int]$Duration = 120,
    [ValidateRange(3,60)][int]$Interval = 10,
    [string]$Device,
    [string]$Adb,
    [ValidatePattern('^[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z0-9_]+)+$')][string]$Package = 'io.github.opensekai',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../TestResults/companion-android'),
    [switch]$SelfTest
)

$ErrorActionPreference = 'Stop'

function ConvertFrom-CompanionSample([string]$Memory, [string]$Battery, [string]$Thermal, [double]$Elapsed) {
    $pss = if ($Memory -match '(?m)TOTAL PSS:\s*(\d+)') { [long]$Matches[1] }
           elseif ($Memory -match '(?m)^\s*TOTAL\s+(\d+)\s') { [long]$Matches[1] }
    $temp = if ($Battery -match '(?m)^\s*temperature:\s*(-?\d+)') { [int]$Matches[1] / 10.0 }
    $level = if ($Thermal -match '(?im)^\s*Thermal Status:\s*(\d+)') { [int]$Matches[1] }
    [pscustomobject]@{
        seconds = [math]::Round($Elapsed, 2)
        pssMiB = if ($null -ne $pss) { [math]::Round($pss / 1024, 2) }
        batteryC = $temp
        thermalStatus = $level
    }
}

function ConvertFrom-CompanionFrame([string]$Line) {
    if ($Line -notmatch '\[PerfHud\] fps=') { return }
    $fields = [ordered]@{}
    if ($Line -match '^\s*(\d+\.\d+)') { $fields.deviceEpoch = $Matches[1] }
    foreach ($item in [regex]::Matches($Line, '\b(fps|avgMs|p95|p99|worst)=([0-9]+(?:[.,][0-9]+)?)')) {
        $fields[$item.Groups[1].Value] = [double]::Parse($item.Groups[2].Value.Replace(',', '.'), [cultureinfo]::InvariantCulture)
    }
    if ($fields.Contains('fps')) { [pscustomobject]$fields }
}

if ($SelfTest) {
    $one = ConvertFrom-CompanionSample 'TOTAL PSS: 524288' ' temperature: 316' 'Thermal Status: 2' 12
    $two = ConvertFrom-CompanionSample ' TOTAL 8192 123' '' '' 20
    $frame = ConvertFrom-CompanionFrame '123.456 Unity: [PerfHud] fps=59,9 frames=60 avgMs=16.7 p95=18.12 p99=21.5 worst=27.4'
    if ($one.pssMiB -ne 512 -or $one.batteryC -ne 31.6 -or $one.thermalStatus -ne 2 -or
        $two.pssMiB -ne 8 -or $null -ne $two.batteryC -or $null -ne $two.thermalStatus -or
        $frame.fps -ne 59.9 -or $frame.p95 -ne 18.12 -or (ConvertFrom-CompanionFrame 'unrelated')) {
        throw 'Companion sampler parsing failed'
    }
    Write-Output 'Companion sampler parsing passed'
    return
}

Import-Module (Join-Path $PSScriptRoot 'lib/AndroidAdb.psm1') -Force
$null = Resolve-AdbPath -Adb $Adb
$target = @('-s', (Select-AdbDevice -Device $Device).Serial)
function Read-CompanionMetric([string[]]$Command) {
    $result = Invoke-Adb ($target + @('shell') + $Command) -TimeoutSeconds 6
    if ($result.Ok) { return $result.Output.Trim() }
    return ''
}
$game = Read-CompanionMetric @('pidof','-s',$Package)
if ($game -notmatch '^\d+$') { throw "Start $Package before sampling." }
$run = Join-Path $OutputDirectory ("{0}-{1}" -f (Get-Date -Format 'yyyyMMdd-HHmmss-fff'), $Scenario)
$null = New-Item -ItemType Directory -Path $run
$log = Start-AdbProcess ($target + @('logcat','--pid',$game,'-T','1','-v','epoch','Unity:I','*:S'))
$stream = $log.StandardOutput.ReadToEndAsync()
$errors = $log.StandardError.ReadToEndAsync()
$clock = [Diagnostics.Stopwatch]::StartNew()
try {
    do {
        $elapsed = $clock.Elapsed.TotalSeconds
        if ((Read-CompanionMetric @('pidof','-s',$Package)) -ne $game) { throw 'Game process changed or disconnected.' }
        $row = ConvertFrom-CompanionSample (Read-CompanionMetric @('dumpsys','meminfo',$game))  `
            (Read-CompanionMetric @('dumpsys','battery')) (Read-CompanionMetric @('dumpsys','thermalservice')) $elapsed
        $row | Export-Csv (Join-Path $run 'device.csv') -Append -NoTypeInformation
        if ($elapsed -ge $Duration) { break }
        $delay = [math]::Min($Duration, $elapsed + $Interval) - $clock.Elapsed.TotalSeconds
        if ($delay -gt 0) { Start-Sleep -Milliseconds ([int]($delay * 1000)) }
    } while ($true)
}
finally {
    if (!$log.HasExited) { $log.Kill() }
    $log.WaitForExit()
    $log.Dispose()
    $frames = @($stream.GetAwaiter().GetResult() -split '\r?\n' | ForEach-Object { ConvertFrom-CompanionFrame $_ })
    if ($frames.Count) {
        $frames | Export-Csv (Join-Path $run 'frames.csv') -NoTypeInformation
        $frames | Measure-Object fps,p95,worst -Average -Maximum -Minimum
    } else {
        Write-Warning "No frame windows. Check test mode and performance panel. $($errors.GetAwaiter().GetResult())"
    }
    Write-Output $run
}
