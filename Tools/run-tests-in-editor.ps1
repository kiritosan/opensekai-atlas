#Requires -Version 7.0
# Compiles the open Unity Editor and runs EditMode and/or PlayMode tests in it through
# `unity command`, then prints a short report: the compile errors, or the totals plus
# each failed test with its message and the first project frames of its stack. The full
# JSON is kept in TestResults/editor-<mode>.json for when the report is not enough.
#
#   pwsh -NoProfile -File Tools/run-tests-in-editor.ps1 -Filter PressOwnershipTests
#   pwsh -NoProfile -File Tools/run-tests-in-editor.ps1 -Mode playmode
#   pwsh -NoProfile -File Tools/run-tests-in-editor.ps1 -Mode all -IncludeExplicit
#
# The editor must be open on this project; with it closed use Tools/run-editmode-tests.ps1.
# Tests are not run when the compile fails, because the editor would run them against the
# last assemblies that did compile. Both modes run asynchronously: PlayMode has to, and a
# synchronous EditMode run can outlive the CLI's own request timeout (EDITOR_TIMEOUT) while
# the editor keeps running it. Results are read from the status file Unity writes, and only
# a file written after this run started counts: `test status` keeps returning the previous
# run until the new one finishes. -Mode all runs EditMode first, since PlayMode leaves
# static state behind that fails unrelated EditMode tests.
#
# Exit code 0 means the compile succeeded and every selected test passed.
param(
    [ValidateSet('editor', 'playmode', 'all')]
    [string]$Mode = 'editor',
    [string]$Filter = '',
    [ValidateSet('testName', 'assembly', 'category')]
    [string]$FilterType = 'testName',
    [switch]$IncludeExplicit,
    [int]$TimeoutSec = 600,
    [int]$MaxFailures = 10
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$OutputEncoding = [System.Text.UTF8Encoding]::new($false)

$ProjectRoot = Split-Path -Parent $PSScriptRoot
$ResultsDir = Join-Path $ProjectRoot 'TestResults'
$GlobalArgs = @('--project-path', $ProjectRoot, '--no-pager', '--non-interactive')
$MaxLineLength = 300

# Report lines are collected here and printed once at the end, so that functions can
# return plain values without their output mixing into the pipeline.
$Report = [System.Collections.Generic.List[string]]::new()

function Add-Line {
    param([string]$Text)

    if ($Text.Length -gt $MaxLineLength) {
        $Text = $Text.Substring(0, $MaxLineLength) + '...'
    }
    $Report.Add($Text)
}

function Wait-EditorReady {
    $null = & unity status --until-ready --timeout 300 @GlobalArgs 2>$null
    if ($LASTEXITCODE -ne 0) {
        throw 'The Unity Editor did not become ready within 300 s.'
    }
}

# Runs `unity command <args> --result-only` and returns the parsed JSON and the raw text.
# A command without a result prints `null`, so Json can be $null on success.
# Errors come back on stdout as { success: false, errors: [{ code, message }] } with a
# non-zero exit code. The codes in $RetryCodes are transient (editor reloading, dropped
# socket, CLI request timeout), so those are retried once after the editor is ready again.
function Invoke-UnityCommand {
    param(
        [string[]]$Arguments,
        [string[]]$RetryCodes = @('PIPELINE_UNREACHABLE', 'COMMAND_FAILED', 'EDITOR_TIMEOUT')
    )

    $commandText = "unity command $($Arguments -join ' ')"
    for ($attempt = 1; ; $attempt++) {
        $raw = (& unity command @Arguments --result-only @GlobalArgs 2>$null | Out-String).Trim()
        $exitCode = $LASTEXITCODE
        try {
            $json = $raw | ConvertFrom-Json -Depth 32
        }
        catch {
            throw "$commandText exited with $exitCode and did not return JSON: $raw"
        }

        $isError = $null -ne $json -and $json.PSObject.Properties['success'] -and $json.success -eq $false
        if (-not $isError -and $exitCode -eq 0) {
            return [pscustomobject]@{ Json = $json; Raw = $raw }
        }

        $codes = @($json.errors | ForEach-Object { $_.code })
        if ($codes -contains 'EDITOR_NOT_RUNNING') {
            throw 'No Unity Editor is open on this project. Open it, or close it and use Tools/run-editmode-tests.ps1.'
        }
        $retryable = @($codes | Where-Object { $_ -in $RetryCodes }).Count -gt 0
        if ($attempt -ge 2 -or -not $retryable) {
            $details = @($json.errors | ForEach-Object { "$($_.code): $($_.message)" }) -join '; '
            if (-not $details) {
                $details = $raw
            }
            throw "$commandText exited with ${exitCode}: $details"
        }
        Wait-EditorReady
    }
}

# Returns $true when the project compiled; otherwise reports the errors and returns $false.
function Invoke-Compile {
    $null = Invoke-UnityCommand @('script', 'recompile')
    Wait-EditorReady

    $deadline = [DateTime]::UtcNow.AddSeconds(300)
    while ($true) {
        $state = (Invoke-UnityCommand @('script', 'recompile_status')).Json
        if ($state.status -notin @('triggered', 'compiling')) {
            break
        }
        if ([DateTime]::UtcNow -gt $deadline) {
            throw "The compile was still '$($state.status)' after 300 s."
        }
        Start-Sleep -Seconds 1
    }

    if ($state.failed -or $state.compilationFailed) {
        $errors = @($state.errors)
        Add-Line "compile: FAILED, $($errors.Count) error(s); tests not run"
        foreach ($compileError in ($errors | Select-Object -First 15)) {
            Add-Line "  $compileError"
        }
        if ($errors.Count -gt 15) {
            Add-Line "  ... $($errors.Count - 15) more"
        }
        return $false
    }

    Add-Line "compile: ok ($($state.status))"
    return $true
}

function Get-TestArguments {
    param([string]$TestMode)

    $arguments = @('test', 'run', '--mode', $TestMode, '--timeout', "$TimeoutSec")
    if ($Filter) {
        $arguments += @('--filter', $Filter, '--filter-type', $FilterType)
    }
    if ($IncludeExplicit) {
        $arguments += @('--include-explicit', 'true')
    }
    return $arguments
}

# Starting a second run while one is going is accepted without a word, so ask first. After a
# cancelled, errored or empty run `test status` itself fails with that run's error until the next one.
function Test-RunInProgress {
    try {
        $current = (Invoke-UnityCommand @('test', 'status') -RetryCodes @('PIPELINE_UNREACHABLE', 'EDITOR_TIMEOUT')).Json
    }
    catch {
        if ("$_" -match 'COMMAND_FAILED|INVALID_COMMAND_ARGS') {
            return $false
        }
        throw
    }
    return $current.status -eq 'running'
}

function Invoke-TestRun {
    param([string]$TestMode)

    $modeName = if ($TestMode -eq 'editor') { 'EditMode' } else { 'PlayMode' }
    $startedAt = [DateTime]::UtcNow
    # Only an unreachable editor proves the start request was never delivered; retrying on
    # a timeout or a dropped socket could start the same run twice.
    $arguments = (Get-TestArguments $TestMode) + @('--async-tests', 'true')
    # An accepted start has no result; a refused one throws here.
    $null = Invoke-UnityCommand $arguments -RetryCodes @('PIPELINE_UNREACHABLE')

    $statusPath = Join-Path $ProjectRoot 'Temp/pipeline_test_status.json'
    $deadline = $startedAt.AddSeconds($TimeoutSec + 120)
    $noTestsSince = $null

    while ([DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Seconds 1
        # Read the file instead of `test status`: the CLI drops out while entering play mode
        # reloads the domain, and the file's write time shows whether this run produced it.
        if (-not (Test-Path -LiteralPath $statusPath)) {
            continue
        }
        if ((Get-Item -LiteralPath $statusPath).LastWriteTimeUtc -lt $startedAt) {
            continue
        }
        # Unity rewrites the file in place, so it can be read empty or half written.
        try {
            $raw = Get-Content -LiteralPath $statusPath -Raw
            $status = if ($raw) { $raw | ConvertFrom-Json -Depth 32 } else { $null }
        }
        catch {
            continue
        }
        if (-not $status.status) {
            continue
        }
        if ($status.status -eq 'completed') {
            return [pscustomobject]@{ Data = $status; Raw = $raw }
        }
        # A filter that matches nothing can sit at no_tests instead of completing; reported as an
        # empty run once it holds, rather than after the whole timeout (X-H5).
        if ($status.status -eq 'no_tests') {
            if (-not $noTestsSince) { $noTestsSince = [DateTime]::UtcNow }
            if (([DateTime]::UtcNow - $noTestsSince).TotalSeconds -ge 20) {
                $empty = [pscustomobject]@{
                    status = 'no_tests'
                    summary = [pscustomobject]@{ total = 0; passed = 0; failed = 0; skipped = 0 }
                    results = @()
                }
                return [pscustomobject]@{ Data = $empty; Raw = $raw }
            }
            continue
        }
        $noTestsSince = $null
        if ($status.status -ne 'running') {
            throw "The $modeName run ended as '$($status.status)': $($status.message)"
        }
    }

    $null = & unity command test cancel @GlobalArgs 2>$null
    throw "The $modeName run did not finish within $($TimeoutSec + 120) s and was cancelled."
}

function Get-StackFrames {
    param([string]$StackTrace)

    if (-not $StackTrace) {
        return @()
    }
    $rootPattern = ([regex]::Escape($ProjectRoot.TrimEnd('\', '/')) -replace '\\\\', '[\\/]') + '[\\/]'
    $lines = @($StackTrace -split "`r?`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $projectLines = @($lines | Where-Object { $_ -match 'Assets[\\/]' })
    $chosen = if ($projectLines.Count -gt 0) { $projectLines | Select-Object -First 3 } else { $lines | Select-Object -First 2 }
    return @($chosen | ForEach-Object {
        $_ -replace '^at\s+', '' -replace '\s*\[0x[0-9a-fA-F]+\]', '' -replace $rootPattern, '' -replace ' in ', ' '
    })
}

# Reports one run and returns $true when it ran at least one test and none failed.
function Write-RunReport {
    param(
        [string]$Label,
        [object]$Run,
        [double]$Seconds
    )

    $null = New-Item -ItemType Directory -Force -Path $ResultsDir
    $resultsPath = Join-Path $ResultsDir "editor-$Label.json"
    Set-Content -LiteralPath $resultsPath -Value $Run.Raw -Encoding utf8NoBOM
    $relativeResults = [IO.Path]::GetRelativePath($ProjectRoot, $resultsPath)

    $summary = $Run.Data.summary
    if ($null -eq $summary) {
        throw "The $Label run returned no summary; see $relativeResults"
    }
    $filterNote = if ($Filter) { ", $FilterType=$Filter" } else { '' }
    Add-Line ('{0}: {1} total, {2} passed, {3} failed, {4} skipped ({5:0.0} s{6})' -f `
        $Label, $summary.total, $summary.passed, $summary.failed, $summary.skipped, $Seconds, $filterNote)

    if ([int]$summary.total -eq 0) {
        Add-Line '  no tests matched; check -Filter and -FilterType'
        return $false
    }

    $failures = @($Run.Data.results | Where-Object { $_.Status -notin @('Passed', 'Skipped', 'Inconclusive') })
    foreach ($failure in ($failures | Select-Object -First $MaxFailures)) {
        Add-Line "FAIL $($failure.FullName) [$($failure.Status)]"
        $messageLines = @("$($failure.Message)" -split "`r?`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ })
        foreach ($line in ($messageLines | Select-Object -First 4)) {
            Add-Line "  $line"
        }
        foreach ($frame in (Get-StackFrames $failure.StackTrace)) {
            Add-Line "  at $frame"
        }
    }
    if ($failures.Count -gt $MaxFailures) {
        Add-Line "... $($failures.Count - $MaxFailures) more failure(s) not shown"
    }
    if ($failures.Count -gt 0 -or [int]$summary.failed -gt 0) {
        Add-Line "full results: $relativeResults"
        return $false
    }
    return $true
}

function Invoke-Main {
    if (-not (Invoke-Compile)) {
        return 1
    }

    if (Test-RunInProgress) {
        Add-Line 'another test run is in progress in this editor; wait for it or run `unity command test cancel`'
        return 1
    }

    $passed = $true
    if ($Mode -in @('editor', 'all')) {
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $run = Invoke-TestRun 'editor'
        $passed = (Write-RunReport 'editmode' $run $clock.Elapsed.TotalSeconds) -and $passed
    }
    if ($Mode -in @('playmode', 'all')) {
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $run = Invoke-TestRun 'playmode'
        $passed = (Write-RunReport 'playmode' $run $clock.Elapsed.TotalSeconds) -and $passed
        Add-Line 'note: PlayMode left static state behind; recompile before the next EditMode run'
    }

    if (-not $passed) {
        return 1
    }
    Add-Line 'PASS'
    return 0
}

$exitCode = 1
Push-Location $ProjectRoot
try {
    $exitCode = Invoke-Main
}
catch {
    Add-Line "error: $($_.Exception.Message)"
}
finally {
    Pop-Location
}

$Report | ForEach-Object { Write-Output $_ }
exit $exitCode
