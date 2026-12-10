$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (!(Test-Path -LiteralPath (Join-Path $project 'Assets/Live2D/Cubism/Live2D.Cubism.asmdef'))) {
    throw '请先将 Cubism SDK for Unity 的 URP 版本导入 Assets/Live2D。'
}
$target = Join-Path $project 'Assets/LocalLive2D'
New-Item -Path $target -ItemType Directory -Force | Out-Null
foreach ($file in @('CubismCompanionPlayer.cs', 'CubismPackCompanionLoader.cs')) {
    $source = Join-Path $PSScriptRoot "Live2D/$file"
    Copy-Item -LiteralPath $source -Destination (Join-Path $target $file)
}
