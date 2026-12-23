#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Builds architectural highway landmarks inspired by coastal viaducts, multi-level flyovers,
    /// illuminated mountain tunnels, and towering suspension bridges.
    /// </summary>
    public static class HorizonLandmarkBuilder
    {
        private const string MeshOutDir = "Assets/EndlessCarDriving/Meshes/Environment";
        private const string MatOutDir = "Assets/EndlessCarDriving/Materials/Environment";

        public sealed class LandmarkAssetsBundle
        {
            public Material matConcreteStruct;
            public Material matSteelRedOrange;
            public Material matAmberLED;
            public Material matCyanLED;
            public Material matGreenExitLED;
            public Material matOrangeStripe;

            public Mesh bridgeDeckApronMesh;
            public Mesh bridgeTowerMesh;
            public Mesh bridgeCableEntryMesh;
            public Mesh bridgeCableCenterMesh;
            public Mesh bridgeCableExitMesh;

            public Mesh tunnelSegmentMesh;
            public Material[] downloadedTunnelMaterials;
            public Mesh tunnelFanMesh;
            public Material tunnelFanMaterial;

            public Mesh flyoverInterchangeMesh;
        }

        public static LandmarkAssetsBundle BuildAllLandmarkAssets(Material matCurbConcrete)
        {
            Directory.CreateDirectory(MeshOutDir);
            Directory.CreateDirectory(MatOutDir);

            var bundle = new LandmarkAssetsBundle
            {
                matConcreteStruct = CreateStructLitMat("Mat_Env_LandmarkConcrete.mat",
                    new Color(0.62f, 0.63f, 0.65f, 1f), metallic: 0.05f, smoothness: 0.24f),
                matSteelRedOrange = CreateStructLitMat("Mat_Env_BridgeSteel.mat",
                    new Color(0.70f, 0.24f, 0.16f, 1f), metallic: 0.35f, smoothness: 0.38f),
            };

            bundle.bridgeDeckApronMesh = BuildBridgeDeckApronMesh();
            bundle.bridgeTowerMesh = BuildSuspensionTowerMesh();
            bundle.bridgeCableEntryMesh = BuildSuspensionCableSpanMesh(CableSpanRole.Entry);
            bundle.bridgeCableCenterMesh = BuildSuspensionCableSpanMesh(CableSpanRole.Center);
            bundle.bridgeCableExitMesh = BuildSuspensionCableSpanMesh(CableSpanRole.Exit);

            bundle.tunnelSegmentMesh = BuildDownloadedTunnel120mMesh(
                out bundle.downloadedTunnelMaterials,
                out bundle.tunnelFanMesh,
                out bundle.tunnelFanMaterial);

            bundle.flyoverInterchangeMesh = BuildFlyoverInterchangeMesh();

            AssetDatabase.SaveAssets();
            return bundle;
        }

        private enum CableSpanRole { Entry, Center, Exit }

        // =====================================================================
        // 1. MULTI-LANE SUSPENSION BRIDGE (DECK, TOWERS, CATENARY + SUSPENDERS)
        // =====================================================================
        private static Mesh BuildBridgeDeckApronMesh()
        {
            var mb = new MiniMeshBuilder();
            Color deckCol = new Color(0.76f, 0.77f, 0.79f, 1f);
            Color fasciaCol = new Color(0.58f, 0.60f, 0.63f, 1f);
            Color railCol = new Color(0.82f, 0.83f, 0.85f, 1f);

            const float zLen = 120f;
            const int zSegs = 12;

            // Side concrete viaduct aprons & deep fascia beams on both sides of the highway
            for (int side = -1; side <= 1; side += 2)
            {
                float xIn = side * 12.60f;
                float xOut = side * 15.60f;
                float xMin = Mathf.Min(xIn, xOut);
                float xMax = Mathf.Max(xIn, xOut);
                float xCenter = (xMin + xMax) * 0.5f;

                mb.AddBox(new Vector3(xCenter, -1.15f, zLen * 0.5f), new Vector3(3.0f, 2.30f, zLen), fasciaCol, 0);

                // Bridge outer pedestrian/safety parapet rail posts + top horizontal rail
                mb.AddBox(new Vector3(side * 15.35f, 1.15f, zLen * 0.5f), new Vector3(0.28f, 0.18f, zLen), railCol, 0);
                mb.AddBox(new Vector3(side * 15.35f, 0.68f, zLen * 0.5f), new Vector3(0.20f, 0.12f, zLen), railCol, 0);
                for (int i = 0; i <= zSegs; i++)
                {
                    float pz = (i / (float)zSegs) * zLen;
                    mb.AddBox(new Vector3(side * 15.35f, 0.60f, Mathf.Clamp(pz, 0.4f, zLen - 0.4f)),
                        new Vector3(0.24f, 1.20f, 0.35f), deckCol, 0);
                }
            }

            // Transverse concrete pier caps & twin ocean columns at z = 0, 60, 120
            float[] pierZs = { 2f, 60f, 118f };
            foreach (float pz in pierZs)
            {
                mb.AddBox(new Vector3(0f, -2.6f, pz), new Vector3(31.2f, 1.4f, 2.6f), fasciaCol, 0);
                mb.AddCylinder(new Vector3(-11.5f, -15f, pz), new Vector3(-11.5f, -2.5f, pz), 1.35f, 1.15f, 12, fasciaCol, 0);
                mb.AddCylinder(new Vector3(11.5f, -15f, pz), new Vector3(11.5f, -2.5f, pz), 1.35f, 1.15f, 12, fasciaCol, 0);
            }

            return SaveMeshAsset(mb.ToMesh("Mesh_Landmark_BridgeDeckApron"), $"{MeshOutDir}/Mesh_Landmark_BridgeDeckApron.asset");
        }

        private static Mesh BuildSuspensionTowerMesh()
        {
            var mb = new MiniMeshBuilder();
            Color col = Color.white;
            Color dark = new Color(0.84f, 0.84f, 0.86f, 1f);

            // Twin monumental H-frame suspension bridge towers straddling highway at x = +/-14.3m
            for (int side = -1; side <= 1; side += 2)
            {
                float tx = side * 14.3f;
                // Submerged foundation pier + deck plinth
                mb.AddBox(new Vector3(tx, -6.5f, 0f), new Vector3(4.2f, 15.0f, 5.2f), dark, 0);
                // Lower stepped column (0..22m)
                mb.AddBox(new Vector3(tx, 11.0f, 0f), new Vector3(2.8f, 22.0f, 3.8f), col, 0);
                // Mid stepped column (22..40m)
                mb.AddBox(new Vector3(tx, 31.0f, 0f), new Vector3(2.3f, 18.0f, 3.1f), col, 0);
                // Upper spire column (40..54m)
                mb.AddBox(new Vector3(tx, 47.0f, 0f), new Vector3(1.9f, 14.0f, 2.5f), col, 0);
                // Saddle cap
                mb.AddBox(new Vector3(tx, 54.4f, 0f), new Vector3(2.4f, 1.2f, 3.0f), dark, 0);
            }

            // 3 monumental horizontal cross-braces spanning over the multi-lane highway
            float[] beamYs = { 17.5f, 34.0f, 49.5f };
            float[] beamHs = { 2.8f, 2.4f, 2.6f };
            for (int i = 0; i < beamYs.Length; i++)
            {
                mb.AddBox(new Vector3(0f, beamYs[i], 0f), new Vector3(28.6f, beamHs[i], 2.2f), col, 0);
                // Architectural diagonal knee braces
                mb.AddBox(new Vector3(-11.4f, beamYs[i] - 2.4f, 0f), new Vector3(3.2f, 2.2f, 1.8f), dark, 0);
                mb.AddBox(new Vector3(11.4f, beamYs[i] - 2.4f, 0f), new Vector3(3.2f, 2.2f, 1.8f), dark, 0);
            }

            return SaveMeshAsset(mb.ToMesh("Mesh_Landmark_SuspensionTower"), $"{MeshOutDir}/Mesh_Landmark_SuspensionTower.asset");
        }

        private static Mesh BuildSuspensionCableSpanMesh(CableSpanRole role)
        {
            var mb = new MiniMeshBuilder();
            Color mainCol = Color.white;
            Color hangerCol = new Color(0.88f, 0.88f, 0.90f, 1f);

            const float zLen = 120f;
            const int segs = 24;

            float EvalCableY(float t)
            {
                if (role == CableSpanRole.Entry)
                {
                    // Anchor inside concrete anchorage at z=0 (y=1.6m) sweeping up to Tower 1 saddle at z=120 (y=53.5m)
                    return Mathf.Lerp(1.6f, 53.5f, t * t * 0.72f + t * 0.28f);
                }
                if (role == CableSpanRole.Exit)
                {
                    float inv = 1f - t;
                    return Mathf.Lerp(1.6f, 53.5f, inv * inv * 0.72f + inv * 0.28f);
                }
                // Center catenary: Tower 1 (t=0, y=53.5m) -> mid-span sag (t=0.5, y=12.5m) -> Tower 2 (t=1, y=53.5m)
                float u = (t - 0.5f) * 2f; // -1..1
                return Mathf.Lerp(12.5f, 53.5f, u * u);
            }

            // Solid concrete cable anchorage blocks at Entry z=0 and Exit z=120
            if (role == CableSpanRole.Entry || role == CableSpanRole.Exit)
            {
                float az = (role == CableSpanRole.Entry) ? 1.8f : zLen - 1.8f;
                for (int side = -1; side <= 1; side += 2)
                {
                    mb.AddBox(new Vector3(side * 14.3f, 1.35f, az), new Vector3(2.4f, 2.7f, 4.2f), hangerCol, 0);
                }
            }

            for (int side = -1; side <= 1; side += 2)
            {
                float cx = side * 14.3f;
                for (int i = 0; i < segs; i++)
                {
                    float t0 = i / (float)segs;
                    float t1 = (i + 1) / (float)segs;
                    Vector3 p0 = new Vector3(cx, EvalCableY(t0), t0 * zLen);
                    Vector3 p1 = new Vector3(cx, EvalCableY(t1), t1 * zLen);
                    mb.AddCylinder(p0, p1, 0.34f, 0.34f, 8, mainCol, 0);

                    // Vertical suspender hanger cables every segment
                    if (i > 0)
                    {
                        float hy = p0.y;
                        if (hy > 1.8f)
                        {
                            mb.AddCylinder(new Vector3(cx, 0.8f, p0.z), new Vector3(cx, hy, p0.z), 0.085f, 0.085f, 6, hangerCol, 0);
                        }
                    }
                }
            }

            string suffix = role.ToString();
            return SaveMeshAsset(mb.ToMesh($"Mesh_Landmark_BridgeCables_{suffix}"),
                $"{MeshOutDir}/Mesh_Landmark_BridgeCables_{suffix}.asset");
        }

        // =====================================================================
        // 2. DOWNLOADED 3D ROAD TUNNEL (ORIGINAL STRAIGHT SECTION + 4 JET FANS)
        //    Preserves EVERY light, emergency door/handle, pipe, curb, and all
        //    4 overhead ventilation jet fans from the straight Arc043 section;
        //    removes ONLY the FBX asphalt road (Plane215_15_0 / mat 15) so our
        //    live 4-lane highway & procedural tunnel lighting align seamlessly.
        // =====================================================================
        private static Mesh BuildDownloadedTunnel120mMesh(
            out Material[] tunnelMaterials,
            out Mesh tunnelFanMesh,
            out Material tunnelFanMaterial)
        {
            const string fbxPath = "Assets/EndlessCarDriving/Models/Road/TunnelRoad/3D Road Tunnel 3D Model_1/3D Road Tunnel 3D Model.fbx";
            if (AssetDatabase.LoadAssetAtPath<Object>($"{MeshOutDir}/Mesh_Landmark_TunnelSegment.asset") != null)
                AssetDatabase.DeleteAsset($"{MeshOutDir}/Mesh_Landmark_TunnelSegment.asset");
            if (AssetDatabase.LoadAssetAtPath<Object>($"{MeshOutDir}/Mesh_Landmark_TunnelPortal.asset") != null)
                AssetDatabase.DeleteAsset($"{MeshOutDir}/Mesh_Landmark_TunnelPortal.asset");

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (prefab == null)
            {
                Debug.LogError($"[HorizonLandmarkBuilder] Missing downloaded tunnel FBX at {fbxPath}");
                tunnelMaterials = new Material[0];
                tunnelFanMesh = null;
                tunnelFanMaterial = null;
                return null;
            }

            GameObject root = Object.Instantiate(prefab);
            root.transform.position = Vector3.zero;
            root.transform.rotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            try
            {
                var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
                var shellSelected = new List<(MeshFilter mf, MeshRenderer mr)>();
                var fanSelected = new List<(MeshFilter mf, MeshRenderer mr)>();
                float sliceMinX = float.MaxValue;
                float sliceMaxX = float.MinValue;
                float roadFloorY = float.MaxValue;
                float roadCenterZ = -2.725f;
                float roadWidthZ = 13.39f;

                foreach (var mr in renderers)
                {
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    Bounds b = mr.bounds;
                    if (b.center.x < -7.7f || b.center.x > 39.8f) continue;

                    string goName = mr.gameObject.name;
                    if (goName.Contains("Plane215_15_"))
                    {
                        roadCenterZ = b.center.z;
                        roadWidthZ = Mathf.Max(10f, b.size.z);
                        if (b.min.y < roadFloorY) roadFloorY = b.min.y;
                        continue; // Remove ONLY the FBX road floor so live highway asphalt renders cleanly
                    }

                    if (b.min.x < sliceMinX) sliceMinX = b.min.x;
                    if (b.max.x > sliceMaxX) sliceMaxX = b.max.x;

                    if (goName.StartsWith("Tube"))
                        fanSelected.Add((mf, mr));
                    else
                        shellSelected.Add((mf, mr));
                }

                if (roadFloorY > 1e8f) roadFloorY = 1.79f;
                float sliceLenX = Mathf.Max(1f, sliceMaxX - sliceMinX);
                float scaleX = 25.60f / roadWidthZ; // Clears +/-12.70m highway curbs cleanly
                float scaleY = 1.65f;                // ~12.45m interior ceiling height
                float scaleZ = 60.80f / sliceLenX;   // Slight overlap eliminates any ceiling seam between 60m tiles

                var matToSubmesh = new Dictionary<Material, int>();
                var outMaterials = new List<Material>();
                var submeshTris = new List<List<int>>();
                var verts = new List<Vector3>();
                var normals = new List<Vector3>();
                var uvs = new List<Vector2>();

                int GetOrCreateSubmesh(Material srcMat)
                {
                    if (srcMat != null && matToSubmesh.TryGetValue(srcMat, out int idx))
                        return idx;

                    Material instMat = BuildInstancedTunnelMaterial(srcMat, outMaterials.Count);
                    int newIdx = outMaterials.Count;
                    outMaterials.Add(instMat);
                    submeshTris.Add(new List<int>());
                    if (srcMat != null) matToSubmesh[srcMat] = newIdx;
                    return newIdx;
                }

                for (int tile = 0; tile < 2; tile++)
                {
                    float tileZOffset = tile * 60.0f;
                    foreach (var (mf, mr) in shellSelected)
                    {
                        Mesh src = mf.sharedMesh;
                        Vector3[] sVerts = src.vertices;
                        Vector3[] sNorms = src.normals;
                        Vector2[] sUvs = src.uv;
                        Matrix4x4 l2w = mf.transform.localToWorldMatrix;

                        int baseVertex = verts.Count;
                        for (int v = 0; v < sVerts.Length; v++)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(sVerts[v]);
                            Vector3 wn = (sNorms != null && v < sNorms.Length)
                                ? l2w.MultiplyVector(sNorms[v]).normalized
                                : Vector3.up;

                            // +90 deg Y-rotation (det = +1) mapping +X_fbx -> +Z_unity, -Z_fbx -> +X_unity
                            float tx = -(wp.z - roadCenterZ) * scaleX;
                            float ty = (wp.y - roadFloorY) * scaleY;
                            float tz = (wp.x - sliceMinX) * scaleZ + tileZOffset;
                            verts.Add(new Vector3(tx, ty, tz));

                            Vector3 tn = new Vector3(-wn.z * scaleX, wn.y * scaleY, wn.x * scaleZ);
                            if (tn.sqrMagnitude > 1e-6f) tn.Normalize(); else tn = Vector3.up;
                            normals.Add(tn);

                            uvs.Add((sUvs != null && v < sUvs.Length) ? sUvs[v] : Vector2.zero);
                        }

                        Material[] sharedMats = mr.sharedMaterials;
                        for (int sm = 0; sm < src.subMeshCount; sm++)
                        {
                            Material srcMat = (sharedMats != null && sm < sharedMats.Length) ? sharedMats[sm] : null;
                            if (srcMat != null && srcMat.name == "15") continue;
                            int dstSub = GetOrCreateSubmesh(srcMat);
                            int[] tris = src.GetTriangles(sm);
                            var dstList = submeshTris[dstSub];
                            for (int t = 0; t < tris.Length; t++)
                                dstList.Add(baseVertex + tris[t]);
                        }
                    }
                }

                var mesh = new Mesh { name = "Mesh_Downloaded_Tunnel120m" };
                if (verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(verts);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.subMeshCount = submeshTris.Count;
                for (int i = 0; i < submeshTris.Count; i++)
                    mesh.SetTriangles(submeshTris[i], i);
                mesh.RecalculateBounds();

                tunnelMaterials = outMaterials.ToArray();

                // Build single 60m bank containing ALL 4 original Tube011..Tube014 overhead ventilation fans
                // (preserves full 3D fan hubs, blades, shrouds & mounts with tight 1.5cm sub-cm weld for 70+ VR FPS)
                tunnelFanMesh = BuildOriginalTunnelFansBankMesh(fanSelected, roadCenterZ, roadFloorY, sliceMinX, scaleX, scaleY, scaleZ, out tunnelFanMaterial);

                return SaveMeshAsset(mesh, $"{MeshOutDir}/Mesh_Downloaded_Tunnel120m.asset");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static Mesh BuildOriginalTunnelFansBankMesh(
            List<(MeshFilter mf, MeshRenderer mr)> fanSelected,
            float roadCenterZ, float roadFloorY, float sliceMinX,
            float scaleX, float scaleY, float scaleZ,
            out Material fanMaterial)
        {
            fanMaterial = null;
            if (fanSelected == null || fanSelected.Count == 0) return null;

            Material srcFanMat = null;
            foreach (var (_, mr) in fanSelected)
            {
                if (mr.sharedMaterial != null) { srcFanMat = mr.sharedMaterial; break; }
            }
            fanMaterial = BuildInstancedTunnelMaterial(srcFanMat, 12);

            const float cellSize = 0.040f; // 4.0cm spatial weld trims excess fan tris (~34k/bank) while keeping shrouds, hubs & blades crisp
            float invCell = 1f / cellSize;

            var cellToIdx = new Dictionary<long, int>(32768);
            var sumVerts = new List<Vector3>(32768);
            var sumNorms = new List<Vector3>(32768);
            var sumUvs = new List<Vector2>(32768);
            var cellCounts = new List<int>(32768);
            var outTris = new List<int>(65536);

            foreach (var (mf, mr) in fanSelected)
            {
                Mesh src = mf.sharedMesh;
                Vector3[] sVerts = src.vertices;
                Vector3[] sNorms = src.normals;
                Vector2[] sUvs = src.uv;
                Matrix4x4 l2w = mf.transform.localToWorldMatrix;

                int[] remap = new int[sVerts.Length];
                for (int v = 0; v < sVerts.Length; v++)
                {
                    Vector3 wp = l2w.MultiplyPoint3x4(sVerts[v]);
                    Vector3 wn = (sNorms != null && v < sNorms.Length) ? l2w.MultiplyVector(sNorms[v]).normalized : Vector3.up;

                    float tx = -(wp.z - roadCenterZ) * scaleX;
                    float ty = (wp.y - roadFloorY) * scaleY;
                    float tz = (wp.x - sliceMinX) * scaleZ;
                    Vector3 p = new Vector3(tx, ty, tz);

                    Vector3 tn = new Vector3(-wn.z * scaleX, wn.y * scaleY, wn.x * scaleZ);
                    if (tn.sqrMagnitude > 1e-6f) tn.Normalize(); else tn = Vector3.up;
                    Vector2 uv = (sUvs != null && v < sUvs.Length) ? sUvs[v] : Vector2.zero;

                    long kx = (long)Mathf.RoundToInt(p.x * invCell) + 50000L;
                    long ky = (long)Mathf.RoundToInt(p.y * invCell) + 50000L;
                    long kz = (long)Mathf.RoundToInt(p.z * invCell) + 50000L;
                    long key = (kx & 0xFFFFFL) | ((ky & 0xFFFFFL) << 20) | ((kz & 0xFFFFFL) << 40);

                    if (!cellToIdx.TryGetValue(key, out int idx))
                    {
                        idx = sumVerts.Count;
                        cellToIdx[key] = idx;
                        sumVerts.Add(p);
                        sumNorms.Add(tn);
                        sumUvs.Add(uv);
                        cellCounts.Add(1);
                    }
                    else
                    {
                        sumVerts[idx] += p;
                        sumNorms[idx] += tn;
                        sumUvs[idx] += uv;
                        cellCounts[idx]++;
                    }
                    remap[v] = idx;
                }

                int[] tris = src.triangles;
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int i0 = remap[tris[t]];
                    int i1 = remap[tris[t + 1]];
                    int i2 = remap[tris[t + 2]];
                    if (i0 == i1 || i1 == i2 || i2 == i0) continue;
                    outTris.Add(i0);
                    outTris.Add(i1);
                    outTris.Add(i2);
                }
            }

            var finalVerts = new Vector3[sumVerts.Count];
            var finalNorms = new Vector3[sumVerts.Count];
            var finalUvs = new Vector2[sumVerts.Count];
            for (int i = 0; i < sumVerts.Count; i++)
            {
                float inv = 1f / cellCounts[i];
                finalVerts[i] = sumVerts[i] * inv;
                Vector3 n = sumNorms[i];
                finalNorms[i] = n.sqrMagnitude > 1e-6f ? n.normalized : Vector3.up;
                finalUvs[i] = sumUvs[i] * inv;
            }

            var fanMesh = new Mesh { name = "Mesh_Downloaded_TunnelFans" };
            if (finalVerts.Length > 65000) fanMesh.indexFormat = IndexFormat.UInt32;
            fanMesh.vertices = finalVerts;
            fanMesh.normals = finalNorms;
            fanMesh.uv = finalUvs;
            fanMesh.SetTriangles(outTris, 0);
            fanMesh.RecalculateBounds();
            return SaveMeshAsset(fanMesh, $"{MeshOutDir}/Mesh_Downloaded_TunnelFans.asset");
        }

        private static Material BuildInstancedTunnelMaterial(Material srcMat, int fallbackIdx)
        {
            string rawName = srcMat != null ? srcMat.name : $"Part{fallbackIdx}";
            string safeName = System.Text.RegularExpressions.Regex.Replace(rawName, @"[^A-Za-z0-9_\-]", "_");
            string path = $"{MatOutDir}/Mat_DownloadedTunnel_{safeName}.mat";

            Shader tunnelShader = Shader.Find("EndlessCarDriving/URP_TunnelInterior")
                ?? Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Standard");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(tunnelShader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != tunnelShader)
            {
                mat.shader = tunnelShader;
            }

            Texture baseTex = null;
            Color baseCol = new Color(0.56f, 0.58f, 0.62f, 1f);
            float metallic = 0.08f;
            float smoothness = 0.24f;

            if (srcMat != null)
            {
                if (srcMat.HasProperty("_BaseMap")) baseTex = srcMat.GetTexture("_BaseMap");
                if (baseTex == null && srcMat.HasProperty("_MainTex")) baseTex = srcMat.GetTexture("_MainTex");
                if (srcMat.HasProperty("_BaseColor")) baseCol = srcMat.GetColor("_BaseColor");
                else if (srcMat.HasProperty("_Color")) baseCol = srcMat.GetColor("_Color");
            }

            string lower = rawName.ToLowerInvariant();
            bool isLight = lower.Contains("isik");
            bool isMetal = lower.Contains("12") || lower.Contains("13") || lower.Contains("white_metal") || lower.StartsWith("part");
            if (isMetal)
            {
                baseCol = new Color(0.55f, 0.58f, 0.63f, 1f);
                metallic = 0.36f;
                smoothness = 0.44f;
            }
            else if (!isLight)
            {
                // Keep tunnel walls/curbs shaded like sheltered concrete rather than blown-out daylight white
                baseCol = new Color(baseCol.r * 0.66f, baseCol.g * 0.68f, baseCol.b * 0.72f, 1f);
            }
            if (lower == "8") { baseCol = new Color(0.30f, 0.32f, 0.36f, 1f); metallic = 0.38f; smoothness = 0.40f; }

            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", baseTex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", isLight ? new Color(1f, 0.94f, 0.80f, 1f) : baseCol);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_IsEmissiveLight")) mat.SetFloat("_IsEmissiveLight", isLight ? 1f : 0f);
            if (mat.HasProperty("_AmbientFloor")) mat.SetFloat("_AmbientFloor", isMetal ? 0.25f : 0.21f);
            if (mat.HasProperty("_LampPoolStrength")) mat.SetFloat("_LampPoolStrength", 0.68f);

            if (isLight)
            {
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty("_EmissionColor"))
                    mat.SetColor("_EmissionColor", new Color(1.0f, 0.91f, 0.76f, 1f) * 1.65f);
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                if (mat.HasProperty("_EmissionColor"))
                    mat.SetColor("_EmissionColor", Color.black);
            }

            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // =====================================================================
        // 3. MULTI-LEVEL HIGHWAY INTERCHANGE & ELEVATED FLYOVER
        // =====================================================================
        private static Mesh BuildFlyoverInterchangeMesh()
        {
            var mb = new MiniMeshBuilder();
            Color deckCol = new Color(0.68f, 0.69f, 0.71f, 1f);
            Color soffitCol = new Color(0.52f, 0.54f, 0.56f, 1f);
            Color parapetCol = new Color(0.80f, 0.81f, 0.82f, 1f);

            // Sweeping curved concrete box-girder overpass crossing OVER the main highway (y = 14.5..18m)
            const int segs = 28;
            const float halfDeckW = 6.2f;
            const float deckThick = 1.65f;

            Vector3 EvalFlyoverSpine(float t)
            {
                float x = Mathf.Lerp(-82f, 82f, t);
                float z = 54f + Mathf.Sin(t * Mathf.PI * 1.1f - 0.35f) * 26f + (t - 0.5f) * 28f;
                float y = 13.0f + Mathf.Sin(t * Mathf.PI) * 3.6f + t * 2.5f;
                return new Vector3(x, y, z);
            }

            Vector3 prevL = Vector3.zero, prevR = Vector3.zero;
            for (int i = 0; i <= segs; i++)
            {
                float t = i / (float)segs;
                Vector3 p = EvalFlyoverSpine(t);
                Vector3 pNext = EvalFlyoverSpine(Mathf.Min(1f, t + 0.02f));
                Vector3 tang = (pNext - EvalFlyoverSpine(Mathf.Max(0f, t - 0.02f))).normalized;
                Vector3 right = Vector3.Cross(Vector3.up, tang).normalized;

                Vector3 curL = p - right * halfDeckW;
                Vector3 curR = p + right * halfDeckW;

                if (i > 0)
                {
                    // Top road deck
                    mb.AddQuad(prevL, curL, curR, prevR, Vector3.up, deckCol, 0);
                    // Bottom soffit
                    Vector3 bPL = prevL - Vector3.up * deckThick;
                    Vector3 bPR = prevR - Vector3.up * deckThick;
                    Vector3 bCL = curL - Vector3.up * deckThick;
                    Vector3 bCR = curR - Vector3.up * deckThick;
                    mb.AddQuad(bPR, bCR, bCL, bPL, Vector3.down, soffitCol, 0);
                    // Left & Right concrete edge fascias + raised safety parapets
                    mb.AddQuad(bPL, bCL, curL, prevL, -right, parapetCol, 0);
                    mb.AddQuad(prevR, curR, bCR, bPR, right, parapetCol, 0);

                    Vector3 pTopL = prevL + Vector3.up * 1.05f;
                    Vector3 cTopL = curL + Vector3.up * 1.05f;
                    Vector3 pTopR = prevR + Vector3.up * 1.05f;
                    Vector3 cTopR = curR + Vector3.up * 1.05f;
                    mb.AddQuad(prevL, curL, cTopL, pTopL, -right, parapetCol, 0);
                    mb.AddQuad(pTopR, cTopR, curR, prevR, right, parapetCol, 0);
                }

                // Tall concrete support piers outside main highway clearance (abs(p.x) > 17m)
                if (i % 5 == 2 && Mathf.Abs(p.x) > 17.5f)
                {
                    mb.AddCylinder(new Vector3(p.x, -2.5f, p.z), new Vector3(p.x, p.y - deckThick, p.z),
                        1.25f, 1.05f, 12, soffitCol, 0);
                    mb.AddBox(new Vector3(p.x, p.y - deckThick - 0.55f, p.z),
                        new Vector3(3.2f, 1.2f, 10.5f), deckCol, 0);
                }

                prevL = curL;
                prevR = curR;
            }

            return SaveMeshAsset(mb.ToMesh("Mesh_Landmark_FlyoverInterchange"),
                $"{MeshOutDir}/Mesh_Landmark_FlyoverInterchange.asset");
        }

        // =====================================================================
        // MATERIALS & MINIMAL MESH BUILDER
        // =====================================================================
        private static Material CreateStructLitMat(string fileName, Color baseCol, float metallic, float smoothness)
        {
            string path = $"{MatOutDir}/{fileName}";
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            else if (sh != null && m.shader != sh) m.shader = sh;

            m.SetColor("_BaseColor", baseCol);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smoothness);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        private static Material CreateEmissiveMat(string fileName, Color baseCol, Color emissionCol)
        {
            string path = $"{MatOutDir}/{fileName}";
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            else if (sh != null && m.shader != sh) m.shader = sh;

            m.SetColor("_BaseColor", baseCol);
            m.SetColor("_EmissionColor", emissionCol);
            m.EnableKeyword("_EMISSION");
            m.SetFloat("_Smoothness", 0.65f);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        private static Mesh SaveMeshAsset(Mesh m, string path)
        {
            Mesh old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (old != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private sealed class MiniMeshBuilder
        {
            private readonly List<Vector3> verts = new List<Vector3>(4096);
            private readonly List<Vector3> norms = new List<Vector3>(4096);
            private readonly List<Vector2> uvs = new List<Vector2>(4096);
            private readonly List<Color> cols = new List<Color>(4096);
            private readonly List<List<int>> subTris = new List<List<int>>();

            private List<int> GetSub(int sub)
            {
                while (subTris.Count <= sub) subTris.Add(new List<int>(1024));
                return subTris[sub];
            }

            public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Color col, int sub)
            {
                int i = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                norms.Add(n); norms.Add(n); norms.Add(n); norms.Add(n);
                uvs.Add(Vector2.zero); uvs.Add(Vector2.up); uvs.Add(Vector2.one); uvs.Add(Vector2.right);
                cols.Add(col); cols.Add(col); cols.Add(col); cols.Add(col);
                var t = GetSub(sub);
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
                t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }

            public void AddBox(Vector3 center, Vector3 size, Color col, int sub)
            {
                Vector3 h = size * 0.5f;
                Vector3 p000 = center + new Vector3(-h.x, -h.y, -h.z);
                Vector3 p001 = center + new Vector3(-h.x, -h.y,  h.z);
                Vector3 p010 = center + new Vector3(-h.x,  h.y, -h.z);
                Vector3 p011 = center + new Vector3(-h.x,  h.y,  h.z);
                Vector3 p100 = center + new Vector3( h.x, -h.y, -h.z);
                Vector3 p101 = center + new Vector3( h.x, -h.y,  h.z);
                Vector3 p110 = center + new Vector3( h.x,  h.y, -h.z);
                Vector3 p111 = center + new Vector3( h.x,  h.y,  h.z);

                AddQuad(p010, p011, p111, p110, Vector3.up, col, sub);
                AddQuad(p100, p101, p001, p000, Vector3.down, col, sub);
                AddQuad(p000, p001, p011, p010, Vector3.left, col, sub);
                AddQuad(p101, p100, p110, p111, Vector3.right, col, sub);
                AddQuad(p000, p010, p110, p100, Vector3.back, col, sub);
                AddQuad(p101, p111, p011, p001, Vector3.forward, col, sub);
            }

            public void AddCylinder(Vector3 p0, Vector3 p1, float r0, float r1, int segs, Color col, int sub)
            {
                Vector3 axis = p1 - p0;
                float len = axis.magnitude;
                if (len < 1e-4f) return;
                Vector3 up = axis / len;
                Vector3 right = Vector3.Cross(up, Mathf.Abs(up.y) > 0.9f ? Vector3.forward : Vector3.up).normalized;
                Vector3 fwd = Vector3.Cross(right, up).normalized;
                var t = GetSub(sub);

                for (int i = 0; i < segs; i++)
                {
                    float a0 = (i / (float)segs) * Mathf.PI * 2f;
                    float a1 = ((i + 1) / (float)segs) * Mathf.PI * 2f;
                    Vector3 d0 = right * Mathf.Cos(a0) + fwd * Mathf.Sin(a0);
                    Vector3 d1 = right * Mathf.Cos(a1) + fwd * Mathf.Sin(a1);

                    Vector3 b0 = p0 + d0 * r0;
                    Vector3 b1 = p0 + d1 * r0;
                    Vector3 t0 = p1 + d0 * r1;
                    Vector3 t1 = p1 + d1 * r1;

                    int idx = verts.Count;
                    verts.Add(b0); verts.Add(t0); verts.Add(t1); verts.Add(b1);
                    norms.Add(d0); norms.Add(d0); norms.Add(d1); norms.Add(d1);
                    uvs.Add(Vector2.zero); uvs.Add(Vector2.up); uvs.Add(Vector2.one); uvs.Add(Vector2.right);
                    cols.Add(col); cols.Add(col); cols.Add(col); cols.Add(col);
                    t.Add(idx); t.Add(idx + 1); t.Add(idx + 2);
                    t.Add(idx); t.Add(idx + 2); t.Add(idx + 3);
                }
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                if (verts.Count > 65534) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(verts);
                m.SetNormals(norms);
                m.SetUVs(0, uvs);
                m.SetColors(cols);
                m.subMeshCount = Mathf.Max(1, subTris.Count);
                for (int s = 0; s < subTris.Count; s++)
                    m.SetTriangles(subTris[s], s);
                m.RecalculateBounds();
                m.RecalculateTangents();
                return m;
            }
        }
    }
}
#endif
