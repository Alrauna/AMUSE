# Runs one EditMode test assembly in the Unity Editor. The gate, the canary
# and the local check all use this script.
#
# The Editor starts through the Unity CLI command unity test. The CLI adds
# -batchmode, -runTests, -testPlatform and -testResults, and it forwards the
# Editor arguments after the -- separator. The Editor always gets
# -force-d3d11 and never -nographics, because the tests need a Direct3D 11
# device. The CLI gets no --timeout. This script keeps its own deadline,
# tree stop and hang report. The four opt-in fixture variables of the repo
# stay unset, so this script removes them from the environment before the
# Editor starts and restores them after the run. -OptIn names one or more of
# the four gates. The named gates go to the Editor child process with the
# value 1. Every other name is an error.
#
# The verdict comes from Complete-TestRun in lib/Common.ps1 and from nothing
# else. The raw Editor log is read for its counts and for the refresh and
# reload facts of each test window, and it is then deleted. The result file
# gives the longest tests of the run. The script never prints the raw log.
# One case prints safe lines from the log. A run that does not end in
# -TimeoutMinutes minutes prints the hang report of
# Complete-TimedOutRun. Then it fails with a named error before the
# whole-log read. The Editor gets -automated, so the Unity Test Framework
# writes one line per test start and per test end into the log. The hang
# report reads those lines.
#
# With -AsLowUser the Editor runs as the low user through Start-AsLowUser,
# and the log and the result file go into the output folder of the low user.
# The default project is then the private project copy of the low user.
# Without -AsLowUser the Editor runs in this session, and the log and the
# result file go into a temp folder under the system temp folder. The script
# deletes that folder at the end. The default project is then the checkout
# root. -ProjectPath overrides both defaults, so the local check can name
# its own clone. -UnityPath points at another Editor install. -CliPath
# points at another Unity CLI executable.
#
# Dot-source this file to get its functions. Run it directly to run tests.
param(
    [string]$Assembly = '',
    [string]$ProjectPath = '',
    [switch]$AsLowUser,
    [string]$UnityPath = '',
    [string]$CliPath = '',
    [string[]]$OptIn = @(),
    [int]$TimeoutMinutes = 55
)

Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'lib/Common.ps1')
. (Join-Path $PSScriptRoot 'lib/Isolation.ps1')

# The opt-in fixtures of the repo. An unset variable gives a named skip, so
# the gate keeps them unset. Without the strip, a gate exported on a dev
# machine leaks into an ungated CI-style run. -OptIn may name only these
# four gates.
$optInGateVariables = @('AMUSE_DAO_INTEGRATION', 'AMUSE_REAL_THRY_LOCK', 'AMUSE_PRODUCTION_ORDER_DISPATCH', 'AMUSE_REAL_LAC_PASS')

# Saves the caller values of the four opt-in gates, removes all four, and
# sets each named gate to 1 for the Editor child process. Returns the saved
# values for Restore-OptInGateVariables. A name outside the four gates is an
# error. The removal passes NullString, because a plain $null binds as an
# empty string on pwsh 7.6.9 and leaves the name in the environment. Pure
# helper, so the tests can check every value without an Editor.
function Save-OptInGateVariables([string[]]$optIn) {
    foreach ($name in $optIn) {
        if ($optInGateVariables -notcontains $name) {
            throw "Unknown opt-in name '$name'. The gate names are: $($optInGateVariables -join ', ')"
        }
    }
    $saved = @{}
    foreach ($name in $optInGateVariables) {
        $value = [Environment]::GetEnvironmentVariable($name)
        if ($null -ne $value) { $saved[$name] = $value }
        [Environment]::SetEnvironmentVariable($name, [NullString]::Value)
    }
    foreach ($name in $optIn) {
        [Environment]::SetEnvironmentVariable($name, '1')
    }
    return $saved
}

# Restores the caller state that Save-OptInGateVariables saved. A gate that
# the caller had set gets its value back. A gate that the caller had unset
# is removed again, including a gate that -OptIn set to 1. The removal
# passes NullString for the same reason as in the save helper. Pure helper,
# so the tests can check it without an Editor.
function Restore-OptInGateVariables($saved) {
    foreach ($name in $optInGateVariables) {
        if ($saved.ContainsKey($name)) {
            [Environment]::SetEnvironmentVariable($name, [string]$saved[$name])
        }
        else {
            [Environment]::SetEnvironmentVariable($name, [NullString]::Value)
        }
    }
}

# Builds the unity test arguments for one EditMode run. The CLI owns
# -batchmode, -runTests, -testPlatform and -testResults. The Editor
# arguments after -- follow the spike runs. The Editor also gets -automated.
# In a test run, that switch makes the Unity Test Framework write one line
# per test start and per test end into the Editor log. The hang report reads
# those lines. The switch changes nothing else in the run. It only sets one
# flag in one analytics event of the test framework. Pure helper, so the
# tests can check every argument without an Editor.
function Get-UnityCliTestArguments([string]$projectPath, [string]$unityExe, [string]$logPath, [string]$assembly, [string]$resultsPath) {
    return @(
        'test', $projectPath,
        '--mode', 'EditMode',
        '--output', $resultsPath,
        '-e', $unityExe,
        '--non-interactive', '--no-banner',
        '--',
        '-force-d3d11',
        '-automated',
        '-logFile', $logPath,
        '-assemblyNames', $assembly
    )
}

