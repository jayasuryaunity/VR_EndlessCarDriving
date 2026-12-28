using System.Collections.Generic;
using System.Linq;
using System.Text;
using EndlessCarDriving.Vehicle;
using Unity.Collections;
using Unity.Jobs;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Builds the ambient LED lines of the cabin along the seams the car already has, laid onto the real surface with
    /// raycasts, and bakes the light they throw (with shadows) into a 3D texture. Run again after changing a line or the car.
    /// </summary>
    public static class CockpitAmbientBuilder
    {
        private const string AssetPath = "Assets/EndlessCarDriving/Meshes/Car/CockpitAmbient.asset";
        private const string LineMatPath = "Assets/EndlessCarDriving/Materials/Vehicle/Mat_CabinAmbientLine.mat";
        private const string GlowMatPath = "Assets/EndlessCarDriving/Materials/Vehicle/Mat_CabinAmbientGlow.mat";
        private const int TempLayer = 31;

        private static readonly Vector3 VolumeMin = new Vector3(-1.02f, 0.20f, -1.00f);
        private static readonly Vector3 VolumeSize = new Vector3(2.04f, 1.36f, 2.16f);
        private static readonly Vector3Int Cells = new Vector3Int(64, 44, 68);
        private const float LightRange = 16f; // brightest value the texture can hold

        private const float Output = 0.24f;  // sets how bright the cabin gets for a line of power 1

        private struct Line
        {
            public string name;
            public Vector3 side;    // which way to move off the seam, so the stitching stays visible
            public float offset;
            public Vector3 outward; // from the surface into the cabin
            public float power;
            public float start;     // when the light reaches this line, 0..1
            public Vector3[] points;
        }

        private static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        // Points are in car space: x right, y up, z forward. They follow the stitching and trim of the model.
        private static readonly Line[] Lines =
        {
            new Line { name = "Dashboard", side = Vector3.down, offset = 0.016f, outward = V(0f, 0.25f, -1f), power = 1f, start = 0f, points = new[] {
                V(-0.215f, 1.166f, 0.574f), V(-0.125f, 1.168f, 0.573f), V(0f, 1.168f, 0.572f), V(0.157f, 1.166f, 0.571f), V(0.315f, 1.163f, 0.565f),
                V(0.465f, 1.159f, 0.557f), V(0.593f, 1.154f, 0.543f), V(0.708f, 1.148f, 0.525f), V(0.781f, 1.144f, 0.507f), V(0.835f, 1.140f, 0.496f) } },
            new Line { name = "DoorUpperR", side = Vector3.down, offset = 0.014f, outward = Vector3.left, power = 1f, start = 0.35f, points = UpperDoor(1f) },
            new Line { name = "DoorUpperL", side = Vector3.down, offset = 0.014f, outward = Vector3.right, power = 1f, start = 0.2f, points = UpperDoor(-1f) },
            new Line { name = "DoorLowerR", side = V(0f, 0.7f, -0.7f), offset = 0.017f, outward = Vector3.left, power = 0.8f, start = 0.4f, points = new[] {
                V(0.866f, 1.004f, 0.500f), V(0.860f, 1.002f, 0.471f), V(0.855f, 0.993f, 0.428f), V(0.850f, 0.982f, 0.392f), V(0.843f, 0.959f, 0.340f),
                V(0.836f, 0.931f, 0.292f), V(0.830f, 0.893f, 0.240f), V(0.828f, 0.864f, 0.202f), V(0.827f, 0.831f, 0.161f), V(0.828f, 0.803f, 0.123f),
                V(0.831f, 0.785f, 0.092f), V(0.835f, 0.774f, 0.060f), V(0.840f, 0.764f, -0.013f), V(0.844f, 0.763f, -0.092f), V(0.848f, 0.765f, -0.195f),
                V(0.852f, 0.770f, -0.341f), V(0.858f, 0.772f, -0.464f) } },
            new Line { name = "DoorLowerL", side = V(0f, 0.7f, -0.7f), offset = 0.017f, outward = Vector3.right, power = 0.8f, start = 0.25f, points = new[] {
                V(-0.858f, 1.006f, 0.505f), V(-0.866f, 1.002f, 0.472f), V(-0.881f, 0.991f, 0.413f), V(-0.894f, 0.976f, 0.371f), V(-0.905f, 0.959f, 0.336f),
                V(-0.917f, 0.941f, 0.304f), V(-0.933f, 0.914f, 0.264f), V(-0.951f, 0.878f, 0.215f), V(-0.967f, 0.844f, 0.164f), V(-0.960f, 0.812f, 0.105f),
                V(-0.935f, 0.788f, 0.030f), V(-0.895f, 0.775f, -0.070f), V(-0.852f, 0.769f, -0.194f), V(-0.852f, 0.770f, -0.340f), V(-0.858f, 0.772f, -0.464f) } },
            new Line { name = "ConsoleL", side = Vector3.left, offset = 0.018f, outward = V(-0.75f, 0.65f, 0f), power = 1f, start = 0.15f, points = new[] {
                V(-0.026f, 0.794f, 0.255f), V(-0.028f, 0.796f, 0.197f), V(-0.031f, 0.797f, 0.146f), V(-0.034f, 0.798f, 0.115f), V(-0.040f, 0.798f, 0.084f),
                V(-0.049f, 0.798f, 0.054f), V(-0.063f, 0.798f, 0.020f), V(-0.081f, 0.798f, -0.018f), V(-0.095f, 0.797f, -0.051f), V(-0.105f, 0.794f, -0.080f),
                V(-0.111f, 0.796f, -0.148f), V(-0.112f, 0.797f, -0.260f), V(-0.112f, 0.799f, -0.390f), V(-0.112f, 0.800f, -0.476f), V(-0.108f, 0.801f, -0.524f) } },
            new Line { name = "ConsoleR", side = Vector3.right, offset = 0.014f, outward = V(0.6f, 0.8f, 0f), power = 0.9f, start = 0.45f, points = new[] {
                V(0.109f, 0.796f, 0.010f), V(0.111f, 0.796f, -0.050f), V(0.112f, 0.795f, -0.139f), V(0.112f, 0.797f, -0.260f), V(0.112f, 0.799f, -0.385f) } },
            new Line { name = "ConsoleArch", side = Vector3.left, offset = 0.012f, outward = V(-0.35f, 0.75f, -0.55f), power = 1f, start = 0.1f, points = new[] {
                V(0.130f, 1.014f, 0.520f), V(0.131f, 1.009f, 0.479f), V(0.132f, 1.004f, 0.454f), V(0.135f, 0.997f, 0.429f), V(0.138f, 0.989f, 0.404f),
                V(0.142f, 0.979f, 0.379f), V(0.145f, 0.968f, 0.356f), V(0.149f, 0.955f, 0.330f), V(0.152f, 0.938f, 0.299f), V(0.156f, 0.911f, 0.257f),
                V(0.159f, 0.875f, 0.208f), V(0.158f, 0.839f, 0.159f), V(0.156f, 0.815f, 0.126f), V(0.153f, 0.792f, 0.092f), V(0.150f, 0.774f, 0.060f), V(0.146f, 0.762f, 0.024f) } },
            new Line { name = "GloveBox", side = V(0f, -1f, -0.3f), offset = 0.020f, outward = V(0f, 0.2f, -1f), power = 0.9f, start = 0.3f, points = new[] {
                V(0.215f, 0.980f, 0.436f), V(0.310f, 0.981f, 0.443f), V(0.465f, 0.980f, 0.445f), V(0.593f, 0.979f, 0.447f), V(0.696f, 0.978f, 0.448f), V(0.775f, 0.977f, 0.447f) } }
        };

        private static Vector3[] UpperDoor(float s) => new[] {
            V(0.861f * s, 1.151f, 0.485f), V(0.846f * s, 1.146f, 0.421f), V(0.855f * s, 1.138f, 0.360f), V(0.864f * s, 1.127f, 0.293f), V(0.871f * s, 1.114f, 0.235f),
            V(0.879f * s, 1.098f, 0.176f), V(0.886f * s, 1.079f, 0.117f), V(0.892f * s, 1.060f, 0.063f), V(0.897f * s, 1.039f, 0.010f), V(0.902f * s, 1.015f, -0.046f),
            V(0.905f * s, 0.996f, -0.098f), V(0.907f * s, 0.979f, -0.150f), V(0.908f * s, 0.966f, -0.204f), V(0.906f * s, 0.959f, -0.268f), V(0.902f * s, 0.954f, -0.339f),
            V(0.894f * s, 0.952f, -0.424f), V(0.885f * s, 0.951f, -0.509f) };

        // Lamps under the dashboard: only their light shows
        private static readonly (Vector3 pos, Vector3 dir, float power)[] Lamps =
        {
            (V(-0.60f, 0.66f, 0.66f), Vector3.down, 1.10f), (V(-0.34f, 0.66f, 0.66f), Vector3.down, 1.10f),
            (V(0.34f, 0.66f, 0.60f), Vector3.down, 1.10f), (V(0.62f, 0.66f, 0.60f), Vector3.down, 1.10f)
        };

        private struct Source { public Vector3 pos, normal; public float power; }

        [MenuItem("Tools/Endless Car Driving/Build Cabin Ambient Light")]
        public static void BuildMenu() => Debug.Log("[CockpitAmbientBuilder] " + Build());

        public static string Build()
        {
            if (Application.isPlaying) return "Leave Play mode first";
            var car = Object.FindAnyObjectByType<VRCarController>(FindObjectsInactive.Include);
            if (car == null) return "No VRCarController in the open scene";
            Transform root = car.transform, body = root.Find("Car");
            if (body == null) return "The player car has no 'Car' child";

            var log = new StringBuilder();
            GameObject temp = null;
            bool backfaces = Physics.queriesHitBackfaces;
            try
            {
                Physics.queriesHitBackfaces = true;
                temp = CopyColliders(root, body);
                Physics.SyncTransforms();

                Mesh line = new Mesh { name = "AmbientLines" }, glow = new Mesh { name = "AmbientGlow" };
                List<Source> sources = BuildLines(root, line, glow, log);
                Texture3D volume = Bake(root, sources, log);

                AssetDatabase.DeleteAsset(AssetPath);
                AssetDatabase.CreateAsset(volume, AssetPath);
                AssetDatabase.AddObjectToAsset(line, AssetPath);
                AssetDatabase.AddObjectToAsset(glow, AssetPath);

                var light = car.GetComponent<CockpitAmbientLight>();
                if (light == null) light = Undo.AddComponent<CockpitAmbientLight>(car.gameObject);
                light.SetBake(body.GetComponentInChildren<MeshRenderer>().gameObject.layer, line, glow, StripMaterial(LineMatPath, false), StripMaterial(GlowMatPath, true), volume, VolumeMin, VolumeSize);
                EditorUtility.SetDirty(light);
                EditorSceneManager.MarkSceneDirty(car.gameObject.scene);
                AssetDatabase.SaveAssets();
                log.Append($"lines {line.triangles.Length / 3} tris, glow {glow.triangles.Length / 3} tris, layer {car.gameObject.layer}");
            }
            finally
            {
                Physics.queriesHitBackfaces = backfaces;
                if (temp != null) Object.DestroyImmediate(temp);
            }
            return log.ToString();
        }

        private static GameObject CopyColliders(Transform root, Transform body)
        {
            var holder = new GameObject("AmbientBakeColliders") { hideFlags = HideFlags.HideAndDontSave };
            foreach (MeshRenderer mr in body.GetComponentsInChildren<MeshRenderer>(false))
            {
                var mf = mr.GetComponent<MeshFilter>();
                if (!mr.enabled || mf == null || mf.sharedMesh == null || mr.sharedMaterial == null || mr.sharedMaterial.renderQueue > 2500) continue;
                string path = AnimationUtility.CalculateTransformPath(mr.transform, root);
                if (path.Contains("WHEEL_") || path.Contains("STEER_") || path.Contains("Wiper") || path.Contains("stiches")) continue;
                var go = new GameObject(mr.name) { layer = TempLayer, hideFlags = HideFlags.HideAndDontSave };
                go.transform.SetParent(holder.transform, false);
                go.transform.SetPositionAndRotation(mr.transform.position, mr.transform.rotation);
                go.transform.localScale = mr.transform.lossyScale;
                go.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
            }
            return holder;
        }

        // =====================================================================
        // LINES
        // =====================================================================
        private static List<Source> BuildLines(Transform root, Mesh lineMesh, Mesh glowMesh, StringBuilder log)
        {
            const float step = 0.014f, halfWidth = 0.0028f, height = 0.0026f;
            var sources = new List<Source>();
            var lv = new List<Vector3>(); var ln = new List<Vector3>(); var lu = new List<Vector4>(); var li = new List<int>();
            var gv = new List<Vector3>(); var gn = new List<Vector3>(); var gu = new List<Vector4>(); var gi = new List<int>();

            foreach (Line l in Lines)
            {
                List<Vector3> path = Resample(l.points, step);
                int n = path.Count, missed = 0;
                var pos = new Vector3[n]; var nor = new Vector3[n];
                Vector3 outward = l.outward.normalized;
                for (int i = 0; i < n; i++)
                {
                    Vector3 along = (path[Mathf.Min(i + 1, n - 1)] - path[Mathf.Max(i - 1, 0)]).normalized;
                    Vector3 side = Vector3.ProjectOnPlane(l.side, along).normalized;
                    Vector3 from = path[i] + side * l.offset + outward * 0.05f;
                    if (Physics.Raycast(root.TransformPoint(from), -root.TransformDirection(outward), out RaycastHit hit, 0.09f, 1 << TempLayer))
                    {
                        pos[i] = root.InverseTransformPoint(hit.point);
                        nor[i] = root.InverseTransformDirection(hit.normal);
                        if (Vector3.Dot(nor[i], outward) < 0f) nor[i] = -nor[i];
                    }
                    else { pos[i] = Vector3.positiveInfinity; missed++; }
                }
                Repair(pos, nor, path, outward);
                // The surface has edges and tiny steps, a light guide does not. Smooth, but never sink into the panel.
                for (int pass = 0; pass < 4; pass++)
                {
                    var p2 = (Vector3[])pos.Clone(); var n2 = (Vector3[])nor.Clone();
                    for (int i = 1; i < n - 1; i++)
                    {
                        p2[i] = (pos[i - 1] + pos[i] * 2f + pos[i + 1]) * 0.25f;
                        p2[i] += nor[i] * Mathf.Max(0f, Vector3.Dot(pos[i] - p2[i], nor[i]));
                        n2[i] = (nor[i - 1] + nor[i] * 2f + nor[i + 1]).normalized;
                    }
                    pos = p2; nor = n2;
                }

                int lb = lv.Count, gb = gv.Count;
                float length = 0f;
                for (int i = 1; i < n; i++) length += Vector3.Distance(pos[i], pos[i - 1]);
                float run = 0f;
                for (int i = 0; i < n; i++)
                {
                    if (i > 0) run += Vector3.Distance(pos[i], pos[i - 1]);
                    Vector3 along = (pos[Mathf.Min(i + 1, n - 1)] - pos[Mathf.Max(i - 1, 0)]).normalized;
                    Vector3 up = Vector3.ProjectOnPlane(nor[i], along).normalized, side = Vector3.Cross(up, along);
                    float t = Mathf.Lerp(l.start, 1f, run / length);
                    float taper = Mathf.Clamp01(Mathf.Min(run, length - run) / 0.02f);
                    for (int k = 0; k < 4; k++)
                    {
                        float x = k == 0 ? -1f : k == 1 ? -0.45f : k == 2 ? 0.45f : 1f;
                        lv.Add(pos[i] + side * (x * halfWidth * Mathf.Lerp(0.3f, 1f, taper)) + up * (k == 0 || k == 3 ? -0.001f : height));
                        ln.Add(along); lu.Add(new Vector4(x, t, 1f, 0f));
                    }
                    float fade = Mathf.SmoothStep(0f, 1f, Mathf.Min(run, length - run) / 0.05f);
                    for (int k = 0; k < 2; k++)
                    {
                        gv.Add(pos[i] + up * height); gn.Add(along); gu.Add(new Vector4(k == 0 ? -1f : 1f, t, Mathf.Lerp(0f, 1f, fade), 0f));
                    }
                    if (i == n - 1) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int a = lb + i * 4 + k;
                        li.AddRange(new[] { a, a + 4, a + 1, a + 1, a + 4, a + 5 });
                    }
                    int g = gb + i * 2;
                    gi.AddRange(new[] { g, g + 2, g + 1, g + 1, g + 2, g + 3 });
                }

                int every = 4;
                for (int i = every / 2; i < n; i += every)
                    sources.Add(new Source { pos = pos[i] + nor[i] * 0.012f, normal = nor[i], power = l.power * step * every * Output });
                log.AppendLine($"{l.name}: {length:F2} m, {n} points, {missed} missed the surface");
            }
            foreach (var (pos, dir, power) in Lamps) sources.Add(new Source { pos = pos, normal = dir, power = power * Output });

            Fill(lineMesh, lv, ln, lu, li);
            Fill(glowMesh, gv, gn, gu, gi);
            glowMesh.bounds = new Bounds(glowMesh.bounds.center, glowMesh.bounds.size + Vector3.one * 0.12f);
            return sources;
        }

        private static void Fill(Mesh m, List<Vector3> v, List<Vector3> n, List<Vector4> uv, List<int> tri)
        {
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
            m.RecalculateBounds();
        }

        // Points that missed, or that hit something far from their neighbours, are put between the good ones
        private static void Repair(Vector3[] pos, Vector3[] nor, List<Vector3> path, Vector3 outward)
        {
            int n = pos.Length;
            var good = new bool[n];
            for (int i = 0; i < n; i++) good[i] = !float.IsInfinity(pos[i].x) && Vector3.Distance(pos[i], path[i]) < 0.045f;
            for (int i = 0; i < n; i++)
            {
                if (good[i]) continue;
                int a = i, b = i;
                while (a >= 0 && !good[a]) a--;
                while (b < n && !good[b]) b++;
                if (a < 0 && b >= n) { pos[i] = path[i]; nor[i] = outward; continue; }
                if (a < 0) { pos[i] = pos[b] + (path[i] - path[b]); nor[i] = nor[b]; }
                else if (b >= n) { pos[i] = pos[a] + (path[i] - path[a]); nor[i] = nor[a]; }
                else { float t = (i - a) / (float)(b - a); pos[i] = Vector3.Lerp(pos[a], pos[b], t); nor[i] = Vector3.Slerp(nor[a], nor[b], t); }
            }
        }

        private static List<Vector3> Resample(Vector3[] p, float step)
        {
            var dense = new List<Vector3>();
            for (int i = 0; i < p.Length - 1; i++)
            {
                Vector3 a = p[Mathf.Max(i - 1, 0)], b = p[i], c = p[i + 1], d = p[Mathf.Min(i + 2, p.Length - 1)];
                // Tangents scaled to the segment, because the spacing of the points varies a lot
                float len = Vector3.Distance(b, c);
                Vector3 m0 = (c - a).normalized * len, m1 = (d - b).normalized * len;
                for (int k = 0; k < 16; k++)
                {
                    float t = k / 16f, t2 = t * t, t3 = t2 * t;
                    dense.Add(b * (2 * t3 - 3 * t2 + 1) + m0 * (t3 - 2 * t2 + t) + c * (-2 * t3 + 3 * t2) + m1 * (t3 - t2));
                }
            }
            dense.Add(p[p.Length - 1]);
            float total = 0f;
            for (int i = 1; i < dense.Count; i++) total += Vector3.Distance(dense[i], dense[i - 1]);
            int count = Mathf.Max(2, Mathf.RoundToInt(total / step) + 1);
            var result = new List<Vector3> { dense[0] };
            float want = total / (count - 1), walked = 0f;
            for (int i = 1; i < dense.Count && result.Count < count - 1; i++)
            {
                float d = Vector3.Distance(dense[i], dense[i - 1]);
                while (d > 0f && walked + d >= want * result.Count && result.Count < count - 1)
                    result.Add(Vector3.Lerp(dense[i - 1], dense[i], (want * result.Count - walked) / d));
                walked += d;
            }
            result.Add(dense[dense.Count - 1]);
            return result;
        }

        // =====================================================================
        // LIGHT
        // =====================================================================
        private static Texture3D Bake(Transform root, List<Source> sources, StringBuilder log)
        {
            int w = Cells.x, h = Cells.y, d = Cells.z, total = w * h * d;
            var sum = new float[total];
            var dir = new Vector3[total];
            var open = new bool[total];
            var cell = new Vector3(VolumeSize.x / w, VolumeSize.y / h, VolumeSize.z / d);
            Vector3 Center(int i) => VolumeMin + Vector3.Scale(new Vector3(i % w + 0.5f, i / w % h + 0.5f, i / (w * h) + 0.5f), cell);

            var query = new QueryParameters(1 << TempLayer, false, QueryTriggerInteraction.Ignore, true);
            Matrix4x4 toWorld = root.localToWorldMatrix;
            foreach (Source s in sources)
            {
                var commands = new NativeArray<RaycastCommand>(total, Allocator.TempJob);
                var hits = new NativeArray<RaycastHit>(total, Allocator.TempJob);
                for (int i = 0; i < total; i++)
                {
                    // From the light outwards, so a cell inside a panel is dark
                    Vector3 v = Center(i) - s.pos;
                    float dist = v.magnitude;
                    commands[i] = new RaycastCommand(toWorld.MultiplyPoint3x4(s.pos), toWorld.MultiplyVector(v / Mathf.Max(dist, 1e-4f)), query, dist);
                }
                RaycastCommand.ScheduleBatch(commands, hits, 512, 1).Complete();
                for (int i = 0; i < total; i++)
                {
                    Vector3 v = Center(i) - s.pos;
                    float dist = v.magnitude;
                    bool clear = hits[i].colliderEntityId == EntityId.None;
                    open[i] |= clear;
                    // A little of it gets around corners, as light bouncing off the panels would
                    float vis = clear ? 1f : 0.05f;
                    float facing = 0.3f + 0.7f * Mathf.Max(0f, Vector3.Dot(v / Mathf.Max(dist, 1e-4f), s.normal));
                    float e = s.power * vis * facing / (dist * dist + 0.0016f);
                    sum[i] += e;
                    dir[i] -= v / Mathf.Max(dist, 1e-4f) * e;
                }
                commands.Dispose(); hits.Dispose();
            }

            // Cells inside panels take over the light in front of them, or the filtering would draw dark borders on the surface
            var filled = (float[])sum.Clone(); var filledDir = (Vector3[])dir.Clone();
            for (int i = 0; i < total; i++)
            {
                if (open[i]) continue;
                int x = i % w, y = i / w % h, z = i / (w * h), c = 0;
                float a = 0f; Vector3 b = Vector3.zero;
                for (int k = 0; k < 27; k++)
                {
                    int nx = x + k % 3 - 1, ny = y + k / 3 % 3 - 1, nz = z + k / 9 - 1;
                    if (nx < 0 || ny < 0 || nz < 0 || nx >= w || ny >= h || nz >= d) continue;
                    int j = nx + w * (ny + h * nz);
                    if (!open[j]) continue;
                    a += sum[j]; b += dir[j]; c++;
                }
                if (c > 0) { filled[i] = a / c; filledDir[i] = b / c; }
            }

            var px = new Color32[total];
            float max = 0f;
            for (int i = 0; i < total; i++)
            {
                int x = i % w, y = i / w % h, z = i / (w * h);
                bool border = x == 0 || y == 0 || z == 0 || x == w - 1 || y == h - 1 || z == d - 1;
                float e = border ? 0f : filled[i];
                max = Mathf.Max(max, e);
                Vector3 n = filled[i] > 1e-5f ? filledDir[i] / filled[i] : Vector3.zero;
                px[i] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, Mathf.Sqrt(Mathf.Clamp01(e / LightRange)));
            }
            var tex = new Texture3D(w, h, d, TextureFormat.RGBA32, false) { name = "CockpitAmbient", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px);
            tex.Apply(false, false);
            log.AppendLine($"{sources.Count} sources, {total} cells, {open.Count(o => o)} lit, brightest {max:F2}, median of lit {filled.Where((f, i) => open[i]).OrderBy(f => f).ElementAt(open.Count(o => o) / 2):F3}");
            return tex;
        }

        private static Material StripMaterial(string path, bool halo)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("EndlessCarDriving/URP_CabinAmbientStrip"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetFloat("_Halo", halo ? 1f : 0f);
            mat.SetFloat("_DstBlend", (float)(halo ? BlendMode.One : BlendMode.Zero));
            mat.SetFloat("_ZWrite", halo ? 0f : 1f);
            mat.SetOverrideTag("RenderType", halo ? "Transparent" : "Opaque");
            mat.renderQueue = halo ? (int)RenderQueue.Transparent - 50 : (int)RenderQueue.Geometry;
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
