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
            public Mesh tunnelPortalMesh;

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
                matOrangeStripe = CreateEmissiveMat("Mat_Env_TunnelOrangeStripe.mat",
                    new Color(0.92f, 0.38f, 0.06f, 1f), new Color(0.85f, 0.30f, 0.04f, 1f) * 1.15f),
                matAmberLED = CreateEmissiveMat("Mat_Env_TunnelAmberLED.mat",
                    new Color(1.00f, 0.80f, 0.42f, 1f), new Color(1.00f, 0.72f, 0.28f, 1f) * 3.4f),
                matCyanLED = CreateEmissiveMat("Mat_Env_TunnelCyanLED.mat",
                    new Color(0.62f, 0.94f, 1.00f, 1f), new Color(0.45f, 0.88f, 1.00f, 1f) * 3.2f),
                matGreenExitLED = CreateEmissiveMat("Mat_Env_TunnelExitLED.mat",
                    new Color(0.20f, 0.95f, 0.42f, 1f), new Color(0.16f, 0.95f, 0.38f, 1f) * 3.0f)
            };

            bundle.bridgeDeckApronMesh = BuildBridgeDeckApronMesh();
            bundle.bridgeTowerMesh = BuildSuspensionTowerMesh();
            bundle.bridgeCableEntryMesh = BuildSuspensionCableSpanMesh(CableSpanRole.Entry);
            bundle.bridgeCableCenterMesh = BuildSuspensionCableSpanMesh(CableSpanRole.Center);
            bundle.bridgeCableExitMesh = BuildSuspensionCableSpanMesh(CableSpanRole.Exit);

            bundle.tunnelSegmentMesh = BuildMountainTunnelSegmentMesh();
            bundle.tunnelPortalMesh = BuildMountainTunnelPortalMesh();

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
        // 2. ILLUMINATED MOUNTAIN TUNNEL (120m VAULT + LEDs + JET FANS + EXIT)
        // Submesh 0: Concrete Barrel Vault, Walkways, Jet Ventilation Fans
        // Submesh 1: Orange Reflective Safety Stripe
        // Submesh 2: Warm Amber Center Ceiling LED Lights
        // Submesh 3: Cool Cyan Side Ceiling LED Lights
        // Submesh 4: Green Emergency EXIT Sign & Doorway
        // =====================================================================
        private static Mesh BuildMountainTunnelSegmentMesh()
        {
            var mb = new MiniMeshBuilder();
            Color concDark = new Color(0.46f, 0.48f, 0.50f, 1f);
            Color concLight = new Color(0.64f, 0.65f, 0.66f, 1f);
            Color fanCol = new Color(0.28f, 0.30f, 0.33f, 1f);

            const float zLen = 120f;
            const int zSegs = 20;
            const int archSegs = 18;
            const float halfW = 13.6f;
            const float wallH = 3.2f;
            const float archR = 13.6f; // Arch crown at y = 3.2 + 13.6 * 0.68 = 12.45m

            Vector3 EvalArchPt(float theta, float radiusScale)
            {
                float x = -Mathf.Cos(theta) * archR * radiusScale;
                float y = wallH + Mathf.Sin(theta) * (archR * 0.68f) * radiusScale;
                return new Vector3(x, y, 0f);
            }

            // Inner vaulted concrete ceiling & side walls (facing inward toward highway!)
            for (int iz = 0; iz < zSegs; iz++)
            {
                float z0 = (iz / (float)zSegs) * zLen;
                float z1 = ((iz + 1) / (float)zSegs) * zLen;
                Color ringCol = (iz % 2 == 0) ? concLight : concDark;

                // Vertical lower walls (left x=-halfW, right x=+halfW)
                mb.AddQuad(new Vector3(-halfW, 0f, z0), new Vector3(-halfW, wallH, z0),
                    new Vector3(-halfW, wallH, z1), new Vector3(-halfW, 0f, z1),
                    Vector3.right, ringCol, 0);
                mb.AddQuad(new Vector3(halfW, 0f, z1), new Vector3(halfW, wallH, z1),
                    new Vector3(halfW, wallH, z0), new Vector3(halfW, 0f, z0),
                    Vector3.left, ringCol, 0);

                // Curved arch roof ribs
                for (int ia = 0; ia < archSegs; ia++)
                {
                    float a0 = (ia / (float)archSegs) * Mathf.PI;
                    float a1 = ((ia + 1) / (float)archSegs) * Mathf.PI;
                    Vector3 p0 = EvalArchPt(a0, 1f);
                    Vector3 p1 = EvalArchPt(a1, 1f);

                    Vector3 vA = new Vector3(p0.x, p0.y, z0);
                    Vector3 vB = new Vector3(p1.x, p1.y, z0);
                    Vector3 vC = new Vector3(p1.x, p1.y, z1);
                    Vector3 vD = new Vector3(p0.x, p0.y, z1);
                    Vector3 n = Vector3.Cross(vB - vA, vC - vA).normalized;
                    mb.AddQuad(vA, vB, vC, vD, n, ringCol, 0);
                }
            }

            // Side safety concrete ledges & orange reflective safety stripes (Submesh 1)
            for (int side = -1; side <= 1; side += 2)
            {
                mb.AddBox(new Vector3(side * 12.95f, 0.45f, zLen * 0.5f), new Vector3(1.25f, 0.90f, zLen), concLight, 0);
                mb.AddBox(new Vector3(side * (halfW - 0.08f), 1.65f, zLen * 0.5f), new Vector3(0.12f, 0.24f, zLen), Color.white, 1);
            }

            // Ceiling light fixtures + twin overhead jet ventilation fans every 24m
            for (int i = 0; i < 5; i++)
            {
                float cz = 12f + i * 24f;
                // Central warm-amber LED strip (Submesh 2)
                mb.AddBox(new Vector3(0f, 12.22f, cz), new Vector3(0.95f, 0.16f, 14.5f), Color.white, 2);

                // Side cool-cyan LED strips (Submesh 3)
                mb.AddBox(new Vector3(-7.6f, 10.65f, cz), new Vector3(0.45f, 0.16f, 12.0f), Color.white, 3);
                mb.AddBox(new Vector3(7.6f, 10.65f, cz), new Vector3(0.45f, 0.16f, 12.0f), Color.white, 3);

                // Twin circular jet ventilation fans every 48m (i == 1, 3)
                if (i == 1 || i == 3)
                {
                    for (int f = -1; f <= 1; f += 2)
                    {
                        Vector3 fanStart = new Vector3(f * 2.6f, 10.55f, cz - 2.1f);
                        Vector3 fanEnd = new Vector3(f * 2.6f, 10.55f, cz + 2.1f);
                        mb.AddCylinder(fanStart, fanEnd, 0.95f, 0.95f, 14, fanCol, 0);
                    }
                }
            }

            // Glowing green emergency EXIT doorway & sign on right tunnel wall at z = 60m (Submesh 4)
            mb.AddBox(new Vector3(halfW - 0.12f, 2.0f, 60f), new Vector3(0.18f, 3.2f, 1.8f), fanCol, 0);
            mb.AddBox(new Vector3(halfW - 0.22f, 3.9f, 60f), new Vector3(0.16f, 0.42f, 1.2f), Color.white, 4);

            return SaveMeshAsset(mb.ToMesh("Mesh_Landmark_TunnelSegment"), $"{MeshOutDir}/Mesh_Landmark_TunnelSegment.asset");
        }

        private static Mesh BuildMountainTunnelPortalMesh()
        {
            var mb = new MiniMeshBuilder();
            Color col = new Color(0.55f, 0.56f, 0.58f, 1f);
            Color dark = new Color(0.38f, 0.40f, 0.42f, 1f);

            // Massive architectural concrete portal retaining wall & mountain collar
            mb.AddBox(new Vector3(-16.2f, 7.5f, 0f), new Vector3(5.4f, 15.0f, 6.5f), col, 0);
            mb.AddBox(new Vector3(16.2f, 7.5f, 0f), new Vector3(5.4f, 15.0f, 6.5f), col, 0);
            // Overhead concrete lintel arch beam
            mb.AddBox(new Vector3(0f, 14.5f, 0f), new Vector3(38.0f, 4.6f, 6.5f), dark, 0);
            // Wing retaining walls flaring outward into mountain cliffside
            mb.AddBox(new Vector3(-23.5f, 5.0f, -2.5f), new Vector3(10.0f, 10.0f, 3.5f), col, 0);
            mb.AddBox(new Vector3(23.5f, 5.0f, -2.5f), new Vector3(10.0f, 10.0f, 3.5f), col, 0);

            return SaveMeshAsset(mb.ToMesh("Mesh_Landmark_TunnelPortal"), $"{MeshOutDir}/Mesh_Landmark_TunnelPortal.asset");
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
