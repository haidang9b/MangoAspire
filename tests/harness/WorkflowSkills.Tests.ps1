#Requires -Version 5.1
# Pester 5+ contract for the project's own workflow skills, which replaced the superpowers plugin
# (HARNESS-SKILLS-001): feature work, bug fixing and root cause analysis each keep a skill, a route
# from the ticket workflow, a template task and an eval set.
# Run: powershell -NoProfile -Command "Invoke-Pester -Path tests/harness/WorkflowSkills.Tests.ps1 -Output Detailed"

BeforeAll {
    $root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
    function Read-RepoFile([string]$Rel) { [IO.File]::ReadAllText((Join-Path $root $Rel)) }
    # The part of a markdown file from the line matching $Start up to the next line matching $End.
    function Get-Section([string]$Text, [string]$Start, [string]$End) {
        $m = [regex]::Match($Text, "(?ms)^$Start.*?(?=^$End|\z)")
        if (-not $m.Success) { throw "no section starting with '$Start'" }
        $m.Value
    }
}

Describe 'Superpowers plugin removal' {
    It 'enables no superpowers plugin in the project settings' {
        $settings = Read-RepoFile '.claude/settings.json' | ConvertFrom-Json
        $names = @()
        if ($settings.PSObject.Properties['enabledPlugins']) { $names = @($settings.enabledPlugins.PSObject.Properties.Name) }
        @($names | Where-Object { $_ -like 'superpowers*' }) | Should -BeNullOrEmpty
    }
    It 'sends no agent to a superpowers skill from a plan' {
        $hits = @(Get-ChildItem (Join-Path $root 'specs') -Recurse -File -Filter 'plan.md' |
                Where-Object { [IO.File]::ReadAllText($_.FullName).Contains('superpowers:') } | ForEach-Object { $_.Directory.Name })
        $hits | Should -BeNullOrEmpty
    }
    It 'flags a superpowers skill named in a harness file' {
        Import-Module (Join-Path $root 'scripts/harness/AgentHarness.psm1') -Force
        $repo = Join-Path $TestDrive 'stale'
        New-Item -ItemType Directory -Force $repo | Out-Null
        [IO.File]::WriteAllText((Join-Path $repo 'AGENTS.md'), 'Use superpowers:brainstorming first.')
        @(Invoke-HarnessLint -RepoRoot $repo -Category Staleness).Count | Should -Be 1
    }
}

Describe 'Workflow skills' {
    It 'ships <skill> (user-only: <userOnly>) with an eval set' -TestCases @(
        @{ skill = 'diagnose-bug'; userOnly = $false }
        @{ skill = 'tdd'; userOnly = $false }
        @{ skill = 'grill-requirement'; userOnly = $true }
        @{ skill = 'slice-spec'; userOnly = $true }
    ) {
        param($skill, $userOnly)
        $front = Get-Section (Read-RepoFile ".claude/skills/$skill/SKILL.md") '---' '# '
        ($front -match '(?m)^disable-model-invocation:\s*true\s*$') | Should -Be $userOnly
        Join-Path $root "tests/skill-evals/$skill/evals.json" | Should -Exist
    }
    It 'points at every reference file of <skill>' -TestCases @(@{ skill = 'diagnose-bug' }, @{ skill = 'tdd' }) {
        param($skill)
        $body = Read-RepoFile ".claude/skills/$skill/SKILL.md"
        $refs = @(Get-ChildItem (Join-Path $root ".claude/skills/$skill/references") -File)
        $refs.Count | Should -BeGreaterThan 0
        @($refs | Where-Object { -not $body.Contains("references/$($_.Name)") } | ForEach-Object { $_.Name }) | Should -BeNullOrEmpty
    }
    It 'keeps the upstream MIT notice and names <skill> as derived' -TestCases @(
        @{ skill = 'diagnose-bug' }, @{ skill = 'tdd' }, @{ skill = 'grill-requirement' }, @{ skill = 'slice-spec' }
    ) {
        param($skill)
        $notice = Read-RepoFile '.claude/skills/THIRD-PARTY-NOTICES.md'
        $notice | Should -Match 'Copyright \(c\) 2026 Matt Pocock'
        $notice | Should -Match 'The above copyright notice and this permission notice shall be included'
        $notice.Contains(".claude/skills/$skill/") | Should -BeTrue
    }
}

Describe 'Root cause analysis' {
    It 'asks the report for <section>' -TestCases @(
        @{ section = 'Summary' }, @{ section = 'Reproduction' }, @{ section = 'Causal chain' }, @{ section = 'Ruled out' }
        @{ section = 'Blast radius' }, @{ section = 'Why it escaped' }, @{ section = 'Actions' }, @{ section = 'Unknowns' }
    ) {
        param($section)
        Read-RepoFile '.claude/skills/diagnose-bug/references/rca.md' | Should -Match "(?m)^## $section\s*$"
    }
}

Describe 'Ticket workflow routing' {
    It 'routes implement-ticket <step> to <skill>' -TestCases @(
        @{ step = 'Step 1'; skill = 'diagnose-bug' }
        @{ step = 'Step 2'; skill = 'tdd' }
        @{ step = 'Step 3'; skill = 'code-review' }
    ) {
        param($step, $skill)
        $section = Get-Section (Read-RepoFile '.claude/skills/implement-ticket/SKILL.md') "## $step" '## '
        $section.Contains('`' + $skill + '`') | Should -BeTrue
    }
    It 'gives the <kind> template a <skill> task in <step>' -TestCases @(
        @{ kind = 'bug'; step = 'Step 1'; skill = 'diagnose-bug' }
        @{ kind = 'bug'; step = 'Step 2'; skill = 'tdd' }
        @{ kind = 'bug'; step = 'Step 3'; skill = 'code-review' }
        @{ kind = 'feature'; step = 'Step 2'; skill = 'tdd' }
        @{ kind = 'feature'; step = 'Step 3'; skill = 'code-review' }
        @{ kind = 'security'; step = 'Step 2'; skill = 'tdd' }
        @{ kind = 'security'; step = 'Step 3'; skill = 'code-review' }
    ) {
        param($kind, $step, $skill)
        $section = Get-Section (Read-RepoFile ".agent/tickets/_templates/$kind.md") "- \[ \] \*\*$step" '(- \[ \] \*\*Step|## )'
        $section | Should -Match "(?m)^  - \[ \] .*\($skill\b"
    }
    It 'puts the regression test before the fix in the bug template' {
        $section = Get-Section (Read-RepoFile '.agent/tickets/_templates/bug.md') '- \[ \] \*\*Step 2' '(- \[ \] \*\*Step|## )'
        $section.IndexOf('regression test') | Should -BeLessThan $section.IndexOf('Implement the fix')
        $section.IndexOf('regression test') | Should -BeGreaterThan 0
    }
    It 'names <skill> in AGENTS.md, which every agent reads' -TestCases @(
        @{ skill = '`diagnose-bug`' }, @{ skill = '`tdd`' }, @{ skill = '`/grill-requirement`' }, @{ skill = '`/slice-spec`' }
    ) {
        param($skill)
        (Read-RepoFile 'AGENTS.md').Contains($skill) | Should -BeTrue
    }
}
