using System.Collections.Generic;
using EndlessCarDriving.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Kind = EndlessCarDriving.Environment.HorizonProceduralBiomeRuntime.ScenicKind;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Builds the light roadside props of the palm coast, the redwoods and the high desert, and assigns them to the
    /// biome runtime: redwood trunks, utility poles with sagging wires, log piles, Joshua trees and a Ferris wheel.
    /// </summary>
    public static class ScenicPropsBuilder
    {
        private const string MeshDir = "Assets/EndlessCarDriving/Meshes/Environment/";
        private const string TexDir = "Assets/EndlessCarDriving/Textures/Environment/";
        private const string PalmDir = "Assets/EndlessCarDriving/Models/CoconutPalm/";
        private const string MatDir = "Assets/EndlessCarDriving/Materials/Environment/";
        private const float PoleSpacing = 40f; // same as HorizonProceduralBiomeRuntime.PoleSpacing

        [MenuItem("Tools/Endless Car Driving/Build Scenic Props")]
        public static void BuildMenu()
        {
            var runtime = Object.FindAnyObjectByType<HorizonProceduralBiomeRuntime>(FindObjectsInactive.Include);
            if (runtime == null) { Debug.LogError("No HorizonProceduralBiomeRuntime in the open scene"); return; }
            Wire(runtime);
            EditorSceneManager.MarkSceneDirty(runtime.gameObject.scene);
            AssetDatabase.SaveAssets();
        }

        public static void Wire(HorizonProceduralBiomeRuntime runtime)
        {
            Material painted = CopyMaterial("Mat_Env_DesertFlora.mat", "Mat_Env_ScenicProps.mat", Color.white);
            painted.SetFloat("_WindStrength", 0f);
            painted.SetFloat("_SubsurfaceStrength", 0f);
            painted.SetFloat("_Smoothness", 0.12f);
            Material redwood = CopyMaterial("Mat_Env_PineBark.mat", "Mat_Env_RedwoodBark.mat", new Color(1.0f, 0.80f, 0.68f));

            var so = new SerializedObject(runtime);
            // Coconut palms: reduced from a downloaded model, see Models/CoconutPalm/CREDITS.txt
            Material fronds = CopyMaterial("Mat_Env_PalmFronds.mat", "Mat_Env_ScenicPalmFronds.mat", new Color(1.18f, 1.20f, 1.0f));
            fronds.SetTexture("_BaseMap", PalmTexture("T_CoconutPalm_Frond_Albedo", false, true));
            fronds.SetTexture("_BumpMap", PalmTexture("T_CoconutPalm_Frond_Normal", true, false));
            fronds.SetFloat("_CanopySmoothness", 0.30f);
            fronds.SetFloat("_WindStrength", 0.045f);
            Material palmBark = CopyMaterial("Mat_Env_PalmBark.mat", "Mat_Env_CoconutPalmBark.mat", Color.white);
            palmBark.SetTexture("_BaseMap", PalmTexture("T_CoconutPalm_Bark_Albedo", false, false));
            palmBark.SetTexture("_BumpMap", PalmTexture("T_CoconutPalm_Bark_Normal", true, false));
            palmBark.SetFloat("_BumpScale", 1.0f);
            Material[] palmMats = { palmBark, fronds };
            var firs = so.FindProperty("firTreeMeshes");
            var fir = firs.GetArrayElementAtIndex(1).objectReferenceValue as Mesh;
            var light = so.FindProperty("tree1Meshes").GetArrayElementAtIndex(0).objectReferenceValue as Mesh;

            var props = so.FindProperty("scenicProps");
            props.arraySize = (int)Kind.Count;
            Set(props, Kind.Palm, PalmMesh("CoconutPalm_Tall"), palmMats, 1);
            Set(props, Kind.PalmLeaning, PalmMesh("CoconutPalm_Leaning"), palmMats, 1);
            Set(props, Kind.PalmFar, PalmMesh("CoconutPalm_Tall_Far"), palmMats, 5);
            Set(props, Kind.PalmLeaningFar, PalmMesh("CoconutPalm_Leaning_Far"), palmMats, 5);
            Set(props, Kind.RedwoodTrunk, Save(BuildRedwoodTrunk(), "Mesh_Scenic_RedwoodTrunk"), new[] { redwood }, 5);
            Set(props, Kind.RedwoodCrown, fir, Materials(so, "firTreeMaterials"), 1);
            Set(props, Kind.RedwoodCrownFar, light, Materials(so, "tree1Materials"), 5);
            Set(props, Kind.UtilityPole, Save(BuildUtilityPole(), "Mesh_Scenic_UtilityPole"), new[] { painted }, 5);
            Set(props, Kind.LogPile, Save(BuildLogPile(), "Mesh_Scenic_LogPile"), new[] { LogMaterial("LogBark", Color.white, 1.2f, 0.12f), LogMaterial("LogEnd", new Color(1.38f, 1.26f, 1.10f), 1.0f, 0.10f) }, 3);
            Set(props, Kind.JoshuaTree, Save(BuildJoshuaTree(), "Mesh_Scenic_JoshuaTree"), new[] { painted }, 3);
            Set(props, Kind.FerrisWheel, Save(BuildFerrisWheel(), "Mesh_Scenic_FerrisWheel"), new[] { painted }, 9);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(runtime);
        }

        private static Mesh PalmMesh(string name)
        {
            string path = PalmDir + name + ".obj";
            var imp = (ModelImporter)AssetImporter.GetAtPath(path);
            if (imp.materialImportMode != ModelImporterMaterialImportMode.ImportStandard || imp.importTangents != ModelImporterTangents.CalculateMikk)
            {
                imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; // without materials bark and fronds become one submesh
                imp.importNormals = ModelImporterNormals.Import;
                imp.importTangents = ModelImporterTangents.CalculateMikk;
                imp.SaveAndReimport();
            }
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(path))
                if (o is Mesh m) return m;
            return null;
        }

        private static Material LogMaterial(string name, Color tint, float relief, float sheen)
        {
            string path = MatDir + "Mat_Env_" + name + ".mat";
            var shader = Shader.Find("EndlessCarDriving/URP_CutLog");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = shader;
            mat.SetTexture("_BaseMap", ImportTexture(TexDir + "T_" + name + "_Albedo.png", false, false, 2048));
            mat.SetTexture("_BumpMap", ImportTexture(TexDir + "T_" + name + "_Normal.png", true, false, 2048));
            mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_BumpScale", relief);
            mat.SetFloat("_Smoothness", sheen);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Texture2D PalmTexture(string name, bool normal, bool cutout) => ImportTexture(PalmDir + name + ".png", normal, cutout, 1024);

        private static Texture2D ImportTexture(string path, bool normal, bool cutout, int maxSize)
        {
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (imp.textureType != type || imp.mipMapsPreserveCoverage != cutout || imp.anisoLevel != 4)
            {
                imp.textureType = type;
                imp.mipMapsPreserveCoverage = cutout; // leaves stay full in the distance
                imp.alphaTestReferenceValue = 0.34f;
                imp.alphaIsTransparency = cutout;
                imp.anisoLevel = 4;
                imp.maxTextureSize = maxSize;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static void Set(SerializedProperty props, Kind kind, Mesh mesh, Material[] mats, int slotsAhead)
        {
            var p = props.GetArrayElementAtIndex((int)kind);
            p.FindPropertyRelative("mesh").objectReferenceValue = mesh;
            p.FindPropertyRelative("slotsAhead").intValue = slotsAhead;
            var m = p.FindPropertyRelative("materials");
            m.arraySize = mats.Length;
            for (int i = 0; i < mats.Length; i++) m.GetArrayElementAtIndex(i).objectReferenceValue = mats[i];
        }

        private static Material[] Materials(SerializedObject so, string name)
        {
            var p = so.FindProperty(name);
            var mats = new Material[p.arraySize];
            for (int i = 0; i < mats.Length; i++) mats[i] = p.GetArrayElementAtIndex(i).objectReferenceValue as Material;
            return mats;
        }

        private static Material CopyMaterial(string from, string to, Color tint)
        {
            var src = AssetDatabase.LoadAssetAtPath<Material>(MatDir + from);
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatDir + to);
            if (mat == null) { mat = new Material(src); AssetDatabase.CreateAsset(mat, MatDir + to); }
            else { mat.shader = src.shader; mat.CopyPropertiesFromMaterial(src); }
            mat.SetColor("_BaseColor", tint);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Mesh Save(Mesh mesh, string name)
        {
            mesh.name = name;
            string path = MeshDir + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
            // Not CopySerialized: that leaves the old geometry on the GPU until the Editor restarts
            existing.Clear();
            existing.indexFormat = mesh.indexFormat;
            existing.vertices = mesh.vertices;
            existing.normals = mesh.normals;
            existing.tangents = mesh.tangents;
            existing.colors = mesh.colors;
            existing.uv = mesh.uv;
            existing.subMeshCount = mesh.subMeshCount;
            for (int i = 0; i < mesh.subMeshCount; i++) existing.SetTriangles(mesh.GetTriangles(i), i);
            existing.RecalculateBounds();
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        // ---------------------------------------------------------------- props

        private static Mesh BuildRedwoodTrunk()
        {
            var b = new Builder();
            // Flared, fluted base; the crown is a separate mesh that starts at 13 m
            float[] y = { -1.2f, 0f, 0.9f, 2.6f, 6f, 12f, 20f, 29f };
            float[] r = { 2.45f, 2.05f, 1.66f, 1.38f, 1.22f, 1.06f, 0.78f, 0.34f };
            const int sides = 14;
            for (int i = 0; i + 1 < y.Length; i++)
                for (int s = 0; s < sides; s++)
                {
                    Vector3 P(int k, int q, out Vector3 n, out Vector2 uv)
                    {
                        float a = q * Mathf.PI * 2f / sides;
                        float flute = 1f + 0.10f * Mathf.Sin(a * 5f + 0.6f) * Mathf.Clamp01(1.4f - y[k] * 0.10f);
                        n = new Vector3(Mathf.Cos(a), 0.05f, Mathf.Sin(a)).normalized;
                        uv = new Vector2(q * 4f / sides, y[k] * 0.28f);
                        return new Vector3(Mathf.Cos(a) * r[k] * flute, y[k], Mathf.Sin(a) * r[k] * flute);
                    }
                    Vector3 p0 = P(i, s, out var n0, out var u0), p1 = P(i, s + 1, out var n1, out var u1);
                    Vector3 p2 = P(i + 1, s + 1, out var n2, out var u2), p3 = P(i + 1, s, out var n3, out var u3);
                    Color lo = Color.white * Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(y[i] / 5f)), hi = Color.white * Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(y[i + 1] / 5f));
                    lo.a = hi.a = 0f;
                    b.Quad(p0, p1, p2, p3, n0, n1, n2, n3, lo, lo, hi, hi, u0, u1, u2, u3);
                }
            return b.ToMesh();
        }

        private static Mesh BuildUtilityPole()
        {
            var b = new Builder();
            Color wood = Rgb(0.20f, 0.145f, 0.10f), dark = Rgb(0.12f, 0.09f, 0.07f), wire = Rgb(0.035f, 0.035f, 0.04f), glass = Rgb(0.32f, 0.38f, 0.38f);
            b.Tube(new Vector3(0f, -3f, 0f), new Vector3(0f, 11f, 0f), 0.17f, 0.12f, 8, wood, wood, true);
            b.Box(new Vector3(0f, 10.2f, 0.13f), new Vector3(2.7f, 0.14f, 0.12f), dark);
            b.Box(new Vector3(0f, 8.9f, 0.13f), new Vector3(1.7f, 0.12f, 0.10f), dark);
            b.Tube(new Vector3(0.42f, 7.5f, 0f), new Vector3(0.42f, 8.4f, 0f), 0.23f, 0.23f, 8, Rgb(0.30f, 0.32f, 0.33f), Rgb(0.36f, 0.38f, 0.39f), true);
            foreach (Vector3 at in new[] { new Vector3(-1.2f, 10.27f, 0.13f), new Vector3(0.75f, 10.27f, 0.13f), new Vector3(1.2f, 10.27f, 0.13f), new Vector3(-0.7f, 8.96f, 0.13f) })
            {
                b.Tube(at, at + Vector3.up * 0.18f, 0.06f, 0.04f, 5, glass, glass, true);
                Vector3 from = at + Vector3.up * 0.18f;
                const int steps = 7;
                for (int i = 0; i < steps; i++)
                {
                    // Three-sided wires stay visible from every angle at six triangles a piece
                    float t0 = i / (float)steps, t1 = (i + 1) / (float)steps;
                    b.Tube(from + new Vector3(0f, -4f * 0.85f * t0 * (1f - t0), PoleSpacing * t0), from + new Vector3(0f, -4f * 0.85f * t1 * (1f - t1), PoleSpacing * t1), 0.022f, 0.022f, 3, wire, wire, false);
                }
            }
            return b.ToMesh();
        }

        private static Mesh BuildLogPile()
        {
            // Fresh redwood logs, stacked on two bearers. Submesh 0 is bark, 1 the cut ends (four different ones in the texture).
            var b = new Builder();
            var rng = new System.Random(5);
            float R(float lo, float hi) => Mathf.Lerp(lo, hi, (float)rng.NextDouble());
            const float r = 0.52f, bed = 0.20f;
            var centres = new List<Vector2>();
            for (int row = 0; row < 4; row++)
                for (int i = 0; i < 5 - row; i++) centres.Add(new Vector2((i - (4 - row) * 0.5f) * r * 2.04f, bed + r * 0.95f + row * r * 1.74f));

            for (int i = 0; i < centres.Count; i++)
            {
                float shift = R(-0.45f, 0.45f), half = R(4.95f, 5.35f), tone = R(0.80f, 1.12f);
                AddLog(b, rng, centres, i, centres[i], Quaternion.identity, new Vector3(0f, 0f, shift), half, r * R(0.92f, 1.02f), tone, 16, 5, i % 4, rng.Next(2, 5));
            }
            foreach (float z in new[] { -3.3f, 3.3f })
                AddLog(b, rng, null, 0, new Vector2(0f, 0.07f), Quaternion.Euler(0f, 90f + R(-3f, 3f), 0f), new Vector3(0f, 0f, z), 3.05f, 0.15f, 0.62f, 8, 2, z < 0f ? 0 : 2, 0);

            // Trodden bark under the pile, deep in its shade. The ragged edge sinks into the ground.
            b.Sub = 0;
            const int nx = 10, nz = 14;
            int first = b.Count;
            for (int k = 0; k <= nz; k++)
                for (int i = 0; i <= nx; i++)
                {
                    float px = Mathf.Lerp(-3.7f, 3.7f, i / (float)nx), pz = Mathf.Lerp(-6.2f, 6.2f, k / (float)nz);
                    float edge = Mathf.Max(Mathf.Abs(px) / 3.7f, Mathf.Abs(pz) / 6.2f), fall = Mathf.InverseLerp(0.66f, 1f, edge);
                    float shade = Mathf.Lerp(0.30f, 0.62f, fall);
                    b.Add(new Vector3(px, 0.11f - 0.55f * fall * fall + (edge < 0.99f ? R(-0.05f, 0.05f) : 0f), pz), Vector3.up, Rgb(shade, shade, shade * 0.95f), new Vector2(pz / 3.3f, px / 6.6f));
                }
            for (int k = 0; k < nz; k++)
                for (int i = 0; i < nx; i++)
                {
                    int q = first + k * (nx + 1) + i;
                    b.Face(q, q + 1, q + nx + 2);
                    b.Face(q, q + nx + 2, q + nx + 1);
                }
            return b.ToMesh();
        }

        // A log along z (before turn): wider at the butt, a little bent and lumpy, with sawn-off branch stubs
        private static void AddLog(Builder b, System.Random rng, List<Vector2> pile, int self, Vector2 at, Quaternion turn, Vector3 offset, float half, float radius, float tone, int sides, int rings, int cut, int stubs)
        {
            float R(float lo, float hi) => Mathf.Lerp(lo, hi, (float)rng.NextDouble());
            float butt = rng.Next(0, 2) == 0 ? -1f : 1f, ph0 = R(0f, 6.28f), ph1 = R(0f, 6.28f), bend = R(0.01f, 0.05f), u0 = R(0f, 1f), v0 = R(0f, 1f);
            Vector3 origin = new Vector3(at.x, at.y, 0f) + offset;

            float Radius(float a, float t) // t -1..1 along the log
            {
                float s = t * butt, flare = Mathf.Clamp01((s - 0.72f) / 0.28f);
                return radius * (1f + 0.035f * s + 0.05f * flare * flare + 0.022f * Mathf.Sin(2f * a + ph0 + t) + 0.016f * Mathf.Sin(3f * a + ph1 - 1.7f * t));
            }
            Vector3 Point(float a, float t, float lift) =>
                origin + turn * new Vector3(Mathf.Cos(a) * (Radius(a, t) + lift) + bend * (1f - t * t) * Mathf.Cos(ph0), Mathf.Sin(a) * (Radius(a, t) + lift) + bend * (1f - t * t) * Mathf.Sin(ph0), t * half);
            // Dark where the log faces its neighbours or the ground
            float Open(float a)
            {
                Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                float open = 1f - 0.45f * Mathf.Clamp01(-d.y) * Mathf.Clamp01(1.6f - at.y);
                for (int i = 0; pile != null && i < pile.Count; i++)
                {
                    Vector2 to = pile[i] - at;
                    if (i == self || to.magnitude > radius * 2.5f) continue;
                    open *= 1f - 0.72f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 0.98f, Vector2.Dot(d, to.normalized)));
                }
                return open;
            }
            Color Shade(float k) => Rgb(k, k, k);

            b.Sub = 0;
            int first = b.Count;
            float around = Mathf.Max(0.25f, Mathf.Round(radius / 0.52f * 4f) / 4f);
            for (int k = 0; k <= rings; k++)
                for (int q = 0; q <= sides; q++)
                {
                    float a = q * Mathf.PI * 2f / sides, t = k * 2f / rings - 1f;
                    b.Add(Point(a, t, 0f), turn * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f), Shade(tone * Open(a)), new Vector2(u0 + around * q / sides, v0 + t * half / 6.6f));
                }
            for (int k = 0; k < rings; k++)
                for (int q = 0; q < sides; q++)
                {
                    int i = first + k * (sides + 1) + q;
                    b.Face(i, i + 1, i + sides + 2);
                    b.Face(i, i + sides + 2, i + sides + 1);
                }

            // The rim of the texture's disc is bark, so it closes with the sides
            void Cap(Vector3 centre, System.Func<float, Vector3> rim, Vector3 nrm, int variant, float shade, int n, float spin)
            {
                b.Sub = 1;
                Vector2 cell = new Vector2(0.25f + 0.5f * (variant % 2), 0.25f + 0.5f * (variant / 2));
                int mid = b.Add(centre, nrm, Shade(shade), cell);
                for (int q = 0; q <= n; q++)
                {
                    float a = q * Mathf.PI * 2f / n;
                    b.Add(rim(a), nrm, Shade(shade * 0.94f), cell + new Vector2(Mathf.Cos(a + spin), Mathf.Sin(a + spin)) * 0.243f);
                }
                for (int q = 0; q < n; q++) b.Face(mid, mid + 1 + q, mid + 2 + q);
            }
            for (int e = -1; e <= 1; e += 2)
            {
                Vector3 c = Vector3.zero;
                for (int q = 0; q < sides; q++) c += Point(q * Mathf.PI * 2f / sides, e, 0f) / sides;
                float end = e;
                Cap(c, a => Point(a, end, 0f), turn * new Vector3(0f, 0f, e), (cut + (e > 0 ? 1 : 0)) % 4, 0.93f + 0.12f * (tone - 0.8f), sides, R(0f, 6.28f));
            }

            for (int tries = 0, made = 0; made < stubs && tries < 24; tries++)
            {
                float a = R(0f, 6.28f), t = R(-0.85f, 0.85f), size = R(0.045f, 0.085f);
                if (Open(a) < 0.86f) continue; // only where there is room
                made++;
                Vector3 nrm = turn * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f), along = turn * Vector3.forward, side = Vector3.Cross(nrm, along);
                Vector3 root = Point(a, t, -0.03f), top = Point(a, t, R(0.03f, 0.09f));
                b.Sub = 0;
                const int n = 7;
                int f = b.Count;
                for (int q = 0; q <= n; q++)
                {
                    float w = q * Mathf.PI * 2f / n;
                    Vector3 d = along * Mathf.Cos(w) + side * Mathf.Sin(w);
                    b.Add(root + d * size * 1.45f, (d + nrm * 0.6f).normalized, Shade(tone * 0.6f), new Vector2(u0 + q * 0.03f, v0));
                    b.Add(top + d * size, d, Shade(tone * 0.9f), new Vector2(u0 + q * 0.03f, v0 + 0.02f));
                }
                for (int q = 0; q < n; q++) { int i = f + q * 2; b.Face(i, i + 1, i + 3); b.Face(i, i + 3, i + 2); }
                Cap(top, w => top + (along * Mathf.Cos(w) + side * Mathf.Sin(w)) * size, nrm, 0, 0.88f, n, 0f);
            }
        }

        private static Mesh BuildJoshuaTree()
        {
            var b = new Builder();
            var rng = new System.Random(21);
            Color bark = Rgb(0.27f, 0.215f, 0.16f), shag = Rgb(0.38f, 0.32f, 0.21f);
            void Branch(Vector3 from, Vector3 dir, float len, float rad, int level)
            {
                Vector3 mid = from + dir * len * 0.5f, end = mid + (dir + Vector3.up * 0.45f).normalized * len * 0.5f;
                b.Tube(from, mid, rad, rad * 0.88f, 7, bark, bark, false);
                b.Tube(mid, end, rad * 0.88f, rad * 0.80f, 7, bark, shag, false);
                if (level == 0)
                {
                    for (int i = 0; i < 44; i++)
                    {
                        // Dagger leaves in a ball around the branch end
                        float up = 1f - 1.55f * (i + 0.5f) / 44f, a = i * 2.39996f;
                        Vector3 d = new Vector3(Mathf.Cos(a) * Mathf.Sqrt(1f - up * up * 0.98f), up, Mathf.Sin(a) * Mathf.Sqrt(1f - up * up * 0.98f)).normalized;
                        Vector3 side = Vector3.Cross(d, Mathf.Abs(d.y) > 0.9f ? Vector3.right : Vector3.up).normalized * 0.13f;
                        Color root = Rgb(0.10f, 0.14f, 0.07f), tip = up < -0.1f ? Rgb(0.30f, 0.25f, 0.14f) : Rgb(0.20f, 0.29f, 0.12f);
                        Vector3 at = Vector3.Lerp(end, mid, (i % 4) * 0.22f);
                        b.Tri(at - side, at + side, at + d * 0.92f, d, d, d, root, root, tip);
                    }
                    return;
                }
                int forks = level == 2 ? 3 : 2;
                float turn = (float)rng.NextDouble() * Mathf.PI * 2f;
                for (int f = 0; f < forks; f++)
                {
                    float a = turn + f * Mathf.PI * 2f / forks + (float)(rng.NextDouble() - 0.5) * 0.7f;
                    Vector3 d = new Vector3(Mathf.Cos(a), 0.55f + 0.4f * (float)rng.NextDouble(), Mathf.Sin(a)).normalized;
                    Branch(end, d, len * (0.56f + 0.16f * (float)rng.NextDouble()), rad * 0.74f, level - 1);
                }
            }
            Branch(new Vector3(0f, -0.3f, 0f), new Vector3(0.06f, 1f, 0.03f).normalized, 2.3f, 0.27f, 2);
            return b.ToMesh();
        }

        private static Mesh BuildFerrisWheel()
        {
            var b = new Builder();
            Color white = Rgb(0.80f, 0.80f, 0.78f), red = Rgb(0.62f, 0.10f, 0.08f), deck = Rgb(0.30f, 0.24f, 0.18f);
            Color[] cabins = { Rgb(0.75f, 0.16f, 0.12f), Rgb(0.88f, 0.62f, 0.12f), Rgb(0.12f, 0.36f, 0.62f), Rgb(0.16f, 0.50f, 0.34f) };
            const float R = 17f, hub = 20.5f;
            const int spokes = 20;
            // The wheel faces down the road; its deck stands on piles
            b.Box(new Vector3(0f, 0.6f, 0f), new Vector3(26f, 0.5f, 13f), deck);
            for (int x = -2; x <= 2; x++)
                for (int z = -1; z <= 1; z++)
                    b.Tube(new Vector3(x * 5.6f, -9f, z * 5.4f), new Vector3(x * 5.6f, 0.5f, z * 5.4f), 0.3f, 0.3f, 6, deck, deck, false);
            foreach (float z in new[] { -2.2f, 2.2f })
            {
                foreach (float x in new[] { -8f, 8f }) b.Tube(new Vector3(x, 0.8f, z * 1.9f), new Vector3(0f, hub, z), 0.36f, 0.26f, 8, white, white, false);
                for (int i = 0; i < spokes; i++)
                {
                    float a0 = i * Mathf.PI * 2f / spokes, a1 = (i + 1) * Mathf.PI * 2f / spokes;
                    Vector3 p0 = new Vector3(Mathf.Cos(a0) * R, hub + Mathf.Sin(a0) * R, z * 0.62f), p1 = new Vector3(Mathf.Cos(a1) * R, hub + Mathf.Sin(a1) * R, z * 0.62f);
                    Vector3 c = new Vector3(0f, hub, z * 0.62f);
                    b.Tube(p0, p1, 0.15f, 0.15f, 5, red, red, false);
                    b.Tube(Vector3.Lerp(c, p0, 0.86f), Vector3.Lerp(c, p1, 0.86f), 0.08f, 0.08f, 4, white, white, false);
                    b.Tube(c, p0, 0.09f, 0.07f, 4, white, white, false);
                }
            }
            b.Tube(new Vector3(0f, hub, -3f), new Vector3(0f, hub, 3f), 0.9f, 0.9f, 12, red, red, true);
            for (int i = 0; i < spokes; i++)
            {
                float a = i * Mathf.PI * 2f / spokes;
                Vector3 p = new Vector3(Mathf.Cos(a) * R, hub + Mathf.Sin(a) * R, 0f);
                b.Tube(p + Vector3.back * 1.4f, p + Vector3.forward * 1.4f, 0.07f, 0.07f, 4, white, white, false);
                b.Box(p + Vector3.down * 1.55f, new Vector3(1.7f, 1.0f, 1.8f), cabins[i % 4]);
                b.Box(p + Vector3.down * 0.35f, new Vector3(1.9f, 0.14f, 2.0f), white);
                b.Box(p + Vector3.down * 0.75f, new Vector3(0.12f, 0.8f, 1.5f), white);
            }
            return b.ToMesh();
        }

        // Alpha 0: no wind
        private static Color Rgb(float r, float g, float b) => new Color(r, g, b, 0f);

        private sealed class Builder
        {
            private readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            private readonly List<Color> c = new List<Color>();
            private readonly List<Vector2> uv = new List<Vector2>();
            private readonly List<int>[] tris = { new List<int>(), new List<int>() };
            private List<int> t => tris[Sub];

            public int Sub; // submesh that new faces go to
            public int Count => v.Count;

            public int Add(Vector3 p, Vector3 nrm, Color col, Vector2 u) { v.Add(p); n.Add(nrm); c.Add(col); uv.Add(u); return v.Count - 1; }

            // Winding always follows the given normals
            public void Face(int i0, int i1, int i2)
            {
                bool flip = Vector3.Dot(Vector3.Cross(v[i1] - v[i0], v[i2] - v[i0]), n[i0] + n[i1] + n[i2]) < 0f;
                t.Add(i0); t.Add(flip ? i2 : i1); t.Add(flip ? i1 : i2);
            }

            public void Tri(Vector3 a, Vector3 b, Vector3 d, Vector3 na, Vector3 nb, Vector3 nd, Color ca, Color cb, Color cd) =>
                Face(Add(a, na, ca, Vector2.zero), Add(b, nb, cb, Vector2.right), Add(d, nd, cd, Vector2.up));

            public void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n0, Vector3 n1, Vector3 n2, Vector3 n3, Color c0, Color c1, Color c2, Color c3, Vector2 u0, Vector2 u1, Vector2 u2, Vector2 u3)
            {
                int a = Add(p0, n0, c0, u0), b = Add(p1, n1, c1, u1), d = Add(p2, n2, c2, u2), e = Add(p3, n3, c3, u3);
                Face(a, b, d);
                Face(a, d, e);
            }

            public void Tube(Vector3 from, Vector3 to, float r0, float r1, int sides, Color c0, Color c1, bool cap)
            {
                Vector3 axis = (to - from).normalized;
                Vector3 x = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.right : Vector3.up).normalized, y = Vector3.Cross(axis, x);
                int first = v.Count;
                for (int s = 0; s <= sides; s++)
                {
                    float a = s * Mathf.PI * 2f / sides;
                    Vector3 d = x * Mathf.Cos(a) + y * Mathf.Sin(a);
                    Add(from + d * r0, d, c0, new Vector2(s / (float)sides, 0f));
                    Add(to + d * r1, d, c1, new Vector2(s / (float)sides, 1f));
                }
                for (int s = 0; s < sides; s++)
                {
                    int i = first + s * 2;
                    Face(i, i + 1, i + 3);
                    Face(i, i + 3, i + 2);
                }
                if (cap) Disc(to, axis, r1, sides, c1, c1);
            }

            public void Disc(Vector3 center, Vector3 axis, float r, int sides, Color inner, Color rim)
            {
                Vector3 x = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.right : Vector3.up).normalized, y = Vector3.Cross(axis, x);
                int mid = Add(center, axis, inner, Vector2.one * 0.5f);
                for (int s = 0; s <= sides; s++)
                {
                    float a = s * Mathf.PI * 2f / sides;
                    Add(center + (x * Mathf.Cos(a) + y * Mathf.Sin(a)) * r, axis, rim, Vector2.zero);
                }
                for (int s = 0; s < sides; s++) Face(mid, mid + 1 + s, mid + 2 + s);
            }

            public void Box(Vector3 center, Vector3 size, Color col)
            {
                Vector3 h = size * 0.5f;
                foreach (Vector3 d in new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back })
                {
                    Vector3 a = new Vector3(d.y, d.z, d.x), b = Vector3.Cross(d, a);
                    Vector3 o = center + Vector3.Scale(d, h), p = Vector3.Scale(a, h), q = Vector3.Scale(b, h);
                    Quad(o - p - q, o + p - q, o + p + q, o - p + q, d, d, d, d, col, col, col, col, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
                }
            }

            public Mesh ToMesh()
            {
                var m = new Mesh { indexFormat = v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
                m.SetVertices(v);
                m.SetNormals(n);
                m.SetColors(c);
                m.SetUVs(0, uv);
                m.subMeshCount = tris[1].Count > 0 ? 2 : 1;
                for (int i = 0; i < m.subMeshCount; i++) m.SetTriangles(tris[i], i);
                m.RecalculateTangents();
                m.RecalculateBounds();
                return m;
            }
        }
    }
}
