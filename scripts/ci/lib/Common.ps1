# Common helpers for the CI scripts. Dot-source this file first. The file has
# no parameters and runs no code on load.
#
# Print rules of the gate: a script prints counters and redacted allowlisted
# lines only. It never prints a raw log, an email, a password or a serial.
# Every printed string that can hold text from a test, a vendor or the Editor
# passes through Redact first. A failed test also prints its own name and the
# frames of its stack trace, so a failure can be located. That text comes
# from our own source. It passes through Redact without the long token rule,
# because a name made of words is one long run of name characters.

# Writes a line to the console. When the step summary file is set, the line
# goes there too. Nothing is written when the variable is unset.
function Say([string]$text) {
    Write-Host $text
    if ($env:GITHUB_STEP_SUMMARY) { Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value $text }
}

# Last line of defense for the few lines that are printed. Two colons are split
# so that no printed line can act as a workflow command. Serial shapes, email
# addresses, GUID shapes, long hex runs and long token shapes are replaced.
# With -AllowLongTokens the long token rule does not run. Text that comes from
# our own source, such as a test name or a stack frame, needs that exception.
# Such a name is one long run of word characters, so the token rule would mask
# it whole. The serial, email, GUID and hex shapes still run, because no
# honest name holds them.
function Redact([string]$line, [switch]$AllowLongTokens) {
    $line = $line.Replace('::', ': :')
    $line = [regex]::Replace($line, '\b[A-Z0-9]{2}(-[A-Z0-9]{4}){4,5}\b', '<serial>')
    $line = [regex]::Replace($line, '[\w.+-]+@[\w-]+(\.[\w-]+)+', '<email>')
    $line = [regex]::Replace($line, '[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}', '<guid>')
    $line = [regex]::Replace($line, '[0-9a-fA-F]{24,}', '<hex>')
    if (-not $AllowLongTokens) {
        $line = [regex]::Replace($line, '[A-Za-z0-9+/=_-]{40,}', '<token>')
    }
    return $line
}

# Checks the Unity account values before any process starts. Both values are
# trimmed first. An empty value, an email outside the plain shape, or a
# password with a quote or whitespace stops the run. Returns the trimmed pair.
function Test-UnityCredential([string]$email, [string]$password) {
    $email = ([string]$email).Trim()
    $password = ([string]$password).Trim()
    if ([string]::IsNullOrWhiteSpace($email) -or [string]::IsNullOrWhiteSpace($password)) {
        throw 'The Unity account email or password is empty.'
    }
    if ($email -notmatch '^[A-Za-z0-9._+-]+@[A-Za-z0-9.-]+$') {
        throw 'The Unity account email has an unexpected shape.'
    }
    # A quote or a space would end the quoted argument early, so stop on those.
    if ($password -match '["\s]') {
        throw 'The Unity account password must not hold a quote or a space.'
    }
    return @{
        Email = $email
        Password = $password
    }
}

# Builds the argument string for the licensing client. The email and the
# password sit in double quotes. A backslash at the end of the password would
# escape the closing quote, so every trailing backslash is doubled.
function ConvertTo-LicensingArguments([string]$email, [string]$password) {
    $quotedPassword = [regex]::Replace($password, '(\\+)$', '$1$1')
    return "--activate-ulf --username `"$email`" --password `"$quotedPassword`" --include-personal"
}

