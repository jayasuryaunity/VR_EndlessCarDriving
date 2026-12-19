using UnityEngine;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Generates a true 3D curved cylindrical mesh for 180-degree panoramic spatial VR UI
    /// and maps offscreen UI RenderTextures cleanly onto a feathered holographic glass shader.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class CurvedSpatialPanel : MonoBehaviour
    {
        [Header("Cylinder Arc Geometry")]
        [SerializeField] private float radius = 0.85f;
        [SerializeField] private float arcAngleDegrees = 38f;
        [SerializeField] private float height = 0.56f;
        [SerializeField] private int horizontalSegments = 36;
        [SerializeField] private int verticalSegments = 8;

        private Mesh mesh;

        public float Radius => radius;
        public float ArcAngleDegrees => arcAngleDegrees;
        public float Height => height;

        public void BuildMesh(float newRadius, float newArcDeg, float newHeight, int hSegs = 36, int vSegs = 8)
        {
            radius = newRadius;
            arcAngleDegrees = newArcDeg;
            height = newHeight;
            horizontalSegments = Mathf.Max(4, hSegs);
            verticalSegments = Mathf.Max(1, vSegs);
            Rebuild();
        }

        public void Rebuild()
        {
            if (mesh == null)
            {
                mesh = new Mesh { name = "CurvedSpatialPanelMesh" };
                GetComponent<MeshFilter>().sharedMesh = mesh;
            }
            mesh.Clear();

            int cols = horizontalSegments + 1;
            int rows = verticalSegments + 1;
            var verts = new Vector3[cols * rows];
            var uvs = new Vector2[cols * rows];
            var tris = new int[horizontalSegments * verticalSegments * 6];

            float halfAngleRad = arcAngleDegrees * 0.5f * Mathf.Deg2Rad;
            float halfH = height * 0.5f;

            for (int y = 0; y < rows; y++)
            {
                float v = (float)y / verticalSegments;
                float py = Mathf.Lerp(-halfH, halfH, v);

                for (int x = 0; x < cols; x++)
                {
                    float u = (float)x / horizontalSegments;
                    float ang = Mathf.Lerp(-halfAngleRad, halfAngleRad, u);

                    // Cylinder centered at local (0, 0, -radius) so panel faces inward toward driver!
                    float px = Mathf.Sin(ang) * radius;
                    float pz = Mathf.Cos(ang) * radius - radius;

                    int idx = y * cols + x;
                    verts[idx] = new Vector3(px, py, pz);
                    uvs[idx] = new Vector2(u, v);
                }
            }

            int t = 0;
            for (int y = 0; y < verticalSegments; y++)
            {
                for (int x = 0; x < horizontalSegments; x++)
                {
                    int bl = y * cols + x;
                    int br = bl + 1;
                    int tl = bl + cols;
                    int tr = tl + 1;

                    tris[t++] = bl; tris[t++] = tl; tris[t++] = tr;
                    tris[t++] = bl; tris[t++] = tr; tris[t++] = br;
                }
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }
    }
}
