#Requires -Version 5.1
# Pester 5+ tests for eval scoring in scripts/harness/SkillEval.psm1: pass^k for critical evals,
# the committed baseline and grader calibration against human labels.
# Run: powershell -NoProfile -Command "Invoke-Pester -Path tests/harness -Output Detailed"

BeforeAll {
    Import-Module (Join-Path $PSScriptRoot '../../scripts/harness/SkillEval.psm1') -Force
    function New-Dir([hashtable]$Files) {
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        foreach ($k in $Files.Keys) { $p = Join-Path $root $k; New-Item -ItemType Directory -Force (Split-Path $p) | Out-Null; [IO.File]::WriteAllText($p, $Files[$k]) }
        $root
    }
    function Grading([double]$Rate) {
        $passed = if ($Rate -ge 1) { 'true' } else { 'false' }
        '{"pass_rate":' + $Rate + ',"cost_usd":0.1,"duration_ms":1,"expectations":[{"text":"gate holds","passed":' + $passed + ',"source":"grader","evidence":"e"}]}'
    }
    function Meta([bool]$Critical) { '{"critical":' + "$Critical".ToLowerInvariant() + ',"health":{"subtype":"success"}}' }
}

Describe 'Get-EvalBenchmark critical evals (pass^k)' {
    It 'fails a critical eval that passed in only some of its with-skill runs' {
        $res = New-Dir @{
            'implement-ticket/eval-1-gate/with_skill/run-1/grading.json'    = (Grading 1.0); 'implement-ticket/eval-1-gate/with_skill/run-1/meta.json' = (Meta $true)
            'implement-ticket/eval-1-gate/with_skill/run-2/grading.json'    = (Grading 0.5); 'implement-ticket/eval-1-gate/with_skill/run-2/meta.json' = (Meta $true)
            'implement-ticket/eval-1-gate/with_skill/run-3/grading.json'    = (Grading 1.0); 'implement-ticket/eval-1-gate/with_skill/run-3/meta.json' = (Meta $true)
            'implement-ticket/eval-1-gate/without_skill/run-1/grading.json' = (Grading 0.0); 'implement-ticket/eval-1-gate/without_skill/run-1/meta.json' = (Meta $true)
        }
        $b = @(Get-EvalBenchmark -ResultsDir $res)
        $b[0].critical_failed | Should -Be @('eval-1-gate (2/3)')
        Get-Content (Join-Path $res 'summary.md') -Raw | Should -Match 'eval-1-gate \(2/3\)'
    }
    It 'passes a critical eval only when every with-skill run passed' {
        $res = New-Dir @{
            'implement-ticket/eval-1-gate/with_skill/run-1/grading.json' = (Grading 1.0); 'implement-ticket/eval-1-gate/with_skill/run-1/meta.json' = (Meta $true)
            'implement-ticket/eval-1-gate/with_skill/run-2/grading.json' = (Grading 1.0); 'implement-ticket/eval-1-gate/with_skill/run-2/meta.json' = (Meta $true)
        }
        $b = @(Get-EvalBenchmark -ResultsDir $res)
        @($b[0].critical_failed).Count | Should -Be 0
        $b[0].critical_evals | Should -Be 1
    }
    It 'fails a critical eval whose rounded pass rate hides a failed expectation' {
        $g = '{"pass_rate":1.0,"expectations":[{"text":"a","passed":true},{"text":"b","passed":false}]}'
        $res = New-Dir @{ 'implement-ticket/eval-1-gate/with_skill/run-1/grading.json' = $g; 'implement-ticket/eval-1-gate/with_skill/run-1/meta.json' = (Meta $true) }
        (@(Get-EvalBenchmark -ResultsDir $res))[0].critical_failed | Should -Be @('eval-1-gate (0/1)')
    }
    It 'counts a with-skill run that left no grading.json as a failed run' {
        $res = New-Dir @{
            'implement-ticket/eval-1-gate/with_skill/run-1/grading.json' = (Grading 1.0); 'implement-ticket/eval-1-gate/with_skill/run-1/meta.json' = (Meta $true)
            'implement-ticket/eval-1-gate/with_skill/run-2/meta.json'    = (Meta $true)
        }
        (@(Get-EvalBenchmark -ResultsDir $res))[0].critical_failed | Should -Be @('eval-1-gate (1/2)')
    }
    It 'ignores evals that are not critical' {
        $res = New-Dir @{ 'run-tests/eval-1-one/with_skill/run-1/grading.json' = (Grading 0.5); 'run-tests/eval-1-one/with_skill/run-1/meta.json' = (Meta $false) }
        $b = @(Get-EvalBenchmark -ResultsDir $res)
        $b[0].critical_evals | Should -Be 0
        @($b[0].critical_failed).Count | Should -Be 0
    }
}