# Reads a NUnit 3 result file. The root element is test-run. Returns the
# counters, the full names of the failed tests, the leaf names of the
# assembly suites without the .dll suffix, and the longest test cases. Unity
# can write the assembly suite name as a full path with forward or back
# separators, so only the part after the last separator stays. Throws when
# the file is missing.
function Read-NUnitResult([string]$xmlPath) {
    if (-not (Test-Path $xmlPath)) { throw 'The result file is missing.' }
    [xml]$xml = Get-Content -Path $xmlPath -Raw
    $run = $xml.'test-run'
    $failedNodes = @($xml.SelectNodes("//test-case[@result='Failed']"))
    $failed = @($failedNodes | ForEach-Object { $_.fullname })
    # The first two non-empty lines of each failure message, so a failed run
    # names the guard or assert that stopped the test.
    $messages = @($failedNodes | ForEach-Object {
        $text = ''
        $node = $_.SelectSingleNode('failure/message')
        if ($node) { $text = [string]$node.InnerText }
        (@($text -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -First 2) -join ' | ')
    })
    # The raw stack trace text of each failed test. The frame filter reads it.
    # A failed test without a stack trace gets empty text.
    $stackTraces = @($failedNodes | ForEach-Object {
        $node = $_.SelectSingleNode('failure/stack-trace')
        $(if ($node) { [string]$node.InnerText } else { '' })
    })
    $assemblies = @($xml.SelectNodes("//test-suite[@type='Assembly']") | ForEach-Object {
        (([string]$_.name) -replace '^.*[/\\]', '') -replace '\.dll$', ''
    })
    # The full name and the reason text of every skipped test. The skip check
    # reads them. A skipped test without a reason gets an empty reason.
    $skips = @($xml.SelectNodes("//test-case[@result='Skipped']") | ForEach-Object {
        $node = $_.SelectSingleNode('reason/message')
        [pscustomobject]@{
            Name = [string]$_.fullname
            Reason = $(if ($node) { [string]$node.InnerText } else { '' })
        }
    })
    # The longest test cases of the run, at most ten, the longest first. They
    # show where the time of a run went, also on a green run. A case whose
    # duration does not parse as a number is left out. It does not count as
    # zero. GetAttribute gives empty text for a missing attribute, so a case
    # without a duration does not throw under strict mode.
    $timed = [System.Collections.Generic.List[object]]::new()
    foreach ($node in $xml.SelectNodes('//test-case')) {
        $seconds = 0.0
        if ([double]::TryParse($node.GetAttribute('duration'), [Globalization.NumberStyles]::Float,
                [Globalization.CultureInfo]::InvariantCulture, [ref]$seconds)) {
            $timed.Add([pscustomobject]@{ Name = $node.GetAttribute('fullname'); Seconds = $seconds })
        }
    }
    $longest = @($timed | Sort-Object -Property Seconds -Descending -Stable | Select-Object -First 10)
    return [pscustomobject]@{
        Total = [int]$run.total
        Passed = [int]$run.passed
        Failed = [int]$run.failed
        Skipped = [int]$run.skipped
        Inconclusive = [int]$run.inconclusive
        FailedNames = $failed
        FailedMessages = $messages
        FailedStackTraces = $stackTraces
        Skips = $skips
        Assemblies = $assemblies
        Longest = $longest
    }
}

# Checks every skipped test of a run. The gate helper in the tests skips with
# a message that starts with "The opt-in variable NAME is not set to 1." In a
# CI run, that is the only skip that may happen. The checks:
# - The reader must find as many skipped tests as the run counts. A reader
#   that finds none while the run counts some is inert, and it proves nothing.
# - A skip for a gate that -OptIn set means the variable never reached the
#   test. The run proved nothing for that gate.
# - Any other skip reason fails. A vendor-absent skip means an install broke
#   and the test did not run. An unknown reason means a new kind of skip that
#   nobody has reviewed. An empty reason cannot be reviewed.
# The messages carry the gate name or the reason text that the test author
# wrote. They never carry a test name or a value from the environment. The
# function prints one line with the skip count for each unset gate.
function Assert-SkipsAreKnown($result, [string[]]$optIn) {
    $skips = @($result.Skips)
    if ($skips.Count -ne $result.Skipped) {
        throw "The reader found $($skips.Count) skipped tests, but the run counts $($result.Skipped)."
    }
    $unsetGates = @{}
    foreach ($skip in $skips) {
        if ($skip.Reason -notmatch '^The opt-in variable (\w+) is not set to 1\.') {
            $text = $skip.Reason.Trim()
            if ($text.Length -gt 200) { $text = $text.Substring(0, 200) + '...' }
            throw (Redact "A test skipped for a reason that no gate explains: $text")
        }
        $gate = $Matches[1]
        if (@($optIn) -contains $gate) { throw "A test skipped for a gate that the run set: $gate" }
        $unsetGates[$gate] = 1 + [int]$unsetGates[$gate]
    }
    foreach ($gate in ($unsetGates.Keys | Sort-Object)) {
        Say "- skipped for the unset gate ${gate}: $($unsetGates[$gate])"
    }
}

# Protects one test name before it prints. The name comes from our own
# source, so it prints whole and the reader can see which test it is. The
# long token rule is off for it, but the serial, email, GUID and hex shapes
# still run, and a double colon still can not act as a workflow command. A
# parameterized test carries its argument values in the name. Those values
# can come from vendor data or the environment, so the part from the first
# opening bracket passes through Redact in full. Pure helper, so the tests
# can check every shape without an Editor.
function Protect-TestName([string]$fullName) {
    $name = $fullName.Replace('::', ': :')
    $argumentStart = $name.IndexOf('(')
    if ($argumentStart -ge 0) {
        $name = $name.Substring(0, $argumentStart) + (Redact $name.Substring($argumentStart))
    }
    return Redact $name -AllowLongTokens
}

