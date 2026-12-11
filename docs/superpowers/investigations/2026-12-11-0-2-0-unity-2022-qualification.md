# AMUSE 0.2.0 qualification on Unity 2022.3

Privacy note: This record holds test counts from public fixtures and version facts of public packages. It holds no private avatar observations, no machine identifiers, no host names, no account names, no avatar IDs, and no paths outside the repository.

Date: 2026-12-11.
Status on 2026-12-11: The test part and the atlas upload are complete. VRChat accepted the 8192 by 4096 page, and the page has streaming mip maps on. The alpha separation upload with a creator avatar is open until the first owner upload after the 0.2.0 release.

## 1. Question

The release workflow tests only Unity 6000.0.67f1 with VRChat SDK 3.11.0-beta.2. Most creators use Unity 2022.3.22f1 with a stable SDK. The host gate admits that stack without consent. The question: do the 0.2.0 changes pass the full test assemblies on that stack?

## 2. Method

The procedure is the one in `docs/development-setup.md`, section "Release qualification on Unity 2022.3".

- A worktree held the uncommitted 0.2.0 changes of the branch `release/0.2.0-prep` on 2026-12-11.
- The host files came from the parent of commit `57603e9`, the last commit before the Unity 6 move.
- `LockedSdkVersion` in the worktree test gate was set to 3.10.6.
- The vendor packages came from `scripts/ci/install-packages.ps1` in gate mode, with the lock file of the same parent commit. Every package passed its hash check, except VRCFury, whose listing gives no hash.
- `scripts/ci/run-tests.ps1` ran both assemblies with Unity 2022.3.22f1.

The worktree did not hold the timing change of the real lock tests (section 5). Those tests are gated and were skipped in this run.

## 3. Versions

| Package | Version |
| --- | --- |
| Unity | 2022.3.22f1 |
| VRChat SDK Base and Avatars | 3.10.6 |
| NDMF | 1.15.1 |
| Poiyomi Toon | 10.0.29 |
| Thry Editor | 2.74.4 |
| lilToon | 2.4.1 |
| Modular Avatar | 1.19.0 |
| AAO | 1.9.22 |

## 4. Observed test counts

| Assembly | Total | Passed | Failed | Skipped |
| --- | --- | --- | --- | --- |
| `Alrauna.Amuse.Tests.Editor` | 4849 | 4819 | 5 | 25 |
| `Alrauna.Amuse.Research.Tests.Editor` | 151 | 151 | 0 | 0 |

All 25 skips come from the unset opt-in gates: 2 for `AMUSE_DAO_INTEGRATION`, 3 for `AMUSE_PRODUCTION_ORDER_DISPATCH`, 3 for `AMUSE_REAL_LAC_PASS`, and 17 for `AMUSE_REAL_THRY_LOCK`.

The 5 failures are all in `PresetParserTests`: `MissingAcceptanceKeyRefuses`, `MissingCutoutKeyRefuses`, `MissingFeaturesObjectRefuses`, `MissingFieldRefuses`, and `MissingPreserveCoverageRefuses`. The cause is the line ending of the checkout, not the product. The local Git setting converts the test file to CRLF line endings. The tests remove a line from a JSON text with a search string that ends in LF only. So the search finds nothing, and the parse succeeds. The release and canary workflows set `core.autocrlf` to false, so their checkout uses LF. With the test file converted to LF, `PresetParserTests` passed 40 of 40 tests on Unity 2022.3.22f1 on 2026-12-11. The same 5 tests fail in the same way on Unity 6000.0.67f1 in a CRLF checkout. The 0.2.0 changes do not touch this test file or the preset parser.

## 5. Comparison runs on Unity 6000.0.67f1

These runs used the dev project with VRChat SDK 3.11.0-beta.2 on 2026-12-11.

| Run | Total | Passed | Failed | Skipped |
| --- | --- | --- | --- | --- |
| `Alrauna.Amuse.Tests.Editor` | 4849 | 4819 | 5 | 25 |
| `Alrauna.Amuse.Research.Tests.Editor` | 151 | 151 | 0 | 0 |
| Real Thry lock fixtures with `AMUSE_REAL_THRY_LOCK` on Thry 2.74.4 | 30 | 30 | 0 | 0 |

The 5 product failures are the same `PresetParserTests` line ending failures. With LF line endings, the fixture passed 40 of 40 tests.

The first real lock run gave 6 failures. Each was the 180 second test timeout on a lock case. No case refused. Pull request #228 removes a second cold alignment from each case. It was not on main when this run started. With its change in the working tree, all 30 tests passed. Pull request #228 is on main as of 2026-12-11, and this branch builds on it. The longest case took about 94 seconds. The Two Pass cold alignment took 71 to 80 seconds. The Toon cold alignment took 30 to 42 seconds.

## 6. Upload facts

The owner reported these facts on 2026-12-11. The upload ran in the worktree on Unity 2022.3.22f1 with VRChat SDK 3.10.6. The avatar was uploaded as private.

1. The menu item `AMUSE Tests/Create atlas upload fixture` made the fixture avatar. Its atlasing switch is on, and its alpha separation switch is off.
2. An NDMF manual bake of the fixture built the 8192 by 4096 page. Streaming Mipmaps was on for that page.
3. The build and the upload of the fixture went as expected. So VRChat accepted the 8192 by 4096 page.

The alpha separation upload with a creator avatar did not run on 2026-12-11. The owner avatar project can use AMUSE only after the 0.2.0 release. So this check moves to the first owner upload after the release. The full test assemblies cover alpha separation on Unity 2022.3.22f1 (section 4).
