namespace Alrauna.Amuse.Editor.Semantics
{
    /// <summary>
    /// How a merge model treats one property of an admitted row. Spec
    /// sections 6.4 and 6.5.
    /// </summary>
    internal enum MergePropertyClass
    {
        /// <summary>
        /// A ShaderLab state command reads the property. Uses of one
        /// group must hold equal values.
        /// </summary>
        RenderState,

        /// <summary>
        /// A number or a vector the shader code reads. A value that
        /// differs across the IDs of a group moves into a per-ID table.
        /// </summary>
        Table,

        /// <summary>A texture binding. Spec section 6.6 decides it.</summary>
        Texture,

        /// <summary>The row does not declare the property, so no pass reads it.</summary>
        Ignored,
    }
}
