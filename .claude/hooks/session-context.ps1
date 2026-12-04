#Requires -Version 5.1
<#
.SYNOPSIS
    SessionStart hook: prints where the active ticket stands, read from disk.
.DESCRIPTION
    Wired in .claude/settings.json for startup, resume, clear and compact. Claude Code adds stdout to
    the session's context, so after a compaction the agent still sees which ticket is open and its
    first unchecked step and task. That makes the "resume at the first unchecked step" rule work
    without the agent having to remember to look.

    It prints, it never decides: every line is read off the filesystem now, nothing here is a
    judgement that can go stale. Tickets come from the branch name and from
    .agent/state/current.json. A ticket that is completed or abandoned, or does not exist, prints
    nothing. Output is capped at 600 UTF-8 bytes. Never fails the session: any error prints nothing
    and exits 0.

    MANGO_SESSION_CONTEXT=off silences it; the skill eval runner sets this so eval sessions stay
    hermetic. ASCII-only source: Windows PowerShell 5.1 reads BOM-less files as ANSI.
#>
$ErrorActionPreference = 'Stop'
$MaxBytes = 600

function Get-RepoRoot {
    if ($env:CLAUDE_PROJECT_DIR -and (Test-Path -LiteralPath $env:CLAUDE_PROJECT_DIR)) { return $env:CLAUDE_PROJECT_DIR }
    return (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
}

function Get-BranchName([string]$Root) {
    try {
        # symbolic-ref works on an unborn branch and prints nothing for a detached HEAD.
        $b = (& git -C $Root symbolic-ref --short -q HEAD 2>$null | Out-String).Trim()
        if ($LASTEXITCODE -eq 0 -and $b) { return $b }
    }
    catch { }
    return $null
}

function Get-TicketIdFromBranch([string]$Branch, [string[]]$Ids) {
    if (-not $Branch) { return $null }
    $best = $null
    foreach ($id in $Ids) {
        if ($Branch -match ('(?i)(^|[/_-])' + [regex]::Escape($id) + '($|[/_-])')) {
            if (-not $best -or $id.Length -gt $best.Length) { $best = $id }
        }
    }
    return $best
}

# Never throws: a broken current.json must not hide the branch ticket.
function Get-ActiveTicketId([string]$Root) {
    try {
        $path = Join-Path $Root '.agent/state/current.json'
        if (-not (Test-Path -LiteralPath $path)) { return $null }
        $j = [System.IO.File]::ReadAllText($path) | ConvertFrom-Json
        if ($null -eq $j) { return $null }
        $p = $j.PSObject.Properties['activeTicketId']
        if ($p -and $p.Value) { return [string]$p.Value }
    }
    catch { }
    return $null
}

function Remove-Markdown([string]$Text) { return ($Text -replace '\*\*', '' -replace '`', '').Trim() }

function Read-Ticket([string]$Path, [string]$Id) {
    $lines = [System.IO.File]::ReadAllLines($Path, [System.Text.Encoding]::UTF8)
    $front = @{}
    $i = 0
    if ($lines.Count -gt 0 -and $lines[0].Trim() -eq '---') {
        for ($i = 1; $i -lt $lines.Count; $i++) {
            if ($lines[$i].Trim() -eq '---') { $i++; break }
            if ($lines[$i] -match '^([A-Za-z]+):\s*(.*)$') { $front[$Matches[1]] = $Matches[2].Trim() }
        }
    }
    $title = ''
    $step = $null; $task = $null; $inSteps = $false
    for (; $i -lt $lines.Count; $i++) {
        $l = $lines[$i]
        if (-not $title -and $l -match '^# (.+)$') {
            $title = $Matches[1].Trim()
            $title = ($title -replace ('^' + [regex]::Escape($Id) + '\s*[^\w\s]+\s+'), '').Trim()
            continue
        }
        if ($l -match '^## ') { $inSteps = ($l.Trim() -eq '## Steps'); if ($step -and -not $inSteps) { break }; continue }
        if (-not $inSteps) { continue }
        if ($null -eq $step) {
            if ($l -match '^- \[ \] (.+)$') { $step = Remove-Markdown $Matches[1] }
        }
        elseif ($l -match '^- \[') { break }
        elseif ($l -match '^\s+- \[ \] (.+)$') { $task = Remove-Markdown $Matches[1]; break }
    }
    [pscustomobject]@{ Kind = $front['kind']; Status = $front['status']; Title = $title; Step = $step; Task = $task }
}

function Limit-Text([string]$Text, [int]$Max) {
    if ($Text.Length -le $Max) { return $Text }
    $cut = $Text.Substring(0, $Max - 3)
    # Never end on half of a surrogate pair (an emoji): UTF-8 would write it as U+FFFD.
    if ([char]::IsHighSurrogate($cut[$cut.Length - 1])) { $cut = $cut.Substring(0, $cut.Length - 1) }
    return $cut + '...'
}

function Limit-Utf8([string]$Text, [int]$MaxBytes) {
    $enc = New-Object System.Text.UTF8Encoding($false)
    if ($enc.GetByteCount($Text) -le $MaxBytes) { return $Text }
    $cut = $Text
    while ($cut.Length -gt 0 -and $enc.GetByteCount($cut + '...') -gt $MaxBytes) { $cut = $cut.Substring(0, $cut.Length - 1) }
    if ($cut.Length -gt 0 -and [char]::IsHighSurrogate($cut[$cut.Length - 1])) { $cut = $cut.Substring(0, $cut.Length - 1) }
    return $cut + '...'
}

try {
    if ($env:MANGO_SESSION_CONTEXT -eq 'off') { exit 0 }
    $root = Get-RepoRoot
    $ticketsDir = Join-Path $root '.agent/tickets'
    if (-not (Test-Path -LiteralPath $ticketsDir)) { exit 0 }
    $ids = @(Get-ChildItem -LiteralPath $ticketsDir -Directory | Where-Object { -not $_.Name.StartsWith('_') } | ForEach-Object { $_.Name })
    $branch = Get-BranchName $root

    $sources = [ordered]@{}
    $fromBranch = Get-TicketIdFromBranch $branch $ids
    if ($fromBranch) { $sources[$fromBranch] = @("branch $branch") }
    $active = Get-ActiveTicketId $root
    if ($active) {
        if ($sources.Contains($active)) { $sources[$active] += '.agent/state/current.json' }
        else { $sources[$active] = @('.agent/state/current.json') }
    }

    $blocks = @()
    foreach ($id in $sources.Keys) {
        $rel = ".agent/tickets/$id/ticket.md"
        $path = Join-Path $root $rel
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        $t = Read-Ticket $path $id
        if (@('completed', 'abandoned') -contains $t.Status) { continue }
        $next = 'none (every step is checked)'
        if ($t.Step) {
            $next = Limit-Text $t.Step 80
            if ($t.Task) { $next += ' > ' + (Limit-Text $t.Task 120) }
        }
        if ($blocks.Count -eq 0) {
            $blocks += (@(
                    ('Ticket {0} ({1}, {2}): {3}' -f $id, $t.Kind, $t.Status, (Limit-Text $t.Title 100)),
                    ('  Named by: ' + ($sources[$id] -join '; ')),
                    ('  First unchecked: ' + $next),
                    ('  File: ' + $rel)
                ) -join "`n")
        }
        else {
            # A second open ticket gets one line, so the cap never cuts the first one.
            $blocks += ('Also open: {0} ({1}, {2}): {3}; named by {4}; first unchecked: {5}' -f $id, $t.Kind, $t.Status, (Limit-Text $t.Title 60), ($sources[$id] -join '; '), $next)
        }
    }
    if ($blocks.Count -eq 0) { exit 0 }

    $text = Limit-Utf8 (($blocks -join "`n") + "`n") $MaxBytes
    $bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes($text)
    $out = [Console]::OpenStandardOutput()
    $out.Write($bytes, 0, $bytes.Length)
    $out.Flush()
}
catch { }
exit 0
