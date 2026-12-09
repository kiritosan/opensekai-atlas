#Requires -Version 7.0
<#
Shared adb helpers for the Android tools in Tools/: one adb binary and one device choice, over USB or
Wi-Fi. A phone on Wi-Fi is an ordinary adb device whose serial is ip:port (adb tcpip / adb connect) or an
mDNS service name (Android 11+ wireless debugging), so every `adb -s <serial>` call works unchanged.

    Import-Module (Join-Path $PSScriptRoot 'lib/AndroidAdb.psm1') -Force
    $null = Resolve-AdbPath -Adb $Adb
    $device = Select-AdbDevice -Device $Device
    Invoke-Adb @('-s', $device.Serial, 'shell', 'getprop', 'ro.product.model')

Module functions do not see the calling script's $ErrorActionPreference, so failures here throw.
See docs/operations/android-wireless-adb.md.
#>

$script:AdbPath = $null
$script:PathWarningShown = $false
$script:ServerRestartWarningShown = $false

function Resolve-AdbPath {
    <# Picks one adb binary for this run: -Adb, $env:ADB, the Unity editor's SDK, ANDROID_HOME, ANDROID_SDK_ROOT, PATH. #>
    [CmdletBinding()]
    param([string]$Adb)

    $explicit = if ($Adb) { $Adb } elseif ($env:ADB) { $env:ADB }
    if ($explicit) {
        if (-not (Test-Path -LiteralPath $explicit -PathType Leaf)) {
            $source = if ($Adb) { '-Adb' } else { '$env:ADB' }
            throw "adb not found at '$explicit' (from $source)."
        }
        $script:AdbPath = [IO.Path]::GetFullPath($explicit)
        return $script:AdbPath
    }

    $versionFile = Join-Path $PSScriptRoot '../../ProjectSettings/ProjectVersion.txt'
    $candidates = @(
        if ($env:ProgramFiles -and (Test-Path -LiteralPath $versionFile)) {
            $editorVersion = (Get-Content -LiteralPath $versionFile -TotalCount 1) -replace '^m_EditorVersion:\s*'
            Join-Path $env:ProgramFiles "Unity/Hub/Editor/$editorVersion/Editor/Data/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb.exe"
        }
        if ($env:ANDROID_HOME) { Join-Path $env:ANDROID_HOME 'platform-tools/adb.exe' }
        if ($env:ANDROID_SDK_ROOT) { Join-Path $env:ANDROID_SDK_ROOT 'platform-tools/adb.exe' }
    )
    $found = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    if (-not $found) {
        $found = Get-Command adb -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
    }
    if (-not $found) { throw 'adb not found. Install Android Build Support for the Unity editor, or pass -Adb / set $env:ADB.' }
    $script:AdbPath = [IO.Path]::GetFullPath($found)
    return $script:AdbPath
}

function Start-AdbProcess {
    <# Starts adb with redirected output; the caller reads the streams and disposes the process. #>
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][string[]]$Arguments)

    if (-not $script:AdbPath) { throw 'Call Resolve-AdbPath before running adb.' }
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new($script:AdbPath)
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.StandardErrorEncoding = [Text.Encoding]::UTF8
    $startInfo.StandardOutputEncoding = [Text.Encoding]::UTF8
    foreach ($argument in $Arguments) { $startInfo.ArgumentList.Add($argument) }
    [System.Diagnostics.Process]::Start($startInfo)
}

function Invoke-Adb {
    <# Runs adb to completion. A Wi-Fi link can hang a call, so every call has a timeout. #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string[]]$Arguments,
        [int]$TimeoutSeconds = 15
    )

    $process = Start-AdbProcess $Arguments
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $timedOut = -not $process.WaitForExit($TimeoutSeconds * 1000)
        if ($timedOut) { $process.Kill(); $process.WaitForExit() }
        $errorText = $stderr.GetAwaiter().GetResult().Trim()
        Write-AdbServerRestartWarning $errorText
        [pscustomobject]@{
            Ok = -not $timedOut -and $process.ExitCode -eq 0
            Output = $stdout.GetAwaiter().GetResult()
            ErrorText = if ($timedOut) { "ADB timed out after $TimeoutSeconds seconds." } else { $errorText }
        }
    }
    finally { $process.Dispose() }
}