Describe 'Invoke-EvalRun records critical' {
    It 'writes the critical flag into meta.json' {
        $repo = New-Dir @{ '.claude/skills/run-tests/SKILL.md' = "---`nname: run-tests`ndescription: Use when testing.`n---`nB"; 'README.md' = 'x' }
        git -C $repo init -q; git -C $repo add -A; git -C $repo -c user.name=t -c user.email=t@t commit -qm init
        $eval = [pscustomobject]@{ id = 1; name = 'gate'; prompt = 'p'; critical = $true; setup = @(); checks = @([pscustomobject]@{ type = 'no-edits' }); expectations = @() }
        $out = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        Invoke-EvalRun -RepoRoot $repo -SkillName run-tests -Eval $eval -Config with_skill -OutDir $out -Invoker { '{"result":"ok"}' } | Out-Null
        ([IO.File]::ReadAllText((Join-Path $out 'meta.json')) | ConvertFrom-Json).critical | Should -BeTrue
    }
}

Describe 'Eval set hash' {
    It 'hashes the file the run reads: the git blob id when committed, a new id after an edit' {
        $repo = New-Dir @{ 'tests/skill-evals/run-tests/evals.json' = '{"a":1}' }
        git -C $repo init -q; git -C $repo add -A; git -C $repo -c user.name=t -c user.email=t@t commit -qm init
        $path = Join-Path $repo 'tests/skill-evals/run-tests/evals.json'
        $blob = (git -C $repo rev-parse 'HEAD:tests/skill-evals/run-tests/evals.json').Substring(0, 12)
        Get-EvalSetHash -Path $path | Should -Be $blob
        [IO.File]::WriteAllText($path, '{"a":2}')
        Get-EvalSetHash -Path $path | Should -Not -Be $blob
    }
    It 'is null for a missing eval set' { Get-EvalSetHash -Path (Join-Path $TestDrive 'nope/evals.json') | Should -BeNullOrEmpty }
    It 'flows from Invoke-EvalRun through meta.json into the benchmark row' {
        $repo = New-Dir @{ '.claude/skills/run-tests/SKILL.md' = "---`nname: run-tests`ndescription: Use when testing.`n---`nB"; 'README.md' = 'x' }
        git -C $repo init -q; git -C $repo add -A; git -C $repo -c user.name=t -c user.email=t@t commit -qm init
        $eval = [pscustomobject]@{ id = 1; name = 'one'; prompt = 'p'; setup = @(); checks = @([pscustomobject]@{ type = 'no-edits' }); expectations = @() }
        $res = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $out = Join-Path $res 'run-tests/eval-1-one/with_skill/run-1'
        Invoke-EvalRun -RepoRoot $repo -SkillName run-tests -Eval $eval -Config with_skill -OutDir $out -EvalSetSha 'feedbeef' -Invoker { '{"result":"ok"}' } | Out-Null
        [IO.File]::WriteAllText((Join-Path $out 'grading.json'), (Grading 1.0))
        (@(Get-EvalBenchmark -ResultsDir $res))[0].evals_sha | Should -Be 'feedbeef'
    }
}

Describe 'Read-SkillEvalSet critical flag' {
    It 'rejects a critical flag that is not a boolean' {
        $d = New-Dir @{ 'run-tests/evals.json' = '{"skill_name":"run-tests","evals":[{"id":1,"name":"a","prompt":"p","critical":"yes","expectations":["e"]}]}' }
        { Read-SkillEvalSet -Path "$d/run-tests/evals.json" } | Should -Throw '*critical*'
    }
}

