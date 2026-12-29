using System;
using UnityEngine;
using Oculus.Interaction.Surfaces;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Closed-form analytical ISurfacePatch and IBounds adapter for CurvedSpatialPanel cylinder arcs.
    /// Provides exact UV mapping and driver-facing inward normals for Meta XR Ray and Poke interactors.
    /// </summary>
    [RequireComponent(typeof(CurvedSpatialPanel))]
    public class CurvedSpatialSurface : MonoBehaviour, ISurfacePatch, IBounds
    {
        private sealed class BackingCylinderSurface : ISurface, IBounds
        {
            private readonly CurvedSpatialSurface owner;

            public BackingCylinderSurface(CurvedSpatialSurface owner)
            {
                this.owner = owner;
            }

            public Transform Transform => owner.Transform;
            public Bounds Bounds => owner.Bounds;

            public bool Raycast(in Ray ray, out SurfaceHit hit, float maxDistance = 0f) =>
                owner.RaycastInternal(ray, out hit, maxDistance, clampedToPatch: false);

            public bool ClosestSurfacePoint(in Vector3 point, out SurfaceHit hit, float maxDistance = 0f) =>
                owner.ClosestPointInternal(point, out hit, maxDistance, clampedToPatch: false);
        }

        [SerializeField] private CurvedSpatialPanel panel;
        private BackingCylinderSurface backingSurface;
        private Renderer cachedRenderer;

        /// <summary>Optional shape of the panel in its UV space: rays pass through where it returns false.</summary>
        public Func<Vector2, bool> HitShape { get; set; }

        public Transform Transform => panel != null ? panel.transform : transform;

        public ISurface BackingSurface
        {
            get
            {
                if (backingSurface == null) backingSurface = new BackingCylinderSurface(this);
                return backingSurface;
            }
        }

        public Bounds Bounds
        {
            get
            {
                if (cachedRenderer == null) cachedRenderer = GetComponent<Renderer>();
                return cachedRenderer != null ? cachedRenderer.bounds : new Bounds(transform.position, Vector3.one * 0.5f);
            }
        }

        private void Awake()
        {
            if (panel == null) panel = GetComponent<CurvedSpatialPanel>();
            cachedRenderer = GetComponent<Renderer>();
            backingSurface = new BackingCylinderSurface(this);
        }

        public bool Raycast(in Ray ray, out SurfaceHit hit, float maxDistance = 0f) =>
            RaycastInternal(ray, out hit, maxDistance, clampedToPatch: true);

        public bool ClosestSurfacePoint(in Vector3 point, out SurfaceHit hit, float maxDistance = 0f) =>
            ClosestPointInternal(point, out hit, maxDistance, clampedToPatch: true);

        public bool TryWorldPointToUV(Vector3 worldPoint, out Vector2 uv)
        {
            if (panel == null) panel = GetComponent<CurvedSpatialPanel>();
            if (panel == null || panel.Radius <= 0.001f || panel.ArcAngleDegrees <= 0.01f || panel.Height <= 0.001f)
            {
                uv = default;
                return false;
            }

            Vector3 localPt = Transform.InverseTransformPoint(worldPoint);
            float ang = Mathf.Atan2(localPt.x, localPt.z + panel.Radius);
            float halfRad = panel.ArcAngleDegrees * 0.5f * Mathf.Deg2Rad;
            float halfH = panel.Height * 0.5f;

            float u = Mathf.InverseLerp(-halfRad, halfRad, ang);
            float v = Mathf.InverseLerp(-halfH, halfH, localPt.y);
            uv = new Vector2(u, v);
            return true;
        }

        private bool ClosestPointInternal(in Vector3 worldPoint, out SurfaceHit hit, float maxDistance, bool clampedToPatch)
        {
            hit = new SurfaceHit();
            if (panel == null) panel = GetComponent<CurvedSpatialPanel>();
            if (panel == null || panel.Radius <= 0.001f) return false;

            float radius = panel.Radius;
            float halfRad = panel.ArcAngleDegrees * 0.5f * Mathf.Deg2Rad;
            float halfH = panel.Height * 0.5f;

            Vector3 localPt = Transform.InverseTransformPoint(worldPoint);
            float ang = Mathf.Atan2(localPt.x, localPt.z + radius);
            float y = localPt.y;

            if (clampedToPatch)
            {
                ang = Mathf.Clamp(ang, -halfRad, halfRad);
                y = Mathf.Clamp(y, -halfH, halfH);
            }

            Vector3 surfLocal = new Vector3(Mathf.Sin(ang) * radius, y, Mathf.Cos(ang) * radius - radius);
            Vector3 normLocal = new Vector3(-Mathf.Sin(ang), 0f, -Mathf.Cos(ang));

            Vector3 worldSurf = Transform.TransformPoint(surfLocal);
            float dist = Vector3.Distance(worldPoint, worldSurf);
            if (maxDistance > 0f && dist > maxDistance)
                return false;

            hit.Point = worldSurf;
            hit.Normal = Transform.TransformDirection(normLocal).normalized;
            hit.Distance = dist;
            return true;
        }

        private bool RaycastInternal(in Ray worldRay, out SurfaceHit hit, float maxDistance, bool clampedToPatch)
        {
            hit = new SurfaceHit();
            if (panel == null) panel = GetComponent<CurvedSpatialPanel>();
            if (panel == null || panel.Radius <= 0.001f) return false;

            float radius = panel.Radius;
            float halfRad = panel.ArcAngleDegrees * 0.5f * Mathf.Deg2Rad;
            float halfH = panel.Height * 0.5f;

            Vector3 origL = Transform.InverseTransformPoint(worldRay.origin);
            Vector3 dirL = Transform.InverseTransformDirection(worldRay.direction).normalized;

            float cx = origL.x;
            float cz = origL.z + radius;
            float a = dirL.x * dirL.x + dirL.z * dirL.z;
            if (a < 1e-8f) return false;

            float b = 2f * (cx * dirL.x + cz * dirL.z);
            float c = cx * cx + cz * cz - radius * radius;
            float disc = b * b - 4f * a * c;
            if (disc < 0f) return false;

            float sqrtDisc = Mathf.Sqrt(disc);
            float inv2a = 0.5f / a;
            float t0 = (-b - sqrtDisc) * inv2a;
            float t1 = (-b + sqrtDisc) * inv2a;

            // Check both cylinder intersections in front of ray origin for the inward driver-facing wall
            float chosenT = -1f;
            Vector3 chosenSurf = default;
            Vector3 chosenNorm = default;
            for (int pass = 0; pass < 2; pass++)
            {
                float t = pass == 0 ? t0 : t1;
                if (t <= 0f) continue;

                Vector3 pL = origL + dirL * t;
                float ang = Mathf.Atan2(pL.x, pL.z + radius);
                Vector3 nL = new Vector3(-Mathf.Sin(ang), 0f, -Mathf.Cos(ang));

                // Must hit the front side facing driver (ray heading against surface normal)
                if (Vector3.Dot(dirL, nL) >= 0f) continue;

                if (clampedToPatch && (Mathf.Abs(ang) > halfRad || Mathf.Abs(pL.y) > halfH))
                    continue;
                if (clampedToPatch && HitShape != null && !HitShape(new Vector2(0.5f + ang / (2f * halfRad), 0.5f + pL.y / (2f * halfH))))
                    continue;

                chosenT = t;
                chosenSurf = pL;
                chosenNorm = nL;
                break;
            }

            if (chosenT < 0f) return false;

            Vector3 worldHit = Transform.TransformPoint(chosenSurf);
            float worldDist = Vector3.Distance(worldRay.origin, worldHit);
            if (maxDistance > 0f && worldDist > maxDistance)
                return false;

            hit.Point = worldHit;
            hit.Normal = Transform.TransformDirection(chosenNorm).normalized;
            hit.Distance = worldDist;
            return true;
        }
    }
}
