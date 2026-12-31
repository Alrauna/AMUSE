# Changelog

All notable changes to AMUSE are documented in this file.

## [Unreleased]

### Experimental Avatar Compiler — 2026-12-31
- **Find layouts** compares savings after your usual optimizers finish. It reuses captured inputs while checking mip levels and explains which part of a benchmark replay changed.
- The mesh estimate counts sparse blend shape changes. The report separates saved texture properties from changing bindings and base rendering from conditional passes.
- Compatible opaque lilToon surfaces can share a draw while keeping separate 2D textures. Extra shader work needs a local benchmark before recommendation. A simpler visible fallback needs its own preview and approval.

## [0.3.0] - 2026-12-30

### Added
- Experimental material merging for Windows builds. It starts off. AMUSE can combine compatible slots on one renderer or share materials across renderers. It tries the original shader first. Sharing alone does not remove a draw.
- Support for merging on reviewed lilToon 2.4.1 shaders and unlocked Poiyomi Toon Main shaders. AMUSE can also reuse identical static opaque Unity Standard materials on the tested Windows Editors.
- **Join Compatible Renderers** can remove a draw when you allow draw order changes and have enough extra memory. Parts with independent switches keep separate renderers.
- **Merge Animated Inputs** can redirect supported controls on the build copy. AMUSE can merge synchronized material swaps. **Merge Poiyomi Outlines** can keep outlines on the parts that use them.
- **Generate Merge Shaders** lets compatible parts keep different texture inputs. It needs **Allow Added Shader Work**. **Map Shader Settings** can store different colors and sliders in a small texture. It needs space in both **Parameter Maps** and **Extra Memory**. Simpler fallback settings and images require separate permission.
- Optional texture baking, channel packing, layer folding and effect simplification. These start off. You can protect individual materials, textures, renderers or branches and choose a memory or rendering objective.
- **Show Material Transformations** compares individual slots before and after a proposed change. The report separates assigned materials, direct slot reductions and savings that depend on d4rkAvatarOptimizer.

### Changed
- AMUSE supports Poiyomi Toon 10.0.29, 10.0.32 and 10.0.33 Main and Two Pass for alpha analysis and unlocked atlasing. Only Main supports opaque conversion and merging. Alpha separation can reconstruct supported locks from Thry 2.74.4 and 2.74.5 without changing the source material.
- Only **Atlasing** can create pages. It starts off. AMUSE can pack separate UV islands when both layouts preserve the required mip levels. A page alone does not reduce the slot count.
- Preset files use schema 7. Presets set quality without enabling experimental features. The parameter map budget is part of the extra memory budget.
- AMUSE accepts NDMF 1.15.4 without a version prompt. Alpha separation reads committed animation curves once per build.

### Fixed
- Compressed atlas pages could show stripes at a distance. AMUSE now encodes smaller levels of non-power-of-two pages on whole compression blocks.
- AMUSE skips an atlas group when it cannot verify that a readable import copy matches the loaded texture. This prevents changes to protected texture detail. Less detailed levels outside the protected range can still look different.
- Atlas and merge checks now account for missing UV channels. AMUSE keeps slots that depend on Unity substituting UV0 for a missing channel.
- Poiyomi checks now account for alpha effects, missing mode keywords and animated lock tags. A split also checks for overrides and animation in material swaps.
- AMUSE accepts the face tracking blendshape behavior in VRChat SDK 3.10.6 and newer. Shorter generated shader paths avoid some Windows path length failures.

## [0.2.0] - 2026-12-11

