using System.Collections.Generic;
using UnityEngine;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Keeps the printed labels of the cabin readable while the car model is mirrored for right-hand drive: every label is a
    /// small flat patch of the mesh, and its texture coordinates are turned around left to right.
    /// </summary>
    public sealed class MirroredLabelFlipper
    {
        private struct Label
        {
            public Rect uv;
            public Bounds place; // in the space of the car
        }

        private const int MaxLabelTriangles = 12;
        private const float MinUvArea = 4e-4f, MinUvFill = 0.7f; // plain trims use a tiny or ragged piece of the texture

        private static readonly string[] LabelMaterials = { "Material_8", "CSR2_InteriorA", "CSR2_Interior" };

        private readonly Transform car;
        private readonly Dictionary<MeshFilter, Mesh> originals = new Dictionary<MeshFilter, Mesh>();
        private readonly List<Mesh> copies = new List<Mesh>();

        public MirroredLabelFlipper(Transform car) => this.car = car;

        public void Restore()
        {
            foreach (var pair in originals)
                if (pair.Key != null) pair.Key.sharedMesh = pair.Value;
            originals.Clear();
            foreach (var mesh in copies) Object.Destroy(mesh);
            copies.Clear();
        }

        /// <summary>Turns the labels of every mesh of the model around, except below <paramref name="skip"/>.</summary>
        public void Flip(Transform model, Transform skip)
        {
            foreach (string materialName in LabelMaterials)
            {
                // Merged and trimmed copies of the parts may hold only a piece of a label, so its full size is taken from the parts
                var parts = new List<MeshFilter>();
                var merged = new List<MeshFilter>();
                foreach (var mf in car.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null || !mf.sharedMesh.isReadable || skip != null && mf.transform.IsChildOf(skip)) continue;
                    if (!mf.TryGetComponent(out MeshRenderer mr) || mr.sharedMaterial == null || mr.sharedMaterial.name != materialName) continue;
                    bool isMerged = mf.name.StartsWith("Cockpit_") || mf.name.StartsWith("VRCarBatch_");
                    if (isMerged) merged.Add(mf);
                    else if (mf.transform.IsChildOf(model)) parts.Add(mf);
                }

                var labels = new List<Label>();
                foreach (var mf in parts) Process(mf, labels, collect: true);
                foreach (var mf in merged) Process(mf, labels, collect: false);
            }
        }

        /// <summary>Turns a plain picture around.</summary>
        public void FlipWhole(MeshFilter mf)
        {
            Vector2[] uv = mf.sharedMesh.uv;
            for (int i = 0; i < uv.Length; i++) uv[i].x = 1f - uv[i].x;
            Replace(mf, uv);
        }

        private void Replace(MeshFilter mf, Vector2[] uv)
        {
            var copy = Object.Instantiate(mf.sharedMesh);
            copy.name = mf.sharedMesh.name + "_LabelsFlipped";
            copy.uv = uv;
            originals[mf] = mf.sharedMesh;
            copies.Add(copy);
            mf.sharedMesh = copy;
        }

        private void Process(MeshFilter mf, List<Label> labels, bool collect)
        {
            Mesh mesh = mf.sharedMesh;
            Vector3[] vertices = mesh.vertices;
            Vector2[] uv = mesh.uv;
            int[] triangles = mesh.triangles;
            if (uv.Length != vertices.Length) return;

            // Patches: triangles that share vertices
            var parent = new int[vertices.Length];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            for (int t = 0; t < triangles.Length; t += 3)
            {
                parent[Find(parent, triangles[t])] = Find(parent, triangles[t + 1]);
                parent[Find(parent, triangles[t + 1])] = Find(parent, triangles[t + 2]);
            }
            var triangleCount = new int[vertices.Length];
            var uvArea = new float[vertices.Length];
            for (int t = 0; t < triangles.Length; t += 3)
            {
                int p = Find(parent, triangles[t]);
                Vector2 a = uv[triangles[t]], ab = uv[triangles[t + 1]] - a, ac = uv[triangles[t + 2]] - a;
                triangleCount[p]++;
                uvArea[p] += Mathf.Abs(ab.x * ac.y - ab.y * ac.x) * 0.5f;
            }
            var patches = new Dictionary<int, List<int>>();
            for (int i = 0; i < vertices.Length; i++)
            {
                int p = Find(parent, i);
                if (triangleCount[p] == 0 || triangleCount[p] > MaxLabelTriangles) continue;
                if (!patches.TryGetValue(p, out var list)) patches[p] = list = new List<int>();
                list.Add(i);
            }

            Matrix4x4 toCar = car.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            bool changed = false;
            foreach (var patch in patches)
            {
                List<int> list = patch.Value;
                Vector2 min = uv[list[0]], max = min;
                var place = new Bounds(toCar.MultiplyPoint3x4(vertices[list[0]]), Vector3.zero);
                foreach (int i in list)
                {
                    min = Vector2.Min(min, uv[i]);
                    max = Vector2.Max(max, uv[i]);
                    place.Encapsulate(toCar.MultiplyPoint3x4(vertices[i]));
                }
                Rect rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);

                if (collect)
                {
                    float box = rect.width * rect.height;
                    if (box < MinUvArea || uvArea[patch.Key] < box * MinUvFill) continue;
                    place.Expand(0.004f);
                    labels.Add(new Label { uv = rect, place = place });
                }
                else if (!FindLabel(labels, rect, place, out rect)) continue;

                foreach (int i in list) uv[i].x = rect.xMin + rect.xMax - uv[i].x;
                changed = true;
            }
            if (changed) Replace(mf, uv);
        }

        private static bool FindLabel(List<Label> labels, Rect uv, Bounds place, out Rect full)
        {
            const float slack = 0.002f;
            foreach (var label in labels)
            {
                full = label.uv;
                if (uv.xMin > full.xMin - slack && uv.xMax < full.xMax + slack && uv.yMin > full.yMin - slack && uv.yMax < full.yMax + slack
                    && label.place.Contains(place.min) && label.place.Contains(place.max)) return true;
            }
            full = default;
            return false;
        }

        private static int Find(int[] parent, int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
    }
}