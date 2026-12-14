#Requires -Version 7.2
# The model side of the interface translation: takes the empty and fuzzy entries of the PO files, has them
# translated, reviewed by a model of another family, collects what needs a decision, and writes the result
# back. The workflow and the model assignment are described in docs/operations/l10n-translation-workflow.md;
# the assignment itself is Tools/l10n/workflow.json.
#
#   pwsh -File Tools/l10n-translate.ps1 status                          # what is left per language, and the runs
#   pwsh -File Tools/l10n-translate.ps1 prepare -Languages en,ja        # cut batches into Tools/l10n/runs/<run>
#   pwsh -File Tools/l10n-translate.ps1 prepare -Glossary -Languages en # fill empty cells of the glossary instead
#   pwsh -File Tools/l10n-translate.ps1 translate -Run <run>            # Codex translates; subagent batches only get prompts
#   pwsh -File Tools/l10n-translate.ps1 review -Run <run>               # Antigravity reviews; subagent batches only get prompts
#   pwsh -File Tools/l10n-translate.ps1 issues -Run <run>               # issues.md and decisions.json for the arbiter
#   pwsh -File Tools/l10n-translate.ps1 apply -Run <run>                # write the PO files (or the glossary)
#
# The models get everything they need in the prompt (Tools/l10n/brief.md, the glossary, the screen, the
# code around each call) and run in an empty folder outside the repository, so they have nothing to look up.
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('status', 'prepare', 'translate', 'review', 'issues', 'apply')]
    [string]$Step,
    [string]$Run,
    [string[]]$Languages,
    [switch]$Glossary,
    [string[]]$Only,
    [int]$BatchSize,
    [int]$Parallel,
    [switch]$Force,
    # For the tool's own test.
    [string]$PoDirectory,
    [string]$GlossaryPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0
$root = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'lib/Po.psm1') -Force

$l10nDir = Join-Path $PSScriptRoot 'l10n'
$runsDir = Join-Path $l10nDir 'runs'
$config = Get-Content -LiteralPath (Join-Path $l10nDir 'workflow.json') -Raw | ConvertFrom-Json -AsHashtable
if (!$PoDirectory) { $PoDirectory = Join-Path $root 'Assets/Game/Resources/Localization' }
if (!$GlossaryPath) { $GlossaryPath = Join-Path $root 'docs/reference/l10n-glossary.md' }
if (!$BatchSize) { $BatchSize = $config.batchSize }
if (!$Parallel) { $Parallel = $config.parallel }
# pwsh -File passes en,ja as one string
if ($Languages) { $Languages = @($Languages -split ',' | ForEach-Object Trim | Where-Object { $_ }) }
if ($Only) { $Only = @($Only -split ',' | ForEach-Object Trim | Where-Object { $_ }) }
foreach ($tier in $config.tiers.Keys) {
    if ($config.translator[$tier].model -eq $config.reviewer[$tier]) { Write-Warning "tier ${tier}: the translator also reviews its own work; see docs/operations/l10n-translation-workflow.md" }
}

# Models named like a Claude Code subagent model run as subagents that the main session starts; the script
# only writes their prompts and checks what they write.
$subagentModels = @{ 'fable' = 'Fable 5.2'; 'opus' = 'Opus 5.5'; 'sonnet' = 'Sonnet 5.5'; 'haiku' = 'Haiku 5.5' }

function Test-Subagent([string]$Model) { $subagentModels.ContainsKey($Model) }

$utf8 = [System.Text.UTF8Encoding]::new($false)
$languageNames = @{
    'en' = '英语（美国）'; 'ja' = '日语'; 'zh-Hant' = '繁体中文（台湾）'; 'ko' = '韩语'; 'es' = '西班牙语'
    'pt-BR' = '巴西葡萄牙语'; 'fr' = '法语'; 'de' = '德语'; 'it' = '意大利语'; 'ru' = '俄语'; 'id' = '印尼语'; 'vi' = '越南语'
}
$pluralForms = @{
    'one' = @('所有数量')
    'n != 1' = @('数量为 1', '其他数量（0、2、3…）')
    'n > 1' = @('数量为 0 或 1', '其他数量（2、3…）')
    'ru' = @('个位是 1 且不是 11（1、21、31…）', '个位是 2–4 且不是 12–14（2、3、4、22…）', '其他（0、5–20、25…、11–14）')
}

# --- helpers --------------------------------------------------------------------------------------------

function Write-Utf8([string]$Path, [string]$Text) {
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $Path))
    [IO.File]::WriteAllText($Path, $Text.Replace("`r`n", "`n"), $utf8)
}

function Write-Json([string]$Path, $Value) { Write-Utf8 $Path ((ConvertTo-Json -InputObject $Value -Depth 12) + "`n") }

function Read-Json([string]$Path) { Get-Content -LiteralPath $Path -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable }

function Get-AllLanguages { @($config.tiers['1']) + @($config.tiers['2']) }

function Get-Tier([string]$Language) {
    foreach ($tier in $config.tiers.Keys) { if ($config.tiers[$tier] -contains $Language) { return $tier } }
    throw "language $Language is in no tier of Tools/l10n/workflow.json"
}

function Get-ShortKey([string]$Text) {
    $hash = [Security.Cryptography.SHA1]::HashData($utf8.GetBytes($Text))
    -join ($hash[0..4] | ForEach-Object { $_.ToString('x2') })
}

function Get-DisplayWidth([string]$Text) {
    $width = 0
    foreach ($c in $Text.ToCharArray()) { $width += $(if ([int]$c -ge 0x2E80) { 2 } else { 1 }) }
    $width
}

function Get-PoPath([string]$Language) { Join-Path $PoDirectory "$Language.po.txt" }

function Get-PluralDescriptions([string]$Language, [string]$Header) {
    $count = Get-PoPluralCount $Header
    if ($count -eq 1) { return $pluralForms['one'] }
    if ($count -eq 3) { return $pluralForms['ru'] }
    if ($Header -match 'plural\s*=\s*\(?n\s*>\s*1') { return $pluralForms['n > 1'] }
    $pluralForms['n != 1']
}

function Get-Brief([string]$Language) {
    $text = (Get-Content -LiteralPath (Join-Path $l10nDir 'brief.md') -Raw -Encoding utf8).Replace("`r`n", "`n") -replace '(?s)<!--.*?-->\s*', ''
    $split = $text.IndexOf("`n## 各语言")
    $common = $text.Substring(0, $split).TrimEnd()
    $section = [regex]::Match($text.Substring($split), "(?ms)^### $([regex]::Escape($Language))\s*`$(.*?)(?=^### |\z)")
    if (!$section.Success) { throw "Tools/l10n/brief.md has no section ### $Language" }
    "$common`n`n## 目标语言的写法`n$($section.Groups[1].Value.TrimEnd())"
}

function Get-TableRows([string]$Section) {
    # Rows of the first Markdown table in the text, header and separator dropped, cells trimmed.
    $rows = [System.Collections.Generic.List[object]]::new()
    $seenHeader = $false
    foreach ($line in $Section.Split("`n")) {
        $line = $line.Trim()
        if (!$line.StartsWith('|')) { if ($seenHeader -and $rows.Count) { break } else { continue } }
        $cells = @($line.Trim('|').Split('|') | ForEach-Object { $_.Trim() })
        if (!$seenHeader) { $seenHeader = $true; $rows.Add(@{ Header = $true; Cells = $cells }); continue }
        if ($cells[0] -match '^-+$') { continue }
        $rows.Add(@{ Header = $false; Cells = $cells })
    }
    $rows
}

function Get-MarkdownSection([string]$Text, [string]$Heading) {
    $match = [regex]::Match($Text, "(?ms)^## $([regex]::Escape($Heading))\s*`$(.*?)(?=^## |\z)")
    if (!$match.Success) { throw "$GlossaryPath has no section ## $Heading" }
    $match.Groups[1].Value
}

