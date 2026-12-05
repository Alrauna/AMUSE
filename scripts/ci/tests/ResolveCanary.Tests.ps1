# Tests for scripts/ci/resolve-canary.ps1. Run them with Pester 5.7.1:
# pwsh -NoProfile -Command "Import-Module Pester -RequiredVersion 5.7.1; Invoke-Pester scripts/ci/tests/ResolveCanary.Tests.ps1 -Output Detailed"
# The tests use fixtures only. No test touches the network.
Set-StrictMode -Version Latest

Describe 'Canary resolver' {
    BeforeAll {
        Set-StrictMode -Version Latest
        . (Join-Path $PSScriptRoot '../resolve-canary.ps1')
        # The tests below must fail when a function is missing. They must not
        # pass because a throw test silently swallowed the error.
        foreach ($name in 'Get-StableVersions', 'Compare-StableVersion', 'Select-CanaryVersion',
            'Get-ReleaseDate', 'Assert-PlanDependencies', 'Update-LockedVersions',
            'Update-LockedManifest', 'Get-CanaryRow') {
            Get-Command $name -ErrorAction Stop | Out-Null
        }

        $tempDir = Join-Path ([IO.Path]::GetTempPath()) "amuse-resolve-canary-tests-$PID"
        New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
        $now = [datetimeoffset]'2026-11-07T12:00:00+00:00'

        # Two listings that hold the same three versions in a different key
        # order. A choice that depends on the listing order would pick a
        # different version here.
        $listingHighestFirst = (@'
{
  "versions": {
    "3.0.0": { "url": "https://vendor.example/3.0.0.zip" },
    "1.0.0": { "url": "https://vendor.example/1.0.0.zip" },
    "2.0.0": { "url": "https://vendor.example/2.0.0.zip" }
  }
}
'@ | ConvertFrom-Json)
        $listingLowestFirst = (@'
{
  "versions": {
    "1.0.0": { "url": "https://vendor.example/1.0.0.zip" },
    "2.0.0": { "url": "https://vendor.example/2.0.0.zip" },
    "3.0.0": { "url": "https://vendor.example/3.0.0.zip" }
  }
}
'@ | ConvertFrom-Json)
        $listingPackages = (@'
{
  "packages": {
    "com.example.alpha": {
      "versions": {
        "1.0.0": { "url": "https://vendor.example/1.0.0.zip" },
        "2.0.0": { "url": "https://vendor.example/2.0.0.zip" },
        "3.0.0": { "url": "https://vendor.example/3.0.0.zip" }
      }
    }
  }
}
'@ | ConvertFrom-Json)

        # A manifest with the real shape of a checkout: a dependencies
        # section, a locked block, one entry with a dependencies field, and
        # a locked entry that stays outside every rewrite.
        $manifestFixture = @'
{
  "dependencies": {
    "com.example.alpha": {
      "version": "1.2.0"
    }
  },
  "locked": {
    "com.example.alpha": {
      "version": "1.2.0",
      "dependencies": {}
    },
    "com.example.beta": {
      "version": "2.0.0",
      "dependencies": {
        "com.example.alpha": ">=1.2.0 <2.0.0-a"
      }
    }
  }
}
'@
        # The same text with only the version of com.example.alpha changed.
        $manifestExpected = @'
{
  "dependencies": {
    "com.example.alpha": {
      "version": "1.2.0"
    }
  },
  "locked": {
    "com.example.alpha": {
      "version": "9.9.9",
      "dependencies": {}
    },
    "com.example.beta": {
      "version": "2.0.0",
      "dependencies": {
        "com.example.alpha": ">=1.2.0 <2.0.0-a"
      }
    }
  }
}
'@
    }

    AfterAll {
        if (Get-Variable -Name tempDir -ErrorAction SilentlyContinue) {
            Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'PicksHighestStableVersion' {
        $result = Select-CanaryVersion @('1.2.3', '2.0.0', '1.9.9') $now
        $result.Version | Should -Be '2.0.0'
        @($result.Skipped).Count | Should -Be 0
        $result.DateSource | Should -Be 'none'
    }

    It 'TenDotZeroDotTwentyNineBeatsTwoDotFourDotOne' {
        $result = Select-CanaryVersion @('2.4.1', '10.0.29') $now
        $result.Version | Should -Be '10.0.29'
    }

    It 'OneDot1442BeatsOneDot999' {
        $result = Select-CanaryVersion @('1.999.0', '1.1442.0') $now
        $result.Version | Should -Be '1.1442.0'
    }

    It 'PrereleaseIsIgnored' {
        $result = Select-CanaryVersion @('10.0.29', '10.0.30-beta') $now
        $result.Version | Should -Be '10.0.29'
    }

    It 'VersionYoungerThan48HoursIsSkippedAndNamed' {
        # Review focus 6: a release that is younger than the cooldown is
        # skipped and named, and the next lower stable version wins. A
        # release of exactly 48 hours is not younger, so it stays.
        $dates = @{
            '10.0.29' = $now.AddHours(-1)
            '10.0.28' = $now.AddHours(-47)
            '10.0.27' = $now.AddHours(-48)
        }
        $result = Select-CanaryVersion @('10.0.29', '10.0.28', '10.0.27') $now 48 $dates
        $result.Version | Should -Be '10.0.27'
        @($result.Skipped) | Should -Be @('10.0.29', '10.0.28')
        $result.DateSource | Should -Be 'known'
    }

    It 'VersionWithoutReleaseDateIsKeptAndFlagged' {
        # A missing key means an unknown date. The cooldown cannot apply,
        # so the version is kept and the summary must say so.
        $dates = @{ '1.0.0' = $now.AddDays(-30) }
        $result = Select-CanaryVersion @('2.0.0', '1.0.0') $now 48 $dates
        $result.Version | Should -Be '2.0.0'
        @($result.Skipped).Count | Should -Be 0
        $result.DateSource | Should -Be 'none'
    }

    It 'ListingKeyOrderDoesNotChangeTheChoice' {
        $first = Select-CanaryVersion @($listingHighestFirst.versions.PSObject.Properties.Name) $now
        $second = Select-CanaryVersion @($listingLowestFirst.versions.PSObject.Properties.Name) $now
        $first.Version | Should -Be '3.0.0'
        $second.Version | Should -Be '3.0.0'
    }

    It 'HoldsAPrereleaseLock' {
        # On 2026-12-05 the VRChat SDK for Unity 6 existed only as a beta.
        # A float to the newest stable version would install 3.10.6, which
        # needs Unity 2022. So the canary holds a prerelease lock.
        $listing = (@'
{
  "packages": {
    "com.example.sdk": {
      "versions": {
        "3.10.6": { "url": "https://vendor.example/3.10.6.zip" },
        "3.11.0-beta.2": { "url": "https://vendor.example/3.11.0-beta.2.zip" }
      }
    }
  }
}
'@ | ConvertFrom-Json)
        $row = Get-CanaryRow $listing 'com.example.sdk' '3.11.0-beta.2' @('3.10.6') $now 48
        $row.New | Should -Be '3.11.0-beta.2'
        $row.Old | Should -Be '3.11.0-beta.2'
        $row.Url | Should -Be 'https://vendor.example/3.11.0-beta.2.zip'
        $row.DateSource | Should -Be 'held'
        @($row.SkippedYounger).Count | Should -Be 0
    }

    It 'StableLockStillFloats' {
        $row = Get-CanaryRow $listingPackages 'com.example.alpha' '1.0.0' @('1.0.0', '2.0.0', '3.0.0') $now 48
        $row.New | Should -Be '3.0.0'
        $row.Url | Should -Be 'https://vendor.example/3.0.0.zip'
        $row.DateSource | Should -Be 'none'
    }

    It 'MissingLockedPrereleaseThrows' {
        { Get-CanaryRow $listingPackages 'com.example.alpha' '3.1.0-beta.1' @('1.0.0', '2.0.0', '3.0.0') $now 48 } |
            Should -Throw '*locked prerelease 3.1.0-beta.1 of com.example.alpha is not in its listing*'
    }

    It 'NewTransitiveDependencyOutsideThePlanFailsClosed' {
        $planNames = @('com.example.alpha', 'com.example.beta')
        $unknownDependency = (@'
{ "vpmDependencies": { "com.unknown.thing": ">=1.0.0" } }
'@ | ConvertFrom-Json)
        $knownDependency = (@'
{ "vpmDependencies": { "com.example.beta": ">=1.0.0" } }
'@ | ConvertFrom-Json)
        $noDependencies = '{}' | ConvertFrom-Json

        { Assert-PlanDependencies @(@{ Name = 'com.example.alpha'; ListingEntry = $unknownDependency }) $planNames } |
            Should -Throw '*com.example.alpha*com.unknown.thing*'

        # A dependency inside the plan and a missing dependencies field are
        # both fine.
        Assert-PlanDependencies @(
            @{ Name = 'com.example.alpha'; ListingEntry = $knownDependency }
            @{ Name = 'com.example.beta'; ListingEntry = $noDependencies }
        ) $planNames
    }

    It 'LockedBlockRewriteMatchesInstalledVersions' {
        $path = Join-Path $tempDir 'vpm-manifest.json'
        Set-Content -LiteralPath $path -Value $manifestFixture -NoNewline -Encoding utf8

        Update-LockedManifest -Path $path -Versions @{ 'com.example.alpha' = '9.9.9' }

        # The exact match pins every byte: the dependencies section, the key
        # order, and the untouched locked entry of com.example.beta.
        $after = Get-Content -LiteralPath $path -Raw
        $after | Should -BeExactly $manifestExpected

        # A name outside the locked block stops the rewrite. The file keeps
        # its content.
        { Update-LockedManifest -Path $path -Versions @{ 'com.example.missing' = '1.0.0' } } |
            Should -Throw '*not in the locked block*'
        Get-Content -LiteralPath $path -Raw | Should -BeExactly $manifestExpected
    }

    It 'VersionEntryThrowSplitsDoubleColonsInTheName' {
        # The thrown message can hold vendor text, so it passes through
        # Redact. A name that holds a double colon can then never act as a
        # workflow command, and the dotted name stays readable.
        $emptyListing = (@'
{
  "packages": {}
}
'@ | ConvertFrom-Json)
        { Get-ListingEntryOrThrow $emptyListing 'com::evil.pkg' '1.0.0' } |
            Should -Throw '*com: :evil.pkg*'
    }

    It 'ListingDownloadRetriesATransientFault' {
        # A transient 503 from a listing host must not turn the canary red.
        # The first call fails with 503. The second call answers.
        Mock Start-Sleep { }
        Mock Say { }
        $state = @{ Calls = 0 }
        Mock Invoke-WebRequest {
            $state.Calls++
            if ($state.Calls -eq 1) {
                $response = [System.Net.Http.HttpResponseMessage]::new([System.Net.HttpStatusCode]503)
                throw [Microsoft.PowerShell.Commands.HttpResponseException]::new('unavailable', $response)
            }
            return [pscustomobject]@{ Content = '{"packages":{}}' }
        }
        $listing = Get-Json 'https://vendor.example/index.json'
        $state.Calls | Should -Be 2
        $listing.PSObject.Properties['packages'] | Should -Not -BeNullOrEmpty
    }

    It 'FailedDateLookupPrintsAWarningAndNamesThePackage' {
        # The GitHub date lookup can fail on a rate limit, on a missing
        # release, or on the network. The route stays none and the version
        # stays, but the run must say why the cooldown did not apply.
        Mock Invoke-RestMethod { throw 'The request failed.' }
        $captured = New-Object System.Collections.Generic.List[string]
        Mock Say { param([string]$text) $captured.Add($text) }
        $entry = (@'
{ "url": "https://github.com/example-owner/example-repo/releases/download/1.0.0/com.example.alpha.zip" }
'@ | ConvertFrom-Json)
        $route = Get-ReleaseDate $entry 'com.example.alpha'
        $route.Source | Should -Be 'none'
        $route.Date | Should -BeNullOrEmpty
        $captured.Count | Should -Be 1
        $captured[0] | Should -BeLike '*com.example.alpha*'
        $captured[0] | Should -BeLike '*cooldown*'
    }
}
