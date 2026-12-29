#Requires -Version 5.1
# Pester 5+ tests for the E2e lint in scripts/harness/AgentHarness.psm1: tests/e2e/README.md lists
# every spec under tests/e2e/tests/, and nothing else.
# Run: powershell -NoProfile -Command "Invoke-Pester -Path tests/harness -Output Detailed"

BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '../../scripts/harness/AgentHarness.psm1') -Force
    function New-E2eRepo([string[]]$Specs, [string[]]$Listed) {
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Force -Path (Join-Path $root 'tests/e2e/tests') | Out-Null
        foreach ($s in $Specs) { [IO.File]::WriteAllText((Join-Path $root "tests/e2e/tests/$s"), '') }
        $rows = @($Listed | ForEach-Object { "| ``tests/$_`` | What it covers. |" }) -join "`n"
        [IO.File]::WriteAllText((Join-Path $root 'tests/e2e/README.md'), "## What runs`n`n| File | Covers |`n|---|---|`n$rows`n")
        $root
    }
    function Get-E2eFindings($Repo) { @(Invoke-HarnessLint -RepoRoot $Repo -Category E2e) }
}

Describe 'E2e lint' {
    It 'accepts a README that lists every spec and setup file' {
        $repo = New-E2eRepo @('cart.spec.ts', 'auth.setup.ts') @('cart.spec.ts', 'auth.setup.ts')
        @(Get-E2eFindings $repo).Count | Should -Be 0
    }
    It 'flags a spec that the README leaves out' {
        $repo = New-E2eRepo @('cart.spec.ts', 'orders.spec.ts') @('cart.spec.ts')
        (Get-E2eFindings $repo).Message | Should -Be 'tests/orders.spec.ts has no row in the What runs table'
    }
    It 'flags a row whose spec is gone' {
        $repo = New-E2eRepo @('cart.spec.ts') @('cart.spec.ts', 'orders.spec.ts')
        (Get-E2eFindings $repo).Message | Should -Be "tests/orders.spec.ts is listed but doesn't exist"
    }
    It 'flags every spec when the README is missing' {
        $repo = New-E2eRepo @('cart.spec.ts') @()
        Remove-Item (Join-Path $repo 'tests/e2e/README.md')
        @(Get-E2eFindings $repo).Count | Should -Be 1
    }
    It 'reports nothing in a repo without e2e tests' {
        $repo = Join-Path $TestDrive 'no-e2e'
        New-Item -ItemType Directory -Force -Path $repo | Out-Null
        @(Get-E2eFindings $repo).Count | Should -Be 0
    }
}