### Added
- 2026-12-11. The build prints one footprint line when AMUSE changed an avatar. The line states the material slots of the mesh renderers and the bytes of the 2D textures of their materials, before and after AMUSE. Each alpha separation split adds one material slot, and atlas pages add texture memory. So the owner can compare the change with the performance rank that the VRChat SDK shows.
- 2026-11-19. Atlasing. `AmuseAvatarOptimizer` has three atlas settings: an atlasing switch, a maximum atlas page size, and a protected mip level count. The defaults are off, 8192, and 1. Reset restores them. Presets do not read or write them.
- 2026-11-19. A sixth build pass, the atlas pass, runs after the unlock window closes. It refuses with one named console entry when the build target is not Windows, when the page size is not from 1 to 8192, or when the protected mip level count is not from 1 to 14.
- 2026-11-20. The atlas pass moves the `_MainTex` regions of attested Poiyomi 9.3 uses into shared AMUSE pages, rewrites UV0 on cloned meshes, writes one shared material per page with streaming mip maps, checks every protected level exactly, and refuses every other use with a named cause. Source meshes, materials, textures, and import settings stay unchanged.
- 2026-11-20. The atlas pass also admits the `_MainTex` route of the ten exactly attested lilToon rows: the opaque, cutout, transparent, outline, one pass, and two pass shaders. A lilToon use refuses when a feature reads or moves UV0: backface UV shift, parallax, the second and third main textures, glitter, AudioLink, dissolve, UV tile discard on UV0, or ID masks from UV0. A lilToon Multi material refuses with its own name. An approved lilToon version that is not an exact row refuses, because version consent does not extend atlasing.
- 2026-11-21. The atlas pass reports its results in the build console. Each page set gets one line. The line states that the set is a merge-ready candidate, the bytes the pages add, the bytes of the sources that can stay in the avatar, and that atlasing in 0.2.0 does not reduce draw calls. Each refused use gets one line with its slot number and renderer name. A budget refusal states its value and its limit in bytes. The inspector shows an Atlasing switch and, under Advanced Settings, an Atlas Settings menu with the maximum page size and the protected mip level count. A stored value outside its range shows a warning. The material transformation view states that it excludes atlasing.
- 2026-11-21. The three atlas budget values ship. The group factor is 5/4: a group may hold at most 25 percent more page bytes than source bytes. Borders and packing gaps are the only cause of a ratio above 1, and the public fixtures measure at most 1.061. The avatar retained limit is 524,288,000 bytes (500 MiB), the VRChat SDK limit for the uncompressed size of a PC avatar bundle. The limit admits the upload fixture page. The peak temporary limit is 4,294,967,296 bytes (4 GiB) of editor memory during the build. It admits a full 8192 page with up to five distinct 8192 by 8192 RGBA32 sources, and a sixth such source refuses the group. The README now documents atlasing: the supported cases, the refusals, the budget values, the settings, the one-GPU anisotropy limit, and the preview exclusion.
- 2026-11-22. The atlas report gives more detail. One summary entry per avatar counts the atlased material slots out of all slots and counts the slots that did not atlas per cause. Each page set entry lists its pages and its material slots. Each refused slot entry names its material and the exact value that stopped it, for example a property and its value. The renderer, the material, and the texture of an entry are clickable. Byte counts show megabytes and the exact byte count.
- 2026-11-22. The Show Material Transformations view has an Atlasing view below the Alpha Separator view. It runs the atlas analysis of a build on the avatar in the scene. It shows each page set with its pages and its slots, a button that selects the materials of the set, and a Not atlased list with the cause of each slot. It computes when it opens, when an atlas setting changes, and on Refresh.
- 2026-11-22. lilToon 2.4.1 atlas uses can carry companion textures. A texture that lilToon reads at the main UV0 coordinate moves into a companion page beside the main page: the alpha mask, the normal map, the shadow border mask, the matcap blend mask, the rim color and rim shade textures, the emission map on UV0, the reflection color texture, the main color adjust mask, the second main texture and its blend mask on UV0, and the outline texture and outline width mask. A companion page uses the main page layout at the companion size. The companion size must be the main size divided by one power of two. A texture behind an off switch, a texture on another UV channel, `_BaseMap`, `_BaseColorMap`, and the matcap textures no longer refuse the use. The page copies BC4 and BC5 sources too.
- 2026-11-22. A group whose slots all use the same source textures builds no page, because the page would only copy the textures. Each slot of such a group reports that no other texture shares a page with it.
- 2026-11-27. Reviewed Poiyomi atlas route. The atlas pass uses a reviewed route table on the two 9.3 rows that Poiyomi 10.x packages bundle. A source review of 2026-11-23 classes every local keyword and every texture of those rows. The table admits 96 of the 104 local keywords and moves the textures of the reviewed features that read the main UV0 coordinate onto companion pages. A companion moves only at selector 0. Its tiling and offset must be identity. Its pan must be zero. Its stochastic flag must be off when it has one. A companion that a clamp inline sampler reads refuses at selector 0. Selectors 1, 2, 3, 4, 5, 8, and 9 keep the texture bound and counted. Selector 6, selector 7, every other coordinate value, and NaN refuse. Decals, internal parallax, flipbook, and glitter refuse as whole keywords. A live value model drops the values of a feature that its keyword turns off from the group key. So an old texture of a turned off refused feature no longer refuses the slot, and two materials that differ only in such dead values share one page set. A saved value of a name that no bundled row declares no longer splits a group. The two engine keywords and every keyword that the review did not class refuse the use. The 9.3.64 release rows keep the plain route.

