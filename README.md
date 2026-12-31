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
- Safe sets **Extra Memory** to 0 MB and turns **Allow Draw Order Change** off.
  Normal sets 8 MB and Aggressive sets 64 MB. Both allow draw order changes.
  Presets set native transformation quality. They never turn on merging,
  atlasing or native transformations, or set your individual limits.
- The two **Accept Anisotropy Differences** toggles and the preset files
  that carry them live in the Alpha Separator Settings. See **Proof modes
  and acceptance** below.
- The first build that meets an unverified shader or host version shows one consent dialog. Accepting treats that source with the nearest verified version's rules. Declining is a total no-op for that build.
- Every refusal is visible in the NDMF report window, with a reason and a hint.
- PC only. Android and Quest builds get a named refusal.
- **Disable AMUSE** on the component makes the build treat it as absent: nothing runs, nothing is reported.
- **Alpha Separator** is on by default. Turn it off to skip alpha separation for that avatar.
- **Atlasing** is experimental and off by default. It moves the main color textures of supported materials onto shared atlas pages. Turn it on to atlas that avatar. See **Atlasing (experimental)** below.
- **Material Merging** is experimental and off by default. It can remove compatible slots or share materials. Sharing alone does not remove a draw.
- A new component uses Safe quality for native changes. Choose Normal or Aggressive to allow more combinations. You still need to enable the features you want.

## Requirements

As of 2026-12-30, these versions run without a consent dialog:

- Unity 2022.3.22f1. A newer 2022.3 release asks for consent.
- Unity 6000.0.67f1, for the VRChat SDK 3.11 beta. A newer 6000.0 release asks for consent.
- NDMF 1.14.4 through 1.15.4.
- VRChat SDK 3.10.4 up to, but not including, 3.12.0.

## What AMUSE does

Triangles of an AlphaTest or AlphaBlend material that are proven visually opaque move to an appended submesh with a generated canonical opaque material. Triangles that cannot be proven stay on the original material. One exception exists. The **Minimum Opaque Coverage to Preserve** setting moves a nearly opaque material in full, without proof. Its default is 5 percent, the Normal preset. Safe sets it to 0, so every unproven triangle keeps its material. Tessellation, fur, and gem variants are not admitted. Unsupported means a named refusal with the renderer or material untouched - never a silent guess.

Supported shaders as of 2026-12-30:

- Poiyomi Toon 9.3.64 and the 9.3 shader that Poiyomi 10.x packages bundle, each including Two Pass.
- Poiyomi Toon 10.0.29, 10.0.32 and 10.0.33. On all three versions, AMUSE checks alpha on Main and Two Pass and can atlas both shaders. It can convert cutout and transparent materials to opaque on Main only. Main keeps the original premultiplication setting. When conversion changes how Transparent mode handles extra lights, Max blending needs an alpha boost of 1 or higher. AMUSE checks each pass of Two Pass separately. It cannot convert Two Pass, but it can keep that material unchanged when a swap uses another material that can convert. A new slot can lose overrides or expose animation. AMUSE skips the split if it cannot prove that each material keeps its appearance. Both shaders support reconstruction of locks from Thry 2.74.4 and 2.74.5. The manual upload check is still pending.
- lilToon 2.3.0 through any version below 2.5. The build approves these versions without a consent prompt. It asks once per build for versions outside that range. Supported forms include cutout, transparent, outline, one pass and two pass.

Poiyomi requires an exact match to a reviewed shader source. There is no version prompt. For alpha separation only, AMUSE can rebuild a temporary copy of a locked Poiyomi material from its generated shader and recorded original. If AMUSE cannot verify the copy, the slot keeps its locked material. AMUSE restores the locked references before atlasing.

## Atlasing (experimental)

