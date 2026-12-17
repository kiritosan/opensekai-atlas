# Regenerates the Japanese UI fonts: Assets/Game/Resources/Fonts/OpenSekaiSansJP-{Medium,Bold}.otf
#
# The game draws everything with Source Han Sans SC. In a Japanese interface the kanji and the
# full-width punctuation must take their Japanese forms, so a Japanese subset sits in front of SC there
# (docs/reference/fonts.md, docs/plans/localization.md). The subset keeps only what differs: JIS X 0208
# (both kanji levels, kana, full-width punctuation and symbols) plus half-width katakana and a few
# kana extensions. Latin, Greek and Cyrillic are left out on purpose: Source Han Sans draws them the same
# in every region, so they keep coming from the SC asset, whose atlas ships with them already baked.
#
# Source fonts: the region-specific subset OTFs of Source Han Sans (SIL OFL 1.1), from
#   https://github.com/adobe-fonts/source-han-sans/tree/release/SubsetOTF/JP
# A subset is a Modified Version under the OFL, and "Source" is a Reserved Font Name, so the output is
# renamed OpenSekai Sans JP throughout its name table and CFF names (Assets/Game/Resources/Fonts/OFL.txt).
# Requires Python 3 with fontTools (pip install fonttools).
#
#   pwsh -File Tools/subset-ui-font.ps1 -Source ~/Downloads/source-han-sans-jp
#   pwsh -File Tools/subset-ui-font.ps1 -Source D:\fonts -Python C:\Python312\python.exe

param(
    # Folder holding SourceHanSansJP-Medium.otf and SourceHanSansJP-Bold.otf as downloaded.
    [Parameter(Mandatory = $true)][string]$Source,
    # Python with fontTools installed; when empty, python3, else python.
    [string]$Python = "",
    # Extra characters to keep, e.g. a kanji outside JIS X 0208 that a translation needs.
    [string]$Charset = ""
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $repo 'Assets/Game/Resources/Fonts'
$work = Join-Path ([System.IO.Path]::GetTempPath()) ('jp-subset-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $work | Out-Null

function Add-Range([System.Text.StringBuilder]$sb, [int]$first, [int]$last) {
    for ($c = $first; $c -le $last; $c++) { [void]$sb.Append([char]::ConvertFromUtf32($c)) }
}

try {
    # JIS X 0208 is the two-byte plane of EUC-JP: rows 0xA1..0xF4, cells 0xA1..0xFE.
    [System.Text.Encoding]::RegisterProvider([System.Text.CodePagesEncodingProvider]::Instance)
    $eucJp = [System.Text.Encoding]::GetEncoding(20932)
    $sb = New-Object System.Text.StringBuilder
    for ($hi = 0xA1; $hi -le 0xF4; $hi++) {
        for ($lo = 0xA1; $lo -le 0xFE; $lo++) {
            $s = $eucJp.GetString([byte[]]@($hi, $lo))
            # Below U+2000 are Latin, Greek and Cyrillic, drawn alike in every region: SC keeps them.
            if ($s.Length -eq 1 -and $s[0] -ne [char]0xFFFD -and [int]$s[0] -ge 0x2000) { [void]$sb.Append($s) }
        }
    }
    Add-Range $sb 0xFF61 0xFF9F   # half-width katakana
    Add-Range $sb 0x3094 0x3096   # ゔゕゖ
    Add-Range $sb 0x30F7 0x30FA   # ヷヸヹヺ
    Add-Range $sb 0x31F0 0x31FF   # small katakana for Ainu
    [void]$sb.Append('〜～ゝゞヽヾ〻〳〴〵')
    if ($Charset) { [void]$sb.Append($Charset) }

    $charsetFile = Join-Path $work 'charset.txt'
    [System.IO.File]::WriteAllText($charsetFile, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
    Write-Host ("charset: {0} characters" -f $sb.Length)

    if (-not $Python) { $Python = if (Get-Command python3 -ErrorAction SilentlyContinue) { 'python3' } else { 'python' } }

    # Renames every name record and the CFF names: "Source Han Sans JP" -> "OpenSekai Sans JP".
    $rename = @'
import sys
from fontTools.ttLib import TTFont
path = sys.argv[1]
font = TTFont(path)
def renamed(text):
    return text.replace("Source Han Sans JP", "OpenSekai Sans JP").replace("SourceHanSansJP", "OpenSekaiSansJP")
for record in font["name"].names:
    text = record.toUnicode()
    record.string = renamed(text)
cff = font["CFF "].cff
cff.fontNames = [renamed(n) for n in cff.fontNames]
top = cff.topDictIndex[0]
for key in ("FullName", "FamilyName"):
    if hasattr(top, key):
        setattr(top, key, renamed(getattr(top, key)))
for fd in getattr(top, "FDArray", []) or []:
    if hasattr(fd, "FontName"):
        fd.FontName = renamed(fd.FontName)
font.save(path)
left = [r.toUnicode() for r in TTFont(path)["name"].names if "Source" in r.toUnicode() and r.nameID in (1, 3, 4, 6, 16, 17)]
if left:
    sys.exit("still named Source: " + repr(left))
'@
    $renameScript = Join-Path $work 'rename.py'
    [System.IO.File]::WriteAllText($renameScript, $rename, (New-Object System.Text.UTF8Encoding($false)))

    foreach ($weight in 'Medium', 'Bold') {
        $sourceFont = Join-Path $Source "SourceHanSansJP-$weight.otf"
        if (-not (Test-Path $sourceFont)) { throw "Source font not found: $sourceFont" }
        $output = Join-Path $outDir "OpenSekaiSansJP-$weight.otf"
        $arguments = @($sourceFont, "--text-file=$charsetFile", "--output-file=$output", '--layout-features=*',
            '--name-IDs=*', '--notdef-glyph', '--notdef-outline', '--recommended-glyphs')
        & $Python -m fontTools.subset @arguments
        if ($LASTEXITCODE -ne 0) { throw "fontTools failed on $sourceFont" }
        & $Python $renameScript $output
        if ($LASTEXITCODE -ne 0) { throw "Renaming $output failed" }
        Write-Host ("{0}: {1:N0} KB" -f $output, ((Get-Item $output).Length / 1KB))
    }
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