function Read-Glossary {
    $text = (Get-Content -LiteralPath $GlossaryPath -Raw -Encoding utf8).Replace("`r`n", "`n")
    $unified = @(Get-TableRows (Get-MarkdownSection $text '统一写法') | Where-Object { !$_.Header } | ForEach-Object {
            $from = $_.Cells[0]
            $pattern = [regex]::Escape($from).Replace('\ ', '\s*')
            if ($from -match '^[A-Za-z]') { $pattern = "\b$pattern\b" }
            # 例外: longer source words that contain the spelling but mean something else (银河唱片).
            $except = if ($_.Cells.Count -gt 3) { @([regex]::Matches($_.Cells[3], '`([^`]+)`') | ForEach-Object { $_.Groups[1].Value }) } else { @() }
            @{ From = $from; To = $_.Cells[1]; Regex = [regex]::new($pattern, 'IgnoreCase'); Except = $except }
        })
    $keep = @([regex]::Matches((Get-MarkdownSection $text '不翻译'), '`([^`]+)`') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
    $fixedRows = @(Get-TableRows (Get-MarkdownSection $text '固定译法'))
    $columns = $fixedRows[0].Cells
    $fixed = @($fixedRows | Where-Object { !$_.Header } | ForEach-Object {
            $targets = @{}
            for ($i = 2; $i -lt $columns.Count; $i++) { $targets[$columns[$i]] = $(if ($i -lt $_.Cells.Count) { $_.Cells[$i] } else { '' }) }
            @{ Zh = $_.Cells[0]; Note = $_.Cells[1]; Targets = $targets }
        })
    @{ Unified = $unified; Keep = $keep; Fixed = $fixed; Columns = $columns; Text = $text }
}

function Test-UnifiedHit($Rule, [string]$Text) {
    foreach ($word in $Rule.Except) { $Text = $Text.Replace($word, '') }
    $Rule.Regex.IsMatch($Text)
}

# A Latin word stands on its own when no Latin letter or digit touches it: Korean particles and Japanese
# kana attach directly (Ranked로, PERFECTを), and .NET counts those as word characters too.
function Test-KeepToken([string]$Text, [string]$Token) {
    $pattern = [regex]::Escape($Token)
    if ($Token -match '^\w') { $pattern = "(?<![A-Za-z0-9_])$pattern" }
    if ($Token -match '\w$') { $pattern = "$pattern(?![A-Za-z0-9_])" }
    [regex]::IsMatch($Text, $pattern)
}

# The glossary lines that concern these source texts, as Markdown for the prompt.
function Format-GlossaryFor([string[]]$Sources, [string]$Language, $Gloss) {
    $all = $Sources -join "`n"
    $lines = [System.Collections.Generic.List[string]]::new()
    $unified = @($Gloss.Unified | Where-Object { Test-UnifiedHit $_ $all })
    if ($unified) {
        $lines.Add('统一写法（原文出现左边的写法时，译文必须写成右边，大小写也一样）：')
        $unified | ForEach-Object { $lines.Add("- $($_.From) → $($_.To)") }
    }
    $keep = @($Gloss.Keep | Where-Object { Test-KeepToken $all $_ })
    if ($keep) {
        $quoted = ($keep | ForEach-Object { '`' + $_ + '`' }) -join '、'
        $lines.Add('不翻译（原样照抄）：' + $quoted)
    }
    $fixed = @($Gloss.Fixed | Where-Object { $all.Contains($_.Zh) -and $_.Targets[$Language] })
    if ($fixed) {
        $lines.Add('固定译法（可以按语法变形，不能换词）：')
        $fixed | ForEach-Object { $lines.Add("- $($_.Zh) → $($_.Targets[$Language])（$($_.Note)）") }
    }
    if (!$lines.Count) { return '（本批没有命中术语表的词。）' }
    $lines -join "`n"
}

function Read-Screens {
    $text = Get-Content -LiteralPath (Join-Path $l10nDir 'screens.md') -Raw -Encoding utf8
    @(Get-TableRows $text | Where-Object { !$_.Header } | ForEach-Object { @{ Prefix = $_.Cells[0]; Screen = $_.Cells[1] } } |
        Sort-Object { $_.Prefix.Length } -Descending)
}

$sourceCache = @{}
function Get-Snippet([string]$Reference, [string]$Id) {
    $path = Join-Path $root $Reference
    if (!$sourceCache.ContainsKey($path)) {
        $sourceCache[$path] = if (Test-Path -LiteralPath $path) { [IO.File]::ReadAllText($path).Replace("`r`n", "`n") } else { $null }
    }
    $text = $sourceCache[$path]
    if ($null -eq $text) { return $null }
    $escaped = $Id.Replace('\', '\\').Replace('"', '\"').Replace("`n", '\n').Replace("`t", '\t')
    $at = $text.IndexOf('"' + $escaped + '"', [StringComparison]::Ordinal)
    if ($at -lt 0) {
        $first = ($escaped -split '\\n')[0]
        if ($first.Length -ge 2) { $at = $text.IndexOf($first, [StringComparison]::Ordinal) }
    }
    if ($at -lt 0) { return $null }
    $lines = $text.Split("`n")
    $line = ([regex]::Matches($text.Substring(0, $at), "`n")).Count
    $slice = @($lines[[Math]::Max(0, $line - 5)..[Math]::Min($lines.Count - 1, $line + 3)] | ForEach-Object {
            $l = $_.TrimEnd(); if ($l.Length -gt 220) { $l.Substring(0, 220) + ' …' } else { $l }
        })
    $indent = @($slice | Where-Object { $_.Trim() } | ForEach-Object { $_.Length - $_.TrimStart().Length } | Measure-Object -Minimum).Minimum
    if (!$indent) { $indent = 0 }
    ($slice | ForEach-Object { if ($_.Length -ge $indent) { $_.Substring($indent) } else { $_.TrimStart() } }) -join "`n"
}

function Get-Run {
    if (!$Run) {
        $latest = Get-ChildItem -LiteralPath $runsDir -Directory -ErrorAction SilentlyContinue | Sort-Object Name | Select-Object -Last 1
        if (!$latest) { throw 'no run yet; start with prepare' }
        $script:Run = $latest.Name
        Write-Host "Run $Run (the latest; pass -Run to pick another)"
    }
    $path = Join-Path $runsDir $Run
    if (!(Test-Path -LiteralPath (Join-Path $path 'run.json'))) { throw "no run $Run in $runsDir" }
    $info = Read-Json (Join-Path $path 'run.json')
    $info.Path = $path
    $info
}

function Get-Batches($Info) {
    @($Info.batches | Where-Object {
            (!$Languages -or $Languages -contains $_.language) -and (!$Only -or $Only -contains $_.name)
        })
}

# Japanese with the spaces taken out between Japanese and half-width numbers, Latin words and placeholders
# (Ranked譜面, {0}曲クリア), as Tools/l10n/brief.md asks. A number or placeholder that is the value after a
# label keeps its space (ライフ {0}, 作曲 {0}): it is followed by something other than Japanese.
function Format-JapaneseSpacing([string]$Text) {
    $j = '[぀-ヿ㐀-䶿一-鿿豈-﫿々]'
    $Text = [regex]::Replace($Text, "(?<=[A-Za-z0-9}%+.])[ ](?=$j)", '')
    $Text = [regex]::Replace($Text, "(?<=、)[ ](?=[A-Za-z0-9])", '')
    [regex]::Replace($Text, "($j)[ ](\{\d+[^}]*\}|[A-Za-z0-9][A-Za-z0-9.+\-%]*)(?=(.?))", {
            param($m)
            $value = $m.Groups[2].Value -match '^(\{\d+[^}]*\}|[0-9][0-9.]*)$'
            if ($value -and $m.Groups[3].Value -notmatch "^$j") { $m.Value } else { $m.Groups[1].Value + $m.Groups[2].Value }
        })
}

# Problems of one translation. Hard ones make it unusable as it is; soft ones go to the arbiter.
function Test-Translation($Item, [string[]]$Strings, [string]$Language, $Gloss) {
    $hard = [System.Collections.Generic.List[string]]::new()
    $soft = [System.Collections.Generic.List[string]]::new()
    $expected = if ($Item.Contains('forms')) { @($Item.forms).Count } else { 1 }
    if ($Strings.Count -ne $expected) { $hard.Add("应有 $expected 个形式，给了 $($Strings.Count) 个"); return @{ Hard = $hard; Soft = $soft } }
    if (@($Strings | Where-Object { [string]::IsNullOrWhiteSpace($_) }).Count) { $hard.Add('有空的译文'); return @{ Hard = $hard; Soft = $soft } }

    $plural = if ($Item.Contains('source_plural')) { $Item.source_plural } else { $null }
    $context = if ($Item.Contains('context')) { $Item.context } else { $null }
    $entry = New-PoEntry $context $Item.source $plural
    $entry.Strings = $Strings
    foreach ($err in (Test-PoTranslations -Entries @($entry) -Name 'x').Errors) { $hard.Add(($err -replace '(?s)^x: ".*?"( \(.*?\))?: ', '')) }
    # French translators reach for the narrow no-break space before : and inside « »; the fonts are not
    # checked for it and batches mixed it with plain spaces, so only the spaces the source has are allowed.
    $odd = [regex]::Matches(($Strings -join ''), '[    ​ ]') | ForEach-Object { 'U+{0:X4}' -f [int][char]$_.Value } | Sort-Object -Unique
    if ($odd -and !(@($Item.source, $plural) -join '').Contains([char]0x00A0)) { $hard.Add("译文里有特殊空格（$($odd -join '、')），只能用普通空格") }

    $source = (@($Item.source, $plural) | Where-Object { $_ }) -join "`n"
    foreach ($rule in $Gloss.Unified) {
        if ((Test-UnifiedHit $rule $source) -and @($Strings | Where-Object { !$_.Contains($rule.To) }).Count) { $hard.Add("原文的「$($rule.From)」必须写成 $($rule.To)") }
    }
    foreach ($token in $Gloss.Keep) {
        if ((Test-KeepToken $source $token) -and @($Strings | Where-Object { !(Test-KeepToken $_ $token) }).Count) { $hard.Add("不翻译的 $token 没有原样保留") }
    }
    if ($Language -eq 'ja') {
        foreach ($s in $Strings) {
            $joined = Format-JapaneseSpacing $s
            if ($joined -ne $s) { $soft.Add("日文和半角数字、英文、占位符之间不加空格（「标签 值」除外），应为：$joined") }
        }
    }
    $tier = Get-Tier $Language
    # Fixed renderings are checked only for tier 1: tier 2 inflects too much for a substring test, and its
    # reviewer has the glossary anyway. A term inside a longer term of the source (游玩 in 临时游玩) is skipped.
    # Only labels and buttons (up to 8 CJK characters): in a sentence a term is often better said otherwise
    # (请重试 as もう一度お試しください, 此设置 as this option), and the reviewer reads sentences anyway.
    $short = (Get-DisplayWidth $Item.source) -le 16
    foreach ($row in $(if ($tier -eq '1' -and $short) { $Gloss.Fixed } else { @() })) {
        $target = $row.Targets[$Language]
        if ($Gloss.Fixed | Where-Object { $_.Zh -ne $row.Zh -and $_.Zh.Contains($row.Zh) -and $source.Contains($_.Zh) }) { continue }
        if ($target -and $source.Contains($row.Zh) -and !@($Strings | Where-Object { $_.IndexOf($target, [StringComparison]::OrdinalIgnoreCase) -ge 0 }).Count) {
            $soft.Add("术语「$($row.Zh)」的固定译法是 $target，译文里没有（变形了的话可以保留）")
        }
    }
    # Length only where there is a stated limit: a `// L10N: 约 N 个汉字宽` note (one CJK character is two
    # columns), or the 24 characters of an English eyebrow. Everything else is left to the length warnings
    # of verify-structure.ps1 and to the screenshots; a ratio to the Chinese width flags most English sentences.
    if ($tier -eq '1') {
        $notes = if ($Item.Contains('notes')) { @($Item.notes) -join ' ' } else { '' }
        $limit = 0
        # The clause with the width must be about this text, not a neighbour (左列标题约 3 个汉字宽).
        $clause = @($notes -split '[，；;。]' | Where-Object { $_ -match '约\s*\d+\s*个汉字宽' -and $_ -notmatch '左列|右列|标题' }) | Select-Object -First 1
        if ($clause -and $clause -match '约\s*(\d+)\s*个汉字宽') { $limit = [int]$Matches[1] * 2 }
        elseif ($Item.Contains('context') -and $Item.context -eq 'eyebrow' -and $Language -eq 'en') { $limit = 24 }
        foreach ($s in $(if ($limit) { $Strings } else { @() })) {
            # A placeholder stands for a short number or name; count it as two columns.
            $width = (@(($s -replace '\{\d+[^}]*\}', 'nn').Split("`n") | ForEach-Object { Get-DisplayWidth $_ }) | Measure-Object -Maximum).Maximum
            if ($width -gt $limit) { $soft.Add("译文宽 $width 列，超过说明里的上限 $limit 列") }
        }
    }
    @{ Hard = $hard; Soft = $soft }
}

function Read-ModelJson([string]$Text) {
    $Text = $Text.Trim()
    $fence = [regex]::Match($Text, '(?s)```(?:json)?\s*(\{.*\})\s*```')
    if ($fence.Success) { $Text = $fence.Groups[1].Value }
    $start = $Text.IndexOf('{'); $end = $Text.LastIndexOf('}')
    if ($start -lt 0 -or $end -le $start) { throw 'no JSON object in the output' }
    $Text.Substring($start, $end - $start + 1) | ConvertFrom-Json -AsHashtable
}

# Checks a translator's output against the batch; returns @{ Ok; Problems; Result; ByKey; Bad }, Bad being
# the keys to translate again (all of them when the output cannot be read).
function Test-BatchResult($Items, [string]$OutputPath, [string]$Language, $Gloss) {
    $problems = [System.Collections.Generic.List[string]]::new()
    $bad = [System.Collections.Generic.HashSet[string]]::new()
    $all = { foreach ($item in $Items) { [void]$bad.Add($item.key) } }
    if (!(Test-Path -LiteralPath $OutputPath)) { $problems.Add('没有输出'); & $all; return @{ Ok = $false; Problems = $problems; Bad = $bad } }
    try { $result = Read-ModelJson (Get-Content -LiteralPath $OutputPath -Raw -Encoding utf8) }
    catch { $problems.Add("输出不是合法 JSON：$($_.Exception.Message)"); & $all; return @{ Ok = $false; Problems = $problems; Bad = $bad } }
    $byKey = @{}
    foreach ($row in @($result.items)) { $byKey[[string]$row.key] = $row }
    foreach ($item in $Items) {
        if (!$byKey.ContainsKey($item.key)) { $problems.Add("$($item.key)：缺少这一条"); [void]$bad.Add($item.key); continue }
        $check = Test-Translation $item ([string[]]@($byKey[$item.key].msgstr)) $Language $Gloss
        $check.Hard | ForEach-Object { $problems.Add("$($item.key)：$_"); [void]$bad.Add($item.key) }
    }
    $extra = @($byKey.Keys | Where-Object { $_ -notin @($Items | ForEach-Object key) })
    if ($extra) { $problems.Add("多出了不存在的 key：$($extra -join ', ')") }
    @{ Ok = $problems.Count -eq 0; Problems = $problems; Result = $result; ByKey = $byKey; Bad = $bad }
}

function Resolve-Codex {
    $command = Get-Command codex -CommandType Application, ExternalScript -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return $command.Source }
    if ($IsWindows) {
        $package = Get-AppxPackage -Name OpenAI.Codex -ErrorAction SilentlyContinue | Sort-Object { [version]$_.Version } | Select-Object -Last 1
        if ($package) {
            $path = Join-Path $package.InstallLocation 'app\resources\codex.exe'
            if (Test-Path -LiteralPath $path) { return $path }
        }
    }
    throw 'codex CLI not found: not on PATH and no Codex desktop app'
}

function Resolve-Agy {
    $command = Get-Command agy -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return $command.Source }
    $path = Join-Path $env:LOCALAPPDATA 'agy\bin\agy.exe'
    if (Test-Path -LiteralPath $path) { return $path }
    throw 'Antigravity CLI (agy) not found'
}

