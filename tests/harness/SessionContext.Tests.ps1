#Requires -Version 5.1
# Pester 5+ tests for .claude/hooks/session-context.ps1, the SessionStart hook. Each test runs the
# script as a child process the way Claude Code does: JSON on stdin, CLAUDE_PROJECT_DIR set, stdout
# captured as raw UTF-8 bytes.
# Run: powershell -NoProfile -Command "Invoke-Pester -Path tests/harness -Output Detailed"

BeforeAll {
    $source = Join-Path $PSScriptRoot '../../.claude/hooks/session-context.ps1'
    function New-Ticket([string]$Id, [string]$Status = 'in_progress', [string]$Title = 'Do the thing', [string]$Steps) {
        if (-not $Steps) {
            $Steps = "- [x] **Step 1 " + [char]0x2014 + " Scope and plan**`n  - [x] Define goal`n" +
                "- [ ] **Step 2 " + [char]0x2014 + " Execute**`n  - [x] Task 1: done`n  - [ ] Task 2: wire the hook`n  - [ ] Task 3: later`n" +
                "- [ ] **Step 3 " + [char]0x2014 + " Verification**`n  - [ ] Tests pass`n"
        }
        "---`nid: $Id`nkind: chore`nstatus: $Status`n---`n`n# $Id " + [char]0x2014 + " $Title`n`n## Plan`n- [ ] not a step`n`n## Steps`n$Steps`n## Links`n- Branch:`n"
    }
    function New-Repo([hashtable]$Files, [string]$Branch = 'main') {
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $Files['.claude/hooks/session-context.ps1'] = [IO.File]::ReadAllText($source)
        foreach ($k in $Files.Keys) {
            $p = Join-Path $root $k
            New-Item -ItemType Directory -Force -Path (Split-Path $p) | Out-Null
            [IO.File]::WriteAllText($p, $Files[$k], (New-Object Text.UTF8Encoding $false))
        }
        git -C $root init -q -b $Branch 2>$null
        $root
    }
    function Invoke-Hook([string]$Repo, [hashtable]$Env = @{}, [switch]$NoProjectDir) {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        # The PowerShell running these tests: powershell.exe on Windows PowerShell 5.1, pwsh in Linux CI.
        $psi.FileName = (Get-Process -Id $PID).Path
        $psi.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "{0}"' -f (Join-Path $Repo '.claude/hooks/session-context.ps1')
        $psi.UseShellExecute = $false
        $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
        $psi.StandardOutputEncoding = New-Object Text.UTF8Encoding $false
        $psi.WorkingDirectory = $TestDrive
        $psi.EnvironmentVariables.Remove('MANGO_SESSION_CONTEXT')
        $psi.EnvironmentVariables.Remove('CLAUDE_PROJECT_DIR')
        if (-not $NoProjectDir) { $psi.EnvironmentVariables['CLAUDE_PROJECT_DIR'] = $Repo }
        foreach ($k in $Env.Keys) { $psi.EnvironmentVariables[$k] = $Env[$k] }
        $p = [Diagnostics.Process]::Start($psi)
        $p.StandardInput.Write('{"hook_event_name":"SessionStart","source":"compact"}'); $p.StandardInput.Close()
        $out = $p.StandardOutput.ReadToEnd(); $err = $p.StandardError.ReadToEnd(); $p.WaitForExit()
        [pscustomobject]@{ Out = $out; Err = $err; Code = $p.ExitCode; Bytes = (New-Object Text.UTF8Encoding $false).GetByteCount($out) }
    }
}