function Get-AdbTransportKind {
    <# usb, tcp (adb tcpip / adb connect), mdns (wireless debugging) or emulator, from the serial alone. #>
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][string]$Serial)

    if ($Serial -match '\._adb(?:-tls-connect)?\._tcp\.?$') { return 'mdns' }
    if ($Serial -match '^emulator-\d+$') { return 'emulator' }
    if ($Serial -match '^(?:\[[0-9A-Fa-f:.]+\]|[^\s:\[\]]+):\d+$') { return 'tcp' }
    'usb'
}

function ConvertFrom-AdbDeviceList {
    <# Parses `adb devices -l`. Transport is usb, wifi or emulator. #>
    [CmdletBinding()]
    param([Parameter(Position = 0)][AllowEmptyString()][string]$Text)

    foreach ($line in ($Text -split '\r?\n')) {
        if ($line -match '^\s*$|^List of devices|^\*') { continue }
        if ($line -notmatch '^(?<serial>\S+)\s+(?<state>no permissions|\S+)(?:\s+(?<rest>.*))?$') { continue }
        $serial = $Matches.serial
        $state = $Matches.state
        $properties = @{}
        foreach ($token in ($Matches.rest -split '\s+')) {
            if ($token -match '^(?<key>[a-z_]+):(?<value>.+)$') { $properties[$Matches.key] = $Matches.value }
        }
        $kind = Get-AdbTransportKind $serial
        [pscustomobject]@{
            Serial = $serial
            State = $state
            Kind = $kind
            Transport = switch ($kind) { 'usb' { 'usb' } 'emulator' { 'emulator' } default { 'wifi' } }
            Model = $properties['model']
            Product = $properties['product']
            TransportId = $properties['transport_id']
            PhysicalSerial = $null
        }
    }
}

function ConvertFrom-AdbMdnsServiceList {
    <# Parses `adb mdns services`: one row per advertised pairing or connect service. #>
    [CmdletBinding()]
    param([Parameter(Position = 0)][AllowEmptyString()][string]$Text)

    foreach ($line in ($Text -split '\r?\n')) {
        if ($line -match '^(?<name>\S+)\s+(?<type>_adb[\w-]*\._tcp)\.?\s+(?<address>\S+:\d+)\s*$') {
            [pscustomobject]@{ Name = $Matches.name; Type = $Matches.type; Address = $Matches.address }
        }
    }
}

function Find-AndroidWifiAddress {
    <# Picks the IPv4 address of the Wi-Fi interface from `ip -o -f inet addr show`. Returns $null without one. #>
    [CmdletBinding()]
    param([Parameter(Position = 0)][AllowEmptyString()][string]$IpOutput)

    $wifi = foreach ($line in ($IpOutput -split '\r?\n')) {
        if ($line -match '^\d+:\s+(?<name>wlan\d+)\S*\s+inet\s+(?<address>\d{1,3}(?:\.\d{1,3}){3})/') {
            [pscustomobject]@{ Interface = $Matches.name; Address = $Matches.address }
        }
    }
    $wifi | Sort-Object { [int]($_.Interface -replace '^wlan') } | Select-Object -First 1 -ExpandProperty Address
}

function Get-AdbDevice {
    <# Lists every device adb knows about, in any state. #>
    [CmdletBinding()]
    param()

    $listing = Invoke-Adb @('devices', '-l')
    if (-not $listing.Ok) { throw "Could not list Android devices. $($listing.ErrorText)" }
    @(ConvertFrom-AdbDeviceList $listing.Output)
}

function Format-AdbDeviceProblem {
    <# Builds an error message that lists what adb sees, with a hint per state. #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Headline,
        [Parameter(Position = 1)][AllowEmptyCollection()][object[]]$Devices = @()
    )

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add($Headline)
    foreach ($entry in $Devices) {
        $hint = switch ($entry.State) {
            'unauthorized' { ' - accept the debugging prompt on the phone' }
            'offline' {
                if ($entry.Transport -eq 'wifi') { ' - the Wi-Fi link dropped; reconnect with Tools/connect-android-wifi.ps1 -Connect' }
                else { ' - replug the cable' }
            }
            default { '' }
        }
        $label = if ($entry.Model) { " $($entry.Model)" } else { '' }
        $lines.Add("  $($entry.Serial)  $($entry.State)  [$($entry.Transport)]$label$hint")
    }
    if (-not $Devices.Count) { $lines.Add('  (adb lists no devices)') }
    $lines.Add('Connect over USB with USB debugging on, or over Wi-Fi with Tools/connect-android-wifi.ps1 (docs/operations/android-wireless-adb.md).')
    $lines -join [Environment]::NewLine
}