Atlasing is experimental and off by default. It runs after alpha separation. A use is one material slot of one renderer. AMUSE moves supported `_MainTex` regions onto shared pages, rewrites UV0 on mesh copies and creates a shared material per page. It keeps streaming and non-streaming uses separate. Source meshes, materials, textures and import settings stay unchanged.

Atlasing alone does not reduce material slots. Enable **Material Merging** to combine compatible slots after atlas creation. AMUSE checks the final materials and animations again. Atlas pages can add memory because other objects can still hold the original textures.

AMUSE tries rectangles first. For separated UV islands it can pack the pieces more tightly on one page. The companion pages use the same layout. When islands compete, both layouts need an exact common lower mip chain. Increasing the page size does not relax these checks.

**Protected Mip Levels** starts at 1. This protects the most detailed level. If AMUSE needs a readable copy, it checks the imported content against the loaded texture. A missing or different content hash stops that group. AMUSE does not reimport your original texture. It can regenerate and compress less detailed levels outside the protected range. Check fine patterns and shading at a distance. Protecting more levels can make a page too large.

Two slots share one page set when every value that their shader can read is equal. The values are compared by name, not by list position. The saved render queue counts only through the queue that stays in effect. A saved queue that equals the shader queue matches the shader default. A keyword that the shader does not declare does not count. A saved property of an unknown shape stops the key walk with an error.

On the lilToon 2.4.1 rows, the values of a feature that its switch turns off do not count, for example the rim values with the rim switch off. A feature stays counted when an animation or a property block can change its switch. A saved value of a name that the shader neither lists nor declares as a uniform does not count. The names that a VRChat fallback shader can show always count. A `toonstandard` fallback tag keeps every value and every keyword counted. The reviewed Poiyomi rows also leave dead feature values out of the key. Other Poiyomi rows and other lilToon versions use only the rules that hold for every shader.

Atlasing runs only for Windows builds. The supported cases:

- Poiyomi 9.3 main color route. The member texture is `_MainTex` on UV0. The 9.3.64 release shader and its Two Pass form use the plain route. An enabled local feature keyword must be on the allowed list of seven keywords. The required property values must hold, for example the UV selector on UV0, stochastic sampling off, and the ambient occlusion blocker off. The tiling and offset of `_MainTex` must be identity. A fresh material assigns the five neutral textures of the route: `_ToonRamp`, `_SkinLUT`, `_ClothDFG`, `_DistortionFlowTexture`, and `_DistortionFlowTexture1`. Any other assigned texture refuses the use.
- Reviewed Poiyomi route on the bundled 9.3 rows. The two 9.3 rows that Poiyomi 10.x packages bundle use a reviewed route table. A source review on 2026-11-23 read their shader source. The route admits the keywords that the review found safe. It moves textures that reviewed features read at UV0 onto companion pages. A companion moves only at selector 0. Its tiling and offset must be identity. Its pan must be zero. Its stochastic flag must be off when it has one. A companion that a clamp inline sampler reads refuses at selector 0. Selectors 1, 2, 3, 4, 5, 8, and 9 keep the texture bound and counted. Values that an off keyword makes dead leave the material key. Fallback-visible values stay counted. Decals, internal parallax, flipbook, and glitter refuse as whole keywords. Selectors 6 and 7 refuse because those coordinates contain UV0 data. Other selector values and NaN also refuse. A keyword that the review did not class refuses the use.
- Reviewed Poiyomi 10.0 route. Main and Two Pass on 10.0.29, 10.0.32 and 10.0.33 use the same rules. AMUSE moves `_MainTex` on UV0 and eligible companion textures such as the bump map and alpha mask on selector 0. UV settings and the back-face shift must leave the coordinates unchanged. A texture that stays bound on UV1, UV2 or UV3 needs that channel on the mesh. An unreviewed keyword or an unsupported texture read stops the use. The shader keywords must agree with the settings and textures that Thry checks when it locks the material. A texture set only on the renderer can also stop the use.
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

In addition to the avatar's **Extra Memory** allowance, atlas pages have three safety limits:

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