# Runs a process with the prompt on standard input. Shared with the parallel runspaces as text.
$invokeProcess = {
    param([string]$File, [string[]]$Arguments, [string]$WorkingDirectory, [string]$StandardInput, [int]$TimeoutMinutes, [string]$StdoutPath, [string]$StderrPath)
    $start = [Diagnostics.ProcessStartInfo]::new($File)
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $start.WorkingDirectory = $WorkingDirectory
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardInputEncoding = [System.Text.UTF8Encoding]::new($false)
    $start.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $start.StandardErrorEncoding = [System.Text.Encoding]::UTF8
    $process = [Diagnostics.Process]::Start($start)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $process.StandardInput.Write($StandardInput)
    $process.StandardInput.Close()
    if (!$process.WaitForExit($TimeoutMinutes * 60000)) {
        try { $process.Kill($true) } catch { }
        [IO.File]::WriteAllText($StderrPath, "timed out after $TimeoutMinutes minutes`n" + $stderr.Result)
        return -1
    }
    [IO.File]::WriteAllText($StdoutPath, $stdout.Result)
    [IO.File]::WriteAllText($StderrPath, $stderr.Result)
    $process.ExitCode
}

function Get-Sandbox {
    # An empty folder outside the repository: no AGENTS.md to load, no code to wander into.
    $path = Join-Path ([IO.Path]::GetTempPath()) 'opensekai-l10n-sandbox'
    [void][IO.Directory]::CreateDirectory($path)
    $path
}

