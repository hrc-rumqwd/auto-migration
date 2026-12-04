<#
.SYNOPSIS
    Initializes a `.agents/code-review-profile.md` overlay in a target repository.
.DESCRIPTION
    Copies `references/project-overlay-template.md` from the `multi-agent-code-review`
    skill into `<TargetRepo>/.agents/code-review-profile.md` and pre-fills detected
    project name and stack hints without overwriting an existing profile unless -Force is set.
.PARAMETER TargetRepo
    Path to the target repository root. Defaults to the current working directory.
.PARAMETER Force
    Overwrite an existing `.agents/code-review-profile.md` file if present.
#>
[CmdletBinding()]
param(
    [string]$TargetRepo = (Get-Location).Path,
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$skillRoot = Split-Path -Path $PSScriptRoot -Parent
$templatePath = Join-Path $skillRoot 'references/project-overlay-template.md'

if (-not (Test-Path -LiteralPath $templatePath)) {
    throw "Template file not found: $templatePath"
}

if (-not (Test-Path -LiteralPath $TargetRepo)) {
    throw "Target repository path does not exist: $TargetRepo"
}

$resolvedTarget = (Resolve-Path -LiteralPath $TargetRepo).Path
$projectName = Split-Path -Path $resolvedTarget -Leaf
$agentsDir = Join-Path $resolvedTarget '.agents'
$destinationPath = Join-Path $agentsDir 'code-review-profile.md'

if ((Test-Path -LiteralPath $destinationPath) -and -not $Force) {
    throw "Profile already exists at '$destinationPath'. Re-run with -Force to overwrite."
}

$detectedStacks = New-Object System.Collections.Generic.List[string]
if (Test-Path -LiteralPath (Join-Path $resolvedTarget 'package.json')) {
    $detectedStacks.Add('Node.js / TypeScript / JavaScript')
}
if ((Get-ChildItem -LiteralPath $resolvedTarget -Filter '*.sln' -File -ErrorAction SilentlyContinue) -or
    (Get-ChildItem -LiteralPath $resolvedTarget -Filter '*.csproj' -File -ErrorAction SilentlyContinue)) {
    $detectedStacks.Add('.NET / C#')
}
if ((Test-Path -LiteralPath (Join-Path $resolvedTarget 'pyproject.toml')) -or
    (Test-Path -LiteralPath (Join-Path $resolvedTarget 'requirements.txt'))) {
    $detectedStacks.Add('Python')
}
if (Test-Path -LiteralPath (Join-Path $resolvedTarget 'go.mod')) {
    $detectedStacks.Add('Go')
}
if ((Test-Path -LiteralPath (Join-Path $resolvedTarget 'pom.xml')) -or
    (Test-Path -LiteralPath (Join-Path $resolvedTarget 'build.gradle')) -or
    (Test-Path -LiteralPath (Join-Path $resolvedTarget 'build.gradle.kts'))) {
    $detectedStacks.Add('Java / JVM')
}
if (Test-Path -LiteralPath (Join-Path $resolvedTarget 'Cargo.toml')) {
    $detectedStacks.Add('Rust')
}
if ((Test-Path -LiteralPath (Join-Path $resolvedTarget 'Dockerfile')) -or
    (Test-Path -LiteralPath (Join-Path $resolvedTarget 'docker-compose.yml')) -or
    (Test-Path -LiteralPath (Join-Path $resolvedTarget 'docker-compose.yaml'))) {
    $detectedStacks.Add('Docker / Containers')
}

$stackSummary = if ($detectedStacks.Count -gt 0) {
    $detectedStacks -join ', '
}
else {
    '<fill in your primary stack>'
}

$content = Get-Content -LiteralPath $templatePath -Raw -Encoding UTF8
$content = $content.Replace('<project-name>', $projectName)
$content = $content.Replace('<e.g., TypeScript / React / Node.js / PostgreSQL>', $stackSummary)

New-Item -ItemType Directory -Force -Path $agentsDir | Out-Null
[System.IO.File]::WriteAllText($destinationPath, $content, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "Created code review profile: $destinationPath"
Write-Host "Detected stack: $stackSummary"
