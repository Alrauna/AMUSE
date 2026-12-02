# Tests for scripts/verify.ps1, the local gate. Run them with Pester 5.7.1:
# pwsh -NoProfile -Command "Import-Module Pester -RequiredVersion 5.7.1; Invoke-Pester scripts/ci/tests/Verify.Tests.ps1 -Output Detailed"
Set-StrictMode -Version Latest

Describe 'Local gate Unity lookup' {
    BeforeAll {
        Set-StrictMode -Version Latest
        . (Join-Path $PSScriptRoot '../../verify.ps1')
        # The tests below must fail when the function is missing. They must
        # not pass because a throw test silently swallowed the error.
        Get-Command Find-LocalUnity -ErrorAction Stop | Out-Null

        $tempDir = Join-Path ([IO.Path]::GetTempPath()) "amuse-verify-tests-$PID"
        New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

        # Builds one fake Editor install under a search root and returns the
        # path of the empty Unity.exe stand-in.
        function New-FakeEditor([string]$searchRoot, [string]$version) {
            $folder = Join-Path (Join-Path $searchRoot $version) 'Editor'
            New-Item -ItemType Directory -Path $folder -Force | Out-Null
            $exe = Join-Path $folder 'Unity.exe'
            Set-Content -LiteralPath $exe -Value ''
            return $exe
        }
    }

    AfterAll {
        if (Get-Variable -Name tempDir -ErrorAction SilentlyContinue) {
            Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'FindLocalUnityPrefersTheExplicitPath' {
        $searchRoot = Join-Path $tempDir 'hub-root'
        $hubExe = New-FakeEditor $searchRoot '2022.3.22f1'
        $explicit = Join-Path $tempDir 'explicit/Unity.exe'
        New-Item -ItemType Directory -Path (Split-Path $explicit -Parent) -Force | Out-Null
        Set-Content -LiteralPath $explicit -Value ''

        $found = Find-LocalUnity '2022.3.22f1' $explicit @($searchRoot)
        $found | Should -Be $explicit
        $found | Should -Not -Be $hubExe
    }

    It 'FindLocalUnityFindsTheVersionFolderUnderASearchRoot' {
        $searchRoot = Join-Path $tempDir 'other-hub-root'
        $expected = New-FakeEditor $searchRoot '2022.3.22f1'

        $found = Find-LocalUnity '2022.3.22f1' '' @($searchRoot)
        $found | Should -Be $expected
    }

    It 'FindLocalUnityThrowsAndNamesTheVersionWhenNothingIsFound' {
        $thrown = $null
        try {
            Find-LocalUnity '2099.1.1f1' '' @() | Out-Null
        }
        catch {
            $thrown = $_
        }
        $thrown | Should -Not -BeNullOrEmpty
        $thrown.Exception.Message | Should -Match '2099\.1\.1f1'
        $thrown.Exception.Message | Should -Match 'UnityPath'
    }

    It 'FindLocalUnityIgnoresAMissingExplicitPathAndFallsBack' {
        $searchRoot = Join-Path $tempDir 'fallback-hub-root'
        $expected = New-FakeEditor $searchRoot '2022.3.22f1'
        $missing = Join-Path $tempDir 'missing-editor/Unity.exe'

        $found = Find-LocalUnity '2022.3.22f1' $missing @($searchRoot)
        $found | Should -Be $expected
    }
}

Describe 'Local gate time limits' {
    BeforeAll {
        # The local gate calls run-tests.ps1 from a temporary clone. The
        # product assembly held 4828 tests on 2026-11-30, and a local batch
        # run with the CI arguments took 130 to 150 minutes of test time. The
        # default of run-tests.ps1 is 55 minutes. A silent return to that
        # default must turn these tests red. The tests cut the step lines out
        # of the script text, like the tests of the workflow limits.
        $gateText = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../verify.ps1') -Raw
        $canaryText = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../../.github/workflows/canary.yml') -Raw

        # Returns the one gate step line of the local gate that calls
        # run-tests.ps1 for the assembly pattern. Zero or two lines are a
        # defect.
        function Get-GateStepLine([string]$assemblyPattern) {
            $lines = @(
                $gateText -split "`n" |
                    Where-Object { $_ -match ('run-tests\.ps1.*' + $assemblyPattern) }
            )
            if ($lines.Count -ne 1) {
                throw "Expected one run-tests.ps1 gate step line for '$assemblyPattern', found $($lines.Count)."
            }
            return $lines[0]
        }
    }

    It 'TheLocalProductRunGetsTwoHundredAndTenMinutes' {
        Get-GateStepLine 'Alrauna\.Amuse\.Tests\.Editor' | Should -Match "'-TimeoutMinutes', '210'"
    }

    It 'TheLocalProductRunGetsTheSameMinutesAsTheCanaryProductStep' {
        $local = [int][regex]::Match((Get-GateStepLine 'Alrauna\.Amuse\.Tests\.Editor'), "-TimeoutMinutes', '(\d+)'").Groups[1].Value
        $canary = [int][regex]::Match($canaryText, '(?m)^.*Alrauna\.Amuse\.Tests\.Editor.*-TimeoutMinutes (\d+)').Groups[1].Value
        $local | Should -Be $canary
    }

    It 'TheLocalResearchRunKeepsTheDefaultOfTheRunner' {
        Get-GateStepLine 'Alrauna\.Amuse\.Research\.Tests\.Editor' | Should -Not -Match '-TimeoutMinutes'
    }
}