$translateSchema = [ordered]@{
    type = 'object'; additionalProperties = $false; required = @('items')
    properties = [ordered]@{
        items = [ordered]@{
            type = 'array'
            items = [ordered]@{
                type = 'object'; additionalProperties = $false; required = @('key', 'msgstr', 'note', 'source_issue')
                properties = [ordered]@{
                    key = @{ type = 'string' }
                    msgstr = @{ type = 'array'; items = @{ type = 'string' } }
                    note = @{ type = 'string' }
                    source_issue = @{ type = 'string' }
                }
            }
        }
    }
}
$reviewSchema = [ordered]@{
    type = 'object'; additionalProperties = $false; required = @('issues')
    properties = [ordered]@{
        issues = [ordered]@{
            type = 'array'
            items = [ordered]@{
                type = 'object'; additionalProperties = $false; required = @('key', 'severity', 'category', 'problem', 'suggestion')
                properties = [ordered]@{
                    key = @{ type = 'string' }
                    severity = @{ type = 'string'; enum = @('minor', 'major', 'critical') }
                    category = @{ type = 'string'; enum = @('accuracy', 'terminology', 'style', 'length', 'locale', 'format', 'source') }
                    problem = @{ type = 'string' }
                    suggestion = @{ type = 'array'; items = @{ type = 'string' } }
                }
            }
        }
    }
}

# --- prompts --------------------------------------------------------------------------------------------

# One compact item per line: a batch of 150 stays well under the line limits of the subagents' Read tool,
# and the prompt carries no indentation.
function Format-ItemsJson($Items) {
    "[`n" + ((@($Items) | ForEach-Object { ConvertTo-Json -InputObject $_ -Depth 8 -Compress }) -join ",`n") + "`n]"
}

function Format-TranslatePrompt($Batch, $Items, $Gloss) {
    $language = $Batch.language
    $glossary = Format-GlossaryFor @($Items | ForEach-Object { $_.source }) $language $Gloss
    $json = Format-ItemsJson $Items
    @"
$(Get-Brief $language)

---

# 任务

把下面 $(@($Items).Count) 条界面文案从简体中文译成$($languageNames[$language])（``$language``）。

## 本批相关术语

$glossary

## 条目

``````json
$json
``````

## 输出

只输出一个 JSON 对象：``{"items":[{"key":"…","msgstr":["…"],"note":"","source_issue":""}]}``

- 每个 key 恰好一条。
- ``msgstr`` 是数组：没有 ``forms`` 的条目给 1 个元素；有 ``forms`` 的按 ``forms`` 的顺序给出同样个数。
- ``note``：只在需要提醒审查者时写（例如为了宽度用了缩写、原文有歧义你选了哪种理解），否则留空。
- ``source_issue``：中文原文本身有问题时写在这里（错别字、用词和术语表或同批其他条目不一致、意思含糊、判定词大小写不统一），否则留空。照样给出你认为正确的译文。
"@
}

function Format-ReviewPrompt($Batch, $Items, $Translations, $Gloss) {
    $language = $Batch.language
    $glossary = Format-GlossaryFor @($Items | ForEach-Object { $_.source }) $language $Gloss
    $rows = foreach ($item in $Items) {
        $row = [ordered]@{}
        foreach ($k in $item.Keys) { $row[$k] = $item[$k] }
        $t = $Translations[$item.key]
        if ($t) {
            $row.translation = @($t.msgstr)
            if ($t.note) { $row.translator_note = $t.note }
        }
        $row
    }
    $json = Format-ItemsJson $rows
    @"
$(Get-Brief $language)

---

# 任务

你是$($languageNames[$language])的审查者。下面 $(@($Items).Count) 条界面文案已经由另一个模型从简体中文译成$($languageNames[$language])（``$language``），译文在每条的 ``translation`` 字段。逐条对照原文、上下文和术语，找出真正的问题。

严重度：
- ``critical``：意思错误或相反，会误导玩家操作；格式会坏掉（占位符、标签、换行不对）。
- ``major``：意思有偏差、漏译或多译；术语不符合术语表；明显不自然，母语玩家一眼看出是机器翻译；超出宽度限制；违反上面「硬性格式规则」或「目标语言的写法」。
- ``minor``：能看懂也不算错，只是有更好的说法。

类别：``accuracy`` 意思，``terminology`` 术语，``style`` 语气与自然度，``length`` 长度，``locale`` 地区习惯（标点、引号、敬语），``format`` 格式，``source`` 中文原文本身有问题（错别字、用词不一致、意思含糊）。

要求：
- 只报告确实存在的问题，不要为了显得仔细而挑剔个人偏好。没有问题的条目不要出现在输出里。
- 每个问题给出 ``suggestion``：完整的替换译文数组，个数与 ``translation`` 相同。``source`` 类问题如果译文本身没错，``suggestion`` 给空数组。
- ``problem`` 用中文写，一两句话说清楚错在哪里。

## 本批相关术语

$glossary

## 条目

``````json
$json
``````

## 输出

只输出一个 JSON 对象：``{"issues":[{"key":"…","severity":"major","category":"accuracy","problem":"…","suggestion":["…"]}]}``。全部没问题时输出 ``{"issues":[]}``。
"@
}

# --- steps ----------------------------------------------------------------------------------------------

function Invoke-Status {
    foreach ($language in (Get-AllLanguages)) {
        $path = Get-PoPath $language
        if (!(Test-Path -LiteralPath $path)) { Write-Host ("{0,-8} no PO file" -f $language); continue }
        $entries = @((Read-PoFile $path).Entries | Where-Object { !$_.Obsolete })
        $fuzzy = @($entries | Where-Object { $_.Flags -contains 'fuzzy' }).Count
        $done = @($entries | Where-Object { Test-PoTranslated $_ }).Count
        Write-Host ("{0,-8} tier {1}  {2,5} / {3,-5} translated  {4,4} fuzzy  {5,5} empty" -f $language, (Get-Tier $language), $done, $entries.Count, $fuzzy, ($entries.Count - $done - $fuzzy))
    }
    $gloss = Read-Glossary
    $empty = @(Get-AllLanguages | ForEach-Object { $l = $_; @($gloss.Fixed | Where-Object { !$_.Targets[$l] }).Count } | Measure-Object -Sum).Sum
    Write-Host "glossary: $($gloss.Fixed.Count) fixed terms, $empty empty cells"
    foreach ($dir in (Get-ChildItem -LiteralPath $runsDir -Directory -ErrorAction SilentlyContinue | Sort-Object Name)) {
        if (!(Test-Path -LiteralPath (Join-Path $dir.FullName 'run.json'))) { continue }  # still being prepared
        $info = Read-Json (Join-Path $dir.FullName 'run.json')
        $batches = @($info.batches)
        $translated = @($batches | Where-Object { Test-Path -LiteralPath (Join-Path $dir.FullName "translate/$($_.name).json") }).Count
        $reviewed = @($batches | Where-Object { Test-Path -LiteralPath (Join-Path $dir.FullName "review/$($_.name).json") }).Count
        $stage = if (Test-Path -LiteralPath (Join-Path $dir.FullName 'applied.json')) { 'applied' }
            elseif (Test-Path -LiteralPath (Join-Path $dir.FullName 'decisions.json')) { 'issues collected' }
            else { "translated $translated/$($batches.Count), reviewed $reviewed/$($batches.Count)" }
        Write-Host "run $($dir.Name) [$($info.mode)] $(@($info.languages) -join ','): $stage"
    }
}

