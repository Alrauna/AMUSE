# Tests for scripts/ci/run-tests.ps1 and for the run helpers that live in
# scripts/ci/lib/Common.ps1. Run them with Pester 5.7.1:
# pwsh -NoProfile -Command "Import-Module Pester -RequiredVersion 5.7.1; Invoke-Pester scripts/ci/tests/RunTests.Tests.ps1 -Output Detailed"
Set-StrictMode -Version Latest

Describe 'Test runner' {
    BeforeAll {
        Set-StrictMode -Version Latest
        . (Join-Path $PSScriptRoot '../lib/Common.ps1')
        . (Join-Path $PSScriptRoot '../run-tests.ps1')

        # The tests below must fail when a function is missing. They must not
        # pass because a throw test silently swallowed the error.
        foreach ($name in 'Get-LogFacts', 'Complete-TestRun', 'Get-UnityCliTestArguments', 'Join-ProcessArguments',
            'Save-OptInGateVariables', 'Restore-OptInGateVariables') {
            Get-Command $name -ErrorAction Stop | Out-Null
        }

        $tempDir = Join-Path ([IO.Path]::GetTempPath()) "amuse-runtests-tests-$PID"
        New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

        # Writes one small fixture file and returns its path.
        function Write-FixtureFile([string]$name, [string[]]$lines) {
            $path = Join-Path $tempDir $name
            Set-Content -LiteralPath $path -Value $lines
            return $path
        }

        # Writes one ##utp test start or test end line in the shape of a
        # Unity 6000.0 Editor log.
        function New-UtpLine([string]$phase, [string]$name) {
            return "##utp:{""type"":""TestStatus"",""phase"":""$phase"",""time"":1764518401000,""version"":2,""processId"":321,""name"":""$name"",""state"":""Inconclusive""}"
        }

        # The one test on the list of tests that compile a broken shader on
        # purpose, and two shader error lines of the shape it logs.
        $listedShaderTest = 'Alrauna.Amuse.Tests.Editor.Build.MergeShaderStoreTests.AShaderWithCompileErrorsThrows'
        $expectedShaderLines = @(
            "Shader error in 'Hidden/AMUSE/Merged/123/Toon': undeclared identifier 'amuseUndeclared' at line 12 (on d3d11)"
            "Shader error in 'Hidden/AMUSE/Merged/123/Toon': 'vert': function must return a value at line 20 (on d3d11)"
        )

        # Reads the value that follows one flag in an argument list. Returns
        # nothing when the flag is absent.
        function Get-ArgumentValue([string[]]$arguments, [string]$flag) {
            $index = [array]::IndexOf($arguments, $flag)
            if ($index -lt 0) { return $null }
            return $arguments[$index + 1]
        }

        $assembly = 'Alrauna.Amuse.Tests.Editor'

        # Two NUnit result fixtures. The failed one carries a test name with
        # an email shape and a double colon, so the test can prove that the
        # printed line went through Redact.
        $xmlPassingRun = @'
<test-run total="3" passed="3" failed="0" skipped="0" inconclusive="0">
  <test-suite type="Assembly" name="Alrauna.Amuse.Tests.Editor.dll" fullname="Alrauna.Amuse.Tests.Editor.dll" />
  <test-case fullname="Alrauna.Amuse.Tests.Editor.A passing test" result="Passed" />
</test-run>
'@
        $xmlFailedRun = @'
<test-run total="3" passed="2" failed="1" skipped="0" inconclusive="0">
  <test-suite type="Assembly" name="Alrauna.Amuse.Tests.Editor.dll" fullname="Alrauna.Amuse.Tests.Editor.dll" />
  <test-case fullname="Namespace.A test with user@example.com and a::colon fails" result="Failed">
    <failure><message><![CDATA[Real lock isolation preflight refused: DirtyAsset for owner@example.com
second line with a::colon
third line is dropped]]></message></failure>
  </test-case>
</test-run>
'@
        $passingXmlPath = Write-FixtureFile 'passing-results.xml' $xmlPassingRun
        $failedXmlPath = Write-FixtureFile 'failed-results.xml' $xmlFailedRun
        # One failed test with a long name and a stack trace, one passing
        # test, and one skip for an unset gate. The stack names one file
        # inside the product package and one file outside it. The machine
        # part of every path is a made-up shape, so no fixture holds a
        # machine identity.
        $xmlFailedGateSkipRun = @'
<test-run total="3" passed="1" failed="1" skipped="1" inconclusive="0">
  <test-suite type="Assembly" name="Alrauna.Amuse.Tests.Editor.dll" fullname="Alrauna.Amuse.Tests.Editor.dll" />
  <test-case fullname="Alrauna.Amuse.Tests.Editor.ClassifierTests.SrgbMaskProofRefusesAnUnverifiedShaderRow" result="Failed">
    <failure>
      <message><![CDATA[Expected: ProvenOpaque But was: Unknown]]></message>
      <stack-trace><![CDATA[at Alrauna.Amuse.Editor.Semantics.Poiyomi.PoiyomiFrontend.Answer () [0x00000] in <work-root>\AMUSE\Packages\com.alrauna.amuse\Editor\Semantics\Poiyomi\PoiyomiFrontend.cs:line 77
at Nadena.Dev.Ndmf.Pass.Run () [0x00000] in <work-root>\AMUSE\Packages\nadena.dev.ndmf\Editor\Pass.cs:line 10]]></stack-trace>
    </failure>
  </test-case>
  <test-case fullname="Alrauna.Amuse.Tests.Editor.A passing test" result="Passed" />
  <test-case fullname="Alrauna.Amuse.Tests.Editor.Gated test" result="Skipped" label="Ignored">
    <reason><message><![CDATA[The opt-in variable AMUSE_DAO_INTEGRATION is not set to 1. It changes vendor state.]]></message></reason>
  </test-case>
</test-run>
'@
        $failedGateSkipXmlPath = Write-FixtureFile 'failed-gate-skip-results.xml' $xmlFailedGateSkipRun
        # One failed test and one skip with a vendor-absent reason. The run
        # is red, and the skip audit must still run and stop it.
        $xmlFailedBadSkipRun = @'
<test-run total="3" passed="1" failed="1" skipped="1" inconclusive="0">
  <test-suite type="Assembly" name="Alrauna.Amuse.Tests.Editor.dll" fullname="Alrauna.Amuse.Tests.Editor.dll" />
  <test-case fullname="Alrauna.Amuse.Tests.Editor.A failing test" result="Failed">
    <failure><message><![CDATA[Expected: True But was: False]]></message></failure>
  </test-case>
  <test-case fullname="Alrauna.Amuse.Tests.Editor.A passing test" result="Passed" />
  <test-case fullname="Alrauna.Amuse.Tests.Editor.Absent vendor test" result="Skipped" label="Ignored">
    <reason><message><![CDATA[The vendor package is not installed in this project.]]></message></reason>
  </test-case>
</test-run>
'@
        $failedBadSkipXmlPath = Write-FixtureFile 'failed-bad-skip-results.xml' $xmlFailedBadSkipRun
        # One passing test and two skipped tests. One skip names the LAC gate.
        # The other skip has a vendor-absent reason.
        $xmlSkippedRun = @'
<test-run total="3" passed="1" failed="0" skipped="2" inconclusive="0">
  <test-suite type="Assembly" name="Alrauna.Amuse.Tests.Editor.dll" fullname="Alrauna.Amuse.Tests.Editor.dll" />
  <test-case fullname="Alrauna.Amuse.Tests.Editor.A passing test" result="Passed" />
  <test-case fullname="Alrauna.Amuse.Tests.Editor.Gated test" result="Skipped" label="Ignored">
    <reason><message><![CDATA[The opt-in variable AMUSE_REAL_LAC_PASS is not set to 1. It changes vendor state.]]></message></reason>
  </test-case>
  <test-case fullname="Alrauna.Amuse.Tests.Editor.Absent vendor test" result="Skipped" label="Ignored">
    <reason><message><![CDATA[The vendor package is not installed in this project.]]></message></reason>
  </test-case>
</test-run>
'@
        $skippedXmlPath = Write-FixtureFile 'skipped-results.xml' $xmlSkippedRun
        # Three skips, all for gates. LAC twice, DAO once.
        $xmlGateOnlyRun = @'
<test-run total="4" passed="1" failed="0" skipped="3" inconclusive="0">
  <test-suite type="Assembly" name="Alrauna.Amuse.Tests.Editor.dll" fullname="Alrauna.Amuse.Tests.Editor.dll" />
  <test-case fullname="Alrauna.Amuse.Tests.Editor.A passing test" result="Passed" />
  <test-case fullname="Alrauna.Amuse.Tests.Editor.Gated one" result="Skipped" label="Ignored">
    <reason><message><![CDATA[The opt-in variable AMUSE_REAL_LAC_PASS is not set to 1. It changes vendor state.]]></message></reason>
  </test-case>
  <test-case fullname="Alrauna.Amuse.Tests.Editor.Gated two" result="Skipped" label="Ignored">
    <reason><message><![CDATA[The opt-in variable AMUSE_REAL_LAC_PASS is not set to 1. It changes vendor state.]]></message></reason>
  </test-case>
  <test-case fullname="Alrauna.Amuse.Tests.Editor.Gated three" result="Skipped" label="Ignored">
    <reason><message><![CDATA[The opt-in variable AMUSE_DAO_INTEGRATION is not set to 1. It changes vendor state.]]></message></reason>
  </test-case>
</test-run>
'@
        $gateOnlyXmlPath = Write-FixtureFile 'gate-only-results.xml' $xmlGateOnlyRun
        $xmlNoReasonRun = @'
<test-run total="2" passed="1" failed="0" skipped="1" inconclusive="0">
  <test-suite type="Assembly" name="Alrauna.Amuse.Tests.Editor.dll" fullname="Alrauna.Amuse.Tests.Editor.dll" />
  <test-case fullname="Alrauna.Amuse.Tests.Editor.A passing test" result="Passed" />
  <test-case fullname="Alrauna.Amuse.Tests.Editor.Silent skip" result="Skipped" />
</test-run>
'@
        $noReasonXmlPath = Write-FixtureFile 'no-reason-results.xml' $xmlNoReasonRun
        # The run counts two skips, but the file holds no skipped test case.
        $xmlInertRun = @'
<test-run total="3" passed="1" failed="0" skipped="2" inconclusive="0">
  <test-suite type="Assembly" name="Alrauna.Amuse.Tests.Editor.dll" fullname="Alrauna.Amuse.Tests.Editor.dll" />
  <test-case fullname="Alrauna.Amuse.Tests.Editor.A passing test" result="Passed" />
</test-run>
'@
        $inertXmlPath = Write-FixtureFile 'inert-results.xml' $xmlInertRun
        # Twelve passing tests with durations of 1 to 12 seconds, one test
        # without a duration, and one test with a duration that is not a
        # number. The list of the longest tests holds ten of the twelve.
        $timedCases = @(1..12 | ForEach-Object {
            "  <test-case fullname=""Alrauna.Amuse.Tests.Editor.TimedTests.Case$($_)"" result=""Passed"" duration=""$($_).0"" />"
        })
        $xmlTimedRun = @(
            '<test-run total="14" passed="14" failed="0" skipped="0" inconclusive="0">'
            '  <test-suite type="Assembly" name="Alrauna.Amuse.Tests.Editor.dll" fullname="Alrauna.Amuse.Tests.Editor.dll" />'
            $timedCases
            '  <test-case fullname="Alrauna.Amuse.Tests.Editor.TimedTests.NoDuration" result="Passed" />'
            '  <test-case fullname="Alrauna.Amuse.Tests.Editor.TimedTests.BadDuration" result="Passed" duration="abc" />'
            '</test-run>'
        )
        $timedXmlPath = Write-FixtureFile 'timed-results.xml' $xmlTimedRun
        $greenFacts = @{ Shader = 0; Compile = 0; ExpectedShader = 0; Licensing = 0; Windows = @{} }
    }

    AfterAll {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }

    Context 'Unity CLI test arguments' {
        It 'BuildsTheExactUnityTestCommandLine' {
            # The CLI owns -batchmode, -runTests, -testPlatform and
            # -testResults. It forwards the rest after the separator. The
            # order is part of the contract, so a stray or a reordered
            # argument fails here.
            $arguments = Get-UnityCliTestArguments '<project-path>' '<unity-exe>' '<log-path>' $assembly '<results-path>'
            $arguments | Should -Be @(
                'test', '<project-path>', '--mode', 'EditMode', '--output', '<results-path>',
                '-e', '<unity-exe>', '--non-interactive', '--no-banner', '--',
                '-force-d3d11', '-automated', '-logFile', '<log-path>', '-assemblyNames', $assembly)
        }

        It 'NeverPassesNographicsOrACliTimeout' {
            # The tests need a Direct3D 11 device. The script keeps its own
            # deadline, tree stop and hang report, so the CLI gets no timeout.
            $arguments = Get-UnityCliTestArguments '<project-path>' '<unity-exe>' '<log-path>' $assembly '<results-path>'
            $arguments | Should -Not -Contain '-nographics'
            $arguments | Should -Not -Contain '--timeout'
        }

        It 'PassesAutomatedSoTheTestFrameworkLogsTestStartsAndEnds' {
            # The Unity Test Framework writes one ##utp line per test start and
            # per test end into the Editor log, but only when the command line
            # holds -automated and the run is a test run. The hang report reads
            # those lines. Without the switch the report can never name a test.
            $arguments = Get-UnityCliTestArguments '<project-path>' '<unity-exe>' '<log-path>' $assembly '<results-path>'
            $separator = [array]::IndexOf($arguments, '--')
            [array]::IndexOf($arguments, '-automated') | Should -BeGreaterThan $separator
        }

        It 'QuotesAnArgumentWithASpaceWhenItJoinsTheCommandLine' {
            # On 2026-12-05 a local Editor path under Program Files reached
            # unity test unquoted, and the CLI read the path as two
            # arguments. It exited 6 with no Editor log.
            Join-ProcessArguments @('-e', 'C:\Program Files\Unity\Editor\Unity.exe', '--no-banner') |
                Should -BeExactly '-e "C:\Program Files\Unity\Editor\Unity.exe" --no-banner'
        }

        It 'RefusesAnArgumentWithAQuoteOrATrailingBackslash' {
            { Join-ProcessArguments @('a"b') } | Should -Throw '*cannot be passed*'
            { Join-ProcessArguments @('C:\some folder\') } | Should -Throw '*cannot be passed*'
        }
    }

    Context 'Log facts' {
        It 'CountsShaderErrorLines' {
            $logPath = Write-FixtureFile 'shader.log' @(
                'Initialize engine version: 2022.3.22f1'
                'Shader error in Poiyomi/Toon: parse error'
                'Shader error in lilToon: another parse error'
            )
            $facts = Get-LogFacts $logPath
            $facts.Shader | Should -Be 2
            $facts.Compile | Should -Be 0
        }

        It 'CountsCompileErrorLines' {
            $logPath = Write-FixtureFile 'compile.log' @(
                'Assets\Thing.cs(3,7): error CS0246: The type or namespace name could not be found'
                'Scripts have compiler errors'
                'Compilation failed'
            )
            $facts = Get-LogFacts $logPath
            $facts.Compile | Should -Be 3
            $facts.Shader | Should -Be 0
        }

        It 'IgnoresBenignLicensingClientSignatureLine' {
            # The benign Code 10 line of the licensing client counts as a
            # line about licensing and never as a shader or compile error.
            $logPath = Write-FixtureFile 'benign.log' @(
                'Licensing: Code 10 while verifying Licensing Client signature: BAD, ignoring'
            )
            $facts = Get-LogFacts $logPath
            $facts.Shader | Should -Be 0
            $facts.Compile | Should -Be 0
            $facts.Licensing | Should -Be 1
        }

        It 'MissingLogThrows' {
            { Get-LogFacts (Join-Path $tempDir 'no-such-log.log') } | Should -Throw '*log is missing*'
        }

        # Characterization of Get-LogFacts before its streaming rewrite of
        # 2026-11-30. These tests pin the output of the earlier code. They
        # passed on that code first, so they are characterization tests and
        # not RED tests.

        It 'GetLogFactsCountsEachShapeOncePerLineWhateverTheCase' {
            $logPath = Write-FixtureFile 'shapes.log' @(
                'Shader error in Poiyomi/Toon: parse error'
                'shader error in lilToon: another parse error'
                'SHADER ERROR IN twice on one line, so Shader error in counts once'
                'Assets\Thing.cs(3,7): error CS0246: The type or namespace name could not be found'
                'scripts have compiler errors'
                'compilation failed'
                'error CS without a number is not a compile error line'
                'Licensing: Code 10 while verifying Licensing Client signature: BAD, ignoring'
                'license file found'
                'licence file found'
                'Shader error in the licensing step'
                'Refresh completed in 0.01 seconds'
                ''
            )
            $facts = Get-LogFacts $logPath
            $facts.Shader | Should -Be 4
            $facts.Compile | Should -Be 3
            # The licensing shape needs the letter s. The British spelling
            # does not count.
            $facts.Licensing | Should -Be 3
        }

        It 'GetLogFactsReturnsAHashTableWithFourInt32Counters' {
            $logPath = Write-FixtureFile 'shape.log' @('Shader error in A')
            $facts = Get-LogFacts $logPath
            $facts | Should -BeOfType [hashtable]
            ((@($facts.Keys) | Sort-Object) -join ',') | Should -Be 'Compile,ExpectedShader,Licensing,Shader,Windows'
            $facts.Shader.GetType().FullName | Should -Be 'System.Int32'
            $facts.ExpectedShader.GetType().FullName | Should -Be 'System.Int32'
            $facts.Compile | Should -Be 0
            $facts.ExpectedShader | Should -Be 0
            $facts.Licensing | Should -Be 0
            $facts.Windows.Count | Should -Be 0
        }

        It 'GetLogFactsTreatsLineFeedAndCarriageReturnAsLineEnds' {
            # The last line has no line end, and it counts.
            $logPath = Join-Path $tempDir 'line-ends.log'
            $utf8 = [Text.UTF8Encoding]::new($false)
            foreach ($lineEnd in @("`r`n", "`n", "`r")) {
                [IO.File]::WriteAllBytes($logPath, $utf8.GetBytes("Shader error in A${lineEnd}error CS1: x${lineEnd}Licensing: y"))
                $facts = Get-LogFacts $logPath
                $facts.Shader | Should -Be 1
                $facts.Compile | Should -Be 1
                $facts.Licensing | Should -Be 1
            }
        }

        It 'GetLogFactsReadsUtf8AndUtf16WithABom' {
            $logPath = Join-Path $tempDir 'encodings.log'
            $text = "Shader error in A`r`nerror CS1: x`r`nLicensing: y`r`n"
            $utf8 = [Text.UTF8Encoding]::new($false)
            $utf8Bom = [Text.UTF8Encoding]::new($true)
            # Each element is in brackets. The comma operator binds stronger
            # than the plus operator. Without the brackets, PowerShell joins
            # the four byte arrays into one.
            foreach ($bytes in @(
                    ($utf8Bom.GetPreamble() + $utf8.GetBytes($text)),
                    ($utf8.GetBytes($text)),
                    ([Text.Encoding]::Unicode.GetPreamble() + [Text.Encoding]::Unicode.GetBytes($text)),
                    ([Text.Encoding]::BigEndianUnicode.GetPreamble() + [Text.Encoding]::BigEndianUnicode.GetBytes($text)))) {
                [IO.File]::WriteAllBytes($logPath, [byte[]]$bytes)
                $facts = Get-LogFacts $logPath
                $facts.Shader | Should -Be 1
                $facts.Compile | Should -Be 1
                $facts.Licensing | Should -Be 1
            }
            # UTF-16 text without a byte order mark reads as UTF-8. No shape
            # is found then.
            [IO.File]::WriteAllBytes($logPath, [Text.Encoding]::Unicode.GetBytes($text))
            $facts = Get-LogFacts $logPath
            $facts.Shader | Should -Be 0
            $facts.Compile | Should -Be 0
            $facts.Licensing | Should -Be 0
        }

        It 'GetLogFactsReadsUtf8WithNonAsciiText' {
            $logPath = Join-Path $tempDir 'non-ascii.log'
            $nonAscii = -join [char[]](0x00DC, 0x00EF, 0x00F6, 0x30B7, 0x30A7, 0x30FC, 0x30C0, 0x2713)
            $bytes = [Text.UTF8Encoding]::new($false).GetBytes("Shader error in $nonAscii`nLicensing: $nonAscii`n")
            [IO.File]::WriteAllBytes($logPath, $bytes)
            $facts = Get-LogFacts $logPath
            $facts.Shader | Should -Be 1
            $facts.Compile | Should -Be 0
            $facts.Licensing | Should -Be 1
        }

        It 'GetLogFactsCountsAnEmptyLogAndABomAloneAsZero' {
            $logPath = Join-Path $tempDir 'empty.log'
            [IO.File]::WriteAllBytes($logPath, [byte[]]@())
            $facts = Get-LogFacts $logPath
            ($facts.Shader, $facts.Compile, $facts.Licensing -join ',') | Should -Be '0,0,0'
            [IO.File]::WriteAllBytes($logPath, [Text.UTF8Encoding]::new($true).GetPreamble())
            $facts = Get-LogFacts $logPath
            ($facts.Shader, $facts.Compile, $facts.Licensing -join ',') | Should -Be '0,0,0'
        }

        It 'GetLogFactsReadsALogThatAWriterHoldsOpen' {
            # Get-Content shares the log with its writer. The streaming
            # rewrite keeps that reader, so a log that a writer still holds
            # open stays readable.
            $logPath = Join-Path $tempDir 'writer-open.log'
            [IO.File]::WriteAllBytes($logPath, [Text.UTF8Encoding]::new($false).GetBytes("Shader error in A`r`nLicensing: y`r`n"))
            $writer = [IO.FileStream]::new($logPath, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::Read)
            try {
                $facts = Get-LogFacts $logPath
            }
            finally { $writer.Dispose() }
            $facts.Shader | Should -Be 1
            $facts.Compile | Should -Be 0
            $facts.Licensing | Should -Be 1
        }

        It 'MissingLogThrowsTheNamedMessage' {
            { Get-LogFacts (Join-Path $tempDir 'no-such-log.log') } | Should -Throw 'The Unity log is missing.'
        }

        It 'GetLogFactsCollectsTheRefreshAndReloadFactsOfEachTestWindow' {
            # The line shapes are the shapes of a Unity 6000.0 Editor log. The
            # refresh before the first test start counts in no window.
            $nameA = 'Alrauna.Amuse.Tests.Editor.Semantics.SlowTests.A'
            $nameB = 'Alrauna.Amuse.Tests.Editor.Semantics.SlowTests.B'
            $logPath = Write-FixtureFile 'windows.log' @(
                'Asset Pipeline Refresh (id=0a1b2c): Total: 2.000 seconds - Initiated by RefreshV2(NoUpdateAssetOptions)'
                "##utp:{""type"":""TestStatus"",""phase"":""Begin"",""time"":1764518401000,""version"":2,""processId"":321,""name"":""$nameA"",""state"":""Inconclusive""}"
                'Asset Pipeline Refresh (id=3d4e5f): Total: 0.250 seconds - Initiated by RefreshV2(AllowForceSynchronousImport)'
                'Asset Pipeline Refresh (id=6a7b8c): Total: 175.000 seconds - Initiated by StopAssetImportingV2(NoUpdateAssetOptions)'
                'Begin MonoManager ReloadAssembly'
                "##utp:{""type"":""TestStatus"",""phase"":""End"",""time"":1764518582200,""version"":2,""processId"":321,""name"":""$nameA"",""state"":""Failure""}"
                "##utp:{""type"":""TestStatus"",""phase"":""Begin"",""time"":1764518600000,""version"":2,""processId"":321,""name"":""$nameB"",""state"":""Inconclusive""}"
                'Asset Pipeline Refresh (id=9d0e1f): Total: 1.500 seconds - Initiated by RefreshV2(AllowForceSynchronousImport)'
            )
            $facts = Get-LogFacts $logPath
            $facts.Windows.Count | Should -Be 2
            $a = $facts.Windows[$nameA]
            $a.Refreshes | Should -Be 2
            $a.RefreshSeconds | Should -Be 175.25
            $a.LongestRefreshSeconds | Should -Be 175
            $a.LongestRefreshBy | Should -BeExactly 'StopAssetImportingV2(NoUpdateAssetOptions)'
            $a.DomainReloads | Should -Be 1
            ($a.EndMs - $a.StartMs) | Should -Be 181200
            $b = $facts.Windows[$nameB]
            $b.Refreshes | Should -Be 1
            $b.EndMs | Should -Be 0
        }

        It 'GetLogFactsIgnoresARefreshLineOutsideTheFullShape' {
            $name = 'Alrauna.Amuse.Tests.Editor.Semantics.SlowTests.C'
            $logPath = Write-FixtureFile 'bad-refresh.log' @(
                "##utp:{""type"":""TestStatus"",""phase"":""Begin"",""time"":1764518401000,""version"":2,""processId"":321,""name"":""$name"",""state"":""Inconclusive""}"
                'Asset Pipeline Refresh (id=ab12): Total: soon seconds - Initiated by X'
                "##utp:{""type"":""TestStatus"",""phase"":""End"",""time"":1764518402000,""version"":2,""processId"":321,""name"":""$name"",""state"":""Success""}"
            )
            $facts = Get-LogFacts $logPath
            $facts.Windows[$name].Refreshes | Should -Be 0
        }

        It 'GetLogFactsCountsAShaderErrorLineInTheWindowOfAListedTestAsExpected' {
            # The plain name and a name with a parameter list both match.
            foreach ($name in @($listedShaderTest, "$listedShaderTest(True)", "$listedShaderTest(False)")) {
                $logPath = Write-FixtureFile 'listed-window.log' (@(
                        New-UtpLine 'Begin' $name
                    ) + $expectedShaderLines + @(
                        New-UtpLine 'End' $name
                    ))
                $facts = Get-LogFacts $logPath
                $facts.Shader | Should -Be 0
                $facts.ExpectedShader | Should -Be 2
                $facts.Compile | Should -Be 0
            }
        }

        It 'GetLogFactsCountsAShaderErrorLineOutsideEveryWindowAsShader' {
            # One line before the window of the listed test and one line
            # after its end.
            $logPath = Write-FixtureFile 'outside-window.log' @(
                $expectedShaderLines[0]
                New-UtpLine 'Begin' $listedShaderTest
                New-UtpLine 'End' $listedShaderTest
                $expectedShaderLines[1]
            )
            $facts = Get-LogFacts $logPath
            $facts.Shader | Should -Be 2
            $facts.ExpectedShader | Should -Be 0
        }

        It 'GetLogFactsCountsAShaderErrorLineInTheWindowOfAnUnlistedTestAsShader' {
            $name = 'Alrauna.Amuse.Tests.Editor.Build.MergeShaderStoreTests.AValidShaderCompiles'
            $logPath = Write-FixtureFile 'unlisted-window.log' (@(
                    New-UtpLine 'Begin' $name
                ) + $expectedShaderLines + @(
                    New-UtpLine 'End' $name
                ))
            $facts = Get-LogFacts $logPath
            $facts.Shader | Should -Be 2
            $facts.ExpectedShader | Should -Be 0
        }

        It 'GetLogFactsDoesNotMatchALongerNameThatStartsWithAListedName' {
            # Wrong implementation: a prefix match on the listed name.
            foreach ($name in @("${listedShaderTest}Later", "$listedShaderTest.Inner", "Other.$listedShaderTest")) {
                $logPath = Write-FixtureFile 'longer-name.log' (@(
                        New-UtpLine 'Begin' $name
                    ) + $expectedShaderLines + @(
                        New-UtpLine 'End' $name
                    ))
                $facts = Get-LogFacts $logPath
                $facts.Shader | Should -Be 2
                $facts.ExpectedShader | Should -Be 0
            }
        }

        It 'GetLogFactsCountsACompileErrorLineInTheWindowOfAListedTestAsCompile' {
            $logPath = Write-FixtureFile 'listed-compile.log' @(
                New-UtpLine 'Begin' $listedShaderTest
                $expectedShaderLines[0]
                'Assets\Thing.cs(3,7): error CS0246: The type or namespace name could not be found'
                'Shader error in a script: error CS0103 counts as a compile error line'
                New-UtpLine 'End' $listedShaderTest
            )
            $facts = Get-LogFacts $logPath
            $facts.Compile | Should -Be 2
            $facts.ExpectedShader | Should -Be 2
            $facts.Shader | Should -Be 0
        }
    }

    Context 'Test run verdict' {
        It 'CompleteTestRunThrowsWhenTheResultFileIsMissing' {
            { Complete-TestRun (Join-Path $tempDir 'missing-results.xml') $assembly 0 $greenFacts } |
                Should -Throw '*result file is missing*'
        }

        It 'CompleteTestRunThrowsOnShaderErrorLinesWithAllTestsPassing' {
            { Complete-TestRun $passingXmlPath $assembly 0 @{ Shader = 1; Compile = 0; Licensing = 0; Windows = @{} } } |
                Should -Throw '*shader or compile errors*'
        }

        It 'CompleteTestRunPassesTheLogCheckWhenOnlyListedTestsLogShaderErrors' {
            Mock Say { }
            $logPath = Write-FixtureFile 'expected-only.log' (@(
                    New-UtpLine 'Begin' "$listedShaderTest(True)"
                ) + $expectedShaderLines + @(
                    New-UtpLine 'End' "$listedShaderTest(True)"
                ))
            { Complete-TestRun $passingXmlPath $assembly 0 (Get-LogFacts $logPath) } | Should -Not -Throw
        }

        It 'CompleteTestRunThrowsOnOneCountedShaderErrorLineBesideExpectedOnes' {
            # Wrong implementation: the log check skips every shader error
            # line once a listed test logged one.
            Mock Say { }
            $logPath = Write-FixtureFile 'expected-and-counted.log' (@(
                    New-UtpLine 'Begin' $listedShaderTest
                ) + $expectedShaderLines + @(
                    New-UtpLine 'End' $listedShaderTest
                    'Shader error in lilToon: parse error'
                ))
            { Complete-TestRun $passingXmlPath $assembly 0 (Get-LogFacts $logPath) } |
                Should -Throw 'The log holds shader or compile errors.'
        }

        It 'ASkipForAGateThatTheRunSetFailsTheRun' {
            Mock Say { }
            { Complete-TestRun $skippedXmlPath $assembly 0 $greenFacts @('AMUSE_REAL_LAC_PASS') } |
                Should -Throw '*skipped for a gate that the run set: AMUSE_REAL_LAC_PASS*'
        }

        It 'AVendorAbsentSkipFailsTheRunWhateverTheGates' {
            Mock Say { }
            { Complete-TestRun $skippedXmlPath $assembly 0 $greenFacts @('AMUSE_REAL_THRY_LOCK') } |
                Should -Throw '*no gate explains*not installed*'
        }

        It 'SkipsForGatesThatTheRunDidNotSetPassAndPrintOneLinePerGate' {
            $printed = [System.Collections.Generic.List[string]]::new()
            Mock Say { param($text) $printed.Add([string]$text) }
            { Complete-TestRun $gateOnlyXmlPath $assembly 0 $greenFacts @('AMUSE_REAL_THRY_LOCK') } | Should -Not -Throw
            $printed | Should -Contain '- skipped for the unset gate AMUSE_DAO_INTEGRATION: 1'
            $printed | Should -Contain '- skipped for the unset gate AMUSE_REAL_LAC_PASS: 2'
        }

        It 'ASkipWithoutAReasonFailsTheRun' {
            Mock Say { }
            { Complete-TestRun $noReasonXmlPath $assembly 0 $greenFacts } | Should -Throw '*no gate explains*'
        }

        It 'AReaderThatFindsFewerSkipsThanTheRunCountsFailsTheRun' {
            Mock Say { }
            { Complete-TestRun $inertXmlPath $assembly 0 $greenFacts } | Should -Throw '*found 0 skipped tests, but the run counts 2*'
        }

        It 'CompleteTestRunThrowsOnCompileErrorLinesWithAllTestsPassing' {
            { Complete-TestRun $passingXmlPath $assembly 0 @{ Shader = 0; Compile = 2; Licensing = 0; Windows = @{} } } |
                Should -Throw '*shader or compile errors*'
        }

        It 'CompleteTestRunPrintsFailedNamesThroughRedact' {
            $printed = [System.Collections.Generic.List[string]]::new()
            Mock Say { param($text) $printed.Add([string]$text) }
            { Complete-TestRun $failedXmlPath $assembly 0 $greenFacts } | Should -Throw '*failed tests*'
            $failedLines = @($printed | Where-Object { $_ -like '  - FAILED *' })
            $failedLines | Should -HaveCount 1
            $failedLines[0] | Should -Match '<email>'
            $failedLines[0] | Should -Not -Match 'user@example\.com'
            $failedLines[0] | Should -Match 'a: :colon'
            $failedLines[0] | Should -Not -Match '::'
            # The counters print before the verdict, so a failed run still
            # reports its numbers.
            $printed | Should -Contain '- tests: total 3, passed 2, failed 1, skipped 0, inconclusive 0'
        }

        It 'CompleteTestRunPrintsTheFirstTwoMessageLinesThroughRedact' {
            $printed = [System.Collections.Generic.List[string]]::new()
            Mock Say { param($text) $printed.Add([string]$text) }
            { Complete-TestRun $failedXmlPath $assembly 0 $greenFacts } | Should -Throw '*failed tests*'
            $messageLines = @($printed | Where-Object { $_ -like '      message: *' })
            $messageLines | Should -HaveCount 1
            $messageLines[0] | Should -Match 'DirtyAsset'
            $messageLines[0] | Should -Match 'second line'
            $messageLines[0] | Should -Not -Match 'third line'
            $messageLines[0] | Should -Match '<email>'
            $messageLines[0] | Should -Not -Match 'owner@example\.com'
            $messageLines[0] | Should -Not -Match '::'
        }

        It 'FailedMessageLineIsCutToThreeHundredCharacters' {
            (Format-FailedMessageLine ('word ' * 200)).Length | Should -BeLessThan 330
        }

        It 'CompleteTestRunIsGreenWhenEverythingPasses' {
            $printed = [System.Collections.Generic.List[string]]::new()
            Mock Say { param($text) $printed.Add([string]$text) }
            { Complete-TestRun $passingXmlPath $assembly 0 $greenFacts } | Should -Not -Throw
            $printed | Should -Contain '- tests: total 3, passed 3, failed 0, skipped 0, inconclusive 0'
            @($printed | Where-Object { $_ -like '  - FAILED *' }) | Should -HaveCount 0
        }

        It 'NonzeroUnityTestExitFailsAGreenResultFile' {
            # unity test exits 8 on failed tests and 6 with no verdict. A
            # green result file never outweighs a nonzero exit code.
            Mock Say { }
            { Complete-TestRun $passingXmlPath $assembly 6 $greenFacts } |
                Should -Throw '*unity test exit code was not zero: 6*'
        }

        It 'ARedRunPrintsTheWholeNameAndPackageFramesAndStillAuditsSkips' {
            $printed = [System.Collections.Generic.List[string]]::new()
            Mock Say { param($text) $printed.Add([string]$text) }
            { Complete-TestRun $failedGateSkipXmlPath $assembly 0 $greenFacts } | Should -Throw '*failed tests*'
            # The long behavior name prints whole, so the reader can tell
            # which test failed.
            $failedLines = @($printed | Where-Object { $_ -like '  - FAILED *' })
            $failedLines | Should -HaveCount 1
            $failedLines[0] | Should -Match 'SrgbMaskProofRefusesAnUnverifiedShaderRow'
            $failedLines[0] | Should -Not -Match '<token>'
            # Only the frame inside the product package prints, and its path
            # starts at the package folder.
            $frameLines = @($printed | Where-Object { $_ -like '      frame: *' })
            $frameLines | Should -HaveCount 1
            $frameLines[0] | Should -BeLike '*in Packages/com.alrauna.amuse/Editor/Semantics/Poiyomi/PoiyomiFrontend.cs:line 77'
            $frameLines[0] | Should -Not -Match 'nadena\.dev\.ndmf'
            # The skip audit ran on the red run and printed its result.
            $printed | Should -Contain '- skipped for the unset gate AMUSE_DAO_INTEGRATION: 1'
        }

        It 'ARedRunStillFailsWhenASkipHasNoKnownReason' {
            # The audit runs even though the run checks throw first, so the
            # unexplained skip and not the failed count stops the run.
            Mock Say { }
            { Complete-TestRun $failedBadSkipXmlPath $assembly 0 $greenFacts } |
                Should -Throw '*no gate explains*not installed*'
        }

        It 'CompleteTestRunPrintsTheLongestTestsInOrder' {
            $printed = [System.Collections.Generic.List[string]]::new()
            Mock Say { param($text) $printed.Add([string]$text) }
            { Complete-TestRun $timedXmlPath $assembly 0 $greenFacts } | Should -Not -Throw
            $printed | Should -Contain '- longest tests:'
            $timedLines = @($printed | Where-Object { $_ -like '  - * s *' })
            $timedLines | Should -HaveCount 10
            $timedLines[0] | Should -BeExactly '  - 12.0 s Alrauna.Amuse.Tests.Editor.TimedTests.Case12'
            $timedLines[9] | Should -BeExactly '  - 3.0 s Alrauna.Amuse.Tests.Editor.TimedTests.Case3'
            @($printed | Where-Object { $_ -match 'NoDuration|BadDuration' }) | Should -HaveCount 0
        }

        It 'CompleteTestRunSaysWhenNoTestCaseHoldsADuration' {
            $printed = [System.Collections.Generic.List[string]]::new()
            Mock Say { param($text) $printed.Add([string]$text) }
            { Complete-TestRun $passingXmlPath $assembly 0 $greenFacts } | Should -Not -Throw
            $printed | Should -Contain '- longest tests: no test case holds a duration'
        }

        It 'CompleteTestRunPrintsTheLogWindowOfAFailedTest' {
            $printed = [System.Collections.Generic.List[string]]::new()
            Mock Say { param($text) $printed.Add([string]$text) }
            $window = [pscustomobject]@{
                StartMs = 1000L; EndMs = 182200L; Refreshes = 34; RefreshSeconds = 179.8
                LongestRefreshSeconds = 175.0; LongestRefreshBy = 'RefreshV2(AllowForceSynchronousImport)'; DomainReloads = 0
            }
            $facts = @{
                Shader = 0; Compile = 0; Licensing = 0
                Windows = @{ 'Namespace.A test with user@example.com and a::colon fails' = $window }
            }
            { Complete-TestRun $failedXmlPath $assembly 0 $facts } | Should -Throw '*failed tests*'
            $printed | Should -Contain '      log window: 181.2 s, asset refreshes 34 taking 179.8 s, longest 175.0 s by RefreshV2(AllowForceSynchronousImport), domain reloads 0'
        }

        It 'CompleteTestRunSaysWhenAFailedTestHasNoWindow' {
            $printed = [System.Collections.Generic.List[string]]::new()
            Mock Say { param($text) $printed.Add([string]$text) }
            { Complete-TestRun $failedXmlPath $assembly 0 $greenFacts } | Should -Throw '*failed tests*'
            $printed | Should -Contain '      log window: no test start line in the Editor log'
        }
    }

    Context 'Editor process start' {
        BeforeAll {
            Get-Command 'Start-EditorProcess' -ErrorAction Stop | Out-Null
            # The shell of this machine stands in for the Editor. Its path
            # comes from the environment at run time, so no test holds a path.
            $shellExe = $env:ComSpec
            $processOut = Join-Path $tempDir 'process.stdout'
            $processErr = Join-Path $tempDir 'process.stderr'
        }

        It 'AFinishedProcessReportsFinishedItsExitCodeAndThatItIsGone' {
            $run = Start-EditorProcess $shellExe '/c exit 3' $processOut $processErr 30000
            $run.Finished | Should -BeTrue
            $run.ExitCode | Should -Be 3
            $run.Stopped | Should -BeTrue
        }

        It 'ATimedOutProcessIsKilledAndTheFunctionReturnsAtOnce' {
            # The sleeper stands for an Editor that does not exit. The kill,
            # the wait after the kill and the return must all be short.
            $timer = [Diagnostics.Stopwatch]::StartNew()
            $run = Start-EditorProcess $shellExe '/c ping -n 60 127.0.0.1' $processOut $processErr 1000
            $timer.Elapsed.TotalSeconds | Should -BeLessThan 30
            $run.Finished | Should -BeFalse
            $run.ExitCode | Should -Be -1
            $run.Stopped | Should -BeTrue
        }

        It 'TheTimedOutRunFailsBeforeTheWholeLogIsRead' {
            # Get-LogFacts passes over the whole log, and the log of a hang is
            # large. A timed-out run must fail before that pass.
            $scriptText = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../run-tests.ps1') -Raw
            $timeoutCall = $scriptText.IndexOf('Complete-TimedOutRun $logPath')
            $wholeLogRead = $scriptText.IndexOf('$logFacts = Get-LogFacts $logPath')
            $timeoutCall | Should -BeGreaterThan 0
            $wholeLogRead | Should -BeGreaterThan $timeoutCall
        }
    }

    Context 'Safe log lines' {
        BeforeAll {
            foreach ($name in 'Protect-TestName', 'ConvertTo-SafeLogLine', 'Select-SafeLogLines') {
                Get-Command $name -ErrorAction Stop | Out-Null
            }
        }

        It 'KeepsAWholeTestNameAndCutsTheDoubleColon' {
            (Protect-TestName 'Alrauna.Amuse.Tests.Editor.Build.ClassifierTests.SrgbMaskProofRefusesAnUnverifiedShaderRow') |
                Should -Be 'Alrauna.Amuse.Tests.Editor.Build.ClassifierTests.SrgbMaskProofRefusesAnUnverifiedShaderRow'
            (Protect-TestName 'Namespace.A test::name') | Should -Be 'Namespace.A test: :name'
        }

        It 'RedactsTheArgumentsOfAParameterizedTest' {
            # The long token holds no hex letters, because the hex rule runs
            # before the token rule.
            $name = Protect-TestName 'Namespace.Class.Method(user@example.com, zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz)'
            $name | Should -Be 'Namespace.Class.Method(<email>, <token>)'
        }

        It 'AStackFrameIntoTheAmusePackagesKeepsItsMethodAndItsPackagePathOnly' {
            $unityShape = 'Alrauna.Amuse.Editor.Build.AlphaSeparationApply:Apply () (in <machine-root>\project\Packages\com.alrauna.amuse\Editor\Build\AlphaSeparationApply.cs:77)'
            $nunitShape = 'at Alrauna.Amuse.Editor.Semantics.Poiyomi.PoiyomiFrontend.Answer () [0x00000] in <machine-root>\AMUSE\Packages\com.alrauna.amuse\Editor\Semantics\Poiyomi\PoiyomiFrontend.cs:line 77'
            $researchShape = 'Alrauna.Amuse.Research.Editor.Census.CensusCollector:Collect () (in <machine-root>\project\Packages\com.alrauna.amuse.research\Editor\Census\CensusCollector.cs:9)'
            (ConvertTo-SafeLogLine $unityShape) |
                Should -Be '      frame: Alrauna.Amuse.Editor.Build.AlphaSeparationApply:Apply () in Packages/com.alrauna.amuse/Editor/Build/AlphaSeparationApply.cs:77'
            (ConvertTo-SafeLogLine $nunitShape) |
                Should -Be '      frame: at Alrauna.Amuse.Editor.Semantics.Poiyomi.PoiyomiFrontend.Answer () [0x00000] in Packages/com.alrauna.amuse/Editor/Semantics/Poiyomi/PoiyomiFrontend.cs:line 77'
            (ConvertTo-SafeLogLine $researchShape) |
                Should -Be '      frame: Alrauna.Amuse.Research.Editor.Census.CensusCollector:Collect () in Packages/com.alrauna.amuse.research/Editor/Census/CensusCollector.cs:9'
        }

        It 'AMessageWithAPackagePathIsNotAFrame' {
            # A plausible wrong implementation keeps every line that holds the
            # package path. Such a line would print the text before the path,
            # and that text can be a private name.
            $lines = @(
                'Start importing <machine-root>\project\Packages\com.alrauna.amuse\Tests\Editor\Fixtures\private marker beta.asset'
                'Loading avatar private marker gamma from <machine-root>\project\Packages\com.alrauna.amuse\Editor\Build\AlphaSeparationApply.cs:77'
                'private marker delta () (in <machine-root>\project\Packages\com.alrauna.amuse\Editor\Build\AlphaSeparationApply.cs)'
                'Alrauna.Amuse.Editor.Build.AlphaSeparationApply:Apply () (in <machine-root>\project\Packages\other.vendor\Editor\Build\AlphaSeparationApply.cs:77)'
                'Alrauna.Amuse.Editor.Build.AlphaSeparationApply:Apply () (in <machine-root>\project\com.alrauna.amuse\Editor\Build\AlphaSeparationApply.cs:77)'
                'UnityEngine.Debug:Log (object,UnityEngine.Object)'
                'Nadena.Dev.Ndmf.Pass:Run () [0x00000] in <machine-root>\AMUSE\Packages\nadena.dev.ndmf\Editor\Pass.cs:line 10'
                'Avatar private marker epsilon () (in <machine-root>\project\Packages\com.alrauna.amuse\Editor\Build\AlphaSeparationApply.cs:77)'
                ''
                'Refresh completed in 0.01 seconds'
            )
            foreach ($line in $lines) {
                (ConvertTo-SafeLogLine $line) | Should -Be ''
            }
        }

        It 'AnExceptionLineKeepsItsTypeAndDropsItsMessage' {
            (ConvertTo-SafeLogLine 'NullReferenceException: Object reference not set to an instance of the object private marker gamma') |
                Should -Be '      exception: NullReferenceException'
            (ConvertTo-SafeLogLine 'The type private marker alpha threw System.InvalidOperationException: at line 3') |
                Should -Be ''
        }

        It 'PrintsTheLastDistinctSafeLinesWithTheirCountsAndCountsTheRest' {
            $lines = @(
                'private marker alpha first'
                'Alrauna.Amuse.Editor.Build.AlphaSeparationApply:Apply () (in <machine-root>\project\Packages\com.alrauna.amuse\Editor\Build\AlphaSeparationApply.cs:77)'
                'Alrauna.Amuse.Editor.Build.AlphaSeparationApply:Apply () (in <machine-root>\project\Packages\com.alrauna.amuse\Editor\Build\AlphaSeparationApply.cs:77)'
                'NullReferenceException: private marker gamma'
                'Alrauna.Amuse.Editor.Build.AtlasPass:Run () (in <machine-root>\project\Packages\com.alrauna.amuse\Editor\Build\AtlasPass.cs:9)'
                'Alrauna.Amuse.Editor.Build.AlphaSeparationApply:Apply () (in <machine-root>\project\Packages\com.alrauna.amuse\Editor\Build\AlphaSeparationApply.cs:77)'
                'private marker alpha again'
            )
            $safe = Select-SafeLogLines $lines
            $safe.Lines | Should -HaveCount 3
            $safe.Lines[0] | Should -Be '      exception: NullReferenceException'
            $safe.Lines[1] | Should -Be '      frame: Alrauna.Amuse.Editor.Build.AtlasPass:Run () in Packages/com.alrauna.amuse/Editor/Build/AtlasPass.cs:9'
            $safe.Lines[2] | Should -Be '      frame: Alrauna.Amuse.Editor.Build.AlphaSeparationApply:Apply () in Packages/com.alrauna.amuse/Editor/Build/AlphaSeparationApply.cs:77 (3 times)'
            $safe.Read | Should -Be 7
            $safe.Safe | Should -Be 5
        }

        It 'AnOlderSafeLineIsCutWhenMoreThanTheMaximumAreDistinct' {
            $lines = foreach ($i in 1..20) {
                "Alrauna.Amuse.Editor.Build.Class${i}:Run () (in <machine-root>\project\Packages\com.alrauna.amuse\Editor\Build\File$i.cs:$i)"
            }
            $safe = Select-SafeLogLines $lines
            $safe.Lines | Should -HaveCount 12
            $safe.Lines[0] | Should -BeLike '*Class9:Run ()*File9.cs:9'
            $safe.Lines[11] | Should -BeLike '*Class20:Run ()*File20.cs:20'
            $safe.Safe | Should -Be 20
        }
    }

    Context 'Hang report' {
        BeforeAll {
            foreach ($name in 'Get-LogTail', 'Get-TestEvents', 'New-HangReport', 'Complete-TimedOutRun') {
                Get-Command $name -ErrorAction Stop | Out-Null
            }

            # The Editor start time of the fixtures, as a UTC date. The ##utp
            # lines below hold their times in milliseconds since the epoch.
            $runStartedUtc = [DateTimeOffset]::FromUnixTimeMilliseconds(1764518400000).UtcDateTime

            # A log tail in the shape that the Editor writes. The Unity Test
            # Framework writes one ##utp line per test start and per test end
            # when it gets -automated. The frames show the two stack shapes:
            # the Unity shape with "(in ...)" and the NUnit shape with "at ...
            # in ...". The last ##utp line is cut, because a kill can cut a
            # line. The machine part of every path is a made-up shape.
            $hangTailLines = @(
                'Refresh completed in 0.01 seconds'
                ''
                '##utp:{"type":"TestPlan","time":1764518400000,"version":2,"processId":321,"tests":["Alrauna.Amuse.Tests.Editor.Build.FirstTests.FinishesFast"]}'
                ''
                '##utp:{"type":"TestStatus","phase":"Begin","time":1764518401000,"version":2,"processId":321,"name":"Alrauna.Amuse.Tests.Editor.Build.FirstTests.FinishesFast","state":"Inconclusive"}'
                'The first test logged private marker alpha'
                'UnityEngine.Debug:Log (object,UnityEngine.Object)'
                'Alrauna.Amuse.Tests.Editor.Build.FirstTests:FinishesFast () (in <machine-root>\project\Packages\com.alrauna.amuse\Tests\Editor\Build\FirstTests.cs:20)'
                '##utp:{"type":"TestStatus","phase":"End","time":1764518402000,"version":2,"processId":321,"name":"Alrauna.Amuse.Tests.Editor.Build.FirstTests.FinishesFast","duration":500,"durationMicroseconds":500000,"message":null,"state":"Success","stackTrace":null,"fileName":"","lineNumber":0}'
                '##utp:{"type":"TestStatus","phase":"Begin","time":1764518500000,"version":2,"processId":321,"name":"Alrauna.Amuse.Tests.Editor.Build.SecondTests.HangsForever(True,False)","state":"Inconclusive"}'
                'Start importing <machine-root>\project\Packages\com.alrauna.amuse\Tests\Editor\Fixtures\private marker beta.asset'
                'NullReferenceException: Object reference not set to an instance of the object private marker gamma'
                'Alrauna.Amuse.Editor.Build.AlphaSeparationApply:Apply () (in <machine-root>\project\Packages\com.alrauna.amuse\Editor\Build\AlphaSeparationApply.cs:77)'
                'at Alrauna.Amuse.Editor.Build.AtlasPass.Run () [0x00000] in <machine-root>\project\Packages\com.alrauna.amuse\Editor\Build\AtlasPass.cs:line 12'
                '##utp:{"type":"TestStatus","phase":"Begin","time":1764518505000,"version":2,"processId":321,"name":"Alrauna.Amuse.Tests.Editor.Build.ThirdT'
            )
            $hangTail = @{ Lines = $hangTailLines; SizeBytes = 1320702464; WholeLog = $false; ReadError = '' }
        }

        It 'TestEventsReadTheBeginAndTheEndLinesAndIgnoreAllOtherLines' {
            $events = @(Get-TestEvents $hangTailLines)
            $events | Should -HaveCount 3
            ($events.Phase -join ',') | Should -Be 'Begin,End,Begin'
            $events[1].Name | Should -Be 'Alrauna.Amuse.Tests.Editor.Build.FirstTests.FinishesFast'
            $events[1].TimeMs | Should -Be 1764518402000
            $events[2].Name | Should -Be 'Alrauna.Amuse.Tests.Editor.Build.SecondTests.HangsForever(True,False)'
            $events[2].TimeMs | Should -Be 1764518500000
        }

        It 'TheReportNamesTheLastTestThatStartedAndDidNotEnd' {
            $report = New-HangReport $hangTail 75 $true $runStartedUtc
            $report[0] | Should -Be '- runtests: TIMEOUT. The Editor did not exit in 75 minutes.'
            $report | Should -Contain '  - Editor process gone after the kill: yes'
            $report | Should -Contain '  - Editor log: 1259 MB. The report read the last 15 lines.'
            $report | Should -Contain '  - last test start: Alrauna.Amuse.Tests.Editor.Build.SecondTests.HangsForever(True,False) (minute 1 of the run)'
            $report | Should -Contain '  - last test end: Alrauna.Amuse.Tests.Editor.Build.FirstTests.FinishesFast'
            $report | Should -Contain '  - tests that started and did not end: 1'
            $report | Should -Contain '    - open: Alrauna.Amuse.Tests.Editor.Build.SecondTests.HangsForever(True,False)'
        }

        It 'TheReportPrintsSafeLinesOnly' {
            $report = New-HangReport $hangTail 75 $true $runStartedUtc
            $report | Should -Contain '      frame: Alrauna.Amuse.Tests.Editor.Build.FirstTests:FinishesFast () in Packages/com.alrauna.amuse/Tests/Editor/Build/FirstTests.cs:20'
            $report | Should -Contain '      exception: NullReferenceException'
            $report | Should -Contain '      frame: Alrauna.Amuse.Editor.Build.AlphaSeparationApply:Apply () in Packages/com.alrauna.amuse/Editor/Build/AlphaSeparationApply.cs:77'
            $report | Should -Contain '      frame: at Alrauna.Amuse.Editor.Build.AtlasPass.Run () [0x00000] in Packages/com.alrauna.amuse/Editor/Build/AtlasPass.cs:line 12'
            $report | Should -Contain '  - log lines read: 15, printed as safe lines: 4, not printed: 11'
            # No raw log line, no machine path and no message text prints.
            $text = $report -join "`n"
            $text | Should -Not -Match 'marker|machine-root|Start importing|Object reference|UnityEngine|##utp|processId|Refresh completed|ThirdT'
            $text | Should -Not -Match '::'
        }

        It 'TheReportSaysWhenTheReadLinesHoldNoTestStartLine' {
            # A log without one test start line must not make the report
            # invent a test. The two safe facts still print.
            $tail = @{
                Lines = @(
                    'Refresh completed in 0.01 seconds'
                    'Alrauna.Amuse.Editor.Build.AlphaSeparationApply:Apply () (in <machine-root>\project\Packages\com.alrauna.amuse\Editor\Build\AlphaSeparationApply.cs:77)'
                )
                SizeBytes = 4096
                WholeLog = $true
                ReadError = ''
            }
            $report = New-HangReport $tail 55 $false $runStartedUtc
            $report | Should -Contain '  - Editor process gone after the kill: no'
            $report | Should -Contain '  - Editor log: 0 MB, 2 lines. The whole log was read.'
            $report | Should -Contain '  - the read lines hold no test start line'
            $report | Should -Contain '      frame: Alrauna.Amuse.Editor.Build.AlphaSeparationApply:Apply () in Packages/com.alrauna.amuse/Editor/Build/AlphaSeparationApply.cs:77'
            @($report | Where-Object { $_ -like '*open:*' -or $_ -like '*last test*' }) | Should -HaveCount 0
        }

        It 'TheReportNamesAReadErrorAndStillPrintsTheFacts' {
            $tail = @{ Lines = @(); SizeBytes = 0; WholeLog = $true; ReadError = 'IOException' }
            $report = New-HangReport $tail 75 $true $runStartedUtc
            $report[0] | Should -Be '- runtests: TIMEOUT. The Editor did not exit in 75 minutes.'
            $report | Should -Contain '  - Editor log: not readable. IOException'
            @($report | Where-Object { $_ -like '*last test*' -or $_ -like '*log lines read*' }) | Should -HaveCount 0
        }

        It 'TheArgumentsOfAnOpenTestAreRedacted' {
            $lines = @(
                '##utp:{"type":"TestStatus","phase":"Begin","time":1764518401000,"version":2,"processId":321,"name":"Alrauna.Amuse.Tests.Editor.Build.ParameterTests.Runs(user@example.com, zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz)","state":"Inconclusive"}'
            )
            $report = New-HangReport @{ Lines = $lines; SizeBytes = 300; WholeLog = $true; ReadError = '' } 75 $true $runStartedUtc
            $report | Should -Contain '    - open: Alrauna.Amuse.Tests.Editor.Build.ParameterTests.Runs(<email>, <token>)'
            ($report -join "`n") | Should -Not -Match 'example\.com|zzzzzz'
        }

        It 'TheLogTailHoldsTheLastLinesOnly' {
            $logPath = Write-FixtureFile 'tail.log' (1..10 | ForEach-Object { "line $_" })
            $tail = Get-LogTail $logPath 4
            $tail.Lines | Should -HaveCount 4
            $tail.Lines[0] | Should -Be 'line 7'
            $tail.Lines[3] | Should -Be 'line 10'
            $tail.WholeLog | Should -BeFalse
            $tail.SizeBytes | Should -Be (Get-Item -LiteralPath $logPath).Length
            $tail.ReadError | Should -Be ''
            $whole = Get-LogTail $logPath 50
            $whole.Lines | Should -HaveCount 10
            $whole.WholeLog | Should -BeTrue
        }

        It 'AMissingLogIsAReadErrorAndNotAThrow' {
            $tail = Get-LogTail (Join-Path $tempDir 'no-such-tail.log') 4
            @($tail.Lines).Count | Should -Be 0
            $tail.ReadError | Should -Be 'The log is missing.'
        }

        It 'ATimeoutPrintsTheReportAndFailsWithANamedError' {
            $logPath = Write-FixtureFile 'hang.log' $hangTailLines
            $printed = [System.Collections.Generic.List[string]]::new()
            Mock Say { param($text) $printed.Add([string]$text) }
            { Complete-TimedOutRun $logPath 75 $true $runStartedUtc } |
                Should -Throw 'The Unity Editor did not exit within 75 minutes. The test run timed out.'
            $printed[0] | Should -Be '- runtests: TIMEOUT. The Editor did not exit in 75 minutes.'
            $printed | Should -Contain '    - open: Alrauna.Amuse.Tests.Editor.Build.SecondTests.HangsForever(True,False)'
            (($printed -join "`n") -notmatch 'marker') | Should -BeTrue
        }

        It 'ATimeoutFailsWithTheNamedErrorAlsoWhenTheLogIsMissing' {
            Mock Say { }
            { Complete-TimedOutRun (Join-Path $tempDir 'no-such-hang.log') 75 $false $runStartedUtc } |
                Should -Throw '*did not exit within 75 minutes*'
        }
    }

    Context 'Opt-in gate variables' {
        BeforeAll {
            # The gate names of the runner, so a test can strip them
            # without a reference into the script under test.
            $gateNames = @('AMUSE_DAO_INTEGRATION', 'AMUSE_REAL_THRY_LOCK', 'AMUSE_PRODUCTION_ORDER_DISPATCH', 'AMUSE_REAL_LAC_PASS', 'AMUSE_POIYOMI_10_0_32')
        }

        It 'StripsThePatchGateUnlessExplicitlyRequestedAndRestoresIt' {
            $gate = 'AMUSE_POIYOMI_10_0_32'
            $original = [Environment]::GetEnvironmentVariable($gate)
            try {
                [Environment]::SetEnvironmentVariable($gate, 'inherited')
                $saved = Save-OptInGateVariables @()
                Test-Path "Env:\$gate" | Should -BeFalse
                Restore-OptInGateVariables $saved
                [Environment]::GetEnvironmentVariable($gate) | Should -Be 'inherited'
                $saved = Save-OptInGateVariables @($gate)
                [Environment]::GetEnvironmentVariable($gate) | Should -Be '1'
                Restore-OptInGateVariables $saved
            }
            finally {
                [Environment]::SetEnvironmentVariable($gate, ($original ?? [NullString]::Value))
            }
        }

        It 'RejectsANameOutsideTheAllowListWithANamedError' {
            { Save-OptInGateVariables @('AMUSE_NOT_A_GATE') } |
                Should -Throw "*Unknown opt-in name 'AMUSE_NOT_A_GATE'*"
        }

        It 'SetsTheListedGateToOneAndLeavesTheOthersUnset' {
            foreach ($gate in $gateNames) {
                [Environment]::SetEnvironmentVariable($gate, [NullString]::Value)
            }
            $saved = Save-OptInGateVariables @('AMUSE_REAL_THRY_LOCK')
            try {
                Test-Path 'Env:\AMUSE_REAL_THRY_LOCK' | Should -BeTrue
                [Environment]::GetEnvironmentVariable('AMUSE_REAL_THRY_LOCK') | Should -Be '1'
                Test-Path 'Env:\AMUSE_DAO_INTEGRATION' | Should -BeFalse
                Test-Path 'Env:\AMUSE_PRODUCTION_ORDER_DISPATCH' | Should -BeFalse
                Test-Path 'Env:\AMUSE_REAL_LAC_PASS' | Should -BeFalse
            }
            finally {
                Restore-OptInGateVariables $saved
            }
            # The caller had the gate unset, so the restore must remove the
            # name again. A plain emptiness check would accept a leftover
            # value of 1.
            Test-Path 'Env:\AMUSE_REAL_THRY_LOCK' | Should -BeFalse
        }

        It 'SavesTheCallerValuesAndRestoresThemAfterTheRun' {
            [Environment]::SetEnvironmentVariable('AMUSE_DAO_INTEGRATION', 'keep-me')
            try {
                $saved = Save-OptInGateVariables @()
                $saved['AMUSE_DAO_INTEGRATION'] | Should -Be 'keep-me'
                [Environment]::GetEnvironmentVariable('AMUSE_DAO_INTEGRATION') | Should -BeNullOrEmpty
                Restore-OptInGateVariables $saved
                [Environment]::GetEnvironmentVariable('AMUSE_DAO_INTEGRATION') | Should -Be 'keep-me'
            }
            finally {
                # The test set this value, so the test unsets it again. The
                # runner and the dev machine carry no gate names.
                [Environment]::SetEnvironmentVariable('AMUSE_DAO_INTEGRATION', $null)
            }
        }

        It 'RemovesAnOptInGateThatTheCallerNeverHadAndKeepsTheSavedValue' {
            [Environment]::SetEnvironmentVariable('AMUSE_DAO_INTEGRATION', 'keep-me')
            try {
                $saved = Save-OptInGateVariables @('AMUSE_REAL_THRY_LOCK')
                Restore-OptInGateVariables $saved
                # The caller never had the opt-in gate, so the restore must
                # remove the name. The caller value must come back.
                Test-Path 'Env:\AMUSE_REAL_THRY_LOCK' | Should -BeFalse
                Test-Path 'Env:\AMUSE_DAO_INTEGRATION' | Should -BeTrue
                [Environment]::GetEnvironmentVariable('AMUSE_DAO_INTEGRATION') | Should -Be 'keep-me'
            }
            finally {
                [Environment]::SetEnvironmentVariable('AMUSE_DAO_INTEGRATION', [NullString]::Value)
            }
        }
    }

    Context 'Workflow opt-in gates' {
        BeforeAll {
            # The workflows call the admin copy of run-tests.ps1. A silent
            # removal of a gate from a product step must turn these tests
            # red. The tests cut the step lines out of the workflow text.
            $releaseWorkflow = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../../.github/workflows/release.yml') -Raw
            $canaryWorkflow = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../../.github/workflows/canary.yml') -Raw

            # Returns the one run-tests.ps1 step line of the workflow that
            # names the assembly pattern. Zero or two lines are a defect.
            function Get-RunTestsLine([string]$workflowText, [string]$assemblyPattern) {
                $lines = @(
                    $workflowText -split "`n" |
                        Where-Object { $_ -match ('run-tests\.ps1.*' + $assemblyPattern) }
                )
                if ($lines.Count -ne 1) {
                    throw "Expected one run-tests.ps1 step line for '$assemblyPattern', found $($lines.Count)."
                }
                return $lines[0]
            }
        }

        It 'TheReleaseProductStepSetsOnlyTheRealLacPassGate' {
            $line = Get-RunTestsLine $releaseWorkflow 'Alrauna\.Amuse\.Tests\.Editor'
            $line | Should -Match '-OptIn'
            $line | Should -Match 'AMUSE_REAL_LAC_PASS'
            $line | Should -Not -Match 'AMUSE_REAL_THRY_LOCK'
            $line | Should -Not -Match 'AMUSE_DAO_INTEGRATION'
            $line | Should -Not -Match 'AMUSE_PRODUCTION_ORDER_DISPATCH'
        }

        It 'TheCanaryProductStepSetsAllFourGates' {
            $line = Get-RunTestsLine $canaryWorkflow 'Alrauna\.Amuse\.Tests\.Editor'
            $line | Should -Match '-OptIn'
            $line | Should -Match 'AMUSE_DAO_INTEGRATION'
            $line | Should -Match 'AMUSE_REAL_THRY_LOCK'
            $line | Should -Match 'AMUSE_PRODUCTION_ORDER_DISPATCH'
            $line | Should -Match 'AMUSE_REAL_LAC_PASS'
        }

        It 'TheResearchStepsSetNoGate' {
            Get-RunTestsLine $releaseWorkflow 'Alrauna\.Amuse\.Research\.Tests\.Editor' | Should -Not -Match '-OptIn'
            Get-RunTestsLine $canaryWorkflow 'Alrauna\.Amuse\.Research\.Tests\.Editor' | Should -Not -Match '-OptIn'
        }
    }

    Context 'Workflow time limits' {
        BeforeAll {
            # The product assembly held 4828 tests on 2026-11-30. A local
            # batch run with the CI arguments took 130 to 150 minutes of test
            # time. The canary of 2026-11-30 was killed at the earlier limit
            # of 75 minutes. A silent return to a limit that is too short
            # must turn these tests red. The tests cut the step blocks out of
            # the workflow text.
            $releaseLimitsText = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../../.github/workflows/release.yml') -Raw
            $canaryLimitsText = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../../.github/workflows/canary.yml') -Raw

            # Returns the text of one step, from its name up to the next
            # step. Zero or two steps are a defect.
            function Get-StepBlock([string]$workflowText, [string]$stepName) {
                $blocks = @([regex]::Split($workflowText, '(?m)^      - name: ') | Where-Object { $_.StartsWith($stepName) })
                if ($blocks.Count -ne 1) {
                    throw "Expected one step '$stepName', found $($blocks.Count)."
                }
                return $blocks[0]
            }

            # Returns the limit of the step in minutes.
            function Get-StepLimit([string]$stepBlock) {
                return [int][regex]::Match($stepBlock, '(?m)^\s+timeout-minutes: (\d+)\s*$').Groups[1].Value
            }

            # Returns the minutes that the step gives the Editor.
            function Get-EditorTimeout([string]$stepBlock) {
                return [int][regex]::Match($stepBlock, '-TimeoutMinutes (\d+)').Groups[1].Value
            }

            # Returns the limit of the licensed job in minutes.
            function Get-JobLimit([string]$workflowText) {
                return [int][regex]::Match($workflowText, '(?m)^    timeout-minutes: (\d+)\s*$').Groups[1].Value
            }
        }

        It 'TheCanaryProductStepHasRoomForTheSuite' {
            $step = Get-StepBlock $canaryLimitsText 'Run the product tests'
            Get-EditorTimeout $step | Should -Be 210
            Get-StepLimit $step | Should -Be 225
            Get-JobLimit $canaryLimitsText | Should -Be 360
        }

        It 'TheReleaseProductStepHasRoomForTheSuite' {
            $step = Get-StepBlock $releaseLimitsText 'Run the product tests'
            Get-EditorTimeout $step | Should -Be 210
            Get-StepLimit $step | Should -Be 225
            Get-JobLimit $releaseLimitsText | Should -Be 360
        }

        It 'TheProductStepLimitStaysAboveTheEditorTimeout' {
            # A step limit at or below the Editor timeout kills the script
            # before it can print the hang report.
            foreach ($workflowText in $canaryLimitsText, $releaseLimitsText) {
                $step = Get-StepBlock $workflowText 'Run the product tests'
                Get-StepLimit $step | Should -BeGreaterThan (Get-EditorTimeout $step)
            }
        }

        It 'TheResearchStepsKeepTheirLimits' {
            foreach ($workflowText in $canaryLimitsText, $releaseLimitsText) {
                $step = Get-StepBlock $workflowText 'Run the research tests'
                Get-EditorTimeout $step | Should -Be 55
                Get-StepLimit $step | Should -Be 60
            }
        }
    }
}
