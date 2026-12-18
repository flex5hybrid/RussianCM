[CmdletBinding()]
param(
    [string] $Base = 'HEAD',
    [string] $Target
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$registryFile = Join-Path $root 'Docs/rucm/community-feedback/upstream-changes.json'
$registry = Get-Content -LiteralPath $registryFile -Raw -Encoding UTF8 | ConvertFrom-Json -AsHashtable
$gitArgs = @('-C', $root, '-c', 'core.quotePath=false', 'diff', '--no-ext-diff',
             '--no-textconv', '--no-renames')
$refs = @($Base)
if ($Target) {
    $refs += $Target
}

$paths = @(git @gitArgs --name-only --diff-filter=DMT @refs --)
if ($LASTEXITCODE) {
    throw 'Could not list changed files.'
}

$failures = [System.Collections.Generic.List[string]]::new()
$checked = 0
foreach ($path in $paths) {
    if ($path -match '(^|/)(_RuMC14|_RuCM|Content\.RUMC)(/|$)' -or $path -cin $registry.owned) {
        continue
    }

    $exception = $registry.exceptions[$path]
    if ($null -ne $exception) {
        if ($exception.marker -cne 'RuCM changes' -or $exception.task -notmatch '^CFB-\d\d$' -or
            [string]::IsNullOrWhiteSpace($exception.section) -or [string]::IsNullOrWhiteSpace($exception.reason)) {
            $failures.Add("${path}: incomplete exception in $registryFile")
        }
        continue
    }

    $checked++
    $diff = @(git @gitArgs --unified=0 @refs -- ":(literal)$path")
    if ($LASTEXITCODE) {
        throw "Could not read diff for $path."
    }

    $lineNumber = 0
    $inHunk = $false
    $deletions = $false
    $addedCode = $false
    foreach ($line in $diff) {
        if ($line -match '^(Binary files |GIT binary patch|Submodule )') {
            $failures.Add("${path}: binary or submodule change requires a registry entry")
        } elseif ($line -match '^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@') {
            if ($inHunk -and $deletions -and !$addedCode -and !$registry.deletions.Contains($path)) {
                $failures.Add("${path}: pure deletion near line $lineNumber requires a deletion entry")
            }
            $lineNumber = [int] $Matches[1]
            $inHunk = $true
            $deletions = $false
            $addedCode = $false
        } elseif ($inHunk -and $line.StartsWith('+')) {
            $content = $line.Substring(1)
            if (![string]::IsNullOrWhiteSpace($content)) {
                $addedCode = $true
                if ($content -cnotmatch '(//|#|<!--|/\*)\s*RuCM changes(?:\W|$)') {
                    $failures.Add("${path}:${lineNumber}: missing RuCM changes comment")
                }
            }
            $lineNumber++
        } elseif ($inHunk -and $line.StartsWith('-') -and ![string]::IsNullOrWhiteSpace($line.Substring(1))) {
            $deletions = $true
        }
    }
    if ($deletions -and !$addedCode -and !$registry.deletions.Contains($path)) {
        $failures.Add("${path}: pure deletion near line $lineNumber requires a deletion entry")
    }
}

if ($failures.Count -gt 0) {
    $failures | Write-Output
    exit 1
}
Write-Output "RuCM changes: checked $checked modified upstream files."
