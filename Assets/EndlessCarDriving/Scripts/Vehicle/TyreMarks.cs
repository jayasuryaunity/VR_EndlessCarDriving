using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// Tyre marks lying flat on the road. All marks of the car are one mesh with a fixed number of pieces: they stay where they
    /// were made until the oldest pieces are used again, and only the piece that grows right now is sent to the GPU.
    /// </summary>
    public class TyreMarks : MonoBehaviour
    {
        private const int Pieces = 640;          // about 160 m of marks for each of two wheels
        private const float PieceLength = 0.5f;
        private const float HalfWidth = 0.135f;
        private const float Lift = 0.012f;

        private struct Vertex
        {
            public Vector3 position;
            public Vector3 uv; // across, metres along, strength
        }

        private struct Wheel
        {
            public bool active;
            public int piece;
            public Vector3 start, startSide;
            public float startStrength, along;
        }

        private readonly Vertex[] vertices = new Vertex[Pieces * 4];
        private Wheel[] wheels;
        private Mesh mesh;
        private Material material;
        private int next;

        public static TyreMarks Create(int wheelCount)
        {
            var shader = Resources.Load<Shader>("Vehicle/URP_TyreMarks");
            if (shader == null)
            {
                Debug.LogWarning("[TyreMarks] Resources/Vehicle/URP_TyreMarks is missing; the car leaves no marks.");
                return null;
            }
            var marks = new GameObject("TyreMarks").AddComponent<TyreMarks>();
            marks.Build(shader, wheelCount);
            return marks;
        }

        private void Build(Shader shader, int wheelCount)
        {
            wheels = new Wheel[wheelCount];
            material = new Material(shader) { name = "RuntimeMat_TyreMarks" };
            mesh = new Mesh { name = "Mesh_TyreMarks" };
            mesh.MarkDynamic();
            mesh.SetVertexBufferParams(vertices.Length,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 3));
            mesh.SetVertexBufferData(vertices, 0, 0, vertices.Length);

            var indices = new ushort[Pieces * 6];
            for (int i = 0, v = 0; i < indices.Length; i += 6, v += 4)
            {
                indices[i] = (ushort)v; indices[i + 1] = (ushort)(v + 2); indices[i + 2] = (ushort)(v + 1);
                indices[i + 3] = (ushort)(v + 1); indices[i + 4] = (ushort)(v + 2); indices[i + 5] = (ushort)(v + 3);
            }
            mesh.SetIndices(indices, MeshTopology.Triangles, 0, false);

            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.enabled = false;
        }

        /// <summary>One wheel at this moment: where it touches the road and how much it slides (0 = rolls, 1 = locked).</summary>
        public void Track(int wheel, bool grounded, Vector3 point, Vector3 normal, float strength)
        {
            ref Wheel w = ref wheels[wheel];
            if (!grounded || strength <= 0.01f)
            {
                // The last piece fades out where the tyre started to roll again
                if (w.active) SetStrength(ref w, 0f);
                w.active = false;
                return;
            }

            point += normal * Lift;
            if (!w.active)
            {
                w.active = true;
                w.start = point;
                w.startSide = Vector3.zero;
                w.startStrength = 0f;
                w.along = 0f;
                w.piece = Take();
                return;
            }

            Vector3 move = Vector3.ProjectOnPlane(point - w.start, normal);
            float length = move.magnitude;
            if (length < 0.02f) return;
            if (length > 6f) { w.active = false; return; } // the car was moved, for example to the start of a new run

            Vector3 side = Vector3.Cross(normal, move / length) * HalfWidth;
            if (w.startSide == Vector3.zero) w.startSide = side;
            Write(ref w, point, side, w.along + length, strength);

            if (length < PieceLength) return;
            w.start = point;
            w.startSide = side;
            w.startStrength = strength;
            w.along += length;
            w.piece = Take();
        }

        public void Clear()
        {
            if (mesh == null) return;
            System.Array.Clear(vertices, 0, vertices.Length);
            mesh.SetVertexBufferData(vertices, 0, 0, vertices.Length);
            System.Array.Clear(wheels, 0, wheels.Length);
            next = 0;
            GetComponent<MeshRenderer>().enabled = false;
        }

        private int Take()
        {
            int piece = next;
            next = (next + 1) % Pieces;
            System.Array.Clear(vertices, piece * 4, 4);
            Send(piece);
            return piece;
        }

        private void Write(ref Wheel w, Vector3 end, Vector3 endSide, float endAlong, float strength)
        {
            int v = w.piece * 4;
            vertices[v] = new Vertex { position = w.start - w.startSide, uv = new Vector3(0f, w.along, w.startStrength) };
            vertices[v + 1] = new Vertex { position = w.start + w.startSide, uv = new Vector3(1f, w.along, w.startStrength) };
            vertices[v + 2] = new Vertex { position = end - endSide, uv = new Vector3(0f, endAlong, strength) };
            vertices[v + 3] = new Vertex { position = end + endSide, uv = new Vector3(1f, endAlong, strength) };
            Send(w.piece);
            // Every piece lies within this distance of the newest one, or so far behind that nobody can see it
            mesh.bounds = new Bounds(end, new Vector3(60f, 20f, 2f * Pieces * PieceLength));
            var r = GetComponent<MeshRenderer>();
            if (!r.enabled) r.enabled = true;
        }

        private void SetStrength(ref Wheel w, float strength)
        {
            int v = w.piece * 4;
            vertices[v + 2].uv.z = strength;
            vertices[v + 3].uv.z = strength;
            Send(w.piece);
        }

        private void Send(int piece) => mesh.SetVertexBufferData(vertices, piece * 4, piece * 4, 4, 0,
            MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);

        private void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (material != null) Destroy(material);
        }
    }
}
