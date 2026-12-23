#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Synthesizes high-detail (non-low-poly) Mountain Pass & Red-Rock Desert Biome assets:
    /// - 512x512 seamless PBR Albedo + Tangent Normal pairs for Granite Cliff, Alpine Pine Turf,
    ///   Wind-Rippled Erg Sand, Stratified Navajo Sandstone, and Desert Flora.
    /// - Smooth continuous 120m terrain ridges with longitudinal Entry/Mid/Exit seam tapers so
    ///   City <-> Mountain <-> Desert transitions stitch flush at X=+-12.8m with zero gaps.
    /// - Sculpted 3D Monument-Valley Mesas, Natural Sandstone Arches, Organic Granite Boulders,
    ///   Fluted 12-rib Saguaro Cacti, Agave rosettes & batched Chunk Pine Forests.
    /// </summary>
    public static class HorizonBiomeBuilder
    {
        private const string TexOutDir  = "Assets/EndlessCarDriving/Textures/Environment";
        private const string MatOutDir  = "Assets/EndlessCarDriving/Materials/Environment";
        private const string MeshOutDir = "Assets/EndlessCarDriving/Meshes/Environment";

        public enum BiomeZoneRole
        {
            Entry = 0,
            MidA  = 1,
            MidB  = 2,
            Exit  = 3
        }

        public sealed class BiomeAssetsBundle
        {
            public Material matMountainTerrain;
            public Material matDesertTerrain;
            public Material matDesertFlora;
            public Material matCurbConcrete;
            public Material[] pineMats;

            public Mesh[] mountainTerrainMeshes = new Mesh[4]; // Entry, MidA, MidB, Exit
            public Mesh[] mountainRockMeshes    = new Mesh[4];
            public Mesh[] mountainForestMeshes  = new Mesh[4]; // 2-submesh combined Pine trees

            public Mesh[] desertTerrainMeshes   = new Mesh[4]; // Entry, MidA, MidB, Exit
            public Mesh[] desertMesaMeshes      = new Mesh[4];
            public Mesh[] desertFloraMeshes     = new Mesh[4];
        }

        public sealed class ProceduralPropLibrary
        {
            public Material matMountainTerrain;
            public Material matDesertTerrain;
            public Material matDesertFlora;
            public Material matCurbConcrete;
            public Material[] pineMats;

            public Mesh[] boulderMeshes = new Mesh[4]; // Subdiv-2 (320 tri) organic cragged boulders
            public Mesh[] mesaMeshes    = new Mesh[4]; // 32-sided fluted Navajo sandstone mesas
            public Mesh sandstoneArchMesh;             // 18-segment sculpted arch
            public Mesh[] saguaroMeshes = new Mesh[2]; // 1-arm & 2-arm fluted cacti
            public Mesh agaveMesh;                     // Agave rosette
            public Mesh gutter120mMesh;                // +/-12.70m highway curbs over 0..120m

            // Downloaded 3D Tree & Bush Models (normalized upright at y=0)
            public Mesh[] firTreeMeshes = new Mesh[3]; // Trees/5 realistic firs (LOD2 for 70+ FPS)
            public Material[] firTreeMats;             // [Bark_Mat, Brunches_Mat]
            public Mesh[] bushMeshes = new Mesh[2];    // Trees/5 evergreen bushes (LOD2)
            public Mesh cityDeciduousTreeMesh;         // Trees/3 tree4
            public Material[] cityDeciduousTreeMats;   // [bark, leaves]
            public Mesh[] tree1Meshes = new Mesh[2];   // Trees/1 lightweight realistic trees (~580 tris)
            public Material[] tree1Mats;               // [Bark, Leaf]
            public Mesh tree4Mesh;                     // Trees/4 hero maple tree
            public Material[] tree4Mats;               // [Bark, Leaf]
        }

        private sealed class SimpleMeshBuilder
        {
            private readonly List<Vector3> verts = new List<Vector3>(16384);
            private readonly List<Vector3> norms = new List<Vector3>(16384);
            private readonly List<Vector2> uvs   = new List<Vector2>(16384);
            private readonly List<Color>   cols  = new List<Color>(16384);
            private readonly List<List<int>> subTris = new List<List<int>>();

            public int TriCount
            {
                get
                {
                    int c = 0;
                    foreach (var s in subTris) c += s.Count / 3;
                    return c;
                }
            }

            private void EnsureSub(int s)
            {
                while (subTris.Count <= s) subTris.Add(new List<int>(8192));
            }

            public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Color ca, Color cb, Color cc, Color cd,
                Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, int sub = 0)
            {
                AddQuadSmooth(a, b, c, d, n, n, n, n, ca, cb, cc, cd, ua, ub, uc, ud, sub);
            }

            public void AddQuadSmooth(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd,
                Color ca, Color cb, Color cc, Color cd, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, int sub = 0)
            {
                EnsureSub(sub);
                int i = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                norms.Add(na); norms.Add(nb); norms.Add(nc); norms.Add(nd);
                uvs.Add(ua);  uvs.Add(ub);  uvs.Add(uc);  uvs.Add(ud);
                cols.Add(ca); cols.Add(cb); cols.Add(cc); cols.Add(cd);
                var t = subTris[sub];
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
                t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }

            public void AddTri(Vector3 a, Vector3 b, Vector3 c, Color col, int sub = 0)
            {
                EnsureSub(sub);
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                if (n.sqrMagnitude < 1e-6f) n = Vector3.up;
                int i = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                norms.Add(n); norms.Add(n); norms.Add(n);
                uvs.Add(Vector2.zero); uvs.Add(Vector2.up); uvs.Add(Vector2.right);
                cols.Add(col); cols.Add(col); cols.Add(col);
                var t = subTris[sub];
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
            }

            public void AddBox(Vector3 center, Vector3 size, Color col, int sub = 0)
            {
                Vector3 h = size * 0.5f;
                Vector3 p000 = center + new Vector3(-h.x, -h.y, -h.z);
                Vector3 p100 = center + new Vector3( h.x, -h.y, -h.z);
                Vector3 p110 = center + new Vector3( h.x,  h.y, -h.z);
                Vector3 p010 = center + new Vector3(-h.x,  h.y, -h.z);
                Vector3 p001 = center + new Vector3(-h.x, -h.y,  h.z);
                Vector3 p101 = center + new Vector3( h.x, -h.y,  h.z);
                Vector3 p111 = center + new Vector3( h.x,  h.y,  h.z);
                Vector3 p011 = center + new Vector3(-h.x,  h.y,  h.z);

                AddQuad(p000, p010, p110, p100, Vector3.back,    col, col, col, col, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, sub);
                AddQuad(p101, p111, p011, p001, Vector3.forward, col, col, col, col, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, sub);
                AddQuad(p001, p011, p010, p000, Vector3.left,    col, col, col, col, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, sub);
                AddQuad(p100, p110, p111, p101, Vector3.right,   col, col, col, col, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, sub);
                AddQuad(p010, p011, p111, p110, Vector3.up,      col, col, col, col, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, sub);
                AddQuad(p001, p000, p100, p101, Vector3.down,    col, col, col, col, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, sub);
            }

            public void AppendTransformedMesh(Mesh src, Vector3 pos, Quaternion rot, Vector3 scale, int[] subMap)
            {
                if (src == null) return;
                Matrix4x4 mtx = Matrix4x4.TRS(pos, rot, scale);
                Matrix4x4 invT = mtx.inverse.transpose;
                Vector3[] sv = src.vertices;
                Vector3[] sn = src.normals;
                Vector2[] su = src.uv;
                Color[] sc   = src.colors;
                bool hasN = sn != null && sn.Length == sv.Length;
                bool hasU = su != null && su.Length == sv.Length;
                bool hasC = sc != null && sc.Length == sv.Length;

                for (int s = 0; s < src.subMeshCount && s < subMap.Length; s++)
                {
                    int targetSub = subMap[s];
                    EnsureSub(targetSub);
                    int[] trisSrc = src.GetTriangles(s);
                    int baseIdx = verts.Count;
                    for (int i = 0; i < sv.Length; i++)
                    {
                        verts.Add(mtx.MultiplyPoint3x4(sv[i]));
                        norms.Add(hasN ? invT.MultiplyVector(sn[i]).normalized : Vector3.up);
                        uvs.Add(hasU ? su[i] : Vector2.zero);
                        cols.Add(hasC ? sc[i] : Color.white);
                    }
                    var dstTris = subTris[targetSub];
                    for (int i = 0; i < trisSrc.Length; i++)
                        dstTris.Add(baseIdx + trisSrc[i]);
                }
            }

            public Mesh ToMesh(string name, bool recalcNormals = false)
            {
                var m = new Mesh { name = name };
                if (verts.Count > 65534) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(verts);
                m.SetNormals(norms);
                m.SetUVs(0, uvs);
                m.SetColors(cols);
                m.subMeshCount = Math.Max(1, subTris.Count);
                for (int s = 0; s < subTris.Count; s++)
                    m.SetTriangles(subTris[s], s);
                if (recalcNormals) m.RecalculateNormals();
                m.RecalculateBounds();
                m.RecalculateTangents();
                return m;
            }
        }

        public static BiomeAssetsBundle BuildAllBiomeAssets(Mesh pineMesh, Material[] pineMats, Material matCurbConcrete)
        {
            Directory.CreateDirectory(TexOutDir);
            Directory.CreateDirectory(MatOutDir);
            Directory.CreateDirectory(MeshOutDir);

            // 1. Synthesize high-detail 512x512 seamless PBR Texture Sets (Albedo + Tangent Normal)
            GenerateNaturalTextures();

            Shader biomeShader = Shader.Find("EndlessCarDriving/URP_BiomeTerrain");
            var bundle = new BiomeAssetsBundle
            {
                pineMats = pineMats,
                matCurbConcrete = matCurbConcrete,
                matMountainTerrain = CreateBiomeMat(
                    $"{MatOutDir}/Mat_Env_MountainTerrain.mat", biomeShader,
                    "T_Biome_AlpineSlope_Albedo.png", "T_Biome_AlpineSlope_Normal.png",
                    "T_Biome_GraniteCliff_Albedo.png", "T_Biome_GraniteCliff_Normal.png",
                    0.095f, 0.048f, Color.white, Color.white, 0.12f, 0.24f, isDesert: false),
                matDesertTerrain = CreateBiomeMat(
                    $"{MatOutDir}/Mat_Env_DesertTerrain.mat", biomeShader,
                    "T_Biome_DesertSand_Albedo.png", "T_Biome_DesertSand_Normal.png",
                    "T_Biome_RedRockMesa_Albedo.png", "T_Biome_RedRockMesa_Normal.png",
                    0.145f, 0.055f, Color.white, Color.white, 0.18f, 0.20f, isDesert: true),
                matDesertFlora = CreateDesertFloraMat()
            };

            // 2. Build all 4 Mountain Pass Chunk Roles (Entry, MidA, MidB, Exit)
            for (int r = 0; r < 4; r++)
            {
                BiomeZoneRole role = (BiomeZoneRole)r;
                bundle.mountainTerrainMeshes[r] = BuildMountainTerrainChunk(role);
                bundle.mountainRockMeshes[r]    = BuildMountainBouldersChunk(role);
                bundle.mountainForestMeshes[r]  = BuildBatchedPineForestChunk(role, pineMesh);
            }

            // 3. Build all 4 Desert Canyon & Dunes Chunk Roles (Entry, MidA, MidB, Exit)
            for (int r = 0; r < 4; r++)
            {
                BiomeZoneRole role = (BiomeZoneRole)r;
                bundle.desertTerrainMeshes[r] = BuildDesertTerrainChunk(role);
                bundle.desertMesaMeshes[r]    = BuildDesertMesasChunk(role);
                bundle.desertFloraMeshes[r]   = BuildDesertFloraChunk(role);
            }

            AssetDatabase.SaveAssets();
            Debug.Log("[HorizonBiomeBuilder] Built High-Detail Mountain Pass & Red-Rock Desert Biomes cleanly!");
            return bundle;
        }

        public static void UpgradeScenicBackdropMountainRidge(Mesh existingMountainMesh)
        {
            // Smooth, non-spiky sweeping horizon mountain range (no sharp V-tooth Abs(Sin) spikes)
            var mb = new SimpleMeshBuilder();
            int segAng = 320;
            int segDepth = 20;
            float rMin = 880f, rMax = 1580f;
            float startDeg = -142f, endDeg = 136f;

            Vector3[,] grid = new Vector3[segAng + 1, segDepth + 1];
            Color[,] cols = new Color[segAng + 1, segDepth + 1];

            for (int ia = 0; ia <= segAng; ia++)
            {
                float ta = ia / (float)segAng;
                float deg = Mathf.Lerp(startDeg, endDeg, ta);
                float rad = deg * Mathf.Deg2Rad;
                // Keep open harbor bay channel around +18..+78 degrees submerged for city bay skyline
                float seaNotch = 1f - 0.94f * Mathf.Exp(-Mathf.Pow((deg - 46f) / 26f, 2f));
                float mesaBlend = Mathf.InverseLerp(-45f, -125f, deg);

                for (int id = 0; id <= segDepth; id++)
                {
                    float td = id / (float)segDepth;
                    float r = Mathf.Lerp(rMin, rMax, td);
                    float depthBell = Mathf.Pow(Mathf.Sin(td * Mathf.PI), 1.35f);

                    float wx = Mathf.Sin(rad) * r * 0.0015f + 11.4f;
                    float wz = Mathf.Cos(rad) * r * 0.0015f - 6.2f;
                    float f1 = Mathf.PerlinNoise(wx, wz);
                    float f2 = Mathf.PerlinNoise(wx * 2.0f + 17.3f, wz * 2.0f - 9.1f);
                    float f3 = Mathf.PerlinNoise(wx * 3.8f - 5.2f, wz * 3.8f + 21.7f);
                    float ridge = f1 * 0.72f + f2 * 0.22f + f3 * 0.06f;

                    float y = -12f + (ridge * 240f * depthBell) * seaNotch;
                    grid[ia, id] = new Vector3(Mathf.Sin(rad) * r, y, Mathf.Cos(rad) * r);

                    float elevT = Mathf.Clamp01(y / 220f);
                    float rockWeight = Mathf.Clamp01(elevT * 0.85f + f2 * 0.35f);
                    float snowWeight = SmoothStep01(0.56f, 0.86f, elevT) * (1f - mesaBlend);
                    cols[ia, id] = new Color(rockWeight, 0f, snowWeight, Mathf.Lerp(0.78f, 0.96f, depthBell));
                }
            }

            for (int ia = 0; ia < segAng; ia++)
            {
                float u0 = (ia / (float)segAng) * 28f;
                float u1 = ((ia + 1) / (float)segAng) * 28f;
                for (int id = 0; id < segDepth; id++)
                {
                    float v0 = (id / (float)segDepth) * 4f;
                    float v1 = ((id + 1) / (float)segDepth) * 4f;
                    mb.AddQuad(grid[ia, id], grid[ia, id + 1], grid[ia + 1, id + 1], grid[ia + 1, id],
                        Vector3.up, cols[ia, id], cols[ia, id + 1], cols[ia + 1, id + 1], cols[ia + 1, id],
                        new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0), 0);
                }
            }

            Mesh rebuilt = mb.ToMesh("Mesh_Env_MountainRidge", recalcNormals: true);
            if (existingMountainMesh != null)
            {
                existingMountainMesh.Clear();
                existingMountainMesh.indexFormat = rebuilt.indexFormat;
                existingMountainMesh.vertices = rebuilt.vertices;
                existingMountainMesh.normals = rebuilt.normals;
                existingMountainMesh.uv = rebuilt.uv;
                existingMountainMesh.colors = rebuilt.colors;
                existingMountainMesh.triangles = rebuilt.triangles;
                existingMountainMesh.RecalculateBounds();
                existingMountainMesh.RecalculateTangents();
                EditorUtility.SetDirty(existingMountainMesh);
            }
            UnityEngine.Object.DestroyImmediate(rebuilt);
        }

        // =========================================================================
        // 1. MOUNTAIN PASS BIOME MESHES
        // =========================================================================
        private static Mesh BuildMountainTerrainChunk(BiomeZoneRole role)
        {
            var mb = new SimpleMeshBuilder();
            // Submesh 1: Highway concrete roadside gutters (locked seamlessly to highway)
            Color conc = Color.white;
            mb.AddBox(new Vector3(-12.70f, -0.04f, 60f), new Vector3(0.85f, 0.08f, 120f), conc, 1);
            mb.AddBox(new Vector3( 12.70f, -0.04f, 60f), new Vector3(0.85f, 0.08f, 120f), conc, 1);

            // Submesh 0: High-resolution continuous sculpted Mountain Cliffs & Coastal Headlands
            BuildSideTerrainGrid(mb, leftSide: true,  isDesert: false, role, submesh: 0);
            BuildSideTerrainGrid(mb, leftSide: false, isDesert: false, role, submesh: 0);

            return SaveMeshAsset(mb.ToMesh($"Mesh_Biome_MountainTerrain_{role}", recalcNormals: true),
                $"{MeshOutDir}/Mesh_Biome_MountainTerrain_{role}.asset");
        }

        private static Mesh BuildDesertTerrainChunk(BiomeZoneRole role)
        {
            var mb = new SimpleMeshBuilder();
            // Submesh 1: Sun-bleached highway concrete roadside gutters
            Color conc = new Color(0.95f, 0.90f, 0.82f, 1f);
            mb.AddBox(new Vector3(-12.70f, -0.04f, 60f), new Vector3(0.85f, 0.08f, 120f), conc, 1);
            mb.AddBox(new Vector3( 12.70f, -0.04f, 60f), new Vector3(0.85f, 0.08f, 120f), conc, 1);

            // Submesh 0: High-resolution sweeping wind-rippled Erg sand dunes & canyon arroyos
            BuildSideTerrainGrid(mb, leftSide: true,  isDesert: true, role, submesh: 0);
            BuildSideTerrainGrid(mb, leftSide: false, isDesert: true, role, submesh: 0);

            return SaveMeshAsset(mb.ToMesh($"Mesh_Biome_DesertTerrain_{role}", recalcNormals: true),
                $"{MeshOutDir}/Mesh_Biome_DesertTerrain_{role}.asset");
        }

        private static void BuildSideTerrainGrid(SimpleMeshBuilder mb, bool leftSide, bool isDesert, BiomeZoneRole role, int submesh)
        {
            int nx = 26;
            int nz = 48;
            float xEdgeInner = leftSide ? -12.8f : 12.8f;
            float xEdgeOuter = leftSide ? -260f  : 245f;
            float[] xStops = new float[nx + 1];
            for (int ix = 0; ix <= nx; ix++)
            {
                float t = ix / (float)nx;
                // Higher vertex density near highway roadside (12.8..55m) for super-smooth curvature
                float curved = t * t * 0.65f + t * 0.35f;
                xStops[ix] = Mathf.Lerp(xEdgeInner, xEdgeOuter, curved);
            }

            Vector3[,] pos = new Vector3[nx + 1, nz + 1];
            Color[,]   col = new Color[nx + 1, nz + 1];

            int variantPhase = role == BiomeZoneRole.MidB ? 1 : 0;

            for (int iz = 0; iz <= nz; iz++)
            {
                float z = (iz / (float)nz) * 120f;
                float zEnv = EvalBiomeZEnvelope(z, role);

                for (int ix = 0; ix <= nx; ix++)
                {
                    float x = xStops[ix];
                    float absX = Mathf.Abs(x);
                    float y;
                    Color vc;

                    if (isDesert)
                        SampleDesertPoint(x, absX, z, zEnv, variantPhase, role, out y, out vc);
                    else
                        SampleMountainPoint(x, absX, z, zEnv, variantPhase, role, out y, out vc);

                    pos[ix, iz] = new Vector3(x, y, z);
                    col[ix, iz] = vc;
                }
            }

            for (int iz = 0; iz < nz; iz++)
            {
                for (int ix = 0; ix < nx; ix++)
                {
                    Vector3 p00 = pos[ix, iz], p01 = pos[ix, iz + 1], p11 = pos[ix + 1, iz + 1], p10 = pos[ix + 1, iz];
                    Color   c00 = col[ix, iz], c01 = col[ix, iz + 1], c11 = col[ix + 1, iz + 1], c10 = col[ix + 1, iz];
                    if (leftSide) // x moves negative, so flip quad order so +Y faces upward
                        mb.AddQuad(p10, p11, p01, p00, Vector3.up, c10, c11, c01, c00, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, submesh);
                    else
                        mb.AddQuad(p00, p01, p11, p10, Vector3.up, c00, c01, c11, c10, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, submesh);
                }
            }
        }

        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(edge0, edge1, x));
        }

        private static float EvalBiomeZEnvelope(float z, BiomeZoneRole role)
        {
            if (role == BiomeZoneRole.Entry) return SmoothStep01(2f, 54f, z);
            if (role == BiomeZoneRole.Exit)  return SmoothStep01(118f, 66f, z);
            return 1f;
        }

        private static void SampleMountainPoint(float x, float absX, float z, float zEnv, int variant, BiomeZoneRole role, out float y, out Color vc)
        {
            // Seamless periodic 120m Z harmonics; zero-at-edges variant envelope guarantees zero seam step between MidA & MidB!
            float p1 = (z / 120f) * Mathf.PI * 2f;
            float p2 = p1 * 2f;
            float p3 = p1 * 3f;
            float phase = variant * 0.7f * Mathf.Sin((z / 120f) * Mathf.PI);

            float roadT = Mathf.Clamp01((absX - 12.8f) / 16f);
            float citySeamY = (absX > 13.2f && absX < 28.5f)
                ? -0.04f + Mathf.Sin(Mathf.InverseLerp(13.2f, 28.5f, absX) * Mathf.PI) * 0.72f
                : -0.04f;
            float baseShoulder = Mathf.Lerp(citySeamY, -0.04f + Mathf.Sin(roadT * Mathf.PI * 0.5f) * 1.4f, zEnv);

            if (x < 0f)
            {
                // Left side: sculpted granite bench at -20..-46m, surging into towering alpine ridges at -52..-220m,
                // then sealing cleanly down into a grounded back-skirt (-215..-260m) so NO sky slit shows behind peaks!
                float climbT = Mathf.Clamp01((absX - 24f) / 170f);
                float backSkirt = 1f - SmoothStep01(212f, 258f, absX);
                float rA = 1f - Mathf.Abs(Mathf.Sin(p1 + absX * 0.022f + phase));
                float rB = 1f - Mathf.Abs(Mathf.Sin(p2 - absX * 0.048f + 1.3f));
                float rC = Mathf.Sin(p3 + absX * 0.095f) * 0.5f + 0.5f;
                float ridgeH = (rA * 0.56f + rB * 0.30f + rC * 0.14f);

                float terraced = ridgeH + Mathf.Sin(ridgeH * 14f) * 0.035f;
                float peak = Mathf.Pow(climbT, 1.15f) * (58f + terraced * 96f) * backSkirt;
                float bench = Mathf.Sin(Mathf.Clamp01((absX - 14f) / 36f) * Mathf.PI) * (3.2f + rC * 4.5f);
                float skirtDrop = (1f - backSkirt) * -14f;

                y = Mathf.Lerp(-0.04f, baseShoulder + (bench + peak) * zEnv + skirtDrop, roadT);
                float snowMask = SmoothStep01(78f, 128f, y);
                float rockBias = SmoothStep01(16f, 44f, absX) * 0.75f;
                float ao = Mathf.Lerp(0.76f, 1.0f, Mathf.Clamp01(y / 14f + 0.4f));
                vc = new Color(rockBias, rC, snowMask, ao);
            }
            else
            {
                // Right coastal headland cliffs: pine bluffs rising +16..+48m then plunging sharply below water outside +170m
                // At City->Mtn seawall transition (zEnv < 0.25, absX > 31.8m), drop directly below ocean -2.8m with zero water stripe grazing!
                float bluffT = Mathf.Sin(Mathf.Clamp01((absX - 14f) / 155f) * Mathf.PI);
                float coastalDrop = SmoothStep01(165f, 230f, absX);
                float rA = 1f - Mathf.Abs(Mathf.Sin(p1 + absX * 0.028f + 2.1f + phase));
                float rB = Mathf.Sin(p2 - absX * 0.062f) * 0.5f + 0.5f;

                float headlandMask = SmoothStep01(0.18f, 0.55f, zEnv);
                float seawallPlunge = (1f - headlandMask) * SmoothStep01(30.5f, 33.5f, absX) * 3.4f;
                float cliffY = bluffT * (14f + rA * 30f + rB * 7f) * zEnv * headlandMask;
                float sinkOcean = coastalDrop * 16f;

                y = Mathf.Lerp(-0.04f, baseShoulder + cliffY - sinkOcean - seawallPlunge, roadT);
                float rockBias = SmoothStep01(15f, 38f, absX) * 0.65f;
                vc = new Color(rockBias, rB, SmoothStep01(40f, 56f, y) * 0.25f, 0.92f);
            }
        }

        private static void SampleDesertPoint(float x, float absX, float z, float zEnv, int variant, BiomeZoneRole role, out float y, out Color vc)
        {
            float p1 = (z / 120f) * Mathf.PI * 2f;
            float p2 = p1 * 2f;
            float roadT = Mathf.Clamp01((absX - 12.8f) / 14f);
            float citySeamY = (absX > 13.2f && absX < 28.5f)
                ? -0.04f + Mathf.Sin(Mathf.InverseLerp(13.2f, 28.5f, absX) * Mathf.PI) * 0.72f
                : -0.04f;
            float baseShoulder = Mathf.Lerp(citySeamY, -0.04f + Mathf.Sin(roadT * Mathf.PI * 0.5f) * 0.95f, zEnv);

            // Modulate variant phase by Sin(PI*z/120) so Z=0 & Z=120 boundaries lock 100% flush across MidA/MidB/Entry/Exit!
            float phaseShift = (x < 0f ? 0f : 1.9f) + variant * 0.85f * Mathf.Sin((z / 120f) * Mathf.PI);
            float dWave1 = 1f - Mathf.Abs(Mathf.Sin(p1 + absX * 0.024f + Mathf.Sin(p1 * 2f) * 0.35f + phaseShift));
            float dWave2 = 1f - Mathf.Abs(Mathf.Sin(p2 - absX * 0.050f + 0.9f));
            float distGrow = Mathf.Clamp01((absX - 22f) / 210f);

            float duneH = Mathf.Pow(distGrow, 0.95f) * (5f + dWave1 * 22f + dWave2 * 8f);
            float nearArroyo = Mathf.Sin(Mathf.Clamp01((absX - 13f) / 28f) * Mathf.PI) * (1.1f + dWave2 * 1.6f);

            float platLift = (x > 0f) ? SmoothStep01(16f, 28f, absX) * 2.4f * zEnv : 0f;
            float exitOceanSubmerge = (x > 0f) ? (1f - zEnv) * SmoothStep01(30.5f, 33.5f, absX) * -3.4f : 0f;

            y = Mathf.Lerp(-0.04f, baseShoulder + (nearArroyo + duneH) * zEnv + platLift + exitOceanSubmerge, roadT);
            float ao = Mathf.Lerp(0.84f, 1.0f, Mathf.Clamp01((y + 1f) / 12f));
            vc = new Color(0.06f, dWave1, 0f, ao);
        }

        // =========================================================================
        // 2. HIGH-DETAIL GRANITE BOULDERS & BATCHED PINE FOREST (MOUNTAIN ZONE)
        // =========================================================================
        private static Mesh BuildMountainBouldersChunk(BiomeZoneRole role)
        {
            var mb = new SimpleMeshBuilder();
            var rng = new System.Random(7100 + (int)role * 193);
            Color rockCol = new Color(0.95f, 0.45f, 0.0f, 0.90f); // r=0.95 -> steep granite rock material

            int count = (role == BiomeZoneRole.Entry || role == BiomeZoneRole.Exit) ? 10 : 18;
            for (int i = 0; i < count; i++)
            {
                bool left = (i % 2 == 0);
                float tz = Mathf.Lerp(10f, 110f, (i + 0.5f) / count);
                float zEnv = EvalBiomeZEnvelope(tz, role);
                if (zEnv < 0.2f) continue;

                float absX = Mathf.Lerp(16.5f, left ? 48f : 44f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                SampleMountainPoint(x, absX, tz, zEnv, (role == BiomeZoneRole.MidB) ? 1 : 0, role, out float gy, out _);

                float rx = Mathf.Lerp(2.2f, 6.4f, (float)rng.NextDouble());
                float ry = Mathf.Lerp(1.6f, 4.8f, (float)rng.NextDouble()) * (0.55f + 0.45f * zEnv);
                float rz = Mathf.Lerp(2.4f, 6.2f, (float)rng.NextDouble());
                AddSculptedRockIcosphere(mb, new Vector3(x, gy - ry * 0.22f, tz), new Vector3(rx, ry, rz),
                    (float)rng.NextDouble() * 360f, i * 17 + (int)role, rockCol);
            }
            return SaveMeshAsset(mb.ToMesh($"Mesh_Biome_MountainRocks_{role}"), $"{MeshOutDir}/Mesh_Biome_MountainRocks_{role}.asset");
        }

        private static Mesh BuildBatchedPineForestChunk(BiomeZoneRole role, Mesh pineMesh)
        {
            var mb = new SimpleMeshBuilder();
            var rng = new System.Random(7400 + (int)role * 211);
            int[] subMap = { 0, 1 };

            int treeCount = (role == BiomeZoneRole.Entry || role == BiomeZoneRole.Exit) ? 16 : 26;
            for (int i = 0; i < treeCount; i++)
            {
                bool left = (i % 5 != 3); // Rich pine forest on left cliffs + scenic cluster on right coastal bluff
                float tz = Mathf.Lerp(6f, 114f, (i + (float)rng.NextDouble() * 0.7f) / treeCount);
                tz = Mathf.Clamp(tz, 4f, 116f);
                float zEnv = EvalBiomeZEnvelope(tz, role);

                float absX = left
                    ? Mathf.Lerp(15.5f, 82f, (float)rng.NextDouble())
                    : Mathf.Lerp(16.0f, 66f, (float)rng.NextDouble());
                float x = left ? -absX : absX;

                SampleMountainPoint(x, absX, tz, zEnv, (role == BiomeZoneRole.MidB) ? 1 : 0, role, out float gy, out _);
                if (gy < -0.5f) continue;

                float scale = Mathf.Lerp(0.85f, 1.55f, (float)rng.NextDouble());
                Quaternion rot = Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 4f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 4f);
                mb.AppendTransformedMesh(pineMesh, new Vector3(x, gy - 0.25f, tz), rot, Vector3.one * scale, subMap);
            }
            return SaveMeshAsset(mb.ToMesh($"Mesh_Biome_MountainForest_{role}"), $"{MeshOutDir}/Mesh_Biome_MountainForest_{role}.asset");
        }

        // =========================================================================
        // 3. MONUMENT-VALLEY RED-ROCK MESAS, ARCHES & DESERT CACTI (DESERT ZONE)
        // =========================================================================
        private static Mesh BuildDesertMesasChunk(BiomeZoneRole role)
        {
            var mb = new SimpleMeshBuilder();
            var rng = new System.Random(8200 + (int)role * 167);
            Color mesaCol = new Color(1.0f, 0.5f, 0.0f, 0.94f); // r=1 -> stratified red sandstone shader

            if (role == BiomeZoneRole.MidA || role == BiomeZoneRole.MidB)
            {
                // Hero stratified Monument-Valley Buttes & Mesas framing both left canyon & right desert expanse
                AddStratifiedMesa(mb, new Vector3(-92f, -2f, role == BiomeZoneRole.MidA ? 42f : 56f), 26f, 22f, 56f, 24, (int)role * 11 + 1, mesaCol);
                AddStratifiedMesa(mb, new Vector3(-135f, -2f, role == BiomeZoneRole.MidA ? 94f : 24f), 32f, 28f, 78f, 24, (int)role * 11 + 2, mesaCol);
                AddStratifiedMesa(mb, new Vector3(88f, -2f, role == BiomeZoneRole.MidA ? 76f : 38f), 22f, 18f, 44f, 24, (int)role * 11 + 3, mesaCol);

                if (role == BiomeZoneRole.MidB)
                {
                    // Iconic sculpted natural Sandstone Arch rising over the right desert ridge
                    AddSculptedSandstoneArch(mb, new Vector3(44f, -1f, 74f), spanRadius: 16f, tubeRadius: 3.4f, yawDeg: 78f, mesaCol);
                }
            }
            else
            {
                // Entry/Exit modest sandstone spires & canyon boulders leading into/out of desert zone
                float zMid = role == BiomeZoneRole.Entry ? 84f : 36f;
                AddStratifiedMesa(mb, new Vector3(-86f, -2f, zMid), 20f, 16f, 36f, 20, (int)role * 17, mesaCol);
            }

            // Scattered weathered red-sandstone roadside boulders along dune toe
            int rockCount = 14;
            for (int i = 0; i < rockCount; i++)
            {
                bool left = (i % 2 == 0);
                float tz = Mathf.Lerp(8f, 112f, (i + 0.5f) / rockCount);
                float zEnv = EvalBiomeZEnvelope(tz, role);
                if (zEnv < 0.25f) continue;

                float absX = Mathf.Lerp(15.5f, 38f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                SampleDesertPoint(x, absX, tz, zEnv, (role == BiomeZoneRole.MidB) ? 1 : 0, role, out float gy, out _);
                float s = Mathf.Lerp(1.2f, 3.8f, (float)rng.NextDouble());
                AddSculptedRockIcosphere(mb, new Vector3(x, gy - s * 0.2f, tz), new Vector3(s * 1.3f, s * 0.72f, s), (float)rng.NextDouble() * 360f, i + 90, mesaCol);
            }

            return SaveMeshAsset(mb.ToMesh($"Mesh_Biome_DesertMesas_{role}", recalcNormals: false),
                $"{MeshOutDir}/Mesh_Biome_DesertMesas_{role}.asset");
        }

        private static Mesh BuildDesertFloraChunk(BiomeZoneRole role)
        {
            var mb = new SimpleMeshBuilder();
            var rng = new System.Random(8600 + (int)role * 149);
            int count = (role == BiomeZoneRole.Entry || role == BiomeZoneRole.Exit) ? 14 : 22;

            for (int i = 0; i < count; i++)
            {
                bool left = (i % 2 == 0);
                float tz = Mathf.Lerp(6f, 114f, (i + (float)rng.NextDouble() * 0.6f) / count);
                float zEnv = EvalBiomeZEnvelope(tz, role);
                if (zEnv < 0.18f) continue;

                float absX = Mathf.Lerp(14.8f, 52f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                SampleDesertPoint(x, absX, tz, zEnv, (role == BiomeZoneRole.MidB) ? 1 : 0, role, out float gy, out _);
                Vector3 pos = new Vector3(x, gy - 0.12f, tz);

                if (i % 3 != 2) // Tall fluted 12-rib Saguaro Cactus
                {
                    float h = Mathf.Lerp(3.6f, 6.4f, (float)rng.NextDouble());
                    float yaw = (float)rng.NextDouble() * 360f;
                    AddFlutedSaguaroCactus(mb, pos, h, 0.34f, yaw, arms: (i % 2 == 0) ? 2 : 1);
                }
                else // Spiked Yucca / Agave rosette cluster
                {
                    AddAgaveRosette(mb, pos, Mathf.Lerp(0.95f, 1.55f, (float)rng.NextDouble()), (float)rng.NextDouble() * 360f);
                }
            }

            return SaveMeshAsset(mb.ToMesh($"Mesh_Biome_DesertFlora_{role}"), $"{MeshOutDir}/Mesh_Biome_DesertFlora_{role}.asset");
        }

        private static void AddStratifiedMesa(SimpleMeshBuilder mb, Vector3 baseCenter, float rx, float rz, float totalH, int sides, int seed, Color col)
        {
            // Multi-ring layered erosion profile: wide talus apron -> vertical cliff bands -> caprock mesa crown
            float[] normY = { 0.00f, 0.28f, 0.36f, 0.68f, 0.74f, 0.94f, 1.00f };
            float[] scale = { 1.45f, 0.88f, 0.82f, 0.76f, 0.68f, 0.64f, 0.56f };
            int rings = normY.Length;

            Vector3[,] pts = new Vector3[rings, sides];
            for (int r = 0; r < rings; r++)
            {
                float y = baseCenter.y + normY[r] * totalH;
                for (int s = 0; s < sides; s++)
                {
                    float a = (s / (float)sides) * Mathf.PI * 2f;
                    // Fluted vertical sandstone crevices matching Monument Valley canyons
                    float flute = 1f + 0.14f * Mathf.Sin(a * 5f + seed) + 0.08f * Mathf.Cos(a * 9f - seed * 0.7f);
                    float px = baseCenter.x + Mathf.Cos(a) * rx * scale[r] * flute;
                    float pz = baseCenter.z + Mathf.Sin(a) * rz * scale[r] * flute;
                    pts[r, s] = new Vector3(px, y, pz);
                }
            }

            // Precompute averaged smooth vertex normals across all 24 angular mesa columns (zero facet seams)
            Vector3[,] vNorms = new Vector3[rings, sides];
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < sides; s++)
                {
                    int sp = (s - 1 + sides) % sides;
                    int sn = (s + 1) % sides;
                    Vector3 horiz = (pts[r, sn] - pts[r, sp]);
                    Vector3 vert  = r < rings - 1 ? (pts[r + 1, s] - pts[r, s]) : (pts[r, s] - pts[r - 1, s]);
                    Vector3 vn = Vector3.Cross(vert, horiz).normalized;
                    if (vn.sqrMagnitude < 1e-4f) vn = new Vector3(pts[r, s].x - baseCenter.x, 0.25f, pts[r, s].z - baseCenter.z).normalized;
                    vNorms[r, s] = vn;
                }
            }

            for (int r = 0; r < rings - 1; r++)
            {
                Color cLo = new Color(col.r, col.g, col.b, Mathf.Lerp(0.75f, 1.0f, normY[r]));
                Color cHi = new Color(col.r, col.g, col.b, Mathf.Lerp(0.75f, 1.0f, normY[r + 1]));
                for (int s = 0; s < sides; s++)
                {
                    int sn = (s + 1) % sides;
                    mb.AddQuadSmooth(pts[r, s], pts[r + 1, s], pts[r + 1, sn], pts[r, sn],
                        vNorms[r, s], vNorms[r + 1, s], vNorms[r + 1, sn], vNorms[r, sn],
                        cLo, cHi, cHi, cLo, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, 0);
                }
            }

            // Caprock flat desert top
            Vector3 topCtr = baseCenter + Vector3.up * totalH;
            for (int s = 0; s < sides; s++)
            {
                int sn = (s + 1) % sides;
                mb.AddTri(topCtr, pts[rings - 1, sn], pts[rings - 1, s], col, 0);
            }
        }

        private static void AddSculptedSandstoneArch(SimpleMeshBuilder mb, Vector3 baseCenter, float spanRadius, float tubeRadius, float yawDeg, Color col)
        {
            int arcSegs = 16;
            int ringSegs = 10;
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
            Vector3[,] rings = new Vector3[arcSegs + 1, ringSegs];

            for (int i = 0; i <= arcSegs; i++)
            {
                float t = i / (float)arcSegs;
                float theta = Mathf.Lerp(-0.08f * Mathf.PI, 1.08f * Mathf.PI, t);
                Vector3 spine = new Vector3(Mathf.Cos(theta) * spanRadius, Mathf.Sin(theta) * spanRadius * 1.15f, 0f);
                Vector3 tang  = new Vector3(-Mathf.Sin(theta), Mathf.Cos(theta) * 1.15f, 0f).normalized;
                Vector3 binrm = Vector3.Cross(tang, Vector3.forward).normalized;

                // Thicker footing piers at ends, sculpted narrow organic arch crest at top
                float rMul = Mathf.Lerp(1.55f, 0.78f, Mathf.Sin(t * Mathf.PI));
                for (int j = 0; j < ringSegs; j++)
                {
                    float phi = (j / (float)ringSegs) * Mathf.PI * 2f;
                    float crag = 1f + 0.16f * Mathf.Sin(phi * 3f + i * 1.1f);
                    Vector3 offset = (binrm * Mathf.Cos(phi) + Vector3.forward * Mathf.Sin(phi)) * (tubeRadius * rMul * crag);
                    rings[i, j] = baseCenter + rot * (spine + offset);
                }
            }

            for (int i = 0; i < arcSegs; i++)
            {
                for (int j = 0; j < ringSegs; j++)
                {
                    int jn = (j + 1) % ringSegs;
                    Vector3 a = rings[i, j], b = rings[i + 1, j], c = rings[i + 1, jn], d = rings[i, jn];
                    Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                    mb.AddQuad(a, b, c, d, n, col, col, col, col, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, 0);
                }
            }
        }

        private static void AddSculptedRockIcosphere(SimpleMeshBuilder mb, Vector3 center, Vector3 scale, float yawDeg, int seed, Color col)
        {
            // Clean 12-vertex icosahedron subdivided 1x -> 80 organic rock faces with FBM-like crags
            float phi = (1f + Mathf.Sqrt(5f)) * 0.5f;
            Vector3[] baseVerts =
            {
                new Vector3(-1,  phi, 0), new Vector3( 1,  phi, 0), new Vector3(-1, -phi, 0), new Vector3( 1, -phi, 0),
                new Vector3(0, -1,  phi), new Vector3(0,  1,  phi), new Vector3(0, -1, -phi), new Vector3(0,  1, -phi),
                new Vector3( phi, 0, -1), new Vector3( phi, 0,  1), new Vector3(-phi, 0, -1), new Vector3(-phi, 0,  1)
            };
            int[] baseTris =
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11,
                1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9,
                4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
            };

            Quaternion q = Quaternion.Euler(0f, yawDeg, 0f);
            Vector3 Warp(Vector3 d)
            {
                d.Normalize();
                float crag = 0.80f + 0.24f * Mathf.Sin(d.x * 4.2f + seed) * Mathf.Cos(d.z * 3.7f - seed * 0.5f)
                                   + 0.14f * Mathf.Sin(d.y * 5.8f + seed * 1.3f);
                if (d.y < -0.25f) crag *= 0.72f; // Flatten settled underside
                return center + q * Vector3.Scale(d * crag, scale);
            }

            for (int t = 0; t < baseTris.Length; t += 3)
            {
                Vector3 v0 = baseVerts[baseTris[t]].normalized;
                Vector3 v1 = baseVerts[baseTris[t + 1]].normalized;
                Vector3 v2 = baseVerts[baseTris[t + 2]].normalized;
                Vector3 m01 = (v0 + v1).normalized;
                Vector3 m12 = (v1 + v2).normalized;
                Vector3 m20 = (v2 + v0).normalized;

                Vector3 p0 = Warp(v0), p1 = Warp(v1), p2 = Warp(v2);
                Vector3 pm01 = Warp(m01), pm12 = Warp(m12), pm20 = Warp(m20);

                mb.AddTri(p0, pm01, pm20, col, 0);
                mb.AddTri(pm01, p1, pm12, col, 0);
                mb.AddTri(pm20, pm12, p2, col, 0);
                mb.AddTri(pm01, pm12, pm20, col, 0);
            }
        }

        private static void AddFlutedSaguaroCactus(SimpleMeshBuilder mb, Vector3 basePos, float height, float rad, float yawDeg, int arms)
        {
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
            Color stemCol = new Color(0.24f, 0.44f, 0.20f, 1f);
            Color ridgeHi = new Color(0.32f, 0.54f, 0.25f, 1f);

            // Main fluted vertical column (7 height rings x 12 pleated ribs)
            AddFlutedCactusTube(mb, basePos, rot, new[]
            {
                Vector3.zero,
                Vector3.up * (height * 0.25f),
                Vector3.up * (height * 0.55f),
                Vector3.up * (height * 0.85f),
                Vector3.up * (height * 0.96f),
                Vector3.up * height
            }, new[] { rad * 0.92f, rad, rad * 1.04f, rad * 0.94f, rad * 0.65f, 0.02f }, stemCol, ridgeHi);

            // Sculpted curved upward elbow arms
            for (int a = 0; a < arms; a++)
            {
                float side = (a == 0) ? 1f : -1f;
                float armH = height * (a == 0 ? 0.44f : 0.58f);
                float reach = rad * 3.1f;
                Quaternion armRot = rot * Quaternion.Euler(0f, a * 165f + 25f, 0f);
                AddFlutedCactusTube(mb, basePos + Vector3.up * armH, armRot, new[]
                {
                    new Vector3(0f, 0f, 0f),
                    new Vector3(reach * 0.55f * side, -0.08f, 0f),
                    new Vector3(reach * side, 0.24f, 0f),
                    new Vector3(reach * 1.04f * side, height * 0.28f, 0f),
                    new Vector3(reach * 1.02f * side, height * 0.36f, 0f),
                    new Vector3(reach * 1.00f * side, height * 0.39f, 0f)
                }, new[] { rad * 0.62f, rad * 0.68f, rad * 0.74f, rad * 0.72f, rad * 0.46f, 0.02f }, stemCol, ridgeHi);
            }
        }

        private static void AddFlutedCactusTube(SimpleMeshBuilder mb, Vector3 origin, Quaternion rot, Vector3[] spine, float[] radii, Color baseCol, Color ridgeCol)
        {
            const int ribs = 12;
            Vector3[,] rings = new Vector3[spine.Length, ribs];
            Color[,]   cols  = new Color[spine.Length, ribs];

            for (int i = 0; i < spine.Length; i++)
            {
                Vector3 tang = (i < spine.Length - 1 ? spine[i + 1] - spine[i] : spine[i] - spine[i - 1]).normalized;
                Vector3 right = Vector3.Cross(tang, Vector3.forward);
                if (right.sqrMagnitude < 1e-4f) right = Vector3.right;
                right.Normalize();
                Vector3 fwd = Vector3.Cross(right, tang).normalized;

                for (int r = 0; r < ribs; r++)
                {
                    float ang = (r / (float)ribs) * Mathf.PI * 2f;
                    // Alternating pleated cactus rib peaks and shadowed grooves
                    float pleat = (r % 2 == 0) ? 1.12f : 0.84f;
                    cols[i, r] = (r % 2 == 0) ? ridgeCol : baseCol * 0.72f;
                    Vector3 offset = (right * Mathf.Cos(ang) + fwd * Mathf.Sin(ang)) * (radii[i] * pleat);
                    rings[i, r] = origin + rot * (spine[i] + offset);
                }
            }

            for (int i = 0; i < spine.Length - 1; i++)
            {
                for (int r = 0; r < ribs; r++)
                {
                    int rn = (r + 1) % ribs;
                    Vector3 a = rings[i, r], b = rings[i + 1, r], c = rings[i + 1, rn], d = rings[i, rn];
                    Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                    mb.AddQuad(a, b, c, d, n, cols[i, r], cols[i + 1, r], cols[i + 1, rn], cols[i, rn],
                        Vector2.zero, Vector2.up, Vector2.one, Vector2.right, 0);
                }
            }
        }

        private static void AddAgaveRosette(SimpleMeshBuilder mb, Vector3 pos, float scale, float yawDeg)
        {
            Color colBase = new Color(0.26f, 0.40f, 0.24f, 1f);
            Color colTip  = new Color(0.46f, 0.58f, 0.34f, 1f);
            Quaternion q  = Quaternion.Euler(0f, yawDeg, 0f);
            int leaves = 10;
            for (int i = 0; i < leaves; i++)
            {
                float a = (i / (float)leaves) * Mathf.PI * 2f;
                float tilt = (i % 2 == 0) ? 0.55f : 0.92f;
                Vector3 dir = new Vector3(Mathf.Cos(a), tilt, Mathf.Sin(a)).normalized;
                Vector3 side = new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a)) * (0.20f * scale);
                Vector3 tip = pos + q * (dir * (1.25f * scale));
                Vector3 mid = pos + q * (dir * (0.65f * scale)) + Vector3.up * (0.14f * scale);
                mb.AddTri(pos - q * side * 0.5f, tip, mid + q * side, colTip, 0);
                mb.AddTri(pos + q * side * 0.5f, mid - q * side, tip, colBase, 0);
            }
        }

        // =========================================================================
        // 4. HIGH-RES 512x512 SEAMLESS PBR NATURAL BIOME TEXTURES
        // =========================================================================
        private static void GenerateNaturalTextures()
        {
            SynthesizeBiomeTexPair("T_Biome_GraniteCliff_Albedo.png", "T_Biome_GraniteCliff_Normal.png", isGranite: true, isSand: false, isMesa: false);
            SynthesizeBiomeTexPair("T_Biome_AlpineSlope_Albedo.png",  "T_Biome_AlpineSlope_Normal.png",  isGranite: false, isSand: false, isMesa: false);
            SynthesizeBiomeTexPair("T_Biome_DesertSand_Albedo.png",   "T_Biome_DesertSand_Normal.png",   isGranite: false, isSand: true,  isMesa: false);
            SynthesizeBiomeTexPair("T_Biome_RedRockMesa_Albedo.png",  "T_Biome_RedRockMesa_Normal.png",  isGranite: false, isSand: false, isMesa: true);
        }

        private static void SynthesizeBiomeTexPair(string albName, string nrmName, bool isGranite, bool isSand, bool isMesa)
        {
            const int S = 1024;
            var alb = new Texture2D(S, S, TextureFormat.RGBA32, true, false) { wrapMode = TextureWrapMode.Repeat };
            var nrm = new Texture2D(S, S, TextureFormat.RGBA32, true, true)  { wrapMode = TextureWrapMode.Repeat };

            float[] heights = new float[S * S];
            Color[] aPx = new Color[S * S];
            Color[] nPx = new Color[S * S];

            for (int y = 0; y < S; y++)
            {
                float v = y / (float)S;
                for (int x = 0; x < S; x++)
                {
                    float u = x / (float)S;
                    int idx = y * S + x;

                    float f1 = PeriodicFbm4(u * 6f, v * 6f, 6, isSand ? 11 : isMesa ? 29 : 43);
                    float f2 = PeriodicFbm4(u * 18f, v * 18f, 18, isGranite ? 61 : 83);
                    float f3 = PeriodicFbm4(u * 48f, v * 48f, 48, 107);
                    float f4 = PeriodicFbm(u * 128f, v * 128f, 128, 149);

                    Color c;
                    float h;

                    if (isSand)
                    {
                        float warp = (f1 - 0.5f) * 0.42f + (f2 - 0.5f) * 0.18f;
                        float wavePhase = (u * 16f + v * 3f + warp) * Mathf.PI * 2f;
                        float ripple = 0.5f + 0.5f * Mathf.Sin(wavePhase + Mathf.Sin(wavePhase) * 0.32f);
                        c = Color.Lerp(new Color(0.76f, 0.55f, 0.34f), new Color(0.92f, 0.73f, 0.48f), ripple * 0.54f + f2 * 0.24f + f3 * 0.14f + f4 * 0.08f);
                        h = ripple * 0.34f + f2 * 0.30f + f3 * 0.24f + f4 * 0.12f;
                    }
                    else if (isMesa)
                    {
                        float bed = 0.5f + 0.5f * Mathf.Sin((v * 20f + (f1 - 0.5f) * 0.42f + (f2 - 0.5f) * 0.18f) * Mathf.PI * 2f);
                        float crack = Mathf.Clamp01(1f - Mathf.Abs(f2 - 0.5f) * 9.0f);
                        Color strata = Color.Lerp(new Color(0.56f, 0.24f, 0.14f), new Color(0.86f, 0.52f, 0.30f), bed);
                        c = Color.Lerp(strata, new Color(0.36f, 0.16f, 0.10f), crack * 0.54f) * (0.84f + 0.24f * f3 + 0.10f * f4);
                        h = bed * 0.42f + f2 * 0.30f + f3 * 0.18f + f4 * 0.10f - crack * 0.34f;
                    }
                    else if (isGranite)
                    {
                        // Realistic layered alpine granite: diagonal geological bedding, sharp angular fissures, quartz/lichen & micro-grain
                        float strataPhase = ((u * 0.35f + v * 1.15f) * 10f + (f1 - 0.5f) * 1.4f + (f2 - 0.5f) * 0.45f) * Mathf.PI * 2f;
                        float strata = 0.5f + 0.5f * Mathf.Sin(strataPhase);
                        float fissure1 = Mathf.Clamp01(1f - Mathf.Abs(f2 - 0.5f) * 9.5f);
                        float fissure2 = Mathf.Clamp01(1f - Mathf.Abs(f3 - 0.5f) * 11.0f);
                        float lichen = SmoothStep01(0.68f, 0.86f, f1 * 0.6f + f2 * 0.4f);

                        Color darkBasalt = new Color(0.24f, 0.26f, 0.29f);
                        Color lightQuartz = new Color(0.58f, 0.57f, 0.55f);
                        Color warmOchre = new Color(0.46f, 0.42f, 0.36f);
                        Color granite = Color.Lerp(darkBasalt, lightQuartz, strata * 0.45f + f2 * 0.35f + f3 * 0.20f);
                        granite = Color.Lerp(granite, warmOchre, lichen * 0.38f);
                        c = Color.Lerp(granite, new Color(0.12f, 0.13f, 0.15f), Mathf.Max(fissure1 * 0.65f, fissure2 * 0.40f)) * (0.86f + 0.28f * f4);
                        h = strata * 0.24f + f1 * 0.22f + f2 * 0.28f + f3 * 0.16f + f4 * 0.10f - fissure1 * 0.42f - fissure2 * 0.22f;
                    }
                    else
                    {
                        // Rich realistic alpine slope: pine-needle earth, lush meadow grass, exposed scree pebbles
                        float meadow = SmoothStep01(0.26f, 0.72f, f1 * 0.55f + f2 * 0.45f);
                        float pebble = SmoothStep01(0.64f, 0.82f, f3 * 0.65f + f4 * 0.35f);
                        Color loam = new Color(0.21f, 0.18f, 0.14f);
                        Color grass = new Color(0.20f, 0.33f, 0.14f);
                        Color scree = new Color(0.44f, 0.43f, 0.40f);
                        c = Color.Lerp(loam, grass, meadow);
                        c = Color.Lerp(c, scree, pebble * 0.48f) * (0.82f + 0.26f * f3 + 0.12f * f4);
                        h = f1 * 0.26f + f2 * 0.30f + f3 * 0.28f + f4 * 0.16f + pebble * 0.18f;
                    }

                    c.a = 1f;
                    aPx[idx] = c;
                    heights[idx] = h;
                }
            }

            float nStr = isSand ? 3.8f : (isMesa ? 5.8f : (isGranite ? 6.4f : 5.0f));
            for (int y = 0; y < S; y++)
            {
                int ym = (y - 1 + S) % S, yp = (y + 1) % S;
                for (int x = 0; x < S; x++)
                {
                    int xm = (x - 1 + S) % S, xp = (x + 1) % S;
                    float dx = (heights[y * S + xp] - heights[y * S + xm]) * nStr;
                    float dy = (heights[yp * S + x]  - heights[ym * S + x])  * nStr;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    nPx[y * S + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }

            alb.SetPixels(aPx); alb.Apply(true, false);
            nrm.SetPixels(nPx); nrm.Apply(true, false);

            File.WriteAllBytes($"{TexOutDir}/{albName}", alb.EncodeToPNG());
            File.WriteAllBytes($"{TexOutDir}/{nrmName}", nrm.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(alb);
            UnityEngine.Object.DestroyImmediate(nrm);
            AssetDatabase.Refresh();
            ConfigureTexImporter($"{TexOutDir}/{albName}", isNormal: false);
            ConfigureTexImporter($"{TexOutDir}/{nrmName}", isNormal: true);
        }

        private static void ConfigureTexImporter(string path, bool isNormal)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) return;
            imp.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.anisoLevel = 4;
            imp.SaveAndReimport();
        }

        private static float PeriodicFbm4(float x, float y, int period, int seed)
        {
            float sum = 0f, amp = 0.54f, norm = 0f;
            int p = period;
            float px = x, py = y;
            for (int o = 0; o < 4; o++)
            {
                sum  += PeriodicFbm(px, py, p, seed + o * 37) * amp;
                norm += amp;
                amp  *= 0.5f;
                px   *= 2f;
                py   *= 2f;
                p    *= 2;
            }
            return sum / norm;
        }

        private static float PeriodicFbm(float x, float y, float period, int seed)
        {
            int p = Mathf.Max(2, Mathf.RoundToInt(period));
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float xf = x - xi, yf = y - yi;
            float u = xf * xf * (3f - 2f * xf);
            float v = yf * yf * (3f - 2f * yf);

            int x0 = ((xi % p) + p) % p, x1 = (x0 + 1) % p;
            int y0 = ((yi % p) + p) % p, y1 = (y0 + 1) % p;

            float n00 = Hash(x0, y0, seed), n10 = Hash(x1, y0, seed);
            float n01 = Hash(x0, y1, seed), n11 = Hash(x1, y1, seed);
            return Mathf.Lerp(Mathf.Lerp(n00, n10, u), Mathf.Lerp(n01, n11, u), v);
        }

        private static float Hash(int x, int y, int seed)
        {
            uint n = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
            n = (n ^ (n >> 13)) * 1274126177u;
            return ((n ^ (n >> 16)) & 0xFFFFu) / 65535f;
        }

        private static Material CreateBiomeMat(string path, Shader sh, string priAlb, string priNrm, string stpAlb, string stpNrm,
            float flatScale, float steepScale, Color flatTint, Color steepTint, float smoothFlat, float smoothSteep, bool isDesert)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            else if (sh != null && m.shader != sh) m.shader = sh;

            m.SetTexture("_PrimaryAlbedo", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexOutDir}/{priAlb}"));
            m.SetTexture("_PrimaryNormal", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexOutDir}/{priNrm}"));
            m.SetTexture("_SteepAlbedo",   AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexOutDir}/{stpAlb}"));
            m.SetTexture("_SteepNormal",   AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexOutDir}/{stpNrm}"));
            m.SetFloat("_FlatScale", flatScale);
            m.SetFloat("_SteepScale", steepScale);
            m.SetFloat("_BumpStrength", 1.55f);
            m.SetColor("_FlatTint", flatTint);
            m.SetColor("_SteepTint", steepTint);
            m.SetFloat("_SmoothFlat", smoothFlat);
            m.SetFloat("_SmoothSteep", smoothSteep);
            m.SetFloat("_IsDesertMode", isDesert ? 1f : 0f);
            m.SetFloat("_FogFadeFactor", 1.0f);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        private static Material CreateDesertFloraMat()
        {
            string path = $"{MatOutDir}/Mat_Env_DesertFlora.mat";
            Shader sh = Shader.Find("EndlessCarDriving/URP_EnvFoliageMountain");
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            else if (sh != null && m.shader != sh) m.shader = sh;

            m.SetTexture("_BaseMap", Texture2D.whiteTexture);
            m.SetTexture("_BumpMap", null);
            m.SetFloat("_UseWorldXZUV", 0f);
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_AlphaClip", 0f);
            m.SetFloat("_CullMode", 0f); // Double-sided Agave blades + closed Saguaro ribs
            m.SetFloat("_Smoothness", 0.24f);
            m.SetFloat("_WindStrength", 0.05f);
            m.SetFloat("_SubsurfaceStrength", 0.22f);
            m.SetFloat("_AtmosphereBlend", 0f);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        public static ProceduralPropLibrary BuildProceduralPropLibrary(Mesh pineMesh, Material[] pineMats, Material matCurbConcrete)
        {
            Directory.CreateDirectory(TexOutDir);
            Directory.CreateDirectory(MatOutDir);
            Directory.CreateDirectory(MeshOutDir);

            GenerateNaturalTextures();

            Shader biomeShader = Shader.Find("EndlessCarDriving/URP_BiomeTerrain");
            var lib = new ProceduralPropLibrary
            {
                pineMats = pineMats,
                matCurbConcrete = matCurbConcrete,
                matMountainTerrain = CreateBiomeMat(
                    $"{MatOutDir}/Mat_Env_MountainTerrain.mat", biomeShader,
                    "T_Biome_AlpineSlope_Albedo.png", "T_Biome_AlpineSlope_Normal.png",
                    "T_Biome_GraniteCliff_Albedo.png", "T_Biome_GraniteCliff_Normal.png",
                    0.095f, 0.048f, Color.white, Color.white, 0.12f, 0.24f, isDesert: false),
                matDesertTerrain = CreateBiomeMat(
                    $"{MatOutDir}/Mat_Env_DesertTerrain.mat", biomeShader,
                    "T_Biome_DesertSand_Albedo.png", "T_Biome_DesertSand_Normal.png",
                    "T_Biome_RedRockMesa_Albedo.png", "T_Biome_RedRockMesa_Normal.png",
                    0.145f, 0.055f, Color.white, Color.white, 0.18f, 0.20f, isDesert: true),
                matDesertFlora = CreateDesertFloraMat()
            };

            // 1. Subdiv-2 (320-tri) organic cragged boulders (normalized unit radius ~1m, base settled at y~0)
            Color boulderCol = new Color(1.0f, 0.45f, 0.0f, 0.90f);
            for (int i = 0; i < 4; i++)
            {
                var mb = new SimpleMeshBuilder();
                AddSculptedRockIcosphereSub2(mb, new Vector3(0f, 0.35f, 0f), new Vector3(1.12f, 0.82f, 1.0f), i * 37f, 300 + i * 71, boulderCol);
                lib.boulderMeshes[i] = SaveMeshAsset(mb.ToMesh($"Mesh_Prop_Boulder_{i}", recalcNormals: true),
                    $"{MeshOutDir}/Mesh_Prop_Boulder_{i}.asset");
            }

            // 2. 32-sided fluted Navajo sandstone Monument-Valley mesas/buttes (smooth normals, base at y=0)
            Color mesaCol = new Color(1.0f, 0.5f, 0.0f, 0.94f);
            float[] mesaRx = { 1.00f, 1.15f, 0.88f, 1.25f };
            float[] mesaRz = { 0.86f, 0.92f, 1.05f, 0.84f };
            for (int i = 0; i < 4; i++)
            {
                var mb = new SimpleMeshBuilder();
                AddStratifiedMesa(mb, Vector3.zero, mesaRx[i], mesaRz[i], 2.2f, 32, 41 + i * 29, mesaCol);
                lib.mesaMeshes[i] = SaveMeshAsset(mb.ToMesh($"Mesh_Prop_Mesa_{i}", recalcNormals: false),
                    $"{MeshOutDir}/Mesh_Prop_Mesa_{i}.asset");
            }

            // 3. 18-segment curved natural sandstone arch
            {
                var mb = new SimpleMeshBuilder();
                AddSculptedSandstoneArch18(mb, Vector3.zero, spanRadius: 16f, tubeRadius: 3.4f, yawDeg: 0f, mesaCol);
                lib.sandstoneArchMesh = SaveMeshAsset(mb.ToMesh("Mesh_Prop_SandstoneArch", recalcNormals: true),
                    $"{MeshOutDir}/Mesh_Prop_SandstoneArch.asset");
            }

            // 4. Fluted Saguaro cacti (0 = 1-arm, 1 = 2-arm) & Agave rosette
            for (int i = 0; i < 2; i++)
            {
                var mb = new SimpleMeshBuilder();
                AddFlutedSaguaroCactus(mb, Vector3.zero, height: 4.8f + i * 0.9f, rad: 0.34f, yawDeg: 0f, arms: i + 1);
                lib.saguaroMeshes[i] = SaveMeshAsset(mb.ToMesh($"Mesh_Prop_Saguaro_{i}", recalcNormals: true),
                    $"{MeshOutDir}/Mesh_Prop_Saguaro_{i}.asset");
            }
            {
                var mb = new SimpleMeshBuilder();
                AddAgaveRosette(mb, Vector3.zero, scale: 1.0f, yawDeg: 0f);
                lib.agaveMesh = SaveMeshAsset(mb.ToMesh("Mesh_Prop_Agave", recalcNormals: true),
                    $"{MeshOutDir}/Mesh_Prop_Agave.asset");
            }

            // 5. Continuous 120m concrete highway curbs at +/-12.70m
            lib.gutter120mMesh = BuildGutter120mMesh();

            // 6. Downloaded 3D Tree & Bush Models (normalized upright at Y=0, instanced URP materials)
            BuildDownloadedFoliageAssets(lib);

            AssetDatabase.SaveAssets();
            return lib;
        }

        private static void BuildDownloadedFoliageAssets(ProceduralPropLibrary lib)
        {
            const string firDir = "Assets/EndlessCarDriving/Models/Trees/5/realistic-fir-trees-pack-lods-gameready";
            const string firFbx = firDir + "/source/Christmass trees pack.fbx";
            const string firTex = firDir + "/textures";

            Shader lit = Shader.Find("EndlessCarDriving/URP_EnvFoliageRealistic");
            if (lit == null) lit = Shader.Find("Universal Render Pipeline/Lit");
            Material firBark = CreateOrUpdateFoliageMat($"{MatOutDir}/Mat_Env_RealFirBark.mat", lit,
                $"{firTex}/BarkAlbedo.png", $"{firTex}/Bark_normal.png", alphaClip: false, doubleSided: false, smoothness: 0.14f,
                canopySmoothness: 0.0f, windStrength: 0.0f);
            Material firBranches = CreateOrUpdateFoliageMat($"{MatOutDir}/Mat_Env_RealFirBranches.mat", lit,
                $"{firTex}/BrunchesAlbedo.png", $"{firTex}/Brunches_normal.png", alphaClip: true, doubleSided: true, smoothness: 0.10f,
                canopySmoothness: 0.56f, windStrength: 0.022f, edgeSoftness: 0.62f);
            lib.firTreeMats = new[] { firBark, firBranches };

            GameObject firRoot = AssetDatabase.LoadAssetAtPath<GameObject>(firFbx);
            if (firRoot != null)
            {
                // Use LOD2 meshes (2x lighter than LOD1 -> solid 70+ FPS in VR!)
                string[] firNames = { "Christmas tree_LOD2", "Christmas tree_2_LOD2", "Christmas tree_3_LOD2" };
                for (int i = 0; i < firNames.Length; i++)
                    lib.firTreeMeshes[i] = ExtractNormalizedNodeMesh(firRoot, firNames[i], $"Mesh_RealFir_{i}", targetHeight: 11.5f - i * 1.1f);

                string[] bushNames = { "Christmas tree_7_LOD2", "Christmas tree_9_LOD2" };
                for (int i = 0; i < bushNames.Length; i++)
                    lib.bushMeshes[i] = ExtractNormalizedNodeMesh(firRoot, bushNames[i], $"Mesh_RealBush_{i}", targetHeight: 1.85f);
            }

            // Folder 1: Lightweight realistic 2-submesh trees (~580 tris each!)
            const string t1Dir = "Assets/EndlessCarDriving/Models/Trees/1";
            Material t1Bark = CreateOrUpdateFoliageMat($"{MatOutDir}/Mat_Env_Tree1Bark.mat", lit,
                $"{t1Dir}/textures/Bark_baseColor.jpeg", $"{t1Dir}/textures/Bark_normal.png", alphaClip: false, doubleSided: false, smoothness: 0.14f,
                canopySmoothness: 0.0f, windStrength: 0.0f);
            Material t1Leaf = CreateOrUpdateFoliageMat($"{MatOutDir}/Mat_Env_Tree1Leaf.mat", lit,
                $"{t1Dir}/textures/Leaf_baseColor.png", $"{t1Dir}/textures/Leaf_normal.png", alphaClip: true, doubleSided: true, smoothness: 0.10f,
                new Color(0.68f, 0.76f, 0.62f, 1f), canopySmoothness: 0.64f, windStrength: 0.025f, edgeSoftness: 0.68f);
            lib.tree1Mats = new[] { t1Bark, t1Leaf };

            GameObject t1Root = AssetDatabase.LoadAssetAtPath<GameObject>($"{t1Dir}/1.fbx");
            if (t1Root != null)
            {
                lib.tree1Meshes[0] = ExtractCombinedNodesMesh(t1Root, new[] { "Object_7" }, new[] { "Object_8" }, "Mesh_Tree1_A", targetHeight: 10.2f);
                lib.tree1Meshes[1] = ExtractCombinedNodesMesh(t1Root, new[] { "Object_10" }, new[] { "Object_11" }, "Mesh_Tree1_B", targetHeight: 9.4f);
            }

            // Folder 4: Hero Maple tree (trunk Object_10 + solid 3D leaf canopy Object_4, Object_6, Object_9)
            const string t4Dir = "Assets/EndlessCarDriving/Models/Trees/4";
            Material t4Bark = CreateOrUpdateFoliageMat($"{MatOutDir}/Mat_Env_Tree4Bark.mat", lit,
                $"{t4Dir}/textures/Vegetation_Bark_Maple_1_baseColor.jpeg", null, alphaClip: false, doubleSided: false, smoothness: 0.14f,
                canopySmoothness: 0.0f, windStrength: 0.0f);
            Material t4Leaf = CreateOrUpdateFoliageMat($"{MatOutDir}/Mat_Env_Tree4Leaf.mat", lit,
                $"{t4Dir}/textures/material_baseColor.png", null, alphaClip: false, doubleSided: true, smoothness: 0.08f,
                new Color(0.56f, 0.66f, 0.48f, 1f), canopySmoothness: 0.72f, windStrength: 0.022f, edgeSoftness: 0.0f);
            lib.tree4Mats = new[] { t4Bark, t4Leaf };

            GameObject t4Root = AssetDatabase.LoadAssetAtPath<GameObject>($"{t4Dir}/4.fbx");
            if (t4Root != null)
            {
                lib.tree4Mesh = ExtractCombinedNodesMesh(t4Root, new[] { "Object_10" }, new[] { "Object_4", "Object_6", "Object_9" }, "Mesh_Tree4_Maple", targetHeight: 11.2f);
            }

            const string t3Dir = "Assets/EndlessCarDriving/Models/Trees/3/trees-low-poly";
            Material t3Bark = CreateOrUpdateFoliageMat($"{MatOutDir}/Mat_Env_Tree3Bark.mat", lit,
                $"{t3Dir}/textures/bark03.png", $"{t3Dir}/textures/bark03_n.png", alphaClip: false, doubleSided: false, smoothness: 0.14f,
                canopySmoothness: 0.0f, windStrength: 0.0f);
            Material t3Leaves = CreateOrUpdateFoliageMat($"{MatOutDir}/Mat_Env_Tree3Leaves.mat", lit,
                $"{t3Dir}/textures/1234.png", null, alphaClip: true, doubleSided: true, smoothness: 0.10f,
                new Color(0.58f, 0.68f, 0.50f, 1f), canopySmoothness: 0.62f, windStrength: 0.024f, edgeSoftness: 0.60f);
            lib.cityDeciduousTreeMats = new[] { t3Bark, t3Leaves };

            GameObject t3Root = AssetDatabase.LoadAssetAtPath<GameObject>($"{t3Dir}/source/trees.fbx");
            if (t3Root != null)
            {
                lib.cityDeciduousTreeMesh = ExtractNormalizedNodeMesh(t3Root, "tree4", "Mesh_RealCityTree", targetHeight: 9.8f);
            }
        }

        private static Material CreateOrUpdateFoliageMat(string path, Shader sh, string baseMapPath, string normalMapPath,
            bool alphaClip, bool doubleSided, float smoothness, Color? baseColorOverride = null,
            float canopySmoothness = 0.0f, float windStrength = 0.0f, float edgeSoftness = 0.55f)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            else if (sh != null && m.shader != sh) m.shader = sh;

            Texture2D baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(baseMapPath);
            if (baseTex != null)
            {
                var imp = AssetImporter.GetAtPath(baseMapPath) as TextureImporter;
                if (imp != null)
                {
                    bool changed = imp.anisoLevel < 8 || imp.filterMode != FilterMode.Trilinear;
                    if (alphaClip && (!imp.mipMapsPreserveCoverage || Mathf.Abs(imp.alphaTestReferenceValue - 0.34f) > 0.02f))
                        changed = true;
                    if (changed)
                    {
                        imp.filterMode = FilterMode.Trilinear;
                        imp.anisoLevel = 8;
                        if (alphaClip)
                        {
                            imp.mipMapsPreserveCoverage = true;
                            imp.alphaTestReferenceValue = 0.34f;
                        }
                        imp.SaveAndReimport();
                    }
                }
                m.SetTexture("_BaseMap", baseTex);
            }
            if (!string.IsNullOrEmpty(normalMapPath))
            {
                ConfigureTexImporter(normalMapPath, isNormal: true);
                Texture2D nrmTex = AssetDatabase.LoadAssetAtPath<Texture2D>(normalMapPath);
                if (nrmTex != null) { m.SetTexture("_BumpMap", nrmTex); m.EnableKeyword("_NORMALMAP"); }
            }
            else
            {
                m.SetTexture("_BumpMap", null);
                m.DisableKeyword("_NORMALMAP");
            }

            m.SetColor("_BaseColor", baseColorOverride ?? Color.white);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_BumpScale", alphaClip ? 0.45f : 0.75f);
            m.SetFloat("_EdgeSoftness", alphaClip ? edgeSoftness : 0.0f);
            m.SetFloat("_CanopySmoothness", canopySmoothness);
            m.SetFloat("_MipBiasClose", alphaClip ? 0.15f : 0.0f);
            m.SetFloat("_MipBiasFar", alphaClip ? 0.85f : 0.15f);
            m.SetFloat("_WindStrength", windStrength);
            m.SetFloat("_SubsurfaceStrength", alphaClip || canopySmoothness > 0.1f ? 0.36f : 0.12f);
            m.SetFloat("_NightDim", 0.62f);
            m.SetFloat("_AlphaClip", alphaClip ? 1f : 0f);
            m.SetFloat("_Cutoff", 0.34f);
            if (alphaClip) m.EnableKeyword("_ALPHATEST_ON");
            else m.DisableKeyword("_ALPHATEST_ON");
            m.SetFloat("_Cull", doubleSided ? 0f : 2f);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        private static Mesh ExtractNormalizedNodeMesh(GameObject fbxRoot, string nodeName, string outMeshName, float targetHeight)
        {
            GameObject inst = UnityEngine.Object.Instantiate(fbxRoot);
            try
            {
                Transform target = null;
                foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == nodeName) { target = t; break; }
                }
                if (target == null) return null;

                var mf = target.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) return null;

                Mesh src = mf.sharedMesh;
                Matrix4x4 ltw = target.localToWorldMatrix;

                Vector3[] srcV = src.vertices;
                Vector3[] srcN = src.normals;
                Vector2[] srcU = src.uv;

                Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                Vector3[] worldV = new Vector3[srcV.Length];
                for (int i = 0; i < srcV.Length; i++)
                {
                    Vector3 p = ltw.MultiplyPoint3x4(srcV[i]);
                    worldV[i] = p;
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }

                float h = Mathf.Max(0.01f, max.y - min.y);
                float scale = targetHeight / h;
                Vector3 centerXZ = new Vector3((min.x + max.x) * 0.5f, min.y, (min.z + max.z) * 0.5f);

                Vector3[] dstV = new Vector3[srcV.Length];
                Vector3[] dstN = new Vector3[srcV.Length];
                Matrix4x4 invT = ltw.inverse.transpose;
                for (int i = 0; i < srcV.Length; i++)
                {
                    dstV[i] = (worldV[i] - centerXZ) * scale;
                    dstN[i] = (srcN != null && i < srcN.Length) ? invT.MultiplyVector(srcN[i]).normalized : Vector3.up;
                }

                Mesh m = new Mesh { name = outMeshName };
                if (dstV.Length > 65534) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.vertices = dstV;
                m.normals = dstN;
                if (srcU != null && srcU.Length == dstV.Length) m.uv = srcU;
                m.subMeshCount = src.subMeshCount;
                for (int s = 0; s < src.subMeshCount; s++)
                    m.SetTriangles(src.GetTriangles(s), s);
                m.RecalculateBounds();
                m.RecalculateTangents();
                return SaveMeshAsset(m, $"{MeshOutDir}/{outMeshName}.asset");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        private static Mesh ExtractCombinedNodesMesh(GameObject fbxRoot, string[] trunkNodes, string[] leafNodes, string outMeshName, float targetHeight)
        {
            GameObject inst = UnityEngine.Object.Instantiate(fbxRoot);
            try
            {
                var allTransforms = inst.GetComponentsInChildren<Transform>(true);
                var allPos = new List<Vector3>(4096);
                var allNrm = new List<Vector3>(4096);
                var allUv = new List<Vector2>(4096);
                var sub0 = new List<int>(2048);
                var sub1 = new List<int>(4096);

                Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

                void AppendGroup(string[] names, List<int> dstTris)
                {
                    foreach (string nName in names)
                    {
                        Transform t = null;
                        foreach (var tr in allTransforms)
                            if (tr.name == nName) { t = tr; break; }
                        if (t == null) continue;
                        var mf = t.GetComponent<MeshFilter>();
                        if (mf == null || mf.sharedMesh == null) continue;

                        Mesh src = mf.sharedMesh;
                        Matrix4x4 ltw = t.localToWorldMatrix;
                        Matrix4x4 invT = ltw.inverse.transpose;
                        Vector3[] sv = src.vertices;
                        Vector3[] sn = src.normals;
                        Vector2[] su = src.uv;
                        int baseIdx = allPos.Count;

                        for (int i = 0; i < sv.Length; i++)
                        {
                            Vector3 p = ltw.MultiplyPoint3x4(sv[i]);
                            allPos.Add(p);
                            allNrm.Add((sn != null && i < sn.Length) ? invT.MultiplyVector(sn[i]).normalized : Vector3.up);
                            allUv.Add((su != null && i < su.Length) ? su[i] : Vector2.zero);
                            min = Vector3.Min(min, p);
                            max = Vector3.Max(max, p);
                        }
                        int[] tris = src.triangles;
                        for (int i = 0; i < tris.Length; i++)
                            dstTris.Add(baseIdx + tris[i]);
                    }
                }

                AppendGroup(trunkNodes, sub0);
                AppendGroup(leafNodes, sub1);
                if (allPos.Count == 0) return null;

                float h = Mathf.Max(0.01f, max.y - min.y);
                float scale = targetHeight / h;
                Vector3 baseCenter = new Vector3((min.x + max.x) * 0.5f, min.y, (min.z + max.z) * 0.5f);
                for (int i = 0; i < allPos.Count; i++)
                    allPos[i] = (allPos[i] - baseCenter) * scale;

                Mesh m = new Mesh { name = outMeshName };
                if (allPos.Count > 65534) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(allPos);
                m.SetNormals(allNrm);
                m.SetUVs(0, allUv);
                m.subMeshCount = 2;
                m.SetTriangles(sub0, 0);
                m.SetTriangles(sub1, 1);
                m.RecalculateBounds();
                m.RecalculateTangents();
                return SaveMeshAsset(m, $"{MeshOutDir}/{outMeshName}.asset");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        private static void AddSculptedRockIcosphereSub2(SimpleMeshBuilder mb, Vector3 center, Vector3 scale, float yawDeg, int seed, Color col)
        {
            float phi = (1f + Mathf.Sqrt(5f)) * 0.5f;
            Vector3[] baseVerts =
            {
                new Vector3(-1,  phi, 0), new Vector3( 1,  phi, 0), new Vector3(-1, -phi, 0), new Vector3( 1, -phi, 0),
                new Vector3(0, -1,  phi), new Vector3(0,  1,  phi), new Vector3(0, -1, -phi), new Vector3(0,  1, -phi),
                new Vector3( phi, 0, -1), new Vector3( phi, 0,  1), new Vector3(-phi, 0, -1), new Vector3(-phi, 0,  1)
            };
            int[] baseTris =
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11,
                1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9,
                4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
            };

            Quaternion q = Quaternion.Euler(0f, yawDeg, 0f);
            Vector3 Warp(Vector3 d)
            {
                d.Normalize();
                float crag = 0.78f
                           + 0.22f * Mathf.Sin(d.x * 4.1f + seed) * Mathf.Cos(d.z * 3.6f - seed * 0.5f)
                           + 0.13f * Mathf.Sin(d.y * 5.7f + seed * 1.3f)
                           + 0.07f * Mathf.Cos((d.x + d.y) * 9.3f - seed * 2.1f);
                if (d.y < -0.22f) crag *= 0.68f;
                return center + q * Vector3.Scale(d * crag, scale);
            }

            void EmitSub1(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 ab = (a + b).normalized;
                Vector3 bc = (b + c).normalized;
                Vector3 ca = (c + a).normalized;
                mb.AddTri(Warp(a), Warp(ab), Warp(ca), col, 0);
                mb.AddTri(Warp(ab), Warp(b), Warp(bc), col, 0);
                mb.AddTri(Warp(ca), Warp(bc), Warp(c), col, 0);
                mb.AddTri(Warp(ab), Warp(bc), Warp(ca), col, 0);
            }

            for (int t = 0; t < baseTris.Length; t += 3)
            {
                Vector3 v0 = baseVerts[baseTris[t]].normalized;
                Vector3 v1 = baseVerts[baseTris[t + 1]].normalized;
                Vector3 v2 = baseVerts[baseTris[t + 2]].normalized;
                Vector3 m01 = (v0 + v1).normalized;
                Vector3 m12 = (v1 + v2).normalized;
                Vector3 m20 = (v2 + v0).normalized;

                EmitSub1(v0, m01, m20);
                EmitSub1(m01, v1, m12);
                EmitSub1(m20, m12, v2);
                EmitSub1(m01, m12, m20);
            }
        }

        private static void AddSculptedSandstoneArch18(SimpleMeshBuilder mb, Vector3 baseCenter, float spanRadius, float tubeRadius, float yawDeg, Color col)
        {
            const int arcSegs = 18;
            const int ringSegs = 12;
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
            Vector3[,] rings = new Vector3[arcSegs + 1, ringSegs];

            for (int i = 0; i <= arcSegs; i++)
            {
                float t = i / (float)arcSegs;
                float theta = Mathf.Lerp(-0.08f * Mathf.PI, 1.08f * Mathf.PI, t);
                Vector3 spine = new Vector3(Mathf.Cos(theta) * spanRadius, Mathf.Sin(theta) * spanRadius * 1.15f, 0f);
                Vector3 tang  = new Vector3(-Mathf.Sin(theta), Mathf.Cos(theta) * 1.15f, 0f).normalized;
                Vector3 binrm = Vector3.Cross(tang, Vector3.forward).normalized;

                float rMul = Mathf.Lerp(1.55f, 0.78f, Mathf.Sin(t * Mathf.PI));
                for (int j = 0; j < ringSegs; j++)
                {
                    float phi = (j / (float)ringSegs) * Mathf.PI * 2f;
                    float crag = 1f + 0.16f * Mathf.Sin(phi * 3f + i * 1.1f);
                    Vector3 offset = (binrm * Mathf.Cos(phi) + Vector3.forward * Mathf.Sin(phi)) * (tubeRadius * rMul * crag);
                    rings[i, j] = baseCenter + rot * (spine + offset);
                }
            }

            for (int i = 0; i < arcSegs; i++)
            {
                for (int j = 0; j < ringSegs; j++)
                {
                    int jn = (j + 1) % ringSegs;
                    Vector3 a = rings[i, j], b = rings[i + 1, j], c = rings[i + 1, jn], d = rings[i, jn];
                    Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                    mb.AddQuad(a, b, c, d, n, col, col, col, col, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, 0);
                }
            }
        }

        private static Mesh BuildGutter120mMesh()
        {
            var mb = new SimpleMeshBuilder();
            Color curbCol = new Color(0.58f, 0.59f, 0.60f, 1f);
            const int zSegs = 12;
            const float zLen = 120f;
            const float curbW = 0.45f;
            const float curbH = 0.18f;

            for (int side = -1; side <= 1; side += 2)
            {
                float xIn = side * 12.70f;
                float xOut = side * (12.70f + curbW);
                float xMin = Mathf.Min(xIn, xOut);
                float xMax = Mathf.Max(xIn, xOut);

                for (int i = 0; i < zSegs; i++)
                {
                    float z0 = (i / (float)zSegs) * zLen;
                    float z1 = ((i + 1) / (float)zSegs) * zLen;
                    // Top face
                    mb.AddQuad(
                        new Vector3(xMin, curbH, z0), new Vector3(xMin, curbH, z1),
                        new Vector3(xMax, curbH, z1), new Vector3(xMax, curbH, z0),
                        Vector3.up, curbCol, curbCol, curbCol, curbCol,
                        Vector2.zero, Vector2.up, Vector2.one, Vector2.right, 0);
                    // Inner road-facing vertical face
                    if (side < 0)
                    {
                        mb.AddQuad(
                            new Vector3(xMax, 0f, z0), new Vector3(xMax, curbH, z0),
                            new Vector3(xMax, curbH, z1), new Vector3(xMax, 0f, z1),
                            Vector3.right, curbCol, curbCol, curbCol, curbCol,
                            Vector2.zero, Vector2.up, Vector2.one, Vector2.right, 0);
                    }
                    else
                    {
                        mb.AddQuad(
                            new Vector3(xMin, 0f, z1), new Vector3(xMin, curbH, z1),
                            new Vector3(xMin, curbH, z0), new Vector3(xMin, 0f, z0),
                            Vector3.left, curbCol, curbCol, curbCol, curbCol,
                            Vector2.zero, Vector2.up, Vector2.one, Vector2.right, 0);
                    }
                }
            }
            return SaveMeshAsset(mb.ToMesh("Mesh_Biome_Gutter120m", recalcNormals: false),
                $"{MeshOutDir}/Mesh_Biome_Gutter120m.asset");
        }

        private static Mesh SaveMeshAsset(Mesh m, string path)
        {
            Mesh old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (old != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
    }
}
#endif
