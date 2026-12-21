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

        private const float MaxVehicleWidthM = 3.72f;
        private const float MaxVehicleLengthM = 18.0f;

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
            string r1 = BuildSet("S1");
            string r2 = BuildSet("S2");
            string r3 = FinalizeAndWireScene();
            return $"{r1} | {r2} | {r3}";
        }

        public static string BuildSet(string tag)
        {
            EnsureFolders();
            CreateSharedSignalMaterials(out var matAmber, out var matBrake, out var matHead, out var matBeam, out _);

            var list = new List<GameObject>();
            int count = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                if (tag == "S1")
                    count = ExtractAndSaveSet("S1", Set1FbxPath, 1.0f, 1.42f, Path.Combine(PrefabRootDir, "Set1"), matAmber, matBrake, matHead, matBeam, list);
                else if (tag == "S2")
                    count = ExtractAndSaveSet("S2", Set2FbxPath, 10.0f, 1.68f, Path.Combine(PrefabRootDir, "Set2"), matAmber, matBrake, matHead, matBeam, list);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            AssetDatabase.SaveAssets();
            return $"Built {count} prefabs for {tag}";
        }

        public static string FinalizeAndWireScene()
        {
            AssetDatabase.Refresh();
            var allPrefabs = new List<GameObject>();
            foreach (string folder in new[] { PrefabRootDir + "/Set1", PrefabRootDir + "/Set2" })
            {
                var guids = AssetDatabase.FindAssets("t:Prefab", new[] { folder });
                var paths = guids.Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToArray();
                foreach (string p in paths)
                {
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                    if (go != null) allPrefabs.Add(go);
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

            var wheelPivots = new List<Transform>();
            var wheelRadii = new List<float>();
            var allRenderers = new List<Renderer>();
            var bodyRenderers = new List<Renderer>();

            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                var go = new GameObject(p.mf.name);
                go.transform.position = p.tr.position * worldScale;
                go.transform.rotation = p.tr.rotation;
                go.transform.localScale = p.tr.lossyScale * worldScale;
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = p.mf.sharedMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = p.mr.sharedMaterials;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                mr.receiveShadows = true;
                allRenderers.Add(mr);

                if (p.isWheel || p.isAxle)
                {
                    Bounds wb = mr.bounds;
                    var pivot = new GameObject($"WheelPivot_{wheelPivots.Count}");
                    pivot.transform.SetParent(wheelHolder.transform, false);
                    pivot.transform.position = wb.center;
                    go.transform.SetParent(pivot.transform, true);
                    wheelPivots.Add(pivot.transform);
                    wheelRadii.Add((wb.size.y + wb.size.z) * 0.25f);
                }
                else
                {
                    go.transform.SetParent(bodyHolder.transform, true);
                    bodyRenderers.Add(mr);
                }
            }

            // Compute exact centered XZ and grounded minY = 0 using actual world Renderer.bounds
            Bounds total = allRenderers[0].bounds;
            for (int i = 1; i < allRenderers.Count; i++) total.Encapsulate(allRenderers[i].bounds);

            Vector3 shift = new Vector3(total.center.x, total.min.y, total.center.z);
            foreach (Transform ch in bodyHolder.transform) ch.position -= shift;
            foreach (Transform ch in wheelHolder.transform) ch.position -= shift;

            // Recalculate true normalized dimensions around (0, 0, 0)
            Bounds normBounds = allRenderers[0].bounds;
            for (int i = 1; i < allRenderers.Count; i++) normBounds.Encapsulate(allRenderers[i].bounds);

            float vW = normBounds.size.x;
            float vH = normBounds.size.y;
            float vL = normBounds.size.z;
            float avgWheelR = wheelRadii.Count > 0 ? wheelRadii.Average() : Mathf.Clamp(vH * 0.20f, 0.30f, 0.62f);

            // Sample symmetrical bumper surface contours across body vertices so LEDs hug corners level & flush
            Vector3[] bodyVerts = CollectBodyVerticesLocal(bodyRenderers, normBounds);
            float frontY = Mathf.Clamp(vH * 0.36f, 0.52f, 1.02f);
            float rearY  = Mathf.Clamp(vH * 0.41f, 0.56f, 1.08f);
            float frontOuterX = FindOuterWidthNear(bodyVerts, isFront: true, frontY, vW, vL);
            float rearOuterX  = FindOuterWidthNear(bodyVerts, isFront: false, rearY, vW, vL);

            float fIndX  = frontOuterX * 0.78f;
            float fHeadX = frontOuterX * 0.56f;
            float rIndX  = rearOuterX  * 0.80f;
            float rBrkX  = rearOuterX  * 0.58f;

            float fIndZ  = SampleSymSurfaceZ(bodyVerts, fIndX,  frontY, +vL * 0.5f, isFront: true,  +0.004f);
            float fHeadZ = SampleSymSurfaceZ(bodyVerts, fHeadX, frontY, +vL * 0.5f, isFront: true,  +0.006f);
            float rIndZ  = SampleSymSurfaceZ(bodyVerts, rIndX,  rearY,  -vL * 0.5f, isFront: false, -0.004f);
            float rBrkZ  = SampleSymSurfaceZ(bodyVerts, rBrkX,  rearY,  -vL * 0.5f, isFront: false, -0.006f);

            var signalsRoot = new GameObject("SignalLights");
            signalsRoot.transform.SetParent(visualBody.transform, false);

            Vector3 indSize = new Vector3(Mathf.Clamp(vW * 0.068f, 0.12f, 0.21f), Mathf.Clamp(vH * 0.044f, 0.07f, 0.12f), 0.032f);
            Vector3 brkSize = new Vector3(Mathf.Clamp(vW * 0.115f, 0.20f, 0.34f), Mathf.Clamp(vH * 0.046f, 0.075f, 0.13f), 0.030f);
            Vector3 hedSize = new Vector3(Mathf.Clamp(vW * 0.105f, 0.18f, 0.30f), Mathf.Clamp(vH * 0.048f, 0.075f, 0.13f), 0.030f);

            Renderer rTurnLF = CreatePod(signalsRoot.transform, "Signal_TurnL_Front", new Vector3(-fIndX,  frontY, fIndZ),  indSize, -12f, matAmber);
            Renderer rTurnLR = CreatePod(signalsRoot.transform, "Signal_TurnL_Rear",  new Vector3(-rIndX,  rearY,  rIndZ),  indSize, +12f, matAmber);
            Renderer rTurnRF = CreatePod(signalsRoot.transform, "Signal_TurnR_Front", new Vector3(+fIndX,  frontY, fIndZ),  indSize, +12f, matAmber);
            Renderer rTurnRR = CreatePod(signalsRoot.transform, "Signal_TurnR_Rear",  new Vector3(+rIndX,  rearY,  rIndZ),  indSize, -12f, matAmber);
            Renderer rBrakeL = CreatePod(signalsRoot.transform, "Signal_Brake_L",     new Vector3(-rBrkX,  rearY,  rBrkZ),  brkSize,   0f, matBrake);
            Renderer rBrakeR = CreatePod(signalsRoot.transform, "Signal_Brake_R",     new Vector3(+rBrkX,  rearY,  rBrkZ),  brkSize,   0f, matBrake);
            Renderer rHeadL  = CreatePod(signalsRoot.transform, "Signal_Head_L",      new Vector3(-fHeadX, frontY, fHeadZ), hedSize,   0f, matHead);
            Renderer rHeadR  = CreatePod(signalsRoot.transform, "Signal_Head_R",      new Vector3(+fHeadX, frontY, fHeadZ), hedSize,   0f, matHead);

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

        private static float SampleSymSurfaceZ(Vector3[] verts, float absX, float targetY, float fallbackZ, bool isFront, float zNudge)
        {
            float bestZ = isFront ? float.MinValue : float.MaxValue;
            bool found = false;

            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i];
                if (isFront && v.z < fallbackZ * 0.45f) continue;
                if (!isFront && v.z > fallbackZ * 0.45f) continue;
                if (Mathf.Abs(Mathf.Abs(v.x) - absX) > 0.22f) continue;
                if (Mathf.Abs(v.y - targetY) > 0.24f) continue;

                if (isFront ? v.z > bestZ : v.z < bestZ)
                {
                    bestZ = v.z;
                    found = true;
                }
            }

            return (found ? bestZ : fallbackZ * 0.96f) + zNudge;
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
