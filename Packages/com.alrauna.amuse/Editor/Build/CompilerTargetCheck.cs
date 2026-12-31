using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Runtime;
using UnityEditor;
using UnityEngine;
using VRC.SDK3A.Editor;
using VRC.SDKBase.Editor;
using VRC.SDKBase.Editor.BuildPipeline;

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed class CompilerTargetBegin : IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder => int.MinValue;
        public bool OnPreprocessAvatar(GameObject root) => CompilerTargetCheck.Begin(root);
    }

    [InitializeOnLoad]
    internal sealed class CompilerTargetCheck : IVRCSDKPreprocessAvatarCallback
    {
        [Serializable] internal sealed class DiscoveryStats
        {
            public int Captures, Levels, Projections, Layouts;
            public long SearchMs, PrepareMs, ValidationMs;
        }
        internal sealed class Replay
        {
            internal string Id;
            internal string[] Operations;
            internal int[] Levels;
        }
        // Reordering triangles or joining renderers is allowed. Changing the texture-set selector
        // or the input coordinates of any triangle is not. Only retain hashes across callbacks.
        internal sealed class PartMapping
        {
            private readonly Hash128 material;
            private readonly List<Hash128> triangles = new();
            internal PartMapping(Material output) => material = CompilerInventory.DrawKey(output);
            internal void Record(Mesh mesh,int slot)
            {
                if (!Append(mesh,slot,triangles)) throw new InvalidOperationException("Invalid prepared texture selector.");
            }
            internal bool Matches(GameObject root)
            {
                var actual = new List<Hash128>(triangles.Count);
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    var slots = renderer.sharedMaterials;
                    for (int i = 0; i < slots.Length; ++i)
                    {
                        var m = slots[i];
                        if (!m || !m.shader || CompilerInventory.DrawKey(m) != material) continue;
                        if (!Append(Host.UnityRendererGeometryExtractor.SharedMeshOf(renderer),i,actual)) return false;
                    }
                }
                if (triangles.Count == 0 || actual.Count != triangles.Count) return false;
                triangles.Sort(); actual.Sort();
                return triangles.SequenceEqual(actual);
            }
            private static bool Append(Mesh mesh,int slot,List<Hash128> result)
            {
                if (!mesh || !mesh.isReadable || slot >= mesh.subMeshCount || mesh.GetTopology(slot) != MeshTopology.Triangles ||
                    mesh.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.TexCoord0) < 3) return false;
                var uv = new List<Vector3>(mesh.vertexCount);
                mesh.GetUVs(0,uv);
                var indices = mesh.GetIndices(slot);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    var a = uv[indices[i]]; var b = uv[indices[i+1]]; var c = uv[indices[i+2]];
                    if (a.z != 1 && a.z != 2 || a.z != b.z || a.z != c.z) return false;
                    var hash = new Hash128();
                    hash.Append(ref a); hash.Append(ref b); hash.Append(ref c);
                    result.Add(hash);
                }
                return true;
            }
        }

        internal sealed class Receipt
        {
            internal int Goal, Late = -1;
            internal bool HasLocalCounts;
            internal int LocalSlotsBefore, LocalSlotsAfter;
            internal bool Reached, Bypass, Measuring, Skipped, Truncated;
            internal string RequestedId, Label, AvatarKey;
            internal CompilerPermissions Grants;
            internal CompilerDetail[] Changes;
            internal readonly DiscoveryStats Discovery = new();
            internal Replay[] Plans;
            internal string[] Remaining;
            internal long[] Estimate;
            internal PartMapping Parts;
            internal Hash128[] Emitted = Array.Empty<Hash128>();
            internal string Layout, Reason, Fingerprint;
            internal int Changed;
            internal GameObject Source;
            internal Approval Permission;
            internal CompilerComparisonResult Review;
        }

        internal sealed class Approval
        {
            private GameObject source;
            private readonly string fingerprint, layout;
            private readonly int goal, slots;
            internal Approval(GameObject avatar, CompilerComparisonResult result)
            {
                source = avatar;
                fingerprint = result.Fingerprint;
                layout = result.Selected.Layout;
                goal = result.Goal;
                slots = result.Selected.Stats.Slots;
            }
            internal bool Take(GameObject avatar, string signature, int limit, string plan, int measured)
            {
                bool ok = source && ReferenceEquals(source, avatar) && fingerprint == signature && goal == limit &&
                    layout == plan && slots == measured && measured > goal;
                source = null;
                return ok;
            }
        }

        private static readonly ConditionalWeakTable<GameObject, Receipt> Receipts = new();
        private static IVRCSdkAvatarBuilderApi builder;
        private static GameObject origin;
        private static Approval pending;
        internal static bool Building => builder?.BuildState == SdkBuildState.Building;
        internal static Receipt For(GameObject root) => Receipts.TryGetValue(root, out var receipt) ? receipt : null;
        internal static void Clear(GameObject root) => Receipts.Remove(root);
        internal static void Revoke() => pending = null;
        internal static void UseOnce(AmuseAvatarCompiler compiler, CompilerComparisonResult result)
        {
            if (!result.Missed || !ReferenceEquals(result, CompilerComparison.Current(compiler)))
                throw new InvalidOperationException("Compare the current avatar before accepting a miss.");
            pending = new Approval(compiler.gameObject, result);
        }

        static CompilerTargetCheck()
        {
            VRCSdkControlPanel.OnSdkPanelEnable += Attach;
            VRCSdkControlPanel.OnSdkPanelDisable += Detach;
            EditorApplication.delayCall += () => Attach(null, null);
            AssemblyReloadEvents.beforeAssemblyReload += () => Detach(null, null);
            EditorApplication.playModeStateChanged += _ => Revoke();
        }
        private static void Attach(object sender, EventArgs args)
        {
            if (!VRCSdkControlPanel.window || !VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out var next) ||
                ReferenceEquals(builder, next)) return;
            Detach(null, null);
            builder = next;
            builder.OnSdkBuildStart += Start;
            builder.OnSdkBuildFinish += End;
            builder.OnSdkBuildError += End;
        }
        private static void Detach(object sender, EventArgs args)
        {
            if (builder == null) return;
            builder.OnSdkBuildStart -= Start;
            builder.OnSdkBuildFinish -= End;
            builder.OnSdkBuildError -= End;
            builder = null;
            End(null, null);
        }
        private static void Start(object sender, object target)
        {
            if (origin) Revoke();
            origin = target as GameObject;
            if (!origin) Revoke();
        }
        private static void End(object sender, string message) { origin = null; Revoke(); }

        internal static bool Begin(GameObject root)
        {
            Clear(root);
            var measurement = CompilerComparison.Measuring(root);
            var source = origin;
            var permission = pending;
            pending = null;
            origin = null;
            if (!root.TryGetComponent<AmuseAvatarCompiler>(out var compiler) || !compiler.enabled ||
                EditorApplication.isPlayingOrWillChangePlaymode) return true;
            if (root.GetComponent<AmuseAvatarOptimizer>())
                return Fail("Use either AMUSE Avatar Optimizer or AMUSE Avatar Compiler on this root, not both.");
            if (root.GetComponentsInChildren<AmuseAvatarCompiler>(true).Any(c => c != compiler && c.enabled))
                return Fail("Use one AMUSE Avatar Compiler on the avatar root.");
            if (!SurfaceLayoutBuild.PolicyOf(compiler).Valid) return Fail(CompilerPolicy.Invalid);
            if (compiler._useSlotTarget && compiler._maximumSlots < 1) return Fail("Enter a slot limit of at least 1.");
            var receipt = new Receipt { Goal = compiler._useSlotTarget ? compiler._maximumSlots : 0,
                Measuring = measurement, RequestedId = measurement ? CompilerComparison.RequestedId : null, Source = source };
            receipt.AvatarKey = measurement ? CompilerComparison.ActiveKey : source ? PlayModeBuildStore.ComputeAvatarKey(source.transform) : null;
            receipt.Grants = new CompilerPermissions(receipt.AvatarKey);
            if (!measurement && source && source.TryGetComponent<AmuseAvatarCompiler>(out var authored))
            {
                var review = CompilerComparison.Current(authored);
                // An SDK start event supplies a source, not proof that this copy still represents it.
                string signature = review != null || receipt.Grants.Entries.Any() ? CompilerInputs.Signature(root) : null;
                if (receipt.Grants.Entries.Any() && signature != (review?.Fingerprint ?? CompilerInputs.Signature(source)))
                {
                    receipt.Grants = new CompilerPermissions(null);
                    receipt.AvatarKey = null;
                }
                if (review != null && signature == review.Fingerprint)
                {
                    receipt.Fingerprint = review.Fingerprint;
                    receipt.Review = review;
                    receipt.Bypass = review.SelectedIndex < 0;
                    if (!receipt.Bypass) receipt.RequestedId = review.Selected.Layout;
                    receipt.Permission = permission;
                }
            }
            Receipts.Add(root, receipt);
            EditorApplication.delayCall += () => { if (ReferenceEquals(For(root), receipt)) Clear(root); };
            return true;
        }

        internal static string Signature(SurfaceLayout plan)
        {
            if (plan.Removed == 0) return "unchanged";
            var text = new StringBuilder();
            foreach (var g in plan.Groups)
            {
                text.Append(g.Renderer).Append(':').Append(g.Retained).Append('[');
                for (int i = 0; i < g.Slots.Count; ++i)
                {
                    text.Append(g.Slots[i]).Append('/');
                    if (g.Mappings[i] is { } uv)
                        foreach (float v in new[] { uv.Scale.x, uv.Scale.y, uv.Offset.x, uv.Offset.y })
                            text.Append(BitConverter.SingleToInt32Bits(v)).Append(',');
                }
                text.Append(']');
            }
            return Hash128.Compute(text.ToString()).ToString();
        }

        internal static bool Accepts(int goal, int count, bool reached, bool approved) =>
            goal == 0 || reached && count >= 0 && (count <= goal || approved);

        public int callbackOrder => int.MaxValue;
        public bool OnPreprocessAvatar(GameObject root)
        {
            var receipt = For(root);
            if (receipt == null) return true;
            Clear(root);
            if (receipt.Parts != null && !receipt.Parts.Matches(root))
            {
                const string changed = "The texture selector or shader changed after AMUSE.";
                if (!receipt.Measuring) return Fail(changed);
                receipt.Skipped = true;
                receipt.Reason = changed;
            }
            if (!receipt.Measuring && receipt.Goal == 0) return true;
            if (!receipt.Reached) return receipt.Measuring || Fail("AMUSE Avatar Compiler did not run. Check the PC build and animation bindings.");
            receipt.Late = CompilerSdkStats.ReadSdk(root, out _, out _);
            if (receipt.Measuring) { CompilerComparison.Record(root, receipt); return true; }
            int slots = receipt.Late;
            if (slots < 0) return Fail("SDK material slot count unavailable. AMUSE cannot verify the target.");
            bool approved = receipt.Permission?.Take(receipt.Source, receipt.Fingerprint, receipt.Goal,
                receipt.Layout, slots) == true;
            if (!approved && !receipt.Source && slots > receipt.Goal && !Application.isBatchMode)
                approved = EditorUtility.DisplayDialog("Slot target missed", root.name + ": " + slots +
                    " SDK material slots. The limit is " + receipt.Goal + ". Continue this build only?", "Use once", "Stop");
            if (!Accepts(receipt.Goal, slots, receipt.Reached, approved))
                return Fail("Slot target missed. Open Find layouts on the AMUSE Avatar Compiler. " + receipt.Reason);
            if (approved) Debug.LogWarning("Slot target missed. Accepted once for this build.", root);
            return true;
        }
        private static bool Fail(string reason) { Debug.LogError(reason); return false; }
    }
}
