# Tests for scripts/ci/install-unity.ps1. Run them with Pester 5.7.1:
# pwsh -NoProfile -Command "Import-Module Pester -RequiredVersion 5.7.1; Invoke-Pester scripts/ci/tests/InstallUnity.Tests.ps1 -Output Detailed"
Set-StrictMode -Version Latest

Describe 'Unity install' {
    BeforeAll {
        Set-StrictMode -Version Latest
        . (Join-Path $PSScriptRoot '../install-unity.ps1')
        # The tests below must fail when a function is missing. They must not
        # pass because a throw test silently swallowed the error.
        foreach ($name in 'Select-UnityDownload', 'Get-UnityDownload', 'Assert-UnityInstaller',
            'Invoke-UnityInstaller', 'Install-Unity', 'Assert-UnityCliUrl', 'Assert-UnityCliBinary',
            'Install-UnityCli') {
            Get-Command $name -ErrorAction Stop | Out-Null
        }

        $tempDir = Join-Path ([IO.Path]::GetTempPath()) "amuse-install-unity-tests-$PID"
        New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

        # A real small file with real computed hashes stands in for the installer.
        $installerPath = Join-Path $tempDir 'UnitySetup64.exe'
        Set-Content -LiteralPath $installerPath -Value 'installer bytes for the gate tests'
        $fileSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $installerPath).Hash.ToLowerInvariant()
        $fileMd5 = (Get-FileHash -Algorithm MD5 -LiteralPath $installerPath).Hash.ToLowerInvariant()

        # A second real file stands in for the CLI binary. The install tests
        # overwrite the installer file, so the CLI checks need their own file.
        $cliBinaryPath = Join-Path $tempDir 'cli-fixture.exe'
        Set-Content -LiteralPath $cliBinaryPath -Value 'cli bytes for the gate tests'
        $cliSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $cliBinaryPath).Hash.ToLowerInvariant()

        $lockFixture = @{
            unity = @{
                version = '2022.3.22f1'
                installerSha256 = $fileSha256
                signerSubject = 'CN=Unity Technologies SF, O=Unity Technologies SF'
            }
            cli = @{
                version = '1.3.0'
                sha256 = $cliSha256
                signerSubject = 'CN=Unity Technologies SF, O=Unity Technologies SF'
            }
        }

        # The integrity value of the release API is md5 followed by base64.
        $fixtureMd5 = '0123456789abcdef0123456789abcdef'
        $fixtureMd5Base64 = [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes($fixtureMd5))
        $fixtureIntegrity = "md5-$fixtureMd5Base64"

        function New-ReleaseResponse([string]$url, [string]$integrity) {
            return @{
                results = @(@{
                    downloads = @(@{ platform = 'WINDOWS'; type = 'EXE'; architecture = 'X86_64'; url = $url; integrity = $integrity })
                })
            }
        }

        function New-Signature([string]$status, [string]$subject) {
            return [pscustomobject]@{
                Status = $status
                SignerCertificate = [pscustomobject]@{ Subject = $subject }
            }
        }

        # Default signature mock: valid and with the exact fixture subject.
        # Single tests override it with their own mock when they need another
        # status or another subject.
        Mock Get-AuthenticodeSignature {
            New-Signature 'Valid' 'CN=Unity Technologies SF, O=Unity Technologies SF'
        }
    }

    AfterAll {
        if (Get-Variable -Name tempDir -ErrorAction SilentlyContinue) {
            Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'WrongSha256Throws' {
        $badLock = @{ unity = @{
            installerSha256 = ('f' * 64)
            signerSubject = $lockFixture.unity.signerSubject
        } }
        { Assert-UnityInstaller -Path $installerPath -Lock $badLock -ExpectedMd5 $fileMd5 } |
            Should -Throw '*SHA-256*'
    }

    It 'WrongMd5Throws' {
        { Assert-UnityInstaller -Path $installerPath -Lock $lockFixture -ExpectedMd5 'deadbeef' } |
            Should -Throw '*md5*'
    }

    It 'SubstringOfSubjectIsNotEnough' {
        # The observed subject starts with the locked subject. Only exact
        # equality is enough, so this must throw.
        $shortLock = @{ unity = @{
            installerSha256 = $fileSha256
            signerSubject = 'CN=Unity Technologies SF'
        } }
        Mock Get-AuthenticodeSignature {
            New-Signature 'Valid' 'CN=Unity Technologies SF, O=Unity Technologies SF'
        }
        { Assert-UnityInstaller -Path $installerPath -Lock $shortLock -ExpectedMd5 $fileMd5 } |
            Should -Throw '*signer subject*'
    }

    It 'InvalidSignatureThrows' {
        Mock Get-AuthenticodeSignature {
            New-Signature 'HashMismatch' 'CN=Unity Technologies SF, O=Unity Technologies SF'
        }
        { Assert-UnityInstaller -Path $installerPath -Lock $lockFixture -ExpectedMd5 $fileMd5 } |
            Should -Throw '*not valid*'
    }

    It 'ForeignHostUrlThrows' {
        { Select-UnityDownload (New-ReleaseResponse 'https://malicious.example.net/UnitySetup64.exe' $fixtureIntegrity) } |
            Should -Throw '*host*'
    }

    It 'SelectsWindowsExeDownloadAndParsesMd5' {
        $download = Select-UnityDownload (New-ReleaseResponse 'https://download.unity3d.com/UnitySetup64.exe' $fixtureIntegrity)
        $download.Url | Should -Be 'https://download.unity3d.com/UnitySetup64.exe'
        $download.Md5 | Should -Be $fixtureMd5
    }

    It 'PicksTheX64InstallerWhenArm64IsListedFirst' {
        # On 2026-12-05 the release API listed the ARM64 installer of
        # 6000.0.67f1 before the x64 installer. A pick of the first Windows
        # EXE would download the ARM64 installer.
        $response = @{
            results = @(@{
                downloads = @(
                    @{ platform = 'WINDOWS'; type = 'EXE'; architecture = 'ARM64'
                        url = 'https://download.unity3d.com/arm64/UnitySetupArm64.exe'; integrity = $fixtureIntegrity },
                    @{ platform = 'WINDOWS'; type = 'EXE'; architecture = 'X86_64'
                        url = 'https://download.unity3d.com/UnitySetup64.exe'; integrity = $fixtureIntegrity }
                )
            })
        }
        (Select-UnityDownload $response).Url | Should -Be 'https://download.unity3d.com/UnitySetup64.exe'
    }

    It 'NoX64InstallerThrows' {
        $response = @{
            results = @(@{
                downloads = @(@{ platform = 'WINDOWS'; type = 'EXE'; architecture = 'ARM64'
                    url = 'https://download.unity3d.com/arm64/UnitySetupArm64.exe'; integrity = $fixtureIntegrity })
            })
        }
        { Select-UnityDownload $response } | Should -Throw '*Windows x64 installer*'
    }

    It 'ParsesTheRawDigestForm' {
        $raw = [byte[]](0x4b, 0x5b, 0xce, 0xa6, 0x3f, 0x3d, 0xe8, 0x37, 0x7e, 0x69, 0xd1, 0x27, 0xd3, 0xce, 0x4c, 0x1d)
        $integrity = 'md5-' + [Convert]::ToBase64String($raw)
        $download = Select-UnityDownload (New-ReleaseResponse 'https://download.unity3d.com/UnitySetup64.exe' $integrity)
        $download.Md5 | Should -Be '4b5bcea63f3de8377e69d127d3ce4c1d'
    }

    It 'UnexpectedDigestLengthThrows' {
        $integrity = 'md5-' + [Convert]::ToBase64String([byte[]](1, 2, 3))
        { Select-UnityDownload (New-ReleaseResponse 'https://download.unity3d.com/UnitySetup64.exe' $integrity) } |
            Should -Throw '*unexpected length*'
    }

    It 'FailedCheckNeverStartsTheInstaller' {
        Mock Get-UnityDownload {
            return @{ Url = 'https://download.unity3d.com/UnitySetup64.exe'; Md5 = $fileMd5 }
        }
        Mock Invoke-WebRequest {
            param($Uri, $OutFile)
            Set-Content -LiteralPath $OutFile -Value 'downloaded installer bytes'
        }
        Mock Assert-UnityInstaller { throw 'Installer SHA-256 does not match the lock.' }
        Mock Invoke-UnityInstaller { }
        { Install-Unity -Lock $lockFixture -TargetDir $tempDir -WorkDir $tempDir } |
            Should -Throw '*SHA-256*'
        Should -Invoke Invoke-UnityInstaller -Exactly -Times 0 -Scope It
    }

    It 'InstallsSilentlyDeletesTheInstallerAndChecksUnityExe' {
        Mock Get-UnityDownload {
            return @{ Url = 'https://download.unity3d.com/UnitySetup64.exe'; Md5 = $fileMd5 }
        }
        Mock Invoke-WebRequest {
            param($Uri, $OutFile)
            Set-Content -LiteralPath $OutFile -Value 'downloaded installer bytes'
        }
        Mock Assert-UnityInstaller { }
        # The real Invoke-UnityInstaller runs, so the process arguments reach
        # the Start-Process seam. The mock creates the Editor binary that
        # Install-Unity checks afterwards.
        Mock Start-Process {
            param($FilePath, $ArgumentList, $Wait, $PassThru)
            $target = [string](@($ArgumentList | Where-Object { $_ -like '/D=*' })[0]).Substring(3)
            New-Item -ItemType Directory -Force -Path (Join-Path $target 'Editor') | Out-Null
            Set-Content -LiteralPath (Join-Path $target 'Editor\Unity.exe') -Value 'unity exe'
            return [pscustomobject]@{ ExitCode = 0 }
        }
        $targetDir = Join-Path $tempDir 'target'
        Install-Unity -Lock $lockFixture -TargetDir $targetDir -WorkDir $tempDir
        Test-Path -LiteralPath (Join-Path $targetDir 'Editor\Unity.exe') | Should -BeTrue
        Test-Path -LiteralPath $installerPath | Should -BeFalse
        # The silent switch is part of the contract. A dropped /S fails here.
        Should -Invoke Start-Process -Exactly -Times 1 -Scope It -ParameterFilter {
            @($ArgumentList).Count -eq 2 -and @($ArgumentList)[0] -ceq '/S' -and @($ArgumentList)[1] -like '/D=*'
        }
    }

    It 'NonzeroInstallerExitCodeThrows' {
        Mock Get-UnityDownload {
            return @{ Url = 'https://download.unity3d.com/UnitySetup64.exe'; Md5 = $fileMd5 }
        }
        Mock Invoke-WebRequest {
            param($Uri, $OutFile)
            Set-Content -LiteralPath $OutFile -Value 'downloaded installer bytes'
        }
        Mock Assert-UnityInstaller { }
        # The installer exits with 1 after it wrote Unity.exe. The existence
        # check alone would pass, so only the exit code shows the failure.
        Mock Start-Process {
            param($FilePath, $ArgumentList, $Wait, $PassThru)
            $target = [string](@($ArgumentList | Where-Object { $_ -like '/D=*' })[0]).Substring(3)
            New-Item -ItemType Directory -Force -Path (Join-Path $target 'Editor') | Out-Null
            Set-Content -LiteralPath (Join-Path $target 'Editor\Unity.exe') -Value 'unity exe'
            return [pscustomobject]@{ ExitCode = 1 }
        }
        $targetDir = Join-Path $tempDir 'target-fail'
        { Install-Unity -Lock $lockFixture -TargetDir $targetDir -WorkDir $tempDir } |
            Should -Throw '*exited with code 1*'
    }

    It 'CliWrongSha256Throws' {
        $badLock = @{ cli = @{
            version = '1.3.0'
            sha256 = ('f' * 64)
            signerSubject = $lockFixture.cli.signerSubject
        } }
        { Assert-UnityCliBinary -Path $cliBinaryPath -Lock $badLock } |
            Should -Throw '*SHA-256*'
    }

    It 'CliInvalidSignatureThrows' {
        Mock Get-AuthenticodeSignature {
            New-Signature 'HashMismatch' 'CN=Unity Technologies SF, O=Unity Technologies SF'
        }
        { Assert-UnityCliBinary -Path $cliBinaryPath -Lock $lockFixture } |
            Should -Throw '*not valid*'
    }

    It 'CliSubstringOfSubjectIsNotEnough' {
        $shortLock = @{ cli = @{
            version = '1.3.0'
            sha256 = $cliSha256
            signerSubject = 'CN=Unity Technologies SF'
        } }
        { Assert-UnityCliBinary -Path $cliBinaryPath -Lock $shortLock } |
            Should -Throw '*signer subject*'
    }

    It 'CliValidBinaryPasses' {
        { Assert-UnityCliBinary -Path $cliBinaryPath -Lock $lockFixture } | Should -Not -Throw
    }

    It 'CliForeignHostUrlThrows' {
        { Assert-UnityCliUrl 'https://malicious.example.net/hub/prod/cli/1.3.0/unity-windows-x64.exe' } |
            Should -Throw '*host*'
    }

    It 'CliInstallDownloadsTheLockedVersionAndPlacesItInTheEditorFolder' {
        Mock Invoke-WebRequest {
            param($Uri, $OutFile)
            Set-Content -LiteralPath $OutFile -Value 'downloaded cli bytes'
        }
        Mock Assert-UnityCliBinary { }
        $targetDir = Join-Path $tempDir 'cli-target'
        Install-UnityCli -Lock $lockFixture -TargetDir $targetDir -WorkDir $tempDir
        Test-Path -LiteralPath (Join-Path $targetDir 'cli\unity.exe') | Should -BeTrue
        Should -Invoke Invoke-WebRequest -Exactly -Times 1 -Scope It -ParameterFilter {
            [string]$Uri -ceq 'https://public-cdn.cloud.unity3d.com/hub/prod/cli/1.3.0/unity-windows-x64.exe'
        }
    }

    It 'CliFailedCheckNeverPlacesTheBinary' {
        Mock Invoke-WebRequest {
            param($Uri, $OutFile)
            Set-Content -LiteralPath $OutFile -Value 'downloaded cli bytes'
        }
        Mock Assert-UnityCliBinary { throw 'Unity CLI SHA-256 does not match the lock.' }
        $targetDir = Join-Path $tempDir 'cli-target-fail'
        { Install-UnityCli -Lock $lockFixture -TargetDir $targetDir -WorkDir $tempDir } |
            Should -Throw '*SHA-256*'
        Test-Path -LiteralPath (Join-Path $targetDir 'cli\unity.exe') | Should -BeFalse
    }
}