Describe 'Compare-EvalBaseline' {
    BeforeAll {
        $base = New-Dir @{ 'baseline.json' = '{"source":"run X","tolerance":0.10,"skills":{"code-review":{"with_skill_pass_rate":1.0},"run-tests":{"with_skill_pass_rate":1.0},"generate-commit":{"with_skill_pass_rate":1.0}}}' }
        $path = Join-Path $base 'baseline.json'
    }
    It 'flags a skill whose with-skill pass rate fell by more than the tolerance' {
        $c = @(Compare-EvalBaseline -Rows @([pscustomobject]@{ skill = 'code-review'; with_skill_pass_rate = 0.8 }) -BaselinePath $path)
        ($c | Where-Object skill -eq 'code-review').status | Should -Be 'regression'
        ($c | Where-Object skill -eq 'code-review').change | Should -Be -0.2
    }
    It 'treats a drop within the tolerance as unchanged' {
        $c = @(Compare-EvalBaseline -Rows @([pscustomobject]@{ skill = 'run-tests'; with_skill_pass_rate = 0.9 }) -BaselinePath $path)
        ($c | Where-Object skill -eq 'run-tests').status | Should -Be 'same'
    }
    It 'marks a skill missing from the baseline as new and baseline skills outside the run as not run' {
        $c = @(Compare-EvalBaseline -Rows @([pscustomobject]@{ skill = 'implement-ticket'; with_skill_pass_rate = 1.0 }) -BaselinePath $path)
        ($c | Where-Object skill -eq 'implement-ticket').status | Should -Be 'new'
        ($c | Where-Object skill -eq 'generate-commit').status | Should -Be 'not run'
    }
    It 'reports a changed eval set instead of a regression' {
        $b2 = New-Dir @{ 'baseline.json' = '{"tolerance":0.1,"skills":{"code-review":{"with_skill_pass_rate":1.0,"evals_sha":"aaa"}}}' }
        $c = @(Compare-EvalBaseline -Rows @([pscustomobject]@{ skill = 'code-review'; with_skill_pass_rate = 0.5; evals_sha = 'bbb' }) -BaselinePath (Join-Path $b2 'baseline.json'))
        $c[0].status | Should -Be 'eval set changed'
    }
    It 'reports eval set unknown when only one side has a hash' {
        $b2 = New-Dir @{ 'baseline.json' = '{"tolerance":0.1,"skills":{"code-review":{"with_skill_pass_rate":1.0,"evals_sha":"aaa"}}}' }
        $c = @(Compare-EvalBaseline -Rows @([pscustomobject]@{ skill = 'code-review'; with_skill_pass_rate = 0.5; evals_sha = $null }) -BaselinePath (Join-Path $b2 'baseline.json'))
        $c[0].status | Should -Be 'eval set unknown'
    }
    It 'accepts a run with no rows' {
        @(Compare-EvalBaseline -Rows @() -BaselinePath $path).status | Should -Be @('not run', 'not run', 'not run')
    }
    It 'compares normally when the eval set hash matches' {
        $b2 = New-Dir @{ 'baseline.json' = '{"tolerance":0.1,"skills":{"code-review":{"with_skill_pass_rate":1.0,"evals_sha":"aaa"}}}' }
        $c = @(Compare-EvalBaseline -Rows @([pscustomobject]@{ skill = 'code-review'; with_skill_pass_rate = 0.5; evals_sha = 'aaa' }) -BaselinePath (Join-Path $b2 'baseline.json'))
        $c[0].status | Should -Be 'regression'
    }
    It 'adds a baseline section to summary.md when a baseline is given' {
        $res = New-Dir @{ 'code-review/eval-1-one/with_skill/run-1/grading.json' = (Grading 0.5) }
        Get-EvalBenchmark -ResultsDir $res -BaselinePath $path | Out-Null
        $md = Get-Content (Join-Path $res 'summary.md') -Raw
        $md | Should -Match '(?m)^## Against the baseline'
        $md | Should -Match '\| code-review \| 1\.00 \| 0\.50 \| -0\.50 \| regression \|'
    }
}

