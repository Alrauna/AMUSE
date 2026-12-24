using System;
using System.Collections.Generic;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Layer = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType;

namespace Alrauna.Amuse.Editor.Build
{
    // NDMF's VRChat enumerator initializes the descriptor via its custom editor
    // and enables customized layers. Neither operation belongs in a scene preview.
    internal sealed class PreviewAnimatorBindings : IPlatformAnimatorBindings
    {
        internal static readonly PreviewAnimatorBindings Instance = new();

        public bool IsSpecialMotion(Motion motion) => VRChatPlatformAnimatorBindings.Instance.IsSpecialMotion(motion);

        public IEnumerable<(object, RuntimeAnimatorController, bool)> GetInnateControllers(GameObject root)
        {
            foreach (var entry in GenericPlatformAnimatorBindings.Instance.GetInnateControllers(root)) yield return entry;
            if (!root.TryGetComponent<VRCAvatarDescriptor>(out var descriptor)) yield break;
            var animator = root.GetComponent<Animator>();
            foreach (var entry in Observe(descriptor.baseAnimationLayers, BaseLayers)) yield return entry;
            foreach (var entry in Observe(descriptor.specialAnimationLayers, SpecialLayers)) yield return entry;

            IEnumerable<(object, RuntimeAnimatorController, bool)> Observe(
                VRCAvatarDescriptor.CustomAnimLayer[] layers, Layer[] defaults)
            {
                if (layers == null || layers.Length == 0)
                {
                    foreach (var type in defaults)
                    {
                        if ((type == Layer.Additive || type == Layer.Gesture) && animator != null && !animator.isHuman)
                            continue;
                        var fallback = DefaultController(type);
                        if (fallback != null) yield return (type, fallback, true);
                    }
                    yield break;
                }
                foreach (var layer in layers)
                {
                    var controller = layer.isDefault ? null : layer.animatorController;
                    if (controller == null) controller = DefaultController(layer.type);
                    if (controller != null) yield return (layer.type, controller, layer.isDefault);
                }
            }
        }

        private static readonly Layer[] BaseLayers = { Layer.Base, Layer.Additive, Layer.Gesture, Layer.Action, Layer.FX };
        private static readonly Layer[] SpecialLayers = { Layer.Sitting, Layer.TPose, Layer.IKPose };

        // Same SDK controllers used by NDMF for default and missing layer assignments.
        private static RuntimeAnimatorController DefaultController(Layer type)
        {
            var name = type switch
            {
                Layer.Action => "ActionLayer",
                Layer.Additive => "IdleLayer",
                Layer.Base => "LocomotionLayer",
                Layer.Gesture => "HandsLayer",
                Layer.Sitting => "SittingLayer",
                Layer.FX => "FaceLayer",
                Layer.TPose => "UtilityTPose",
                Layer.IKPose => "UtilityIKPose",
                _ => null
            };
            return name == null ? null : AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                "Packages/com.vrchat.avatars/Samples/AV3 Demo Assets/Animation/Controllers/vrc_AvatarV3" + name + ".controller");
        }

        public void CommitControllers(GameObject root, IDictionary<object, RuntimeAnimatorController> controllers) =>
            throw new InvalidOperationException("A preview must not write animator controllers.");
    }
}
