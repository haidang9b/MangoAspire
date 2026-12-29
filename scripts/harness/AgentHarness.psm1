#Requires -Version 5.1
<#
.SYNOPSIS
    Agent-harness tooling for MangoAspire.
.DESCRIPTION
    .claude/ is canonical (rules, skills, agents). This module mirrors the parts Copilot cannot read
    from .claude/ into .github/ (rules -> .github/instructions, agents -> .github/agents) and detects
    drift between the two. Must run unchanged on Windows PowerShell 5.1 and PowerShell 7.
#>

$script:Banner = '<!-- GENERATED from .claude/ by scripts/sync-agent-harness.ps1 - do not edit directly -->'
$script:Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$script:MirrorDirs = @('instructions', 'agents')

# --- private helpers ---------------------------------------------------------------------------

function Remove-Quotes([string]$Value) {
    if ($null -eq $Value) { return $Value }
    $v = $Value.Trim()
    if ($v.Length -ge 2 -and (($v[0] -eq '"' -and $v[-1] -eq '"') -or ($v[0] -eq "'" -and $v[-1] -eq "'"))) {
        return $v.Substring(1, $v.Length - 2)
    }
    return $v
}

function Write-Utf8NoBom([string]$Path, [string]$Content) {
    $dir = Split-Path -Parent $Path
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    [System.IO.File]::WriteAllText($Path, $Content, $script:Utf8NoBom)
}

function Read-Normalized([string]$Path) {
    return ([System.IO.File]::ReadAllText($Path) -replace "`r`n", "`n")
}

function Get-RelativePath([string]$Root, [string]$FullName) {
    $rootFull = (Get-Item -LiteralPath $Root).FullName.TrimEnd('\', '/')
    return $FullName.Substring($rootFull.Length).TrimStart('\', '/').Replace('\', '/')
}

# Returns the key line plus its indented continuation lines for a top-level frontmatter key.
function Get-FrontmatterBlock([string[]]$Front, [string]$Key) {
    $block = @()
    for ($i = 0; $i -lt $Front.Count; $i++) {
        if ($Front[$i] -match ('^' + [regex]::Escape($Key) + '\s*:')) {
            $block += $Front[$i]
            for ($j = $i + 1; $j -lt $Front.Count; $j++) {
                if ($Front[$j] -match '^\s+\S') { $block += $Front[$j] } else { break }
            }
            break
        }
    }
    return $block
}

# Map of "<sub>/<rel>" -> full path for the mirror subdirectories under $Root.
function Get-MirrorFiles([string]$Root) {
    $map = @{}
    foreach ($sub in $script:MirrorDirs) {
        $base = Join-Path $Root $sub
        if (-not (Test-Path $base)) { continue }
        foreach ($f in Get-ChildItem -LiteralPath $base -Recurse -File) {
            $map["$sub/" + (Get-RelativePath $base $f.FullName)] = $f.FullName
        }
    }
    return $map
}

# --- frontmatter -------------------------------------------------------------------------------

function Split-Frontmatter {
    [CmdletBinding()]
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Text)
    $lines = $Text -split "`r?`n"
    if ($lines.Count -gt 0 -and $lines[0].Trim() -eq '---') {
        for ($i = 1; $i -lt $lines.Count; $i++) {
            if ($lines[$i].Trim() -eq '---') {
                $front = if ($i -gt 1) { @($lines[1..($i - 1)]) } else { @() }
                $body = if ($i + 1 -le $lines.Count - 1) { $lines[($i + 1)..($lines.Count - 1)] -join "`n" } else { '' }
                return @{ Front = $front; Body = $body }
            }
        }
    }
    return @{ Front = @(); Body = ($lines -join "`n") }
}

function Get-FrontmatterValue {
    [CmdletBinding()]
    param([AllowEmptyCollection()][string[]]$Front = @(), [Parameter(Mandatory)][string]$Key)
    foreach ($line in $Front) {
        if ($line -match ('^' + [regex]::Escape($Key) + '\s*:\s*(.*)$')) { return (Remove-Quotes $Matches[1]) }
    }
    return $null
}

function Get-FrontmatterList {
    [CmdletBinding()]
    param([AllowEmptyCollection()][string[]]$Front = @(), [Parameter(Mandatory)][string]$Key)
    $result = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt $Front.Count; $i++) {
        if ($Front[$i] -notmatch ('^' + [regex]::Escape($Key) + '\s*:\s*(.*)$')) { continue }
        $inline = $Matches[1].Trim()
        if ($inline -eq '') {
            for ($j = $i + 1; $j -lt $Front.Count; $j++) {
                if ($Front[$j] -match '^\s*-\s*(.*)$') { $result.Add((Remove-Quotes $Matches[1])) }
                elseif ($Front[$j] -match '^\s*$') { continue }
                else { break }
            }
        }
        else {
            if ($inline.StartsWith('[') -and $inline.EndsWith(']')) { $inline = $inline.Substring(1, $inline.Length - 2) }
            else { $inline = Remove-Quotes $inline }
            foreach ($part in $inline.Split(',')) {
                $p = Remove-Quotes $part
                if ($p) { $result.Add($p) }
            }
        }
        break
    }
    return $result.ToArray()
}

# --- Copilot mirror ----------------------------------------------------------------------------

