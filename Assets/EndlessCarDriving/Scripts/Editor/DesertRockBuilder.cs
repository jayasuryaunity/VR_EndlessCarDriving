#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Shapes the desert buttes, the sandstone arch and the boulders. The mesh assets are refilled in place, so the scene
    /// keeps its references. Vertex colour: r = bare rock (0 = sand), a = shade.
    /// Buttes and arch carry three submeshes that share the vertices: 0 = full, 1 = lighter, 2 = far away.
    /// </summary>
    public static class DesertRockBuilder
    {
        private const string MeshDir = "Assets/EndlessCarDriving/Meshes/Environment";

        // Butte rings from the foot up: rubble slope, cliff, rounded rim, flat top
        private const int Sides = 72;
        private const int TalusRings = 7;
        private const int CliffRings = 14;
        private const int RimRings = 4;
        private const int TopRings = 3;
        private const int RingCount = TalusRings + CliffRings + RimRings + TopRings;
        private const float ButteHeight = 2.2f;
        private const float RimSize = 0.12f;

        // Rings and arch steps kept by the two lighter versions
        private static readonly int[][] ButteLodRings = { new[] { 0, 2, 4, 7, 9, 11, 13, 15, 17, 19, 21, 23, 25 }, new[] { 0, 3, 7, 12, 17, 21, 24 } };
        private static readonly int[] ButteLodSideStep = { 2, 3 };
        private static readonly int2[] ArchLodSteps = { new int2(2, 2), new int2(4, 3) };

        private static readonly float2[] ButteRadius = { new float2(1.00f, 0.86f), new float2(1.15f, 0.92f), new float2(0.88f, 1.05f), new float2(1.25f, 0.84f) };

        [MenuItem("Tools/Endless Car Driving/Rebuild Desert Rocks")]
        public static void RebuildAll()
        {
            for (int i = 0; i < 4; i++) BuildButte(i);
            BuildArch();
            for (int i = 0; i < 4; i++) SmoothBoulder(i);
            AssetDatabase.SaveAssets();
        }

        // ---------------------------------------------------------------- buttes

        public static Mesh BuildButte(int variant)
        {
            float seed = 17.3f + variant * 31.7f;
            float2 radius = ButteRadius[variant];
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color>();
            var tris = new List<int>();

            for (int r = 0; r < RingCount; r++)
            {
                for (int s = 0; s < Sides; s++)
                {
                    float a = s * 2f * math.PI / Sides;
                    const float Da = math.PI / Sides;
                    float3 p = ButtePoint(a, r, radius, seed, out float shade, out float rock);
                    float3 around = ButtePoint(a + Da, r, radius, seed, out _, out _) - ButtePoint(a - Da, r, radius, seed, out _, out _);
                    float3 up = ButtePoint(a, r + 0.5f, radius, seed, out _, out _) - ButtePoint(a, math.max(0f, r - 0.5f), radius, seed, out _, out _);
                    verts.Add(p);
                    norms.Add(math.normalizesafe(math.cross(up, around), new float3(0f, 1f, 0f)));
                    cols.Add(new Color(rock, 0.5f, 0f, shade));
                }
            }
            verts.Add(ButtePoint(0f, RingCount, radius, seed, out _, out _));
            norms.Add(Vector3.up);
            cols.Add(new Color(0.75f, 0.5f, 0f, 1f));

            for (int s = 0; s < Sides; s++)
            {
                int n = (s + 1) % Sides;
                for (int r = 0; r < RingCount - 1; r++)
                {
                    int a = r * Sides + s, b = a + Sides, c = b - s + n, d = a - s + n;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(a); tris.Add(c); tris.Add(d);
                }
                tris.Add((RingCount - 1) * Sides + s); tris.Add(RingCount * Sides); tris.Add((RingCount - 1) * Sides + n);
            }
            var lods = new List<int>[2];
            for (int l = 0; l < 2; l++) lods[l] = ButteLod(ButteLodRings[l], ButteLodSideStep[l]);
            return Store($"Mesh_Prop_Mesa_{variant}", verts, norms, cols, tris, lods);
        }

        private static List<int> ButteLod(int[] rings, int step)
        {
            var tris = new List<int>();
            for (int s = 0; s < Sides; s += step)
            {
                int n = (s + step) % Sides;
                for (int k = 0; k < rings.Length - 1; k++)
                {
                    int low = rings[k] * Sides, high = rings[k + 1] * Sides;
                    tris.Add(low + s); tris.Add(high + s); tris.Add(high + n);
                    tris.Add(low + s); tris.Add(high + n); tris.Add(low + n);
                }
                int rim = rings[rings.Length - 1] * Sides;
                tris.Add(rim + s); tris.Add(RingCount * Sides); tris.Add(rim + n);
            }
            return tris;
        }

        // Surface of a butte about 1 unit wide and 2.2 high. ring may be fractional; RingCount is the middle of the top.
        private static float3 ButtePoint(float angle, float ring, float2 radius, float seed, out float shade, out float rock)
        {
            math.sincos(angle, out float sn, out float cs);
            float Around(float frequency, float y) => noise.snoise(new float3(cs * frequency, sn * frequency, y) + seed);

            float outline = 1f + 0.15f * Around(0.8f, 0f) + 0.07f * Around(1.9f, 5f);
            float foot = 0.31f + 0.07f * Around(1.3f, 9f); // where the rubble ends and the cliff begins
            float crown = 0.07f * Around(1.1f, 13f);

            float cliffStart = TalusRings, rimStart = TalusRings + CliffRings, topStart = rimStart + RimRings;
            float t = ring < cliffStart ? foot * ring / cliffStart
                    : math.lerp(foot, 1f - RimSize / ButteHeight, math.saturate((ring - cliffStart) / CliffRings));

            // Cliff: tapers a little, steps back at a softer bed, and hard beds stand out as ledges
            float width = math.lerp(0.90f, 0.76f, t) - 0.075f * math.smoothstep(0.66f, 0.76f, t + 0.03f * Around(1.5f, 21f));
            width += 0.022f * noise.snoise(new float2(t * 7.5f, seed)) + 0.012f * noise.snoise(new float2(t * 17f, seed + 3f));

            // Vertical joints split the wall into rounded columns
            float joint = Around(2.6f, t * 0.55f + 31f);
            float crack = math.exp(-joint * joint / 0.030f);
            float fine = Around(5.2f, t * 0.8f + 47f);
            float wall = math.smoothstep(foot - 0.02f, foot + 0.12f, t);
            float columns = 0.045f * math.saturate(math.abs(joint) * 1.6f) - 0.095f * crack + 0.018f * fine;
            // Weather rounds the top, so the joints fade out below the rim instead of cutting teeth into it
            float weathered = math.smoothstep(0.78f, 0.95f, t);
            width += columns * math.lerp(0.25f, 1f, wall) * (1f - 0.72f * weathered);
            shade = 1f - 0.42f * crack * wall * (1f - 0.6f * weathered);
            rock = 1f;

            float height = t * ButteHeight;
            if (ring < cliffStart)
            {
                // Rubble fan, steep under the wall and flattening out
                float k = 1f - ring / cliffStart;
                width += 0.10f * k + 0.46f * math.pow(k, 1.8f) + 0.035f * Around(3.4f, t * 4f + 61f) * k * (1f - k) * 4f;
                shade = math.min(shade, 1f) * math.lerp(0.86f, 1f, k);
                rock = math.lerp(1f, 0.25f, math.smoothstep(0.35f, 1f, k));
            }
            height += crown * math.smoothstep(0.55f, 1f, t);

            if (ring > rimStart)
            {
                float q = math.saturate((ring - rimStart) / RimRings) * math.PI * 0.5f;
                width -= RimSize * (1f - math.cos(q));
                height += RimSize * math.sin(q);
                if (ring > topStart)
                {
                    // Uneven flat top that closes in the middle
                    float inward = math.saturate((ring - topStart) / TopRings);
                    width *= 1f - inward;
                    height = math.lerp(height, ButteHeight + 0.03f, math.smoothstep(0f, 1f, inward)) + 0.03f * Around(1.7f * (1f - inward), 71f) * inward * (1f - inward) * 4f;
                    rock = 0.75f;
                    shade = 1f;
                }
            }
            return new float3(cs * radius.x * outline * width, height, sn * radius.y * outline * width);
        }

        // ---------------------------------------------------------------- arch

        public static Mesh BuildArch()
        {
            const int Along = 44, Round = 18;
            const float Span = 16f, Tube = 3.4f;
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color>();
            var tris = new List<int>();

            float3 Point(float i, float j)
            {
                float t = i / Along;
                float theta = math.lerp(-0.08f * math.PI, 1.08f * math.PI, t);
                float3 spine = new float3(math.cos(theta) * Span, math.sin(theta) * Span * 1.15f, 0f);
                float3 tangent = math.normalize(new float3(-math.sin(theta), math.cos(theta) * 1.15f, 0f));
                float3 side = math.normalize(math.cross(tangent, new float3(0f, 0f, 1f)));
                math.sincos(j / Round * 2f * math.PI, out float sn, out float cs);
                float3 dir = side * cs + new float3(0f, 0f, sn);
                // Heavy legs, a slimmer uneven span, and beds that run level through the whole arch
                float r = Tube * math.lerp(1.75f, 0.80f, math.pow(math.saturate(math.sin(t * math.PI)), 0.8f));
                float3 p = spine + dir * r;
                r *= 1f + 0.17f * noise.snoise(p * 0.10f + 5.1f) + 0.07f * noise.snoise(p * 0.24f + 11.7f) + 0.05f * noise.snoise(new float2(p.y * 0.55f, 2.3f));
                return spine + dir * r;
            }

            for (int i = 0; i <= Along; i++)
            {
                for (int j = 0; j < Round; j++)
                {
                    float3 along = Point(math.min(i + 0.5f, Along), j) - Point(math.max(i - 0.5f, 0f), j);
                    float3 round = Point(i, j + 0.5f) - Point(i, j - 0.5f);
                    float3 p = Point(i, j);
                    verts.Add(p);
                    float3 n = math.normalize(math.cross(along, round));
                    norms.Add(n);
                    cols.Add(new Color(1f, 0.5f, 0f, math.lerp(0.72f, 1f, math.saturate(n.y * 0.5f + 0.6f))));
                }
            }
            void Skin(List<int> target, int alongStep, int roundStep)
            {
                for (int i = 0; i < Along; i += alongStep)
                {
                    for (int j = 0; j < Round; j += roundStep)
                    {
                        int n = (j + roundStep) % Round;
                        int a = i * Round + j, b = a + alongStep * Round, c = b - j + n, d = i * Round + n;
                        target.Add(a); target.Add(b); target.Add(c);
                        target.Add(a); target.Add(c); target.Add(d);
                    }
                }
            }
            Skin(tris, 1, 1);
            var lods = new[] { new List<int>(), new List<int>() };
            for (int l = 0; l < 2; l++) Skin(lods[l], ArchLodSteps[l].x, ArchLodSteps[l].y);
            return Store("Mesh_Prop_SandstoneArch", verts, norms, cols, tris, lods);
        }

        // ---------------------------------------------------------------- boulders

        /// <summary>Joins the loose triangles of a boulder so that it is shaded round instead of in flat facets.</summary>
        public static Mesh SmoothBoulder(int variant)
        {
            string name = $"Mesh_Prop_Boulder_{variant}";
            Mesh source = AssetDatabase.LoadAssetAtPath<Mesh>($"{MeshDir}/{name}.asset");
            Vector3[] v = source.vertices;
            Color[] c = source.colors;
            int[] t = source.triangles;
            var index = new Dictionary<int3, int>();
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color>();
            var tris = new List<int>();
            foreach (int k in t)
            {
                var key = (int3)math.round((float3)v[k] * 2000f);
                if (!index.TryGetValue(key, out int at))
                {
                    at = verts.Count;
                    index.Add(key, at);
                    verts.Add(v[k]);
                    norms.Add(Vector3.zero);
                    cols.Add(c[k]);
                }
                tris.Add(at);
            }
            for (int k = 0; k < tris.Count; k += 3)
            {
                Vector3 n = Vector3.Cross(verts[tris[k + 1]] - verts[tris[k]], verts[tris[k + 2]] - verts[tris[k]]);
                for (int e = 0; e < 3; e++) norms[tris[k + e]] += n;
            }
            for (int k = 0; k < norms.Count; k++) norms[k] = norms[k].normalized;
            return Store(name, verts, norms, cols, tris);
        }

        // ---------------------------------------------------------------- asset

        private static Mesh Store(string name, List<Vector3> verts, List<Vector3> norms, List<Color> cols, List<int> tris, params List<int>[] lods)
        {
            // Every surface must face outwards; flip it here instead of relying on the order the rings were built in
            float outward = 0f;
            for (int k = 0; k < tris.Count; k += 3)
            {
                Vector3 n = Vector3.Cross(verts[tris[k + 1]] - verts[tris[k]], verts[tris[k + 2]] - verts[tris[k]]);
                outward += Vector3.Dot(n, norms[tris[k]]);
            }
            if (outward < 0f)
            {
                Flip(tris);
                foreach (List<int> lod in lods) Flip(lod);
            }

            string path = $"{MeshDir}/{name}.asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool isNew = mesh == null;
            if (isNew) mesh = new Mesh { name = name };
            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetColors(cols);
            mesh.SetUVs(0, new Vector2[verts.Count]);
            mesh.subMeshCount = 1 + lods.Length;
            mesh.SetTriangles(tris, 0);
            for (int l = 0; l < lods.Length; l++) mesh.SetTriangles(lods[l], l + 1);
            mesh.RecalculateBounds();
            if (isNew) AssetDatabase.CreateAsset(mesh, path);
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        private static void Flip(List<int> tris)
        {
            for (int k = 0; k < tris.Count; k += 3) (tris[k + 1], tris[k + 2]) = (tris[k + 2], tris[k + 1]);
        }
    }
}
#endif
