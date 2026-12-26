#Requires -Version 5.1
<#
.SYNOPSIS
    Runs one code-review session for scripts/eval-code-review.mjs and writes its raw results.
.DESCRIPTION
    A thin wrapper over Invoke-EvalRun, which owns the disposable worktree, the setup commands, the
    checks and the cleanup. It adds what that runner lacks: the full transcript (stream.jsonl), a hard
    time limit, and a fixed effort level. The job file is written by the caller.
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$JobFile)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'SkillEval.psm1') -Force
$job = [System.IO.File]::ReadAllText($JobFile) | ConvertFrom-Json
$stream = Join-Path $job.outDir 'stream.jsonl'

$invoker = {
    param([string]$WorkDir, [string]$Prompt, [string[]]$ClaudeArgs)
    $promptFile = Join-Path $job.outDir 'prompt.txt'
    [System.IO.File]::WriteAllText($promptFile, $Prompt, (New-Object System.Text.UTF8Encoding($false)))
    $command = @($job.claude)
    $all = @($command | Select-Object -Skip 1) +
        @($ClaudeArgs | ForEach-Object { if ($_ -eq 'json') { 'stream-json' } else { $_ } }) +
        @('--verbose', '--effort', $job.effort, '--no-session-persistence')
    # Start-Process joins its arguments with spaces and quotes nothing itself.
    $quoted = @($all | ForEach-Object { if ($_ -match '[\s()]') { '"' + $_ + '"' } else { $_ } })
    $p = Start-Process -FilePath $command[0] -ArgumentList $quoted -WorkingDirectory $WorkDir -NoNewWindow -PassThru `
        -RedirectStandardInput $promptFile -RedirectStandardOutput $stream -RedirectStandardError (Join-Path $job.outDir 'stderr.txt')
    $null = $p.Handle   # keeps ExitCode readable after the process ends
    if (-not $p.WaitForExit([int]$job.timeoutS * 1000)) {
        taskkill /T /F /PID $p.Id 2>&1 | Out-Null
        throw "timeout: no answer within $($job.timeoutS) s"
    }
    $p.WaitForExit()
    $last = @([System.IO.File]::ReadAllLines($stream) | Where-Object { $_.Contains('"type":"result"') }) | Select-Object -Last 1
    if (-not $last) { throw "no result from claude (exit $($p.ExitCode))" }
    return $last
}

# Reviewers leave build output in the temp folder. The worktree and everything they write get a temp
# root of their own, removed afterwards; build servers would keep files in it locked.
$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('mr-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tempRoot | Out-Null
$env:TEMP = $env:TMP = $tempRoot
$env:MSBUILDDISABLENODEREUSE = '1'
$env:UseSharedCompilation = 'false'
try {
    Invoke-EvalRun -RepoRoot $job.repoRoot -SkillName $job.skill -Eval $job.eval -Config with_skill -RunIndex ([int]$job.rep) `
        -OutDir $job.outDir -Invoker $invoker -Model $job.model -MaxTurns ([int]$job.maxTurns) -Ref $job.base | Out-Null
}
finally { Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue }
