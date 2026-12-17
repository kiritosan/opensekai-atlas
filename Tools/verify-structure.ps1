[CmdletBinding()]
param(
    [switch]$RequireNoEmptyDirectories,
    [switch]$CheckProjects,
    [switch]$CheckAssemblies,
    [switch]$UpdateGeneratedAssets,
    [switch]$UpdateLocalizationBaseline,
    # Pre-release gate: English and Japanese translations must be complete.
    [switch]$Release
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$issues = [System.Collections.Generic.List[string]]::new()
$anchors = @{}

# ---- generated assets -------------------------------------------------------------------------
# Unity and TextMeshPro rewrite a handful of tracked files while the game runs (font feature tables,
# glyph caches). Those files must stay in their cold state; Tools/generated-assets.txt lists them and
# is the only place that knows which files they are.
$generatedManifest = Join-Path $root 'Tools/generated-assets.txt'

function Read-GeneratedEntries([string]$Manifest) {
    $entries = [System.Collections.Generic.List[object]]::new()
    foreach ($line in Get-Content -LiteralPath $Manifest -Encoding UTF8) {
        if ($line -match '^\s*#' -or $line -notmatch '\S') { continue }
        if ($line -notmatch '^(?<hash>[0-9a-f]{64})\s+(?<size>\d+)\s+(?<path>.+?)\s*$') {
            $entries.Add([pscustomobject]@{ Bad = $line })
            continue
        }
        $entries.Add([pscustomobject]@{
            Hash = $Matches['hash']
            Size = [long]$Matches['size']
            Path = $Matches['path']
        })
    }
    return ,$entries
}

if ($UpdateGeneratedAssets) {
    if (!(Test-Path -LiteralPath $generatedManifest)) {
        Write-Host "Missing generated asset manifest: Tools/generated-assets.txt"
        exit 1
    }
    $written = [System.Collections.Generic.List[string]]::new()
    $changed = 0
    foreach ($line in Get-Content -LiteralPath $generatedManifest -Encoding UTF8) {
        if ($line -match '^\s*#' -or $line -notmatch '\S') { $written.Add($line); continue }
        if ($line -notmatch '^(?<hash>[0-9a-f]{64})\s+(?<size>\d+)\s+(?<path>.+?)\s*$') {
            Write-Host "Unreadable generated asset entry: $line"
            exit 1
        }
        $relative = $Matches['path']
        $target = Join-Path $root $relative
        if (!(Test-Path -LiteralPath $target -PathType Leaf)) {
            Write-Host "Generated asset listed but missing: $relative"
            exit 1
        }
        $entry = '{0}  {1}  {2}' -f (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant(), (Get-Item -LiteralPath $target).Length, $relative
        if ($entry -ne $line) { $changed++ }
        $written.Add($entry)
    }
    Set-Content -LiteralPath $generatedManifest -Value $written -Encoding UTF8
    Write-Host "Updated Tools/generated-assets.txt ($changed entries changed). Commit it with the assets."
    exit 0
}


function Get-HeadingAnchors([string]$Path) {
    if (!$anchors.ContainsKey($Path)) {
        $ids = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($line in Get-Content -LiteralPath $Path -Encoding UTF8) {
            if ($line -match '^ {0,3}#{1,6}\s+(.+?)\s*#*\s*$') {
                $heading = $Matches[1].ToLowerInvariant() -replace '[^\p{L}\p{M}\p{Nd}_\-\s]', '' -replace '\s', '-'
                $id = $heading
                $suffix = 0
                while (!$ids.Add($id)) {
                    $suffix++
                    $id = "$heading-$suffix"
                }
            }
        }
        $anchors[$Path] = $ids
    }
    return ,$anchors[$Path]
}

$markdown = @(Get-Item -LiteralPath (Join-Path $root README.md), (Join-Path $root README.en.md), (Join-Path $root README.ja.md))
$markdown += Get-ChildItem -LiteralPath (Join-Path $root docs), (Join-Path $root Tools/fixtures) -File -Recurse -Filter '*.md'
# Link targets inside the repository, by path relative to the root, with where they are linked from.
# A target that exists on this machine but is git-ignored is missing from every other checkout.
$linkedFiles = [System.Collections.Generic.Dictionary[string, System.Collections.Generic.List[string]]]::new([StringComparer]::Ordinal)
foreach ($file in $markdown) {
    $relative = $file.FullName.Substring($root.Length + 1)
    $lineNumber = 0
    $fence = $null
    foreach ($line in Get-Content -LiteralPath $file.FullName -Encoding UTF8) {
        $lineNumber++
        if ($line -match '^\s{0,3}(`{3,}|~{3,})') {
            $marker = $Matches[1]
            if (!$fence) { $fence = $marker }
            elseif ($marker[0] -eq $fence[0] -and $marker.Length -ge $fence.Length) { $fence = $null }
            continue
        }
        if ($fence) { continue }
        $text = $line -replace '`[^`]+`', ''
        $links = [regex]::Matches($text, '\]\((?<path><[^>]+>|[^\s)]+)(?:\s+"[^"]*")?\)|^\s{0,3}\[[^\]]+\]:\s*(?<path><[^>]+>|\S+)')
        foreach ($link in $links) {
            $destination = $link.Groups['path'].Value.Trim('<', '>')
            if ($destination -match '^(?:[a-z][a-z0-9+.-]*:|//)') { continue }
            $parts = $destination.Split('#', 2)
            $path = [uri]::UnescapeDataString($parts[0])
            if (!$path) { $target = $file.FullName }
            elseif ($path.StartsWith('/')) { $target = Join-Path $root $path.TrimStart('/') }
            else { $target = Join-Path $file.DirectoryName $path }
            $target = [IO.Path]::GetFullPath($target)
            if (!(Test-Path -LiteralPath $target)) {
                $issues.Add("${relative}:${lineNumber}: missing link target $destination")
                continue
            }
            if ($path -and $target.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
                $key = $target.Substring($root.Length + 1).Replace('\', '/')
                if (!$linkedFiles.ContainsKey($key)) { $linkedFiles[$key] = [System.Collections.Generic.List[string]]::new() }
                $linkedFiles[$key].Add("${relative}:${lineNumber}: git-ignored link target $destination")
            }
            if ($parts.Count -eq 2 -and $parts[1] -and $target.EndsWith('.md', [StringComparison]::OrdinalIgnoreCase)) {
                $id = [uri]::UnescapeDataString($parts[1])
                if ($id -notmatch '^L[1-9][0-9]*(?:-L[1-9][0-9]*)?$' -and !(Get-HeadingAnchors $target).Contains($id)) {
                    $issues.Add("${relative}:${lineNumber}: missing heading $destination")
                }
            }
        }
    }
}

# Tracked files are never reported by check-ignore, so the evidence files under TestResults/review-* pass.
# Paths go in as arguments, a batch at a time: piped to git on Windows each line would end in a carriage
# return. core.quotePath=false keeps non-ASCII paths unescaped, so they come back as they went in.
# Without git the check cannot run: CI (CI or GITHUB_ACTIONS set) fails, a local run warns. check-ignore exits 0
# when something is ignored and 1 when nothing is; anything else (128: not a repository, dubious ownership) is a
# failure of the check itself and is reported, not read as "nothing ignored".
if ($linkedFiles.Count -gt 0) {
    $inCi = [bool]$env:CI -or [bool]$env:GITHUB_ACTIONS
    if (!(Get-Command git -ErrorAction SilentlyContinue)) {
        $message = "git is not on PATH, so $($linkedFiles.Count) local link target(s) were not checked against .gitignore."
        if ($inCi) { $issues.Add($message) } else { Write-Warning $message }
    }
    else {
        $outputEncoding = [Console]::OutputEncoding
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        try {
            $keys = @($linkedFiles.Keys)
            for ($start = 0; $start -lt $keys.Count; $start += 100) {
                $batch = $keys[$start..([Math]::Min($start + 99, $keys.Count - 1))]
                $ignored = @(git -C $root -c core.quotePath=false check-ignore -- @batch 2>$null)
                $code = $LASTEXITCODE
                if ($code -ne 0 -and $code -ne 1) {
                    $issues.Add("git check-ignore failed (exit $code), so link targets were not checked against .gitignore; run 'git -C `"$root`" status' to see why.")
                    break
                }
                foreach ($key in $ignored) {
                    if ($linkedFiles.ContainsKey($key)) { foreach ($where in $linkedFiles[$key]) { $issues.Add($where) } }
                }
            }
        }
        finally {
            [Console]::OutputEncoding = $outputEncoding
        }
    }
}

$runtime = Join-Path $root Assets/Game/Runtime
$empty = @(Get-ChildItem -LiteralPath $runtime -Directory -Recurse | Where-Object {
    !(Get-ChildItem -LiteralPath $_.FullName -Force | Select-Object -First 1)
})
foreach ($directory in $empty) {
    $message = 'Empty runtime directory: ' + $directory.FullName.Substring($root.Length + 1)
    if ($RequireNoEmptyDirectories) { $issues.Add($message) } else { Write-Host $message }
}

if ($CheckProjects) {
    foreach ($project in Get-ChildItem -LiteralPath $root -File -Filter '*.csproj') {
        $xml = [xml](Get-Content -LiteralPath $project.FullName -Raw)
        foreach ($item in $xml.SelectNodes("//*[local-name()='Compile' and @Include]")) {
            $source = $item.GetAttribute('Include')
            if ($source -match '[*?\$%]') { continue }
            if (!(Test-Path -LiteralPath (Join-Path $root $source) -PathType Leaf)) {
                $issues.Add("$($project.Name): missing Compile source $source")
            }
        }
    }
}

if ($CheckAssemblies) {
    $definitions = @{}
    $namesByGuid = @{}
    $definitionRoots = @('Assets', 'Packages', 'Library/PackageCache') |
        ForEach-Object { Join-Path $root $_ } | Where-Object { Test-Path -LiteralPath $_ }
    foreach ($file in Get-ChildItem -LiteralPath $definitionRoots -Recurse -File -Filter '*.asmdef') {
        $definition = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
        $definitions[$definition.name] = $definition
        $metaPath = $file.FullName + '.meta'
        if (Test-Path -LiteralPath $metaPath) {
            $guid = Select-String -LiteralPath $metaPath -Pattern '^guid: ([a-f0-9]{32})$'
            if ($guid) { $namesByGuid[$guid.Matches[0].Groups[1].Value] = $definition.name }
        }
    }

    foreach ($name in @('OpenSekai.Core', 'OpenSekai.Game', 'OpenSekai.NextSekai', 'OpenSekai.App')) {
        if (!$definitions.ContainsKey($name)) { $issues.Add("Missing assembly definition: $name") }
    }

    $core = $definitions['OpenSekai.Core']
    if ($core -and (!$core.noEngineReferences -or !$core.overrideReferences)) {
        $issues.Add('OpenSekai.Core must opt out of implicit Unity engine and plugin references.')
    }
    foreach ($reference in $core.precompiledReferences) {
        if ($reference -match '^Unity') {
            $issues.Add("OpenSekai.Core references a Unity library: $reference")
        }
    }

    $coreTests = $definitions['OpenSekai.Tests.Core']
    if ($coreTests -and @($coreTests.references).Count -ne 1) {
        $issues.Add('OpenSekai.Tests.Core must reference exactly one project assembly.')
    }

    foreach ($definition in $definitions.Values) {
        $name = $definition.name
        if ($name -like 'OpenSekai.Tests.*' -and $definition.autoReferenced -ne $false) {
            $issues.Add("$name must set autoReferenced to false.")
        }

        if ($name -notin @('OpenSekai.Core', 'OpenSekai.Game', 'OpenSekai.NextSekai', 'OpenSekai.App', 'OpenSekai.Tests.Core')) {
            continue
        }
        foreach ($reference in $definition.references) {
            $target = $reference
            if ($reference -match '^GUID:(?<id>[a-f0-9]{32})$') {
                $target = $namesByGuid[$Matches['id']]
                if (!$target) {
                    $issues.Add("$name has an unresolved assembly reference: $reference")
                    continue
                }
            }

            $invalid = switch ($name) {
                'OpenSekai.Core' { $true }
                'OpenSekai.Game' { $target -in @('OpenSekai.NextSekai', 'OpenSekai.App', 'OpenSekai.Editor') -or $target -like 'OpenSekai.Tests.*' }
                # The dynamic-stage engine shell sits between Game and App (App -> NextSekai -> Game -> Core).
                'OpenSekai.NextSekai' { $target -in @('OpenSekai.App', 'OpenSekai.Editor') -or $target -like 'OpenSekai.Tests.*' }
                'OpenSekai.App' { $target -eq 'OpenSekai.Editor' -or $target -like 'OpenSekai.Tests.*' }
                'OpenSekai.Tests.Core' { $target -ne 'OpenSekai.Core' }
            }
            if ($invalid) { $issues.Add("$name has a forbidden assembly reference: $target") }
        }
    }
    Write-Host 'Checked OpenSekai assembly boundaries.'
}

if (!(Test-Path -LiteralPath $generatedManifest)) {
    $issues.Add('Missing generated asset manifest: Tools/generated-assets.txt')
} else {
    $generatedChecked = 0
    $generatedDrifted = 0
    foreach ($entry in (Read-GeneratedEntries $generatedManifest)) {
        if ($entry.Bad) {
            $issues.Add("Tools/generated-assets.txt: unreadable entry '$($entry.Bad)'")
            $generatedDrifted++
            continue
        }
        $generatedChecked++
        $target = Join-Path $root $entry.Path
        if (!(Test-Path -LiteralPath $target -PathType Leaf)) {
            $issues.Add("Generated asset is missing: $($entry.Path)")
            $generatedDrifted++
            continue
        }
        $size = (Get-Item -LiteralPath $target).Length
        if ($size -ne $entry.Size) {
            $issues.Add("Generated asset drifted: $($entry.Path) ($size bytes, expected $($entry.Size))")
            $generatedDrifted++
            continue
        }
        if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() -ne $entry.Hash) {
            $issues.Add("Generated asset drifted: $($entry.Path) (same size, different content)")
            $generatedDrifted++
        }
    }
    Write-Host "Checked $generatedChecked generated assets against Tools/generated-assets.txt."
    if ($generatedDrifted -gt 0) {
        $issues.Add('Unity/TextMeshPro rewrote these generated files while the game ran; their baked cache is not source.')
        $issues.Add('  accidental drift : powershell -NoProfile -ExecutionPolicy Bypass -File Tools/restore-generated-assets.ps1')
        $issues.Add('  intentional bake : powershell -NoProfile -ExecutionPolicy Bypass -File Tools/verify-structure.ps1 -UpdateGeneratedAssets')
    }
}

# ---- facade size and direct resource access ---------------------------------------------------
# P4-4: the two splits that this plan cares most about must not quietly grow back. Limits are
# non-empty lines, the same unit the plan uses everywhere (see the plan's 统计口径 note). They are
# ratchets: if a limit is genuinely too tight, raising it belongs in the same commit as the code that
# needs it, so the raise is visible in review.
$lineLimits = @(
    @{ Path = 'Assets/Game/Runtime/OpenSekai.Game/Screens/ScreenManager.cs'; Limit = 600 },
    @{ Path = 'Assets/Game/Runtime/OpenSekai/App/UI/LibraryScreen.cs'; Limit = 100 },
    @{ Path = 'Assets/Game/Runtime/OpenSekai.Game/Live/Notes/LongNote.cs'; Limit = 500 }
)
foreach ($entry in $lineLimits) {
    $target = Join-Path $root $entry.Path
    if (!(Test-Path -LiteralPath $target -PathType Leaf)) {
        $issues.Add("Line-limit target is missing: $($entry.Path)")
        continue
    }
    $nonEmpty = @(Get-Content -LiteralPath $target -Encoding UTF8 | Where-Object { $_.Trim() -ne '' }).Count
    if ($nonEmpty -gt $entry.Limit) {
        $issues.Add("$($entry.Path) has $nonEmpty non-empty lines (limit $($entry.Limit)); split it instead of growing the facade.")
    }
}

# Every file below reaches Resources directly for a reason; anything else must go through
# ResourceCatalog (fixed assets) so the path stays in one place. A key computed at runtime is
# the only reason to load directly, and the file then joins this list with that reason.
$resourcesAllowlist = @{
    'Assets/Game/Runtime/OpenSekai.Game/Assets/ResourceCatalog.cs' = 'the typed catalog'
    'Assets/Game/Runtime/OpenSekai.Game/Assets/AssetBundleUtility.cs' = 'bundle-then-Resources fallback'
    'Assets/Game/Runtime/OpenSekai.Game/Screens/ScreenLayerData.cs' = 'page prefab named by data'
    'Assets/Game/Runtime/OpenSekai.Game/Screens/DialogService.cs' = 'dialog prefab named by the caller'
    'Assets/Game/Runtime/OpenSekai.Game/Screens/ScreenBlurController.cs' = 'serialized blur prefab path'
    'Assets/Game/Runtime/OpenSekai.Game/Live/View/LiveViewFactory.cs' = 'view prefab chosen by config'
    'Assets/Game/Runtime/OpenSekai.Game/Live/View/LiveCompanionModel.cs' = 'installed companion prefab selected by the HUD pack model ID'
    'Assets/Game/Runtime/OpenSekai.Game/Live/View/LiveResultView.cs' = 'result prefab name'
    'Assets/Game/Runtime/OpenSekai.Game/Shared/Localization/LocalizationStartup.cs' = 'translation file named by language'
    'Assets/Game/Runtime/OpenSekai.Game/Rendering/CameraUtility.cs' = 'camera prefab by path'
    'Assets/Game/Runtime/OpenSekai/App/UI/UiSound.cs' = 'interface sound clip named by its cue'
}
$resourcesOffenders = [System.Collections.Generic.List[string]]::new()
$runtimeRoot = Join-Path $root 'Assets/Game'
foreach ($file in Get-ChildItem -LiteralPath $runtimeRoot -Recurse -File -Filter '*.cs') {
    $relative = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
    if ($resourcesAllowlist.ContainsKey($relative)) { continue }
    if (Select-String -LiteralPath $file.FullName -Pattern 'Resources\.Load(All|Async)?(<|\()' -Quiet) {
        $resourcesOffenders.Add($relative)
    }
}
if ($resourcesOffenders.Count -gt 0) {
    $issues.Add('Direct Resources.Load in a file that is not on the allowlist; use ResourceCatalog,')
    $issues.Add('or add the file to $resourcesAllowlist in Tools/verify-structure.ps1 with the reason it must stay dynamic:')
    $resourcesOffenders | ForEach-Object { $issues.Add("  $_") }
}
Write-Host ("Checked {0} facade line limits and {1} allowlisted direct Resources.Load files." -f $lineLimits.Count, $resourcesAllowlist.Count)

# ---- untranslated interface text --------------------------------------------------------------
# Interface text goes through OpenSekai.Shared.Localization.L (docs/plans/localization.md). Chinese
# string literals that do not are counted per file, and no file may hold more than
# Tools/l10n-baseline.txt allows: the counts only go down as pages are moved over. Log lines, and
# lines marked `// l10n-ignore`, are not counted. -UpdateLocalizationBaseline writes the current counts,
# and refuses when the total went up.
$l10nBaselinePath = Join-Path $root 'Tools/l10n-baseline.txt'
$l10nLiteral = [regex]'\$?@?"(?:[^"\\\r\n]|\\.)*"'
$l10nChinese = [regex]'[぀-ヿ㐀-䶿一-鿿]'
$l10nWrapped = [regex]'\bL\.(?:T|TC|N|Eyebrow|Keep|Mark)\(\s*(?:"(?:[^"\\]|\\.)*"\s*,\s*)?$'
$l10nSkipped = [regex]'^\s*(?://|\*|/\*)|l10n-ignore|\bDebug\.Log|\bLog(?:Warning|Error|Exception)\('
$l10nCounts = [ordered]@{}
$l10nRuntime = Join-Path $root 'Assets/Game/Runtime'
foreach ($file in Get-ChildItem -LiteralPath $l10nRuntime -Recurse -File -Filter '*.cs' | Sort-Object FullName) {
    $count = 0
    $previous = ''
    $chained = $false
    $ignoring = $false
    foreach ($line in [System.IO.File]::ReadAllLines($file.FullName)) {
        # `// l10n-ignore-begin: <why>` ... `// l10n-ignore-end` leaves out a block, such as a data table.
        if ($line -match '^\s*//\s*l10n-ignore-begin\b') { $ignoring = $true; continue }
        if ($line -match '^\s*//\s*l10n-ignore-end\b') { $ignoring = $false; continue }
        if ($ignoring) { continue }
        # Blank lines and comments keep the state, so a note may sit inside a call.
        if ($line -notmatch '\S' -or $line -match '^\s*//') { continue }
        # A call broken after its parenthesis, L.Mark(<newline>"..."), or a wrapped literal
        # followed on the next line: L.T("..." +<newline>"...").
        $carried = $chained -or $l10nWrapped.IsMatch($previous)
        $previous = $line
        $skipped = $l10nSkipped.IsMatch($line)
        $wrapped = $false
        $end = 0
        foreach ($match in $l10nLiteral.Matches($line)) {
            $before = $line.Substring(0, $match.Index)
            $between = $line.Substring($end, $match.Index - $end)
            $wrapped = $l10nWrapped.IsMatch($before) -or ($carried -and $before -notmatch '\S') -or
                ($wrapped -and $between -match '^\s*\+\s*$')
            $end = $match.Index + $match.Length
            if (!$wrapped -and !$skipped -and $l10nChinese.IsMatch($match.Value)) { $count++ }
        }
        # A wrapped literal ending its line with + or , carries on: L.N("…",<newline>"…", count).
        $chained = $wrapped -and $line.Substring($end) -match '^\s*[+,]\s*$'
    }
    if ($count -gt 0) {
        $l10nCounts[$file.FullName.Substring($root.Length + 1).Replace('\', '/')] = $count
    }
    if ($ignoring) {
        $issues.Add("$($file.FullName.Substring($root.Length + 1)): // l10n-ignore-begin has no // l10n-ignore-end.")
    }
}
$l10nTotal = 0
foreach ($value in $l10nCounts.Values) { $l10nTotal += $value }
$l10nBaseline = @{}
$l10nBaselineTotal = 0
if (Test-Path -LiteralPath $l10nBaselinePath) {
    foreach ($line in Get-Content -LiteralPath $l10nBaselinePath -Encoding UTF8) {
        if ($line -match '^\s*#' -or $line -notmatch '\S') { continue }
        if ($line -match '^(?<count>\d+)\s+(?<path>.+?)\s*$') {
            $l10nBaseline[$Matches['path']] = [int]$Matches['count']
            $l10nBaselineTotal += [int]$Matches['count']
        }
        else {
            $issues.Add("Tools/l10n-baseline.txt has a malformed line: $line")
        }
    }
}
if ($UpdateLocalizationBaseline) {
    if ($l10nTotal -gt $l10nBaselineTotal -and $l10nBaselineTotal -gt 0) {
        Write-Host "Untranslated Chinese literals went up from $l10nBaselineTotal to $l10nTotal; wrap the new text in L.T instead of raising the baseline."
        exit 1
    }
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add('# Chinese string literals in Assets/Game/Runtime not yet passed through L (docs/plans/localization.md).')
    $lines.Add('# Counts only go down. Regenerate: pwsh -File Tools/verify-structure.ps1 -UpdateLocalizationBaseline')
    foreach ($entry in $l10nCounts.GetEnumerator()) { $lines.Add(('{0} {1}' -f $entry.Value, $entry.Key)) }
    [System.IO.File]::WriteAllText($l10nBaselinePath, ($lines -join "`n") + "`n", [System.Text.UTF8Encoding]::new($false))
    Write-Host "Wrote Tools/l10n-baseline.txt: $l10nTotal literals in $($l10nCounts.Count) files."
    exit 0
}
$l10nGrown = [System.Collections.Generic.List[string]]::new()
foreach ($entry in $l10nCounts.GetEnumerator()) {
    $allowed = if ($l10nBaseline.ContainsKey($entry.Key)) { $l10nBaseline[$entry.Key] } else { 0 }
    if ($entry.Value -gt $allowed) { $l10nGrown.Add("  $($entry.Key): $($entry.Value) (baseline $allowed)") }
}
if ($l10nGrown.Count -gt 0) {
    $issues.Add('Chinese text that does not go through L.T / L.TC / L.N / L.Eyebrow (docs/plans/localization.md):')
    $l10nGrown | ForEach-Object { $issues.Add($_) }
    $issues.Add('  Wrap it, or mark a line that is not interface text with // l10n-ignore. After moving code between files,')
    $issues.Add('  regenerate with -UpdateLocalizationBaseline (it refuses when the total goes up).')
}
Write-Host "Counted $l10nTotal untranslated Chinese literals in $($l10nCounts.Count) runtime files (baseline $l10nBaselineTotal)."

# ---- translation template and translations ----------------------------------------------------
# Tools/l10n/messages.pot and the PO files must match the code (Tools/l10n-extract.ps1 -Check), the
# extractor must still give its expected output on Tools/fixtures/l10n-extract, and every translation
# must keep its source's placeholders, rich-text tags and leading and trailing white space. English and
# Japanese translations much wider than their source are reported as warnings. -Release also requires
# English and Japanese to be complete, with nothing missing or fuzzy, and warns about the other languages.
$l10nExtract = Join-Path $root 'Tools/l10n-extract.ps1'
$l10nOutput = & pwsh -NoProfile -File $l10nExtract -Check 2>&1
if ($LASTEXITCODE -ne 0) {
    $issues.Add('The translation template or PO files are out of date with the code:')
    $l10nOutput | ForEach-Object { $issues.Add("  $_") }
}
$l10nFixture = Join-Path $root 'Tools/fixtures/l10n-extract'
$l10nScratch = Join-Path ([System.IO.Path]::GetTempPath()) ('l10n-extract-' + [guid]::NewGuid())
try {
    [void][System.IO.Directory]::CreateDirectory($l10nScratch)
    Copy-Item -LiteralPath (Join-Path $l10nFixture 'po/en.po.txt') -Destination $l10nScratch
    $fixtureOutput = & pwsh -NoProfile -File $l10nExtract -Source (Join-Path $l10nFixture 'code') `
        -Template (Join-Path $l10nScratch 'messages.pot') -PoDirectory $l10nScratch 2>&1
    foreach ($pair in @(@('messages.pot', 'expected.pot'), @('en.po.txt', 'expected-en.po.txt'))) {
        $actualPath = Join-Path $l10nScratch $pair[0]
        $actual = if (Test-Path -LiteralPath $actualPath) { [System.IO.File]::ReadAllText($actualPath).Replace("`r`n", "`n") } else { '' }
        $expected = [System.IO.File]::ReadAllText((Join-Path $l10nFixture $pair[1])).Replace("`r`n", "`n")
        if ($actual -cne $expected) {
            $issues.Add("Tools/l10n-extract.ps1 no longer gives Tools/fixtures/l10n-extract/$($pair[1]) for the sample code.")
            $fixtureOutput | ForEach-Object { $issues.Add("  $_") }
        }
    }
}
finally {
    Remove-Item -LiteralPath $l10nScratch -Recurse -Force -ErrorAction SilentlyContinue
}

Import-Module (Join-Path $PSScriptRoot 'lib/Po.psm1') -Force
$l10nPoFiles = @(Get-ChildItem -LiteralPath (Join-Path $root 'Assets/Game/Resources/Localization') -File -Filter '*.po.txt' | Sort-Object Name)
$l10nWarnings = 0
foreach ($po in $l10nPoFiles) {
    $code = $po.Name.Substring(0, $po.Name.Length - '.po.txt'.Length)
    try {
        $catalog = Read-PoFile $po.FullName
    }
    catch {
        $issues.Add("Assets/Game/Resources/Localization/$($po.Name) does not parse: $($_.Exception.Message)")
        continue
    }
    $result = Test-PoTranslations -Entries @($catalog.Entries) -Name "$code.po" -CheckLength:($code -in 'en', 'ja')
    $result.Errors | ForEach-Object { $issues.Add($_) }
    $result.Warnings | ForEach-Object { Write-Host "warning: $_" }
    $l10nWarnings += $result.Warnings.Count
    if ($Release) {
        $open = @($catalog.Entries | Where-Object { !$_.Obsolete -and !(Test-PoTranslated $_) })
        if ($open.Count -and $code -in 'en', 'ja') { $issues.Add("$code.po has $($open.Count) untranslated or fuzzy messages; English and Japanese must be complete for a release.") }
        # The other languages show those messages in their fallback language, so they only warn.
        elseif ($open.Count) { Write-Host "warning: $code.po has $($open.Count) untranslated or fuzzy messages; they will show in the fallback language." }
    }
}
Write-Host "Checked $($l10nPoFiles.Count) translation files ($l10nWarnings length warnings)."

Write-Host "Checked $($markdown.Count) Markdown files and found $($empty.Count) empty runtime directories."
if ($issues.Count -gt 0) {
    $issues | ForEach-Object { Write-Host $_ }
    exit 1
}
# GitHub Actions ends a pwsh step with `exit $LASTEXITCODE`, and git check-ignore leaves 1 behind when
# nothing is ignored. Its real failures were turned into issues above, so nothing is masked here.
exit 0
