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
    /// TrafficCarSet2.fbx was exported with about a third of its meshes empty, so several vehicles lost their rims,
    /// lamp lenses and window glass. This rebuilds those parts and writes them into the traffic prefabs.
    /// Safe to run repeatedly: a repaired prefab carries a marker child and is skipped.
    /// </summary>
    public static class TrafficVehicleRepair
    {
        private const string PrefabDir = "Assets/EndlessCarDriving/Prefabs/Traffic";
        private const string MatDir = "Assets/EndlessCarDriving/Materials/Traffic";
        private const string MeshDir = "Assets/EndlessCarDriving/Meshes/Traffic/Repair";
        private const string Marker = "RepairParts";

        /// <summary>
        /// Not worth repairing. S2_04 and S2_32 are damaged copies of S1_01 and S2_41;
        /// S2_20 and S2_39 have blurred textures with a stock-site watermark.
        /// </summary>
        private static readonly string[] Retired = { "S2_04", "S2_20", "S2_32", "S2_39" };

        public static bool IsRetired(string prefabName) => Retired.Any(r => prefabName.StartsWith("Traffic_" + r + "_"));

        [MenuItem("EndlessCarDriving/Traffic/Repair Broken Wheels, Lamps and Glass")]
        public static string RepairAll()
        {
            EnsureFolder(MeshDir);
            var recipes = new (string id, System.Action<Job> run)[]
            {
                ("S1_41", j => j.ReplaceWheels(Heavy, 0.24f)),
                ("S2_10", RepairBlackAuto),
                ("S2_11", RepairBolero),
                ("S2_12", RepairWhiteVan),
                ("S2_14", RepairWhiteCoupe),
                ("S2_15", j => RepairWhiteHatch(j, 1f)),
                ("S2_16", RepairKsrtcBus),
                ("S2_17", RepairMoratukaalaiBus),
                ("S2_22", j => RepairCoach(j, 3.83f, -3.41f, 1.165f, 1.26f, 1.09f)),
                ("S2_25", j => RepairWhiteHatch(j, 1.028f)),
                ("S2_30", j => RepairCoach(j, 3.87f, -3.45f, 1.18f, 1.27f, 1.12f)),
                ("S2_43", RepairKeralaBus),
                ("S2_44", RepairRedOmni),
            };

            var log = new List<string>();
            foreach (var (id, run) in recipes)
            {
                string path = AssetDatabase.FindAssets($"Traffic_{id}_ t:Prefab", new[] { PrefabDir }).Select(AssetDatabase.GUIDToAssetPath).FirstOrDefault();
                if (path == null) { log.Add(id + ": prefab missing"); continue; }
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var visual = root.transform.Find("VisualBody");
                    if (visual.Find(Marker) != null) { log.Add(id + ": already repaired"); continue; }
                    var job = new Job(id, root, visual);
                    run(job);
                    job.Finish();
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    log.Add(id + ": " + (job.Notes.Count == 0 ? "ok" : string.Join("; ", job.Notes)));
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            AssetDatabase.SaveAssets();
            return string.Join("\n", log);
        }

        // ------------------------------------------------------------------ recipes (vehicle space, +Z = front, ground = 0)

        private static void RepairWhiteVan(Job j)
        {
            j.Straighten(1.39f, -0.029f);
            foreach (int s in new[] { -1, 1 })
            {
                j.Headlamp(new Vector3(s * 0.83f, 0.93f, 2.42f), new Vector3(s * 0.55f, 0.15f, 0.82f), 0.07f, 0.085f);
                j.LampDisc(j.Turn(s), new Vector3(s * 0.955f, 0.95f, 2.385f), new Vector3(s * 0.75f, 0.15f, 0.65f), 0.05f, 0.04f, 0.015f);
                j.FillHole(j.Brake, new Vector3(s * 0.86f, 1.10f, -2.54f), new Vector3(s * 0.6f, 0f, -0.8f), 0.05f);
                j.LampDisc(j.Turn(s), new Vector3(s * 0.885f, 1.02f, -2.575f), new Vector3(s * 0.6f, 0f, -0.8f), 0.075f, 0.035f, 0.012f, true);
                j.Glass(s < 0 ? View.Left : View.Right, new[] { V(1.36f, 1.33f), V(1.27f, 1.66f), V(1.05f, 1.82f), V(0.66f, 1.98f), V(-2.20f, 1.98f), V(-2.32f, 1.58f), V(-2.26f, 1.42f), V(-2.08f, 1.40f) });
            }
            j.Glass(View.Front, new[] { V(-0.87f, 1.375f), V(-0.83f, 1.955f), V(0f, 1.975f), V(0.83f, 1.955f), V(0.87f, 1.375f) });
            j.Glass(View.Rear, new[] { V(-0.67f, 1.405f), V(-0.67f, 1.94f), V(0.67f, 1.94f), V(0.67f, 1.405f), V(0.59f, 1.347f), V(-0.59f, 1.347f) }, tailgate: true);
            j.UseLampsInsteadOfPods(head: true, brake: true, turn: true);
        }

        private static void RepairWhiteCoupe(Job j)
        {
            j.Straighten(0.87f, -0.009f);
            j.ReplaceWheels(Alloy, 0.16f);
            foreach (int s in new[] { -1, 1 })
            {
                j.LampDisc(j.Head, new Vector3(s * 0.70f, 0.88f, 2.70f), Vector3.forward, 0.074f, 0.074f, 0.025f);
                j.LampDisc(j.Head, new Vector3(s * 0.475f, 0.88f, 2.77f), Vector3.forward, 0.078f, 0.078f, 0.025f);
                j.FillHole(j.Turn(s), new Vector3(s * 0.92f, 0.88f, 2.56f), new Vector3(s * 0.7f, 0f, 0.7f), 0.03f);
                j.FillHole(j.Brake, new Vector3(s * 0.67f, 0.99f, -2.79f), new Vector3(s * 0.2f, 0f, -1f), 0.015f);
                j.LampDisc(j.Turn(s), new Vector3(s * 0.80f, 0.99f, -2.79f), new Vector3(s * 0.2f, 0f, -1f), 0.045f, 0.04f, 0.01f, true);
                j.Glass(s < 0 ? View.Left : View.Right, new[] { V(0.69f, 1.16f), V(0.46f, 1.40f), V(0.03f, 1.71f), V(-0.74f, 1.73f), V(-1.13f, 1.65f), V(-1.88f, 1.16f) });
            }
            j.Glass(View.Front, new[] { V(-0.95f, 1.19f), V(-0.765f, 1.72f), V(0f, 1.745f), V(0.765f, 1.72f), V(0.95f, 1.19f) });
            j.Glass(View.Rear, new[] { V(-0.90f, 1.21f), V(-0.75f, 1.725f), V(0f, 1.745f), V(0.75f, 1.725f), V(0.90f, 1.21f) });
            j.UseLampsInsteadOfPods(head: true, brake: true, turn: true);
        }

        private static void RepairWhiteHatch(Job j, float k)
        {
            foreach (int s in new[] { -1, 1 })
            {
                j.FillHole(j.Brake, new Vector3(s * 0.995f, 1.30f, -2.615f) * k, new Vector3(s * 0.75f, 0.1f, -0.65f), 0.045f);
                j.LampDisc(j.Turn(s), new Vector3(s * 1.03f, 1.19f, -2.655f) * k, new Vector3(s * 0.75f, -0.1f, -0.65f), 0.05f * k, 0.05f * k, 0.012f);
                j.LampDisc(j.Turn(s), new Vector3(s * 0.90f, 1.16f, 2.28f) * k, new Vector3(s * 0.2f, 0.1f, 1f), 0.055f * k, 0.055f * k, 0.02f);
                j.LampDisc(j.Head, new Vector3(s * 0.815f, 1.08f, 2.40f) * k, new Vector3(0f, 0.1f, 1f), 0.085f * k, 0.085f * k, 0.03f);
                j.FillHole(j.Cover, new Vector3(s * 0.74f, 1.04f, 2.64f) * k, new Vector3(s * 0.45f, 0.6f, 0.65f), 0.03f, k == 1f ? null : "S2_15", k);
                j.Glass(s < 0 ? View.Left : View.Right, new[] { V(1.07f, 1.565f), V(0.95f, 1.72f), V(0.58f, 1.985f), V(0.19f, 2.12f), V(-0.50f, 2.175f), V(-1.69f, 2.165f), V(-1.88f, 1.99f), V(-1.87f, 1.65f) }.Select(p => p * k).ToArray());
            }
            j.Glass(View.Front, new[] { V(-0.985f, 1.575f), V(-0.85f, 2.21f), V(0f, 2.225f), V(0.85f, 2.21f), V(0.985f, 1.575f) }.Select(p => p * k).ToArray());
            j.Glass(View.Rear, new[] { V(-0.89f, 1.61f), V(-0.94f, 1.69f), V(-0.81f, 2.20f), V(0.81f, 2.20f), V(0.94f, 1.69f), V(0.89f, 1.61f) }.Select(p => p * k).ToArray(), tailgate: true);
            j.UseLampsInsteadOfPods(head: true, brake: true, turn: true);
        }

        private static void RepairBlackAuto(Job j)
        {
            j.ReplaceWheels(Steel, 0.22f);
            foreach (int s in new[] { -1, 1 })
            {
                j.LampOnSurface(j.Head, s * 0.42f, 0.86f, front: true, 0.085f, 0.085f, rim: 0.10f);
                j.LampOnSurface(j.Turn(s), s * 0.62f, 0.86f, front: true, 0.045f, 0.045f);
                j.LampOnSurface(j.Turn(s), s * 0.68f, 0.80f, front: false, 0.045f, 0.045f);
            }
            j.UseLampsInsteadOfPods(head: true, brake: false, turn: true);
        }

        private static void RepairBolero(Job j)
        {
            j.AddRims(0.60f);
            j.Grille(new[] { V(-0.57f, 1.18f), V(0.57f, 1.18f), V(0.52f, 0.87f), V(-0.52f, 0.87f) }, 2.16f, 5);
        }

        private static void RepairKsrtcBus(Job j)
        {
            j.ReplaceWheels(Heavy, 0.24f);
            foreach (int s in new[] { -1, 1 })
            {
                j.LampOnSurface(j.Head, s * 0.93f, 1.05f, front: true, 0.09f, 0.09f);
                j.LampOnSurface(j.Head, s * 0.73f, 1.05f, front: true, 0.075f, 0.075f);
                j.LampOnSurface(j.Turn(s), s * 0.98f, 1.40f, front: true, 0.03f, 0.09f, square: true);
                j.LampOnSurface(j.Brake, s * 0.83f, 1.03f, front: false, 0.045f, 0.11f, square: true);
                j.LampOnSurface(j.Turn(s), s * 0.83f, 0.85f, front: false, 0.045f, 0.055f, square: true);
            }
            j.UseLampsInsteadOfPods(head: true, brake: true, turn: true);
        }

        // The bus lamps below sit on top of the lamps painted in each texture; the old pods were buried inside the hull.

        private static void RepairMoratukaalaiBus(Job j)
        {
            j.ReplaceWheels(Heavy, 0.24f);
            foreach (int s in new[] { -1, 1 })
            {
                j.LampOnSurface(j.Head, s * 0.565f, 0.585f, front: true, 0.068f, 0.068f);
                j.LampOnSurface(j.Head, s * 0.90f, 0.855f, front: true, 0.045f, 0.045f);
                j.LampOnSurface(j.Turn(s), s * 1.11f, 0.50f, front: true, 0.05f, 0.05f);
                j.LampOnSurface(j.Brake, s * 1.00f, 0.465f, front: false, 0.065f, 0.065f);
                j.LampOnSurface(j.Turn(s), s * 0.81f, 0.465f, front: false, 0.065f, 0.065f);
                j.LampOnSurface(j.Brake, s * 1.17f, 1.43f, front: false, 0.04f, 0.05f, square: true);
            }
            j.UseLampsInsteadOfPods(head: true, brake: true, turn: true);
        }

        private static void RepairCoach(Job j, float frontZ, float rearZ, float headX, float headY, float bumperX)
        {
            j.CoverPaintedWheels(0.65f, frontZ, rearZ);
            foreach (int s in new[] { -1, 1 })
            {
                j.LampOnSurface(j.Head, s * headX, headY, front: true, 0.09f, 0.09f);
                j.LampOnSurface(j.Turn(s), s * (headX + 0.23f), headY + 0.09f, front: true, 0.05f, 0.05f);
                j.LampOnSurface(j.Brake, s * 1.41f, 1.56f, front: false, 0.05f, 0.20f, square: true);
                j.LampOnSurface(j.Turn(s), s * 1.41f, 1.28f, front: false, 0.055f, 0.05f, square: true);
                j.LampOnSurface(j.Brake, s * bumperX, 0.65f, front: false, 0.11f, 0.035f, square: true);
            }
            j.UseLampsInsteadOfPods(head: true, brake: true, turn: true);
        }

        private static void RepairKeralaBus(Job j)
        {
            j.CoverPaintedWheels(0.45f, 2.76f, -2.24f);
            foreach (int s in new[] { -1, 1 })
            {
                j.LampOnSurface(j.Head, s * 0.80f, 0.58f, front: true, 0.07f, 0.07f);
                j.LampOnSurface(j.Turn(s), s * 0.945f, 0.58f, front: true, 0.035f, 0.065f, square: true);
                j.LampOnSurface(j.Brake, s * 0.86f, 1.10f, front: false, 0.05f, 0.13f, square: true);
                j.LampOnSurface(j.Turn(s), s * 0.86f, 0.90f, front: false, 0.05f, 0.05f, square: true);
            }
            j.UseLampsInsteadOfPods(head: true, brake: true, turn: true);
        }

        private static void RepairRedOmni(Job j)
        {
            j.CloneRim("WheelPivot_0", "WheelPivot_3");
            foreach (int s in new[] { -1, 1 })
            {
                j.LampOnSurface(j.Head, s * 0.857f, 1.265f, front: true, 0.165f, 0.165f, rim: 0.19f);
                j.LampOnSurface(j.Brake, s * 0.72f, 1.23f, front: false, 0.15f, 0.085f, square: true);
                j.LampOnSurface(j.Turn(s), s * 0.88f, 0.665f, front: true, 0.11f, 0.05f, square: true);
                j.LampOnSurface(j.Turn(s), s * 0.95f, 1.23f, front: false, 0.07f, 0.085f, square: true);
            }
            j.UseLampsInsteadOfPods(head: true, brake: true, turn: true);
        }

        private static Vector2 V(float a, float b) => new Vector2(a, b);

        // ------------------------------------------------------------------ wheel styles

        private struct RimStyle { public int spokes; public int holes; public bool twoTone; }

        private static readonly RimStyle Heavy = new RimStyle { holes = 8 };
        private static readonly RimStyle Steel = new RimStyle { holes = 6 };
        private static readonly RimStyle Alloy = new RimStyle { spokes = 5 };

        private enum View { Left, Right, Front, Rear }

        // ------------------------------------------------------------------ mesh helper

        private sealed class Part
        {
            public readonly string Name; public readonly Material[] Mats;
            private readonly List<Vector3> verts = new List<Vector3>();
            private readonly List<List<int>> tris = new List<List<int>>();
            public Part(string name, params Material[] mats) { Name = name; Mats = mats; foreach (var _ in mats) tris.Add(new List<int>()); }
            public bool Empty => verts.Count == 0;
            public int Add(Vector3 v) { verts.Add(v); return verts.Count - 1; }

            /// <summary>Adds a triangle wound so that it faces <paramref name="outward"/>.</summary>
            public void Tri(int a, int b, int c, Vector3 outward, int sub = 0)
            {
                Vector3 n = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
                if (n.sqrMagnitude < 1e-14f) return;
                if (Vector3.Dot(n, outward) < 0f) (b, c) = (c, b);
                tris[sub].Add(a); tris[sub].Add(b); tris[sub].Add(c);
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, int sub = 0)
            {
                int i = Add(a); Add(b); Add(c); Add(d);
                Tri(i, i + 1, i + 2, outward, sub); Tri(i, i + 2, i + 3, outward, sub);
            }

            public Mesh Save(string id)
            {
                string path = $"{MeshDir}/Traffic_{id}_{Name}.asset";
                // Refill an existing asset in place: CopySerialized leaves the old geometry on the GPU until a reload
                var m = AssetDatabase.LoadAssetAtPath<Mesh>(path); bool isNew = m == null;
                if (isNew) m = new Mesh { name = $"Traffic_{id}_{Name}" }; else m.Clear();
                m.SetVertices(verts); m.subMeshCount = tris.Count;
                for (int s = 0; s < tris.Count; s++) m.SetTriangles(tris[s], s);
                m.RecalculateNormals(); m.RecalculateBounds(); m.UploadMeshData(false);
                if (isNew) AssetDatabase.CreateAsset(m, path); else EditorUtility.SetDirty(m);
                return m;
            }
        }

        // ------------------------------------------------------------------ one vehicle

        private sealed class Job
        {
            public readonly List<string> Notes = new List<string>();
            public readonly Part Head, Brake, Cover;
            private readonly Part housing, glass, turnL, turnR;
            private readonly string id;
            private readonly GameObject root;
            private readonly Transform visual, body, wheels, signals, parts;
            private readonly Material rubber, alloy;
            private bool replaceHead, replaceBrake, replaceTurn;
            private List<Vector3> soup;

            public Job(string id, GameObject root, Transform visual)
            {
                this.id = id; this.root = root; this.visual = visual;
                body = visual.Find("BodyMeshes"); wheels = visual.Find("Wheels"); signals = visual.Find("SignalLights");
                parts = new GameObject(Marker).transform; parts.SetParent(visual, false);
                rubber = Mat("Mat_TrafficWheel_Rubber", new Color(0.11f, 0.12f, 0.13f), 0f, 0.22f);
                alloy = Mat("Mat_TrafficWheel_Alloy", new Color(0.68f, 0.70f, 0.74f), 0.08f, 0.75f);
                Head = new Part("LampHead", Existing("Mat_TrafficSignal_Head"));
                Brake = new Part("LampTail", Existing("Mat_TrafficSignal_Brake"));
                turnL = new Part("LampTurnL", Existing("Mat_TrafficSignal_Amber")); turnR = new Part("LampTurnR", Existing("Mat_TrafficSignal_Amber"));
                housing = new Part("LampHousing", Mat("Mat_TrafficLens_Housing", new Color(0.30f, 0.32f, 0.35f), 0.75f, 0.88f));
                Cover = new Part("LampCover", Mat("Mat_TrafficLens_Clear", new Color(0.80f, 0.86f, 0.92f, 0.20f), 0f, 0.96f, transparent: true));
                glass = new Part("Glass", Mat("Mat_TrafficGlass_Tint", new Color(0.030f, 0.038f, 0.046f), 0f, 0.93f, doubleSided: true));
            }

            public Part Turn(int side) => side < 0 ? turnL : turnR;
            public void UseLampsInsteadOfPods(bool head, bool brake, bool turn) { replaceHead = head; replaceBrake = brake; replaceTurn = turn; }

            // ---------------- body

            /// <summary>Two cars were exported slightly rotated, which also pushed their wheels off centre.</summary>
            public void Straighten(float yawDeg, float shiftX)
            {
                var q = Quaternion.Euler(0f, yawDeg, 0f); var d = new Vector3(shiftX, 0f, 0f);
                void Turn(Transform t) { t.position = q * t.position + d; t.rotation = q * t.rotation; }
                foreach (Transform t in body) Turn(t);
                foreach (Transform t in signals) if (t.name != "NightHeadlightBeam") Turn(t);
                foreach (Transform p in wheels)
                {
                    var kids = p.Cast<Transform>().ToArray();
                    foreach (var c in kids) c.SetParent(null, true);
                    p.position = q * p.position + d;
                    foreach (var c in kids) { Turn(c); c.SetParent(p, true); }
                }
                soup = null;
            }

            private List<Vector3> Soup()
            {
                if (soup != null) return soup;
                soup = new List<Vector3>();
                foreach (var f in body.GetComponentsInChildren<MeshFilter>())
                {
                    if (f.sharedMesh == null) continue;
                    var v = f.sharedMesh.vertices.Select(f.transform.TransformPoint).ToArray();
                    foreach (int i in f.sharedMesh.triangles) soup.Add(v[i]);
                }
                return soup;
            }

            private static bool Ray(List<Vector3> tri, Vector3 o, Vector3 d, out float best)
            {
                best = float.MaxValue;
                for (int i = 0; i < tri.Count; i += 3)
                {
                    Vector3 e1 = tri[i + 1] - tri[i], e2 = tri[i + 2] - tri[i], p = Vector3.Cross(d, e2);
                    float det = Vector3.Dot(e1, p); if (Mathf.Abs(det) < 1e-10f) continue;
                    Vector3 s = o - tri[i]; float u = Vector3.Dot(s, p) / det; if (u < 0f || u > 1f) continue;
                    Vector3 q = Vector3.Cross(s, e1); float v = Vector3.Dot(d, q) / det; if (v < 0f || u + v > 1f) continue;
                    float t = Vector3.Dot(e2, q) / det; if (t > 0f && t < best) best = t;
                }
                return best < float.MaxValue;
            }

            // ---------------- wheels

            private static Bounds BoundsOf(Transform t)
            {
                var r = t.GetComponentsInChildren<Renderer>(); var b = r[0].bounds;
                foreach (var x in r) b.Encapsulate(x.bounds);
                return b;
            }

            public void ReplaceWheels(RimStyle style, float dishFraction)
            {
                var made = new Dictionary<string, Mesh>(); float sum = 0f; int n = 0;
                foreach (Transform p in wheels)
                {
                    var b = BoundsOf(p); float r = (b.size.y + b.size.z) * 0.25f, w = b.size.x; bool centre = Mathf.Abs(b.center.x) < 0.25f;
                    p.position = new Vector3(b.center.x, r, b.center.z);
                    Clear(p);
                    string key = $"Wheel_{Mathf.RoundToInt(r * 100)}_{Mathf.RoundToInt(w * 100)}{(centre ? "_Double" : "")}";
                    if (!made.TryGetValue(key, out var mesh)) made[key] = mesh = BuildWheel(key, r, w, w * dishFraction, style, centre);
                    AddWheel(p, mesh); sum += r; n++;
                }
                SetRadius(sum / n);
            }

            /// <summary>Buses whose wheels are only painted on the hull: put a real wheel over each painted one.</summary>
            public void CoverPaintedWheels(float r, float frontZ, float rearZ)
            {
                const float width = 0.36f; var mesh = BuildWheel("Wheel", r, width, 0.03f, Heavy, false);
                foreach (Transform p in wheels)
                {
                    float s = Mathf.Sign(p.position.x), z = p.position.z > 0f ? frontZ : rearZ, outer = 0f;
                    for (int a = 0; a < 12; a++)
                    {
                        var o = new Vector3(s * 6f, r + Mathf.Sin(a * Mathf.PI / 6f) * r * 0.55f, z + Mathf.Cos(a * Mathf.PI / 6f) * r * 0.55f);
                        if (Ray(Soup(), o, new Vector3(-s, 0f, 0f), out float t)) outer = Mathf.Max(outer, 6f - t);
                    }
                    Clear(p);
                    p.position = new Vector3(s * (outer + 0.05f - width * 0.5f), r, z);
                    AddWheel(p, mesh);
                }
                SetRadius(r);
            }

            /// <summary>Keeps the good tyre and only covers its blank centre with a rim.</summary>
            public void AddRims(float rimFraction)
            {
                Mesh mesh = null;
                foreach (Transform p in wheels)
                {
                    var b = BoundsOf(p); float s = Mathf.Sign(b.center.x), r = (b.size.y + b.size.z) * 0.25f;
                    var tri = new List<Vector3>();
                    foreach (var f in p.GetComponentsInChildren<MeshFilter>()) { var v = f.sharedMesh.vertices; foreach (int i in f.sharedMesh.triangles) tri.Add(f.transform.TransformPoint(v[i])); }
                    float disc = Ray(tri, new Vector3(s * 6f, b.center.y + 0.02f, b.center.z + 0.03f), new Vector3(-s, 0f, 0f), out float t) ? 6f - t : Mathf.Abs(b.center.x) + b.extents.x;
                    if (mesh == null) { var part = new Part("Rim", rubber, alloy); RimFace(part, r * rimFraction, 0.035f, 0.030f, Steel, 1f); mesh = part.Save(id); }
                    var go = AddWheel(p, mesh); go.transform.position = new Vector3(s * disc, b.center.y, b.center.z);
                }
            }

            public void CloneRim(string from, string to)
            {
                Transform a = wheels.Find(from), b = wheels.Find(to); int before = b.childCount;
                if (Mathf.Sign(a.position.x) != Mathf.Sign(b.position.x)) { Notes.Add("rim source is on the other side"); return; }
                var have = new HashSet<string>(b.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials).Where(m => m).Select(m => m.name));
                float zc = BoundsOf(b).center.z - BoundsOf(a).center.z;
                foreach (var r in a.GetComponentsInChildren<MeshRenderer>().Where(r => r.bounds.size.x < 0.6f * BoundsOf(a).size.x).ToArray())
                {
                    var c = Object.Instantiate(r.gameObject, b); c.name = r.name + "_Copy";
                    c.transform.position = r.transform.position + new Vector3(0f, 0f, zc); c.transform.rotation = r.transform.rotation;
                }
                if (b.childCount == before) Notes.Add("no rim found to copy");
            }

            private static void Clear(Transform p) { foreach (var c in p.Cast<Transform>().ToArray()) Object.DestroyImmediate(c.gameObject); }

            private GameObject AddWheel(Transform pivot, Mesh mesh)
            {
                var go = new GameObject(mesh.name) { layer = pivot.gameObject.layer };
                go.transform.SetParent(pivot, false);
                if (pivot.position.x < -0.25f) go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                NoShadow(go.AddComponent<MeshRenderer>(), rubber, alloy);
                return go;
            }

            private void SetRadius(float r)
            {
                var so = new SerializedObject(root.GetComponent<TrafficVehicleAgent>());
                so.FindProperty("wheelRadius").floatValue = r; so.ApplyModifiedPropertiesWithoutUndo();
            }

            private Mesh BuildWheel(string name, float r, float w, float dish, RimStyle style, bool bothSides)
            {
                var m = new Part(name, rubber, alloy); float h = w * 0.5f, bevel = Mathf.Min(0.05f, w * 0.14f);
                var tyre = new[] { V(-h, 0.62f * r), V(-h, 0.92f * r), V(-h + bevel * 0.4f, 0.975f * r), V(-h + bevel, r), V(h - bevel, r), V(h - bevel * 0.4f, 0.975f * r), V(h, 0.92f * r), V(h, 0.62f * r) };
                Lathe(m, tyre, 0, 28);
                RimFace(m, 0.62f * r, h, dish, style, 1f);
                if (bothSides) RimFace(m, 0.62f * r, h, dish, style, -1f);
                else Lathe(m, new[] { V(-h + 0.02f, 0f), V(-h + 0.02f, 0.62f * r), V(-h, 0.62f * r) }, 0, 28);
                return m.Save(id);
            }

            /// <summary>Rim seen from outside: lip, barrel, then a holed steel disc or alloy spokes over a dark back plate.</summary>
            private static void RimFace(Part m, float r, float x, float dish, RimStyle style, float side)
            {
                Vector3 P(float px, float rad, float a) => new Vector3(px * side, Mathf.Cos(a) * rad, Mathf.Sin(a) * rad);
                Vector3 axis = new Vector3(side, 0f, 0f); float floor = x - dish;
                float barrel = r * 0.90f;
                Lathe(m, new[] { V(x, r * 1.02f), V(x + 0.006f, r), V(x + 0.006f, r * 0.94f), V(floor, barrel) }, 1, 28, side);
                if (style.spokes > 0)
                {
                    Lathe(m, new[] { V(floor, barrel), V(floor, 0f) }, 0, 28, side);
                    float front = x - dish * 0.25f, step = Mathf.PI * 2f / style.spokes;
                    for (int i = 0; i < style.spokes; i++)
                    {
                        float a = i * step, wi = 0.36f, wo = 0.17f;
                        Vector3 a0 = P(front, r * 0.20f, a - wi), a1 = P(front, r * 0.20f, a + wi), b0 = P(front, r * 0.93f, a - wo), b1 = P(front, r * 0.93f, a + wo);
                        m.Quad(a0, a1, b1, b0, axis, 1);
                        Vector3 back = -axis * (dish * 0.7f), mid = P(0f, 1f, a), tan = Vector3.Cross(axis, mid);
                        m.Quad(a0, b0, b0 + back, a0 + back, Vector3.Dot(a0 - a1, tan) > 0f ? tan : -tan, 1);
                        m.Quad(a1, b1, b1 + back, a1 + back, Vector3.Dot(a1 - a0, tan) > 0f ? tan : -tan, 1);
                    }
                    Lathe(m, new[] { V(floor, r * 0.27f), V(front + 0.004f, r * 0.26f), V(front + 0.010f, r * 0.14f), V(front + 0.010f, 0f) }, 1, 20, side);
                }
                else
                {
                    float ring = floor + dish * 0.30f, hub = floor + dish * 0.75f;
                    Lathe(m, new[] { V(floor, barrel), V(ring, r * 0.52f), V(ring, r * 0.40f), V(hub, r * 0.34f), V(hub, 0f) }, 1, 28, side);
                    for (int i = 0; i < style.holes; i++)
                    {
                        // Dark ventilation holes sitting just above the sloped disc
                        float a = i * Mathf.PI * 2f / style.holes, wa = 1.05f / style.holes, r0 = r * 0.61f, r1 = r * 0.79f;
                        float X(float rad) => Mathf.Lerp(floor, ring, Mathf.InverseLerp(barrel, r * 0.52f, rad)) + 0.004f;
                        m.Quad(P(X(r0), r0, a - wa), P(X(r0), r0, a + wa), P(X(r1), r1, a + wa * 0.85f), P(X(r1), r1, a - wa * 0.85f), axis, 0);
                        // Wheel bolts
                        float ab = a + Mathf.PI / style.holes, rb = r * 0.25f, sz = r * 0.035f; Vector3 c = P(hub + 0.005f, rb, ab);
                        m.Quad(c + new Vector3(0, sz, sz), c + new Vector3(0, sz, -sz), c + new Vector3(0, -sz, -sz), c + new Vector3(0, -sz, sz), axis, 0);
                    }
                    Lathe(m, new[] { V(hub, r * 0.13f), V(hub + 0.012f, r * 0.11f), V(hub + 0.012f, 0f) }, 0, 14, side);
                }
            }

            /// <summary>Revolves an (x, radius) profile, ordered from the inner side over the tread to the outer hub.</summary>
            private static void Lathe(Part m, Vector2[] profile, int sub, int seg, float side = 1f)
            {
                for (int k = 0; k + 1 < profile.Length; k++)
                {
                    Vector2 a = profile[k], b = profile[k + 1], t = b - a; if (t.sqrMagnitude < 1e-10f) continue;
                    var n = new Vector2(-t.y, t.x); int first = -1;
                    for (int i = 0; i < seg; i++)
                    {
                        float g = i * Mathf.PI * 2f / seg; int v = m.Add(new Vector3(a.x * side, Mathf.Cos(g) * a.y, Mathf.Sin(g) * a.y)); m.Add(new Vector3(b.x * side, Mathf.Cos(g) * b.y, Mathf.Sin(g) * b.y));
                        if (first < 0) first = v;
                    }
                    for (int i = 0; i < seg; i++)
                    {
                        int v = first + i * 2, w = first + (i + 1) % seg * 2; float g = (i + 0.5f) * Mathf.PI * 2f / seg;
                        var outward = new Vector3(n.x * side, Mathf.Cos(g) * n.y, Mathf.Sin(g) * n.y);
                        m.Tri(v, v + 1, w + 1, outward, sub); m.Tri(v, w + 1, w, outward, sub);
                    }
                }
            }

            // ---------------- lamps

            /// <summary>Closes the open body edge nearest to <paramref name="near"/> with a slightly domed lens.</summary>
            public bool FillHole(Part part, Vector3 near, Vector3 dir, float bulge, string sourceId = null, float scale = 1f)
            {
                var loop = FindLoop(near / scale, sourceId);
                bool mirrored = loop == null;
                if (mirrored) loop = FindLoop(new Vector3(-near.x, near.y, near.z) / scale, sourceId);
                if (loop == null) { Notes.Add($"no hole near {near:F2} for {part.Name}"); return false; }
                if (mirrored) loop = loop.Select(p => new Vector3(-p.x, p.y, p.z)).ToList();
                loop = loop.Select(p => p * scale).ToList();
                dir.Normalize();
                var b = new Bounds(loop[0], Vector3.zero); foreach (var p in loop) b.Encapsulate(p);
                Vector3 c = b.center, right = Vector3.Cross(Vector3.up, dir).normalized, up = Vector3.Cross(dir, right);
                loop = Outline(loop, c, right, up);
                float[] rings = { 1f, 0.72f, 0.40f }; int n = loop.Count, start = -1;
                foreach (float t in rings) foreach (var p in loop) { int i = part.Add(c + (p - c) * t + dir * (bulge * (1f - t * t))); if (start < 0) start = i; }
                int mid = part.Add(c + dir * bulge);
                for (int i = 0; i < n; i++)
                {
                    int k = (i + 1) % n;
                    for (int q = 0; q + 1 < rings.Length; q++) { int a = start + q * n; part.Tri(a + i, a + k, a + n + k, dir); part.Tri(a + i, a + n + k, a + n + i, dir); }
                    int l = start + (rings.Length - 1) * n; part.Tri(l + i, l + k, mid, dir);
                }
                return true;
            }

            /// <summary>Convex outline as seen along the lens direction, so inner lips of a hole do not crumple the lens.</summary>
            private static List<Vector3> Outline(List<Vector3> pts, Vector3 c, Vector3 right, Vector3 up)
            {
                var p = pts.Select(q => (q, u: Vector3.Dot(q - c, right), v: Vector3.Dot(q - c, up))).OrderBy(a => a.u).ThenBy(a => a.v).ToList();
                var hull = new List<(Vector3 q, float u, float v)>();
                for (int pass = 0; pass < 2; pass++)
                {
                    int floor = hull.Count + 1;
                    foreach (var a in p)
                    {
                        while (hull.Count > floor && (hull[^1].u - hull[^2].u) * (a.v - hull[^2].v) - (hull[^1].v - hull[^2].v) * (a.u - hull[^2].u) <= 0f) hull.RemoveAt(hull.Count - 1);
                        hull.Add(a);
                    }
                    hull.RemoveAt(hull.Count - 1); p.Reverse();
                }
                return hull.Select(h => h.q).ToList();
            }

            /// <summary>Reflector housing in the hole plus a round lamp that lights up.</summary>
            public void Headlamp(Vector3 near, Vector3 dir, float bulge, float radius)
            {
                if (FillHole(housing, near, dir, bulge)) LampDisc(Head, near + dir.normalized * (bulge + 0.025f), dir, radius, radius, 0.02f);
            }

            public void LampDisc(Part part, Vector3 c, Vector3 dir, float rx, float ry, float bulge, bool square = false)
            {
                dir.Normalize(); Vector3 right = Vector3.Cross(Vector3.up, dir).normalized, up = Vector3.Cross(dir, right); int n = 20, start = -1;
                float[] rings = { 1f, 1f, 0.7f, 0.35f }, depth = { -0.05f, 0f, 0.6f, 0.9f };
                for (int q = 0; q < rings.Length; q++)
                    for (int i = 0; i < n; i++)
                    {
                        float a = i * Mathf.PI * 2f / n, x = Mathf.Cos(a), y = Mathf.Sin(a);
                        if (square) { x = Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), 0.25f); y = Mathf.Sign(y) * Mathf.Pow(Mathf.Abs(y), 0.25f); }
                        int v = part.Add(c + right * (x * rx * rings[q]) + up * (y * ry * rings[q]) + dir * (q == 0 ? depth[0] : depth[q] * bulge)); if (start < 0) start = v;
                    }
                int mid = part.Add(c + dir * bulge);
                for (int i = 0; i < n; i++)
                {
                    int k = (i + 1) % n; float a = (i + 0.5f) * Mathf.PI * 2f / n; Vector3 rim = right * Mathf.Cos(a) + up * Mathf.Sin(a);
                    for (int q = 0; q + 1 < rings.Length; q++) { int s = start + q * n; Vector3 o = q == 0 ? rim : dir; part.Tri(s + i, s + k, s + n + k, o); part.Tri(s + i, s + n + k, s + n + i, o); }
                    int l = start + (rings.Length - 1) * n; part.Tri(l + i, l + k, mid, dir);
                }
            }

            /// <summary>Puts a lamp on the nose or tail, standing just proud of whatever surface is there.</summary>
            public void LampOnSurface(Part part, float x, float y, bool front, float rx, float ry, bool square = false, float rim = 0f)
            {
                float s = front ? 1f : -1f, z = float.MinValue; var d = new Vector3(0f, 0f, -s); bool any = false;
                foreach (var o in new[] { V(0, 0), V(rx, 0), V(-rx, 0), V(0, ry), V(0, -ry) })
                    if (Ray(Soup(), new Vector3(x + o.x, y + o.y, s * 12f), d, out float t) && t < 12f) { z = Mathf.Max(z, 12f - t); any = true; }
                if (!any) { Notes.Add($"no surface for {part.Name} at {x:F2},{y:F2}"); return; }
                var c = new Vector3(x, y, s * (z + 0.006f));
                if (rim > 0f) LampDisc(housing, c - new Vector3(0, 0, s * 0.004f), -d, rim, rim, 0.004f);
                LampDisc(part, c, -d, rx, ry, square ? 0.008f : 0.025f, square);
            }

            /// <summary>Dark grille panel with raised slats. Corners run top-left, top-right, bottom-right, bottom-left.</summary>
            public void Grille(Vector2[] q, float z, int slats)
            {
                Vector3 P(float u, float v, float d) { var p = Vector2.Lerp(Vector2.Lerp(q[0], q[1], u), Vector2.Lerp(q[3], q[2], u), v); return new Vector3(p.x, p.y, z + d); }
                glass.Quad(P(0, 0, 0), P(1, 0, 0), P(1, 1, 0), P(0, 1, 0), Vector3.forward);
                for (int i = 0; i < slats; i++)
                {
                    float v0 = (i + 0.30f) / slats, v1 = (i + 0.70f) / slats;
                    housing.Quad(P(0.02f, v0, 0.012f), P(0.98f, v0, 0.012f), P(0.98f, v1, 0.030f), P(0.02f, v1, 0.030f), Vector3.forward);
                    housing.Quad(P(0.02f, v1, 0.030f), P(0.98f, v1, 0.030f), P(0.98f, v1, 0f), P(0.02f, v1, 0f), Vector3.down);
                }
            }

            private List<Vector3> FindLoop(Vector3 near, string sourceId)
            {
                var src = body;
                if (sourceId != null) src = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(AssetDatabase.FindAssets($"Traffic_{sourceId}_ t:Prefab", new[] { PrefabDir })[0])).transform.Find("VisualBody/BodyMeshes");
                var pos = new List<Vector3>(); var ids = new Dictionary<Vector3Int, int>(); var edges = new Dictionary<(int, int), int>();
                foreach (var f in src.GetComponentsInChildren<MeshFilter>())
                {
                    if (f.sharedMesh == null) continue; var v = f.sharedMesh.vertices; var map = new int[v.Length];
                    for (int i = 0; i < v.Length; i++) { var w = f.transform.TransformPoint(v[i]); var k = Vector3Int.RoundToInt(w * 250f); if (!ids.TryGetValue(k, out int x)) { ids[k] = x = pos.Count; pos.Add(w); } map[i] = x; }
                    var t = f.sharedMesh.triangles;
                    for (int i = 0; i < t.Length; i += 3) for (int e = 0; e < 3; e++) { int a = map[t[i + e]], b = map[t[i + (e + 1) % 3]]; if (a == b) continue; var k = a < b ? (a, b) : (b, a); edges.TryGetValue(k, out int c); edges[k] = c + 1; }
                }
                var adj = new Dictionary<int, List<int>>();
                void Link(int a, int b) { if (!adj.TryGetValue(a, out var l)) adj[a] = l = new List<int>(); l.Add(b); }
                foreach (var e in edges) if (e.Value == 1) { Link(e.Key.Item1, e.Key.Item2); Link(e.Key.Item2, e.Key.Item1); }
                var seen = new HashSet<int>(); List<Vector3> best = null; float bestD = 0.07f;
                foreach (int s in adj.Keys)
                {
                    if (!seen.Add(s)) continue; var q = new Queue<int>(); q.Enqueue(s); var comp = new List<Vector3>(); var b = new Bounds(pos[s], Vector3.zero);
                    while (q.Count > 0) { int c = q.Dequeue(); comp.Add(pos[c]); b.Encapsulate(pos[c]); foreach (int d in adj[c]) if (seen.Add(d)) q.Enqueue(d); }
                    if (b.size.magnitude < 0.3f || b.size.magnitude > 0.8f) continue;
                    float dist = Vector3.Distance(b.center, near); if (dist < bestD) { bestD = dist; best = comp; }
                }
                return best;
            }

            // ---------------- glass

            /// <summary>
            /// Dark window pane behind an opening. <paramref name="poly"/> is the convex opening in the view plane:
            /// (z, y) for the sides, (x, y) for front and rear. The depth is fitted to the surrounding window frame;
            /// <paramref name="tailgate"/> means the panel below the opening is part of that frame too.
            /// </summary>
            public void Glass(View view, Vector2[] poly, bool tailgate = false)
            {
                const float inset = 0.018f;
                bool sideView = view == View.Left || view == View.Right; float s = view == View.Right || view == View.Front ? 1f : -1f, overlap = sideView ? 0.045f : 0.035f;
                Vector3 At(float u, float y, float depth) => sideView ? new Vector3(s * depth, y, u) : new Vector3(u, y, s * depth);
                Vector2 mid = poly.Aggregate(Vector2.zero, (a, b) => a + b) / poly.Length; float low = poly.Min(p => p.y);
                var pts = new List<Vector3>(); // u, y, depth
                for (int i = 0; i < poly.Length; i++)
                {
                    Vector2 a = poly[i], b = poly[(i + 1) % poly.Length], e = b - a, n = new Vector2(-e.y, e.x).normalized; if (Vector2.Dot(n, (a + b) * 0.5f - mid) < 0f) n = -n;
                    int steps = Mathf.Max(2, Mathf.CeilToInt(e.magnitude / 0.08f));
                    for (int k = 0; k <= steps; k++) foreach (float off in new[] { 0.02f, 0.035f, 0.05f })
                    {
                        Vector2 p = Vector2.Lerp(a, b, k / (float)steps) + n * off;
                        if (!sideView && !tailgate && p.y < low + 0.12f) continue; // bonnet or boot, not the frame
                        if (Ray(Soup(), At(p.x, p.y, 9f), sideView ? new Vector3(-s, 0f, 0f) : new Vector3(0f, 0f, -s), out float t) && t < 9f) pts.Add(new Vector3(p.x, p.y, 9f - t));
                    }
                }
                float[] Terms(float u, float y) { u -= mid.x; y -= mid.y; return sideView ? new[] { 1f, u, y, u * u, y * y } : new[] { 1f, u, y, u * u, y * y, u * u * u * u }; }
                float[] fit = null; var use = pts;
                if (sideView) { var d0 = pts.Select(p => p.z).OrderBy(z => z).ToArray(); float med = d0.Length > 0 ? d0[d0.Length / 2] : 0f; use = pts.Where(p => Mathf.Abs(p.z - med) < 0.2f).ToList(); }
                for (int pass = 0; pass < 6 && use.Count >= 12; pass++)
                {
                    fit = LeastSquares(use.Select(p => Terms(p.x, p.y)).ToList(), use.Select(p => p.z).ToList());
                    float Err(Vector3 p) => Mathf.Abs(Terms(p.x, p.y).Zip(fit, (a, b) => a * b).Sum() - p.z);
                    var errs = use.Select(Err).OrderBy(e => e).ToArray(); float cut = Mathf.Max(0.02f, errs[errs.Length / 2] * 3f);
                    var next = use.Where(p => Err(p) <= cut).ToList(); if (next.Count == use.Count) break; use = next;
                }
                if (fit == null) { Notes.Add($"{view} glass: frame not found ({pts.Count} hits)"); return; }

                // Grow the pane so its edge hides behind the frame
                var grown = new Vector2[poly.Length];
                for (int i = 0; i < poly.Length; i++)
                {
                    Vector2 e0 = (poly[i] - poly[(i + poly.Length - 1) % poly.Length]).normalized, e1 = (poly[(i + 1) % poly.Length] - poly[i]).normalized;
                    Vector2 n0 = new Vector2(-e0.y, e0.x), n1 = new Vector2(-e1.y, e1.x); Vector2 n = (n0 + n1).normalized; if (Vector2.Dot(n, poly[i] - mid) < 0f) n = -n;
                    grown[i] = poly[i] + n * overlap;
                }
                // Rings from the outline to the middle, so the pane follows both the opening and the curve of the frame
                var edge = new List<Vector2>();
                for (int i = 0; i < grown.Length; i++) { Vector2 a = grown[i], b = grown[(i + 1) % grown.Length]; int k = Mathf.Max(1, Mathf.RoundToInt((b - a).magnitude / 0.18f)); for (int q = 0; q < k; q++) edge.Add(Vector2.Lerp(a, b, q / (float)k)); }
                Vector3 Surface(Vector2 p) => At(p.x, p.y, Terms(p.x, p.y).Zip(fit, (a, b) => a * b).Sum() - inset);
                float[] rings = { 1f, 0.75f, 0.5f, 0.25f }; int n0v = edge.Count, start = -1; Vector3 outward = At(0f, 0f, 1f);
                foreach (float t in rings) foreach (var p in edge) { int v = glass.Add(Surface(mid + (p - mid) * t)); if (start < 0) start = v; }
                int centre = glass.Add(Surface(mid));
                for (int i = 0; i < n0v; i++)
                {
                    int k = (i + 1) % n0v;
                    for (int q = 0; q + 1 < rings.Length; q++) { int a = start + q * n0v; glass.Tri(a + i, a + k, a + n0v + k, outward); glass.Tri(a + i, a + n0v + k, a + n0v + i, outward); }
                    int l = start + (rings.Length - 1) * n0v; glass.Tri(l + i, l + k, centre, outward);
                }
            }
            private static float[] LeastSquares(List<float[]> rows, List<float> rhs)
            {
                int n = rows[0].Length; var m = new double[n, n + 1];
                for (int k = 0; k < rows.Count; k++) for (int i = 0; i < n; i++) { for (int j = 0; j < n; j++) m[i, j] += rows[k][i] * rows[k][j]; m[i, n] += rows[k][i] * rhs[k]; }
                for (int i = 0; i < n; i++) m[i, i] += 1e-4;
                for (int i = 0; i < n; i++)
                {
                    int p = i; for (int r = i + 1; r < n; r++) if (System.Math.Abs(m[r, i]) > System.Math.Abs(m[p, i])) p = r;
                    for (int c = 0; c <= n; c++) (m[i, c], m[p, c]) = (m[p, c], m[i, c]);
                    for (int r = 0; r < n; r++) { if (r == i) continue; double f = m[r, i] / m[i, i]; for (int c = i; c <= n; c++) m[r, c] -= f * m[i, c]; }
                }
                var x = new float[n]; for (int i = 0; i < n; i++) x[i] = (float)(m[i, n] / m[i, i]); return x;
            }

            // ---------------- output

            public void Finish()
            {
                Emit(housing); Emit(Cover); Emit(glass);
                Renderer head = Emit(Head), brake = Emit(Brake), tl = Emit(turnL), tr = Emit(turnR);
                var so = new SerializedObject(root.GetComponent<TrafficSignalRig>());
                if (replaceHead && head != null) Swap(so, "headlightRenderers", head, true);
                if (replaceBrake && brake != null) Swap(so, "brakeRenderers", brake, true);
                if (tl != null) Swap(so, "leftTurnRenderers", tl, replaceTurn);
                if (tr != null) Swap(so, "rightTurnRenderers", tr, replaceTurn);
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            private static void Swap(SerializedObject so, string prop, Renderer add, bool dropPods)
            {
                var arr = so.FindProperty(prop);
                if (dropPods)
                {
                    for (int i = 0; i < arr.arraySize; i++) if (arr.GetArrayElementAtIndex(i).objectReferenceValue is Renderer r) Object.DestroyImmediate(r.gameObject);
                    arr.arraySize = 0;
                }
                arr.arraySize++; arr.GetArrayElementAtIndex(arr.arraySize - 1).objectReferenceValue = add;
            }

            private Renderer Emit(Part p)
            {
                if (p.Empty) return null;
                var go = new GameObject(p.Name) { layer = root.layer }; go.transform.SetParent(parts, false);
                go.AddComponent<MeshFilter>().sharedMesh = p.Save(id);
                var r = go.AddComponent<MeshRenderer>(); NoShadow(r, p.Mats); return r;
            }
        }

        // ------------------------------------------------------------------ shared assets

        private static void NoShadow(MeshRenderer r, params Material[] mats) { r.sharedMaterials = mats; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; }

        private static Material Existing(string name) => AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/{name}.mat");

        private static Material Mat(string name, Color color, float metallic, float smooth, bool transparent = false, bool doubleSided = false)
        {
            var m = Existing(name); if (m != null) return m;
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.SetColor("_BaseColor", color); m.SetFloat("_Metallic", metallic); m.SetFloat("_Smoothness", smooth);
            if (doubleSided) m.SetFloat("_Cull", 0f);
            if (transparent)
            {
                m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f); m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f); m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.SetOverrideTag("RenderType", "Transparent"); m.renderQueue = (int)RenderQueue.Transparent;
            }
            AssetDatabase.CreateAsset(m, $"{MatDir}/{name}.mat"); return m;
        }

        private static void EnsureFolder(string dir)
        {
            if (AssetDatabase.IsValidFolder(dir)) return;
            string parent = Path.GetDirectoryName(dir).Replace('\\', '/'); EnsureFolder(parent); AssetDatabase.CreateFolder(parent, Path.GetFileName(dir));
        }
    }
}
