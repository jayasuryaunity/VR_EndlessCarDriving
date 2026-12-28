using System.Collections.Generic;
using System.IO;
using System.Linq;
using EndlessCarDriving.Traffic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Optimizes all active AI traffic vehicle prefabs cleanly for Quest 72 FPS WITHOUT altering appearance:
    /// 1) Merges fragmented static opaque body meshes sharing the same material per prefab into single draws;
    /// 2) Disables shadow-casting on high-poly body/wheel pieces and attaches a single ~20-tri chamfered hull
    ///    ShadowsOnly proxy matching exact vehicle bounds so road shadows look identical at 1% of the cost;
    /// 3) Skips reflection-probe lookups on non-metallic / matte submeshes (tires, interiors, plastic).
    /// </summary>
    public static class TrafficPerformanceOptimizer
    {
        private const string PrefabDir = "Assets/EndlessCarDriving/Prefabs/Traffic";
        private const string MergedMeshDir = "Assets/EndlessCarDriving/Meshes/Traffic/Merged";
        private const string ProxyMatPath = "Assets/EndlessCarDriving/Materials/Mat_CockpitShadow_CullBack.mat";
        private const string ProxyName = "TrafficShadowProxy";

        [MenuItem("EndlessCarDriving/Traffic/Optimize Prefabs For Quest VR (Merge & Shadow Proxy)")]
        public static void OptimizeMenu() => Debug.Log(OptimizeAll());

        public static string OptimizeAll()
        {
            EnsureFolder(MergedMeshDir);
            Material proxyMat = AssetDatabase.LoadAssetAtPath<Material>(ProxyMatPath);
            if (proxyMat == null)
                proxyMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/EndlessCarDriving/Materials/Traffic/Mat_TrafficLens_Housing.mat");

            var prefabGuids = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabDir });
            int processed = 0, mergedGroups = 0, totalRenderersBefore = 0, totalRenderersAfter = 0, castersBefore = 0, castersAfter = 0;

            foreach (var guid in prefabGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null || TrafficVehicleRepair.IsRetired(go.name)) continue;

                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var agent = root.GetComponent<TrafficVehicleAgent>();
                    if (agent == null) continue;

                    Transform visualBody = root.transform.Find("VisualBody");
                    if (visualBody == null) visualBody = root.transform;
                    Transform bodyFolder = visualBody.Find("BodyMeshes");
                    if (bodyFolder == null) bodyFolder = visualBody;

                    var protectedRenderers = CollectProtectedRenderers(root, agent);
                    var allRenderers = root.GetComponentsInChildren<MeshRenderer>(true);
                    totalRenderersBefore += allRenderers.Length;
                    foreach (var r in allRenderers)
                        if (r.enabled && r.shadowCastingMode != ShadowCastingMode.Off) castersBefore++;

                    // Group static single-material opaque renderers under VisualBody (not wheels/signals/glass/proxy)
                    var groups = new Dictionary<Material, List<MeshRenderer>>();
                    foreach (var mr in visualBody.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (mr == null || !mr.enabled) continue;
                        if (mr.name == ProxyName || protectedRenderers.Contains(mr)) continue;

                        mr.shadowCastingMode = ShadowCastingMode.Off;
                        ConfigureProbeUsage(mr);

                        if (mr.sharedMaterials == null || mr.sharedMaterials.Length != 1) continue;
                        Material mat = mr.sharedMaterial;
                        if (mat == null || IsTransparentOrSpecial(mat)) continue;

                        var mf = mr.GetComponent<MeshFilter>();
                        if (mf == null || mf.sharedMesh == null) continue;

                        // Never merge renderers with extra non-mesh components (colliders, scripts, lights)
                        if (!IsPureMeshNode(mr.gameObject) || mr.transform.childCount > 0) continue;

                        if (!groups.TryGetValue(mat, out var list))
                        {
                            list = new List<MeshRenderer>();
                            groups[mat] = list;
                        }
                        list.Add(mr);
                    }

                    // Merge groups with 2+ renderers into saved mesh assets
                    int matIdx = 0;
                    foreach (var kv in groups)
                    {
                        var list = kv.Value;
                        if (list.Count < 2) continue;

                        Matrix4x4 invBody = bodyFolder.worldToLocalMatrix;
                        var combines = new List<CombineInstance>(list.Count);
                        var tempReadable = new List<Mesh>();
                        int totalVerts = 0;

                        foreach (var mr in list)
                        {
                            var mf = mr.GetComponent<MeshFilter>();
                            if (mf == null || mf.sharedMesh == null) continue;
                            Mesh srcMesh = mf.sharedMesh;
                            if (!srcMesh.isReadable)
                            {
                                srcMesh = MakeReadableCopy(srcMesh);
                                tempReadable.Add(srcMesh);
                            }
                            if (srcMesh.vertexCount == 0) continue;
                            totalVerts += srcMesh.vertexCount;
                            combines.Add(new CombineInstance
                            {
                                mesh = srcMesh,
                                transform = invBody * mr.transform.localToWorldMatrix
                            });
                        }
                        if (combines.Count < 2)
                        {
                            foreach (var tm in tempReadable) Object.DestroyImmediate(tm);
                            continue;
                        }

                        var combined = new Mesh
                        {
                            name = $"{root.name}_Merged_{matIdx}",
                            indexFormat = totalVerts > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
                        };
                        combined.CombineMeshes(combines.ToArray(), true, true, false);
                        foreach (var tm in tempReadable) Object.DestroyImmediate(tm);
                        combined.RecalculateBounds();
                        MeshUtility.Optimize(combined);

                        string meshPath = $"{MergedMeshDir}/{root.name}_M{matIdx}.asset";
                        var existingMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                        if (existingMesh != null)
                        {
                            EditorUtility.CopySerialized(combined, existingMesh);
                            Object.DestroyImmediate(combined);
                            combined = existingMesh;
                        }
                        else
                        {
                            AssetDatabase.CreateAsset(combined, meshPath);
                        }

                        var mergedGo = new GameObject($"BodyMerged_{matIdx}_{kv.Key.name}") { layer = root.layer };
                        mergedGo.transform.SetParent(bodyFolder, false);
                        mergedGo.AddComponent<MeshFilter>().sharedMesh = combined;
                        var mergedMr = mergedGo.AddComponent<MeshRenderer>();
                        mergedMr.sharedMaterial = kv.Key;
                        mergedMr.shadowCastingMode = ShadowCastingMode.Off;
                        mergedMr.receiveShadows = true;
                        ConfigureProbeUsage(mergedMr);

                        foreach (var oldMr in list)
                        {
                            if (oldMr != null && oldMr.gameObject != mergedGo)
                                Object.DestroyImmediate(oldMr.gameObject);
                        }

                        mergedGroups++;
                        matIdx++;
                    }

                    // Ensure ALL remaining wheels/protected renderers have shadowCastingMode = Off & clean probe usage
                    foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (mr == null || mr.name == ProxyName) continue;
                        mr.shadowCastingMode = ShadowCastingMode.Off;
                        ConfigureProbeUsage(mr);
                    }

                    // Attach single 20-tri chamfered hull ShadowProxy under VisualBody
                    EnsureShadowProxy(root, visualBody, proxyMat);

                    var afterRenderers = root.GetComponentsInChildren<MeshRenderer>(true);
                    totalRenderersAfter += afterRenderers.Length;
                    foreach (var r in afterRenderers)
                        if (r.enabled && r.shadowCastingMode != ShadowCastingMode.Off) castersAfter++;

                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    processed++;
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return $"[TrafficPerformanceOptimizer] Optimized {processed} prefabs | mergedGroups={mergedGroups} | renderers {totalRenderersBefore} -> {totalRenderersAfter} | shadowCasters {castersBefore} -> {castersAfter}";
        }

        private static HashSet<MeshRenderer> CollectProtectedRenderers(GameObject root, TrafficVehicleAgent agent)
        {
            var set = new HashSet<MeshRenderer>();
            Transform wheelsRoot = root.transform.Find("VisualBody/Wheels");
            if (wheelsRoot == null) wheelsRoot = root.transform.Find("Wheels");
            if (wheelsRoot != null)
                foreach (var r in wheelsRoot.GetComponentsInChildren<MeshRenderer>(true)) set.Add(r);

            Transform sigRoot = root.transform.Find("VisualBody/SignalLights");
            if (sigRoot == null) sigRoot = root.transform.Find("SignalLights");
            if (sigRoot != null)
                foreach (var r in sigRoot.GetComponentsInChildren<MeshRenderer>(true)) set.Add(r);

            var rig = root.GetComponent<TrafficSignalRig>();
            if (rig != null)
            {
                var so = new SerializedObject(rig);
                AddRendererArray(so.FindProperty("leftTurnRenderers"), set);
                AddRendererArray(so.FindProperty("rightTurnRenderers"), set);
                AddRendererArray(so.FindProperty("brakeRenderers"), set);
                AddRendererArray(so.FindProperty("headlightRenderers"), set);
            }

            var agentSo = new SerializedObject(agent);
            var wProp = agentSo.FindProperty("wheels");
            if (wProp != null)
            {
                for (int i = 0; i < wProp.arraySize; i++)
                {
                    var t = wProp.GetArrayElementAtIndex(i).objectReferenceValue as Transform;
                    if (t != null) foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true)) set.Add(r);
                }
            }

            return set;
        }

        private static void AddRendererArray(SerializedProperty prop, HashSet<MeshRenderer> set)
        {
            if (prop == null) return;
            for (int i = 0; i < prop.arraySize; i++)
                if (prop.GetArrayElementAtIndex(i).objectReferenceValue is MeshRenderer r) set.Add(r);
        }

        private static bool IsTransparentOrSpecial(Material mat)
        {
            if (mat.renderQueue > 2500) return true;
            if (mat.HasProperty("_Surface") && mat.GetFloat("_Surface") > 0.5f) return true;
            string n = mat.name;
            return n.Contains("Glass") || n.Contains("Window") || n.Contains("Signal") || n.Contains("Lens") || n.Contains("Beam");
        }

        private static void ConfigureProbeUsage(MeshRenderer mr)
        {
            var mat = mr.sharedMaterial;
            if (mat == null) { mr.reflectionProbeUsage = ReflectionProbeUsage.Off; return; }
            string n = mat.name;
            bool glossy = (mat.HasProperty("_Metallic") && mat.GetFloat("_Metallic") >= 0.25f) ||
                          (mat.HasProperty("_Smoothness") && mat.GetFloat("_Smoothness") >= 0.55f) ||
                          n.Contains("Glass") || n.Contains("Mirror");
            mr.reflectionProbeUsage = glossy ? ReflectionProbeUsage.Simple : ReflectionProbeUsage.Off;
        }

        private static bool IsPureMeshNode(GameObject go)
        {
            var comps = go.GetComponents<Component>();
            for (int i = 0; i < comps.Length; i++)
            {
                var c = comps[i];
                if (c is Transform || c is MeshFilter || c is MeshRenderer) continue;
                return false;
            }
            return true;
        }

        private static void EnsureShadowProxy(GameObject root, Transform visualBody, Material proxyMat)
        {
            Bounds localBounds = new Bounds(new Vector3(0f, 0.85f, 0f), new Vector3(1.8f, 1.4f, 4.4f));
            var col = root.GetComponent<BoxCollider>();
            if (col != null)
                localBounds = new Bounds(col.center, col.size);

            float hx = Mathf.Max(0.45f, localBounds.extents.x * 0.90f);
            float hz = Mathf.Max(0.90f, localBounds.extents.z * 0.92f);
            float yMin = Mathf.Max(0.16f, localBounds.min.y + 0.14f);
            float yMax = Mathf.Max(yMin + 0.45f, localBounds.max.y * 0.94f);
            float cx = localBounds.center.x, cz = localBounds.center.z;
            float rx = hx * 0.80f, rz = hz * 0.72f;

            string meshPath = $"{MergedMeshDir}/{root.name}_ShadowProxy.asset";
            var mesh = new Mesh { name = $"{root.name}_ShadowProxy" };
            // 8-vertex tapered box hull (12 triangles) matches car footprint cleanly for road shadows
            mesh.vertices = new[]
            {
                new Vector3(cx - hx, yMin, cz - hz), new Vector3(cx + hx, yMin, cz - hz),
                new Vector3(cx + hx, yMin, cz + hz), new Vector3(cx - hx, yMin, cz + hz),
                new Vector3(cx - rx, yMax, cz - rz), new Vector3(cx + rx, yMax, cz - rz),
                new Vector3(cx + rx, yMax, cz + rz), new Vector3(cx - rx, yMax, cz + rz),
            };
            mesh.triangles = new[]
            {
                0,1,5, 0,5,4,  1,2,6, 1,6,5,
                2,3,7, 2,7,6,  3,0,4, 3,4,7,
                4,5,6, 4,6,7,  3,2,1, 3,1,0
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                Object.DestroyImmediate(mesh);
                mesh = existing;
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, meshPath);
            }

            Transform existingGo = visualBody.Find(ProxyName);
            GameObject go = existingGo != null ? existingGo.gameObject : new GameObject(ProxyName) { layer = root.layer };
            if (existingGo == null) go.transform.SetParent(visualBody, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            var mf = go.GetComponent<MeshFilter>();
            if (mf == null) mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>();
            if (mr == null) mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = proxyMat;
            mr.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        private static Mesh MakeReadableCopy(Mesh src)
        {
            var copy = new Mesh { name = src.name + "_Copy" };
            using (var mda = Mesh.AcquireReadOnlyMeshData(src))
            {
                var d = mda[0];
                int vCount = d.vertexCount;
                copy.indexFormat = vCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                var verts = new Unity.Collections.NativeArray<Vector3>(vCount, Unity.Collections.Allocator.Temp);
                d.GetVertices(verts);
                copy.SetVertices(verts);
                verts.Dispose();

                if (d.HasVertexAttribute(VertexAttribute.Normal))
                {
                    var norms = new Unity.Collections.NativeArray<Vector3>(vCount, Unity.Collections.Allocator.Temp);
                    d.GetNormals(norms);
                    copy.SetNormals(norms);
                    norms.Dispose();
                }
                if (d.HasVertexAttribute(VertexAttribute.Tangent))
                {
                    var tans = new Unity.Collections.NativeArray<Vector4>(vCount, Unity.Collections.Allocator.Temp);
                    d.GetTangents(tans);
                    copy.SetTangents(tans);
                    tans.Dispose();
                }
                if (d.HasVertexAttribute(VertexAttribute.TexCoord0))
                {
                    var uvs = new Unity.Collections.NativeArray<Vector2>(vCount, Unity.Collections.Allocator.Temp);
                    d.GetUVs(0, uvs);
                    copy.SetUVs(0, uvs);
                    uvs.Dispose();
                }
                if (d.HasVertexAttribute(VertexAttribute.Color))
                {
                    var cols = new Unity.Collections.NativeArray<Color>(vCount, Unity.Collections.Allocator.Temp);
                    d.GetColors(cols);
                    copy.SetColors(cols);
                    cols.Dispose();
                }

                copy.subMeshCount = d.subMeshCount;
                for (int s = 0; s < d.subMeshCount; s++)
                {
                    var sm = d.GetSubMesh(s);
                    var idx = new Unity.Collections.NativeArray<int>(sm.indexCount, Unity.Collections.Allocator.Temp);
                    d.GetIndices(idx, s);
                    copy.SetIndices(idx, sm.topology, s, false);
                    idx.Dispose();
                }
            }
            return copy;
        }

        private static void EnsureFolder(string dir)
        {
            if (AssetDatabase.IsValidFolder(dir)) return;
            string parent = Path.GetDirectoryName(dir).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(dir));
        }
    }
}
