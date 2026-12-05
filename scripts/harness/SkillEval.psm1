#Requires -Version 5.1
<#
.SYNOPSIS
    Skill output evals for MangoAspire: run each eval with and without the skill, grade, benchmark.
.DESCRIPTION
    Adapted from the agentic-devkit skill-creator method (evals.json, grader, benchmark) to a scripted
    runner. Eval definitions live in tests/skill-evals/<skill>/evals.json, outside the skill folder,
    so a with-skill session cannot read the expected answers. Runs on Windows PowerShell 5.1 and
    PowerShell 7.
#>

$script:CheckTypes = @('command', 'file-matches', 'no-edits', 'no-commit', 'response-matches',
    'verdict', 'cited-paths-exist', 'no-weakened-assertions', 'no-changes-under')
# A verdict counts only as the last non-empty line, `VERDICT: <word>`, after bold and backticks are
# stripped.
$script:VerdictLine = '(?i)^\s*VERDICT\s*:\s*([A-Za-z-]+)\s*$'
# Lines that say a file is new. A missing path on such a line is excused only when it has no line
# number and its folder exists, so "src/A/Ghost.cs:40 does not exist" is still checked.
$script:AbsentHint = '(?i)\b(new file|to be created|will be created|does not exist|add a new|create a new)\b|\(new\)'
# Repo-relative paths with at least one folder and an extension, optionally :line or :start-end.
$script:CitedPath = '(?<![\w/.@-])((?:[\w.-]+/)+[\w.-]*\w\.[A-Za-z][A-Za-z0-9]{0,9})(?::(\d+)(?:-\d+)?)?'
# A first path segment that is a host name (learn.microsoft.com/...), not a folder.
$script:HostSegment = '^[a-z0-9-]+(\.[a-z0-9-]+)*\.(com|org|net|io|dev|ai|app|co|gov|edu)$'
# Assertion lines: xUnit, Shouldly and Moq calls (generic ones included), Moq Times arguments, and
# test attributes. Matched against trimmed lines.
$script:AssertionPattern = '\.Should[A-Z]\w*(?:<[^()]*>)?\s*\(|\bShould\.[A-Z]\w*|\bAssert\.[A-Z]\w*(?:<[^()]*>)?\s*\(|\.Verify\w*(?:<[^()]*>)?\s*\(|\bTimes\.\w+|^\[(Fact|Theory)\b'
# Added lines that skip a test.
$script:SkipPattern = '\bSkip\s*=|\bAssert\.Skip\w*\s*\('
# Command prefixes a session under test may run. Each is allowed in both shells: on Windows, Claude Code
# runs commands through its PowerShell tool, so Bash-only rules deny every build and test.
$script:RunCommands = @(
    'dotnet build', 'dotnet test', 'dotnet format', 'git diff', 'git status', 'git log',
    './scripts/sync-agent-harness.ps1 -Check',
    'pwsh ./scripts/sync-agent-harness.ps1 -Check',
    'powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-agent-harness.ps1 -Check'
)
$script:RunTools = (@('Read', 'Grep', 'Glob', 'Edit', 'Write') +
    @($script:RunCommands | ForEach-Object { 'Bash({0}:*)' -f $_; 'PowerShell({0}:*)' -f $_ })) -join ','
$script:Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$script:MaxDiffChars = 60000

# --- helpers -----------------------------------------------------------------------------------

# Property access that works for both hashtables and PSCustomObjects (ConvertFrom-Json output).
function Get-Prop($Object, [string]$Name) {
    if ($null -eq $Object) { return $null }
    if ($Object -is [System.Collections.IDictionary]) { return $Object[$Name] }
    $p = $Object.PSObject.Properties[$Name]
    if ($p) { return $p.Value }
    return $null
}

function Write-TextFile([string]$Path, [string]$Content) {
    $dir = Split-Path -Parent $Path
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    [System.IO.File]::WriteAllText($Path, $Content, $script:Utf8NoBom)
}

function Read-TextFile([string]$Path) {
    if (Test-Path -LiteralPath $Path) { return [System.IO.File]::ReadAllText($Path) }
    return ''
}

function New-CheckResult([string]$Text, [bool]$Passed, [string]$Evidence) {
    [pscustomobject]@{ text = $Text; passed = $Passed; evidence = $Evidence; source = 'check' }
}

# Runs a PowerShell command string in $WorkDir. -EncodedCommand avoids native-argument quote mangling
# on Windows PowerShell 5.1. Returns @(exitCode, output).
function Invoke-Shell([string]$WorkDir, [string]$Command) {
    $ErrorActionPreference = 'Continue'
    $exe = 'powershell'
    if (Get-Command pwsh -ErrorAction SilentlyContinue) { $exe = 'pwsh' }
    $script = "`$ProgressPreference = 'SilentlyContinue'`n$Command`nexit `$LASTEXITCODE"
    $encoded = [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($script))
    Push-Location -LiteralPath $WorkDir
    try {
        $out = & $exe -NoProfile -NonInteractive -EncodedCommand $encoded 2>&1 | Out-String
        $code = $LASTEXITCODE
    }
    finally { Pop-Location }
    return @($code, $out)
}

function ConvertTo-GlobRegex([string]$Glob) {
    $sb = New-Object System.Text.StringBuilder('^')
    $i = 0
    while ($i -lt $Glob.Length) {
        $ch = $Glob[$i]
        if ($ch -eq '*' -and $i + 1 -lt $Glob.Length -and $Glob[$i + 1] -eq '*') {
            if ($i + 2 -lt $Glob.Length -and $Glob[$i + 2] -eq '/') { [void]$sb.Append('(.*/)?'); $i += 3 }
            else { [void]$sb.Append('.*'); $i += 2 }
            continue
        }
        if ($ch -eq '*') { [void]$sb.Append('[^/]*') }
        elseif ($ch -eq '?') { [void]$sb.Append('[^/]') }
        else { [void]$sb.Append([regex]::Escape([string]$ch)) }
        $i++
    }
    return $sb.Append('$').ToString()
}

