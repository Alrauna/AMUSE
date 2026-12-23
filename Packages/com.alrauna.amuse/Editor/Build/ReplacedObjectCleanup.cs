using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The replacement bookkeeping that the atlas write and the merge
    /// write share. A write registers each replacement with the NDMF
    /// object registry before any destroy, because NDMF resolves an
    /// error reference through the replaced object. Then it destroys
    /// each replaced object that AMUSE owns and nothing else holds.
    /// </summary>
    internal static class ReplacedObjectCleanup
    {
        /// <summary>
        /// Registers one replacement. A registry without resolve
        /// support returns no reference for the new object. That
        /// capability gap keeps the replaced object alive, so a later
        /// error report can still name it. A registry that throws is a
        /// defect and reaches the build uncaught.
        /// </summary>
        internal static void Register(
            IObjectRegistry registry,
            Object oldObject,
            Object newObject,
            HashSet<Object> keepAlive)
        {
            ObjectRegistry.RegisterReplacedObject(oldObject, newObject);
            var resolved = registry != null
                ? registry.GetReference(newObject, false)
                : ObjectRegistry.GetReference(newObject);
            if (resolved == null)
            {
                keepAlive.Add(oldObject);
            }
        }

        /// <summary>
        /// Every object the committed object reference curves name. A
        /// curve keyframe references objects no renderer holds, and a
        /// destroyed keyframe value would serialize as a missing
        /// reference.
        /// </summary>
        internal static HashSet<Object> CurveReferencedObjects(
            CommittedControllerGraphResult graph)
        {
            var referenced = new HashSet<Object>();
            if (graph == null)
            {
                return referenced;
            }

            foreach (var layer in graph.Layers)
            {
                foreach (var clip in layer.Clips)
                {
                    foreach (var binding in AnimationUtility
                        .GetObjectReferenceCurveBindings(clip))
                    {
                        foreach (var frame in AnimationUtility
                            .GetObjectReferenceCurve(clip, binding))
                        {
                            if (frame.value != null)
                            {
                                referenced.Add(frame.value);
                            }
                        }
                    }
                }
            }

            return referenced;
        }

        /// <summary>
        /// Destroys each replaced object the state owns, that no
        /// renderer under the avatar references, that no committed
        /// object reference curve names, and that the registration did
        /// not keep alive. The renderer scan covers the whole avatar,
        /// because a shared clone can outlive the slot that first
        /// referenced it. A source asset is never owned, so it is never
        /// destroyed.
        /// </summary>
        internal static void DestroyUnreferencedOwned(
            AmusePlatformFinishState state,
            GameObject avatarRoot,
            IReadOnlyCollection<Object> replaced,
            HashSet<Object> keepAlive,
            IReadOnlyCollection<Object> curveReferenced)
        {
            if (replaced.Count == 0)
            {
                return;
            }

            var referenced = new HashSet<Object>();
            foreach (var renderer in avatarRoot
                .GetComponentsInChildren<Renderer>(true))
            {
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                if (mesh != null)
                {
                    referenced.Add(mesh);
                }

                foreach (var material in renderer.sharedMaterials)
                {
                    if (material != null)
                    {
                        referenced.Add(material);
                    }
                }
            }

            MeshStorage heldMeshes = null;
            foreach (var candidate in replaced)
            {
                if (candidate == null || keepAlive.Contains(candidate) ||
                    referenced.Contains(candidate) ||
                    curveReferenced.Contains(candidate) ||
                    !state.AmuseOwnedObjects.Contains(candidate))
                {
                    continue;
                }

                if (candidate is Mesh mesh)
                {
                    heldMeshes ??= new MeshStorage(avatarRoot, null);
                    if (heldMeshes.IsHeld(mesh)) continue;
                }
                Object.DestroyImmediate(candidate);
            }
        }
    }
}
