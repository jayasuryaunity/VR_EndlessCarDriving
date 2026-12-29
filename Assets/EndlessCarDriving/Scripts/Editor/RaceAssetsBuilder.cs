using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EndlessCarDriving.Race;
using EndlessCarDriving.Traffic;
using EndlessCarDriving.Vehicle;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using BitArrayLite = EndlessCarDriving.EditorTools.CockpitVisibilityBaker.BitArrayLite;
using Object = UnityEngine.Object;
using Part = EndlessCarDriving.EditorTools.CockpitVisibilityBaker.Part;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Builds what the race mode loads from Resources/Race: the rival, and the start and finish of the track.
    /// The rival is the player's own car in the open scene, reduced to the triangles that can be seen from outside: it is drawn
    /// with one colour per triangle from all around, like the cockpit bake does from inside. The scene itself is not changed.
    /// </summary>
    public static class RaceAssetsBuilder
    {
        private const string Root = "Assets/EndlessCarDriving/";
        private const string MeshPath = Root + "Meshes/Race/RivalCar.asset";
        private const string GateMeshPath = Root + "Meshes/Race/RaceGates.asset";
        private const string MaterialDir = Root + "Materials/Race/";
        private const string PrefabDir = Root + "Resources/Race/";
        private const string AtlasPath = Root + "Textures/Race/Tex_RaceAtlas.png";
        private const int BodyViews = 240, WheelViews = 60;

        /// <summary>"running", or the report of the last build.</summary>
        public static string Status { get; private set; } = "idle";

        private static IEnumerator<float> running;

        [MenuItem("Tools/Endless Car Driving/Build Race Assets")]
        public static void Build()
        {
            if (running != null || Application.isPlaying) return;
            Status = "running";
            running = Steps();
            EditorApplication.update += Tick;
        }

        [MenuItem("Tools/Endless Car Driving/Build Race Gates Only")]
        public static void BuildGatesOnly()
        {
            foreach (string dir in new[] { "Meshes/Race", "Materials/Race", "Resources/Race" }) Directory.CreateDirectory(Root + dir);
            BuildGates();
            AssetDatabase.SaveAssets();
        }

        // One slice per Editor tick, as in the cockpit bake: too many draws and readbacks in one frame make the GPU driver reset
        private static void Tick()
        {
            try
            {
                if (running.MoveNext())
                {
                    EditorUtility.DisplayProgressBar("Race assets", "Finding the triangles seen from outside", running.Current);
                    EditorApplication.QueuePlayerLoopUpdate();
                    return;
                }
            }
            catch (Exception e)
            {
                Status = "failed: " + e;
            }
            running = null;
            EditorApplication.update -= Tick;
            EditorUtility.ClearProgressBar();
            Debug.Log("[RaceAssetsBuilder] " + Status);
        }

        // --- The rival ---

        private enum Look { Paint, Black, Chrome, Glass, Lamp, Hood, Caliper, Tyre, Rim, RimLip, Plate, ClearGlass, Tail, HeadLamp, TurnLeft, TurnRight }

        private static Look? LookOf(string material)
        {
            switch (material)
            {
                case "CSR2_CarPaint": return Look.Paint;
                case "Hood": return Look.Hood;
                case "Chrome":
                case "EXT_chrome":
                case "steer_chrome":
                case "Mirror": return Look.Chrome;
                case "Material_13": return Look.Plate;
                case "Window": return Look.Glass;
                case "Int_glass": return null; // the inner face of the windows
                case "GlassClear": return Look.ClearGlass;
                case "CSR2_Light": return Look.Lamp;
                case "taillight":
                case "light_glass_red":
                case "GlassRed": return Look.Tail;
                case "GlassAmber": return Look.TurnLeft; // split by side later
                case "lexus_caliper": return Look.Caliper;
                case "AC_TREAD":
                case "AC_TIRESIDE": return Look.Tyre;
                case "Rim_1":
                case "Rim_black":
                case "ROTOR":
                case "Material_49": return Look.Rim;
                case "Rim_2": return Look.RimLip;
                default: return Look.Black;
            }
        }

        private static IEnumerator<float> Steps()
        {
            var car = Object.FindAnyObjectByType<VRCarController>(FindObjectsInactive.Include);
            Transform root = car != null ? car.transform : null, model = root != null ? root.Find("Car") : null;
            if (model == null) { Status = "No player car with a 'Car' child in the open scene"; yield break; }

            foreach (string dir in new[] { "Meshes/Race", "Materials/Race", "Resources/Race" }) Directory.CreateDirectory(Root + dir);
            var log = new StringBuilder();

            var parts = new List<Part>();
            var idToPart = new List<Part>();
            foreach (var mr in model.GetComponentsInChildren<MeshRenderer>(false))
            {
                var mesh = mr.GetComponent<MeshFilter>()?.sharedMesh;
                if (!mr.enabled || mesh == null || mr.sharedMaterial == null || LookOf(mr.sharedMaterial.name) == null) continue;
                var p = new Part { renderer = mr, mesh = mesh, idBase = idToPart.Count, triangles = (int)(mesh.GetIndexCount(0) / 3) };
                p.path = AnimationUtility.CalculateTransformPath(mr.transform, model);
                p.doubleSided = mr.sharedMaterial.HasProperty("_Cull") && mr.sharedMaterial.GetFloat("_Cull") < 0.5f;
                p.seen = new BitArrayLite(p.triangles);
                parts.Add(p);
                for (int i = 0; i < p.triangles; i++) idToPart.Add(p);
            }

            var views = FindVisible(root, parts, idToPart);
            while (views.MoveNext()) yield return views.Current;
            foreach (Part p in parts) CockpitVisibilityBaker.Grow(p.mesh, p.seen);
            log.AppendLine($"seen from outside: {parts.Sum(p => p.triangles)} -> {parts.Sum(p => p.seen.Count)} triangles");

            AssetDatabase.DeleteAsset(MeshPath);
            Object main = null;
            Mesh Save(Mesh m, string meshName)
            {
                m.name = meshName;
                if (main == null) { main = m; AssetDatabase.CreateAsset(m, MeshPath); }
                else AssetDatabase.AddObjectToAsset(m, MeshPath);
                return m;
            }

            var rival = new GameObject("RivalCar");
            try
            {
                Part[] fixedParts = parts.Where(p => !IsWheel(p)).ToArray();
                Transform body = Child(rival.transform, "Body");

                // Everything that never changes is one renderer with a submesh for each look
                var looks = new[] { Look.Paint, Look.Black, Look.Chrome, Look.Glass, Look.Hood, Look.Caliper, Look.Plate, Look.Lamp, Look.ClearGlass };
                var share = new Dictionary<Look, float>
                {
                    { Look.Paint, 1f }, { Look.Black, 0.55f }, { Look.Chrome, 0.4f }, { Look.Glass, 1f }, { Look.Hood, 0.6f }, { Look.Caliper, 1f }, { Look.Plate, 1f }, { Look.Lamp, 0.4f }, { Look.ClearGlass, 0.6f }
                };
                var pieces = new List<Mesh>();
                var materials = new List<Material>();
                foreach (Look look in looks)
                {
                    Mesh piece = Gather(root, fixedParts, look, share[look], log);
                    if (piece == null) continue;
                    pieces.Add(piece);
                    materials.Add(MaterialFor(look));
                }
                Mesh bodyMesh = Join(pieces);
                MeshLodUtility.GenerateMeshLods(bodyMesh, 5);
                var bodyRenderer = AddRenderer(body, "BodyMesh", Save(bodyMesh, "RivalBody"), materials.ToArray());
                LogLods(log, bodyMesh);

                // The lamps have renderers of their own, so that they can light up
                Renderer Lamp(string lampName, Look look)
                {
                    Mesh m = Gather(root, fixedParts, look, 0.6f, log);
                    return m == null ? null : AddRenderer(body, lampName, Save(m, lampName), MaterialFor(look));
                }
                Renderer tail = Lamp("TailLights", Look.Tail), head = Lamp("HeadLights", Look.HeadLamp);
                Renderer turnL = Lamp("TurnLeft", Look.TurnLeft), turnR = Lamp("TurnRight", Look.TurnRight);

                // One rough caster in place of all these pieces
                Mesh caster = CockpitVisibilityBaker.DecimateShadowMesh(
                    CockpitVisibilityBaker.Combine(fixedParts.Where(p => LookOf(p.renderer.sharedMaterial.name) != Look.Lamp).Select(p => (p, p.seen)), root, false), 0.13f);
                var shadow = AddRenderer(body, "Shadow", Save(caster, "RivalShadow"), MaterialFor(Look.Black));
                shadow.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                log.AppendLine($"shadow {caster.triangles.Length / 3}");

                var wheels = new Transform[4];
                string[] wheelNames = { "WHEEL_LF", "WHEEL_RF", "WHEEL_LR", "WHEEL_RR" };
                for (int i = 0; i < 4; i++)
                {
                    Part[] wheelParts = parts.Where(p => p.path.Contains(wheelNames[i])).ToArray();
                    Vector3 centre = root.InverseTransformPoint(wheelParts.First(p => p.renderer.sharedMaterial.name == "AC_TREAD").renderer.bounds.center);
                    wheels[i] = Child(rival.transform, "Wheel_" + wheelNames[i].Substring(6));
                    wheels[i].localPosition = centre;
                    var meshes = new List<Mesh>();
                    var mats = new List<Material>();
                    foreach (Look look in new[] { Look.Tyre, Look.Rim, Look.RimLip })
                    {
                        Mesh piece = Gather(root, wheelParts, look, look == Look.Tyre ? 1f : 0.3f, i == 0 ? log : null, -centre);
                        if (piece == null) continue;
                        meshes.Add(piece);
                        mats.Add(MaterialFor(look));
                    }
                    Mesh wheel = Join(meshes);
                    MeshLodUtility.GenerateMeshLods(wheel, 4);
                    if (i == 0) LogLods(log, wheel);
                    AddRenderer(wheels[i], "WheelMesh", Save(wheel, wheels[i].name), mats.ToArray());
                }

                SetUpComponents(rival, car, body, wheels, bodyRenderer, materials.IndexOf(MaterialFor(Look.Paint)), tail, head, turnL, turnR);
                PrefabUtility.SaveAsPrefabAsset(rival, PrefabDir + "RivalCar.prefab");
            }
            finally
            {
                Object.DestroyImmediate(rival);
            }

            BuildGates();
            AssetDatabase.SaveAssets();
            Status = log.ToString();
        }

        private static bool IsWheel(Part p) => p.path.Contains("WHEEL_");

        private static IEnumerator<float> FindVisible(Transform root, List<Part> parts, List<Part> idToPart)
        {
            const int size = CockpitVisibilityBaker.Size;
            var mat = new Material(Shader.Find("Hidden/EndlessCarDriving/TriangleId"));
            var rt = new RenderTexture(size, size, 32, GraphicsFormat.R8G8B8A8_UNorm) { antiAliasing = 1, filterMode = FilterMode.Point };
            rt.Create();
            CockpitVisibilityBaker.readback = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            var cmd = new CommandBuffer { name = "Triangle IDs" };
            try
            {
                Vector3 centre = root.TransformPoint(new Vector3(0f, 0.75f, 0f));
                Matrix4x4 ortho = Matrix4x4.Ortho(-3.3f, 3.3f, -3.3f, 3.3f, 0.1f, 20f);
                for (int i = 0; i < BodyViews; i++)
                {
                    if (i % 4 == 0) yield return 0.8f * i / BodyViews;
                    Matrix4x4 view = ViewFrom(centre, Mathf.Lerp(-0.08f, 0.99f, (i + 0.5f) / BodyViews), i * 2.39996f);
                    // Clear glass hides nothing, and nothing but the wheels can be behind them
                    CockpitVisibilityBaker.Draw(cmd, rt, mat, view, ortho, parts, p => !IsClear(p), true);
                    CockpitVisibilityBaker.Read(rt, idToPart, (p, t) => { if (!IsWheel(p)) p.seen[t] = true; });
                    CockpitVisibilityBaker.Draw(cmd, rt, mat, view, ortho, parts, IsClear, false);
                    CockpitVisibilityBaker.Read(rt, idToPart, (p, t) => p.seen[t] = true);
                }

                // Wheels turn, so the body must not hide any part of them: each one alone, from its outer side
                foreach (string wheel in new[] { "WHEEL_LF", "WHEEL_RF", "WHEEL_LR", "WHEEL_RR" })
                {
                    Part[] own = parts.Where(p => p.path.Contains(wheel)).ToArray();
                    Vector3 middle = own.First(p => p.renderer.sharedMaterial.name == "AC_TREAD").renderer.bounds.center;
                    float side = Mathf.Sign(root.InverseTransformPoint(middle).x);
                    Matrix4x4 close = Matrix4x4.Ortho(-0.52f, 0.52f, -0.52f, 0.52f, 0.1f, 20f);
                    for (int i = 0; i < WheelViews; i++)
                    {
                        if (i % 8 == 0) yield return 0.9f;
                        float outward = Mathf.Lerp(0f, 1f, (i + 0.5f) / WheelViews), r = Mathf.Sqrt(1f - outward * outward), a = i * 2.39996f;
                        Vector3 dir = root.TransformDirection(new Vector3(outward * side, Mathf.Sin(a) * r, Mathf.Cos(a) * r));
                        Matrix4x4 view = CockpitVisibilityBaker.View(middle + dir * 9f, Quaternion.LookRotation(-dir, outward > 0.95f ? Vector3.up : root.right));
                        CockpitVisibilityBaker.Draw(cmd, rt, mat, view, close, parts, own.Contains, true);
                        CockpitVisibilityBaker.Read(rt, idToPart, (p, t) => p.seen[t] = true);
                    }
                }
            }
            finally
            {
                cmd.Release();
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(CockpitVisibilityBaker.readback);
                Object.DestroyImmediate(mat);
            }
        }

        private static bool IsClear(Part p) => LookOf(p.renderer.sharedMaterial.name) == Look.ClearGlass;

        private static Matrix4x4 ViewFrom(Vector3 centre, float up, float angle)
        {
            float r = Mathf.Sqrt(1f - up * up);
            var dir = new Vector3(Mathf.Cos(angle) * r, up, Mathf.Sin(angle) * r);
            return CockpitVisibilityBaker.View(centre + dir * 9f, Quaternion.LookRotation(-dir, up > 0.95f ? Vector3.forward : Vector3.up));
        }

        /// <summary>All visible triangles with this look as one mesh in car space, simplified to about this share of them.</summary>
        private static Mesh Gather(Transform root, IEnumerable<Part> parts, Look look, float share, StringBuilder log, Vector3 offset = default)
        {
            Mesh all = CockpitVisibilityBaker.Combine(parts.Where(p => MayHave(p, look)).Select(p => (p, Select(root, p, look))), root, true);
            if (all == null) return null;
            bool textured = look == Look.Hood || look == Look.Plate || look == Look.Lamp || look == Look.HeadLamp;
            Mesh welded = Weld(all, textured, offset);
            Object.DestroyImmediate(all);
            int before = welded.triangles.Length / 3;
            Mesh result = share < 1f ? Simplify(welded, Mathf.RoundToInt(before * share)) : welded;
            log?.AppendLine($"  {look} {before} -> {result.triangles.Length / 3}");
            return result;
        }

        private static bool MayHave(Part p, Look look)
        {
            Look own = LookOf(p.renderer.sharedMaterial.name).Value;
            return own == look || (own == Look.Lamp && (look == Look.HeadLamp || look == Look.TurnLeft || look == Look.TurnRight)) || (own == Look.TurnLeft && look == Look.TurnRight);
        }

        // The model has one mesh for the lamps of both ends: the front ones shine white, and the small ones at the rear corners blink
        private static BitArrayLite Select(Transform root, Part p, Look look)
        {
            Look own = LookOf(p.renderer.sharedMaterial.name).Value;
            if (own != Look.Lamp && own != Look.TurnLeft) return p.seen;
            var keep = new BitArrayLite(p.triangles);
            int[] tri = p.mesh.triangles;
            Vector3[] v = p.mesh.vertices;
            Matrix4x4 m = root.worldToLocalMatrix * p.renderer.transform.localToWorldMatrix;
            bool rearCorner = p.renderer.name == "Object_283" || p.renderer.name == "Object_286";
            for (int t = 0; t < keep.Length; t++)
            {
                if (!p.seen[t]) continue;
                Vector3 c = m.MultiplyPoint3x4((v[tri[t * 3]] + v[tri[t * 3 + 1]] + v[tri[t * 3 + 2]]) / 3f);
                Look is_ = own == Look.TurnLeft || rearCorner ? (c.x < 0f ? Look.TurnLeft : Look.TurnRight) : (c.z > 1.6f && c.y > 0.45f ? Look.HeadLamp : Look.Lamp);
                keep[t] = is_ == look;
            }
            return keep;
        }

        private static Mesh Weld(Mesh src, bool withUv, Vector3 offset)
        {
            Vector3[] v = src.vertices, n = src.normals;
            Vector2[] uv = src.uv;
            var map = new Dictionary<(Vector3Int, Vector3Int, Vector2Int), int>();
            var index = new int[v.Length];
            var nv = new List<Vector3>();
            var nn = new List<Vector3>();
            var nu = new List<Vector2>();
            for (int i = 0; i < v.Length; i++)
            {
                var key = (Vector3Int.RoundToInt(v[i] * 5000f), Vector3Int.RoundToInt(n[i] * 24f), withUv ? Vector2Int.RoundToInt(uv[i] * 2048f) : Vector2Int.zero);
                if (!map.TryGetValue(key, out int k))
                {
                    map[key] = k = nv.Count;
                    nv.Add(v[i] + offset);
                    nn.Add(n[i]);
                    nu.Add(withUv ? uv[i] : Vector2.zero);
                }
                index[i] = k;
            }
            var tris = new List<int>();
            int[] old = src.triangles;
            for (int i = 0; i < old.Length; i += 3)
            {
                int a = index[old[i]], b = index[old[i + 1]], c = index[old[i + 2]];
                if (a == b || b == c || a == c) continue;
                tris.Add(a); tris.Add(b); tris.Add(c);
            }
            var m = new Mesh { indexFormat = IndexFormat.UInt32 };
            m.SetVertices(nv);
            m.SetNormals(nn);
            m.SetUVs(0, nu);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        // Unity's own LOD generator does the simplifying; the level closest to the wanted size is kept
        private static Mesh Simplify(Mesh src, int wanted)
        {
            int[] full = src.triangles;
            MeshLodUtility.GenerateMeshLods(src, -1);
            int[] best = full;
            if (src.lodCount > 1)
            {
                int[] data;
                using (var arrays = Mesh.AcquireReadOnlyMeshData(src))
                {
                    var raw = arrays[0];
                    data = raw.indexFormat == IndexFormat.UInt16 ? raw.GetIndexData<ushort>().Select(i => (int)i).ToArray() : raw.GetIndexData<int>().ToArray();
                }
                for (int level = 1; level < src.lodCount; level++)
                {
                    var range = src.GetLod(0, level);
                    int count = (int)range.indexCount;
                    if (Mathf.Abs(count / 3 - wanted) < Mathf.Abs(best.Length / 3 - wanted))
                        best = data.Skip((int)range.indexStart).Take(count).ToArray();
                }
            }

            var map = new Dictionary<int, int>();
            var used = new List<int>();
            var tri = new int[best.Length];
            for (int i = 0; i < best.Length; i++)
            {
                if (!map.TryGetValue(best[i], out int k)) { map[best[i]] = k = used.Count; used.Add(best[i]); }
                tri[i] = k;
            }
            Vector3[] v = src.vertices, n = src.normals;
            Vector2[] uv = src.uv;
            var m = new Mesh
            {
                indexFormat = IndexFormat.UInt32,
                vertices = used.Select(i => v[i]).ToArray(), normals = used.Select(i => n[i]).ToArray(), uv = used.Select(i => uv[i]).ToArray(), triangles = tri
            };
            m.RecalculateBounds();
            Object.DestroyImmediate(src);
            return m;
        }

        private static Mesh Join(List<Mesh> pieces)
        {
            var m = new Mesh { indexFormat = pieces.Sum(p => p.vertexCount) > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.CombineMeshes(pieces.Select(p => new CombineInstance { mesh = p }).ToArray(), false, false);
            foreach (Mesh p in pieces) Object.DestroyImmediate(p);
            m.RecalculateBounds();
            MeshUtility.Optimize(m);
            return m;
        }

        private static void LogLods(StringBuilder log, Mesh m)
        {
            for (int level = 0; level < m.lodCount; level++)
                log.Append($"  LOD{level}: {Enumerable.Range(0, m.subMeshCount).Sum(s => (long)m.GetLod(s, level).indexCount) / 3}");
            log.AppendLine($"  ({m.vertexCount} vertices, {m.subMeshCount} materials)");
        }

        private static readonly Dictionary<Look, Material> Materials = new Dictionary<Look, Material>();

        private static Material MaterialFor(Look look)
        {
            if (Materials.TryGetValue(look, out var cached) && cached != null) return cached;
            string source = look == Look.Hood ? "Hood" : look == Look.Plate ? "Material_13" : (look == Look.Lamp || look == Look.HeadLamp ? "CSR2_Light" : (look == Look.ClearGlass ? "GlassClear" : null));
            Material mat;
            switch (look)
            {
                case Look.Paint: mat = Lit(look, new Color(0.78f, 0.03f, 0.04f), 0.25f, 0.88f); break;
                case Look.Black: mat = Lit(look, new Color(0.022f, 0.023f, 0.026f), 0f, 0.5f); break;
                case Look.Chrome: mat = Lit(look, new Color(0.62f, 0.64f, 0.68f), 0.95f, 0.88f); break;
                case Look.Glass: mat = Lit(look, new Color(0.012f, 0.014f, 0.018f), 0.1f, 0.94f); break;
                case Look.Caliper: mat = Lit(look, new Color(0.85f, 0.55f, 0.08f), 0f, 0.6f); break;
                case Look.Tyre: mat = Lit(look, new Color(0.018f, 0.018f, 0.019f), 0f, 0.2f); break;
                case Look.Rim: mat = Lit(look, new Color(0.10f, 0.10f, 0.11f), 0.8f, 0.72f); break;
                case Look.RimLip: mat = Lit(look, new Color(0.55f, 0.57f, 0.60f), 0.95f, 0.85f); break;
                default: mat = Lit(look, Color.white, 0f, 0.8f); break;
            }
            if (source != null)
            {
                var original = Object.FindAnyObjectByType<VRCarController>(FindObjectsInactive.Include).transform.Find("Car")
                    .GetComponentsInChildren<MeshRenderer>(true).Select(r => r.sharedMaterial).First(m => m != null && m.name == source);
                if (look == Look.ClearGlass)
                {
                    mat.CopyPropertiesFromMaterial(original);
                    mat.shader = original.shader;
                    mat.renderQueue = original.renderQueue;
                }
                else mat.SetTexture("_BaseMap", original.GetTexture("_BaseMap"));
            }
            if (look == Look.Tail || look == Look.HeadLamp || look == Look.TurnLeft || look == Look.TurnRight)
            {
                mat.EnableKeyword("_EMISSION");
                // Unity drops the keyword from a material that looks as if it never glows; the signal rig sets the real colour
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                mat.SetColor("_EmissionColor", new Color(0.02f, 0.02f, 0.02f));
                if (look == Look.HeadLamp) mat.SetTexture("_EmissionMap", mat.GetTexture("_BaseMap"));
            }
            EditorUtility.SetDirty(mat);
            Materials[look] = mat;
            return mat;
        }

        private static Material Lit(Look look, Color color, float metallic, float smoothness)
        {
            string path = MaterialDir + "Mat_Rival_" + look + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            return mat;
        }

        private static Transform Child(Transform parent, string childName)
        {
            var t = new GameObject(childName).transform;
            t.SetParent(parent, false);
            return t;
        }

        private static MeshRenderer AddRenderer(Transform parent, string childName, Mesh mesh, params Material[] materials)
        {
            var go = Child(parent, childName).gameObject;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = materials;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            return mr;
        }

        private static void SetUpComponents(GameObject rival, VRCarController player, Transform body, Transform[] wheels, Renderer painted, int paintSlot,
            Renderer tail, Renderer head, Renderer turnL, Renderer turnR)
        {
            var rb = rival.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.mass = 1935f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            var box = rival.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.72f, -0.02f);
            box.size = new Vector3(2.32f, 1.1f, 5.85f);

            var lights = new SerializedObject(rival.AddComponent<TrafficSignalRig>());
            Fill(lights, "leftTurnRenderers", turnL);
            Fill(lights, "rightTurnRenderers", turnR);
            Fill(lights, "brakeRenderers", tail);
            Fill(lights, "headlightRenderers", head);
            Fill(lights, "headlightBeamObjects", AddBeam(rival.transform));
            lights.ApplyModifiedPropertiesWithoutUndo();

            var driver = new SerializedObject(rival.AddComponent<RivalCar>());
            driver.FindProperty("rb").objectReferenceValue = rb;
            driver.FindProperty("body").objectReferenceValue = body;
            Fill(driver, "wheels", wheels);
            driver.FindProperty("lights").objectReferenceValue = lights.targetObject;
            driver.FindProperty("paintedBody").objectReferenceValue = painted;
            driver.FindProperty("paintSlot").intValue = paintSlot;
            driver.ApplyModifiedPropertiesWithoutUndo();

            // The same flames, ribbons and sounds as the player's car
            CopyFields(player.GetComponent<VRNitroEffects>(), rival.AddComponent<VRNitroEffects>(),
                "nitroFlameShader", "nitroAeroShader", "nitroWarpShader", "nitroParticleShader");
            CopyFields(player.GetComponentInChildren<LC500EngineAudio>(true), Child(rival.transform, "EngineAudio").gameObject.AddComponent<LC500EngineAudio>(),
                "idleClip", "lowGrowlClip", "midBarkClip", "highScreamClip", "upshiftBarkClip", "cracklePopClip", "nitroLoopClip", "nitroStartClip", "nitroReleaseClip");
        }

        // The light on the road at night, like that of the traffic cars
        private static GameObject AddBeam(Transform rival)
        {
            const float length = 14f;
            var beam = GameObject.CreatePrimitive(PrimitiveType.Quad);
            beam.name = "NightHeadlightBeam";
            Object.DestroyImmediate(beam.GetComponent<Collider>());
            beam.transform.SetParent(rival, false);
            beam.transform.localPosition = new Vector3(0f, 0.045f, RivalCar.HalfLength + length * 0.5f);
            beam.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            beam.transform.localScale = new Vector3(3.6f, length, 1f);
            var r = beam.GetComponent<MeshRenderer>();
            r.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(Root + "Materials/Traffic/Mat_TrafficHeadBeam.mat");
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            beam.SetActive(false);
            return beam;
        }

        private static void Fill(SerializedObject so, string field, params Object[] values)
        {
            var list = so.FindProperty(field);
            values = values.Where(v => v != null).ToArray();
            list.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static void CopyFields(Component from, Component to, params string[] fields)
        {
            SerializedObject a = new SerializedObject(from), b = new SerializedObject(to);
            foreach (string f in fields) b.FindProperty(f).objectReferenceValue = a.FindProperty(f).objectReferenceValue;
            b.ApplyModifiedPropertiesWithoutUndo();
        }

        // --- Start and finish ---

        // Places in Tex_RaceAtlas.png, in pixels from the top left
        private static readonly RectInt StartBanner = new RectInt(0, 0, 2048, 256), FinishBanner = new RectInt(0, 256, 2048, 256);
        private static readonly RectInt Checker = new RectInt(0, 512, 960, 64), White = new RectInt(976, 540, 24, 60);
        private static readonly Color Dark = new Color(0.07f, 0.08f, 0.10f, 1f), Amber = new Color(1f, 0.62f, 0.16f, 0f), Plain = Color.white;
        private static readonly Color Banner = new Color(1f, 1f, 1f, 0.35f); // mostly lit from inside, so that it reads at night

        // The posts stand on the dividers, which are there on every kind of road, bridges included
        private const float PostX = 12.2f;

        private sealed class Shape
        {
            private readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            private readonly List<Vector2> uv = new List<Vector2>();
            private readonly List<Color> c = new List<Color>();
            private readonly List<int> t = new List<int>();

            /// <summary>Corners as seen from the front: bottom left, bottom right, top right, top left.</summary>
            public void Quad(Vector3 bl, Vector3 br, Vector3 tr, Vector3 tl, RectInt r, Color color)
            {
                int i = v.Count;
                Vector3 normal = Vector3.Cross(tl - bl, tr - bl).normalized;
                v.AddRange(new[] { bl, br, tr, tl });
                for (int k = 0; k < 4; k++) { n.Add(normal); c.Add(color); }
                float x0 = r.xMin / 2048f, x1 = r.xMax / 2048f, y0 = 1f - r.yMax / 1024f, y1 = 1f - r.yMin / 1024f;
                uv.AddRange(new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1) });
                t.AddRange(new[] { i, i + 3, i + 2, i, i + 2, i + 1 });
            }

            /// <summary>Upright, facing back along the road toward the cars.</summary>
            public void Board(Vector3 centre, float w, float h, RectInt r, Color color)
            {
                Vector3 x = Vector3.right * w * 0.5f, y = Vector3.up * h * 0.5f;
                Quad(centre - x - y, centre + x - y, centre + x + y, centre - x + y, r, color);
            }

            public void Box(Vector3 centre, Vector3 size, Color color)
            {
                foreach (Vector3 f in new[] { Vector3.back, Vector3.forward, Vector3.left, Vector3.right, Vector3.up, Vector3.down })
                {
                    Quaternion q = Quaternion.LookRotation(-f, Mathf.Abs(f.y) > 0.5f ? Vector3.forward : Vector3.up);
                    Vector3 x = q * Vector3.right, y = q * Vector3.up;
                    x *= Mathf.Abs(Vector3.Dot(x, size)) * 0.5f;
                    y *= Mathf.Abs(Vector3.Dot(y, size)) * 0.5f;
                    Vector3 o = centre + Vector3.Scale(f, size) * 0.5f;
                    Quad(o - x - y, o + x - y, o + x + y, o - x + y, White, color);
                }
            }

            /// <summary>Flat on the road, readable for a driver coming up to it.</summary>
            public void Paint(float x, float z, float w, float d, RectInt r, Color color)
            {
                const float y = 0.012f;
                Quad(new Vector3(x - w * 0.5f, y, z), new Vector3(x + w * 0.5f, y, z), new Vector3(x + w * 0.5f, y, z + d), new Vector3(x - w * 0.5f, y, z + d), r, color);
            }

            public void Disc(Vector3 centre, float radius, Color color)
            {
                const int sides = 20;
                for (int i = 0; i < sides; i++)
                {
                    float a = i * Mathf.PI * 2f / sides, b = (i + 1) * Mathf.PI * 2f / sides;
                    Vector3 pa = centre + new Vector3(Mathf.Cos(a), Mathf.Sin(a)) * radius, pb = centre + new Vector3(Mathf.Cos(b), Mathf.Sin(b)) * radius;
                    // Seen from behind the start line, x runs to the right, so counter-clockwise in angle has to be turned round
                    Quad(centre, pa, pb, centre, White, color);
                }
            }

            public Mesh ToMesh()
            {
                // Triangles without an area come from the discs
                var tris = new List<int>();
                for (int i = 0; i < t.Count; i += 3)
                    if (Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).sqrMagnitude > 1e-12f) tris.AddRange(new[] { t[i], t[i + 1], t[i + 2] });
                var m = new Mesh();
                m.SetVertices(v);
                m.SetNormals(n);
                m.SetColors(c);
                m.SetUVs(0, uv);
                m.SetTriangles(tris, 0);
                m.RecalculateBounds();
                MeshUtility.Optimize(m);
                return m;
            }
        }

        private static Material PropMaterial(string matName, bool twoSided, float offset, bool withAtlas)
        {
            string path = MaterialDir + matName + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("EndlessCarDriving/URP_RaceProp"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetTexture("_BaseMap", withAtlas ? AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath) : null);
            mat.SetFloat("_Cull", twoSided ? 0f : 2f);
            mat.SetFloat("_Offset", offset);
            mat.renderQueue = offset < 0f ? 2001 : 2000;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void BuildGates()
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(AtlasPath);
            if (importer.anisoLevel != 8)
            {
                importer.anisoLevel = 8;
                importer.maxTextureSize = 2048;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }
            Material prop = PropMaterial("Mat_RaceProp", false, 0f, true), paint = PropMaterial("Mat_RacePaint", false, -1f, true);
            Material flag = PropMaterial("Mat_RaceFlag", true, 0f, true), confettiMat = PropMaterial("Mat_RaceConfetti", true, 0f, false);

            AssetDatabase.DeleteAsset(GateMeshPath);
            Object main = null;
            Mesh Save(Shape s, string meshName)
            {
                Mesh m = s.ToMesh();
                m.name = meshName;
                if (main == null) { main = m; AssetDatabase.CreateAsset(m, GateMeshPath); }
                else AssetDatabase.AddObjectToAsset(m, GateMeshPath);
                return m;
            }

            // Start: the line and the grid boxes at the noses of the cars, and the gantry with the lights far enough ahead to see from the seat
            var start = new GameObject("StartGate");
            const float gantryZ = 24f;
            var line = new Shape();
            line.Paint(0f, 0f, 23.8f, 1.6f, Checker, Plain);
            for (int lane = 1; lane <= 2; lane++)
            {
                float x = lane == 1 ? -2.613f : 2.66f;
                line.Paint(x, -0.42f, 3.1f, 0.2f, White, Plain);
                line.Paint(x - 1.45f, -2.2f, 0.2f, 1.8f, White, Plain);
                line.Paint(x + 1.45f, -2.2f, 0.2f, 1.8f, White, Plain);
            }
            AddRenderer(start.transform, "StartLine", Save(line, "StartLine"), paint);
            var gantry = new Shape();
            Gantry(gantry, gantryZ, StartBanner);
            gantry.Box(new Vector3(0f, 5.22f, gantryZ - 0.1f), new Vector3(3.9f, 1.25f, 0.36f), Dark);
            gantry.Box(new Vector3(0f, 5.88f, gantryZ - 0.1f), new Vector3(4.1f, 0.08f, 0.42f), Amber);
            AddRenderer(start.transform, "StartGantry", Save(gantry, "StartGantry"), prop);
            var lamps = new Renderer[3];
            var lamp = new Shape();
            lamp.Disc(Vector3.zero, 0.46f, new Color(1f, 1f, 1f, 0f));
            Mesh lampMesh = Save(lamp, "StartLamp");
            for (int i = 0; i < 3; i++)
            {
                lamps[i] = AddRenderer(start.transform, "Lamp_" + i, lampMesh, prop);
                lamps[i].transform.localPosition = new Vector3((i - 1) * 1.2f, 5.22f, gantryZ - 0.3f);
            }
            AddFlags(start.transform, Save, "StartFlags", flag, -14f, 22f, 9f);
            SaveGate(start, "StartGate", lamps, new ParticleSystem[0]);

            // Finish: gantry right over the line
            var finish = new GameObject("FinishGate");
            var end = new Shape();
            end.Paint(0f, 0f, 23.8f, 1.6f, Checker, Plain);
            end.Paint(0f, 1.6f, 23.8f, 1.6f, Checker, Plain);
            AddRenderer(finish.transform, "FinishLine", Save(end, "FinishLine"), paint);
            var arch = new Shape();
            Gantry(arch, 0.8f, FinishBanner);
            AddRenderer(finish.transform, "FinishGantry", Save(arch, "FinishGantry"), prop);
            AddFlags(finish.transform, Save, "FinishFlags", flag, -45f, 27f, 9f);
            int[] marks = { 500, 200, 100 };
            for (int i = 0; i < marks.Length; i++)
            {
                var sign = new Shape();
                foreach (float x in new[] { -PostX, PostX })
                {
                    sign.Box(new Vector3(x, 1.7f, 0.06f), new Vector3(0.14f, 3.4f, 0.1f), Dark);
                    sign.Box(new Vector3(x, 3.5f, 0.05f), new Vector3(2.7f, 2.05f, 0.08f), Dark);
                    sign.Board(new Vector3(x, 3.5f, 0f), 2.56f, 1.92f, new RectInt(1024 + i * 256, 512, 256, 192), Banner);
                }
                AddRenderer(finish.transform, "Sign_" + marks[i], Save(sign, "Sign_" + marks[i]), prop).transform.localPosition = new Vector3(0f, 0f, -marks[i]);
            }
            var confetti = new[] { AddConfetti(finish.transform, -9f, confettiMat), AddConfetti(finish.transform, 0f, confettiMat), AddConfetti(finish.transform, 9f, confettiMat) };
            SaveGate(finish, "FinishGate", new Renderer[0], confetti);
        }

        private static void Gantry(Shape s, float z, RectInt banner)
        {
            const float bottom = 5.95f, height = 1.9f, bannerWidth = 15.2f, half = PostX + 0.3f;
            foreach (float x in new[] { -PostX, PostX })
            {
                foreach (float dx in new[] { -0.26f, 0.26f })
                    foreach (float dz in new[] { -0.26f, 0.26f })
                        s.Box(new Vector3(x + dx, 4.1f, z + dz), new Vector3(0.09f, 8.2f, 0.09f), Dark);
                for (float y = 0.9f; y < 8f; y += 0.9f) s.Box(new Vector3(x, y, z), new Vector3(0.6f, 0.07f, 0.6f), Dark);
                s.Box(new Vector3(x, 3.4f, z), new Vector3(0.16f, 5f, 0.16f), Amber);
            }
            s.Box(new Vector3(0f, bottom + height * 0.5f, z), new Vector3(half * 2f, height, 0.5f), Dark);
            s.Box(new Vector3(0f, bottom - 0.04f, z), new Vector3(half * 2f, 0.09f, 0.56f), Amber);
            s.Box(new Vector3(0f, bottom + height + 0.04f, z), new Vector3(half * 2f, 0.09f, 0.56f), Amber);
            var middle = new Vector3(0f, bottom + height * 0.5f, z - 0.27f);
            s.Board(middle, bannerWidth, height, banner, Banner);
            // Checkered ends, so the beam is dressed over its whole width
            const float side = half - bannerWidth * 0.5f;
            var squares = new RectInt(0, 536, 192, 56 - 16);
            foreach (float d in new[] { -1f, 1f })
                s.Board(middle + Vector3.right * d * (bannerWidth + side) * 0.5f, side, side * squares.height / squares.width, squares, Banner);
        }

        private static void AddFlags(Transform parent, Func<Shape, string, Mesh> save, string flagName, Material mat, float from, float to, float step)
        {
            var s = new Shape();
            int k = 0;
            for (float z = from; z <= to; z += step, k++)
                foreach (float x in new[] { -PostX - 0.15f, PostX + 0.15f })
                {
                    s.Box(new Vector3(x, 2.35f, z), new Vector3(0.05f, 4.1f, 0.05f), Dark);
                    // Bent a little by the wind, away from the road
                    float o = Mathf.Sign(x);
                    var r = new RectInt(128 * (k % 4) + 2, 642, 124, 380);
                    Vector3 a = new Vector3(x + (o > 0f ? 0.03f : -0.98f), 1.55f, z), w = new Vector3(0.95f, 0f, o > 0f ? 0.18f : -0.18f), h = new Vector3(0f, 2.85f, 0f);
                    s.Quad(a, a + w, a + w + h, a + h, r, new Color(1f, 1f, 1f, 0.6f));
                }
            AddRenderer(parent, flagName, save(s, flagName), mat);
        }

        private static ParticleSystem AddConfetti(Transform parent, float x, Material mat)
        {
            var go = Child(parent, "Confetti").gameObject;
            go.transform.localPosition = new Vector3(x, 7.6f, 8f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 2.2f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.6f, 3.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 6f);
            main.startSize3D = true;
            main.startSizeX = new ParticleSystem.MinMaxCurve(0.07f, 0.14f);
            main.startSizeY = new ParticleSystem.MinMaxCurve(0.10f, 0.20f);
            main.startSizeZ = 0.1f;
            main.startRotation3D = true;
            main.startRotationX = main.startRotationY = main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, 6.28f);
            main.gravityModifier = 0.28f;
            main.maxParticles = 130;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var colors = new Gradient { mode = GradientMode.Fixed };
            // Alpha 0 stands for "glows" in the race prop shader
            colors.SetKeys(new[]
            {
                new GradientColorKey(new Color(1f, 0.75f, 0.2f), 0.25f), new GradientColorKey(new Color(0.2f, 0.85f, 1f), 0.5f),
                new GradientColorKey(new Color(1f, 0.25f, 0.3f), 0.75f), new GradientColorKey(Color.white, 1f)
            }, new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0f, 1f) });
            main.startColor = new ParticleSystem.MinMaxGradient(colors) { mode = ParticleSystemGradientMode.RandomColor };
            var emission = ps.emission;
            emission.rateOverTime = 38f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 40) });
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(8f, 0.4f, 26f);
            shape.randomDirectionAmount = 0.6f;
            var spin = ps.rotationOverLifetime;
            spin.enabled = true;
            spin.separateAxes = true;
            spin.x = spin.y = new ParticleSystem.MinMaxCurve(-5f, 5f);
            spin.z = new ParticleSystem.MinMaxCurve(-3f, 3f);
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.alignment = ParticleSystemRenderSpace.World;
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return ps;
        }

        private static void SaveGate(GameObject gate, string prefabName, Renderer[] lamps, ParticleSystem[] confetti)
        {
            var so = new SerializedObject(gate.AddComponent<RaceGate>());
            Fill(so, "lamps", lamps);
            Fill(so, "confetti", confetti);
            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(gate, PrefabDir + prefabName + ".prefab");
            Object.DestroyImmediate(gate);
        }
    }
}
