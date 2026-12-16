# Decisions in force

This file holds the decisions that still bind AMUSE development and that the code does not show by itself. `AGENTS.md` owns the correctness contract and the working rules. `README.md` owns product behavior. Each entry here starts with its date. Add a new entry at the end of its section. When a decision changes, replace its entry and say what the new entry replaces.

## Archived records

Design specs, plans, investigations, and audits up to 2026-12-13 live in the tag `archive/superpowers-2026-12`, under `docs/superpowers/`. Code comments cite them by date and design name, or by decision ID, for example "V3, owner decision of 2026-10-25" or "K5". Find a record with `git grep -n "<name or ID>" archive/superpowers-2026-12 -- docs/superpowers`, and read it with `git show archive/superpowers-2026-12:<path>`. An archived record speaks for its date. Current code and this file win over it.

## Records

- 2026-12-13. Records reset. The tag `archive/superpowers-2026-12` marks `main` as of 2026-12-13. The working tree no longer holds `docs/superpowers/` or the two dated records that sat in `docs/`. Specs and plans are local agent scratch under `.superpowers/`, which git ignores. Only decisions in force enter this file.
- 2026-12-13. Identifiers already in public history. Two archived records and one commit message hold low-value local identifiers: a home-directory path with the default account folder, two editor instance hash prefixes, two local ports, the Lab folder name, and the drive layout of an older machine. The owner accepted them without a history rewrite. `scripts/ci/check-identifiers.ps1` blocks new ones.

## Attestation

- 2026-12-13, restating the attestation designs of 2026-10-01 (lilToon) and 2026-10-23 (Poiyomi, K1 to K5). A supported shader source is a pinned row: the exact shader name, the GUID, and the SHA-256 canonical digest, plus the package version where the frontend gates on it. The rows live in `PoiyomiSourceAttestation.cs`, `LilToonSourceAttestation.cs`, and the sibling attestation files. A pin comes from the installed package and the production recipe, never from a vendor repository or tag. An unmeasured source is unadmitted, and an unadmitted material answers all-Unknown.
- A new Poiyomi row follows K5. Download the release from the official index and check its zip hash. Compute the canonical digest of the changed shader with the production recipe. Diff the normalized file against the 9.3.64 release. Admit the row only when all of these hold: the active includes are Unity built-ins only. The text from `SubShader` onward is identical. Every property in both files keeps its type, its default, and its attribute list, except UI-only helpboxes, headers, descriptions, and UDIM grid buttons. No added property carries a keyword-binding attribute or `on_value_actions` metadata. `_Mode` and `_ModeTwoPass` are identical. Every property that the product reads keeps its declaration. Any other stream needs a new proof model.
- A new lilToon row follows the two-shape rule. Measure every digest from two real installed shapes: the shipped VPM bytes and a regenerated install with optional generator inputs such as LTCGI and AudioLink. The two shapes must agree on one digest per file.
- Record each new measurement as a dated entry in this section: the release, the method, and the digests. Cite the entry in the row comment.

## Version consent

- 2026-12-13, restating the 0.2.0 behavior. Host version consent (Unity, NDMF, VRChat SDK) gates the whole build, and one dialog serves every feature. Shader version consent treats an unverified shader source with the rules of the nearest verified version, for alpha separation only. Atlasing admits exact shader rows only. Each new feature decides in its design whether shader version consent extends to it. The default is that it does not.

## Census Lab

