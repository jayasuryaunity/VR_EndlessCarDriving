using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.Environment
{
    /// <summary>
    /// Distant mountain ranges out to 2.6 km either side of the road and about 3 km ahead. The tiles are fixed in the
    /// world and continue the same height field as the roadside chunks, so ranges drift past with real parallax and
    /// never repeat or show a loop joint. New tiles are built on worker threads while still hidden by haze.
    /// </summary>
    public sealed class HorizonFarTerrain : MonoBehaviour
    {
        public const float TileLength = 960f;
        public const int TileCount = 5;
        private const int Rows = 81;
        private const float KeepBehind = 700f;
        private const int FullColumns = 9; // the coarse columns next to the road are never thinned out further
        // A tile whose near edge is further ahead than this is drawn with about a quarter of the triangles.
        // The relief map keeps its gullies, so only the outline gets a little simpler, and that in the haze.
        private static float coarseBeyond = 900f;
        private const int EnvMainOnlyLayer = 9;

        private static readonly int DistantTerrainId = Shader.PropertyToID("_DistantTerrain");

        private sealed class Tile
        {
            public int index = int.MinValue;
            public Transform transform;
            public MeshRenderer renderer;
            public HorizonTerrainStrip strip;
            public bool coarse;
        }

        private Tile[] tiles;
        private int fullIndices;
        private int coarseIndices;
        private HorizonTerrainRelief relief;
        private NativeArray<float> columns;
        private Material alpine;
        private Material desert;
        private Material blend;

        public void Initialize(Material alpineSource, Material desertSource, Material blendSource)
        {
            if (tiles != null) return;
            alpine = MakeDistant(alpineSource);
            desert = MakeDistant(desertSource);
            blend = MakeDistant(blendSource);

            columns = BuildColumns();
            // Both versions sit in one index buffer; a tile just points at the part it needs
            int[] full = HorizonTerrainStrip.BuildTriangles(columns.Length, Rows, distant: true);
            int[] coarse = HorizonTerrainStrip.BuildCoarseTriangles(columns.Length, Rows, true, FullColumns);
            fullIndices = full.Length;
            coarseIndices = coarse.Length;
            var triangles = new int[fullIndices + coarseIndices];
            full.CopyTo(triangles, 0);
            coarse.CopyTo(triangles, fullIndices);

            relief = new HorizonTerrainRelief();
            tiles = new Tile[TileCount];
            for (int i = 0; i < TileCount; i++)
            {
                var go = new GameObject($"DistantMountains_{i}") { layer = EnvMainOnlyLayer };
                go.transform.SetParent(transform, false);
                var strip = new HorizonTerrainStrip(go.name, columns, Rows, TileLength, true, triangles);
                go.AddComponent<MeshFilter>().sharedMesh = strip.Mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                mr.enabled = false;
                tiles[i] = new Tile { transform = go.transform, renderer = mr, strip = strip };
                SetCoarse(tiles[i], false);
            }
        }

        private void SetCoarse(Tile tile, bool coarse)
        {
            tile.coarse = coarse;
            var part = coarse ? new SubMeshDescriptor(fullIndices, coarseIndices) : new SubMeshDescriptor(0, fullIndices);
            part.bounds = tile.strip.Mesh.bounds;
            part.vertexCount = tile.strip.Mesh.vertexCount;
            tile.strip.Mesh.SetSubMesh(0, part, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
        }

        public void Refresh(float playerZ, bool wait)
        {
            if (tiles == null) return;
            int first = Mathf.FloorToInt((playerZ - KeepBehind) / TileLength);
            for (int i = 0; i < TileCount; i++)
            {
                int index = first + i;
                Tile tile = tiles[((index % TileCount) + TileCount) % TileCount];
                if (tile.index != index)
                {
                    tile.index = index;
                    tile.renderer.enabled = false;
                    tile.transform.position = new Vector3(0f, 0f, index * TileLength);
                    tile.strip.Schedule(index * TileLength);
                    relief.Request(index);
                }
                if (tile.strip.TryFinish(wait))
                {
                    tile.renderer.sharedMaterial = tile.strip.MaxDesert < 0.01f ? alpine : tile.strip.MinDesert > 0.99f ? desert : blend;
                    tile.renderer.enabled = true;
                }
                bool coarse = index * TileLength - playerZ > coarseBeyond;
                if (coarse != tile.coarse) SetCoarse(tile, coarse);
            }
            relief.Tick();
        }

        private void OnDestroy()
        {
            if (tiles != null)
                foreach (Tile t in tiles) t.strip.Dispose();
            relief?.Dispose();
            if (columns.IsCreated) columns.Dispose();
            Destroy(alpine);
            Destroy(desert);
            Destroy(blend);
        }

        private static Material MakeDistant(Material source)
        {
            var m = new Material(source) { name = source.name + " (Distant)", hideFlags = HideFlags.DontSave };
            m.SetFloat(DistantTerrainId, 1f);
            m.SetFloat(HorizonTerrainRelief.UseReliefId, 1f);
            return m;
        }

        // Coarse under the roadside chunks (0..285 m), then 11 m cells widening with distance
        private static NativeArray<float> BuildColumns()
        {
            var list = new List<float> { -13f, 0f, 13f, 40f, 80f, 130f, 180f, 230f, 262f, 285f };
            float x = 285f, step = 11f;
            while (x < 2600f)
            {
                x += step;
                step *= 1.03f;
                list.Add(x);
            }
            list.Add(x + step);
            return new NativeArray<float>(list.ToArray(), Allocator.Persistent);
        }
    }
}
