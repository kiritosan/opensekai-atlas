# Reads, writes, merges and checks the PO files of the interface translation
# (docs/plans/localization.md). Used by Tools/l10n-extract.ps1 and Tools/verify-structure.ps1.
#
# An entry is a hashtable:
#   Context      msgctxt or $null
#   Id           msgid
#   Plural       msgid_plural or $null
#   Strings      msgstr values: one, or one per plural form
#   Translator   '# ' comment lines (text after '# '), kept by the merge
#   Extracted    '#.' comment lines, rewritten from the code by the merge
#   References   '#:' file paths
#   Flags        '#,' flags (fuzzy, csharp-format)
#   Previous     the old msgid of a fuzzy match ('#| msgid'), or $null
#   Obsolete     $true for a '#~' entry

Set-StrictMode -Version 3.0

function New-PoEntry {
    param($Context, $Id, $Plural)
    @{
        Context = $Context; Id = $Id; Plural = $Plural; Strings = [string[]]@()
        Translator = [System.Collections.Generic.List[string]]::new()
        Extracted = [System.Collections.Generic.List[string]]::new()
        References = [System.Collections.Generic.List[string]]::new()
        Flags = [System.Collections.Generic.List[string]]::new()
        Previous = $null; Obsolete = $false
    }
}

function Get-PoKey([hashtable]$Entry) {
    if ([string]::IsNullOrEmpty($Entry.Context)) { return $Entry.Id }
    return $Entry.Context + [char]4 + $Entry.Id
}