function Select-AdbDeviceFromList {
    <#
    The selection rules behind Select-AdbDevice, without running adb.
    -Device, then $env:ANDROID_SERIAL, then the only ready device. A phone on USB and Wi-Fi at once is listed
    twice; entries that report the same ro.serialno count as one phone, and the Wi-Fi entry wins unless
    -Transport says otherwise, because a cable that is about to be pulled should not carry the run.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Devices,
        [string]$Device,
        [ValidateSet('Any', 'Usb', 'Wifi')]
        [string]$Transport = 'Any',
        [Parameter(Mandatory)][scriptblock]$GetPhysicalSerial
    )

    $ready = @($Devices | Where-Object State -eq 'device')
    $requested = if ($Device) { $Device } elseif ($env:ANDROID_SERIAL) { $env:ANDROID_SERIAL }
    if ($requested) {
        $match = $ready | Where-Object { $_.Serial -ceq $requested } | Select-Object -First 1
        if ($match) { return $match }
        $source = if ($Device) { '-Device' } else { '$env:ANDROID_SERIAL' }
        throw (Format-AdbDeviceProblem "Device '$requested' (from $source) is not ready." $Devices)
    }

    $candidates = @($ready | Where-Object { $Transport -eq 'Any' -or $_.Transport -eq $Transport })
    if ($candidates.Count -eq 0) {
        $what = if ($Transport -eq 'Any') { 'No authorized Android device.' } else { "No authorized Android device on $Transport." }
        throw (Format-AdbDeviceProblem $what $Devices)
    }
    if ($candidates.Count -eq 1) { return $candidates[0] }

    foreach ($candidate in $candidates) { $candidate.PhysicalSerial = [string](& $GetPhysicalSerial $candidate.Serial) }
    $phones = @($candidates | Group-Object PhysicalSerial)
    if ($phones.Count -gt 1 -or [string]::IsNullOrWhiteSpace($phones[0].Name)) {
        throw (Format-AdbDeviceProblem 'More than one Android device. Pick one with -Device or $env:ANDROID_SERIAL.' $Devices)
    }
    $candidates | Sort-Object { if ($_.Transport -eq 'wifi') { 0 } else { 1 } } | Select-Object -First 1
}

function Get-ConfiguredWifiTarget {
    <# Reads the default wireless adb target from $env:OPENSEKAI_ANDROID_TARGET or Tools/.android-wifi-target. #>
    [CmdletBinding()]
    param()

    if ($env:OPENSEKAI_ANDROID_TARGET) {
        return $env:OPENSEKAI_ANDROID_TARGET.Trim()
    }
    $localFile = Join-Path $PSScriptRoot '../.android-wifi-target'
    if (Test-Path -LiteralPath $localFile -PathType Leaf) {
        $line = Get-Content -LiteralPath $localFile -Encoding UTF8 |
            Where-Object { $_ -and $_ -notmatch '^\s*#' } |
            Select-Object -First 1
        if ($line) { return $line.Trim() }
    }
    $null
}

function Connect-ConfiguredWifiTarget {
    <# Attempts a quick reconnect to an ip:port target, clearing stale offline entries first. #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Target,
        [AllowEmptyCollection()][object[]]$Devices = @(),
        [int]$TimeoutSeconds = 6
    )

    $existing = $Devices | Where-Object { $_.Serial -ceq $Target } | Select-Object -First 1
    if ($existing -and $existing.State -eq 'offline') {
        $null = Invoke-Adb @('disconnect', $Target) -TimeoutSeconds $TimeoutSeconds
    }
    $connect = Invoke-Adb @('connect', $Target) -TimeoutSeconds $TimeoutSeconds
    $connect.Ok
}