Describe 'session-context hook' {
    It 'prints the branch ticket with its first unchecked step and task' {
        $repo = New-Repo @{ '.agent/tickets/T-100/ticket.md' = (New-Ticket 'T-100') } -Branch 'chore/T-100-wire-hook'
        $r = Invoke-Hook $repo
        $r.Code | Should -Be 0
        $r.Out | Should -Match 'T-100 \(chore, in_progress\): Do the thing'
        $r.Out | Should -Match 'branch chore/T-100-wire-hook'
        $r.Out | Should -Match ('Step 2 ' + [char]0x2014 + ' Execute > Task 2: wire the hook')
        $r.Out | Should -Not -Match '\*\*'
        $r.Out | Should -Match '\.agent/tickets/T-100/ticket\.md'
    }
    It 'falls back to the active ticket in current.json' {
        $repo = New-Repo @{
            '.agent/tickets/T-200/ticket.md' = (New-Ticket 'T-200')
            '.agent/state/current.json'      = '{"schemaVersion":1,"activeTicketId":"T-200"}'
        }
        $r = Invoke-Hook $repo
        $r.Out | Should -Match 'T-200 \(chore, in_progress\)'
        $r.Out | Should -Match 'current\.json'
    }
    It 'prints both tickets when the branch and current.json disagree' {
        $repo = New-Repo @{
            '.agent/tickets/T-100/ticket.md' = (New-Ticket 'T-100')
            '.agent/tickets/T-200/ticket.md' = (New-Ticket 'T-200' -Title 'Other work')
            '.agent/state/current.json'      = '{"activeTicketId":"T-200"}'
        } -Branch 'feat/T-100'
        $r = Invoke-Hook $repo
        $r.Out | Should -Match 'T-100'
        $r.Out | Should -Match 'T-200 \(chore, in_progress\): Other work'
    }
    It 'prints nothing for a completed ticket' {
        $repo = New-Repo @{ '.agent/tickets/T-100/ticket.md' = (New-Ticket 'T-100' -Status 'completed') } -Branch 'chore/T-100'
        $r = Invoke-Hook $repo
        $r.Code | Should -Be 0
        $r.Out | Should -BeNullOrEmpty
    }
    It 'prints nothing and exits 0 when current.json is malformed and the branch names no ticket' {
        $repo = New-Repo @{ '.agent/state/current.json' = '{ not json' }
        $r = Invoke-Hook $repo
        $r.Code | Should -Be 0
        $r.Out | Should -BeNullOrEmpty
    }
    It 'prints nothing when current.json names a ticket that does not exist' {
        $repo = New-Repo @{ '.agent/state/current.json' = '{"activeTicketId":"GONE-1"}' }
        (Invoke-Hook $repo).Out | Should -BeNullOrEmpty
    }
    It 'prints nothing when MANGO_SESSION_CONTEXT is off' {
        $repo = New-Repo @{ '.agent/tickets/T-100/ticket.md' = (New-Ticket 'T-100') } -Branch 'chore/T-100'
        $r = Invoke-Hook $repo -Env @{ MANGO_SESSION_CONTEXT = 'off' }
        $r.Code | Should -Be 0
        $r.Out | Should -BeNullOrEmpty
    }
    It 'cuts multi-byte text to 600 bytes without breaking a character' {
        # 3-byte characters and emoji (surrogate pairs) make the uncapped text far longer than 600
        # bytes, so this passes only if the byte cap truncates (the output ends with '...') and no
        # cut splits a character (no U+FFFD).
        $cjk = [string][char]0x4E2D
        $emoji = [char]::ConvertFromUtf32(0x1F600)
        $steps = "- [ ] **Step 1 " + ($cjk * 90) + "**`n  - [ ] " + ($cjk * 150) + "`n"
        $repo = New-Repo @{
            '.agent/tickets/T-100/ticket.md' = (New-Ticket 'T-100' -Title ($emoji * 60) -Steps $steps)
            '.agent/tickets/T-200/ticket.md' = (New-Ticket 'T-200' -Title ($emoji * 60) -Steps $steps)
            '.agent/state/current.json'      = '{"activeTicketId":"T-200"}'
        } -Branch ('feat/T-100-' + ('long-branch-name-' * 6))
        $r = Invoke-Hook $repo
        $r.Bytes | Should -BeLessOrEqual 600
        $r.Out.TrimEnd() | Should -Match '\.\.\.$'
        $r.Out | Should -Not -Match ([char]0xFFFD)
    }
    It 'still prints the branch ticket when current.json holds null' {
        $repo = New-Repo @{ '.agent/tickets/T-100/ticket.md' = (New-Ticket 'T-100'); '.agent/state/current.json' = 'null' } -Branch 'chore/T-100'
        $r = Invoke-Hook $repo
        $r.Code | Should -Be 0
        $r.Out | Should -Match 'T-100 \(chore'
    }
    It 'says so when every step is checked' {
        $repo = New-Repo @{ '.agent/tickets/T-100/ticket.md' = (New-Ticket 'T-100' -Steps "- [x] **Step 1**`n  - [x] done`n") } -Branch 'chore/T-100'
        (Invoke-Hook $repo).Out | Should -Match 'none'
    }
    It 'finds the repo from its own location when CLAUDE_PROJECT_DIR is not set' {
        $repo = New-Repo @{ '.agent/tickets/T-100/ticket.md' = (New-Ticket 'T-100') } -Branch 'chore/T-100'
        (Invoke-Hook $repo -NoProjectDir).Out | Should -Match 'T-100'
    }
    It 'ignores the ticket templates folder' {
        $repo = New-Repo @{ '.agent/tickets/_templates/chore.md' = (New-Ticket 'TICKET-ID') } -Branch 'chore/_templates'
        (Invoke-Hook $repo).Out | Should -BeNullOrEmpty
    }
}

Describe 'Invoke-EvalRun keeps the hook out of eval sessions' {
    It 'sets MANGO_SESSION_CONTEXT=off for the session and restores it afterwards' {
        Import-Module (Join-Path $PSScriptRoot '../../scripts/harness/SkillEval.psm1') -Force
        $repo = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Force (Join-Path $repo '.claude/skills/run-tests') | Out-Null
        Set-Content (Join-Path $repo '.claude/skills/run-tests/SKILL.md') "---`nname: run-tests`ndescription: Use when testing.`n---`nB"
        git -C $repo init -q; git -C $repo add -A; git -C $repo -c user.name=t -c user.email=t@t commit -qm init
        $eval = [pscustomobject]@{ id = 1; name = 'one'; prompt = 'p'; setup = @(); checks = @([pscustomobject]@{ type = 'no-edits' }); expectations = @() }
        $seen = @{}
        $inv = { param($WorkDir, $Prompt, $ClaudeArgs) $seen.value = $env:MANGO_SESSION_CONTEXT; '{"result":"ok"}' }.GetNewClosure()
        $before = $env:MANGO_SESSION_CONTEXT
        Invoke-EvalRun -RepoRoot $repo -SkillName run-tests -Eval $eval -Config with_skill -OutDir (Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))) -Invoker $inv | Out-Null
        $seen.value | Should -Be 'off'
        $env:MANGO_SESSION_CONTEXT | Should -Be $before
    }
}
