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

        private void Awake()
        {
            ApplyCabinVisibilityOptimizations();
        }

        private void OnDestroy()
        {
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
                // GetIndexCount works without Read/Write; Mesh.triangles comes back empty for such meshes in builds
                long indexCount = 0;
                for (int s = 0; s < mf.sharedMesh.subMeshCount; s++) indexCount += mf.sharedMesh.GetIndexCount(s);
                int tris = (int)(indexCount / 3);
                if (tris < 2500)
                    mr.shadowCastingMode = ShadowCastingMode.Off;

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
                CombineStaticGroups(mergeGroups, rootTr);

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
