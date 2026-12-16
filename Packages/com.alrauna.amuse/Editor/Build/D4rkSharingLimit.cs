namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Why the shared-material mode for d4rk is off for this avatar.
    /// Each member disables only the shared-material mode. The
    /// within-renderer mode still runs. <see cref="UsesIdChannel"/>
    /// also disables stage 2. <see cref="None"/> means no limit
    /// applies. Spec section 6.2.
    /// </summary>
    internal enum D4rkSharingLimit
    {
        None,

        /// <summary>The avatar holds more than one d4rk component.</summary>
        MultipleComponents,

        /// <summary>The installed d4rk version is not the pinned version.</summary>
        VersionNotPinned,

        /// <summary>AMUSE could not read a d4rk setting that the prediction needs.</summary>
        SettingsUnknown,

        /// <summary>d4rk writes the channel that holds the material ID.</summary>
        UsesIdChannel,
    }
}
