using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Semantics;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// The animation facts of one renderer path, read from one
    /// observation pass over every clip of the committed graph.
    /// </summary>
    internal sealed class RendererAnimationFacts
    {
        private const string MaterialPrefix = "material.";
        private const string MeshPropertyName = "m_Mesh";
        private const string SlotCountPropertyName =
            "m_Materials.Array.size";

        internal bool ShapeAnimated => ShapeProperty != null;

        /// <summary>
        /// The first renderer shape property an animation drives,
        /// or null when no animation drives one.
        /// </summary>
        internal string ShapeProperty { get; private set; }
        internal bool VisibilityAnimated { get; private set; }
        internal HashSet<string> TextureWriters { get; private set; }

        internal void MarkShapeAnimated(string property)
        {
            if (ShapeProperty == null)
            {
                ShapeProperty = property;
            }
        }

        internal HashSet<int> SwappedSlots { get; } =
            new HashSet<int>();

        /// <summary>
        /// The stripped property names of animated material float
        /// bindings, distinct, in observation order.
        /// </summary>
        internal List<string> AnimatedFloatProperties { get; } =
            new List<string>();

        /// <summary>
        /// Stripped names, including declared texture writers when the
        /// native pass asks to prove individual property dependencies.
        /// </summary>
        internal List<string> AnimatedMaterialPropertyNames =>
            AnimatedFloatProperties;

        internal void AddAnimatedProperty(string stripped)
        {
            if (!AnimatedFloatProperties.Contains(stripped))
            {
                AnimatedFloatProperties.Add(stripped);
            }
        }

        internal static bool HasNestedController(Transform current, Transform avatarRoot)
        {
            for (; current != avatarRoot; current = current.parent)
                if (current.TryGetComponent<Animator>(out var animator) && animator.runtimeAnimatorController != null)
                    return true;
            return false;
        }

        internal static List<LiveClipObservation> ObserveGraph(
            CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings)
        {
            var observations = new List<LiveClipObservation>();
            foreach (var layer in graph.AvatarLayers)
            {
                var isFromAdditiveLayer = layer.BlendingMode ==
                    AnimatorLayerBlendingMode.Additive;
                foreach (var clip in layer.Clips)
                {
                    observations.Add(LiveAnimationObservation.ObserveClip(
                        clip,
                        bindings.IsSpecialMotion(clip),
                        isFromAdditiveLayer));
                }
            }

            return observations;
        }

        internal static RendererAnimationFacts Of(
            GameObject avatarRoot,
            Renderer renderer,
            List<LiveClipObservation> observations, bool atlas = false)
        {
            var facts = new RendererAnimationFacts();
            if (observations == null)
            {
                return facts;
            }

            var path = AnimationUtility.CalculateTransformPath(
                renderer.transform, avatarRoot.transform);
            foreach (var observation in observations)
            {
                foreach (var floated in observation.Floats)
                {
                    if (atlas && floated.PropertyName == "m_IsActive" &&
                        (string.IsNullOrEmpty(floated.Path) || path == floated.Path ||
                         path.StartsWith(floated.Path + "/", StringComparison.Ordinal)))
                        facts.VisibilityAnimated = true;
                    if (!string.Equals(
                            floated.Path, path, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    if (atlas && floated.PropertyName == "m_Enabled") facts.VisibilityAnimated = true;

                    if (string.Equals(
                            floated.PropertyName,
                            MeshPropertyName,
                            StringComparison.Ordinal) ||
                        string.Equals(
                            floated.PropertyName,
                            SlotCountPropertyName,
                            StringComparison.Ordinal))
                    {
                        facts.MarkShapeAnimated(floated.PropertyName);
                        continue;
                    }

                    if (TryStripMaterialProperty(
                            floated.PropertyName, out var stripped))
                    {
                        facts.AddAnimatedProperty(stripped);
                    }
                }

                foreach (var referenced in observation.Objects)
                {
                    if (!string.Equals(
                            referenced.Path, path, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (string.Equals(
                            referenced.PropertyName,
                            MeshPropertyName,
                            StringComparison.Ordinal))
                    {
                        facts.MarkShapeAnimated(referenced.PropertyName);
                        continue;
                    }

                    if (atlas && TryStripMaterialProperty(referenced.PropertyName, out var property))
                    {
                        (facts.TextureWriters ??= new HashSet<string>(StringComparer.Ordinal)).Add(property);
                        facts.AddAnimatedProperty(property);
                    }

                    if (LiveAnimationObservation
                        .TryParseMaterialSlotBinding(
                            referenced.PropertyName, out var swapped))
                    {
                        facts.SwappedSlots.Add(swapped);
                    }
                }
            }

            return facts;
        }

        /// <summary>
        /// Strips the <c>material.</c> prefix and one component suffix
        /// such as <c>.x</c> or <c>.r</c> from an animated property
        /// name. Anything else stays whole.
        /// </summary>
        internal static bool TryStripMaterialProperty(
            string propertyName,
            out string stripped)
        {
            stripped = null;
            if (propertyName == null ||
                !propertyName.StartsWith(
                    MaterialPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            stripped = propertyName.Substring(MaterialPrefix.Length);
            var lastDot = stripped.LastIndexOf('.');
            if (lastDot > 0 && lastDot == stripped.Length - 2)
            {
                var component = stripped[lastDot + 1];
                if (component == 'x' || component == 'y' ||
                    component == 'z' || component == 'w' ||
                    component == 'r' || component == 'g' ||
                    component == 'b' || component == 'a')
                {
                    stripped = stripped.Substring(0, lastDot);
                }
            }

            return true;
        }
    }
}