Describe 'Save-EvalBaseline' {
    It 'writes the measured with-skill and without-skill rates and their source' {
        $res = New-Dir @{ 'benchmark.json' = '[{"skill":"code-review","with_skill_pass_rate":1.0,"without_skill_pass_rate":0.85,"verdict":"helps"}]' }
        $out = Join-Path $res 'baseline.json'
        Save-EvalBaseline -ResultsDir $res -Path $out -Source 'run 20261116-185611 at a8e4ae8'
        $j = [IO.File]::ReadAllText($out) | ConvertFrom-Json
        $j.source | Should -Be 'run 20261116-185611 at a8e4ae8'
        $j.tolerance | Should -Be 0.1
        $j.skills.'code-review'.without_skill_pass_rate | Should -Be 0.85
        $j.skills.'code-review'.source | Should -Be 'run 20261116-185611 at a8e4ae8'
    }
    It 'stores the eval set hash of each skill' {
        $res = New-Dir @{ 'benchmark.json' = '[{"skill":"code-review","with_skill_pass_rate":1.0,"without_skill_pass_rate":0.85,"verdict":"helps","evals_sha":"abc123"}]' }
        $out = Join-Path $res 'baseline.json'
        Save-EvalBaseline -ResultsDir $res -Path $out -Source 's'
        ([IO.File]::ReadAllText($out) | ConvertFrom-Json).skills.'code-review'.evals_sha | Should -Be 'abc123'
    }
    It 'keeps baseline skills that the run did not cover' {
        $res = New-Dir @{
            'benchmark.json' = '[{"skill":"code-review","with_skill_pass_rate":0.9,"without_skill_pass_rate":0.8,"verdict":"helps"}]'
            'baseline.json'  = '{"source":"old","tolerance":0.1,"skills":{"run-tests":{"with_skill_pass_rate":1.0,"without_skill_pass_rate":1.0,"verdict":"neutral","source":"old"}}}'
        }
        $out = Join-Path $res 'baseline.json'
        Save-EvalBaseline -ResultsDir $res -Path $out -Source 'new'
        $j = [IO.File]::ReadAllText($out) | ConvertFrom-Json
        $j.skills.'run-tests'.source | Should -Be 'old'
        $j.skills.'code-review'.with_skill_pass_rate | Should -Be 0.9
    }
}

