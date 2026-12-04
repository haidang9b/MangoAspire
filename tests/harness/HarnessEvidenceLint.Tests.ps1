#Requires -Version 5.1
# Pester 5+ tests for the evidence lint rules in scripts/harness/AgentHarness.psm1: hook wiring,
# agent tool access, and evidence for ticked acceptance criteria.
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
    function Lint($Repo, $Cat) { @(Invoke-HarnessLint -RepoRoot $Repo -Category $Cat) }
    $hookCmd = 'powershell -NoProfile -ExecutionPolicy Bypass -File \"$env:CLAUDE_PROJECT_DIR/.claude/hooks/session-context.ps1\"'
    function Settings([string]$Hook) { '{"hooks":{"SessionStart":[{"matcher":"startup|resume","hooks":[' + $Hook + ']}]}}' }
}

Describe 'Hooks lint' {
    BeforeEach {
        $repo = New-Repo @{
            '.claude/settings.json'             = (Settings ('{"type":"command","shell":"powershell","command":"' + $hookCmd + '","timeout":10}'))
            '.claude/hooks/session-context.ps1' = "exit 0`n"
        }
    }
    It 'accepts a wired hook with a timeout' { @(Lint $repo Hooks).Count | Should -Be 0 }
    It 'accepts a repo with no hooks at all' { @(Lint (New-Repo @{ 'AGENTS.md' = '# A' }) Hooks).Count | Should -Be 0 }
    It 'flags a hook script that settings.json never runs' {
        Set-File $repo '.claude/hooks/track-skill.ps1' "exit 0`n"
        $f = Lint $repo Hooks
        $f.File | Should -Contain '.claude/hooks/track-skill.ps1'
        $f.Message -join ' ' | Should -Match 'not wired'
    }
    It 'flags a wired hook path that does not exist' {
        Remove-Item (Join-Path $repo '.claude/hooks/session-context.ps1')
        (Lint $repo Hooks).Message -join ' ' | Should -Match 'session-context\.ps1.*does not exist'
    }
    It 'flags a command hook without a timeout' {
        Set-File $repo '.claude/settings.json' (Settings ('{"type":"command","command":"' + $hookCmd + '"}'))
        (Lint $repo Hooks).Message -join ' ' | Should -Match 'timeout'
    }
    It 'flags a PowerShell hook script with non-ASCII bytes' {
        Set-File $repo '.claude/hooks/session-context.ps1' ("# dash " + [char]0x2014 + "`nexit 0`n")
        (Lint $repo Hooks).Message -join ' ' | Should -Match 'ASCII'
    }
    It 'flags settings.json that is not valid JSON' {
        Set-File $repo '.claude/settings.json' '{ "hooks": '
        (Lint $repo Hooks).File | Should -Contain '.claude/settings.json'
    }
}

Describe 'Agents tool-access lint' {
    BeforeEach {
        $repo = New-Repo @{ 'AGENTS.md' = '# A' }
        function Agent($Front, $Body = 'Review the change.') {
            Set-File $repo '.claude/agents/reviewer.md' ("---`nname: reviewer`ndescription: Reviews.`n$Front---`n$Body")
            @(Lint $repo Agents)
        }
    }
    It 'flags an agent that declares neither tools nor disallowedTools' {
        (Agent '').Message -join ' ' | Should -Match 'tools'
    }
    It 'accepts an agent that declares its tools' { @(Agent "tools: Read, Grep, Glob`n").Count | Should -Be 0 }
    It 'flags an agent that says it does not edit files but still has Edit or Write' {
        (Agent "disallowedTools: WebFetch`n" 'Do not edit files.').Message -join ' ' | Should -Match 'Edit'
    }
    It 'flags a read-only agent whose tools list includes Write' {
        (Agent "tools: Read, Write`n" 'You are read-only.').Message -join ' ' | Should -Match 'Write'
    }
    It 'accepts a read-only agent that withholds Edit and Write' {
        @(Agent "disallowedTools: Edit, Write, NotebookEdit`n" 'Do not edit files.').Count | Should -Be 0
    }
    It 'flags a read-only agent that can still use NotebookEdit' {
        (Agent "disallowedTools: Edit, Write`n" 'Do not edit files.').Message -join ' ' | Should -Match 'NotebookEdit'
    }
    It 'accepts a read-only agent whose tools list has no write tool' {
        @(Agent "tools:`n  - Read`n  - Grep`n" 'Never modify code.').Count | Should -Be 0
    }
    It 'does not treat "never target private members" as read-only' {
        @(Agent "tools: Read, Edit, Write`n" 'Never target private members directly.').Count | Should -Be 0
    }
}

