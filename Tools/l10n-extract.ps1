#Requires -Version 7.2
# Extracts the interface text from the code into the translation template and brings every language's PO
# file up to date with it (docs/plans/localization.md, "抽取与 CI").
#
#   pwsh -File Tools/l10n-extract.ps1            # write Tools/l10n/messages.pot and merge it into the PO files
#   pwsh -File Tools/l10n-extract.ps1 -Check     # change nothing; fail when either is out of date
#
# What is extracted: the string literal arguments of L.T, L.TC, L.N, L.Eyebrow and L.Mark in
# Assets/Game/Runtime. A `// L10N: ...` comment on the line of the call, or on the lines just above it or
# its statement, becomes the entry's `#.` note for the translators: say what kind of control it is and
# how much room it has. Interpolated strings and text built at run time cannot be extracted and are
# reported; L.T(variable) is allowed for text extracted elsewhere through L.Mark.
#
# The merge works like gettext's msgmerge: kept translations stay, a message whose Chinese changed gets the
# old translation marked fuzzy (the translation workflow redoes those), and translations of removed
# messages move to the obsolete section at the end of the file.
[CmdletBinding()]
param(
    [switch]$Check,
    # For the tool's own test: read code from here and write the template and PO files to OutDir.
    [string]$Source,
    [string]$Template,
    [string]$PoDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0
$root = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'lib/Po.psm1') -Force
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll')
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll')

if (!$Source) { $Source = Join-Path $root 'Assets/Game/Runtime' }
if (!$Template) { $Template = Join-Path $root 'Tools/l10n/messages.pot' }
if (!$PoDirectory) { $PoDirectory = Join-Path $root 'Assets/Game/Resources/Localization' }
$Source = (Resolve-Path -LiteralPath $Source).Path

$methods = @('T', 'TC', 'N', 'Eyebrow', 'Mark')
$eyebrowNote = '眉题副标题：中日韩语言显示英文单词 {0}，其他语言显示这句的译文。英语不超过 3 个词或 24 个字符，写正常大小写，显示时转大写。'
$noteMarker = [regex]'^//\s*L10N:\s*(.+?)\s*$'
$problems = [System.Collections.Generic.List[string]]::new()
$entries = [ordered]@{}

function Get-Constant($Expression) {
    # A string literal, or literals joined with +; anything else is not extractable.
    if ($Expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.LiteralExpressionSyntax] -and $Expression.Token.Value -is [string]) {
        return [string]$Expression.Token.Value
    }
    if ($Expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.BinaryExpressionSyntax] -and $Expression.OperatorToken.Text -eq '+') {
        $left = Get-Constant $Expression.Left
        $right = Get-Constant $Expression.Right
        if ($null -ne $left -and $null -ne $right) { return $left + $right }
    }
    if ($Expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.ParenthesizedExpressionSyntax]) { return Get-Constant $Expression.Expression }
    return $null
}

function Get-Notes($Node, [string[]]$Lines) {
    $notes = [System.Collections.Generic.List[string]]::new()
    $add = {
        param($Trivia)
        foreach ($item in $Trivia) {
            $match = $noteMarker.Match($item.ToString())
            if ($match.Success -and !$notes.Contains($match.Groups[1].Value)) { $notes.Add($match.Groups[1].Value) }
        }
    }
    # Notes on the call and on everything around it up to its statement (or field, for a table).
    & $add $Node.GetFirstToken().LeadingTrivia
    foreach ($outer in $Node.Ancestors()) {
        & $add $outer.GetFirstToken().LeadingTrivia
        if ($outer -is [Microsoft.CodeAnalysis.CSharp.Syntax.StatementSyntax] -or
            $outer -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberDeclarationSyntax]) { break }
    }
    # Comment lines right above the call's first line, as above an argument in a long call.
    for ($line = $Node.GetLocation().GetLineSpan().StartLinePosition.Line - 1; $line -ge 0; $line--) {
        $above = $Lines[$line].Trim()
        if (!$above.StartsWith('//')) { break }
        $match = $noteMarker.Match($above)
        if ($match.Success -and !$notes.Contains($match.Groups[1].Value)) { $notes.Insert(0, $match.Groups[1].Value) }
    }
    # A note at the end of the call's line.
    $lastLine = $Node.GetLocation().GetLineSpan().EndLinePosition.Line
    $text = $Lines[$lastLine]
    $at = $text.IndexOf('// L10N:')
    if ($at -ge 0) {
        $match = $noteMarker.Match($text.Substring($at))
        if ($match.Success -and !$notes.Contains($match.Groups[1].Value)) { $notes.Add($match.Groups[1].Value) }
    }
    $notes
}

