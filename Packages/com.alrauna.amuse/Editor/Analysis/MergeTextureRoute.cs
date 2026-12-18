namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// How one texture property of a merge group reaches every ID.
    /// </summary>
    internal enum MergeTextureRoute
    {
        /// <summary>Every ID samples the same texture.</summary>
        Shared,

        /// <summary>Each ID samples its own region of an atlas page.</summary>
        AtlasPage,

        /// <summary>Each ID samples its own layer of a texture array.</summary>
        ArrayLayer,
    }
}