As of 2026-12-21, merging supports the exact lilToon 2.4.1 opaque, cutout, transparent, outline, one pass and two pass shaders. Version consent does not extend to merging. Other lilToon versions do not merge. lilToon Multi, fur, gem, refraction, tessellation, overlay and fake shadow shaders do not merge.

AMUSE can also merge identical unlocked materials on the supported Poiyomi Toon 9.3 and 10.0 Main shaders. Use opaque or cutout mode with depth writing and the usual opaque blend settings. Two Pass, EarlyZ and stencil writes are not supported. **Merge Poiyomi Outlines** allows verified opaque outlines on 10.0.32 and 10.0.33 Main. If a check fails, the report names the unsupported setting.

As of 2026-12-26, AMUSE tries the original shader first. Only **Atlasing** can create pages. Turn it off to keep the original texture coordinates. **Map Shader Settings** can still add a row number to a spare UV0 component on a mesh copy.

Normal and Aggressive can combine different opaque materials on lilToon 2.4.1 or unlocked Poiyomi Toon 10.0.32 and 10.0.33 Main. Turn on **Material Merging** and **Allow Draw Order Change**. Turn on **Atlasing** for different texture bindings or tint baking. Each group needs the same shader and compatible render settings. Static groups exclude animated inputs, swaps and renderer overrides.

- **Base and Fallback RGB** starts at zero. Set a limit from 1 to 255 and turn on **Bake Native Textures** to let AMUSE bake static tints into the main texture. Normal uses half the limit and Aggressive uses the full limit in steps of 1/255. AMUSE checks sampled base and fallback colors in OKLab across protected mip levels. Alpha must stay the same. This is not a final screen pixel limit. Distant mip levels and lighting can still look different. Block compression also needs **Allow Recompression**.
- **Generate Merge Shaders** starts off. It also needs **Allow Added Shader Work**. When a stock page cannot fit a shadow strength mask or backlight texture, a build-only shader can keep the two regions and their texture coordinates separate. Each routed input adds one sample at its sampling site. This can increase build time and shader cost. This setting does not allow tint baking.
- **Map Shader Settings** starts off. It needs **Generate Merge Shaders**, **Allow Added Shader Work** and space in both **Parameter Maps** and **Extra Memory**. It works in linear color on Direct3D 11. It stores different static settings such as smoothness, metallic, normal strength and shadow color in a small texture. Each part keeps its own values. AMUSE uses atlas regions or a spare UV0.z to select a row. Matching textures need no atlas.
- AMUSE packs four changing values per texture read. Normal allows up to 8 extra reads per fragment in each affected pass. Aggressive allows up to 16. AMUSE tries 8 bits per value and then 16 bits if needed. Rounding can change the look. These limits control storage error, not final pixels.
- **Allow Simpler Fallback** starts off. If VRChat blocks the shader, this lets the first slot supply shared fallback settings. Check the listed settings before you enable it. This does not allow different alpha or render states.

Open **Show Material Transformations** to see the chosen pages and mapped settings. The preview is a prediction. The build can reject a group if it cannot verify the textures or shader. Check the result under different lights and at a distance.

For lilToon, AMUSE ignores proven inactive values but counts values a fallback shader can show. For Poiyomi, saved values and keywords must match except for the specific changes you allow.

Transparent uses and uses that write no depth merge only in one case. Their render queue must be above 2500, and their shader must draw one color pass on every light path. On the admitted rows, only the one pass transparent shader without outline does that. Other rows draw a second pass under a pixel light, for the outline, or for the back faces. A merge would change the order of those passes where the slots overlap. In queue 2500 and below, Unity can draw the parts of one renderer out of their order. So a merge could change the overlap there too. lilToon's default transparent queue is 2460, so those materials never merge. The merge test fixtures measured both causes on Unity 6000.0.67f1.

