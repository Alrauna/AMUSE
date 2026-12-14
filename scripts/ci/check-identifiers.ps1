# Checks the tracked files and the commit messages of a range for machine
# identifiers: drive-letter paths, home-directory paths, an at sign joined
# to seven or more hexadecimal digits, and host or port numbers. A path
# placeholder in angle brackets or three dots passes. A pinned action
# reference on a workflow uses line passes. When AMUSE_PRIVATE_TERMS_FILE
# names a file, the check also fails on each private term of that file, as
# a whole word in any case. That file must live outside the repository. CI
# never sets the variable.
#
# A hit prints the file or the commit, the line number, and the rule name.
# It never prints the matched text, so a hit cannot leak into a log.
#
# Without -Range, the commit range comes from the GitHub event: the base
# branch of a pull request, or the earlier commit of a push. A local run
# without -Range checks the files only. A tracked file that is missing from
# the working tree is skipped. A file with a NUL byte in its first 8000
# bytes is binary and is skipped.
#
# Dot-source this file to get its functions. Run it directly to check.
param([string]$Root = '', [string]$Range = '')
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'lib/Common.ps1')

# Known safe hits, by repository path and rule. One entry covers every hit
# of that rule in that file. Each entry names its reason.
$identifierAllowlist = @(
    # The home path of the CI low user, built from a variable.
    @{ Path = 'scripts/ci/lib/Isolation.ps1'; Rule = 'home-path' },
    # The expected home path of the CI low user in the isolation tests.
    @{ Path = 'scripts/ci/tests/Isolation.Tests.ps1'; Rule = 'home-path' },
    # Argument quoting tests with a generic Program Files path.
    @{ Path = 'scripts/ci/tests/RunTests.Tests.ps1'; Rule = 'drive-path' }
)

# A workflow line that pins an action to a full commit SHA.
$usesPinPattern = '^\s*(?:-\s*)?uses:\s*[A-Za-z0-9_.-]+/[A-Za-z0-9_./-]+@[0-9a-f]{40}\s*(?:#.*)?$'

function Get-IdentifierRules {
    return @(
        @{ Name = 'drive-path'; Pattern = '(?<![A-Za-z0-9])[A-Za-z]:[\\/](?=[A-Za-z0-9_.$%~ -])' },
        @{ Name = 'home-path'; Pattern = '(?<![A-Za-z0-9.])(?:[\\/]Users[\\/](?!<|\.\.\.)[^\\/\s''"`]+|\/home\/(?!<|\.\.\.)[^\/\s''"`]+)' },
        @{ Name = 'at-hex'; Pattern = '@[0-9A-Fa-f]{7,}(?![0-9A-Za-z])' },
        @{ Name = 'host-port'; Pattern = '(?i)\b(?:localhost|127\.0\.0\.1|0\.0\.0\.0)\s*:\s*\d{2,5}\b|\bports?\s*[:=]?\s*\d{4,5}\b' }
    )
}

function Test-AllowedHit([string]$source, [string]$rule) {
    foreach ($entry in $identifierAllowlist) {
        if ($entry.Path -ceq $source -and $entry.Rule -ceq $rule) { return $true }
    }
    return $false
}

# Returns one hit per match: the source, the line number from 1, and the
# rule name. A hit never carries the matched text. The allowlist never
# applies to a private term.
function Find-IdentifierHits([string]$text, [string]$source, $rules) {
    $hits = [System.Collections.Generic.List[object]]::new()
    if ([string]::IsNullOrEmpty($text)) { return @() }
    foreach ($rule in $rules) {
        if ($rule.Name -ne 'private-term' -and (Test-AllowedHit $source $rule.Name)) { continue }
        foreach ($match in [regex]::Matches($text, $rule.Pattern)) {
            $lineStart = 0
            if ($match.Index -gt 0) { $lineStart = $text.LastIndexOf([char]10, $match.Index - 1) + 1 }
            if ($rule.Name -eq 'at-hex') {
                $lineEnd = $text.IndexOf([char]10, $match.Index)
                if ($lineEnd -lt 0) { $lineEnd = $text.Length }
                $line = $text.Substring($lineStart, $lineEnd - $lineStart).TrimEnd([char]13)
                if ($line -cmatch $usesPinPattern) { continue }
            }
            $lineNumber = [regex]::Matches($text.Substring(0, $lineStart), "`n").Count + 1
            $hits.Add([pscustomobject]@{ Source = $source; Line = $lineNumber; Rule = $rule.Name })
        }
    }
    return @($hits)
}

# Reads the private term file. Returns an empty list for an empty path.
# Blank lines and lines that start with # are skipped. Throws when the file
# is missing, when it sits inside the repository, or when a term is shorter
# than 3 characters.
function Read-PrivateTerms([string]$path, [string]$root) {
    if ([string]::IsNullOrWhiteSpace($path)) { return @() }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw 'The file that AMUSE_PRIVATE_TERMS_FILE names is missing.'
    }
    $full = [IO.Path]::GetFullPath($path)
    $rootFull = [IO.Path]::GetFullPath($root).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    if ($full.StartsWith($rootFull, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The private term file must live outside the repository.'
    }
    $terms = @(
        Get-Content -LiteralPath $full -Encoding utf8 |
            ForEach-Object { $_.Trim() } |
            Where-Object { $_ -and -not $_.StartsWith('#') }
    )
    foreach ($term in $terms) {
        if ($term.Length -lt 3) { throw 'A private term is shorter than 3 characters.' }
    }
    return $terms
}

