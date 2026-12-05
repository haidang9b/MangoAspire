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
    function New-Ticket([string]$Id, [string]$Kind = 'bug', [string]$Status = 'in_progress', [string]$Steps = (New-Steps $true $true), [string]$Links = "- Branch:`n- Docs:`n", [string]$Created = '2026-12-06T00:00:00Z') {
        "---`nid: $Id`nkind: $Kind`nstatus: $Status`ncreatedUtc: $Created`n---`n`n# $Id - title`n`n## Plan`nSee ``specs/elsewhere/`` for context.`n`n$Steps`n## Links`n$Links`n## Decisions`nMoved from ``specs/old-idea/``.`n"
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
        # ticket.md, the name the lint reads, so the test fails if the '_' folder skip is removed.
        Set-File $repo '.agent/tickets/_templates/ticket.md' (New-Ticket 'TICKET-ID' 'bug' 'completed')
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'grandfathers a ticket in the legacy list' {
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Created '2026-12-04T10:00:00Z')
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

Describe 'SpecFirst lint: tickets that do not follow the template' {
    BeforeEach { $repo = New-Repo @{ 'AGENTS.md' = '# A' } }
    It 'flags a started bug ticket without a spec whose progress is <layout>' -TestCases @(
        @{ layout = 'unbolded Step headings'; steps = "## Steps`n- [x] Step 1 - Plan`n  - [x] Plan approved by the user`n- [x] Step 2 - Fix`n  - [x] Implement`n" }
        @{ layout = 'a plain checklist'; steps = "## Steps`n- [x] Write the fix`n- [x] Add a test`n" }
        @{ layout = 'Step subheadings'; steps = "## Steps`n### Step 1`n- [x] Plan approved`n### Step 2`n- [x] Implement`n" }
        @{ layout = 'asterisk bullets'; steps = "## Steps`n* [x] **Step 1 - Plan**`n* [x] **Step 2 - Fix**`n" }
        @{ layout = 'a Progress section instead of Steps'; steps = "## Progress`n- [x] Implemented the fix`n" }
    ) {
        param($layout, $steps)
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Status awaiting_approval -Steps $steps)
        @(Get-SpecFirstFindings $repo).Count | Should -Be 1
    }
    It 'does not flag a fresh ticket with unbolded Step headings' {
        $steps = "## Steps`n- [ ] Step 1 - Plan`n  - [x] Identify root cause`n  - [ ] Plan approved by the user`n- [ ] Step 2 - Fix`n  - [ ] Implement`n"
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Status awaiting_approval -Steps $steps)
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'does not flag a plain checklist with nothing ticked' {
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Steps "## Steps`n- [ ] Write the fix`n- [ ] Add a test`n")
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'reads the kind <kind>' -TestCases @(@{ kind = 'bug  # regression' }, @{ kind = '"bug"' }, @{ kind = 'Bug' }) {
        param($kind)
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' $kind)
        (Get-SpecFirstFindings $repo).Message | Should -Match 'links no specs/<slug>/'
    }
    It 'flags a ticket with no kind' {
        Set-Ticket $repo 'BUG-1' ((New-Ticket 'BUG-1') -replace "kind: bug`n", '')
        (Get-SpecFirstFindings $repo).Message | Should -Match 'no kind'
    }
    It 'flags a ticket whose kind is not one of the six' {
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' 'hotfix' -Status awaiting_approval -Steps (New-Steps $false $false))
        (Get-SpecFirstFindings $repo).Message | Should -Match "kind 'hotfix'"
    }
    It 'treats status Completed as completed' {
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Status Completed -Steps (New-Steps $false $false))
        @(Get-SpecFirstFindings $repo).Count | Should -Be 1
    }
}