# Joins arguments into one Windows command line. An argument with white
# space gets double quotes, so a path under Program Files stays one
# argument. An argument with a double quote, or one that needs quotes and
# ends in a backslash, cannot be passed safely, so it throws. Pure helper,
# so the tests can check the quoting without a process.
function Join-ProcessArguments([string[]]$arguments) {
    $parts = foreach ($argument in $arguments) {
        $needsQuotes = $argument -match '\s' -or $argument.Length -eq 0
        if ($argument.Contains('"') -or ($needsQuotes -and $argument.EndsWith('\'))) {
            throw (Redact "This argument cannot be passed on a command line: $argument")
        }
        if ($needsQuotes) { '"' + $argument + '"' } else { $argument }
    }
    return ($parts -join ' ')
}

# Starts the unity test process in this session and waits for it. The
# behavior follows Start-Tool of the spike in its session mode. The output
# goes to files, so no CLI or Editor text reaches the console. The function
# returns Finished, ExitCode and Stopped. After a timeout the process tree,
# with the Editor in it, is stopped, the function waits up to ten seconds
# for the process to be gone, and ExitCode is -1. Stopped is true when the
# process is gone at the return. A process that is still there is a fact for
# the hang report, so the function does not wait longer. Start-AsLowUser in
# lib/Isolation.ps1 returns the same three values.
function Start-EditorProcess([string]$file, [string]$arguments, [string]$stdoutPath, [string]$stderrPath, [int]$timeoutMs) {
    $process = Start-Process -FilePath $file -ArgumentList $arguments -PassThru -NoNewWindow `
        -RedirectStandardOutput $stdoutPath -RedirectStandardError $stderrPath
    try { $null = $process.Handle } catch { }
    $finished = $process.WaitForExit($timeoutMs)
    if ($finished) { $process.WaitForExit() } else { Stop-Tree $process.Id }
    $exitCode = -1
    if ($finished) { $exitCode = $process.ExitCode }
    return @{ Finished = $finished; ExitCode = $exitCode; Stopped = $process.WaitForExit(10000) }
}

if ($MyInvocation.InvocationName -ne '.') {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'

    if ([string]::IsNullOrWhiteSpace($Assembly)) {
        throw 'The assembly name is missing. Pass -Assembly with the name of one test assembly.'
    }

    # Every path comes from Get-RunPaths. This script derives no path from
    # its own location, because later steps run the admin copy of it.
    $paths = Get-RunPaths
    $unityExe = $paths.UnityExe
    if ($UnityPath) { $unityExe = $UnityPath }
    if (-not (Test-Path -LiteralPath $unityExe)) { throw 'The Unity Editor executable is missing at the expected path.' }
    $cliExe = $paths.UnityCli
    if ($CliPath) { $cliExe = $CliPath }
    if (-not (Test-Path -LiteralPath $cliExe)) { throw 'The Unity CLI executable is missing at the expected path.' }

    $projectPath = $paths.Root
    $out = $paths.Out
    if (-not $AsLowUser) {
        $out = Join-Path ([IO.Path]::GetTempPath()) "amuse-run-tests-$PID"
        New-Item -ItemType Directory -Path $out -Force | Out-Null
    }
    else { $projectPath = $paths.ProjectPath }
    if ($ProjectPath) { $projectPath = $ProjectPath }

    $logPath = Join-Path $out 'unity-tests.log'
    $resultsPath = Join-Path $out 'TestResults.xml'
    $stdoutPath = Join-Path $out 'unity.stdout'
    $stderrPath = Join-Path $out 'unity.stderr'
    $timeoutMs = $TimeoutMinutes * 60 * 1000

    # The fixtures stay unset while the Editor runs, except the gates that
    # -OptIn names. The values of the caller come back after the run.
    $savedFixtures = Save-OptInGateVariables $OptIn

    try {
        $arguments = Get-UnityCliTestArguments $projectPath $unityExe $logPath $Assembly $resultsPath
        # The CLI must not check for updates or send crash reports. Start-AsLowUser
        # copies this environment to the low user process.
        $env:UNITY_NO_UPDATE_CHECK = '1'
        $env:UNITY_NO_CRASH_REPORT = '1'
        Say (Redact "- runtests: EditMode run of $Assembly starts")
        $runStartedUtc = [DateTime]::UtcNow
        $commandLine = Join-ProcessArguments $arguments
        if ($AsLowUser) {
            $run = Start-AsLowUser $cliExe $commandLine $stdoutPath $stderrPath $timeoutMs
        }
        else {
            $run = Start-EditorProcess $cliExe $commandLine $stdoutPath $stderrPath $timeoutMs
        }
        $testExit = [int]$run.ExitCode
        Say "- unity test exit code: $testExit"
        if (-not $run.Finished) {
            # A timed-out run fails here, before Get-LogFacts. That read
            # passes over the whole log, and the log of a hang is larger than
            # a normal log. The run failed already, so the counts of the log
            # add nothing. The log is deleted after the report, as after a
            # finished run.
            try { Complete-TimedOutRun $logPath $TimeoutMinutes $run.Stopped $runStartedUtc }
            finally { Remove-Item -LiteralPath $logPath -Force -ErrorAction SilentlyContinue }
        }
        $logFacts = Get-LogFacts $logPath
        Say "- shader error lines: $($logFacts.Shader), compile error lines: $($logFacts.Compile), expected shader error lines in listed tests: $($logFacts.ExpectedShader)"
        Say "- log lines about licensing: $($logFacts.Licensing)"
        Remove-Item -LiteralPath $logPath -Force -ErrorAction SilentlyContinue
        Complete-TestRun $resultsPath $Assembly $testExit $logFacts $OptIn
        Say '- runtests: the run is green'
    }
    finally {
        Restore-OptInGateVariables $savedFixtures
        if (-not $AsLowUser) { Remove-Item -LiteralPath $out -Recurse -Force -ErrorAction SilentlyContinue }
    }
}
