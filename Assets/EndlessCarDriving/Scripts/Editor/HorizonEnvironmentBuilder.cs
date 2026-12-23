#if UNITY_EDITOR
using System.Collections.Generic;
using EndlessCarDriving.Core;
using EndlessCarDriving.Environment;
using EndlessCarDriving.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Builds high-detail photorealistic coastal highway environment assets (multi-submesh botanical pines & palms,
    /// undulating grass berms, contoured New Jersey barriers, W-beam guardrails, tubular gantries, sculpted 3D mountain terrain,
    /// PBR architectural facade buildings, ocean ripple normal water, and volumetric cloud skybox) in EndlessCarDriving.unity.
    /// </summary>
    public static class HorizonEnvironmentBuilder
    {
        private const string ScenePath = "Assets/EndlessCarDriving/Scenes/EndlessCarDriving.unity";
        private const string MeshDir = "Assets/EndlessCarDriving/Meshes/Environment";
        private const string MatDir = "Assets/EndlessCarDriving/Materials/Environment";
        private const string TexDir = "Assets/EndlessCarDriving/Textures/Environment";

        private enum TowerStyle
        {
            SetbackGlass,
            TwinFinCorporate,
            TerracedCondo,
            SpireSkyscraper
        }

        private sealed class MeshBuilder
        {
            private readonly List<Vector3> verts = new List<Vector3>(4096);
            private readonly List<Vector3> norms = new List<Vector3>(4096);
            private readonly List<Vector2> uvs = new List<Vector2>(4096);
            private readonly List<Color> cols = new List<Color>(4096);
            private readonly List<List<int>> subTris = new List<List<int>> { new List<int>(4096) };

            private List<int> GetSub(int subMesh)
            {
                while (subTris.Count <= subMesh)
                    subTris.Add(new List<int>(1024));
                return subTris[subMesh];
            }

            public void AddQuad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Color c,
                Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3, int subMesh = 0)
            {
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                if (n.sqrMagnitude < 1e-6f) n = Vector3.up;
                int b = verts.Count;
                verts.Add(p0); verts.Add(p1); verts.Add(p2); verts.Add(p3);
                norms.Add(n); norms.Add(n); norms.Add(n); norms.Add(n);
                uvs.Add(uv0); uvs.Add(uv1); uvs.Add(uv2); uvs.Add(uv3);
                cols.Add(c); cols.Add(c); cols.Add(c); cols.Add(c);
                var t = GetSub(subMesh);
                t.Add(b); t.Add(b + 1); t.Add(b + 2);
                t.Add(b); t.Add(b + 2); t.Add(b + 3);
            }

            public void AddQuadSmooth(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
                Vector3 n0, Vector3 n1, Vector3 n2, Vector3 n3,
                Color c0, Color c1, Color c2, Color c3,
                Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3, int subMesh = 0)
            {
                int b = verts.Count;
                verts.Add(p0); verts.Add(p1); verts.Add(p2); verts.Add(p3);
                norms.Add(n0); norms.Add(n1); norms.Add(n2); norms.Add(n3);
                uvs.Add(uv0); uvs.Add(uv1); uvs.Add(uv2); uvs.Add(uv3);
                cols.Add(c0); cols.Add(c1); cols.Add(c2); cols.Add(c3);
                var t = GetSub(subMesh);
                t.Add(b); t.Add(b + 1); t.Add(b + 2);
                t.Add(b); t.Add(b + 2); t.Add(b + 3);
            }

            public void AddBox(Vector3 center, Vector3 size, Color c, int subMesh = 0)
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

                Vector2 z0 = new Vector2(0, 0), z1 = new Vector2(0, 1), z2 = new Vector2(1, 1), z3 = new Vector2(1, 0);
                AddQuad(p000, p010, p110, p100, c, z0, z1, z2, z3, subMesh); // Front (-Z)
                AddQuad(p101, p111, p011, p001, c, z0, z1, z2, z3, subMesh); // Back (+Z)
                AddQuad(p001, p011, p010, p000, c, z0, z1, z2, z3, subMesh); // Left (-X)
                AddQuad(p100, p110, p111, p101, c, z0, z1, z2, z3, subMesh); // Right (+X)
                AddQuad(p010, p011, p111, p110, c, z0, z1, z2, z3, subMesh); // Top (+Y)
                AddQuad(p001, p000, p100, p101, c, z0, z1, z2, z3, subMesh); // Bottom (-Y)
            }

            public void AddCylinder(Vector3 baseCenter, Vector3 topCenter, float rBottom, float rTop, int sides,
                Color cBottom, Color cTop, bool capEnds = true, float uvTileU = 1f, float uvTileV = 1f, float uvBaseV = 0f, int subMesh = 0)
            {
                Vector3 axis = topCenter - baseCenter;
                float len = axis.magnitude;
                if (len < 1e-4f) return;
                Vector3 up = axis / len;
                Vector3 refVec = Mathf.Abs(Vector3.Dot(up, Vector3.right)) < 0.9f ? Vector3.right : Vector3.forward;
                Vector3 right = Vector3.Cross(up, refVec).normalized;
                Vector3 fwd = Vector3.Cross(right, up).normalized;
                var t = GetSub(subMesh);

                for (int i = 0; i < sides; i++)
                {
                    float a0 = (i / (float)sides) * Mathf.PI * 2f;
                    float a1 = ((i + 1) / (float)sides) * Mathf.PI * 2f;
                    Vector3 d0 = right * Mathf.Cos(a0) + fwd * Mathf.Sin(a0);
                    Vector3 d1 = right * Mathf.Cos(a1) + fwd * Mathf.Sin(a1);

                    Vector3 b0 = baseCenter + d0 * rBottom;
                    Vector3 b1 = baseCenter + d1 * rBottom;
                    Vector3 t0 = topCenter + d0 * rTop;
                    Vector3 t1 = topCenter + d1 * rTop;

                    int b = verts.Count;
                    verts.Add(b0); verts.Add(t0); verts.Add(t1); verts.Add(b1);
                    norms.Add(d0); norms.Add(d0); norms.Add(d1); norms.Add(d1);
                    uvs.Add(new Vector2((i / (float)sides) * uvTileU, uvBaseV));
                    uvs.Add(new Vector2((i / (float)sides) * uvTileU, uvBaseV + uvTileV));
                    uvs.Add(new Vector2(((i + 1) / (float)sides) * uvTileU, uvBaseV + uvTileV));
                    uvs.Add(new Vector2(((i + 1) / (float)sides) * uvTileU, uvBaseV));
                    cols.Add(cBottom); cols.Add(cTop); cols.Add(cTop); cols.Add(cBottom);
                    t.Add(b); t.Add(b + 1); t.Add(b + 2);
                    t.Add(b); t.Add(b + 2); t.Add(b + 3);

                    if (capEnds && rTop > 0.01f)
                    {
                        int ct = verts.Count;
                        verts.Add(topCenter); verts.Add(t1); verts.Add(t0);
                        norms.Add(up); norms.Add(up); norms.Add(up);
                        uvs.Add(Vector2.zero); uvs.Add(Vector2.right); uvs.Add(Vector2.up);
                        cols.Add(cTop); cols.Add(cTop); cols.Add(cTop);
                        t.Add(ct); t.Add(ct + 1); t.Add(ct + 2);
                    }
                    if (capEnds && rBottom > 0.01f)
                    {
                        int cb = verts.Count;
                        verts.Add(baseCenter); verts.Add(b0); verts.Add(b1);
                        norms.Add(-up); norms.Add(-up); norms.Add(-up);
                        uvs.Add(Vector2.zero); uvs.Add(Vector2.up); uvs.Add(Vector2.right);
                        cols.Add(cBottom); cols.Add(cBottom); cols.Add(cBottom);
                        t.Add(cb); t.Add(cb + 1); t.Add(cb + 2);
                    }
                }
            }

            public Mesh ToMesh(string meshName)
            {
                var m = new Mesh { name = meshName };
                if (verts.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(verts);
                m.SetNormals(norms);
                m.SetUVs(0, uvs);
                m.SetColors(cols);
                m.subMeshCount = subTris.Count;
                for (int s = 0; s < subTris.Count; s++)
                    m.SetTriangles(subTris[s], s);
                m.RecalculateBounds();
                m.RecalculateTangents();
                return m;
            }
        }

        [MenuItem("Tools/EndlessCarDriving/Build Endless Coastal Highway Environment")]
        public static void BuildCompleteEnvironment()
        {
            EnsureFolders();

            // 1. Configure imported PBR textures cleanly (Normals, Clamp/Repeat Wrap, High Aniso)
            ConfigureTextureImport($"{TexDir}/T_RealClouds_Equirect.png", false, true, true, 4096);
            ConfigureTextureImport($"{TexDir}/T_HighwayAsphalt_Albedo.png", false, true, true, 2048);
            ConfigureTextureImport($"{TexDir}/T_HighwayAsphalt_Normal.png", true, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_AsphaltDetail_Normal.png", true, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_ConcreteBarrier_Albedo.png", false, true, true, 512);
            ConfigureTextureImport($"{TexDir}/T_SidewalkConcrete_Albedo.png", false, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_SidewalkConcrete_Normal.png", true, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_GrassVerge_Albedo.png", false, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_GrassVerge_Normal.png", true, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_MountainCliff_Albedo.png", false, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_MountainCliff_Normal.png", true, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_OceanWave_Normal.png", true, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_HighwayGantrySigns.png", false, false, true, 1024);

            ConfigureTextureImport($"{TexDir}/T_PineBark_Albedo.png", false, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_PineBark_Normal.png", true, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_PineNeedleBranch_Albedo.png", false, false, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_PineNeedleBranch_Normal.png", true, false, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_PalmBark_Albedo.png", false, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_PalmBark_Normal.png", true, true, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_PalmFrond_Albedo.png", false, false, true, 1024);
            ConfigureTextureImport($"{TexDir}/T_PalmFrond_Normal.png", true, false, true, 1024);

            string[] facadeNames = { "T_Facade_GlassTower", "T_Facade_WaterfrontCondo", "T_Facade_CorporateStone" };
            foreach (string fn in facadeNames)
            {
                ConfigureTextureImport($"{TexDir}/{fn}_Albedo.png", false, true, true, 1024);
                ConfigureTextureImport($"{TexDir}/{fn}_Normal.png", true, true, true, 1024);
                ConfigureTextureImport($"{TexDir}/{fn}_Mask.png", false, true, false, 1024, isLinearMask: true);
            }

            // 2. Build & persist all Real-Life PBR Environment Materials
            Material matSkybox = CreateSkyboxMaterial();
            Material matAsphalt = CreateAsphaltMaterial();
            Material matBarrier = CreateBarrierMaterial();
            Material matGrassTerrain = CreateGrassTerrainMaterial();
            Material matConcreteWalk = CreateSidewalkMaterial();
            Material matUrbanApron = CreateSolidEnvMaterial($"{MatDir}/Mat_Env_UrbanApron.mat", new Color(0.055f, 0.062f, 0.078f), 0.18f, 0f);
            Material matGuardrail = CreateSolidEnvMaterial($"{MatDir}/Mat_Env_SteelGuardrail.mat", new Color(0.66f, 0.69f, 0.74f), 0.56f, 0f);
            Material matPole = CreateSolidEnvMaterial($"{MatDir}/Mat_Env_AluminumPole.mat", new Color(0.58f, 0.62f, 0.68f), 0.60f, 0f);
            Material matLampHead = CreateLampGlowMaterial($"{MatDir}/Mat_Env_StreetLampLED.mat", new Color(1.00f, 0.84f, 0.52f, 1f), new Color(1f, 0.8f, 0.45f, 1f), false);
            Material matMountain = CreateMountainMaterial();
            Material matOcean = CreateOceanMaterial();

            Material matPineBark = CreateBarkMaterial($"{MatDir}/Mat_Env_PineBark.mat", "T_PineBark_Albedo.png", "T_PineBark_Normal.png");
            Material matPineNeedles = CreateCutoutFoliageMaterial($"{MatDir}/Mat_Env_PineNeedles.mat", "T_PineNeedleBranch_Albedo.png", "T_PineNeedleBranch_Normal.png", 0.36f, 0.085f, 0.55f);
            Material matPalmBark = CreateBarkMaterial($"{MatDir}/Mat_Env_PalmBark.mat", "T_PalmBark_Albedo.png", "T_PalmBark_Normal.png");
            Material matPalmFronds = CreateCutoutFoliageMaterial($"{MatDir}/Mat_Env_PalmFronds.mat", "T_PalmFrond_Albedo.png", "T_PalmFrond_Normal.png", 0.34f, 0.11f, 0.65f);

            Material matCityGlassTeal = CreateCityFacadeMaterial(
                $"{MatDir}/Mat_CityGlass_Teal.mat", "T_Facade_GlassTower",
                new Color(0.84f, 0.90f, 0.96f), new Color(0.45f, 0.74f, 0.88f), new Color(0.18f, 0.86f, 1.0f), new Color(1.0f, 0.84f, 0.54f), 0.46f, 1.18f);
            Material matCitySlate = CreateCityFacadeMaterial(
                $"{MatDir}/Mat_CityGlass_Slate.mat", "T_Facade_WaterfrontCondo",
                new Color(0.95f, 0.92f, 0.88f), new Color(0.55f, 0.70f, 0.82f), new Color(1.0f, 0.76f, 0.34f), new Color(1.0f, 0.80f, 0.48f), 0.48f, 1.15f);
            Material matCityBronze = CreateCityFacadeMaterial(
                $"{MatDir}/Mat_CityGlass_Bronze.mat", "T_Facade_CorporateStone",
                new Color(0.92f, 0.86f, 0.82f), new Color(0.76f, 0.64f, 0.56f), new Color(1.0f, 0.54f, 0.24f), new Color(1.0f, 0.82f, 0.56f), 0.44f, 1.18f);
            Material matCityObsidian = CreateCityFacadeMaterial(
                $"{MatDir}/Mat_CityTower_Obsidian.mat", "T_Facade_GlassTower",
                new Color(0.62f, 0.66f, 0.74f), new Color(0.36f, 0.56f, 0.78f), new Color(0.38f, 0.92f, 1.0f), new Color(0.96f, 0.84f, 0.58f), 0.50f, 1.24f);
            Material matFarSkyline = CreateCityFacadeMaterial(
                $"{MatDir}/Mat_CityFarHorizon.mat", "T_Facade_GlassTower",
                new Color(0.72f, 0.76f, 0.84f), new Color(0.45f, 0.62f, 0.80f), new Color(0.35f, 0.82f, 1.0f), new Color(1.0f, 0.80f, 0.48f), 0.44f, 1.08f);
            matFarSkyline.SetFloat("_FogFadeFactor", 0.58f);

            Material[] signMats = CreateGantrySignMaterials();

            // 3. Build optimized Full-360 Building Archetypes, Procedural Biome Prop Library & Landmarks
            HorizonCity1Builder.BuildRealCityAssets(
                out Mesh[] _,
                out Mesh[] _,
                out Mesh farSkylineMesh,
                out Material matRealCityNear,
                out Material matRealCityFar);
            Mesh[] buildingArchetypes = HorizonCity1Builder.BuildIndividualBuildingMeshes();

            Mesh pineMesh = SaveMeshAsset(BuildRealPineTreeMesh(), $"{MeshDir}/Mesh_Env_RealPineTree.asset");
            Mesh palmMesh = SaveMeshAsset(BuildRealPalmTreeMesh(), $"{MeshDir}/Mesh_Env_RealPalmTree.asset");
            Mesh shrubMesh = SaveMeshAsset(BuildCoastalShrubMesh(), $"{MeshDir}/Mesh_Env_CoastalShrub.asset");
            Mesh poleMesh = SaveMeshAsset(BuildSmoothStreetlightMesh(), $"{MeshDir}/Mesh_Env_StreetlightPole.asset");
            Mesh lampLensMesh = SaveMeshAsset(BuildStreetlampLensMesh(), $"{MeshDir}/Mesh_Env_StreetlampLens.asset");
            Mesh jerseyMesh = SaveMeshAsset(BuildContouredJerseyBarrierMesh(120f), $"{MeshDir}/Mesh_Env_JerseyBarrier120m.asset");
            Mesh wBeamMesh = SaveMeshAsset(BuildWBeamGuardrailMesh(120f), $"{MeshDir}/Mesh_Env_WBeamGuardrail120m.asset");
            Mesh gantryTrussMesh = SaveMeshAsset(BuildGantryTrussMesh(), $"{MeshDir}/Mesh_Env_HighwayGantryTruss.asset");
            Mesh gantrySignMesh = SaveMeshAsset(BuildGantrySignBoardMesh(), $"{MeshDir}/Mesh_Env_HighwayGantrySign.asset");
            Mesh mountainMesh = SaveMeshAsset(BuildSculptedMountainTerrainMesh(), $"{MeshDir}/Mesh_Env_MountainRidge.asset");
            HorizonBiomeBuilder.UpgradeScenicBackdropMountainRidge(mountainMesh);
            Mesh oceanMesh = SaveMeshAsset(BuildCoastalOceanMesh(), $"{MeshDir}/Mesh_Env_CoastalOcean.asset");
            Mesh terrainVergeMesh = SaveMeshAsset(BuildSculptedRoadsideTerrainMesh(120f), $"{MeshDir}/Mesh_Env_RoadsideTerrain120m.asset");

            Material[] pineMats = { matPineBark, matPineNeedles };
            Material[] palmMats = { matPalmBark, matPalmFronds };
            Material[] vergeMats = { matGrassTerrain, matConcreteWalk };
            var propLib = HorizonBiomeBuilder.BuildProceduralPropLibrary(pineMesh, pineMats, matConcreteWalk);
            var landmarkLib = HorizonLandmarkBuilder.BuildAllLandmarkAssets(matConcreteWalk);

            AssetDatabase.SaveAssets();

            // 4. Rebuild HorizonEnvironment in EndlessCarDriving.unity cleanly
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            UpgradeTestProvingGround(matAsphalt, matBarrier);

            GameObject strayCity = GameObject.Find("City1");
            if (strayCity != null) Object.DestroyImmediate(strayCity);

            GameObject oldEnv = GameObject.Find("HorizonEnvironment");
            if (oldEnv != null) Object.DestroyImmediate(oldEnv);

            GameObject envRoot = new GameObject("HorizonEnvironment");
            var director = envRoot.AddComponent<HorizonEnvironmentDirector>();
            var biomeRuntime = envRoot.AddComponent<HorizonProceduralBiomeRuntime>();

            GameObject oceanGo = CreateMeshObj("CoastalOceanPlane", envRoot.transform, oceanMesh, matOcean, false);
            oceanGo.transform.position = new Vector3(0f, -2.35f, 0f);

            GameObject backdropGo = new GameObject("HorizonBackdropRig");
            backdropGo.transform.SetParent(envRoot.transform, false);
            CreateMeshObj("DistantMountainRing", backdropGo.transform, mountainMesh, propLib.matMountainTerrain, false);
            if (farSkylineMesh != null)
                CreateMeshObj("FarBaySkyline", backdropGo.transform, farSkylineMesh, matRealCityFar, false);

            GameObject probeGo = new GameObject("CarEnvironmentReflectionProbe");
            probeGo.transform.SetParent(envRoot.transform, false);
            probeGo.transform.position = new Vector3(2.66f, 3.0f, 0f);
            var probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            probe.resolution = 128;
            probe.size = new Vector3(600f, 200f, 600f);
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;
            probe.cullingMask = ~(1 << 5);

            Transform chunksParent = new GameObject("CorridorChunks").transform;
            chunksParent.SetParent(envRoot.transform, false);

            // 12-Chunk Pooled Endless Procedural Loop (42-slot = 5,040m):
            //   City [40,41,0..13] (1,920m, incl. Suspension Bridge [7..9] & Flyover Interchanges [3,11])
            //   Mountain [14..26]   (1,560m, incl. Illuminated Mountain Tunnel [19..21])
            //   Desert [27..39]     (1,560m, dunes, mesas, arches, saguaros, agaves)
            const int TotalChunks = 12;
            Transform[] chunkTransforms = new Transform[TotalChunks];
            GameObject[] cityVisuals = new GameObject[TotalChunks];
            GameObject[] streetFurnitureVisuals = new GameObject[TotalChunks];
            MeshFilter[] biomeTerrainFilters = new MeshFilter[TotalChunks];
            MeshRenderer[] biomeTerrainRenderers = new MeshRenderer[TotalChunks];
            GameObject[] biomeGutterObjects = new GameObject[TotalChunks];

            for (int c = 0; c < TotalChunks; c++)
            {
                chunkTransforms[c] = BuildPooledCorridorChunk(
                    c, TotalChunks, chunksParent,
                    terrainVergeMesh, vergeMats, matUrbanApron,
                    jerseyMesh, matBarrier,
                    wBeamMesh, matGuardrail,
                    poleMesh, matPole, lampLensMesh, matLampHead,
                    gantryTrussMesh, gantrySignMesh, signMats,
                    propLib.gutter120mMesh, propLib.matCurbConcrete, propLib.matMountainTerrain,
                    out cityVisuals[c], out streetFurnitureVisuals[c],
                    out biomeTerrainFilters[c], out biomeTerrainRenderers[c], out biomeGutterObjects[c]);
            }

            SerializedObject soBio = new SerializedObject(biomeRuntime);
            soBio.FindProperty("chunkLengthMeters").floatValue = 120f;
            soBio.FindProperty("cycleSlotCount").intValue = 52;

            // Lock URP renderScale=1.0 for 70+ VR FPS headroom (saves 17.4% fillrate vs 1.1)
            var urp = GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            if (urp != null && Mathf.Abs(urp.renderScale - 1.0f) > 0.01f)
            {
                urp.renderScale = 1.0f;
                EditorUtility.SetDirty(urp);
            }
            SetObjArray(soBio.FindProperty("chunkRoots"), chunkTransforms);
            SetObjArray(soBio.FindProperty("cityChunkVisuals"), cityVisuals);
            SetObjArray(soBio.FindProperty("streetFurnitureVisuals"), streetFurnitureVisuals);
            SetObjArray(soBio.FindProperty("biomeTerrainFilters"), biomeTerrainFilters);
            SetObjArray(soBio.FindProperty("biomeTerrainRenderers"), biomeTerrainRenderers);
            SetObjArray(soBio.FindProperty("biomeGutterObjects"), biomeGutterObjects);

            soBio.FindProperty("mountainTerrainMaterial").objectReferenceValue = propLib.matMountainTerrain;
            soBio.FindProperty("desertTerrainMaterial").objectReferenceValue = propLib.matDesertTerrain;

            SetObjArray(soBio.FindProperty("buildingArchetypes"), buildingArchetypes);
            soBio.FindProperty("buildingMaterial").objectReferenceValue = matRealCityNear;
            soBio.FindProperty("palmMesh").objectReferenceValue = palmMesh;
            SetObjArray(soBio.FindProperty("palmMaterials"), palmMats);
            soBio.FindProperty("pineMesh").objectReferenceValue = pineMesh;
            SetObjArray(soBio.FindProperty("pineMaterials"), pineMats);
            soBio.FindProperty("shrubMesh").objectReferenceValue = shrubMesh;
            soBio.FindProperty("shrubMaterial").objectReferenceValue = matPineNeedles;

            SetObjArray(soBio.FindProperty("firTreeMeshes"), propLib.firTreeMeshes);
            SetObjArray(soBio.FindProperty("firTreeMaterials"), propLib.firTreeMats);
            SetObjArray(soBio.FindProperty("bushMeshes"), propLib.bushMeshes);
            soBio.FindProperty("cityDeciduousTreeMesh").objectReferenceValue = propLib.cityDeciduousTreeMesh;
            SetObjArray(soBio.FindProperty("cityDeciduousTreeMaterials"), propLib.cityDeciduousTreeMats);
            SetObjArray(soBio.FindProperty("tree1Meshes"), propLib.tree1Meshes);
            SetObjArray(soBio.FindProperty("tree1Materials"), propLib.tree1Mats);
            soBio.FindProperty("tree4Mesh").objectReferenceValue = propLib.tree4Mesh;
            SetObjArray(soBio.FindProperty("tree4Materials"), propLib.tree4Mats);

            SetObjArray(soBio.FindProperty("boulderMeshes"), propLib.boulderMeshes);
            SetObjArray(soBio.FindProperty("mesaMeshes"), propLib.mesaMeshes);
            soBio.FindProperty("sandstoneArchMesh").objectReferenceValue = propLib.sandstoneArchMesh;
            SetObjArray(soBio.FindProperty("saguaroMeshes"), propLib.saguaroMeshes);
            soBio.FindProperty("agaveMesh").objectReferenceValue = propLib.agaveMesh;
            soBio.FindProperty("desertFloraMaterial").objectReferenceValue = propLib.matDesertFlora;

            soBio.FindProperty("concreteStructMaterial").objectReferenceValue = landmarkLib.matConcreteStruct;
            soBio.FindProperty("bridgeSteelMaterial").objectReferenceValue = landmarkLib.matSteelRedOrange;
            SetObjArray(soBio.FindProperty("downloadedTunnelMaterials"), landmarkLib.downloadedTunnelMaterials);
            soBio.FindProperty("bridgeDeckApronMesh").objectReferenceValue = landmarkLib.bridgeDeckApronMesh;
            soBio.FindProperty("bridgeTowerMesh").objectReferenceValue = landmarkLib.bridgeTowerMesh;
            soBio.FindProperty("bridgeCableEntryMesh").objectReferenceValue = landmarkLib.bridgeCableEntryMesh;
            soBio.FindProperty("bridgeCableCenterMesh").objectReferenceValue = landmarkLib.bridgeCableCenterMesh;
            soBio.FindProperty("bridgeCableExitMesh").objectReferenceValue = landmarkLib.bridgeCableExitMesh;
            soBio.FindProperty("tunnelSegmentMesh").objectReferenceValue = landmarkLib.tunnelSegmentMesh;
            soBio.FindProperty("tunnelFanMesh").objectReferenceValue = landmarkLib.tunnelFanMesh;
            soBio.FindProperty("tunnelFanMaterial").objectReferenceValue = landmarkLib.tunnelFanMaterial;
            soBio.FindProperty("flyoverInterchangeMesh").objectReferenceValue = landmarkLib.flyoverInterchangeMesh;
            soBio.ApplyModifiedPropertiesWithoutUndo();

            var playerCar = Object.FindAnyObjectByType<VRCarController>();
            Light sun = FindMainDirectionalLight();
            SerializedObject soDir = new SerializedObject(director);
            soDir.FindProperty("playerCar").objectReferenceValue = playerCar != null ? playerCar.transform : null;
            soDir.FindProperty("sunLight").objectReferenceValue = sun;
            soDir.FindProperty("dynamicSkyboxMaterial").objectReferenceValue = matSkybox;
            soDir.FindProperty("carReflectionProbe").objectReferenceValue = probe;
            soDir.FindProperty("proceduralBiomeRuntime").objectReferenceValue = biomeRuntime;
            soDir.FindProperty("chunkLengthMeters").floatValue = 120f;
            soDir.FindProperty("behindChunkOffset").intValue = 2;
            soDir.FindProperty("oceanPlaneTransform").objectReferenceValue = oceanGo.transform;
            soDir.FindProperty("horizonBackdropTransform").objectReferenceValue = backdropGo.transform;
            var chunksProp = soDir.FindProperty("corridorChunks");
            chunksProp.arraySize = chunkTransforms.Length;
            for (int i = 0; i < chunkTransforms.Length; i++)
                chunksProp.GetArrayElementAtIndex(i).objectReferenceValue = chunkTransforms[i];
            soDir.ApplyModifiedPropertiesWithoutUndo();

            RenderSettings.skybox = matSkybox;
            director.ApplyTimeOfDay(TimeOfDayMode.Sunset);
            director.ForceRefreshPlacement();
            EnsureCameraFarClips();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            Debug.Log("[HorizonEnvironmentBuilder] Built High-Detail Photorealistic Coastal Highway Environment!");
        }

        private static void SetObjArray<T>(SerializedProperty prop, T[] items) where T : Object
        {
            prop.arraySize = items != null ? items.Length : 0;
            if (items == null) return;
            for (int i = 0; i < items.Length; i++)
                prop.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }

        private static Transform BuildPooledCorridorChunk(
            int chunkIdx, int totalChunks, Transform parent,
            Mesh terrainVergeMesh, Material[] vergeMats, Material matUrbanApron,
            Mesh jerseyMesh, Material matBarrier,
            Mesh wBeamMesh, Material matGuardrail,
            Mesh poleMesh, Material matPole, Mesh lampLensMesh, Material matLampHead,
            Mesh gantryTrussMesh, Mesh gantrySignMesh, Material[] signMats,
            Mesh gutter120mMesh, Material matCurbConcrete, Material defaultTerrainMat,
            out GameObject cityVisualsGo, out GameObject streetFurnitureGo,
            out MeshFilter terrainMf, out MeshRenderer terrainMr, out GameObject gutterGo)
        {
            GameObject chunkGo = new GameObject($"HighwayChunk_{chunkIdx:00}");
            chunkGo.transform.SetParent(parent, false);
            int initSlot = (chunkIdx >= totalChunks - 2) ? (chunkIdx - totalChunks) : chunkIdx;
            chunkGo.transform.position = new Vector3(0f, 0f, initSlot * 120f);
            Transform root = chunkGo.transform;

            // Always-active highway safety parapets & W-beam guardrails
            var jbL = CreateMeshObj("ContouredJerseyBarrier_L", root, jerseyMesh, matBarrier, false);
            jbL.transform.localPosition = new Vector3(-12.22f, 0f, 0f);
            var jbR = CreateMeshObj("ContouredJerseyBarrier_R", root, jerseyMesh, matBarrier, false);
            jbR.transform.localPosition = new Vector3(12.22f, 0f, 120f);
            jbR.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

            var railL = CreateMeshObj("WBeamGuardrail_L", root, wBeamMesh, matGuardrail, false);
            railL.transform.localPosition = new Vector3(-12.02f, 0.94f, 0f);
            var railR = CreateMeshObj("WBeamGuardrail_R", root, wBeamMesh, matGuardrail, false);
            railR.transform.localPosition = new Vector3(12.02f, 0.94f, 120f);
            railR.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

            // Streetlights & Overhead Gantries (hidden inside mountain tunnel slots)
            streetFurnitureGo = new GameObject("StreetFurniture");
            streetFurnitureGo.transform.SetParent(root, false);
            for (int p = 0; p < 3; p++)
            {
                float pz = 20f + p * 40f;
                CreateStreetlight($"Streetlamp_L_{p}", streetFurnitureGo.transform, new Vector3(-12.75f, 0f, pz), Quaternion.identity,
                    poleMesh, matPole, lampLensMesh, matLampHead);
                CreateStreetlight($"Streetlamp_R_{p}", streetFurnitureGo.transform, new Vector3(12.75f, 0f, pz), Quaternion.Euler(0f, 180f, 0f),
                    poleMesh, matPole, lampLensMesh, matLampHead);
            }
            if (chunkIdx % 3 == 0)
            {
                int signBaseIdx = (chunkIdx / 3) % 4;
                GameObject gantry = CreateMeshObj("OverheadHighwayGantry", streetFurnitureGo.transform, gantryTrussMesh, matGuardrail, false);
                gantry.transform.localPosition = new Vector3(0f, 0f, 82f);

                GameObject signL = CreateMeshObj("GantrySign_Left", gantry.transform, gantrySignMesh, signMats[signBaseIdx], false);
                signL.transform.localPosition = new Vector3(-5.15f, 7.62f, -0.45f);
                signL.transform.localScale = new Vector3(7.6f, 2.75f, 1f);

                GameObject signR = CreateMeshObj("GantrySign_Right", gantry.transform, gantrySignMesh, signMats[(signBaseIdx + 1) % 4], false);
                signR.transform.localPosition = new Vector3(5.15f, 7.62f, -0.45f);
                signR.transform.localScale = new Vector3(7.6f, 2.75f, 1f);
            }

            // City Ground Apron & Roadside Verge (hidden on Suspension Bridge, Mountain, Desert)
            cityVisualsGo = new GameObject("CityVisuals");
            cityVisualsGo.transform.SetParent(root, false);
            CreateMultiMatMeshObj("RoadsideTerrainAndWalks", cityVisualsGo.transform, terrainVergeMesh, vergeMats, false);

            var leftSlab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            leftSlab.name = "UrbanDistrictBaseSlab";
            Object.DestroyImmediate(leftSlab.GetComponent<Collider>());
            leftSlab.transform.SetParent(cityVisualsGo.transform, false);
            leftSlab.transform.localPosition = new Vector3(-126f, -0.34f, 60f);
            leftSlab.transform.localScale = new Vector3(196f, 0.36f, 120f);
            leftSlab.GetComponent<MeshRenderer>().sharedMaterial = matUrbanApron;

            // Runtime Procedural Biome Terrain Mesh + Curbs (active in Mountain & Desert)
            GameObject terrGo = new GameObject("BiomeProceduralTerrain");
            terrGo.transform.SetParent(root, false);
            terrainMf = terrGo.AddComponent<MeshFilter>();
            terrainMr = terrGo.AddComponent<MeshRenderer>();
            terrainMr.sharedMaterial = defaultTerrainMat;
            terrainMr.shadowCastingMode = ShadowCastingMode.Off;
            terrGo.SetActive(false);

            gutterGo = CreateMeshObj("BiomeGutter120m", root, gutter120mMesh, matCurbConcrete, false);
            gutterGo.SetActive(false);

            return root;
        }

        private static Transform BuildCorridorChunk(
            int chunkIdx, int totalChunks, Transform parent,
            Mesh terrainVergeMesh, Material[] vergeMats, Material matUrbanApron,
            Mesh jerseyMesh, Material matBarrier,
            Mesh wBeamMesh, Material matGuardrail,
            Mesh poleMesh, Material matPole, Mesh lampLensMesh, Material matLampHead,
            Mesh gantryTrussMesh, Mesh gantrySignMesh, Material[] signMats,
            Mesh pineMesh, Material[] pineMats, Mesh palmMesh, Material[] palmMats, Mesh shrubMesh, Material matShrub,
            Mesh[] realCityStrips, Mesh[] realBayfrontClusters, Material matRealCity,
            HorizonBiomeBuilder.BiomeAssetsBundle biomeBundle)
        {
            GameObject chunkGo = new GameObject($"HighwayChunk_{chunkIdx:00}");
            chunkGo.transform.SetParent(parent, false);
            int initSlot = (chunkIdx >= totalChunks - 2) ? (chunkIdx - totalChunks) : chunkIdx;
            chunkGo.transform.position = new Vector3(0f, 0f, initSlot * 120f);
            Transform root = chunkGo.transform;

            // Shared Highway Safety Parapet, Guardrails, Lighting & Gantries across all biomes
            var jbL = CreateMeshObj("ContouredJerseyBarrier_L", root, jerseyMesh, matBarrier, false);
            jbL.transform.localPosition = new Vector3(-12.22f, 0f, 0f);
            var jbR = CreateMeshObj("ContouredJerseyBarrier_R", root, jerseyMesh, matBarrier, false);
            jbR.transform.localPosition = new Vector3(12.22f, 0f, 120f);
            jbR.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

            var railL = CreateMeshObj("WBeamGuardrail_L", root, wBeamMesh, matGuardrail, false);
            railL.transform.localPosition = new Vector3(-12.02f, 0.94f, 0f);
            var railR = CreateMeshObj("WBeamGuardrail_R", root, wBeamMesh, matGuardrail, false);
            railR.transform.localPosition = new Vector3(12.02f, 0.94f, 120f);
            railR.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

            for (int p = 0; p < 3; p++)
            {
                float pz = 20f + p * 40f;
                CreateStreetlight($"Streetlamp_L_{p}", root, new Vector3(-12.75f, 0f, pz), Quaternion.identity,
                    poleMesh, matPole, lampLensMesh, matLampHead);
                CreateStreetlight($"Streetlamp_R_{p}", root, new Vector3(12.75f, 0f, pz), Quaternion.Euler(0f, 180f, 0f),
                    poleMesh, matPole, lampLensMesh, matLampHead);
            }

            if (chunkIdx % 3 == 0)
            {
                int signBaseIdx = (chunkIdx / 3) % 4;
                GameObject gantry = CreateMeshObj("OverheadHighwayGantry", root, gantryTrussMesh, matGuardrail, false);
                gantry.transform.localPosition = new Vector3(0f, 0f, 82f);

                GameObject signL = CreateMeshObj("GantrySign_Left", gantry.transform, gantrySignMesh, signMats[signBaseIdx], false);
                signL.transform.localPosition = new Vector3(-5.15f, 7.62f, -0.45f);
                signL.transform.localScale = new Vector3(7.6f, 2.75f, 1f);

                GameObject signR = CreateMeshObj("GantrySign_Right", gantry.transform, gantrySignMesh, signMats[(signBaseIdx + 1) % 4], false);
                signR.transform.localPosition = new Vector3(5.15f, 7.62f, -0.45f);
                signR.transform.localScale = new Vector3(7.6f, 2.75f, 1f);
            }

            // Route biome zone geometry per chunk slot:
            bool isMountain = chunkIdx >= 3 && chunkIdx <= 7;
            bool isDesert   = chunkIdx >= 8 && chunkIdx <= 12;

            if (isMountain && biomeBundle != null)
            {
                int roleIdx = chunkIdx == 3 ? 0 : chunkIdx == 7 ? 3 : (chunkIdx % 2 == 0 ? 1 : 2);
                Material[] mtnTerrMats = { biomeBundle.matMountainTerrain, biomeBundle.matCurbConcrete };
                CreateMultiMatMeshObj($"MountainCliffTerrain_{chunkIdx}", root, biomeBundle.mountainTerrainMeshes[roleIdx], mtnTerrMats, false);
                CreateMeshObj($"MountainGraniteBoulders_{chunkIdx}", root, biomeBundle.mountainRockMeshes[roleIdx], biomeBundle.matMountainTerrain, false);
                CreateMultiMatMeshObj($"MountainPineForest_{chunkIdx}", root, biomeBundle.mountainForestMeshes[roleIdx], biomeBundle.pineMats, false);
                return root;
            }

            if (isDesert && biomeBundle != null)
            {
                int roleIdx = chunkIdx == 8 ? 0 : chunkIdx == 12 ? 3 : (chunkIdx % 2 == 0 ? 2 : 1);
                Material[] desTerrMats = { biomeBundle.matDesertTerrain, biomeBundle.matCurbConcrete };
                CreateMultiMatMeshObj($"DesertDuneTerrain_{chunkIdx}", root, biomeBundle.desertTerrainMeshes[roleIdx], desTerrMats, false);
                CreateMeshObj($"DesertRedRockMesas_{chunkIdx}", root, biomeBundle.desertMesaMeshes[roleIdx], biomeBundle.matDesertTerrain, false);
                CreateMeshObj($"DesertSaguaroFlora_{chunkIdx}", root, biomeBundle.desertFloraMeshes[roleIdx], biomeBundle.matDesertFlora, false);
                return root;
            }

            // CITY ZONE ([13, 14, 0, 1, 2]): Full 360-degree modern skyscrapers, urban avenue grid & coastal harbor
            CreateMultiMatMeshObj("RoadsideTerrainAndWalks", root, terrainVergeMesh, vergeMats, false);

            var leftSlab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            leftSlab.name = "UrbanDistrictBaseSlab";
            Object.DestroyImmediate(leftSlab.GetComponent<Collider>());
            leftSlab.transform.SetParent(root, false);
            leftSlab.transform.localPosition = new Vector3(-126f, -0.34f, 60f);
            leftSlab.transform.localScale = new Vector3(196f, 0.36f, 120f);
            leftSlab.GetComponent<MeshRenderer>().sharedMaterial = matUrbanApron;

            System.Random rng = new System.Random(1900 + chunkIdx * 97);
            for (int t = 0; t < 11; t++)
            {
                float tz = 5f + t * 10.6f + (float)(rng.NextDouble() - 0.5) * 3.2f;
                bool usePalm = (t % 3 == 1);
                float lx = -16.8f - (float)rng.NextDouble() * 8.2f;
                float lBermY = EvalBermHeight(Mathf.Abs(lx));
                float lScale = Mathf.Lerp(0.84f, 1.32f, (float)rng.NextDouble());

                GameObject treeL = CreateMultiMatMeshObj($"Tree_L_{t}", root, usePalm ? palmMesh : pineMesh, usePalm ? palmMats : pineMats, false);
                treeL.transform.localPosition = new Vector3(lx, lBermY - 0.08f, tz);
                treeL.transform.localRotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                treeL.transform.localScale = Vector3.one * lScale;

                if (t % 2 == 0)
                {
                    float sx = -14.8f - (float)rng.NextDouble() * 6.5f;
                    GameObject shrub = CreateMeshObj($"Shrub_L_{t}", root, shrubMesh, matShrub, false);
                    shrub.transform.localPosition = new Vector3(sx, EvalBermHeight(Mathf.Abs(sx)) - 0.08f, tz + 3.8f);
                    shrub.transform.localRotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                    shrub.transform.localScale = Vector3.one * Mathf.Lerp(0.75f, 1.25f, (float)rng.NextDouble());
                }

                if (t % 2 == 0 || chunkIdx % 2 == 1)
                {
                    float rx = 16.5f + (float)rng.NextDouble() * 9.0f;
                    float rBermY = EvalBermHeight(rx);
                    float rScale = Mathf.Lerp(0.82f, 1.24f, (float)rng.NextDouble());
                    bool rightPalm = (t % 2 == 0) || (chunkIdx % 2 == 0);
                    GameObject treeR = CreateMultiMatMeshObj($"Tree_R_{t}", root, rightPalm ? palmMesh : pineMesh, rightPalm ? palmMats : pineMats, false);
                    treeR.transform.localPosition = new Vector3(rx, rBermY - 0.08f, tz);
                    treeR.transform.localRotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                    treeR.transform.localScale = Vector3.one * rScale;
                }
            }

            if (realCityStrips != null && realCityStrips.Length > 0 && matRealCity != null)
            {
                Mesh stripMesh = realCityStrips[chunkIdx % realCityStrips.Length];
                if (stripMesh != null)
                    CreateMeshObj("RealCityDistrict_L", root, stripMesh, matRealCity, false);
            }

            if (chunkIdx == 0 || chunkIdx == 1 || chunkIdx == 14)
            {
                var pier = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pier.name = "MarinaWaterfrontPlaza";
                Object.DestroyImmediate(pier.GetComponent<Collider>());
                pier.transform.SetParent(root, false);
                pier.transform.localPosition = new Vector3(53f, -1.35f, 60f);
                pier.transform.localScale = new Vector3(44f, 2.55f, 92f);
                pier.GetComponent<MeshRenderer>().sharedMaterial = vergeMats[1];

                if (realBayfrontClusters != null && realBayfrontClusters.Length > 0 && matRealCity != null)
                {
                    Mesh bayMesh = realBayfrontClusters[chunkIdx % realBayfrontClusters.Length];
                    if (bayMesh != null)
                        CreateMeshObj("RealBayfrontTowers_R", root, bayMesh, matRealCity, false);
                }
            }

            return root;
        }

        private static float EvalBermHeight(float absX)
        {
            // Concrete gutter flat 12.4..13.2 -> grassy berm crests gently around absX=21 -> slopes cleanly back near 28..31
            if (absX <= 13.2f || absX >= 28.5f) return -0.04f;
            float t = Mathf.InverseLerp(13.2f, 28.5f, absX);
            return -0.04f + Mathf.Sin(t * Mathf.PI) * 0.72f;
        }

        private static void CreateStreetlight(
            string name, Transform parent, Vector3 localPos, Quaternion localRot,
            Mesh poleMesh, Material matPole, Mesh lensMesh, Material matLampHead)
        {
            GameObject go = CreateMeshObj(name, parent, poleMesh, matPole, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            CreateMeshObj("LED_Lens", go.transform, lensMesh, matLampHead, false);
        }

        private static void UpgradeTestProvingGround(Material matAsphalt, Material matBarrier)
        {
            GameObject pg = GameObject.Find("TestProvingGround");
            if (pg == null) return;

            Transform deck = pg.transform.Find("AsphaltHighwayDeck");
            if (deck != null && deck.TryGetComponent<MeshRenderer>(out var deckMr))
            {
                deckMr.sharedMaterial = matAsphalt;
                deckMr.receiveShadows = true;
            }

            // Keep BoxColliders on HighwayBarrier_L/R active for physics, disable plain rectangular renderer
            // so our contoured New Jersey concrete safety parapet renders seamlessly instead.
            string[] barriers = { "HighwayBarrier_L", "HighwayBarrier_R" };
            foreach (string bName in barriers)
            {
                Transform bT = pg.transform.Find(bName);
                if (bT != null && bT.TryGetComponent<MeshRenderer>(out var bMr))
                {
                    bMr.sharedMaterial = matBarrier;
                    bMr.enabled = false;
                }
            }

            Transform oldPosts = pg.transform.Find("HighwayGuidePosts");
            if (oldPosts != null)
                oldPosts.gameObject.SetActive(false);
        }

        private static void EnsureCameraFarClips()
        {
            foreach (var cam in Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (cam != null && cam.farClipPlane >= 500f && cam.farClipPlane < 1800f)
                    cam.farClipPlane = 1800f;
            }
        }

        private static Light FindMainDirectionalLight()
        {
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (l.type == LightType.Directional) return l;
            return null;
        }

        private static GameObject CreateMeshObj(string name, Transform parent, Mesh mesh, Material mat, bool castShadows)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            mr.receiveShadows = true;
            return go;
        }

        private static GameObject CreateMultiMatMeshObj(string name, Transform parent, Mesh mesh, Material[] mats, bool castShadows)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            mr.receiveShadows = true;
            return go;
        }

        // ==================== HIGH-DETAIL MESH GENERATORS ====================

        private static Mesh BuildRealPineTreeMesh()
        {
            var mb = new MeshBuilder();
            Color trunkCol = new Color(0.88f, 0.85f, 0.82f, 0f);

            // Submesh 0: 14-sided tapered organically crooked redwood/pine trunk + primary boughs
            Vector3 p0 = Vector3.zero;
            Vector3 p1 = new Vector3(0.06f, 3.2f, 0.04f);
            Vector3 p2 = new Vector3(-0.04f, 6.8f, 0.08f);
            Vector3 p3 = new Vector3(0.02f, 10.6f, 0.02f);
            Vector3 p4 = new Vector3(0f, 13.0f, 0f);
            mb.AddCylinder(p0, p1, 0.56f, 0.36f, 14, trunkCol, trunkCol, true, 1f, 2.2f, 0f, 0);
            mb.AddCylinder(p1, p2, 0.36f, 0.25f, 12, trunkCol, trunkCol, true, 1f, 2.2f, 2.2f, 0);
            mb.AddCylinder(p2, p3, 0.25f, 0.14f, 10, trunkCol, trunkCol, true, 1f, 2.2f, 4.4f, 0);
            mb.AddCylinder(p3, p4, 0.14f, 0.04f, 8, trunkCol, trunkCol, true, 1f, 1.5f, 6.6f, 0);

            // Submesh 1: 38 crossed curved 3D pine-bough branch fans with botanical cutout cards
            var rng = new System.Random(301);
            int tiers = 7;
            for (int tier = 0; tier < tiers; tier++)
            {
                float tierNorm = tier / (float)(tiers - 1);
                float baseY = Mathf.Lerp(2.8f, 11.4f, tierNorm);
                float branchLen = Mathf.Lerp(4.2f, 1.35f, tierNorm * 0.92f);
                float branchWidth = Mathf.Lerp(3.1f, 1.15f, tierNorm * 0.90f);
                int count = tier < 5 ? 6 : 4;

                for (int b = 0; b < count; b++)
                {
                    float ang = (b / (float)count) * Mathf.PI * 2f + tier * 0.58f + (float)(rng.NextDouble() - 0.5) * 0.28f;
                    Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                    Vector3 side = new Vector3(-dir.z, 0f, dir.x);
                    Vector3 origin = new Vector3(0f, baseY + (float)(rng.NextDouble() - 0.5) * 0.55f, 0f);

                    // Draw woody interior limb on Submesh 0
                    Vector3 limbTip = origin + dir * (branchLen * 0.52f) + Vector3.up * 0.18f;
                    mb.AddCylinder(origin, limbTip, 0.09f * (1f - tierNorm * 0.5f), 0.03f, 6, trunkCol, trunkCol, false, 1f, 1f, 0f, 0);

                    // Curved 2-segment horizontal/pitched bough card + vertical crossed stabilizer card
                    float pitch = Mathf.Lerp(-0.35f, 0.65f, tierNorm);
                    Vector3 midPt = origin + dir * (branchLen * 0.52f) + Vector3.up * (0.28f + pitch * 0.3f);
                    Vector3 tipPt = origin + dir * branchLen + Vector3.up * (pitch - 0.38f * (1f - tierNorm));

                    float halfW = branchWidth * 0.5f;
                    float tilt = ((b % 2 == 0) ? 0.22f : -0.22f);
                    Vector3 sOff = side * halfW + Vector3.up * (tilt * halfW);
                    Vector3 sMid = side * (halfW * 0.95f) + Vector3.up * (tilt * halfW);
                    Vector3 sTip = side * (halfW * 0.72f) + Vector3.up * (tilt * halfW);

                    Color cRoot = new Color(0.78f, 0.84f, 0.76f, 0.08f);
                    Color cMid = new Color(0.92f, 0.96f, 0.88f, 0.48f);
                    Color cTip = new Color(1.00f, 1.00f, 0.94f, 0.95f);

                    mb.AddQuadSmooth(origin - sOff, midPt - sMid, midPt + sMid, origin + sOff,
                        Vector3.up, Vector3.up, Vector3.up, Vector3.up, cRoot, cMid, cMid, cRoot,
                        new Vector2(0, 0), new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0), 1);
                    mb.AddQuadSmooth(midPt - sMid, tipPt - sTip, tipPt + sTip, midPt + sMid,
                        Vector3.up, Vector3.up, Vector3.up, Vector3.up, cMid, cTip, cTip, cMid,
                        new Vector2(0, 0.5f), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0.5f), 1);

                    // Secondary angled upright needle fan for 3D volumetric density when seen dead-ahead
                    Vector3 vOff = Vector3.up * (halfW * 0.52f) + side * (halfW * 0.25f);
                    mb.AddQuadSmooth(origin - vOff, midPt - vOff, midPt + vOff, origin + vOff,
                        side, side, side, side, cRoot, cMid, cMid, cRoot,
                        new Vector2(0, 0), new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0), 1);
                    mb.AddQuadSmooth(midPt - vOff, tipPt - vOff * 0.75f, tipPt + vOff * 0.75f, midPt + vOff,
                        side, side, side, side, cMid, cTip, cTip, cMid,
                        new Vector2(0, 0.5f), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0.5f), 1);
                }
            }

            // Crown leader spire cards
            for (int c = 0; c < 3; c++)
            {
                float a = (c / 3f) * Mathf.PI;
                Vector3 s = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.85f;
                Color cLo = new Color(0.85f, 0.90f, 0.82f, 0.25f);
                Color cHi = new Color(1.00f, 1.00f, 0.94f, 0.95f);
                mb.AddQuadSmooth(new Vector3(0, 11.2f, 0) - s, new Vector3(0, 13.8f, 0) - s * 0.5f, new Vector3(0, 13.8f, 0) + s * 0.5f, new Vector3(0, 11.2f, 0) + s,
                    Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward, cLo, cHi, cHi, cLo,
                    new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), 1);
            }

            return mb.ToMesh("Mesh_Env_RealPineTree");
        }

        private static Mesh BuildRealPalmTreeMesh()
        {
            var mb = new MeshBuilder();
            Color trunkCol = new Color(0.92f, 0.88f, 0.84f, 0f);

            // Submesh 0: 10-segment organically arched ring-scarred palm trunk up to 9.8m + flared root base
            int segs = 10;
            Vector3 prev = Vector3.zero;
            float prevR = 0.44f;
            for (int i = 1; i <= segs; i++)
            {
                float t = i / (float)segs;
                Vector3 next = new Vector3(Mathf.Sin(t * 1.15f) * 1.35f, t * 9.8f, Mathf.Sin(t * 0.8f) * 0.35f);
                float nextR = Mathf.Lerp(0.36f, 0.16f, Mathf.Pow(t, 0.65f));
                mb.AddCylinder(prev, next, prevR, nextR, 12, trunkCol, trunkCol, i == segs, 1f, 0.65f, (i - 1) * 0.65f, 0);
                prev = next;
                prevR = nextR;
            }

            // Submesh 1: 20 arched V-folded multi-segment pinnate palm fronds across 3 canopy crown levels
            int[] tierCounts = { 6, 8, 6 };
            float[] tierPitch = { 0.88f, 0.34f, -0.18f };
            float[] tierLen = { 3.5f, 4.8f, 4.5f };
            float[] tierDroop = { 1.4f, 2.35f, 3.1f };

            for (int tier = 0; tier < 3; tier++)
            {
                int nFronds = tierCounts[tier];
                for (int f = 0; f < nFronds; f++)
                {
                    float ang = (f / (float)nFronds) * Mathf.PI * 2f + tier * 0.44f;
                    Vector3 fwd = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                    Vector3 side = new Vector3(-fwd.z, 0f, fwd.x);

                    int segF = 5;
                    float len = tierLen[tier];
                    float halfWidth = 1.18f;
                    Vector3 lastL = prev, lastC = prev, lastR = prev;
                    Vector2 lastUvL = new Vector2(0, 0), lastUvC = new Vector2(0.5f, 0), lastUvR = new Vector2(1, 0);

                    for (int s = 1; s <= segF; s++)
                    {
                        float t = s / (float)segF;
                        float archY = t * tierPitch[tier] * len * 0.48f - (t * t) * tierDroop[tier];
                        Vector3 center = prev + fwd * (t * len) + Vector3.up * archY;
                        float wProfile = Mathf.Sin(Mathf.Clamp01(t * 0.92f + 0.08f) * Mathf.PI) * 0.92f + 0.08f;
                        float hw = halfWidth * wProfile;
                        // Realistic V-fold along central rachis (outer leaflets dip slightly down)
                        Vector3 pL = center - side * hw - Vector3.up * (hw * 0.24f);
                        Vector3 pR = center + side * hw - Vector3.up * (hw * 0.24f);

                        Vector2 uvL = new Vector2(0f, t);
                        Vector2 uvC = new Vector2(0.5f, t);
                        Vector2 uvR = new Vector2(1f, t);

                        Color cPrev = Color.Lerp(new Color(0.84f, 0.88f, 0.78f, 0.08f), new Color(1.0f, 1.0f, 0.92f, 1.0f), (s - 1) / (float)segF);
                        Color cCur = Color.Lerp(new Color(0.84f, 0.88f, 0.78f, 0.08f), new Color(1.0f, 1.0f, 0.92f, 1.0f), t);

                        mb.AddQuadSmooth(lastL, pL, center, lastC, Vector3.up, Vector3.up, Vector3.up, Vector3.up,
                            cPrev, cCur, cCur, cPrev, lastUvL, uvL, uvC, lastUvC, 1);
                        mb.AddQuadSmooth(lastC, center, pR, lastR, Vector3.up, Vector3.up, Vector3.up, Vector3.up,
                            cPrev, cCur, cCur, cPrev, lastUvC, uvC, uvR, lastUvR, 1);

                        lastL = pL; lastC = center; lastR = pR;
                        lastUvL = uvL; lastUvC = uvC; lastUvR = uvR;
                    }
                }
            }
            return mb.ToMesh("Mesh_Env_RealPalmTree");
        }

        private static Mesh BuildCoastalShrubMesh()
        {
            var mb = new MeshBuilder();
            Color cBase = new Color(0.75f, 0.82f, 0.72f, 0.1f);
            Color cTip = new Color(0.95f, 0.98f, 0.88f, 0.85f);
            for (int i = 0; i < 8; i++)
            {
                float ang = (i / 8f) * Mathf.PI * 2f;
                Vector3 fwd = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 side = new Vector3(-fwd.z, 0f, fwd.x) * 0.95f;
                Vector3 tip = fwd * 1.55f + Vector3.up * 1.25f;
                mb.AddQuadSmooth(-side * 0.45f, tip - side, tip + side, side * 0.45f,
                    Vector3.up, Vector3.up, Vector3.up, Vector3.up, cBase, cTip, cTip, cBase,
                    new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), 0);
            }
            return mb.ToMesh("Mesh_Env_CoastalShrub");
        }

        private static Mesh BuildSmoothStreetlightMesh()
        {
            var mb = new MeshBuilder();
            Color col = Color.white;
            // Base bolted flange + pedestal + 12-sided vertical tapered pole + 12-step smooth curved gooseneck
            mb.AddBox(new Vector3(0f, 0.08f, 0f), new Vector3(0.54f, 0.16f, 0.54f), col);
            mb.AddCylinder(new Vector3(0f, 0.16f, 0f), new Vector3(0f, 0.65f, 0f), 0.22f, 0.18f, 12, col, col);
            mb.AddCylinder(new Vector3(0f, 0.65f, 0f), new Vector3(0f, 7.20f, 0f), 0.135f, 0.085f, 12, col, col);

            Vector3 prev = new Vector3(0f, 7.15f, 0f);
            float prevR = 0.085f;
            int arcSteps = 8;
            for (int i = 1; i <= arcSteps; i++)
            {
                float t = i / (float)arcSteps;
                float x = Mathf.Lerp(0f, 2.30f, t);
                float y = 7.15f + Mathf.Sin(t * Mathf.PI * 0.5f) * 1.32f;
                Vector3 next = new Vector3(x, y, 0f);
                float nextR = Mathf.Lerp(0.085f, 0.052f, t);
                mb.AddCylinder(prev, next, prevR, nextR, 8, col, col, i == arcSteps);
                prev = next;
                prevR = nextR;
            }
            // Aerodynamic cobra-head die-cast aluminum housing + cooling fins
            mb.AddBox(new Vector3(2.42f, 8.48f, 0f), new Vector3(0.92f, 0.16f, 0.38f), col);
            mb.AddBox(new Vector3(2.38f, 8.58f, 0f), new Vector3(0.72f, 0.06f, 0.30f), col);
            return mb.ToMesh("Mesh_Env_StreetlightPole");
        }

        private static Mesh BuildStreetlampLensMesh()
        {
            var mb = new MeshBuilder();
            mb.AddBox(new Vector3(2.42f, 8.39f, 0f), new Vector3(0.76f, 0.04f, 0.28f), Color.white);
            return mb.ToMesh("Mesh_Env_StreetlampLens");
        }

        private static Mesh BuildContouredJerseyBarrierMesh(float lengthMeters)
        {
            var mb = new MeshBuilder();
            // Contoured New Jersey precast profile centered at X=0, base Y=0, height Y=0.92m
            // Extruded along Z = 0 .. lengthMeters in 12m precast segments
            Vector2[] profile =
            {
                new Vector2(-0.30f, 0.00f),
                new Vector2(-0.28f, 0.18f),
                new Vector2(-0.14f, 0.42f),
                new Vector2(-0.09f, 0.88f),
                new Vector2(-0.06f, 0.92f),
                new Vector2( 0.06f, 0.92f),
                new Vector2( 0.09f, 0.88f),
                new Vector2( 0.14f, 0.42f),
                new Vector2( 0.28f, 0.18f),
                new Vector2( 0.30f, 0.00f),
            };
            int segsZ = 10;
            float dz = lengthMeters / segsZ;
            for (int sz = 0; sz < segsZ; sz++)
            {
                float z0 = sz * dz;
                float z1 = z0 + dz;
                for (int p = 0; p < profile.Length - 1; p++)
                {
                    Vector3 a0 = new Vector3(profile[p].x, profile[p].y, z0);
                    Vector3 a1 = new Vector3(profile[p + 1].x, profile[p + 1].y, z0);
                    Vector3 b1 = new Vector3(profile[p + 1].x, profile[p + 1].y, z1);
                    Vector3 b0 = new Vector3(profile[p].x, profile[p].y, z1);
                    mb.AddQuad(a0, a1, b1, b0, Color.white, Vector2.zero, Vector2.up, Vector2.one, Vector2.right);
                }
            }
            return mb.ToMesh("Mesh_Env_JerseyBarrier120m");
        }

        private static Mesh BuildWBeamGuardrailMesh(float lengthMeters)
        {
            var mb = new MeshBuilder();
            Color col = Color.white;
            // Corrugated steel W-beam rail mounted above Jersey shoulder + I-posts every 4m
            mb.AddBox(new Vector3(0f, 0.0f, lengthMeters * 0.5f), new Vector3(0.08f, 0.28f, lengthMeters), col);
            mb.AddBox(new Vector3(0.045f, 0.07f, lengthMeters * 0.5f), new Vector3(0.06f, 0.06f, lengthMeters), col);
            mb.AddBox(new Vector3(0.045f, -0.07f, lengthMeters * 0.5f), new Vector3(0.06f, 0.06f, lengthMeters), col);
            for (float z = 2f; z < lengthMeters; z += 4f)
            {
                mb.AddBox(new Vector3(-0.14f, -0.14f, z), new Vector3(0.12f, 0.42f, 0.12f), col);
                mb.AddBox(new Vector3(-0.07f, 0.0f, z), new Vector3(0.12f, 0.18f, 0.14f), col);
            }
            return mb.ToMesh("Mesh_Env_WBeamGuardrail120m");
        }

        private static Mesh BuildGantryTrussMesh()
        {
            var mb = new MeshBuilder();
            Color col = Color.white;
            float spanHalf = 13.15f;
            float clearY = 6.95f;
            float topY = 8.35f;

            foreach (float sx in new[] { -spanHalf, spanHalf })
            {
                mb.AddCylinder(new Vector3(sx, 0f, -0.26f), new Vector3(sx, topY, -0.26f), 0.16f, 0.14f, 8, col, col);
                mb.AddCylinder(new Vector3(sx, 0f,  0.26f), new Vector3(sx, topY,  0.26f), 0.16f, 0.14f, 8, col, col);
                mb.AddBox(new Vector3(sx, 0.35f, 0f), new Vector3(0.90f, 0.72f, 1.15f), col);
                for (float y = 1.2f; y < topY; y += 1.4f)
                {
                    mb.AddCylinder(new Vector3(sx, y, -0.26f), new Vector3(sx, y, 0.26f), 0.06f, 0.06f, 6, col, col, false);
                    mb.AddCylinder(new Vector3(sx, y, -0.26f), new Vector3(sx, Mathf.Min(topY, y + 1.4f), 0.26f), 0.045f, 0.045f, 6, col, col, false);
                }
            }

            float fullW = spanHalf * 2f + 0.55f;
            mb.AddBox(new Vector3(0f, clearY, -0.26f), new Vector3(fullW, 0.18f, 0.18f), col);
            mb.AddBox(new Vector3(0f, clearY,  0.26f), new Vector3(fullW, 0.18f, 0.18f), col);
            mb.AddBox(new Vector3(0f, topY, -0.26f), new Vector3(fullW, 0.18f, 0.18f), col);
            mb.AddBox(new Vector3(0f, topY,  0.26f), new Vector3(fullW, 0.18f, 0.18f), col);
            for (float x = -spanHalf + 1.2f; x <= spanHalf - 1.2f; x += 2.2f)
            {
                mb.AddCylinder(new Vector3(x, clearY, -0.26f), new Vector3(x, topY, -0.26f), 0.055f, 0.055f, 6, col, col, false);
                mb.AddCylinder(new Vector3(x, clearY,  0.26f), new Vector3(x, topY,  0.26f), 0.055f, 0.055f, 6, col, col, false);
                mb.AddCylinder(new Vector3(x, clearY, -0.26f), new Vector3(Mathf.Min(spanHalf, x + 2.2f), topY, -0.26f), 0.045f, 0.045f, 6, col, col, false);
            }

            return mb.ToMesh("Mesh_Env_HighwayGantryTruss");
        }

        private static Mesh BuildGantrySignBoardMesh()
        {
            var mb = new MeshBuilder();
            Color col = Color.white;
            Vector3 p000 = new Vector3(-0.5f, -0.5f, -0.05f);
            Vector3 p100 = new Vector3( 0.5f, -0.5f, -0.05f);
            Vector3 p110 = new Vector3( 0.5f,  0.5f, -0.05f);
            Vector3 p010 = new Vector3(-0.5f,  0.5f, -0.05f);
            Vector3 p001 = new Vector3(-0.5f, -0.5f,  0.05f);
            Vector3 p101 = new Vector3( 0.5f, -0.5f,  0.05f);
            Vector3 p111 = new Vector3( 0.5f,  0.5f,  0.05f);
            Vector3 p011 = new Vector3(-0.5f,  0.5f,  0.05f);

            mb.AddQuad(p000, p010, p110, p100, col, new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0));
            mb.AddQuad(p101, p111, p011, p001, col, new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0));
            return mb.ToMesh("Mesh_Env_HighwayGantrySign");
        }

        public static Mesh BuildSculptedRoadsideTerrainMesh(float lengthMeters)
        {
            var mb = new MeshBuilder();
            Color colGrass = new Color(0.92f, 0.96f, 0.88f, 0f);
            Color colConc = Color.white;

            // Submesh 1: Left Concrete Gutter & Sidewalk Curb (-12.4..-13.2 & -28.6..-31.0)
            mb.AddBox(new Vector3(-12.80f, -0.04f, lengthMeters * 0.5f), new Vector3(0.85f, 0.08f, lengthMeters), colConc, 1);
            mb.AddBox(new Vector3(-29.80f, -0.02f, lengthMeters * 0.5f), new Vector3(2.8f, 0.14f, lengthMeters), colConc, 1);

            // Submesh 1: Right Concrete Gutter & Coastal Seawall Promenade (+12.4..+13.2 & +28.2..+32.2)
            mb.AddBox(new Vector3(12.80f, -0.04f, lengthMeters * 0.5f), new Vector3(0.85f, 0.08f, lengthMeters), colConc, 1);
            mb.AddBox(new Vector3(30.20f, -0.01f, lengthMeters * 0.5f), new Vector3(4.2f, 0.16f, lengthMeters), colConc, 1);
            mb.AddBox(new Vector3(31.85f, -1.40f, lengthMeters * 0.5f), new Vector3(1.3f, 2.85f, lengthMeters), colConc, 1);

            // Submesh 0: Undulating Coastal Grass Berm Strips (8 cross strips x 12 Z steps per side)
            BuildGrassBermSide(mb, xStart: -13.1f, xEnd: -28.6f, lengthMeters, flipOrder: true, colGrass);
            BuildGrassBermSide(mb, xStart: 13.1f, xEnd: 28.4f, lengthMeters, flipOrder: false, colGrass);

            return mb.ToMesh("Mesh_Env_RoadsideTerrain120m");
        }

        private static void BuildGrassBermSide(MeshBuilder mb, float xStart, float xEnd, float lenZ, bool flipOrder, Color col)
        {
            int nx = 8, nz = 12;
            float dz = lenZ / nz;
            for (int iz = 0; iz < nz; iz++)
            {
                float z0 = iz * dz, z1 = z0 + dz;
                for (int ix = 0; ix < nx; ix++)
                {
                    float tx0 = ix / (float)nx, tx1 = (ix + 1) / (float)nx;
                    float x0 = Mathf.Lerp(xStart, xEnd, tx0);
                    float x1 = Mathf.Lerp(xStart, xEnd, tx1);

                    float y00 = SampleUndulatingBerm(x0, z0, lenZ);
                    float y01 = SampleUndulatingBerm(x0, z1, lenZ);
                    float y11 = SampleUndulatingBerm(x1, z1, lenZ);
                    float y10 = SampleUndulatingBerm(x1, z0, lenZ);

                    Vector3 p0 = new Vector3(x0, y00, z0);
                    Vector3 p1 = new Vector3(x0, y01, z1);
                    Vector3 p2 = new Vector3(x1, y11, z1);
                    Vector3 p3 = new Vector3(x1, y10, z0);

                    Vector3 n0 = Vector3.up, n1 = Vector3.up, n2 = Vector3.up, n3 = Vector3.up;
                    if (flipOrder)
                        mb.AddQuadSmooth(p3, p2, p1, p0, n3, n2, n1, n0, col, col, col, col, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, 0);
                    else
                        mb.AddQuadSmooth(p0, p1, p2, p3, n0, n1, n2, n3, col, col, col, col, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, 0);
                }
            }
        }

        private static float SampleUndulatingBerm(float x, float z, float periodZ)
        {
            float baseH = EvalBermHeight(Mathf.Abs(x));
            float phase = (z / periodZ) * Mathf.PI * 2f;
            float roll = Mathf.Sin(phase * 2f + Mathf.Abs(x) * 0.28f) * 0.14f;
            float edgeLock = Mathf.Sin(Mathf.InverseLerp(13.1f, 28.6f, Mathf.Abs(x)) * Mathf.PI);
            return baseH + roll * edgeLock;
        }

        private static Mesh BuildCoastalOceanMesh()
        {
            var mb = new MeshBuilder();
            int nx = 24, nz = 24;
            float w = 4400f, l = 4200f;
            float startX = -w * 0.5f, startZ = -l * 0.5f;
            float dx = w / nx, dz = l / nz;
            for (int z = 0; z < nz; z++)
            {
                for (int x = 0; x < nx; x++)
                {
                    float x0 = startX + x * dx, x1 = x0 + dx;
                    float z0 = startZ + z * dz, z1 = z0 + dz;
                    mb.AddQuad(
                        new Vector3(x0, 0f, z0),
                        new Vector3(x0, 0f, z1),
                        new Vector3(x1, 0f, z1),
                        new Vector3(x1, 0f, z0),
                        Color.white, Vector2.zero, Vector2.up, Vector2.one, Vector2.right);
                }
            }
            return mb.ToMesh("Mesh_Env_CoastalOcean");
        }

        private static Mesh BuildSculptedMountainTerrainMesh()
        {
            var mb = new MeshBuilder();
            // High-resolution 260 x 14 sculpted 3D mountain terrain grid curving around coastal horizon
            int segAng = 260;
            int segDepth = 12;
            float rMin = 880f, rMax = 1520f;
            float startDeg = -142f, endDeg = 136f;

            Vector3[,] grid = new Vector3[segAng + 1, segDepth + 1];
            Color[,] cols = new Color[segAng + 1, segDepth + 1];

            for (int ia = 0; ia <= segAng; ia++)
            {
                float ta = ia / (float)segAng;
                float deg = Mathf.Lerp(startDeg, endDeg, ta);
                float rad = deg * Mathf.Deg2Rad;
                // Keep open ocean bay notch between +16 and +78 deg cleanly submerged
                float seaNotch = 1f - 0.94f * Mathf.Exp(-Mathf.Pow((deg - 44f) / 26f, 2f));

                for (int id = 0; id <= segDepth; id++)
                {
                    float td = id / (float)segDepth;
                    float r = Mathf.Lerp(rMin, rMax, td);
                    // Profile peaks near td = 0.62 and slopes down softly at front/back skirts
                    float depthBell = Mathf.Sin(Mathf.Pow(td, 0.78f) * Mathf.PI);

                    float r1 = 1f - Mathf.Abs(Mathf.Sin(rad * 4.5f + 1.7f));
                    float r2 = 1f - Mathf.Abs(Mathf.Sin(rad * 11.2f - 2.4f));
                    float r3 = 1f - Mathf.Abs(Mathf.Sin(rad * 24.5f + 3.8f));
                    float ridge = (r1 * 0.52f + r2 * 0.30f + r3 * 0.18f);
                    float spur = Mathf.Sin(td * 7.5f + rad * 18.0f) * 28f * depthBell;

                    float y = -16f + (ridge * 320f * depthBell + spur) * seaNotch;
                    grid[ia, id] = new Vector3(Mathf.Sin(rad) * r, y, Mathf.Cos(rad) * r);

                    float elevT = Mathf.Clamp01(y / 240f);
                    Color foothill = new Color(0.24f, 0.34f, 0.24f, 0f);
                    Color rocky = new Color(0.48f, 0.50f, 0.54f, 0f);
                    Color crest = new Color(0.76f, 0.78f, 0.84f, 0f);
                    cols[ia, id] = elevT < 0.55f ? Color.Lerp(foothill, rocky, elevT / 0.55f) : Color.Lerp(rocky, crest, (elevT - 0.55f) / 0.45f);
                }
            }

            for (int ia = 0; ia < segAng; ia++)
            {
                for (int id = 0; id < segDepth; id++)
                {
                    Vector3 p00 = grid[ia, id];
                    Vector3 p10 = grid[ia + 1, id];
                    Vector3 p11 = grid[ia + 1, id + 1];
                    Vector3 p01 = grid[ia, id + 1];
                    // CW from origin looking toward +Z: bottom-left -> top-left -> top-right -> bottom-right
                    mb.AddQuad(p00, p01, p11, p10, cols[ia, id], Vector2.zero, Vector2.up, Vector2.one, Vector2.right);
                }
            }

            Mesh m = mb.ToMesh("Mesh_Env_MountainRidge");
            m.RecalculateNormals();
            m.RecalculateTangents();
            return m;
        }

        private static Mesh BuildTowerMesh(string meshName, TowerStyle style, float seedNorm)
        {
            var mb = new MeshBuilder();
            Color glass = new Color(0.05f, seedNorm, 0f, 1f);
            Color frame = new Color(0.42f, seedNorm, 0f, 1f);
            Color crown = new Color(0.75f, seedNorm, 0f, 1f);
            Color beacon = new Color(0.96f, seedNorm, 0f, 1f);

            if (style == TowerStyle.SetbackGlass)
            {
                mb.AddBox(new Vector3(0f, 5f, 0f), new Vector3(26f, 10f, 20f), frame);
                mb.AddBox(new Vector3(0f, 36f, 0f), new Vector3(22f, 52f, 16f), glass);
                mb.AddBox(new Vector3(0f, 62.6f, 0f), new Vector3(22.6f, 1.2f, 16.6f), crown);
                mb.AddBox(new Vector3(0f, 70f, 0f), new Vector3(14f, 14f, 11f), glass);
                mb.AddBox(new Vector3(0f, 77.6f, 0f), new Vector3(14.5f, 1.1f, 11.5f), crown);
                mb.AddBox(new Vector3(0f, 79.8f, 0f), new Vector3(7f, 3.4f, 6f), frame);
                mb.AddCylinder(new Vector3(5f, 78f, 0f), new Vector3(5f, 84.5f, 0f), 0.25f, 0.08f, 8, frame, frame);
                mb.AddBox(new Vector3(5f, 84.8f, 0f), new Vector3(0.7f, 0.7f, 0.7f), beacon);
            }
            else if (style == TowerStyle.TwinFinCorporate)
            {
                mb.AddBox(new Vector3(0f, 4.5f, 0f), new Vector3(22f, 9f, 22f), frame);
                mb.AddBox(new Vector3(0f, 39f, 0f), new Vector3(19f, 60f, 19f), glass);
                float[] finX = { -9.55f, -3.2f, 3.2f, 9.55f };
                foreach (float fx in finX)
                {
                    mb.AddBox(new Vector3(fx, 39.5f, 9.6f), new Vector3(1.1f, 61f, 0.9f), frame);
                    mb.AddBox(new Vector3(fx, 39.5f, -9.6f), new Vector3(1.1f, 61f, 0.9f), frame);
                    mb.AddBox(new Vector3(9.6f, 39.5f, fx), new Vector3(0.9f, 61f, 1.1f), frame);
                    mb.AddBox(new Vector3(-9.6f, 39.5f, fx), new Vector3(0.9f, 61f, 1.1f), frame);
                }
                mb.AddBox(new Vector3(0f, 70f, 0f), new Vector3(19.8f, 1.8f, 19.8f), crown);
                mb.AddBox(new Vector3(0f, 72.5f, 0f), new Vector3(12f, 3.4f, 12f), frame);
                mb.AddBox(new Vector3(0f, 74.6f, 0f), new Vector3(0.8f, 0.8f, 0.8f), beacon);
            }
            else if (style == TowerStyle.TerracedCondo)
            {
                mb.AddBox(new Vector3(0f, 2.5f, 0f), new Vector3(24f, 5f, 17f), frame);
                mb.AddBox(new Vector3(0f, 21f, 0f), new Vector3(21f, 34f, 14f), glass);
                for (float y = 7.2f; y <= 36f; y += 6.8f)
                    mb.AddBox(new Vector3(0f, y, 0f), new Vector3(23.2f, 0.65f, 16.2f), frame);
                mb.AddBox(new Vector3(0f, 39.2f, 0f), new Vector3(22.4f, 1.2f, 15.4f), crown);
                mb.AddBox(new Vector3(-4f, 41.2f, 0f), new Vector3(8f, 2.8f, 7f), frame);
            }
            else
            {
                mb.AddBox(new Vector3(0f, 6f, 0f), new Vector3(26f, 12f, 24f), frame);
                mb.AddBox(new Vector3(0f, 36f, 0f), new Vector3(22f, 48f, 20f), glass);
                mb.AddBox(new Vector3(0f, 60.5f, 0f), new Vector3(22.8f, 1.1f, 20.8f), crown);
                mb.AddBox(new Vector3(0f, 74f, 0f), new Vector3(16.5f, 26f, 15.5f), glass);
                mb.AddBox(new Vector3(0f, 87.6f, 0f), new Vector3(17.2f, 1.2f, 16.2f), crown);
                mb.AddBox(new Vector3(0f, 94f, 0f), new Vector3(10.5f, 12f, 10.5f), glass);
                mb.AddBox(new Vector3(0f, 100.6f, 0f), new Vector3(11.0f, 1.0f, 11.0f), crown);
                mb.AddCylinder(new Vector3(0f, 101f, 0f), new Vector3(0f, 120f, 0f), 0.75f, 0.14f, 8, crown, crown);
                mb.AddBox(new Vector3(0f, 120.4f, 0f), new Vector3(1.1f, 1.1f, 1.1f), beacon);
            }

            return mb.ToMesh(meshName);
        }

        private static Mesh BuildFarBaySkylineMesh()
        {
            var mb = new MeshBuilder();
            var rng = new System.Random(7731);
            for (int i = 0; i < 42; i++)
            {
                bool rightBaySide = i >= 22;
                float x = rightBaySide
                    ? Mathf.Lerp(280f, 860f, (i - 22) / 20f) + (float)(rng.NextDouble() - 0.5) * 32f
                    : Mathf.Lerp(-760f, -195f, i / 22f) + (float)(rng.NextDouble() - 0.5) * 30f;
                float z = 800f + (float)rng.NextDouble() * 320f;
                float w = 24f + (float)rng.NextDouble() * 26f;
                float d = 22f + (float)rng.NextDouble() * 24f;
                float h = 58f + (float)rng.NextDouble() * 145f;
                float seedNorm = (float)rng.NextDouble();

                Color glass = new Color(0.05f, seedNorm, 0f, 1f);
                Color crown = new Color(0.75f, seedNorm, 0f, 1f);
                mb.AddBox(new Vector3(x, h * 0.5f - 6f, z), new Vector3(w, h, d), glass);
                mb.AddBox(new Vector3(x, h - 4.5f, z), new Vector3(w + 1.4f, 2.4f, d + 1.4f), crown);
            }
            return mb.ToMesh("Mesh_Env_FarBaySkyline");
        }

        // ==================== MATERIAL & ASSET HELPERS ====================

        private static Material CreateSkyboxMaterial()
        {
            Material mat = CreateOrUpdateMat($"{MatDir}/Mat_HorizonSkybox_Dynamic.mat", "EndlessCarDriving/URP_HorizonSkybox");
            mat.SetTexture("_CloudTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_RealClouds_Equirect.png"));
            Texture2D nightTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_NightMilkyWay_Equirect.png");
            if (nightTex != null) mat.SetTexture("_NightSkyTex", nightTex);
            mat.SetFloat("_CloudSpeed", 0.0032f);
            mat.SetFloat("_CloudSoftness", 0.24f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateAsphaltMaterial()
        {
            Material mat = CreateOrUpdateMat($"{MatDir}/Mat_HighwayAsphaltPBR.mat", "EndlessCarDriving/URP_HighwayAsphalt");
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_HighwayAsphalt_Albedo.png"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_HighwayAsphalt_Normal.png"));
            mat.SetTexture("_DetailBumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_AsphaltDetail_Normal.png"));
            mat.SetFloat("_BumpScale", 0.85f);
            mat.SetFloat("_DetailBumpScale", 1.45f);
            mat.SetFloat("_DetailTiling", 0.42f);
            mat.SetFloat("_Smoothness", 0.30f);
            mat.SetFloat("_WetNightSmoothness", 0.24f);
            mat.SetFloat("_CatEyeIntensity", 1.35f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateBarrierMaterial()
        {
            Material mat = CreateOrUpdateMat($"{MatDir}/Mat_HighwayConcreteBarrier.mat", "EndlessCarDriving/URP_HighwayBarrier");
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_ConcreteBarrier_Albedo.png"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_SidewalkConcrete_Normal.png"));
            mat.SetFloat("_BumpScale", 1.25f);
            mat.SetColor("_BaseColor", new Color(0.86f, 0.88f, 0.90f, 1f));
            mat.SetFloat("_TileAlongZ", 0.22f);
            mat.SetFloat("_BarrierHeight", 0.92f);
            mat.SetFloat("_Smoothness", 0.16f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateGrassTerrainMaterial()
        {
            Material mat = CreateOrUpdateMat($"{MatDir}/Mat_Env_RoadsideVerge.mat", "EndlessCarDriving/URP_EnvFoliageMountain");
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_GrassVerge_Albedo.png"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_GrassVerge_Normal.png"));
            mat.SetFloat("_BumpScale", 1.35f);
            mat.SetVector("_UVScale", new Vector4(0.14f, 0.14f, 0f, 0f));
            mat.SetFloat("_UseWorldXZUV", 1f);
            mat.SetColor("_BaseColor", new Color(0.92f, 0.96f, 0.88f, 1f));
            mat.SetFloat("_AlphaClip", 0f);
            mat.SetFloat("_CullMode", 2f);
            mat.SetFloat("_Smoothness", 0.08f);
            mat.SetFloat("_WindStrength", 0f);
            mat.SetFloat("_SubsurfaceStrength", 0f);
            mat.SetFloat("_AtmosphereBlend", 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateSidewalkMaterial()
        {
            Material mat = CreateOrUpdateMat($"{MatDir}/Mat_Env_SidewalkConcrete.mat", "EndlessCarDriving/URP_EnvFoliageMountain");
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_SidewalkConcrete_Albedo.png"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_SidewalkConcrete_Normal.png"));
            mat.SetFloat("_BumpScale", 1.15f);
            mat.SetVector("_UVScale", new Vector4(0.16f, 0.16f, 0f, 0f));
            mat.SetFloat("_UseWorldXZUV", 1f);
            mat.SetColor("_BaseColor", new Color(0.84f, 0.85f, 0.86f, 1f));
            mat.SetFloat("_AlphaClip", 0f);
            mat.SetFloat("_CullMode", 2f);
            mat.SetFloat("_Smoothness", 0.16f);
            mat.SetFloat("_WindStrength", 0f);
            mat.SetFloat("_SubsurfaceStrength", 0f);
            mat.SetFloat("_AtmosphereBlend", 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateBarkMaterial(string path, string albedoName, string normalName)
        {
            Material mat = CreateOrUpdateMat(path, "EndlessCarDriving/URP_EnvFoliageMountain");
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{albedoName}"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{normalName}"));
            mat.SetFloat("_BumpScale", 1.45f);
            mat.SetVector("_UVScale", new Vector4(1f, 1f, 0f, 0f));
            mat.SetFloat("_UseWorldXZUV", 0f);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_AlphaClip", 0f);
            mat.SetFloat("_CullMode", 2f);
            mat.SetFloat("_Smoothness", 0.08f);
            mat.SetFloat("_WindStrength", 0f);
            mat.SetFloat("_SubsurfaceStrength", 0f);
            mat.SetFloat("_AtmosphereBlend", 0f);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateCutoutFoliageMaterial(string path, string albedoName, string normalName, float cutoff, float wind, float sss)
        {
            Shader realisticSh = Shader.Find("EndlessCarDriving/URP_EnvFoliageRealistic");
            Material mat = CreateOrUpdateMat(path, realisticSh != null ? "EndlessCarDriving/URP_EnvFoliageRealistic" : "EndlessCarDriving/URP_EnvFoliageMountain");
            string albedoPath = $"{TexDir}/{albedoName}";
            var imp = AssetImporter.GetAtPath(albedoPath) as TextureImporter;
            if (imp != null && (!imp.mipMapsPreserveCoverage || imp.anisoLevel < 8 || imp.filterMode != FilterMode.Trilinear))
            {
                imp.filterMode = FilterMode.Trilinear;
                imp.anisoLevel = 8;
                imp.mipMapsPreserveCoverage = true;
                imp.alphaTestReferenceValue = cutoff;
                imp.SaveAndReimport();
            }
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(albedoPath));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{normalName}"));
            mat.SetFloat("_BumpScale", 0.45f);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_AlphaClip", 1f);
            mat.SetFloat("_Cutoff", cutoff);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            if (mat.HasProperty("_CullMode")) mat.SetFloat("_CullMode", 0f);
            if (mat.HasProperty("_EdgeSoftness")) mat.SetFloat("_EdgeSoftness", 0.62f);
            if (mat.HasProperty("_CanopySmoothness")) mat.SetFloat("_CanopySmoothness", 0.56f);
            if (mat.HasProperty("_MipBiasClose")) mat.SetFloat("_MipBiasClose", 0.15f);
            if (mat.HasProperty("_MipBiasFar")) mat.SetFloat("_MipBiasFar", 0.85f);
            mat.SetFloat("_Smoothness", 0.10f);
            mat.SetFloat("_WindStrength", Mathf.Min(wind, 0.03f));
            mat.SetFloat("_SubsurfaceStrength", sss);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.EnableKeyword("_NORMALMAP");
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateSolidEnvMaterial(string path, Color tint, float smooth, float wind)
        {
            Material mat = CreateOrUpdateMat(path, "EndlessCarDriving/URP_EnvFoliageMountain");
            mat.SetTexture("_BaseMap", Texture2D.whiteTexture);
            mat.SetTexture("_BumpMap", null);
            mat.SetFloat("_UseWorldXZUV", 0f);
            mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_AlphaClip", 0f);
            mat.SetFloat("_CullMode", 2f);
            mat.SetFloat("_Smoothness", smooth);
            mat.SetFloat("_WindStrength", wind);
            mat.SetFloat("_SubsurfaceStrength", 0f);
            mat.SetFloat("_AtmosphereBlend", 0f);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateMountainMaterial()
        {
            Material mat = CreateOrUpdateMat($"{MatDir}/Mat_Env_Mountains.mat", "EndlessCarDriving/URP_EnvFoliageMountain");
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_MountainCliff_Albedo.png"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_MountainCliff_Normal.png"));
            mat.SetFloat("_BumpScale", 1.35f);
            mat.SetVector("_UVScale", new Vector4(0.012f, 0.012f, 0f, 0f));
            mat.SetFloat("_UseWorldXZUV", 1f);
            mat.SetColor("_BaseColor", new Color(0.92f, 0.94f, 0.98f, 1f));
            mat.SetFloat("_AlphaClip", 0f);
            mat.SetFloat("_CullMode", 2f);
            mat.SetFloat("_Smoothness", 0.10f);
            mat.SetFloat("_WindStrength", 0f);
            mat.SetFloat("_SubsurfaceStrength", 0f);
            mat.SetFloat("_AtmosphereBlend", 0.24f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOceanMaterial()
        {
            Material mat = CreateOrUpdateMat($"{MatDir}/Mat_Env_CoastalOcean.mat", "EndlessCarDriving/URP_CoastalOcean");
            mat.SetTexture("_WaveBumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_OceanWave_Normal.png"));
            mat.SetColor("_ShallowColor", new Color(0.03f, 0.30f, 0.42f, 1f));
            mat.SetColor("_DeepColor", new Color(0.01f, 0.09f, 0.22f, 1f));
            mat.SetColor("_FoamColor", new Color(0.86f, 0.94f, 0.98f, 1f));
            mat.SetFloat("_SeawallEdgeX", 32.0f);
            mat.SetFloat("_WaveScale", 0.024f);
            mat.SetFloat("_WaveSpeed", 0.36f);
            mat.SetFloat("_BumpScale", 0.88f);
            mat.SetFloat("_SpecPower", 120f);
            mat.SetFloat("_SpecIntensity", 1.45f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateLampGlowMaterial(string path, Color glowCol, Color coneCol, bool isCone)
        {
            Material mat = CreateOrUpdateMat(path, "EndlessCarDriving/URP_StreetLampGlow");
            mat.SetColor("_GlowColor", glowCol);
            mat.SetColor("_ConeColor", coneCol);
            mat.SetFloat("_DayDim", 0.08f);
            mat.SetFloat("_IsBeamCone", isCone ? 1f : 0f);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateCityFacadeMaterial(string path, string atlasPrefix, Color frame, Color glass, Color crown, Color warm, float fill, float power)
        {
            Material mat = CreateOrUpdateMat(path, "EndlessCarDriving/URP_CityBuildingLit");
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{atlasPrefix}_Albedo.png"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{atlasPrefix}_Normal.png"));
            mat.SetTexture("_MaskMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{atlasPrefix}_Mask.png"));
            mat.SetFloat("_BumpScale", 1.25f);
            mat.SetColor("_FacadeColor", frame);
            mat.SetColor("_GlassTint", glass);
            mat.SetColor("_CrownAccentColor", crown);
            mat.SetColor("_WarmWindowColor", warm);
            mat.SetColor("_CoolWindowColor", new Color(0.62f, 0.90f, 1.0f, 1f));
            mat.SetFloat("_AtlasWidthMeters", 10.4f);
            mat.SetFloat("_AtlasHeightMeters", 14.4f);
            mat.SetFloat("_WindowFill", fill);
            mat.SetFloat("_GlassReflect", 0.90f);
            mat.SetFloat("_EmissivePower", power);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material[] CreateGantrySignMaterials()
        {
            Texture2D atlas = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_HighwayGantrySigns.png");
            Vector2[] offsets =
            {
                new Vector2(0f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(0f, 0f),
                new Vector2(0.5f, 0f),
            };
            Material[] mats = new Material[4];
            for (int i = 0; i < 4; i++)
            {
                Material m = CreateOrUpdateMat($"{MatDir}/Mat_Env_GantrySign_{i}.mat", "Universal Render Pipeline/Lit");
                m.SetTexture("_BaseMap", atlas);
                m.SetTextureScale("_BaseMap", new Vector2(0.5f, 0.5f));
                m.SetTextureOffset("_BaseMap", offsets[i]);
                m.SetColor("_BaseColor", Color.white);
                m.SetFloat("_Smoothness", 0.35f);
                m.EnableKeyword("_EMISSION");
                m.SetTexture("_EmissionMap", atlas);
                m.SetTextureScale("_EmissionMap", new Vector2(0.5f, 0.5f));
                m.SetTextureOffset("_EmissionMap", offsets[i]);
                m.SetColor("_EmissionColor", new Color(0.28f, 0.34f, 0.32f, 1f));
                mats[i] = m;
                EditorUtility.SetDirty(m);
            }
            return mats;
        }

        private static Material CreateOrUpdateMat(string assetPath, string shaderName)
        {
            Shader s = Shader.Find(shaderName);
            if (s == null) Debug.LogError($"[HorizonEnvironmentBuilder] Missing shader: {shaderName}");
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (existing != null)
            {
                if (s != null && existing.shader != s) existing.shader = s;
                return existing;
            }
            Material m = new Material(s);
            AssetDatabase.CreateAsset(m, assetPath);
            return m;
        }

        private static Mesh SaveMeshAsset(Mesh mesh, string path)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
                AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        private static void ConfigureTextureImport(string assetPath, bool isNormal, bool repeatWrap, bool highAniso, int maxSize = 2048, bool isLinearMask = false)
        {
            TextureImporter imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp == null) return;
            bool changed = false;
            if (isNormal && imp.textureType != TextureImporterType.NormalMap)
            {
                imp.textureType = TextureImporterType.NormalMap;
                changed = true;
            }
            if (isLinearMask && imp.sRGBTexture)
            {
                imp.sRGBTexture = false;
                changed = true;
            }
            TextureWrapMode targetWrap = repeatWrap ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            if (imp.wrapMode != targetWrap)
            {
                imp.wrapMode = targetWrap;
                changed = true;
            }
            if (highAniso && imp.anisoLevel < 8)
            {
                imp.anisoLevel = 8;
                changed = true;
            }
            if (imp.maxTextureSize < maxSize)
            {
                imp.maxTextureSize = maxSize;
                changed = true;
            }
            if (changed) imp.SaveAndReimport();
        }

        private static void EnsureFolders()
        {
            string[] dirs = { MeshDir, MatDir, TexDir };
            foreach (string full in dirs)
            {
                string norm = full.Replace('\\', '/');
                if (AssetDatabase.IsValidFolder(norm)) continue;
                string[] parts = norm.Split('/');
                string cur = parts[0];
                for (int i = 1; i < parts.Length; i++)
                {
                    string next = cur + "/" + parts[i];
                    if (!AssetDatabase.IsValidFolder(next))
                        AssetDatabase.CreateFolder(cur, parts[i]);
                    cur = next;
                }
            }
            AssetDatabase.Refresh();
        }
    }
}
#endif
