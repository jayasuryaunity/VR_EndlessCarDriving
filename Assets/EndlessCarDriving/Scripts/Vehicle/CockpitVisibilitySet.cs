using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Draws only the triangles of the player car that can be seen from the driver's seat, baked by CockpitVisibilityBaker.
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

        private MeshRenderer[] groupRenderers;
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

            groupRenderers = new MeshRenderer[groups.Length];
            for (int i = 0; i < groups.Length; i++)
            {
                MeshRenderer src = groups[i].source;
                MeshRenderer mr = NewPart("Cockpit_" + groups[i].mesh.name, groups[i].mesh, src.gameObject.layer);
                mr.sharedMaterial = src.sharedMaterial;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = src.receiveShadows;
                mr.lightProbeUsage = src.lightProbeUsage;
                mr.reflectionProbeUsage = src.reflectionProbeUsage;
                mr.probeAnchor = src.probeAnchor;
                groupRenderers[i] = mr;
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

        private MeshRenderer NewPart(string partName, Mesh mesh, int layer)
        {
            var go = new GameObject(partName) { layer = layer };
            go.transform.SetParent(bakeRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            return go.AddComponent<MeshRenderer>();
        }

        private void OnDisable()
        {
            if (groupRenderers != null) Apply(false);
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
            for (int i = 0; i < groups.Length; i++)
            {
                // The paint picker swaps the material of the original parts
                Material m = groups[i].source.sharedMaterial;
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
