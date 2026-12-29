using System.Collections.Generic;
using System.Linq;
using System.Text;
using EndlessCarDriving.Vehicle;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Finds which triangles of the player car can be seen from the driver's seat. It draws the car with a unique colour per
    /// triangle from a grid of head positions, in all directions, and keeps what shows up plus its neighbours.
    /// Glass and moving parts never count as something that hides what is behind them. Run again after changing the car.
    /// </summary>
    public static class CockpitVisibilityBaker
    {
        private const string MeshPath = "Assets/EndlessCarDriving/Meshes/Car/CockpitVisibility.asset";
        private const string ShadowBackPath = "Assets/EndlessCarDriving/Materials/Mat_CockpitShadow_CullBack.mat";
        private const string ShadowOffPath = "Assets/EndlessCarDriving/Materials/Mat_CockpitShadow_CullOff.mat";
        internal const int Size = 1024;
        private const int LightViews = 260;

        // Head volume around the seated eye position, in car space
        private static readonly Vector3 HeadCenter = new Vector3(-0.46f, 1.26f, -0.18f);
        private static readonly Vector3 HeadExtents = new Vector3(0.24f, 0.18f, 0.28f);
        private const float BakeMargin = 0.05f; // covers the distance of each eye from the centre of the head
        private const float GridStep = 0.095f;

        private static readonly string[] MovingTokens =
        {
            "STEER_", "Shifter", "Gear", "WHEEL_", "CarWheels", "Mirror", "Needle", "Cluster", "Paddle", "Park", "Trigger",
            "Fade", "Crash", "Wiper", "Canvas", "UI", "Object_295", "Object_244", "Object_338"
        };

        internal sealed class Part
        {
            public MeshRenderer renderer;
            public Mesh mesh;
            public string path;
            public int idBase, triangles;
            public bool isStatic, casts, doubleSided;
            public BitArrayLite seen, lit;
        }

        internal sealed class BitArrayLite
        {
            private readonly bool[] bits;
            public BitArrayLite(int n) { bits = new bool[n]; }
            public bool this[int i] { get => bits[i]; set => bits[i] = value; }
            public int Count => bits.Count(b => b);
            public int Length => bits.Length;
        }

        [MenuItem("Tools/Endless Car Driving/Bake Cockpit Visibility")]
        public static void Bake()
        {
            if (running != null || Application.isPlaying) return;
            Status = "running";
            running = Steps();
            EditorApplication.update += Tick;
        }

        [MenuItem("Tools/Endless Car Driving/Simplify Cockpit Shadow Only")]
        public static void SimplifyExistingShadowMenu() => Debug.Log(SimplifyExistingShadow());

        public static string SimplifyExistingShadow()
        {
            var car = Object.FindAnyObjectByType<VRCarController>(FindObjectsInactive.Include);
            if (car == null) return "No VRCarController";
            var set = car.GetComponent<CockpitVisibilitySet>();
            if (set == null) return "No CockpitVisibilitySet";
            var so = new SerializedObject(set);
            Transform bakeRoot = so.FindProperty("bakeRoot")?.objectReferenceValue as Transform ?? car.transform;
            var sp = so.FindProperty("shadowMesh");
            Mesh src = sp != null ? sp.objectReferenceValue as Mesh : null;
            if (src == null) return "No shadowMesh on CockpitVisibilitySet";
            long before = Enumerable.Range(0, src.subMeshCount).Sum(s => (long)src.GetIndexCount(s) / 3);
            float scale = Mathf.Max(0.001f, bakeRoot != null ? Mathf.Max(bakeRoot.lossyScale.x, Mathf.Max(bakeRoot.lossyScale.y, bakeRoot.lossyScale.z)) : 1f);
            float localCell = 0.09f / scale;
            Mesh decimated = DecimateShadowMesh(src, localCell);
            decimated.name = src.name;
            EditorUtility.CopySerialized(decimated, src);
            Object.DestroyImmediate(decimated);
            EditorUtility.SetDirty(src);
            AssetDatabase.SaveAssets();
            long after = Enumerable.Range(0, src.subMeshCount).Sum(s => (long)src.GetIndexCount(s) / 3);
            return $"Cockpit_Shadow decimated (scale={scale:0.##}, cell={localCell:0.#####}): {before} -> {after} tris";
        }

        /// <summary>"running", or the report of the last bake.</summary>
        public static string Status { get; private set; } = "idle";

        private static IEnumerator<float> running;

        // One slice per Editor tick: thousands of draws and readbacks inside a single frame make the GPU driver reset
        private static void Tick()
        {
            try
            {
                if (running.MoveNext())
                {
                    EditorUtility.DisplayProgressBar("Cockpit visibility", "Finding the triangles seen from the seat", running.Current);
                    EditorApplication.QueuePlayerLoopUpdate();
                    return;
                }
            }
            catch (System.Exception e)
            {
                Status = "failed: " + e;
            }
            running = null;
            EditorApplication.update -= Tick;
            EditorUtility.ClearProgressBar();
            Debug.Log("[CockpitVisibilityBaker] " + Status);
        }

        private static IEnumerator<float> Steps()
        {
            var car = Object.FindAnyObjectByType<VRCarController>(FindObjectsInactive.Include);
            if (car == null) { Status = "No VRCarController in the open scene"; yield break; }
            Transform root = car.transform, bakeRoot = root.Find("Car");
            if (bakeRoot == null) { Status = "The player car has no 'Car' child"; yield break; }

            var log = new StringBuilder();
            List<Part> parts = Collect(root, bakeRoot);
            var idToPart = new List<Part>();
            foreach (Part p in parts)
            {
                p.idBase = idToPart.Count;
                for (int i = 0; i < p.triangles; i++) idToPart.Add(p);
            }

            IEnumerator<float> views = RenderViews(root, parts, idToPart);
            while (views.MoveNext()) yield return views.Current;

            foreach (Part p in parts)
            {
                Grow(p.mesh, p.seen);
                if (p.lit != null) Grow(p.mesh, p.lit);
            }

            var statics = parts.Where(p => p.isStatic).ToList();
            var hidden = parts.Where(p => !p.isStatic && p.seen.Count == 0).Select(p => p.renderer).ToArray();

            AssetDatabase.DeleteAsset(MeshPath);
            var groups = new List<CockpitVisibilitySet.Group>();
            Mesh main = null;
            void Save(Mesh m)
            {
                if (main == null) { main = m; AssetDatabase.CreateAsset(m, MeshPath); }
                else AssetDatabase.AddObjectToAsset(m, MeshPath);
            }

            foreach (var g in statics.GroupBy(p => (p.renderer.sharedMaterial, p.renderer.reflectionProbeUsage)))
            {
                Mesh m = Combine(g.Select(p => (p, p.seen)), bakeRoot, true);
                if (m == null) continue;
                m.name = g.Key.sharedMaterial.name + (g.Key.reflectionProbeUsage == ReflectionProbeUsage.Off ? "" : "_Probe");
                Save(m);
                groups.Add(new CockpitVisibilitySet.Group { mesh = m, source = g.First().renderer });
            }

            // One caster per cull mode replaces every static caster
            float shadowScale = Mathf.Max(0.001f, bakeRoot != null ? Mathf.Max(bakeRoot.lossyScale.x, Mathf.Max(bakeRoot.lossyScale.y, bakeRoot.lossyScale.z)) : 1f);
            float localShadowCell = 0.09f / shadowScale;
            var casters = new List<Mesh>();
            var casterMats = new List<Material>();
            foreach (bool twoSided in new[] { false, true })
            {
                Mesh m = Combine(statics.Where(p => p.casts && p.doubleSided == twoSided).Select(p => (p, p.lit)), bakeRoot, false);
                if (m == null) continue;
                Mesh light = DecimateShadowMesh(m, localShadowCell);
                Object.DestroyImmediate(m);
                casters.Add(light);
                casterMats.Add(ShadowMaterial(twoSided));
            }
            Mesh shadow = null;
            if (casters.Count > 0)
            {
                shadow = new Mesh { name = "Shadow", indexFormat = IndexFormat.UInt32 };
                shadow.CombineMeshes(casters.Select(c => new CombineInstance { mesh = c }).ToArray(), false, false);
                foreach (Mesh c in casters) Object.DestroyImmediate(c);
                Save(shadow);
            }

            var set = car.GetComponent<CockpitVisibilitySet>();
            if (set == null) set = Undo.AddComponent<CockpitVisibilitySet>(car.gameObject);
            set.SetBake(bakeRoot, groups.ToArray(), shadow, casterMats.ToArray(), statics.Select(p => p.renderer).ToArray(), hidden, HeadCenter, HeadExtents);
            EditorUtility.SetDirty(set);
            EditorSceneManager.MarkSceneDirty(car.gameObject.scene);
            AssetDatabase.SaveAssets();

            log.AppendLine($"static parts {statics.Count}: {statics.Sum(p => p.triangles)} tris -> {statics.Sum(p => p.seen.Count)} tris in {groups.Count} draws");
            log.AppendLine($"shadow casters {statics.Count(p => p.casts)}: {statics.Where(p => p.casts).Sum(p => p.triangles)} -> {statics.Where(p => p.casts).Sum(p => p.lit.Count)} tris in {casterMats.Count} draws");
            log.AppendLine($"moving parts {parts.Count(p => !p.isStatic)}, never seen {hidden.Length}: {parts.Where(p => !p.isStatic && p.seen.Count == 0).Sum(p => p.triangles)} tris");
            foreach (Part p in parts.OrderByDescending(p => p.triangles).Take(45))
                log.AppendLine($"  {(p.isStatic ? "S" : "M")} {p.triangles,6} -> {p.seen.Count,6}  {p.renderer.name} [{p.renderer.sharedMaterial.name}]");
            Status = log.ToString();
        }

        private static List<Part> Collect(Transform root, Transform bakeRoot)
        {
            var list = new List<Part>();
            foreach (MeshRenderer mr in root.GetComponentsInChildren<MeshRenderer>(false))
            {
                var mf = mr.GetComponent<MeshFilter>();
                if (!mr.enabled || mr.gameObject.layer != 6 || mf == null || mf.sharedMesh == null || mf.sharedMesh.subMeshCount != 1) continue;
                Material mat = mr.sharedMaterial;
                if (mat == null || mr.sharedMaterials.Length != 1 || mat.renderQueue > 2500) continue; // glass stays as it is

                string path = AnimationUtility.CalculateTransformPath(mr.transform, root);
                bool moving = !mr.transform.IsChildOf(bakeRoot) || MovingTokens.Any(t => path.Contains(t)) || mat.name.Contains("Mirror");
                int tris = (int)(mf.sharedMesh.GetIndexCount(0) / 3);
                // VRInteriorPerformanceCuller turns shadows off for small parts and the whole cabin
                bool casts = mr.shadowCastingMode != ShadowCastingMode.Off && tris >= 2500 && !path.Contains("COCKPIT_HR");
                var p = new Part
                {
                    renderer = mr, mesh = mf.sharedMesh, path = path, triangles = tris, isStatic = !moving, casts = casts,
                    doubleSided = !mat.HasProperty("_Cull") ? false : mat.GetFloat("_Cull") < 0.5f, seen = new BitArrayLite(tris)
                };
                if (p.isStatic && casts) p.lit = new BitArrayLite(tris);
                list.Add(p);
            }
            return list;
        }

        internal static Texture2D readback;

        private static IEnumerator<float> RenderViews(Transform root, List<Part> parts, List<Part> idToPart)
        {
            var mat = new Material(Shader.Find("Hidden/EndlessCarDriving/TriangleId"));
            var rt = new RenderTexture(Size, Size, 32, GraphicsFormat.R8G8B8A8_UNorm) { antiAliasing = 1, filterMode = FilterMode.Point };
            rt.Create();
            readback = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
            var cmd = new CommandBuffer { name = "Triangle IDs" };
            Vector3[] forward = { Vector3.forward, Vector3.back, Vector3.left, Vector3.right, Vector3.up, Vector3.down };
            var rng = new System.Random(7);
            float J() => (float)(rng.NextDouble() - 0.5) * GridStep * 0.6f;

            try
            {
                // 1. From the seat
                var heads = new List<Vector3>();
                Vector3 ext = HeadExtents + Vector3.one * BakeMargin;
                Vector3Int n = new Vector3Int(Mathf.CeilToInt(ext.x * 2f / GridStep), Mathf.CeilToInt(ext.y * 2f / GridStep), Mathf.CeilToInt(ext.z * 2f / GridStep));
                for (int x = 0; x <= n.x; x++)
                    for (int y = 0; y <= n.y; y++)
                        for (int z = 0; z <= n.z; z++)
                            heads.Add(HeadCenter + new Vector3(Mathf.Lerp(-ext.x, ext.x, x / (float)n.x) + J(), Mathf.Lerp(-ext.y, ext.y, y / (float)n.y) + J(), Mathf.Lerp(-ext.z, ext.z, z / (float)n.z) + J()));

                Matrix4x4 proj = Matrix4x4.Perspective(91f, 1f, 0.03f, 12f);
                for (int h = 0; h < heads.Count; h++)
                {
                    yield return 0.9f * h / heads.Count;
                    Vector3 pos = root.TransformPoint(heads[h]);
                    // A new orientation per position keeps the pixel grid from always missing the same slivers
                    Quaternion turn = Quaternion.Euler((float)rng.NextDouble() * 360f, (float)rng.NextDouble() * 360f, 0f);
                    foreach (Vector3 f in forward)
                    {
                        Quaternion rot = turn * Quaternion.LookRotation(f, Mathf.Abs(f.y) > 0.5f ? Vector3.forward : Vector3.up);
                        Draw(cmd, rt, mat, View(pos, rot), proj, parts, p => p.isStatic, true);
                        Read(rt, idToPart, (p, t) => p.seen[t] = true);
                        // Moving parts are tested against the static car, but never hide any of it
                        Draw(cmd, rt, mat, View(pos, rot), proj, parts, p => !p.isStatic, false);
                        Read(rt, idToPart, (p, t) => p.seen[t] = true);
                    }
                }

                // 2. From every light direction above the horizon, for the shadow caster
                Vector3 centre = root.TransformPoint(new Vector3(0f, 0.7f, 0f));
                Matrix4x4 ortho = Matrix4x4.Ortho(-3.4f, 3.4f, -3.4f, 3.4f, 0.1f, 20f);
                for (int i = 0; i < LightViews; i++)
                {
                    if (i % 8 == 0) yield return 0.9f + 0.1f * i / LightViews;
                    float up = Mathf.Lerp(0.04f, 0.999f, (i + 0.5f) / LightViews), ang = i * 2.39996f, r = Mathf.Sqrt(1f - up * up);
                    Vector3 dir = new Vector3(Mathf.Cos(ang) * r, up, Mathf.Sin(ang) * r);
                    Draw(cmd, rt, mat, View(centre + dir * 9f, Quaternion.LookRotation(-dir, Mathf.Abs(up) > 0.95f ? Vector3.forward : Vector3.up)), ortho, parts, p => p.lit != null, true);
                    Read(rt, idToPart, (p, t) => p.lit[t] = true);
                }
            }
            finally
            {
                cmd.Release();
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(readback);
                Object.DestroyImmediate(mat);
            }
        }

        internal static Matrix4x4 View(Vector3 pos, Quaternion rot) =>
            Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(pos, rot, Vector3.one).inverse;

        internal static void Draw(CommandBuffer cmd, RenderTexture rt, Material mat, Matrix4x4 view, Matrix4x4 proj, List<Part> parts, System.Func<Part, bool> pick, bool clearDepth)
        {
            cmd.Clear();
            cmd.SetRenderTarget(rt);
            cmd.ClearRenderTarget(clearDepth, true, Color.clear);
            cmd.SetViewProjectionMatrices(view, proj);
            foreach (Part p in parts)
            {
                if (!pick(p)) continue;
                cmd.SetGlobalFloat("_IdBase", p.idBase);
                cmd.DrawRenderer(p.renderer, mat, 0, p.doubleSided ? 1 : 0);
            }
            Graphics.ExecuteCommandBuffer(cmd);
        }

        internal static void Read(RenderTexture rt, List<Part> idToPart, System.Action<Part, int> mark)
        {
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = rt;
            readback.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
            RenderTexture.active = before;
            NativeArray<Color32> px = readback.GetRawTextureData<Color32>();
            int last = 0;
            for (int i = 0; i < px.Length; i++)
            {
                Color32 c = px[i];
                int id = c.r | c.g << 8 | c.b << 16;
                if (id == last || id == 0) continue;
                last = id;
                if (id > idToPart.Count) continue;
                Part p = idToPart[id - 1];
                mark(p, id - 1 - p.idBase);
            }
        }

        // Adds every triangle that touches a kept one, so nothing thinner than a pixel leaves a hole
        internal static void Grow(Mesh mesh, BitArrayLite keep)
        {
            if (keep.Count == 0) return;
            int[] tri = mesh.triangles;
            Vector3[] v = mesh.vertices;
            var weld = new Dictionary<Vector3, int>(v.Length);
            var id = new int[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                if (!weld.TryGetValue(v[i], out int k)) weld[v[i]] = k = weld.Count;
                id[i] = k;
            }
            var touched = new bool[weld.Count];
            for (int t = 0; t < keep.Length; t++)
                if (keep[t])
                    for (int c = 0; c < 3; c++) touched[id[tri[t * 3 + c]]] = true;
            for (int t = 0; t < keep.Length; t++)
                if (touched[id[tri[t * 3]]] || touched[id[tri[t * 3 + 1]]] || touched[id[tri[t * 3 + 2]]]) keep[t] = true;
        }

        internal static Mesh Combine(IEnumerable<(Part part, BitArrayLite keep)> items, Transform space, bool attributes)
        {
            var temp = new List<Mesh>();
            var combine = new List<CombineInstance>();
            foreach (var (part, keep) in items)
            {
                if (keep.Count == 0) continue;
                Mesh m = Trim(part.mesh, keep, attributes);
                temp.Add(m);
                combine.Add(new CombineInstance { mesh = m, transform = space.worldToLocalMatrix * part.renderer.transform.localToWorldMatrix });
            }
            if (combine.Count == 0) return null;
            var result = new Mesh { indexFormat = temp.Sum(m => m.vertexCount) > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            result.CombineMeshes(combine.ToArray(), true, true, false);
            result.RecalculateBounds();
            if (attributes) MeshUtility.Optimize(result);
            foreach (Mesh m in temp) Object.DestroyImmediate(m);
            return result;
        }

        private static Mesh Trim(Mesh src, BitArrayLite keep, bool attributes)
        {
            int[] tri = src.triangles;
            var map = new int[src.vertexCount];
            for (int i = 0; i < map.Length; i++) map[i] = -1;
            var used = new List<int>();
            var index = new List<int>();
            for (int t = 0; t < keep.Length; t++)
            {
                if (!keep[t]) continue;
                for (int c = 0; c < 3; c++)
                {
                    int v = tri[t * 3 + c];
                    if (map[v] < 0) { map[v] = used.Count; used.Add(v); }
                    index.Add(map[v]);
                }
            }

            T[] Pick<T>(T[] a) => a == null || a.Length == 0 ? null : used.Select(i => a[i]).ToArray();
            var m = new Mesh { indexFormat = IndexFormat.UInt32, vertices = Pick(src.vertices), normals = Pick(src.normals) };
            if (attributes)
            {
                // Always the same layout, or CombineMeshes would mix parts with and without a channel
                m.tangents = Pick(src.tangents) ?? used.Select(_ => new Vector4(1f, 0f, 0f, 1f)).ToArray();
                m.uv = Pick(src.uv) ?? new Vector2[used.Count];
                Color[] col = Pick(src.colors);
                if (col != null) m.colors = col;
            }
            m.triangles = index.ToArray();
            return m;
        }

        internal static Mesh DecimateShadowMesh(Mesh src, float cellLocal)
        {
            Vector3[] v = src.vertices;
            var map = new Dictionary<(int, int, int), int>(v.Length / 2 + 1);
            var remap = new int[v.Length];
            var keep = new List<Vector3>();
            float inv = 1f / Mathf.Max(1e-5f, cellLocal);
            for (int i = 0; i < v.Length; i++)
            {
                var key = (Mathf.RoundToInt(v[i].x * inv), Mathf.RoundToInt(v[i].y * inv), Mathf.RoundToInt(v[i].z * inv));
                if (!map.TryGetValue(key, out int k))
                {
                    map[key] = k = keep.Count;
                    keep.Add(v[i]);
                }
                remap[i] = k;
            }

            var outMesh = new Mesh { name = src.name, indexFormat = keep.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            outMesh.vertices = keep.ToArray();
            outMesh.subMeshCount = src.subMeshCount;
            for (int s = 0; s < src.subMeshCount; s++)
            {
                int[] tri = src.GetTriangles(s);
                var outTri = new List<int>(tri.Length / 4 + 16);
                var seen = new HashSet<(int, int, int)>();
                for (int i = 0; i < tri.Length; i += 3)
                {
                    int a = remap[tri[i]], b = remap[tri[i + 1]], c = remap[tri[i + 2]];
                    if (a == b || b == c || a == c) continue;
                    while (a > b || a > c) { int t = a; a = b; b = c; c = t; }
                    if (seen.Add((a, b, c))) { outTri.Add(a); outTri.Add(b); outTri.Add(c); }
                }
                outMesh.SetTriangles(outTri, s);
            }
            outMesh.RecalculateNormals();
            outMesh.RecalculateBounds();
            return outMesh;
        }

        private static Material ShadowMaterial(bool twoSided)
        {
            string path = twoSided ? ShadowOffPath : ShadowBackPath;
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetFloat("_Cull", twoSided ? 0f : 2f);
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
