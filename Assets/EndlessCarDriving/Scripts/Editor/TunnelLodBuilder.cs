using System.Collections.Generic;
using System.Linq;
using EndlessCarDriving.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Builds light versions of the tunnel segment and its jet fans for the parts of the tunnel far ahead. Vertices in the
    /// same small cell that also share their facing and texture position are merged; triangles that collapse are dropped.
    /// </summary>
    public static class TunnelLodBuilder
    {
        private const string Folder = "Assets/EndlessCarDriving/Meshes/Environment/";

        [MenuItem("Tools/Endless Car Driving/Build Tunnel Far Versions")]
        public static void BuildMenu() => Debug.Log(Build());

        public static string Build()
        {
            var runtime = Object.FindAnyObjectByType<HorizonProceduralBiomeRuntime>(FindObjectsInactive.Include);
            if (runtime == null) return "No HorizonProceduralBiomeRuntime in the open scene";
            var so = new SerializedObject(runtime);
            string a = Make(so, "tunnelSegmentMesh", "tunnelSegmentDistantMesh", "Mesh_Tunnel_SegmentDistant", 0.38f, 3f);
            string b = Make(so, "tunnelFanMesh", "tunnelFanDistantMesh", "Mesh_Tunnel_FanDistant", 0.34f, 0f);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(runtime.gameObject.scene);
            AssetDatabase.SaveAssets();
            return a + "; " + b;
        }

        private static string Make(SerializedObject so, string from, string to, string name, float cell, float uvSteps)
        {
            var src = so.FindProperty(from).objectReferenceValue as Mesh;
            if (src == null) return from + " missing";
            Mesh m = Cluster(src, cell, uvSteps);
            m.name = name;
            string path = Folder + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null) { EditorUtility.CopySerialized(m, existing); Object.DestroyImmediate(m); m = existing; }
            else AssetDatabase.CreateAsset(m, path);
            so.FindProperty(to).objectReferenceValue = m;
            return $"{name} {Triangles(src)} -> {Triangles(m)} tris, size {src.bounds.size:F1}";
        }

        private static long Triangles(Mesh m) => Enumerable.Range(0, m.subMeshCount).Sum(i => (long)m.GetIndexCount(i) / 3);

        private static Mesh Cluster(Mesh src, float cell, float uvSteps)
        {
            Vector3[] v = src.vertices, n = src.normals;
            Vector4[] tan = src.tangents;
            Vector2[] uv = src.uv;
            var map = new Dictionary<(int, int, int, int, int, int), int>();
            var remap = new int[v.Length];
            var keep = new List<int>();
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 axis = n.Length > 0 ? n[i] : Vector3.up;
                Vector3 abs = new Vector3(Mathf.Abs(axis.x), Mathf.Abs(axis.y), Mathf.Abs(axis.z));
                int facing = abs.x > abs.y && abs.x > abs.z ? (axis.x > 0 ? 0 : 1) : abs.y > abs.z ? (axis.y > 0 ? 2 : 3) : axis.z > 0 ? 4 : 5;
                Vector2 t = uv.Length > 0 ? uv[i] : Vector2.zero;
                var key = (Mathf.RoundToInt(v[i].x / cell), Mathf.RoundToInt(v[i].y / cell), Mathf.RoundToInt(v[i].z / cell), facing, Mathf.RoundToInt(t.x * uvSteps), Mathf.RoundToInt(t.y * uvSteps));
                if (!map.TryGetValue(key, out int k)) { map[key] = k = keep.Count; keep.Add(i); }
                remap[i] = k;
            }

            var m = new Mesh { indexFormat = keep.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.vertices = keep.Select(i => v[i]).ToArray();
            if (n.Length > 0) m.normals = keep.Select(i => n[i]).ToArray();
            if (tan.Length > 0) m.tangents = keep.Select(i => tan[i]).ToArray();
            if (uv.Length > 0) m.uv = keep.Select(i => uv[i]).ToArray();
            Color[] col = src.colors;
            if (col.Length > 0) m.colors = keep.Select(i => col[i]).ToArray();
            m.subMeshCount = src.subMeshCount;
            for (int s = 0; s < src.subMeshCount; s++)
            {
                int[] tri = src.GetTriangles(s);
                var outTri = new List<int>();
                var seen = new HashSet<(int, int, int)>();
                for (int i = 0; i < tri.Length; i += 3)
                {
                    int a = remap[tri[i]], b = remap[tri[i + 1]], c = remap[tri[i + 2]];
                    if (a == b || b == c || a == c) continue;
                    while (a > b || a > c) { int x = a; a = b; b = c; c = x; }
                    if (seen.Add((a, b, c))) { outTri.Add(a); outTri.Add(b); outTri.Add(c); }
                }
                m.SetTriangles(outTri, s);
            }
            m.bounds = src.bounds;
            return m;
        }
    }
}