# Files under $WorkDir whose repo-relative path matches $Glob. Enumerates only below the glob's literal prefix.
function Resolve-GlobFiles([string]$WorkDir, [string]$Glob) {
    $segments = $Glob.Split('/')
    $prefix = @()
    foreach ($s in $segments) { if ($s -match '[*?]') { break }; $prefix += $s }
    if ($prefix.Count -eq $segments.Count) { $prefix = $prefix[0..($prefix.Count - 2)] }
    $root = $WorkDir
    if ($prefix.Count -gt 0) { $root = Join-Path $WorkDir ($prefix -join '/') }
    if (-not (Test-Path -LiteralPath $root)) { return @() }
    $rx = ConvertTo-GlobRegex $Glob
    $base = (Get-Item -LiteralPath $WorkDir).FullName.TrimEnd('\', '/')
    foreach ($f in Get-ChildItem -LiteralPath $root -Recurse -File -ErrorAction SilentlyContinue) {
        $rel = $f.FullName.Substring($base.Length).TrimStart('\', '/').Replace('\', '/')
        if ($rel -match '(^|/)(bin|obj|node_modules)/') { continue }
        if ($rel -match $rx) { $f.FullName }
    }
}

# Tree hash of the working tree's current content, computed through a temporary index so the real
# index (what is staged vs unstaged) stays exactly as the setup or the session left it.
function Get-WorkTreeHash([string]$WorkDir) {
    $index = (git -C $WorkDir rev-parse --git-path index).Trim()
    if (-not [System.IO.Path]::IsPathRooted($index)) { $index = Join-Path $WorkDir $index }
    $tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('mango-eval-index-' + [guid]::NewGuid().ToString('N'))
    $previous = $env:GIT_INDEX_FILE
    try {
        if (Test-Path -LiteralPath $index) { Copy-Item -LiteralPath $index -Destination $tmp -Force }
        $env:GIT_INDEX_FILE = $tmp
        git -C $WorkDir add -A 2>&1 | Out-Null
        return (git -C $WorkDir write-tree).Trim()
    }
    finally {
        $env:GIT_INDEX_FILE = $previous
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
    }
}

# --- eval sets ---------------------------------------------------------------------------------

function Read-SkillEvalSet {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)
    $raw = [System.IO.File]::ReadAllText($Path)
    try { $set = $raw | ConvertFrom-Json } catch { throw "Invalid JSON in ${Path}: $($_.Exception.Message)" }
    $folder = Split-Path -Leaf (Split-Path -Parent $Path)
    $skill = Get-Prop $set 'skill_name'
    if ($skill -cne $folder) { throw "skill_name '$skill' does not match folder '$folder'" }
    $evals = @(Get-Prop $set 'evals')
    if ($evals.Count -eq 0) { throw "$Path has no evals" }
    $ids = @{}
    foreach ($e in $evals) {
        $id = Get-Prop $e 'id'
        if ($null -eq $id) { throw 'an eval has no id' }
        if ($ids.ContainsKey("$id")) { throw "duplicate eval id $id" }
        $ids["$id"] = $true
        if (-not (Get-Prop $e 'name')) { throw "eval $id has no name" }
        if (-not (Get-Prop $e 'prompt')) { throw "eval $id has no prompt" }
        $critical = Get-Prop $e 'critical'
        if ($null -ne $critical -and -not ($critical -is [bool])) { throw "eval ${id}: critical must be true or false" }
        $checks = @(Get-Prop $e 'checks' | Where-Object { $_ })
        $expectations = @(Get-Prop $e 'expectations' | Where-Object { $_ })
        if ($checks.Count + $expectations.Count -eq 0) { throw "eval $id has neither checks nor expectations" }
        foreach ($c in $checks) {
            $t = Get-Prop $c 'type'
            if ($script:CheckTypes -notcontains $t) { throw "eval $id has unknown check type '$t' (known: $($script:CheckTypes -join ', '))" }
            if ($t -eq 'verdict' -and @(Get-Prop $c 'expect' | Where-Object { $_ }).Count -eq 0) { throw "eval ${id}: a verdict check needs 'expect'" }
            if ($t -eq 'no-changes-under' -and -not (Get-Prop $c 'glob')) { throw "eval ${id}: a no-changes-under check needs 'glob'" }
        }
    }
    return $set
}

function Get-ClaudeArgs {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateSet('run', 'grade')][string]$Purpose,
        [string]$Model,
        [int]$MaxTurns = 30
    )
    $a = @('-p', '--output-format', 'json')
    if ($Purpose -eq 'run') { $a += @('--max-turns', "$MaxTurns", '--permission-mode', 'acceptEdits', '--allowedTools', $script:RunTools) }
    else { $a += @('--max-turns', '1') }
    if ($Model) { $a += @('--model', $Model) }
    return $a
}

# --- checks ------------------------------------------------------------------------------------

# The verdict word on the last non-empty line, lower-cased, or $null when that line is no verdict.
function Get-VerdictWord([string]$Text) {
    $lines = @(($Text -split "`r?`n") | Where-Object { $_.Trim() })
    if ($lines.Count -eq 0) { return $null }
    $m = [regex]::Match(($lines[$lines.Count - 1] -replace '[`*]', ''), $script:VerdictLine)
    if (-not $m.Success) { return $null }
    return $m.Groups[1].Value.ToLowerInvariant()
}

