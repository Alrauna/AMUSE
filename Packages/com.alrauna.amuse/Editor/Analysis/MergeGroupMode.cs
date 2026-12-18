namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// How a merge group saves its draw calls. Spec section 6.2.
    /// </summary>
    internal enum MergeGroupMode
    {
        /// <summary>AMUSE merges the uses of one renderer into one submesh on a cloned mesh.</summary>
        WithinRenderer,

        /// <summary>The uses of several renderers share one generated material, and d4rk merges the meshes.</summary>
        SharedForD4rk,
    }
}