As of 2026-12-27, Normal and Aggressive can share materials across separate renderers with **Allow Draw Order Change**. AMUSE can spend the memory and shader work you allow to reduce the number of distinct assigned materials. It favors direct slot savings first unless your rank or memory settings take priority. Sharing alone saves no slots or draws. Safe keeps the previous rules.

Clothing and accessories keep their own switches. **Consolidate Texture Inputs** needs **Atlasing**. It can share resident textures across these parts. Streaming textures keep separate lifetimes. **Allow Simpler Fallback Images** lets a blocked shader omit a routed normal or emission image. It needs generated shaders and added shader work. Sharing does not require d4rk.

On Windows Editors 2022.3.22f1 and 6000.0.67f1, AMUSE can reuse identical static opaque **Unity Standard** materials in the Built-in Render Pipeline. It keeps the original shader and textures. Animated, swapped and overridden inputs stay separate.

AMUSE reports these slot savings separately:

- Within one renderer. AMUSE joins the uses of one renderer into one part of a cloned mesh. This mode always runs. It also covers renderers that AAO merged before AMUSE runs.
- **Join Compatible Renderers** can combine compatible parts on the build copy when this removes a draw. It needs **Allow Draw Order Change** and enough **Extra Memory**. Parts that switch separately keep their renderers.
- Shared material for d4rk. AMUSE predicts which renderers d4rkAvatarOptimizer will merge. Their uses get one shared material, and d4rk then merges the meshes and the slots. Each use renders as before on its own renderer, even when d4rk does not merge it. A wrong prediction only loses the saving. The report counts the merged uses whose saving needs d4rk.

AMUSE can merge synchronized material swaps within one renderer. A clip must swap all slots in the group together. **Merge Animated Inputs** can redirect supported animation curves on the build copy. Independent controls need generated shader work. Unsupported controls and swaps stay separate.

### Native transformations (experimental)

Open **Settings**, turn on **Advanced Settings**, then open **Merge Settings**. Native transformations start off. They can save material assets or shader work without merging draws. They do not authorize atlasing or changing shader code. A control that an animation, material swap or property block can change may rule out a particular transformation without stopping unrelated changes. AMUSE keeps the original fallback behavior (Strict).

As of 2026-12-28, the native recipes target lilToon 2.4.1 opaque and the reviewed Poiyomi 9.3, 10.0.29, 10.0.32 and 10.0.33 Main sources. The exact source, enabled passes and compiled features must match.

- **Normalize Exact** can share inactive settings or replace a verified uniform binary shadow mask with its effective strength.
- **Bake Native Textures** folds a binary backlight tint into its color map or shadow strength into its mask. In a linear project AMUSE checks the result against the effective imported texture at every mip. It can use verified PNG or TGA data, or supported effective texture data including desktop BC1 and BC3. **Allow Resampling**, **Allow Downscaling** and **Allow Recompression** are separate choices. Without resampling, downscaling needs an existing lower mip. Only **Allow Streaming Loss** lets a bake replace a fully available streaming input with a non-streaming output. This can increase memory use.
- **Pack Native Channels** can share the red shadow mask and green second MatCap mask of compatible Poiyomi materials. Alpha must match at every mip.
- **Generate Parameter Maps** can store different lilToon shadow strengths in a native UV0 map. It needs **Allow Added Shader Work** for the extra sample, enough space in **Parameter Maps** and **Extra Memory**, and a quality level that permits the cost. It does not turn on **Map Shader Settings**.
- **Fold Static Layers** can combine non-overlapping second and third lilToon layers with matching point sampling. **Simplify Static Effects** can remove a transparent second layer or zero backlight. Removing weak but visible backlight also needs **Allow Approximate Removal** and a sufficient **Backlight RGB** limit.
- **Approximate Lighting** and **Lighting Limit** control monochrome lighting. A nonzero limit under **Native approximation limits** opts in separately for shadow strength, roughness, backlight color, HDR intensity, HDR chromaticity or decoded normal angle. The limits start at zero. They use steps of 1/255 except the angle, in degrees. Safe allows no approximate change, Normal allows half the limit and Aggressive allows the full limit. AMUSE checks the cumulative change for each original. These are limits on shader inputs and responses, not final pixel error. No nonzero limit has visual approval yet.
- **Allow Draw Order Change** allows a merge of opaque and cutout uses that write depth and do not draw next to each other in one renderer. Their draw order can then change. Overlapping parts at equal depth can then look different. Uses that blend or write no depth never merge this way.
- **Quality** starts at Safe. A preset sets its matching quality. Changing quality can affect a limit you already set, but it never grants a new permission.

