using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf.animator;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public abstract class JoinFixture : SurfaceFixture
    {
        protected Renderer[] parts;
        protected Mesh[] sources;
        protected Transform[] bones;

        private protected RendererJoinFacts[] Evidence(D4rkCapture downstream = null)
        {
            var bindings = VRChatPlatformAnimatorBindings.Instance;
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            var policies = new ArtistPolicyCapture().Capture(root, graph);
            return RendererJoinCapture.Capture(root, graph, bindings,
                MergeAnalysis.CaptureForMerge(root, graph, bindings, policies), policies, downstream ?? D4rkCapture.Absent).ToArray();
        }

        protected void Siblings(bool skin, int count = 2, bool shared = false)
        {
            Pair(false, true);
            Consent("\"_atlasingEnabled\":false,\"_bakeNativeTextures\":false");
            originals[1].SetColor("_Color", originals[0].GetColor("_Color"));
            var child = renderer.gameObject;
            Object.DestroyImmediate(renderer);
            Object.DestroyImmediate(child.GetComponent<MeshFilter>());
            parts = new Renderer[count];
            sources = new Mesh[count];
            bones = new Transform[count];
            for (int i = 0; i < count; ++i)
            {
                var go = i == 0 ? child : new GameObject("Part" + i);
                go.transform.SetParent(root.transform, false);
                var source = sources[i] = scope.Track(Object.Instantiate(mesh));
                source.subMeshCount = 1;
                source.SetTriangles(new[] { 0, 1, 2, 1, 3, 2 }, 0);
                source.vertices = mesh.vertices.Select(v => v + Vector3.right * i).ToArray();
                source.RecalculateBounds();
                if (skin)
                {
                    var bone = bones[i] = new GameObject("Bone" + i).transform;
                    bone.SetParent(root.transform, false);
                    source.bindposes = new[] { Matrix4x4.identity };
                    source.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, 4).ToArray();
                    var skinned = go.AddComponent<SkinnedMeshRenderer>();
                    skinned.sharedMesh = source;
                    skinned.bones = new[] { bone };
                    skinned.rootBone = root.transform;
                    skinned.localBounds = source.bounds;
                    parts[i] = skinned;
                }
                else
                {
                    go.AddComponent<MeshFilter>().sharedMesh = source;
                    parts[i] = go.AddComponent<MeshRenderer>();
                }
                parts[i].lightProbeUsage = LightProbeUsage.Off;
                parts[i].reflectionProbeUsage = ReflectionProbeUsage.Off;
                parts[i].sharedMaterial = shared ? originals[0] : originals[i % 2];
            }
        }
    }
}