function ConvertTo-CopilotInstruction {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Text)
    $parts = Split-Frontmatter -Text $Text
    $globs = @(Get-FrontmatterList -Front $parts.Front -Key 'paths')
    if ($globs.Count -eq 0) { throw "Rule has no 'paths' frontmatter, so it cannot be mapped to a Copilot applyTo." }
    $body = $parts.Body.TrimStart("`n").TrimEnd()
    return "---`napplyTo: `"$($globs -join ',')`"`n---`n`n$($script:Banner)`n`n$body`n"
}

function ConvertTo-CopilotAgent {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Text)
    $parts = Split-Frontmatter -Text $Text
    $front = @(Get-FrontmatterBlock $parts.Front 'name') + @(Get-FrontmatterBlock $parts.Front 'description')
    if (-not (Get-FrontmatterValue -Front $parts.Front -Key 'name')) { throw "Agent has no 'name' frontmatter." }
    $body = $parts.Body.TrimStart("`n").TrimEnd()
    return "---`n$($front -join "`n")`n---`n`n$($script:Banner)`n`n$body`n"
}

function Invoke-HarnessGenerate {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [Parameter(Mandatory)][string]$OutRoot,
        # Skip sources that can't be converted (the Rules and Agents lints report them) instead of throwing.
        [switch]$SkipInvalid
    )
    $jobs = @()
    $rulesDir = Join-Path $RepoRoot '.claude/rules'
    if (Test-Path $rulesDir) {
        foreach ($f in Get-ChildItem -LiteralPath $rulesDir -Recurse -File -Filter '*.md') {
            $rel = (Get-RelativePath $rulesDir $f.FullName) -replace '\.md$', '.instructions.md'
            $jobs += @{ Src = $f.FullName; Dest = Join-Path (Join-Path $OutRoot 'instructions') $rel; Kind = 'rule' }
        }
    }
    $agentsDir = Join-Path $RepoRoot '.claude/agents'
    if (Test-Path $agentsDir) {
        foreach ($f in Get-ChildItem -LiteralPath $agentsDir -File -Filter '*.md') {
            $jobs += @{ Src = $f.FullName; Dest = Join-Path (Join-Path $OutRoot 'agents') ($f.BaseName + '.agent.md'); Kind = 'agent' }
        }
    }
    foreach ($j in $jobs) {
        $text = [System.IO.File]::ReadAllText($j.Src)
        try {
            if ($j.Kind -eq 'rule') { $out = ConvertTo-CopilotInstruction -Text $text } else { $out = ConvertTo-CopilotAgent -Text $text }
        }
        catch {
            if ($SkipInvalid) { continue }
            throw ("{0}: {1}" -f (Get-RepoRelative $RepoRoot $j.Src), $_.Exception.Message)
        }
        Write-Utf8NoBom $j.Dest $out
    }
}

function Invoke-HarnessSync {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$RepoRoot)
    $github = Join-Path $RepoRoot '.github'
    # Generate into a temp folder first: an invalid source then throws before the mirror is touched.
    $tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('mango-harness-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null
    try {
        Invoke-HarnessGenerate -RepoRoot $RepoRoot -OutRoot $tmp
        foreach ($sub in $script:MirrorDirs) {
            $p = Join-Path $github $sub
            if (Test-Path $p) { Remove-Item -LiteralPath $p -Recurse -Force }
            $src = Join-Path $tmp $sub
            if (Test-Path $src) {
                New-Item -ItemType Directory -Path $github -Force | Out-Null
                Copy-Item -LiteralPath $src -Destination $p -Recurse
            }
        }
    }
    finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}

function Get-HarnessDrift {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$RepoRoot)
    $tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('mango-harness-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null
    try {
        Invoke-HarnessGenerate -RepoRoot $RepoRoot -OutRoot $tmp -SkipInvalid
        $expected = Get-MirrorFiles $tmp
        $actual = Get-MirrorFiles (Join-Path $RepoRoot '.github')
        $out = New-Object System.Collections.Generic.List[string]
        foreach ($rel in $expected.Keys) {
            if (-not $actual.ContainsKey($rel)) { $out.Add("missing: $rel"); continue }
            if ((Read-Normalized $expected[$rel]) -cne (Read-Normalized $actual[$rel])) { $out.Add("changed: $rel") }
        }
        foreach ($rel in $actual.Keys) {
            if (-not $expected.ContainsKey($rel)) { $out.Add("extra: $rel") }
        }
        return ($out | Sort-Object)
    }
    finally {
        Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# --- lint: shared ------------------------------------------------------------------------------

$script:Budget = @{
    AgentsMd = 4096; ClaudeMd = 1024; AlwaysOn = 5120; Rule = 4096
    SkillMd = 6144; Description = 300; ModelSkills = 8; AgentBody = 3072
}
$script:LinkPrefixes = @('.agent/', '.claude/', '.github/', 'src/', 'tests/', 'docs/', 'scripts/', 'specs/')
# Case-sensitive substrings that mean a harness file has drifted from the repo. Conceptual terms
# such as "Repository pattern" are deliberately absent: guardrails legitimately name them.
$script:StaleTerms = @(
    'npm run', 'npm install', 'src/backend', 'Vitest', 'React Query',
    'docs/tracking', 'docs/memory/', 'docs/plans/', 'docs/archive/',
    '.agent/skills', '.agent/agents', '.agent/workflows', '.agent/rules', '.claude/commands',
    'CODING_CONVENTIONS', 'API_PROJECT_STRUCTURE', 'MUI', 'DataGrid',
    'onboard-analyzer', 'manage-documentation', 'analyze-po-requirement', 'analyze-codebase',
    'superpowers:'
)
$script:LintChecks = [ordered]@{}

function New-Finding([string]$Category, [string]$File, [string]$Message) {
    [pscustomobject]@{ Category = $Category; File = $File; Message = $Message }
}

function Get-RepoRelative([string]$RepoRoot, [string]$FullName) { Get-RelativePath $RepoRoot $FullName }

function Get-MarkdownUnder([string]$Dir, [switch]$Recurse) {
    if (-not (Test-Path -LiteralPath $Dir)) { return @() }
    return @(Get-ChildItem -LiteralPath $Dir -File -Filter '*.md' -Recurse:$Recurse | ForEach-Object { $_.FullName })
}

# Harness set: AGENTS.md, CLAUDE.md, .claude/**/*.md, .agent/README.md, .agent/tools/*.md, .agent/memory/**/*.md
function Get-HarnessFiles([string]$RepoRoot) {
    $files = @()
    foreach ($rel in 'AGENTS.md', 'CLAUDE.md', '.agent/README.md') {
        $p = Join-Path $RepoRoot $rel
        if (Test-Path -LiteralPath $p -PathType Leaf) { $files += (Get-Item -LiteralPath $p).FullName }
    }
    $files += Get-MarkdownUnder (Join-Path $RepoRoot '.claude') -Recurse
    $files += Get-MarkdownUnder (Join-Path $RepoRoot '.agent/tools')
    $files += Get-MarkdownUnder (Join-Path $RepoRoot '.agent/memory') -Recurse
    return $files
}

function Get-MarkdownLinkFiles([string]$RepoRoot) {
    return @(Get-HarnessFiles $RepoRoot) + @(Get-MarkdownUnder (Join-Path $RepoRoot 'specs') -Recurse)
}

# Lines outside fenced code blocks. A fence closes only on the marker (``` or ~~~) that opened it.
function Get-UnfencedLines([string]$Text) {
    $out = New-Object System.Collections.Generic.List[object]
    $fence = $null
    $n = 0
    foreach ($line in ($Text -split "`r?`n")) {
        $n++
        $t = $line.TrimStart()
        $marker = $null
        if ($t.StartsWith('```')) { $marker = '```' } elseif ($t.StartsWith('~~~')) { $marker = '~~~' }
        if ($null -ne $fence) {
            if ($marker -eq $fence) { $fence = $null }
            continue
        }
        if ($marker) { $fence = $marker; continue }
        $out.Add([pscustomobject]@{ Line = $line; Number = $n })
    }
    return $out
}

function Get-SkillInfo([string]$RepoRoot) {
    $dir = Join-Path $RepoRoot '.claude/skills'
    if (-not (Test-Path -LiteralPath $dir)) { return @() }
    foreach ($d in Get-ChildItem -LiteralPath $dir -Directory) {
        $md = Join-Path $d.FullName 'SKILL.md'
        if (-not (Test-Path -LiteralPath $md)) {
            [pscustomobject]@{ Folder = $d.Name; Path = $null; Name = $null; Description = $null; UserOnly = $false; Bytes = 0 }
            continue
        }
        $front = (Split-Frontmatter -Text ([System.IO.File]::ReadAllText($md))).Front
        [pscustomobject]@{
            Folder      = $d.Name
            Path        = (Get-Item -LiteralPath $md).FullName
            Name        = Get-FrontmatterValue -Front $front -Key 'name'
            Description = Get-FrontmatterValue -Front $front -Key 'description'
            UserOnly    = ((Get-FrontmatterValue -Front $front -Key 'disable-model-invocation') -eq 'true')
            Bytes       = (Get-Item -LiteralPath $md).Length
        }
    }
}

function Add-AlwaysOnFile([string]$Path, [int]$Depth, [hashtable]$Seen) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return }
    $full = (Get-Item -LiteralPath $Path).FullName
    if ($Seen.ContainsKey($full)) { return }
    $Seen[$full] = (Get-Item -LiteralPath $full).Length
    if ($Depth -ge 4) { return }
    $baseDir = Split-Path -Parent $full
    foreach ($l in Get-UnfencedLines ([System.IO.File]::ReadAllText($full))) {
        $line = $l.Line -replace '`[^`]*`', ''
        foreach ($m in [regex]::Matches($line, '(?<![\w@])@([^\s`@]+)')) {
            $target = $m.Groups[1].Value.TrimEnd('.', ',', ';', ':', ')')
            Add-AlwaysOnFile (Join-Path $baseDir $target) ($Depth + 1) $Seen
        }
    }
}

function Get-AlwaysOnBytes([string]$RepoRoot) {
    $seen = @{}
    Add-AlwaysOnFile (Join-Path $RepoRoot 'CLAUDE.md') 0 $seen
    $total = 0
    foreach ($v in $seen.Values) { $total += $v }
    foreach ($r in Get-MarkdownUnder (Join-Path $RepoRoot '.claude/rules') -Recurse) {
        $front = (Split-Frontmatter -Text ([System.IO.File]::ReadAllText($r))).Front
        if (@(Get-FrontmatterList -Front $front -Key 'paths').Count -eq 0) { $total += (Get-Item -LiteralPath $r).Length }
    }
    return $total
}

# --- lint: categories --------------------------------------------------------------------------

