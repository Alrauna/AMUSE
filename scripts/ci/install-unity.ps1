# Installs the Unity Editor and the Unity CLI for the gate and the canary.
#
# The version comes from lock.json. The download url and the md5 come from
# the vendor release API. The installer must match the locked SHA-256, the
# API md5 and the locked signer subject before it starts. The install is
# silent and goes into RUNNER_TEMP\UnityEditor, or into a folder under the
# system temp folder when RUNNER_TEMP is not set. The installer file is
# deleted after the install.
#
# The Editor then starts through the Unity CLI command unity test. The CLI
# binary must match the locked SHA-256 and the locked signer subject. It
# goes into the cli folder of the Editor install, so it inherits the read
# and execute grant of the low user. license.ps1 still activates the
# license, because the CLI has no headless activation for Unity Personal.
#
# Dot-source this file to get its functions. Run it directly to install.
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'lib/Common.ps1')

# Picks the Windows installer download from one release API response and
# reads its md5 from the integrity value. Pure helper, so the tests can run
# it on fixture objects with no network. The host must be the vendor download
# host, so a moved url can never send the installer bytes.
function Select-UnityDownload($releaseResponse) {
    $results = @($releaseResponse.results)
    if ($results.Count -lt 1) { throw 'The release API returned no release.' }
    $downloads = @($results[0].downloads | Where-Object {
        $_.platform -eq 'WINDOWS' -and $_.type -eq 'EXE' -and $_.architecture -eq 'X86_64'
    })
    if ($downloads.Count -lt 1) { throw 'The release API returned no Windows x64 installer download.' }
    $download = $downloads[0]
    if (-not ([string]$download.url).StartsWith('https://download.unity3d.com/')) {
        throw (Redact "Unexpected installer host: $($download.url)")
    }
    if (([string]$download.integrity) -notmatch '^md5-(.+)$') {
        throw 'The release API gave no md5 integrity value.'
    }
    $bytes = [Convert]::FromBase64String($Matches[1])
    # The API once gave base64 of the 32 hex characters. On 2026-11-13 it gave
    # base64 of the 16 raw digest bytes. Both forms are accepted. Any other
    # length is refused.
    if ($bytes.Length -eq 16) {
        $md5 = ([BitConverter]::ToString($bytes) -replace '-', '').ToLowerInvariant()
    } elseif ($bytes.Length -eq 32) {
        $md5 = [Text.Encoding]::ASCII.GetString($bytes).ToLowerInvariant()
    } else {
        throw 'The release API gave an md5 integrity value of unexpected length.'
    }
    return @{ Url = [string]$download.url; Md5 = $md5 }
}

# Asks the vendor release API for the installer of one version.
function Get-UnityDownload([string]$version) {
    $release = Invoke-WithRetry { Invoke-RestMethod "https://services.api.unity.com/unity/editor/release/v1/releases?version=$version&limit=1" }
    return Select-UnityDownload $release
}

# Checks one downloaded installer before it starts. The order is the locked
# SHA-256, the md5 from the release API, a valid Authenticode signature and
# then the exact signer subject of the lock. A mismatch names the failed
# check and prints the observed SHA-256 and subject. Both are public values,
# so the maintainer can start a lock rotation with them.
function Assert-UnityInstaller([string]$path, $lock, [string]$expectedMd5) {
    if (-not (Test-Path -LiteralPath $path)) { throw 'The installer file is missing.' }
    $expectedSha256 = ([string]$lock.unity.installerSha256).ToLowerInvariant()
    $observedSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant()
    if ($observedSha256 -ne $expectedSha256) {
        throw "Installer SHA-256 does not match the lock. observed sha256 $observedSha256, expected sha256 $expectedSha256"
    }
    $observedMd5 = (Get-FileHash -Algorithm MD5 -LiteralPath $path).Hash.ToLowerInvariant()
    if ($observedMd5 -ne ([string]$expectedMd5).ToLowerInvariant()) {
        throw "Installer md5 does not match the release API. observed md5 $observedMd5, observed sha256 $observedSha256"
    }
    $signature = Get-AuthenticodeSignature -FilePath $path
    $status = 'None'
    $observedSubject = ''
    if ($signature) {
        $status = [string]$signature.Status
        if ($signature.SignerCertificate) { $observedSubject = [string]$signature.SignerCertificate.Subject }
    }
    if ($status -ne 'Valid') {
        throw "Installer signature is not valid. status $status, observed sha256 $observedSha256, signer subject: $observedSubject"
    }
    if ($observedSubject -cne ([string]$lock.unity.signerSubject)) {
        throw "Installer signer subject does not match the lock. observed sha256 $observedSha256, signer subject: $observedSubject"
    }
}

