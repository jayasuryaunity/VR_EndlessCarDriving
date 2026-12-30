#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using EndlessCarDriving.Vehicle;
using UnityEditor;
using UnityEngine;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Makes what the seat popup draws: the side of the driver's seat with its switches, cut out of the car model as one small
    /// mesh, and the import settings of the pictures in Resources/SeatUI.
    /// </summary>
    public static class SeatPopupBuilder
    {
        private const string Dir = "Assets/EndlessCarDriving/Resources/SeatUI";
        private const float ButtonBorder = 112f; // pixels of the slanted ends that must not stretch

        [MenuItem("Tools/Endless Car Driving/Rebuild Seat Popup Assets")]
        public static void Rebuild()
        {
            foreach (string path in Directory.GetFiles(Dir, "*.png")) ImportSprite(path.Replace('\\', '/'));
            BakeSeatSide();
            AssetDatabase.SaveAssets();
        }

        private static void ImportSprite(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 200f; // drawn at twice the size of the canvas
            importer.spriteBorder = path.Contains("seat_button") ? new Vector4(ButtonBorder, 0f, ButtonBorder, 0f) : Vector4.zero;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.maxTextureSize = 2048;
            importer.npotScale = TextureImporterNPOTScale.None;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
            importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
            {
                name = "Android", overridden = true, maxTextureSize = 2048, format = TextureImporterFormat.ASTC_4x4
            });
            importer.SaveAndReimport();
        }

        private static void BakeSeatSide()
        {
            var controller = Object.FindAnyObjectByType<VRCarController>();
            Transform car = controller != null ? controller.transform : null;
            Transform model = car != null ? car.Find("Car") : null;
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(Dir + "/SeatLiveView.shader");
            if (model == null || shader == null)
            {
                Debug.LogError("[SeatPopupBuilder] Open the driving scene first: the car model is needed.");
                return;
            }

            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var indices = new List<List<int>>();
            var sources = new List<Material>();
            foreach (MeshRenderer renderer in model.GetComponentsInChildren<MeshRenderer>())
            {
                Mesh source = renderer.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
                if (source == null || !renderer.enabled || IsPartOfDoor(renderer.transform, model)) continue;
                Vector3[] v = source.vertices, n = source.normals;
                Vector2[] uv = source.uv;
                Matrix4x4 toCar = car.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                for (int i = 0; i < v.Length; i++) v[i] = toCar.MultiplyPoint3x4(v[i]);
                for (int sub = 0; sub < source.subMeshCount; sub++)
                {
                    Material material = renderer.sharedMaterials[Mathf.Min(sub, renderer.sharedMaterials.Length - 1)];
                    int[] triangles = source.GetTriangles(sub);
                    var map = new Dictionary<int, int>();
                    List<int> list = null;
                    for (int t = 0; t < triangles.Length; t += 3)
                    {
                        if (!IsWanted((v[triangles[t]] + v[triangles[t + 1]] + v[triangles[t + 2]]) / 3f)) continue;
                        if (list == null)
                        {
                            int slot = sources.IndexOf(material);
                            if (slot < 0) { slot = sources.Count; sources.Add(material); indices.Add(new List<int>()); }
                            list = indices[slot];
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            int old = triangles[t + k];
                            if (!map.TryGetValue(old, out int now))
                            {
                                map[old] = now = vertices.Count;
                                vertices.Add(v[old]);
                                normals.Add(n.Length > 0 ? toCar.MultiplyVector(n[old]).normalized : Vector3.left);
                                uvs.Add(uv.Length > 0 ? uv[old] : Vector2.zero);
                            }
                            list.Add(now);
                        }
                    }
                }
            }

            string prefabPath = Dir + "/SeatSide.prefab", meshPath = Dir + "/SeatSide_Mesh.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (mesh == null) AssetDatabase.CreateAsset(mesh = new Mesh(), meshPath);
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = indices.Count;
            for (int i = 0; i < indices.Count; i++) mesh.SetTriangles(indices[i], i);
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);

            foreach (Object part in AssetDatabase.LoadAllAssetsAtPath(meshPath))
                if (part is Material old) Object.DestroyImmediate(old, true);
            var materials = new Material[sources.Count];
            for (int i = 0; i < materials.Length; i++)
            {
                Material from = sources[i];
                var m = new Material(shader) { name = "SeatSide_" + from.name };
                Texture map = from.GetTexture("_BaseMap");
                m.SetTexture("_BaseMap", map);
                if (map != null) { m.SetTextureScale("_BaseMap", from.GetTextureScale("_BaseMap")); m.SetTextureOffset("_BaseMap", from.GetTextureOffset("_BaseMap")); }
                m.SetColor("_BaseColor", from.GetColor("_BaseColor"));
                m.SetFloat("_Gain", 2.4f); // the leather is nearly black, and the switches must stand out from it
                AssetDatabase.AddObjectToAsset(m, meshPath);
                materials[i] = m;
            }

            var go = new GameObject("SeatSide");
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = materials;
            PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            Object.DestroyImmediate(go);
            Debug.Log($"[SeatPopupBuilder] Seat side: {vertices.Count} vertices, {materials.Length} materials.");
        }

        /// <summary>The outer side of the driver's seat, without the door sill in front of it.</summary>
        private static bool IsWanted(Vector3 p) =>
            p.x < -0.55f && p.x > (p.y < 0.34f ? -0.80f : -0.87f) && p.y > 0.12f && p.y < 0.85f && p.z > -0.35f && p.z < 0.62f;

        private static bool IsPartOfDoor(Transform t, Transform model)
        {
            for (; t != null && t != model; t = t.parent)
                if (t.name.Contains("Door")) return true;
            return false;
        }
    }
}
#endif