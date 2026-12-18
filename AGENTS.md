# AMUSE agent guide

AMUSE (Alrauna's Material Understanding & Simplification Engine) is a nondestructive NDMF build-time optimizer for VRChat PC avatars, shipped as `Packages/com.alrauna.amuse`. It moves proven-opaque triangles of transparent materials onto AMUSE-generated opaque materials (alpha separation). It can also atlas main color textures (experimental, off by default). `README.md` owns product behavior, settings, and supported versions. `docs/architecture/vision.md` owns the long-term direction. `docs/decisions.md` holds the decisions in force.

## Correctness contract

- A false positive breaks the transformation contract. A false negative is safe, but an unnecessary refusal is a coverage defect.
- Fail closed. Parsers reject unknown input. `TriangleAlphaOutcome.Unknown` never proves opacity. `MustRemainTransparent` absorbs. Degenerate triangles and missing UV0 classify as Unknown. Classification never exits early on Unknown.
- Unknown information invalidates only the conclusions that depend on it. Scope a refusal to its dependency, not to the whole renderer or avatar.
- Unsupported means a named member of a closed refusal enum (for example `RendererAnalysisRefusal`, `AtlasUseRefusal`). `None` is not a refusal, and recorders throw on it.
- Programming and invariant failures throw and block the build. They never become a refusal.
- Only the NDMF build copy and AMUSE-owned transients change. Source meshes, materials, textures, import settings, animations, prefabs, and scenes stay untouched. A Unity asset and its `.meta` file move as one unit, and GUIDs never change.
- Captured evidence is immutable and holds no live Unity reference. Live capabilities stay on `AmusePlatformFinishState`. Revalidate live state right before mutation.
- Shader identity is pinned data in the `*SourceAttestation.cs` files. Read the "Attestation" section of `docs/decisions.md` before you add or change a row. An unattested material answers all-Unknown.

## Layout

- `AmusePlatformFinishPlugin.Configure()` registers the seven `PlatformFinish` passes and states the order and the reason for each.
- `Editor/Build/` owns the NDMF lifecycle, gates, consent, and mutation. `Editor/Host/` captures evidence from live Unity objects. `Editor/Analysis/` is the pure proof core and never mutates Unity state. `Editor/Semantics/` attests shader identity first, then answers alpha semantics; its conversion recipes mutate only AMUSE-owned transients. `Editor/DryRun/` is the read-only preview. `Runtime/` holds `AmuseAvatarOptimizer`, which is `INDMFEditorOnly`.
- `Packages/com.alrauna.amuse.research` is read-only Census tooling. It never ships in the product or the VPM listing.
- C# must compile on Unity 2022.3 (the package floor, the gate admits 2022.3.22f1 and newer) and on 6000.0.67f1 (dev and CI). One public type per file, named like the file. Prefer `internal`. Namespaces mirror folders.
- Vendor packages are untracked and pinned in `Packages/vpm-manifest.json`. A new embedded package needs a whitelist line in `Packages/.gitignore`. Generated `*.csproj` and `*.sln` files stay uncommitted.

## Commands

- Setup: `docs/development-setup.md`. After `vpm resolve project .`, confirm that `Packages/nadena.dev.ndmf/package.json` exists.
- Drive the open dev Editor with the Unity CLI and `--project-path <repo-root>`: `unity command script recompile`, then `unity command test run --mode editor --filter <Fixture>`. Use Unity MCP only without a shell, and first confirm that `Application.dataPath` is inside this checkout.
- `pwsh -NoProfile -File scripts/verify.ps1` runs the three checks and both test assemblies in a clean clone of the committed state. `-CheckOnly` runs the checks only. `pr.yml` runs no Unity, so run both assemblies before each push.
- `git diff --check` is the whitespace check. There is no linter.

## Tests

- NUnit EditMode in `Alrauna.Amuse.Tests.Editor` and `Alrauna.Amuse.Research.Tests.Editor`. One `<Type>Tests` class per production type. Folders mirror production. Method names are behavior sentences. Use `Assert.That`.
- Proof core (`Analysis/`, `Semantics/`, `Host/` capture, `AlphaSeparationApply`, `TransientUnlockWindowClose`, `AtlasPass`): a behavior change starts RED with a failing test for a named plausible wrong implementation, then gets the minimal GREEN fix. Adversarial cases are numbered `--- Falsifier N: ... ---` and keep their no-op guards. A test that passes on its first run is characterization, not RED.
- Reports, inspector UI, dry-run rows, and CI scripts get ordinary tests where they are useful.
- A filtered run that reports 0 tests is a failure. A compile is not validation. Report observed counts.
- Prefer the real installed vendor package over a synthetic double. Keep a double only as an independent oracle, for input that no vendor produces, or for a falsifier that needs exact control. Vendor source and assets stay out of the repository.

## Census Lab

The Census Lab is the owner's private avatar authoring project (see the "Census Lab" section of `docs/decisions.md`). Use it for characterization only, read-only by preference. It is never a correctness oracle. It loads both AMUSE packages and lists no testables. Keep it that way, because AMUSE tests create and delete `Assets/` folders.

## Privacy

The repository is public.

- Never commit private avatars or their data, purchased or unredistributable assets, vendor source or assets, credentials, consent or identity data, or raw Census observations. Only reviewed aggregate Census output may leave the Lab.
- In committed text (files, comments, tests, commit messages, PR bodies), name private avatars, machines, and editor instances by role. Never write avatar, renderer, material, clip, controller, or hierarchy names, per-renderer or per-slot tables, GUIDs of private assets, absolute or home-directory paths, host or account names, ports, instance names or hashes, or test-job IDs. Use `<repo-root>`-relative paths. Replace exact private counts with ranges.
- `scripts/ci/check-identifiers.ps1` enforces the machine-checkable part in `pr.yml` and in `scripts/verify.ps1`. Set `AMUSE_PRIVATE_TERMS_FILE` to a list of private names outside the repository to check names too.

## Writing and records

- User-facing text uses simple English: short active sentences, one idea per sentence, no semicolons, no contractions. User-facing text is `README.md`, the package CHANGELOG, `docs/development-setup.md`, inspector and dialog text, console report strings, and the `package.json` description.
- Date every status claim in committed docs.
- Write specs and plans under `.superpowers/`, which git ignores. Only decisions in force reach `docs/decisions.md`, as dated entries.
- Dated design names and decision IDs in code comments resolve in tag `archive/superpowers-2026-12`. The top of `docs/decisions.md` shows the lookup.
