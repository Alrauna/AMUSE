using UnityEngine;
using VRC.SDKBase.Editor.BuildPipeline;

namespace Alrauna.Amuse.Research.Build
{
    // The pinned d4rk callback runs at -15 with Modular Avatar installed.
    internal sealed class BeforeD4rkCensus : IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder => -16;

        public bool OnPreprocessAvatar(GameObject root)
        {
            BuildCensus.BeforeD4rk(root);
            return true;
        }
    }
}