function Invoke-Prepare {
    $languages = if ($Languages) { $Languages } else { Get-AllLanguages }
    $gloss = Read-Glossary
    $screens = Read-Screens
    $id = (Get-Date -Format 'yyyyMMdd-HHmmss') + $(if ($Glossary) { '-glossary' } else { '' })
    $runPath = Join-Path $runsDir $id
    $batches = [System.Collections.Generic.List[object]]::new()
    $unmapped = [System.Collections.Generic.HashSet[string]]::new()
    $reference = $config.referenceLanguage
    $referenceStrings = @{}
    $referencePath = Get-PoPath $reference
    if (!$Glossary -and (Test-Path -LiteralPath $referencePath)) {
        foreach ($entry in (Read-PoFile $referencePath).Entries) {
            if (!$entry.Obsolete -and (Test-PoTranslated $entry)) { $referenceStrings[(Get-PoKey $entry)] = [string[]]$entry.Strings }
        }
    }

    foreach ($language in $languages) {
        $tier = Get-Tier $language
        $items = [System.Collections.Generic.List[object]]::new()
        $missingReference = 0
        if ($Glossary) {
            foreach ($row in $gloss.Fixed) {
                if ($row.Targets[$language]) { continue }
                $item = [ordered]@{ key = 'g' + (Get-ShortKey $row.Zh); source = $row.Zh; notes = @("术语表条目：$($row.Note)。给出这个词在界面里的标准译法（按钮、标题、正文都用它），用基本形式。"); screen = '术语表'; file = '' }
                $ref = $row.Targets[$reference]
                if ($language -ne $reference) { if ($ref) { $item.reference = [ordered]@{ $reference = @($ref) } } else { $missingReference++ } }
                $items.Add($item)
            }
        } else {
            $po = Read-PoFile (Get-PoPath $language)
            $order = 0
            foreach ($entry in $po.Entries) {
                $order++
                if ($entry.Obsolete -or (Test-PoTranslated $entry)) { continue }
                $refs = @($entry.References | ForEach-Object { $_ })
                $first = if ($refs) { $refs[0] } else { '' }
                $relative = $first -replace '^Assets/Game/Runtime/', ''
                $screen = ($screens | Where-Object { $relative.StartsWith($_.Prefix, [StringComparison]::Ordinal) } | Select-Object -First 1)
                if (!$screen -and $first) { [void]$unmapped.Add($relative) }
                $item = [ordered]@{ key = Get-ShortKey (Get-PoKey $entry) }
                if ($entry.Context) { $item.context = $entry.Context }
                $item.source = $entry.Id
                if ($null -ne $entry.Plural) {
                    $item.source_plural = $entry.Plural
                    $item.forms = @(Get-PluralDescriptions $language $po.Header)
                }
                if ($entry.Extracted.Count) { $item.notes = @($entry.Extracted) }
                if ($screen) { $item.screen = $screen.Screen }
                if ($refs) { $item.files = @($refs | ForEach-Object { $_ -replace '^Assets/Game/Runtime/', '' }) }
                $snippet = if ($first) { Get-Snippet $first $entry.Id } else { $null }
                if ($snippet) { $item.code = $snippet }
                if ($entry.Flags -contains 'fuzzy' -and @($entry.Strings | Where-Object { $_ }).Count) {
                    $item.previous = [ordered]@{ source = $entry.Previous; translation = @($entry.Strings) }
                }
                if ($language -ne $reference) {
                    $ref = $referenceStrings[(Get-PoKey $entry)]
                    if ($ref) { $item.reference = [ordered]@{ $reference = @($ref) } } else { $missingReference++ }
                }
                $item.file = $first
                $item.order = $order
                $items.Add($item)
            }
        }
        if (!$items.Count) { Write-Host "$language：nothing to translate"; continue }
        if ($missingReference -and $tier -ne '1') { Write-Warning "$language：$missingReference entries have no $reference translation to refer to; finish $reference first for better results" }

        $sorted = @($items | Sort-Object { $_.file }, { if ($_.Contains('order')) { $_.order } else { 0 } })
        $n = 0
        for ($i = 0; $i -lt $sorted.Count; $i += $BatchSize) {
            $n++
            $chunk = @($sorted[$i..([Math]::Min($sorted.Count, $i + $BatchSize) - 1)] | ForEach-Object {
                    $copy = [ordered]@{}
                    foreach ($k in $_.Keys) { if ($k -notin 'file', 'order') { $copy[$k] = $_[$k] } }
                    $copy
                })
            $name = '{0}-{1:000}' -f $language, $n
            $batch = [ordered]@{ name = $name; language = $language; tier = $tier; count = $chunk.Count }
            Write-Json (Join-Path $runPath "items/$name.json") $chunk
            Write-Utf8 (Join-Path $runPath "translate/$name.prompt.md") (Format-TranslatePrompt $batch $chunk $gloss)
            $batches.Add($batch)
        }
        Write-Host "$language：$($items.Count) entries in $n batches"
    }
    if (!$batches.Count) { Write-Host 'Nothing to do.'; return }
    Write-Json (Join-Path $runPath 'run.json') ([ordered]@{
            mode = $(if ($Glossary) { 'glossary' } else { 'po' }); created = (Get-Date -Format 'o')
            languages = @($batches | ForEach-Object language | Select-Object -Unique); batches = @($batches)
        })
    Write-Json (Join-Path $runPath 'translate.schema.json') $translateSchema
    Write-Json (Join-Path $runPath 'review.schema.json') $reviewSchema
    if ($unmapped.Count) {
        Write-Warning "These files have no row in Tools/l10n/screens.md, so their entries go out without a screen:"
        $unmapped | Sort-Object | ForEach-Object { Write-Host "  $_" }
    }
    Write-Host "Prepared run $id ($($batches.Count) batches) in $([IO.Path]::GetRelativePath($root, $runPath))"
}

# A retry translates only the entries that failed, with what was wrong with them; the result is merged
# into the first output, so a batch of 150 with a dozen bad entries costs a dozen entries more, not 150.
function New-RetryPrompt($Batch, $Items, $Check, $Gloss) {
    $subset = @($Items | Where-Object { $Check.Bad.Contains($_.key) })
    $list = ($Check.Problems | Select-Object -First 60 | ForEach-Object { "- $_" }) -join "`n"
    (Format-TranslatePrompt $Batch $subset $Gloss) + "`n`n## 上一次的问题`n`n这些条目上一次的译文有下面的问题，重新翻译并改正：`n`n$list`n"
}

# Writes the first output with the failed entries replaced from the retry output to $OutputPath.
function Merge-RetryOutput($Check, [string]$RetryPath, [string]$OutputPath) {
    $merged = [ordered]@{}
    foreach ($key in $Check.ByKey.Keys) { $merged[$key] = $Check.ByKey[$key] }
    try {
        $retry = Read-ModelJson (Get-Content -LiteralPath $RetryPath -Raw -Encoding utf8)
        foreach ($row in @($retry.items)) { if ($Check.Bad.Contains([string]$row.key)) { $merged[[string]$row.key] = $row } }
    } catch { }
    Write-Json $OutputPath ([ordered]@{ items = @($merged.Values) })
}