### Material protection and selection

**Material Protection** applies after alpha separation. Protect individual renderers, materials or textures on the root, exclude a shader family, or use **Protect Eyes and Face** for supported facial bindings. Add **AMUSE Material Policy** to an object to protect it and its children or restrict specific operations. Local quality can be stricter. **Relax Quality** permits a less strict level, not an override of a prohibition. Matching positive Preferred Group numbers favor a choice. Isolated Groups must match, including group zero.

Under **Advanced Settings → Material Selection**, choose Balanced, Rendering or Memory. Fast and Thorough search different numbers of candidates under the same rules. **Favor Rank Thresholds** is optional and cannot predict overall avatar rank.

**Extra Memory** limits added atlas pages, native textures and mesh data together. AMUSE counts shared outputs once and does not assume that old textures disappear. **Parameter Maps** is part of that allowance, not extra space. Both settings use 0 to 500 MB (1 MB = 1,048,576 bytes). A zero allowance permits no growth. The parameter allowance starts at zero. Safe permits no extra parameter storage.

The following causes stop merging for the whole avatar:

- The build target is not Windows.
- A memory limit is outside 0 to 500 MB, or the objective or search setting is invalid.
- AMUSE could not read the animation graph.

The other causes keep one use apart. The use keeps its material, and the console names the exact value:

- The renderer is not a mesh or skinned mesh renderer, has no mesh, or the slot has no material. The mesh part is not triangles, or another slot draws it too.
- The shader is not an exact supported row, or AMUSE cannot merge that kind of shader.
- The render state, the keywords, or the enabled passes differ.
- A live material value differs. A hidden fallback does not authorize a shader change.
- An animation changes the mesh, the slot count, or a value that AMUSE cannot merge. An animation changes a renderer value that AMUSE does not know. A clip swaps some slots of a group but not the others.
- A property block sets a value that differs between the uses. A particle system emits from the renderer.
- Merging would change the draw order, or the use blends with a use on another renderer. A transparent use or a use that writes no depth needs a queue above 2500 and a one pass shader.
- Another renderer of the avatar has the same path. An animation on that path could then reach the wrong renderer.
- A combined vertex index may not fit the mesh index format.
- Another renderer uses the same mesh and merges it differently.
- A swap would require changing a source animation clip.

AMUSE predicts d4rkAvatarOptimizer 4.7.5 and 4.7.6 with standard settings. It runs no d4rk code. A direct join can replace a whole predicted group with one draw if the other groups stay unchanged. The report does not count that saving twice.

AAO Trace and Optimize runs before AMUSE. AMUSE merges inside the renderers that AAO merged. AAO does not merge a renderer whose material an animation swaps, so swapped slots merge only inside their own renderer.

As of 2026-12-30, automated Windows tests covered d4rk 4.7.6 with AAO 1.9.22 on Unity 2022.3.22f1 and AAO 1.9.26 on Unity 6000.0.67f1. These local builds do not establish upload compatibility.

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

Custom preset files use schema version 7. AMUSE rejects older versions and unknown fields. Start from a bundled preset. The settings include `normalizationQuality` (0, 1 or 2). Native permissions, semantic limits, parameter storage, search preferences and protection rules belong to the avatar, not the preset.

