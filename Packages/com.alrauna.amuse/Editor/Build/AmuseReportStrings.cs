using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The English string table for every AMUSE report. Short sentences,
    /// active voice, one idea per sentence: the reader sees what stopped,
    /// why it stopped, and what happens next. Every key a report can ask
    /// for must exist here; the completeness test enumerates the refusal
    /// vocabularies so a new cause without strings fails the build tests.
    /// </summary>
    internal static class AmuseReportStrings
    {
        private const string Prefix = "amuse.";

        private static readonly Dictionary<string, string> Strings =
            new(StringComparer.Ordinal)
        {
            // --- Renderer refusals ---
            ["amuse.renderer.UnsupportedRendererType"] =
                "AMUSE skipped this renderer.",
            ["amuse.renderer.UnsupportedRendererType:description"] =
                "AMUSE only reads Mesh Renderer and Skinned Mesh Renderer " +
                "components. This renderer keeps its original materials.",
            ["amuse.renderer.UnsupportedRendererType:hint"] =
                "Nothing on this renderer is wrong. AMUSE just does not " +
                "work with this renderer type yet.",

            ["amuse.renderer.MaterialDependencyClosureFailed"] =
                "AMUSE could not prove the material animations of " +
                "renderer '{2}'.",
            ["amuse.renderer.MaterialDependencyClosureFailed:description"] =
                "AMUSE cannot prove what this renderer shows when an " +
                "animation changes its materials. {3}The renderer keeps " +
                "its original materials.",
            ["amuse.renderer.MaterialDependencyClosureFailed:hint"] =
                "Check the animations that touch this renderer. Every " +
                "material they use must be one AMUSE supports.",

            ["amuse.renderer.UnrecognizedAnimatedMaterialBinding"] =
                "This renderer has an animated property AMUSE does not know.",
            ["amuse.renderer.UnrecognizedAnimatedMaterialBinding:description"] =
                "An animation changes a material property that AMUSE does " +
                "not recognize, so AMUSE cannot prove what the renderer " +
                "shows. The renderer keeps its original materials.",
            ["amuse.renderer.UnrecognizedAnimatedMaterialBinding:hint"] =
                "Keep the animations limited to properties AMUSE knows, " +
                "or accept that this renderer stays unchanged.",

            ["amuse.renderer.MissingMesh"] =
                "This renderer has no mesh.",
            ["amuse.renderer.MissingMesh:description"] =
                "A Skinned Mesh Renderer needs a mesh. AMUSE changed " +
                "nothing.",
            ["amuse.renderer.MissingMesh:hint"] =
                "Assign a mesh to the renderer, or delete the renderer.",

            ["amuse.renderer.UnprovenMaterialSlotMapping"] =
                "This renderer's material slots do not match its mesh.",
            ["amuse.renderer.UnprovenMaterialSlotMapping:description"] =
                "The mesh supports {0}. The renderer has {1}. AMUSE " +
                "only works when the numbers match.",
            ["amuse.renderer.UnprovenMaterialSlotMapping:hint"] =
                "Make the number of material slots equal the number of " +
                "mesh parts.",

            ["amuse.renderer.UnsupportedTopology"] =
                "This mesh uses a topology AMUSE does not support.",
            ["amuse.renderer.UnsupportedTopology:description"] =
                "AMUSE only proves triangles on triangle meshes. This " +
                "renderer keeps its original materials.",
            ["amuse.renderer.UnsupportedTopology:hint"] =
                "Convert the mesh to triangles.",

            ["amuse.renderer.MalformedMeshData"] =
                "This mesh has data AMUSE cannot read.",
            ["amuse.renderer.MalformedMeshData:description"] =
                "The mesh is missing vertex data that AMUSE needs. The " +
                "renderer keeps its original materials.",
            ["amuse.renderer.MalformedMeshData:hint"] =
                "Re-export or repair the mesh.",

            ["amuse.renderer.AnimatedMeshReplacement"] =
                "An animation replaces this renderer's mesh.",
            ["amuse.renderer.AnimatedMeshReplacement:description"] =
                "AMUSE cannot follow mesh swaps, so it changed nothing on " +
                "this renderer.",
            ["amuse.renderer.AnimatedMeshReplacement:hint"] =
                "Remove the mesh-swap animation if you want AMUSE to run " +
                "on this renderer.",

            ["amuse.renderer.AnimatedMaterialSlotCount"] =
                "An animation changes this renderer's material slot count.",
            ["amuse.renderer.AnimatedMaterialSlotCount:description"] =
                "AMUSE cannot follow animations that add or remove " +
                "material slots. The renderer keeps its original materials.",
            ["amuse.renderer.AnimatedMaterialSlotCount:hint"] =
                "Remove the slot-count animation if you want AMUSE to run " +
                "on this renderer.",

            ["amuse.renderer.AdditiveLayerWithProofRelevantMaterialProperty"] =
                "This avatar has an additive animation layer that touches " +
                "this renderer.",
            ["amuse.renderer.AdditiveLayerWithProofRelevantMaterialProperty:description"] =
                "Additive layers blend on top of other layers, so AMUSE " +
                "cannot prove what material property values the renderer " +
                "ends up with. The renderer keeps its original materials.",
            ["amuse.renderer.UnsupportedAnimationCurveForm"] =
                "This renderer has an animation AMUSE cannot interpret.",
            ["amuse.renderer.UnsupportedAnimationCurveForm:description"] =
                "An animation curve on this avatar uses a form AMUSE " +
                "cannot read. The renderer keeps its original materials.",
            ["amuse.renderer.UnsupportedAnimationCurveForm:hint"] =
                "Rebuild the offending animation curve.",
            ["amuse.consent.Subject"] =
                "Unverified version: {0}",
            ["amuse.renderer.AnimatedMaterialPropertyNotSingleton"] =
                "An animation gives this renderer different property " +
                "values in different places.",
            ["amuse.renderer.AnimatedMaterialPropertyNotSingleton:description"] =
                "The same material property would need two different " +
                "values at the same time, so AMUSE cannot prove a single " +
                "answer. The renderer keeps its original materials.",
            ["amuse.renderer.AnimatedMaterialPropertyNotSingleton:hint"] =
                "Remove the conflicting animation curves.",

            ["amuse.renderer.AdmittedMaterialSemanticsUnknown"] =
                "AMUSE could not prove any triangle on this renderer.",
            ["amuse.renderer.AdmittedMaterialSemanticsUnknown:description"] =
                "The materials resolved, but every triangle answer came " +
                "back unknown. The renderer keeps its original materials " +
                "and nothing was proven wrong.",
            ["amuse.renderer.AdmittedMaterialSemanticsUnknown:hint"] =
                "Check the material textures if you expected a split.",

            ["amuse.renderer.AdmittedMaterialRetainedByFeature"] =
                "AMUSE kept this material whole for a shader feature.",
            ["amuse.renderer.AdmittedMaterialRetainedByFeature:description"] =
                "The material uses a shader feature that AMUSE supports. " +
                "The rule for that feature keeps the material whole, so " +
                "no triangle moves. AMUSE changed nothing for it.",
            ["amuse.renderer.AdmittedMaterialRetainedByFeature:hint"] =
                "Nothing is wrong. A feature such as distance fade needs " +
                "the material to stay whole.",
            ["amuse.renderer.AdditiveLayerWithProofRelevantMaterialProperty:hint"] =
                "Move the material-property curves out of the additive " +
                "layer.",

            ["amuse.renderer.UnnormalizedDirectBlendTreeWithProofRelevantMaterialProperty"] =
                "This avatar has a blend tree that touches this renderer " +
                "in a way AMUSE cannot prove.",
            ["amuse.renderer.UnnormalizedDirectBlendTreeWithProofRelevantMaterialProperty:description"] =
                "A direct blend tree without normalized weights changes " +
                "material properties in ways AMUSE cannot add up. The " +
                "renderer keeps its original materials.",
            ["amuse.renderer.UnnormalizedDirectBlendTreeWithProofRelevantMaterialProperty:hint"] =
                "Normalize the blend tree weights, or move the curves out " +
                "of the direct blend tree.",

            ["amuse.renderer.AnimatedPropertyAbsentFromAdmittedMaterial"] =
                "An animation changes a property that this renderer's " +
                "materials do not have.",
            ["amuse.renderer.AnimatedPropertyAbsentFromAdmittedMaterial:description"] =
                "AMUSE cannot prove what the renderer shows when an " +
                "animation reaches for a property the materials do not " +
                "declare. The renderer keeps its original materials.",
            ["amuse.renderer.AnimatedPropertyAbsentFromAdmittedMaterial:hint"] =
                "Clean up the animation curves that point at missing " +
                "properties.",

            ["amuse.renderer.LockedPoiyomiOriginalShaderUnattested"] =
                "This renderer holds a locked material whose original " +
                "shader AMUSE has not verified.",
            ["amuse.renderer.LockedPoiyomiOriginalShaderUnattested:description"] =
                "The material is locked. AMUSE verifies the original " +
                "shader that the lock recorded. The verification fails " +
                "when the shader is missing, when its source is not " +
                "verified, when the recorded name does not match the " +
                "shader file, or when locked materials on that shader " +
                "are not supported. AMUSE cannot read a locked " +
                "material, so it changed nothing on this renderer.",
            ["amuse.renderer.LockedPoiyomiOriginalShaderUnattested:hint"] =
                "Unlock the material, then run the build again. AMUSE " +
                "converts the unlocked material when it supports its " +
                "shader. Otherwise check that the original shader is " +
                "installed and verified.",

            // --- Avatar-scoped animation refusals ---
            ["amuse.avatar.UnsupportedAnimatorControllerForm"] =
                "This avatar has an animator controller AMUSE cannot read.",
            ["amuse.avatar.UnsupportedAnimatorControllerForm:description"] =
                "One controller on this avatar is not a form AMUSE can " +
                "read. The avatar keeps all its original materials.",
            ["amuse.avatar.UnsupportedAnimatorControllerForm:hint"] =
                "Check the animator controllers on this avatar.",

            ["amuse.avatar.UnsupportedSyncedLayerOverrides"] =
                "This avatar has synced animation layers.",
            ["amuse.avatar.UnsupportedSyncedLayerOverrides:description"] =
                "A controller on this avatar shares one layer with other " +
                "layers. AMUSE cannot follow the shared layer. The avatar " +
                "keeps all its original materials.",
            ["amuse.avatar.UnsupportedSyncedLayerOverrides:hint"] =
                "Remove the synced layers if you want AMUSE to run on " +
                "this avatar.",

            ["amuse.avatar.UnresolvedVirtualizedMotionContext"] =
                "This avatar has a motion AMUSE cannot resolve.",
            ["amuse.avatar.UnresolvedVirtualizedMotionContext:description"] =
                "A controller on this avatar uses a motion that stays " +
                "unprepared at this build stage. The avatar keeps all its " +
                "original materials.",
            ["amuse.avatar.UnresolvedVirtualizedMotionContext:hint"] =
                "Update NDMF and the tools that build this avatar, then " +
                "run the build again.",

            ["amuse.avatar.UnrecognizedStateMachineBehaviour"] =
                "This avatar has a state behavior that AMUSE does not know. " +
                "Run a Play mode build for accurate information.",
            ["amuse.avatar.UnrecognizedStateMachineBehaviour:description"] =
                "A state in an animator controller carries a behaviour " +
                "that AMUSE does not know. AMUSE cannot prove what that " +
                "behaviour does. The avatar keeps all its original " +
                "materials.",
            ["amuse.avatar.UnrecognizedStateMachineBehaviour:hint"] =
                "Remove the unknown behaviour if you do not need it, or " +
                "accept that this avatar stays unchanged.",

            ["amuse.avatar.AnimationEventPresent"] =
                "This avatar has animation events.",
            ["amuse.avatar.AnimationEventPresent:description"] =
                "An animation on this avatar calls a method by name. " +
                "AMUSE cannot prove what that call changes. The avatar " +
                "keeps all its original materials.",
            ["amuse.avatar.AnimationEventPresent:hint"] =
                "Remove the animation events if you want AMUSE to run on " +
                "this avatar.",

            ["amuse.avatar.MalformedControllerLayer"] =
                "This avatar has a broken animation layer.",
            ["amuse.avatar.MalformedControllerLayer:description"] =
                "A layer in an animator controller has no state machine. " +
                "A tool on this avatar wrote a broken controller. AMUSE " +
                "cannot read that layer. The avatar keeps all its " +
                "original materials.",
            ["amuse.avatar.MalformedControllerLayer:hint"] =
                "Fix or remove the broken layer if you want AMUSE to run " +
                "on this avatar.",

            // --- Host lifecycle refusals ---
            ["amuse.host.UnsupportedUnityVersion"] =
                "This Unity version is not supported.",
            ["amuse.host.UnsupportedUnityVersion:description"] =
                "AMUSE supports Unity 2022.3.22f1 or a newer 2022.3 " +
                "release, and Unity 6000.0.67f1 or a newer 6000.0 release. " +
                "This build ran on a different version, so AMUSE did nothing.",
            ["amuse.host.UnsupportedUnityVersion:hint"] =
                "Open the project in a supported Unity version.",

            ["amuse.host.UnsupportedNdmfVersion"] =
                "This NDMF version is not supported.",
            ["amuse.host.UnsupportedNdmfVersion:description"] =
                "AMUSE supports NDMF 1.14.4 or newer inside the 1.x line. " +
                "This build ran on a different version, so AMUSE did " +
                "nothing.",
            ["amuse.host.UnsupportedNdmfVersion:hint"] =
                "Update NDMF through the package manager.",

            ["amuse.host.UnsupportedVrchatSdkBaseVersion"] =
                "This VRChat SDK Base version is not supported.",
            ["amuse.host.UnsupportedVrchatSdkBaseVersion:description"] =
                "AMUSE supports VRChat SDK Base 3.10.4 or newer inside the " +
                "3.x line. This build ran on a different version, so AMUSE " +
                "did nothing.",
            ["amuse.host.UnsupportedVrchatSdkBaseVersion:hint"] =
                "Update the VRChat SDK through the package manager.",

            ["amuse.host.UnsupportedVrchatSdkAvatarsVersion"] =
                "This VRChat SDK Avatars version is not supported.",
            ["amuse.host.UnsupportedVrchatSdkAvatarsVersion:description"] =
                "AMUSE supports VRChat SDK Avatars 3.10.4 or newer inside " +
                "the 3.x line. This build ran on a different version, so " +
                "AMUSE did nothing.",
            ["amuse.host.UnsupportedVrchatSdkAvatarsVersion:hint"] =
                "Update the VRChat SDK through the package manager.",

            ["amuse.host.UnsupportedPlatform"] =
                "This avatar is not a VRChat avatar.",
            ["amuse.host.UnsupportedPlatform:description"] =
                "AMUSE 0.1 only runs on VRChat avatars.",
            ["amuse.host.UnsupportedPlatform:hint"] =
                "Remove the AMUSE component if this object is not an " +
                "avatar.",

            ["amuse.host.UnsupportedBuildPath"] =
                "AMUSE could not tell what kind of build this is.",
            ["amuse.host.UnsupportedBuildPath:description"] =
                "The build pipeline did not say whether this is an " +
                "upload or a Play mode run, so AMUSE changed nothing.",
            ["amuse.host.UnsupportedBuildPath:hint"] =
                "Update NDMF and run the build again.",

            ["amuse.host.MissingBuildContextServices"] =
                "The build pipeline is missing services AMUSE needs.",
            ["amuse.host.MissingBuildContextServices:description"] =
                "NDMF did not offer the asset saver, object registry, or " +
                "error report that AMUSE requires, so AMUSE did nothing.",
            ["amuse.host.MissingBuildContextServices:hint"] =
                "Check that NDMF is up to date and no other plugin broke " +
                "the build pipeline.",

            // --- Consent (D8 layer) ---
            ["amuse.consent.Declined"] =
                "You declined the unverified-version warning.",
            ["amuse.consent.Declined:description"] =
                "AMUSE changed nothing on this avatar. The versions you " +
                "have not verified stay untested until you accept the " +
                "warning during an upload.",
            ["amuse.consent.Declined:hint"] =
                "Update the listed packages to versions AMUSE has " +
                "verified, or accept the warning on the next upload.",

            // --- Sampling policy selection ---
            ["amuse.sampling.UnsupportedBuildTarget"] =
                "AMUSE keeps the alpha proof conservative on this " +
                "build target.",
            ["amuse.sampling.UnsupportedBuildTarget:description"] =
                "AMUSE has no proof policy for the active build target " +
                "({0}). The proof stays conservative. AMUSE does not " +
                "use the acceptance settings on this target.",
            ["amuse.sampling.UnsupportedBuildTarget:hint"] =
                "Build for Windows, Android, or iOS to select a proof " +
                "policy.",

            // --- Texture capture refusals ---
            ["amuse.texture.UnavailableCapture"] =
                "AMUSE could not read a material texture on slot {0}.",
            ["amuse.texture.UnavailableCapture:description"] =
                "The capture of texture property {1} (channel {2}) on " +
                "material slot {0} refused. AMUSE cannot use this " +
                "capture as proof for the triangles that sample it. " +
                "The refusal reason is {3}, and the texture {4}.",
            ["amuse.texture.UnavailableCapture:hint"] =
                "When the report says the texture has no source " +
                "identity, an upstream build step replaced the " +
                "material texture with an in-memory copy. The known " +
                "producer is the texture-atlas setting of the Trace " +
                "and Optimize component of Avatar Optimizer. The LAC " +
                "Texture Compressor component produces the same shape. " +
                "A version of that package joins the admitted set only " +
                "after a dated characterization, so a copy from an " +
                "uncharacterized version still has no proof here. " +
                "An atlas from a characterized version of Avatar " +
                "Optimizer reads through the generated route, so its " +
                "slot keeps its proof. " +
                "The build saver persists these copies, and a persisted copy reads " +
                "only under the same version rule. " +
                "When the report says the texture has a source " +
                "identity, make sure that the texture is a real " +
                "imported asset and that the project supports texture " +
                "capture.",
            ["amuse.texture.NonResidentMips"] =
                "A material texture on slot {0} is missing mipmap levels.",
            ["amuse.texture.NonResidentMips:description"] =
                "Texture property {1} (channel {2}) on material slot {0} " +
                "has a mipmap limit that removes levels the proof must " +
                "read. AMUSE cannot use this capture as proof for the " +
                "triangles that sample it. The refusal reason is {3}, " +
                "and the texture {4}.",
            ["amuse.texture.NonResidentMips:hint"] =
                "Lower the project's texture mipmap limit, or remove the " +
                "texture's own limit. When the report says the texture " +
                "has no source identity, the build saw a texture that no " +
                "project asset backs. When it says the texture has a " +
                "source identity, the capture route refused a real " +
                "imported asset.",
            ["amuse.texture.UnsupportedFormat"] =
                "A material texture on slot {0} uses a format AMUSE " +
                "cannot read.",
            ["amuse.texture.UnsupportedFormat:description"] =
                "Texture property {1} (channel {2}) on material slot {0} " +
                "uses the storage format {5}, which is outside the " +
                "formats AMUSE can prove. The texture is '{6}'. AMUSE " +
                "cannot use this capture as proof for the triangles " +
                "that sample it. The refusal reason is {3}, and the " +
                "texture {4}.",
            ["amuse.texture.UnsupportedFormat:hint"] =
                "Re-import the texture as RGBA32, ARGB32, Alpha8, RGB24, " +
                "DXT1, DXT5, BC7, DXT1 Crunched, or DXT5 Crunched. When " +
                "the report says the texture has no source identity, the " +
                "build saw a texture that no project asset backs. When it " +
                "says the texture has a source identity, the capture route " +
                "refused a real imported asset.",
            ["amuse.texture.SourceImporterDirty"] =
                "A material texture on slot {0} has unapplied import settings.",
            ["amuse.texture.SourceImporterDirty:description"] =
                "Texture property {1} (channel {2}) on material slot {0} " +
                "has unsaved importer changes. AMUSE cannot copy those " +
                "settings as proof for the loaded texture. The refusal " +
                "reason is {3}, and the texture {4}.",
            ["amuse.texture.SourceImporterDirty:hint"] =
                "Apply or revert the texture import settings, then build again.",
            ["amuse.texture.SourceFileNotLocallyAccessible"] =
                "A package texture on slot {0} has no accessible source file.",
            ["amuse.texture.SourceFileNotLocallyAccessible:description"] =
                "Texture property {1} (channel {2}) on material slot {0} " +
                "has no source file at its project path. AMUSE cannot " +
                "copy it for capture. The refusal reason is {3}, and " +
                "the texture {4}.",
            ["amuse.texture.SourceFileNotLocallyAccessible:hint"] =
                "Use a texture with a source file that the project can access.",
            ["amuse.texture.CloneFileInUse"] =
                "A texture file on slot {0} is in use.",
            ["amuse.texture.CloneFileInUse:description"] =
                "A file lock stopped the copy of texture property {1} " +
                "(channel {2}) on material slot {0}. The refusal " +
                "reason is {3}, and the texture {4}.",
            ["amuse.texture.CloneFileInUse:hint"] =
                "Close the program that holds the file, then build again.",
            ["amuse.texture.CloneFileAccessDenied"] =
                "AMUSE cannot access a texture file on slot {0}.",
            ["amuse.texture.CloneFileAccessDenied:description"] =
                "File permissions stopped the copy of texture property {1} " +
                "(channel {2}) on material slot {0}. The refusal " +
                "reason is {3}, and the texture {4}.",
            ["amuse.texture.CloneFileAccessDenied:hint"] =
                "Allow the editor to read the source and write a temporary " +
                "texture, then build again.",
            ["amuse.texture.CloneCleanupFailed"] =
                "AMUSE could not remove a temporary texture for slot {0}.",
            ["amuse.texture.CloneCleanupFailed:description"] =
                "A file error stopped cleanup after reading texture property " +
                "{1} (channel {2}) on material slot {0}. AMUSE cannot use " +
                "the capture as proof. The refusal reason is {3}, and " +
                "the texture {4}.",
            ["amuse.texture.CloneCleanupFailed:hint"] =
                "Close programs that hold temporary texture files, then " +
                "build again. AMUSE removes its leftover copy on the " +
                "next capture.",
            ["amuse.texture.NoAlphaChannel"] =
                "A material texture on slot {0} has no alpha channel.",
            ["amuse.texture.NoAlphaChannel:description"] =
                "Texture property {1} on material slot {0} imports from " +
                "a source with no alpha channel, so every texel samples " +
                "alpha one. AMUSE proved the triangles that sample it " +
                "opaque from that fact. The material may be set up " +
                "wrongly: a transparent or cutout shader cannot show " +
                "transparency through a texture that has none.",
            ["amuse.texture.NoAlphaChannel:hint"] =
                "Check the material setup. A texture without an alpha " +
                "channel cannot make transparency, so an opaque shader " +
                "usually matches this content better.",

            // --- Avatar summary ---
            ["amuse.summary.Title"] =
                "AMUSE finished this avatar.",
            ["amuse.summary.Title:description"] =
                "AMUSE analyzed {0} renderers and moved {1} triangles to " +
                "opaque materials. {2} renderers kept everything " +
                "original. {3}",
            ["amuse.summary.Title:hint"] =
                "This status shows in every AMUSE Avatar Optimizer " +
                "inspector in this editor session.",
            ["amuse.summary.PolicyActive:description"] =
                "AMUSE moved triangles while the alpha policy was " +
                "active, so some moved triangles rest on your alpha " +
                "settings rather than on exact proof.",
            ["amuse.summary.SeparatorSwitchOff:description"] =
                "Some slots did not separate because a separator " +
                "switch is off.",
            // --- Untouchable census disclosure. The play record names
            // every kept slot, but the record dies with the editor
            // session. This entry is the part a later console
            // comparison can still read. It exists so a build pair
            // that differs only in silently kept slots leaves a trace.
            ["amuse.summary.UntouchableCensus"] =
                "AMUSE kept slots untouched.",
            ["amuse.summary.UntouchableCensus:description"] =
                "AMUSE kept {0} material slots with {1} triangles " +
                "fully on their original materials. The inspector " +
                "record names each slot.",

            // --- Proof sampling disclosure. One key per closed policy
            // value; {0} names the captured build target. The summary
            // discloses the selected category even when zero triangles
            // moved. The tolerance sentence above stays a separate
            // disclosure: it describes the alpha tolerances and its text
            // assumes moved triangles.
            ["amuse.summary.SamplingAccepted:description"] =
                "The selected proof policy is the accepted " +
                "non-anisotropic policy on {0}. The avatar owner " +
                "accepted possible sampling differences.",
            ["amuse.summary.SamplingConservativeDesktop:description"] =
                "The selected proof policy is the conservative desktop " +
                "policy on {0}. The proof kept its anisotropic evidence.",
            ["amuse.summary.SamplingConservativeMobile:description"] =
                "The selected proof policy is the conservative mobile " +
                "policy on {0}. The proof kept its anisotropic evidence.",

            // --- Slot-scoped analysis refusals. One key per vocabulary,
            // not per cause: the renderer-level report already carries the
            // per-cause text, and the slot report names the exact cause.
            // {3} is the refused slot's material, path-first; {4} is the
            // exact shader fact that stopped the alpha proof, or empty.
            ["amuse.slotAnalysis.Refusal"] =
                "AMUSE proved nothing for material slot {0} of renderer " +
                "'{2}'. The slot holds {3}.",
            ["amuse.slotAnalysis.Refusal:description"] =
                "Runtime state resolution refused material slot {0} of " +
                "renderer '{2}'. Reason: {1}. {4} The slot keeps its " +
                "original material.",
            ["amuse.slotAnalysis.Refusal:hint"] =
                "The material, the reason, and the named shader fact tell " +
                "you which rule stopped the proof for this slot.",
            ["amuse.slotAnalysis.CaptureRefused"] =
                "Texture property {0} (channel {1}) could not be captured. " +
                "Reason: {2}. The texture {3}, so the proof for this slot " +
                "has no texture data.",
            ["amuse.slotAnalysis.UnsupportedMultiState"] =
                "The material's lilToon Multi state is outside the states " +
                "AMUSE can prove: {0}.",

            // --- Slot-scoped resolution diagnostics. The slot stays
            // resolved: a refused material resolution only means the
            // proof lost one admitted material's alpha answer, so the
            // slot's triangles classify Unknown. Title {0} is the slot
            // index. Description {0} slot index, {1} renderer name,
            // {2} the offender material, {3} the failure sentence. The
            // hint names the material setup to check.
            ["amuse.slotResolution.UnsupportedMultiplier"] =
                "AMUSE could not prove alpha on slot {0}.",
            ["amuse.slotResolution.UnsupportedMultiplier:description"] =
                "The alpha of material {2} on slot {0} of renderer '{1}' " +
                "multiplies a sampled alpha by a value above one. AMUSE " +
                "has no proof for the triangles of this slot, so they " +
                "keep the original material.",
            ["amuse.slotResolution.UnsupportedMultiplier:hint"] =
                "Check the material setup. Set the color alpha to one or " +
                "below, because a value above one has no alpha meaning.",

            ["amuse.slotResolution.MissingTextureEvidence"] =
                "AMUSE could not prove alpha on slot {0}.",
            ["amuse.slotResolution.MissingTextureEvidence:description"] =
                "The alpha of material {2} on slot {0} of renderer '{1}' " +
                "needs texture data the capture could not read. AMUSE " +
                "has no proof for the triangles of this slot, so they " +
                "keep the original material.",
            ["amuse.slotResolution.MissingTextureEvidence:hint"] =
                "Check the material setup. The texture the alpha reads " +
                "must import in a supported format with readable mips.",

            ["amuse.slotResolution.UnsupportedUvMapping"] =
                "AMUSE could not prove alpha on slot {0}.",
            ["amuse.slotResolution.UnsupportedUvMapping:description"] =
                "The alpha of material {2} on slot {0} of renderer '{1}' " +
                "samples its texture with a UV mapping AMUSE cannot " +
                "prove. AMUSE has no proof for the triangles of this " +
                "slot, so they keep the original material.",
            ["amuse.slotResolution.UnsupportedUvMapping:hint"] =
                "Check the material setup. Keep the alpha texture on a " +
                "plain UV channel without panning or pixel mode.",

            // --- Slot-scoped separation refusals ---
            ["amuse.slotSeparation.OpaqueConversionUnsupportedFamily"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.OpaqueConversionUnsupportedFamily:description"] =
                "Material slot {0} of renderer '{2}' swaps to a shader AMUSE cannot convert " +
                "to an opaque material. Reason: {1}. The slot keeps its " +
                "original material and its swap animation.",
            ["amuse.slotSeparation.OpaqueConversionUnsupportedFamily:hint"] =
                "The swapped materials must all come from families AMUSE " +
                "can convert, or the slot stays unchanged.",
            ["amuse.slotSeparation.OpaqueConversionRefused"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.OpaqueConversionRefused:description"] =
                "The opaque conversion refused one material ({3}) on slot " +
                "{0} of renderer '{2}'. Reason: {1}. The slot keeps its " +
                "original material.",
            ["amuse.slotSeparation.OpaqueConversionRefused:hint"] =
                "Check the conversion eligibility gates on the swapped " +
                "materials of this slot.",
            ["amuse.slotSeparation.ConversionStateNotAdmitted"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.ConversionStateNotAdmitted:description"] =
                "A conversion-relevant animated property on slot {0} of renderer '{2}' is " +
                "not a provable single value. Reason: {1}. The slot keeps " +
                "its original material.",
            ["amuse.slotSeparation.ConversionStateNotAdmitted:hint"] =
                "The conversion recipes need their properties at one " +
                "exact value while the slot animates.",
            ["amuse.slotSeparation.ConversionPropertyOverwrittenAtRuntime"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.ConversionPropertyOverwrittenAtRuntime:description"] =
                "An animation overwrites a recipe property on slot {0} of renderer '{2}'. " +
                "Reason: {1}. The slot keeps its original material.",
            ["amuse.slotSeparation.ConversionPropertyOverwrittenAtRuntime:hint"] =
                "Remove the animation curve that drives the recipe " +
                "property, or accept the slot stays unchanged.",
            ["amuse.slotSeparation.MarkerClipCarriesSlotBinding"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.MarkerClipCarriesSlotBinding:description"] =
                "A special motion animates the material of slot {0} of renderer '{2}', and " +
                "special motions cannot be edited safely. Reason: {1}. " +
                "The slot keeps its original material.",
            ["amuse.slotSeparation.MarkerClipCarriesSlotBinding:hint"] =
                "Move the material swap out of the special motion layer.",
            ["amuse.slotSeparation.RuntimeMaterialValueNotMapped"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.RuntimeMaterialValueNotMapped:description"] =
                "The runtime state of slot {0} of renderer '{2}' no longer " +
                "matches the state AMUSE proved. Reason: {1}. The material " +
                "the slot held was '{3}'. The proven mapping covered: {4}. " +
                "The slot keeps its original material.",
            ["amuse.slotSeparation.RuntimeMaterialValueNotMapped:hint"] =
                "Re-run the build so the proof and the renderer agree " +
                "again.",
            ["amuse.slotSeparation.SlotBindingAbsentFromEvidence"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.SlotBindingAbsentFromEvidence:description"] =
                "A live animation binding on slot {0} of renderer '{2}' was not part of the " +
                "captured evidence. Reason: {1}. The slot keeps its " +
                "original material.",
            ["amuse.slotSeparation.SlotBindingAbsentFromEvidence:hint"] =
                "Re-run the build so the capture sees every live " +
                "animation binding.",
            ["amuse.slotSeparation.OpaqueCoverageBelowMinimum"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.OpaqueCoverageBelowMinimum:description"] =
                "The proven-opaque share of slot {0} of renderer '{2}' is below your " +
                "minimum opaque coverage setting. Reason: {1}. The slot " +
                "keeps its original material.",
            ["amuse.slotSeparation.OpaqueCoverageBelowMinimum:hint"] =
                "Lower the minimum opaque coverage setting on the AMUSE " +
                "component if you want this split.",
            ["amuse.slotSeparation.AnisotropyDifferences"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.AnisotropyDifferences:description"] =
                "AMUSE cannot prove opacity for slot {0} of renderer '{2}'. " +
                "Its texture uses anisotropic sampling under the active conservative proof policy. " +
                "Reason: {1}. The slot keeps its original material.",
            ["amuse.slotSeparation.AnisotropyDifferences:hint"] =
                "Enable 'Accept Desktop Anisotropy Differences' (or mobile) on the AMUSE component " +
                "if you want AMUSE to prove opacity without anisotropic footprints.",
            ["amuse.slotSeparation.SeparatorOffByPolicy"] =
                "The matching separator switch is off, so this slot did not separate.",
            ["amuse.slotSeparation.SeparatorOffByPolicy:description"] =
                "The matching separator switch is off, so this slot did not separate.",
            ["amuse.slotSeparation.SeparatorOffByPolicy:hint"] =
                "Enable 'Cutout Separator' or 'Transparent Separator' on the AMUSE component.",
            ["amuse.slotSeparation.DepthTestDivergence"] =
                "AMUSE separated material slot {0} of renderer '{1}'.",
            ["amuse.slotSeparation.DepthTestDivergence:description"] =
                "AMUSE moved the opaque triangles of material " +
                "slot {0} of renderer '{1}' onto an opaque material. " +
                "Some moved triangles now use the normal depth rule " +
                "because their source material set a special one.",
            ["amuse.slotSeparation.DepthTestDivergence:hint"] =
                "Turn off Allow Depth Test Change on Moved Triangles to " +
                "keep materials with a special depth rule on their " +
                "original material.",
            ["amuse.slotSeparation.PremultiplyNormalization"] =
                "AMUSE separated material slot {0} of renderer '{1}'.",
            ["amuse.slotSeparation.PremultiplyNormalization:description"] =
                "AMUSE moved the opaque triangles of material " +
                "slot {0} of renderer '{1}' onto an opaque material. " +
                "The source material scaled its color by alpha. " +
                "The proof moves only triangles whose alpha is exactly " +
                "one. The opaque material reproduces those colors exactly.",
            ["amuse.slotSeparation.PremultiplyNormalization:hint"] =
                "No action is needed. The moved triangles keep their " +
                "colors exactly.",
            ["amuse.slotSeparation.PremultiplyNormalizationFolded"] =
                "AMUSE separated material slot {0} of renderer '{1}'.",
            ["amuse.slotSeparation.PremultiplyNormalizationFolded:description"] =
                "AMUSE moved the triangles of material slot {0} of " +
                "renderer '{1}' onto an opaque material without an " +
                "opacity proof. The unproven share sits below your " +
                "Minimum Opaque Coverage to Preserve setting. The source " +
                "material scaled its color by alpha, so the moved colors " +
                "may differ from the original colors.",
            ["amuse.slotSeparation.PremultiplyNormalizationFolded:hint"] =
                "Lower Minimum Opaque Coverage to Preserve on the AMUSE " +
                "Avatar Optimizer component if you want to keep this " +
                "material's transparency.",
            ["amuse.slotSeparation.PremultiplyNormalizationFoldedCutout"] =
                "AMUSE separated material slot {0} of renderer '{1}'.",
            ["amuse.slotSeparation.PremultiplyNormalizationFoldedCutout:description"] =
                "AMUSE moved the triangles of material slot {0} of " +
                "renderer '{1}' onto an opaque material without an " +
                "opacity proof. The unproven share sits below the " +
                "Minimum Opaque Coverage to Preserve setting in the " +
                "Cutout submenu. The source material scaled its color " +
                "by alpha, so the moved colors may differ from the " +
                "original colors.",
            ["amuse.slotSeparation.PremultiplyNormalizationFoldedCutout:hint"] =
                "Lower Minimum Opaque Coverage to Preserve in the " +
                "Cutout submenu on the AMUSE Avatar Optimizer component " +
                "if you want to keep this material's transparency.",
            ["amuse.slotSeparation.ForcedOpaque"] =
                "AMUSE moved {2} of material slot {0} of renderer '{1}' " +
                "onto an opaque material.",
            ["amuse.slotSeparation.ForcedOpaque:description"] =
                "The moved triangles have no opacity proof. The unproven " +
                "share of material slot {0} of renderer '{1}' sits below " +
                "your Minimum Opaque Coverage to Preserve setting, so " +
                "AMUSE moved the whole slot onto the opaque material.",
            ["amuse.slotSeparation.ForcedOpaque:hint"] =
                "Lower Minimum Opaque Coverage to Preserve on the AMUSE " +
                "Avatar Optimizer component to keep this material's " +
                "transparency.",
            ["amuse.slotSeparation.ForcedOpaqueCutout"] =
                "AMUSE moved {2} of material slot {0} of renderer '{1}' " +
                "onto an opaque material.",
            ["amuse.slotSeparation.ForcedOpaqueCutout:description"] =
                "The moved triangles have no opacity proof. The unproven " +
                "share of material slot {0} of renderer '{1}' sits below " +
                "the Minimum Opaque Coverage to Preserve setting in the " +
                "Cutout submenu, so AMUSE moved the whole slot onto the " +
                "opaque material.",
            ["amuse.slotSeparation.ForcedOpaqueCutout:hint"] =
                "Lower Minimum Opaque Coverage to Preserve in the " +
                "Cutout submenu on the AMUSE Avatar Optimizer component " +
                "to keep this material's transparency.",
            ["amuse.slotSeparation.ConversionBindingUnrecognized"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.ConversionBindingUnrecognized:description"] =
                "An animation on this renderer drives a conversion " +
                "property AMUSE does not recognize, so slot {0} of " +
                "renderer '{2}' cannot prepare. Reason: {1}. The slot " +
                "keeps its original material.",
            ["amuse.slotSeparation.ConversionBindingUnrecognized:hint"] =
                "Limit the conversion-relevant animation curves to " +
                "properties AMUSE knows.",
            ["amuse.slotSeparation.ConversionStateUnderAdditiveLayer"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.ConversionStateUnderAdditiveLayer:description"] =
                "An additive animation layer touches conversion-relevant " +
                "state of slot {0}. Reason: {1}. The slot keeps its " +
                "original material.",
            ["amuse.slotSeparation.ConversionStateUnderAdditiveLayer:hint"] =
                "Move the conversion-relevant curves out of the additive " +
                "layer.",
            ["amuse.slotSeparation.ConversionStateUnderUnnormalizedDirectBlendTree"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.ConversionStateUnderUnnormalizedDirectBlendTree:description"] =
                "An unnormalized direct blend tree touches " +
                "conversion-relevant state of slot {0} of renderer '{2}'. Reason: {1}. The " +
                "slot keeps its original material.",
            ["amuse.slotSeparation.ConversionStateUnderUnnormalizedDirectBlendTree:hint"] =
                "Normalize the blend tree weights, or move the curves " +
                "out of the direct blend tree.",
            ["amuse.slotSeparation.RendererChangedSincePreparation"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.RendererChangedSincePreparation:description"] =
                "The renderer, its mesh, or its slot array changed after " +
                "AMUSE prepared slot {0} of renderer '{2}', so the proof " +
                "no longer applies. Reason: {1}. The slot keeps its " +
                "original material.",
            ["amuse.slotSeparation.RendererChangedSincePreparation:hint"] =
                "Another build step replaced the mesh or the slots. Run " +
                "AMUSE last, or accept the slot stays unchanged.",
            ["amuse.slotSeparation.SamplingPolicyChanged"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.SamplingPolicyChanged:description"] =
                "AMUSE cannot reuse the prepared sampling proof for " +
                "slot {0} of renderer '{2}'. The target or acceptance " +
                "changed, or the target has no sampling policy. Reason: " +
                "{1}. The slot keeps its original material.",
            ["amuse.slotSeparation.SamplingPolicyChanged:hint"] =
                "Use a supported target and run the build again. Keep " +
                "the target and acceptance settings unchanged during the build.",
            ["amuse.slotSeparation.TransientUnlockRestoreMismatch"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.TransientUnlockRestoreMismatch:description"] =
                "Material slot {0} of renderer '{2}' holds a locked " +
                "material. AMUSE unlocked a copy of it for the build, but " +
                "the copy did not pass verification. The material is " +
                "locked and its original shader is verified. The locked " +
                "shader text did not match what AMUSE can reconstruct. " +
                "Reason: {1}. The slot keeps its original locked material.",
            ["amuse.slotSeparation.TransientUnlockRestoreMismatch:hint"] =
                "Check that the lock tool and the original shader are the " +
                "installed versions the lock recorded. The original " +
                "shader is verified, so the miss is in the locked shader " +
                "text.",
            ["amuse.slotSeparation.TransientUnlockCloneRetained"] =
                "AMUSE kept an unlocked copy for material slot {0} of " +
                "renderer '{2}'.",
            ["amuse.slotSeparation.TransientUnlockCloneRetained:description"] =
                "Material slot {0} of renderer '{2}' holds your " +
                "original locked material. The lock tool did not lock " +
                "an unlocked build copy again. AMUSE could not prove " +
                "that every animation now uses your locked material. A " +
                "destroyed material that an animation still names would " +
                "break the build, so AMUSE kept the unlocked copies " +
                "alive. A retained copy can be the temporary copy of " +
                "your material, or the AMUSE-generated material. " +
                "Reason: {1}. At runtime an animation may still show an " +
                "unlocked copy in this slot.",
            ["amuse.slotSeparation.TransientUnlockCloneRetained:hint"] =
                "Check the animations that swap this slot, and check " +
                "that the lock tool works on this machine, then run the " +
                "build again.",
            ["amuse.slotSeparation.LockedMaterialPropertyBlock"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.LockedMaterialPropertyBlock:description"] =
                "Material slot {0} of renderer '{2}' holds a locked " +
                "material. A renderer that shows this material carries " +
                "a property block. The block would give the locked " +
                "material and its unlocked build copy different values. " +
                "The slot keeps its original locked material.",
            ["amuse.slotSeparation.LockedMaterialPropertyBlock:hint"] =
                "Remove the property block from the renderers that show " +
                "this material, then run the build again.",
            ["amuse.slotSeparation.LockedMaterialAnimationMismatch"] =
                "AMUSE left material slot {0} of renderer '{2}' unchanged.",
            ["amuse.slotSeparation.LockedMaterialAnimationMismatch:description"] =
                "Material slot {0} of renderer '{2}' holds a locked " +
                "material. An animation drives a property that the " +
                "locked material bakes or reads under another name. An " +
                "unlocked build copy would follow that animation, so the " +
                "two would render different values. The slot keeps its " +
                "original locked material.",
            ["amuse.slotSeparation.LockedMaterialAnimationMismatch:hint"] =
                "Remove the animation curves that drive the baked or " +
                "renamed properties of this locked material, then run " +
                "the build again.",

            // --- Merge avatar refusals ---
            ["amuse.merge.ExtraMemoryOutOfRange"] =
                "AMUSE did not merge the materials of this avatar.",
            ["amuse.merge.ExtraMemoryOutOfRange:description"] =
                "Extra Memory must be from 0 to 500 MB. Every " +
                "material slot keeps its material.",
            ["amuse.merge.ExtraMemoryOutOfRange:hint"] =
                "Set Extra Memory to a value from 0 to 500 MB.",
            ["amuse.merge.SelectionOutOfRange"] = "AMUSE kept the materials of this avatar.",
            ["amuse.merge.SelectionOutOfRange:description"] = "A material selection setting is outside its allowed range.",
            ["amuse.merge.SelectionOutOfRange:hint"] = "Review the objective, search effort and memory limits.",
            ["amuse.atlas.SelectionOutOfRange"] = "AMUSE did not atlas this avatar.",
            ["amuse.atlas.SelectionOutOfRange:description"] = "A material selection setting is outside its allowed range.",
            ["amuse.atlas.SelectionOutOfRange:hint"] = "Review the objective, search effort and memory limits.",
            ["amuse.atlas.SelectionOutOfRange:short"] = "invalid material selection settings",

            ["amuse.merge.UnsupportedBuildTarget"] =
                "AMUSE did not merge the materials of this avatar.",
            ["amuse.merge.UnsupportedBuildTarget:description"] =
                "Material merging runs only for Windows builds. Every " +
                "material slot keeps its material.",
            ["amuse.merge.UnsupportedBuildTarget:hint"] =
                "Build for Windows to use material merging.",

            ["amuse.merge.AnimationGraphUnavailable"] =
                "AMUSE did not merge the materials of this avatar.",
            ["amuse.merge.AnimationGraphUnavailable:description"] =
                "AMUSE could not read the animation graph of the " +
                "avatar. Every material slot keeps its material.",
            ["amuse.merge.AnimationGraphUnavailable:hint"] =
                "Check the console for the animation graph error, " +
                "then build again.",

            ["amuse.native.Result"] = "AMUSE checked a native material group.",
            ["amuse.native.Result:description"] = "{0}",
            ["amuse.native.Result:hint"] = "See Merge Settings to change the allowed transformations.",

            // --- Merge summary, groups and refused uses ---
            ["amuse.merge.Summary"] =
                "AMUSE merged {0} out of {1} material slots.",
            ["amuse.merge.Summary:description"] =
                "AMUSE built {2}. The groups add {3} of memory. " +
                "Slots participating in cross-renderer groups: {4}. " +
                "Direct slot reduction: {6}. Additional slots conditional on d4rk: {7}.{5}",
            ["amuse.merge.Summary:hint"] =
                "Each group has its own entry. Each slot that did not " +
                "merge has its own entry with the exact cause.",

            ["amuse.merge.Group"] =
                "AMUSE built merge group {0} for the shader row '{1}'.",
            ["amuse.merge.Group:description"] =
                "The group draws {2} with one stock material. {3} " +
                "The group adds {4} of memory. Strict fallback preserved. " +
                "Direct slot reduction: {6}. Additional slots conditional on d4rk: {7}.\n\nSlots:\n{5}",
            ["amuse.merge.Group:hint"] =
                "The group keeps the original shader. " +
                "With Allow Draw Order Change on, opaque " +
                "slots that did not draw next to each other can now " +
                "draw in another order. Overlapping parts at equal " +
                "depth can then look different. Turn the setting off " +
                "if you see that.",

            ["amuse.merge.Mode.WithinRenderer"] =
                "AMUSE joined the slots into one part of their mesh.",
                ["amuse.merge.Mode.JoinedRenderers"] = "AMUSE joins compatible renderers on the build copy.",
            ["amuse.merge.Mode.SharedForD4rk"] =
                "The slots share a material. Further consolidation depends on d4rk merging their meshes.",
            ["amuse.merge.UseRefused"] =
                "AMUSE did not merge material slot {0} of renderer " +
                "'{1}' ({2}).",
            ["amuse.merge.UseRefused:description"] =
                "The cause: {3}. The slot keeps its material.{4}",
            ["amuse.merge.UseRefused:hint"] =
                "The last sentence names the value that stopped the " +
                "merge. Change that value if you want AMUSE to merge " +
                "this slot.",

            // --- Merge use refusal short causes ---
            // The summary line and each refused use line name a cause
            // with these lower case phrases.
            ["amuse.mergeUse.ArtistPolicy:short"] =
                "material protection prevents merging or moving this slot",
            ["amuse.mergeUse.AnimationGraphUnavailable:short"] =
                "the animation graph could not be read",
            ["amuse.mergeUse.UnsupportedRenderer:short"] =
                "the renderer is not a mesh renderer or a skinned mesh " +
                "renderer",
            ["amuse.mergeUse.MissingMesh:short"] =
                "the renderer has no mesh",
            ["amuse.mergeUse.MissingMaterial:short"] =
                "the slot has no material",
            ["amuse.mergeUse.NonTriangleTopology:short"] =
                "the mesh part of the slot is not made of triangles",
            ["amuse.mergeUse.SlotSharesSubmesh:short"] =
                "the slot draws a mesh part that another slot draws too",
            ["amuse.mergeUse.AnimatedRendererShape:short"] =
                "an animation changes the mesh or the slot count",
            ["amuse.mergeUse.UnattestedShader:short"] =
                "the shader is not a supported version",
            ["amuse.mergeUse.MaterialValuesDiffer:short"] =
                "the materials need different values on the original shader",
            ["amuse.mergeUse.IndexRangeUnsupported:short"] =
                "the combined vertex indices may not fit the mesh index format",
            ["amuse.mergeUse.NoMergeModel:short"] =
                "AMUSE cannot merge this kind of shader",
            ["amuse.mergeUse.PropertyBlockOnDifferingProperty:short"] =
                "a property block sets a value that differs between " +
                "the slots",
            ["amuse.mergeUse.UnrecognizedRendererBinding:short"] =
                "an animation changes a renderer value that AMUSE " +
                "does not know",
            ["amuse.mergeUse.ParticleSystemUsesSlot:short"] =
                "a particle system emits from the renderer",
            ["amuse.mergeUse.RenderStateDiffers:short"] =
                "the render state differs from the other slots",
            ["amuse.mergeUse.KeywordsDiffer:short"] =
                "the shader keywords differ from the other slots",
            ["amuse.mergeUse.PassStateDiffers:short"] =
                "the enabled shader passes differ from the other slots",
            ["amuse.mergeUse.DrawOrderNotContiguous:short"] =
                "merging would change the draw order",
            ["amuse.mergeUse.BlendedAcrossRenderers:short"] =
                "the slot blends with a slot on another renderer",
            ["amuse.mergeUse.SharedMeshAssignmentDiffers:short"] =
                "another renderer uses the same mesh and merges it " +
                "differently",
            ["amuse.mergeUse.SwapGroupNotClosed:short"] =
                "a clip swaps some of these slots but not the others",
            ["amuse.mergeUse.ExtraMemoryBudget:short"] =
                "the group needs more memory than Extra Memory allows",
            ["amuse.mergeUse.Selection:short"] = "another material choice ranked higher",
            ["amuse.mergeUse.RendererPathShared:short"] =
                "another renderer of the avatar has the same path",

            // --- Atlas refusals ---
            ["amuse.atlas.UnsupportedBuildTarget"] =
                "AMUSE did not atlas this avatar.",
            ["amuse.atlas.UnsupportedBuildTarget:description"] =
                "Atlasing runs only for Windows builds. Every " +
                "material keeps its textures.",
            ["amuse.atlas.UnsupportedBuildTarget:hint"] =
                "Build for Windows to use atlasing.",

            ["amuse.atlas.MaximumPageSizeOutOfRange"] =
                "AMUSE did not atlas this avatar.",
            ["amuse.atlas.MaximumPageSizeOutOfRange:description"] =
                "The maximum atlas page size must be from 1 to 8192. " +
                "VRChat does not accept a larger texture.",
            ["amuse.atlas.MaximumPageSizeOutOfRange:hint"] =
                "Set the maximum page size to 8192 or less.",

            ["amuse.atlas.ProtectedMipLevelCountOutOfRange"] =
                "AMUSE did not atlas this avatar.",
            ["amuse.atlas.ProtectedMipLevelCountOutOfRange:description"] =
                "The protected mip level count must be from 1 to 14.",
            ["amuse.atlas.ProtectedMipLevelCountOutOfRange:hint"] =
                "Set the protected mip level count to a value from " +
                "1 to 14.",

            ["amuse.atlas.AnimationGraphUnavailable"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.AnimationGraphUnavailable:description"] =
                "AMUSE could not read the animation graph of the " +
                "avatar. The slot keeps its original bindings.{5}",
            ["amuse.atlas.AnimationGraphUnavailable:hint"] =
                "Check the console for the animation graph error, " +
                "then build again.",

            ["amuse.atlas.UnsupportedRenderer"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.UnsupportedRenderer:description"] =
                "AMUSE reads mesh renderers and skinned mesh " +
                "renderers only. This renderer type is not one of " +
                "them. The slot keeps its original bindings.{5}",
            ["amuse.atlas.UnsupportedRenderer:hint"] =
                "Nothing is wrong. AMUSE does not support this " +
                "renderer type yet.",

            ["amuse.atlas.MissingMesh"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.MissingMesh:description"] =
                "The renderer has no mesh, or its mesh has no parts. " +
                "There are no triangles to move into a page. The " +
                "slot keeps its original bindings.{5}",
            ["amuse.atlas.MissingMesh:hint"] =
                "Assign a mesh with at least one part to the " +
                "renderer, or delete the renderer.",

            ["amuse.atlas.MissingMaterial"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.MissingMaterial:description"] =
                "The slot has no material. The slot keeps its " +
                "original bindings.{5}",
            ["amuse.atlas.MissingMaterial:hint"] =
                "Assign a material to the slot.",

            ["amuse.atlas.AnimatedRendererShape"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.AnimatedRendererShape:description"] =
                "An animation changes the mesh or the slot count of " +
                "this renderer. AMUSE cannot follow that change. " +
                "Every slot of the renderer keeps its original " +
                "bindings.{5}",
            ["amuse.atlas.AnimatedRendererShape:hint"] =
                "Remove the mesh-swap or slot-count animation if " +
                "you want AMUSE to atlas this renderer.",

            ["amuse.atlas.AnimatedMaterialSlot"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.AnimatedMaterialSlot:description"] =
                "An animation swaps the material of this slot. A " +
                "page material cannot follow a swap. The slot keeps " +
                "its original bindings.{5}",
            ["amuse.atlas.AnimatedMaterialSlot:hint"] =
                "Remove the material-swap animation if you want " +
                "AMUSE to atlas this slot.",

            ["amuse.atlas.UnattestedShader"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.UnattestedShader:description"] =
                "The shader of the material matches no reviewed " +
                "shader row. AMUSE moves textures only for shaders " +
                "it reviewed byte for byte. The slot keeps its " +
                "original bindings.{5}",
            ["amuse.atlas.UnattestedShader:hint"] =
                "Use a supported shader version, or ask for a " +
                "review of this shader.",

            ["amuse.atlas.LockedShader"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.LockedShader:description"] =
                "The material is locked by the shader optimizer. " +
                "AMUSE reads unlocked materials only. The slot keeps " +
                "its original bindings.{5}",
            ["amuse.atlas.LockedShader:hint"] =
                "Unlock the material, build once, then lock it " +
                "again.",

            ["amuse.atlas.NoRouteTable"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.NoRouteTable:description"] =
                "The shader row is admitted, but AMUSE has no route " +
                "table for it yet. The slot keeps its original " +
                "bindings.{5}",
            ["amuse.atlas.NoRouteTable:hint"] =
                "Nothing is wrong with your avatar. This shader " +
                "needs a later AMUSE version.",

            ["amuse.atlas.KeywordNotAllowed"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.KeywordNotAllowed:description"] =
                "The material enables a shader feature that the " +
                "atlas route does not cover. The slot keeps its " +
                "original bindings.{5}",
            ["amuse.atlas.KeywordNotAllowed:hint"] =
                "Turn the feature off if you want AMUSE to atlas " +
                "this slot.",

            ["amuse.atlas.RequiredValueNotHeld"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.RequiredValueNotHeld:description"] =
                "A setting of the material moves or reads the main " +
                "texture in a way the atlas route cannot follow. " +
                "The slot keeps its original bindings.{5}",
            ["amuse.atlas.RequiredValueNotHeld:hint"] =
                "Set the main texture to UV0, turn pixel mode, " +
                "stochastic sampling, and the ambient occlusion " +
                "blocker off, and keep sharpened alpha to coverage " +
                "off while alpha to coverage is on.",

            ["amuse.atlas.UnlistedTexture"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.UnlistedTexture:description"] =
                "The material assigns a texture that the atlas " +
                "route does not know. An unlisted texture can read " +
                "the rewritten channel. The slot keeps its original " +
                "bindings.{5}",
            ["amuse.atlas.UnlistedTexture:hint"] =
                "Remove the texture if the material does not need " +
                "it.",

            ["amuse.atlas.PropertyBlockOnRouteProperty"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.PropertyBlockOnRouteProperty:description"] =
                "A property block sets the main texture, its " +
                "transform, or a route condition on this slot. The " +
                "page cannot follow a property block. The slot " +
                "keeps its original bindings.{5}",
            ["amuse.atlas.PropertyBlockOnRouteProperty:hint"] =
                "Remove the property block entry if you want AMUSE " +
                "to atlas this slot.",

            ["amuse.atlas.AnimatedRouteProperty"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.AnimatedRouteProperty:description"] =
                "An animation drives the main texture, its " +
                "transform, or a route condition. The page cannot " +
                "follow an animated route property. The slot keeps " +
                "its original bindings.{5}",
            ["amuse.atlas.AnimatedRouteProperty:hint"] =
                "Remove the animation curves of the main texture " +
                "if you want AMUSE to atlas this slot.",

            ["amuse.atlas.MissingMainTexture"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.MissingMainTexture:description"] =
                "The material has no main texture. There is nothing " +
                "to move into a page. The slot keeps its original " +
                "bindings.{5}",
            ["amuse.atlas.MissingMainTexture:hint"] =
                "Assign a main texture if you want AMUSE to atlas " +
                "this slot.",

            ["amuse.atlas.UnsupportedTextureDimension"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.UnsupportedTextureDimension:description"] =
                "The main texture is not a 2D texture. The page " +
                "holds 2D textures only. The slot keeps its " +
                "original bindings.{5}",
            ["amuse.atlas.UnsupportedTextureDimension:hint"] =
                "Use a 2D main texture if you want AMUSE to atlas " +
                "this slot.",

            ["amuse.atlas.SourceNotAnAsset"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.SourceNotAnAsset:description"] =
                "The main texture is not an asset on disk. AMUSE " +
                "copies textures through their import settings. The " +
                "slot keeps its original bindings.{5}",
            ["amuse.atlas.SourceNotAnAsset:hint"] =
                "Save the texture as an asset if you want AMUSE " +
                "to atlas this slot.",

            ["amuse.atlas.UnsupportedFormat"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.UnsupportedFormat:description"] =
                "The main texture has a format the page cannot " +
                "copy. The page copies RGBA32, RGB24, DXT1, DXT5, " +
                "BC4, BC5, and BC7 only, and never a crunched " +
                "texture. The slot keeps its original bindings.{5}",
            ["amuse.atlas.UnsupportedFormat:hint"] =
                "Import the texture in a supported format if you " +
                "want AMUSE to atlas this slot.",

            ["amuse.atlas.UnsupportedWrap"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.UnsupportedWrap:description"] =
                "The main texture wraps in Mirror mode. The page " +
                "border covers Clamp and Repeat only. The slot " +
                "keeps its original bindings.{5}",
            ["amuse.atlas.UnsupportedWrap:hint"] =
                "Set the texture wrap to Clamp or Repeat if you " +
                "want AMUSE to atlas this slot.",

            ["amuse.atlas.NonIdentityTransform"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.NonIdentityTransform:description"] =
                "The main texture has tiling, offset, or panning. " +
                "The route moves one UV region, so a transform " +
                "would render wrong. The slot keeps its original " +
                "bindings.{5}",
            ["amuse.atlas.NonIdentityTransform:hint"] =
                "Set the tiling to one, the offset to zero, and " +
                "the pan to zero if you want AMUSE to atlas this " +
                "slot.",

            ["amuse.atlas.MissingRouteChannel"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.MissingRouteChannel:description"] =
                "The mesh has no UV0 channel. The route rewrites " +
                "UV0. The slot keeps its original bindings.{5}",
            ["amuse.atlas.MissingRouteChannel:hint"] =
                "Give the mesh a UV0 channel if you want AMUSE " +
                "to atlas this slot.",

            ["amuse.atlas.UvOutsideUnitSquare"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.UvOutsideUnitSquare:description"] =
                "A UV value of this slot lies outside the range " +
                "from zero to one. The route places one rectangle " +
                "per texture. The slot keeps its original " +
                "bindings.{5}",
            ["amuse.atlas.UvOutsideUnitSquare:hint"] =
                "Fit the UVs of the mesh into the unit square if " +
                "you want AMUSE to atlas this slot.",

            ["amuse.atlas.SourceNotAligned"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.SourceNotAligned:description"] =
                "The main texture size does not align to the " +
                "block grid at a protected mip level. A protected " +
                "level is a raw block copy. The slot keeps its " +
                "original bindings.{5}",
            ["amuse.atlas.SourceNotAligned:hint"] =
                "Resize the texture to a multiple of four texels " +
                "if you want AMUSE to atlas this slot.",

            ["amuse.atlas.SourceMipChainTooShort"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.SourceMipChainTooShort:description"] =
                "The main texture has fewer mip levels than the " +
                "protected level count. The page copies the " +
                "protected levels from the source. The slot keeps " +
                "its original bindings.{5}",
            ["amuse.atlas.SourceMipChainTooShort:hint"] =
                "Enable mip maps on the texture, or lower the " +
                "protected mip level count.",

            ["amuse.atlas.ClampEdgeOnBc7"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.ClampEdgeOnBc7:description"] =
                "The source is a BC7 texture that needs a clamp " +
                "edge border. AMUSE cannot write that border " +
                "exactly. The slot keeps its original bindings.{5}",
            ["amuse.atlas.ClampEdgeOnBc7:hint"] =
                "Set the texture wrap to Repeat, or use a " +
                "different format, if you want AMUSE to atlas " +
                "this slot.",

            ["amuse.atlas.PlacementTooLarge"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.PlacementTooLarge:description"] =
                "The source region does not fit a page of the " +
                "maximum page size. The slot keeps its original " +
                "bindings.{5}",
            ["amuse.atlas.PlacementTooLarge:hint"] =
                "Raise the maximum page size, use a smaller source " +
                "texture, or shrink the UV area the mesh uses.",

            ["amuse.atlas.GroupBudget"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.GroupBudget:description"] =
                "The pages of this group would hold more bytes " +
                "than the group limit allows. The value is {2}. " +
                "The limit is {3}. Every use of the " +
                "group keeps its original bindings.{5}",
            ["amuse.atlas.GroupBudget:hint"] =
                "Reduce the textures of the group, or raise the " +
                "limit.",

            ["amuse.atlas.AvatarBudget"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.AvatarBudget:description"] =
                "The retained pages and mesh changes would add more bytes " +
                "than the avatar limit allows. The value is {2}. " +
                "The limit is {3}. Every use of the " +
                "group keeps its original bindings.{5}",
            ["amuse.atlas.AvatarBudget:hint"] =
                "Reduce the textures of the avatar, or raise the " +
                "limit.",

            ["amuse.atlas.PeakBudget"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.PeakBudget:description"] =
                "Building the pages of this group would need more " +
                "temporary memory than the peak limit allows. The " +
                "value is {2}. The limit is {3}. Every " +
                "use of the group keeps its original bindings.{5}",
            ["amuse.atlas.PeakBudget:hint"] =
                "Reduce the textures of the group, or raise the " +
                "limit.",

            ["amuse.atlas.Layout"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.Layout:description"] =
                "The page could not preserve the source sampling or UV layout.{5}",
            ["amuse.atlas.Layout:hint"] =
                "Check the UV islands, mip chain and sampler settings of every companion texture.",
            ["amuse.atlas.Layout:short"] = "unverified UV or mip layout",

            ["amuse.atlas.SourceAcquisitionFailed"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.SourceAcquisitionFailed:description"] =
                "AMUSE could not open a readable copy of a source " +
                "texture of this group. Every use of the group " +
                "keeps its original bindings.{5}",
            ["amuse.atlas.SourceAcquisitionFailed:hint"] =
                "AMUSE could not read a copy of the texture. " +
                "Reimport the texture, then build again.",

            ["amuse.atlas.SlotSharesSubmesh"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.SlotSharesSubmesh:description"] =
                "The renderer has more material slots than the " +
                "mesh has parts. The extra slots draw the last " +
                "part again, so one submesh would need two " +
                "different UV regions. The slot keeps its " +
                "original bindings.{5}",
            ["amuse.atlas.SlotSharesSubmesh:hint"] =
                "Give the mesh one part per material slot, or " +
                "remove the extra slots.",

            ["amuse.atlas.NonTriangleTopology"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.NonTriangleTopology:description"] =
                "The mesh part of this slot is not made of " +
                "triangles. The route moves triangles only. The " +
                "slot keeps its original bindings.{5}",
            ["amuse.atlas.NonTriangleTopology:hint"] =
                "Convert the mesh part to triangles if you want " +
                "AMUSE to atlas this slot.",

            ["amuse.atlas.EmptySubmesh"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.EmptySubmesh:description"] =
                "The mesh part of this slot has no triangles. The " +
                "route moves triangles, so an empty part has no " +
                "region to move. The slot keeps its original " +
                "bindings.{5}",
            ["amuse.atlas.EmptySubmesh:hint"] =
                "Remove the empty mesh part if you want AMUSE to " +
                "atlas this slot.",

            ["amuse.atlas.ArtistPolicy"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.ArtistPolicy:description"] =
                "Material protection keeps the original texture bindings and UVs.{5}",
            ["amuse.atlas.ArtistPolicy:hint"] =
                "Check Material Protection and the AMUSE Material Policy components on this branch.",
            ["amuse.atlas.ArtistPolicy:short"] =
                "material protection prevents atlasing",

            ["amuse.atlas.SingleSourceGroup"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.SingleSourceGroup:description"] =
                "Every slot of this group uses the same source " +
                "textures. A page would copy them and add texture " +
                "memory, and no merge could use it. The slot keeps " +
                "its original bindings.{5}",
            ["amuse.atlas.SingleSourceGroup:hint"] =
                "Nothing is wrong. Slots that share one material and " +
                "one texture need no atlas.",

            ["amuse.atlas.CompanionSizeMismatch"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.CompanionSizeMismatch:description"] =
                "A route texture must have the size of the main " +
                "texture, divided by the same power of two on both " +
                "axes. Its page uses the main page layout at that " +
                "scale. The slot keeps its original bindings.{5}",
            ["amuse.atlas.CompanionSizeMismatch:hint"] =
                "Import the route texture at the main texture size, or " +
                "at one half, one quarter, or a smaller power of two " +
                "of it.",

            ["amuse.atlas.RouteSamplerMismatch"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.RouteSamplerMismatch:description"] =
                "The outline pass reads the route textures with the " +
                "sampler of the outline texture. That sampler differs " +
                "from the main texture sampler, so one page border " +
                "cannot serve both passes. The slot keeps its original " +
                "bindings.{5}",
            ["amuse.atlas.RouteSamplerMismatch:hint"] =
                "Use the main texture as the outline texture, or give " +
                "the outline texture the filter, wrap, and anisotropy " +
                "settings of the main texture.",

            ["amuse.atlas.KeywordSetUnset"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.KeywordSetUnset:description"] =
                "The material turns on no keyword of a shader mode. " +
                "Unity then draws the first keyword of the mode. The " +
                "atlas route reads the mode as off, so it cannot " +
                "follow the shader. The slot keeps its original " +
                "bindings.{5}",
            ["amuse.atlas.KeywordSetUnset:hint"] =
                "Pick the mode again in the shader inspector. Then the " +
                "material turns on one keyword of the mode.",

            ["amuse.atlas.CoordinateChannelMissing"] =
                "AMUSE did not atlas material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.CoordinateChannelMissing:description"] =
                "The material reads a UV channel that the mesh does " +
                "not have. Unity then reads UV0 in its place. The " +
                "atlas changes UV0, so this read would change too. " +
                "The slot keeps its original bindings.{5}",
            ["amuse.atlas.CoordinateChannelMissing:hint"] =
                "Give the mesh the UV channel that the message names " +
                "if you want AMUSE to atlas this slot.",

            // --- Atlas refusal short causes ---
            // The inspector view and the summary line name a cause
            // with these lower case phrases.
            ["amuse.atlas.UnsupportedBuildTarget:short"] =
                "the build target is not Windows",
            ["amuse.atlas.MaximumPageSizeOutOfRange:short"] =
                "the maximum page size is out of range",
            ["amuse.atlas.ProtectedMipLevelCountOutOfRange:short"] =
                "the protected mip level count is out of range",
            ["amuse.atlas.AnimationGraphUnavailable:short"] =
                "the animation graph could not be read",
            ["amuse.atlas.UnsupportedRenderer:short"] =
                "the renderer type is not supported",
            ["amuse.atlas.MissingMesh:short"] =
                "the renderer has no mesh",
            ["amuse.atlas.MissingMaterial:short"] =
                "the slot has no material",
            ["amuse.atlas.AnimatedRendererShape:short"] =
                "an animation changes the mesh or the slot count",
            ["amuse.atlas.AnimatedMaterialSlot:short"] =
                "an animation swaps the material",
            ["amuse.atlas.UnattestedShader:short"] =
                "the shader is not a reviewed version",
            ["amuse.atlas.LockedShader:short"] =
                "the material is locked",
            ["amuse.atlas.NoRouteTable:short"] =
                "the shader has no atlas route yet",
            ["amuse.atlas.KeywordNotAllowed:short"] =
                "a shader feature is outside the atlas route",
            ["amuse.atlas.RequiredValueNotHeld:short"] =
                "a material setting moves or reads the main texture",
            ["amuse.atlas.UnlistedTexture:short"] =
                "the material uses another texture",
            ["amuse.atlas.PropertyBlockOnRouteProperty:short"] =
                "a property block sets a route property",
            ["amuse.atlas.AnimatedRouteProperty:short"] =
                "an animation drives a route property",
            ["amuse.atlas.MissingMainTexture:short"] =
                "the material has no main texture",
            ["amuse.atlas.UnsupportedTextureDimension:short"] =
                "a route texture is not 2D",
            ["amuse.atlas.SourceNotAnAsset:short"] =
                "a route texture is not an imported asset",
            ["amuse.atlas.UnsupportedFormat:short"] =
                "a route texture format is not supported",
            ["amuse.atlas.UnsupportedWrap:short"] =
                "a route texture uses Mirror wrap",
            ["amuse.atlas.NonIdentityTransform:short"] =
                "a route texture has tiling, offset, or panning",
            ["amuse.atlas.MissingRouteChannel:short"] =
                "the mesh has no UV0",
            ["amuse.atlas.UvOutsideUnitSquare:short"] =
                "a UV lies outside the range from 0 to 1",
            ["amuse.atlas.SourceNotAligned:short"] =
                "a route texture size does not fit the block grid",
            ["amuse.atlas.SourceMipChainTooShort:short"] =
                "a route texture has too few mip levels",
            ["amuse.atlas.ClampEdgeOnBc7:short"] =
                "a BC7 texture needs a clamp border",
            ["amuse.atlas.PlacementTooLarge:short"] =
                "the UV region is larger than a page",
            ["amuse.atlas.GroupBudget:short"] =
                "the group memory limit",
            ["amuse.atlas.Selection"] =
                "AMUSE kept material slot {0} of renderer '{1}' ({4}).",
            ["amuse.atlas.Selection:description"] =
                "Keeping these inputs or choosing another group better meets the material objective.{5}",
            ["amuse.atlas.Selection:hint"] =
                "Review the material objective and search effort.",
            ["amuse.atlas.Selection:short"] = "another material choice ranked higher",
            ["amuse.atlas.AvatarBudget:short"] =
                "the avatar memory limit",
            ["amuse.atlas.PeakBudget:short"] =
                "the build memory limit",
            ["amuse.atlas.SourceAcquisitionFailed:short"] =
                "a source texture could not be read",
            ["amuse.atlas.SlotSharesSubmesh:short"] =
                "the slot shares a mesh part with another slot",
            ["amuse.atlas.NonTriangleTopology:short"] =
                "the mesh part is not triangles",
            ["amuse.atlas.EmptySubmesh:short"] =
                "the mesh part has no triangles",
            ["amuse.atlas.SingleSourceGroup:short"] =
                "no other texture shares a page with it",
            ["amuse.atlas.CompanionSizeMismatch:short"] =
                "a route texture size does not fit the main texture size",
            ["amuse.atlas.RouteSamplerMismatch:short"] =
                "the outline texture sampler differs from the main texture sampler",
            ["amuse.atlas.KeywordSetUnset:short"] =
                "a shader mode has no keyword on",
            ["amuse.atlas.CoordinateChannelMissing:short"] =
                "the material reads a UV channel the mesh does not have",

            // --- Atlas summary ---
            ["amuse.atlas.Summary"] =
                "AMUSE atlased {0} out of {1} material slots.",
            ["amuse.atlas.Summary:description"] =
                "AMUSE built {2} with {3}. The pages add {4} of " +
                "texture memory. The source textures of the atlased " +
                "slots use {5}. They can stay in the avatar when " +
                "another object still uses them.{6}",
            ["amuse.atlas.Summary:hint"] =
                "Each slot that did not atlas has its own entry with " +
                "the exact cause.",

            // --- Avatar footprint ---
            ["amuse.footprint.Summary"] =
                "AMUSE changed the avatar from {0} to {1} material slots.",
            ["amuse.footprint.Summary:description"] =
                "The mesh renderers of the avatar held {0} material " +
                "slots before AMUSE and {1} after. The 2D textures and " +
                "texture arrays total {2} before AMUSE and {3} after. " +
                "AMUSE counts each full mip chain once. " +
                "Animation-only inputs: {4}. " +
                "Textures marked for streaming: {5}. " +
                "This does not measure GPU residency. " +
                "Other textures with unknown sizes: {6}. " +
                "Estimated mesh data: {7}. " +
                "Predicted temporary atlas peak: {8}. Charged against Extra Memory: {9}. " +
                "Measured residency, bandwidth, editor peak and download size are unknown.",
            ["amuse.footprint.Summary:hint"] =
                "Each alpha separation split adds one material slot. " +
                "Atlas pages and baked maps can add texture memory. " +
                "VRChat ranks the avatar by its own rules. Compare " +
                "these numbers with " +
                "the performance rank that the VRChat SDK shows.",

            // --- Atlas page sets ---
            ["amuse.atlas.PageSet"] =
                "AMUSE built atlas page set {0} for the shader row " +
                "'{1}'.",
            ["amuse.atlas.PageSet:description"] =
                "The set moves {3} onto {2}. The set is a merge-ready " +
                "candidate. One material configuration serves every " +
                "slot of the set. AMUSE compared animated properties " +
                "by name only, so a later merge must check those " +
                "animations again. Only the page texture differs " +
                "between pages. Strict fallback preserved. " +
                "The pages add {4} of texture memory. The set " +
                "copies from {5} with {6}. These sources can stay " +
                "in the avatar if another object uses them. Atlasing alone " +
                "does not reduce draw calls or material slots." +
                "\n\nPages:\n{7}\n\nSlots:\n{8}",
            ["amuse.atlas.PageSet:hint"] =
                "Texture memory can grow with atlasing. Material Merging can join " +
                "compatible slots after checking their animations again.",
        };


        /// <summary>True when the table holds a string for the key.</summary>
        internal static bool Has(string key)
        {
            return Strings.ContainsKey(key);
        }

        /// <summary>The plain English string, or an empty string.</summary>
        internal static string Get(string key)
        {
            return Strings.TryGetValue(key, out var value) ? value : "";
        }

        /// <summary>
        /// The finished sentence for a display row. The console
        /// substitutes through SimpleError when it emits an error, and
        /// it keeps that path. The dry run needs the same sentence text
        /// without an error object, so the substitution lives here.
        /// This records the deliberate deviation from the spec's
        /// first-issue wording, corrected in the spec's second revision.
        /// An unknown key gives the empty string, because the dry run
        /// guards with Has. A token past the supplied arguments stays
        /// untouched.
        /// </summary>
        internal static string Format(string key, params string[] args)
        {
            if (!Has(key))
            {
                return "";
            }

            var sentence = Get(key);
            for (var index = 0; index < args.Length; index++)
            {
                sentence = sentence.Replace(
                    "{" + index + "}", args[index] ?? "");
            }

            return sentence;
        }

        internal static string RendererKey(RendererAnalysisRefusal cause)
        {
            return Prefix + "renderer." + cause;
        }


        internal static string AvatarKey(AvatarAnimationRefusal cause)
        {
            return Prefix + "avatar." + cause;
        }
        internal static string HostKey(HostLifecycleRefusal cause)
        {
            return Prefix + "host." + cause;
        }

        /// <summary>
        /// The report key for one avatar-scope atlas refusal. The
        /// refusal vocabulary maps one-to-one, and
        /// <see cref="AtlasUseRefusal.None"/> never names a fact
        /// because the report helper rejects it outright.
        /// </summary>
        internal static string AtlasKey(AtlasUseRefusal cause)
        {
            return Prefix + "atlas." + cause;
        }

        /// <summary>
        /// The report key for one avatar-scope merge refusal. The
        /// refusal vocabulary maps one-to-one, and
        /// <see cref="MergeAvatarRefusal.None"/> never names a fact
        /// because the report helper rejects it outright.
        /// </summary>
        internal static string MergeKey(MergeAvatarRefusal cause)
        {
            return Prefix + "merge." + cause;
        }

        /// <summary>
        /// The report key stem of one use-scope merge refusal. The
        /// summary line and the refused use line read its short cause
        /// phrase. <see cref="MergeUseRefusal.None"/> never names a
        /// fact, because the refusal record rejects it.
        /// </summary>
        internal static string MergeUseKey(MergeUseRefusal cause)
        {
            return Prefix + "mergeUse." + cause;
        }

        /// <summary>
        /// The report key for one texture capture refusal family. The slot
        /// resolution carries the refusal records; a report names the exact
        /// family through this key, in the shape every other refusal
        /// vocabulary uses.
        /// </summary>
        internal static string TextureCaptureKey(
            TextureCaptureRefusalReason cause)
        {
            return Prefix + "texture." + cause;
        }

        /// <summary>
        /// The report key for one texture property whose source has no alpha
        /// channel. The report names the slot and the texture property.
        /// </summary>
        internal static string TextureAlphaMissingKey
        {
            get { return Prefix + "texture.NoAlphaChannel"; }
        }

        /// <summary>
        /// The report key for one slot whose runtime-state resolution
        /// refused. The report names the slot index and the exact cause.
        /// </summary>
        internal static string SlotAnalysisKey(RendererAnalysisRefusal cause)
        {
            return Prefix + "slotAnalysis.Refusal";
        }

        /// <summary>
        /// The report key for one refused material resolution on a
        /// resolved slot. The report names the slot, the renderer, the
        /// offender material, and the exact failure.
        /// </summary>
        internal static string SlotResolutionKey(AlphaResolutionFailure failure)
        {
            // SemanticsUnknown promotes to a slot refusal at ResolveSlot and
            // never reaches this path. None never names a fact.
            if (failure == AlphaResolutionFailure.None ||
                failure == AlphaResolutionFailure.SemanticsUnknown)
            {
                throw new InvalidOperationException(
                    "Slot resolution reporting has no key for " + failure + ".");
            }
            return Prefix + "slotResolution." + failure;
        }

        /// <summary>
        /// The report key for one slot whose prepared separation was
        /// dropped. The report names the slot index and the exact cause.
        /// </summary>
        internal static string SlotSeparationKey(
            AlphaSeparationSlotRefusal cause)
        {
            return Prefix + "slotSeparation." + cause;
        }

        /// <summary>
        /// The report key for one prepared slot whose conversion
        /// admitted a depth-test divergence. The report names the slot,
        /// the renderer, and the fixed sentence that discloses the
        /// change.
        /// </summary>
        internal static string SlotSeparationDivergenceKey
        {
            get { return Prefix + "slotSeparation.DepthTestDivergence"; }
        }

        /// <summary>
        /// The report key for one prepared slot whose conversion used
        /// the revised premultiply premise. The report names the slot,
        /// the renderer, and its own fixed sentence that states the
        /// normalization fact. The depth sentence stays depth-only.
        /// </summary>
        internal static string SlotSeparationPremultiplyNormalizationKey
        {
            get { return Prefix + "slotSeparation.PremultiplyNormalization"; }
        }

        /// <summary>
        /// The report key for one prepared folded slot whose conversion
        /// used the premultiply premise. The folded slot's moved set
        /// holds unproven triangles, so this entry names the preserve
        /// setting and never claims exact colors. A genuinely proven
        /// slot keeps the exact-color sentence under the unfolded key.
        /// </summary>
        internal static string SlotSeparationPremultiplyNormalizationFoldedKey
        {
            get
            {
                return Prefix +
                       "slotSeparation.PremultiplyNormalizationFolded";
            }
        }

        /// <summary>
        /// The report key for one folded submesh whose triangles moved
        /// onto the opaque material without an opacity proof. The report
        /// names the slot, the renderer, and the unproven triangle
        /// count, and its own sentences state the forced premise and
        /// the preserve setting.
        /// </summary>
        internal static string SlotSeparationForcedOpaqueKey
        {
            get { return Prefix + "slotSeparation.ForcedOpaque"; }
        }

        /// <summary>
        /// The report key for one folded submesh whose fold cause was the
        /// Cutout submenu's own preserve value. The sentences match the
        /// base forced entries and name the Cutout submenu, so the
        /// reader lowers the setting that actually folded the slot.
        /// </summary>
        internal static string SlotSeparationForcedOpaqueCutoutKey
        {
            get { return Prefix + "slotSeparation.ForcedOpaqueCutout"; }
        }

        /// <summary>
        /// The report key for one prepared folded slot whose conversion
        /// used the premultiply premise and whose fold cause was the
        /// Cutout submenu's own preserve value. The entry names the
        /// Cutout submenu and never claims exact colors.
        /// </summary>
        internal static string
            SlotSeparationPremultiplyNormalizationFoldedCutoutKey
        {
            get
            {
                return Prefix +
                       "slotSeparation." +
                       "PremultiplyNormalizationFoldedCutout";
            }
        }

        /// <summary>
        /// The summary key that names one proof policy category. The
        /// closed policy vocabulary maps one-to-one, so an unhandled
        /// value throws instead of disclosing nothing. The key is the
        /// base key; the consumer reads the disclosure sentence under
        /// the same key with the <c>:description</c> suffix, the
        /// convention every other summary sentence follows.
        /// </summary>
        internal static string SamplingSummaryKey(AlphaSamplingPolicy policy)
        {
            switch (policy)
            {
                case AlphaSamplingPolicy.AcceptedNonAnisotropic:
                    return Prefix + "summary.SamplingAccepted";
                case AlphaSamplingPolicy.ConservativeDesktop:
                    return Prefix + "summary.SamplingConservativeDesktop";
                case AlphaSamplingPolicy.ConservativeMobile:
                    return Prefix + "summary.SamplingConservativeMobile";
                default:
                    throw new InvalidOperationException(
                        "AlphaSamplingPolicy has an unhandled value. " +
                        "Every value needs its own summary disclosure.");
            }
        }
    }
}