function Add-Entry($Context, [string]$Id, $Plural, [string]$Reference, [string[]]$Notes, [bool]$Format) {
    $key = if ($Context) { $Context + [char]4 + $Id } else { $Id }
    if (!$entries.Contains($key)) {
        $entries[$key] = New-PoEntry $Context $Id $Plural
    }
    $entry = $entries[$key]
    if ($null -ne $Plural -and $entry.Plural -cne $Plural) {
        if ($null -eq $entry.Plural) { $entry.Plural = $Plural }
        else { $problems.Add("${Reference}: `"$Id`" has two plural forms: `"$($entry.Plural)`" and `"$Plural`"") }
    }
    if (!$entry.References.Contains($Reference)) { $entry.References.Add($Reference) }
    foreach ($note in $Notes) { if (!$entry.Extracted.Contains($note)) { $entry.Extracted.Add($note) } }
    if ($Format -and !$entry.Flags.Contains('csharp-format')) { $entry.Flags.Add('csharp-format') }
}

$parseOptions = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithPreprocessorSymbols(
    [string[]]@('UNITY_EDITOR', 'UNITY_ANDROID', 'UNITY_IOS', 'UNITY_5_3_OR_NEWER', 'UNITY_2022_2_OR_NEWER', 'DEVELOPMENT_BUILD'))
