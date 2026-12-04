<#
.SYNOPSIS
    Validates the `multi-agent-code-review` skill package structure and hygiene.
.DESCRIPTION
    Checks YAML frontmatter constraints, SKILL.md line budget, relative link integrity,
    and ensures no organization/project-specific identifiers leaked into the global skill.
#>
[CmdletBinding()]
param(
    [string]$SkillRoot = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($SkillRoot)) {
    $scriptDir = if (-not [string]::IsNullOrWhiteSpace($PSScriptRoot)) {
        $PSScriptRoot
    }
    else {
        Split-Path -Path $MyInvocation.MyCommand.Path -Parent
    }
    $SkillRoot = Split-Path -Path $scriptDir -Parent
}

$errors = New-Object System.Collections.Generic.List[string]
$resolvedRoot = (Resolve-Path -LiteralPath $SkillRoot).Path
$skillFile = Join-Path $resolvedRoot 'SKILL.md'

if (-not (Test-Path -LiteralPath $skillFile)) {
    throw "Missing required file: $skillFile"
}

$rawContent = Get-Content -LiteralPath $skillFile -Raw -Encoding UTF8
$lines = Get-Content -LiteralPath $skillFile -Encoding UTF8

# 1. Line budget check
if ($lines.Count -gt 500) {
    $errors.Add("SKILL.md exceeds 500 lines ($($lines.Count) lines).")
}

# 2. Frontmatter extraction & validation
$fmMatch = [regex]::Match($rawContent, '(?s)^---\r?\n(.*?)\r?\n---')
if (-not $fmMatch.Success) {
    $errors.Add('SKILL.md is missing valid YAML frontmatter delimited by ---.')
}
else {
    $fm = $fmMatch.Groups[1].Value

    $nameMatch = [regex]::Match($fm, '(?m)^name:\s*(.+?)\s*$')
    if (-not $nameMatch.Success) {
        $errors.Add('Frontmatter is missing required field: name.')
    }
    else {
        $skillName = $nameMatch.Groups[1].Value.Trim()
        if ($skillName.Length -gt 64) {
            $errors.Add("Skill name exceeds 64 chars: '$skillName'.")
        }
        if ($skillName -notmatch '^[a-z0-9-]+$') {
            $errors.Add("Skill name must be lowercase letters, numbers, and hyphens only: '$skillName'.")
        }
    }

    $descMatch = [regex]::Match($fm, '(?ms)^description:\s*(>-|>|\|)?\s*(.+?)(?=^\w+:|\z)')
    if (-not $descMatch.Success) {
        $errors.Add('Frontmatter is missing required field: description.')
    }
    else {
        $descText = ($descMatch.Groups[2].Value -replace '\r?\n\s*', ' ').Trim()
        if ([string]::IsNullOrWhiteSpace($descText)) {
            $errors.Add('Frontmatter description is empty.')
        }
        elseif ($descText.Length -gt 1024) {
            $errors.Add("Frontmatter description exceeds 1024 chars ($($descText.Length) chars).")
        }
    }
}

# 3. Relative markdown link check inside SKILL.md
$linkMatches = [regex]::Matches($rawContent, '\[[^\]]+\]\(([^)]+)\)')
foreach ($m in $linkMatches) {
    $target = $m.Groups[1].Value.Trim()
    if ($target -match '^(https?://|mailto:|#)') {
        continue
    }
    $targetPath = Join-Path $resolvedRoot $target
    if (-not (Test-Path -LiteralPath $targetPath)) {
        $errors.Add("Broken relative link in SKILL.md: '$target' -> '$targetPath'.")
    }
}

# 4. Leak check for project-specific identifiers (excluding this validator script)
$forbiddenPatterns = @('DPMPlatform', 'BizPlat', 'WorkflowItem', 'dpm_retrieve', 'vuthao')
$selfPath = $PSCommandPath
$allFiles = Get-ChildItem -LiteralPath $resolvedRoot -Recurse -File | Where-Object {
    $_.FullName -ne $selfPath
}

foreach ($file in $allFiles) {
    $text = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8
    foreach ($pattern in $forbiddenPatterns) {
        if ($text -match [regex]::Escape($pattern)) {
            $rel = $file.FullName.Substring($resolvedRoot.Length).TrimStart('\', '/')
            $errors.Add("Project-specific identifier '$pattern' found in '$rel'.")
        }
    }
}

if ($errors.Count -gt 0) {
    Write-Host 'Skill validation FAILED:' -ForegroundColor Red
    foreach ($err in $errors) {
        Write-Host "  - $err" -ForegroundColor Red
    }
    exit 1
}

Write-Host "Skill validation PASSED for '$resolvedRoot' (SKILL.md: $($lines.Count) lines, $($allFiles.Count) files scanned)." -ForegroundColor Green
exit 0
