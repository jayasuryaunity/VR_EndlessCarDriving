using System.Collections.Generic;
using System.IO;
using System.Linq;
using EndlessCarDriving.Traffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Extracts, normalizes, grounds, equips with wheel pivots and HDR turn/brake/headlight pods,
    /// and generates clean prefabs for ALL vehicles from both Set1 and Set2 FBX packs, then wires the scene.
    /// </summary>
    public static class TrafficPrefabBuilder
    {
        private const string Set1FbxPath = "Assets/EndlessCarDriving/Models/AI_Traffic cars/Set1/TrafficCarSet1.fbx";
        private const string Set2FbxPath = "Assets/EndlessCarDriving/Models/AI_Traffic cars/Set2/TrafficCarSet2.fbx";
        private const string PrefabRootDir = "Assets/EndlessCarDriving/Prefabs/Traffic";
        private const string MatRootDir = "Assets/EndlessCarDriving/Materials/Traffic";
        private const string MeshOutDir = "Assets/EndlessCarDriving/Meshes/Traffic";

        private const float MaxVehicleWidthM = 3.72f;
        private const float MaxVehicleLengthM = 18.0f;

        private struct WheelCandidate
        {
            public GameObject go;
            public Bounds bounds;
            public float minY;
            public bool isAxle;
        }

        private struct ExtractedPart
        {
            public Transform tr;
            public MeshFilter mf;
            public MeshRenderer mr;
            public Bounds bounds;
            public bool isWheel;
            public bool isAxle;
            public bool isFlat;
            public bool isBody;
        }

        [MenuItem("EndlessCarDriving/Traffic/Build All Set1 & Set2 Traffic Prefabs + Wire Scene")]
        public static string BuildAllTrafficPrefabsAndWireScene()
        {
            MakeSourceTrafficMaterialsDoubleSided();
            string r1 = BuildSet("S1");
            string r2 = BuildSet("S2");
            string r3 = FinalizeAndWireScene();
            return $"{r1} | {r2} | {r3}";
        }

        private static void MakeSourceTrafficMaterialsDoubleSided()
        {
            foreach (string matFolder in new[]
            {
                "Assets/EndlessCarDriving/Models/AI_Traffic cars/Set1/Mat",
                "Assets/EndlessCarDriving/Models/AI_Traffic cars/Set2/Mat"
            })
            {
                if (!AssetDatabase.IsValidFolder(matFolder)) continue;
                var guids = AssetDatabase.FindAssets("t:Material", new[] { matFolder });
                foreach (var g in guids)
                {
                    var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g));
                    if (mat == null) continue;
                    // URP Lit double-sided (_Cull = 0) prevents inward-facing Auto canopies, Hatchback taillights/interiors, and rims from vanishing
                    if (mat.HasProperty("_Cull"))
                        mat.SetFloat("_Cull", 0f);
                    EditorUtility.SetDirty(mat);
                }
            }
        }

        public static string BuildSet(string tag)
        {
            EnsureFolders();
            CreateSharedSignalMaterials(out var matAmber, out var matBrake, out var matHead, out var matBeam, out _);

            var list = new List<GameObject>();
            int count = 0;
            if (tag == "S1")
                count = ExtractAndSaveSet("S1", Set1FbxPath, 1.0f, 1.42f, Path.Combine(PrefabRootDir, "Set1"), matAmber, matBrake, matHead, matBeam, list);
            else if (tag == "S2")
                count = ExtractAndSaveSet("S2", Set2FbxPath, 10.0f, 1.68f, Path.Combine(PrefabRootDir, "Set2"), matAmber, matBrake, matHead, matBeam, list);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // Guarantee PrefabImporter resolves all split Mesh asset references immediately on disk
            string setDir = (tag == "S1" ? PrefabRootDir + "/Set1" : PrefabRootDir + "/Set2");
            foreach (var g in AssetDatabase.FindAssets("t:Prefab", new[] { setDir }))
                AssetDatabase.ImportAsset(AssetDatabase.GUIDToAssetPath(g), ImportAssetOptions.ForceUpdate);

            return $"Built {count} prefabs for {tag}";
        }

        public static string FinalizeAndWireScene()
        {
            AssetDatabase.Refresh();
            // The Set2 FBX is missing rims, lamp lenses and glass on several vehicles; put them back after every rebuild
            TrafficVehicleRepair.RepairAll();
            TrafficPerformanceOptimizer.OptimizeAll();
            var allPrefabs = new List<GameObject>();
            foreach (string folder in new[] { PrefabRootDir + "/Set1", PrefabRootDir + "/Set2" })
            {
                var guids = AssetDatabase.FindAssets("t:Prefab", new[] { folder });
                var paths = guids.Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToArray();
                foreach (string p in paths)
                {
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                    if (go != null && !TrafficVehicleRepair.IsRetired(go.name)) allPrefabs.Add(go);
                }
            }
            WireScene(allPrefabs);
            AssetDatabase.SaveAssets();
            return $"Wired {allPrefabs.Count} total traffic prefabs into HighwayTrafficDirector & saved scene.";
        }

        private static void EnsureFolders()
        {
            string[] dirs =
            {
                "Assets/EndlessCarDriving/Prefabs",
                PrefabRootDir,
                PrefabRootDir + "/Set1",
                PrefabRootDir + "/Set2",
                "Assets/EndlessCarDriving/Meshes",
                MeshOutDir,
                "Assets/EndlessCarDriving/Materials",
                MatRootDir
            };
            foreach (string d in dirs)
            {
                string norm = d.Replace('\\', '/');
                if (!AssetDatabase.IsValidFolder(norm))
                {
                    string parent = Path.GetDirectoryName(norm).Replace('\\', '/');
                    string child = Path.GetFileName(norm);
                    AssetDatabase.CreateFolder(parent, child);
                }
            }
        }

        private static void CreateSharedSignalMaterials(
            out Material matAmber,
            out Material matBrake,
            out Material matHead,
            out Material matBeam,
            out Texture2D beamTex)
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Shader urpUnlit = Shader.Find("Universal Render Pipeline/Unlit") ?? urpLit;

            matAmber = SaveOrUpdateLitMat(MatRootDir + "/Mat_TrafficSignal_Amber.mat", urpLit, new Color(0.24f, 0.11f, 0.01f, 1f), Color.black, 0.88f);
            matBrake = SaveOrUpdateLitMat(MatRootDir + "/Mat_TrafficSignal_Brake.mat", urpLit, new Color(0.32f, 0.025f, 0.025f, 1f), Color.black, 0.88f);
            matHead = SaveOrUpdateLitMat(MatRootDir + "/Mat_TrafficSignal_Head.mat", urpLit, new Color(0.82f, 0.86f, 0.92f, 1f), new Color(0.16f, 0.18f, 0.22f, 1f), 0.92f);

            // Create clean soft additive ground beam projection texture
            string texPath = MatRootDir + "/Tex_TrafficHeadBeam.png";
            beamTex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (beamTex == null)
            {
                var tex = new Texture2D(128, 128, TextureFormat.RGBA32, false);
                for (int y = 0; y < 128; y++)
                {
                    float v = y / 127f; // 0 = near car, 1 = far ahead
                    float lenFade = Mathf.Clamp01(v * 5f) * Mathf.Pow(1f - v, 1.6f);
                    for (int x = 0; x < 128; x++)
                    {
                        float u = (x / 127f) * 2f - 1f;
                        float halfW = Mathf.Lerp(0.24f, 0.95f, v);
                        float latFade = Mathf.Clamp01(1f - Mathf.Pow(Mathf.Abs(u) / halfW, 2.1f));
                        float a = lenFade * latFade * 0.42f;
                        tex.SetPixel(x, y, new Color(0.95f, 0.97f, 1.0f, a));
                    }
                }
                tex.Apply();
                File.WriteAllBytes(texPath, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(texPath);
                var ti = AssetImporter.GetAtPath(texPath) as TextureImporter;
                if (ti != null)
                {
                    ti.wrapMode = TextureWrapMode.Clamp;
                    ti.sRGBTexture = true;
                    ti.SaveAndReimport();
                }
                beamTex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            }

            string beamMatPath = MatRootDir + "/Mat_TrafficHeadBeam.mat";
            matBeam = AssetDatabase.LoadAssetAtPath<Material>(beamMatPath);
            if (matBeam == null)
            {
                matBeam = new Material(urpUnlit);
                AssetDatabase.CreateAsset(matBeam, beamMatPath);
            }
            matBeam.shader = urpUnlit;
            matBeam.SetColor("_BaseColor", new Color(0.95f, 0.98f, 1f, 0.40f));
            matBeam.SetTexture("_BaseMap", beamTex);
            matBeam.SetFloat("_Surface", 1f); // Transparent
            matBeam.SetFloat("_Blend", 2f);   // Additive
            matBeam.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            matBeam.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            matBeam.SetInt("_ZWrite", 0);
            matBeam.renderQueue = 3000;
            matBeam.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            EditorUtility.SetDirty(matBeam);
        }

        private static Material SaveOrUpdateLitMat(string path, Shader urpLit, Color baseCol, Color emissCol, float smooth)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(urpLit);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = urpLit;
            mat.SetColor("_BaseColor", baseCol);
            mat.SetColor("_EmissionColor", emissCol);
            mat.SetFloat("_Smoothness", smooth);
            mat.SetFloat("_Metallic", 0.08f);
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static int ExtractAndSaveSet(
            string tag,
            string fbxPath,
            float baseUnitToMetric,
            float heroRoadScaleMult,
            string outputFolder,
            Material matAmber,
            Material matBrake,
            Material matHead,
            Material matBeam,
            List<GameObject> outPrefabs)
        {
            var fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbxPrefab == null)
            {
                Debug.LogError($"[TrafficPrefabBuilder] Missing FBX at {fbxPath}");
                return 0;
            }

            var inst = Object.Instantiate(fbxPrefab);
            var clusters = ClusterFbxVehicles(inst, baseUnitToMetric);

            int created = 0;
            for (int i = 0; i < clusters.Count; i++)
            {
                var parts = clusters[i];
                Bounds metricBounds = parts[0].bounds;
                for (int p = 1; p < parts.Count; p++) metricBounds.Encapsulate(parts[p].bounds);

                // Compute clamped match-to-PlayerLexusCar multiplier
                float finalMult = heroRoadScaleMult;
                if (metricBounds.size.x * finalMult > MaxVehicleWidthM)
                    finalMult = Mathf.Min(finalMult, MaxVehicleWidthM / Mathf.Max(0.1f, metricBounds.size.x));
                if (metricBounds.size.z * finalMult > MaxVehicleLengthM)
                    finalMult = Mathf.Min(finalMult, MaxVehicleLengthM / Mathf.Max(0.1f, metricBounds.size.z));

                float worldScale = baseUnitToMetric * finalMult;
                float finW = metricBounds.size.x * finalMult;
                float finH = metricBounds.size.y * finalMult;
                float finL = metricBounds.size.z * finalMult;
                VehicleClass vClass = ClassifyVehicle(tag, i, finW, finH, finL);

                string safeName = $"Traffic_{tag}_{i:00}_{vClass}";
                var rootGo = BuildSingleVehicleHierarchy(safeName, tag, vClass, parts, worldScale, matAmber, matBrake, matHead, matBeam);

                string prefabPath = $"{outputFolder}/{safeName}.prefab".Replace('\\', '/');
                var savedPrefab = PrefabUtility.SaveAsPrefabAsset(rootGo, prefabPath);
                Object.DestroyImmediate(rootGo);
                if (savedPrefab != null)
                {
                    outPrefabs.Add(savedPrefab);
                    created++;
                }
            }

            Object.DestroyImmediate(inst);
            return created;
        }

        private static GameObject BuildSingleVehicleHierarchy(
            string rootName,
            string setTag,
            VehicleClass vClass,
            List<ExtractedPart> parts,
            float worldScale,
            Material matAmber,
            Material matBrake,
            Material matHead,
            Material matBeam)
        {
            var root = new GameObject(rootName);
            var visualBody = new GameObject("VisualBody");
            visualBody.transform.SetParent(root.transform, false);
            var bodyHolder = new GameObject("BodyMeshes");
            bodyHolder.transform.SetParent(visualBody.transform, false);
            var wheelHolder = new GameObject("Wheels");
            wheelHolder.transform.SetParent(visualBody.transform, false);

            var allRenderers = new List<Renderer>();
            var tempEntries = new List<(GameObject go, MeshFilter mf, MeshRenderer mr)>();

            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                var go = new GameObject(p.mf.name);
                go.transform.position = p.tr.position * worldScale;
                go.transform.rotation = p.tr.rotation;
                go.transform.localScale = p.tr.lossyScale * worldScale;
                go.transform.SetParent(bodyHolder.transform, true);
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = p.mf.sharedMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = p.mr.sharedMaterials;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                mr.receiveShadows = true;
                allRenderers.Add(mr);
                tempEntries.Add((go, mf, mr));
            }

            // Compute exact centered XZ and grounded minY = 0 BEFORE splitting/classifying wheels
            Bounds rawTotal = allRenderers[0].bounds;
            for (int i = 1; i < allRenderers.Count; i++) rawTotal.Encapsulate(allRenderers[i].bounds);
            Vector3 shift = new Vector3(rawTotal.center.x, rawTotal.min.y, rawTotal.center.z);
            foreach (Transform ch in bodyHolder.transform) ch.position -= shift;

            // Recalculate normalized dimensions around (0, 0, 0)
            Bounds normBounds = allRenderers[0].bounds;
            for (int i = 1; i < allRenderers.Count; i++) normBounds.Encapsulate(allRenderers[i].bounds);
            float vW = normBounds.size.x;
            float vH = normBounds.size.y;
            float vL = normBounds.size.z;

            // Pass 1: Split merged multi-island wheel meshes (e.g. Autos, Hatchbacks, Semis) into separate wheel & body assets
            var splitEntries = new List<(GameObject go, MeshFilter mf, MeshRenderer mr)>();
            int splitCounter = 0;
            foreach (var entry in tempEntries)
            {
                if (TrySplitMergedWheelsFromMesh(rootName, entry.go, entry.mf, entry.mr, bodyHolder.transform, vW, vH, ref splitCounter, out var generated))
                {
                    splitEntries.AddRange(generated);
                    allRenderers.Remove(entry.mr);
                    Object.DestroyImmediate(entry.go);
                    foreach (var g in generated) allRenderers.Add(g.mr);
                }
                else
                {
                    splitEntries.Add(entry);
                }
            }

            // Pass 2: Strict physical wheel & axle classification (rejects mirrors, cabins, roof frames, center differentials!)
            var wheelCandidates = new List<WheelCandidate>();
            var bodyRenderers = new List<Renderer>();
            foreach (var entry in splitEntries)
            {
                Bounds wb = entry.mr.bounds;
                if (IsPhysicalWheelOrAxle(wb, vW, vH, out bool isAxle))
                {
                    wheelCandidates.Add(new WheelCandidate
                    {
                        go = entry.go,
                        bounds = wb,
                        minY = wb.min.y,
                        isAxle = isAxle
                    });
                }
                else
                {
                    bodyRenderers.Add(entry.mr);
                }
            }

            // Pass 3: Group concentric Tire + Rim + Hubcap pieces into ONE aligned WheelPivot per physical wheel
            var wheelPivots = new List<Transform>();
            var wheelRadii = new List<float>();
            BuildGroupedWheelPivots(wheelCandidates, wheelHolder.transform, wheelPivots, wheelRadii);

            // Disable shadow casting on wheels and tiny accessories (only main body shells cast shadows for 70+ VR FPS)
            foreach (var wc in wheelCandidates)
            {
                foreach (var wr in wc.go.GetComponentsInChildren<MeshRenderer>(true))
                {
                    wr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    wr.receiveShadows = false;
                }
            }
            if (bodyRenderers.Count > 1)
            {
                foreach (var br in bodyRenderers)
                {
                    if (br != null && br.bounds.size.magnitude < 1.65f)
                    {
                        br.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        br.receiveShadows = false;
                    }
                }
            }

            // Pass 4: Synthesize spinning 3D wheel drums for low-poly textured buses whose wheels are fused into the hull
            if (wheelPivots.Count == 0)
            {
                AddFallbackRotatingWheels(rootName, bodyRenderers, wheelHolder.transform, vW, vH, vL, wheelPivots, wheelRadii);
            }

            normBounds = allRenderers[0].bounds;
            for (int i = 1; i < allRenderers.Count; i++)
                if (allRenderers[i] != null) normBounds.Encapsulate(allRenderers[i].bounds);

            vW = normBounds.size.x;
            vH = normBounds.size.y;
            vL = normBounds.size.z;
            float avgWheelR = wheelRadii.Count > 0 ? wheelRadii.Average() : Mathf.Clamp(vH * 0.20f, 0.30f, 0.62f);

            // Pass 5: Clamp signal pods tightly onto real surface geometry so lights NEVER float ahead of tapered noses/bumpers
            Vector3[] bodyVerts = CollectBodyVerticesLocal(bodyRenderers, normBounds);
            float frontY = Mathf.Clamp(vH * 0.34f, 0.48f, 0.96f);
            float rearY  = Mathf.Clamp(vH * 0.33f, 0.48f, 0.92f);
            float frontOuterX = FindOuterWidthNear(bodyVerts, isFront: true, frontY, vW, vL);
            float rearOuterX  = FindOuterWidthNear(bodyVerts, isFront: false, rearY, vW, vL);

            bool isNarrowNose = frontOuterX < vW * 0.34f; // e.g. 3-wheel Auto-Rickshaws
            float fIndX  = isNarrowNose ? frontOuterX * 0.85f : frontOuterX * 0.76f;
            float fHeadX = isNarrowNose ? frontOuterX * 0.38f : frontOuterX * 0.54f;
            float rIndX  = rearOuterX  * 0.78f;
            float rBrkX  = rearOuterX  * 0.54f;

            var signalsRoot = new GameObject("SignalLights");
            signalsRoot.transform.SetParent(visualBody.transform, false);

            Vector3 indSize = new Vector3(Mathf.Clamp(vW * 0.055f, 0.08f, 0.19f), Mathf.Clamp(vH * 0.036f, 0.055f, 0.105f), 0.024f);
            Vector3 brkSize = new Vector3(Mathf.Clamp(vW * 0.090f, 0.13f, 0.30f), Mathf.Clamp(vH * 0.038f, 0.060f, 0.115f), 0.024f);
            Vector3 hedSize = new Vector3(Mathf.Clamp(vW * 0.085f, 0.12f, 0.26f), Mathf.Clamp(vH * 0.040f, 0.060f, 0.115f), 0.024f);

            ProjectSignalToSurface(bodyVerts, true,  fIndX,  frontY, vL, -0.008f, out float pFIx, out float pFIz);
            ProjectSignalToSurface(bodyVerts, true,  fHeadX, frontY, vL, -0.008f, out float pFHx, out float pFHz);
            ProjectSignalToSurface(bodyVerts, false, rIndX,  rearY,  vL,  0.008f, out float pRIx, out float pRIz);
            ProjectSignalToSurface(bodyVerts, false, rBrkX,  rearY,  vL,  0.008f, out float pRBx, out float pRBz);
            float frontTurnY = frontY;
            if (Mathf.Abs(pFIx - pFHx) < (hedSize.x + indSize.x) * 0.55f && Mathf.Abs(pFIz - pFHz) < 0.08f)
            {
                // Tapered front nose (e.g. Auto-Rickshaw): mount turn signal neatly above headlight instead of z-fighting
                frontTurnY = frontY + hedSize.y * 1.18f;
                ProjectSignalToSurface(bodyVerts, true, fHeadX, frontTurnY, vL, -0.008f, out pFIx, out pFIz);
            }

            Renderer rTurnLF = CreatePod(signalsRoot.transform, "Signal_TurnL_Front", new Vector3(-pFIx, frontTurnY, pFIz), indSize, -10f, matAmber);
            Renderer rTurnLR = CreatePod(signalsRoot.transform, "Signal_TurnL_Rear",  new Vector3(-pRIx, rearY,      pRIz), indSize, +10f, matAmber);
            Renderer rTurnRF = CreatePod(signalsRoot.transform, "Signal_TurnR_Front", new Vector3(+pFIx, frontTurnY, pFIz), indSize, +10f, matAmber);
            Renderer rTurnRR = CreatePod(signalsRoot.transform, "Signal_TurnR_Rear",  new Vector3(+pRIx, rearY,  pRIz), indSize, -10f, matAmber);
            Renderer rBrakeL = CreatePod(signalsRoot.transform, "Signal_Brake_L",     new Vector3(-pRBx, rearY,  pRBz), brkSize,   0f, matBrake);
            Renderer rBrakeR = CreatePod(signalsRoot.transform, "Signal_Brake_R",     new Vector3(+pRBx, rearY,  pRBz), brkSize,   0f, matBrake);
            Renderer rHeadL  = CreatePod(signalsRoot.transform, "Signal_Head_L",      new Vector3(-pFHx, frontY, pFHz), hedSize,   0f, matHead);
            Renderer rHeadR  = CreatePod(signalsRoot.transform, "Signal_Head_R",      new Vector3(+pFHx, frontY, pFHz), hedSize,   0f, matHead);

            // Subtle Night Headlight Road Beams
            GameObject beamObj = CreateHeadlightBeam(signalsRoot.transform, vW, vL, matBeam);

            // Populate TrafficSignalRig
            var signalRig = root.AddComponent<TrafficSignalRig>();
            var so = new SerializedObject(signalRig);
            SetObjArray(so, "leftTurnRenderers", new Object[] { rTurnLF, rTurnLR });
            SetObjArray(so, "rightTurnRenderers", new Object[] { rTurnRF, rTurnRR });
            SetObjArray(so, "brakeRenderers", new Object[] { rBrakeL, rBrakeR });
            SetObjArray(so, "headlightRenderers", new Object[] { rHeadL, rHeadR });
            SetObjArray(so, "headlightBeamObjects", new Object[] { beamObj });
            so.ApplyModifiedPropertiesWithoutUndo();

            // Tight non-scraping BoxCollider + Kinematic Rigidbody
            var col = root.AddComponent<BoxCollider>();
            float colBottomLift = Mathf.Min(0.22f, vH * 0.14f);
            float colH = Mathf.Max(0.45f, vH - colBottomLift - 0.04f);
            col.center = new Vector3(0f, colBottomLift + colH * 0.5f, 0f);
            col.size = new Vector3(vW * 0.90f, colH, vL * 0.94f);

            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            var agent = root.AddComponent<TrafficVehicleAgent>();
            agent.ConfigureMetadata(rootName, vClass, vW, vH, vL, avgWheelR, visualBody.transform, wheelPivots.ToArray(), signalRig, col, rb);

            return root;
        }

        private static bool IsPhysicalWheelOrAxle(Bounds wb, float vW, float vH, out bool isAxle)
        {
            isAxle = false;
            Vector3 wsz = wb.size;
            if (wsz.x < 1e-4f || wsz.y < 1e-4f || wsz.z < 1e-4f) return false;

            // Reject anything floating off the ground (mirrors at 2.67m, Auto cabins at 0.66m, roof bars at 0.44m, differentials at 0.35m)
            float maxWheelMinY = Mathf.Max(0.20f, vH * 0.13f);
            if (wb.min.y > maxWheelMinY) return false;

            // Circular side profile Y vs Z
            float maxYZ = Mathf.Max(wsz.y, wsz.z);
            if (Mathf.Abs(wsz.y - wsz.z) / maxYZ > 0.22f) return false;
            if (wsz.y < 0.38f || wsz.y > Mathf.Min(1.55f, vH * 0.62f)) return false;

            // Rigid full-width truck axle
            if (wsz.x >= vW * 0.55f && Mathf.Abs(wb.center.x) < 0.25f && wb.min.y <= 0.14f)
            {
                isAxle = true;
                return true;
            }

            // Individual wheel / rim / hubcap (down to 12mm thin rim discs like Object_674)
            if (wsz.x >= 0.012f && wsz.x <= wsz.y * 0.88f)
            {
                bool isSideWheel = Mathf.Abs(wb.center.x) >= vW * 0.18f;
                bool isFrontTrikeWheel = wb.center.z > 0.15f && Mathf.Abs(wb.center.x) < 0.22f && wsz.x <= 0.38f && vW <= 2.38f;
                return isSideWheel || isFrontTrikeWheel;
            }

            return false;
        }

        private static bool TrySplitMergedWheelsFromMesh(
            string rootName,
            GameObject srcGo,
            MeshFilter srcMf,
            MeshRenderer srcMr,
            Transform bodyParent,
            float vW,
            float vH,
            ref int splitCounter,
            out List<(GameObject go, MeshFilter mf, MeshRenderer mr)> outEntries)
        {
            outEntries = null;
            Mesh m = srcMf.sharedMesh;
            if (m == null || m.vertexCount < 12) return false;

            Vector3[] verts = m.vertices;
            int n = verts.Length;
            Transform tr = srcGo.transform;

            // Find connected triangle islands using quantized world-space positions (bridges UV/normal splits)
            int[] parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Union(int a, int b) { int ra = Find(a), rb = Find(b); if (ra != rb) parent[rb] = ra; }

            var posMap = new Dictionary<Vector3Int, int>(n);
            Vector3[] worldVerts = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 wp = tr.TransformPoint(verts[i]);
                worldVerts[i] = wp;
                var key = new Vector3Int(Mathf.RoundToInt(wp.x * 200f), Mathf.RoundToInt(wp.y * 200f), Mathf.RoundToInt(wp.z * 200f));
                if (posMap.TryGetValue(key, out int first)) Union(first, i);
                else posMap[key] = i;
            }

            for (int s = 0; s < m.subMeshCount; s++)
            {
                int[] tris = m.GetTriangles(s);
                for (int t = 0; t < tris.Length; t += 3)
                {
                    Union(tris[t], tris[t + 1]);
                    Union(tris[t], tris[t + 2]);
                }
            }

            var islBounds = new Dictionary<int, Bounds>();
            for (int s = 0; s < m.subMeshCount; s++)
            {
                int[] tris = m.GetTriangles(s);
                for (int t = 0; t < tris.Length; t += 3)
                {
                    int r = Find(tris[t]);
                    for (int k = 0; k < 3; k++)
                    {
                        Vector3 wp = worldVerts[tris[t + k]];
                        if (!islBounds.TryGetValue(r, out Bounds b)) islBounds[r] = new Bounds(wp, Vector3.zero);
                        else { b.Encapsulate(wp); islBounds[r] = b; }
                    }
                }
            }

            if (islBounds.Count <= 1) return false;

            var wheelRoots = new HashSet<int>();
            foreach (var kv in islBounds)
            {
                if (IsPhysicalWheelOrAxle(kv.Value, vW, vH, out _))
                    wheelRoots.Add(kv.Key);
            }
            if (wheelRoots.Count == 0) return false;

            // Only split if there is non-wheel geometry mixed in OR >= 2 wheel islands inside one mesh
            bool hasBody = islBounds.Keys.Any(k => !wheelRoots.Contains(k));
            if (!hasBody && wheelRoots.Count == 1) return false;

            outEntries = new List<(GameObject, MeshFilter, MeshRenderer)>();
            var sharedMats = srcMr.sharedMaterials;

            // Extract each wheel island into its own crisp Mesh asset
            foreach (int wr in wheelRoots)
            {
                string mName = $"{rootName}_WheelIsl_{splitCounter++}";
                Mesh wm = ExtractIslandMesh(m, Find, v => wr == v, mName, out Material[] subMats, sharedMats);
                if (wm == null) continue;
                string assetPath = $"{MeshOutDir}/{mName}.asset";
                wm = SaveOrUpdateSplitMesh(wm, assetPath);
                var go = CreateSubEntryGo(mName, tr, bodyParent, wm, subMats, out var mf, out var mr);
                outEntries.Add((go, mf, mr));
            }

            // Combine all remaining non-wheel islands into one body Mesh asset
            if (hasBody)
            {
                string mName = $"{rootName}_BodyRest_{splitCounter++}";
                Mesh bm = ExtractIslandMesh(m, Find, r => !wheelRoots.Contains(r), mName, out Material[] subMats, sharedMats);
                if (bm != null)
                {
                    string assetPath = $"{MeshOutDir}/{mName}.asset";
                    bm = SaveOrUpdateSplitMesh(bm, assetPath);
                    var go = CreateSubEntryGo(mName, tr, bodyParent, bm, subMats, out var mf, out var mr);
                    outEntries.Add((go, mf, mr));
                }
            }

            return outEntries.Count > 0;
        }

        private static Mesh SaveOrUpdateSplitMesh(Mesh newMesh, string assetPath)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(newMesh, existing);
                existing.name = newMesh.name;
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(newMesh);
                return existing;
            }
            AssetDatabase.CreateAsset(newMesh, assetPath);
            return newMesh;
        }

        private static GameObject CreateSubEntryGo(string name, Transform srcTr, Transform parent, Mesh mesh, Material[] mats, out MeshFilter mf, out MeshRenderer mr)
        {
            var go = new GameObject(name);
            go.transform.position = srcTr.position;
            go.transform.rotation = srcTr.rotation;
            go.transform.localScale = srcTr.localScale;
            go.transform.SetParent(parent, true);
            mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;
            return go;
        }

        private static Mesh ExtractIslandMesh(
            Mesh src,
            System.Func<int, int> findRoot,
            System.Func<int, bool> includeRoot,
            string meshName,
            out Material[] outMats,
            Material[] sharedMats)
        {
            var sVerts = src.vertices;
            var sNorms = src.normals;
            var sUvs = src.uv;
            var sCols = src.colors;

            var newVerts = new List<Vector3>();
            var newNorms = new List<Vector3>();
            var newUvs = new List<Vector2>();
            var newCols = new List<Color>();
            var remap = new Dictionary<int, int>();

            var subTris = new List<int[]>();
            var usedMats = new List<Material>();

            bool hasNorms = sNorms != null && sNorms.Length == sVerts.Length;
            bool hasUvs = sUvs != null && sUvs.Length == sVerts.Length;
            bool hasCols = sCols != null && sCols.Length == sVerts.Length;

            int RemapVert(int oldIdx)
            {
                if (remap.TryGetValue(oldIdx, out int ni)) return ni;
                ni = newVerts.Count;
                remap[oldIdx] = ni;
                newVerts.Add(sVerts[oldIdx]);
                if (hasNorms) newNorms.Add(sNorms[oldIdx]);
                if (hasUvs) newUvs.Add(sUvs[oldIdx]);
                if (hasCols) newCols.Add(sCols[oldIdx]);
                return ni;
            }

            for (int s = 0; s < src.subMeshCount; s++)
            {
                int[] tris = src.GetTriangles(s);
                var kept = new List<int>();
                for (int t = 0; t < tris.Length; t += 3)
                {
                    if (!includeRoot(findRoot(tris[t]))) continue;
                    kept.Add(RemapVert(tris[t]));
                    kept.Add(RemapVert(tris[t + 1]));
                    kept.Add(RemapVert(tris[t + 2]));
                }
                if (kept.Count > 0)
                {
                    subTris.Add(kept.ToArray());
                    usedMats.Add(sharedMats != null && s < sharedMats.Length ? sharedMats[s] : null);
                }
            }

            if (newVerts.Count == 0 || subTris.Count == 0)
            {
                outMats = new Material[0];
                return null;
            }

            var nm = new Mesh { name = meshName };
            if (newVerts.Count > 65000) nm.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            nm.SetVertices(newVerts);
            if (hasNorms) nm.SetNormals(newNorms); else nm.RecalculateNormals();
            if (hasUvs) nm.SetUVs(0, newUvs);
            if (hasCols) nm.SetColors(newCols);
            nm.subMeshCount = subTris.Count;
            for (int s = 0; s < subTris.Count; s++)
                nm.SetTriangles(subTris[s], s);
            nm.RecalculateBounds();
            outMats = usedMats.ToArray();
            return nm;
        }

        private static void BuildGroupedWheelPivots(
            List<WheelCandidate> candidates,
            Transform wheelHolder,
            List<Transform> wheelPivots,
            List<float> wheelRadii)
        {
            if (candidates.Count == 0) return;

            // Largest outer tire first so every concentric inner rim/hubcap snaps to the outer tire's exact center
            var ordered = candidates.OrderByDescending(c => c.bounds.size.y + c.bounds.size.z).ToList();
            var used = new bool[ordered.Count];

            for (int i = 0; i < ordered.Count; i++)
            {
                if (used[i]) continue;
                used[i] = true;
                var lead = ordered[i];

                var pivot = new GameObject($"WheelPivot_{wheelPivots.Count}");
                pivot.transform.SetParent(wheelHolder, false);
                pivot.transform.position = lead.bounds.center;
                lead.go.transform.SetParent(pivot.transform, true);

                // Merge any smaller concentric rim/hubcap at the same (Z, Y) and side X into this single pivot
                for (int j = i + 1; j < ordered.Count; j++)
                {
                    if (used[j]) continue;
                    var other = ordered[j];
                    if (lead.isAxle != other.isAxle) continue;
                    float dz = Mathf.Abs(other.bounds.center.z - lead.bounds.center.z);
                    float dy = Mathf.Abs(other.bounds.center.y - lead.bounds.center.y);
                    float dx = Mathf.Abs(other.bounds.center.x - lead.bounds.center.x);
                    if (dz <= 0.18f && dy <= 0.18f && dx <= 0.34f)
                    {
                        used[j] = true;
                        other.go.transform.SetParent(pivot.transform, true);
                    }
                }

                wheelPivots.Add(pivot.transform);
                wheelRadii.Add((lead.bounds.size.y + lead.bounds.size.z) * 0.25f);
            }
        }

        private static void AddFallbackRotatingWheels(
            string rootName,
            List<Renderer> bodyRenderers,
            Transform wheelHolder,
            float vW,
            float vH,
            float vL,
            List<Transform> wheelPivots,
            List<float> wheelRadii)
        {
            // Detect wheel arch Z centers from lowest bottom-arch vertices (<0.25m) of welded single-mesh coach buses
            var lowPts = new List<Vector3>();
            foreach (var r in bodyRenderers)
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var tr = mf.transform;
                foreach (var v in mf.sharedMesh.vertices)
                {
                    Vector3 wp = tr.TransformPoint(v);
                    if (wp.y < 0.28f) lowPts.Add(wp);
                }
            }

            float rearZ = -vL * 0.25f;
            float frontZ = vL * 0.27f;
            float wheelR = Mathf.Clamp(vH * 0.135f, 0.38f, 0.56f);

            var rearPts = lowPts.Where(p => p.z < 0f && p.y < 0.18f).ToList();
            var frontPts = lowPts.Where(p => p.z > 0f && p.y < 0.18f).ToList();
            if (rearPts.Count >= 4)
            {
                float rMin = rearPts.Min(p => p.z), rMax = rearPts.Max(p => p.z);
                if (rMax - rMin >= 0.55f && rMax - rMin <= 1.6f)
                {
                    rearZ = (rMin + rMax) * 0.5f;
                    wheelR = Mathf.Clamp((rMax - rMin) * 0.50f, 0.38f, 0.56f);
                }
            }
            if (frontPts.Count >= 4)
            {
                float fMin = frontPts.Min(p => p.z), fMax = frontPts.Max(p => p.z);
                if (fMax - fMin >= 0.55f && fMax - fMin <= 1.6f)
                    frontZ = (fMin + fMax) * 0.5f;
            }

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material matTire = SaveOrUpdateLitMat(MatRootDir + "/Mat_TrafficWheel_Rubber.mat", urpLit, new Color(0.11f, 0.12f, 0.13f, 1f), Color.black, 0.22f);
            Material matRim  = SaveOrUpdateLitMat(MatRootDir + "/Mat_TrafficWheel_Alloy.mat",  urpLit, new Color(0.68f, 0.70f, 0.74f, 1f), Color.black, 0.75f);

            float sideX = vW * 0.5f - 0.14f;
            float[] zs = { rearZ, rearZ, frontZ, frontZ };
            float[] xs = { -sideX, +sideX, -sideX, +sideX };

            for (int w = 0; w < 4; w++)
            {
                var pivot = new GameObject($"WheelPivot_{wheelPivots.Count}");
                pivot.transform.SetParent(wheelHolder, false);
                pivot.transform.localPosition = new Vector3(xs[w], wheelR, zs[w]);

                var tire = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                tire.name = $"{rootName}_Tire_{w}";
                Object.DestroyImmediate(tire.GetComponent<Collider>());
                tire.transform.SetParent(pivot.transform, false);
                tire.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                tire.transform.localScale = new Vector3(wheelR * 1.98f, 0.16f, wheelR * 1.98f);
                var tireMr = tire.GetComponent<MeshRenderer>();
                tireMr.sharedMaterial = matTire;
                tireMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                tireMr.receiveShadows = false;

                // Asymmetric dual-spoke lug bar on rim so rotation is crystal clear
                var rim = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                rim.name = $"{rootName}_Rim_{w}";
                Object.DestroyImmediate(rim.GetComponent<Collider>());
                rim.transform.SetParent(pivot.transform, false);
                rim.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                rim.transform.localScale = new Vector3(wheelR * 1.24f, 0.168f, wheelR * 1.24f);
                var rimMr = rim.GetComponent<MeshRenderer>();
                rimMr.sharedMaterial = matRim;
                rimMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rimMr.receiveShadows = false;

                var spokeBar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                spokeBar.name = $"{rootName}_Spoke_{w}";
                Object.DestroyImmediate(spokeBar.GetComponent<Collider>());
                spokeBar.transform.SetParent(pivot.transform, false);
                spokeBar.transform.localScale = new Vector3(0.352f, wheelR * 1.16f, wheelR * 0.22f);
                var spkMr = spokeBar.GetComponent<MeshRenderer>();
                spkMr.sharedMaterial = matTire;
                spkMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                spkMr.receiveShadows = false;

                wheelPivots.Add(pivot.transform);
                wheelRadii.Add(wheelR);
            }
        }

        private static void ProjectSignalToSurface(
            Vector3[] verts,
            bool isFront,
            float targetAbsX,
            float targetY,
            float totalL,
            float zNudge,
            out float outAbsX,
            out float outZ)
        {
            float halfL = totalL * 0.5f;
            float bestZ = isFront ? float.MinValue : float.MaxValue;
            float bestX = targetAbsX;
            bool found = false;

            // 1. Search within +/-0.24m X band near targetY in front/rear outer extremity
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i];
                if (isFront && v.z < halfL * 0.55f) continue;
                if (!isFront && v.z > -halfL * 0.55f) continue;
                if (Mathf.Abs(Mathf.Abs(v.x) - targetAbsX) > 0.24f) continue;
                if (Mathf.Abs(v.y - targetY) > 0.24f) continue;

                if (isFront ? v.z > bestZ : v.z < bestZ)
                {
                    bestZ = v.z;
                    bestX = Mathf.Abs(v.x);
                    found = true;
                }
            }

            // 2. If tapered nose (Auto-Rickshaw!) had no verts at targetAbsX, find real bumper surface closest to targetAbsX
            if (!found)
            {
                float bestScore = float.MinValue;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 v = verts[i];
                    if (isFront && v.z < halfL * 0.45f) continue;
                    if (!isFront && v.z > -halfL * 0.45f) continue;
                    if (Mathf.Abs(v.y - targetY) > 0.34f) continue;

                    float extScore = (isFront ? v.z : -v.z) - Mathf.Abs(Mathf.Abs(v.x) - targetAbsX) * 0.65f;
                    if (extScore > bestScore)
                    {
                        bestScore = extScore;
                        bestZ = v.z;
                        bestX = Mathf.Min(targetAbsX, Mathf.Abs(v.x));
                        found = true;
                    }
                }
            }

            outAbsX = found ? bestX : targetAbsX * 0.65f;
            outZ = (found ? bestZ : (isFront ? halfL * 0.85f : -halfL * 0.85f)) + zNudge;
        }

        private static void SetObjArray(SerializedObject so, string propName, Object[] items)
        {
            var prop = so.FindProperty(propName);
            if (prop == null) return;
            prop.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++)
                prop.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }

        private static Vector3[] CollectBodyVerticesLocal(List<Renderer> bodyRenderers, Bounds normBounds)
        {
            var pts = new List<Vector3>(2048);
            for (int i = 0; i < bodyRenderers.Count; i++)
            {
                var r = bodyRenderers[i];
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var verts = mf.sharedMesh.vertices;
                int stride = verts.Length > 3500 ? verts.Length / 2000 : 1;
                var tr = mf.transform;
                for (int v = 0; v < verts.Length; v += stride)
                {
                    Vector3 wp = tr.TransformPoint(verts[v]);
                    if (wp.y >= normBounds.min.y && wp.y <= normBounds.max.y)
                        pts.Add(wp);
                }
            }
            return pts.ToArray();
        }

        private static float FindOuterWidthNear(Vector3[] verts, bool isFront, float targetY, float fallbackW, float totalL)
        {
            float zThresh = isFront ? totalL * 0.34f : -totalL * 0.34f;
            float maxAbsX = 0f;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i];
                bool zOk = isFront ? v.z >= zThresh : v.z <= zThresh;
                if (zOk && Mathf.Abs(v.y - targetY) < 0.30f)
                {
                    float ax = Mathf.Abs(v.x);
                    if (ax > maxAbsX && ax <= fallbackW * 0.50f) maxAbsX = ax;
                }
            }
            return maxAbsX > 0.35f ? maxAbsX : fallbackW * 0.44f;
        }

        private static Renderer CreatePod(Transform parent, string name, Vector3 pos, Vector3 size, float yawDeg, Material sharedMat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
            go.transform.localScale = size;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = sharedMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        private static GameObject CreateHeadlightBeam(Transform parent, float vW, float vL, Material matBeam)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "NightHeadlightBeam";
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            float beamLen = Mathf.Clamp(vL * 1.9f, 9f, 16f);
            float beamWid = Mathf.Clamp(vW * 1.35f, 3.0f, 4.4f);
            go.transform.localPosition = new Vector3(0f, 0.045f, vL * 0.5f + beamLen * 0.5f);
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            go.transform.localScale = new Vector3(beamWid, beamLen, 1f);
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = matBeam;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.SetActive(false);
            return go;
        }

        private static VehicleClass ClassifyVehicle(string setTag, int idx, float w, float h, float l)
        {
            // Explicit classification covering all Set1 (43) & Set2 (45) proportions after normalization
            if (l >= 12.2f)
                return h >= 3.3f && w >= 2.75f && l >= 13.0f && ((setTag == "S1" && idx == 31) || (setTag == "S2" && (idx == 16 || idx == 17 || idx == 22 || idx == 30 || idx == 43)))
                    ? VehicleClass.Bus
                    : VehicleClass.Truck;

            if (l >= 9.0f)
                return (h >= 2.8f && (setTag == "S2" && (idx == 16 || idx == 17 || idx == 22 || idx == 30 || idx == 43))) ? VehicleClass.Bus : VehicleClass.Truck;

            if (l <= 4.35f || w <= 2.25f) return VehicleClass.Compact;
            if (h >= 2.65f && l >= 6.8f) return VehicleClass.Truck;
            if (h >= 2.35f) return VehicleClass.Van;
            if (h >= 2.02f) return VehicleClass.SUV;
            return VehicleClass.Sedan;
        }

        private static List<List<ExtractedPart>> ClusterFbxVehicles(GameObject rootInst, float unitToMetric)
        {
            var parts = new List<ExtractedPart>();
            foreach (var mf in rootInst.GetComponentsInChildren<MeshFilter>(true))
            {
                var mr = mf.GetComponent<MeshRenderer>();
                if (mf.sharedMesh == null || mr == null) continue;
                var wb = GetWorldBounds(mf.transform, mf.sharedMesh);
                wb.center *= unitToMetric;
                wb.size *= unitToMetric;
                var sz = wb.size;
                if (sz.x < 1e-4f && sz.y < 1e-4f && sz.z < 1e-4f) continue;

                bool isFlat = sz.y < 0.03f && (sz.x > 0.3f || sz.z > 0.3f);
                bool isAxle = !isFlat && Mathf.Abs(sz.y - sz.z) / Mathf.Max(sz.y, sz.z, 1e-4f) < 0.25f && sz.x >= 0.90f && sz.y >= 0.32f && sz.y <= 1.50f;
                bool isWheel = !isFlat && !isAxle && Mathf.Abs(sz.y - sz.z) / Mathf.Max(sz.y, sz.z, 1e-4f) < 0.28f && sz.x < sz.y * 0.95f && sz.y >= 0.22f && sz.y <= 1.60f;
                bool isBody = !isFlat && !isAxle && !isWheel && sz.x >= 0.70f && sz.y >= 0.35f && sz.z >= 1.0f;

                parts.Add(new ExtractedPart
                {
                    tr = mf.transform,
                    mf = mf,
                    mr = mr,
                    bounds = wb,
                    isWheel = isWheel,
                    isAxle = isAxle,
                    isFlat = isFlat,
                    isBody = isBody
                });
            }

            var bodyGlobal = new List<int>();
            for (int i = 0; i < parts.Count; i++) if (parts[i].isBody) bodyGlobal.Add(i);

            int bn = bodyGlobal.Count;
            int[] bp = new int[bn];
            for (int i = 0; i < bn; i++) bp[i] = i;
            int FindB(int x) { while (bp[x] != x) { bp[x] = bp[bp[x]]; x = bp[x]; } return x; }

            for (int i = 0; i < bn; i++)
            {
                for (int j = i + 1; j < bn; j++)
                {
                    Bounds a = parts[bodyGlobal[i]].bounds;
                    Bounds b = parts[bodyGlobal[j]].bounds;
                    float ox = Mathf.Min(a.max.x, b.max.x) - Mathf.Max(a.min.x, b.min.x);
                    float oz = Mathf.Min(a.max.z, b.max.z) - Mathf.Max(a.min.z, b.min.z);
                    float oy = Mathf.Min(a.max.y, b.max.y) - Mathf.Max(a.min.y, b.min.y);
                    if (ox >= Mathf.Min(a.size.x, b.size.x) * 0.42f && oz > -0.02f && oy > -0.15f)
                    {
                        int ra = FindB(i), rb = FindB(j);
                        if (ra != rb) bp[rb] = ra;
                    }
                }
            }

            var cmap = new Dictionary<int, List<int>>();
            var cbounds = new Dictionary<int, Bounds>();
            for (int bi = 0; bi < bn; bi++)
            {
                int r = FindB(bi), pi = bodyGlobal[bi];
                if (!cmap.ContainsKey(r))
                {
                    cmap[r] = new List<int>();
                    cbounds[r] = parts[pi].bounds;
                }
                else
                {
                    var cb = cbounds[r];
                    cb.Encapsulate(parts[pi].bounds);
                    cbounds[r] = cb;
                }
                cmap[r].Add(pi);
            }

            for (int pi = 0; pi < parts.Count; pi++)
            {
                var p = parts[pi];
                if (p.isBody) continue;
                int bestKey = -1;
                float bestScore = float.MaxValue;
                foreach (var kv in cbounds)
                {
                    Bounds cb = kv.Value;
                    float dx = Mathf.Max(0f, Mathf.Max(cb.min.x - p.bounds.center.x, p.bounds.center.x - cb.max.x));
                    float dz = Mathf.Max(0f, Mathf.Max(cb.min.z - p.bounds.center.z, p.bounds.center.z - cb.max.z));
                    float distOut = Mathf.Sqrt(dx * dx + dz * dz);
                    float cDist = Vector2.Distance(new Vector2(cb.center.x, cb.center.z), new Vector2(p.bounds.center.x, p.bounds.center.z));
                    float score = distOut * 100f + cDist;
                    float maxOut = p.isFlat ? 0.02f : 0.35f;
                    if (distOut <= maxOut && score < bestScore)
                    {
                        bestScore = score;
                        bestKey = kv.Key;
                    }
                }
                if (bestKey >= 0) cmap[bestKey].Add(pi);
            }

            return cmap.Values
                .OrderBy(list =>
                {
                    var b = parts[list[0]].bounds;
                    for (int k = 1; k < list.Count; k++) b.Encapsulate(parts[list[k]].bounds);
                    return -b.center.z;
                })
                .ThenBy(list =>
                {
                    var b = parts[list[0]].bounds;
                    for (int k = 1; k < list.Count; k++) b.Encapsulate(parts[list[k]].bounds);
                    return b.center.x;
                })
                .Select(list => list.Select(k => parts[k]).ToList())
                .ToList();
        }

        private static Bounds GetWorldBounds(Transform t, Mesh m)
        {
            var b = m.bounds;
            Vector3 c = b.center, e = b.extents;
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int ix = -1; ix <= 1; ix += 2)
            for (int iy = -1; iy <= 1; iy += 2)
            for (int iz = -1; iz <= 1; iz += 2)
            {
                Vector3 p = t.TransformPoint(c + new Vector3(ix * e.x, iy * e.y, iz * e.z));
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            var wb = new Bounds();
            wb.SetMinMax(min, max);
            return wb;
        }

        private static void WireScene(List<GameObject> allPrefabs)
        {
            var directorGo = GameObject.Find("TrafficDirector");
            if (directorGo == null) directorGo = new GameObject("TrafficDirector");
            var director = directorGo.GetComponent<HighwayTrafficDirector>();
            if (director == null) director = directorGo.AddComponent<HighwayTrafficDirector>();
            var dirSo = new SerializedObject(director);
            var listProp = dirSo.FindProperty("vehiclePrefabs");
            if (listProp != null)
            {
                listProp.arraySize = allPrefabs.Count;
                for (int i = 0; i < allPrefabs.Count; i++)
                    listProp.GetArrayElementAtIndex(i).objectReferenceValue = allPrefabs[i];
            }

            var player = GameObject.Find("PlayerLexusCar");
            if (player != null)
            {
                var colHandler = player.GetComponent<PlayerTrafficCollisionHandler>();
                if (colHandler == null) colHandler = player.AddComponent<PlayerTrafficCollisionHandler>();

                var pProp = dirSo.FindProperty("playerCar");
                if (pProp != null) pProp.objectReferenceValue = player.transform;
            }
            dirSo.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(directorGo);
            if (player != null) EditorUtility.SetDirty(player);
            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);
        }
    }
}