# Runs one installer file silently into the target folder. Split from
# Install-Unity so the tests can watch that a failed check never reaches it.
# A nonzero exit code throws, because a failed install can still leave
# Unity.exe behind.
function Invoke-UnityInstaller([string]$installerPath, [string]$targetDir) {
    $process = Start-Process -FilePath $installerPath -ArgumentList '/S', "/D=$targetDir" -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        throw "The Unity installer exited with code $($process.ExitCode)."
    }
}

# Downloads the installer, checks it, installs it, deletes the installer file
# and checks that the Editor binary exists. Every check throws before the
# installer starts.
function Install-Unity($lock, [string]$targetDir, [string]$workDir) {
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $version = [string]$lock.unity.version
    $download = Get-UnityDownload $version
    $installer = Join-Path $workDir 'UnitySetup64.exe'
    Invoke-WithRetry { Invoke-WebRequest -Uri $download.Url -OutFile $installer }
    Assert-UnityInstaller -Path $installer -Lock $lock -ExpectedMd5 $download.Md5
    Invoke-UnityInstaller -InstallerPath $installer -TargetDir $targetDir
    Remove-Item -LiteralPath $installer -Force
    $unityExe = Join-Path $targetDir 'Editor\Unity.exe'
    if (-not (Test-Path -LiteralPath $unityExe)) { throw 'Unity.exe is missing after install.' }
    Say "install-unity finished for $version."
    Say "- elapsed: $([int]$clock.Elapsed.TotalMinutes) min"
    $drive = Get-PSDrive -Name ($targetDir.Substring(0, 1))
    Say "- free disk: $([int]($drive.Free / 1GB)) GB"
}

# The only host and path that may serve the CLI binary.
$unityCliUrlPrefix = 'https://public-cdn.cloud.unity3d.com/hub/prod/cli/'

# Stops a CLI url outside the vendor CDN path, so a moved url can never send
# the binary.
function Assert-UnityCliUrl([string]$url) {
    if (-not $url.StartsWith($unityCliUrlPrefix, [StringComparison]::Ordinal)) {
        throw (Redact "Unexpected Unity CLI host: $url")
    }
}

# Checks one downloaded CLI binary before it is placed. The order is the
# locked SHA-256, a valid Authenticode signature and then the exact signer
# subject of the lock. A mismatch names the failed check and prints the
# observed SHA-256 and subject, as Assert-UnityInstaller does.
function Assert-UnityCliBinary([string]$path, $lock) {
    if (-not (Test-Path -LiteralPath $path)) { throw 'The Unity CLI file is missing.' }
    $expectedSha256 = ([string]$lock.cli.sha256).ToLowerInvariant()
    $observedSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant()
    if ($observedSha256 -ne $expectedSha256) {
        throw "Unity CLI SHA-256 does not match the lock. observed sha256 $observedSha256, expected sha256 $expectedSha256"
    }
    $signature = Get-AuthenticodeSignature -FilePath $path
    $status = 'None'
    $observedSubject = ''
    if ($signature) {
        $status = [string]$signature.Status
        if ($signature.SignerCertificate) { $observedSubject = [string]$signature.SignerCertificate.Subject }
    }
    if ($status -ne 'Valid') {
        throw "Unity CLI signature is not valid. status $status, observed sha256 $observedSha256, signer subject: $observedSubject"
    }
    if ($observedSubject -cne ([string]$lock.cli.signerSubject)) {
        throw "Unity CLI signer subject does not match the lock. observed sha256 $observedSha256, signer subject: $observedSubject"
    }
}

# Downloads the locked CLI version, checks it, and moves it to
# <targetDir>\cli\unity.exe. Every check throws before the move.
function Install-UnityCli($lock, [string]$targetDir, [string]$workDir) {
    $version = [string]$lock.cli.version
    $url = "$unityCliUrlPrefix$version/unity-windows-x64.exe"
    Assert-UnityCliUrl $url
    $download = Join-Path $workDir 'unity-windows-x64.exe'
    Invoke-WithRetry { Invoke-WebRequest -Uri $url -OutFile $download }
    try {
        Assert-UnityCliBinary -Path $download -Lock $lock
        $cliDir = Join-Path $targetDir 'cli'
        New-Item -ItemType Directory -Path $cliDir -Force | Out-Null
        Move-Item -LiteralPath $download -Destination (Join-Path $cliDir 'unity.exe') -Force
    }
    finally {
        Remove-Item -LiteralPath $download -Force -ErrorAction SilentlyContinue
    }
    Say "install-unity placed the Unity CLI $version."
}

if ($MyInvocation.InvocationName -ne '.') {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'
    $lockPath = Join-Path $PSScriptRoot 'lock.json'
    $lock = Get-Content -Path $lockPath -Raw | ConvertFrom-Json
    $work = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
    $targetDir = Join-Path $work 'UnityEditor'
    Install-Unity -Lock $lock -TargetDir $targetDir -WorkDir $work
    Install-UnityCli -Lock $lock -TargetDir $targetDir -WorkDir $work
}
