#requires -Version 7
<#
.SYNOPSIS
并行运行一轮 DeepSeek 审查员（codex -p deepseek exec），每个审查员一个独立会话。

.DESCRIPTION
输入：<RunDir>/<Round>/prompts/<审查员编号>.md，一个文件对应一名审查员。
输出：<RunDir>/<Round>/<审查员编号>.md，内容是审查员的最后一条消息。
日志：<RunDir>/<Round>/logs/<审查员编号>.jsonl 和 .err。

带 -Fresh 时新开会话，把 <RunDir>/brief.md 拼在提示词前面，并把会话 id 记到 <RunDir>/sessions/。
不带 -Fresh 时用编号找回会话继续，也就是把问题发回原审查员。找不到会话就报错，不会悄悄换人。

<RunDir>/<Round>/common.md 存在时，拼在这一轮每份提示词的前面，用来放这一轮共同的说明和输出格式。
提示词里单独成行的 {{> 文件#编号}} 会换成那份报告里该编号的原文：先找标题里带这个编号的一节（到下一个同级或
更高级的标题为止），没有就取表格里第一列是它的行。文件相对 RunDir 或仓库根目录。找不到或有歧义就报错。
展开后的提示词存到 logs/<审查员编号>.prompt.md。

已有输出的审查员会跳过，所以中断或部分失败后，用同样的参数重跑即可补齐。
审查员在只读沙箱里运行，报告由 codex 进程写盘，不经过模型的写权限。

.EXAMPLE
pwsh -NoProfile -File run-cluster.ps1 -RunDir .review-tmp/review-2026-12-10 -Round r2 -Fresh
pwsh -NoProfile -File run-cluster.ps1 -RunDir .review-tmp/review-2026-12-10 -Round r4 -Only M1-A,M3-B
#>
param(
    [Parameter(Mandatory)]
    [string]$RunDir,
    [Parameter(Mandatory)]
    [string]$Round,
    [switch]$Fresh,
    [string[]]$Only,
    [switch]$Force,
    # 只展开提示词写到 logs/，不启动审查员
    [switch]$PromptsOnly,
    [ValidateRange(1, 32)]
    [int]$MaxParallel = 8,
    [int]$TimeoutMinutes = 45,
    # 留空则用 profile 里的模型
    [string]$Model,
    # 必须显式给出：profile 没写这一项时会继承 config.toml 的全局值，可能是 low
    [ValidateSet('low', 'high', 'max')]
    [string]$Effort = 'high',
    [string]$CodexProfile = 'deepseek'
)

$ErrorActionPreference = 'Stop'

function Resolve-CodexPath {
    $command = Get-Command codex -CommandType Application, ExternalScript -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return $command.Source }

    # 桌面版把 CLI 放在应用包里，路径带版本号，每次现查
    if ($IsWindows) {
        $package = Get-AppxPackage -Name OpenAI.Codex -ErrorAction SilentlyContinue | Sort-Object { [version]$_.Version } | Select-Object -Last 1
        if ($package) {
            $path = Join-Path $package.InstallLocation 'app\resources\codex.exe'
            if (Test-Path -LiteralPath $path) { return $path }
        }
    }
    throw '找不到 codex CLI：PATH 里没有，也没有安装 Codex 桌面版。'
}

function Import-ProviderKey([string]$name) {
    $codexHome = $env:CODEX_HOME ? $env:CODEX_HOME : (Join-Path $HOME '.codex')
    $profilePath = Join-Path $codexHome "$name.config.toml"
    if (-not (Test-Path -LiteralPath $profilePath)) { throw "找不到 codex profile：$profilePath" }

    $match = Select-String -LiteralPath $profilePath -Pattern '^\s*env_key\s*=\s*"([^"]+)"' | Select-Object -First 1
    if (-not $match) { return }
    $keyName = $match.Matches[0].Groups[1].Value
    if ([Environment]::GetEnvironmentVariable($keyName)) { return }

    # 宿主进程可能早于变量设置启动，这时只有用户级变量里有
    $value = $IsWindows ? [Environment]::GetEnvironmentVariable($keyName, 'User') : $null
    if (-not $value) { throw "环境变量 $keyName 没有设置。" }
    [Environment]::SetEnvironmentVariable($keyName, $value)
}

# 取出报告里某个编号的原文，免得每轮手写脚本去拼
function Get-ReportItem([string]$file, [string]$id) {
    $path = @($runPath, $repo) | ForEach-Object { Join-Path $_ $file } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $path) { throw "引用的文件不存在：$file" }
    $lines = @(Get-Content -LiteralPath $path -Encoding utf8)
    $token = "(?<![\w-])$([regex]::Escape($id))(?![\w-])"

    $inFence = $false
    $headings = @(for ($i = 0; $i -lt $lines.Count; $i++) {
            if ($lines[$i] -match '^\s*(```|~~~)') { $inFence = -not $inFence; continue }
            if (-not $inFence -and $lines[$i] -match '^(#{1,6})\s') { [pscustomobject]@{ Line = $i; Level = $Matches[1].Length } }
        })
    $found = @($headings | Where-Object { $lines[$_.Line] -match $token })
    if ($found.Count -gt 1) { throw "$file 里有 $($found.Count) 个标题带编号 $id" }
    if ($found) {
        $next = $headings | Where-Object { $_.Line -gt $found[0].Line -and $_.Level -le $found[0].Level } | Select-Object -First 1
        $end = $next ? $next.Line - 1 : $lines.Count - 1
        $item = ($lines[$found[0].Line..$end] -join "`n").Trim()
        # 原文的标题降成粗体，免得和提示词自己的标题混在一起
        return $item -replace '(?m)^#{1,6}\s+(.+)$', '**$1**'
    }

    $rows = @($lines | Where-Object { $_ -match '^\|([^|]*)\|' -and $Matches[1] -match $token })
    if (-not $rows) { throw "$file 里没有编号 $id" }
    return $rows -join "`n"
}

