<#
.SYNOPSIS
Generates geometry baselines for Next SEKAI dynamic-stage charts from the pinned upstream engine.

.DESCRIPTION
-Prepare fetches the upstream commit named in Tools/next-sekai-baseline/upstream.json into
.utmp/next-sekai/<commit>/engine, installs its locked Python environment with uv, compiles the play mode
into .utmp/next-sekai/<commit>/build (about three minutes), publishes it to Assets/Game/Resources/NextSekai (with
its memory layout in Tools/fixtures/next-sekai-stage/engine-layout.json.gz) and exports the upstream test levels
into .utmp/next-sekai/<commit>/levels. Run it once per upstream commit.

-VerifyFixtures checks that the levels in Tools/fixtures/next-sekai-stage have the content the pinned upstream
exports (compared decompressed: gzip bytes depend on the zlib build); -UpdateFixtures exports over them, leaving
the files of unchanged levels as they are. Both need -Prepare first.

Without -Prepare, runs one level through the compiled play mode and writes a baseline JSON (gzip when -Out
ends in .gz). -Times and -Every pick the sampled moments; the other switches map to baseline.py options.

.EXAMPLE
pwsh -NoProfile -File Tools/next-sekai-baseline.ps1 -Prepare

.EXAMPLE
pwsh -NoProfile -File Tools/next-sekai-baseline.ps1 -VerifyFixtures

.EXAMPLE
pwsh -NoProfile -File Tools/next-sekai-baseline.ps1 -Level Tools/fixtures/next-sekai-stage/arc-test/level-data.json.gz -Out Tools/fixtures/next-sekai-stage/arc-test/baseline.json.gz -Every 0.5
#>
param(
    [switch]$Prepare,
    [switch]$VerifyFixtures,
    [switch]$UpdateFixtures,
    [string]$Level,
    [string]$Out,
    [string]$Times,
    [double]$Every,
    [double]$Until,
    [double]$Fps = 60,
    [double]$Aspect = 16 / 9,
    [string[]]$Option = @(),
    [string]$Touches,
    [switch]$NoDraws
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$tool = Join-Path $PSScriptRoot 'next-sekai-baseline'
$upstream = Get-Content -LiteralPath (Join-Path $tool 'upstream.json') -Raw | ConvertFrom-Json
$cache = Join-Path $root ".utmp/next-sekai/$($upstream.commit)"
$engine = Join-Path $cache 'engine'
$build = Join-Path $cache 'build'
$python = Join-Path $engine '.venv/Scripts/python.exe'

function Format-Number([double]$value) { $value.ToString('R', [Globalization.CultureInfo]::InvariantCulture) }

function Invoke-Checked([string]$file, [string[]]$arguments) {
    & $file @arguments
    if ($LASTEXITCODE -ne 0) { throw "$file exited with $LASTEXITCODE" }
}

if ($Prepare) {
    if (!(Get-Command uv -ErrorAction SilentlyContinue)) { throw 'uv is required: https://docs.astral.sh/uv/' }
    if (!(Test-Path -LiteralPath (Join-Path $engine '.git'))) {
        New-Item -ItemType Directory -Force $engine | Out-Null
        Invoke-Checked git @('-C', $engine, 'init', '-q')
        Invoke-Checked git @('-C', $engine, 'remote', 'add', 'origin', $upstream.repository)
    }
    Invoke-Checked git @('-C', $engine, 'fetch', '-q', '--depth', '1', 'origin', $upstream.commit)
    Invoke-Checked git @('-C', $engine, 'checkout', '-q', '--detach', $upstream.commit)
    Push-Location $engine
    try { Invoke-Checked uv @('sync', '--frozen', '--no-dev') } finally { Pop-Location }
    $installed = & $python -I -c "import importlib.metadata as m; print(m.version('sonolus-py'))"
    if ($installed -ne $upstream.sonolusPy) { throw "sonolus-py $installed is installed, upstream.json expects $($upstream.sonolusPy)" }
    Invoke-Checked $python @('-I', '-B', (Join-Path $tool 'compile_engine.py'), $engine, $build)
    Invoke-Checked $python @('-I', '-B', (Join-Path $tool 'export_levels.py'), $engine, (Join-Path $cache 'levels'))
    Invoke-Checked $python @('-I', '-B', (Join-Path $tool 'publish_engine.py'), $build,
        (Join-Path $root 'Assets/Game/Resources/NextSekai'), (Join-Path $root 'Tools/fixtures/next-sekai-stage/engine-layout.json.gz'))
    Write-Host "Prepared $cache"
    return
}

if ($VerifyFixtures -or $UpdateFixtures) {
    if (!(Test-Path -LiteralPath $python)) { throw 'Run with -Prepare first.' }
    $fixtures = Join-Path $root 'Tools/fixtures/next-sekai-stage'
    $arguments = @('-I', '-B', (Join-Path $tool 'export_levels.py'), $engine, $fixtures)
    if ($VerifyFixtures) { $arguments += '--check' }
    Invoke-Checked $python $arguments
    return
}

if (!$Level -or !$Out) { throw 'Give -Level and -Out, or -Prepare.' }
if (!(Test-Path -LiteralPath (Join-Path $build 'play.json'))) { throw 'Run with -Prepare first.' }
$arguments = @('-I', '-B', (Join-Path $tool 'baseline.py'), '--build', $build,
    '--level', (Resolve-Path -LiteralPath $Level).Path, '--out', [IO.Path]::GetFullPath($Out, (Get-Location).Path),
    '--fps', (Format-Number $Fps), '--aspect', (Format-Number $Aspect))
if ($Times) { $arguments += @('--times', $Times) }
if ($Every -gt 0) { $arguments += @('--every', (Format-Number $Every)) }
if ($Until -gt 0) { $arguments += @('--until', (Format-Number $Until)) }
foreach ($item in $Option) { $arguments += @('--option', $item) }
if ($Touches) { $arguments += @('--touches', (Resolve-Path -LiteralPath $Touches).Path) }
if ($NoDraws) { $arguments += '--no-draws' }
Invoke-Checked $python $arguments