Describe 'Specs AC evidence lint' {
    BeforeEach {
        $repo = New-Repo @{
            'specs/_template/spec.md'                = '**Status:** draft | in-review | approved | shipped'
            'specs/_template/acceptance-criteria.md' = '- [ ] AC-1: Given'
            'specs/_template/test-plan.md'           = '| AC-1 | x |'
            'specs/a/spec.md'                        = "**Status:** approved`n"
            'specs/a/test-plan.md'                   = "| AC | Unit |`n|---|---|`n| AC-1 | x |`n| AC-2 | x |`n"
            'tests/harness/X.Tests.ps1'              = "Describe 'x' {`n    It 'flags drift' { }`n    It ""keeps the cap"" { }`n    It 'computes Cohen''s kappa' { }`n    It 'rejects <case>' -TestCases @(@{ case = 'duplicate ids' }, @{ case = 'missing prompt' }) { }`n    It 'uses a fixture' { `$f = ""It 'phantom test' { }"" }`n}`n"
            'tests/Services/A.Tests/GetTests.cs'     = 'public void Get_When_Missing_Then_NotFound() { }'
        }
        function Get-AcFindings($Text) { Set-File $repo 'specs/a/acceptance-criteria.md' $Text; @(Lint $repo Specs) }
    }
    It 'accepts a ticked AC with evidence that cites existing tests' {
        $t = "- [x] AC-1: Given a when b then c`n  - Evidence: ``-Check`` -> OK. Pester: ``flags drift``, ``keeps the cap`` and ``computes Cohen's kappa``.`n" +
            "- [x] AC-2: Given d when e then f`n  - Evidence: xUnit ``Get_When_Missing_Then_NotFound``; Pester: ``rejects duplicate ids``.`n"
        @(Get-AcFindings $t).Count | Should -Be 0
    }
    It 'does not require evidence for an unticked AC' { @(Get-AcFindings "- [ ] AC-1: Given a`n- [ ] AC-2: Given b`n").Count | Should -Be 0 }
    It 'flags a ticked AC without an Evidence sub-item' {
        $f = Get-AcFindings "- [x] AC-1: Given a when b then c`n- [ ] AC-2: Given d`n"
        $f.Message -join ' ' | Should -Match 'AC-1.*Evidence'
    }
    It 'flags evidence that cites nothing in backticks' {
        (Get-AcFindings "- [x] AC-1: Given a`n  - Evidence: it works on my machine`n- [ ] AC-2: x`n").Message -join ' ' | Should -Match 'cite'
    }
    It 'flags a cited Pester test that no It block defines' {
        (Get-AcFindings "- [x] AC-1: Given a`n  - Evidence: Pester: ``flags drift``, ``invents a test``.`n- [ ] AC-2: x`n").Message -join ' ' | Should -Match 'invents a test'
    }
    It 'flags a cited xUnit test method that does not exist' {
        (Get-AcFindings "- [x] AC-1: Given a`n  - Evidence: ``Get_When_Gone_Then_Throws`` passes.`n- [ ] AC-2: x`n").Message -join ' ' | Should -Match 'Get_When_Gone_Then_Throws'
    }
    It 'reads evidence that continues on the next indented line' {
        @(Get-AcFindings "- [x] AC-1: Given a`n  - Evidence: the run`n    ``-Check`` -> OK.`n- [ ] AC-2: x`n").Count | Should -Be 0
    }
    It 'does not accept a title that appears only inside a string' {
        (Get-AcFindings "- [x] AC-1: Given a`n  - Evidence: Pester: ``phantom test``.`n- [ ] AC-2: x`n").Message -join ' ' | Should -Match 'phantom test'
    }
    It 'does not treat a placeholder title as a wildcard' {
        (Get-AcFindings "- [x] AC-1: Given a`n  - Evidence: Pester: ``rejects anything at all``.`n- [ ] AC-2: x`n").Message -join ' ' | Should -Match 'rejects anything at all'
    }
    It 'reads evidence separated from its AC by a blank line' {
        @(Get-AcFindings "- [x] AC-1: Given a`n`n  - Evidence: ``dotnet test`` -> Passed!`n- [ ] AC-2: x`n").Count | Should -Be 0
    }
    It 'checks ticked non-functional items too' {
        (Get-AcFindings "- [ ] AC-1: a`n- [ ] AC-2: b`n`n## Non-functional`n- [x] Performance: fast`n").Message -join ' ' | Should -Match 'Performance'
    }
}
