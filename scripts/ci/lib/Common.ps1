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
# counters, the full names of the failed tests, and the leaf names of the
# assembly suites without the .dll suffix. Unity can write the assembly
# suite name as a full path with forward or back separators, so only the
# part after the last separator stays. Throws when the file is missing.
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

# Builds the printed line for one failed test. The name comes from our own
# source, so it prints whole and the reader can see which test failed. The
# long token rule is off for it, but the serial, email, GUID and hex shapes
# still run, and a double colon still can not act as a workflow command. A
# parameterized test carries its argument values in the name. Those values
# can come from vendor data or the environment, so the part from the first
# opening bracket passes through Redact in full.
function Format-FailedTestLine([string]$fullName) {
    $name = $fullName.Replace('::', ': :')
    $argumentStart = $name.IndexOf('(')
    if ($argumentStart -ge 0) {
        $name = $name.Substring(0, $argumentStart) + (Redact $name.Substring($argumentStart))
    }
    return Redact "  - FAILED $name" -AllowLongTokens
}

# Builds the printed line for the message of one failed test. The text is cut
# to 300 characters and passes through Redact like the name line.
function Format-FailedMessageLine([string]$message) {
    $text = $message.Trim()
    if ($text.Length -gt 300) { $text = $text.Substring(0, 300) + '...' }
    return Redact "      message: $text"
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

# Fails closed on a run that proves nothing. Zero tests, an assembly whose
# leaf name is not in the result file, any failed test, any inconclusive
# test, zero passed tests, or a non-zero Editor exit code stops the run.
function Assert-TestRun($result, [string]$assembly, [int]$unityExit) {
    if ($result.Total -lt 1) { throw 'The test run has zero tests.' }
    if (@($result.Assemblies) -notcontains $assembly) { throw "The assembly is not in the result file: $assembly" }
    if ($result.Failed -gt 0) { throw "The test run has failed tests: $($result.Failed)" }
    if ($result.Inconclusive -gt 0) { throw "The test run has inconclusive tests: $($result.Inconclusive)" }
    if ($result.Passed -lt 1) { throw 'The test run has no passed test.' }
    if ($unityExit -ne 0) { throw "The Unity exit code was not zero: $unityExit" }
}

# Counts the allowlisted shapes of one Unity log without printing the log.
# The regexes are the exact regexes of the spike runs. The lines about
# licensing count on their own. A licensing client signature line of the
# benign kind holds none of the shader or compile shapes, so it never counts
# there. The function throws when the log is missing, because a run without
# a log proves nothing.
function Get-LogFacts([string]$logPath) {
    if (-not (Test-Path -LiteralPath $logPath)) { throw 'The Unity log is missing.' }
    $lines = @(Get-Content -LiteralPath $logPath)
    $shader = @($lines | Where-Object { $_ -match 'Shader error in' })
    $compile = @($lines | Where-Object { $_ -match 'error CS\d+|Scripts have compiler errors|Compilation failed' })
    $licensing = @($lines | Where-Object { $_ -match 'icens' })
    return @{
        Shader = $shader.Count
        Compile = $compile.Count
        Licensing = $licensing.Count
    }
}

# Prints the counters, the failed test names, the messages and the stack
# frames of one run and then fails closed. The counters and the failure
# details print before every check, so a failed run still reports its numbers
# and names the place of each failure. The log check runs after the run
# checks, so shader and compile errors fail the run even when every test
# passed. A missing result file, zero tests, a missing assembly, a failed
# test, an inconclusive test or a non-zero Editor exit code stops the run
# through Assert-TestRun. The skip audit runs even when Assert-TestRun
# throws, so a red run still audits every skip and prints the count for each
# unset gate. A skip that the gates of the run do not explain stops the run
# through Assert-SkipsAreKnown.
function Complete-TestRun([string]$xmlPath, [string]$assembly, [int]$unityExit, $logFacts, [string[]]$optIn = @()) {
    $result = Read-NUnitResult $xmlPath
    Say "- tests: total $($result.Total), passed $($result.Passed), failed $($result.Failed), skipped $($result.Skipped), inconclusive $($result.Inconclusive)"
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
    }
    try {
        Assert-TestRun $result $assembly $unityExit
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
