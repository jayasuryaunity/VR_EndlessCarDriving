using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Draws only the triangles of the player car that can be seen from the driver's seat, baked by CockpitVisibilityBaker.
    /// The large meshes are cut into the part ahead and two parts behind the seat, so looking at the road skips the rear seats.
    /// As soon as the head leaves the baked volume (leaning out of the window, standing up) the complete car is drawn again.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public sealed class CockpitVisibilitySet : MonoBehaviour
    {
        [Serializable]
        public struct Group
        {
            public Mesh mesh;             // visible triangles of every static part with one material, in the space of bakeRoot
            public MeshRenderer source;   // a part it was made from: supplies the material, probe and light settings
        }

        [SerializeField] private Transform bakeRoot;
        [SerializeField] private Group[] groups;
        [SerializeField] private Mesh shadowMesh;            // triangles any light direction can reach
        [SerializeField] private Material[] shadowMaterials; // one per submesh of shadowMesh
        [SerializeField] private MeshRenderer[] replaced;    // static parts the groups stand in for
        [SerializeField] private MeshRenderer[] unseen;      // moving parts that never show from the seat (wheels, calipers)
        [SerializeField] private Vector3 headCenter;         // in the space of this transform
        [SerializeField] private Vector3 headExtents;

        private const int SplitTriangles = 3000;  // smaller meshes are not worth more draw calls
        private const float RearOffset = 0.25f;   // the cut, this far behind the middle of the head volume

        private readonly List<MeshRenderer> groupRenderers = new List<MeshRenderer>();
        private readonly List<MeshRenderer> groupSources = new List<MeshRenderer>(); // same order as groupRenderers
        private readonly List<Mesh> pieces = new List<Mesh>();
        private MeshRenderer shadowRenderer;
        private ShadowCastingMode[] unseenShadows;
        private HashSet<MeshRenderer> covered;
        private Transform head;
        private bool seated;

        public bool Seated => seated;

        /// <summary>True when the part is already handled here, so VRInteriorPerformanceCuller leaves it alone.</summary>
        public bool Covers(MeshRenderer mr)
        {
            if (covered == null) covered = new HashSet<MeshRenderer>(replaced ?? Array.Empty<MeshRenderer>());
            return enabled && covered.Contains(mr);
        }

#if UNITY_EDITOR
        public void SetBake(Transform root, Group[] g, Mesh shadow, Material[] shadowMats, MeshRenderer[] statics, MeshRenderer[] hidden, Vector3 center, Vector3 extents)
        {
            bakeRoot = root; groups = g; shadowMesh = shadow; shadowMaterials = shadowMats;
            replaced = statics; unseen = hidden; headCenter = center; headExtents = extents;
        }
#endif

        private void Start()
        {
            if (bakeRoot == null || groups == null || groups.Length == 0) { enabled = false; return; }

            foreach (Group group in groups)
            {
                if (!group.mesh.isReadable || group.mesh.GetIndexCount(0) / 3 < SplitTriangles)
                {
                    AddGroupPart(group.mesh, group.source);
                    continue;
                }
                foreach (Mesh piece in Split(group.mesh))
                {
                    pieces.Add(piece);
                    AddGroupPart(piece, group.source);
                }
            }
            if (shadowMesh != null && transform.Find("CarModel/PlayerShadowProxy") == null && transform.Find("PlayerShadowProxy") == null)
            {
                shadowRenderer = NewPart("Cockpit_Shadow", shadowMesh, gameObject.layer);
                shadowRenderer.sharedMaterials = shadowMaterials;
                shadowRenderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
            unseenShadows = new ShadowCastingMode[unseen.Length];
            for (int i = 0; i < unseen.Length; i++)
                if (unseen[i] != null) unseenShadows[i] = unseen[i].shadowCastingMode;

            Apply(false);
        }

        private void AddGroupPart(Mesh mesh, MeshRenderer src)
        {
            MeshRenderer mr = NewPart("Cockpit_" + mesh.name, mesh, src.gameObject.layer);
            mr.sharedMaterial = src.sharedMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = src.receiveShadows;
            mr.lightProbeUsage = src.lightProbeUsage;
            mr.reflectionProbeUsage = src.reflectionProbeUsage;
            mr.probeAnchor = src.probeAnchor;
            groupRenderers.Add(mr);
            groupSources.Add(src);
        }

        /// <summary>Sorts every triangle into ahead, behind on the left or behind on the right of the head. None is lost or changed.</summary>
        private List<Mesh> Split(Mesh mesh)
        {
            Vector3[] vertices = mesh.vertices, normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            Vector2[] uv = mesh.uv;
            Color[] colors = mesh.colors;
            int[] triangles = mesh.triangles;

            Matrix4x4 toCar = transform.worldToLocalMatrix * bakeRoot.localToWorldMatrix;
            var place = new Vector3[vertices.Length];
            for (int i = 0; i < place.Length; i++)
            {
                place[i] = toCar.MultiplyPoint3x4(vertices[i]);
                if (bakeRoot.localScale.x < 0f) place[i].x = -place[i].x;
            }

            float cut = headCenter.z - RearOffset;
            var indices = new[] { new List<int>(triangles.Length), new List<int>(), new List<int>() };
            for (int t = 0; t < triangles.Length; t += 3)
            {
                Vector3 a = place[triangles[t]], b = place[triangles[t + 1]], c = place[triangles[t + 2]];
                bool ahead = a.z >= cut || b.z >= cut || c.z >= cut;
                List<int> list = indices[ahead ? 0 : (a.x + b.x + c.x) / 3f <= headCenter.x ? 1 : 2];
                for (int k = 0; k < 3; k++) list.Add(triangles[t + k]);
            }

            var result = new List<Mesh>(3);
            var map = new int[vertices.Length];
            string[] names = { "_Front", "_RearL", "_RearR" };
            for (int p = 0; p < indices.Length; p++)
            {
                List<int> list = indices[p];
                if (list.Count == 0) continue;
                Array.Fill(map, -1);
                var used = new List<int>();
                for (int i = 0; i < list.Count; i++)
                {
                    int v = list[i];
                    if (map[v] < 0) { map[v] = used.Count; used.Add(v); }
                    list[i] = map[v];
                }

                T[] Pick<T>(T[] all)
                {
                    if (all.Length != vertices.Length) return null;
                    var part = new T[used.Count];
                    for (int i = 0; i < part.Length; i++) part[i] = all[used[i]];
                    return part;
                }
                var piece = new Mesh { name = mesh.name + names[p], hideFlags = HideFlags.DontSave, indexFormat = used.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                piece.vertices = Pick(vertices);
                piece.normals = Pick(normals);
                piece.tangents = Pick(tangents);
                piece.uv = Pick(uv);
                piece.colors = Pick(colors);
                piece.SetTriangles(list, 0);
                piece.RecalculateBounds();
                result.Add(piece);
            }
            return result;
        }

        private void OnDestroy()
        {
            foreach (Mesh piece in pieces) Destroy(piece);
            pieces.Clear();
        }

        private MeshRenderer NewPart(string partName, Mesh mesh, int layer)
        {
            var go = new GameObject(partName) { layer = layer };
            go.transform.SetParent(bakeRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            return go.AddComponent<MeshRenderer>();
        }

        private void OnDisable()
        {
            if (groupRenderers.Count > 0) Apply(false);
        }

        private void LateUpdate()
        {
            if (head == null)
            {
                Camera main = Camera.main;
                if (main == null) return;
                head = main.transform;
            }

            Vector3 p = transform.InverseTransformPoint(head.position);
            if (bakeRoot.localScale.x < 0f) p.x = -p.x; // right-hand drive: the car model is mirrored
            p -= headCenter;
            // A little slack on the way out keeps it from switching back and forth at the border
            float slack = seated ? 0.015f : 0f;
            bool inside = Mathf.Abs(p.x) <= headExtents.x + slack && Mathf.Abs(p.y) <= headExtents.y + slack && Mathf.Abs(p.z) <= headExtents.z + slack;
            if (inside != seated) Apply(inside);

            if (!seated) return;
            for (int i = 0; i < groupRenderers.Count; i++)
            {
                // The paint picker swaps the material of the original parts
                Material m = groupSources[i].sharedMaterial;
                if (groupRenderers[i].sharedMaterial != m) groupRenderers[i].sharedMaterial = m;
            }
        }

        private void Apply(bool inSeat)
        {
            seated = inSeat;
            foreach (MeshRenderer mr in groupRenderers)
                if (mr != null) mr.enabled = inSeat;
            if (shadowRenderer != null) shadowRenderer.enabled = inSeat;
            foreach (MeshRenderer mr in replaced)
                if (mr != null) mr.forceRenderingOff = inSeat;
            for (int i = 0; i < unseen.Length; i++)
            {
                if (unseen[i] == null) continue;
                if (unseenShadows[i] == ShadowCastingMode.Off) unseen[i].forceRenderingOff = inSeat;
                else unseen[i].shadowCastingMode = inSeat ? ShadowCastingMode.ShadowsOnly : unseenShadows[i];
            }
        }
    }
}