function Select-AdbDevice {
    <# Chooses the device a tool runs against, auto-reconnecting to a configured Wi-Fi target when needed. #>
    [CmdletBinding()]
    param(
        [string]$Device,
        [ValidateSet('Any', 'Usb', 'Wifi')]
        [string]$Transport = 'Any'
    )

    $lookup = {
        param($Serial)
        $result = Invoke-Adb @('-s', $Serial, 'shell', 'getprop', 'ro.serialno')
        if ($result.Ok) { $result.Output.Trim() }
    }

    $devices = @(Get-AdbDevice)
    $ready = @($devices | Where-Object State -eq 'device')
    $requested = if ($Device) { $Device } elseif ($env:ANDROID_SERIAL) { $env:ANDROID_SERIAL } else { $null }

    $reconnectTarget = $null
    if ($requested) {
        $isReady = [bool]($ready | Where-Object { $_.Serial -ceq $requested })
        if (-not $isReady -and (Get-AdbTransportKind $requested) -eq 'tcp') {
            $reconnectTarget = $requested
        }
    }
    elseif ($Transport -ne 'Usb') {
        $hasCandidate = [bool]($ready | Where-Object { $Transport -eq 'Any' -or $_.Transport -eq $Transport })
        if (-not $hasCandidate) {
            $configured = Get-ConfiguredWifiTarget
            if ($configured -and (Get-AdbTransportKind $configured) -eq 'tcp') {
                $reconnectTarget = $configured
            }
        }
    }

    if ($reconnectTarget) {
        Write-Verbose "Auto-connecting to configured Wi-Fi target $reconnectTarget..."
        $null = Connect-ConfiguredWifiTarget -Target $reconnectTarget -Devices $devices
        $devices = @(Get-AdbDevice)
    }

    $selected = Select-AdbDeviceFromList -Devices $devices -Device $Device -Transport $Transport -GetPhysicalSerial $lookup
    if ($selected.Transport -eq 'wifi') { Write-AdbPathWarning }
    $selected
}

function Get-AdbProtocolVersion([string]$Path) {
    # `adb version` prints "Android Debug Bridge version 1.0.41" and does not touch the server.
    $text = & $Path version 2>$null | Select-Object -First 1
    if ("$text" -match 'version 1\.0\.(\d+)') { [int]$Matches[1] }
}

function Write-AdbPathWarning {
    <#
    All adb binaries share one server on port 5037. Binaries with the same protocol version (the 41 in
    1.0.41) share it fine; a client with another version kills the server and starts its own. USB devices
    come back on their own; Wi-Fi connections do not. Warns once when the adb on PATH has another version.
    #>
    [CmdletBinding()]
    param()

    if ($script:PathWarningShown -or -not $script:AdbPath) { return }
    $onPath = Get-Command adb -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
    if (-not $onPath -or [string]::Equals([IO.Path]::GetFullPath($onPath), $script:AdbPath, [StringComparison]::OrdinalIgnoreCase)) { return }
    $ours = Get-AdbProtocolVersion $script:AdbPath
    $theirs = Get-AdbProtocolVersion $onPath
    if ($null -eq $ours -or $null -eq $theirs -or $ours -eq $theirs) { return }
    $script:PathWarningShown = $true
    Write-Warning ("This tool runs adb 1.0.$ours ($script:AdbPath), but 'adb' on PATH is 1.0.$theirs ($onPath). " +
        'Running both restarts the adb server and drops Wi-Fi connections. Point $env:ADB at one of them, or put one platform-tools first on PATH.')
}

function Write-AdbServerRestartWarning {
    [CmdletBinding()]
    param([Parameter(Position = 0)][AllowEmptyString()][string]$ErrorText)

    if ($script:ServerRestartWarningShown -or $ErrorText -notmatch "doesn't match this client") { return }
    $script:ServerRestartWarningShown = $true
    Write-Warning ("An adb with another protocol version owned the adb server, so it was restarted with $script:AdbPath. " +
        'Wi-Fi connections made before this are gone. See docs/operations/android-wireless-adb.md.')
}

Export-ModuleMember -Function @(
    'Resolve-AdbPath'
    'Start-AdbProcess'
    'Invoke-Adb'
    'Get-AdbTransportKind'
    'ConvertFrom-AdbDeviceList'
    'ConvertFrom-AdbMdnsServiceList'
    'Find-AndroidWifiAddress'
    'Get-AdbDevice'
    'Format-AdbDeviceProblem'
    'Select-AdbDeviceFromList'
    'Select-AdbDevice'
    'Write-AdbPathWarning'
)