# Builds the printed line for one failed test. The name goes through
# Protect-TestName.
function Format-FailedTestLine([string]$fullName) {
    return "  - FAILED $(Protect-TestName $fullName)"
}

# Builds the printed line for the message of one failed test. The text is cut
# to 300 characters and passes through Redact like the name line.
function Format-FailedMessageLine([string]$message) {
    $text = $message.Trim()
    if ($text.Length -gt 300) { $text = $text.Substring(0, 300) + '...' }
    return Redact "      message: $text"
}

# Builds the printed line with the Editor log facts of one failed test. The
# window is the time from the test start line to the test end line. Inside
# it, the line counts the asset refreshes, their time, the longest refresh
# with its cause, and the domain reloads. So a failed test that waited on
# the asset pipeline or on a script reload shows it. The line holds only
# numbers and the cause name that Unity writes. It passes through Redact
# like the message line. Pure helper, so the tests can check every shape
# without an Editor.
function Format-LogWindowLine($windows, [string]$fullName) {
    $w = $windows[$fullName]
    if ($null -eq $w) { return '      log window: no test start line in the Editor log' }
    $invariant = [Globalization.CultureInfo]::InvariantCulture
    if ($w.EndMs -eq 0) { $window = 'no end line' }
    elseif ($w.StartMs -gt 0 -and $w.EndMs -ge $w.StartMs) { $window = "$((($w.EndMs - $w.StartMs) / 1000).ToString('F1', $invariant)) s" }
    else { $window = 'no time' }
    $refresh = ([double]$w.RefreshSeconds).ToString('F1', $invariant)
    $longest = ''
    if ($w.Refreshes -gt 0) {
        $longest = ", longest $(([double]$w.LongestRefreshSeconds).ToString('F1', $invariant)) s by $($w.LongestRefreshBy)"
    }
    return Redact "      log window: $window, asset refreshes $($w.Refreshes) taking $refresh s$longest, domain reloads $($w.DomainReloads)"
}

