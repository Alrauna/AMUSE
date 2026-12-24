namespace Alrauna.Amuse.Editor.Core.Merge
{
    /// <summary>
    /// The use-scope refusals of the merge pass. A use is one material
    /// slot of one renderer. <see cref="None"/> is not a refusal, and
    /// <c>MergeUseRefusalRecord</c> rejects it. Spec section 6.11.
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

        MaterialValuesDiffer,

        IndexRangeUnsupported,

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

        /// <summary>Merging would change the draw order of the renderer.</summary>
        DrawOrderNotContiguous,

        /// <summary>The use blends with a use on another renderer, so a shared draw would change the result.</summary>
        BlendedAcrossRenderers,

        /// <summary>The renderers that share the mesh assign it differently.</summary>
        SharedMeshAssignmentDiffers,

        /// <summary>A clip swaps only some slots of a swap group.</summary>
        SwapGroupNotClosed,

        /// <summary>The bytes the group adds exceed the Extra Memory budget.</summary>
        ExtraMemoryBudget,

        /// <summary>Another renderer of the avatar has the same path, so an animation curve on that path can reach either renderer.</summary>
        RendererPathShared,

        ArtistPolicy,
        Selection,
    }
}