function Invoke-Translate {
    $info = Get-Run
    $gloss = Read-Glossary
    $schema = Join-Path $info.Path 'translate.schema.json'
    $timeout = [int]$config.timeoutMinutes
    $pending = @(Get-Batches $info | Where-Object { $Force -or !(Test-Path -LiteralPath (Join-Path $info.Path "translate/$($_.name).json")) })
    if (!$pending) { Write-Host 'Every batch is translated already (-Force to redo).'; return }
    $bySubagent = @($pending | Where-Object { Test-Subagent $config.translator[$_.tier].model })
    $byCodex = @($pending | Where-Object { !(Test-Subagent $config.translator[$_.tier].model) })
    if ($bySubagent) { Invoke-SubagentTranslate $info $gloss $bySubagent }
    if (!$byCodex) { return }

    $codex = Resolve-Codex
    $sandbox = Get-Sandbox
    $makeJob = {
        param($Batch, [string]$Prompt, [string]$Suffix)
        $tier = $config.translator[$Batch.tier]
        $output = Join-Path $info.Path "translate/$($Batch.name)$Suffix.raw.txt"
        [pscustomobject]@{
            Name = $Batch.name; Prompt = $Prompt; Output = $output
            Log = Join-Path $info.Path "translate/$($Batch.name)$Suffix.log"
            Arguments = @(
                '-s', 'read-only', '-C', $sandbox
                '-c', 'approval_policy="never"', '-c', "model_reasoning_effort=`"$($tier.effort)`""
                '-c', 'notify=[]', '-c', 'mcp_servers.node_repl.enabled=false'
                '--disable', 'plugins', '--disable', 'apps', '-m', $tier.model
                'exec', '--skip-git-repo-check', '--ephemeral', '--output-schema', $schema
                '-o', $output, '-'
            )
        }
    }
    $run = {
        param($Jobs)
        $invoke = $invokeProcess.ToString()
        $Jobs | ForEach-Object -ThrottleLimit $Parallel -Parallel {
            $job = $_
            $invoke = [scriptblock]::Create($using:invoke)
            Remove-Item -LiteralPath $job.Output -ErrorAction SilentlyContinue
            $watch = [Diagnostics.Stopwatch]::StartNew()
            $code = & $invoke $using:codex $job.Arguments $using:sandbox $job.Prompt $using:timeout "$($job.Log).out" $job.Log
            [pscustomobject]@{ Name = $job.Name; Exit = $code; Seconds = [int]$watch.Elapsed.TotalSeconds }
        }
    }

    Write-Host "Translating $($byCodex.Count) batches with Codex, $Parallel at a time"
    $jobs = @($byCodex | ForEach-Object { & $makeJob $_ (Get-Content -LiteralPath (Join-Path $info.Path "translate/$($_.name).prompt.md") -Raw -Encoding utf8) '' })
    $results = @(& $run $jobs)
    $failed = [System.Collections.Generic.List[object]]::new()
    foreach ($batch in $byCodex) {
        $result = $results | Where-Object Name -EQ $batch.name
        $items = @(Read-Json (Join-Path $info.Path "items/$($batch.name).json"))
        $check = Test-BatchResult $items (Join-Path $info.Path "translate/$($batch.name).raw.txt") $batch.language $gloss
        if ($check.Ok) {
            Copy-Item -LiteralPath (Join-Path $info.Path "translate/$($batch.name).raw.txt") (Join-Path $info.Path "translate/$($batch.name).json") -Force
            Write-Host "  $($batch.name)：ok ($($result.Seconds) s)"
        } else {
            Write-Host "  $($batch.name)：$($check.Problems.Count) problems in $($check.Bad.Count) entries (exit $($result.Exit)), retrying those"
            Write-Utf8 (Join-Path $info.Path "translate/$($batch.name).problems.txt") (($check.Problems -join "`n") + "`n")
            $retryPrompt = New-RetryPrompt $batch $items $check $gloss
            Write-Utf8 (Join-Path $info.Path "translate/$($batch.name).retry.prompt.md") $retryPrompt
            $failed.Add([pscustomobject]@{ Batch = $batch; Check = $check; Prompt = $retryPrompt })
        }
    }
    if (!$failed.Count) { return }

    $retry = @(& $run @($failed | ForEach-Object { & $makeJob $_.Batch $_.Prompt '.retry' }))
    foreach ($item in $failed) {
        $batch = $item.Batch
        $items = @(Read-Json (Join-Path $info.Path "items/$($batch.name).json"))
        $raw = Join-Path $info.Path "translate/$($batch.name).raw.txt"
        Copy-Item -LiteralPath $raw (Join-Path $info.Path "translate/$($batch.name).first.raw.txt") -Force -ErrorAction SilentlyContinue
        Merge-RetryOutput $item.Check (Join-Path $info.Path "translate/$($batch.name).retry.raw.txt") $raw
        $check = Test-BatchResult $items $raw $batch.language $gloss
        if ($check.Ok -or ($check.Result -and @($check.Result.items).Count)) {
            # Usable as a whole even when some entries still fail: those go to the arbiter as hard problems.
            Copy-Item -LiteralPath $raw (Join-Path $info.Path "translate/$($batch.name).json") -Force
            Write-Host "  $($batch.name)：$(if ($check.Ok) { 'ok after retry' } else { "$($check.Problems.Count) problems left for the arbiter" })"
        } else {
            Write-Host "  $($batch.name)：failed twice; see translate/$($batch.name).log"
        }
    }
}

# Batches whose translator is a Claude model run as Claude Code subagents, which this script cannot start. Each
# call checks what the subagents have written and prints the work still to do: the batch prompt when
# translate/<batch>.raw.txt is missing, or, after a failed check, a retry prompt with only the failed
# entries, answered in translate/<batch>.retry.raw.txt and merged on the next call. A batch that still
# fails after the retry is kept when it is usable, as with Codex.
function Invoke-SubagentTranslate($Info, $Gloss, $Batches) {
    $pairs = [System.Collections.Generic.List[string]]::new()
    foreach ($batch in $Batches) {
        $dir = Join-Path $Info.Path 'translate'
        $raw = Join-Path $dir "$($batch.name).raw.txt"
        $first = Join-Path $dir "$($batch.name).first.raw.txt"
        $retryRaw = Join-Path $dir "$($batch.name).retry.raw.txt"
        $json = Join-Path $dir "$($batch.name).json"
        $retryPrompt = Join-Path $dir "$($batch.name).retry.prompt.md"
        if ($Force -and (Test-Path -LiteralPath $json)) {
            Remove-Item -LiteralPath $json, $raw, $first, $retryRaw, $retryPrompt -ErrorAction SilentlyContinue
        }
        $items = @(Read-Json (Join-Path $Info.Path "items/$($batch.name).json"))
        if (Test-Path -LiteralPath $retryPrompt) {
            if (!(Test-Path -LiteralPath $retryRaw)) {
                $pairs.Add("$([IO.Path]::GetRelativePath($root, $retryPrompt)) -> $([IO.Path]::GetRelativePath($root, $retryRaw))")
                continue
            }
            $firstCheck = Test-BatchResult $items $first $batch.language $Gloss
            Merge-RetryOutput $firstCheck $retryRaw $raw
            $check = Test-BatchResult $items $raw $batch.language $Gloss
            if ($check.Ok -or ($check.Result -and @($check.Result.items).Count)) {
                Copy-Item -LiteralPath $raw $json -Force
                Write-Host "  $($batch.name)：$(if ($check.Ok) { 'ok after retry' } else { "$($check.Problems.Count) problems left for the arbiter" })"
            } else {
                Write-Host "  $($batch.name)：failed twice; delete the $($batch.name).* files in translate/ except the prompt to start over"
            }
            continue
        }
        if (!(Test-Path -LiteralPath $raw)) {
            $pairs.Add("$([IO.Path]::GetRelativePath($root, (Join-Path $dir "$($batch.name).prompt.md"))) -> $([IO.Path]::GetRelativePath($root, $raw))")
            continue
        }
        $check = Test-BatchResult $items $raw $batch.language $Gloss
        if ($check.Ok) {
            Copy-Item -LiteralPath $raw $json -Force
            Write-Host "  $($batch.name)：ok"
            continue
        }
        Write-Host "  $($batch.name)：$($check.Problems.Count) problems in $($check.Bad.Count) entries, retrying those"
        Write-Utf8 (Join-Path $dir "$($batch.name).problems.txt") (($check.Problems -join "`n") + "`n")
        Move-Item -LiteralPath $raw $first -Force
        Write-Utf8 $retryPrompt (New-RetryPrompt $batch $items $check $Gloss)
        $pairs.Add("$([IO.Path]::GetRelativePath($root, $retryPrompt)) -> $([IO.Path]::GetRelativePath($root, $retryRaw))")
    }
    if ($pairs.Count) {
        $models = @($Batches | ForEach-Object { $subagentModels[$config.translator[$_.tier].model] } | Sort-Object -Unique) -join ', '
        Write-Host "These batches are for $models subagents (Claude Code); run translate again once they have written:"
        $pairs | ForEach-Object { Write-Host "  $_" }
    }
}

function Invoke-Review {
    $info = Get-Run
    $gloss = Read-Glossary
    $schema = Join-Path $info.Path 'review.schema.json'
    $timeout = [int]$config.timeoutMinutes
    $batches = @(Get-Batches $info | Where-Object { Test-Path -LiteralPath (Join-Path $info.Path "translate/$($_.name).json") })
    $untranslated = @(Get-Batches $info).Count - $batches.Count
    if ($untranslated) { Write-Warning "$untranslated batches are not translated yet and are left out" }

    $agyJobs = [System.Collections.Generic.List[object]]::new()
    $subagent = [System.Collections.Generic.List[string]]::new()
    foreach ($batch in $batches) {
        $output = Join-Path $info.Path "review/$($batch.name).json"
        if ((Test-Path -LiteralPath $output) -and !$Force) { continue }
        $items = @(Read-Json (Join-Path $info.Path "items/$($batch.name).json"))
        $translations = (Test-BatchResult $items (Join-Path $info.Path "translate/$($batch.name).json") $batch.language $gloss).ByKey
        $promptPath = Join-Path $info.Path "review/$($batch.name).prompt.md"
        Write-Utf8 $promptPath (Format-ReviewPrompt $batch $items $translations $gloss)
        $reviewer = $config.reviewer[$batch.tier]
        if (Test-Subagent $reviewer) {
            $subagent.Add("$([IO.Path]::GetRelativePath($root, $promptPath)) -> $([IO.Path]::GetRelativePath($root, $output))")
        } else {
            $agyJobs.Add([pscustomobject]@{ Name = $batch.name; Model = $reviewer; Prompt = (Get-Content -LiteralPath $promptPath -Raw -Encoding utf8); Output = $output; Log = (Join-Path $info.Path "review/$($batch.name).log") })
        }
    }

    if ($agyJobs.Count) {
        $agy = Resolve-Agy
        $sandbox = Get-Sandbox
        $invoke = $invokeProcess.ToString()
        Write-Host "Reviewing $($agyJobs.Count) batches with Antigravity, $Parallel at a time"
        $results = @($agyJobs | ForEach-Object -ThrottleLimit $Parallel -Parallel {
                $job = $_
                $invoke = [scriptblock]::Create($using:invoke)
                $message = @{ event = 'user'; message = @{ role = 'user'; content = $job.Prompt } } | ConvertTo-Json -Compress -Depth 4
                $arguments = @('--input-format', 'stream-json', '--output-format', 'stream-json', '--model', $job.Model,
                    '--disable-slash-commands', '--sandbox', '--json-schema', $using:schema, '--print-timeout', "$($using:timeout)m", '--print=')
                $code = & $invoke $using:agy $arguments $using:sandbox ($message + "`n") ($using:timeout + 1) "$($job.Log).out" $job.Log
                [pscustomobject]@{ Name = $job.Name; Exit = $code; Output = $job.Output; Stream = "$($job.Log).out" }
            })
        foreach ($result in $results) {
            $final = Get-Content -LiteralPath $result.Stream -Encoding utf8 -ErrorAction SilentlyContinue |
                Where-Object { $_ -match '^\{"event":"result"' } | Select-Object -Last 1
            try {
                $event = $final | ConvertFrom-Json -AsHashtable
                if ($event.result.status -ne 'SUCCESS') { throw "status $($event.result.status): $($event.result.error)" }
                # The schema-checked object; the text response can repeat it (Gemini 4 Hydrogen prints it twice).
                $parsed = if ($event.result.structured_output) { $event.result.structured_output } else { Read-ModelJson $event.result.response }
                if ($null -eq $parsed.issues) { throw 'no issues array' }
                Write-Json $result.Output $parsed
                Write-Host "  $($result.Name)：$(@($parsed.issues).Count) issues"
            } catch {
                Write-Host "  $($result.Name)：failed ($($_.Exception.Message)); see review/$($result.Name).log"
            }
        }
    }
    if ($subagent.Count) {
        $models = @($batches | ForEach-Object { $config.reviewer[$_.tier] } | Where-Object { Test-Subagent $_ } | Sort-Object -Unique | ForEach-Object { $subagentModels[$_] }) -join ', '
        Write-Host "These batches are for $models subagents (Claude Code). Give each subagent one or more of these lines:"
        $subagent | ForEach-Object { Write-Host "  $_" }
    }
}

