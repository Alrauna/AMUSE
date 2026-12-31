using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Stopwatch = System.Diagnostics.Stopwatch;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Build
{
    // Each MoveNext performs one synchronous block. Cancellation never abandons a readback.
    internal sealed class CompilerBenchmark : IDisposable
    {
        internal readonly CompilerBuildCopy[] Builds = { new(), new() };
        internal readonly CompilerArm Option;
        internal readonly int Rounds, Renders;
        internal bool Slower { get; private set; }
        internal bool Partial { get; private set; }
        internal string Summary => report.ToString();
        private readonly StringBuilder report = new();
        private readonly int social, close;
        private readonly Camera[] cameras = new Camera[2];
        private readonly Recorder[] recorders = new Recorder[2];
        private readonly List<CommandBuffer> buffers = new();
        private IEnumerator<string> sequence;
        private RenderTexture target;
        private bool disposed;
        internal CompilerBenchmark(CompilerArm option, int social = 512, int close = 4096, int rounds = 5, int renders = 20)
        {
            Option = option;
            this.social = social;
            this.close = close;
            Rounds = rounds;
            Renders = renders;
        }

        internal static int Direction(double[] first, double[] reversed, double[] noise)
        {
            double floor = noise.Max(x => Math.Abs(x));
            double a = Median(first), b = Median(reversed);
            return a > floor && b > floor ? 1 : a < -floor && b < -floor ? -1 : 0;
        }
        private static double Median(double[] values)
        {
            var sorted = values.OrderBy(v => v).ToArray();
            return (sorted[(sorted.Length-1)/2] + sorted[sorted.Length/2]) * .5;
        }
        private static string Range(double[] values) => $"{Median(values):F3} [{values.Min():F3}–{values.Max():F3}]";
        internal bool Advance(out string status)
        {
            if (disposed) throw new ObjectDisposedException(nameof(CompilerBenchmark));
            sequence ??= Run().GetEnumerator();
            bool more = sequence.MoveNext();
            status = more ? sequence.Current : "Benchmark complete";
            return more;
        }

        private IEnumerable<string> Run()
        {
            if (!SystemInfo.supportsAsyncGPUReadback || close > SystemInfo.maxTextureSize)
                throw new InvalidOperationException("This graphics device cannot run the requested views.");
            for (int arm = 0; arm < 2; arm++)
            {
                var root = Builds[arm].Root;
                foreach (var behaviour in root.GetComponentsInChildren<Behaviour>(true)) behaviour.enabled = false;
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (renderer is not (MeshRenderer or SkinnedMeshRenderer))
                    { renderer.enabled = false; Partial = true; continue; }
                    foreach (var m in renderer.sharedMaterials)
                        if (m && (m.HasProperty("_MainTex_ScrollRotate") && m.GetVector("_MainTex_ScrollRotate") != Vector4.zero ||
                            m.HasProperty("_MainTexPan") && m.GetVector("_MainTexPan") != Vector4.zero)) Partial = true;
                }
                root.SetActive(true);
                Setup(arm);
            }
            var visible = Builds[0].Root.GetComponentsInChildren<Renderer>().Where(r => r.enabled && !r.forceRenderingOff).ToArray();
            if (visible.Length == 0) throw new InvalidOperationException("No visible mesh to benchmark.");
            var bounds = visible[0].bounds;
            foreach (var draw in visible) bounds.Encapsulate(draw.bounds);
            float radius = bounds.extents.magnitude;
            if (!(radius > 0) || !float.IsFinite(radius)) throw new InvalidOperationException("Invalid benchmark bounds.");
            report.AppendLine($"Local Editor rendering, Unity {Application.unityVersion}. Median [range] ms. Original / layout.");
            if (Partial) report.AppendLine("Partial coverage. Unsynchronized effects excluded from ranking.");
            foreach (int size in new[] {social,close})
            foreach (int angle in new[] {0,53})
            {
                string view = $"{size}px, {angle} degrees";
                target = RenderTexture.GetTemporary(size,size,24,RenderTextureFormat.ARGB32);
                foreach (var camera in cameras)
                {
                    camera.targetTexture = target;
                    camera.orthographicSize = radius * (size == social ? 1.1f : .55f);
                    camera.nearClipPlane = .1f*radius;
                    camera.farClipPlane = 8*radius;
                    camera.transform.rotation = Quaternion.Euler(0,angle,0);
                    camera.transform.position = bounds.center - camera.transform.forward * (4*radius);
                }
                for (int arm = 0; arm < 2; arm++)
                {
                    Block(arm);
                    if (!HasVisiblePixels(target)) throw new InvalidOperationException("No visible output in the benchmark view.");
                    yield return "Warming up " + view;
                }
                var submit = new[] { new double[2*Rounds],new double[2*Rounds] };
                var wall = new[] { new double[2*Rounds],new double[2*Rounds] };
                var gpu = new[] { new double[2*Rounds],new double[2*Rounds] };
                var noise = new double[2*Rounds];
                var gpuNoise = new double[2*Rounds];
                var gpuPairs = new[] { new double[Rounds], new double[Rounds] };
                var paired = new[] { new double[Rounds],new double[Rounds] };
                for (int reverse = 0; reverse < 2; reverse++)
                for (int n = 0; n < Rounds; n++)
                {
                    int row = reverse * Rounds + n;
                    string status = $"Benchmark {view}. Pair {row + 1} of {2*Rounds}";
                    var control = Block(0);
                    yield return status;
                    var repeat = Block(0);
                    noise[row] = repeat.wall - control.wall;
                    gpuNoise[row] = repeat.gpu > 0 && control.gpu > 0 ? repeat.gpu - control.gpu : double.NaN;
                    yield return status;
                    for (int offset = 0; offset < 2; offset++)
                    {
                        int arm = (n + offset + reverse) % 2;
                        var sample = Block(arm);
                        submit[arm][row] = sample.submit;
                        wall[arm][row] = sample.wall;
                        gpu[arm][row] = sample.gpu;
                        yield return status;
                    }
                    paired[reverse][n] = wall[1][row] - wall[0][row];
                    gpuPairs[reverse][n] = gpu[1][row] - gpu[0][row];
                }
                int direction = Partial ? 0 : Direction(paired[0],paired[1],noise);
                bool gpuKnown = !gpuNoise.Any(double.IsNaN) && gpu.All(a => a.All(v => v > 0));
                bool gpuSlower = !Partial && gpuKnown && Direction(gpuPairs[0],gpuPairs[1],gpuNoise) > 0;
                Slower |= direction > 0 || gpuSlower;
                if (gpuSlower) report.AppendLine("Repeated GPU slowdown.");
                report.Append(view).Append(": ").AppendLine(direction > 0 ? "Slower" : direction < 0 ? "Faster" : "Inconclusive");
                report.AppendLine($"CPU submission {Range(submit[0])} / {Range(submit[1])}");
                report.AppendLine($"Synchronized wall {Range(wall[0])} / {Range(wall[1])}");
                report.AppendLine(!gpuKnown ? "GPU time unavailable" : $"GPU {Range(gpu[0])} / {Range(gpu[1])}");
                ReleaseTarget();
            }
        }

        internal static bool HasVisiblePixels(RenderTexture texture)
        {
            var sample = RenderTexture.GetTemporary(64,64,0,RenderTextureFormat.ARGB32);
            var saved = RenderTexture.active;
            try
            {
                Graphics.Blit(texture,sample);
                var read = AsyncGPUReadback.Request(sample,0,TextureFormat.RGBA32);
                read.WaitForCompletion();
                if (read.hasError) return false;
                foreach (var pixel in read.GetData<Color32>()) if (pixel.a != 0 || pixel.r != 0 || pixel.g != 0 || pixel.b != 0) return true;
                return false;
            }
            finally { RenderTexture.active = saved; RenderTexture.ReleaseTemporary(sample); }
        }

        private void Setup(int arm)
        {
            var scene = Builds[arm].Scene;
            var camera = cameras[arm] = Add<Camera>();
            camera.enabled = false;
            camera.scene = scene;
            camera.orthographic = true;
            camera.backgroundColor = Color.clear;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.renderingPath = RenderingPath.Forward;
            camera.allowHDR = camera.allowMSAA = false;
            var light = Add<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(25,-35,0);
            if (SystemInfo.supportsGpuRecorder)
            {
                var sampler = CustomSampler.Create("AMUSE paired rendering " + arm,true);
                recorders[arm] = sampler.GetRecorder();
                var begin = new CommandBuffer();
                var end = new CommandBuffer();
                buffers.Add(begin); buffers.Add(end);
                begin.BeginSample(sampler); end.EndSample(sampler);
                camera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque,begin);
                camera.AddCommandBuffer(CameraEvent.AfterForwardAlpha,end);
            }
            T Add<T>() where T : Component
            {
                var go = new GameObject("AMUSE benchmark");
                SceneManager.MoveGameObjectToScene(go,scene);
                return go.AddComponent<T>();
            }
        }

        private (double submit, double wall, double gpu) Block(int arm)
        {
            var recorder = recorders[arm];
            bool wasEnabled = recorder?.enabled == true;
            var saved = RenderTexture.active;
            try
            {
                if (recorder != null) recorder.enabled = true;
                var timer = Stopwatch.StartNew();
                for (int n = 0; n < Renders; n++) cameras[arm].Render();
                double submission = timer.Elapsed.TotalMilliseconds;
                var read = AsyncGPUReadback.Request(target,0,0,1,0,1,0,1,TextureFormat.RGBA32);
                read.WaitForCompletion();
                timer.Stop();
                if (read.hasError) throw new InvalidOperationException("Benchmark readback failed.");
                double gpu = recorder?.gpuSampleBlockCount == Renders ? recorder.gpuElapsedNanoseconds / 1e6 / Renders : 0;
                return (submission / Renders,timer.Elapsed.TotalMilliseconds / Renders,gpu);
            }
            finally
            {
                if (recorder != null) recorder.enabled = wasEnabled;
                RenderTexture.active = saved;
            }
        }
        private void ReleaseTarget()
        {
            foreach (var camera in cameras) if (camera) camera.targetTexture = null;
            if (target) RenderTexture.ReleaseTemporary(target);
            target = null;
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            sequence?.Dispose();
            ReleaseTarget();
            foreach (var camera in cameras) if (camera) camera.RemoveAllCommandBuffers();
            foreach (var buffer in buffers) buffer.Release();
            try { Builds[1].Dispose(); } finally { Builds[0].Dispose(); }
        }
    }
}