A brand-new component's first cutout edit in the session that adds it is
replaced once by the transparent values. Every later edit sticks.

### Show Material Transformations

Open **Show Material Transformations** on the AMUSE component to inspect the scene avatar. The **Alpha Separator** view shows the renderer and material of each slot and its transformation status.
The view reads the scene state. Other tools can change the avatar later during a build, and some tools add animations the build must obey. This view cannot see those changes. A run in Play mode or an upload shows the true result. The first open measures textures on the GPU. It can take a moment. The Refresh button recomputes everything.
If a setting changes during alpha analysis, the Alpha Separator hides the stale result until you select **Refresh**. Atlas and material previews recompute when their inputs change. Use **Refresh** after changing inputs outside the inspector, particularly scripted property blocks.

The nested Atlasing view runs the atlas analysis of a build on the avatar in the scene. It shows a summary sentence and one box per page set. A box lists the pages and the renderer and material of each slot. The **S** button selects the materials of the set. The **Not atlased** list shows each slot that did not atlas with its cause. Point at a cause to read the full console text and the hint. The view computes when it opens, when an atlas setting changes, and on Refresh. A build can still differ, because other tools change the avatar first and a build drops a group when it cannot read a texture.

**Material Merging** also lists native results when merging is off. Compare direct slot reductions with additional savings that depend on d4rkAvatarOptimizer. Open **Before / After** for an affected slot to see its default material on the local submesh under fixed lighting. **View back** changes the viewing direction. AMUSE prepares temporary copies only on request and never applies them to the scene. A page that cannot be read safely from resident texture data has no appearance comparison. These stills do not show animation, skinning, draw order or the fallback shader. Review significant changes under different lights, at a distance and with your controls running before upload. No approval is required to close a comparison.

### Play mode results

Enter Play mode and AMUSE measures the build avatar. The Alpha Separator view can show the recorded Play mode result instead of the preview. A banner marks that state. The atlas and native views are scene predictions, not recordings. See the build report for actual outcomes.

Each result belongs to one avatar root. The key is the global identity of that root in the saved scene. During Play, the same root is matched by a live native reference, so a rename or a same-name copy during the build cannot swap results between avatars. Results live in the editor session and end with it.

A root without a proved identity never holds a result. An avatar in a scene that was never saved, or a copy created during Play, reads as new. Its key is empty, so nothing saves, loads, or clears for it.

The Refresh button is per root. It clears only the record of the avatar you refresh. Other avatars keep their own records.

## Reading the console reports

One material on several slots prints one report line per slot. The repetition is deliberate, so a manual test can read the full list.

When a slot's refusal comes from a texture the route could not read, the slot's single line names the texture property, the channel, and the reason. A texture line on its own means the slot kept its proof and the line is a diagnostic only.

Every refusal line names its cause. A conversion refusal names the material that refused. A locked-material refusal says why AMUSE did not rebuild the locked material. The cause can be a property block on a renderer or an animation that the locked shader reads differently. A closure refusal names the renderer and the way the closure failed. A format refusal names the storage format and the texture. A Poiyomi alpha mask refusal names the alpha mask.

The atlas pass lists the pages it created, the bytes they add and the source textures that may stay in the avatar. Making a page does not remove a slot.

The merge summary separates direct slot reductions from savings that depend on d4rkAvatarOptimizer. Some slots may already share a material without AMUSE. Do not add conditional savings to the final slot reduction. The number of distinct materials can fall even when the slot count stays the same. These counts do not measure rendering speed.

Native results identify affected slots, normalized values, disabled effects, generated or reused maps, added storage and fallback handling. **Review** calls out accepted differences, additional samples, effect changes and streaming loss. Rejected alternatives can appear beside a successful choice.

Each refused slot lists the renderer, material and reason. A native texture budget refusal states the bytes required for the complete mip chain.