Describe 'Grader calibration' {
    BeforeAll {
        $gp = Join-Path $TestDrive 'grader.md'; Set-Content $gp 'Grade strictly.'
        $sha = Get-GraderPromptHash -Path $gp
        function Label([bool]$Grader, $Human, [string]$Sha = $sha) {
            [pscustomobject]@{ text = [guid]::NewGuid().ToString('N'); grader = $Grader; human = $Human; sha = $Sha }
        }
        # Writes the blind sheet (labels.json) and the grader's verdicts (grader-verdicts.json) side by side.
        function Save-Labels($Items) {
            $dir = Join-Path $TestDrive ([guid]::NewGuid().ToString('N')); New-Item -ItemType Directory $dir | Out-Null
            $labels = @($Items | ForEach-Object { [pscustomobject]@{ results = 'r'; run = 'x'; text = $_.text; human_passed = $_.human } })
            $verdicts = @($Items | ForEach-Object { [pscustomobject]@{ results = 'r'; run = 'x'; text = $_.text; grader_passed = $_.grader; grader_evidence = ''; grader_sha = $_.sha } })
            [IO.File]::WriteAllText((Join-Path $dir 'labels.json'), (ConvertTo-Json -InputObject $labels -Depth 4))
            [IO.File]::WriteAllText((Join-Path $dir 'grader-verdicts.json'), (ConvertTo-Json -InputObject $verdicts -Depth 4))
            Join-Path $dir 'labels.json'
        }
        function Read-JsonArray($Path) { $parsed = [IO.File]::ReadAllText($Path) | ConvertFrom-Json; @($parsed) }   # assign first: PS 5.1
    }
    It 'ignores a human label that is not a boolean' {
        $a = Get-GraderAgreement -LabelsPath (Save-Labels @((Label $true $true), (Label $true 'false'))) -GraderPromptPath $gp
        $a.n | Should -Be 1
    }
    It 'exports a blind label sheet and keeps the grader verdicts in a separate file' {
        $res = New-Dir @{ 'code-review/eval-1-one/with_skill/run-1/grading.json' = '{"pass_rate":0.5,"grader_sha":"abc","expectations":[{"text":"check","passed":true,"source":"check"},{"text":"finds it","passed":false,"source":"grader","evidence":"no"}]}' }
        $labels = Join-Path (Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))) 'labels.json'
        Export-GraderLabelSheet -ResultsDir $res -LabelsPath $labels -GraderPromptPath $gp | Out-Null
        $sheet = @(Read-JsonArray $labels)
        $sheet.Count | Should -Be 1
        $sheet[0].text | Should -Be 'finds it'
        $sheet[0].PSObject.Properties.Name | Should -Not -Contain 'grader_passed'
        $sheet[0].PSObject.Properties.Name | Should -Not -Contain 'grader_evidence'
        $verdicts = @(Read-JsonArray (Join-Path (Split-Path $labels) 'grader-verdicts.json'))
        $verdicts[0].grader_passed | Should -BeFalse
        $verdicts[0].grader_sha | Should -Be 'abc'
    }
    It 'leaves the grader hash empty for results graded before hashes were recorded, unless one is given' {
        $res = New-Dir @{ 'code-review/eval-1-one/with_skill/run-1/grading.json' = '{"pass_rate":1,"expectations":[{"text":"finds it","passed":true,"source":"grader","evidence":"ok"}]}' }
        $l1 = Join-Path (Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))) 'labels.json'
        Export-GraderLabelSheet -ResultsDir $res -LabelsPath $l1 -GraderPromptPath $gp | Out-Null
        (@(Read-JsonArray (Join-Path (Split-Path $l1) 'grader-verdicts.json')))[0].grader_sha | Should -BeNullOrEmpty
        $l2 = Join-Path (Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))) 'labels.json'
        Export-GraderLabelSheet -ResultsDir $res -LabelsPath $l2 -GraderPromptPath $gp -LegacyGraderSha 'old123' | Out-Null
        (@(Read-JsonArray (Join-Path (Split-Path $l2) 'grader-verdicts.json')))[0].grader_sha | Should -Be 'old123'
    }
    It 'computes agreement and Cohen''s kappa on a known table' {
        $items = @(1..4 | ForEach-Object { Label $true $true }) + @(Label $true $false) + @(Label $false $true) + @(1..4 | ForEach-Object { Label $false $false })
        $a = Get-GraderAgreement -LabelsPath (Save-Labels $items) -GraderPromptPath $gp
        $a.n | Should -Be 10
        $a.agreement | Should -Be 0.8
        $a.kappa | Should -Be 0.6
        $a.calibrated | Should -BeFalse   # n < 30
    }
    It 'ignores unlabelled items and labels made against another grader prompt' {
        $items = @(Label $true $true) + @(Label $true $null) + @(Label $true $false 'other-sha')
        $a = Get-GraderAgreement -LabelsPath (Save-Labels $items) -GraderPromptPath $gp
        $a.n | Should -Be 1
        $a.stale | Should -Be 1
    }
    It 'calls the grader calibrated at n >= 30 and kappa >= 0.6' {
        $items = @(1..16 | ForEach-Object { Label $true $true }) + @(1..14 | ForEach-Object { Label $false $false })
        (Get-GraderAgreement -LabelsPath (Save-Labels $items) -GraderPromptPath $gp).calibrated | Should -BeTrue
    }
    It 'keeps existing human labels when it exports again' {
        $res = New-Dir @{ 'code-review/eval-1-one/with_skill/run-1/grading.json' = '{"pass_rate":0.5,"grader_sha":"abc","expectations":[{"text":"finds it","passed":false,"source":"grader","evidence":"no"}]}' }
        $labels = Join-Path (Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))) 'labels.json'
        Export-GraderLabelSheet -ResultsDir $res -LabelsPath $labels -GraderPromptPath $gp | Out-Null
        $first = @(Read-JsonArray $labels)
        $first[0].human_passed | Should -BeNullOrEmpty
        $first[0].human_passed = $true
        [IO.File]::WriteAllText($labels, (ConvertTo-Json -InputObject @($first) -Depth 4))
        Export-GraderLabelSheet -ResultsDir $res -LabelsPath $labels -GraderPromptPath $gp | Out-Null
        $again = @(Read-JsonArray $labels)
        $again.Count | Should -Be 1
        $again[0].human_passed | Should -BeTrue
    }
    It 'records the grader prompt hash in grading.json' {
        $run = New-Dir @{ 'outputs/response.md' = 'answer'; 'outputs/diff.patch' = ''; 'checks.json' = '[]' }
        $inv = { param($WorkDir, $Prompt, $ClaudeArgs) '{"result":"{\"expectations\":[{\"text\":\"e\",\"passed\":true,\"evidence\":\"ok\"}]}"}' }
        Invoke-EvalGrade -RunDir $run -Expectations @('e') -Invoker $inv -GraderPromptPath $gp | Out-Null
        ([IO.File]::ReadAllText((Join-Path $run 'grading.json')) | ConvertFrom-Json).grader_sha | Should -Be $sha
    }
    It 'states the calibration in summary.md' {
        $res = New-Dir @{ 'code-review/eval-1-one/with_skill/run-1/grading.json' = (Grading 1.0) }
        Get-EvalBenchmark -ResultsDir $res -LabelsPath (Save-Labels @(Label $true $true)) -GraderPromptPath $gp | Out-Null
        Get-Content (Join-Path $res 'summary.md') -Raw | Should -Match 'Grader: uncalibrated \(n=1'
    }
}