Describe 'SpecFirst lint: spec links' {
    BeforeEach {
        $repo = New-Repo @{ 'AGENTS.md' = '# A' }
        Set-Spec $repo 'foo'
    }
    It 'reads a spec linked as <form>' -TestCases @(
        @{ form = 'a relative markdown link'; links = "- Docs: [spec](../../specs/foo/spec.md)`n" }
        @{ form = 'a Windows path'; links = "- Docs: specs\foo\`n" }
        @{ form = 'a Files entry'; links = "- Files: ``specs/foo/spec.md```n" }
    ) {
        param($form, $links)
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Links $links)
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'reads a Links heading written with a colon' {
        Set-Ticket $repo 'BUG-1' ((New-Ticket 'BUG-1' -Links "- Docs: ``specs/foo/```n") -replace '## Links', '## Links:')
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'does not count a spec link inside <where>' -TestCases @(
        @{ where = 'an HTML comment'; links = "<!-- e.g. specs/foo/ -->`n- Docs:`n" }
        @{ where = 'a fenced block'; links = "``````text`nspecs/foo/`n```````n- Docs:`n" }
    ) {
        param($where, $links)
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Links $links)
        @(Get-SpecFirstFindings $repo).Count | Should -Be 1
    }
    It 'does not count a specs folder nested in another path' {
        Set-Ticket $repo 'BUG-1' (New-Ticket 'BUG-1' -Links "- Docs: ``docs/specs/foo/``, ``tests\e2e\specs\foo\```n")
        @(Get-SpecFirstFindings $repo).Count | Should -Be 1
    }
}

Describe 'SpecFirst lint: the legacy list is closed' {
    BeforeEach {
        $repo = New-Repo @{ 'scripts/harness/spec-first-legacy.txt' = "OLD-1  # implemented before the spec-first rule`n" }
    }
    It 'accepts a legacy entry whose ticket was created before the rule' {
        Set-Ticket $repo 'OLD-1' (New-Ticket 'OLD-1' -Created '2026-12-04T17:24:32Z')
        @(Get-SpecFirstFindings $repo).Count | Should -Be 0
    }
    It 'accepts a legacy entry whose ticket lives on another branch' { @(Get-SpecFirstFindings $repo).Count | Should -Be 0 }
    It 'flags a legacy entry whose ticket was created on or after the rule' {
        Set-Ticket $repo 'OLD-1' (New-Ticket 'OLD-1' -Created '2026-12-05T00:00:00Z')
        $f = Get-SpecFirstFindings $repo
        $f.File | Should -Contain 'scripts/harness/spec-first-legacy.txt'
        ($f.Message -join ' ') | Should -Match 'OLD-1.*2026-12-05'
    }
    It 'flags a legacy entry whose ticket has <created>' -TestCases @(
        @{ created = 'the template placeholder date'; value = '1970-01-01T00:00:00Z' }
        @{ created = 'an unreadable date'; value = 'yesterday' }
    ) {
        param($created, $value)
        Set-Ticket $repo 'OLD-1' (New-Ticket 'OLD-1' -Created $value)
        (Get-SpecFirstFindings $repo).File | Should -Contain 'scripts/harness/spec-first-legacy.txt'
    }
    It 'flags a legacy entry whose ticket has no createdUtc' {
        Set-Ticket $repo 'OLD-1' ((New-Ticket 'OLD-1') -replace "createdUtc: [^`n]*`n", '')
        (Get-SpecFirstFindings $repo).File | Should -Contain 'scripts/harness/spec-first-legacy.txt'
    }
    It 'pins the legacy list to the 11 tickets that started before the rule' {
        $path = Join-Path $PSScriptRoot '../../scripts/harness/spec-first-legacy.txt'
        $ids = @([IO.File]::ReadAllLines($path) | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') } | ForEach-Object { ($_ -split '\s+')[0] })
        $ids | Should -Be @('COUPON-ADMIN-001', 'I18N-REACT', 'IDENTITY-TOGGLE-001', 'OPENIDENTITY-001', 'UI-REDESIGN-001',
            'SEC-DEPS-001', 'SEC-DEPS-002', 'SEC-LOG-001', 'REL-OUTBOX-001', 'REL-SAGA-001', 'SEC-AUTH-001')
    }
}
