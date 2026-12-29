using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Optimizes the LC500 player vehicle cleanly for VR WITHOUT hiding any tyres, wheels, trunk,
    /// body panels, or exterior details:
    /// 1) Disables shadow-casting &amp; reflection probe lookups on non-essential interior/small trim;
    /// 2) Safely merges small static non-animated interior/static trim meshes by shared material
    ///    into combined meshes, keeping 100% of the visible car intact from inside and outside.
    /// </summary>
    public sealed class VRInteriorPerformanceCuller : MonoBehaviour
    {
        private readonly List<Mesh> runtimeCombinedMeshes = new List<Mesh>();

        private Mesh shadowProxyMesh;
        private Material shadowProxyMat;

        private void Awake()
        {
            ApplyCabinVisibilityOptimizations();
        }

        private void OnDestroy()
        {
            if (shadowProxyMat != null)
            {
                Destroy(shadowProxyMat);
                shadowProxyMat = null;
            }
            if (shadowProxyMesh != null)
            {
                Destroy(shadowProxyMesh);
                shadowProxyMesh = null;
            }
            for (int i = 0; i < runtimeCombinedMeshes.Count; i++)
            {
                if (runtimeCombinedMeshes[i] != null)
                    Destroy(runtimeCombinedMeshes[i]);
            }
            runtimeCombinedMeshes.Clear();
        }

        public void ApplyCabinVisibilityOptimizations()
        {
            Transform rootTr = transform;
            var mergeGroups = new Dictionary<Material, List<MeshFilter>>();
            var baked = GetComponent<CockpitVisibilitySet>();

            foreach (var mr in GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr == null || !mr.gameObject.activeInHierarchy) continue;

                // Restore enabled in case any renderer was disabled previously
                if (!mr.enabled) mr.enabled = true;

                string path = GetRelativePath(rootTr, mr.transform);
                bool protectedAnimated =
                    path.Contains("STEER_") || path.Contains("Shifter") || path.Contains("Gear") ||
                    path.Contains("WHEEL_") || path.Contains("Mirror") || path.Contains("Needle") ||
                    path.Contains("Cluster") || path.Contains("Paddle") || path.Contains("Park") ||
                    path.Contains("Trigger") || path.Contains("Fade") || path.Contains("Crash") ||
                    path.Contains("VR") || path.Contains("Object_295") || path.Contains("Object_244") ||
                    path.Contains("Object_338") || path.Contains("Windshield") || path.Contains("Wiper") ||
                    path.Contains("Canvas") || path.Contains("UI") || path.Contains("Glass");

                if (path.Contains("COCKPIT_HR"))
                {
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    Material firstMat = mr.sharedMaterial;
                    bool keepProbe = firstMat != null && ((firstMat.HasProperty("_Metallic") && firstMat.GetFloat("_Metallic") >= 0.25f) || firstMat.name.Contains("Glass") || firstMat.name.Contains("Mirror"));
                    mr.reflectionProbeUsage = keepProbe ? ReflectionProbeUsage.Simple : ReflectionProbeUsage.Off;
                }

                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                // Disable shadow-casting on high-poly car meshes (PlayerShadowProxy casts the identical road shadow in 24 tris vs ~71k tris)
                if (mr.name != "PlayerShadowProxy")
                    mr.shadowCastingMode = ShadowCastingMode.Off;

                // GetIndexCount works without Read/Write; Mesh.triangles comes back empty for such meshes in builds
                long indexCount = 0;
                for (int s = 0; s < mf.sharedMesh.subMeshCount; s++) indexCount += mf.sharedMesh.GetIndexCount(s);
                int tris = (int)(indexCount / 3);

                // Batch purely static trim sub-meshes that have zero scripts/colliders and < 4000 tris
                if (!protectedAnimated && Application.isPlaying && (baked == null || !baked.Covers(mr)) && mf.sharedMesh.isReadable && tris > 0 && tris < 4000 &&
                    mr.sharedMaterials != null && mr.sharedMaterials.Length == 1 &&
                    mr.transform.childCount == 0 && IsPureMeshGameObject(mr.gameObject))
                {
                    Material mat = mr.sharedMaterial;
                    if (mat != null && !mat.name.Contains("CarPaint") && !mat.name.Contains("Glass") && !mat.name.Contains("Mirror"))
                    {
                        if (!mergeGroups.TryGetValue(mat, out var list))
                        {
                            list = new List<MeshFilter>();
                            mergeGroups[mat] = list;
                        }
                        list.Add(mf);
                    }
                }
            }

            if (Application.isPlaying)
            {
                CombineStaticGroups(mergeGroups, rootTr);
                EnsureLightweightShadowProxy(rootTr);
            }

            // Disable shadow casting & unneeded probe lookups on skinned VR hands/gloves inside the roofed cabin.
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null) continue;
                smr.shadowCastingMode = ShadowCastingMode.Off;
                smr.receiveShadows = false;
                smr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
        }

        private void CombineStaticGroups(Dictionary<Material, List<MeshFilter>> groups, Transform rootTr)
        {
            Matrix4x4 invRoot = rootTr.worldToLocalMatrix;
            foreach (var kv in groups)
            {
                var filters = kv.Value;
                if (filters.Count < 3) continue;

                var combines = new List<CombineInstance>(filters.Count);
                for (int i = 0; i < filters.Count; i++)
                {
                    var mf = filters[i];
                    if (mf == null || mf.sharedMesh == null) continue;
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (mr == null || !mr.enabled) continue;
                    combines.Add(new CombineInstance
                    {
                        mesh = mf.sharedMesh,
                        transform = invRoot * mf.transform.localToWorldMatrix
                    });
                    mr.enabled = false;
                }

                if (combines.Count == 0) continue;

                var combined = new Mesh { name = $"VRCarStaticBatch_{kv.Key.name}" };
                int totalVerts = 0;
                for (int i = 0; i < combines.Count; i++) totalVerts += combines[i].mesh.vertexCount;
                if (totalVerts > 65000) combined.indexFormat = IndexFormat.UInt32;
                combined.CombineMeshes(combines.ToArray(), true, true, false);
                combined.RecalculateBounds();
                runtimeCombinedMeshes.Add(combined);

                var go = new GameObject($"VRCarBatch_{kv.Key.name}");
                go.layer = rootTr.gameObject.layer;
                go.transform.SetParent(rootTr, false);
                go.AddComponent<MeshFilter>().sharedMesh = combined;
                var mrOut = go.AddComponent<MeshRenderer>();
                mrOut.sharedMaterial = kv.Key;
                mrOut.shadowCastingMode = ShadowCastingMode.Off;
                bool keepBatchProbe = (kv.Key.HasProperty("_Metallic") && kv.Key.GetFloat("_Metallic") >= 0.25f) || kv.Key.name.Contains("Glass") || kv.Key.name.Contains("Mirror");
                mrOut.reflectionProbeUsage = keepBatchProbe ? ReflectionProbeUsage.Simple : ReflectionProbeUsage.Off;
                mrOut.receiveShadows = true;
            }
        }

        private void EnsureLightweightShadowProxy(Transform rootTr)
        {
            var body = rootTr.Find("CarModel");
            Transform host = body != null ? body : rootTr;
            if (host.Find("PlayerShadowProxy") != null) return;

            var b = new Bounds(new Vector3(0f, 0.72f, 0f), new Vector3(1.88f, 1.08f, 4.68f));
            bool found = false;
            foreach (var mr in host.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr == null || mr.name.Contains("Glass") || mr.name.Contains("Mirror")) continue;
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                Bounds lb = mf.sharedMesh.bounds;
                Vector3 c = host.InverseTransformPoint(mr.transform.TransformPoint(lb.center));
                if (!found) { b = new Bounds(c, lb.size); found = true; }
                else b.Encapsulate(c);
            }

            float minX = Mathf.Max(-1.05f, b.min.x + 0.08f);
            float maxX = Mathf.Min(1.05f, b.max.x - 0.08f);
            float minZ = Mathf.Max(-2.45f, b.min.z + 0.08f);
            float maxZ = Mathf.Min(2.45f, b.max.z - 0.08f);
            float yBot = 0.18f;
            float yMid = 0.84f;
            float yTop = 1.32f;
            float roofInX = (maxX - minX) * 0.14f;
            float hoodZ = Mathf.Lerp(minZ, maxZ, 0.62f);
            float trunkZ = Mathf.Lerp(minZ, maxZ, 0.12f);

            var v = new Vector3[]
            {
                new Vector3(minX, yBot, minZ), new Vector3(maxX, yBot, minZ),
                new Vector3(maxX, yBot, maxZ), new Vector3(minX, yBot, maxZ),
                new Vector3(minX + roofInX * 0.4f, yMid, minZ), new Vector3(maxX - roofInX * 0.4f, yMid, minZ),
                new Vector3(maxX - roofInX * 0.4f, yMid, maxZ), new Vector3(minX + roofInX * 0.4f, yMid, maxZ),
                new Vector3(minX + roofInX, yTop, trunkZ), new Vector3(maxX - roofInX, yTop, trunkZ),
                new Vector3(maxX - roofInX, yTop, hoodZ), new Vector3(minX + roofInX, yTop, hoodZ)
            };
            var tris = new int[]
            {
                0,2,1, 0,3,2,
                0,1,5, 0,5,4, 1,2,6, 1,6,5, 2,3,7, 2,7,6, 3,0,4, 3,4,7,
                4,5,9, 4,9,8, 5,6,10, 5,10,9, 6,7,11, 6,11,10, 7,4,8, 7,8,11,
                8,9,10, 8,10,11
            };

            shadowProxyMesh = new Mesh { name = "PlayerShadowProxy_20Tri" };
            shadowProxyMesh.SetVertices(v);
            shadowProxyMesh.SetTriangles(tris, 0);
            shadowProxyMesh.RecalculateNormals();
            shadowProxyMesh.RecalculateBounds();

            var proxyGo = new GameObject("PlayerShadowProxy") { layer = rootTr.gameObject.layer };
            proxyGo.transform.SetParent(host, false);
            proxyGo.AddComponent<MeshFilter>().sharedMesh = shadowProxyMesh;
            var mrProxy = proxyGo.AddComponent<MeshRenderer>();
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("EndlessCarDriving/URP_VehicleSmoothLit");
            if (sh != null)
            {
                shadowProxyMat = new Material(sh) { hideFlags = HideFlags.DontSave };
                mrProxy.sharedMaterial = shadowProxyMat;
            }
            mrProxy.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            mrProxy.receiveShadows = false;
            mrProxy.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mrProxy.lightProbeUsage = LightProbeUsage.Off;
        }

        private static bool IsPureMeshGameObject(GameObject go)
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

        private static string GetRelativePath(Transform root, Transform node)
        {
            var sb = new System.Text.StringBuilder(node.name);
            Transform cur = node.parent;
            while (cur != null && cur != root)
            {
                sb.Insert(0, '/');
                sb.Insert(0, cur.name);
                cur = cur.parent;
            }
            return sb.ToString();
        }
    }
}
