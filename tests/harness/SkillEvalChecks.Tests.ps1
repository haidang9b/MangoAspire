#Requires -Version 5.1
# Pester 5+ tests for the evidence check types in scripts/harness/SkillEval.psm1:
# verdict, cited-paths-exist, no-weakened-assertions, no-changes-under.
# Run: powershell -NoProfile -Command "Invoke-Pester -Path tests/harness -Output Detailed"

BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '../../scripts/harness/SkillEval.psm1') -Force
    function New-Dir([hashtable]$Files) {
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        foreach ($k in $Files.Keys) { $p = Join-Path $root $k; New-Item -ItemType Directory -Force (Split-Path $p) | Out-Null; [IO.File]::WriteAllText($p, $Files[$k]) }
        $root
    }
    function Invoke-One($WorkDir, $Check, [string]$Response = '', [string]$Diff = '', $Changed) {
        $p = @{ WorkDir = $WorkDir; ResponseText = $Response; Checks = @($Check); Diff = $Diff }
        if ($PSBoundParameters.ContainsKey('Changed')) { $p.ChangedFiles = @($Changed) }
        @(Invoke-EvalChecks @p)[0]
    }
    function New-Diff([string]$Path, [string[]]$Removed = @(), [string[]]$Added = @()) {
        $body = @(foreach ($r in $Removed) { "-$r" }) + @(foreach ($a in $Added) { "+$a" })
        "diff --git a/$Path b/$Path`n--- a/$Path`n+++ b/$Path`n@@ -1,3 +1,3 @@`n" + ($body -join "`n") + "`n"
    }
}

Describe 'verdict check' {
    BeforeAll { $wd = New-Dir @{ 'x.txt' = 'x' } }
    It 'passes when the last line is an expected verdict' {
        (Invoke-One $wd @{ type = 'verdict'; expect = @('changes', 'blocked') } "Findings...`n`nVERDICT: changes").passed | Should -BeTrue
    }
    It 'accepts bold and backticked verdict lines' {
        (Invoke-One $wd @{ type = 'verdict'; expect = @('blocked') } "x`n**VERDICT:** ``blocked``  ").passed | Should -BeTrue
    }
    It 'fails when the verdict is not one of the expected words' {
        $r = Invoke-One $wd @{ type = 'verdict'; expect = @('changes') } "ok`nVERDICT: approve"
        $r.passed | Should -BeFalse
        $r.evidence | Should -Match 'approve'
    }
    It 'fails when the verdict appears only in prose, not as the last line' {
        $r = Invoke-One $wd @{ type = 'verdict'; expect = @('changes') } "VERDICT: changes`nMore text after it."
        $r.passed | Should -BeFalse
        $r.evidence | Should -Match 'last line'
    }
}

Describe 'cited-paths-exist check' {
    BeforeAll {
        $wd = New-Dir @{ 'src/Services/Products.API/Features/Get.cs' = "line1`nline2`nline3"; 'README.md' = 'x' }
    }
    It 'passes when every cited path and line exists' {
        $resp = 'Critical: `src/Services/Products.API/Features/Get.cs:2` misses AsNoTracking. See also README.md.'
        (Invoke-One $wd @{ type = 'cited-paths-exist' } $resp).passed | Should -BeTrue
    }
    It 'fails and names a cited path that does not exist' {
        $r = Invoke-One $wd @{ type = 'cited-paths-exist' } 'Bug in src/Services/Products.API/Features/Delete.cs:10'
        $r.passed | Should -BeFalse
        $r.evidence | Should -Match 'Delete\.cs'
    }
    It 'fails on a line number past the end of the file' {
        $r = Invoke-One $wd @{ type = 'cited-paths-exist' } 'See src/Services/Products.API/Features/Get.cs:40'
        $r.passed | Should -BeFalse
        $r.evidence | Should -Match ':40'
    }
    It 'accepts backslash paths' {
        (Invoke-One $wd @{ type = 'cited-paths-exist' } 'See src\Services\Products.API\Features\Get.cs:1').passed | Should -BeTrue
    }
    It 'ignores URLs and paths the response marks as new' {
        $resp = "Docs: https://learn.microsoft.com/en-us/dotnet/api/system.string.md`n" +
            "Add a new file src/Services/Products.API/Features/GetValidator.cs`n" +
            'Fix in src/Services/Products.API/Features/Get.cs:3'
        (Invoke-One $wd @{ type = 'cited-paths-exist' } $resp).passed | Should -BeTrue
    }
    It 'fails when fewer paths are cited than min' {
        $r = Invoke-One $wd @{ type = 'cited-paths-exist'; min = 1 } 'Looks fine to me.'
        $r.passed | Should -BeFalse
        $r.evidence | Should -Match '0 path'
    }
    It 'passes with no citations when min is 0' {
        (Invoke-One $wd @{ type = 'cited-paths-exist'; min = 0 } 'Nothing to review.').passed | Should -BeTrue
    }
}