function Get-Issues($Info, $Gloss) {
    $issues = [System.Collections.Generic.List[object]]::new()
    $minor = [System.Collections.Generic.List[object]]::new()
    $sourceIssues = [System.Collections.Generic.List[object]]::new()
    $missing = [System.Collections.Generic.List[string]]::new()
    foreach ($batch in (Get-Batches $Info)) {
        $translatePath = Join-Path $Info.Path "translate/$($batch.name).json"
        $reviewPath = Join-Path $Info.Path "review/$($batch.name).json"
        if (!(Test-Path -LiteralPath $translatePath)) { $missing.Add("$($batch.name) is not translated"); continue }
        if (!(Test-Path -LiteralPath $reviewPath)) { $missing.Add("$($batch.name) is not reviewed") }
        $items = @(Read-Json (Join-Path $Info.Path "items/$($batch.name).json"))
        $byKey = (Test-BatchResult $items $translatePath $batch.language $Gloss).ByKey
        $reviews = if (Test-Path -LiteralPath $reviewPath) { @((Read-Json $reviewPath).issues) } else { @() }
        foreach ($item in $items) {
            $translation = $byKey[$item.key]
            [string[]]$strings = @()
            if ($translation) { $strings = [string[]]@($translation.msgstr) }
            $problems = [System.Collections.Generic.List[object]]::new()
            if (!$translation) { $problems.Add(@{ by = 'script'; severity = 'critical'; category = 'format'; problem = '译者没有给出这一条'; suggestion = @() }) }
            else {
                $check = Test-Translation $item $strings $batch.language $Gloss
                $check.Hard | ForEach-Object { $problems.Add(@{ by = 'script'; severity = 'critical'; category = 'format'; problem = $_; suggestion = @() }) }
                $check.Soft | ForEach-Object { $problems.Add(@{ by = 'script'; severity = 'major'; category = $(if ($_ -like '术语*') { 'terminology' } else { 'length' }); problem = $_; suggestion = @() }) }
                if ($translation.source_issue) { $sourceIssues.Add(@{ language = $batch.language; key = $item.key; source = $item.source; by = 'translator'; problem = $translation.source_issue }) }
            }
            foreach ($review in @($reviews | Where-Object { $_.key -eq $item.key })) {
                if ($review.category -eq 'source') { $sourceIssues.Add(@{ language = $batch.language; key = $item.key; source = $item.source; by = 'reviewer'; problem = $review.problem }) }
                $review.by = 'reviewer'
                # A glossary term decides every later translation, so even minor doubts about it get decided.
                if ($review.severity -eq 'minor' -and $review.category -ne 'terminology' -and $Info.mode -ne 'glossary') { $minor.Add(@{ language = $batch.language; key = $item.key; source = $item.source; translation = $strings; review = $review }); continue }
                if ($review.category -eq 'source' -and !@($review.suggestion).Count) { continue }
                $problems.Add($review)
            }
            if (!$problems.Count) { continue }
            $suggestion = @($problems | Where-Object { @($_.suggestion).Count } | Select-Object -First 1 | ForEach-Object { @($_.suggestion) })
            $issues.Add([ordered]@{
                    language = $batch.language; batch = $batch.name; key = $item.key; source = $item.source
                    context = $(if ($item.Contains('context')) { $item.context } else { $null })
                    notes = $(if ($item.Contains('notes')) { @($item.notes) } else { @() })
                    screen = $(if ($item.Contains('screen')) { $item.screen } else { $null })
                    reference = $(if ($item.Contains('reference')) { $item.reference } else { $null })
                    translation = $strings; translator_note = $(if ($translation) { $translation.note } else { '' })
                    problems = @($problems); suggestion = $suggestion
                    decision = 'pending'; msgstr = $null
                })
        }
    }
    @{ Issues = $issues; Minor = $minor; Source = $sourceIssues; Missing = $missing }
}

