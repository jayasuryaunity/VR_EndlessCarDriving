#if UNITY_EDITOR
using System.Collections.Generic;
using EndlessCarDriving.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Builds everything the city stands on and is made of: the paved ground with side streets, waterfront and quay,
    /// eight building types with a real street level (shops, lobbies, signs, awnings), their cheap distant versions,
    /// and the street furniture. Re-running it refills the same assets, so scene references survive.
    /// </summary>
    public static class CityBlockBuilder
    {
        private const string TexDir = "Assets/EndlessCarDriving/Textures/Environment";
        private const string MatDir = "Assets/EndlessCarDriving/Materials/Environment";
        private const string MeshDir = "Assets/EndlessCarDriving/Meshes/Environment";

        /// <summary>Height of the street level. Must match GROUND_FLOOR in URP_CityRealDayNight.</summary>
        private const float GroundFloor = 5.2f;
        private const float Bay = 2.6f;        // one window bay
        private const float FourFloors = 13.6f; // tiers are whole multiples, so windows never get cut at a ledge
        private const float LotWidth = 23.4f;  // 9 bays. HorizonProceduralBiomeRuntime.LotWidth / LotDepth
        private const float LotDepth = 20.8f;  // 8 bays
        private const int BuildingTypes = 8;

        // Surfaces of URP_CityRealDayNight
        private const int Obsidian = 0, Sapphire = 1, Travertine = 2, Basalt = 3, Concrete = 4, Brick = 5;
        private const int Solid = 8, Stone = 9, ShopGlass = 10, Sign = 11, Gravel = 12, Soffit = 13;

        // Zones of URP_CityUrbanGround
        private const int Footpath = 0, SideStreet = 1, Kerb = 2, Plaza = 3, Promenade = 4, Avenue = 5, Junction = 6;

        public sealed class CityAssets
        {
            public Mesh ground;
            public Mesh[] buildings;
            public Mesh[] buildingsDistant;
            public Mesh[] streetProps;
            public Mesh promenadeProps;
            public Material groundMaterial;
            public Material propMaterial;
        }

        [MenuItem("EndlessCarDriving/Environment/Rebuild City Blocks")]
        public static void RebuildInOpenScene()
        {
            CityAssets city = BuildAssets();
            var runtime = Object.FindAnyObjectByType<HorizonProceduralBiomeRuntime>(FindObjectsInactive.Include);
            if (runtime == null)
            {
                Debug.LogError("[CityBlockBuilder] Open EndlessCarDriving.unity first: no HorizonProceduralBiomeRuntime in this scene.");
                return;
            }

            Wire(runtime, city);
            int chunks = 0;
            foreach (MeshRenderer mr in runtime.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr == null) continue;
                if (mr.name == "UrbanDistrictBaseSlab")
                    Object.DestroyImmediate(mr.gameObject);
                else if (mr.name == "RoadsideTerrainAndWalks")
                {
                    mr.GetComponent<MeshFilter>().sharedMesh = city.ground;
                    mr.sharedMaterials = new[] { mr.sharedMaterials[0], city.groundMaterial };
                    EditorUtility.SetDirty(mr);
                    chunks++;
                }
            }

            EditorSceneManager.MarkSceneDirty(runtime.gameObject.scene);
            EditorSceneManager.SaveScene(runtime.gameObject.scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"[CityBlockBuilder] City rebuilt and wired into {chunks} road chunks.");
        }

        public static void Wire(HorizonProceduralBiomeRuntime runtime, CityAssets city)
        {
            var so = new SerializedObject(runtime);
            SetArray(so.FindProperty("buildingArchetypes"), city.buildings);
            SetArray(so.FindProperty("buildingDistantArchetypes"), city.buildingsDistant);
            SetArray(so.FindProperty("streetPropMeshes"), city.streetProps);
            so.FindProperty("promenadePropMesh").objectReferenceValue = city.promenadeProps;
            so.FindProperty("streetPropMaterial").objectReferenceValue = city.propMaterial;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        public static CityAssets BuildAssets()
        {
            var city = new CityAssets
            {
                buildings = new Mesh[BuildingTypes],
                buildingsDistant = new Mesh[BuildingTypes],
                streetProps = new Mesh[2],
                groundMaterial = GroundMaterial(),
                propMaterial = LoadMaterial("Mat_Env_StreetProps", "EndlessCarDriving/URP_CityStreetProps")
            };

            var facade = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/Mat_Env_RealCity1.mat");
            if (facade != null)
            {
                facade.SetTexture("_SignAtlas", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_City_ShopSigns.png"));
                EditorUtility.SetDirty(facade);
            }

            for (int i = 0; i < BuildingTypes; i++)
            {
                city.buildings[i] = Save(BuildBuilding(i, detailed: true), $"Mesh_Arch_Building_{i}");
                city.buildingsDistant[i] = Save(BuildBuilding(i, detailed: false), $"Mesh_Arch_BuildingDistant_{i}");
            }
            city.ground = Save(BuildGround(), "Mesh_Env_RoadsideTerrain120m");
            for (int i = 0; i < city.streetProps.Length; i++)
                city.streetProps[i] = Save(BuildStreetProps(i), $"Mesh_City_StreetProps_{i}");
            city.promenadeProps = Save(BuildPromenadeProps(), "Mesh_City_PromenadeProps");
            AssetDatabase.SaveAssets();
            return city;
        }

        // =====================================================================================================
        // Buildings
        // =====================================================================================================

        private struct Look
        {
            public Color stone;  // street-level cladding
            public Color trim;   // ledges, parapets
            public Color metal;  // frames, canopies
            public Color awning;
        }

        /// <summary>One straight wall seen from outside: u runs right, y up, out towards the viewer.</summary>
        private readonly struct Wall
        {
            public readonly Vector3 origin, right, normal;
            public readonly float width;

            public Wall(Vector3 bottomLeft, Vector3 bottomRight)
            {
                origin = bottomLeft;
                Vector3 r = bottomRight - bottomLeft;
                width = r.magnitude;
                right = r / width;
                normal = Vector3.Cross(Vector3.up, right).normalized;
            }

            public Vector3 At(float u, float y, float outward) => origin + right * u + Vector3.up * y + normal * outward;
        }

        private sealed class BuildingMesh
        {
            private readonly List<Vector3> verts = new List<Vector3>();
            private readonly List<Vector3> norms = new List<Vector3>();
            private readonly List<Vector4> tangents = new List<Vector4>();
            private readonly List<Vector2> uv0 = new List<Vector2>(), uv1 = new List<Vector2>(), uv2 = new List<Vector2>();
            private readonly List<Color> colors = new List<Color>();
            private readonly List<int> tris = new List<int>();
            private readonly float height, seed;

            public BuildingMesh(float height, float seed)
            {
                this.height = height;
                this.seed = seed;
            }

            private void Vert(Vector3 p, Vector3 n, Vector3 right, Vector2 uv, int surface, Color c, float extra)
            {
                verts.Add(p);
                norms.Add(n);
                tangents.Add(new Vector4(right.x, right.y, right.z, -1f));
                uv0.Add(uv);
                uv1.Add(new Vector2(surface, seed));
                uv2.Add(new Vector2(Mathf.Clamp01(p.y / height), extra));
                colors.Add(new Color(c.r, c.g, c.b, Mathf.Lerp(0.72f, 1f, Mathf.Clamp01(p.y / 3f))));
            }

            /// <summary>Corners in order bottom-left, top-left, top-right, bottom-right as seen from the front.</summary>
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int surface, Color col, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, float extra = 0.65f)
            {
                Vector3 n = Vector3.Cross(b - a, d - a).normalized;
                Quad(a, b, c, d, n, n, surface, col, ua, ub, uc, ud, extra);
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 nLeft, Vector3 nRight, int surface, Color col,
                Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, float extra = 0.65f)
            {
                int i = verts.Count;
                Vector3 right = (d - a).normalized;
                Vert(a, nLeft, right, ua, surface, col, extra);
                Vert(b, nLeft, right, ub, surface, col, extra);
                Vert(c, nRight, right, uc, surface, col, extra);
                Vert(d, nRight, right, ud, surface, col, extra);
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
                tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
            }

            private void Plain(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int surface, Color col, float smooth)
            {
                float w = (d - a).magnitude, h = (b - a).magnitude;
                if (surface == Stone)
                {
                    // Uv in metres, tied to height so the courses line up around corners
                    float v = Mathf.Abs(b.y - a.y) > 0.01f ? a.y : 0f;
                    Quad(a, b, c, d, surface, col, new Vector2(0f, v), new Vector2(0f, v + h), new Vector2(w, v + h), new Vector2(w, v));
                }
                else
                {
                    var s = new Vector2(smooth, 0f);
                    Quad(a, b, c, d, surface, col, s, s, s, s);
                }
            }

            public void Panel(in Wall w, float u0, float u1, float y0, float y1, float outward, int surface, Color col, float smooth = 0.2f) =>
                Plain(w.At(u0, y0, outward), w.At(u0, y1, outward), w.At(u1, y1, outward), w.At(u1, y0, outward), surface, col, smooth);

            public void Glass(in Wall w, float u0, float u1, float y0, float y1, float outward, int room) =>
                Quad(w.At(u0, y0, outward), w.At(u0, y1, outward), w.At(u1, y1, outward), w.At(u1, y0, outward), ShopGlass, Color.white,
                    Vector2.zero, Vector2.up, Vector2.one, Vector2.right, room);

            public void SignPanel(in Wall w, float u0, float u1, float y0, float y1, float outward, int index)
            {
                float x = (index % 4) * 0.25f, y = 0.75f - (index / 4) * 0.25f;
                Quad(w.At(u0, y0, outward), w.At(u0, y1, outward), w.At(u1, y1, outward), w.At(u1, y0, outward), Sign, Color.white,
                    new Vector2(x + 0.002f, y + 0.004f), new Vector2(x + 0.002f, y + 0.246f), new Vector2(x + 0.248f, y + 0.246f), new Vector2(x + 0.248f, y + 0.004f));
            }

            /// <summary>Block fixed to a wall, from <paramref name="z0"/> to <paramref name="z1"/> outwards. The hidden back is left out.</summary>
            public void Block(in Wall w, float u0, float u1, float y0, float y1, float z0, float z1, int surface, Color col, float smooth = 0.2f, int underside = -1)
            {
                Panel(w, u0, u1, y0, y1, z1, surface, col, smooth);
                Plain(w.At(u0, y0, z0), w.At(u0, y1, z0), w.At(u0, y1, z1), w.At(u0, y0, z1), surface, col, smooth);
                Plain(w.At(u1, y0, z1), w.At(u1, y1, z1), w.At(u1, y1, z0), w.At(u1, y0, z0), surface, col, smooth);
                Plain(w.At(u0, y1, z1), w.At(u0, y1, z0), w.At(u1, y1, z0), w.At(u1, y1, z1), surface, col, smooth);
                if (y0 > 0.02f)
                    Plain(w.At(u0, y0, z0), w.At(u0, y0, z1), w.At(u1, y0, z1), w.At(u1, y0, z0), underside >= 0 ? underside : surface, col, smooth);
            }

            public void Box(Vector3 baseCenter, Vector3 size, int surface, Color col, float smooth = 0.2f)
            {
                Vector2[] ring = Rect(size.x, size.z, new Vector2(baseCenter.x, baseCenter.z));
                for (int i = 0; i < 4; i++)
                {
                    Wall w = RingWall(ring, i, baseCenter.y);
                    Panel(w, 0f, w.width, 0f, size.y, 0f, surface, col, smooth);
                }
                Cap(ring, baseCenter.y + size.y, surface, col, smooth);
            }

            /// <summary>Flat roof over a convex outline.</summary>
            public void Cap(Vector2[] ring, float y, int surface, Color col, float smooth = 0.1f)
            {
                int start = verts.Count;
                foreach (Vector2 p in ring)
                    Vert(new Vector3(p.x, y, p.y), Vector3.up, Vector3.right, surface == Stone ? p : new Vector2(smooth, 0f), surface, col, 0.65f);
                for (int i = 1; i < ring.Length - 1; i++)
                {
                    tris.Add(start); tris.Add(start + i + 1); tris.Add(start + i);
                }
            }

            /// <summary>Glazed storeys. Each side is fitted to a whole number of window bays.</summary>
            public void Storeys(Vector2[] ring, float y0, float y1, int facade, Color tint, bool round)
            {
                float v0 = (y0 - GroundFloor) / FourFloors, v1 = (y1 - GroundFloor) / FourFloors;
                float perimeter = 0f;
                for (int i = 0; i < ring.Length; i++) perimeter += (ring[(i + 1) % ring.Length] - ring[i]).magnitude;
                float roundBays = Mathf.Max(4f, Mathf.Round(perimeter / (Bay * 4f)) * 4f);

                Vector2 mid = Vector2.zero;
                foreach (Vector2 p in ring) mid += p / ring.Length;
                for (int i = 0; i < ring.Length; i++)
                {
                    Wall w = RingWall(ring, i, 0f);
                    float u0 = round ? roundBays * i / ring.Length / 4f : 0f;
                    float u1 = round ? roundBays * (i + 1) / ring.Length / 4f : Mathf.Max(1f, Mathf.Round(w.width / Bay)) / 4f;
                    Vector2 left = ring[i] - mid, right = ring[(i + 1) % ring.Length] - mid;
                    Vector3 nl = round ? new Vector3(left.x, 0f, left.y).normalized : w.normal;
                    Vector3 nr = round ? new Vector3(right.x, 0f, right.y).normalized : w.normal;
                    Quad(w.At(0f, y0, 0f), w.At(0f, y1, 0f), w.At(w.width, y1, 0f), w.At(w.width, y0, 0f), nl, nr, facade, tint,
                        new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0));
                }
            }

            /// <summary>Continuous ledge around an outline.</summary>
            public void Ledge(Vector2[] ring, float y0, float y1, float outward, int surface, Color col, float smooth = 0.2f)
            {
                Vector2[] outer = Grow(ring, outward);
                for (int i = 0; i < ring.Length; i++)
                {
                    Wall w = RingWall(outer, i, 0f), inner = RingWall(ring, i, 0f);
                    Panel(w, 0f, w.width, y0, y1, 0f, surface, col, smooth);
                    Plain(w.At(0f, y1, 0f), inner.At(0f, y1, 0f), inner.At(inner.width, y1, 0f), w.At(w.width, y1, 0f), surface, col, smooth);
                    Plain(inner.At(0f, y0, 0f), w.At(0f, y0, 0f), w.At(w.width, y0, 0f), inner.At(inner.width, y0, 0f), surface, col, smooth);
                }
            }

            /// <summary>Gravel roof with a raised edge around it.</summary>
            public void Roof(Vector2[] ring, float y, Color trim, bool detailed)
            {
                Cap(ring, y, Gravel, new Color(0.50f, 0.49f, 0.47f));
                if (!detailed) return;
                Vector2[] outer = Grow(ring, 0.14f), inner = Grow(ring, -0.26f);
                const float h = 1.05f;
                for (int i = 0; i < ring.Length; i++)
                {
                    Wall o = RingWall(outer, i, y - 0.35f), n = RingWall(inner, i, y);
                    Panel(o, 0f, o.width, 0f, h + 0.35f, 0f, Solid, trim);
                    Plain(n.At(n.width, 0f, 0f), n.At(n.width, h, 0f), n.At(0f, h, 0f), n.At(0f, 0f, 0f), Solid, trim * 0.85f, 0.1f);
                    Plain(o.At(0f, h + 0.35f, 0f), n.At(0f, h, 0f), n.At(n.width, h, 0f), o.At(o.width, h + 0.35f, 0f), Solid, trim, 0.2f);
                }
            }

            public Mesh ToMesh()
            {
                var m = new Mesh();
                if (verts.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(verts);
                m.SetNormals(norms);
                m.SetTangents(tangents);
                m.SetUVs(0, uv0);
                m.SetUVs(1, uv1);
                m.SetUVs(2, uv2);
                m.SetColors(colors);
                m.SetTriangles(tris, 0);
                m.RecalculateBounds();
                return m;
            }
        }

        // Outlines run counter-clockwise seen from below, so each edge goes left to right for a viewer outside
        private static Vector2[] Rect(float w, float d, Vector2 c = default) => new[]
        {
            c + new Vector2(-w, -d) * 0.5f, c + new Vector2(w, -d) * 0.5f, c + new Vector2(w, d) * 0.5f, c + new Vector2(-w, d) * 0.5f
        };

        private static Vector2[] Chamfered(float w, float d, float cut)
        {
            float x = w * 0.5f, z = d * 0.5f;
            return new[]
            {
                new Vector2(-x + cut, -z), new Vector2(x - cut, -z), new Vector2(x, -z + cut), new Vector2(x, z - cut),
                new Vector2(x - cut, z), new Vector2(-x + cut, z), new Vector2(-x, z - cut), new Vector2(-x, -z + cut)
            };
        }

        private static Vector2[] Ellipse(float rx, float rz, int sides, Vector2 c = default)
        {
            var ring = new Vector2[sides];
            for (int i = 0; i < sides; i++)
            {
                float a = i / (float)sides * Mathf.PI * 2f;
                ring[i] = c + new Vector2(Mathf.Cos(a) * rx, Mathf.Sin(a) * rz);
            }
            return ring;
        }

        private static Wall RingWall(Vector2[] ring, int i, float y)
        {
            Vector2 a = ring[i], b = ring[(i + 1) % ring.Length];
            return new Wall(new Vector3(a.x, y, a.y), new Vector3(b.x, y, b.y));
        }

        /// <summary>Offsets a convex outline outwards, keeping its corners mitred.</summary>
        private static Vector2[] Grow(Vector2[] ring, float d)
        {
            int n = ring.Length;
            var r = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 e0 = (ring[i] - ring[(i + n - 1) % n]).normalized, e1 = (ring[(i + 1) % n] - ring[i]).normalized;
                Vector2 n0 = new Vector2(e0.y, -e0.x), n1 = new Vector2(e1.y, -e1.x);
                Vector2 m = (n0 + n1).normalized;
                r[i] = ring[i] + m * (d / Mathf.Max(0.4f, Vector2.Dot(m, n0)));
            }
            return r;
        }

        private static Mesh BuildBuilding(int type, bool detailed)
        {
            float seed = (type * 0.137f + 0.19f) % 1f;
            var rng = new System.Random(4100 + type * 77);
            Look look = type switch
            {
                0 => new Look { stone = new Color(0.46f, 0.47f, 0.49f), trim = new Color(0.50f, 0.52f, 0.55f), metal = new Color(0.13f, 0.14f, 0.16f), awning = new Color(0.12f, 0.24f, 0.34f) },
                1 => new Look { stone = new Color(0.34f, 0.34f, 0.36f), trim = new Color(0.40f, 0.41f, 0.43f), metal = new Color(0.10f, 0.10f, 0.11f), awning = new Color(0.45f, 0.12f, 0.12f) },
                2 => new Look { stone = new Color(0.66f, 0.66f, 0.65f), trim = new Color(0.62f, 0.65f, 0.68f), metal = new Color(0.30f, 0.32f, 0.35f), awning = new Color(0.16f, 0.32f, 0.26f) },
                3 => new Look { stone = new Color(0.40f, 0.42f, 0.45f), trim = new Color(0.46f, 0.49f, 0.53f), metal = new Color(0.14f, 0.16f, 0.19f), awning = new Color(0.16f, 0.18f, 0.22f) },
                4 => new Look { stone = new Color(0.70f, 0.64f, 0.54f), trim = new Color(0.76f, 0.71f, 0.62f), metal = new Color(0.24f, 0.18f, 0.13f), awning = new Color(0.42f, 0.16f, 0.12f) },
                5 => new Look { stone = new Color(0.60f, 0.58f, 0.55f), trim = new Color(0.74f, 0.73f, 0.70f), metal = new Color(0.18f, 0.18f, 0.19f), awning = new Color(0.68f, 0.48f, 0.20f) },
                6 => new Look { stone = new Color(0.62f, 0.57f, 0.50f), trim = new Color(0.70f, 0.66f, 0.58f), metal = new Color(0.12f, 0.12f, 0.12f), awning = new Color(0.14f, 0.32f, 0.20f) },
                _ => new Look { stone = new Color(0.52f, 0.55f, 0.58f), trim = new Color(0.60f, 0.64f, 0.68f), metal = new Color(0.20f, 0.23f, 0.27f), awning = new Color(0.14f, 0.30f, 0.44f) }
            };

            float[] tiers = type switch
            {
                0 => new[] { 3f, 1f }, 1 => new[] { 3f, 1f }, 2 => new[] { 4f }, 3 => new[] { 4f },
                4 => new[] { 3f, 1f }, 5 => new[] { 3f }, 6 => new[] { 2f, 1f }, _ => new[] { 3f, 1f }
            };
            float bodyTop = GroundFloor;
            foreach (float t in tiers) bodyTop += t * FourFloors;
            float total = bodyTop + 1.05f;
            float y1 = GroundFloor + tiers[0] * FourFloors;

            var mb = new BuildingMesh(total, seed);
            Color tint = Color.Lerp(new Color(0.94f, 0.96f, 1.00f), new Color(1.00f, 0.97f, 0.92f), seed);
            Vector2[] lot = Rect(LotWidth, LotDepth);
            StreetLevel(mb, lot, look, type, rng, detailed);

            switch (type)
            {
                case 0: // Round glass tower on a square base
                {
                    int sides = detailed ? 28 : 14;
                    mb.Roof(lot, GroundFloor, look.trim, detailed);
                    Vector2[] drum = Ellipse(10.0f, 9.2f, sides), top = Ellipse(7.8f, 7.2f, sides);
                    mb.Storeys(drum, GroundFloor, y1, Obsidian, tint, true);
                    mb.Roof(drum, y1, look.trim, detailed);
                    mb.Storeys(top, y1, bodyTop, Sapphire, tint, true);
                    mb.Roof(top, bodyTop, look.trim, detailed);
                    if (detailed)
                        for (float y = GroundFloor + FourFloors; y < y1 - 1f; y += FourFloors)
                            mb.Ledge(drum, y - 0.18f, y + 0.18f, 0.30f, Solid, look.trim, 0.4f);
                    RoofPlant(mb, 0f, 0f, bodyTop, 6f, look, rng, detailed, mast: true);
                    break;
                }
                case 1: // Cut-corner office block with a set-back top
                {
                    mb.Roof(lot, GroundFloor, look.trim, detailed);
                    const float cut = 1.84f;
                    Vector2[] body = Chamfered(7 * Bay + cut * 2f, 6 * Bay + cut * 2f, cut), top = Chamfered(5 * Bay + cut * 2f, 4 * Bay + cut * 2f, cut);
                    mb.Storeys(body, GroundFloor, y1, Basalt, tint, false);
                    mb.Roof(body, y1, look.trim, detailed);
                    mb.Storeys(top, y1, bodyTop, Obsidian, tint, false);
                    mb.Roof(top, bodyTop, look.trim, detailed);
                    Ledges(mb, body, GroundFloor, y1, look, detailed);
                    RoofPlant(mb, 0f, 0f, bodyTop, 8f, look, rng, detailed, mast: true);
                    break;
                }
                case 2: // Glass slab with vertical fins
                {
                    Vector2[] body = Rect(8 * Bay, 7 * Bay);
                    mb.Roof(lot, GroundFloor, look.trim, detailed);
                    mb.Storeys(body, GroundFloor, bodyTop, Sapphire, tint, false);
                    mb.Roof(body, bodyTop, look.trim, detailed);
                    if (detailed)
                        for (int s = 0; s < 4; s++)
                        {
                            Wall w = RingWall(body, s, 0f);
                            for (float u = 0f; u <= w.width + 0.1f; u += Bay * (s % 2 == 0 ? 2f : 7f / 3f))
                                mb.Block(w, u - 0.11f, u + 0.11f, GroundFloor, bodyTop, -0.05f, 0.60f, Solid, look.trim, 0.45f);
                        }
                    RoofPlant(mb, 2f, 1f, bodyTop, 9f, look, rng, detailed, mast: false);
                    break;
                }
                case 3: // Dark tower with a sloped glass crown
                {
                    Vector2[] body = Rect(8 * Bay, 7 * Bay);
                    mb.Roof(lot, GroundFloor, look.trim, detailed);
                    float shoulder = bodyTop - FourFloors;
                    mb.Storeys(body, GroundFloor, shoulder, Obsidian, tint, false);
                    Ledges(mb, body, GroundFloor, shoulder + 1f, look, detailed);
                    Crown(mb, body, shoulder, 3.4f, FourFloors, tint, look);
                    break;
                }
                case 4: // Stone offices in two wings
                {
                    Vector2[] wide = Rect(9 * Bay, 6 * Bay), core = Rect(5 * Bay, 8 * Bay);
                    mb.Roof(lot, GroundFloor, look.trim, detailed);
                    mb.Storeys(wide, GroundFloor, y1, Travertine, tint, false);
                    mb.Roof(wide, y1, look.trim, detailed);
                    mb.Storeys(core, GroundFloor, bodyTop, Travertine, tint, false);
                    mb.Roof(core, bodyTop, look.trim, detailed);
                    Ledges(mb, wide, GroundFloor, y1, look, detailed);
                    Ledges(mb, core, GroundFloor, bodyTop, look, detailed);
                    RoofPlant(mb, 0f, 2f, bodyTop, 7f, look, rng, detailed, mast: false);
                    break;
                }
                case 5: // Flats with balconies on every floor
                {
                    Vector2[] body = Rect(8 * Bay, 7 * Bay);
                    mb.Roof(lot, GroundFloor, look.trim, detailed);
                    mb.Storeys(body, GroundFloor, bodyTop, Concrete, tint, false);
                    mb.Roof(body, bodyTop, look.trim, detailed);
                    if (detailed) Balconies(mb, body, bodyTop, look);
                    else Ledges(mb, body, GroundFloor, bodyTop, look, true);
                    RoofPlant(mb, 3f, 0f, bodyTop, 7f, look, rng, detailed, mast: false);
                    break;
                }
                case 6: // Brick lofts, two heights, water tank
                {
                    Vector2[] low = Rect(5 * Bay, 8 * Bay, new Vector2(-2f * Bay, 0f)), high = Rect(4 * Bay, 8 * Bay, new Vector2(2.5f * Bay, 0f));
                    mb.Storeys(low, GroundFloor, y1, Brick, tint, false);
                    mb.Roof(low, y1, look.trim, detailed);
                    mb.Storeys(high, GroundFloor, bodyTop, Brick, tint, false);
                    mb.Roof(high, bodyTop, look.trim, detailed);
                    if (detailed)
                    {
                        mb.Ledge(low, y1 - 0.95f, y1 - 0.45f, 0.42f, Solid, look.trim);
                        mb.Ledge(high, bodyTop - 0.95f, bodyTop - 0.45f, 0.42f, Solid, look.trim);
                        WaterTank(mb, new Vector3(-2.4f * Bay, y1, 3f));
                    }
                    RoofPlant(mb, 2.5f * Bay, -2f, bodyTop, 5f, look, rng, detailed, mast: false);
                    break;
                }
                default: // Twin glass wings with a stepped roofline
                {
                    mb.Roof(lot, GroundFloor, look.trim, detailed);
                    Vector2[] front = Rect(8 * Bay, 4 * Bay, new Vector2(0f, -1.75f * Bay)), back = Rect(7 * Bay, 4 * Bay, new Vector2(0f, 1.75f * Bay));
                    mb.Storeys(front, GroundFloor, y1, Obsidian, tint, false);
                    mb.Roof(front, y1, look.trim, detailed);
                    mb.Storeys(back, GroundFloor, bodyTop, Sapphire, tint, false);
                    mb.Roof(back, bodyTop, look.trim, detailed);
                    Ledges(mb, front, GroundFloor, y1, look, detailed);
                    Ledges(mb, back, GroundFloor, bodyTop, look, detailed);
                    RoofPlant(mb, 0f, 1.75f * Bay, bodyTop, 6f, look, rng, detailed, mast: true);
                    break;
                }
            }
            return mb.ToMesh();
        }

        // Shops and a lobby on all four sides, since a building can face the road with any of them
        private static void StreetLevel(BuildingMesh mb, Vector2[] lot, Look look, int type, System.Random rng, bool detailed)
        {
            const int units = 5;
            const float back = -0.38f, glassTop = 3.35f, signLow = 3.45f, signHigh = 4.25f, wallTop = 4.45f;
            Color plinth = look.stone * 0.62f;
            for (int s = 0; s < 4; s++)
            {
                Wall w = RingWall(lot, s, 0f);
                float unit = w.width / units;
                int shopSign = rng.Next(0, 12), tower = 12 + (type + s) % 4;

                if (!detailed)
                {
                    mb.Panel(w, 0f, w.width, 0f, GroundFloor, 0f, Stone, look.stone);
                    for (int i = 0; i < units; i++)
                    {
                        float a = i * unit + 0.42f, b = (i + 1) * unit - 0.42f;
                        mb.Glass(w, a, b, i == 2 ? 0.05f : 0.5f, glassTop, 0.04f, i == 2 ? 60 : s * units + i);
                        mb.SignPanel(w, a, b, signLow, signHigh, 0.06f, i == 2 ? tower : (shopSign + i * 5) % 12);
                    }
                    continue;
                }

                for (int i = 0; i <= units; i++)
                {
                    float u = i * unit;
                    mb.Block(w, i == 0 ? -0.12f : u - 0.36f, i == units ? w.width + 0.12f : u + 0.36f, 0f, wallTop, back, 0.12f, Stone, look.stone);
                    mb.Block(w, i == 0 ? -0.18f : u - 0.42f, i == units ? w.width + 0.18f : u + 0.42f, 0f, 0.42f, back, 0.18f, Stone, plinth);
                }

                for (int i = 0; i < units; i++)
                {
                    float a = i * unit + 0.36f, b = (i + 1) * unit - 0.36f, mid = (a + b) * 0.5f;
                    bool entrance = i == 2;
                    // Lintel above the glass
                    mb.Block(w, a, b, glassTop, wallTop, back, 0.02f, Solid, look.metal, 0.4f);

                    if (entrance)
                    {
                        mb.Glass(w, a, b, 0.05f, glassTop, back, 60);
                        // Double door with side lights
                        float[] posts = { a, mid - 1.05f, mid, mid + 1.05f, b };
                        foreach (float p in posts)
                            mb.Block(w, p - 0.05f, p + 0.05f, 0.05f, glassTop, back, back + 0.12f, Solid, look.metal, 0.6f);
                        mb.Block(w, a, b, 2.42f, 2.54f, back, back + 0.12f, Solid, look.metal, 0.6f);
                        var steel = new Color(0.72f, 0.73f, 0.75f);
                        mb.Block(w, mid - 0.24f, mid - 0.19f, 0.85f, 1.55f, back + 0.10f, back + 0.20f, Solid, steel, 0.9f);
                        mb.Block(w, mid + 0.19f, mid + 0.24f, 0.85f, 1.55f, back + 0.10f, back + 0.20f, Solid, steel, 0.9f);
                        // Canopy with lit underside, name above, one low step
                        mb.Block(w, a - 0.25f, b + 0.25f, 3.42f, 3.66f, 0f, 1.85f, Solid, look.metal, 0.5f, Soffit);
                        mb.SignPanel(w, mid - 1.6f, mid + 1.6f, 3.72f, 4.42f, 0.14f, tower);
                        mb.Block(w, a, b, 0f, 0.10f, back, 0.75f, Stone, look.stone * 0.85f);
                    }
                    else
                    {
                        int room = s * units + i;
                        mb.Block(w, a, b, 0f, 0.50f, back, -0.06f, Stone, plinth);
                        mb.Glass(w, a, b, 0.50f, glassTop, back, room);
                        for (int k = 1; k < 3; k++)
                        {
                            float u = Mathf.Lerp(a, b, k / 3f);
                            mb.Block(w, u - 0.035f, u + 0.035f, 0.50f, glassTop, back, back + 0.09f, Solid, look.metal, 0.6f);
                        }
                        mb.Block(w, a, b, 2.66f, 2.74f, back, back + 0.09f, Solid, look.metal, 0.6f);
                        mb.SignPanel(w, a + 0.05f, b - 0.05f, signLow, signHigh, 0.05f, (shopSign + i * 5) % 12);
                        if ((i + s + type) % 2 == 0) Awning(mb, w, a, b, look.awning);
                    }
                }
                // Cornice that closes the street level
                mb.Block(w, -0.30f, w.width + 0.30f, wallTop, GroundFloor, back, 0.30f, Stone, look.trim);
            }
        }

        private static void Awning(BuildingMesh mb, in Wall w, float a, float b, Color col)
        {
            const float top = 3.36f, low = 2.78f, reach = 1.25f, drop = 0.24f;
            const int stripes = 6;
            Color light = Color.Lerp(col, new Color(0.92f, 0.90f, 0.85f), 0.85f);
            var s = new Vector2(0.1f, 0f);
            for (int i = 0; i < stripes; i++)
            {
                float u0 = Mathf.Lerp(a, b, i / (float)stripes), u1 = Mathf.Lerp(a, b, (i + 1) / (float)stripes);
                Color c = i % 2 == 0 ? col : light;
                mb.Quad(w.At(u0, low, reach), w.At(u0, top, 0.02f), w.At(u1, top, 0.02f), w.At(u1, low, reach), Solid, c, s, s, s, s);
                mb.Quad(w.At(u0, low - drop, reach), w.At(u0, low, reach), w.At(u1, low, reach), w.At(u1, low - drop, reach), Solid, c, s, s, s, s);
            }
            mb.Quad(w.At(a, top, 0.02f), w.At(a, low, reach), w.At(b, low, reach), w.At(b, top, 0.02f), Solid, col * 0.6f, s, s, s, s);
        }

        private static void Ledges(BuildingMesh mb, Vector2[] ring, float y0, float y1, Look look, bool detailed)
        {
            if (!detailed) return;
            for (float y = y0 + FourFloors; y < y1 - 1f; y += FourFloors)
                mb.Ledge(ring, y - 0.22f, y + 0.22f, 0.28f, Solid, look.trim, 0.25f);
        }

        private static void Balconies(BuildingMesh mb, Vector2[] ring, float top, Look look)
        {
            var rail = new Color(0.34f, 0.40f, 0.43f);
            for (int s = 0; s < 4; s++)
            {
                Wall w = RingWall(ring, s, 0f);
                int bays = Mathf.RoundToInt(w.width / Bay);
                for (float y = GroundFloor + 3.4f; y < top - 1f; y += 3.4f)
                    for (int side = 0; side < 2; side++)
                    {
                        float u0 = side == 0 ? 0.25f : (bays - 3) * Bay + 0.1f, u1 = u0 + 3f * Bay - 0.35f;
                        mb.Block(w, u0, u1, y - 0.02f, y + 0.20f, 0f, 1.35f, Solid, look.trim, 0.15f);
                        mb.Panel(w, u0, u1, y + 0.20f, y + 1.15f, 1.33f, Solid, rail, 0.85f);
                        mb.Block(w, u0, u1, y + 1.15f, y + 1.22f, 1.26f, 1.36f, Solid, look.metal, 0.6f);
                    }
            }
        }

        private static void Crown(BuildingMesh mb, Vector2[] ring, float y, float low, float high, Color tint, Look look)
        {
            Vector3 P(int i, float h) => new Vector3(ring[i].x, y + h, ring[i].y);
            float[] h = { low, high, high, low }; // rises from -x to +x
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                float bays = Mathf.Round((ring[j] - ring[i]).magnitude / Bay) / 4f, v = (y - GroundFloor) / FourFloors;
                mb.Quad(P(i, 0f), P(i, h[i]), P(j, h[j]), P(j, 0f), Obsidian, tint,
                    new Vector2(0f, v), new Vector2(0f, v + h[i] / FourFloors), new Vector2(bays, v + h[j] / FourFloors), new Vector2(bays, v));
            }
            var s = new Vector2(0.75f, 0f);
            mb.Quad(P(0, low), P(3, low), P(2, high), P(1, high), Solid, look.trim * 0.55f, s, s, s, s);
        }

        // Plant room, cooling units and a mast, so the roofs are not bare from the flyover or the bridge
        private static void RoofPlant(BuildingMesh mb, float x, float z, float y, float room, Look look, System.Random rng, bool detailed, bool mast)
        {
            var grey = new Color(0.62f, 0.63f, 0.64f);
            mb.Box(new Vector3(x, y, z), new Vector3(room * 0.62f, 2.7f, room * 0.45f), Solid, look.trim * 0.92f);
            if (!detailed) return;
            for (int i = 0; i < 3; i++)
            {
                float ux = x + (i - 1) * room * 0.36f, uz = z - room * 0.45f + (float)rng.NextDouble() * 0.4f;
                mb.Box(new Vector3(ux, y + 0.15f, uz), new Vector3(1.5f, 1.1f, 1.1f), Solid, grey, 0.35f);
                mb.Box(new Vector3(ux, y + 1.25f, uz), new Vector3(0.8f, 0.12f, 0.8f), Solid, grey * 0.35f, 0.2f);
            }
            if (mast)
            {
                mb.Box(new Vector3(x, y + 2.7f, z), new Vector3(0.28f, 5.0f, 0.28f), Solid, grey, 0.5f);
                mb.Box(new Vector3(x, y + 7.7f, z), new Vector3(0.12f, 4.0f, 0.12f), Solid, grey, 0.5f);
            }
        }

        private static void WaterTank(BuildingMesh mb, Vector3 p)
        {
            var wood = new Color(0.36f, 0.25f, 0.17f);
            foreach (Vector2 leg in Rect(2.0f, 2.0f, new Vector2(p.x, p.z)))
                mb.Box(new Vector3(leg.x, p.y, leg.y), new Vector3(0.18f, 2.2f, 0.18f), Solid, new Color(0.2f, 0.2f, 0.21f));
            Vector2[] ring = Ellipse(1.7f, 1.7f, 12, new Vector2(p.x, p.z));
            for (int i = 0; i < ring.Length; i++)
            {
                Wall w = RingWall(ring, i, p.y + 2.2f);
                mb.Panel(w, 0f, w.width, 0f, 2.6f, 0f, Solid, wood * (i % 2 == 0 ? 1f : 0.88f), 0.08f);
            }
            mb.Cap(ring, p.y + 4.8f, Solid, wood * 0.7f);
        }

        // =====================================================================================================
        // Ground
        // =====================================================================================================

        private sealed class SurfaceMesh
        {
            private readonly List<Vector3> verts = new List<Vector3>(), norms = new List<Vector3>();
            private readonly List<Vector2> uvs = new List<Vector2>();
            private readonly List<Color> colors = new List<Color>();
            private readonly List<int>[] tris;

            public SurfaceMesh(int subMeshes)
            {
                tris = new List<int>[subMeshes];
                for (int i = 0; i < subMeshes; i++) tris[i] = new List<int>();
            }

            /// <summary>Corners clockwise as seen from the front.</summary>
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 uv, Color col, int sub = 0)
            {
                Vector3 n = Vector3.Cross(b - a, d - a).normalized;
                Quad(a, b, c, d, n, n, n, n, uv, col, sub);
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Vector2 uv, Color col, int sub = 0)
            {
                int i = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                norms.Add(na); norms.Add(nb); norms.Add(nc); norms.Add(nd);
                for (int k = 0; k < 4; k++) { uvs.Add(uv); colors.Add(col); }
                tris[sub].Add(i); tris[sub].Add(i + 1); tris[sub].Add(i + 2);
                tris[sub].Add(i); tris[sub].Add(i + 2); tris[sub].Add(i + 3);
            }

            public void Flat(float x0, float x1, float z0, float z1, float y, Vector2 uv, int sub) =>
                Quad(new Vector3(x0, y, z0), new Vector3(x0, y, z1), new Vector3(x1, y, z1), new Vector3(x1, y, z0), uv, Color.white, sub);

            /// <summary>Axis-aligned box turned by yaw around its base centre. The underside is left out when it stands on the ground.</summary>
            public void Box(Vector3 p, Vector3 size, float yaw, Color col, Vector2 uv, int sub = 0)
            {
                Quaternion q = Quaternion.Euler(0f, yaw, 0f);
                Vector3 h = size * 0.5f;
                Vector3 C(float x, float y, float z) => p + q * new Vector3(x * h.x, y * size.y, z * h.z);
                Quad(C(-1, 0, -1), C(-1, 1, -1), C(1, 1, -1), C(1, 0, -1), uv, col, sub);
                Quad(C(1, 0, 1), C(1, 1, 1), C(-1, 1, 1), C(-1, 0, 1), uv, col, sub);
                Quad(C(-1, 0, 1), C(-1, 1, 1), C(-1, 1, -1), C(-1, 0, -1), uv, col, sub);
                Quad(C(1, 0, -1), C(1, 1, -1), C(1, 1, 1), C(1, 0, 1), uv, col, sub);
                Quad(C(-1, 1, -1), C(-1, 1, 1), C(1, 1, 1), C(1, 1, -1), uv, col, sub);
                if (p.y > 0.2f) Quad(C(-1, 0, 1), C(-1, 0, -1), C(1, 0, -1), C(1, 0, 1), uv, col, sub);
            }

            /// <summary>Smooth-sided tube or cone from a to b.</summary>
            public void Tube(Vector3 a, Vector3 b, float ra, float rb, int sides, Color col, Vector2 uv, bool capEnd = true)
            {
                Vector3 axis = (b - a).normalized;
                Vector3 x = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.forward : Vector3.up).normalized, z = Vector3.Cross(x, axis);
                float lean = (ra - rb) / Mathf.Max(0.001f, (b - a).magnitude);
                for (int i = 0; i < sides; i++)
                {
                    float t0 = i / (float)sides * Mathf.PI * 2f, t1 = (i + 1) / (float)sides * Mathf.PI * 2f;
                    Vector3 d0 = x * Mathf.Cos(t0) + z * Mathf.Sin(t0), d1 = x * Mathf.Cos(t1) + z * Mathf.Sin(t1);
                    Vector3 n0 = (d0 + axis * lean).normalized, n1 = (d1 + axis * lean).normalized;
                    Face(a + d0 * ra, b + d0 * rb, b + d1 * rb, a + d1 * ra, n0, n0, n1, n1, uv, col);
                    if (capEnd && rb > 0.001f) Face(b, b + d1 * rb, b + d0 * rb, b, axis, axis, axis, axis, uv, col);
                }
            }

            public void Ball(Vector3 c, float r, int sides, Color col, Vector2 uv)
            {
                int rings = Mathf.Max(3, sides / 2);
                Vector3 D(int i, int j)
                {
                    float a = j / (float)sides * Mathf.PI * 2f, e = (i / (float)rings - 0.5f) * Mathf.PI;
                    return new Vector3(Mathf.Cos(a) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Sin(a) * Mathf.Cos(e));
                }
                for (int i = 0; i < rings; i++)
                    for (int j = 0; j < sides; j++)
                    {
                        Vector3 p = D(i, j), q = D(i + 1, j), s = D(i + 1, j + 1), t = D(i, j + 1);
                        Face(c + p * r, c + q * r, c + s * r, c + t * r, p, q, s, t, uv, col);
                    }
            }

            // Winds the quad to match its normals, whichever way round the corners came
            private void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Vector2 uv, Color col)
            {
                Vector3 g = Vector3.Cross(b - a, c - a) + Vector3.Cross(c - a, d - a);
                if (Vector3.Dot(g, na + nb + nc + nd) >= 0f) Quad(a, b, c, d, na, nb, nc, nd, uv, col);
                else Quad(d, c, b, a, nd, nc, nb, na, uv, col);
            }

            public Mesh ToMesh()
            {
                var m = new Mesh();
                if (verts.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(verts);
                m.SetNormals(norms);
                m.SetUVs(0, uvs);
                m.SetColors(colors);
                m.subMeshCount = tris.Length;
                for (int i = 0; i < tris.Length; i++) m.SetTriangles(tris[i], i);
                m.RecalculateBounds();
                return m;
            }
        }

        private const float ChunkLength = 120f;
        private const float StreetZ0 = 55f, StreetZ1 = 65f; // the side street crosses every chunk in the middle
        private const float Avenue1In = 56f, Avenue1Out = 66f, Avenue2In = 129f, Avenue2Out = 139f;
        private const float PathOuter = 25.2f, PromenadeInner = 61f;

        // Submesh 0 = planted verge, 1 = everything paved
        private static Mesh BuildGround()
        {
            var g = new SurfaceMesh(2);
            const float y = HorizonTerrainField.CityGroundY, road = 0.03f, sea = -3.6f;
            const float verge0 = HorizonTerrainField.CityVergeInner, verge1 = HorizonTerrainField.CityVergeOuter;
            const float leftEdge = HorizonTerrainField.CityLeftEdge, quay = HorizonTerrainField.CitySeawall;
            var grass = new Color(0.92f, 0.96f, 0.88f, 0f);
            Vector2 Zone(int z, float centre = 0f) => new Vector2(z, centre);

            foreach (float side in new[] { -1f, 1f })
            {
                void Strip(float a0, float a1, float z0, float z1, float h, Vector2 zone) =>
                    g.Flat(Mathf.Min(side * a0, side * a1), Mathf.Max(side * a0, side * a1), z0, z1, h, zone, 1);
                // Upright face along z. facing = +1 looks towards +x
                void FaceX(float x, float z0, float z1, float y0, float y1, float facing, int zone)
                {
                    var a = new Vector3(x, y0, z0); var b = new Vector3(x, y1, z0); var c = new Vector3(x, y1, z1); var d = new Vector3(x, y0, z1);
                    if (facing > 0f) g.Quad(a, b, c, d, Zone(zone), Color.white, 1); else g.Quad(d, c, b, a, Zone(zone), Color.white, 1);
                }
                // Upright face along x. facing = -1 looks towards -z
                void FaceZ(float a0, float a1, float z, float y0, float y1, float facing, int zone)
                {
                    float x0 = Mathf.Min(side * a0, side * a1), x1 = Mathf.Max(side * a0, side * a1);
                    var a = new Vector3(x0, y0, z); var b = new Vector3(x0, y1, z); var c = new Vector3(x1, y1, z); var d = new Vector3(x1, y0, z);
                    if (facing < 0f) g.Quad(a, b, c, d, Zone(zone), Color.white, 1); else g.Quad(d, c, b, a, Zone(zone), Color.white, 1);
                }

                // Gutter, planted verge, kerb, footpath
                Strip(12.35f, verge0 + 0.15f, 0f, ChunkLength, 0f, Zone(Kerb));
                const int across = 6, along = 12;
                for (int iz = 0; iz < along; iz++)
                    for (int ix = 0; ix < across; ix++)
                    {
                        float a0 = Mathf.Lerp(verge0, verge1, ix / (float)across), a1 = Mathf.Lerp(verge0, verge1, (ix + 1) / (float)across);
                        float z0 = iz * ChunkLength / along, z1 = z0 + ChunkLength / along;
                        float h0 = HorizonTerrainField.CityVergeHeight(a0), h1 = HorizonTerrainField.CityVergeHeight(a1);
                        Vector3 n = new Vector3(-(h1 - h0) / (a1 - a0) * side, 1f, 0f).normalized;
                        Vector3 p0 = new Vector3(side * a0, h0, z0), p1 = new Vector3(side * a0, h0, z1), p2 = new Vector3(side * a1, h1, z1), p3 = new Vector3(side * a1, h1, z0);
                        if (side > 0f) g.Quad(p0, p1, p2, p3, n, n, n, n, Vector2.zero, grass, 0);
                        else g.Quad(p3, p2, p1, p0, n, n, n, n, Vector2.zero, grass, 0);
                    }
                Strip(verge1 - 0.05f, verge1 + 0.25f, 0f, ChunkLength, y + 0.08f, Zone(Kerb));
                FaceX(side * (verge1 - 0.05f), 0f, ChunkLength, 0f, y + 0.08f, -side, Kerb);
                FaceX(side * (verge1 + 0.25f), 0f, ChunkLength, y, y + 0.08f, side, Kerb);
                Strip(verge1 + 0.25f, PathOuter, 0f, ChunkLength, y, Zone(Footpath));

                // Building plots split by the side street and the avenues behind
                float outer = side < 0f ? leftEdge : quay;
                float[] plots = side < 0f ? new[] { PathOuter, Avenue1In, Avenue1Out, Avenue2In, Avenue2Out, leftEdge } : new[] { PathOuter, PromenadeInner };
                for (int i = 0; i < plots.Length; i += 2)
                {
                    Strip(plots[i], plots[i + 1], 0f, StreetZ0, y, Zone(Plaza));
                    Strip(plots[i], plots[i + 1], StreetZ1, ChunkLength, y, Zone(Plaza));
                    float crossing = side < 0f ? (i == 0 ? -Avenue1In + 2.4f : i == 2 ? -Avenue1Out - 2.4f : -Avenue2Out - 2.4f) : 1000f;
                    Strip(plots[i], plots[i + 1], StreetZ0, StreetZ1, road, Zone(SideStreet, crossing));
                    foreach (float z in new[] { StreetZ0, StreetZ1 })
                    {
                        bool near = z == StreetZ0;
                        FaceZ(plots[i], plots[i + 1], z, road, y + 0.02f, near ? 1f : -1f, Kerb);
                        Strip(plots[i], plots[i + 1], near ? z - 0.25f : z, near ? z : z + 0.25f, y + 0.02f, Zone(Kerb));
                    }
                }
                // Kerb where the side street stops at the footpath, and on the right at the promenade
                FaceX(side * PathOuter, StreetZ0, StreetZ1, road, y, side, Kerb);

                if (side < 0f)
                {
                    foreach (Vector2 av in new[] { new Vector2(Avenue1In, Avenue1Out), new Vector2(Avenue2In, Avenue2Out) })
                    {
                        float centre = -(av.x + av.y) * 0.5f;
                        Strip(av.x, av.y, 0f, StreetZ0, road, Zone(Avenue, centre));
                        Strip(av.x, av.y, StreetZ1, ChunkLength, road, Zone(Avenue, centre));
                        Strip(av.x, av.y, StreetZ0, StreetZ1, road, Zone(Junction));
                        foreach (Vector2 span in new[] { new Vector2(0f, StreetZ0), new Vector2(StreetZ1, ChunkLength) })
                        {
                            FaceX(-av.x, span.x, span.y, road, y + 0.02f, -1f, Kerb);
                            FaceX(-av.y, span.x, span.y, road, y + 0.02f, 1f, Kerb);
                            Strip(av.x - 0.25f, av.x, span.x, span.y, y + 0.02f, Zone(Kerb));
                            Strip(av.y, av.y + 0.25f, span.x, span.y, y + 0.02f, Zone(Kerb));
                        }
                    }
                    FaceX(-leftEdge, 0f, ChunkLength, sea, y, -1f, Kerb);
                }
                else
                {
                    FaceX(PromenadeInner, StreetZ0, StreetZ1, road, y, -1f, Kerb);
                    Strip(PromenadeInner, quay - 0.5f, 0f, ChunkLength, y, Zone(Promenade));
                    // Quay wall with a coping stone
                    Strip(quay - 0.5f, quay + 0.12f, 0f, ChunkLength, y + 0.16f, Zone(Kerb));
                    FaceX(quay - 0.5f, 0f, ChunkLength, y, y + 0.16f, -1f, Kerb);
                    FaceX(quay + 0.12f, 0f, ChunkLength, y - 0.2f, y + 0.16f, 1f, Kerb);
                    FaceX(quay, 0f, ChunkLength, sea, y, 1f, Kerb);
                }
                // End walls, seen from the bridge
                FaceZ(12.35f, outer, 0f, sea, -0.05f, -1f, Kerb);
                FaceZ(12.35f, outer, ChunkLength, sea, -0.05f, 1f, Kerb);
            }
            return g.ToMesh();
        }

        // =====================================================================================================
        // Street furniture. uv = (smoothness, night glow)
        // =====================================================================================================

        private static readonly Color Iron = new Color(0.10f, 0.11f, 0.12f), Steel = new Color(0.58f, 0.60f, 0.62f), Timber = new Color(0.42f, 0.27f, 0.16f);
        private static readonly Vector2 Matt = new Vector2(0.08f, 0f), Satin = new Vector2(0.35f, 0f), Gloss = new Vector2(0.75f, 0f), Lit = new Vector2(0.4f, 1f);

        // One side of the road, built for x < 0. The other side uses the same mesh turned by 180 degrees,
        // so everything the ground shader or the planters rely on sits symmetrically around z = 60.
        private static Mesh BuildStreetProps(int variant)
        {
            var m = new SurfaceMesh(1);
            const float y = HorizonTerrainField.CityGroundY;
            for (int i = 0; i < 6; i++) FootpathLamp(m, new Vector3(-19.0f, y, 10f + i * 20f), 1f);
            foreach (float z in new[] { 25f, 45f, 75f, 95f }) Planter(m, new Vector3(-19.4f, y, z), 0f);
            foreach (float z in variant == 0 ? new[] { 20f, 82f } : new[] { 40f, 100f })
            {
                Bench(m, new Vector3(-19.4f, y, z), 90f);
                Bin(m, new Vector3(-19.3f, y, z + 1.6f));
            }
            for (int i = 0; i < 6; i++) Bollard(m, new Vector3(-24.9f, y, StreetZ0 + 1f + i * 1.6f));

            if (variant == 0)
            {
                Kiosk(m, new Vector3(-20.1f, y, 34f), new Color(0.12f, 0.30f, 0.22f));
                Hydrant(m, new Vector3(-18.9f, y, 52f));
                for (int i = 0; i < 3; i++) CafeTable(m, new Vector3(-24.2f, y, 88f + i * 3.4f), i % 2 == 0 ? new Color(0.62f, 0.16f, 0.13f) : new Color(0.86f, 0.82f, 0.72f));
                ParkingSign(m, new Vector3(-19.0f, y, 66.5f));
                Cabinet(m, new Vector3(-19.2f, y, 107f));
            }
            else
            {
                BikeRack(m, new Vector3(-19.6f, y, 34f));
                AdPillar(m, new Vector3(-19.7f, y, 86f), new Color(0.16f, 0.44f, 0.62f));
                Hydrant(m, new Vector3(-18.9f, y, 68f));
                for (int i = 0; i < 2; i++) CafeTable(m, new Vector3(-24.2f, y, 14f + i * 3.4f), new Color(0.15f, 0.34f, 0.46f));
                ParkingSign(m, new Vector3(-19.0f, y, 53.5f));
                Cabinet(m, new Vector3(-19.2f, y, 12.5f));
            }
            return m.ToMesh();
        }

        private static Mesh BuildPromenadeProps()
        {
            var m = new SurfaceMesh(1);
            const float y = HorizonTerrainField.CityGroundY;
            const float rail = HorizonTerrainField.CitySeawall - 0.2f;
            // Sea railing
            for (int i = 0; i < 40; i++)
                m.Box(new Vector3(rail, y + 0.16f, 1.5f + i * 3f), new Vector3(0.09f, 1.0f, 0.09f), 0f, Steel, Satin);
            foreach (float h in new[] { 0.35f, 0.60f, 0.85f })
                m.Box(new Vector3(rail, y + 0.16f + h, 60f), new Vector3(0.035f, 0.035f, ChunkLength), 0f, Steel, Satin);
            m.Box(new Vector3(rail, y + 1.14f, 60f), new Vector3(0.14f, 0.07f, ChunkLength), 0f, Timber, Satin);

            for (int i = 0; i < 6; i++) FootpathLamp(m, new Vector3(74.6f, y, 10f + i * 20f), -1f);
            foreach (float z in new[] { 20f, 50f, 70f, 100f }) Bench(m, new Vector3(73.6f, y, z), 90f);
            foreach (float z in new[] { 22f, 72f }) Bin(m, new Vector3(73.6f, y, z));
            foreach (float z in new[] { 30f, 60f, 90f }) Planter(m, new Vector3(66.5f, y, z), 0f);
            Kiosk(m, new Vector3(64.4f, y, 82f), new Color(0.16f, 0.34f, 0.48f));
            for (int i = 0; i < 3; i++) CafeTable(m, new Vector3(68f, y, 78f + i * 3.6f), new Color(0.88f, 0.84f, 0.74f));
            return m.ToMesh();
        }

        // reach = direction in x of the two lanterns' arm
        private static void FootpathLamp(SurfaceMesh m, Vector3 p, float reach)
        {
            m.Tube(p, p + Vector3.up * 0.55f, 0.13f, 0.10f, 8, Iron, Satin, false);
            m.Tube(p + Vector3.up * 0.55f, p + Vector3.up * 4.1f, 0.055f, 0.045f, 6, Iron, Satin, false);
            m.Box(p + new Vector3(0f, 3.95f, 0f), new Vector3(0.05f, 0.05f, 1.1f), 0f, Iron, Satin);
            foreach (float s in new[] { -0.5f, 0.5f })
            {
                Vector3 c = p + new Vector3(0.02f * reach, 4.16f, s);
                m.Tube(c, c + Vector3.up * 0.42f, 0.10f, 0.16f, 8, new Color(1f, 0.88f, 0.66f), Lit, false);
                m.Tube(c + Vector3.up * 0.42f, c + Vector3.up * 0.56f, 0.20f, 0.03f, 8, Iron, Satin);
            }
        }

        private static void Bench(SurfaceMesh m, Vector3 p, float yaw)
        {
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            for (int i = 0; i < 4; i++) m.Box(p + q * new Vector3(0f, 0.43f, -0.21f + i * 0.13f), new Vector3(1.9f, 0.045f, 0.10f), yaw, Timber, Matt);
            for (int i = 0; i < 3; i++) m.Box(p + q * new Vector3(0f, 0.58f + i * 0.14f, 0.27f + i * 0.03f), new Vector3(1.9f, 0.10f, 0.04f), yaw, Timber, Matt);
            foreach (float s in new[] { -0.78f, 0.78f })
            {
                m.Box(p + q * new Vector3(s, 0f, -0.16f), new Vector3(0.06f, 0.43f, 0.06f), yaw, Iron, Satin);
                m.Box(p + q * new Vector3(s, 0f, 0.26f), new Vector3(0.06f, 0.95f, 0.06f), yaw, Iron, Satin);
                m.Box(p + q * new Vector3(s, 0.62f, 0.02f), new Vector3(0.06f, 0.05f, 0.50f), yaw, Iron, Satin);
            }
        }

        private static void Bin(SurfaceMesh m, Vector3 p)
        {
            m.Tube(p, p + Vector3.up * 0.86f, 0.24f, 0.27f, 10, new Color(0.16f, 0.27f, 0.21f), Satin);
            m.Tube(p + Vector3.up * 0.86f, p + Vector3.up * 1.0f, 0.30f, 0.16f, 10, Iron, Satin);
        }

        private static void Planter(SurfaceMesh m, Vector3 p, float yaw)
        {
            var stone = new Color(0.60f, 0.59f, 0.56f);
            m.Box(p, new Vector3(0.95f, 0.52f, 2.4f), yaw, stone, Matt);
            m.Box(p + Vector3.up * 0.52f, new Vector3(1.05f, 0.08f, 2.5f), yaw, stone * 1.08f, Matt);
            m.Box(p + Vector3.up * 0.60f, new Vector3(0.80f, 0.02f, 2.25f), yaw, new Color(0.17f, 0.12f, 0.08f), Matt);
        }

        private static void Bollard(SurfaceMesh m, Vector3 p)
        {
            m.Tube(p, p + Vector3.up * 0.88f, 0.075f, 0.07f, 8, Steel, Gloss);
            m.Tube(p + Vector3.up * 0.70f, p + Vector3.up * 0.78f, 0.082f, 0.082f, 8, new Color(0.95f, 0.95f, 0.92f), Lit * 0.4f, false);
        }

        private static void Hydrant(SurfaceMesh m, Vector3 p)
        {
            var red = new Color(0.66f, 0.10f, 0.07f);
            m.Tube(p, p + Vector3.up * 0.08f, 0.19f, 0.19f, 10, red, Satin);
            m.Tube(p + Vector3.up * 0.08f, p + Vector3.up * 0.62f, 0.12f, 0.12f, 10, red, Satin, false);
            m.Tube(p + Vector3.up * 0.62f, p + Vector3.up * 0.80f, 0.15f, 0.04f, 10, red, Satin);
            m.Tube(p + new Vector3(-0.20f, 0.46f, 0f), p + new Vector3(0.20f, 0.46f, 0f), 0.065f, 0.065f, 8, red * 0.85f, Satin);
            m.Tube(p + new Vector3(0f, 0.46f, 0f), p + new Vector3(0f, 0.46f, -0.21f), 0.075f, 0.075f, 8, red * 0.85f, Satin);
        }

        private static void Kiosk(SurfaceMesh m, Vector3 p, Color col)
        {
            m.Box(p, new Vector3(1.9f, 1.0f, 2.9f), 0f, col, Satin);
            m.Box(p + Vector3.up * 1.0f, new Vector3(1.7f, 1.25f, 2.7f), 0f, new Color(0.96f, 0.82f, 0.58f), new Vector2(0.5f, 0.55f));
            foreach (float sx in new[] { -0.9f, 0.9f })
                foreach (float sz in new[] { -1.4f, 0f, 1.4f })
                    m.Box(p + new Vector3(sx, 1.0f, sz), new Vector3(0.10f, 1.25f, 0.10f), 0f, col * 0.8f, Satin);
            m.Box(p + Vector3.up * 0.98f, new Vector3(2.2f, 0.06f, 3.0f), 0f, Steel, Satin);
            m.Box(p + Vector3.up * 2.25f, new Vector3(2.7f, 0.12f, 3.7f), 0f, col * 0.75f, Satin);
            m.Box(p + Vector3.up * 2.37f, new Vector3(1.8f, 0.38f, 2.8f), 0f, col, Satin);
        }

        private static void CafeTable(SurfaceMesh m, Vector3 p, Color shade)
        {
            m.Tube(p, p + Vector3.up * 2.35f, 0.025f, 0.025f, 6, Steel, Satin, false);
            m.Tube(p + Vector3.up * 0.72f, p + Vector3.up * 0.76f, 0.40f, 0.40f, 12, new Color(0.80f, 0.78f, 0.74f), Satin);
            m.Tube(p + Vector3.up * 2.02f, p + Vector3.up * 2.45f, 1.30f, 0.03f, 8, shade, Matt);
            m.Tube(p + Vector3.up * 1.90f, p + Vector3.up * 2.02f, 1.30f, 1.30f, 8, shade * 0.85f, Matt, false);
            for (int i = 0; i < 3; i++)
            {
                float a = i * 120f + 30f;
                Vector3 c = p + Quaternion.Euler(0f, a, 0f) * new Vector3(0f, 0f, 0.80f);
                m.Box(c + Vector3.up * 0.42f, new Vector3(0.40f, 0.04f, 0.40f), a, Timber, Matt);
                m.Box(c + Quaternion.Euler(0f, a, 0f) * new Vector3(0f, 0.46f, 0.19f), new Vector3(0.40f, 0.40f, 0.03f), a, Timber, Matt);
                foreach (float s in new[] { -0.17f, 0.17f })
                    m.Box(c + Quaternion.Euler(0f, a, 0f) * new Vector3(s, 0f, 0f), new Vector3(0.03f, 0.42f, 0.34f), a, Iron, Satin);
            }
        }

        private static void ParkingSign(SurfaceMesh m, Vector3 p)
        {
            m.Tube(p, p + Vector3.up * 2.7f, 0.035f, 0.035f, 6, Steel, Satin);
            m.Box(p + Vector3.up * 2.05f, new Vector3(0.5f, 0.5f, 0.04f), 0f, new Color(0.05f, 0.22f, 0.56f), Satin);
            foreach (float face in new[] { -1f, 1f }) // the P reads correctly from both directions
            {
                float x = -face, z = face * 0.045f;
                m.Box(p + new Vector3(-0.07f * x, 2.13f, z), new Vector3(0.06f, 0.34f, 0.02f), 0f, Color.white, Matt);
                m.Box(p + new Vector3(0.02f * x, 2.41f, z), new Vector3(0.18f, 0.06f, 0.02f), 0f, Color.white, Matt);
                m.Box(p + new Vector3(0.02f * x, 2.27f, z), new Vector3(0.18f, 0.06f, 0.02f), 0f, Color.white, Matt);
                m.Box(p + new Vector3(0.10f * x, 2.29f, z), new Vector3(0.06f, 0.16f, 0.02f), 0f, Color.white, Matt);
            }
        }

        private static void Cabinet(SurfaceMesh m, Vector3 p)
        {
            var c = new Color(0.40f, 0.45f, 0.42f);
            m.Box(p, new Vector3(0.45f, 1.15f, 1.0f), 0f, c, Satin);
            m.Box(p + Vector3.up * 1.15f, new Vector3(0.52f, 0.05f, 1.08f), 0f, c * 0.8f, Satin);
            m.Box(p + Vector3.up * 0.1f, new Vector3(0.47f, 0.95f, 0.02f), 0f, c * 0.5f, Matt);
        }

        private static void BikeRack(SurfaceMesh m, Vector3 p)
        {
            for (int i = 0; i < 5; i++)
            {
                Vector3 c = p + Vector3.forward * (i * 0.85f);
                foreach (float s in new[] { -0.36f, 0.36f }) m.Tube(c + new Vector3(s, 0f, 0f), c + new Vector3(s, 0.78f, 0f), 0.03f, 0.03f, 6, Steel, Gloss, false);
                m.Tube(c + new Vector3(-0.38f, 0.78f, 0f), c + new Vector3(0.38f, 0.78f, 0f), 0.03f, 0.03f, 6, Steel, Gloss);
            }
        }

        private static void AdPillar(SurfaceMesh m, Vector3 p, Color poster)
        {
            m.Box(p, new Vector3(0.35f, 0.45f, 1.35f), 0f, Iron, Satin);
            m.Box(p + Vector3.up * 0.45f, new Vector3(0.26f, 2.0f, 1.30f), 0f, Iron, Satin);
            m.Box(p + Vector3.up * 0.55f, new Vector3(0.28f, 1.80f, 1.14f), 0f, poster, new Vector2(0.8f, 0.6f));
            m.Box(p + Vector3.up * 1.55f, new Vector3(0.30f, 0.42f, 0.90f), 0f, new Color(0.95f, 0.93f, 0.88f), new Vector2(0.6f, 0.5f));
            m.Box(p + Vector3.up * 2.45f, new Vector3(0.32f, 0.10f, 1.38f), 0f, Iron, Satin);
        }

        // =====================================================================================================
        // Assets
        // =====================================================================================================

        public static Material GroundMaterial()
        {
            Material m = LoadMaterial("Mat_Env_UrbanApron", "EndlessCarDriving/URP_CityUrbanGround");
            m.SetTexture("_PaveTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/T_SidewalkConcrete_Albedo.png"));
            m.SetColor("_AsphaltTint", new Color(0.27f, 0.275f, 0.285f));
            EditorUtility.SetDirty(m);
            return m;
        }

        private static Material LoadMaterial(string name, string shader)
        {
            string path = $"{MatDir}/{name}.mat";
            Shader s = Shader.Find(shader);
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(s);
                AssetDatabase.CreateAsset(m, path);
            }
            else if (m.shader != s) m.shader = s;
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        // Refills an existing asset in place, so whatever points at it keeps its reference
        private static Mesh Save(Mesh built, string name)
        {
            string path = $"{MeshDir}/{name}.asset";
            built.name = name;
            var asset = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (asset == null)
            {
                AssetDatabase.CreateAsset(built, path);
                return built;
            }

            asset.Clear();
            asset.indexFormat = built.indexFormat;
            asset.vertices = built.vertices;
            asset.normals = built.normals;
            asset.tangents = built.tangents;
            asset.colors = built.colors;
            var uv = new List<Vector2>();
            for (int ch = 0; ch < 3; ch++)
            {
                built.GetUVs(ch, uv);
                if (uv.Count > 0) asset.SetUVs(ch, uv);
            }
            asset.subMeshCount = built.subMeshCount;
            for (int i = 0; i < built.subMeshCount; i++) asset.SetTriangles(built.GetTriangles(i), i);
            asset.RecalculateBounds();
            asset.UploadMeshData(false);
            EditorUtility.SetDirty(asset);
            Object.DestroyImmediate(built);
            return asset;
        }

        private static void SetArray(SerializedProperty prop, Mesh[] items)
        {
            prop.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++) prop.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }
    }
}
#endif
