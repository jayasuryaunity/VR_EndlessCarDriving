using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace EndlessCarDriving.Environment
{
    /// <summary>
    /// Normals and shade of the mountain slopes at a few metres per texel, one texture-array slice per distant tile.
    /// The terrain meshes stay coarse; this map gives them the gullies and ribs of <see cref="HorizonTerrainField"/>.
    /// A map is filled a few rows per frame on worker threads, long before its tile comes out of the haze.
    /// </summary>
    public sealed class HorizonTerrainRelief : IDisposable
    {
        public static readonly int UseReliefId = Shader.PropertyToID("_UseRelief");
        private static readonly int MapId = Shader.PropertyToID("_TerrainRelief");
        private static readonly int MapParamsId = Shader.PropertyToID("_TerrainReliefMap");
        private static readonly int TilesId = Shader.PropertyToID("_TerrainReliefTile");

        // Distance from the road runs from the middle of the texture outwards, denser near the road
        private const int Width = 640;
        private const int Height = 256;
        private const int Mips = 6;
        private const float NearEdge = 40f;
        private const float CurveLength = 319f;
        private const float CurvePower = 2.2f;
        private const float RowStep = HorizonFarTerrain.TileLength / (Height - 1);
        private const int SampleRows = Height + 2; // one border row at each end, so neighbouring tiles agree on their joint
        private const int RowsPerFrame = 2;
        private const int CatchUpRowsPerFrame = 24; // after a jump several tiles are needed at once
        private const float NoTile = -1e6f;

        private readonly Texture2DArray map;
        private readonly Texture2D staging;
        private readonly float[] tileOfSlice = new float[HorizonFarTerrain.TileCount];
        private readonly int[] wanted = new int[HorizonFarTerrain.TileCount]; // newest request per slice
        private readonly Queue<int> waiting = new Queue<int>();
        private NativeArray<float2> samples; // height, gully
        private NativeArray<Color32> pixels; // all mips in a row
        private JobHandle handle;
        private int current;
        private int nextRow;
        private bool building;
        private bool encoding;

        public HorizonTerrainRelief()
        {
            map = new Texture2DArray(Width, Height, HorizonFarTerrain.TileCount, TextureFormat.RGBA32, Mips, true)
            {
                name = "MountainRelief", hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4
            };
            map.Apply(false, true);
            staging = new Texture2D(Width, Height, TextureFormat.RGBA32, Mips, true) { name = "MountainReliefStaging", hideFlags = HideFlags.DontSave };
            samples = new NativeArray<float2>(Width * SampleRows, Allocator.Persistent);
            pixels = new NativeArray<Color32>(MipStart(Mips), Allocator.Persistent);
            for (int i = 0; i < tileOfSlice.Length; i++) tileOfSlice[i] = NoTile;

            Shader.SetGlobalTexture(MapId, map);
            Shader.SetGlobalVector(MapParamsId, new Vector4(NearEdge, CurveLength, CurvePower, 0.5f / Height));
            Shader.SetGlobalFloatArray(TilesId, tileOfSlice);
        }

        /// <summary>Asks for the map of one world tile. Until it is ready the tile is shaded with its mesh normals.</summary>
        public void Request(int tile)
        {
            tileOfSlice[Slice(tile)] = NoTile;
            wanted[Slice(tile)] = tile;
            Shader.SetGlobalFloatArray(TilesId, tileOfSlice);
            waiting.Enqueue(tile);
        }

        /// <summary>Moves the current map on by a few rows. Never waits, so a jump down the road costs no frame.</summary>
        public void Tick()
        {
            if (!building)
            {
                if (waiting.Count == 0) return;
                current = waiting.Dequeue();
                if (wanted[Slice(current)] != current) return; // the car has jumped on since
                nextRow = 0;
                building = true;
                encoding = false;
            }
            if (!handle.IsCompleted) return;
            handle.Complete();

            if (nextRow < SampleRows)
            {
                int rows = math.min(waiting.Count > 0 ? CatchUpRowsPerFrame : RowsPerFrame, SampleRows - nextRow);
                handle = new SampleRowsJob { firstRow = nextRow, zStart = current * HorizonFarTerrain.TileLength - RowStep, samples = samples }.Schedule(rows, 1);
                nextRow += rows;
                JobHandle.ScheduleBatchedJobs();
            }
            else if (!encoding)
            {
                handle = new EncodeJob { samples = samples, pixels = pixels }.Schedule();
                encoding = true;
                JobHandle.ScheduleBatchedJobs();
            }
            else
            {
                Upload();
                building = false;
            }
        }

        private void Upload()
        {
            for (int m = 0; m < Mips; m++) staging.SetPixelData(pixels, m, MipStart(m));
            staging.Apply(false);
            int slice = Slice(current);
            for (int m = 0; m < Mips; m++) Graphics.CopyTexture(staging, 0, m, map, slice, m);
            tileOfSlice[slice] = current;
            Shader.SetGlobalFloatArray(TilesId, tileOfSlice);
        }

        public void Dispose()
        {
            handle.Complete();
            for (int i = 0; i < tileOfSlice.Length; i++) tileOfSlice[i] = NoTile;
            Shader.SetGlobalFloatArray(TilesId, tileOfSlice);
            if (samples.IsCreated) samples.Dispose();
            if (pixels.IsCreated) pixels.Dispose();
            UnityEngine.Object.Destroy(map);
            UnityEngine.Object.Destroy(staging);
        }

        private static int Slice(int tile) => (tile % HorizonFarTerrain.TileCount + HorizonFarTerrain.TileCount) % HorizonFarTerrain.TileCount;

        private static int MipStart(int mip)
        {
            int start = 0;
            for (int m = 0; m < mip; m++) start += (Width >> m) * (Height >> m);
            return start;
        }

        // Signed distance from the road centre at a texel column
        private static float ColumnX(int column)
        {
            float u = (column + 0.5f) / Width * 2f - 1f;
            return math.sign(u) * (NearEdge + CurveLength * (math.exp(math.abs(u) * CurvePower) - 1f));
        }

        [BurstCompile]
        private struct SampleRowsJob : IJobParallelFor
        {
            public int firstRow;
            public float zStart;
            [NativeDisableParallelForRestriction, WriteOnly] public NativeArray<float2> samples;

            public void Execute(int index)
            {
                int row = firstRow + index;
                float z = zStart + row * RowStep;
                for (int ix = 0; ix < Width; ix++)
                {
                    float x = ColumnX(ix);
                    float across = (math.abs(x) - NearEdge + CurveLength) * CurvePower * 2f / Width;
                    HorizonTerrainField.Sample s = HorizonTerrainField.Evaluate(x, z, math.max(RowStep, across));
                    samples[row * Width + ix] = new float2(s.height, s.ao);
                }
            }
        }

        [BurstCompile]
        private struct EncodeJob : IJob
        {
            [ReadOnly] public NativeArray<float2> samples;
            public NativeArray<Color32> pixels;

            public void Execute()
            {
                for (int iz = 0; iz < Height; iz++)
                {
                    for (int ix = 0; ix < Width; ix++)
                    {
                        int g = (iz + 1) * Width + ix;
                        int left = ix > 0 ? 1 : 0, right = ix < Width - 1 ? 1 : 0;
                        float dhdx = (samples[g + right].x - samples[g - left].x) / (ColumnX(ix + right) - ColumnX(ix - left));
                        float dhdz = (samples[g + Width].x - samples[g - Width].x) / (2f * RowStep);
                        float3 n = math.normalize(new float3(-dhdx, 1f, -dhdz));
                        float ao = samples[g].y;
                        // The field shades channels down to 0.54 and lifts ribs to 1.10
                        float gully = ao < 1f ? 0.5f - 0.5f * (1f - ao) / 0.46f : 0.5f + 0.5f * (ao - 1f) / 0.10f;
                        pixels[iz * Width + ix] = Pack(new float4(n.x * 0.5f + 0.5f, n.z * 0.5f + 0.5f, gully, ao / 1.2f));
                    }
                }

                int from = 0, w = Width, h = Height;
                for (int m = 1; m < Mips; m++)
                {
                    int to = from + w * h, hw = w / 2, hh = h / 2;
                    for (int y = 0; y < hh; y++)
                        for (int x = 0; x < hw; x++)
                        {
                            int p = from + y * 2 * w + x * 2;
                            pixels[to + y * hw + x] = Pack((Unpack(pixels[p]) + Unpack(pixels[p + 1]) + Unpack(pixels[p + w]) + Unpack(pixels[p + w + 1])) * 0.25f);
                        }
                    from = to;
                    w = hw;
                    h = hh;
                }
            }

            private static float4 Unpack(Color32 c) => new float4(c.r, c.g, c.b, c.a) / 255f;

            private static Color32 Pack(float4 v)
            {
                int4 i = (int4)math.round(math.saturate(v) * 255f);
                return new Color32((byte)i.x, (byte)i.y, (byte)i.z, (byte)i.w);
            }
        }
    }
}