# Builds the printed frame lines of one failed test. A frame only helps when
# it points into our own code, so a frame outside the AMUSE packages is
# dropped. The product package and the research package both count. The part
# of the path before the package folder is cut, so the printed frame carries
# no machine path. By default at most eight frames print, so a deep stack
# stays short. A frame passes through Redact without the long token rule,
# because a method name is one long run of word characters.
function Format-FailedStackTrace([string]$stackTrace, [int]$maxFrames = 8) {
    $frames = @()
    foreach ($line in ($stackTrace -split "`r?`n")) {
        $trimmed = $line.Trim()
        $match = [regex]::Match($trimmed, 'Packages[/\\]com\.alrauna\.amuse(?:\.research)?\b.*$')
        if (-not $match.Success) { continue }
        $relative = $match.Value.Replace('\', '/')
        # The path part follows a marker such as " in " or " (at ". Cut the
        # text from the first marker on, so the machine part of the path goes
        # away and the method part of the frame stays.
        $prefix = [regex]::Replace($trimmed.Substring(0, $match.Index), '(\bin\s+|\(at\s).*$', '$1')
        $frames += Redact "      frame: $prefix$relative" -AllowLongTokens
        if (@($frames).Count -ge $maxFrames) { break }
    }
    return @($frames)
}

# Turns one Editor log line into a line that is safe to print, or into an
# empty string when the line is not safe. The rules are the rules of
# Select-SafeLogLines. This function sends one line through them. Pure
# helper, so the tests can check every line without an Editor.
function ConvertTo-SafeLogLine([string]$line) {
    $safe = Select-SafeLogLines @($line)
    if (@($safe.Lines).Count -lt 1) { return '' }
    return @($safe.Lines)[0]
}

# Reduces the lines of a log tail to the safe lines that print. The Editor
# log holds machine paths, user names, host names and text from tests and
# vendors. So a line prints only when the whole line has one of two shapes:
# - A stack frame into the AMUSE packages. The line is a method call, then
#   " in " or "(in ", then a path into Packages/com.alrauna.amuse or into
#   Packages/com.alrauna.amuse.research, then a line number. Only the method
#   and the package path print. The method is one ASCII name without a
#   space, so a message with words can not pass as a frame. This holds also
#   when the message holds a package path.
# - The first line of an exception, such as "NullReferenceException: ...".
#   Only the type name prints.
# Each distinct safe line prints once, with the number of its occurrences.
# So a line that repeats in a loop does not fill the report. At most
# MaxLines distinct safe lines print, and they are the latest ones. The
# other lines are counted only. The printed lines pass through Redact
# without the long token rule, like a frame of a failed test. Returns the
# printed lines, the number of lines that were read, and the number of safe
# lines in them. The loop uses the -match operator, no string method, no
# function call and no Redact. One string method call costs about 50 times
# more than one -match on pwsh 7.7, a log tail has many lines, and Redact
# runs only on the lines that print. Pure helper, so the tests can check
# every line without an Editor.
function Select-SafeLogLines([string[]]$lines, [int]$maxLines = 12) {
    # The method part holds the characters of a C# name and of a name that
    # the compiler makes: dots, colons, backticks, angle brackets and plus
    # signs. The file part is a C# file inside one AMUSE package with a line
    # number.
    $framePattern = '^\s*(?<method>(?:at\s+)?[A-Za-z_][A-Za-z0-9_.:`<>+]*\s*\([^()]*\)(?:\s*\[0x[0-9a-fA-F]+\])?)\s*[\( ]in\s+(?:.*[/\\])?(?<file>Packages[/\\]com\.alrauna\.amuse(?:\.research)?[/\\][A-Za-z0-9_./\\ +-]+?\.cs:(?:line )?\d+)\)?\s*$'
    $exceptionPattern = '^\s*(?<type>[A-Z][A-Za-z0-9_]*Exception)\s*:'
    # Ordinal tables, because two frames that differ only in case are two
    # frames.
    $counts = [hashtable]::new([StringComparer]::Ordinal)
    $lastSeen = [hashtable]::new([StringComparer]::Ordinal)
    $read = 0
    $safe = 0
    foreach ($line in $lines) {
        $read++
        if ($line -match $framePattern) { $text = "      frame: $($Matches.method) in $($Matches.file)" }
        elseif ($line -match $exceptionPattern) { $text = "      exception: $($Matches.type)" }
        else { continue }
        $safe++
        $counts[$text] = 1 + [int]$counts[$text]
        $lastSeen[$text] = $read
    }
    $latest = @($lastSeen.Keys | Sort-Object { $lastSeen[$_] } | Select-Object -Last $maxLines)
    $printed = @(foreach ($raw in $latest) {
        # The backslashes of the path become slashes, like in a frame of a
        # failed test.
        $text = Redact ($raw -replace '\\', '/') -AllowLongTokens
        if ($counts[$raw] -gt 1) { "$text ($($counts[$raw]) times)" } else { $text }
    })
    return @{ Lines = $printed; Read = $read; Safe = $safe }
}

# Fails closed on a run that proves nothing. Zero tests, an assembly whose
# leaf name is not in the result file, any failed test, any inconclusive
# test, zero passed tests, or a non-zero unity test exit code stops the run.
function Assert-TestRun($result, [string]$assembly, [int]$testExit) {
    if ($result.Total -lt 1) { throw 'The test run has zero tests.' }
    if (@($result.Assemblies) -notcontains $assembly) { throw "The assembly is not in the result file: $assembly" }
    if ($result.Failed -gt 0) { throw "The test run has failed tests: $($result.Failed)" }
    if ($result.Inconclusive -gt 0) { throw "The test run has inconclusive tests: $($result.Inconclusive)" }
    if ($result.Passed -lt 1) { throw 'The test run has no passed test.' }
    if ($testExit -ne 0) { throw "The unity test exit code was not zero: $testExit" }
}

# Counts the allowlisted shapes of one Unity log without printing the log.
# The regexes are the exact regexes of the spike runs. The lines about
# licensing count on their own. A licensing client signature line of the
# benign kind holds none of the shader or compile shapes, so it never counts
# there. The function throws when the log is missing, because a run without
# a log proves nothing.
#
# The same pass also collects the facts of each test window. A window starts
# at the ##utp start line of a test and ends at its end line. Inside it, the
# pass counts the asset refreshes with their time and their longest cause,
# and the domain reloads. The key of the Windows table is the full name of
# the test. A later start line of the same name replaces its window. A line
# outside every window counts in no window. The id of a refresh is never
# kept. The line shapes are the shapes of a Unity 6000.0.67f1 Editor log of
# 2026-12-09.
#
# The function reads the log in one streaming pass. Get-Content hands out the
# lines in blocks, and one loop counts every shape. The log is never loaded
# whole. The earlier code loaded the whole log and then ran three more passes
# over it. That cost about 30 microseconds per line, so a finished product
# run paid 5 to 10 minutes for its counts. The reader stays Get-Content, so
# the encodings, the line ends, the file sharing and the error cases are the
# same as before. The loop is the pipeline and not a foreach statement over
# the output, because such a statement collects the whole output first. The
# loop uses the -match operator and no string method, because one string
# method call costs about 50 times more on pwsh 7.7.
#
# A shader error line inside the window of a test on the list of
# Get-ExpectedShaderErrorTests counts as ExpectedShader and not as Shader.
# Every other shader error line counts as Shader. A compile error line always
# counts as Compile. The list check runs only on shader error lines.
function Get-LogFacts([string]$logPath) {
    if (-not (Test-Path -LiteralPath $logPath)) { throw 'The Unity log is missing.' }
    $shader = 0
    $expectedShader = 0
    $compile = 0
    $licensing = 0
    $windows = [hashtable]::new([StringComparer]::Ordinal)
    $current = $null
    $currentName = $null
    $refreshPattern = '^Asset Pipeline Refresh \(id=[0-9a-fA-F]+\): Total: (?<seconds>[0-9]+(?:\.[0-9]+)?) seconds - Initiated by (?<by>\S+)'
    # A window name matches a list entry when it equals the entry, or the
    # entry and then a parameter list that starts with an opening bracket.
    $expectedShaderPattern = '^(?:' + ((Get-ExpectedShaderErrorTests | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')(?:\(.*)?$'
    $invariant = [Globalization.CultureInfo]::InvariantCulture
    Get-Content -LiteralPath $logPath -ReadCount 10000 | ForEach-Object {
        foreach ($line in $_) {
            # A ##utp line is never a shader error line, so $currentName
            # holds the window of this line.
            if ($line -match 'Shader error in') {
                if ($null -ne $currentName -and $currentName -cmatch $expectedShaderPattern) { $expectedShader++ }
                else { $shader++ }
            }
            if ($line -match 'error CS\d+|Scripts have compiler errors|Compilation failed') { $compile++ }
            if ($line -match 'icens') { $licensing++ }
            # Most lines stop here, so the window facts cost one more match
            # per line.
            if ($line -notmatch '^(?:##utp:|Asset Pipeline Refresh |Begin MonoManager ReloadAssembly)') { continue }
            if ($line -match '^##utp:') {
                foreach ($testEvent in @(Get-TestEvents @($line))) {
                    if ($testEvent.Phase -eq 'Begin') {
                        $current = [pscustomobject]@{
                            StartMs = $testEvent.TimeMs; EndMs = 0L; Refreshes = 0; RefreshSeconds = 0.0
                            LongestRefreshSeconds = 0.0; LongestRefreshBy = ''; DomainReloads = 0
                        }
                        $windows[$testEvent.Name] = $current
                        $currentName = $testEvent.Name
                    }
                    elseif ($null -ne $current -and $testEvent.Name -ceq $currentName) {
                        $current.EndMs = $testEvent.TimeMs
                        $current = $null
                        $currentName = $null
                    }
                }
                continue
            }
            if ($null -eq $current) { continue }
            if ($line -match $refreshPattern) {
                $seconds = [double]::Parse($Matches.seconds, $invariant)
                $current.Refreshes++
                $current.RefreshSeconds += $seconds
                if ($seconds -gt $current.LongestRefreshSeconds) {
                    $current.LongestRefreshSeconds = $seconds
                    $current.LongestRefreshBy = $Matches.by
                }
            }
            elseif ($line -match '^Begin MonoManager ReloadAssembly') { $current.DomainReloads++ }
        }
    }
    return @{
        Shader = $shader
        ExpectedShader = $expectedShader
        Compile = $compile
        Licensing = $licensing
        Windows = $windows
    }
}

# The full names of the tests that compile a broken shader on purpose. Unity
# logs the compile errors of such a shader, so Get-LogFacts counts those lines
# as expected. MergeShaderStoreTests.AShaderWithCompileErrorsThrows proves
# that the merge shader store refuses a broken shader. Add an entry only for
# a test that must compile a broken shader on purpose.
function Get-ExpectedShaderErrorTests {
    return @(
        'Alrauna.Amuse.Tests.Editor.Build.MergeShaderStoreTests.AShaderWithCompileErrorsThrows'
    )
}

# Reads the last lines of one Unity log without reading the whole file. A
# pass over the whole log, as Get-LogFacts makes it, grows with the log, and
# the log of a hang is large. So a timed-out run reads only this tail. The
# time of the read grows with LineCount and not with the log.
# Returns the lines, the size of the log in bytes, a flag that is true when
# the log is shorter than the window, and a ReadError text. A missing log or
# a log that can not be opened gives no lines and a ReadError text. The
# function does not throw then, because the run failed already.
function Get-LogTail([string]$logPath, [int]$lineCount) {
    if (-not (Test-Path -LiteralPath $logPath)) {
        return @{ Lines = @(); SizeBytes = 0; WholeLog = $true; ReadError = 'The log is missing.' }
    }
    try {
        $size = (Get-Item -LiteralPath $logPath).Length
        $lines = @(Get-Content -LiteralPath $logPath -Tail $lineCount -ErrorAction Stop)
    }
    catch [IO.IOException], [UnauthorizedAccessException] {
        # Only the type of the error prints. Its message holds the path.
        return @{ Lines = @(); SizeBytes = 0; WholeLog = $true; ReadError = $_.Exception.GetType().Name }
    }
    return @{ Lines = $lines; SizeBytes = $size; WholeLog = ($lines.Count -lt $lineCount); ReadError = '' }
}

# Prints the counters, the longest tests, the failed test names, the
# messages, the stack frames and the log window facts of one run and then
# fails closed. The longest tests come from the result file. The log window
# facts come from Get-LogFacts. The counters and the failure details print
# before every check, so a failed run still reports its numbers and names the
# place of each failure. The log check runs after the run checks, so shader
# and compile errors fail the run even when every test passed. A missing
# result file, zero tests, a missing assembly, a failed test, an inconclusive
# test or a non-zero unity test exit code stops the run through
# Assert-TestRun. The skip audit runs even when Assert-TestRun throws, so a
# red run still audits every skip and prints the count for each unset gate.
# A skip that the gates of the run do not explain stops the run through
# Assert-SkipsAreKnown.
function Complete-TestRun([string]$xmlPath, [string]$assembly, [int]$testExit, $logFacts, [string[]]$optIn = @()) {
    $result = Read-NUnitResult $xmlPath
    Say "- tests: total $($result.Total), passed $($result.Passed), failed $($result.Failed), skipped $($result.Skipped), inconclusive $($result.Inconclusive)"
    $longest = @($result.Longest)
    if ($longest.Count -lt 1) { Say '- longest tests: no test case holds a duration' }
    else {
        Say '- longest tests:'
        $invariant = [Globalization.CultureInfo]::InvariantCulture
        foreach ($case in $longest) { Say "  - $($case.Seconds.ToString('F1', $invariant)) s $(Protect-TestName $case.Name)" }
    }
    $names = @($result.FailedNames)
    $messages = @($result.FailedMessages)
    $stacks = @($result.FailedStackTraces)
    for ($i = 0; $i -lt [Math]::Min($names.Count, 40); $i++) {
        Say (Format-FailedTestLine $names[$i])
        if ($i -lt $messages.Count -and $messages[$i]) { Say (Format-FailedMessageLine $messages[$i]) }
        if ($i -lt $stacks.Count -and $stacks[$i]) {
            $frames = @(Format-FailedStackTrace $stacks[$i])
            if ($frames.Count -lt 1) { Say '      frame: none inside the AMUSE packages' }
            foreach ($frame in $frames) { Say $frame }
        }
        Say (Format-LogWindowLine $logFacts['Windows'] $names[$i])
    }
    try {
        Assert-TestRun $result $assembly $testExit
    }
    finally {
        # A throw inside a finally replaces the first error. So a red run
        # with an unexplained skip fails with the skip reason. A red run with
        # only gate skips fails with the failed tests reason. Either way the
        # run fails, and the audit always ran.
        Assert-SkipsAreKnown $result $optIn
    }
    if ($logFacts.Shader -gt 0 -or $logFacts.Compile -gt 0) { throw 'The log holds shader or compile errors.' }
}

# Reads the test start and the test end events out of Editor log lines. The
# Unity Test Framework writes one line per event when the Editor command
# line holds -automated and -runTests. The line is "##utp:" and then a JSON
# object. A test start has the phase Begin. A test end has the phase End.
# NUnit reports the start of a test case before its set-up, its method and
# its tear-down, and its end after them. The name is the full name of the
# test, the same name that the result file holds. Every other line is
# ignored. A line that is not complete JSON is ignored too, because a kill
# can cut the last line. Returns one object per event in the order of the
# log, with Phase, Name and TimeMs. TimeMs is the time of the event in
# milliseconds since the epoch, or 0 when the line holds no time. Pure
# helper, so the tests can check every event without an Editor.
function Get-TestEvents([string[]]$lines) {
    $events = [System.Collections.Generic.List[object]]::new()
    foreach ($line in $lines) {
        if ($line -notmatch '^##utp:\{.*\}\s*$') { continue }
        try {
            $message = ConvertFrom-Json -InputObject $line.Trim().Substring(6) -AsHashtable -ErrorAction Stop
        }
        catch [ArgumentException] { continue }
        if ($message['type'] -ne 'TestStatus') { continue }
        $phase = [string]$message['phase']
        if ($phase -ne 'Begin' -and $phase -ne 'End') { continue }
        $time = 0L
        if ($message['time']) { $time = [long]$message['time'] }
        $events.Add([pscustomobject]@{ Phase = $phase; Name = [string]$message['name']; TimeMs = $time })
    }
    return $events.ToArray()
}

# Builds the lines of the hang report of a timed-out run. The report names
# the last test that started and did not end, when the read lines hold its
# start line. The report also names the last test that ended. So a hang
# between two tests, for example in the set-up of a fixture, still shows
# its place. The names go through Protect-TestName. The log tail prints only
# through Select-SafeLogLines. The other lines are counted only. The
# function prints nothing. Pure helper, so the tests can check every line
# without an Editor.
function New-HangReport($tail, [int]$timeoutMinutes, [bool]$stopped, [DateTime]$runStartedUtc) {
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("- runtests: TIMEOUT. The Editor did not exit in $timeoutMinutes minutes.")
    $lines.Add("  - Editor process gone after the kill: $(if ($stopped) { 'yes' } else { 'no' })")
    if ($tail.ReadError) {
        $lines.Add("  - Editor log: not readable. $(Redact $tail.ReadError)")
        return $lines.ToArray()
    }
    $read = @($tail.Lines)
    $sizeMb = [long][Math]::Floor($tail.SizeBytes / 1MB)
    if ($tail.WholeLog) { $lines.Add("  - Editor log: $sizeMb MB, $($read.Count) lines. The whole log was read.") }
    else { $lines.Add("  - Editor log: $sizeMb MB. The report read the last $($read.Count) lines.") }
    $open = [System.Collections.Generic.List[string]]::new()
    $lastStart = $null
    $lastStartTime = 0L
    $lastEnd = $null
    foreach ($event in @(Get-TestEvents $read)) {
        if ($event.Phase -eq 'Begin') {
            $open.Add($event.Name)
            $lastStart = $event.Name
            $lastStartTime = $event.TimeMs
        }
        else {
            $null = $open.Remove($event.Name)
            $lastEnd = $event.Name
        }
    }
    if ($null -eq $lastStart) {
        $lines.Add('  - the read lines hold no test start line')
    }
    else {
        $minute = ''
        if ($lastStartTime -gt 0) {
            $startedMs = [DateTimeOffset]::new($runStartedUtc).ToUnixTimeMilliseconds()
            $minutes = [int][Math]::Max(0, [Math]::Floor(($lastStartTime - $startedMs) / 60000))
            $minute = " (minute $minutes of the run)"
        }
        $lines.Add("  - last test start: $(Protect-TestName $lastStart)$minute")
        if ($null -ne $lastEnd) { $lines.Add("  - last test end: $(Protect-TestName $lastEnd)") }
        $lines.Add("  - tests that started and did not end: $($open.Count)")
        foreach ($name in $open) { $lines.Add("    - open: $(Protect-TestName $name)") }
    }
    $safe = Select-SafeLogLines $read
    foreach ($text in $safe.Lines) { $lines.Add($text) }
    $lines.Add("  - log lines read: $($safe.Read), printed as safe lines: $(@($safe.Lines).Count), not printed: $($safe.Read - $safe.Safe)")
    return $lines.ToArray()
}

# Prints the hang report of a timed-out run and then fails with a named
# error. The function always throws. So no code after it runs, and the
# whole-log read of Get-LogFacts never runs on the log of a hang. The report
# reads only the last TailLines lines of the log.
function Complete-TimedOutRun([string]$logPath, [int]$timeoutMinutes, [bool]$stopped, [DateTime]$runStartedUtc, [int]$tailLines = 200000) {
    $tail = Get-LogTail $logPath $tailLines
    foreach ($line in (New-HangReport $tail $timeoutMinutes $stopped $runStartedUtc)) { Say $line }
    throw "The Unity Editor did not exit within $timeoutMinutes minutes. The test run timed out."
}

# Says whether an error is a short network fault that can pass on its own.
# These count: an HTTP 408, 429 or 5xx answer, a request that never got an
# answer, a timeout, and a broken connection. An HTTP 4xx answer and every
# other error do not count, so a bad hash or a missing file fails at once.
# The test walks the inner exceptions and matches by type name.
function Test-TransientFault($errorRecord) {
    $ex = $errorRecord.Exception
    while ($ex) {
        $typeName = $ex.GetType().Name
        if ($typeName -eq 'HttpResponseException') {
            $status = [int]$ex.Response.StatusCode
            return ($status -eq 408 -or $status -eq 429 -or $status -ge 500)
        }
        if ($typeName -in @('HttpRequestException', 'TaskCanceledException', 'SocketException', 'IOException')) { return $true }
        $ex = $ex.InnerException
    }
    return $false
}

# Runs a script block. A transient fault runs it again after a pause, up to
# MaxAttempts runs in all. Any other error, and the last transient fault,
# throw at once. Each retry prints one line with the HTTP status or the
# exception type, never the message. Use it only for a step that is safe to
# repeat, such as a download whose hash is checked afterward.
function Invoke-WithRetry([scriptblock]$Action, [int]$MaxAttempts = 3, [int[]]$DelaySeconds = @(5, 20)) {
    for ($attempt = 1; ; $attempt++) {
        try { return (& $Action) }
        catch {
            if ($attempt -ge $MaxAttempts -or -not (Test-TransientFault $_)) { throw }
            $delay = $DelaySeconds[[Math]::Min($attempt - 1, $DelaySeconds.Count - 1)]
            $ex = $_.Exception
            $what = if ($ex.GetType().Name -eq 'HttpResponseException') { "HTTP $([int]$ex.Response.StatusCode)" } else { $ex.GetType().Name }
            Say (Redact "Transient fault ($what). Run $($attempt + 1) of $MaxAttempts starts in $delay s.")
            Start-Sleep -Seconds $delay
        }
    }
}

# Listing helpers shared by install-packages.ps1, resolve-canary.ps1 and
# new-lock.ps1. One copy, so every script retries the same way.

# Downloads one listing. Some listings start with a byte order mark.
# Invoke-RestMethod would then return a string, so the raw body is decoded
# first. A transient fault runs the download again.
function Get-Json([string]$uri) {
    $body = (Invoke-WithRetry { Invoke-WebRequest -Uri $uri }).Content
    if ($body -is [byte[]]) { $body = [Text.Encoding]::UTF8.GetString($body) }
    return ([string]$body).TrimStart([char]0xFEFF) | ConvertFrom-Json
}

# Returns the entry of one package version in a listing, or null when the
# name or the version is not in the listing.
function Resolve-ListingEntry($listing, [string]$name, [string]$version) {
    $packagesProperty = $listing.PSObject.Properties['packages']
    if (-not $packagesProperty) { return $null }
    $packageProperty = $packagesProperty.Value.PSObject.Properties[$name]
    if (-not $packageProperty) { return $null }
    $versionsProperty = $packageProperty.Value.PSObject.Properties['versions']
    if (-not $versionsProperty) { return $null }
    $versionProperty = $versionsProperty.Value.PSObject.Properties[$version]
    if (-not $versionProperty) { return $null }
    return $versionProperty.Value
}

# Same as Resolve-ListingEntry but stops the job when the entry is missing.
# The message names the package so a vendor regression is easy to see. The
# message can hold vendor text, so it passes through Redact.
function Get-ListingEntryOrThrow($listing, [string]$name, [string]$version) {
    $entry = Resolve-ListingEntry $listing $name $version
    if (-not $entry) { throw (Redact "$name $version is not in its own named listing.") }
    return $entry
}

# Returns the source key that sources.json names for one package. Stops when
# no key is named, so an unknown package can never pick a random listing.
function Get-PackageSourceKey([string]$name, $sources) {
    $property = $sources.packages.PSObject.Properties[$name]
    if (-not $property) { throw (Redact "No source key is named for the package: $name") }
    return [string]$property.Value
}

# Returns the listing of one source key. Listings are downloaded once and
# cached in the hashtable that the caller holds.
function Get-ListingFromCache([string]$key, $sources, $cache) {
    if (-not $cache.ContainsKey($key)) {
        $urlProperty = $sources.sources.PSObject.Properties[$key]
        if (-not $urlProperty) { throw (Redact "No listing url is named for the source key: $key") }
        $cache[$key] = Get-Json ([string]$urlProperty.Value)
    }
    return $cache[$key]
}