function Test-Budget([string]$RepoRoot) {
    foreach ($pair in @(@('AGENTS.md', $script:Budget.AgentsMd), @('CLAUDE.md', $script:Budget.ClaudeMd))) {
        $p = Join-Path $RepoRoot $pair[0]
        if ((Test-Path -LiteralPath $p) -and (Get-Item -LiteralPath $p).Length -gt $pair[1]) {
            New-Finding 'Budget' $pair[0] ("{0} is {1} bytes (budget {2})" -f $pair[0], (Get-Item -LiteralPath $p).Length, $pair[1])
        }
    }
    $always = Get-AlwaysOnBytes $RepoRoot
    if ($always -gt $script:Budget.AlwaysOn) {
        New-Finding 'Budget' 'CLAUDE.md' ("always-on context is {0} bytes (budget {1}): CLAUDE.md + its @-imports + rules without paths" -f $always, $script:Budget.AlwaysOn)
    }
}

# Raw list items under $Key (block, flow or comma-scalar form) that are unquoted and start with a
# YAML indicator character, which makes the frontmatter invalid YAML (e.g. '- **/*.cs' is an alias).
function Get-UnquotedYamlSyntaxItems([string[]]$Front, [string]$Key) {
    $indicators = '*&!|>%@`{[?'
    $items = @()
    for ($i = 0; $i -lt $Front.Count; $i++) {
        if ($Front[$i] -notmatch ('^' + [regex]::Escape($Key) + '\s*:\s*(.*)$')) { continue }
        $inline = $Matches[1].Trim()
        if ($inline -eq '') {
            for ($j = $i + 1; $j -lt $Front.Count; $j++) {
                if ($Front[$j] -match '^\s*-\s*(.*)$') { $items += $Matches[1].Trim() }
                elseif ($Front[$j] -match '^\s*$') { continue }
                else { break }
            }
        }
        elseif ($inline.StartsWith('[') -and $inline.EndsWith(']')) {
            $items += @($inline.Substring(1, $inline.Length - 2).Split(',') | ForEach-Object { $_.Trim() })
        }
        else { $items += $inline }
        break
    }
    return @($items | Where-Object { $_ -and $indicators.IndexOf($_[0]) -ge 0 })
}

function Test-Rules([string]$RepoRoot) {
    foreach ($r in Get-MarkdownUnder (Join-Path $RepoRoot '.claude/rules') -Recurse) {
        $rel = Get-RepoRelative $RepoRoot $r
        $front = (Split-Frontmatter -Text ([System.IO.File]::ReadAllText($r))).Front
        $globs = @(Get-FrontmatterList -Front $front -Key 'paths')
        if ($globs.Count -eq 0) { New-Finding 'Rules' $rel 'rule has no paths, so Claude Code loads it in every session' }
        foreach ($g in $globs) {
            if ($g -match '\s') { New-Finding 'Rules' $rel "paths entry '$g' is not a glob" }
        }
        foreach ($u in @(Get-UnquotedYamlSyntaxItems -Front $front -Key 'paths')) {
            New-Finding 'Rules' $rel ("paths entry '{0}' must be quoted: YAML reads a leading '{1}' as syntax, the frontmatter fails to parse, and Claude Code then loads the rule in every session" -f $u, $u[0])
        }
        $size = (Get-Item -LiteralPath $r).Length
        if ($size -gt $script:Budget.Rule) { New-Finding 'Rules' $rel ("rule is {0} bytes (budget {1})" -f $size, $script:Budget.Rule) }
    }
}

function Test-Skills([string]$RepoRoot) {
    $skills = @(Get-SkillInfo $RepoRoot)
    foreach ($s in $skills) {
        $rel = ".claude/skills/$($s.Folder)/SKILL.md"
        if (-not $s.Path) { New-Finding 'Skills' ".claude/skills/$($s.Folder)" 'skill folder has no SKILL.md'; continue }
        if ($s.Name -cne $s.Folder) { New-Finding 'Skills' $rel "name '$($s.Name)' does not match folder '$($s.Folder)'" }
        if (-not $s.Description) { New-Finding 'Skills' $rel 'description is missing' }
        else {
            if (-not $s.Description.StartsWith('Use when', [System.StringComparison]::Ordinal)) {
                New-Finding 'Skills' $rel "description must start with 'Use when' (trigger-only)"
            }
            if ($s.Description.Length -gt $script:Budget.Description) {
                New-Finding 'Skills' $rel ("description is {0} chars (budget {1})" -f $s.Description.Length, $script:Budget.Description)
            }
        }
        if ($s.Bytes -gt $script:Budget.SkillMd) { New-Finding 'Skills' $rel ("SKILL.md is {0} bytes (budget {1})" -f $s.Bytes, $script:Budget.SkillMd) }
    }
    $model = @($skills | Where-Object { $_.Path -and -not $_.UserOnly })
    if ($model.Count -gt $script:Budget.ModelSkills) {
        New-Finding 'Skills' '.claude/skills' ("{0} model-invocable skills (budget {1}); set disable-model-invocation: true on human-run workflows" -f $model.Count, $script:Budget.ModelSkills)
    }
    # User-only skills cannot be invoked by the model, so other files must reference them by path.
    $refFiles = @($skills | Where-Object { $_.Path } | ForEach-Object { $_.Path })
    $refFiles += Get-MarkdownUnder (Join-Path $RepoRoot '.claude/agents')
    foreach ($rel in 'AGENTS.md', 'CLAUDE.md') {
        $p = Join-Path $RepoRoot $rel
        if (Test-Path -LiteralPath $p) { $refFiles += (Get-Item -LiteralPath $p).FullName }
    }
    foreach ($u in @($skills | Where-Object { $_.Path -and $_.UserOnly })) {
        $token = '`' + $u.Folder + '`'
        foreach ($f in $refFiles) {
            if ($f -eq $u.Path) { continue }
            if ([System.IO.File]::ReadAllText($f).Contains($token)) {
                New-Finding 'Skills' (Get-RepoRelative $RepoRoot $f) ("names user-only skill {0} by bare name; reference .claude/skills/{1}/SKILL.md instead" -f $token, $u.Folder)
            }
        }
    }
}

function Test-Agents([string]$RepoRoot) {
    foreach ($a in Get-MarkdownUnder (Join-Path $RepoRoot '.claude/agents')) {
        $rel = Get-RepoRelative $RepoRoot $a
        $parts = Split-Frontmatter -Text ([System.IO.File]::ReadAllText($a))
        $name = Get-FrontmatterValue -Front $parts.Front -Key 'name'
        $desc = Get-FrontmatterValue -Front $parts.Front -Key 'description'
        $base = [System.IO.Path]::GetFileNameWithoutExtension($a)
        if ($name -cne $base) { New-Finding 'Agents' $rel "name '$name' does not match file '$base'" }
        if (-not $desc) { New-Finding 'Agents' $rel 'description is missing' }
        elseif ($desc.Length -gt $script:Budget.Description) { New-Finding 'Agents' $rel ("description is {0} chars (budget {1})" -f $desc.Length, $script:Budget.Description) }
        $bodyBytes = $script:Utf8NoBom.GetByteCount($parts.Body)
        if ($bodyBytes -gt $script:Budget.AgentBody) { New-Finding 'Agents' $rel ("body is {0} bytes (budget {1})" -f $bodyBytes, $script:Budget.AgentBody) }
        # Tool access must be declared, and an agent that says it does not edit files must not have the
        # built-in file tools (Edit, Write, NotebookEdit). Shell and MCP tools can still write; this rule
        # doesn't cover them.
        $hasTools = @(Get-FrontmatterBlock $parts.Front 'tools').Count -gt 0
        $hasDeny = @(Get-FrontmatterBlock $parts.Front 'disallowedTools').Count -gt 0
        if (-not $hasTools -and -not $hasDeny) {
            New-Finding 'Agents' $rel 'declares neither tools nor disallowedTools; state its tool access in the frontmatter'
        }
        if ($parts.Body -match $script:ReadOnlyPattern) {
            $tools = @(Get-FrontmatterList -Front $parts.Front -Key 'tools')
            $deny = @(Get-FrontmatterList -Front $parts.Front -Key 'disallowedTools')
            foreach ($w in 'Edit', 'Write', 'NotebookEdit') {
                if ((-not $hasTools -or $tools -contains $w) -and $deny -notcontains $w) {
                    New-Finding 'Agents' $rel ("says it does not edit files, but {0} is available to it; add {0} to disallowedTools or drop it from tools" -f $w)
                }
            }
        }
    }
}

