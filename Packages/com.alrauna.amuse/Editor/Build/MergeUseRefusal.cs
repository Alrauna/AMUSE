namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The use-scope refusals of the merge pass. A use is one material
    /// slot of one renderer. <see cref="None"/> is not a refusal, and
    /// <see cref="MergeUseRefusalRecord"/> rejects it. Spec section 6.11.
    /// </summary>
    internal enum MergeUseRefusal
    {
        None,

        /// <summary>The merge pass could not enumerate the committed animation graph.</summary>
        AnimationGraphUnavailable,

        /// <summary>The renderer is neither a mesh renderer nor a skinned mesh renderer.</summary>
        UnsupportedRenderer,

        /// <summary>The renderer has no mesh.</summary>
        MissingMesh,

        /// <summary>The slot has no material.</summary>
        MissingMaterial,

        /// <summary>The submesh of the slot does not draw triangles.</summary>
        NonTriangleTopology,

        /// <summary>The slot draws a submesh that another slot draws too.</summary>
        SlotSharesSubmesh,

        /// <summary>An animation changes the mesh or the slot count of the renderer.</summary>
        AnimatedRendererShape,

        /// <summary>The shader of the slot matches no admitted row.</summary>
        UnattestedShader,

        /// <summary>The row of the slot has no merge model.</summary>
        NoMergeModel,

        /// <summary>A material property block sets a property that differs between the uses.</summary>
        PropertyBlockOnDifferingProperty,

        /// <summary>An animation binds a renderer property that AMUSE does not recognize.</summary>
        UnrecognizedRendererBinding,

        /// <summary>A particle system draws with the slot.</summary>
        ParticleSystemUsesSlot,

        /// <summary>The render state differs from the other uses of the group.</summary>
        RenderStateDiffers,

        /// <summary>The shader keywords differ from the other uses of the group.</summary>
        KeywordsDiffer,

        /// <summary>The enabled shader passes differ from the other uses of the group.</summary>
        PassStateDiffers,

        /// <summary>A value the shader fallback reads differs from the other uses of the group.</summary>
        FallbackValueDiffers,

        /// <summary>Merging would change the draw order of the renderer.</summary>
        DrawOrderNotContiguous,

        /// <summary>The use blends with a use on another renderer, so a shared draw would change the result.</summary>
        BlendedAcrossRenderers,

        /// <summary>The mesh already holds data in the material ID channel.</summary>
        IdChannelInUse,

        /// <summary>The material reads the material ID channel.</summary>
        IdChannelReadByMaterial,

        /// <summary>The renderers that share the mesh assign it differently.</summary>
        SharedMeshAssignmentDiffers,

        /// <summary>A texture of the slot cannot reach every ID of the group.</summary>
        TextureNotMergeable,

        /// <summary>An animation drives a property that the merge model does not admit.</summary>
        AnimatedPropertyNotAdmitted,

        /// <summary>A clip swaps only some slots of a swap group.</summary>
        SwapGroupNotClosed,

        /// <summary>The group exceeds the ID count or the table size limit.</summary>
        TableLimit,

        /// <summary>The bytes the group adds exceed the Extra Memory budget.</summary>
        ExtraMemoryBudget,

        /// <summary>AMUSE could not read a source texture of the group.</summary>
        SourceAcquisitionFailed,

        /// <summary>d4rk writes the material ID channel, so stage 2 cannot merge the use.</summary>
        IdChannelDisabledByD4rk,

        /// <summary>d4rk rewrites every shader, the generated merge shaders too, so stage 2 cannot merge the use.</summary>
        ShaderRewrittenByD4rk,

        /// <summary>A material ID in UV0.zw could stop d4rk from merging a renderer it would merge.</summary>
        IdChannelWouldChangeD4rkMerge,

        /// <summary>Another renderer of the avatar has the same path, so an animation curve on that path can reach either renderer.</summary>
        RendererPathShared,
    }
}
