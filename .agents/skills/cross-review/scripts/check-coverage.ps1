#requires -Version 7
<#
.SYNOPSIS
核对模块划分是否覆盖全部待审文件，并列出每个模块的改动量。

.DESCRIPTION
模块清单是 <RunDir>/modules/<模块>.txt，每行一个仓库相对路径，# 开头的行忽略。
每个文件只归一个模块。别的模块也要看它时，在那边的清单里写成「+ 路径」：不算重复，也不算已分配。
给了 -Base 时，待审文件是 Base..Head 的改动文件（含删除）；不给时是 Head 里的全部文件。-Path 用来缩小范围。
Unity 的 .meta 跟着主文件走，不参与核对。有遗漏、重复或不在范围内的文件时，退出码为 1。

.EXAMPLE
pwsh -NoProfile -File check-coverage.ps1 -RunDir .review-tmp/review-2026-12-10 -Base v1.1.4 -Path Assets,Tools
#>
param(
    [Parameter(Mandatory)]
    [string]$RunDir,
    [string]$Base,
    [string]$Head = 'HEAD',
    [string[]]$Path = @()
)

$ErrorActionPreference = 'Stop'
$repo = (git -C $PSScriptRoot rev-parse --show-toplevel).Trim()
$paths = @($Path -split ',' | ForEach-Object Trim | Where-Object { $_ })

# quotepath 关掉才会原样输出中文文件名
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$git = @('-C', $repo, '-c', 'core.quotepath=false')
$lines = @{}
if ($Base) {
    $scope = @(git @git diff --numstat --no-renames $Base $Head -- @paths | ForEach-Object {
            $added, $deleted, $file = $_ -split "`t", 3
            # 二进制文件的行数是 -
            $lines[$file] = ($added -eq '-') ? 0 : [int]$added + [int]$deleted
            $file
        })
}
else { $scope = @(git @git ls-tree -r --name-only $Head -- @paths) }
if ($LASTEXITCODE -ne 0) { throw 'git 命令失败，检查 -Base、-Head 和 -Path。' }

$scope = @($scope | Where-Object { $_ -notlike '*.meta' })

$owners = @{}
$readers = @{}
$modules = foreach ($list in Get-ChildItem -LiteralPath (Join-Path $RunDir 'modules') -Filter '*.txt' | Sort-Object Name) {
    $files = @(Get-Content -LiteralPath $list.FullName -Encoding utf8 | ForEach-Object Trim | Where-Object { $_ -and -not $_.StartsWith('#') })
    $shared = @($files | Where-Object { $_ -match '^\+\s' } | ForEach-Object { $_.Substring(1).Trim() })
    $files = @($files | Where-Object { $_ -notmatch '^\+\s' })
    foreach ($file in $files) { $owners[$file] = @($owners[$file]) + $list.BaseName | Where-Object { $_ } }
    foreach ($file in $shared) { $readers[$file] = $list.BaseName }
    [pscustomobject]@{ Module = $list.BaseName; Files = $files.Count; Shared = $shared.Count; ChangedLines = [int]($files | ForEach-Object { $lines[$_] } | Measure-Object -Sum).Sum }
}
$modules | Format-Table -AutoSize | Out-String | Write-Host

$missing = @($scope | Where-Object { -not $owners.ContainsKey($_) })
$duplicated = @($owners.Keys | Where-Object { @($owners[$_]).Count -gt 1 } | Sort-Object)
$inScope = [Collections.Generic.HashSet[string]]::new([string[]]$scope)
$foreign = @(@($owners.Keys) + @($readers.Keys) | Where-Object { -not $inScope.Contains($_) } | Sort-Object -Unique)

Write-Host "待审 $($scope.Count) 个文件，已分配 $($scope.Count - $missing.Count) 个"
foreach ($file in $missing) { Write-Host "未分配  $file" }
foreach ($file in $duplicated) { Write-Host "重复    $file  ($($owners[$file] -join ', '))" }
foreach ($file in $foreign) { Write-Host "不在范围 $file" }
if ($missing -or $duplicated -or $foreign) { exit 1 }