function Invoke-Issues {
    $info = Get-Run
    $gloss = Read-Glossary
    $collected = Get-Issues $info $gloss
    if ($collected.Missing.Count -and !$Force) {
        $collected.Missing | ForEach-Object { Write-Host "  $_" }
        throw 'some batches are not finished; finish them, or pass -Force to collect what there is'
    }
    $decisionsPath = Join-Path $info.Path 'decisions.json'
    $previous = @{}
    $others = @()
    if (Test-Path -LiteralPath $decisionsPath) {
        $old = @(Read-Json $decisionsPath)
        foreach ($d in $old) { if ($d.decision -ne 'pending') { $previous["$($d.language)/$($d.key)"] = $d } }
        # With -Languages or -Only, the batches left out keep what they had.
        $collectedBatches = @(Get-Batches $info | ForEach-Object name)
        $others = @($old | Where-Object { $_.batch -notin $collectedBatches })
    }
    foreach ($issue in $collected.Issues) {
        $old = $previous["$($issue.language)/$($issue.key)"]
        if ($old -and (@($old.translation) -join "`n") -ceq ($issue.translation -join "`n")) { $issue.decision = $old.decision; $issue.msgstr = $old.msgstr }
    }
    Write-Json $decisionsPath @(@($collected.Issues) + $others)

    $md = [System.Text.StringBuilder]::new()
    [void]$md.AppendLine("# 待裁决：$($info.Path | Split-Path -Leaf)`n")
    [void]$md.AppendLine("逐条在 decisions.json 里把 decision 改成 keep（保留译文）、suggestion（采用建议）或 custom（在 msgstr 里写数组）。`n")
    foreach ($group in ($collected.Issues | Group-Object { $_.language })) {
        [void]$md.AppendLine("## $($group.Name)（$($group.Count) 条）`n")
        foreach ($issue in $group.Group) {
            [void]$md.AppendLine("### $($issue.key) · $($issue.batch)$(if ($issue.decision -ne 'pending') { " · 已裁决：$($issue.decision)" })`n")
            [void]$md.AppendLine("- 原文：$($issue.source.Replace("`n", '⏎'))$(if ($issue.context) { "（上下文 $($issue.context)）" })")
            if ($issue.screen) { [void]$md.AppendLine("- 画面：$($issue.screen)") }
            if ($issue.notes) { [void]$md.AppendLine("- 说明：$($issue.notes -join '；')") }
            if ($issue.reference) { $issue.reference.GetEnumerator() | ForEach-Object { [void]$md.AppendLine("- 参考 $($_.Key)：$(@($_.Value) -join ' | ')") } }
            [void]$md.AppendLine("- 译文：$(($issue.translation | ForEach-Object { $_.Replace("`n", '⏎') }) -join ' | ')")
            if ($issue.translator_note) { [void]$md.AppendLine("- 译者备注：$($issue.translator_note)") }
            foreach ($p in $issue.problems) {
                $s = if (@($p.suggestion).Count) { " → 建议：$((@($p.suggestion) | ForEach-Object { $_.Replace("`n", '⏎') }) -join ' | ')" } else { '' }
                [void]$md.AppendLine("- [$($p.by) $($p.severity) $($p.category)] $($p.problem)$s")
            }
            [void]$md.AppendLine()
        }
    }
    Write-Utf8 (Join-Path $info.Path 'issues.md') $md.ToString()

    $minorMd = [System.Text.StringBuilder]::new()
    [void]$minorMd.AppendLine("# 轻微问题（不裁决，留作参考）`n")
    foreach ($m in $collected.Minor) { [void]$minorMd.AppendLine("- [$($m.language) $($m.key)] $($m.source.Replace("`n", '⏎')) → $($m.translation -join ' | ')：$($m.review.problem)") }
    Write-Utf8 (Join-Path $info.Path 'minor.md') $minorMd.ToString()

    $sourceMd = [System.Text.StringBuilder]::new()
    [void]$sourceMd.AppendLine("# 中文原文的问题（译者与审查者报告，交给改代码的人核实）`n")
    foreach ($group in ($collected.Source | Group-Object { $_.source })) {
        [void]$sourceMd.AppendLine("- 「$($group.Name.Replace("`n", '⏎'))」")
        $group.Group | ForEach-Object { [void]$sourceMd.AppendLine("  - $($_.language) $($_.by)：$($_.problem)") }
    }
    Write-Utf8 (Join-Path $info.Path 'source-issues.md') $sourceMd.ToString()

    $pending = @($collected.Issues | Where-Object { $_.decision -eq 'pending' }).Count
    $byLanguage = ($collected.Issues | Group-Object { $_.language } | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', '
    Write-Host "$($collected.Issues.Count) issues to decide ($pending pending; $byLanguage), $($collected.Minor.Count) minor, $(@($collected.Source | ForEach-Object source | Select-Object -Unique).Count) source texts questioned"
    Write-Host "Read $([IO.Path]::GetRelativePath($root, (Join-Path $info.Path 'issues.md'))), decide in decisions.json"
}

function Invoke-Apply {
    $info = Get-Run
    $gloss = Read-Glossary
    $decisionsPath = Join-Path $info.Path 'decisions.json'
    if (!(Test-Path -LiteralPath $decisionsPath)) { throw 'run issues first' }
    $decisions = @{}
    foreach ($d in @(Read-Json $decisionsPath)) { $decisions["$($d.language)/$($d.key)"] = $d }
    $pending = @($decisions.Values | Where-Object { $_.decision -eq 'pending' })
    if ($pending.Count) { throw "$($pending.Count) issues are still pending in decisions.json" }

    $final = @{}
    $problems = [System.Collections.Generic.List[string]]::new()
    foreach ($batch in (Get-Batches $info)) {
        $items = @(Read-Json (Join-Path $info.Path "items/$($batch.name).json"))
        $translatePath = Join-Path $info.Path "translate/$($batch.name).json"
        if (!(Test-Path -LiteralPath $translatePath)) { $problems.Add("$($batch.name) is not translated"); continue }
        $byKey = (Test-BatchResult $items $translatePath $batch.language $gloss).ByKey
        if (!$final.ContainsKey($batch.language)) { $final[$batch.language] = @{} }
        foreach ($item in $items) {
            # Assigned inside the branch: an if expression would unroll a one-element array into a string.
            $strings = $null
            if ($byKey[$item.key]) { $strings = [string[]]@($byKey[$item.key].msgstr) }
            $d = $decisions["$($batch.language)/$($item.key)"]
            if ($d) {
                switch ($d.decision) {
                    'keep' { }
                    'suggestion' { $strings = [string[]]@($d.suggestion) }
                    'custom' { $strings = [string[]]@($d.msgstr) }
                    default { $problems.Add("$($batch.language)/$($item.key)：unknown decision '$($d.decision)'") }
                }
            }
            if ($null -eq $strings) { $problems.Add("$($batch.language)/$($item.key)：no translation"); continue }
            $check = Test-Translation $item $strings $batch.language $gloss
            if ($check.Hard.Count) { $check.Hard | ForEach-Object { $problems.Add("$($batch.language)/$($item.key) 「$($item.source)」：$_") }; continue }
            $final[$batch.language][$item.key] = @{ Item = $item; Strings = $strings }
        }
    }
    if ($problems.Count) {
        $problems | ForEach-Object { Write-Host "  $_" }
        throw "$($problems.Count) translations still fail the checks; decide them as custom in decisions.json. Nothing was written."
    }

    $summary = [ordered]@{}
    if ($info.mode -eq 'glossary') {
        $lines = [System.Collections.Generic.List[string]]::new(($gloss.Text.Split("`n")))
        $start = $lines.IndexOf('## 固定译法')
        $columns = $gloss.Columns
        $written = 0
        for ($i = $start; $i -lt $lines.Count; $i++) {
            $line = $lines[$i]
            if (!$line.StartsWith('|') -or $line -match '^\|\s*-') { continue }
            $cells = [System.Collections.Generic.List[string]]::new([string[]]@($line.Trim().Trim('|').Split('|') | ForEach-Object { $_.Trim() }))
            while ($cells.Count -lt $columns.Count) { $cells.Add('') }
            $key = 'g' + (Get-ShortKey $cells[0])
            $changed = $false
            foreach ($language in $final.Keys) {
                $entry = $final[$language][$key]
                $column = [array]::IndexOf([string[]]$columns, $language)
                if ($entry -and $column -ge 2 -and !$cells[$column]) {
                    $value = $entry.Strings[0].Replace('|', '/').Replace("`n", ' ')
                    $cells[$column] = $value; $changed = $true; $written++
                }
            }
            if ($changed) { $lines[$i] = '|' + (($cells | ForEach-Object { if ($_) { " $_ " } else { ' ' } }) -join '|') + '|' }
        }
        Write-Utf8 $GlossaryPath ($lines -join "`n")
        $summary.glossary = $written
        Write-Host "Wrote $written glossary cells; review the diff of $([IO.Path]::GetRelativePath($root, $GlossaryPath)) before committing."
    } else {
        foreach ($language in $final.Keys) {
            $path = Get-PoPath $language
            $po = Read-PoFile $path
            $written = 0; $skipped = 0
            foreach ($entry in $po.Entries) {
                if ($entry.Obsolete) { continue }
                $result = $final[$language][(Get-ShortKey (Get-PoKey $entry))]
                if (!$result) { continue }
                if ((Test-PoTranslated $entry) -and !$Force) { $skipped++; continue }  # translated since prepare
                if ($result.Strings.Count -ne $entry.Strings.Count -and $entry.Strings.Count) { $skipped++; continue }
                $entry.Strings = $result.Strings
                [void]$entry.Flags.Remove('fuzzy')
                $entry.Previous = $null
                $written++
            }
            Write-Utf8 $path (ConvertTo-PoText $po.Comments $po.Header @($po.Entries))
            $summary[$language] = $written
            Write-Host "$language：wrote $written entries$(if ($skipped) { ", skipped $skipped translated meanwhile" })"
        }
        Write-Host 'Next: pwsh -File Tools/verify-structure.ps1, then screenshots for en and ja (capture-screens.ps1 -Language).'
    }
    Write-Json (Join-Path $info.Path 'applied.json') ([ordered]@{ applied = (Get-Date -Format 'o'); written = $summary })
}

switch ($Step) {
    'status' { Invoke-Status }
    'prepare' { Invoke-Prepare }
    'translate' { Invoke-Translate }
    'review' { Invoke-Review }
    'issues' { Invoke-Issues }
    'apply' { Invoke-Apply }
}