When AMUSE changed the material slots or the texture bytes of an avatar, the build prints one footprint line. The line states the material slots of the mesh renderers before and after AMUSE. It counts each 2D texture and existing texture array once across assigned materials and committed animation keys. It shows animation-only bytes and textures marked for streaming separately. These are full mip chain sizes, not measured GPU residency. Unsupported sizes stay unknown. Each alpha separation split adds one material slot. Atlas pages and baked maps can add texture memory. A merge within one renderer removes material slots. Compare these numbers with the performance rank that the VRChat SDK shows.

A refused atlas use prints one line. The line names the material slot and the renderer. A budget refusal states its value and its limit in bytes.

NDMF may print "changed outside of NDMF animator services; cloning a second time" between AMUSE pass lines. Those lines are NDMF re-cloning controllers that an upstream tool changed. They are not AMUSE failures, and AMUSE reads the re-cloned state, so its evidence stays current.

The last build status shows in every AMUSE Avatar Optimizer inspector in the editor session. It describes the session's most recent AMUSE build, and the text names the build path.

## Separate experiment: AMUSE Avatar Compiler

As of 2026-12-31 this experiment is not release qualified. Use a copy of your project for evaluation. Add **AMUSE Avatar Compiler (Experimental)** to the avatar root instead of **AMUSE Avatar Optimizer**. It does not read the old settings. Clear the component checkbox to bypass it.

**Find layouts** compares your usual build with temporary builds that also use AMUSE. It counts savings after your other tools finish. If AMUSE removes a slot but your usual build ends at the same count, that slot earns no credit. A layout can still save memory or rendering work. Fewer slots alone do not guarantee faster rendering or a better overall SDK rank.

Choose **Balanced**, **CPU**, **GPU**, **Memory** or **Custom** under **Priority**. **Allowed increases** limits what you will spend to improve another resource. Start at zero. The mesh estimate counts changed vertices in each blend shape frame. The dense preparation bound is separate. Texture sizes cover retained images, including saved assignments. They do not measure video memory in use. A missing reference does not mean a texture changed during the build.

To set a goal, turn on **Material slot target** and enter **Maximum slots**. The scene estimate is not the SDK result. Save the scene and choose **Find layouts**. The comparison can run up to eight alternatives. Tools may change caches or generated files. Cancel stops after the current build. Nothing is uploaded.

**Independent texture sets** can combine two compatible opaque lilToon 2.4.1 surfaces with different main images, normal maps and MatCap blend masks. The shader keeps the original 2D textures. It needs a free third component in UV0. It can add mesh data, skinned vertices and texture reads. Open the result to see the costs. For extra shader work, choose **Benchmark this layout**. AMUSE needs a complete local comparison without a repeated slowdown before it recommends that layout. The timing describes the Editor test, not a VRChat session.

**Explore simpler fallback** shows a local simulation for supported opaque Standard fallbacks. When custom shaders are blocked, both parts would use the first texture set. Approve each part only if that looks right. Compare again after approval. **Explore lower texture detail** and **Explore streaming tradeoffs** are separate choices. Sharing a renderer can change which mip levels Unity needs. An array can lose streaming. Exploring a change does not approve it. You can revoke approvals in the Inspector.

**Protect** keeps a part and its linked inputs out of this optimization. **Compare with AMUSE off** bypasses the compiler for one Play session. Check movement, appearance and toggles yourself. The last five comparisons stay in the local project. Old results cannot approve a build.

If the SDK check misses the goal, review the closest result found. **Use once** accepts that measured miss for one matching build without changing your goal. If the SDK cannot identify the source, confirm the actual count at build time. Check the SDK panel before uploading. A later callback can still change the result.

## Development

See [docs/development-setup.md](docs/development-setup.md) for the path from a fresh clone to Unity, and [docs/architecture/vision.md](docs/architecture/vision.md) for the design direction. Tests run through the Unity Test Runner, EditMode mode.
