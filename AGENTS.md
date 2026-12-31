# AMUSE contributor guide

Help creators reduce the rendering cost of a finished VRChat PC avatar without breaking its look, movement, visibility or controls. Compare final builds of the same avatar with its usual optimizers and settings, with and without AMUSE. A saving another tool already delivers earns no credit. A lower SDK Material Slots count can meet a creator's goal. It is not a frame-time measurement.

Read [the vision](docs/architecture/vision.md) for product decisions and acceptance gates, [the README](README.md) for shipping behavior and [the evidence record](docs/decisions.md) before relying on a host or shader observation. Product preferences are not evidence about all creators.

## Before changing behavior

- Ask of every restriction, old or new: What observable failure does it prevent? Which parts depend on it? What evidence would remove it? Keep the counterexample when replacing the remedy. An unnecessary refusal is a coverage defect.
- Unknown information never authorizes a change. Keep the affected uses and shared controls intact, including dependencies across branches. Explain the cause without blocking independent work. Distinguish unsupported input from a programming or invariant failure. The latter must throw and stop the build.
- Change only the NDMF build copy and AMUSE-owned transients. Preserve source meshes, materials, textures, import settings, clips, controllers, prefabs, scenes and other tools' settings. Capture immutable facts without live Unity references. Revalidate live inputs immediately before publication. Move assets with their `.meta` files and keep GUIDs stable. Give new assets unique GUIDs.
- Test on Windows PC with Unity 2022.3.22f1 and 6000.0.67f1. Keep C# compatible with 2022.3. Prefer internal types and namespaces matching folders. One public type per matching file.
- For proof or mutation changes, first watch a regression fail for a specific plausible wrong result. Keep guards against no-op passes. Use NUnit EditMode, `Assert.That` and behavior names. Exercise real installed vendors in isolated disposable projects. Report observed counts. Zero tests or compilation alone is not verification.
- See [development setup](docs/development-setup.md) for restoration, vendor side effects, licenses, test gates and release checks. Run both assemblies before pushing. Check whitespace and identifiers. Keep vendor packages, generated projects and test outputs out of source control.

## Maintaining AMUSE Avatar Optimizer (0.3.0 only)

`AmusePlatformFinishPlugin.Configure` documents its seven passes and ordering. Read [Attestation](docs/decisions.md#attestation) before changing pinned `*SourceAttestation.cs` rows. Unadmitted shader input gives no proof. In alpha classification `MustRemainTransparent` absorbs. Missing UV0 and degenerate triangles are `Unknown`. Never stop on `Unknown` or treat it as opacity. Keep named refusal enums and reject `None` at recording. These are maintenance contracts, not an architecture for new strategies.

## Public repository

Respect licenses and attribution. Use redistributable fixtures. Never include vendor source or assets, private avatars, purchased content, credentials, consent or identity data, or raw Census output. Research never ships in the product or VPM listing. The [Census Lab](docs/decisions.md#census-lab) is for characterization only. Keep it free of testables. Only reviewed aggregates may leave it.

In public files, comments, tests, commits and PRs use roles, ranges and repository-relative paths. Omit private names, hierarchy and asset identifiers, per-part data, exact private counts, absolute paths, machine or account names, ports, instance hashes and test-job IDs. Use `scripts/ci/check-identifiers.ps1` and optionally `AMUSE_PRIVATE_TERMS_FILE` outside the repository.

Write short active sentences in both READMEs, setup, package description, CHANGELOG, Inspector, dialogs and reports. Avoid contractions and semicolons there. Date status claims. Keep plans in ignored `.superpowers/`. Record dated observations, consequences, scope and disproof checks in `docs/decisions.md`.