function ConvertFrom-PoString([string]$Quoted) {
    if ($Quoted.Length -lt 2 -or $Quoted[0] -ne '"' -or $Quoted[-1] -ne '"') { throw "not a quoted string: $Quoted" }
    $builder = [System.Text.StringBuilder]::new()
    for ($i = 1; $i -lt $Quoted.Length - 1; $i++) {
        $c = $Quoted[$i]
        if ($c -ne '\') { [void]$builder.Append($c); continue }
        $i++
        switch -CaseSensitive ($Quoted[$i]) {
            'n' { [void]$builder.Append("`n") }
            't' { [void]$builder.Append("`t") }
            'r' { [void]$builder.Append("`r") }
            '"' { [void]$builder.Append('"') }
            '\' { [void]$builder.Append('\') }
            default { throw "unknown escape \$($Quoted[$i]) in $Quoted" }
        }
    }
    $builder.ToString()
}

function ConvertTo-PoQuoted([string]$Text) {
    '"' + $Text.Replace('\', '\\').Replace('"', '\"').Replace("`t", '\t').Replace("`r", '\r').Replace("`n", '\n') + '"'
}

# Reads a PO file into @{ Comments = header comment lines; Header = header msgstr; Entries = list }.
function Read-PoFile([string]$Path) {
    $text = [System.IO.File]::ReadAllText($Path)
    $result = @{
        Comments = [System.Collections.Generic.List[string]]::new()
        Header = $null
        Entries = [System.Collections.Generic.List[hashtable]]::new()
    }
    $entry = $null
    $field = $null
    $lineNumber = 0
    $flush = {
        if ($null -ne $entry -and $null -ne $entry.Id) {
            if ($entry.Id -eq '' -and [string]::IsNullOrEmpty($entry.Context) -and !$entry.Obsolete) {
                $result.Header = $entry.Strings[0]
            } else {
                $result.Entries.Add($entry)
            }
        }
        Set-Variable -Name entry -Value $null -Scope 1
        Set-Variable -Name field -Value $null -Scope 1
    }

    foreach ($raw in $text.TrimStart([char]0xFEFF).Split("`n")) {
        $lineNumber++
        $line = $raw.TrimEnd("`r").Trim()
        $obsolete = $false
        if ($line.StartsWith('#~')) {
            $obsolete = $true
            $line = $line.Substring(2).Trim()
            if ($line.StartsWith('|')) { continue }
        }
        if ($line -eq '') { & $flush; continue }

        if (!$obsolete -and $line.StartsWith('#')) {
            if ($null -ne $field -and $field -like 'str*') { & $flush }
            if ($null -eq $entry -and $result.Header -eq $null -and $result.Entries.Count -eq 0 -and $line -match '^#(\s|$)') {
                # Comments before the header entry belong to the file.
                $result.Comments.Add($line)
                continue
            }
            if ($null -eq $entry) { $entry = New-PoEntry }
            if ($line.StartsWith('#.')) { $entry.Extracted.Add($line.Substring(2).Trim()) }
            elseif ($line.StartsWith('#:')) { $line.Substring(2).Trim().Split(' ', [StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object { $entry.References.Add($_) } }
            elseif ($line.StartsWith('#,')) { $line.Substring(2).Split(',') | ForEach-Object { $flag = $_.Trim(); if ($flag) { $entry.Flags.Add($flag) } } }
            elseif ($line.StartsWith('#|')) { if ($line -match '^#\|\s*msgid\s+(".*")$') { $entry.Previous = ConvertFrom-PoString $Matches[1] } }
            else { $entry.Translator.Add(($line -replace '^#\s?', '')) }
            continue
        }

        try {
            if ($line.StartsWith('"')) {
                if ($null -eq $field) { throw 'a continuation line with nothing to continue' }
                $value = ConvertFrom-PoString $line
                switch -Wildcard ($field) {
                    'ctx' { $entry.Context += $value }
                    'id' { $entry.Id += $value }
                    'plural' { $entry.Plural += $value }
                    'str*' { $index = [int]$field.Substring(3); $entry.Strings[$index] += $value }
                }
                continue
            }
            if ($line -notmatch '^(?<key>msgctxt|msgid_plural|msgid|msgstr(\[(?<n>\d+)\])?)\s+(?<value>".*")$') { throw "an unexpected line: $line" }
            $value = ConvertFrom-PoString $Matches['value']
            $key = $Matches['key']
            if ($key -eq 'msgctxt' -or ($key -eq 'msgid' -and ($null -eq $entry -or $null -ne $entry.Id))) {
                if ($null -ne $entry -and $null -ne $entry.Id) { & $flush }
                if ($null -eq $entry) { $entry = New-PoEntry }
            }
            $entry.Obsolete = $obsolete
            switch ($key) {
                'msgctxt' { $entry.Context = $value; $field = 'ctx' }
                'msgid' { $entry.Id = $value; $field = 'id' }
                'msgid_plural' { $entry.Plural = $value; $field = 'plural' }
                default {
                    $index = if ($Matches['n']) { [int]$Matches['n'] } else { 0 }
                    if ($index -ne $entry.Strings.Count) { throw "msgstr[$index] out of order" }
                    $entry.Strings += $value
                    $field = "str$index"
                }
            }
        }
        catch {
            throw "${Path}:${lineNumber}: $($_.Exception.Message)"
        }
    }
    & $flush
    $result
}

function Get-PoPluralCount([string]$Header) {
    if ($Header -match 'nplurals\s*=\s*(\d+)') { return [int]$Matches[1] }
    return 2
}

function Format-PoField([System.Text.StringBuilder]$Builder, [string]$Prefix, [string]$Keyword, [string]$Value) {
    $parts = [System.Collections.Generic.List[string]]::new()
    $start = 0
    while ($true) {
        $at = $Value.IndexOf("`n", $start)
        if ($at -lt 0 -or $at -eq $Value.Length - 1) { $parts.Add($Value.Substring($start)); break }
        $parts.Add($Value.Substring($start, $at - $start + 1))
        $start = $at + 1
    }
    if ($parts.Count -eq 1) {
        [void]$Builder.Append($Prefix).Append($Keyword).Append(' ').Append((ConvertTo-PoQuoted $Value)).Append("`n")
        return
    }
    [void]$Builder.Append($Prefix).Append($Keyword).Append(" `"`"`n")
    foreach ($part in $parts) { [void]$Builder.Append($Prefix).Append((ConvertTo-PoQuoted $part)).Append("`n") }
}

function ConvertTo-PoText {
    param([System.Collections.Generic.List[string]]$Comments, [string]$Header, [object[]]$Entries)
    $builder = [System.Text.StringBuilder]::new()
    foreach ($comment in $Comments) { [void]$builder.Append($comment).Append("`n") }
    Format-PoField $builder '' 'msgid' ''
    Format-PoField $builder '' 'msgstr' $Header
    foreach ($entry in $Entries) {
        [void]$builder.Append("`n")
        $prefix = if ($entry.Obsolete) { '#~ ' } else { '' }
        foreach ($line in $entry.Translator) { [void]$builder.Append(($(if ($line) { "# $line" } else { '#' }))).Append("`n") }
        if (!$entry.Obsolete) {
            foreach ($line in $entry.Extracted) { [void]$builder.Append("#. $line`n") }
            if ($entry.References.Count) { [void]$builder.Append('#: ').Append(($entry.References -join ' ')).Append("`n") }
        }
        if ($entry.Flags.Count) { [void]$builder.Append('#, ').Append(($entry.Flags -join ', ')).Append("`n") }
        if ($null -ne $entry.Previous -and !$entry.Obsolete) { [void]$builder.Append('#| msgid ').Append((ConvertTo-PoQuoted $entry.Previous)).Append("`n") }
        if (![string]::IsNullOrEmpty($entry.Context)) { Format-PoField $builder $prefix 'msgctxt' $entry.Context }
        Format-PoField $builder $prefix 'msgid' $entry.Id
        if ($null -ne $entry.Plural) {
            Format-PoField $builder $prefix 'msgid_plural' $entry.Plural
            $forms = @(if ($entry.Strings.Count) { $entry.Strings } else { '', '' })
            for ($i = 0; $i -lt $forms.Count; $i++) { Format-PoField $builder $prefix "msgstr[$i]" $forms[$i] }
        } else {
            Format-PoField $builder $prefix 'msgstr' $(if ($entry.Strings.Count) { $entry.Strings[0] } else { '' })
        }
    }
    $builder.ToString()
}

function Test-PoTranslated([hashtable]$Entry) {
    if ($Entry.Flags -contains 'fuzzy' -or $Entry.Strings.Count -eq 0) { return $false }
    foreach ($s in $Entry.Strings) { if ([string]::IsNullOrEmpty($s)) { return $false } }
    return $true
}

function Get-EditDistance([string]$A, [string]$B) {
    $previous = [int[]](0..$B.Length)
    for ($i = 1; $i -le $A.Length; $i++) {
        $current = [int[]]::new($B.Length + 1)
        $current[0] = $i
        for ($j = 1; $j -le $B.Length; $j++) {
            $cost = if ($A[$i - 1] -ceq $B[$j - 1]) { 0 } else { 1 }
            $current[$j] = [Math]::Min([Math]::Min($previous[$j] + 1, $current[$j - 1] + 1), $previous[$j - 1] + $cost)
        }
        $previous = $current
    }
    $previous[$B.Length]
}

# Brings a translation up to date with the template, as gettext's msgmerge does: translations of messages
# still in the template are kept, a message whose source text changed gets the old translation marked
# fuzzy (matched by similar text in the same context), and translations of messages that are gone move to
# the obsolete section at the end. Returns the new entry list.
function Merge-PoEntries {
    param([object[]]$Template, [object[]]$Existing, [int]$PluralCount)
    $byKey = @{}
    foreach ($entry in $Existing) {
        $key = Get-PoKey $entry
        if (!$byKey.ContainsKey($key) -or $byKey[$key].Obsolete) { $byKey[$key] = $entry }
    }
    $used = [System.Collections.Generic.HashSet[object]]::new()
    $merged = [System.Collections.Generic.List[hashtable]]::new()
    $unmatched = [System.Collections.Generic.List[hashtable]]::new()

    foreach ($source in $Template) {
        $entry = New-PoEntry $source.Context $source.Id $source.Plural
        $source.Extracted | ForEach-Object { $entry.Extracted.Add($_) }
        $source.References | ForEach-Object { $entry.References.Add($_) }
        $source.Flags | ForEach-Object { $entry.Flags.Add($_) }
        $count = if ($null -ne $source.Plural) { $PluralCount } else { 1 }
        $entry.Strings = [string[]]@(for ($i = 0; $i -lt $count; $i++) { '' })
        $old = $byKey[(Get-PoKey $source)]
        if ($null -ne $old -and $old.Strings.Count -eq $count) {
            [void]$used.Add($old)
            $entry.Strings = [string[]]$old.Strings
            $old.Translator | ForEach-Object { $entry.Translator.Add($_) }
            if ($old.Flags -contains 'fuzzy') { $entry.Flags.Insert(0, 'fuzzy'); $entry.Previous = $old.Previous }
            if ($null -ne $old.Plural -and $old.Plural -cne $source.Plural -and $entry.Flags -notcontains 'fuzzy') {
                $entry.Flags.Insert(0, 'fuzzy')
            }
        } else {
            $unmatched.Add($entry)
        }
        $merged.Add($entry)
    }

    # Changed source text: the most similar unused translation in the same context, if similar enough.
    foreach ($entry in $unmatched) {
        $best = $null
        $bestScore = 0.0
        foreach ($old in $Existing) {
            if ($used.Contains($old) -or !(Test-PoTranslatedOrFuzzy $old)) { continue }
            if ([string]$old.Context -cne [string]$entry.Context) { continue }
            if (($null -eq $old.Plural) -ne ($null -eq $entry.Plural)) { continue }
            $longest = [Math]::Max($old.Id.Length, $entry.Id.Length)
            if ($longest -eq 0) { continue }
            $score = 1.0 - (Get-EditDistance $old.Id $entry.Id) / $longest
            if ($score -gt $bestScore) { $best = $old; $bestScore = $score }
        }
        if ($null -ne $best -and $bestScore -ge 0.6 -and $best.Strings.Count -eq $entry.Strings.Count) {
            [void]$used.Add($best)
            $entry.Strings = [string[]]$best.Strings
            $best.Translator | ForEach-Object { $entry.Translator.Add($_) }
            $entry.Flags.Insert(0, 'fuzzy')
            $entry.Previous = $(if ($null -ne $best.Previous -and $best.Flags -contains 'fuzzy') { $best.Previous } else { $best.Id })
        }
    }

    foreach ($old in $Existing) {
        if ($used.Contains($old) -or !(Test-PoTranslatedOrFuzzy $old)) { continue }
        $old.Obsolete = $true
        $old.Extracted.Clear()
        $old.References.Clear()
        $old.Previous = $null
        $merged.Add($old)
    }
    $merged
}

function Test-PoTranslatedOrFuzzy([hashtable]$Entry) {
    foreach ($s in $Entry.Strings) { if (![string]::IsNullOrEmpty($s)) { return $true } }
    return $false
}

$script:placeholder = [regex]'(?<!\{)\{(\d+)(?:,[^}:]*)?(?::[^}]*)?\}(?!\})'
$script:tag = [regex]'<(/?[A-Za-z#][^<>]*)>'

function Get-PoPlaceholders([string]$Text) {
    [string[]]@($script:placeholder.Matches($Text) | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
}

function Get-PoTags([string]$Text) {
    [string[]]@($script:tag.Matches($Text) | ForEach-Object { $_.Value } | Sort-Object)
}

function Get-DisplayWidth([string]$Text) {
    $width = 0
    foreach ($c in $Text.ToCharArray()) { $width += $(if ([int]$c -ge 0x2E80) { 2 } else { 1 }) }
    $width
}

# Problems with the translated entries of one PO file. Returns @{ Errors = ...; Warnings = ... }.
#   Errors: a translation whose placeholders, rich-text tags, or leading and trailing white space do not
#   match its source. Warnings (when -CheckLength): a translation far wider than its source.
function Test-PoTranslations {
    param([object[]]$Entries, [string]$Name, [switch]$CheckLength)
    $errors = [System.Collections.Generic.List[string]]::new()
    $warnings = [System.Collections.Generic.List[string]]::new()
    foreach ($entry in $Entries) {
        if ($entry.Obsolete -or !(Test-PoTranslated $entry)) { continue }
        $label = "${Name}: `"$($entry.Id)`"" + $(if ($entry.Context) { " ($($entry.Context))" } else { '' })
        $sources = if ($null -ne $entry.Plural) { @($entry.Id, $entry.Plural) } else { @($entry.Id) }
        $sourcePlaceholders = [string[]]@($sources | ForEach-Object { Get-PoPlaceholders $_ } | Sort-Object -Unique)
        $sourceTags = @(Get-PoTags $entry.Id)
        $lead = [regex]::Match($entry.Id, '^\s*').Value
        $trail = [regex]::Match($entry.Id, '\s*$').Value
        $union = [System.Collections.Generic.HashSet[string]]::new()
        foreach ($translation in $entry.Strings) {
            $placeholders = @(Get-PoPlaceholders $translation)
            $placeholders | ForEach-Object { [void]$union.Add($_) }
            $extra = @($placeholders | Where-Object { $sourcePlaceholders -notcontains $_ })
            if ($extra.Count) { $errors.Add("${label}: the translation has placeholders the source does not: {$($extra -join '}, {')}") }
            if ($null -eq $entry.Plural -and $placeholders.Count -ne $sourcePlaceholders.Count) {
                $errors.Add("${label}: the translation drops placeholders; the source has {$($sourcePlaceholders -join '}, {')}")
            }
            if ((@(Get-PoTags $translation) -join ' ') -cne ($sourceTags -join ' ')) {
                $errors.Add("${label}: the translation's rich-text tags differ from the source's")
            }
            if ([regex]::Match($translation, '^\s*').Value -cne $lead -or [regex]::Match($translation, '\s*$').Value -cne $trail) {
                $errors.Add("${label}: the translation's leading or trailing white space differs from the source's")
            }
            if ($CheckLength) {
                $sourceWidth = Get-DisplayWidth $entry.Id
                $width = Get-DisplayWidth $translation
                if ($width -gt [Math]::Max($sourceWidth * 1.6, $sourceWidth + 8)) {
                    $warnings.Add("${label}: the translation is $width columns wide against the source's $sourceWidth")
                }
            }
        }
        if ($null -ne $entry.Plural) {
            $missing = @($sourcePlaceholders | Where-Object { $_ -ne '0' -and !$union.Contains($_) })
            if ($missing.Count) { $errors.Add("${label}: no plural form uses {$($missing -join '}, {')}") }
        }
    }
    @{ Errors = $errors; Warnings = $warnings }
}

Export-ModuleMember -Function New-PoEntry, Get-PoKey, Read-PoFile, ConvertTo-PoText, Get-PoPluralCount, Merge-PoEntries,
    Test-PoTranslated, Test-PoTranslations, ConvertTo-PoQuoted