function Expand-Prompt([string]$text) {
    [regex]::Replace($text, '(?m)^\{\{>\s*([^#\r\n]+?)#([^}\r\n]+?)\s*\}\}[ \t]*(?=\r?$)',
        { param($match) Get-ReportItem $match.Groups[1].Value $match.Groups[2].Value })
}

$repo = (git -C $PSScriptRoot rev-parse --show-toplevel).Trim()
$runPath = (Resolve-Path -LiteralPath $RunDir).Path
$roundPath = Join-Path $runPath $Round
$promptPath = Join-Path $roundPath 'prompts'
$logPath = Join-Path $roundPath 'logs'
$sessionPath = Join-Path $runPath 'sessions'
if (-not (Test-Path -LiteralPath $promptPath)) { throw "没有提示词目录：$promptPath" }
New-Item -ItemType Directory -Force $logPath, $sessionPath | Out-Null

$names = @(Get-ChildItem -LiteralPath $promptPath -Filter '*.md' | ForEach-Object BaseName | Sort-Object)
if ($Only) {
    # pwsh -File 会把 A,B 当成一个字符串传进来
    $wanted = @($Only -split ',' | ForEach-Object Trim | Where-Object { $_ })
    $unknown = @($wanted | Where-Object { $_ -notin $names })
    if ($unknown) { throw "没有对应的提示词：$($unknown -join ', ')" }
    $names = $wanted
}
if (-not $names) { throw "提示词目录是空的：$promptPath" }

$brief = ''
if ($Fresh) {
    $briefPath = Join-Path $runPath 'brief.md'
    if (-not (Test-Path -LiteralPath $briefPath)) { throw "没有共用简报：$briefPath" }
    $brief = (Get-Content -LiteralPath $briefPath -Raw -Encoding utf8) + "`n`n---`n`n"
}

$commonPath = Join-Path $roundPath 'common.md'
if (Test-Path -LiteralPath $commonPath) { $brief += (Get-Content -LiteralPath $commonPath -Raw -Encoding utf8) + "`n`n" }

$jobs = foreach ($name in $names) {
    $output = Join-Path $roundPath "$name.md"
    if ((Test-Path -LiteralPath $output) -and -not $Force) {
        Write-Host "跳过 $name：已有输出"
        continue
    }
    $sessionFile = Join-Path $sessionPath "$name.txt"
    $sessionId = $null
    if (-not $Fresh) {
        if (-not (Test-Path -LiteralPath $sessionFile)) { throw "$name 没有可以继续的会话。新审查员请加 -Fresh 单独跑。" }
        $sessionId = (Get-Content -LiteralPath $sessionFile -Raw).Trim()
    }
    [pscustomobject]@{
        Name        = $name
        Prompt      = Expand-Prompt ($brief + (Get-Content -LiteralPath (Join-Path $promptPath "$name.md") -Raw -Encoding utf8))
        Output      = $output
        SessionFile = $sessionFile
        SessionId   = $sessionId
    }
}
if (-not $jobs) { Write-Host '没有需要运行的审查员。'; exit 0 }
# 只认含中文的占位符，逐字粘贴的代码里可能本来就有 {{
$unfilled = @($jobs | Where-Object { $_.Prompt -match '\{\{[^{}]*\p{IsCJKUnifiedIdeographs}[^{}]*\}\}' })
if ($unfilled) { throw "提示词或简报里还有没填的 {{占位符}}：$($unfilled.Name -join ', ')" }

foreach ($job in $jobs) { Set-Content -LiteralPath (Join-Path $logPath "$($job.Name).prompt.md") -Value $job.Prompt -Encoding utf8 }
if ($PromptsOnly) { Write-Host "只展开提示词，在 $logPath"; exit 0 }