- 2026-12-12. The Census Lab is the owner's private avatar authoring project. It replaces the Lab and the testbed of the 2026-08-20 Lab design (`docs/superpowers/specs/2026-08-20-census-lab-preparation-design.md` in the archive tag). It supersedes that design's "no git repository" and "no source code" determinations, its observed Lab state, and its recreation sequence.
- The Lab is a local git repository with no remote. It holds owner-authored lab tooling that is not AMUSE code. AMUSE never copies that tooling.
- The Lab loads `com.alrauna.amuse` and `com.alrauna.amuse.research` from an AMUSE working tree through machine-local `file:` references. It lists no testables, so AMUSE tests never run there.
- The lab tooling builds two lab scene sets from every avatar scene, with upload IDs removed. One set uses lilToon. The other is a Poiyomi 10.0 mirror that Poiyomi's own lilToon translator makes. Early in NDMF Optimizing, the tooling rewrites material-swap curves and lilToon material-property curves to Poiyomi. It uses affine rules that it derives by probing the translator, and it reports ambiguous curves.
- The lab avatars animate material properties heavily (matcap colors, main color, rim shade, reflection) and swap materials in hundreds of clips.
- Versions on 2026-12-12: Unity 6000.0.67f1, lilToon 2.4.1, Poiyomi Toon 10.0.32 with Thry Editor 2.74.4, NDMF 1.15.1, Modular Avatar 1.19.5, VRCFury 1.1544.0, AAO 1.9.25, d4rkAvatarOptimizer 4.7.6, VRChat SDK 3.11.0-beta.3. The dev project pins Poiyomi 10.0.29, AAO 1.9.22, and VRCFury 1.1470.0, so the Lab runs newer patch versions of those three.
- Use the Lab for characterization only, read-only by preference. It is never a correctness oracle. Raw observations stay in the Lab. Only reviewed aggregate output may leave it.

## Release qualifications

- 2026-12-11. 0.2.0 on Unity 2022.3.22f1 with VRChat SDK 3.10.6, NDMF 1.15.1, Poiyomi Toon 10.0.29, Thry Editor 2.74.4, lilToon 2.4.1, Modular Avatar 1.19.0, and AAO 1.9.22. Product assembly: 4849 tests, 4819 passed, 5 failed, 25 skipped. The 5 failures are `PresetParserTests` cases that fail on a CRLF checkout, not product defects. The 25 skips are the unset opt-in gates. Research assembly: 151 of 151 passed. VRChat accepted the upload of the atlas fixture with its 8192 by 4096 page, and the page had streaming mip maps on. The alpha separation upload with a creator avatar moved to the first owner upload after the release.

## Merging

- 2026-12-16. Animated material properties, spec section 6.7 of the 0.3.0 merging design. `MergeAnimatedPropertySemanticsTests` drives a real Animator in edit mode on one animated renderer with several lilToon 2.4.1 materials whose `_Color` values differ. One test adds a second renderer under the same Animator that no curve binds. The tests compare rendered pixels with static references, within 1 per channel. Unity 6000.0.67f1 showed these facts:
  - A `material.<property>` curve writes its value to every slot whose material has the property. A slot whose material lacks the property keeps its own render.
  - For a renderer that some curve of the property binds, the animator captures one default per renderer and property. It is the value of the material in slot 0. When that material lacks the property, the default is zero. The animator never reads the value of a later slot.
  - The first evaluation writes that default to every slot, under write defaults on and under write defaults off. So once the animator binds, the own value of a slot other than slot 0 never shows.
  - Under write defaults on, a state without the curve writes the default again. Under write defaults off, every slot keeps the last written value.
  - A renderer that no curve of the property binds gets no write, even while another renderer under the same Animator is animated. Each of its slots shows its own material value.
- The rule follows from these facts. `PinnedSemantics` holds them, and `MergeAnimatedPropertyRule` decides the form. The base value of a use is the value it shows whenever no curve writes the property. On a renderer that some curve of the property binds, that is the slot 0 value of the renderer, or zero. On a renderer that no curve binds, it is the use's own material value. One shared uniform is exact when every ID shows the same base value, or when a curve writes the property in every admitted state on every renderer of the group. The slots of one bound renderer always show one default, so they keep one shared uniform even when their own values differ. Different base values come from different renderers, or from the slots of a renderer that no curve binds. They take one uniform per ID, and every curve is copied onto every per-ID name. Both forms read the default of a bound renderer from slot 0. So the merge must keep the slot 0 value of each bound renderer, and per-ID uniforms are exact only where the generated material sits in slot 0. Every other case refuses with `AnimatedPropertyNotAdmitted`. The 0.2.0 state admission still decides which states are admitted.
- The rule rests on Unity 6000.0.67f1 only (owner decision, 2026-12-16). The 2022.3.22f1 measurement happens in the release qualification (`docs/development-setup.md`, "Release qualification on Unity 2022.3"), whose product assembly run includes these tests.
