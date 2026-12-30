using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace EndlessCarDriving.Environment
{
    /// <summary>One reusable terrain mesh that is refilled from <see cref="HorizonTerrainField"/> on a worker thread.</summary>
    public sealed class HorizonTerrainStrip : IDisposable
    {
        public Mesh Mesh { get; }
        public bool Pending { get; private set; }
        public float MinDesert { get; private set; }
        public float MaxDesert { get; private set; }

        private readonly NativeArray<float> columns;
        private readonly int rows;
        private readonly float length;
        private readonly bool distant;

        private NativeArray<float3> vertices;
        private NativeArray<float3> normals;
        private NativeArray<float4> colors;
        private NativeArray<float3> uvs;
        private NativeArray<float4> range;
        private JobHandle handle;

        /// <param name="columns">Shared column distances with one border entry at each end. Owned by the caller.</param>
        public HorizonTerrainStrip(string name, NativeArray<float> columns, int rows, float length, bool distant, int[] triangles)
        {
            this.columns = columns;
            this.rows = rows;
            this.length = length;
            this.distant = distant;

            int count = VertexCount(columns.Length, rows, distant);
            vertices = new NativeArray<float3>(count, Allocator.Persistent);
            normals = new NativeArray<float3>(count, Allocator.Persistent);
            colors = new NativeArray<float4>(count, Allocator.Persistent);
            uvs = new NativeArray<float3>(count, Allocator.Persistent);
            range = new NativeArray<float4>(1, Allocator.Persistent);

            Mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave };
            Mesh.MarkDynamic();
            Upload();
            Mesh.SetTriangles(triangles, 0, false);
        }

        public void Schedule(float zStart)
        {
            handle.Complete();
            handle = new HorizonTerrainField.BuildStripJob
            {
                zStart = zStart,
                zStep = length / (rows - 1),
                rows = rows,
                distant = distant,
                columns = columns,
                vertices = vertices,
                normals = normals,
                colors = colors,
                uvs = uvs,
                range = range
            }.Schedule();
            JobHandle.ScheduleBatchedJobs();
            Pending = true;
        }

        /// <summary>Uploads the mesh once its job is done. Returns true on the call that finished it.</summary>
        public bool TryFinish(bool wait)
        {
            if (!Pending || (!wait && !handle.IsCompleted)) return false;
            handle.Complete();
            Pending = false;
            Upload();

            float4 r = range[0];
            MinDesert = r.z;
            MaxDesert = r.w;
            float outer = columns[columns.Length - 2] + 2f;
            float low = r.x - 40f; // covers skirts and the vertex-shader tuck / horizon sink
            Mesh.bounds = new Bounds(new Vector3(0f, (low + r.y) * 0.5f, length * 0.5f), new Vector3(outer * 2f, r.y - low, length));
            return true;
        }

        private void Upload()
        {
            Mesh.SetVertices(vertices);
            Mesh.SetNormals(normals);
            Mesh.SetColors(colors);
            Mesh.SetUVs(0, uvs);
        }

        public void Dispose()
        {
            handle.Complete();
            Pending = false;
            if (vertices.IsCreated) vertices.Dispose();
            if (normals.IsCreated) normals.Dispose();
            if (colors.IsCreated) colors.Dispose();
            if (uvs.IsCreated) uvs.Dispose();
            if (range.IsCreated) range.Dispose();
            if (Mesh != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(Mesh);
                else UnityEngine.Object.DestroyImmediate(Mesh);
            }
        }

        private static int VertsPerRow(int columnCount, bool distant) => columnCount - 2 + (distant ? 0 : 1);

        private static int VertexCount(int columnCount, int rows, bool distant) => VertsPerRow(columnCount, distant) * rows * 2;

        public static int[] BuildTriangles(int columnCount, int rows, bool distant)
        {
            int w = VertsPerRow(columnCount, distant);
            var tris = new int[(w - 1) * (rows - 1) * 12];
            int t = 0;
            for (int side = 0; side < 2; side++)
            {
                int start = side * rows * w;
                for (int iz = 0; iz < rows - 1; iz++)
                {
                    for (int ix = 0; ix < w - 1; ix++)
                    {
                        int a = start + iz * w + ix;
                        int b = a + w;
                        int c = b + 1;
                        int d = a + 1;
                        // x runs outward on both sides, so the left side needs the opposite winding to face up
                        if (side == 0)
                        {
                            tris[t++] = a; tris[t++] = d; tris[t++] = c;
                            tris[t++] = a; tris[t++] = c; tris[t++] = b;
                        }
                        else
                        {
                            tris[t++] = a; tris[t++] = b; tris[t++] = c;
                            tris[t++] = a; tris[t++] = c; tris[t++] = d;
                        }
                    }
                }
            }
            return tris;
        }

        /// <summary>
        /// Lighter version of the same strip that shares its vertices: every second row and, from fullColumns outward,
        /// every second column. The first and last row keep all their points, so it joins a full neighbour without gaps.
        /// </summary>
        public static int[] BuildCoarseTriangles(int columnCount, int rows, bool distant, int fullColumns)
        {
            int w = VertsPerRow(columnCount, distant);
            var tris = new System.Collections.Generic.List<int>();
            for (int side = 0; side < 2; side++)
            {
                int start = side * rows * w;
                void Add(int a, int b, int c)
                {
                    tris.Add(a);
                    tris.Add(side == 0 ? c : b);
                    tris.Add(side == 0 ? b : c);
                }
                for (int z0 = 0; z0 < rows - 1; z0 += 2)
                {
                    int z1 = math.min(z0 + 2, rows - 1);
                    for (int x0 = 0, x1; x0 < w - 1; x0 = x1)
                    {
                        x1 = math.min(x0 + (x0 < fullColumns ? 1 : 2), w - 1);
                        int near0 = start + z0 * w + x0, near1 = start + z0 * w + x1;
                        int far0 = start + z1 * w + x0, far1 = start + z1 * w + x1;
                        bool split = x1 - x0 == 2;
                        if (split && z0 == 0)
                        {
                            Add(near0, far0, near0 + 1);
                            Add(near0 + 1, far0, far1);
                            Add(near0 + 1, far1, near1);
                        }
                        else if (split && z1 == rows - 1)
                        {
                            Add(near0, far0, far0 + 1);
                            Add(near0, far0 + 1, near1);
                            Add(near1, far0 + 1, far1);
                        }
                        else
                        {
                            Add(near0, far0, far1);
                            Add(near0, far1, near1);
                        }
                    }
                }
            }
            return tris.ToArray();
        }
    }
}
