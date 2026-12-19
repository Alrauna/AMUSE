# AMUSE

AMUSE: Alrauna's Material Understanding & Simplification Engine is a non-destructive Unity material optimization project for VRChat avatars built on NDMF. It uses material and shader understanding to reduce avatar rendering and resource cost. Each optimization states which differences it permits and which appearance and avatar controls it preserves.

## Install

VCC and ALCOM both need two repositories, in this order:

1. **NDMF** (the framework AMUSE runs on): add `https://vpm.nadena.dev/vpm.json`.
2. **AMUSE**: add `https://alrauna.github.io/AMUSE/index.json`.

[![Add to VCC](https://img.shields.io/badge/Add%20to%20VCC-AMUSE-8A2BE2)](https://alrauna.github.io/AMUSE/)

Then add the **AMUSE** package to your avatar project from the package manager. VCC shows a one-time warning for any community repository. That is expected.

## Use

Add the **AMUSE Avatar Optimizer** component to the avatar root and build as usual.

- The preset row under the header picks Safe, Normal, or Aggressive.
  Safe turns both anisotropy acceptance settings off. It keeps
  **Allow Out-of-Range Material Slots** and **Allow Depth Test Change on
  Moved Triangles** off, and it never flattens a material. Normal
  and Aggressive enable all four settings. Normal flattens a nearly opaque
  material when fewer than 5 percent of its triangles are unproven.
  Aggressive uses 10 percent and sets Smallest Tested Mipmap to Mip 3.
  Cutout textures use Mip 2.
- The presets also set the three merge settings. Safe sets **Extra
  Memory** to 0 MB and turns **Allow Draw Order Change** off. Normal sets
  8 MB, and Aggressive sets 64 MB. Both turn **Allow Draw Order Change**
  on. Every preset turns **Allow Added Shader Work** off. A new component
  starts with the Normal values. Presets do not change the **Material
  Merging (Experimental)** switch. See **Material merging (experimental)**
  below.
- The two **Accept Anisotropy Differences** toggles and the preset files
  that carry them live in the Alpha Separator Settings. See **Proof modes
  and acceptance** below.
- The first build that meets an unverified shader or host version shows one consent dialog. Accepting treats that source with the nearest verified version's rules. Declining is a total no-op for that build.
- Every refusal is visible in the NDMF report window, with a reason and a hint.
- PC only. Android and Quest builds get a named refusal.
- **Disable AMUSE** on the component makes the build treat it as absent: nothing runs, nothing is reported.
- **Alpha Separator** is on by default. Turn it off to skip alpha separation for that avatar.
- **Atlasing** is experimental and off by default. It moves the main color textures of supported materials onto shared atlas pages. Turn it on to atlas that avatar. See **Atlasing (experimental)** below.
- **Material Merging** is experimental and off by default. It draws supported material slots with fewer materials, so the avatar needs fewer draw calls. Turn it on to merge that avatar. See **Material merging (experimental)** below.
- Alpha separation and atlasing together with d4rkAvatarOptimizer are not validated, as of 2026-12-17. Opt-in gated tests of this repository observe the combined sequence in a disposable project. They are observation, not validation.
- As of 2026-12-17, AMUSE merging passes the automated tests of this repository with d4rkAvatarOptimizer 4.7.5 and with AAO 1.9.22. The d4rk tests are opt-in. A manual upload with each of them is still pending. See **Material merging (experimental)** below.

## Requirements

These versions run without a consent dialog, as of 0.2.0:

- Unity 2022.3.22f1. A newer 2022.3 release asks for consent.
- Unity 6000.0.67f1, for the VRChat SDK 3.11 beta. A newer 6000.0 release asks for consent.
- NDMF 1.14.4 through 1.15.1.
- VRChat SDK 3.10.4 up to, but not including, 3.12.0.

## What AMUSE does

Triangles of an AlphaTest or AlphaBlend material that are proven visually opaque move to an appended submesh with a generated canonical opaque material. Triangles that cannot be proven stay on the original material. One exception exists. The **Minimum Opaque Coverage to Preserve** setting moves a nearly opaque material in full, without proof. Its default is 5 percent, the Normal preset. Safe sets it to 0, so every unproven triangle keeps its material. Tessellation, fur, and gem variants are not admitted. Unsupported means a named refusal with the renderer or material untouched - never a silent guess.

Supported shaders as of 2026-12-19:

- Poiyomi Toon 9.3.64 and the 9.3 shader that Poiyomi 10.x packages bundle, each including Two Pass.
- Poiyomi Toon 10.0.29 and 10.0.32. On both versions, AMUSE checks alpha on Main and Two Pass and can atlas both shaders. It can convert cutout and transparent materials to opaque on Main only. Main keeps the original premultiplication setting. When conversion changes how Transparent mode handles extra lights, Max blending needs an alpha boost of 1 or higher. AMUSE checks each pass of Two Pass separately. It cannot convert Two Pass, but it can keep that material unchanged when a swap uses another material that can convert. A new slot can lose overrides or expose animation. AMUSE skips the split if it cannot prove that each material keeps its appearance. Both shaders support reconstruction of locks from Thry 2.74.4. The manual upload check is still pending.
- lilToon 2.3.0 through any version below 2.5. The build approves these versions without a consent prompt. It asks once per build for versions outside that range. Supported forms include cutout, transparent, outline, one pass and two pass.

Poiyomi requires an exact match to a reviewed shader source. There is no version prompt. For alpha separation only, AMUSE can rebuild a temporary copy of a locked Poiyomi material from its generated shader and recorded original. If AMUSE cannot verify the copy, the slot keeps its locked material. AMUSE restores the locked references before atlasing.

## Atlasing (experimental)

Atlasing is experimental and off by default. It runs after alpha separation. A use is one material slot of one renderer. The pass moves the `_MainTex` region, the main color texture, of each supported use onto shared AMUSE pages. It rewrites UV0 on cloned meshes. It writes one shared material per page. Each page has mip maps and streaming mip maps. Each protected mip level is an exact copy from the source. Source meshes, materials, textures, and import settings stay unchanged.

Atlasing in 0.2.0 does not reduce draw calls or material slots. A page set is a merge-ready candidate. One material configuration serves every slot of the set. AMUSE compared animated properties by name only, so a later merge must check those animations again. The pages add texture memory. The source textures can stay in the avatar, because AMUSE does not check whether another object uses them.

Two slots share one page set when every value that their shader can read is equal. The values are compared by name, not by list position. The saved render queue counts only through the queue that stays in effect. A saved queue that equals the shader queue matches the shader default. A keyword that the shader does not declare does not count. A saved property of an unknown shape stops the key walk with an error.

On the lilToon 2.4.1 rows, the values of a feature that its switch turns off do not count, for example the rim values with the rim switch off. A feature stays counted when an animation or a property block can change its switch. A saved value of a name that the shader neither lists nor declares as a uniform does not count. The names that a VRChat fallback shader can show always count. A `toonstandard` fallback tag keeps every value and every keyword counted. The reviewed Poiyomi rows also leave dead feature values out of the key. Other Poiyomi rows and other lilToon versions use only the rules that hold for every shader.

Atlasing runs only for Windows builds. The supported cases:

- Poiyomi 9.3 main color route. The member texture is `_MainTex` on UV0. The 9.3.64 release shader and its Two Pass form use the plain route. An enabled local feature keyword must be on the allowed list of seven keywords. The required property values must hold, for example the UV selector on UV0, stochastic sampling off, and the ambient occlusion blocker off. The tiling and offset of `_MainTex` must be identity. A fresh material assigns the five neutral textures of the route: `_ToonRamp`, `_SkinLUT`, `_ClothDFG`, `_DistortionFlowTexture`, and `_DistortionFlowTexture1`. Any other assigned texture refuses the use.
- Reviewed Poiyomi route on the bundled 9.3 rows. The two 9.3 rows that Poiyomi 10.x packages bundle use a reviewed route table. A source review on 2026-11-23 read their shader source. The route admits the keywords that the review found safe. It moves textures that reviewed features read at UV0 onto companion pages. A companion moves only at selector 0. Its tiling and offset must be identity. Its pan must be zero. Its stochastic flag must be off when it has one. A companion that a clamp inline sampler reads refuses at selector 0. Selectors 1, 2, 3, 4, 5, 8, and 9 keep the texture bound and counted. Values that an off keyword makes dead leave the material key. Fallback-visible values stay counted. Decals, internal parallax, flipbook, and glitter refuse as whole keywords. Selectors 6 and 7 refuse because those coordinates contain UV0 data. Other selector values and NaN also refuse. A keyword that the review did not class refuses the use.
- Reviewed Poiyomi 10.0 route. Main and Two Pass on 10.0.29 and 10.0.32 use the same rules. AMUSE moves `_MainTex` on UV0 and eligible companion textures such as the bump map and alpha mask on selector 0. UV settings and the back-face shift must leave the coordinates unchanged. A texture that stays bound on UV1, UV2 or UV3 needs that channel on the mesh. An unreviewed keyword or an unsupported texture read stops the use. The shader keywords must agree with the settings and textures that Thry checks when it locks the material. A texture set only on the renderer can also stop the use.
- lilToon main color route. The member texture is `_MainTex` on UV0. The ten exactly attested lilToon rows of versions 2.3.0 through 2.4.1 support it: the opaque, cutout, transparent, outline, one pass, and two pass shaders. Every feature switch must be zero. A use refuses when a feature reads or moves UV0: backface UV shift, parallax, the second and third main textures, glitter, AudioLink, dissolve, UV tile discard on UV0, or ID masks from UV0. The tiling and offset of `_MainTex` must be identity. On versions below 2.4.1 the neutral list is empty, so any other assigned texture refuses the use.
- lilToon 2.4.1 companion textures. On lilToon 2.4.1 the route also moves the textures that lilToon reads at the main UV0 coordinate. Each one goes onto a companion page with the main page layout at its own size: the alpha mask, the normal map, the shadow border mask, the matcap blend mask, the rim color and rim shade textures, the emission map on UV0, the reflection color texture, the main color adjust mask, the second main texture and its blend mask, and on outline rows the outline texture and the outline width mask. A companion size must be the main size divided by one power of two. Its tiling and offset must be identity. A texture behind an off switch does not refuse the use, and its values do not count. A texture that a VRChat fallback shader can show, such as the metallic map, still refuses when no route lists it. A route texture behind an off switch still counts when a VRChat fallback shader can show it, for example the normal map or the emission map, so different textures there keep the slots apart. A texture on another UV channel stays bound. `_BaseMap` and `_BaseColorMap` get the main page, because no lilToon code reads them. The matcap textures stay bound. The second main texture may be on, but not as a decal, not turned, not animated, and without dissolve. The third main texture still refuses.
- Exact rows only. Version consent does not extend to atlasing. An approved lilToon version that is not an exact row refuses. A lilToon Multi material refuses with its own name. The atlas pass refuses any material that is still locked, including Poiyomi. An unlocked opaque material that alpha separation created can atlas.

Every refused use prints one console line. The line names the slot and the renderer. The slot keeps the bindings it had. A slot that alpha separation moved keeps that result. Three causes stop the whole pass for the avatar:

- The build target is not Windows.
- The stored maximum page size is outside 1 to 8192.
- The stored protected mip level count is outside 1 to 14.

The other causes refuse one slot:

- The renderer is not a mesh or skinned mesh renderer, has no mesh, or the slot has no material.
- An animation changes the mesh, the slot count, the slot material, or a route property.
- A property block targets the member texture, its transform, or a condition property.
- The shader matches no attested row, the material is locked, or the attested row has no route table.
- A feature keyword or a required value is outside the route.
- On a reviewed Poiyomi row, the material turns on no keyword of a shader mode that has no off state. Unity then draws the first keyword of the mode.
- The main texture is missing. The main texture or a companion texture is not 2D, not an asset on disk, or in a format or wrap mode the page cannot copy. A companion size is not the main size divided by one power of two.
- On an outline row, a companion reads the main texture sampler, and the outline texture sampler differs from the main texture sampler.
- The tiling or offset is not identity.
- The mesh has no UV0, or a UV value of the use lies outside the unit square.
- The material keeps a texture on a UV channel other than UV0, or reads such a channel as data, and the mesh lacks that channel. Unity then reads UV0 in its place, and the atlas changes UV0.
- The source mip chain is too short or not block aligned at a protected level.
- The region does not fit an empty page of the maximum size.
- A budget or a failed source read refuses the whole group.
- All slots of a group use the same source textures. A page would only copy them, so the group builds no page.
- The slot shares its mesh part with another slot, the part is not triangles, or the part has no triangles.

The budget has three values, set on 2026-11-21 from measurements of production code on public fixtures:

- Group factor. The pages of one group may hold at most 25 percent more bytes than the source textures of the group. The factor is 5/4. Borders and packing gaps are the only cause of a ratio above 1. The public fixtures measure at most 1.061. A small texture with anisotropic filtering gets a border of 16 texels on each side. So a group of small textures, for example 8 by 8 texels, refuses.
- Avatar limit. The pages of one avatar may hold at most 524,288,000 bytes in total. This is 500 MiB. It is the VRChat SDK limit for the uncompressed size of a PC avatar bundle.
- Peak limit. Building one group may hold at most 4,294,967,296 bytes of editor memory at one time. This is 4 GiB. A full 8192 page with up to five distinct 8192 by 8192 RGBA32 sources stays inside the limit. A sixth such source refuses the group.

A budget refusal line states its value and its limit in megabytes and in bytes.

The build console shows one summary entry per avatar. It counts the atlased material slots out of all slots. It counts the slots that did not atlas per cause. Each page set entry lists its pages and its slots. Each refused slot entry names the slot, the renderer, and the material. Its description ends with the exact value that stopped the slot, for example a property and its value. Click the renderer, the material, or the texture under an entry to select it.

The **Atlasing (Experimental)** switch sits below the **Alpha Separator** block on the component. It is off by default. Turn it on to atlas that avatar. Open **Settings**, turn on **Advanced Settings**, and open **Atlas Settings** for the numeric settings. **Maximum Page Size** defaults to 8192. Its range is 1 to 8192. **Protected Mip Levels** defaults to 1. Its range is 1 to 14. A stored value outside its range shows a warning in the inspector. The build refuses it. Presets do not read or write the atlas settings.

Vertex effects can make the shader sample mip levels beyond the protected range. For example, a large vertex offset or a turn toward the camera can change the color near a rim. Increase **Protected Mip Levels** to protect more of the mip chain.

Each placement on a page gets a border of copied texels. The border keeps anisotropic sampling away from neighboring regions. The border is sized for an anisotropy ratio of 16. Ratio 16 is the highest anisotropic level in Unity. The anisotropy part of the border is 1 texel at anisotropy level 0 and 16 texels at any other level. The reach measurement of 2026-11-20 gave 1.326 texels at anisotropy level 0 and 14.564 texels at anisotropy level 16. Each value is a Euclidean distance in base level texels. This evidence comes from one GPU. That one measurement is the stated limit of the border guarantee.

The **Show Material Transformations** view has an **Atlasing** view below the **Alpha Separator** view. The Alpha Separator view excludes atlasing, and its label states this. The Atlasing view is described in [Show Material Transformations](#show-material-transformations). The build console lists the final atlas results.

## Material merging (experimental)

Material merging is experimental and off by default. Turn on **Material Merging (Experimental)** on the component to merge that avatar. The merge pass runs after atlasing, as the last AMUSE pass. It runs only for Windows builds. A use is one material slot of one renderer. A merge group is a set of uses that end up drawn by one material.

As of 2026-12-17, merging supports the exact lilToon 2.4.1 rows only: the opaque, cutout, transparent, outline, one pass, and two pass shaders. Version consent does not extend to merging. Other lilToon versions do not merge. lilToon Multi, fur, gem, refraction, tessellation, overlay, and fake shadow shaders do not merge. Poiyomi materials do not merge.

Merging has two stages. The cheaper stage goes first.

1. Equal materials. Uses whose materials render alike share one of those materials. AMUSE generates no shader, so the GPU work stays the same. The values are compared like the atlas key: by name, with dead feature values left out and fallback-visible values always counted. This stage runs under every preset, Safe included.
2. Generated shaders. Uses whose materials differ in their values share one generated lilToon shader. Each use gets a material ID. The shader reads the values of each ID from a small table texture. Values that are equal for every ID stay plain material values. One group holds at most 32 IDs and at most 65,536 bytes of table data.

A generated shader keeps the VRChat fallback of its source. lilToon materials usually carry no fallback tag, so VRChat picks the fallback by words in the shader name, such as Toon, Cutout, Transparent, and Outline. The generated shader name keeps those words. A material with its own fallback tag keeps that tag.

Transparent uses and uses that write no depth merge only in one case. Their render queue must be above 2500, and their shader must draw one color pass on every light path. On the admitted rows, only the one pass transparent shader without outline does that. Other rows draw a second pass under a pixel light, for the outline, or for the back faces. A merge would change the order of those passes where the slots overlap. In queue 2500 and below, Unity can draw the parts of one renderer out of their order. So a merge could change the overlap there too. lilToon's default transparent queue is 2460, so those materials never merge. The merge test fixtures measured both causes on Unity 6000.0.67f1.

Two modes form groups:

- Within one renderer. AMUSE joins the uses of one renderer into one part of a cloned mesh. This mode always runs. It also covers renderers that AAO merged before AMUSE runs.
- Shared material for d4rk. AMUSE predicts which renderers d4rkAvatarOptimizer will merge. Their uses get one shared material, and d4rk then merges the meshes and the slots. Each use renders as before on its own renderer, even when d4rk does not merge it. A wrong prediction only loses the saving. The report counts the merged uses whose saving needs d4rk.

The material ID lives in UV0.zw of a cloned mesh. AMUSE writes it only when no material that the renderer can show reads those components. The mesh must hold no data there.

A merge keeps every animation. Every use shows the value it showed before, in every admitted state. While the animator runs, Unity writes one value of an animated property to every slot of a renderer. While it does not run, each slot shows its own material value. So inside one renderer, an animated property must have the same value on each merged slot. Material swaps merge inside one renderer. Each set of swap targets becomes one material, and the swap clips switch the merged slot between them. A clip that swaps some slots of a group must swap all of them. Swapped slots on different renderers do not merge.

A texture that is equal on every use of a group stays shared. A texture that differs takes one of two routes:

- Texture arrays come first. A texture that the VRChat fallback cannot see goes into a texture array. Each layer is an exact copy at every mip level. The textures must match in size, format, mip count, color space, and sampler settings.
- Atlas pages come second. A texture that the VRChat fallback can see goes onto atlas pages, because the fallback cannot read an array. A texture that an array cannot hold also goes onto pages when the atlas route of the row admits it. When a group uses atlas pages, every other differing texture that the pages carry also moves onto the pages. Pages keep the atlas mip rule: only the protected mip levels are exact copies. Merging uses the atlas route even when the Atlasing switch is off.

The merge settings sit in **Merge Settings**. Open **Settings**, turn on **Advanced Settings**, and open **Merge Settings**.

- **Extra Memory (MB)** is the most memory that merging may add to the avatar. It counts texture arrays and atlas pages whose sources stay in use, table textures, and added vertex data. The range is 0 to 500. 1 MB is 1,048,576 bytes. A value of 0 allows only merges that add no memory. A stored value outside the range shows a warning, and the build refuses it. Groups take the budget in a fixed order: the most slots saved per byte first, then the earliest use. When the budget drops a generated group, its uses still merge with equal materials where they can.
- **Allow Draw Order Change** allows a merge of opaque and cutout uses that write depth and do not draw next to each other in one renderer. Their draw order can then change. Overlapping parts at equal depth can then look different. Uses that blend or write no depth never merge this way.
- **Allow Added Shader Work** allows a merge in which a use runs shader code it did not run before. lilToon turns its features on and off with material values, so a lilToon merge adds no shader work. As of 2026-12-17, this setting changes no merge.

The presets set these values:

| Preset | Extra Memory | Allow Draw Order Change | Allow Added Shader Work |
| --- | --- | --- | --- |
| Safe | 0 MB | off | off |
| Normal | 8 MB | on | off |
| Aggressive | 64 MB | on | off |

A new component and Reset use the Normal values. Safe still merges equal materials, because they add no memory. Normal is sized for the material IDs of a large avatar and small texture arrays. Aggressive allows arrays of many distinct textures.

Three causes stop merging for the whole avatar:

- The build target is not Windows.
- Extra Memory is outside 0 to 500 MB.
- AMUSE could not read the animation graph.

The other causes keep one use apart. The use keeps its material, and the console names the exact value:

- The renderer is not a mesh or skinned mesh renderer, has no mesh, or the slot has no material. The mesh part is not triangles, or another slot draws it too.
- The shader is not an exact supported row, or AMUSE cannot merge that kind of shader.
- The render state, the keywords, or the enabled passes differ.
- A value that the VRChat fallback can show differs. For example, two lilToon materials that differ only in `_Color` merge only when their VRChat fallback is Hidden.
- An animation changes the mesh, the slot count, or a value that AMUSE cannot merge. An animation changes a renderer value that AMUSE does not know. A clip swaps some slots of a group but not the others.
- A property block sets a value that differs between the uses. A particle system emits from the renderer.
- Merging would change the draw order, or the use blends with a use on another renderer. A transparent use or a use that writes no depth needs a queue above 2500 and a one pass shader.
- Another renderer of the avatar has the same path. An animation on that path could then reach the wrong renderer.
- The mesh already holds data in UV0.zw, or a material reads it.
- Another renderer uses the same mesh and merges it differently.
- A texture cannot reach every use of the group, or AMUSE could not read a source texture.
- The group has too many IDs or too much table data.
- The group needs more memory than Extra Memory allows.
- d4rk writes UV0.zw itself, d4rk rewrites every shader, or the material ID could stop d4rk from merging a mesh.

d4rkAvatarOptimizer 4.7.5 and 4.7.6 are pinned. AMUSE reads the d4rk settings and runs no d4rk code. The shared-material mode runs only when one d4rk component of a pinned version merges skinned meshes with standard settings on this build path. When d4rk writes UV0.zw itself, or writes material properties as static values, only equal materials merge. When AMUSE cannot read a d4rk setting, the version is not pinned, or the avatar holds more than one d4rk component, AMUSE writes no material ID, so only equal materials merge. When AMUSE writes a material ID on a renderer that d4rk may merge, it also widens UV0 on the other renderers that d4rk may merge. So d4rk still merges what it merged before. The added vertex data counts against Extra Memory.

AAO 1.9.22 Trace and Optimize runs before AMUSE. AMUSE merges inside the renderers that AAO merged. AAO does not merge a renderer whose material an animation swaps, so swapped slots merge only inside their own renderer.

As of 2026-12-17, the automated tests of this repository pass with d4rk 4.7.5 and AAO 1.9.22. The d4rk tests are opt-in. d4rk 4.7.6 has the same merge rule as 4.7.5. A manual upload with each of them is still pending.

AMUSE changes only the build copy of the avatar and AMUSE-owned clones. Source meshes, materials, textures, import settings, animations, and prefabs stay unchanged.

The **Show Material Transformations** view has a **Material Merging** view. It runs the merge analysis of a build on the avatar in the scene. It shows each group and each use that does not merge, with its cause. A build can differ, because other tools and the earlier AMUSE steps change the avatar first. The d4rk settings of a build can also differ. The build console lists the final merge results.

## Proof modes and acceptance

Open **Settings**, turn on **Advanced Settings**, and open **Alpha
Separator Settings**. The Transparent submenu holds the proof settings
for transparent materials. The Cutout submenu holds the matching
settings for cutout materials. You find two toggles there: **Accept
Desktop Anisotropy Differences** and **Accept Mobile Anisotropy
Differences**. The **Active Sampling Proof** row shows the proof mode
the current build target reads. New components start with both toggles
on. The Normal and Aggressive presets keep them on. The Safe preset
turns them off.

With a toggle off, the proof is conservative. The proof keeps anisotropic
evidence, so some triangles may not prove. With a toggle on, the proof is
accepted. AMUSE proves opacity without anisotropic footprints. VRChat can
filter textures anisotropically, so converted parts can lose transparency
near texture edges or at oblique views.

Acceptance changes the proof scope. It does not change how Unity filters
your textures at runtime.

The Android and iOS build targets select the mobile acceptance setting.
AMUSE texture capture does not support these targets. The setting does
not enable mobile conversion, and an Android build keeps its named
refusal. Any other build target has no sampling-policy selection. The
build reports the missing policy and keeps the conservative output.

The last build status and the build report name the selected proof mode.
They name it even when no triangle moves.

Custom preset files use schema version 6. A schema 5 file refuses with
the schema version message. To migrate a version 5 file, set
`"schemaVersion": 6` and add `extraMemoryMegabytes`,
`allowAddedShaderWork`, and `allowDrawOrderChange` to its settings. The
Normal values are `8`, `false`, and `true`. To migrate a version 4 file,
first make it version 5: set `"schemaVersion": 5` and add
`"cutoutSeparator": true` and `"transparentSeparator": true` to its
features. Then make it version 6. To migrate a version 3 file, set
`"schemaVersion": 4` and add the four cutout keys to its settings:
`cutoutPreserveTransparencyMaxMipLevel`,
`cutoutPreserveTransparencyMinTextureSize`,
`cutoutMinimumOpaqueCoveragePercent`, and
`cutoutMinimumOpaqueCoverageToPreservePercent`. Then make it version 5.
Then make it version 6. To migrate a version 2 file, first make it
version 3: set `"schemaVersion": 3` and add
`"minimumOpaqueCoverageToPreservePercent"`. Then make it version 4, 5,
and 6 in turn. To migrate a version 1 file, first make it version 2: set
`"schemaVersion": 2` and add `"acceptDesktopAnisotropyDifferences"` and
`"acceptMobileAnisotropyDifferences"`. Then make it version 3, 4, 5, and
6 in turn.

A brand-new component's first cutout edit in the session that adds it is
replaced once by the transparent values. Every later edit sticks.

### Show Material Transformations

Open the Show Material Transformations foldout on the AMUSE component to see what the Alpha Separator would do on this avatar. The nested Alpha Separator view runs the same proof on the avatar in the scene. Each material slot displays as two lines: the top line displays the target mesh renderer and source material side by side, and the bottom line reports the transformation status.
The view reads the scene state. Other tools can change the avatar later during a build, and some tools add animations the build must obey. This view cannot see those changes. A run in Play mode or an upload shows the true result. The first open measures textures on the GPU. It can take a moment. The Refresh button recomputes everything.
If a setting changes after a preview run starts, the preview rejects that run and hides its results. It shows the settings-changed message. Changing the setting back does not restore the rejected results. Select Refresh to compute new results.

The nested Atlasing view runs the atlas analysis of a build on the avatar in the scene. It shows a summary sentence and one box per page set. A box lists the pages and the renderer and material of each slot. The **S** button selects the materials of the set. The **Not atlased** list shows each slot that did not atlas with its cause. Point at a cause to read the full console text and the hint. The view computes when it opens, when an atlas setting changes, and on Refresh. A build can still differ, because other tools change the avatar first and a build drops a group when it cannot read a texture.

### Play mode results

Enter Play mode and AMUSE measures the avatar in the scene. The inspector then shows the accurate Play mode result instead of the preview. A banner marks that state.

Each result belongs to one avatar root. The key is the global identity of that root in the saved scene. During Play, the same root is matched by a live native reference, so a rename or a same-name copy during the build cannot swap results between avatars. Results live in the editor session and end with it.

A root without a proved identity never holds a result. An avatar in a scene that was never saved, or a copy created during Play, reads as new. Its key is empty, so nothing saves, loads, or clears for it.

The Refresh button is per root. It clears only the record of the avatar you refresh. Other avatars keep their own records.

## Reading the console reports

One material on several slots prints one report line per slot. The repetition is deliberate, so a manual test can read the full list.

When a slot's refusal comes from a texture the route could not read, the slot's single line names the texture property, the channel, and the reason. A texture line on its own means the slot kept its proof and the line is a diagnostic only.

Every refusal line names its cause. A conversion refusal names the material that refused. A locked-material refusal says why AMUSE did not rebuild the locked material. The cause can be a property block on a renderer or an animation that the locked shader reads differently. A closure refusal names the renderer and the way the closure failed. A format refusal names the storage format and the texture. A Poiyomi alpha mask refusal names the alpha mask.

The atlas pass prints one line per page set. The line names the shader row. It states that the set is a merge-ready candidate, the bytes the pages add, and the bytes of the sources that can stay in the avatar. It also states that atlasing in 0.2.0 does not reduce draw calls or material slots.

The merge pass prints one summary entry per avatar. It counts the merged material slots out of all slots. It states the merge groups and the memory they add. It counts the merged slots that save a draw call only when d4rk merges their meshes. It counts the slots that did not merge per cause, the most frequent cause first.

Each merge group prints one line. The line names the shader row, the mode, and the stage. It states the route of each texture and the memory the group adds. It lists every slot, and a generated group names the ID of each slot.

A slot that did not merge prints one line. The line names the material slot, the renderer, and the material. Its description names the cause and ends with the exact value that stopped the merge. A budget refusal states the memory that the merge would add and the Extra Memory limit, each in megabytes and in bytes.

When AMUSE changed the material slots or the texture bytes of an avatar, the build prints one footprint line. The line states the material slots of the mesh renderers before and after AMUSE. It also states the bytes of the 2D textures and texture arrays that their materials hold, before and after AMUSE. Each alpha separation split adds one material slot. Atlas pages and texture arrays add texture memory. A merge within one renderer removes material slots. Compare these numbers with the performance rank that the VRChat SDK shows.

A refused atlas use prints one line. The line names the material slot and the renderer. A budget refusal states its value and its limit in bytes.

NDMF may print "changed outside of NDMF animator services; cloning a second time" between AMUSE pass lines. Those lines are NDMF re-cloning controllers that an upstream tool changed. They are not AMUSE failures, and AMUSE reads the re-cloned state, so its evidence stays current.

The last build status shows in every AMUSE Avatar Optimizer inspector in the editor session. It describes the session's most recent AMUSE build, and the text names the build path.

## Development

See [docs/development-setup.md](https://github.com/Alrauna/AMUSE/blob/main/docs/development-setup.md) for the path from a fresh clone to Unity, and [docs/architecture/vision.md](https://github.com/Alrauna/AMUSE/blob/main/docs/architecture/vision.md) for the design direction. Tests run through the Unity Test Runner, EditMode mode.