Import-ProviderKey $CodexProfile
$codex = Resolve-CodexPath

$arguments = @(
    '-p', $CodexProfile
    '-s', 'read-only'
    '-C', $repo
    '-c', 'approval_policy="never"'
    '-c', "model_reasoning_effort=`"$Effort`""
    '-c', 'notify=[]'
    '-c', 'mcp_servers.node_repl.enabled=false'
    '--disable', 'plugins'
    '--disable', 'apps'
)
if ($Model) { $arguments += @('-m', $Model) }

Write-Host "启动 $(@($jobs).Count) 名审查员，并发 $MaxParallel，推理强度 $Effort，单个上限 $TimeoutMinutes 分钟"

$results = $jobs | ForEach-Object -ThrottleLimit $MaxParallel -Parallel {
    $job = $_
    $lastMessage = Join-Path $using:logPath "$($job.Name).last.md"
    $eventLog = Join-Path $using:logPath "$($job.Name).jsonl"
    $errorLog = Join-Path $using:logPath "$($job.Name).err"
    Remove-Item -LiteralPath $lastMessage -ErrorAction SilentlyContinue

    $start = [Diagnostics.ProcessStartInfo]::new($using:codex)
    foreach ($argument in $using:arguments) { $start.ArgumentList.Add($argument) }
    $start.ArgumentList.Add('exec')
    if ($job.SessionId) { $start.ArgumentList.Add('resume'); $start.ArgumentList.Add($job.SessionId) }
    foreach ($argument in '--json', '-o', $lastMessage, '-') { $start.ArgumentList.Add($argument) }
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardInputEncoding = [Text.UTF8Encoding]::new($false)

    $watch = [Diagnostics.Stopwatch]::StartNew()
    $status = 'failed'
    $process = $null
    # 直接拷贝字节流，运行中就能看日志
    $stdout = [IO.FileStream]::new($eventLog, 'Create', 'Write', 'ReadWrite', 1)
    $stderr = [IO.FileStream]::new($errorLog, 'Create', 'Write', 'ReadWrite', 1)
    try {
        $process = [Diagnostics.Process]::Start($start)
        $copyOut = $process.StandardOutput.BaseStream.CopyToAsync($stdout)
        $copyErr = $process.StandardError.BaseStream.CopyToAsync($stderr)
        $process.StandardInput.Write($job.Prompt)
        $process.StandardInput.Close()
        if ($process.WaitForExit($using:TimeoutMinutes * 60000)) {
            [Threading.Tasks.Task]::WaitAll($copyOut, $copyErr)
            if ($process.ExitCode -eq 0) { $status = 'ok' }
        }
        else { $status = 'timeout' }
    }
    finally {
        if ($process -and -not $process.HasExited) { $process.Kill($true); $process.WaitForExit() }
        $stdout.Dispose()
        $stderr.Dispose()
    }

    $tokens = 0
    $sessionId = $null
    $failure = $null
    foreach ($line in [IO.File]::ReadLines($eventLog)) {
        # 超时被杀时最后一行可能不完整
        try { $record = $line | ConvertFrom-Json } catch { continue }
        switch ($record.type) {
            'thread.started' { $sessionId = $record.thread_id }
            'turn.completed' { $tokens = $record.usage.input_tokens + $record.usage.output_tokens }
            'turn.failed' { $failure = $record.error.message }
            'error' { $failure = $record.message }
        }
    }

    $hasReport = (Test-Path -LiteralPath $lastMessage) -and (Get-Item -LiteralPath $lastMessage).Length -gt 0
    if ($status -eq 'ok' -and -not $hasReport) { $status = 'empty' }
    if ($status -eq 'ok') {
        Move-Item -LiteralPath $lastMessage -Destination $job.Output -Force
        # 只记成功的会话：失败后重跑会从头开始，不会接在半截会话后面
        if (-not $job.SessionId) { Set-Content -LiteralPath $job.SessionFile -Value $sessionId }
    }

    $minutes = [Math]::Round($watch.Elapsed.TotalMinutes, 1)
    Write-Host "$status  $($job.Name)  $minutes 分钟$($status -ne 'ok' -and $failure ? "  $failure" : '')"
    [pscustomobject]@{ Reviewer = $job.Name; Status = $status; Minutes = $minutes; SessionTokens = $tokens; Session = $job.SessionId ? 'resumed' : 'new' }
}

$results | Sort-Object Reviewer | Format-Table -AutoSize | Out-String | Write-Host
$failed = @($results | Where-Object Status -ne 'ok')
if ($failed) {
    Write-Host "未完成：$($failed.Reviewer -join ', ')。日志在 $logPath，用同样的参数重跑会只补这些。"
    exit 1
}
Write-Host "全部完成，报告在 $roundPath"