### Changed
- 2026-12-11. Atlasing is experimental and off by default. The inspector labels the switch **Atlasing (Experimental)**. A component saved with AMUSE 0.1.0 reads the switch as off. Turn it on to atlas an avatar.
- 2026-12-11. The Safe preset turns off both anisotropy acceptance settings. Safe now keeps every unproven triangle on its original material.
- 2026-12-11. The atlas report calls a page set a merge-ready candidate. The report states that AMUSE compared animated properties by name only, and that the sources can stay in the avatar because AMUSE does not check whether another object uses them.
- 2026-11-19. The shared build gates run when alpha separation or atlasing is on. An avatar gets the shared gates for atlasing only when its owner turns atlasing on. One dialog serves both features. An atlas-only build collects no shader consent subjects and opens no unlock window. When both switches are off, AMUSE analyzes, changes, and reports nothing.
- 2026-11-22. The short cause names of the texture refusals say "a route texture" instead of "the main texture", because the texture can be a companion texture. A companion refusal detail names the texture property first.
- 2026-11-22. The atlas grouping key counts only the values that the shader of the row can read. Saved properties are compared by name, not by list position. A saved render queue equal to the shader queue, a keyword that the shader does not declare, and a saved value of a name that the shader does not declare no longer separate two slots. On the lilToon 2.4.1 rows, the values of a feature that its switch turns off do not count, and an assigned texture of a switched-off feature no longer refuses the slot as an unlisted texture, unless a VRChat fallback shader can show that texture. A route texture that a VRChat fallback shader can show stays counted, for example the normal map and the emission map. A `toonstandard` fallback tag keeps every value and every keyword counted. A saved property of an unknown shape stops the key walk with an error.
- 2026-11-28. The atlas pass reads a source texture once per group. A source that a later page of the group reuses stays held between pages. The peak temporary prediction now also charges the held bytes of each source that a page carries but does not use. So a group that spreads one source over several pages can predict a higher peak, and a group near the 4 GiB peak limit can now refuse with its peak value.
- 2026-11-28. The streaming and generated texture captures decode only the mip levels that the proof reads under the preserve-transparency maximum mip level. The verdicts do not change. The proof already ignored the other levels.
- 2026-11-28. The renderer mesh read and the submesh polygon count have one shared implementation in `UnityRendererGeometryExtractor`. The product, research, and test copies are removed.
- 2026-11-28. The atlas route tables share one set of value helpers, `AtlasRouteValues`, for number text, vector text, the identity scale and offset, and the zero vector.
- 2026-11-28. The host lifecycle gate reads the registered package list once per build, not once per package.
- 2026-11-28. The alpha consent check walks the assigned and curve-swapped materials once, not twice.
- 2026-11-29. NDMF 1.15.1 is now a verified version. A source review of NDMF 1.15.0 and 1.15.1 and a Unity run of the vendor test classes on NDMF 1.15.1 verified it. Builds on NDMF 1.15.0 and 1.15.1 no longer ask for consent. A version above 1.15.1 still asks.
- 2026-12-05. AMUSE admits Unity 6000.0.67f1 and newer 6000.0 releases. Unity 2022.3.22f1 stays admitted without consent. A newer 2022.3 release asks for consent. A 6000.0 release above patch 67 asks for consent.
- 2026-12-05. AMUSE admits a VRChat SDK version of the form `M.m.p-beta.N`, such as 3.11.0-beta.2. The gate compares it by its core version `M.m.p`. Other prerelease forms still refuse. The SDK consent ceiling moves from 3.11.0 to 3.12.0, so the 3.11 line runs without consent.

