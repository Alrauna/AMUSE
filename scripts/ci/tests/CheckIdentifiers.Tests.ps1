# Tests for scripts/ci/check-identifiers.ps1. Run them with Pester 5.7.1:
# pwsh -NoProfile -Command "Import-Module Pester -RequiredVersion 5.7.1; Invoke-Pester scripts/ci/tests/CheckIdentifiers.Tests.ps1 -Output Detailed"
# Every identifier sample below is built from pieces, so this file itself
# passes the identifier check without an allowlist entry.
Set-StrictMode -Version Latest

Describe 'Identifier check' {
    BeforeAll {
        Set-StrictMode -Version Latest
        . (Join-Path $PSScriptRoot '../check-identifiers.ps1')
        # The tests below must fail when a function is missing. They must not
        # pass because a throw test silently swallowed the error.
        foreach ($name in 'Get-IdentifierRules', 'Find-IdentifierHits', 'Read-PrivateTerms', 'ConvertTo-PrivateTermRules', 'Resolve-CommitRange') {
            Get-Command $name -ErrorAction Stop | Out-Null
        }
        $rules = @(Get-IdentifierRules)
        $source = 'docs/sample.md'
        $colon = ':'
        $tempRoot = Join-Path ([IO.Path]::GetTempPath()) "amuse-identifier-tests-$PID"
        New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null
        $repoRoot = Join-Path $tempRoot 'repo'
        New-Item -ItemType Directory -Path $repoRoot -Force | Out-Null

        function Get-RuleNames([string]$text, [string]$from = $source) {
            return @(Find-IdentifierHits $text $from $rules | ForEach-Object { $_.Rule })
        }
    }

    AfterAll {
        if (Test-Path -LiteralPath $tempRoot) {
            Remove-Item -LiteralPath $tempRoot -Recurse -Force
        }
    }

    It 'CleanTextHasNoHit' {
        Get-RuleNames 'Write `<repo-root>/docs/decisions.md`. The page is 8192 by 4096.' | Should -BeNullOrEmpty
    }

    It 'BackslashDrivePathIsAHit' {
        Get-RuleNames ('see D' + $colon + '\work\amuse') | Should -Be @('drive-path')
    }

    It 'ForwardSlashDrivePathIsAHit' {
        Get-RuleNames ('see E' + $colon + '/tools/git') | Should -Be @('drive-path')
    }

    It 'DrivePlaceholderPasses' {
        Get-RuleNames ('C' + $colon + '\<folder>\x') | Should -BeNullOrEmpty
    }

    It 'WindowsHomePathIsAHit' {
        Get-RuleNames ('\Us' + 'ers\someone\AppData') | Should -Contain 'home-path'
    }

    It 'UnixHomePathIsAHit' {
        Get-RuleNames ('/ho' + 'me/someone/.config') | Should -Be @('home-path')
    }

    It 'HomePlaceholderPasses' {
        Get-RuleNames ('/ho' + 'me/<user>/x and /Us' + 'ers/.../x') | Should -BeNullOrEmpty
    }

    It 'AtSignJoinedToHexIsAHit' {
        Get-RuleNames ('the instance Editor@' + 'deadbeef12') | Should -Be @('at-hex')
    }

    It 'PinnedActionOnAUsesLinePasses' {
        $pin = 'a' * 40
        Get-RuleNames ('      - uses: actions/checkout@' + $pin) | Should -BeNullOrEmpty
        Get-RuleNames ('      - uses: actions/checkout@' + $pin + ' # v4') | Should -BeNullOrEmpty
    }

    It 'PinnedHexOutsideAUsesLineIsAHit' {
        Get-RuleNames ('pinned to checkout@' + ('a' * 40)) | Should -Be @('at-hex')
    }

    It 'HostPortIsAHit' {
        Get-RuleNames ('open localhost' + $colon + '6400 now') | Should -Be @('host-port')
        Get-RuleNames ('the server listens on port ' + '6401') | Should -Be @('host-port')
    }

    It 'HitReportsItsLineNumber' {
        $hits = @(Find-IdentifierHits ("one`r`ntwo`r`nsee D" + $colon + '\x') $source $rules)
        $hits.Count | Should -Be 1
        $hits[0].Line | Should -Be 3
        $hits[0].Source | Should -Be $source
    }

    It 'HitNeverCarriesTheMatchedText' {
        $hits = @(Find-IdentifierHits ('see D' + $colon + '\secret-folder') $source $rules)
        $hits.Count | Should -Be 1
        ($hits[0].PSObject.Properties.Name | Sort-Object) | Should -Be @('Line', 'Rule', 'Source')
        ($hits[0] | Out-String) | Should -Not -Match 'secret-folder'
    }

    It 'AllowlistCoversOnlyItsFileAndRule' {
        $drive = 'Program D' + $colon + '\Unity\Editor'
        Get-RuleNames $drive 'scripts/ci/tests/RunTests.Tests.ps1' | Should -BeNullOrEmpty
        Get-RuleNames $drive 'scripts/ci/tests/Other.Tests.ps1' | Should -Be @('drive-path')
        Get-RuleNames ('/ho' + 'me/someone/x') 'scripts/ci/tests/RunTests.Tests.ps1' | Should -Be @('home-path')
    }

    It 'PrivateTermIsAWholeWordInAnyCase' {
        $termRules = @(ConvertTo-PrivateTermRules @('Zorbix'))
        @(Find-IdentifierHits 'the ZORBIX mesh' $source $termRules).Count | Should -Be 1
        @(Find-IdentifierHits 'the zorbixes mesh' $source $termRules).Count | Should -Be 0
    }

    It 'AllowlistNeverCoversAPrivateTerm' {
        $termRules = @(ConvertTo-PrivateTermRules @('Zorbix'))
        @(Find-IdentifierHits 'Zorbix' 'scripts/ci/tests/RunTests.Tests.ps1' $termRules).Count | Should -Be 1
    }

    It 'ReadPrivateTermsSkipsCommentsAndBlankLines' {
        $file = Join-Path $tempRoot 'terms.txt'
        Set-Content -LiteralPath $file -Value @('# names', '', '  Zorbix  ') -Encoding utf8
        @(Read-PrivateTerms $file $repoRoot) | Should -Be @('Zorbix')
    }

    It 'ReadPrivateTermsReturnsNothingWithoutAPath' {
        @(Read-PrivateTerms '' $repoRoot).Count | Should -Be 0
    }

    It 'ReadPrivateTermsRefusesAShortTerm' {
        $file = Join-Path $tempRoot 'short.txt'
        Set-Content -LiteralPath $file -Value @('ab') -Encoding utf8
        { Read-PrivateTerms $file $repoRoot } | Should -Throw '*shorter than 3*'
    }

    It 'ReadPrivateTermsRefusesAMissingFile' {
        { Read-PrivateTerms (Join-Path $tempRoot 'missing.txt') $repoRoot } | Should -Throw '*missing*'
    }

    It 'ReadPrivateTermsRefusesAFileInsideTheRepository' {
        $file = Join-Path $repoRoot 'terms.txt'
        Set-Content -LiteralPath $file -Value @('Zorbix') -Encoding utf8
        { Read-PrivateTerms $file $repoRoot } | Should -Throw '*outside the repository*'
    }

    Context 'Commit range' {
        BeforeEach {
            $saved = @{}
            foreach ($name in 'GITHUB_EVENT_NAME', 'PR_BASE', 'PUSH_BEFORE') {
                $saved[$name] = [Environment]::GetEnvironmentVariable($name)
                [Environment]::SetEnvironmentVariable($name, $null)
            }
        }

        AfterEach {
            foreach ($name in $saved.Keys) {
                [Environment]::SetEnvironmentVariable($name, $saved[$name])
            }
        }

        It 'AnExplicitRangeWins' {
            $env:GITHUB_EVENT_NAME = 'pull_request'
            $env:PR_BASE = 'main'
            Resolve-CommitRange 'base..tip' | Should -Be 'base..tip'
        }

        It 'APullRequestReadsFromItsBaseBranch' {
            $env:GITHUB_EVENT_NAME = 'pull_request'
            $env:PR_BASE = 'main'
            Resolve-CommitRange '' | Should -Be 'refs/remotes/origin/main..HEAD'
        }

        It 'APullRequestWithoutABaseThrows' {
            $env:GITHUB_EVENT_NAME = 'pull_request'
            { Resolve-CommitRange '' } | Should -Throw '*base branch*'
        }

        It 'APushReadsFromItsEarlierCommit' {
            $env:GITHUB_EVENT_NAME = 'push'
            $env:PUSH_BEFORE = 'abc1234'
            Resolve-CommitRange '' | Should -Be 'abc1234..HEAD'
        }

        It 'APushOfANewBranchReadsNoMessage' {
            $env:GITHUB_EVENT_NAME = 'push'
            $env:PUSH_BEFORE = '0' * 40
            Resolve-CommitRange '' | Should -Be ''
        }

        It 'ALocalRunWithoutARangeReadsNoMessage' {
            Resolve-CommitRange '' | Should -Be ''
        }
    }
}
