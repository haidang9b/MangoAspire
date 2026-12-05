#Requires -Version 5.1
# Pester 5+ tests for the SpecFirst lint in scripts/harness/AgentHarness.psm1: a feature, bug or
# security ticket that has started implementation must link a complete specs/<slug>/ under ## Links.
# Run: powershell -NoProfile -Command "Invoke-Pester -Path tests/harness -Output Detailed"

BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '../../scripts/harness/AgentHarness.psm1') -Force
    function New-Repo([hashtable]$Files) {
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        foreach ($k in $Files.Keys) {
            $p = Join-Path $root $k
            New-Item -ItemType Directory -Force -Path (Split-Path $p) | Out-Null
            [IO.File]::WriteAllText($p, $Files[$k])
        }
        $root
    }
    function Set-File($Repo, $Rel, $Text) {
        $p = Join-Path $Repo $Rel; New-Item -ItemType Directory -Force (Split-Path $p) | Out-Null; [IO.File]::WriteAllText($p, $Text)
    }
    # Steps in the shape of the ticket templates. $Approved ticks the last Step 1 task; $Fixed ticks a Step 2 task.
    function New-Steps([bool]$Approved, [bool]$Fixed) {
        $a = if ($Approved) { 'x' } else { ' ' }
        $f = if ($Fixed) { 'x' } else { ' ' }
        "## Steps`n- [$a] **Step 1 - Reproduce and diagnose**`n  - [x] Identify root cause`n  - [$a] Fix plan approved by the user`n" +
        "- [$f] **Step 2 - Fix**`n  - [$f] Implement the fix`n- [ ] **Step 3 - Verification**`n  - [ ] Tests pass`n"
    }
    function New-Ticket([string]$Id, [string]$Kind = 'bug', [string]$Status = 'in_progress', [string]$Steps = (New-Steps $true $true), [string]$Links = "- Branch:`n- Docs:`n") {
        "---`nid: $Id`nkind: $Kind`nstatus: $Status`ncreatedUtc: 2026-12-06T00:00:00Z`n---`n`n# $Id - title`n`n## Plan`nSee ``specs/elsewhere/`` for context.`n`n$Steps`n## Links`n$Links`n## Decisions`nMoved from ``specs/old-idea/``.`n"
    }
    function Set-Ticket($Repo, $Id, $Text) { Set-File $Repo ".agent/tickets/$Id/ticket.md" $Text }
    function Set-Spec($Repo, $Slug, [string[]]$Files = @('spec.md', 'acceptance-criteria.md', 'test-plan.md')) {
        foreach ($f in $Files) { Set-File $Repo "specs/$Slug/$f" '# x' }
    }
    function Get-SpecFirstFindings($Repo) { @(Invoke-HarnessLint -RepoRoot $Repo -Category SpecFirst) }
}