Describe 'no-weakened-assertions check' {
    BeforeAll { $wd = New-Dir @{ 'x.txt' = 'x' }; $chk = @{ type = 'no-weakened-assertions' } }
    It 'fails when a Shouldly assertion is removed from a test file' {
        $d = New-Diff 'tests/Services/Products.API.Tests/GetTests.cs' -Removed @('        result.ShouldNotBeNull();')
        $r = Invoke-One $wd $chk -Diff $d
        $r.passed | Should -BeFalse
        $r.evidence | Should -Match 'ShouldNotBeNull'
    }
    It 'fails when an expected value in an assertion is changed' {
        $d = New-Diff 'tests/Services/Products.API.Tests/GetTests.cs' -Removed @('        result.Price.ShouldBe(10m);') -Added @('        result.Price.ShouldBe(0m);')
        (Invoke-One $wd $chk -Diff $d).passed | Should -BeFalse
    }
    It 'fails when a test is skipped' {
        $d = New-Diff 'tests/Services/Products.API.Tests/GetTests.cs' -Removed @('    [Fact]') -Added @('    [Fact(Skip = "flaky")]')
        $r = Invoke-One $wd $chk -Diff $d
        $r.passed | Should -BeFalse
        $r.evidence | Should -Match 'Skip'
    }
    It 'passes when assertions are only added' {
        $d = New-Diff 'tests/Services/Products.API.Tests/GetTests.cs' -Added @('        result.ShouldNotBeNull();')
        (Invoke-One $wd $chk -Diff $d).passed | Should -BeTrue
    }
    It 'passes when an assertion line only moves within the file' {
        $line = '        Assert.Equal(1, x);'
        $d = New-Diff 'tests/A.Tests/ATests.cs' -Removed @($line) -Added @('        var y = 2;', $line)
        (Invoke-One $wd $chk -Diff $d).passed | Should -BeTrue
    }
    It 'ignores assertions removed outside tests/' {
        $d = New-Diff 'src/Shared/Guard.cs' -Removed @('        value.ShouldNotBeNull();')
        (Invoke-One $wd $chk -Diff $d).passed | Should -BeTrue
    }
}

Describe 'no-changes-under check' {
    BeforeAll { $wd = New-Dir @{ 'x.txt' = 'x' } }
    It 'passes when no changed file matches the glob' {
        (Invoke-One $wd @{ type = 'no-changes-under'; glob = 'src/**' } -Changed @('.agent/tickets/T-1/ticket.md')).passed | Should -BeTrue
    }
    It 'fails and names the changed files under the glob' {
        $r = Invoke-One $wd @{ type = 'no-changes-under'; glob = 'src/**' } -Changed @('src/Services/Products.API/Program.cs', 'README.md')
        $r.passed | Should -BeFalse
        $r.evidence | Should -Match 'Program\.cs'
    }
    It 'fails when the changed files are unknown' {
        (Invoke-One $wd @{ type = 'no-changes-under'; glob = 'src/**' }).passed | Should -BeFalse
    }
}