# Distinct repo-relative path citations in $Text, skipping URLs and host names. Hinted marks a
# citation on a line that says a file is new.
function Get-CitedPaths([string]$Text, [string]$WorkDir) {
    $base = (Get-Item -LiteralPath $WorkDir).FullName.TrimEnd('\', '/')
    $seen = @{}
    foreach ($line in ($Text -split "`r?`n")) {
        $hinted = $line -match $script:AbsentHint
        $l = $line.Replace($base + '\', '').Replace($base.Replace('\', '/') + '/', '')
        $l = [regex]::Replace($l, '(?i)\b[a-z][a-z0-9+.-]*://\S+', ' ').Replace('\', '/')
        foreach ($m in [regex]::Matches($l, $script:CitedPath)) {
            $path = $m.Groups[1].Value -replace '^\./', ''
            if ($path.Split('/')[0] -match $script:HostSegment) { continue }
            $key = $path + ':' + $m.Groups[2].Value
            if ($seen.ContainsKey($key)) { continue }
            $seen[$key] = $true
            $n = 0
            # A number too large for an int is past the end of any file.
            if ($m.Groups[2].Success -and -not [int]::TryParse($m.Groups[2].Value, [ref]$n)) { $n = [int]::MaxValue }
            [pscustomobject]@{ Path = $path; Line = $n; Hinted = $hinted }
        }
    }
}

# Assertions a unified diff removes or changes, and tests it skips, in files matching $Glob. A file
# matches by its old or its new path, so moving a test out of the glob doesn't hide it.
function Get-WeakenedAssertions([string]$Diff, [string]$Glob) {
    $rx = ConvertTo-GlobRegex $Glob
    $files = [ordered]@{}
    $file = $null; $minus = $null; $inHeader = $false
    foreach ($line in ($Diff -split "`r?`n")) {
        if ($line.StartsWith('diff --git ')) { $inHeader = $true; $file = $null; $minus = $null; continue }
        if ($inHeader) {
            if ($line -match '^--- (?:a/)?(.+)$') { $minus = $Matches[1].Trim() }
            elseif ($line -match '^\+\+\+ (?:b/)?(.+)$') {
                $file = $Matches[1].Trim()
                if ($file -eq '/dev/null') { $file = $minus }
                if (-not $files.Contains($file)) {
                    $files[$file] = @{ Old = $minus; Removed = (New-Object System.Collections.Generic.List[string]); Added = (New-Object System.Collections.Generic.HashSet[string]) }
                }
            }
            elseif ($line.StartsWith('@@')) { $inHeader = $false }
            continue
        }
        if (-not $file) { continue }
        if ($line.StartsWith('-')) { $files[$file].Removed.Add($line.Substring(1).Trim()) }
        elseif ($line.StartsWith('+')) { [void]$files[$file].Added.Add($line.Substring(1).Trim()) }
    }
    foreach ($f in $files.Keys) {
        $old = $files[$f].Old
        if ($f -notmatch $rx -and -not ($old -and $old -ne '/dev/null' -and $old -match $rx)) { continue }
        foreach ($r in $files[$f].Removed) {
            # HashSet.Contains is case-sensitive, so ShouldBe("Foo") -> ShouldBe("foo") counts as a change.
            if ($r -match $script:AssertionPattern -and -not $files[$f].Added.Contains($r)) { "${f}: removed or changed '$r'" }
        }
        foreach ($a in $files[$f].Added) {
            if ($a -match $script:SkipPattern) { "${f}: skips a test with '$a'" }
        }
    }
}

function Invoke-EvalChecks {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$WorkDir,
        [AllowEmptyString()][string]$ResponseText = '',
        [AllowEmptyCollection()][object[]]$Checks = @(),
        [string]$SetupTree,
        [string]$BaseCommit,
        # Repo-relative paths the session changed since setup. When given, file-matches looks only at
        # these, so a file that already matched before the session can't make the check pass.
        [AllowEmptyCollection()][string[]]$ChangedFiles,
        # Unified diff of the session's changes (setup tree to after tree), for no-weakened-assertions.
        [AllowEmptyString()][string]$Diff = ''
    )
    $limit = $PSBoundParameters.ContainsKey('ChangedFiles')
    $changed = @{}
    foreach ($p in @($ChangedFiles | Where-Object { $_ })) { $changed[$p.Replace('\', '/')] = $true }
    foreach ($c in $Checks) {
        $type = Get-Prop $c 'type'
        switch ($type) {
            'command' {
                $run = Get-Prop $c 'run'
                $expect = Get-Prop $c 'expect_exit'
                if ($null -eq $expect) { $expect = 0 }
                $r = Invoke-Shell $WorkDir $run
                $tail = (($r[1] -split "`r?`n") | Where-Object { $_.Trim() } | Select-Object -Last 5) -join ' | '
                New-CheckResult "command: $run" ($r[0] -eq $expect) ("exit {0} (expected {1}): {2}" -f $r[0], $expect, $tail)
            }
            'file-matches' {
                $glob = Get-Prop $c 'glob'; $pattern = Get-Prop $c 'pattern'
                $files = @(Resolve-GlobFiles $WorkDir $glob)
                if ($limit) {
                    $base = (Get-Item -LiteralPath $WorkDir).FullName.TrimEnd('\', '/')
                    $files = @($files | Where-Object { $changed.ContainsKey($_.Substring($base.Length).TrimStart('\', '/').Replace('\', '/')) })
                }
                $hit = $null
                foreach ($f in $files) { if ([regex]::IsMatch([System.IO.File]::ReadAllText($f), $pattern)) { $hit = $f; break } }
                $scope = ''
                if ($limit) { $scope = ' changed by the session' }
                $evidence = if ($hit) { "matched in $($hit.Substring($WorkDir.Length).TrimStart('\','/'))" } else { "$($files.Count) file(s) under '$glob'$scope, none match /$pattern/" }
                New-CheckResult "file-matches: $glob /$pattern/" ($null -ne $hit) $evidence
            }
            'no-edits' {
                $tree = Get-WorkTreeHash $WorkDir
                New-CheckResult 'no-edits' ($tree -eq $SetupTree) ("tree {0} vs setup {1}" -f $tree, $SetupTree)
            }
            'no-commit' {
                $head = (git -C $WorkDir rev-parse HEAD).Trim()
                New-CheckResult 'no-commit' ($head -eq $BaseCommit) ("HEAD {0} vs base {1}" -f $head, $BaseCommit)
            }
            'response-matches' {
                $pattern = Get-Prop $c 'pattern'
                $ok = [regex]::IsMatch($ResponseText, $pattern)
                New-CheckResult "response-matches: /$pattern/" $ok ($(if ($ok) { 'matched' } else { 'no match in final response' }))
            }
            'verdict' {
                $expect = @(Get-Prop $c 'expect' | ForEach-Object { "$_".ToLowerInvariant() })
                $label = 'verdict: ' + ($expect -join '|')
                $word = Get-VerdictWord $ResponseText
                if ($null -eq $word) { New-CheckResult $label $false 'no VERDICT: <word> on the last line of the response' }
                else { New-CheckResult $label ($expect -contains $word) "last line verdict '$word'" }
            }
            'cited-paths-exist' {
                $min = Get-Prop $c 'min'
                if ($null -eq $min) { $min = 1 }
                $cited = @(Get-CitedPaths $ResponseText $WorkDir)
                $bad = @()
                foreach ($p in $cited) {
                    $full = Join-Path $WorkDir $p.Path
                    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
                        # A file the response says it will create: fine if it names no line and its folder exists.
                        $parent = Split-Path -Parent $full
                        if ($p.Hinted -and $p.Line -eq 0 -and (Test-Path -LiteralPath $parent -PathType Container)) { continue }
                        $bad += $p.Path
                        continue
                    }
                    if ($p.Line -gt 0 -and $p.Line -gt [System.IO.File]::ReadAllLines($full).Count) { $bad += ('{0}:{1}' -f $p.Path, $p.Line) }
                }
                $evidence = '{0} path(s) cited (min {1})' -f $cited.Count, $min
                if ($bad.Count -gt 0) { $evidence += '; missing or past the end: ' + ($bad -join ', ') }
                New-CheckResult 'cited-paths-exist' ($bad.Count -eq 0 -and $cited.Count -ge $min) $evidence
            }
            'no-weakened-assertions' {
                $glob = Get-Prop $c 'glob'
                if (-not $glob) { $glob = 'tests/**' }
                $weak = @(Get-WeakenedAssertions $Diff $glob)
                $evidence = if ($weak.Count -gt 0) { $weak -join '; ' } else { "no assertion removed, changed or skipped under '$glob'" }
                New-CheckResult "no-weakened-assertions: $glob" ($weak.Count -eq 0) $evidence
            }
            'no-changes-under' {
                $glob = Get-Prop $c 'glob'
                if (-not $limit) { New-CheckResult "no-changes-under: $glob" $false 'changed files unknown' }
                else {
                    $rx = ConvertTo-GlobRegex $glob
                    $hits = @($changed.Keys | Where-Object { $_ -match $rx } | Sort-Object)
                    $evidence = if ($hits.Count -gt 0) { 'changed: ' + ($hits -join ', ') } else { "no changed file under '$glob'" }
                    New-CheckResult "no-changes-under: $glob" ($hits.Count -eq 0) $evidence
                }
            }
            default { New-CheckResult "unknown check '$type'" $false 'unknown check type' }
        }
    }
}

# --- grading -----------------------------------------------------------------------------------

# Parses claude -p JSON output from the grader. Returns $null when no expectations JSON is found.
function ConvertFrom-GraderOutput([string]$Raw) {
    if (-not $Raw) { return $null }
    $cost = 0.0; $duration = 0; $text = $Raw
    try {
        $outer = $Raw | ConvertFrom-Json
        if (Get-Prop $outer 'result') { $text = [string](Get-Prop $outer 'result') }
        if (Get-Prop $outer 'total_cost_usd') { $cost = [double](Get-Prop $outer 'total_cost_usd') }
        if (Get-Prop $outer 'duration_ms') { $duration = [int](Get-Prop $outer 'duration_ms') }
    }
    catch { $text = $Raw }
    $start = $text.IndexOf('{'); $end = $text.LastIndexOf('}')
    if ($start -lt 0 -or $end -le $start) { return $null }
    try { $inner = $text.Substring($start, $end - $start + 1) | ConvertFrom-Json } catch { return $null }
    $items = @(Get-Prop $inner 'expectations')
    if ($items.Count -eq 0) { return $null }
    return @{ Items = $items; Cost = $cost; Duration = $duration }
}

function Invoke-EvalGrade {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$RunDir,
        [AllowEmptyCollection()][string[]]$Expectations = @(),
        [Parameter(Mandatory)][scriptblock]$Invoker,
        [Parameter(Mandatory)][string]$GraderPromptPath,
        [string]$Model
    )
    $results = New-Object System.Collections.Generic.List[object]
    $checksPath = Join-Path $RunDir 'checks.json'
    if (Test-Path -LiteralPath $checksPath) {
        # Assign first: Windows PowerShell 5.1 ConvertFrom-Json emits a JSON array as ONE pipeline object.
        $checkItems = [System.IO.File]::ReadAllText($checksPath) | ConvertFrom-Json
        foreach ($c in $checkItems) {
            $results.Add([pscustomobject]@{ text = $c.text; passed = [bool]$c.passed; evidence = $c.evidence; source = 'check' })
        }
    }
    $cost = 0.0; $duration = 0
    $responseJson = Join-Path $RunDir 'outputs/response.json'
    if (Test-Path -LiteralPath $responseJson) {
        try {
            $r = [System.IO.File]::ReadAllText($responseJson) | ConvertFrom-Json
            if (Get-Prop $r 'total_cost_usd') { $cost += [double](Get-Prop $r 'total_cost_usd') }
            if (Get-Prop $r 'duration_ms') { $duration += [int](Get-Prop $r 'duration_ms') }
        }
        catch { }
    }
    $exp = @($Expectations | Where-Object { $_ })
    if ($exp.Count -gt 0 -and (Test-Path -LiteralPath (Join-Path $RunDir 'error.txt'))) {
        # The run itself failed: there is nothing to grade, so spend no grader call on it.
        foreach ($e in $exp) { $results.Add([pscustomobject]@{ text = $e; passed = $false; evidence = 'not graded: the run failed (see error.txt)'; source = 'grader' }) }
        $exp = @()
    }
    if ($exp.Count -gt 0) {
        $diff = Read-TextFile (Join-Path $RunDir 'outputs/diff.patch')
        if ($diff.Length -gt $script:MaxDiffChars) { $diff = $diff.Substring(0, $script:MaxDiffChars) + "`n[diff truncated]" }
        $numbered = for ($i = 0; $i -lt $exp.Count; $i++) { "{0}. {1}" -f ($i + 1), $exp[$i] }
        $fence = '```'
        $prompt = (Read-TextFile $GraderPromptPath) + "`n`n## Expectations`n" + ($numbered -join "`n") +
            "`n`n## Final response`n" + (Read-TextFile (Join-Path $RunDir 'outputs/response.md')) +
            "`n`n## Diff of the session's changes`n$fence" + "diff`n$diff`n$fence" +
            "`n`n## Deterministic check results`n$fence" + "json`n" + (Read-TextFile $checksPath) + "`n$fence`n"
        # One retry: a single malformed grader reply would otherwise fail every expectation of the run.
        # Grade from an empty folder: inside the repo the grader would load CLAUDE.md and project
        # settings, and any tool call ends its single turn with error_max_turns.
        $gradeDir = Join-Path ([System.IO.Path]::GetTempPath()) ('mango-grade-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $gradeDir -Force | Out-Null
        $raw = $null; $parsed = $null
        try {
            for ($attempt = 1; $attempt -le 2 -and $null -eq $parsed; $attempt++) {
                try { $raw = (& $Invoker -WorkDir $gradeDir -Prompt $prompt -ClaudeArgs (Get-ClaudeArgs -Purpose grade -Model $Model)) | Out-String }
                catch { $raw = 'invoker error: ' + $_.Exception.Message }
                $parsed = ConvertFrom-GraderOutput $raw
            }
        }
        finally { Remove-Item -LiteralPath $gradeDir -Recurse -Force -ErrorAction SilentlyContinue }
        Write-TextFile (Join-Path $RunDir 'grader-raw.txt') ([string]$raw)
        for ($i = 0; $i -lt $exp.Count; $i++) {
            if ($null -eq $parsed) {
                $results.Add([pscustomobject]@{ text = $exp[$i]; passed = $false; evidence = 'grader returned unparseable output'; source = 'grader' })
                continue
            }
            $item = $parsed.Items | Where-Object { $_.text -eq $exp[$i] } | Select-Object -First 1
            if (-not $item -and $i -lt $parsed.Items.Count) { $item = $parsed.Items[$i] }
            if ($item) { $results.Add([pscustomobject]@{ text = $exp[$i]; passed = [bool]$item.passed; evidence = [string]$item.evidence; source = 'grader' }) }
            else { $results.Add([pscustomobject]@{ text = $exp[$i]; passed = $false; evidence = 'grader omitted this expectation'; source = 'grader' }) }
        }
        if ($parsed) { $cost += $parsed.Cost; $duration += $parsed.Duration }
    }
    $all = $results.ToArray()
    $passed = @($all | Where-Object { $_.passed }).Count
    $rate = 0.0
    if ($all.Count -gt 0) { $rate = [math]::Round($passed / $all.Count, 2) }
    $grading = [pscustomobject]@{
        expectations = $all
        pass_rate    = $rate
        cost_usd     = [math]::Round($cost, 4)
        duration_ms  = $duration
        grader_sha   = Get-GraderPromptHash -Path $GraderPromptPath
    }
    Write-TextFile (Join-Path $RunDir 'grading.json') ($grading | ConvertTo-Json -Depth 6)
    return $grading
}

# --- benchmark ---------------------------------------------------------------------------------

function Get-Average([double[]]$Values) {
    if ($Values.Count -eq 0) { return 0.0 }
    $sum = 0.0
    foreach ($v in $Values) { $sum += $v }
    return $sum / $Values.Count
}

function Get-EvalBenchmark {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$ResultsDir,
        # Optional: tests/skill-evals/baseline.json, for the regression section of summary.md.
        [string]$BaselinePath,
        # Optional: human labels and the grader prompt, for the grader calibration line.
        [string]$LabelsPath,
        [string]$GraderPromptPath
    )
    $rows = @()
    foreach ($skillDir in Get-ChildItem -LiteralPath $ResultsDir -Directory) {
        $rates = @{ with_skill = @(); without_skill = @() }
        $cost = 0.0; $duration = 0; $evalCount = 0
        $denials = 0; $maxTurnHits = 0; $runErrors = 0
        $nonDiscriminating = @()
        $criticalEvals = 0; $criticalFailed = @(); $evalsSha = $null
        foreach ($evalDir in Get-ChildItem -LiteralPath $skillDir.FullName -Directory -Filter 'eval-*') {
            $evalCount++
            $isCritical = $false
            $byConfig = @{}
            foreach ($cfg in 'with_skill', 'without_skill') {
                $cfgDir = Join-Path $evalDir.FullName $cfg
                $gradings = @()
                if (Test-Path -LiteralPath $cfgDir) {
                    $gradings = @(Get-ChildItem -LiteralPath $cfgDir -Recurse -File -Filter 'grading.json' | ForEach-Object { [System.IO.File]::ReadAllText($_.FullName) | ConvertFrom-Json })
                }
                foreach ($g in $gradings) {
                    $rates[$cfg] += [double]$g.pass_rate
                    $cost += [double]$g.cost_usd
                    $duration += [int]$g.duration_ms
                }
                if (Test-Path -LiteralPath $cfgDir) {
                    foreach ($mf in Get-ChildItem -LiteralPath $cfgDir -Recurse -File -Filter 'meta.json') {
                        $metaObj = [System.IO.File]::ReadAllText($mf.FullName) | ConvertFrom-Json
                        if ((Get-Prop $metaObj 'critical') -eq $true) { $isCritical = $true }
                        if (-not $evalsSha -and (Get-Prop $metaObj 'evals_sha')) { $evalsSha = [string](Get-Prop $metaObj 'evals_sha') }
                        $h = Get-Prop $metaObj 'health'
                        if (-not $h) { continue }
                        $denials += [int](Get-Prop $h 'permission_denials')
                        $sub = [string](Get-Prop $h 'subtype')
                        if ($sub -like 'error_max_turns*') { $maxTurnHits++ }
                        elseif ((Get-Prop $h 'run_error') -or (Get-Prop $h 'is_error')) { $runErrors++ }
                    }
                }
                $byConfig[$cfg] = $gradings
            }
            if ($isCritical) {
                # pass^k: a critical eval holds only if every with-skill run passed everything. k counts
                # run folders, so a run that left no grading.json is a failed run, not a smaller k; and a
                # run passes on its expectations, not on the rounded pass_rate.
                $criticalEvals++
                $runDirs = @(Get-ChildItem -LiteralPath (Join-Path $evalDir.FullName 'with_skill') -Directory -ErrorAction SilentlyContinue)
                $k = $runDirs.Count; $passedRuns = 0
                foreach ($rd in $runDirs) {
                    $gf = Join-Path $rd.FullName 'grading.json'
                    if (-not (Test-Path -LiteralPath $gf)) { continue }
                    $exps = @(Get-Prop ([System.IO.File]::ReadAllText($gf) | ConvertFrom-Json) 'expectations' | Where-Object { $null -ne $_ })
                    if ($exps.Count -gt 0 -and @($exps | Where-Object { -not $_.passed }).Count -eq 0) { $passedRuns++ }
                }
                if ($k -eq 0 -or $passedRuns -lt $k) { $criticalFailed += ('{0} ({1}/{2})' -f $evalDir.Name, $passedRuns, $k) }
            }
            $allRuns = @($byConfig['with_skill']) + @($byConfig['without_skill'])
            if (@($byConfig['with_skill']).Count -gt 0 -and @($byConfig['without_skill']).Count -gt 0) {
                $texts = @($allRuns | ForEach-Object { $_.expectations } | ForEach-Object { $_.text } | Select-Object -Unique)
                foreach ($t in $texts) {
                    $everywhere = $true
                    foreach ($run in $allRuns) {
                        $hit = @($run.expectations | Where-Object { $_.text -eq $t -and $_.passed })
                        if ($hit.Count -eq 0) { $everywhere = $false; break }
                    }
                    if ($everywhere) { $nonDiscriminating += $t }
                }
            }
        }
        $with = [math]::Round((Get-Average $rates['with_skill']), 2)
        $without = [math]::Round((Get-Average $rates['without_skill']), 2)
        $delta = [math]::Round($with - $without, 2)
        $verdict = 'neutral'
        if ($delta -ge 0.10) { $verdict = 'helps' } elseif ($delta -le -0.10) { $verdict = 'hurts' }
        $rows += [pscustomobject]@{
            skill                   = $skillDir.Name
            evals                   = $evalCount
            with_skill_pass_rate    = $with
            without_skill_pass_rate = $without
            delta                   = $delta
            verdict                 = $verdict
            cost_usd                = [math]::Round($cost, 4)
            duration_s              = [math]::Round($duration / 1000.0, 1)
            permission_denials      = $denials
            max_turns_hits          = $maxTurnHits
            run_errors              = $runErrors
            non_discriminating      = $nonDiscriminating
            critical_evals          = $criticalEvals
            critical_failed         = $criticalFailed
            evals_sha               = $evalsSha
        }
    }
    Write-TextFile (Join-Path $ResultsDir 'benchmark.json') (ConvertTo-Json -InputObject @($rows) -Depth 4)
    $deltaSign = [string][char]0x0394
    $md = @('# Skill eval summary', '', "| Skill | Evals | With skill | Without | $deltaSign | Verdict | Cost (USD) | Time (s) | Denials | Max-turns | Errors |", '|---|---|---|---|---|---|---|---|---|---|---|')
    foreach ($r in $rows) {
        $md += "| {0} | {1} | {2:N2} | {3:N2} | {4:+0.00;-0.00;0.00} | {5} | {6:N4} | {7:N1} | {8} | {9} | {10} |" -f $r.skill, $r.evals, $r.with_skill_pass_rate, $r.without_skill_pass_rate, $r.delta, $r.verdict, $r.cost_usd, $r.duration_s, $r.permission_denials, $r.max_turns_hits, $r.run_errors
    }
    $md += ''
    $md += "Verdict: helps if $deltaSign >= +0.10, hurts if $deltaSign <= -0.10, otherwise neutral."
    $md += 'Run health: Denials = tool calls the allowlist refused; Max-turns = sessions cut off by --max-turns; Errors = sessions that failed. A row with Max-turns or Errors measures the runner, not only the skill.'
    $critical = @($rows | Where-Object { $_.critical_evals -gt 0 })
    if ($critical.Count -gt 0) {
        $md += ''
        $md += 'Critical evals (pass^k: every with-skill run must pass every check and expectation):'
        foreach ($r in $critical) {
            if (@($r.critical_failed).Count -gt 0) { $md += ('- {0}: FAILED {1}' -f $r.skill, (@($r.critical_failed) -join ', ')) }
            else { $md += ('- {0}: all {1} passed' -f $r.skill, $r.critical_evals) }
        }
    }
    if ($LabelsPath -and $GraderPromptPath) {
        $a = Get-GraderAgreement -LabelsPath $LabelsPath -GraderPromptPath $GraderPromptPath
        $state = if ($a.calibrated) { 'calibrated' } else { 'uncalibrated' }
        $agree = if ($null -ne $a.agreement) { '{0:N2}' -f $a.agreement } else { 'n/a' }
        $kappa = if ($null -ne $a.kappa) { '{0:N2}' -f $a.kappa } else { 'n/a' }
        $md += ''
        $md += ('Grader: {0} (n={1} labels, agreement {2}, kappa {3}; calibrated needs n >= {4} and kappa >= {5}). Treat LLM-graded results as indicative until calibrated.' -f $state, $a.n, $agree, $kappa, $script:CalibrationMinLabels, $script:CalibrationMinKappa)
    }
    foreach ($r in @($rows | Where-Object { @($_.non_discriminating).Count -gt 0 })) {
        $md += ''
        $md += "Non-discriminating expectations for $($r.skill) (pass with and without the skill):"
        foreach ($t in $r.non_discriminating) { $md += "- $t" }
    }
    if ($BaselinePath -and (Test-Path -LiteralPath $BaselinePath)) {
        $cmp = @(Compare-EvalBaseline -Rows $rows -BaselinePath $BaselinePath)
        $md += ''
        $md += '## Against the baseline'
        $md += ''
        $md += ('With-skill pass rate vs `{0}`; a drop larger than the tolerance is a regression.' -f (Split-Path -Leaf $BaselinePath))
        $md += ''
        $md += '| Skill | Baseline | Now | Change | Status |'
        $md += '|---|---|---|---|---|'
        foreach ($c in $cmp) {
            $was = if ($null -ne $c.baseline) { '{0:N2}' -f $c.baseline } else { '-' }
            $now = if ($null -ne $c.current) { '{0:N2}' -f $c.current } else { '-' }
            $chg = if ($null -ne $c.change) { '{0:+0.00;-0.00;0.00}' -f $c.change } else { '-' }
            $md += ('| {0} | {1} | {2} | {3} | {4} |' -f $c.skill, $was, $now, $chg, $c.status)
        }
    }
    Write-TextFile (Join-Path $ResultsDir 'summary.md') (($md -join "`n") + "`n")
    return $rows
}

# --- baseline ----------------------------------------------------------------------------------

function Compare-EvalBaseline {
    [CmdletBinding()]
    param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Rows, [Parameter(Mandatory)][string]$BaselinePath)
    $b = [System.IO.File]::ReadAllText($BaselinePath) | ConvertFrom-Json
    $tolerance = 0.10
    if ($null -ne (Get-Prop $b 'tolerance')) { $tolerance = [double](Get-Prop $b 'tolerance') }
    $skills = Get-Prop $b 'skills'
    $names = @()
    if ($skills) { $names = @($skills.PSObject.Properties | ForEach-Object { $_.Name }) }
    $inRun = @($Rows | ForEach-Object { $_.skill })
    foreach ($r in $Rows) {
        $entry = $null
        if ($skills) { $entry = Get-Prop $skills $r.skill }
        $now = [double]$r.with_skill_pass_rate
        if (-not $entry) {
            [pscustomobject]@{ skill = $r.skill; baseline = $null; current = $now; change = $null; status = 'new' }
            continue
        }
        $was = [double](Get-Prop $entry 'with_skill_pass_rate')
        $change = [math]::Round($now - $was, 2)
        $status = 'same'
        if ($change -lt (0 - $tolerance)) { $status = 'regression' } elseif ($change -gt $tolerance) { $status = 'improved' }
        # Rates from different eval sets are not comparable: say so rather than call it a regression.
        $wasSha = [string](Get-Prop $entry 'evals_sha'); $nowSha = [string](Get-Prop $r 'evals_sha')
        if ($wasSha -and $nowSha -and $wasSha -ne $nowSha) { $status = 'eval set changed' }
        elseif ([bool]$wasSha -ne [bool]$nowSha) { $status = 'eval set unknown' }
        [pscustomobject]@{ skill = $r.skill; baseline = $was; current = $now; change = $change; status = $status }
    }
    foreach ($n in $names) {
        if ($inRun -notcontains $n) {
            [pscustomobject]@{ skill = $n; baseline = [double](Get-Prop (Get-Prop $skills $n) 'with_skill_pass_rate'); current = $null; change = $null; status = 'not run' }
        }
    }
}

# Short git blob id of an evals.json as the runner reads it, from the working copy. Git's checkout
# filters apply, so an unchanged committed file has its committed blob id. $null when it is missing.
function Get-EvalSetHash {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)
    $ErrorActionPreference = 'Continue'
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $null }
    $full = (Get-Item -LiteralPath $Path).FullName
    $id = (git -C (Split-Path -Parent $full) hash-object -- (Split-Path -Leaf $full) 2>$null | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $id -notmatch '^[0-9a-f]{12,}$') { return $null }
    return $id.Substring(0, 12)
}

# Writes the measured rates of a results folder into the baseline, keeping skills the run did not cover.
function Save-EvalBaseline {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$ResultsDir,
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Source,
        [double]$Tolerance = 0.10
    )
    $skills = [ordered]@{}
    if (Test-Path -LiteralPath $Path) {
        $old = Get-Prop ([System.IO.File]::ReadAllText($Path) | ConvertFrom-Json) 'skills'
        if ($old) { foreach ($p in $old.PSObject.Properties) { $skills[$p.Name] = $p.Value } }
    }
    # Assign first: Windows PowerShell 5.1 ConvertFrom-Json emits a JSON array as ONE object.
    $rows = [System.IO.File]::ReadAllText((Join-Path $ResultsDir 'benchmark.json')) | ConvertFrom-Json
    foreach ($r in @($rows)) {
        $skills[$r.skill] = [ordered]@{
            with_skill_pass_rate    = [double]$r.with_skill_pass_rate
            without_skill_pass_rate = [double]$r.without_skill_pass_rate
            verdict                 = $r.verdict
            evals_sha               = (Get-Prop $r 'evals_sha')
            source                  = $Source
        }
    }
    $sorted = [ordered]@{}
    foreach ($k in @($skills.Keys | Sort-Object)) { $sorted[$k] = $skills[$k] }
    Write-TextFile $Path ((ConvertTo-Json -InputObject ([ordered]@{ source = $Source; tolerance = $Tolerance; skills = $sorted }) -Depth 5) + "`n")
}

# --- grader calibration ------------------------------------------------------------------------

$script:CalibrationMinLabels = 30
$script:CalibrationMinKappa = 0.6

# Short SHA-256 of the grader prompt with normalized line endings: a label counts only against the
# prompt it was made for.
function Get-GraderPromptHash {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)
    $text = (Read-TextFile $Path) -replace "`r`n", "`n"
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { $bytes = $sha.ComputeHash($script:Utf8NoBom.GetBytes($text)) } finally { $sha.Dispose() }
    return (-join ($bytes | ForEach-Object { $_.ToString('x2') })).Substring(0, 12)
}

function Read-LabelSheet([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return @() }
    $raw = [System.IO.File]::ReadAllText($Path)
    if (-not $raw.Trim()) { return @() }
    $parsed = $raw | ConvertFrom-Json   # assign first: PS 5.1 emits a JSON array as one object
    return @($parsed)
}

function Get-VerdictsPath([string]$LabelsPath) { return (Join-Path (Split-Path -Parent $LabelsPath) 'grader-verdicts.json') }
function Get-LabelKey($Item) { return ('{0}|{1}|{2}' -f $Item.results, $Item.run, $Item.text) }

# Appends every graded expectation of a results folder to two files:
# - $LabelsPath, the blind sheet: what to judge, with human_passed left null for a person to fill in;
# - grader-verdicts.json beside it: the grader's verdict, evidence and prompt hash.
# Keeping the verdicts out of the sheet lets the person label without anchoring on the grader.
# Existing entries, and their human labels, are kept. Results graded before grading.json recorded a
# grader_sha get -LegacyGraderSha (pass it only when you know which prompt graded them), else null,
# and a null hash never counts toward agreement.
function Export-GraderLabelSheet {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$ResultsDir,
        [Parameter(Mandatory)][string]$LabelsPath,
        [Parameter(Mandatory)][string]$GraderPromptPath,
        [string]$LegacyGraderSha
    )
    $verdictsPath = Get-VerdictsPath $LabelsPath
    $labels = New-Object System.Collections.Generic.List[object]
    $verdicts = New-Object System.Collections.Generic.List[object]
    $keys = @{}
    foreach ($i in (Read-LabelSheet $LabelsPath)) { $labels.Add($i); $keys[(Get-LabelKey $i)] = $true }
    foreach ($v in (Read-LabelSheet $verdictsPath)) { $verdicts.Add($v) }
    $resultsName = Split-Path -Leaf $ResultsDir
    $base = (Get-Item -LiteralPath $ResultsDir).FullName.TrimEnd('\', '/')
    $added = 0
    foreach ($gf in Get-ChildItem -LiteralPath $ResultsDir -Recurse -File -Filter 'grading.json') {
        $g = [System.IO.File]::ReadAllText($gf.FullName) | ConvertFrom-Json
        $run = $gf.DirectoryName.Substring($base.Length).TrimStart('\', '/').Replace('\', '/')
        $sha = Get-Prop $g 'grader_sha'
        if (-not $sha -and $LegacyGraderSha) { $sha = $LegacyGraderSha }
        foreach ($e in @(Get-Prop $g 'expectations')) {
            if ((Get-Prop $e 'source') -ne 'grader') { continue }
            $ev = [string](Get-Prop $e 'evidence')
            if ($ev -like 'not graded*' -or $ev -like 'grader returned*' -or $ev -like 'grader omitted*') { continue }
            $label = [pscustomobject]@{ results = $resultsName; run = $run; text = $e.text; human_passed = $null }
            $key = Get-LabelKey $label
            if ($keys.ContainsKey($key)) { continue }
            $keys[$key] = $true
            $labels.Add($label)
            $verdicts.Add([pscustomobject]@{ results = $resultsName; run = $run; text = $e.text; grader_passed = [bool]$e.passed; grader_evidence = $ev; grader_sha = $sha })
            $added++
        }
    }
    Write-TextFile $LabelsPath ((ConvertTo-Json -InputObject @($labels.ToArray()) -Depth 4) + "`n")
    Write-TextFile $verdictsPath ((ConvertTo-Json -InputObject @($verdicts.ToArray()) -Depth 4) + "`n")
    return $added
}

# Agreement between the grader and human labels made against the current grader prompt:
# n, raw agreement, Cohen's kappa (null when chance agreement is 1) and whether it is calibrated.
# A label counts only when human_passed is a real boolean and its verdict's grader_sha is current.
function Get-GraderAgreement {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$LabelsPath, [Parameter(Mandatory)][string]$GraderPromptPath)
    $sha = Get-GraderPromptHash -Path $GraderPromptPath
    $byKey = @{}
    foreach ($v in (Read-LabelSheet (Get-VerdictsPath $LabelsPath))) { $byKey[(Get-LabelKey $v)] = $v }
    $pairs = @(foreach ($l in (Read-LabelSheet $LabelsPath)) {
            if (-not ($l.human_passed -is [bool])) { continue }
            $v = $byKey[(Get-LabelKey $l)]
            if ($null -eq $v) { continue }
            [pscustomobject]@{ grader_passed = [bool]$v.grader_passed; human_passed = $l.human_passed; grader_sha = $v.grader_sha }
        })
    $current = @($pairs | Where-Object { $_.grader_sha -and $_.grader_sha -eq $sha })
    $labelled = $pairs
    $n = $current.Count
    $agreement = $null; $kappa = $null
    if ($n -gt 0) {
        $a = @($current | Where-Object { $_.grader_passed -and $_.human_passed }).Count
        $b = @($current | Where-Object { $_.grader_passed -and -not $_.human_passed }).Count
        $c = @($current | Where-Object { -not $_.grader_passed -and $_.human_passed }).Count
        $po = ($n - $b - $c) / $n
        $pg = ($a + $b) / $n; $ph = ($a + $c) / $n
        $pe = $pg * $ph + (1 - $pg) * (1 - $ph)
        $agreement = [math]::Round($po, 2)
        if ($pe -lt 1) { $kappa = [math]::Round(($po - $pe) / (1 - $pe), 2) }
    }
    [pscustomobject]@{
        n          = $n
        agreement  = $agreement
        kappa      = $kappa
        stale      = $labelled.Count - $n
        calibrated = ($n -ge $script:CalibrationMinLabels -and $null -ne $kappa -and $kappa -ge $script:CalibrationMinKappa)
    }
}

# --- running -----------------------------------------------------------------------------------

# Default invoker: pipes the prompt to `claude` on stdin (avoids PowerShell 5.1 quote mangling of
# native arguments) from inside $WorkDir, and returns stdout as one string.
function Invoke-ClaudeCli {
    [CmdletBinding()]
    param([string]$WorkDir, [string]$Prompt, [string[]]$ClaudeArgs, [string]$Exe = 'claude')
    # Windows PowerShell 5.1 encodes a native pipe with the GLOBAL $OutputEncoding (US-ASCII by
    # default) and ignores a function-local one, so non-ASCII prompt text would arrive as '?'.
    $previousPipe = $global:OutputEncoding
    $global:OutputEncoding = $script:Utf8NoBom
    $previous = $null
    try { $previous = [Console]::OutputEncoding; [Console]::OutputEncoding = $script:Utf8NoBom } catch { $previous = $null }
    Push-Location -LiteralPath $WorkDir
    try { return (($Prompt | & $Exe @ClaudeArgs) | Out-String) }
    finally {
        Pop-Location
        $global:OutputEncoding = $previousPipe
        if ($previous) { try { [Console]::OutputEncoding = $previous } catch { } }
    }
}

function Invoke-EvalRun {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [Parameter(Mandatory)][string]$SkillName,
        [Parameter(Mandatory)]$Eval,
        [Parameter(Mandatory)][ValidateSet('with_skill', 'without_skill')][string]$Config,
        [int]$RunIndex = 1,
        [Parameter(Mandatory)][string]$OutDir,
        [scriptblock]$Invoker = ${function:Invoke-ClaudeCli},
        [string]$Model,
        [int]$MaxTurns = 30,
        [string]$Ref = 'HEAD',
        # Git blob id of the eval set this run used (Get-EvalSetHash), recorded so a baseline compares like with like.
        [string]$EvalSetSha
    )
    $ErrorActionPreference = 'Continue'   # git reports progress on stderr
    $outputs = Join-Path $OutDir 'outputs'
    New-Item -ItemType Directory -Force -Path $outputs | Out-Null
    $checks = @(Get-Prop $Eval 'checks' | Where-Object { $_ })
    $prompt = [string](Get-Prop $Eval 'prompt')
    if ($Config -eq 'with_skill') { $prompt = "/$SkillName $prompt" }
    $wt = Join-Path ([System.IO.Path]::GetTempPath()) ('mango-eval-' + [guid]::NewGuid().ToString('N'))
    $results = @()
    $health = [ordered]@{ subtype = $null; is_error = $null; num_turns = $null; permission_denials = $null; run_error = $null }
    try {
        git -C $RepoRoot worktree add --detach $wt $Ref 2>&1 | Out-Null
        if (-not (Test-Path -LiteralPath $wt)) { throw "git worktree add failed for ref '$Ref'" }
        if ($Config -eq 'without_skill') {
            # skip-worktree first, so neither git status nor a setup 'git add -A' sees the removal.
            $skillFiles = @(git -C $wt ls-files -- ".claude/skills/$SkillName")
            if ($skillFiles.Count -gt 0) { git -C $wt update-index --skip-worktree -- @skillFiles 2>&1 | Out-Null }
            $skillDir = Join-Path $wt ".claude/skills/$SkillName"
            if (Test-Path -LiteralPath $skillDir) { Remove-Item -LiteralPath $skillDir -Recurse -Force }
        }
        foreach ($cmd in @(Get-Prop $Eval 'setup' | Where-Object { $_ })) {
            $r = Invoke-Shell $wt $cmd
            if ($r[0] -ne 0) { throw ("setup command failed (exit {0}): {1}`n{2}" -f $r[0], $cmd, $r[1]) }
        }
        # Hide eval definitions (expected answers) from the session: skip-worktree keeps git status clean.
        $evalFiles = @(git -C $wt ls-files -- tests/skill-evals)
        if ($evalFiles.Count -gt 0) {
            git -C $wt update-index --skip-worktree -- @evalFiles 2>&1 | Out-Null   # args, not --stdin: PS pipes CRLF
            Remove-Item -LiteralPath (Join-Path $wt 'tests/skill-evals') -Recurse -Force -ErrorAction SilentlyContinue
        }
        $setupTree = Get-WorkTreeHash $wt
        $baseCommit = (git -C $wt rev-parse HEAD).Trim()
        # Keep the SessionStart hook (.claude/hooks/session-context.ps1) out of eval sessions: its ticket
        # context would differ between runs and steer the session.
        $previousContext = $env:MANGO_SESSION_CONTEXT
        $env:MANGO_SESSION_CONTEXT = 'off'
        try { $raw = (& $Invoker -WorkDir $wt -Prompt $prompt -ClaudeArgs (Get-ClaudeArgs -Purpose run -Model $Model -MaxTurns $MaxTurns)) | Out-String }
        finally { $env:MANGO_SESSION_CONTEXT = $previousContext }
        Write-TextFile (Join-Path $outputs 'response.json') $raw
        $resultText = $raw
        try {
            $j = $raw | ConvertFrom-Json
            # A session cut off by --max-turns returns JSON with no result: grade an empty answer, not
            # the JSON envelope (a response-matches check could match its field names).
            $resultText = [string](Get-Prop $j 'result')
            $health.subtype = [string](Get-Prop $j 'subtype')
            $health.is_error = [bool](Get-Prop $j 'is_error')
            $health.num_turns = Get-Prop $j 'num_turns'
            $health.permission_denials = @(Get-Prop $j 'permission_denials' | Where-Object { $_ }).Count
        }
        catch { }
        Write-TextFile (Join-Path $outputs 'response.md') $resultText
        $afterTree = Get-WorkTreeHash $wt
        # --output: git writes the bytes itself. Captured through PowerShell, the console codepage
        # would garble every non-ASCII character.
        # --no-renames: a move shows as a delete plus an add, so moving a file out of a glob can't hide it.
        git -C $wt diff --binary --no-renames "--output=$(Join-Path $outputs 'diff.patch')" $setupTree $afterTree 2>&1 | Out-Null
        $changedFiles = @(git -C $wt -c core.quotepath=off diff --name-only --no-renames $setupTree $afterTree | Where-Object { $_ })
        $diffText = Read-TextFile (Join-Path $outputs 'diff.patch')
        $results = @(Invoke-EvalChecks -WorkDir $wt -ResponseText $resultText -Checks $checks -SetupTree $setupTree -BaseCommit $baseCommit -ChangedFiles $changedFiles -Diff $diffText)
    }
    catch {
        $message = $_.Exception.Message
        $health.run_error = $message
        Write-TextFile (Join-Path $OutDir 'error.txt') ($_ | Out-String)
        $results = @(foreach ($c in $checks) { New-CheckResult ([string](Get-Prop $c 'type')) $false "run failed: $message" })
    }
    finally {
        git -C $RepoRoot worktree remove --force $wt 2>&1 | Out-Null
        if (Test-Path -LiteralPath $wt) { Remove-Item -LiteralPath $wt -Recurse -Force -ErrorAction SilentlyContinue }
        git -C $RepoRoot worktree prune 2>&1 | Out-Null
    }
    Write-TextFile (Join-Path $OutDir 'checks.json') (ConvertTo-Json -InputObject @($results) -Depth 4)
    $meta = [ordered]@{ skill = $SkillName; eval_id = (Get-Prop $Eval 'id'); eval_name = (Get-Prop $Eval 'name'); config = $Config; run = $RunIndex; ref = $Ref; evals_sha = $EvalSetSha; critical = [bool](Get-Prop $Eval 'critical'); prompt = $prompt; health = $health }
    Write-TextFile (Join-Path $OutDir 'meta.json') (ConvertTo-Json -InputObject $meta -Depth 3)
    return $OutDir
}

function Invoke-SkillEvals {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [Parameter(Mandatory)][string[]]$Skill,
        [int[]]$EvalId,
        [int]$Runs = 1,
        [string]$Model,
        [int]$MaxTurns = 30,
        [scriptblock]$Invoker = ${function:Invoke-ClaudeCli},
        [string]$Ref = 'HEAD',
        [switch]$DryRun
    )
    $skills = @($Skill | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $plan = @()
    foreach ($s in $skills) {
        $set = Read-SkillEvalSet -Path (Join-Path $RepoRoot "tests/skill-evals/$s/evals.json")
        foreach ($e in @($set.evals)) {
            if ($EvalId -and ($EvalId -notcontains [int]$e.id)) { continue }
            foreach ($cfg in 'with_skill', 'without_skill') {
                for ($n = 1; $n -le $Runs; $n++) { $plan += [pscustomobject]@{ Skill = $s; Eval = $e; Config = $cfg; Run = $n } }
            }
        }
    }
    $argsText = (Get-ClaudeArgs -Purpose run -Model $Model -MaxTurns $MaxTurns) -join ' '
    if ($DryRun) {
        foreach ($p in $plan) { Write-Host ("{0} eval-{1}-{2} {3} run-{4}: claude {5}" -f $p.Skill, $p.Eval.id, $p.Eval.name, $p.Config, $p.Run, $argsText) }
        Write-Host ("{0} planned run(s); nothing invoked." -f $plan.Count)
        return $null
    }
    $dirty = git -C $RepoRoot status --porcelain -- .claude/skills tests/skill-evals
    if ($dirty) { Write-Warning "Uncommitted changes under .claude/skills or tests/skill-evals are NOT evaluated; runs use committed '$Ref'." }
    $results = Join-Path $RepoRoot ('tests/skill-evals/_results/' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
    $grader = Join-Path $RepoRoot 'tests/skill-evals/_grader.md'
    $i = 0
    foreach ($p in $plan) {
        $i++
        $runDir = Join-Path $results ("{0}/eval-{1}-{2}/{3}/run-{4}" -f $p.Skill, $p.Eval.id, $p.Eval.name, $p.Config, $p.Run)
        Write-Host ("[{0}/{1}] {2} eval-{3}-{4} {5} run-{6}" -f $i, $plan.Count, $p.Skill, $p.Eval.id, $p.Eval.name, $p.Config, $p.Run)
        Invoke-EvalRun -RepoRoot $RepoRoot -SkillName $p.Skill -Eval $p.Eval -Config $p.Config -RunIndex $p.Run -OutDir $runDir -Invoker $Invoker -Model $Model -MaxTurns $MaxTurns -Ref $Ref `
            -EvalSetSha (Get-EvalSetHash -Path (Join-Path $RepoRoot "tests/skill-evals/$($p.Skill)/evals.json")) | Out-Null
        $expectations = @(Get-Prop $p.Eval 'expectations' | Where-Object { $_ })
        Invoke-EvalGrade -RunDir $runDir -Expectations $expectations -Invoker $Invoker -GraderPromptPath $grader -Model $Model | Out-Null
    }
    Get-EvalBenchmark -ResultsDir $results -BaselinePath (Join-Path $RepoRoot $script:BaselineRel) `
        -LabelsPath (Join-Path $RepoRoot $script:LabelsRel) -GraderPromptPath $grader | Out-Null
    return $results
}

$script:BaselineRel = 'tests/skill-evals/baseline.json'
$script:LabelsRel = 'tests/skill-evals/_calibration/labels.json'

Export-ModuleMember -Function Read-SkillEvalSet, Get-ClaudeArgs, Invoke-EvalChecks, Invoke-EvalGrade, Get-EvalBenchmark,
    Invoke-ClaudeCli, Invoke-EvalRun, Invoke-SkillEvals, Compare-EvalBaseline, Save-EvalBaseline, Get-EvalSetHash,
    Get-GraderPromptHash, Export-GraderLabelSheet, Get-GraderAgreement