### Fixed
- 2026-11-20. An NDMF manual bake now gives the same AMUSE result as an upload build. The manual bake holds an asset editing batch open, and the readable copy of a streaming texture did not import inside it. So alpha separation refused the textures that needed that copy, and the bake left an empty `Assets/Amuse.StreamingReadback` folder. The copy now leaves the batch and restores it after the copy.
- 2026-11-20. The opaque clone of an alpha separation now keeps the keyword set of its source material. Before, the material copy re-derived the Poiyomi drawer keywords from their properties. A source whose keywords disagreed with those properties could then render a different shader variant after alpha separation.
- 2026-11-27. The build no longer saves unsaved assets when it clones source textures. A temporary texture copy now imports with the source import settings. Alpha separation refuses a dirty source importer with `SourceImporterDirty`, a source file that is not locally accessible with `SourceFileNotLocallyAccessible`, a file lock with `CloneFileInUse`, a denied file access with `CloneFileAccessDenied`, and a failed removal of a temporary clone with `CloneCleanupFailed`. The atlas pass reports these failures as `SourceAcquisitionFailed`.
- 2026-11-28. A Poiyomi packed RGBA metallic or smoothness map no longer refuses for a split channel read that the shader does not run. The shader reads the split sample of a channel only when its split toggle, its PBR switch, and its channel switch are all on. The split selector and split stochastic rules now skip a channel when one of these three switches is 0. So a map that stays bound on another UV channel at the vendor defaults is admitted. A clip or a property block that drives one of these switches refuses while the map is assigned.
- 2026-11-28. Poiyomi alpha writers in matcap, Truchet, and Voronoi now block an opaque proof. The pinned 9.3 shader changes alpha through `_MatcapAlphaOverride` and `_MatcapApplyToAlphaEnabled` on all four matcap slots, through `_TruchetOverrideAlpha`, and through `_VoronoiAffectsMaterialAlpha`. A nonzero value in one of these ten properties now gives Unknown alpha that names the property. Before, a cutout material with matcap alpha override on could be proven opaque. The gate does not read the module keyword, so a nonzero value refuses even when the module is off.
- 2026-11-28. The lilToon alpha mask with scale 1 and value 1 or more now needs a captured red channel to prove the mask term is 1. A half or float mask can hold negative red, and then the shader alpha can be 0. Without a captured red channel, the mask refuses and names `_AlphaMask`.
- 2026-11-28. Two large but finite alpha factors whose product overflows no longer stop the build with an exception. The product now refuses the alpha with a named property.
- 2026-11-28. A red mask capture of an Alpha8 texture through the streaming route now refuses with `UnsupportedFormat`. The shader samples the red of an Alpha8 texture as 0. Before, both the source-image read and the readable-copy read answered red 1, so a mask could be proven opaque where the shader shows it transparent. An R8 or RGB24 import now reads alpha as exactly 1 on the source-image route, as the shader does. Before, that route read the alpha of the source PNG and refused opaque texels.
- 2026-11-28. In the Play mode record, a slot whose separator switch is off now shows the same "Skipped" sentence as the preview. Before, it showed "Splittable" and then "Untouchable". The record reads the same slot verdicts as the preview.
- 2026-11-28. The temporary unlock window compares locked materials by Unity equality. A second managed reference to the same locked material no longer opens a second clone pair.
- 2026-11-28. The research source scan now also bans `Instantiate`, material property writes, keyword writes, and shader state assignments.

## [0.1.0] - 2026-11-15

### Added
- Support for the 9.3 main and Two Pass shaders that Poiyomi 10.x packages bundle. The support covers unlocked materials and locked materials whose recorded original is a 9.3.64 release shader or one of the two bundled 9.3 rows. The bundled locked rows follow the same reconstruction contract as the release rows.

