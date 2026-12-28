using System.Collections.Generic;
using EndlessCarDriving.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Builds the barriers beside the road and gives every pooled chunk one renderer for them:
    /// a steel W-beam guardrail on posts in open country, a concrete parapet with a steel handrail in the city and on
    /// the bridge, and the bare parapet in the tunnel. All use URP_HighwayBarrier, which draws bolts, joints and wear.
    /// </summary>
    public static class RoadsideBarrierBuilder
    {
        private const string MeshDir = "Assets/EndlessCarDriving/Meshes/Environment/";
        private const string MatPath = "Assets/EndlessCarDriving/Materials/Environment/Mat_HighwayConcreteBarrier.mat";
        private const string ObjectName = "RoadsideBarriers";
        private static readonly string[] Replaced = { "CombinedBarriers", "CombinedGuardrails", "ContouredJerseyBarrier_L", "ContouredJerseyBarrier_R", "WBeamGuardrail_L", "WBeamGuardrail_R" };

        private const float Length = 120f;   // one chunk
        private const float PostSpacing = 2f;
        private const float RailFace = 12.0f; // where the box colliders of the road begin
        private const float BeamCentre = 0.63f;

        // Material codes in vertex colour R, see URP_HighwayBarrier
        private const float Concrete = 0f, Ground = 0.25f, Wood = 0.5f, Reflector = 0.75f, Steel = 1f;

        [MenuItem("Tools/Endless Car Driving/Build Roadside Barriers")]
        public static void BuildMenu()
        {
            var runtime = Object.FindAnyObjectByType<HorizonProceduralBiomeRuntime>(FindObjectsInactive.Include);
            if (runtime == null) { Debug.LogError("No HorizonProceduralBiomeRuntime in the open scene"); return; }
            Wire(runtime, AssetDatabase.LoadAssetAtPath<Material>(MatPath));
            EditorSceneManager.MarkSceneDirty(runtime.gameObject.scene);
            AssetDatabase.SaveAssets();
        }

        public static void Wire(HorizonProceduralBiomeRuntime runtime, Material material)
        {
            Mesh rail = Save(BuildGuardrail(false), "Mesh_Road_Guardrail"), railFar = Save(BuildGuardrail(true), "Mesh_Road_GuardrailDistant");
            Mesh parapet = Save(BuildParapet(true), "Mesh_Road_Parapet"), tunnel = Save(BuildParapet(false), "Mesh_Road_ParapetTunnel");

            var so = new SerializedObject(runtime);
            so.FindProperty("guardrailMesh").objectReferenceValue = rail;
            so.FindProperty("guardrailDistantMesh").objectReferenceValue = railFar;
            so.FindProperty("parapetMesh").objectReferenceValue = parapet;
            so.FindProperty("tunnelParapetMesh").objectReferenceValue = tunnel;
            var chunks = so.FindProperty("chunkRoots");
            var filters = so.FindProperty("barrierFilters");
            filters.arraySize = chunks.arraySize;
            for (int i = 0; i < chunks.arraySize; i++)
            {
                var chunk = chunks.GetArrayElementAtIndex(i).objectReferenceValue as Transform;
                foreach (string old in Replaced)
                {
                    Transform t = chunk.Find(old);
                    if (t != null) Object.DestroyImmediate(t.gameObject);
                }
                Transform own = chunk.Find(ObjectName);
                if (own == null)
                {
                    own = new GameObject(ObjectName, typeof(MeshFilter), typeof(MeshRenderer)).transform;
                    own.SetParent(chunk, false);
                }
                var mf = own.GetComponent<MeshFilter>();
                mf.sharedMesh = parapet;
                var mr = own.GetComponent<MeshRenderer>();
                mr.sharedMaterial = material;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                filters.GetArrayElementAtIndex(i).objectReferenceValue = mf;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(runtime);
        }

        /// <summary>Loads a texture that holds numbers, not colours.</summary>
        public static Texture2D LoadLinear(string path)
        {
            if (AssetImporter.GetAtPath(path) is TextureImporter imp && (imp.sRGBTexture || imp.anisoLevel != 6))
            {
                imp.sRGBTexture = false;
                imp.wrapMode = TextureWrapMode.Repeat;
                imp.mipmapEnabled = true;
                imp.anisoLevel = 6;
                imp.maxTextureSize = 2048;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ---------------------------------------------------------------- open country

        // Cross-section of a W-beam: height above its centre and depth behind the face
        private static readonly Vector2[] Beam =
        {
            new Vector2(-0.156f, 0.060f), new Vector2(-0.122f, 0.006f), new Vector2(-0.098f, 0f), new Vector2(-0.074f, 0.008f), new Vector2(-0.030f, 0.074f),
            new Vector2(0.030f, 0.074f), new Vector2(0.074f, 0.008f), new Vector2(0.098f, 0f), new Vector2(0.122f, 0.006f), new Vector2(0.156f, 0.060f)
        };
        private static readonly Vector2[] BeamFar =
        {
            new Vector2(-0.156f, 0.050f), new Vector2(-0.098f, 0f), new Vector2(0f, 0.074f), new Vector2(0.098f, 0f), new Vector2(0.156f, 0.050f)
        };

        private static readonly Vector2[] Shoulder = { new Vector2(11.98f, 0.006f), new Vector2(12.45f, 0.03f), new Vector2(12.80f, 0.13f), new Vector2(13.10f, 0.13f), new Vector2(13.45f, -0.10f) };

        private static Mesh BuildGuardrail(bool far)
        {
            var b = new Builder();
            for (int side = -1; side <= 1; side += 2)
            {
                // The beam runs a little past the chunk, where it is bolted to the face of the next parapet
                b.Strip(far ? BeamFar : Beam, side, RailFace, BeamCentre, -0.6f, Length + 0.6f, Steel, 0.156f);

                for (int i = 0; i < Length / PostSpacing; i++)
                {
                    float z = PostSpacing * i;
                    if (far)
                    {
                        b.Plate(side, 12.08f, 12.42f, -0.1f, 0.80f, z, 0.62f, Steel);
                        continue;
                    }
                    // Wooden block, then an H-post of three plates
                    b.Box(side, 12.078f, 12.27f, 0.455f, 0.815f, z - 0.075f, z + 0.075f, Wood, 0f);
                    b.Wall(side, 12.27f, -0.1f, 0.835f, z - 0.05f, z + 0.05f, 0.85f);
                    b.Wall(side, 12.42f, -0.1f, 0.835f, z - 0.05f, z + 0.05f, 0.70f);
                    b.Plate(side, 12.27f, 12.42f, -0.1f, 0.835f, z, 0.72f, Steel);
                    // Reflector in the valley of the beam: white on the right, amber on the left
                    if (i % 6 == 2) b.Box(side, 12.015f, 12.07f, BeamCentre - 0.03f, BeamCentre + 0.03f, z + 0.93f, z + 1.0f, Reflector, side < 0 ? 1f : 0f);
                }
                // Gravel shoulder from the edge of the deck (12.0) up to the open ground, which starts at 12.7
                for (int i = 0; i + 1 < Shoulder.Length; i++) b.Floor(side, Shoulder[i].x, Shoulder[i + 1].x, Shoulder[i].y, Shoulder[i + 1].y, Ground);
            }
            return b.ToMesh();
        }

        // ---------------------------------------------------------------- city, bridge, tunnel

        // F-shape parapet, from the road over the top to the back: distance from the road's centre and height
        private static readonly Vector2[] Parapet =
        {
            new Vector2(11.92f, -0.05f), new Vector2(11.92f, 0.075f), new Vector2(12.05f, 0.255f), new Vector2(12.115f, 0.80f), new Vector2(12.14f, 0.825f),
            new Vector2(12.30f, 0.825f), new Vector2(12.325f, 0.80f), new Vector2(12.39f, 0.255f), new Vector2(12.52f, 0.075f), new Vector2(12.52f, -0.05f)
        };

        private static Mesh BuildParapet(bool handrail)
        {
            var b = new Builder();
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i + 1 < Parapet.Length; i++)
                {
                    Vector2 p = Parapet[i], q = Parapet[i + 1];
                    Vector2 n = new Vector2(p.y - q.y, q.x - p.x).normalized; // up and away from the core
                    b.Quad(new Vector3(side * p.x, p.y, 0f), new Vector3(side * q.x, q.y, 0f), new Vector3(side * q.x, q.y, Length), new Vector3(side * p.x, p.y, Length),
                        new Vector3(side * n.x, n.y, 0f), Concrete, 1f, 0f, 0f, 0f, Length, Length);
                }
                foreach (float z in new[] { 0f, Length })
                    for (int i = 0; i < Parapet.Length / 2 - 1; i++)
                    {
                        Vector2 p = Parapet[i], q = Parapet[i + 1], r = Parapet[Parapet.Length - 2 - i], s = Parapet[Parapet.Length - 1 - i];
                        b.Quad(new Vector3(side * p.x, p.y, z), new Vector3(side * q.x, q.y, z), new Vector3(side * r.x, r.y, z), new Vector3(side * s.x, s.y, z),
                            z == 0f ? Vector3.back : Vector3.forward, Concrete, 0.85f, 0f, 1.0f, 1.0f, 1.5f, 1.5f);
                    }

                for (int i = 0; i < 10; i++) // reflectors on the face, one every 12 m
                    b.Box(side, 12.07f, 12.12f, 0.66f, 0.73f, 6f + i * 12f, 6.1f + i * 12f, Reflector, side < 0 ? 1f : 0f);

                if (!handrail) continue;
                const int sides = 6;
                for (int s = 0; s < sides; s++)
                {
                    float a0 = s * Mathf.PI * 2f / sides, a1 = (s + 1) * Mathf.PI * 2f / sides;
                    Vector3 n0 = new Vector3(Mathf.Cos(a0), Mathf.Sin(a0), 0f), n1 = new Vector3(Mathf.Cos(a1), Mathf.Sin(a1), 0f);
                    Vector3 c = new Vector3(side * 12.22f, 1.03f, 0f), end = new Vector3(0f, 0f, Length);
                    b.Quad(c + n0 * 0.05f, c + n1 * 0.05f, c + n1 * 0.05f + end, c + n0 * 0.05f + end, n0, n1, Steel, 1f, 0f, 0f, 0f, Length, Length);
                }
                for (int i = 0; i < 40; i++) // posts, three metres apart, clear of the joints
                {
                    float z = 1.5f + i * 3f;
                    b.Box(side, 12.185f, 12.255f, 0.82f, 1.0f, z - 0.012f, z + 0.012f, Steel, 0f);
                    b.Box(side, 12.15f, 12.29f, 0.825f, 0.84f, z - 0.07f, z + 0.07f, Steel, 0f);
                }
            }
            return b.ToMesh();
        }

        private static Mesh Save(Mesh mesh, string name)
        {
            mesh.name = name;
            string path = MeshDir + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
            existing.Clear();
            existing.vertices = mesh.vertices;
            existing.normals = mesh.normals;
            existing.colors = mesh.colors;
            existing.uv = mesh.uv;
            existing.triangles = mesh.triangles;
            existing.RecalculateBounds();
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        private sealed class Builder
        {
            private const float NoBolts = 9f;
            private readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            private readonly List<Color> c = new List<Color>();
            private readonly List<Vector2> uv = new List<Vector2>();
            private readonly List<int> t = new List<int>();

            private int Add(Vector3 p, Vector3 nrm, Color col, Vector2 u) { v.Add(p); n.Add(nrm); c.Add(col); uv.Add(u); return v.Count - 1; }

            private void Face(int i0, int i1, int i2)
            {
                bool flip = Vector3.Dot(Vector3.Cross(v[i1] - v[i0], v[i2] - v[i0]), n[i0] + n[i1] + n[i2]) < 0f;
                t.Add(i0); t.Add(flip ? i2 : i1); t.Add(flip ? i1 : i2);
            }

            public void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 nrm, float kind, float shade, float amber, float z0, float z1, float z2, float z3) =>
                Quad(p0, p1, p2, p3, nrm, nrm, kind, shade, amber, z0, z1, z2, z3);

            // Normal n0 at the first and last corner, n1 at the two between
            public void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n0, Vector3 n1, float kind, float shade, float amber, float z0, float z1, float z2, float z3)
            {
                var col = new Color(kind, shade, amber, 1f);
                int a = Add(p0, n0, col, new Vector2(z0, NoBolts)), b = Add(p1, n1, col, new Vector2(z1, NoBolts));
                int d = Add(p2, n1, col, new Vector2(z2, NoBolts)), e = Add(p3, n0, col, new Vector2(z3, NoBolts));
                Face(a, b, d);
                Face(a, d, e);
            }

            /// <summary>A bent sheet along the road with smooth bends. Section: x height from the centre, y depth from the face.</summary>
            public void Strip(Vector2[] section, int side, float face, float centre, float z0, float z1, float kind, float halfHeight)
            {
                int first = v.Count;
                for (int i = 0; i < section.Length; i++)
                {
                    Vector2 d = section[Mathf.Min(i + 1, section.Length - 1)] - section[Mathf.Max(i - 1, 0)];
                    Vector3 nrm = new Vector3(-side * d.x, d.y, 0f).normalized; // towards the road
                    Vector3 p = new Vector3(side * (face + section[i].y), centre + section[i].x, z0);
                    var col = new Color(kind, Mathf.Lerp(1f, 0.62f, section[i].y / 0.08f) * (section[i].x < -0.12f ? 0.8f : 1f), 0f, 1f);
                    Add(p, nrm, col, new Vector2(z0, section[i].x / halfHeight));
                    Add(new Vector3(p.x, p.y, z1), nrm, col, new Vector2(z1, section[i].x / halfHeight));
                }
                for (int i = 0; i + 1 < section.Length; i++)
                {
                    int k = first + i * 2;
                    Face(k, k + 2, k + 3);
                    Face(k, k + 3, k + 1);
                }
            }

            public void Box(int side, float x0, float x1, float y0, float y1, float z0, float z1, float kind, float amber)
            {
                Vector3 P(float x, float y, float z) => new Vector3(side * x, y, z);
                Quad(P(x0, y0, z0), P(x0, y1, z0), P(x0, y1, z1), P(x0, y0, z1), new Vector3(-side, 0f, 0f), kind, 0.9f, amber, z0, z0, z1, z1);
                Quad(P(x0, y0, z0), P(x1, y0, z0), P(x1, y1, z0), P(x0, y1, z0), Vector3.back, kind, 0.85f, amber, z0, z0 + x1 - x0, z0 + x1 - x0, z0);
                Quad(P(x0, y0, z1), P(x1, y0, z1), P(x1, y1, z1), P(x0, y1, z1), Vector3.forward, kind, 0.85f, amber, z1, z1 + x1 - x0, z1 + x1 - x0, z1);
                Quad(P(x0, y1, z0), P(x1, y1, z0), P(x1, y1, z1), P(x0, y1, z1), Vector3.up, kind, 1f, amber, z0, z0, z1, z1);
            }

            /// <summary>A plate across the driving direction.</summary>
            public void Plate(int side, float x0, float x1, float y0, float y1, float z, float shade, float kind) =>
                Quad(new Vector3(side * x0, y0, z), new Vector3(side * x0, y1, z), new Vector3(side * x1, y1, z), new Vector3(side * x1, y0, z), Vector3.back, kind, shade, 0f, z, z, z + 0.15f, z + 0.15f);

            /// <summary>A plate along the driving direction.</summary>
            public void Wall(int side, float x, float y0, float y1, float z0, float z1, float shade) =>
                Quad(new Vector3(side * x, y0, z0), new Vector3(side * x, y1, z0), new Vector3(side * x, y1, z1), new Vector3(side * x, y0, z1), new Vector3(-side, 0f, 0f), Steel, shade, 0f, z0, z0, z1, z1);

            public void Floor(int side, float x0, float x1, float y0, float y1, float kind) =>
                Quad(new Vector3(side * x0, y0, 0f), new Vector3(side * x1, y1, 0f), new Vector3(side * x1, y1, Length), new Vector3(side * x0, y0, Length), Vector3.up, kind, 1f, 0f, 0f, 0f, Length, Length);

            public Mesh ToMesh()
            {
                var m = new Mesh();
                m.SetVertices(v);
                m.SetNormals(n);
                m.SetColors(c);
                m.SetUVs(0, uv);
                m.SetTriangles(t, 0);
                m.RecalculateBounds();
                return m;
            }
        }
    }
}