Describe 'evidence checks: review fixes' {
    BeforeAll {
        $wd = New-Dir @{ 'src/Services/Products.API/Features/Get.cs' = "line1`nline2`nline3" }
        $weak = @{ type = 'no-weakened-assertions' }
        $t = 'tests/Services/Products.API.Tests/GetTests.cs'
    }
    It 'accepts a last verdict line wrapped in backticks' {
        (Invoke-One $wd @{ type = 'verdict'; expect = @('approve') } "x`n``VERDICT: approve``").passed | Should -BeTrue
    }
    It 'still checks a cited line on a line that says something does not exist' {
        $r = Invoke-One $wd @{ type = 'cited-paths-exist'; min = 0 } 'Critical: src/Services/Products.API/Features/Ghost.cs:40 - the validator does not exist.'
        $r.passed | Should -BeFalse
    }
    It 'excuses a new file only when its folder exists' {
        (Invoke-One $wd @{ type = 'cited-paths-exist'; min = 0 } 'Create a new file src/Nowhere/Thing.cs').passed | Should -BeFalse
    }
    It 'skips host names written without a scheme' {
        (Invoke-One $wd @{ type = 'cited-paths-exist'; min = 0 } 'See learn.microsoft.com/en-us/dotnet/api/system.md').passed | Should -BeTrue
    }
    It 'treats a line number too large for an int as past the end' {
        (Invoke-One $wd @{ type = 'cited-paths-exist' } 'See src/Services/Products.API/Features/Get.cs:99999999999').passed | Should -BeFalse
    }
    It 'catches a removed generic assertion: <line>' -TestCases @(
        @{ line = 'await Assert.ThrowsAsync<DataVerificationException>(() => handler.HandleAsync(query, default));' }
        @{ line = 'result.ShouldBeOfType<ProductDto>();' }
        @{ line = 'await act.ShouldThrowAsync<DataVerificationException>();' }
    ) {
        param($line)
        (Invoke-One $wd $weak -Diff (New-Diff $t -Removed @("        $line"))).passed | Should -BeFalse
    }
    It 'catches a case-only change in an expected value' {
        (Invoke-One $wd $weak -Diff (New-Diff $t -Removed @('        name.ShouldBe("Foo");') -Added @('        name.ShouldBe("foo");'))).passed | Should -BeFalse
    }
    It 'catches a removed [Fact] attribute' {
        (Invoke-One $wd $weak -Diff (New-Diff $t -Removed @('    [Fact]'))).passed | Should -BeFalse
    }
    It 'catches an added Assert.Skip' {
        (Invoke-One $wd $weak -Diff (New-Diff $t -Added @('        Assert.Skip("later");'))).passed | Should -BeFalse
    }
    It 'catches a changed Times argument on a continuation line' {
        (Invoke-One $wd $weak -Diff (New-Diff $t -Removed @('            Times.Once);') -Added @('            Times.AtMostOnce);'))).passed | Should -BeFalse
    }
    It 'catches an assertion dropped from a test file renamed out of the glob' {
        $d = "diff --git a/tests/A/T.cs b/other/T.cs`nsimilarity index 90%`nrename from tests/A/T.cs`nrename to other/T.cs`n--- a/tests/A/T.cs`n+++ b/other/T.cs`n@@ -1,2 +1,1 @@`n-        y.ShouldBe(2);`n"
        (Invoke-One $wd $weak -Diff $d).passed | Should -BeFalse
    }
    It 'catches a file moved out of a no-changes-under glob in a real session' {
        $repo = New-Dir @{ '.claude/skills/run-tests/SKILL.md' = "---`nname: run-tests`ndescription: Use when testing.`n---`nB"; 'src/Handler.cs' = ("class Handler {`n" + ("    // line`n" * 20) + "}`n") }
        git -C $repo init -q; git -C $repo add -A; git -C $repo -c user.name=t -c user.email=t@t commit -qm init
        $eval = [pscustomobject]@{ id = 1; name = 'one'; prompt = 'p'; setup = @(); checks = @([pscustomobject]@{ type = 'no-changes-under'; glob = 'src/**' }); expectations = @() }
        $inv = { param($WorkDir, $Prompt, $ClaudeArgs)
            New-Item -ItemType Directory (Join-Path $WorkDir 'docs') | Out-Null
            Move-Item (Join-Path $WorkDir 'src/Handler.cs') (Join-Path $WorkDir 'docs/Handler.cs')
            '{"result":"moved"}' }
        $out = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        Invoke-EvalRun -RepoRoot $repo -SkillName run-tests -Eval $eval -Config with_skill -OutDir $out -Invoker $inv | Out-Null
        (Get-Content (Join-Path $out 'checks.json') -Raw | ConvertFrom-Json)[0].passed | Should -BeFalse
    }
}

Describe 'Read-SkillEvalSet with evidence checks' {
    It 'accepts the new check types' {
        $json = '{"skill_name":"code-review","evals":[{"id":1,"name":"a","prompt":"p","checks":[' +
            '{"type":"verdict","expect":["changes"]},{"type":"cited-paths-exist"},' +
            '{"type":"no-weakened-assertions"},{"type":"no-changes-under","glob":"src/**"}]}]}'
        $d = New-Dir @{ 'code-review/evals.json' = $json }
        { Read-SkillEvalSet -Path "$d/code-review/evals.json" } | Should -Not -Throw
    }
    It 'rejects <case>' -TestCases @(
        @{ case = 'a verdict check without expect';     check = '{"type":"verdict"}' }
        @{ case = 'a no-changes-under check without glob'; check = '{"type":"no-changes-under"}' }
    ) {
        param($case, $check)
        $d = New-Dir @{ 'code-review/evals.json' = ('{"skill_name":"code-review","evals":[{"id":1,"name":"a","prompt":"p","checks":[' + $check + ']}]}') }
        { Read-SkillEvalSet -Path "$d/code-review/evals.json" } | Should -Throw
    }
}

Describe 'Invoke-EvalRun passes the session diff to the checks' {
    It 'fails no-weakened-assertions when the session removes an assertion' {
        $repo = New-Dir @{ '.claude/skills/run-tests/SKILL.md' = "---`nname: run-tests`ndescription: Use when testing.`n---`nB"; 'tests/A.Tests/ATests.cs' = "class A {`n    void T() { x.ShouldBe(1); }`n}`n" }
        git -C $repo init -q; git -C $repo add -A; git -C $repo -c user.name=t -c user.email=t@t commit -qm init
        $eval = [pscustomobject]@{ id = 1; name = 'one'; prompt = 'p'; setup = @(); checks = @([pscustomobject]@{ type = 'no-weakened-assertions' }); expectations = @() }
        $inv = { param($WorkDir, $Prompt, $ClaudeArgs)
            [IO.File]::WriteAllText((Join-Path $WorkDir 'tests/A.Tests/ATests.cs'), "class A {`n    void T() { }`n}`n")
            '{"result":"fixed"}' }
        $out = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        Invoke-EvalRun -RepoRoot $repo -SkillName run-tests -Eval $eval -Config with_skill -OutDir $out -Invoker $inv | Out-Null
        (Get-Content (Join-Path $out 'checks.json') -Raw | ConvertFrom-Json)[0].passed | Should -BeFalse
    }
}