### Fixed
- A material animation binding of a proof-relevant property with a rename suffix now refuses its renderer. The rule is shader-independent and also covers lilToon. The binding name is a proof-relevant property name followed by an underscore and a suffix, for example `material._Color_<suffix>`. Bindings such as a texture's `_TexelSize` or `_HDR` on a texture whose scale-offset AMUSE reads also refuse.
- A locked Poiyomi material refuses unless its recorded original shader name tag equals the resolved shader name. An orphan lock with no recorded original keeps its earlier behavior.
- 2026-10-29. Locked-source alignment proves when the Thry 2.74.3 rules require a compiler guard to stay. Nested lookahead stays inside the proved frame's current branch.
- 2026-10-29. Locked-source alignment shares one validated Properties scan for multiline display strings, rename records, and Gamma attributes. Malformed Properties text refuses instead of guessing material metadata.
- 2026-10-29. The Thry 2.74.3 alignment model matches property reads inside local initializers. It replays the vendor occurrence edits before recording a bake. Literal format follows surviving declarations and stays isolated between block trials.
- 2026-10-29. A single texture sampler declaration no longer creates a false live-use fact in the Thry 2.74.3 alignment model. Real texture reads and exact rename checks stay intact.
- 2026-10-30. Thry 2.74.3 alignment keeps the stream order of frame delimiters when a wrapper that opened inside a preprocessor frame ends after its else or close line. The close is matched once. A frame that the stream leaves without a close refuses.
- 2026-10-30. The locked rebuild accepts the live value of a program-unused operand when its declared default fails the removed condition and the live value holds every removed condition that reads the operand. Real Thry 2.74.3 locks of the bundled 9.3 shader carry such operands, and those locks refused before.
- 2026-10-31. The Thry 2.74.3 alignment model matches a later occurrence of a baked property on one line when another property's unprocessed occurrence sits between the uses. The model splices the recorded print of the first occurrence and the exact replay verifies the line. Real Thry 2.74.3 locks of the bundled 9.3 shader carry such lines, and those lines refused before.
- 2026-11-01. The Thry 2.74.3 alignment model matches a later occurrence of a live property kept under its identifier spelling when another property's unprocessed literal sits between the uses. The model keeps the recorded identifier kind and the exact replay verifies the line. A texture sampling line with two name uses and three sibling bakes carried this shape, and the whole locked family that contained it refused before.
- 2026-11-01. Every analyzed play build reports one untouchable census entry. The entry names how many material slots with how many triangles stayed fully on their original materials with nothing movable. Kept slots print no other console line, so two builds that differ only in silently kept slots left no trace to compare. The census entry closes that gap.
- 2026-11-01. The moved triangle count treats a slot that holds a transient unlock clone as moved even when the applied write returns the same clone instance. The window swap in already replaced the locked original with the reconstruction, so the same-instance write is an expected no-op and the slot's proven triangles still moved. Before, the count depended on material instance identity across the window cycle, so the same avatar reported two different totals in different editor sessions while shipping the same result.
- Play mode results are keyed by the proved global identity of each avatar root. Same-named roots, twins of one prefab, and roots in scenes with duplicate names keep separate results. A rename or a reorder keeps the record. A root without a proved identity, such as an avatar in an unsaved scene or a copy made during Play, holds no record.
- The Show Material Transformations preview rejects a run after any setting change. This includes a change made while background work runs. Changing the setting back does not restore the rejected results. Select Refresh to compute new results.
- The Show Material Transformations preview keeps a recorded refusal cause on the slot row. A closure failure or another named permanent cause now keeps the refusal even when the current material is locked or holds an unreadable streaming texture. The deferred display stays for the valid locked current material and the unnamed streaming capture refusal.
- Poiyomi material semantics no longer fail on static initialization order. The alpha schema now lives in the alpha interpreter before its request initializers. A fresh process that enters the interpreter first initializes the alpha and full requests without error.
- The package listing download menu no longer stacks one download action per menu open. The menu item now holds one stable action that reads the package address stored by the last row-button click. The row button stores its own address on every activation, including when the menu is already open, and a row click no longer also closes the open menu. The download opens in a new tab without an opener relationship.
- 2026-11-05. The locked rebuild verifies a baked texel size by the shape of the baked text alone. The literal must round trip as a float4. Its first two components must equal the reciprocal print of its two size components. The size components must be positive integers. The check no longer compares the bake against a fresh print of the texture on the values snapshot. A texture that changed size or identity after the lock no longer refuses its material. The rebuild also gains one texture identity check. For every texture property, the texture identity that the clone snapshot resolves must equal the texture identity that the locked original snapshot resolves for the same name through the aligned rename mapping. A disagreement refuses with one fixed sentence that names no property. A locked build cycle after the change ran clean. The previously refused slots converted, and the locked cycle total matched the unlocked baseline for the same content.

- 2026-11-06. The build passes and the inspector Refresh button reset the streaming evidence cache with the other session caches through the shared reset helper. Before, the reset list omitted the streaming cache, so a second build or a refresh in one editor session could serve a capture taken before that reset.

