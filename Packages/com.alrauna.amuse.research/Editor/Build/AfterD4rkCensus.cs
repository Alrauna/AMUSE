using UnityEngine;
using VRC.SDKBase.Editor.BuildPipeline;

namespace Alrauna.Amuse.Research.Build
{
    // The pinned d4rk callback runs at -15 with Modular Avatar installed.
    internal sealed class AfterD4rkCensus : IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder => -14;

        public bool OnPreprocessAvatar(GameObject root)
        {
            BuildCensus.AfterD4rk(root);
            return true;
        }
    }
}