$script:ReadOnlyPattern = '(?i)\b(do not|don''t|never)\s+(edit|modify|write|change)\s+(any\s+)?(files|code)\b|\bread-only\b'

# --- lint: hooks -------------------------------------------------------------------------------

# Every hook script is wired, every wired .claude/hooks/ path exists, every command hook has a
# timeout, and PowerShell hook scripts are ASCII-only.
function Test-Hooks([string]$RepoRoot) {
    $settingsRel = '.claude/settings.json'
    $settingsPath = Join-Path $RepoRoot $settingsRel
    $hooksDir = Join-Path $RepoRoot '.claude/hooks'
    $wired = @{}
    if (Test-Path -LiteralPath $settingsPath) {
        $settings = $null
        try { $settings = [System.IO.File]::ReadAllText($settingsPath) | ConvertFrom-Json }
        catch { New-Finding 'Hooks' $settingsRel ('not valid JSON: ' + $_.Exception.Message); return }
        $hp = $settings.PSObject.Properties['hooks']
        if ($hp -and $hp.Value) {
            foreach ($event in $hp.Value.PSObject.Properties) {
                foreach ($group in @($event.Value)) {
                    $inner = $group.PSObject.Properties['hooks']
                    if (-not $inner) { continue }
                    foreach ($h in @($inner.Value)) {
                        $type = $h.PSObject.Properties['type']
                        if (-not $type -or $type.Value -ne 'command') { continue }
                        $cmd = [string]$h.command
                        $argsProp = $h.PSObject.Properties['args']
                        if ($argsProp) { $cmd += ' ' + (@($argsProp.Value) -join ' ') }
                        if (-not $h.PSObject.Properties['timeout']) {
                            New-Finding 'Hooks' $settingsRel ("{0} hook '{1}' has no timeout" -f $event.Name, $cmd.Trim())
                        }
                        foreach ($m in [regex]::Matches($cmd.Replace('\', '/'), '\.claude/hooks/([\w.-]+)')) {
                            $name = $m.Groups[1].Value
                            $wired[$name] = $true
                            if (-not (Test-Path -LiteralPath (Join-Path $hooksDir $name) -PathType Leaf)) {
                                New-Finding 'Hooks' $settingsRel ("{0} hook runs .claude/hooks/{1}, which does not exist" -f $event.Name, $name)
                            }
                        }
                    }
                }
            }
        }
    }
    if (-not (Test-Path -LiteralPath $hooksDir)) { return }
    foreach ($f in Get-ChildItem -LiteralPath $hooksDir -File) {
        if ($f.Name.StartsWith('.') -or $f.Extension -eq '.md') { continue }
        $rel = ".claude/hooks/$($f.Name)"
        if (-not $wired.ContainsKey($f.Name)) { New-Finding 'Hooks' $rel "hook script is not wired: $settingsRel never runs it" }
        if ($f.Extension -eq '.ps1' -and @([System.IO.File]::ReadAllBytes($f.FullName) | Where-Object { $_ -gt 127 } | Select-Object -First 1).Count -gt 0) {
            New-Finding 'Hooks' $rel 'contains non-ASCII bytes; Windows PowerShell 5.1 reads BOM-less files as ANSI'
        }
    }
}

function Test-Links([string]$RepoRoot) {
    # (a) backticked repo paths in the harness set
    foreach ($f in Get-HarnessFiles $RepoRoot) {
        $rel = Get-RepoRelative $RepoRoot $f
        foreach ($l in Get-UnfencedLines ([System.IO.File]::ReadAllText($f))) {
            foreach ($m in [regex]::Matches($l.Line, '`([^`]+)`')) {
                $t = $m.Groups[1].Value
                $hasPrefix = $false
                foreach ($p in $script:LinkPrefixes) { if ($t.StartsWith($p, [System.StringComparison]::Ordinal)) { $hasPrefix = $true; break } }
                if (-not $hasPrefix -or $t -match '[<>*{}$|\s]') { continue }
                $t = ($t -replace ':\d+$', '').TrimEnd('/')
                if (-not (Test-Path -LiteralPath (Join-Path $RepoRoot $t))) {
                    New-Finding 'Links' $rel ("backticked path ``{0}`` does not exist (line {1})" -f $t, $l.Number)
                }
            }
        }
    }
    # (b) relative markdown links in the harness set and specs/ (ported from agentic-devkit check_kit.py)
    foreach ($f in Get-MarkdownLinkFiles $RepoRoot) {
        $rel = Get-RepoRelative $RepoRoot $f
        $dir = Split-Path -Parent $f
        foreach ($l in Get-UnfencedLines ([System.IO.File]::ReadAllText($f))) {
            $line = $l.Line -replace '`[^`]*`', ''
            foreach ($m in [regex]::Matches($line, '!?\[[^\]]*\]\(([^)]*)\)')) {
                $raw = ($m.Groups[1].Value.Trim() -replace '\s+"[^"]*"$', '')
                if (-not $raw -or $raw -match '^(https?://|mailto:|#)' -or $raw -match '[<>{}$*]') { continue }
                $target = [System.Uri]::UnescapeDataString($raw.Split('#')[0])
                if (-not $target) { continue }
                $resolved = if ($target.StartsWith('/')) { Join-Path $RepoRoot $target.TrimStart('/') } else { Join-Path $dir $target }
                if (-not (Test-Path -LiteralPath $resolved)) {
                    New-Finding 'Links' $rel ("broken link -> {0} (line {1})" -f $raw, $l.Number)
                }
            }
        }
    }
}

# Case-sensitive, with word boundaries at word-character ends, so 'pnpm install' is not 'npm install'.
function Get-StaleTermPattern([string]$Term) {
    $p = [regex]::Escape($Term)
    if ($Term -match '^\w') { $p = '(?<![A-Za-z0-9_])' + $p }
    if ($Term -match '\w$') { $p = $p + '(?![A-Za-z0-9_])' }
    return $p
}

function Test-Staleness([string]$RepoRoot) {
    foreach ($f in Get-HarnessFiles $RepoRoot) {
        $text = [System.IO.File]::ReadAllText($f)
        foreach ($term in $script:StaleTerms) {
            if ([regex]::IsMatch($text, (Get-StaleTermPattern $term))) { New-Finding 'Staleness' (Get-RepoRelative $RepoRoot $f) "stale term '$term'" }
        }
    }
}

function Test-Drift([string]$RepoRoot) {
    foreach ($d in @(Get-HarnessDrift -RepoRoot $RepoRoot)) {
        $rel = $d.Substring($d.IndexOf(': ') + 2)
        New-Finding 'Drift' ".github/$rel" "$d (run scripts/sync-agent-harness.ps1)"
    }
}

$script:LintChecks['Budget'] = { param($r) Test-Budget $r }
$script:LintChecks['Rules'] = { param($r) Test-Rules $r }
$script:LintChecks['Skills'] = { param($r) Test-Skills $r }
$script:LintChecks['Agents'] = { param($r) Test-Agents $r }
$script:LintChecks['Links'] = { param($r) Test-Links $r }
$script:LintChecks['Staleness'] = { param($r) Test-Staleness $r }
$script:LintChecks['Drift'] = { param($r) Test-Drift $r }
$script:LintChecks['Hooks'] = { param($r) Test-Hooks $r }

# --- lint: facts (AI-written guidance vs the code) ---------------------------------------------

$script:CorpusExtensions = @('.cs', '.csproj', '.cshtml', '.razor', '.ts', '.tsx', '.json', '.props', '.yml')
$script:CorpusSkipDirs = @('bin', 'obj', 'node_modules', 'dist', '.git')
$script:FactPattern = '^(@[a-z0-9-]+/[a-z0-9.-]+|[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*)$'
$script:AllowlistRel = 'scripts/harness/facts-allowlist.txt'

# Concatenated text of the source corpus. Walks directories by hand so it never enters node_modules.
function Get-SourceCorpus([string]$RepoRoot) {
    $sb = New-Object System.Text.StringBuilder
    $skipFull = @()
    $evalDir = Join-Path $RepoRoot 'tests/skill-evals'
    if (Test-Path -LiteralPath $evalDir) { $skipFull += (Get-Item -LiteralPath $evalDir).FullName.TrimEnd('\', '/') }
    $stack = New-Object System.Collections.Generic.Stack[System.IO.DirectoryInfo]
    foreach ($top in 'src', 'tests') {
        $p = Join-Path $RepoRoot $top
        if (Test-Path -LiteralPath $p) { $stack.Push((New-Object System.IO.DirectoryInfo((Get-Item -LiteralPath $p).FullName))) }
    }
    while ($stack.Count -gt 0) {
        $dir = $stack.Pop()
        foreach ($sub in $dir.GetDirectories()) {
            if ($script:CorpusSkipDirs -contains $sub.Name) { continue }
            if (($sub.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) { continue }
            if ($skipFull -contains $sub.FullName.TrimEnd('\', '/')) { continue }
            $stack.Push($sub)
        }
        foreach ($f in $dir.GetFiles()) {
            if ($script:CorpusExtensions -contains $f.Extension.ToLowerInvariant()) {
                [void]$sb.Append([System.IO.File]::ReadAllText($f.FullName)).Append("`n")
            }
        }
    }
    foreach ($f in (New-Object System.IO.DirectoryInfo((Get-Item -LiteralPath $RepoRoot).FullName)).GetFiles()) {
        if ($f.Name -like '*.sln' -or $f.Name -like '*.props' -or $f.Name -like 'docker-compose*.yml') {
            [void]$sb.Append([System.IO.File]::ReadAllText($f.FullName)).Append("`n")
        }
    }
    return $sb.ToString()
}

# Identifier-shaped backticked tokens outside fenced blocks: Name, Name.Member, Name<T>, Name(), useX, @scope/pkg.
function Get-FactCandidates([string]$Text) {
    foreach ($l in Get-UnfencedLines $Text) {
        foreach ($m in [regex]::Matches($l.Line, '`([^`]+)`')) {
            $t = $m.Groups[1].Value.Trim()
            $t = $t -replace '\(.*\)$', ''
            $t = $t -replace '<[^<>]*>$', ''
            if ($t.Length -lt 4 -or $t -notmatch $script:FactPattern) { continue }
            if (-not ($t -cmatch '[A-Z]' -or $t -cmatch '^use[A-Z]' -or $t.StartsWith('@'))) { continue }
            if ($t -cmatch '^[A-Z0-9_.]+$') { continue }                                     # acronym
            if ($t.Contains('.') -and $t.Split('.')[-1] -cmatch '^[a-z]{1,6}$') { continue }  # file name (.md .json .props .cshtml .csproj)
            [pscustomobject]@{ Token = $t; Line = $l.Number }
        }
    }
}

function Get-FactsAllowlist([string]$RepoRoot) {
    $tokens = New-Object 'System.Collections.Generic.HashSet[string]'
    $findings = @()
    $path = Join-Path $RepoRoot $script:AllowlistRel
    if (Test-Path -LiteralPath $path) {
        foreach ($raw in [System.IO.File]::ReadAllLines($path)) {
            $line = $raw.Trim()
            if (-not $line -or $line.StartsWith('#')) { continue }
            if ($line -match '^(\S+)\s+#\s*\S') { [void]$tokens.Add($Matches[1]) }
            else { $findings += New-Finding 'Facts' $script:AllowlistRel "allowlist entry '$line' has no '# reason'" }
        }
    }
    return @{ Tokens = $tokens; Findings = $findings }
}

function Test-Facts([string]$RepoRoot) {
    $allow = Get-FactsAllowlist $RepoRoot
    $allow.Findings
    $corpus = $null
    foreach ($f in Get-HarnessFiles $RepoRoot) {
        $rel = Get-RepoRelative $RepoRoot $f
        $reported = New-Object 'System.Collections.Generic.HashSet[string]'
        foreach ($c in Get-FactCandidates ([System.IO.File]::ReadAllText($f))) {
            if ($allow.Tokens.Contains($c.Token) -or $reported.Contains($c.Token)) { continue }
            if ($null -eq $corpus) { $corpus = Get-SourceCorpus $RepoRoot }
            if ($corpus.IndexOf($c.Token, [System.StringComparison]::OrdinalIgnoreCase) -lt 0) {
                [void]$reported.Add($c.Token)
                New-Finding 'Facts' $rel ("``{0}`` not found in source corpus (line {1}); fix the claim or allowlist it with a reason in {2}" -f $c.Token, $c.Line, $script:AllowlistRel)
            }
        }
    }
}

$script:LintChecks['Facts'] = { param($r) Test-Facts $r }

# --- lint: specs (agentic-devkit spec format) --------------------------------------------------

$script:SpecFiles = @('spec.md', 'acceptance-criteria.md', 'test-plan.md')

function Test-Specs([string]$RepoRoot) {
    $specs = Join-Path $RepoRoot 'specs'
    if (-not (Test-Path -LiteralPath $specs)) { return }
    foreach ($f in $script:SpecFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $specs "_template/$f"))) { New-Finding 'Specs' "specs/_template/$f" 'template file is missing' }
    }
    foreach ($d in Get-ChildItem -LiteralPath $specs -Directory) {
        if ($d.Name -eq '_template') { continue }
        $rel = "specs/$($d.Name)"
        foreach ($f in $script:SpecFiles) {
            if (-not (Test-Path -LiteralPath (Join-Path $d.FullName $f))) { New-Finding 'Specs' "$rel/$f" 'spec file is missing (copy it from specs/_template/)' }
        }
        $specPath = Join-Path $d.FullName 'spec.md'
        if ((Test-Path -LiteralPath $specPath) -and -not [regex]::IsMatch([System.IO.File]::ReadAllText($specPath), '(?m)^\*\*Status:\*\*\s*(draft|in-review|approved|shipped)\s*$')) {
            New-Finding 'Specs' "$rel/spec.md" 'needs one line **Status:** draft | in-review | approved | shipped'
        }
        # Every OQ-n line in spec.md has an analysis block in open-questions.md, and vice versa.
        $oqs = @()
        if (Test-Path -LiteralPath $specPath) {
            $oqs = @([regex]::Matches([System.IO.File]::ReadAllText($specPath), '(?m)^- \[[ xX]\] (OQ-\d+):') | ForEach-Object { $_.Groups[1].Value })
        }
        $oqPath = Join-Path $d.FullName 'open-questions.md'
        $blocks = @()
        if (Test-Path -LiteralPath $oqPath) {
            $blocks = @([regex]::Matches([System.IO.File]::ReadAllText($oqPath), '(?m)^## (OQ-\d+)\b') | ForEach-Object { $_.Groups[1].Value })
        }
        elseif ($oqs.Count -gt 0) {
            New-Finding 'Specs' "$rel/open-questions.md" ("spec.md lists {0} but open-questions.md is missing; analyze them with the analyze-open-questions skill" -f ($oqs -join ', '))
        }
        if ($blocks.Count -gt 0 -or $oqs.Count -gt 0) {
            foreach ($id in @($oqs | Where-Object { $blocks -notcontains $_ })) {
                if (Test-Path -LiteralPath $oqPath) { New-Finding 'Specs' "$rel/open-questions.md" "$id has no '## $id' analysis block" }
            }
            foreach ($id in @($blocks | Where-Object { $oqs -notcontains $_ })) {
                New-Finding 'Specs' "$rel/open-questions.md" "## $id has no '- [ ] ${id}:' line in spec.md (delete the file if the spec has no open questions)"
            }
        }
        # A ticked OQ has a decided block, and a decided block names a decider and its trace.
        if ($blocks.Count -gt 0) {
            $ticked = @([regex]::Matches([System.IO.File]::ReadAllText($specPath), '(?m)^- \[[xX]\] (OQ-\d+):') | ForEach-Object { $_.Groups[1].Value })
            $acFile = Join-Path $d.FullName 'acceptance-criteria.md'
            $acIds = @()
            if (Test-Path -LiteralPath $acFile) { $acIds = @([regex]::Matches([System.IO.File]::ReadAllText($acFile), '(?m)^- \[[ xX]\] (AC-\d+):') | ForEach-Object { $_.Groups[1].Value }) }
            $oqText = [System.IO.File]::ReadAllText($oqPath)
            $heads = @([regex]::Matches($oqText, '(?m)^## (OQ-\d+)\b'))
            for ($i = 0; $i -lt $heads.Count; $i++) {
                $id = $heads[$i].Groups[1].Value
                $end = if ($i + 1 -lt $heads.Count) { $heads[$i + 1].Index } else { $oqText.Length }
                $block = $oqText.Substring($heads[$i].Index, $end - $heads[$i].Index)
                $decided = [regex]::IsMatch($block, '\*\*Status:\*\*\s*decided\b')
                if (($ticked -contains $id) -and -not $decided) { New-Finding 'Specs' "$rel/open-questions.md" "$id is ticked in spec.md but its block's Status is not 'decided - <who>, <date>, <where>: <decision>'" }
                if ($decided -and ($ticked -notcontains $id)) { New-Finding 'Specs' "$rel/spec.md" "$id is decided in open-questions.md but not ticked in spec.md" }
                if (-not $decided) { continue }
                $trace = [regex]::Match($block, '(?m)\*\*Traced to:\*\*\s*(.*)$')
                if (-not $trace.Success) { New-Finding 'Specs' "$rel/open-questions.md" "$id is decided but has no '**Traced to:** AC-n, ...' (or 'no AC: <reason>') line"; continue }
                foreach ($ac in @([regex]::Matches($trace.Groups[1].Value, 'AC-\d+') | ForEach-Object { $_.Value })) {
                    if ($acIds -notcontains $ac) { New-Finding 'Specs' "$rel/open-questions.md" "$id is traced to $ac, which acceptance-criteria.md does not define" }
                }
            }
        }
        $acPath = Join-Path $d.FullName 'acceptance-criteria.md'
        if (-not (Test-Path -LiteralPath $acPath)) { continue }
        $ids = @([regex]::Matches([System.IO.File]::ReadAllText($acPath), '(?m)^- \[[ xX]\] (AC-\d+):') | ForEach-Object { $_.Groups[1].Value })
        if ($ids.Count -eq 0) { New-Finding 'Specs' "$rel/acceptance-criteria.md" "has no '- [ ] AC-n:' items" }
        foreach ($g in @($ids | Group-Object | Where-Object { $_.Count -gt 1 })) {
            New-Finding 'Specs' "$rel/acceptance-criteria.md" "duplicate AC id $($g.Name)"
        }
        $tpPath = Join-Path $d.FullName 'test-plan.md'
        if (-not (Test-Path -LiteralPath $tpPath)) { continue }
        $mapped = @()
        foreach ($line in [System.IO.File]::ReadAllLines($tpPath)) {
            if ($line.TrimStart().StartsWith('|')) { $mapped += @([regex]::Matches($line, 'AC-\d+') | ForEach-Object { $_.Value }) }
        }
        $defined = @($ids | Select-Object -Unique)
        foreach ($id in $defined) {
            if ($mapped -notcontains $id) { New-Finding 'Specs' "$rel/test-plan.md" "$id is not mapped in the coverage table" }
        }
        foreach ($id in @($mapped | Select-Object -Unique)) {
            if ($defined -notcontains $id) { New-Finding 'Specs' "$rel/test-plan.md" "coverage table maps undefined $id" }
        }
    }
    # Evidence for ticked items: present, cited in backticks, and naming tests that exist.
    $titles = $null; $corpus = $null
    foreach ($d in Get-ChildItem -LiteralPath $specs -Directory) {
        if ($d.Name -eq '_template') { continue }
        $acPath = Join-Path $d.FullName 'acceptance-criteria.md'
        if (-not (Test-Path -LiteralPath $acPath)) { continue }
        $acRel = "specs/$($d.Name)/acceptance-criteria.md"
        foreach ($item in Get-TickedEvidence ([System.IO.File]::ReadAllText($acPath))) {
            if ($null -eq $item.Evidence) {
                New-Finding 'Specs' $acRel ("{0} is ticked without an indented '- Evidence:' sub-item (line {1})" -f $item.Label, $item.Line)
                continue
            }
            $spans = @([regex]::Matches($item.Evidence, '`([^`]+)`') | ForEach-Object { $_.Groups[1].Value })
            if ($spans.Count -eq 0) {
                New-Finding 'Specs' $acRel ("{0} evidence must cite a test name or a command in backticks (line {1})" -f $item.Label, $item.Line)
                continue
            }
            foreach ($pm in [regex]::Matches($item.Evidence, 'Pester:\s*((?:`[^`]+`(?:\s*,\s*|\s*,?\s*and\s+|\s*)?)+)')) {
                if ($null -eq $titles) { $titles = @(Get-PesterTitles $RepoRoot) }
                foreach ($s in [regex]::Matches($pm.Groups[1].Value, '`([^`]+)`')) {
                    $t = $s.Groups[1].Value
                    if (-not (Test-PesterTitle $t $titles)) {
                        New-Finding 'Specs' $acRel ("{0} cites Pester test '{1}', which no It block under tests/ defines (line {2})" -f $item.Label, $t, $item.Line)
                    }
                }
            }
            foreach ($s in $spans) {
                if ($s -cnotmatch '^\w+_When_\w+_Then_\w+$') { continue }
                if ($null -eq $corpus) { $corpus = Get-SourceCorpus $RepoRoot }
                if (-not $corpus.Contains($s)) {
                    New-Finding 'Specs' $acRel ("{0} cites test {1}, which is not in the source corpus (line {2})" -f $item.Label, $s, $item.Line)
                }
            }
        }
    }
}

# Ticked top-level items ('- [x] AC-n: ...' or '- [x] Performance: ...') with the text of their
# indented '- Evidence:' sub-item and its continuation lines ($null when there is none).
function Get-TickedEvidence([string]$Text) {
    $lines = $Text -split "`r?`n"
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -notmatch '^- \[[xX]\] (.+)$') { continue }
        $label = ($Matches[1] -split ':')[0].Trim()
        $block = @()
        for ($j = $i + 1; $j -lt $lines.Count; $j++) {
            if ($lines[$j] -match '^\s+\S') { $block += $lines[$j]; continue }
            # A blank line inside the item, followed by more of its indented sub-items, keeps the block open.
            if ($lines[$j].Trim() -eq '' -and $j + 1 -lt $lines.Count -and $lines[$j + 1] -match '^\s+\S') { continue }
            break
        }
        $evidence = $null
        for ($k = 0; $k -lt $block.Count; $k++) {
            if ($block[$k] -notmatch '^\s+- Evidence:\s*(.*)$') { continue }
            $evidence = $Matches[1]
            for ($m = $k + 1; $m -lt $block.Count -and $block[$m] -notmatch '^\s+- '; $m++) { $evidence += ' ' + $block[$m].Trim() }
            break
        }
        [pscustomobject]@{ Label = $label; Line = $i + 1; Evidence = $evidence }
    }
}

# Titles of real Pester It commands in tests/**/*.Tests.ps1, skipping build output. Uses the
# PowerShell parser, so an 'It ...' that is only text inside a string (a fixture) is not a test. A
# title with <placeholders> is returned as written and once per -TestCases/-ForEach hashtable whose
# constant values fill every placeholder.
function Get-PesterTitles([string]$RepoRoot) {
    $dir = Join-Path $RepoRoot 'tests'
    if (-not (Test-Path -LiteralPath $dir)) { return }
    $stack = New-Object System.Collections.Generic.Stack[System.IO.DirectoryInfo]
    $stack.Push((New-Object System.IO.DirectoryInfo((Get-Item -LiteralPath $dir).FullName)))
    while ($stack.Count -gt 0) {
        $cur = $stack.Pop()
        foreach ($sub in $cur.GetDirectories()) {
            if ($script:CorpusSkipDirs -notcontains $sub.Name -and ($sub.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -eq 0) { $stack.Push($sub) }
        }
        foreach ($f in $cur.GetFiles('*.Tests.ps1')) { Get-ItTitlesFromFile $f.FullName }
    }
}

function Get-ItTitlesFromFile([string]$Path) {
    $tokens = $null; $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($Path, [ref]$tokens, [ref]$errors)
    $its = $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'It' }, $true)
    foreach ($c in $its) {
        $els = $c.CommandElements
        $title = $null; $cases = $null
        for ($i = 1; $i -lt $els.Count; $i++) {
            $e = $els[$i]
            if ($e -is [System.Management.Automation.Language.CommandParameterAst]) {
                $value = $e.Argument
                if ($null -eq $value -and $i + 1 -lt $els.Count) { $i++; $value = $els[$i] }
                if (@('Name') -contains $e.ParameterName -and $value -is [System.Management.Automation.Language.StringConstantExpressionAst]) { $title = $value.Value }
                if (@('TestCases', 'ForEach') -contains $e.ParameterName) { $cases = $value }
                continue
            }
            if ($null -eq $title -and $e -is [System.Management.Automation.Language.StringConstantExpressionAst]) { $title = $e.Value }
        }
        if (-not $title) { continue }
        $title
        if ($null -eq $cases -or $title -notmatch '<[^>]+>') { continue }
        foreach ($ht in $cases.FindAll({ param($n) $n -is [System.Management.Automation.Language.HashtableAst] }, $true)) {
            $filled = $title
            foreach ($kv in $ht.KeyValuePairs) {
                $key = $kv.Item1
                if (-not ($key -is [System.Management.Automation.Language.StringConstantExpressionAst])) { continue }
                $val = $kv.Item2.Find({ param($n) $n -is [System.Management.Automation.Language.ConstantExpressionAst] }, $true)
                if ($val) { $filled = $filled.Replace('<' + $key.Value + '>', [string]$val.Value) }
            }
            if ($filled -notmatch '<[^>]+>') { $filled }
        }
    }
}

# A cited title must equal a test title exactly; a placeholder title matches only as written or as
# filled in from its own test cases (see Get-ItTitlesFromFile), never as a wildcard.
function Test-PesterTitle([string]$Cited, [string[]]$Titles) {
    foreach ($t in $Titles) { if ($t -ceq $Cited) { return $true } }
    return $false
}

$script:LintChecks['Specs'] = { param($r) Test-Specs $r }

# --- lint: spec first (feature, bug and security tickets) --------------------------------------

$script:TicketKinds = @('feature', 'bug', 'chore', 'security', 'refactor', 'spike')
$script:SpecFirstKinds = @('feature', 'bug', 'security')
$script:SpecFirstLegacyRel = 'scripts/harness/spec-first-legacy.txt'
# The rule took effect on this day. A legacy entry must name a ticket created before it.
$script:SpecFirstCutoffUtc = New-Object DateTime 2026, 12, 5, 0, 0, 0, ([DateTimeKind]::Utc)
# A createdUtc before this is the templates' 1970-01-01 placeholder, never a real ticket date.
$script:TicketEpochUtc = New-Object DateTime 2000, 1, 1, 0, 0, 0, ([DateTimeKind]::Utc)
# specs/<slug> (or specs\<slug>) followed by a separator or the end of the token, not by a file
# extension. Not part of another path such as docs/specs/, but ../../specs/ is fine.
$script:SpecLinkPattern = '(?<![\w.-])(?<![\w-][/\\])specs[/\\]([A-Za-z0-9][A-Za-z0-9_-]*)(?![A-Za-z0-9_-]|\.[A-Za-z0-9])'
# Checkbox items, '- [x] text' or '* [x] text'.
$script:CheckboxPattern = '^\s*[-*] \[([ xX])\]\s*(.*)$'
# Text that starts a step heading, bold or not: 'Step 2 - Fix', '**Step 2 - Fix**'.
$script:StepHeadingPattern = '^(?:\*\*)?Step\s+(\d+)\b'

# Lines of the '## <Name>' section (a trailing colon is allowed), up to the next '## ' heading.
function Get-MarkdownSection([string]$Body, [string]$Name) {
    $out = @()
    $in = $false
    foreach ($line in ($Body -split "`r?`n")) {
        if ($line -match '^##\s+(.+?)\s*:?\s*$') { $in = ($Matches[1] -eq $Name); continue }
        if ($in) { $out += $line }
    }
    return $out
}

# Markdown without HTML comments and fenced blocks: examples there are not links or progress.
function Remove-MarkdownNoise([string]$Text) {
    $t = [regex]::Replace($Text, '(?s)<!--.*?-->', '')
    return ((Get-UnfencedLines $t | ForEach-Object { $_.Line }) -join "`n")
}

# A front-matter value without quotes, a trailing '# comment' or case.
function Get-TicketField([string[]]$Front, [string]$Key) {
    $v = Get-FrontmatterValue -Front $Front -Key $Key
    if ($null -eq $v) { return $null }
    return (Remove-Quotes (($v -replace '\s+#.*$', '').Trim())).ToLowerInvariant()
}

# A ticket has started implementation when its status is completed, a checkbox after Step 1 is
# ticked, or Step 1 is done: its heading or every task under it ticked, the approval task included.
# A step heading is a checkbox or a ### heading whose text starts 'Step N'. Without any step
# heading the layout is unknown, so any ticked box counts. A skipped task ('- [x] ~~title~~')
# counts as ticked. Status alone can't tell: a new ticket is created in_progress, and a finished one
# can wait in awaiting_approval for its PR.
function Test-TicketStarted([string[]]$Steps, [string]$Status) {
    if ($Status -eq 'completed') { return $true }
    $step = 0
    $sawHeading = $false
    $anyTicked = $false
    $tasks = @()
    foreach ($line in $Steps) {
        if ($line -match '^\s*#{3,6}\s+(.*)$') {
            if ($Matches[1] -match $script:StepHeadingPattern) { $step = [int]$Matches[1]; $sawHeading = $true }
            continue
        }
        if ($line -notmatch $script:CheckboxPattern) { continue }
        $ticked = ($Matches[1] -ne ' ')
        $text = $Matches[2]
        if ($ticked) { $anyTicked = $true }
        if ($text -match $script:StepHeadingPattern) {
            $step = [int]$Matches[1]
            $sawHeading = $true
            if ($ticked) { return $true }   # Step 1 done, or a later step done
            continue
        }
        if ($step -ge 2 -and $ticked) { return $true }
        if ($step -eq 1) { $tasks += $ticked }
    }
    if (-not $sawHeading) { return $anyTicked }
    return ($tasks.Count -gt 0 -and @($tasks | Where-Object { -not $_ }).Count -eq 0)
}

# Why a legacy entry's createdUtc does not prove a pre-rule ticket, or $null when it does.
function Get-LegacyDateProblem([string]$Created) {
    if (-not $Created) { return 'its ticket has no createdUtc' }
    $dt = [datetime]::MinValue
    $styles = [System.Globalization.DateTimeStyles]::AdjustToUniversal -bor [System.Globalization.DateTimeStyles]::AssumeUniversal
    if (-not [datetime]::TryParse($Created, [System.Globalization.CultureInfo]::InvariantCulture, $styles, [ref]$dt)) { return "its createdUtc '$Created' is not a date" }
    if ($dt -lt $script:TicketEpochUtc) { return "its createdUtc $Created is the template placeholder, not a creation date" }
    if ($dt -ge $script:SpecFirstCutoffUtc) { return "its ticket was created $Created, on or after the rule took effect (2026-12-05)" }
    return $null
}

# The legacy list is closed: each entry needs a '# reason', and a ticket it names that exists here
# must have been created before the rule. An entry that fails is reported and not honoured. A
# ticket that lives only on another branch is accepted; Pester pins the list's exact IDs.
function Get-SpecFirstLegacy([string]$RepoRoot) {
    $ids = New-Object 'System.Collections.Generic.HashSet[string]'
    $findings = @()
    $path = Join-Path $RepoRoot $script:SpecFirstLegacyRel
    if (Test-Path -LiteralPath $path) {
        foreach ($raw in [System.IO.File]::ReadAllLines($path)) {
            $line = $raw.Trim()
            if (-not $line -or $line.StartsWith('#')) { continue }
            if ($line -match '^(\S+)\s+#\s*\S') { [void]$ids.Add($Matches[1]) }
            else { $findings += New-Finding 'SpecFirst' $script:SpecFirstLegacyRel "legacy entry '$line' has no '# reason'" }
        }
    }
    foreach ($id in @($ids)) {
        $ticket = Join-Path $RepoRoot ".agent/tickets/$id/ticket.md"
        if (-not (Test-Path -LiteralPath $ticket -PathType Leaf)) { continue }
        $front = (Split-Frontmatter -Text ([System.IO.File]::ReadAllText($ticket))).Front
        $problem = Get-LegacyDateProblem (Get-TicketField $front 'createdUtc')
        if (-not $problem) { continue }
        [void]$ids.Remove($id)
        $findings += New-Finding 'SpecFirst' $script:SpecFirstLegacyRel ("legacy entry {0} is not a pre-rule ticket: {1}. The list is closed; write the ticket's spec instead" -f $id, $problem)
    }
    return @{ Ids = $ids; Findings = $findings }
}

# Every ticket declares one of the six kinds. A feature, bug or security ticket that has started
# implementation links specs/<slug>/ under ## Links, and each linked folder holds the three spec
# files. Abandoned tickets and valid legacy entries are skipped.
function Test-SpecFirst([string]$RepoRoot) {
    $legacy = Get-SpecFirstLegacy $RepoRoot
    $legacy.Findings
    $dir = Join-Path $RepoRoot '.agent/tickets'
    if (-not (Test-Path -LiteralPath $dir)) { return }
    foreach ($d in Get-ChildItem -LiteralPath $dir -Directory) {
        if ($d.Name.StartsWith('_')) { continue }
        $path = Join-Path $d.FullName 'ticket.md'
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        $rel = ".agent/tickets/$($d.Name)/ticket.md"
        $parts = Split-Frontmatter -Text ([System.IO.File]::ReadAllText($path))
        $kind = Get-TicketField $parts.Front 'kind'
        $status = Get-TicketField $parts.Front 'status'
        if (-not $kind) { New-Finding 'SpecFirst' $rel ("has no kind in its front-matter: set one of {0}" -f ($script:TicketKinds -join ', ')); continue }
        if ($script:TicketKinds -notcontains $kind) { New-Finding 'SpecFirst' $rel ("kind '{0}' is not one of {1}" -f $kind, ($script:TicketKinds -join ', ')); continue }
        if ($script:SpecFirstKinds -notcontains $kind -or $status -eq 'abandoned' -or $legacy.Ids.Contains($d.Name)) { continue }
        $body = Remove-MarkdownNoise $parts.Body
        $steps = @(Get-MarkdownSection $body 'Steps')
        if ($steps.Count -eq 0) { $steps = @($body -split "`n") }   # no Steps section: every checkbox counts
        if (-not (Test-TicketStarted $steps $status)) { continue }
        $links = (Get-MarkdownSection $body 'Links') -join "`n"
        $slugs = @([regex]::Matches($links, $script:SpecLinkPattern) | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
        if ($slugs.Count -eq 0) {
            New-Finding 'SpecFirst' $rel ("{0} ticket has started implementation but links no specs/<slug>/ under ## Links: write the spec first (.claude/skills/analyze-requirement/SKILL.md) and link it under Docs" -f $kind)
            continue
        }
        foreach ($s in $slugs) {
            $specDir = Join-Path $RepoRoot "specs/$s"
            if (-not (Test-Path -LiteralPath $specDir -PathType Container)) { New-Finding 'SpecFirst' $rel "links specs/$s/, which does not exist"; continue }
            foreach ($f in $script:SpecFiles) {
                if (-not (Test-Path -LiteralPath (Join-Path $specDir $f) -PathType Leaf)) { New-Finding 'SpecFirst' $rel "specs/$s/$f is missing (copy it from specs/_template/)" }
            }
        }
    }
}

$script:LintChecks['SpecFirst'] = { param($r) Test-SpecFirst $r }

# --- lint: skill eval sets ---------------------------------------------------------------------

Import-Module (Join-Path $PSScriptRoot 'SkillEval.psm1')

function Test-Evals([string]$RepoRoot) {
    $dir = Join-Path $RepoRoot 'tests/skill-evals'
    if (-not (Test-Path -LiteralPath $dir)) { return }
    foreach ($d in Get-ChildItem -LiteralPath $dir -Directory) {
        if ($d.Name.StartsWith('_')) { continue }
        $rel = "tests/skill-evals/$($d.Name)/evals.json"
        $path = Join-Path $d.FullName 'evals.json'
        if (-not (Test-Path -LiteralPath $path)) { New-Finding 'Evals' $rel 'missing evals.json'; continue }
        if (-not (Test-Path -LiteralPath (Join-Path $RepoRoot ".claude/skills/$($d.Name)/SKILL.md"))) {
            New-Finding 'Evals' $rel "no skill .claude/skills/$($d.Name)/SKILL.md to evaluate"
            continue
        }
        try { Read-SkillEvalSet -Path $path | Out-Null } catch { New-Finding 'Evals' $rel $_.Exception.Message }
    }
}

$script:LintChecks['Evals'] = { param($r) Test-Evals $r }

# --- lint: e2e spec map ------------------------------------------------------------------------

# tests/e2e/README.md is the map of what the e2e specs prove, so it lists every one of them.
function Test-E2eReadme([string]$RepoRoot) {
    $dir = Join-Path $RepoRoot 'tests/e2e/tests'
    if (-not (Test-Path -LiteralPath $dir)) { return }
    $rel = 'tests/e2e/README.md'
    $path = Join-Path $RepoRoot $rel
    $text = if (Test-Path -LiteralPath $path) { Read-Normalized $path } else { '' }
    $listed = @([regex]::Matches($text, '(?m)^\| `tests/([^`]+)` \|') | ForEach-Object { $_.Groups[1].Value })
    $specs = @(Get-ChildItem -LiteralPath $dir -File | Where-Object { $_.Name -match '\.(spec|setup)\.ts$' } | ForEach-Object { $_.Name })
    foreach ($s in $specs) {
        if ($listed -cnotcontains $s) { New-Finding 'E2e' $rel "tests/$s has no row in the What runs table" }
    }
    foreach ($l in $listed) {
        if ($specs -cnotcontains $l) { New-Finding 'E2e' $rel "tests/$l is listed but doesn't exist" }
    }
}

$script:LintChecks['E2e'] = { param($r) Test-E2eReadme $r }

# --- lint: public ------------------------------------------------------------------------------

function Invoke-HarnessLint {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$RepoRoot, [string[]]$Category)
    $root = (Get-Item -LiteralPath $RepoRoot).FullName
    $cats = if ($Category) { @($Category | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ }) } else { @($script:LintChecks.Keys) }
    foreach ($c in $cats) {
        if (-not $script:LintChecks.Contains($c)) {
            throw ("Unknown lint category '{0}'. Known: {1}" -f $c, (@($script:LintChecks.Keys) -join ', '))
        }
        & $script:LintChecks[$c] $root
    }
}

function Get-HarnessContextReport {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$RepoRoot)
    $root = (Get-Item -LiteralPath $RepoRoot).FullName
    $skills = @(Get-SkillInfo $root | Where-Object { $_.Path })
    $model = @($skills | Where-Object { -not $_.UserOnly })
    $chars = 0
    foreach ($s in $model) { if ($s.Description) { $chars += $s.Description.Length } }
    [pscustomobject]@{
        AlwaysOnBytes     = Get-AlwaysOnBytes $root
        ModelSkillCount   = $model.Count
        UserSkillCount    = $skills.Count - $model.Count
        SkillListingChars = $chars
    }
}

Export-ModuleMember -Function Split-Frontmatter, Get-FrontmatterValue, Get-FrontmatterList,
    ConvertTo-CopilotInstruction, ConvertTo-CopilotAgent, Invoke-HarnessGenerate, Invoke-HarnessSync,
    Get-HarnessDrift, Invoke-HarnessLint, Get-HarnessContextReport