function ConvertTo-PrivateTermRules([string[]]$terms) {
    return @($terms | Where-Object { $_ } | ForEach-Object {
        @{ Name = 'private-term'; Pattern = '(?i)(?<![A-Za-z0-9])' + [regex]::Escape($_) + '(?![A-Za-z0-9])' }
    })
}

# The commit range to read. An explicit range wins. Otherwise the GitHub
# event decides. An empty result means no commit message is read.
function Resolve-CommitRange([string]$range) {
    if ($range) { return $range }
    if ($env:GITHUB_EVENT_NAME -eq 'pull_request') {
        if (-not $env:PR_BASE) { throw 'The pull request names no base branch.' }
        return "refs/remotes/origin/$($env:PR_BASE)..HEAD"
    }
    if ($env:GITHUB_EVENT_NAME -eq 'push') {
        if (-not $env:PUSH_BEFORE) { throw 'The push event names no earlier commit.' }
        # A new branch has no earlier commit. The tree check still runs.
        if ($env:PUSH_BEFORE -eq '0000000000000000000000000000000000000000') { return '' }
        return "$($env:PUSH_BEFORE)..HEAD"
    }
    return ''
}

function Get-TrackedTextFiles([string]$root) {
    $list = (& git -C $root ls-files -z) -join "`n"
    if ($LASTEXITCODE -ne 0) { throw 'Listing the tracked files failed.' }
    $files = [System.Collections.Generic.List[object]]::new()
    foreach ($relative in ($list -split [char]0)) {
        if (-not $relative) { continue }
        $full = Join-Path $root $relative
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { continue }
        $bytes = [IO.File]::ReadAllBytes($full)
        if ([Array]::IndexOf($bytes, [byte]0, 0, [Math]::Min($bytes.Length, 8000)) -ge 0) { continue }
        $files.Add([pscustomobject]@{ Path = $relative; Text = [Text.Encoding]::UTF8.GetString($bytes) })
    }
    return @($files)
}

function Get-CommitMessages([string]$root, [string]$range) {
    if (-not $range) { return @() }
    $base = ($range -split '\.\.')[0]
    & git -C $root rev-parse --verify --quiet "$base^{commit}" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'The base commit of the range is missing from the checkout.' }
    $raw = (& git -C $root log '--format=%H%x00%B%x1e' $range) -join "`n"
    if ($LASTEXITCODE -ne 0) { throw 'Reading the commit messages failed.' }
    $messages = [System.Collections.Generic.List[object]]::new()
    foreach ($record in ($raw -split [char]0x1e)) {
        $parts = $record.TrimStart([char]10) -split [char]0, 2
        if ($parts.Count -lt 2) { continue }
        $messages.Add([pscustomobject]@{ Source = "commit $($parts[0].Substring(0, 12))"; Text = $parts[1] })
    }
    return @($messages)
}

if ($MyInvocation.InvocationName -ne '.') {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'
    [Console]::OutputEncoding = [Text.Encoding]::UTF8

    if (-not $Root) {
        $Root = $env:GITHUB_WORKSPACE
        if (-not $Root) {
            # The script sits in scripts/ci, so the repo root is two levels up.
            $Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
        }
    }
    if (-not (Test-Path -LiteralPath (Join-Path $Root 'ProjectSettings/ProjectVersion.txt'))) {
        throw 'The repo root is wrong. ProjectVersion.txt is missing at the root.'
    }

    $terms = @(Read-PrivateTerms $env:AMUSE_PRIVATE_TERMS_FILE $Root)
    $rules = @(Get-IdentifierRules) + @(ConvertTo-PrivateTermRules $terms)
    $hits = [System.Collections.Generic.List[object]]::new()

    $files = @(Get-TrackedTextFiles $Root)
    foreach ($file in $files) {
        foreach ($hit in @(Find-IdentifierHits $file.Text $file.Path $rules)) { $hits.Add($hit) }
    }
    $messages = @(Get-CommitMessages $Root (Resolve-CommitRange $Range))
    foreach ($message in $messages) {
        foreach ($hit in @(Find-IdentifierHits $message.Text $message.Source $rules)) { $hits.Add($hit) }
    }

    if ($hits.Count -gt 0) {
        foreach ($hit in $hits) { Say "$($hit.Source):$($hit.Line): $($hit.Rule)" }
        throw "The identifier check found $($hits.Count) hits."
    }
    $termNote = 'no private term file'
    if ($terms.Count -gt 0) { $termNote = "$($terms.Count) private terms" }
    Say "- identifier check passed, $($files.Count) files, $($messages.Count) commit messages, $termNote"
}