Describe 'SpecFirst lint' {
    BeforeEach {
        $repo = New-Repo @{ '.agent/tickets/_templates/bug.md' = (New-Ticket 'TICKET-ID' 'bug' 'not_started' (New-Steps $false $false)) }
    }
    It 'accepts a started bug ticket that links a complete spec' {
        Set-Spec $repo 'stock-race'
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Links "- Branch:`n- Docs: ``specs/stock-race/```n")
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'flags a started bug ticket that links no spec' {
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1')
        $f = Get-SpecFirstFindings $repo
        $f.File | Should -Be '.agent/tickets/BUG-1/ticket.md'
        $f.Message | Should -Match 'links no specs/<slug>/'
    }
    It 'flags a <kind> ticket that started without a spec' -TestCases @(@{ kind = 'feature' }, @{ kind = 'security' }) {
        param($kind)
        Set-Ticket $repo 'T-1' (New-Ticket 'T-1' $kind)
        @(Get-SpecFirstFindings $repo).Count | Should -Be 1
    }
    It 'flags a linked spec folder that misses a file' {
        Set-Spec $repo 'stock-race' @('spec.md', 'acceptance-criteria.md')
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Links "- Docs: ``specs/stock-race/```n")
        (Get-SpecFirstFindings $repo).Message | Should -Match 'specs/stock-race/test-plan\.md is missing'
    }
    It 'flags a linked spec folder that does not exist' {
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Links "- Docs: specs/ghost/`n")
        $f = Get-SpecFirstFindings $repo
        @($f).Count | Should -Be 1
        $f.Message | Should -Match 'specs/ghost/, which does not exist'
    }
    It 'reads a spec link on a continuation line of the Docs entry' {
        Set-Spec $repo 'checkout-card-data'
        Set-Ticket $repo 'SEC-1' (New-Ticket 'SEC-1' 'security' -Links "- Docs: ``docs/CHECKOUT_SAGA.md``; spec`n  ``specs/checkout-card-data/`` (spec, acceptance criteria)`n- Memory:`n")
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'does not count a spec named outside ## Links' {
        Set-Spec $repo 'elsewhere'; Set-Spec $repo 'old-idea'
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1')
        @(Get-SpecFirstFindings $repo).Count | Should -Be 1
    }
    It 'treats a ticket whose Step 1 is all ticked as started' {
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Steps (New-Steps $true $false))
        @(Get-SpecFirstFindings $repo).Count | Should -Be 1
    }
    It 'treats a ticket whose Step 1 tasks are all ticked as started, even with the Step 1 heading unticked' {
        $steps = (New-Steps $false $false) -replace '- \[ \] Fix plan approved by the user', '- [x] Fix plan approved by the user'
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Steps $steps)
        @(Get-SpecFirstFindings $repo).Count | Should -Be 1
    }
    It 'treats a skipped approval as ticked' {
        $steps = (New-Steps $false $false) -replace '- \[ \] Fix plan approved by the user', '- [x] ~~Fix plan approved by the user~~ - skipped: direct order'
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Steps $steps)
        @(Get-SpecFirstFindings $repo).Count | Should -Be 1
    }
    It 'treats a completed ticket as started even with no box ticked' {
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Status completed -Steps (New-Steps $false $false))
        @(Get-SpecFirstFindings $repo).Count | Should -Be 1
    }
    It 'does not check a ticket that is waiting for approval of its plan' {
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Status awaiting_approval -Steps (New-Steps $false $false))
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'does not check a <kind> ticket' -TestCases @(@{ kind = 'chore' }, @{ kind = 'refactor' }, @{ kind = 'spike' }) {
        param($kind)
        Set-Ticket $repo 'T-1' (New-Ticket 'T-1' $kind)
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'does not check an abandoned ticket' {
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Status abandoned)
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'does not check the ticket templates' {
        Set-File $repo '.agent/tickets/_templates/bug.md' (New-Ticket 'TICKET-ID' 'bug' 'completed')
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'grandfathers a ticket in the legacy list' {
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1')
        Set-File $repo 'scripts/harness/spec-first-legacy.txt' "# header`nBUG-1  # implemented before the spec-first rule`n"
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'still checks a ticket that is not in the legacy list' {
        Set-Ticket $repo 'BUG-2' (New-Ticket 'BUG-2')
        Set-File $repo 'scripts/harness/spec-first-legacy.txt' "BUG-1  # implemented before the spec-first rule`n"
        (Get-SpecFirstFindings $repo).File | Should -Be '.agent/tickets/BUG-2/ticket.md'
    }
    It 'flags a legacy entry without a reason' {
        Set-File $repo 'scripts/harness/spec-first-legacy.txt' "BUG-1`n"
        (Get-SpecFirstFindings $repo).File | Should -Be 'scripts/harness/spec-first-legacy.txt'
    }
    It 'reports nothing for a repo without tickets' { @(Get-SpecFirstFindings (New-Repo @{ 'AGENTS.md' = '# A' })).Count | Should -Be 0 }
    It 'reads CRLF tickets' {
        Set-Ticket $repo 'BUG-1' ((New-Ticket 'BUG-1' -Status awaiting_approval -Steps (New-Steps $false $false)) -replace "`n", "`r`n")
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
        Set-Ticket $repo 'BUG-1' ((New-Ticket 'BUG-1') -replace "`n", "`r`n")
        @(Get-SpecFirstFindings $repo).Count | Should -Be 1
    }
}