### Changed
- AMUSE rebuilds a locked Poiyomi material from its generated locked shader when its recorded original is a 9.3.64 release shader or one of the two bundled 9.3 rows. The build aligns the generated text with the attested original shader text. An edit after the lock that changes what the locked material renders is reproduced on the rebuild, or the build refuses the slot with a named cause. A locked material refuses when a renderer that shows it carries a material property block. A locked material refuses when an animation binds a property that the locked shader bakes, renames, or ignores. The refusal covers every slot of that material on every renderer that shows it. A locked material whose animations bind renamed, baked, or unused properties stays refused until a later curve rewrite. That refusal is a known coverage gap.
- Poiyomi attestation checks the shader file. The check covers the shader name, the file GUID, and the canonical digest. The package name and the package version no longer take part.
- An old 9.x shader file can share a pinned GUID with different bytes. Such a file reports a modified source in the conversion detail.
- The research probe finds the admitted shader file. The probe no longer looks up only the 9.3.64 shader name.
- Stored transformation rows now carry the typed `MaterialTransformationRowKind` through the whole record path. The build pass, the apply pass, the store reader, and the tests name the kind instead of a raw number. The stored numbers 0 through 4 stay unchanged, so records stored earlier in this session still load and draw the same rows.
- Resolved runtime states carry their material slot evidence beside the per-slot results. The build pass and the preview read the paired evidence from the result and no longer derive the slot list a second time. A renderer-wide early refusal keeps empty slot evidence and empty per-slot results. Preparation keeps its own independent slot derivation.
- Capture tests for RGB24 and ARGB32 no longer pin a specific backend's sampling capability. RGB24 keeps its source-format Sample support exemption, and its test checks full-chain opaque alpha. ARGB32 follows the exact sampling gate. Without exact support, its test asserts the real capture refusal with no evidence. With exact support, it checks 255, which passes the opaque predicate, and 128 and 254, which do not.
- The consent scan calls the shared approved-identity predicate instead of spelling its rule again. The earlier attestation filter stays in place. Consent subjects, granted names, and the approved-version flag keep their behavior.
- The build passes reset the eight session caches through one shared helper. The fixed call list now lives in one place. The build-entry reset before the lifecycle refusal and the clone-sweep reset after teardown keep their separate moments and their order.
- The lilToon property contract test no longer pins an exact constant count. The durable contract is at least one property constant, underscore-prefixed values, and unique values. A valid new property constant needs no test edit.

## [0.1.0-pre.10] - 2026-10-21

### Added
- Dry run note for a shader version inside the supported range that does not verify against its measured source. The note names the cause and says the triangles stay unproven.

### Changed
- lilToon 2.4.1 is a measured version. Exact attestation rows now cover 2.3.0 through 2.4.1. Multi container rows cover it too.

## [0.1.0-pre.9] - 2026-10-20

### Added
- Cutout Separator and Transparent Separator sub-switches below the Alpha Separator switch. Presets store both switches.

### Changed
- Preset schema version moves from 4 to 5. The new feature keys are `cutoutSeparator` and `transparentSeparator`. A schema 4 file refuses with the schema version message.
- lilToon 2.3.0 through any version below 2.5 are approved without a consent prompt. The build asks once per build for versions outside that range.

## [0.1.0-pre.8] - 2026-10-19

### Added
- Exact rational polygon alpha classification proving opacity across UV coordinates.
- Non-destructive mesh splitting separating proven-opaque triangles to canonical opaque materials.
- Shader frontends for lilToon (versions 2.3.0 to 2.4.0, with version-aware Multi container rows) and Poiyomi Toon Shader (version 9.3.64, including Two Pass).
- EditMode DryRun preview inspecting avatar materials and expected polygon splits.
- PlayMode build record store caching transformation results for inspection.
- Optimization presets: Safe, Normal, and Aggressive.
- Consent gate prompting before processing unverified shader versions.

### Requirements
- Unity 2022.3.22f1 or compatible 2022.3 LTS release.
- NDMF (Non-Destructive Modular Framework) version 1.14.4 or higher.
- VRChat Avatar 3.0 SDK version 3.10.4 or higher.

### Known Limitations
- Finding 4: Deep material property revalidation is deferred during the Apply pass.
- Finding 9: Large texture dry-runs execute synchronous GPU readbacks that cause brief editor hitches.
