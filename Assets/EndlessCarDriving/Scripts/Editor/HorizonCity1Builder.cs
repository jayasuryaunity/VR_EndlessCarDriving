#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Generates 100% enclosed, 360-degree watertight, high-detail real-life skyscrapers & urban blocks
    /// backed by freshly synthesized 512x512 PBR Texture2DArrays (Albedo, Tangent Normal, Roughness/Window/Signage Mask):
    /// - Zero hollow shells, zero open photogrammetry walls, zero torn grime stains from any driver/mirror angle.
    /// - Physical exterior mullions, structural pilasters, stone podium colonnades, setbacks, cornices & rooftop spires.
    /// - Outputs single-draw-call corridor strips (Mesh_RealCity_Strip_0..3), Bayfront towers & Far Harbor Skyline.
    /// </summary>
    public static class HorizonCity1Builder
    {
        private const string TexOutDir = "Assets/EndlessCarDriving/Textures/Environment";
        private const string MatOutDir = "Assets/EndlessCarDriving/Materials/Environment";
        private const string MeshOutDir = "Assets/EndlessCarDriving/Meshes/Environment";

        // 1 UV unit = 4 bays (2.6m * 4 = 10.4m) horizontally x 4 stories (3.4m * 4 = 13.6m) vertically
        private const float UvMetersU = 10.4f;
        private const float UvMetersV = 13.6f;

        private enum ArchSlice
        {
            ObsidianSteelGlass   = 0,
            SapphireChromeGlass  = 1,
            TravertineBronzeGlass = 2,
            BasaltAmberGlass     = 3,
            CleanConcreteBalcony = 4,
            ModernBrickLoft      = 5,
            StonePodiumLouver    = 6,
            RetailShowroomBase   = 7
        }

        private sealed class ArchMeshBuilder
        {
            private readonly List<Vector3> verts = new List<Vector3>(32768);
            private readonly List<Vector3> norms = new List<Vector3>(32768);
            private readonly List<Vector2> uv0   = new List<Vector2>(32768);
            private readonly List<Vector2> uv1   = new List<Vector2>(32768); // x = sliceIdx, y = buildingSeed
            private readonly List<Vector2> uv2   = new List<Vector2>(32768); // x = heightNorm (0..1), y = tierFlag
            private readonly List<Color>   cols  = new List<Color>(32768);   // rgb = tint, a = ground/cavity AO
            private readonly List<int>     tris  = new List<int>(65536);

            public int TriCount => tris.Count / 3;

            private float curSeed, curTier, curBaseY, curMaxH;
            private Color curTint = Color.white;

            public void BeginBuilding(float baseY, float maxHeight, float seed, float tierFlag, Color tint)
            {
                curBaseY = baseY;
                curMaxH  = Mathf.Max(8f, maxHeight);
                curSeed  = seed;
                curTier  = tierFlag;
                curTint  = tint;
            }

            public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, ArchSlice slice, float aoMul = 1f)
            {
                Vector3 right = Mathf.Abs(n.y) > 0.7f ? Vector3.right : Vector3.Cross(Vector3.up, n).normalized;
                Vector3 upAxis = Mathf.Abs(n.y) > 0.7f ? Vector3.forward : Vector3.up;

                AddQuadExplicitUv(a, b, c, d, n,
                    ProjectWorldUv(a, right, upAxis),
                    ProjectWorldUv(b, right, upAxis),
                    ProjectWorldUv(c, right, upAxis),
                    ProjectWorldUv(d, right, upAxis),
                    slice, aoMul);
            }

            private static Vector2 ProjectWorldUv(Vector3 p, Vector3 right, Vector3 upAxis)
            {
                return new Vector2(Vector3.Dot(p, right) / UvMetersU, Vector3.Dot(p, upAxis) / UvMetersV);
            }

            private void AddQuadExplicitUv(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n,
                Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, ArchSlice slice, float aoMul)
            {
                int i = verts.Count;
                AddVert(a, n, ua, slice, aoMul);
                AddVert(b, n, ub, slice, aoMul);
                AddVert(c, n, uc, slice, aoMul);
                AddVert(d, n, ud, slice, aoMul);
                tris.Add(i);     tris.Add(i + 1); tris.Add(i + 2);
                tris.Add(i);     tris.Add(i + 2); tris.Add(i + 3);
            }

            private void AddVert(Vector3 p, Vector3 n, Vector2 u0, ArchSlice slice, float aoMul)
            {
                float relY = p.y - curBaseY;
                float hNorm = Mathf.Clamp01(relY / curMaxH);
                float ao = Mathf.Lerp(0.68f, 1.0f, Mathf.Clamp01(relY / 10f)) * aoMul;

                verts.Add(p);
                norms.Add(n);
                uv0.Add(u0);
                uv1.Add(new Vector2((int)slice, curSeed));
                uv2.Add(new Vector2(hNorm, curTier));
                cols.Add(new Color(curTint.r, curTint.g, curTint.b, Mathf.Clamp01(ao)));
            }

            /// <summary>Watertight 6-faced axis-aligned or Y-rotated closed volume with world-projected UVs.</summary>
            public void AddBox(Vector3 center, Vector3 size, float yawDeg, ArchSlice wallSlice, ArchSlice capSlice, float aoMul = 1f)
            {
                Vector3 h = size * 0.5f;
                Quaternion q = Quaternion.Euler(0f, yawDeg, 0f);
                Vector3 P(float x, float y, float z) => center + q * new Vector3(x * h.x, y * h.y, z * h.z);
                Vector3 N(float x, float y, float z) => (q * new Vector3(x, y, z)).normalized;

                // -Z (South), +Z (North), -X (West), +X (East), +Y (Top), -Y (Bottom)
                AddQuad(P(-1,-1,-1), P(-1, 1,-1), P( 1, 1,-1), P( 1,-1,-1), N( 0, 0,-1), wallSlice, aoMul);
                AddQuad(P( 1,-1, 1), P( 1, 1, 1), P(-1, 1, 1), P(-1,-1, 1), N( 0, 0, 1), wallSlice, aoMul);
                AddQuad(P(-1,-1, 1), P(-1, 1, 1), P(-1, 1,-1), P(-1,-1,-1), N(-1, 0, 0), wallSlice, aoMul);
                AddQuad(P( 1,-1,-1), P( 1, 1,-1), P( 1, 1, 1), P( 1,-1, 1), N( 1, 0, 0), wallSlice, aoMul);
                AddQuad(P(-1, 1,-1), P(-1, 1, 1), P( 1, 1, 1), P( 1, 1,-1), N( 0, 1, 0), capSlice,  aoMul);
                AddQuad(P(-1,-1, 1), P(-1,-1,-1), P( 1,-1,-1), P( 1,-1, 1), N( 0,-1, 0), capSlice,  aoMul * 0.8f);
            }

            /// <summary>Watertight chamfered octagonal prism (cut corners look high-detail architectural).</summary>
            public void AddChamferedBox(Vector3 center, Vector3 size, float chamferRatio, float yawDeg, ArchSlice wallSlice, ArchSlice capSlice)
            {
                float hw = size.x * 0.5f, hd = size.z * 0.5f, hy = size.y * 0.5f;
                float c = Mathf.Min(hw, hd) * Mathf.Clamp(chamferRatio, 0.05f, 0.38f);
                Quaternion q = Quaternion.Euler(0f, yawDeg, 0f);

                Vector2[] ring =
                {
                    new Vector2(-hw + c, -hd),
                    new Vector2( hw - c, -hd),
                    new Vector2( hw,     -hd + c),
                    new Vector2( hw,      hd - c),
                    new Vector2( hw - c,  hd),
                    new Vector2(-hw + c,  hd),
                    new Vector2(-hw,      hd - c),
                    new Vector2(-hw,     -hd + c)
                };

                AddClosedPrism(center, ring, size.y, q, wallSlice, capSlice);
            }

            /// <summary>Watertight multi-sided elliptical / cylindrical architectural tower drum or spire.</summary>
            public void AddEllipticalDrum(Vector3 bottomCenter, float rxBot, float rzBot, float rxTop, float rzTop, float height, int sides, float yawDeg, ArchSlice wallSlice, ArchSlice capSlice)
            {
                Quaternion q = Quaternion.Euler(0f, yawDeg, 0f);
                float[] uStops = new float[sides + 1];
                Vector3[] bot = new Vector3[sides + 1];
                Vector3[] top = new Vector3[sides + 1];
                Vector3[] nrm = new Vector3[sides + 1];

                float circum = 2f * Mathf.PI * ((rxBot + rzBot + rxTop + rzTop) * 0.25f);
                for (int i = 0; i <= sides; i++)
                {
                    float a = (i / (float)sides) * Mathf.PI * 2f;
                    float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    bot[i] = bottomCenter + q * new Vector3(ca * rxBot, 0f, sa * rzBot);
                    top[i] = bottomCenter + q * new Vector3(ca * rxTop, height, sa * rzTop);
                    nrm[i] = (q * new Vector3(ca / Mathf.Max(0.2f, rxBot), 0f, sa / Mathf.Max(0.2f, rzBot))).normalized;
                    uStops[i] = (i / (float)sides) * (circum / UvMetersU);
                }

                float v0 = bottomCenter.y / UvMetersV;
                float v1 = (bottomCenter.y + height) / UvMetersV;

                for (int i = 0; i < sides; i++)
                {
                    int idx = verts.Count;
                    // Moving from i to i+1 around (cos, sin) progresses +X -> +Z, so Cross(+Y, tangent) points radially OUTWARD
                    AddVert(bot[i],     nrm[i],     new Vector2(uStops[i],     v0), wallSlice, 1f);
                    AddVert(top[i],     nrm[i],     new Vector2(uStops[i],     v1), wallSlice, 1f);
                    AddVert(top[i + 1], nrm[i + 1], new Vector2(uStops[i + 1], v1), wallSlice, 1f);
                    AddVert(bot[i + 1], nrm[i + 1], new Vector2(uStops[i + 1], v0), wallSlice, 1f);
                    tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
                    tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
                }

                // Watertight roof & floor caps
                Vector3 cTop = bottomCenter + Vector3.up * height;
                Vector3 cBot = bottomCenter;
                for (int i = 0; i < sides; i++)
                {
                    int it = verts.Count;
                    AddVert(cTop,       Vector3.up,   Vector2.zero, capSlice, 1f);
                    AddVert(top[i],     Vector3.up,   Vector2.zero, capSlice, 1f);
                    AddVert(top[i + 1], Vector3.up,   Vector2.zero, capSlice, 1f);
                    tris.Add(it); tris.Add(it + 2); tris.Add(it + 1);

                    int ib = verts.Count;
                    AddVert(cBot,       Vector3.down, Vector2.zero, capSlice, 0.7f);
                    AddVert(bot[i + 1], Vector3.down, Vector2.zero, capSlice, 0.7f);
                    AddVert(bot[i],     Vector3.down, Vector2.zero, capSlice, 0.7f);
                    tris.Add(ib); tris.Add(ib + 2); tris.Add(ib + 1);
                }
            }

            private void AddClosedPrism(Vector3 center, Vector2[] ring, float height, Quaternion q, ArchSlice wallSlice, ArchSlice capSlice)
            {
                int n = ring.Length;
                float hy = height * 0.5f;
                for (int i = 0; i < n; i++)
                {
                    Vector2 p0 = ring[i];
                    Vector2 p1 = ring[(i + 1) % n];
                    Vector3 b0 = center + q * new Vector3(p0.x, -hy, p0.y);
                    Vector3 t0 = center + q * new Vector3(p0.x,  hy, p0.y);
                    Vector3 t1 = center + q * new Vector3(p1.x,  hy, p1.y);
                    Vector3 b1 = center + q * new Vector3(p1.x, -hy, p1.y);
                    Vector3 edge = new Vector3(p1.x - p0.x, 0f, p1.y - p0.y);
                    Vector3 outN = (q * new Vector3(edge.z, 0f, -edge.x)).normalized;
                    AddQuad(b0, t0, t1, b1, outN, wallSlice, 1f);
                }

                Vector3 capTop = center + q * new Vector3(0f,  hy, 0f);
                Vector3 capBot = center + q * new Vector3(0f, -hy, 0f);
                for (int i = 0; i < n; i++)
                {
                    Vector2 p0 = ring[i];
                    Vector2 p1 = ring[(i + 1) % n];
                    Vector3 t0 = center + q * new Vector3(p0.x,  hy, p0.y);
                    Vector3 t1 = center + q * new Vector3(p1.x,  hy, p1.y);
                    Vector3 b0 = center + q * new Vector3(p0.x, -hy, p0.y);
                    Vector3 b1 = center + q * new Vector3(p1.x, -hy, p1.y);

                    int it = verts.Count;
                    AddVert(capTop, Vector3.up, new Vector2(0.5f, 0.5f), capSlice, 1f);
                    AddVert(t0,     Vector3.up, new Vector2(p0.x / UvMetersU, p0.y / UvMetersU), capSlice, 1f);
                    AddVert(t1,     Vector3.up, new Vector2(p1.x / UvMetersU, p1.y / UvMetersU), capSlice, 1f);
                    tris.Add(it); tris.Add(it + 2); tris.Add(it + 1);

                    int ib = verts.Count;
                    AddVert(capBot, Vector3.down, new Vector2(0.5f, 0.5f), capSlice, 0.7f);
                    AddVert(b1,     Vector3.down, Vector2.zero, capSlice, 0.7f);
                    AddVert(b0,     Vector3.down, Vector2.zero, capSlice, 0.7f);
                    tris.Add(ib); tris.Add(ib + 2); tris.Add(ib + 1);
                }
            }

            /// <summary>Adds exterior projecting structural steel/stone vertical ribs along all 4 sides of a box shaft.</summary>
            public void AddStructuralRibs(Vector3 shaftCenter, float w, float h, float d, float yawDeg, int ribsX, int ribsZ, float finDepth, float finWidth, ArchSlice finSlice)
            {
                Quaternion q = Quaternion.Euler(0f, yawDeg, 0f);
                for (int i = 0; i < ribsX; i++)
                {
                    float t = ribsX == 1 ? 0f : Mathf.Lerp(-0.42f, 0.42f, i / (float)(ribsX - 1));
                    float ox = t * w;
                    AddBox(shaftCenter + q * new Vector3(ox, 0f, -d * 0.5f - finDepth * 0.45f), new Vector3(finWidth, h, finDepth), yawDeg, finSlice, finSlice, 0.94f);
                    AddBox(shaftCenter + q * new Vector3(ox, 0f,  d * 0.5f + finDepth * 0.45f), new Vector3(finWidth, h, finDepth), yawDeg, finSlice, finSlice, 0.94f);
                }
                for (int i = 0; i < ribsZ; i++)
                {
                    float t = ribsZ == 1 ? 0f : Mathf.Lerp(-0.42f, 0.42f, i / (float)(ribsZ - 1));
                    float oz = t * d;
                    AddBox(shaftCenter + q * new Vector3(-w * 0.5f - finDepth * 0.45f, 0f, oz), new Vector3(finDepth, h, finWidth), yawDeg, finSlice, finSlice, 0.94f);
                    AddBox(shaftCenter + q * new Vector3( w * 0.5f + finDepth * 0.45f, 0f, oz), new Vector3(finDepth, h, finWidth), yawDeg, finSlice, finSlice, 0.94f);
                }
            }

            /// <summary>Sloped diagonal glassy crown top + parapet coping + telecom spire.</summary>
            public void AddSlantedCrown(Vector3 bottomCenter, float w, float d, float lowH, float highH, float yawDeg, ArchSlice glassSlice, ArchSlice capSlice)
            {
                Quaternion q = Quaternion.Euler(0f, yawDeg, 0f);
                float hw = w * 0.5f, hd = d * 0.5f;
                Vector3 W(float x, float y, float z) => bottomCenter + q * new Vector3(x, y, z);

                // Slanted down from -X (lowH) to +X (highH)
                Vector3 b00 = W(-hw, 0, -hd), b10 = W(hw, 0, -hd), b11 = W(hw, 0, hd), b01 = W(-hw, 0, hd);
                Vector3 t00 = W(-hw, lowH, -hd), t10 = W(hw, highH, -hd), t11 = W(hw, highH, hd), t01 = W(-hw, lowH, hd);

                AddQuad(b00, t00, t10, b10, (q * Vector3.back).normalized,    glassSlice);
                AddQuad(b11, t11, t01, b01, (q * Vector3.forward).normalized, glassSlice);
                AddQuad(b01, t01, t00, b00, (q * Vector3.left).normalized,    glassSlice);
                AddQuad(b10, t10, t11, b11, (q * Vector3.right).normalized,   glassSlice);

                Vector3 slopeN = Vector3.Cross(t01 - t00, t10 - t00).normalized;
                if (slopeN.y < 0f) slopeN = -slopeN;
                AddQuad(t00, t01, t11, t10, slopeN, capSlice);
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                if (verts.Count > 65534)
                    mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(verts);
                mesh.SetNormals(norms);
                mesh.SetUVs(0, uv0);
                mesh.SetUVs(1, uv1);
                mesh.SetUVs(2, uv2);
                mesh.SetColors(cols);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                return mesh;
            }
        }

        public static void EnsureAllCity1MaterialsBound() { }

        public static void BuildRealCityAssets(
            out Mesh[] corridorStrips,
            out Mesh[] bayfrontClusters,
            out Mesh farSkylineMesh,
            out Material matNearCity,
            out Material matFarCity)
        {
            Directory.CreateDirectory(TexOutDir);
            Directory.CreateDirectory(MatOutDir);
            Directory.CreateDirectory(MeshOutDir);

            // 1. Synthesize reworked high-res 512x512 PBR architectural texture arrays (zero torn grime, crisp bevel normals)
            BuildCleanArchitectureTextureArrays(
                out Texture2DArray albedoArr,
                out Texture2DArray normArr,
                out Texture2DArray maskArr);

            Shader realCityShader = Shader.Find("EndlessCarDriving/URP_CityRealDayNight");
            matNearCity = CreateOrUpdateMat($"{MatOutDir}/Mat_Env_RealCity1.mat", realCityShader);
            matNearCity.SetTexture("_CityTexArray", albedoArr);
            matNearCity.SetTexture("_CityNormArray", normArr);
            matNearCity.SetTexture("_CityMaskArray", maskArr);
            Texture2D interiorAtlas = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/EndlessCarDriving/Textures/Environment/T_City_InteriorAtlas.jpg");
            if (interiorAtlas != null) matNearCity.SetTexture("_InteriorAtlas", interiorAtlas);
            matNearCity.SetFloat("_BumpScale", 1.35f);
            matNearCity.SetFloat("_WindowFill", 0.36f);
            matNearCity.SetFloat("_GlassReflect", 0.95f);
            matNearCity.SetFloat("_EmissivePower", 1.68f);
            matNearCity.SetFloat("_CrownGlowPower", 1.85f);
            matNearCity.SetFloat("_StreetWashPower", 0.44f);
            matNearCity.SetColor("_WarmWindowColor", new Color(1.0f, 0.74f, 0.36f, 1f));
            matNearCity.SetColor("_CoolWindowColor", new Color(0.62f, 0.93f, 1.0f, 1f));
            matNearCity.SetFloat("_FogFadeFactor", 1.0f);
            matNearCity.enableInstancing = true;
            EditorUtility.SetDirty(matNearCity);

            matFarCity = CreateOrUpdateMat($"{MatOutDir}/Mat_Env_RealCity1Far.mat", realCityShader);
            matFarCity.SetTexture("_CityTexArray", albedoArr);
            matFarCity.SetTexture("_CityNormArray", normArr);
            matFarCity.SetTexture("_CityMaskArray", maskArr);
            matFarCity.SetFloat("_BumpScale", 0.75f);
            matFarCity.SetFloat("_WindowFill", 0.32f);
            matFarCity.SetFloat("_GlassReflect", 0.50f);
            matFarCity.SetFloat("_EmissivePower", 1.42f);
            matFarCity.SetFloat("_CrownGlowPower", 1.70f);
            matFarCity.SetFloat("_StreetWashPower", 0.12f);
            matFarCity.SetColor("_WarmWindowColor", new Color(1.0f, 0.72f, 0.34f, 1f));
            matFarCity.SetColor("_CoolWindowColor", new Color(0.58f, 0.91f, 1.0f, 1f));
            matFarCity.SetFloat("_FogFadeFactor", 0.42f);
            matFarCity.enableInstancing = true;
            EditorUtility.SetDirty(matFarCity);

            Shader urbanGroundShader = Shader.Find("EndlessCarDriving/URP_CityUrbanGround");
            if (urbanGroundShader != null)
            {
                var matApron = CreateOrUpdateMat($"{MatOutDir}/Mat_Env_UrbanApron.mat", urbanGroundShader);
                matApron.enableInstancing = true;
                EditorUtility.SetDirty(matApron);
            }

            // 2. Build 4 diverse 120m Left-Corridor Full 360° City Strips (1 Draw Call each!)
            corridorStrips = new Mesh[4];
            for (int strip = 0; strip < 4; strip++)
            {
                var mb = new ArchMeshBuilder();
                var rng = new System.Random(5100 + strip * 179);

                // Row 1: Frontage Commercial Towers (X = -46..-58m, Z = 18, 58, 98m)
                float[] fz = { 18f, 58f, 98f };
                for (int i = 0; i < fz.Length; i++)
                {
                    int arch = (strip * 3 + i) % 6;
                    float xPos = -48f - (float)rng.NextDouble() * 9f;
                    float w = Mathf.Lerp(22f, 29f, (float)rng.NextDouble());
                    float d = Mathf.Lerp(22f, 28f, (float)rng.NextDouble());
                    float h = Mathf.Lerp(38f, 64f, (float)rng.NextDouble());
                    float yaw = (float)(rng.NextDouble() - 0.5) * 8f;
                    BuildBuildingArchetype(mb, arch, new Vector3(xPos, -1.2f, fz[i]), w, d, h, yaw, (float)rng.NextDouble(), 0.0f);
                }

                // Row 2: Mid-Corridor Corporate High-Rises (X = -90..-110m, Z = 26, 68, 108m)
                float[] mz = { 26f, 68f, 108f };
                for (int i = 0; i < mz.Length; i++)
                {
                    int arch = (strip * 2 + i + 1) % 8;
                    float xPos = -92f - (float)rng.NextDouble() * 16f;
                    float w = Mathf.Lerp(26f, 34f, (float)rng.NextDouble());
                    float d = Mathf.Lerp(26f, 34f, (float)rng.NextDouble());
                    float h = Mathf.Lerp(68f, 108f, (float)rng.NextDouble());
                    float yaw = (i % 2 == 0) ? 0f : 15f;
                    BuildBuildingArchetype(mb, arch, new Vector3(xPos, -1.6f, mz[i]), w, d, h, yaw, (float)rng.NextDouble(), 0.5f);
                }

                // Row 3: Deep Downtown Landmark Skyscrapers (X = -150..-178m, Z = 36, 94m)
                float[] hz = { 36f, 94f };
                for (int i = 0; i < hz.Length; i++)
                {
                    int arch = (strip + i) % 4; // Signature landmarks (oval crown, octagonal spire, mullion monolith, slanted crown)
                    float xPos = -152f - (float)rng.NextDouble() * 24f;
                    float w = Mathf.Lerp(32f, 40f, (float)rng.NextDouble());
                    float d = Mathf.Lerp(30f, 38f, (float)rng.NextDouble());
                    float h = Mathf.Lerp(112f, 168f, (float)rng.NextDouble());
                    float yaw = (float)(rng.NextDouble() - 0.5) * 14f;
                    BuildBuildingArchetype(mb, arch, new Vector3(xPos, -2.0f, hz[i]), w, d, h, yaw, (float)rng.NextDouble(), 0.65f);
                }

                Mesh mStrip = SaveMeshAsset(mb.ToMesh($"Mesh_RealCity_Strip_{strip}"), $"{MeshOutDir}/Mesh_RealCity_Strip_{strip}.asset");
                corridorStrips[strip] = mStrip;
                Debug.Log($"[HorizonCity1Builder] Built 360° Full Strip {strip}: tris={mb.TriCount:N0} (1 Draw Call)");
            }

            // 3. Build 2 Bayfront Waterfront Hotel / Tower Clusters (clean enclosed architecture facing highway & sea)
            bayfrontClusters = new Mesh[2];
            for (int b = 0; b < 2; b++)
            {
                var mb = new ArchMeshBuilder();
                var rng = new System.Random(8900 + b * 43);
                BuildBuildingArchetype(mb, b == 0 ? 0 : 7, new Vector3(53f, -1.0f, 40f), 20f, 22f, Mathf.Lerp(54f, 72f, (float)rng.NextDouble()), 180f, (float)rng.NextDouble(), 0.5f);
                BuildBuildingArchetype(mb, b == 0 ? 2 : 3, new Vector3(54f, -1.0f, 82f), 19f, 20f, Mathf.Lerp(44f, 62f, (float)rng.NextDouble()), 190f, (float)rng.NextDouble(), 0.5f);
                bayfrontClusters[b] = SaveMeshAsset(mb.ToMesh($"Mesh_RealCity_Bayfront_{b}"), $"{MeshOutDir}/Mesh_RealCity_Bayfront_{b}.asset");
            }

            // 4. Build Far Harbor Skyline (watertight monumental towers across the bay)
            {
                var mb = new ArchMeshBuilder();
                var rng = new System.Random(9941);
                for (int i = 0; i < 18; i++)
                {
                    bool rightHarbor = i >= 10;
                    float x = rightHarbor
                        ? Mathf.Lerp(360f, 940f, (i - 10) / 8f) + (float)(rng.NextDouble() - 0.5) * 40f
                        : Mathf.Lerp(-780f, -240f, i / 10f) + (float)(rng.NextDouble() - 0.5) * 40f;
                    float z = 840f + (float)rng.NextDouble() * 340f;
                    float w = Mathf.Lerp(38f, 64f, (float)rng.NextDouble());
                    float d = Mathf.Lerp(36f, 58f, (float)rng.NextDouble());
                    float h = Mathf.Lerp(95f, 195f, (float)rng.NextDouble());
                    int arch = i % 5;
                    BuildBuildingArchetype(mb, arch, new Vector3(x, -4.0f, z), w, d, h, rightHarbor ? 195f : 145f, (float)rng.NextDouble(), 1.0f);
                }
                farSkylineMesh = SaveMeshAsset(mb.ToMesh("Mesh_RealCity_FarSkyline"), $"{MeshOutDir}/Mesh_RealCity_FarSkyline.asset");
                Debug.Log($"[HorizonCity1Builder] Built 360° FarBaySkyline: tris={mb.TriCount:N0} (1 Draw Call)");
            }

            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// Exports 8 individual 360-degree watertight high-detail building meshes (base at Y=0, centered at X/Z=0)
        /// for true non-repeating procedural city layout via GPU instancing.
        /// </summary>
        public static Mesh[] BuildIndividualBuildingMeshes()
        {
            Directory.CreateDirectory(MeshOutDir);
            Mesh[] archetypes = new Mesh[8];
            for (int a = 0; a < 8; a++)
            {
                var mb = new ArchMeshBuilder();
                float w = 26f, d = 24f, h = (a <= 3) ? 76f : 56f;
                BuildBuildingArchetype(mb, a, Vector3.zero, w, d, h, 0f, (a * 0.137f + 0.19f) % 1f, 0.65f);
                archetypes[a] = SaveMeshAsset(mb.ToMesh($"Mesh_Arch_Building_{a}"), $"{MeshOutDir}/Mesh_Arch_Building_{a}.asset");
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[HorizonCity1Builder] Exported 8 individual 360° Building Archetype meshes for procedural city generation.");
            return archetypes;
        }

        private static void BuildBuildingArchetype(ArchMeshBuilder mb, int archetype, Vector3 basePos, float w, float d, float totalH, float yaw, float seed, float tierFlag)
        {
            Color tint = Color.Lerp(new Color(0.92f, 0.95f, 1.00f), new Color(1.00f, 0.96f, 0.90f), seed);
            mb.BeginBuilding(basePos.y, totalH, seed, tierFlag, tint);
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);

            // Retail / Lobby Colonnade Podium on every near tower
            float podH = Mathf.Clamp(totalH * 0.12f, 6.8f, 11.5f);
            bool isFar = tierFlag > 0.85f;

            switch (archetype % 8)
            {
                case 0: // Curved Cylindrical/Oval Crown Skyscraper (US Bank landmark style)
                {
                    mb.AddBox(basePos + Vector3.up * (podH * 0.5f), new Vector3(w * 1.04f, podH, d * 1.04f), yaw,
                        isFar ? ArchSlice.ObsidianSteelGlass : ArchSlice.RetailShowroomBase, ArchSlice.StonePodiumLouver);
                    float t1H = totalH * 0.54f;
                    mb.AddEllipticalDrum(basePos + Vector3.up * podH, w * 0.44f, d * 0.42f, w * 0.42f, d * 0.40f, t1H, 16, yaw, ArchSlice.ObsidianSteelGlass, ArchSlice.StonePodiumLouver);
                    float y2 = podH + t1H;
                    float t2H = totalH * 0.24f;
                    mb.AddEllipticalDrum(basePos + Vector3.up * y2, w * 0.34f, d * 0.32f, w * 0.32f, d * 0.30f, t2H, 16, yaw, ArchSlice.SapphireChromeGlass, ArchSlice.StonePodiumLouver);
                    float y3 = y2 + t2H;
                    float crownH = Mathf.Max(4.5f, totalH - y3 - 6f);
                    // Glowing crown lantern drum + top ring
                    mb.AddEllipticalDrum(basePos + Vector3.up * y3, w * 0.25f, d * 0.24f, w * 0.25f, d * 0.24f, crownH, 16, yaw, ArchSlice.SapphireChromeGlass, ArchSlice.StonePodiumLouver);
                    mb.AddEllipticalDrum(basePos + Vector3.up * (y3 + crownH), 0.7f, 0.7f, 0.14f, 0.14f, 8.5f, 8, yaw, ArchSlice.StonePodiumLouver, ArchSlice.StonePodiumLouver);
                    break;
                }
                case 1: // Octagonal Stepped Financial Monument with Structural Corner Fins
                {
                    mb.AddChamferedBox(basePos + Vector3.up * (podH * 0.5f), new Vector3(w * 1.06f, podH, d * 1.06f), 0.18f, yaw,
                        isFar ? ArchSlice.BasaltAmberGlass : ArchSlice.RetailShowroomBase, ArchSlice.StonePodiumLouver);
                    float t1H = totalH * 0.48f;
                    mb.AddChamferedBox(basePos + Vector3.up * (podH + t1H * 0.5f), new Vector3(w * 0.88f, t1H, d * 0.88f), 0.22f, yaw,
                        ArchSlice.BasaltAmberGlass, ArchSlice.StonePodiumLouver);
                    mb.AddChamferedBox(basePos + Vector3.up * (podH + t1H + 0.6f), new Vector3(w * 0.92f, 1.2f, d * 0.92f), 0.22f, yaw,
                        ArchSlice.StonePodiumLouver, ArchSlice.StonePodiumLouver);
                    float t2H = totalH * 0.28f;
                    float y2 = podH + t1H + 1.2f;
                    mb.AddChamferedBox(basePos + Vector3.up * (y2 + t2H * 0.5f), new Vector3(w * 0.68f, t2H, d * 0.68f), 0.25f, yaw,
                        ArchSlice.ObsidianSteelGlass, ArchSlice.StonePodiumLouver);
                    float y3 = y2 + t2H;
                    mb.AddChamferedBox(basePos + Vector3.up * (y3 + 3.2f), new Vector3(w * 0.42f, 6.4f, d * 0.42f), 0.28f, yaw,
                        ArchSlice.StonePodiumLouver, ArchSlice.StonePodiumLouver);
                    mb.AddEllipticalDrum(basePos + Vector3.up * (y3 + 6.4f), 0.6f, 0.6f, 0.10f, 0.10f, 7.5f, 6, yaw, ArchSlice.StonePodiumLouver, ArchSlice.StonePodiumLouver);
                    break;
                }
                case 2: // Structural Vertical Fin Glass Monolith
                {
                    mb.AddBox(basePos + Vector3.up * (podH * 0.5f), new Vector3(w, podH, d), yaw,
                        isFar ? ArchSlice.SapphireChromeGlass : ArchSlice.RetailShowroomBase, ArchSlice.StonePodiumLouver);
                    float sH = totalH * 0.72f;
                    Vector3 sCenter = basePos + Vector3.up * (podH + sH * 0.5f);
                    mb.AddBox(sCenter, new Vector3(w * 0.86f, sH, d * 0.86f), yaw, ArchSlice.SapphireChromeGlass, ArchSlice.StonePodiumLouver);
                    if (!isFar)
                        mb.AddStructuralRibs(sCenter, w * 0.86f, sH, d * 0.86f, yaw, 4, 4, 0.55f, 0.65f, ArchSlice.StonePodiumLouver);
                    float y2 = podH + sH;
                    float topH = Mathf.Max(5f, totalH - y2);
                    mb.AddBox(basePos + Vector3.up * (y2 + topH * 0.5f), new Vector3(w * 0.70f, topH, d * 0.70f), yaw,
                        ArchSlice.ObsidianSteelGlass, ArchSlice.StonePodiumLouver);
                    mb.AddBox(basePos + Vector3.up * (y2 + topH + 1.1f), new Vector3(w * 0.74f, 1.4f, d * 0.74f), yaw,
                        ArchSlice.StonePodiumLouver, ArchSlice.StonePodiumLouver);
                    break;
                }
                case 3: // Diagonal Slanted Conservatory Crown Skyscraper
                {
                    mb.AddBox(basePos + Vector3.up * (podH * 0.5f), new Vector3(w * 1.02f, podH, d * 1.02f), yaw,
                        isFar ? ArchSlice.ObsidianSteelGlass : ArchSlice.RetailShowroomBase, ArchSlice.StonePodiumLouver);
                    float mainH = totalH * 0.66f;
                    Vector3 mCen = basePos + Vector3.up * (podH + mainH * 0.5f);
                    mb.AddBox(mCen, new Vector3(w * 0.88f, mainH, d * 0.88f), yaw, ArchSlice.ObsidianSteelGlass, ArchSlice.StonePodiumLouver);
                    if (!isFar)
                        mb.AddStructuralRibs(mCen, w * 0.88f, mainH, d * 0.88f, yaw, 3, 3, 0.45f, 0.55f, ArchSlice.StonePodiumLouver);
                    mb.AddSlantedCrown(basePos + Vector3.up * (podH + mainH), w * 0.84f, d * 0.84f, 4.5f, Mathf.Max(10f, totalH * 0.20f), yaw,
                        ArchSlice.SapphireChromeGlass, ArchSlice.StonePodiumLouver);
                    break;
                }
                case 4: // Travertine & Bronze Executive Corporate Tower (3 stepped wings)
                {
                    mb.AddBox(basePos + Vector3.up * (podH * 0.5f), new Vector3(w * 1.04f, podH, d * 1.04f), yaw,
                        ArchSlice.StonePodiumLouver, ArchSlice.StonePodiumLouver);
                    float h1 = totalH * 0.58f;
                    mb.AddBox(basePos + Vector3.up * (podH + h1 * 0.5f), new Vector3(w * 0.86f, h1, d * 0.72f), yaw, ArchSlice.TravertineBronzeGlass, ArchSlice.StonePodiumLouver);
                    float h2 = totalH * 0.78f;
                    mb.AddBox(basePos + q * new Vector3(w * 0.08f, podH + h2 * 0.5f - podH * 0.1f, 0f), new Vector3(w * 0.52f, h2, d * 0.90f), yaw, ArchSlice.TravertineBronzeGlass, ArchSlice.StonePodiumLouver);
                    // Rooftop penthouse louver mech enclosure
                    mb.AddBox(basePos + Vector3.up * (podH + h2 + 2.2f), new Vector3(w * 0.36f, 4.4f, d * 0.44f), yaw, ArchSlice.StonePodiumLouver, ArchSlice.StonePodiumLouver);
                    break;
                }
                case 5: // Clean Modern Architectural Precast Residential Condominium (zero ruined walls!)
                {
                    mb.AddBox(basePos + Vector3.up * (podH * 0.5f), new Vector3(w * 0.96f, podH, d * 0.96f), yaw,
                        ArchSlice.RetailShowroomBase, ArchSlice.StonePodiumLouver);
                    float sH = totalH * 0.78f;
                    Vector3 core = basePos + Vector3.up * (podH + sH * 0.5f);
                    mb.AddBox(core, new Vector3(w * 0.84f, sH, d * 0.76f), yaw, ArchSlice.CleanConcreteBalcony, ArchSlice.StonePodiumLouver);
                    // Protruding cantilevered concrete slab cornices every 3 stories for authentic silhouette depth
                    int ledges = Mathf.Max(2, (int)(sH / 10.2f));
                    for (int l = 1; l <= ledges; l++)
                    {
                        float ly = podH + (sH * l / (ledges + 0.5f));
                        mb.AddBox(basePos + Vector3.up * ly, new Vector3(w * 0.90f, 0.55f, d * 0.82f), yaw, ArchSlice.StonePodiumLouver, ArchSlice.StonePodiumLouver);
                    }
                    mb.AddBox(basePos + Vector3.up * (podH + sH + 2.0f), new Vector3(w * 0.50f, 4.0f, d * 0.48f), yaw, ArchSlice.StonePodiumLouver, ArchSlice.StonePodiumLouver);
                    break;
                }
                case 6: // Twin Interlocking Brick & Steel Midtown Lofts
                {
                    mb.AddBox(basePos + Vector3.up * (podH * 0.5f), new Vector3(w, podH, d), yaw,
                        ArchSlice.RetailShowroomBase, ArchSlice.StonePodiumLouver);
                    float hL = totalH * 0.74f;
                    float hR = totalH * 0.86f;
                    mb.AddBox(basePos + q * new Vector3(-w * 0.16f, podH + hL * 0.5f, 0f), new Vector3(w * 0.54f, hL, d * 0.88f), yaw, ArchSlice.ModernBrickLoft, ArchSlice.StonePodiumLouver);
                    mb.AddBox(basePos + q * new Vector3( w * 0.18f, podH + hR * 0.5f, w * 0.04f), new Vector3(w * 0.48f, hR, d * 0.76f), yaw, ArchSlice.ModernBrickLoft, ArchSlice.StonePodiumLouver);
                    mb.AddBox(basePos + q * new Vector3( w * 0.18f, podH + hR + 1.8f, w * 0.04f), new Vector3(w * 0.34f, 3.6f, d * 0.52f), yaw, ArchSlice.StonePodiumLouver, ArchSlice.StonePodiumLouver);
                    break;
                }
                default: // Cascading Twin-Spire Bayfront Atrium Tower
                {
                    mb.AddBox(basePos + Vector3.up * (podH * 0.55f), new Vector3(w * 1.05f, podH * 1.1f, d * 1.05f), yaw,
                        ArchSlice.RetailShowroomBase, ArchSlice.StonePodiumLouver);
                    float hA = totalH * 0.82f;
                    float hB = totalH * 0.68f;
                    mb.AddChamferedBox(basePos + q * new Vector3(0f, podH + hA * 0.5f, -d * 0.22f), new Vector3(w * 0.76f, hA, d * 0.48f), 0.18f, yaw,
                        ArchSlice.SapphireChromeGlass, ArchSlice.StonePodiumLouver);
                    mb.AddChamferedBox(basePos + q * new Vector3(0f, podH + hB * 0.5f,  d * 0.22f), new Vector3(w * 0.76f, hB, d * 0.48f), 0.18f, yaw,
                        ArchSlice.ObsidianSteelGlass, ArchSlice.StonePodiumLouver);
                    mb.AddBox(basePos + q * new Vector3(0f, podH + hA + 2.4f, -d * 0.22f), new Vector3(w * 0.45f, 4.8f, d * 0.30f), yaw,
                        ArchSlice.StonePodiumLouver, ArchSlice.StonePodiumLouver);
                    break;
                }
            }
        }

        private static void BuildCleanArchitectureTextureArrays(
            out Texture2DArray albedoArr,
            out Texture2DArray normArr,
            out Texture2DArray maskArr)
        {
            const int S = 1024;
            const int Slices = 8;

            albedoArr = new Texture2DArray(S, S, Slices, TextureFormat.RGBA32, true, false)
            {
                name = "T_City1_AlbedoArray",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 6
            };
            normArr = new Texture2DArray(S, S, Slices, TextureFormat.RGBA32, true, true)
            {
                name = "T_City1_NormalArray",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 4
            };
            maskArr = new Texture2DArray(S, S, Slices, TextureFormat.RGBA32, true, true)
            {
                name = "T_City1_MaskEmitArray",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 8
            };

            float[] heights = new float[S * S];
            Color[] aPixels = new Color[S * S];
            Color[] nPixels = new Color[S * S];
            Color[] mPixels = new Color[S * S];

            for (int idx = 0; idx < Slices; idx++)
            {
                ArchSlice slice = (ArchSlice)idx;
                SynthesizeSlice(slice, S, heights, aPixels, nPixels, mPixels);

                albedoArr.SetPixels(aPixels, idx, 0);
                normArr.SetPixels(nPixels, idx, 0);
                maskArr.SetPixels(mPixels, idx, 0);
            }

            albedoArr.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            normArr.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            maskArr.Apply(updateMipmaps: true, makeNoLongerReadable: false);

            SaveObjAsset(albedoArr, $"{TexOutDir}/T_City1_AlbedoArray.asset");
            SaveObjAsset(normArr,   $"{TexOutDir}/T_City1_NormalArray.asset");
            SaveObjAsset(maskArr,   $"{TexOutDir}/T_City1_MaskEmitArray.asset");
        }

        private static void SynthesizeSlice(ArchSlice slice, int S, float[] heights, Color[] albedo, Color[] normal, Color[] mask)
        {
            for (int y = 0; y < S; y++)
            {
                float v = y / (float)S;
                float cellY = Mathf.Repeat(v * 4f, 1f); // 4 architectural stories per vertical tile

                for (int x = 0; x < S; x++)
                {
                    float u = x / (float)S;
                    float cellX = Mathf.Repeat(u * 4f, 1f); // 4 office/window bays per horizontal tile
                    int i = y * S + x;

                    float nFine = TileNoise(u * 32f, v * 32f, (int)slice * 17);
                    float nGrain = TileNoise(u * 64f, v * 64f, (int)slice * 31 + 9);
                    float nMacro = TileNoise(u * 6f, v * 6f, (int)slice * 53 + 3);

                    Color aCol;
                    float h = 0.5f;
                    float win = 0f, smooth = 0.2f, temp = 0.5f, sign = 0f;

                    if (slice == ArchSlice.ObsidianSteelGlass || slice == ArchSlice.SapphireChromeGlass || slice == ArchSlice.BasaltAmberGlass)
                    {
                        bool inPaneX = cellX > 0.08f && cellX < 0.92f;
                        bool inPaneY = cellY > 0.16f && cellY < 0.84f;
                        bool isInnerTransom = Mathf.Abs(cellX - 0.50f) < 0.022f;
                        float edgeDist = Mathf.Min(Mathf.Min(cellX - 0.08f, 0.92f - cellX), Mathf.Min(cellY - 0.16f, 0.84f - cellY));
                        float recessAO = inPaneX && inPaneY ? Mathf.Lerp(0.68f, 1.0f, Mathf.Clamp01(edgeDist / 0.055f)) : 1.0f;

                        if (inPaneX && inPaneY)
                        {
                            float interiorGrad = Mathf.Lerp(0.74f, 1.12f, cellY) * (0.95f + 0.06f * nFine) * recessAO;
                            Color glassBase = slice == ArchSlice.ObsidianSteelGlass ? new Color(0.11f, 0.16f, 0.22f)
                                            : slice == ArchSlice.SapphireChromeGlass ? new Color(0.18f, 0.28f, 0.38f)
                                            : new Color(0.17f, 0.19f, 0.21f);
                            aCol = isInnerTransom ? glassBase * 0.56f : glassBase * interiorGrad;
                            h = isInnerTransom ? 0.55f : 0.22f;
                            win = 1.0f;
                            smooth = isInnerTransom ? 0.52f : 0.92f;
                            temp = 0.5f;
                        }
                        else
                        {
                            // Brushed anodized aluminum mullions & spandrel glass belt with panel seams
                            bool isSpandrel = !inPaneY;
                            bool isPanelSeam = Mathf.Abs(cellX - 0.02f) < 0.012f || Mathf.Abs(cellY - 0.02f) < 0.012f;
                            float brushed = TileNoise(u * 120f, v * 14f, (int)slice * 23);
                            Color frameCol = slice == ArchSlice.SapphireChromeGlass ? new Color(0.56f, 0.59f, 0.63f)
                                           : slice == ArchSlice.ObsidianSteelGlass ? new Color(0.28f, 0.31f, 0.35f)
                                           : new Color(0.22f, 0.23f, 0.26f);
                            aCol = frameCol * (isSpandrel ? 0.80f : 1.0f) * (isPanelSeam ? 0.72f : 1.0f) * (0.92f + 0.10f * nFine + 0.05f * brushed);
                            h = isPanelSeam ? 0.56f : (isSpandrel ? 0.65f : 0.82f);
                            smooth = isSpandrel ? 0.48f : 0.42f;
                        }
                    }
                    else if (slice == ArchSlice.TravertineBronzeGlass)
                    {
                        bool inWinX = cellX > 0.16f && cellX < 0.84f;
                        bool inWinY = cellY > 0.18f && cellY < 0.82f;
                        bool isFrame = !inWinX || !inWinY ? (cellX > 0.13f && cellX < 0.87f && cellY > 0.15f && cellY < 0.85f) : false;
                        if (inWinX && inWinY)
                        {
                            float edgeDist = Mathf.Min(Mathf.Min(cellX - 0.16f, 0.84f - cellX), Mathf.Min(cellY - 0.18f, 0.82f - cellY));
                            float ao = Mathf.Lerp(0.70f, 1.0f, Mathf.Clamp01(edgeDist / 0.05f));
                            aCol = new Color(0.18f, 0.18f, 0.19f) * Mathf.Lerp(0.8f, 1.12f, cellY) * ao;
                            h = 0.16f;
                            win = 1.0f;
                            smooth = 0.88f;
                            temp = 0.5f;
                        }
                        else if (isFrame)
                        {
                            aCol = new Color(0.24f, 0.20f, 0.17f) * (0.92f + 0.10f * nFine);
                            h = 0.54f;
                            smooth = 0.45f;
                        }
                        else
                        {
                            bool seam = cellY < 0.025f || cellX < 0.025f;
                            float vein = TileNoise(u * 4f, v * 34f, 41);
                            Color stone = new Color(0.74f, 0.70f, 0.62f) * (0.88f + 0.14f * vein + 0.08f * nFine + 0.05f * nMacro);
                            aCol = seam ? stone * 0.72f : stone;
                            h = seam ? 0.52f : 0.84f + 0.06f * nGrain;
                            smooth = 0.22f;
                        }
                    }
                    else if (slice == ArchSlice.CleanConcreteBalcony)
                    {
                        bool inWinX = (cellX > 0.16f && cellX < 0.46f) || (cellX > 0.54f && cellX < 0.84f);
                        bool inWinY = cellY > 0.20f && cellY < 0.78f;
                        bool isSill = !inWinY && cellY > 0.15f && cellY <= 0.20f && ((cellX > 0.14f && cellX < 0.48f) || (cellX > 0.52f && cellX < 0.86f));
                        if (inWinX && inWinY)
                        {
                            aCol = new Color(0.16f, 0.21f, 0.27f) * Mathf.Lerp(0.82f, 1.12f, cellY);
                            h = 0.15f;
                            win = 1.0f;
                            smooth = 0.86f;
                            temp = 0.5f;
                        }
                        else if (isSill)
                        {
                            aCol = new Color(0.42f, 0.42f, 0.44f);
                            h = 0.88f;
                            smooth = 0.28f;
                        }
                        else
                        {
                            bool spandrelShadow = cellY < 0.06f;
                            bool panelSeam = cellX < 0.02f || Mathf.Abs(cellY - 0.50f) < 0.012f;
                            Color panel = new Color(0.68f, 0.67f, 0.65f) * (0.92f + 0.10f * nFine + 0.06f * nMacro);
                            aCol = spandrelShadow ? panel * 0.70f : (panelSeam ? panel * 0.80f : panel);
                            h = spandrelShadow ? 0.50f : (panelSeam ? 0.62f : 0.78f + 0.05f * nGrain);
                            smooth = 0.18f;
                        }
                    }
                    else if (slice == ArchSlice.ModernBrickLoft)
                    {
                        bool inWinX = cellX > 0.18f && cellX < 0.82f;
                        bool inWinY = cellY > 0.20f && cellY < 0.82f;
                        bool muntin = Mathf.Abs(cellX - 0.5f) < 0.022f || Mathf.Abs(cellY - 0.51f) < 0.022f;
                        bool isLintel = !inWinY && cellX > 0.15f && cellX < 0.85f && ((cellY >= 0.82f && cellY < 0.89f) || (cellY > 0.14f && cellY <= 0.20f));
                        if (inWinX && inWinY)
                        {
                            Color gl = new Color(0.17f, 0.20f, 0.23f) * Mathf.Lerp(0.82f, 1.12f, cellY);
                            aCol = muntin ? new Color(0.13f, 0.14f, 0.16f) : gl;
                            h = muntin ? 0.50f : 0.16f;
                            win = 1.0f;
                            smooth = muntin ? 0.36f : 0.86f;
                            temp = 0.5f;
                        }
                        else if (isLintel)
                        {
                            aCol = new Color(0.62f, 0.60f, 0.56f) * (0.94f + 0.08f * nFine);
                            h = 0.88f;
                            smooth = 0.20f;
                        }
                        else
                        {
                            float rowF = v * 64f;
                            int rowIdx = Mathf.FloorToInt(rowF);
                            float colF = u * 32f + ((rowIdx % 2 == 1) ? 0.5f : 0f);
                            bool mortar = Mathf.Repeat(rowF, 1f) < 0.14f || Mathf.Repeat(colF, 1f) < 0.08f;
                            float brickTone = 0.84f + 0.28f * TileNoise(Mathf.Floor(colF), rowIdx, 7);
                            aCol = mortar
                                ? new Color(0.56f, 0.53f, 0.49f) * (0.94f + 0.08f * nFine)
                                : new Color(0.56f, 0.31f, 0.21f) * brickTone * (0.92f + 0.10f * nFine + 0.04f * nGrain);
                            h = mortar ? 0.54f : 0.80f + 0.07f * nGrain;
                            smooth = 0.14f;
                        }
                    }
                    else if (slice == ArchSlice.StonePodiumLouver)
                    {
                        bool louverZone = cellY > 0.25f && cellY < 0.75f;
                        float slat = louverZone ? Mathf.Sin(v * 256f * Mathf.PI) * 0.12f : 0f;
                        Color c = new Color(0.48f, 0.49f, 0.52f) * (0.92f + 0.10f * nFine + 0.05f * nMacro + slat * 0.4f);
                        aCol = c;
                        h = 0.72f + slat * 0.35f + 0.05f * nGrain;
                        smooth = 0.28f;
                    }
                    else // ArchSlice.RetailShowroomBase: dark architectural granite piers + sleek reflective lobby glass (subtle warm interior accents)
                    {
                        bool inColumn = cellX < 0.20f || cellX > 0.80f;
                        float vMod = Mathf.Repeat(v, 1f);
                        bool isFascia = vMod > 0.45f && vMod < 0.51f && !inColumn;
                        bool isShowGlass = vMod <= 0.45f && !inColumn;
                        if (isShowGlass)
                        {
                            float depth = Mathf.Lerp(0.75f, 1.08f, vMod / 0.45f);
                            aCol = new Color(0.11f, 0.15f, 0.20f) * depth;
                            h = 0.20f;
                            win = 1.0f; // Treated cleanly as ground-floor lit room windows so stochastic occupancy leaves 55% dark!
                            smooth = 0.90f;
                        }
                        else if (isFascia)
                        {
                            aCol = new Color(0.08f, 0.32f, 0.42f) * (0.92f + 0.08f * nFine);
                            h = 0.65f;
                            sign = 0.52f;
                            smooth = 0.50f;
                        }
                        else
                        {
                            aCol = new Color(0.18f, 0.19f, 0.22f) * (0.92f + 0.10f * nFine);
                            h = 0.82f + 0.04f * nGrain;
                            smooth = 0.26f;
                        }
                    }

                    aCol.a = 1f;
                    albedo[i] = aCol;
                    heights[i] = h;
                    mask[i] = new Color(win, smooth, temp, sign);
                }
            }

            // Convert heightfield into crisp seamless tangent-space Normal Map
            const float strength = 5.4f;
            for (int y = 0; y < S; y++)
            {
                int ym = (y - 1 + S) % S;
                int yp = (y + 1) % S;
                for (int x = 0; x < S; x++)
                {
                    int xm = (x - 1 + S) % S;
                    int xp = (x + 1) % S;
                    float dx = (heights[y * S + xp] - heights[y * S + xm]) * strength;
                    float dy = (heights[yp * S + x] - heights[ym * S + x]) * strength;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    normal[y * S + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }
        }

        private static float TileNoise(float x, float y, int seed)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float xf = x - xi, yf = y - yi;
            float u = xf * xf * (3f - 2f * xf);
            float v = yf * yf * (3f - 2f * yf);

            float h00 = Hash(xi, yi, seed);
            float h10 = Hash(xi + 1, yi, seed);
            float h01 = Hash(xi, yi + 1, seed);
            float h11 = Hash(xi + 1, yi + 1, seed);
            return Mathf.Lerp(Mathf.Lerp(h00, h10, u), Mathf.Lerp(h01, h11, u), v);
        }

        private static float Hash(int x, int y, int seed)
        {
            uint n = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
            n = (n ^ (n >> 13)) * 1274126177u;
            return ((n ^ (n >> 16)) & 0xFFFFu) / 65535f;
        }

        private static Material CreateOrUpdateMat(string path, Shader sh)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null)
            {
                if (sh != null && m.shader != sh) m.shader = sh;
                return m;
            }
            m = new Material(sh);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private static Mesh SaveMeshAsset(Mesh m, string path)
        {
            Mesh old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (old != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private static void SaveObjAsset(UnityEngine.Object obj, string path)
        {
            UnityEngine.Object old = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (old != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(obj, path);
        }
    }
}
#endif
