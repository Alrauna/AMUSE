# Development setup

AMUSE depends on NDMF. NDMF is distributed through a VPM package repository, not through the Unity registry. VPM stores package repositories in a machine-global configuration, not in this repository. Thus, a fresh clone cannot resolve NDMF until you register that repository once on the machine. The steps below give the full path from clone to Unity.

## Prerequisites

- **.NET 8 SDK**: the prerequisite that the [VPM CLI documentation](https://vcc.docs.vrchat.com/vpm/cli/)
  requires.
- **VRChat VPM CLI**: install it once if it is absent:

  ```
  dotnet tool install --global vrchat.vpm.cli
  ```

This setup uses the official .NET-based VPM CLI. It does not introduce AMUSE-specific machine-path or OS assumptions. VRChat documents a macOS setup, but its current documentation describes Linux support as untested. Thus, AMUSE does not claim stronger platform support for the VPM CLI than VRChat claims.

## Register the NDMF package repository (once per machine)

NDMF is published in the `bd_` VPM repository. Check whether it is already registered:

```
vpm list repos
```

If the listing does not include `dev.nadena.vpm`, add it:

```
vpm add repo https://vpm.nadena.dev/vpm.json
```

That URL is the repository endpoint published by the NDMF and Modular Avatar maintainer in the [official Modular Avatar installation documentation](https://modular-avatar.nadena.dev/docs/intro). The listing at that URL identifies itself as `dev.nadena.vpm` / `bd_`. The vendor test environment below registers more repositories, one per vendor source of the locked set. Run `vpm add repo` only when the check above shows that the repository is missing. The check, not repeated addition, makes this step safely repeatable.

This step is machine-global. This repository does not store it, and it does not travel with a clone. Therefore, these instructions state this step instead of assuming it.

## Register the vendor repositories (once per machine, for the test suites)

The test suites run against the installed vendor packages. The `locked` block of `Packages/vpm-manifest.json` is the canonical environment. A fresh clone that wants the full suite registers one repository per vendor source. The VRChat SDK packages come from the official VRChat curated repository, which VCC registers by itself. Register each other repository only when it is missing:

| Repository listing | Packages it supplies in the locked set |
| --- | --- |
| `https://poiyomi.github.io/vpm/index.json` | Poiyomi Toon, Thry Editor |
| `https://lilxyzw.github.io/vpm-repos/vpm.json` | lilToon |
| `https://vpm.anatawa12.com/vpm.json` | Avatar Optimizer |
| `https://d4rkc0d3r.github.io/vpm-repos/main.json` | d4rkAvatarOptimizer |
| `https://vcc.vrcfury.com/` | VRCFury |
| `https://redsim.github.io/vpmlisting/index.json` | Red Sim Light Volumes |
| `https://vpm.pimaker.at/index.json` | LTCGI |
| `https://vpm.limitex.dev/index.json` | Limitex Avatar Compressor |

These repositories supply third-party vendor packages for local testing. Register only the ones your work needs. The suite treats an absent optional vendor as a recorded fact and a named skip, never as a failure.

## Restore VPM packages (once per clone)

```
vpm resolve project .
```

Confirm the restore by its postcondition, not by its exit code. In an observed test, `vpm resolve project` exited `0` when it could not resolve a package. It logged `Could not resolve package ...` instead. After a successful restore, `Packages/nadena.dev.ndmf/package.json` reports name `nadena.dev.ndmf` and version in the supported range.

The restore leaves the working tree clean. `Packages/.gitignore` already contains the ignore rules that VPM expects. Thus, a fresh clone stays clean through the restore and does not show a modified tracked file.

## Open Unity

Open the project root in Unity 6000.0.67f1. The project moved from Unity 2022.3.22f1 on 2026-12-05. At this point, NDMF is already resolved. Thus, the VPM resolver has nothing to fetch when Unity loads. The VRChat SDK supplies the Harmony and immutable-collection assemblies that NDMF needs, so no extra step is required.

## Tests

Tests run through the Unity Test Runner, EditMode mode. Run a focused filter first, then the full `Alrauna.Amuse.Tests.Editor` and `Alrauna.Amuse.Research.Tests.Editor` assemblies. A filtered run that reports 0 tests is a failure.

### The vendor environment checks

A suite fixture runs once before the first test of the product assembly. It fails the suite start when a locked vendor version mismatches its installed version, with both versions named. It records an absent optional vendor and an accepted patch drift inside the locked Thry line in one dated console line, never as a failure. A test whose own vendor is absent skips with the missing package and its locked version in the reason.

The Poiyomi qualification gate has one exact exception as of 2026-12-19. The lock must still say 10.0.29. Unity must report 10.0.32. The suite checks the Main and Two Pass shader digests before it runs even one selected test. The run record shows both versions.

After the last test, the product assembly prints one dated run record block. The block records the counts, the durations, the opt-in gates that were set, the gated fixtures the run excluded, the per-test skip reasons, the effective vendor environment, the observable scripting defines, and the changed setting lines. The record observes vendor writes and never prevents them.

### Vendor side effects and licenses

The installed vendors act on the project and on the editor. The suites record these effects. They never prevent them, and no fixture asserts against a vendor-written setting.

- VRCFury holds a load hook that writes editor and quality settings when the editor loads. The hook runs before the first test, so a run digest never sees its writes.
- The Thry editor keeps a lock cache under `Assets/_LockedShaderCache` and leaves install residue under `Assets`. The repository gitignore covers both.
- The lilToon asset postprocessor can log a console error around material creation. No test fails on that noise.
- VRCFury's license forbids redistribution and modification. The tests only reference installed packages. Commercial users obtain VRCFury from its official channel.

### Opt-in gates

Some fixtures write project-level vendor state. Each of them sits behind a named opt-in environment variable. An unset gate reports a named skip with its disclosure. Set a gate to 1 only in a disposable project, never in a project whose state matters.

- `AMUSE_DAO_INTEGRATION`: the d4rkAvatarOptimizer combined-sequence tests. They delete project-level d4rkAvatarOptimizer output.
- `AMUSE_REAL_THRY_LOCK`: the real Thry lock characterization and the gated unlock-window tests on the bundled and installed Poiyomi rows. The lock writes vendor-owned cache data under `Assets/_LockedShaderCache` and calls the vendor usage counter over the network.
- `AMUSE_POIYOMI_10_0_32`: the Poiyomi Toon 10.0.32 source and feature checks. This selects a different package for the tests. It does not enable the real Thry lock or change which materials AMUSE accepts.
- `AMUSE_PRODUCTION_ORDER_DISPATCH`: the production-order fixtures that build through the SDK callback dispatcher. The dispatcher runs VRCFury, and VRCFury writes generated controllers under `Packages/com.vrcfury.temp` during the build.
- `AMUSE_REAL_LAC_PASS`: the ground check that runs the real Avatar Compressor pass. The pass writes generated build assets and reads the LAC editor preferences. The fixture freezes both preferences for its build and restores them.
- `AMUSE_MERGE_MEASUREMENT`: the merge measurement that sets the Extra Memory values of the presets. It writes fixture assets under `Assets/AmuseMergeMeasurement` and deletes them at the end. It builds AssetBundles under `Build/AmuseMergeMeasurement` and keeps them. lilToon's build processor may rewrite its project settings during the bundle builds.

### Check Poiyomi Toon 10.0.32 for a release

As of 2026-12-19, normal runs check 10.0.29 and skip the 10.0.32 qualification fixture. Run the extra check in a new PowerShell 7 session at the root of a prepared checkout. Use a committed revision. The clone gets the other locked packages from that checkout. Do not run the package resolver in the clone.

```powershell
$ErrorActionPreference = 'Stop'
$wt = (Get-Location).Path
$tmp = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid())
$project = Join-Path $tmp 'project'
git clone --quiet --no-hardlinks --single-branch $wt $project
if ($LASTEXITCODE) { throw 'Clone failed' }
$packages = Join-Path $project 'Packages'
$manifest = Get-Content -Raw "$wt/Packages/vpm-manifest.json" | ConvertFrom-Json -AsHashtable
foreach ($id in $manifest.locked.Keys) {
    if ($id -ne 'com.poiyomi.toon') { Copy-Item -Recurse -Force "$wt/Packages/$id" $packages }
}
$index = Invoke-RestMethod 'https://poiyomi.github.io/vpm/index.json'
$entry = $index.packages.'com.poiyomi.toon'.versions.'10.0.32'
$url = 'https://github.com/poiyomi/PoiyomiToonShader/releases/download/v10.0.32/com.poiyomi.toon-10.0.32.zip'
# The 2026-12-17 row measurement in docs/decisions.md
$pin = 'e6cafd6d0f4dc43573874e38874d1caa211e8043ce0b6720efa08cbeaf506b60'
if ($entry.url -cne $url -or $entry.zipSHA256 -ne $pin) { throw 'Unexpected release' }
$zip = Join-Path $tmp 'toon.zip'
Invoke-WebRequest $url -OutFile $zip
if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $pin) { throw 'Wrong package bytes' }
Expand-Archive $zip "$packages/com.poiyomi.toon"
$toon = Get-Content -Raw "$packages/com.poiyomi.toon/package.json" | ConvertFrom-Json
if ($toon.name -cne 'com.poiyomi.toon' -or $toon.version -cne '10.0.32') { throw 'Wrong package' }
$oldGate = $env:AMUSE_POIYOMI_10_0_32
$oldLock = $env:AMUSE_REAL_THRY_LOCK
Remove-Item Env:AMUSE_REAL_THRY_LOCK -ErrorAction SilentlyContinue
$env:AMUSE_POIYOMI_10_0_32 = '1'
try {
    unity open $project --batchmode --until-ready --timeout 600 --args '-force-d3d11 -noUpmNetwork'
    if ($LASTEXITCODE) { throw 'Editor did not start' }
}
finally {
    [Environment]::SetEnvironmentVariable('AMUSE_POIYOMI_10_0_32', ($oldGate ?? [NullString]::Value))
    [Environment]::SetEnvironmentVariable('AMUSE_REAL_THRY_LOCK', ($oldLock ?? [NullString]::Value))
}
unity command console status --project-path $project
unity command test run --mode editor --filter Poiyomi100PatchQualificationTests --project-path $project
```

Check that both qualification cases ran and passed. A skip is not evidence. A missing package, a wrong version or a different shader digest must fail. The two cases check alpha and atlas capture on Main and Two Pass. The gate does not admit a locked original.

Use the same test command for each `Poiyomi100` fixture under `Tests/Editor`, one fixture at a time. Include the missing UV channel cases and the EarlyZ render cases. `Poiyomi100RealLockTests` must skip without the separate real lock gate. Also run `PoiyomiAttestationTests`, `PoiyomiSourceAttestationTests`, `AtlasUseCaptureTests` and `LockedMaterialIdentityTests`. Record the counts and any failures. Source checks alone do not qualify a feature.

As of 2026-12-19, both measured releases also admit locked originals. To qualify locks separately, use a new disposable clone and set `AMUSE_REAL_THRY_LOCK` to `1` instead of removing it before launch. Keep the patch gate on. Only do this with permission to run the lock and its network call. Run `Poiyomi100RealLockTests` and the `RealLockedTenZero` cases. Check both builds. Main can convert to opaque. Two Pass must return to the locked original.

Close only the disposable Editor. Delete the clone and zip after it exits.

```powershell
unity close $project --discard
if ($LASTEXITCODE) { throw 'Check the disposable Editor before cleanup' }
Remove-Item -Recurse -Force $tmp
```

### Duration

The full two-assembly EditMode run took 130 to 150 minutes of test time on 2026-11-30. On 2026-12-11, the full product assembly run of 4849 tests on Unity 6000.0.67f1 took about 37 minutes of wall time, Editor start included, on the maintainer machine. A second Unity test run used the same machine at that time. The duration is never a gate. No stage, fixture, or report rule fails or skips on elapsed time. The import cost of the Poiyomi shaders is recorded data that never gates.

### Research source tripwire

`Alrauna.Amuse.Research.Tests.Editor` holds a source tripwire. The test scans the Editor source of the research package. It refuses names of mutating, importing, persisting, and transmitting APIs. The Tests directory of that package is out of scope, because tests must create and destroy objects. Two read-only AssetDatabase lookups are allowed. All other AssetDatabase members are refused. The synthetic snippets in that test are plain strings. The test never compiles or runs a snippet.

The checks are case-sensitive substring matches on raw source text. They match API names. They do not analyze behavior. The list is a small fixed set of representative names. An indirect, wrapped, or renamed call can pass unseen. A file stream opened with `FileMode.Open` and no explicit `FileAccess` passes unseen. The tripwire catches accidental misuse. It is not a sandbox and not a proof against hostile code.

## Capability-dependent capture tests

The alpha capture gate needs exact Sample support for a texture's graphics format. Graphics backends report that support differently:

- The RGB24 test covers the one admitted exemption. The exemption is only from source-format Sample support, and other capture gates still apply. The test asserts alpha exactly 255 across the full mip chain.
- The ARGB32 test follows the exact sampling gate on the fixture format. Without exact support, it asserts the real capture refusal with no evidence. With exact support, it asserts 255, which passes the opaque predicate, and 128 and 254, which do not.

Thus, a capability observation from one machine does not describe another machine's test results.

## Continuous integration

Four workflows run on GitHub. Only two of them run the EditMode suites: the release workflow and the weekly canary. Both run on hosted Windows runners. A licensed job activates a burner Unity account. Since 2026-11-20, no pull request and no push to `main` runs Unity. The maintainer asked for this change because a Unity run on every pull request took too long. The full two-assembly run on the maintainer machine before each push takes its place. So a green pull request check does not mean that the EditMode tests ran.

### The gate

`pr.yml` runs on every pull request and on every push to `main`. It holds three jobs. None of them starts Unity or reads a secret.

- `scripts` runs the Pester tests of the CI scripts and checks that `scripts/ci/lock.json` matches `Packages/vpm-manifest.json`.
- `cheap` checks the changed lines with `git diff --check`. It checks every tracked file and the new commit messages for machine identifiers with `scripts/ci/check-identifiers.ps1`. It also checks the contents of the release package. The whitespace check skips the YAML files that Unity writes: `.meta`, `.asset`, `.unity`, `.prefab`, `.mat`, `.anim`, and `.controller`.
- `validate` is the required check. It passes only when `scripts` and `cheap` both pass. GitHub counts a skipped job as a passing check, so `validate` asks for success by name.

### The release run

`release.yml` starts by hand from `main`. Its `unity` job must pass before the `build` job makes the release. The job runs in the `unity-main` Environment, which allows only `main`. The code on `main` was read at merge time, so the job needs no approval.

The `unity` job installs the locked Editor, activates the license, installs the locked vendor packages with hash checks, and runs the product and research assemblies as two steps of one job. A download that meets a short network fault runs again, up to three runs in all, with pauses of 5 and 20 seconds. The faults are an HTTP 408, 429, or 5xx answer, a timeout, and a broken connection. An HTTP 4xx answer and a hash mismatch fail at once. On 2026-11-08 (UTC), the `github.com` release links answered scripts with HTTP 504 while a browser got the files. So a vendor zip on a GitHub release gets a second route after two failed direct runs. The script then asks the GitHub release API for the asset. The hash check is the same for both routes. The job runs the tests as a local low-privilege user. A probe fails the job when that user can read runner memory or write to a folder that administrator steps run from.

### The weekly canary

`canary.yml` runs once a week and on a manual start. It moves every vendor package to its newest stable release. A package that the lock pins at a prerelease stays at its locked version (`scripts/ci/resolve-canary.ps1`). Unity stays at the version in `ProjectSettings/ProjectVersion.txt`. It skips releases that are younger than 48 hours when the publisher shows a release date. It never gates a merge, holds no write permission, and changes nothing in the repository. A red run is the signal that a vendor moved. The job summary holds one table row per package. The columns are package, old, new, date source, and skipped younger.

Canary time as of 2026-11-14: the first passing run took 71 minutes, and the product step took 64.5 of its 75 minutes. A second run after the strict skip check took 59 minutes. The floating vendor versions can make a later run longer.

Canary time as of 2026-12-01: the product assembly `Alrauna.Amuse.Tests.Editor` holds 4828 tests. A local batch run with the CI arguments took 130 to 150 minutes of test time on 2026-11-30, on the locked vendor set and on the canary vendor set. The canaries of 2026-11-30 were killed at the earlier limit of 75 minutes for the Editor. Since 2026-12-01, the product step of `canary.yml` and of `release.yml` gives the Editor 210 minutes. The step limit is 225 minutes. The job limit is 360 minutes. That is the maximum of a hosted runner. The research step keeps its 55 minutes for the Editor and its step limit of 60 minutes. No hosted run with the new limits exists as of 2026-12-01.

The step limits of the canary job add up to 420 minutes when every step runs to its limit: 115 for the seven setup steps, 225 for the product step, 60 for the research step, 10 for the license return and 10 for the cleanup. That sum is above the job limit of 360 minutes. The normal case is different. The setup steps took about 6 minutes on 2026-11-30. The product run takes about 130 to 150 minutes of test time. The research run takes under 1 minute. So a normal job takes about 160 minutes. A job whose product step runs to its limit takes about 6 minutes of setup, 225 minutes for the product step, about 1 minute for the research step and about 1 minute for the return and the cleanup. That is about 233 minutes, so the license return and the cleanup still run. The `unity` job of `release.yml` has six setup steps with a sum of 105 minutes. Its step limits add up to 410 minutes.

The licensed jobs of both workflows share one concurrency group. They queue in order instead of cancelling a waiting run. The release run and the canary never sign in to the one account at the same time.

### Opt-in gates in CI

As of 2026-12-19, `scripts/ci/run-tests.ps1` unsets five gates before every Editor run. They are the four vendor integration gates and `AMUSE_POIYOMI_10_0_32`. The `-OptIn` parameter accepts only those names. It sets only the named gates to 1 for the Editor process. The script restores the caller values after the run. `release.yml` passes `AMUSE_REAL_LAC_PASS` to the product run. `canary.yml` passes the four integration gates. Neither workflow selects 10.0.32. The research run passes none. A Pester test for each workflow fails when a name leaves the step.

A test can skip itself for a gate. Its skip text starts with `The opt-in variable NAME is not set to 1.` As of 2026-11-14, a CI run allows only this kind of skip, and only for a gate that `-OptIn` did not set. The run fails in four cases. A skip names a gate that `-OptIn` set. That means the variable did not reach the test. A skip comes from an absent vendor package. CI installs every locked vendor, so that skip means an install broke. A skip has any other reason or no reason. The reader finds fewer skipped tests than the run counts. That means the reader is inert. The run prints one line per unset gate with its skip count. The check reads the skip reasons in `TestResults.xml`. A failure message holds the gate name or the reason text that the test author wrote. It holds no test name.

On 2026-11-13, a run of the pull request step with `AMUSE_REAL_THRY_LOCK` set took 52 minutes of its 55 minute budget. So that step did not set the gate. Since 2026-11-20, the release run uses the same step and the same choice. The older real-lock suite failed on the hosted runner at first. The cause was the dirty-state check in the test preflight. Two things were dirty on the runner: `ProjectSettings/QualitySettings.asset` and one open scene. Since 2026-11-13 the preflight ignores native files under `ProjectSettings/` and scenes that have no saved file. After that change the suite passed on the hosted runner.

### A timed-out test run

Since 2026-11-30, a run that does not end in `-TimeoutMinutes` minutes fails in a different way. The script stops the process tree of the Editor. It prints a short hang report. Then it fails with the named error `The Unity Editor did not exit within N minutes. The test run timed out.` The report reads only the last 200,000 lines of the Editor log. It names the last test that started and did not end. It also names the last test that ended, and the minute of the run when the last test started. The report prints the last lines of the log that have a safe shape. A safe shape is a stack frame into the AMUSE packages or the type of an exception. Every other line is counted only. No raw log line, path, user name or host name prints.

The report can name a test because the Editor now gets `-automated`. With `-runTests`, the Unity Test Framework then writes one line per test start and one line per test end into the Editor log. NUnit reports the start of a test case before its set-up, and its end after its tear-down. The switch changes nothing else in the run.

Before 2026-11-30, a timed-out run printed the exit code and then read the whole Editor log for its counts. That read loaded the whole log and then made three more passes over it. On the dev machine it took 32 seconds for 1,000,000 lines and 94 seconds for 3,000,000 lines, with a peak working set of 5.6 GB for the larger log. That read took 10 minutes and 35 seconds on the finished product run of the canary of 2026-11-16. After the two hangs of the canary of 2026-11-30, it did not end before the 90 minute limit of the step. So the step was red and named no test.

Since 2026-11-30, `Get-LogFacts` reads the log in one streaming pass, and the log is never loaded whole. On the dev machine it takes 3.6 seconds for 1,000,000 lines and 6.4 seconds for 3,000,000 lines, with a peak working set of 126 MB. The counts are the same as before. Characterization tests in `scripts/ci/tests/RunTests.Tests.ps1` pin them. A timed-out run still reads only the last 200,000 lines, because one pass over the whole log grows with the log.

### The local gate

`scripts/verify.ps1` runs the same checks on this machine, in a temporary clone of the committed state. Uncommitted changes are not in the clone. The script prints a warning only when the working tree holds uncommitted changes under `scripts/`, `.github/`, `Packages/com.alrauna.amuse/`, or in `Packages/vpm-manifest.json`. A full run does six steps: the lock check, the release exclusion check, the identifier check, the vendor package install, and the two test assemblies. `-CheckOnly` runs the three checks only. No download starts and no Editor starts. The local gate uses the license of the local Unity Hub. It creates no user and touches no license. Since 2026-12-01, the product assembly step gives the Editor 210 minutes, the same as the workflows. The research assembly step keeps the default of 55 minutes.

### The identifier check

`scripts/ci/check-identifiers.ps1` reads every tracked file and the commit messages of the pushed range. It fails on a drive-letter path, a home-directory path, an at sign joined to seven or more hexadecimal digits, and a host or port number. A path placeholder in angle brackets, such as `<repo-root>`, passes. A pinned action reference on a workflow `uses:` line passes. The script prints the file or the commit, the line number, and the rule name. It never prints the matched text. A known safe hit needs an entry in the allowlist at the top of the script. Without `-Range`, a local run checks the files only.

To check private names too, write them into a file outside the repository, one name per line. A line that starts with `#` is a comment. Each name needs three or more characters. Set `AMUSE_PRIVATE_TERMS_FILE` to the path of that file. The check then fails on each name as a whole word, in any case. CI never sets the variable. `scripts/verify.ps1` passes the variable on to the check.

### Bump the package lock

1. Change the package versions in both blocks of `Packages/vpm-manifest.json`, `dependencies` and `locked`.
2. Run `scripts/ci/new-lock.ps1 -Out scripts/ci/lock.json`. The script needs the network.
3. Read the printed diff. Every package takes its hash from its publisher listing or its GitHub release digest. Only VRCFury has no hash route.
4. Commit `Packages/vpm-manifest.json` and `scripts/ci/lock.json` together.

The gate fails when the manifest and the lock disagree. `scripts/ci/check-lock.ps1` prints each difference.

### Rotate the Unity half of the lock

1. Change `ProjectSettings/ProjectVersion.txt` to the new version.
2. Run `scripts/ci/new-lock.ps1`. The script prints the installer SHA-256 and the signer subject.
3. Compare both values with a second source. Use the Unity release page for the hash. Check the installer signature on the maintainer machine for the subject.
4. Edit `scripts/ci/lock.json` with the confirmed values.
5. Commit `ProjectSettings/ProjectVersion.txt` and `scripts/ci/lock.json` together.

The lock stores the same subject for the installer and for `licensingClientSubject`. The reason is simple. The licensing client ships inside the installed Editor. The lock builder downloads the installer only, so it cannot read the client subject. A mismatch on the first run prints the observed subject. Confirm it against a signature check and update the lock.

### Human setup steps

The maintainer does these once. Section 10 of the CI design holds the full form. That design is `docs/superpowers/specs/2026-11-06-ci-test-gate-design.md` in the tag `archive/superpowers-2026-12`.

1. Prepare the burner Unity account. Give it a unique password of 20 or more characters with no quote and no space. Turn two-factor sign-in off. Give the account its own mailbox. Set the account up on a clean machine. Add no payment detail, no asset, and no phone number that you share with your main accounts.
2. Sign in to the Unity Hub once with that account on that clean machine. Activate Personal. Sign out. The account then holds an entitlement.
3. Create the Environments `unity-main` and `unity-canary`. Set the allowed refs as the CI design describes. Turn "Allow administrators to bypass" off on both. Since 2026-11-20, no workflow uses the `unity-gate` Environment of the CI design.
4. Add `UNITY_EMAIL` and `UNITY_PASSWORD` to both Environments with the one account. Delete the old `UNITY_LICENSE` secrets.
5. Set the repository settings. Require full SHA pinning for actions with an allowlist. Require approval for all outside collaborators. Set the default token permission to read-only.
6. Limit the `release` Environment to `main`. Set a tag ruleset that blocks tag updates and tag deletions. Tag creation stays allowed.
7. Check that no rule merges Dependabot pull requests on its own. A green `validate` does not mean that the EditMode tests ran. Read every pull request before you merge it. Branch protection of `main` requires no review as of 2026-11-08 (UTC), by ruling O4 of the CI design.

## Release qualification on Unity 2022.3

The release workflow tests only Unity 6000.0.67f1 with the VRChat SDK 3.11 beta. As of 2026-12-11, VRChat ships the Unity 6 SDK only as an open beta, and most creators use Unity 2022.3.22f1 with a stable SDK. So run this qualification by hand before each release dispatch. Repeat it for each release until VRChat makes Unity 6 its stable creator version.

1. Make a worktree of the release branch outside the repository: `git -c core.autocrlf=false worktree add <worktree> <release-branch>`. The release workflow checks out with LF line endings. A CRLF checkout fails 5 `PresetParserTests` cases, because their search strings end in LF. If the release changes are not committed yet, copy the changed and new files into `<worktree>`. `git diff --name-only` and `git ls-files --others --exclude-standard` list them.
2. In `<worktree>`, restore the host files from before the Unity 6 move: `git checkout 57603e9^ -- ProjectSettings Packages/manifest.json Packages/packages-lock.json Packages/vpm-manifest.json scripts/ci/lock.json`.
3. In `<worktree>` only, set `LockedSdkVersion` in `Packages/com.alrauna.amuse/Tests/Editor/Build/VendorVrChatTierGate.cs` to `"3.10.6"`.
4. Install the locked vendor packages of that lock file: `pwsh -NoProfile -File <worktree>/scripts/ci/install-packages.ps1 -Mode gate -ProjectPath <worktree>`. The script checks each package hash and removes the development-only editor tool packages from `Packages/manifest.json`. Check that `Packages/com.vrchat.avatars/package.json` reports 3.10.6 and that `Packages/nadena.dev.ndmf/package.json` exists.
5. Run the product assembly with Unity 2022.3.22f1: `pwsh -NoProfile -File <worktree>/scripts/ci/run-tests.ps1 -Assembly Alrauna.Amuse.Tests.Editor -ProjectPath <worktree> -UnityPath <Unity 2022.3.22f1 executable> -CliPath <Unity CLI executable> -TimeoutMinutes 225`. Then run it with `-Assembly Alrauna.Amuse.Research.Tests.Editor` and the default timeout. Both runs must report 0 failed.
6. In `<worktree>` on Unity 2022.3.22f1, run the menu item `AMUSE Tests/Create atlas upload fixture`. The fixture avatar has atlasing on and alpha separation off. Put it in an empty scene. Run an NDMF manual bake on it, and check that Streaming Mipmaps is on for the 8192 by 4096 page of the baked copy. Delete the baked copy. Build and upload the fixture as private, and record whether VRChat accepts it. Then build and upload one avatar that you may upload, with a transparent or cutout material on a supported shader, the Normal preset, and atlasing off. Check that the NDMF report shows the AMUSE summary and a footprint line, and that the avatar looks unchanged. If no such avatar can use the release candidate before the release, do this check at the first upload after the release, and record that.
7. Add a dated entry to the 'Release qualifications' section of `docs/decisions.md`. Record the date, the release version, the Unity, NDMF, and SDK versions, the observed test counts, and the two upload facts. Never record paths, account names, avatar IDs, or instance names.
8. Remove the worktree with `git worktree remove --force <worktree>`. The worktree holds local changes, so the command needs `--force`.