$sourceRoot = if ($PSBoundParameters.ContainsKey('Source')) { $Source } else { $root }
$files = @(Get-ChildItem -LiteralPath $Source -Recurse -File -Filter '*.cs' |
    Sort-Object { [IO.Path]::GetRelativePath($sourceRoot, $_.FullName).Replace('\', '/') } -Culture ([cultureinfo]::InvariantCulture))
foreach ($file in $files) {
    $text = [IO.File]::ReadAllText($file.FullName)
    if ($text -notmatch '\bL\s*\.\s*(T|TC|N|Eyebrow|Mark)\b') { continue }
    $reference = [IO.Path]::GetRelativePath($sourceRoot, $file.FullName).Replace('\', '/')
    $lines = $text.Split("`n")
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($text, $parseOptions)
    foreach ($node in $tree.GetRoot().DescendantNodes()) {
        if ($node -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax]) { continue }
        $access = $node.Expression
        if ($access -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax]) { continue }
        $method = $access.Name.Identifier.ValueText
        if ($methods -notcontains $method) { continue }
        $owner = $access.Expression
        $ownerName = if ($owner -is [Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax]) { $owner.Identifier.ValueText }
            elseif ($owner -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax]) { $owner.Name.Identifier.ValueText }
        if ($ownerName -cne 'L') { continue }
        if ($file.Name -eq 'L.cs' -and $file.Directory.Name -eq 'Localization') { continue }

        $line = $node.GetLocation().GetLineSpan().StartLinePosition.Line + 1
        $where = "${reference}:${line}"
        $arguments = @($node.ArgumentList.Arguments)
        $needed = switch ($method) { 'TC' { 2 } 'N' { 2 } 'Eyebrow' { 2 } default { 1 } }
        if ($arguments.Count -lt $needed) { $problems.Add("${where}: L.$method needs $needed text arguments"); continue }
        $values = @(for ($i = 0; $i -lt $needed; $i++) { Get-Constant $arguments[$i].Expression })
        $notes = [string[]]@(Get-Notes $node $lines)

        $bad = $false
        for ($i = 0; $i -lt $needed; $i++) {
            if ($null -ne $values[$i]) { continue }
            $expression = $arguments[$i].Expression
            if ($expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.InterpolatedStringExpressionSyntax]) {
                $problems.Add("${where}: L.$method with an interpolated string cannot be translated; write L.$method(`"...{0}...`", value)")
                $bad = $true
            } elseif (($method -eq 'T') -or ($method -eq 'TC' -and $i -eq 1)) {
                # Text that comes from a table extracted through L.Mark.
                $bad = $true
            } else {
                $problems.Add("${where}: L.$method argument $($i + 1) must be a string literal")
                $bad = $true
            }
        }
        if ($bad) { continue }

        $hasArgs = $arguments.Count -gt $needed -or $method -eq 'N'
        switch ($method) {
            'T' { Add-Entry $null $values[0] $null $reference $notes $hasArgs }
            'Mark' { Add-Entry $null $values[0] $null $reference $notes $false }
            'TC' { Add-Entry $values[0] $values[1] $null $reference $notes $hasArgs }
            'N' { Add-Entry $null $values[0] $values[1] $reference $notes $true }
            'Eyebrow' {
                $all = [string[]]@(@($eyebrowNote -f $values[0]) + $notes)
                Add-Entry 'eyebrow' $values[1] $null $reference $all $false
            }
        }
    }
}

if ($problems.Count) {
    $problems | ForEach-Object { Write-Host $_ }
    Write-Host "$($problems.Count) calls to L cannot be extracted."
    exit 1
}

$utf8 = [System.Text.UTF8Encoding]::new($false)
$stale = [System.Collections.Generic.List[string]]::new()
function Write-IfChanged([string]$Path, [string]$Text) {
    $current = if (Test-Path -LiteralPath $Path) { [IO.File]::ReadAllText($Path).Replace("`r`n", "`n") } else { $null }
    if ($current -ceq $Text) { return }
    if ($Check) { $stale.Add([IO.Path]::GetRelativePath($root, $Path).Replace('\', '/')); return }
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $Path))
    [IO.File]::WriteAllText($Path, $Text, $utf8)
    Write-Host "Wrote $([IO.Path]::GetRelativePath($root, $Path).Replace('\', '/'))"
}

$templateEntries = @($entries.Values)
$potComments = [System.Collections.Generic.List[string]]::new()
$potComments.Add('# Open Sekai Atlas interface text: the template extracted from the code.')
$potComments.Add('# Generated by Tools/l10n-extract.ps1; do not edit. See docs/plans/localization.md.')
$potHeader = "Project-Id-Version: Open Sekai Atlas`nMIME-Version: 1.0`nContent-Type: text/plain; charset=UTF-8`nContent-Transfer-Encoding: 8bit`n"
Write-IfChanged $Template (ConvertTo-PoText $potComments $potHeader $templateEntries)

$poFiles = @(Get-ChildItem -LiteralPath $PoDirectory -File -Filter '*.po.txt' | Sort-Object Name)
foreach ($po in $poFiles) {
    $file = Read-PoFile $po.FullName
    $merged = Merge-PoEntries -Template $templateEntries -Existing @($file.Entries) -PluralCount (Get-PoPluralCount $file.Header)
    Write-IfChanged $po.FullName (ConvertTo-PoText $file.Comments $file.Header @($merged))
}

Write-Host "$($templateEntries.Count) messages from $($files.Count) files; $($poFiles.Count) translations."
if ($stale.Count) {
    Write-Host 'Out of date with the code; run pwsh -File Tools/l10n-extract.ps1 and commit the result:'
    $stale | ForEach-Object { Write-Host "  $_" }
    exit 1
}
exit 0
