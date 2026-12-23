using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.Environment
{
    /// <summary>
    /// Runtime procedural biome terrain &amp; GPU-instanced prop generator for the 12-chunk highway pool.
    /// Drives a 42-slot (5,040m) continuous scenic loop:
    ///   - City Zone:     16 slots (1,920m) — unique non-repeating 360° skyscrapers &amp; coastal palms/pines
    ///   - Mountain Pass: 13 slots (1,560m) — continuous world-Z ridged multifractal granite peaks, boulders &amp; pine forests
    ///   - Red-Rock Desert: 13 slots (1,560m) — continuous world-Z domain-warped dunes, Monument-Valley mesas, arches &amp; cacti
    /// Zero-GC pooled mesh updates on slot recycle + batched Graphics.RenderMeshInstanced props.
    /// </summary>
    public sealed class HorizonProceduralBiomeRuntime : MonoBehaviour
    {
        public enum BiomeKind
        {
            City = 0,
            Mountain = 1,
            Desert = 2,
            Forest = 3
        }

        [Header("Loop Configuration (52 slots = 6,240m)")]
        [SerializeField] private float chunkLengthMeters = 120f;
        [SerializeField] private int cycleSlotCount = 52;

        [Header("Pooled Chunk References")]
        [SerializeField] private Transform[] chunkRoots;
        [SerializeField] private GameObject[] cityChunkVisuals;
        [SerializeField] private GameObject[] streetFurnitureVisuals;
        [SerializeField] private MeshFilter[] biomeTerrainFilters;
        [SerializeField] private MeshRenderer[] biomeTerrainRenderers;
        [SerializeField] private GameObject[] biomeGutterObjects;
        [SerializeField] private GameObject[] guardrailObjects;

        [Header("Landmark Meshes & Materials")]
        [SerializeField] private Material concreteStructMaterial;
        [SerializeField] private Material bridgeSteelMaterial;
        [SerializeField] private Material[] downloadedTunnelMaterials;
        [SerializeField] private Mesh bridgeDeckApronMesh;
        [SerializeField] private Mesh bridgeTowerMesh;
        [SerializeField] private Mesh bridgeCableEntryMesh;
        [SerializeField] private Mesh bridgeCableCenterMesh;
        [SerializeField] private Mesh bridgeCableExitMesh;
        [SerializeField] private Mesh tunnelSegmentMesh;
        [SerializeField] private Mesh tunnelFanMesh;
        [SerializeField] private Material tunnelFanMaterial;
        [SerializeField] private Mesh flyoverInterchangeMesh;

        [Header("Terrain Materials")]
        [SerializeField] private Material mountainTerrainMaterial;
        [SerializeField] private Material desertTerrainMaterial;

        [Header("City Instanced Meshes & Materials")]
        [SerializeField] private Mesh[] buildingArchetypes; // 8 clean 360° skyscraper archetypes
        [SerializeField] private Material buildingMaterial;
        [SerializeField] private Mesh palmMesh;
        [SerializeField] private Material[] palmMaterials;
        [SerializeField] private Mesh pineMesh;
        [SerializeField] private Material[] pineMaterials;
        [SerializeField] private Mesh shrubMesh;
        [SerializeField] private Material shrubMaterial;

        [Header("Downloaded 3D Realistic Trees & Bushes")]
        [SerializeField] private Mesh[] firTreeMeshes;        // Trees/5 LOD2 realistic firs
        [SerializeField] private Material[] firTreeMaterials; // [Bark, Branches]
        [SerializeField] private Mesh[] bushMeshes;           // Trees/5 LOD2 evergreen bushes
        [SerializeField] private Mesh cityDeciduousTreeMesh;  // Trees/3 tree4
        [SerializeField] private Material[] cityDeciduousTreeMaterials; // [Bark, Leaves]
        [SerializeField] private Mesh[] tree1Meshes;          // Trees/1 lightweight realistic trees (~580 tris)
        [SerializeField] private Material[] tree1Materials;   // [Bark, Leaf]
        [SerializeField] private Mesh tree4Mesh;              // Trees/4 hero maple tree
        [SerializeField] private Material[] tree4Materials;   // [Bark, Leaf]

        [Header("Mountain & Desert Instanced Props")]
        [SerializeField] private Mesh[] boulderMeshes;      // 4 Subdiv-2 boulders
        [SerializeField] private Mesh[] mesaMeshes;         // 4 32-sided fluted mesas
        [SerializeField] private Mesh sandstoneArchMesh;
        [SerializeField] private Mesh[] saguaroMeshes;      // 2 fluted saguaro variants
        [SerializeField] private Mesh agaveMesh;
        [SerializeField] private Material desertFloraMaterial;

        // Smooth terrain grid per side (balanced for 70+ VR FPS & zero sharp ridges)
        private const int GridX = 36;
        private const int GridZ = 40;
        private const int SideVertCount = GridX * GridZ;
        private const int TotalVertCount = SideVertCount * 2;
        private const float RoadCurbX = 12.70f;
        private const float TerrainMaxX = 285f;

        // Shared static topology (built once, reused across all 12 chunks)
        private int[] sharedTriangles;
        private Vector2[] sharedUVs;

        private sealed class ChunkPoolState
        {
            public int assignedWorldSlot = int.MinValue;
            public BiomeKind biome = BiomeKind.City;
            public Mesh terrainMesh;
            public Vector3[] verts;
            public Vector3[] norms;
            public Color[] cols;

            public readonly List<Matrix4x4>[] buildingMatrices = new List<Matrix4x4>[8];
            public readonly List<Matrix4x4> palmMatrices = new List<Matrix4x4>(32);
            public readonly List<Matrix4x4> pineMatrices = new List<Matrix4x4>(48);
            public readonly List<Matrix4x4> shrubMatrices = new List<Matrix4x4>(32);
            public readonly List<Matrix4x4>[] firMatrices = new List<Matrix4x4>[3];
            public readonly List<Matrix4x4>[] bushMatrices = new List<Matrix4x4>[2];
            public readonly List<Matrix4x4> cityTreeMatrices = new List<Matrix4x4>(24);
            public readonly List<Matrix4x4>[] tree1Matrices = new List<Matrix4x4>[2];
            public readonly List<Matrix4x4> tree4Matrices = new List<Matrix4x4>(4);
            public readonly List<Matrix4x4>[] mtnBoulderMatrices = new List<Matrix4x4>[4];
            public readonly List<Matrix4x4>[] desBoulderMatrices = new List<Matrix4x4>[4];
            public readonly List<Matrix4x4>[] mesaMatrices = new List<Matrix4x4>[4];
            public readonly List<Matrix4x4> archMatrices = new List<Matrix4x4>(2);
            public readonly List<Matrix4x4>[] saguaroMatrices = new List<Matrix4x4>[2];
            public readonly List<Matrix4x4> agaveMatrices = new List<Matrix4x4>(36);

            public readonly List<Matrix4x4> bridgeDeckMatrices = new List<Matrix4x4>(2);
            public readonly List<Matrix4x4> bridgeTowerMatrices = new List<Matrix4x4>(2);
            public readonly List<Matrix4x4> bridgeCableEntryMatrices = new List<Matrix4x4>(2);
            public readonly List<Matrix4x4> bridgeCableCenterMatrices = new List<Matrix4x4>(2);
            public readonly List<Matrix4x4> bridgeCableExitMatrices = new List<Matrix4x4>(2);
            public readonly List<Matrix4x4> tunnelSegMatrices = new List<Matrix4x4>(2);
            public readonly List<Matrix4x4> tunnelFanMatrices = new List<Matrix4x4>(2);
            public readonly List<Matrix4x4> tunnelPortalMatrices = new List<Matrix4x4>(2);
            public readonly List<Matrix4x4> flyoverMatrices = new List<Matrix4x4>(2);

            public ChunkPoolState()
            {
                for (int i = 0; i < 8; i++) buildingMatrices[i] = new List<Matrix4x4>(12);
                for (int i = 0; i < 3; i++) firMatrices[i] = new List<Matrix4x4>(24);
                for (int i = 0; i < 2; i++)
                {
                    bushMatrices[i] = new List<Matrix4x4>(20);
                    tree1Matrices[i] = new List<Matrix4x4>(20);
                }
                for (int i = 0; i < 4; i++)
                {
                    mtnBoulderMatrices[i] = new List<Matrix4x4>(10);
                    desBoulderMatrices[i] = new List<Matrix4x4>(8);
                    mesaMatrices[i] = new List<Matrix4x4>(4);
                }
                for (int i = 0; i < 2; i++) saguaroMatrices[i] = new List<Matrix4x4>(16);
            }

            public void ClearProps()
            {
                for (int i = 0; i < 8; i++) buildingMatrices[i].Clear();
                palmMatrices.Clear();
                pineMatrices.Clear();
                shrubMatrices.Clear();
                for (int i = 0; i < 3; i++) firMatrices[i].Clear();
                for (int i = 0; i < 2; i++)
                {
                    bushMatrices[i].Clear();
                    tree1Matrices[i].Clear();
                }
                cityTreeMatrices.Clear();
                tree4Matrices.Clear();
                for (int i = 0; i < 4; i++)
                {
                    mtnBoulderMatrices[i].Clear();
                    desBoulderMatrices[i].Clear();
                    mesaMatrices[i].Clear();
                }
                archMatrices.Clear();
                for (int i = 0; i < 2; i++) saguaroMatrices[i].Clear();
                agaveMatrices.Clear();
                bridgeDeckMatrices.Clear();
                bridgeTowerMatrices.Clear();
                bridgeCableEntryMatrices.Clear();
                bridgeCableCenterMatrices.Clear();
                bridgeCableExitMatrices.Clear();
                tunnelSegMatrices.Clear();
                tunnelFanMatrices.Clear();
                tunnelPortalMatrices.Clear();
                flyoverMatrices.Clear();
            }
        }

        private const int EnvMainOnlyLayer = 9;
        private static readonly int EnvTunnelBoundsId = Shader.PropertyToID("_EnvTunnelBounds");

        private ChunkPoolState[] poolStates;
        private readonly List<Matrix4x4> batchBuffer = new List<Matrix4x4>(512);
        private readonly List<Matrix4x4> batchAheadBuffer = new List<Matrix4x4>(512);
        private bool initialized;
        private int currentAnchorSlot;

        private void Awake()
        {
            EnsureInitialized();
        }

        public void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;

            EnableInstancing(buildingMaterial);
            EnableInstancing(mountainTerrainMaterial);
            EnableInstancing(desertTerrainMaterial);
            EnableInstancing(shrubMaterial);
            EnableInstancing(desertFloraMaterial);
            if (palmMaterials != null) foreach (var m in palmMaterials) EnableInstancing(m);
            if (pineMaterials != null) foreach (var m in pineMaterials) EnableInstancing(m);
            if (firTreeMaterials != null) foreach (var m in firTreeMaterials) EnableInstancing(m);
            if (cityDeciduousTreeMaterials != null) foreach (var m in cityDeciduousTreeMaterials) EnableInstancing(m);
            if (tree1Materials != null) foreach (var m in tree1Materials) EnableInstancing(m);
            if (tree4Materials != null) foreach (var m in tree4Materials) EnableInstancing(m);
            EnableInstancing(concreteStructMaterial);
            EnableInstancing(bridgeSteelMaterial);
            EnableInstancing(tunnelFanMaterial);
            if (downloadedTunnelMaterials != null) foreach (var m in downloadedTunnelMaterials) EnableInstancing(m);

            BuildSharedTerrainTopology();

            int n = chunkRoots != null ? chunkRoots.Length : 0;
            poolStates = new ChunkPoolState[n];
            for (int i = 0; i < n; i++)
            {
                var st = new ChunkPoolState
                {
                    verts = new Vector3[TotalVertCount],
                    norms = new Vector3[TotalVertCount],
                    cols = new Color[TotalVertCount]
                };

                var mesh = new Mesh
                {
                    name = $"ProceduralBiomeMesh_{i:00}"
                };
                mesh.MarkDynamic();
                mesh.SetVertices(st.verts);
                mesh.SetNormals(st.norms);
                mesh.SetColors(st.cols);
                mesh.SetUVs(0, sharedUVs);
                mesh.SetTriangles(sharedTriangles, 0, false);
                st.terrainMesh = mesh;

                if (biomeTerrainFilters != null && i < biomeTerrainFilters.Length && biomeTerrainFilters[i] != null)
                {
                    biomeTerrainFilters[i].sharedMesh = mesh;
                }

                poolStates[i] = st;
            }
        }

        private static void EnableInstancing(Material mat)
        {
            if (mat != null && !mat.enableInstancing)
                mat.enableInstancing = true;
        }

        public BiomeKind GetBiomeForSlot(int worldSlot)
        {
            int cycle = ((worldSlot % cycleSlotCount) + cycleSlotCount) % cycleSlotCount;
            // Slots [50, 51, 0..13] -> 16 slots (1,920m) City
            // Slots [14..23]       -> 10 slots (1,200m) Dense Redwood/Pine Forest Highway
            // Slots [24..36]       -> 13 slots (1,560m) Mountain Pass
            // Slots [37..49]       -> 13 slots (1,560m) Red-Rock Desert
            if (cycle >= 14 && cycle <= 23) return BiomeKind.Forest;
            if (cycle >= 24 && cycle <= 36) return BiomeKind.Mountain;
            if (cycle >= 37 && cycle <= 49) return BiomeKind.Desert;
            return BiomeKind.City;
        }

        public void OnChunkSlotAssigned(int poolIdx, int worldSlot)
        {
            EnsureInitialized();
            if (poolStates == null || poolIdx < 0 || poolIdx >= poolStates.Length) return;

            ChunkPoolState st = poolStates[poolIdx];
            if (worldSlot + 2 > currentAnchorSlot && poolIdx == 0)
                currentAnchorSlot = worldSlot;
            // Track minimum active slot + 2 as anchor slot
            int minSlot = int.MaxValue;
            for (int k = 0; k < poolStates.Length; k++)
            {
                int s = (k == poolIdx) ? worldSlot : poolStates[k].assignedWorldSlot;
                if (s != int.MinValue && s < minSlot) minSlot = s;
            }
            if (minSlot != int.MaxValue) currentAnchorSlot = minSlot + 2;

            if (st.assignedWorldSlot == worldSlot) return;
            st.assignedWorldSlot = worldSlot;

            BiomeKind biome = GetBiomeForSlot(worldSlot);
            st.biome = biome;
            st.ClearProps();

            bool isCity = biome == BiomeKind.City;
            bool isFor = biome == BiomeKind.Forest;
            bool isMtn = biome == BiomeKind.Mountain;
            bool isDes = biome == BiomeKind.Desert;

            int cycleSlot = ((worldSlot % cycleSlotCount) + cycleSlotCount) % cycleSlotCount;
            bool isBridgeSpan = isCity && (cycleSlot >= 7 && cycleSlot <= 9);
            bool isTunnelSpan = isMtn && (cycleSlot >= 29 && cycleSlot <= 31);
            bool isFlyoverSlot = isCity && (cycleSlot == 3 || cycleSlot == 11);

            if (cityChunkVisuals != null && poolIdx < cityChunkVisuals.Length && cityChunkVisuals[poolIdx] != null)
                cityChunkVisuals[poolIdx].SetActive(isCity && !isBridgeSpan);

            if (streetFurnitureVisuals != null && poolIdx < streetFurnitureVisuals.Length && streetFurnitureVisuals[poolIdx] != null)
                streetFurnitureVisuals[poolIdx].SetActive(!isTunnelSpan);

            if (biomeGutterObjects != null && poolIdx < biomeGutterObjects.Length && biomeGutterObjects[poolIdx] != null)
                biomeGutterObjects[poolIdx].SetActive(!isCity && !isTunnelSpan);

            if (guardrailObjects != null && poolIdx < guardrailObjects.Length && guardrailObjects[poolIdx] != null)
                guardrailObjects[poolIdx].SetActive(!isTunnelSpan);

            if (biomeTerrainRenderers != null && poolIdx < biomeTerrainRenderers.Length && biomeTerrainRenderers[poolIdx] != null)
            {
                biomeTerrainRenderers[poolIdx].gameObject.SetActive(!isCity);
                if (!isCity)
                {
                    biomeTerrainRenderers[poolIdx].sharedMaterial = isDes ? desertTerrainMaterial : mountainTerrainMaterial;
                }
            }

            float slotStartZ = worldSlot * chunkLengthMeters;
            if (isBridgeSpan)
            {
                st.bridgeDeckMatrices.Add(Matrix4x4.Translate(new Vector3(0f, 0f, slotStartZ)));
                if (cycleSlot == 7)
                {
                    st.bridgeCableEntryMatrices.Add(Matrix4x4.Translate(new Vector3(0f, 0f, slotStartZ)));
                    st.bridgeTowerMatrices.Add(Matrix4x4.Translate(new Vector3(0f, 0f, slotStartZ + chunkLengthMeters)));
                }
                else if (cycleSlot == 8)
                {
                    st.bridgeCableCenterMatrices.Add(Matrix4x4.Translate(new Vector3(0f, 0f, slotStartZ)));
                    st.bridgeTowerMatrices.Add(Matrix4x4.Translate(new Vector3(0f, 0f, slotStartZ + chunkLengthMeters)));
                }
                else if (cycleSlot == 9)
                {
                    st.bridgeCableExitMatrices.Add(Matrix4x4.Translate(new Vector3(0f, 0f, slotStartZ)));
                }
            }
            else if (isCity)
            {
                PopulateCityProps(st, worldSlot);
                if (isFlyoverSlot)
                {
                    Quaternion fyRot = cycleSlot == 11 ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
                    Vector3 fyPos = cycleSlot == 11 ? new Vector3(0f, 0f, slotStartZ + chunkLengthMeters) : new Vector3(0f, 0f, slotStartZ);
                    st.flyoverMatrices.Add(Matrix4x4.TRS(fyPos, fyRot, Vector3.one));
                }
            }
            else if (isFor)
            {
                RebuildForestTerrain(st, worldSlot);
                PopulateForestProps(st, worldSlot);
            }
            else if (isMtn)
            {
                RebuildMountainTerrain(st, worldSlot);
                PopulateMountainProps(st, worldSlot, isTunnelSpan);
                if (isTunnelSpan)
                {
                    st.tunnelSegMatrices.Add(Matrix4x4.Translate(new Vector3(0f, 0f, slotStartZ)));
                    st.tunnelFanMatrices.Add(Matrix4x4.Translate(new Vector3(0f, 0f, slotStartZ)));
                    st.tunnelFanMatrices.Add(Matrix4x4.Translate(new Vector3(0f, 0f, slotStartZ + 60f)));
                }
            }
            else if (isDes)
            {
                RebuildDesertTerrain(st, worldSlot);
                PopulateDesertProps(st, worldSlot);
            }
        }

        private void LateUpdate()
        {
            if (!initialized || poolStates == null) return;

            int minNear = currentAnchorSlot - 1;
            int maxNear = currentAnchorSlot + 3;
            int maxHero = currentAnchorSlot + 2;
            int maxLandmarkSlot = currentAnchorSlot + 4;

            // Update global procedural tunnel Z-bounds so road asphalt & barriers smoothly receive sheltered tunnel lighting
            float tunMinZ = float.MaxValue;
            float tunMaxZ = float.MinValue;
            bool hasTunnel = false;
            for (int p = 0; p < poolStates.Length; p++)
            {
                if (poolStates[p].tunnelSegMatrices.Count > 0 && poolStates[p].assignedWorldSlot != int.MinValue)
                {
                    float sz = poolStates[p].assignedWorldSlot * chunkLengthMeters;
                    if (sz < tunMinZ) tunMinZ = sz;
                    if (sz + chunkLengthMeters > tunMaxZ) tunMaxZ = sz + chunkLengthMeters;
                    hasTunnel = true;
                }
            }
            Shader.SetGlobalVector(EnvTunnelBoundsId, hasTunnel ? new Vector4(tunMinZ, tunMaxZ, 10f, 1f) : Vector4.zero);

            // 1. City Buildings (8 archetypes) — ahead buildings draw on Layer 9 (skipped by rear mirrors)
            if (buildingArchetypes != null && buildingMaterial != null)
            {
                int count = Mathf.Min(8, buildingArchetypes.Length);
                for (int a = 0; a < count; a++)
                {
                    Mesh m = buildingArchetypes[a];
                    if (m == null) continue;
                    batchBuffer.Clear();
                    batchAheadBuffer.Clear();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.biome != BiomeKind.City) continue;
                        if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= currentAnchorSlot)
                            batchBuffer.AddRange(ps.buildingMatrices[a]);
                        else if (ps.assignedWorldSlot > currentAnchorSlot && ps.assignedWorldSlot <= maxNear + 1)
                            batchAheadBuffer.AddRange(ps.buildingMatrices[a]);
                    }
                    RenderBatch(m, buildingMaterial, 0, batchBuffer, 0);
                    RenderBatch(m, buildingMaterial, 0, batchAheadBuffer, EnvMainOnlyLayer);
                }
            }

            // 2. Downloaded Trees (Folder 1, Folder 3, Folder 4, Folder 5 LOD2) & Bushes
            if (tree1Meshes != null && tree1Materials != null && tree1Materials.Length >= 2)
            {
                int tCount = Mathf.Min(2, tree1Meshes.Length);
                for (int t = 0; t < tCount; t++)
                {
                    if (tree1Meshes[t] == null) continue;
                    batchBuffer.Clear();
                    batchAheadBuffer.Clear();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.biome != BiomeKind.City && ps.biome != BiomeKind.Forest && ps.biome != BiomeKind.Mountain) continue;
                        if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= currentAnchorSlot)
                            batchBuffer.AddRange(ps.tree1Matrices[t]);
                        else if (ps.assignedWorldSlot > currentAnchorSlot && ps.assignedWorldSlot <= maxNear)
                            batchAheadBuffer.AddRange(ps.tree1Matrices[t]);
                    }
                    RenderBatch(tree1Meshes[t], tree1Materials[0], 0, batchBuffer, 0);
                    RenderBatch(tree1Meshes[t], tree1Materials[1], 1, batchBuffer, 0);
                    RenderBatch(tree1Meshes[t], tree1Materials[0], 0, batchAheadBuffer, EnvMainOnlyLayer);
                    RenderBatch(tree1Meshes[t], tree1Materials[1], 1, batchAheadBuffer, EnvMainOnlyLayer);
                }
            }

            if (tree4Mesh != null && tree4Materials != null && tree4Materials.Length >= 2)
            {
                batchBuffer.Clear();
                for (int p = 0; p < poolStates.Length; p++)
                {
                    var ps = poolStates[p];
                    if (ps.assignedWorldSlot >= currentAnchorSlot && ps.assignedWorldSlot <= currentAnchorSlot + 1 && ps.biome == BiomeKind.City)
                        batchBuffer.AddRange(ps.tree4Matrices);
                }
                RenderBatch(tree4Mesh, tree4Materials[0], 0, batchBuffer, EnvMainOnlyLayer);
                RenderBatch(tree4Mesh, tree4Materials[1], 1, batchBuffer, EnvMainOnlyLayer);
            }

            if (cityDeciduousTreeMesh != null && cityDeciduousTreeMaterials != null && cityDeciduousTreeMaterials.Length >= 2)
            {
                batchBuffer.Clear();
                batchAheadBuffer.Clear();
                for (int p = 0; p < poolStates.Length; p++)
                {
                    var ps = poolStates[p];
                    if (ps.biome != BiomeKind.City) continue;
                    if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= currentAnchorSlot)
                        batchBuffer.AddRange(ps.cityTreeMatrices);
                    else if (ps.assignedWorldSlot > currentAnchorSlot && ps.assignedWorldSlot <= maxHero)
                        batchAheadBuffer.AddRange(ps.cityTreeMatrices);
                }
                RenderBatch(cityDeciduousTreeMesh, cityDeciduousTreeMaterials[0], 0, batchBuffer, 0);
                RenderBatch(cityDeciduousTreeMesh, cityDeciduousTreeMaterials[1], 1, batchBuffer, 0);
                RenderBatch(cityDeciduousTreeMesh, cityDeciduousTreeMaterials[0], 0, batchAheadBuffer, EnvMainOnlyLayer);
                RenderBatch(cityDeciduousTreeMesh, cityDeciduousTreeMaterials[1], 1, batchAheadBuffer, EnvMainOnlyLayer);
            }

            // 3. Downloaded Realistic Fir Trees & Bushes (LOD2, mirror-culled ahead slots for 70+ VR FPS)
            if (firTreeMeshes != null && firTreeMaterials != null && firTreeMaterials.Length >= 2)
            {
                int fCount = Mathf.Min(3, firTreeMeshes.Length);
                for (int f = 0; f < fCount; f++)
                {
                    if (firTreeMeshes[f] == null) continue;
                    batchBuffer.Clear();
                    batchAheadBuffer.Clear();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.biome != BiomeKind.City && ps.biome != BiomeKind.Forest && ps.biome != BiomeKind.Mountain) continue;
                        if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= currentAnchorSlot)
                            batchBuffer.AddRange(ps.firMatrices[f]);
                        else if (ps.assignedWorldSlot > currentAnchorSlot && ps.assignedWorldSlot <= maxHero)
                            batchAheadBuffer.AddRange(ps.firMatrices[f]);
                    }
                    RenderBatch(firTreeMeshes[f], firTreeMaterials[0], 0, batchBuffer, 0);
                    RenderBatch(firTreeMeshes[f], firTreeMaterials[1], 1, batchBuffer, 0);
                    RenderBatch(firTreeMeshes[f], firTreeMaterials[0], 0, batchAheadBuffer, EnvMainOnlyLayer);
                    RenderBatch(firTreeMeshes[f], firTreeMaterials[1], 1, batchAheadBuffer, EnvMainOnlyLayer);
                }
            }

            if (bushMeshes != null && firTreeMaterials != null && firTreeMaterials.Length >= 2)
            {
                int bCount = Mathf.Min(2, bushMeshes.Length);
                for (int b = 0; b < bCount; b++)
                {
                    if (bushMeshes[b] == null) continue;
                    batchBuffer.Clear();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= maxHero &&
                            (ps.biome == BiomeKind.City || ps.biome == BiomeKind.Forest || ps.biome == BiomeKind.Mountain))
                            batchBuffer.AddRange(ps.bushMatrices[b]);
                    }
                    RenderBatch(bushMeshes[b], firTreeMaterials[0], 0, batchBuffer, EnvMainOnlyLayer);
                    RenderBatch(bushMeshes[b], firTreeMaterials[1], 1, batchBuffer, EnvMainOnlyLayer);
                }
            }

            // 4. Forest & Mountain Granite Boulders (skip tiny far clutter in mirrors)
            if (boulderMeshes != null && mountainTerrainMaterial != null)
            {
                int bCount = Mathf.Min(4, boulderMeshes.Length);
                for (int b = 0; b < bCount; b++)
                {
                    if (boulderMeshes[b] == null) continue;
                    batchBuffer.Clear();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= maxHero &&
                            (ps.biome == BiomeKind.Forest || ps.biome == BiomeKind.Mountain))
                            batchBuffer.AddRange(ps.mtnBoulderMatrices[b]);
                    }
                    RenderBatch(boulderMeshes[b], mountainTerrainMaterial, 0, batchBuffer, EnvMainOnlyLayer);
                }
            }

            // 5. Desert Red-Rock Boulders, Mesas, Arches, Saguaros, Agaves
            if (desertTerrainMaterial != null)
            {
                if (boulderMeshes != null)
                {
                    int bCount = Mathf.Min(4, boulderMeshes.Length);
                    for (int b = 0; b < bCount; b++)
                    {
                        if (boulderMeshes[b] == null) continue;
                        batchBuffer.Clear();
                        for (int p = 0; p < poolStates.Length; p++)
                        {
                            var ps = poolStates[p];
                            if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= maxHero && ps.biome == BiomeKind.Desert)
                                batchBuffer.AddRange(ps.desBoulderMatrices[b]);
                        }
                        RenderBatch(boulderMeshes[b], desertTerrainMaterial, 0, batchBuffer, EnvMainOnlyLayer);
                    }
                }

                if (mesaMeshes != null)
                {
                    int mCount = Mathf.Min(4, mesaMeshes.Length);
                    for (int m = 0; m < mCount; m++)
                    {
                        if (mesaMeshes[m] == null) continue;
                        batchBuffer.Clear();
                        batchAheadBuffer.Clear();
                        for (int p = 0; p < poolStates.Length; p++)
                        {
                            var ps = poolStates[p];
                            if (ps.biome != BiomeKind.Desert) continue;
                            if (ps.assignedWorldSlot <= currentAnchorSlot) batchBuffer.AddRange(ps.mesaMatrices[m]);
                            else batchAheadBuffer.AddRange(ps.mesaMatrices[m]);
                        }
                        RenderBatch(mesaMeshes[m], desertTerrainMaterial, 0, batchBuffer, 0);
                        RenderBatch(mesaMeshes[m], desertTerrainMaterial, 0, batchAheadBuffer, EnvMainOnlyLayer);
                    }
                }

                if (sandstoneArchMesh != null)
                {
                    batchBuffer.Clear();
                    batchAheadBuffer.Clear();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.biome != BiomeKind.Desert) continue;
                        if (ps.assignedWorldSlot <= currentAnchorSlot) batchBuffer.AddRange(ps.archMatrices);
                        else batchAheadBuffer.AddRange(ps.archMatrices);
                    }
                    RenderBatch(sandstoneArchMesh, desertTerrainMaterial, 0, batchBuffer, 0);
                    RenderBatch(sandstoneArchMesh, desertTerrainMaterial, 0, batchAheadBuffer, EnvMainOnlyLayer);
                }
            }

            if (desertFloraMaterial != null)
            {
                if (saguaroMeshes != null)
                {
                    int sCount = Mathf.Min(2, saguaroMeshes.Length);
                    for (int s = 0; s < sCount; s++)
                    {
                        if (saguaroMeshes[s] == null) continue;
                        batchBuffer.Clear();
                        for (int p = 0; p < poolStates.Length; p++)
                        {
                            var ps = poolStates[p];
                            if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= maxHero && ps.biome == BiomeKind.Desert)
                                batchBuffer.AddRange(ps.saguaroMatrices[s]);
                        }
                        RenderBatch(saguaroMeshes[s], desertFloraMaterial, 0, batchBuffer, EnvMainOnlyLayer);
                    }
                }

                if (agaveMesh != null)
                {
                    batchBuffer.Clear();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= maxHero && ps.biome == BiomeKind.Desert)
                            batchBuffer.AddRange(ps.agaveMatrices);
                    }
                    RenderBatch(agaveMesh, desertFloraMaterial, 0, batchBuffer, EnvMainOnlyLayer);
                }
            }

            // 6. Architectural Landmarks: Suspension Bridge, Downloaded Mountain Tunnel + Jet Fans, Flyover Interchanges
            if (concreteStructMaterial != null)
            {
                RenderLandmarkPool(bridgeDeckApronMesh, concreteStructMaterial, 0, s => s.bridgeDeckMatrices, minNear, currentAnchorSlot, maxLandmarkSlot);
                RenderLandmarkPool(flyoverInterchangeMesh, concreteStructMaterial, 0, s => s.flyoverMatrices, minNear, currentAnchorSlot, maxLandmarkSlot);
            }
            if (bridgeSteelMaterial != null)
            {
                RenderLandmarkPool(bridgeTowerMesh, bridgeSteelMaterial, 0, s => s.bridgeTowerMatrices, minNear, currentAnchorSlot, maxLandmarkSlot);
                RenderLandmarkPool(bridgeCableEntryMesh, bridgeSteelMaterial, 0, s => s.bridgeCableEntryMatrices, minNear, currentAnchorSlot, maxLandmarkSlot);
                RenderLandmarkPool(bridgeCableCenterMesh, bridgeSteelMaterial, 0, s => s.bridgeCableCenterMatrices, minNear, currentAnchorSlot, maxLandmarkSlot);
                RenderLandmarkPool(bridgeCableExitMesh, bridgeSteelMaterial, 0, s => s.bridgeCableExitMatrices, minNear, currentAnchorSlot, maxLandmarkSlot);
            }
            if (tunnelSegmentMesh != null && downloadedTunnelMaterials != null)
            {
                int count = Mathf.Min(tunnelSegmentMesh.subMeshCount, downloadedTunnelMaterials.Length);
                int maxTunnelSlot = currentAnchorSlot + 2;
                for (int sm = 0; sm < count; sm++)
                    RenderLandmarkPool(tunnelSegmentMesh, downloadedTunnelMaterials[sm], sm, s => s.tunnelSegMatrices, minNear, currentAnchorSlot, maxTunnelSlot);
            }
            if (tunnelFanMesh != null && tunnelFanMaterial != null)
            {
                batchBuffer.Clear();
                for (int p = 0; p < poolStates.Length; p++)
                {
                    var ps = poolStates[p];
                    if (ps.tunnelFanMatrices.Count == 0) continue;
                    if (ps.assignedWorldSlot == currentAnchorSlot)
                        batchBuffer.AddRange(ps.tunnelFanMatrices);
                    else if (ps.assignedWorldSlot == currentAnchorSlot + 1)
                        batchBuffer.Add(ps.tunnelFanMatrices[0]); // First 60m tile of next chunk only (<= 3 banks = 180m ahead)
                }
                RenderBatch(tunnelFanMesh, tunnelFanMaterial, 0, batchBuffer, EnvMainOnlyLayer);
            }
        }

        private void RenderLandmarkPool(Mesh mesh, Material mat, int submeshIndex, System.Func<ChunkPoolState, List<Matrix4x4>> selector, int minMirrorSlot, int maxMirrorSlot, int maxMainSlot)
        {
            if (mesh == null || mat == null) return;
            batchBuffer.Clear();
            batchAheadBuffer.Clear();
            for (int p = 0; p < poolStates.Length; p++)
            {
                var ps = poolStates[p];
                var list = selector(ps);
                if (list.Count == 0) continue;
                if (ps.assignedWorldSlot >= minMirrorSlot && ps.assignedWorldSlot <= maxMirrorSlot)
                    batchBuffer.AddRange(list);
                else if (ps.assignedWorldSlot > maxMirrorSlot && ps.assignedWorldSlot <= maxMainSlot)
                    batchAheadBuffer.AddRange(list);
            }
            RenderBatch(mesh, mat, submeshIndex, batchBuffer, 0);
            RenderBatch(mesh, mat, submeshIndex, batchAheadBuffer, EnvMainOnlyLayer);
        }

        private static void RenderBatch(Mesh mesh, Material mat, int submeshIndex, List<Matrix4x4> matrices, int layer = 0)
        {
            if (mesh == null || mat == null || matrices.Count == 0) return;
            var rp = new RenderParams(mat)
            {
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                layer = layer
            };
            Graphics.RenderMeshInstanced(rp, mesh, submeshIndex, matrices);
        }

        // =====================================================================
        // SHARED HIGH-RES TERRAIN TOPOLOGY
        // =====================================================================
        private void BuildSharedTerrainTopology()
        {
            sharedUVs = new Vector2[TotalVertCount];
            var tris = new List<int>((GridX - 1) * (GridZ - 1) * 12);

            for (int side = 0; side < 2; side++)
            {
                bool leftSide = side == 0;
                int baseOffset = side * SideVertCount;

                for (int iz = 0; iz < GridZ; iz++)
                {
                    float v = iz / (float)(GridZ - 1);
                    for (int ix = 0; ix < GridX; ix++)
                    {
                        float u = ix / (float)(GridX - 1);
                        sharedUVs[baseOffset + iz * GridX + ix] = new Vector2(u * 6f, v * 6f);
                    }
                }

                for (int iz = 0; iz < GridZ - 1; iz++)
                {
                    for (int ix = 0; ix < GridX - 1; ix++)
                    {
                        int a = baseOffset + iz * GridX + ix;
                        int b = baseOffset + (iz + 1) * GridX + ix;
                        int c = baseOffset + (iz + 1) * GridX + (ix + 1);
                        int d = baseOffset + iz * GridX + (ix + 1);

                        if (leftSide)
                        {
                            // x steps negative -> flip winding so normals face +Y
                            tris.Add(a); tris.Add(d); tris.Add(c);
                            tris.Add(a); tris.Add(c); tris.Add(b);
                        }
                        else
                        {
                            tris.Add(a); tris.Add(b); tris.Add(c);
                            tris.Add(a); tris.Add(c); tris.Add(d);
                        }
                    }
                }
            }

            sharedTriangles = tris.ToArray();
        }

        private static float EvalXFromIndex(int ix)
        {
            float t = ix / (float)(GridX - 1);
            // Non-linear distribution: dense near highway shoulder (12.7m..45m), wide to 285m horizon
            float curved = Mathf.Lerp(t, t * t, 0.62f);
            return Mathf.Lerp(RoadCurbX, TerrainMaxX, curved);
        }

        // =====================================================================
        // CONTINUOUS WORLD-SPACE DENSE FOREST HIGHWAY TERRAIN (SLOTS 14..23)
        // =====================================================================
        private void RebuildForestTerrain(ChunkPoolState st, int worldSlot)
        {
            float slotStartZ = worldSlot * chunkLengthMeters;
            float cyclePos = ((worldSlot % cycleSlotCount) + cycleSlotCount) % cycleSlotCount;

            for (int side = 0; side < 2; side++)
            {
                bool leftSide = side == 0;
                int baseOffset = side * SideVertCount;

                for (int iz = 0; iz < GridZ; iz++)
                {
                    float localZ = (iz / (float)(GridZ - 1)) * chunkLengthMeters;
                    float worldZ = slotStartZ + localZ;
                    float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 14f, 23f);

                    for (int ix = 0; ix < GridX; ix++)
                    {
                        float absX = EvalXFromIndex(ix);
                        float x = leftSide ? -absX : absX;

                        EvalForestHeight(x, absX, worldZ, zEnv, out float y, out Color col);

                        const float eps = 1.8f;
                        EvalForestHeight(x + eps, Mathf.Max(RoadCurbX, Mathf.Abs(x + eps)), worldZ, zEnv, out float yxP, out _);
                        EvalForestHeight(x - eps, Mathf.Max(RoadCurbX, Mathf.Abs(x - eps)), worldZ, zEnv, out float yxM, out _);
                        EvalForestHeight(x, absX, worldZ + eps, EvalBiomeWorldEnvelope(cyclePos, localZ + eps, 14f, 23f), out float yzP, out _);
                        EvalForestHeight(x, absX, worldZ - eps, EvalBiomeWorldEnvelope(cyclePos, localZ - eps, 14f, 23f), out float yzM, out _);

                        Vector3 n = new Vector3(-(yxP - yxM) / (2f * eps), 1f, -(yzP - yzM) / (2f * eps)).normalized;

                        int idx = baseOffset + iz * GridX + ix;
                        st.verts[idx] = new Vector3(x, y, localZ);
                        st.norms[idx] = n;
                        st.cols[idx] = col;
                    }
                }
            }

            st.terrainMesh.SetVertices(st.verts);
            st.terrainMesh.SetNormals(st.norms);
            st.terrainMesh.SetColors(st.cols);
            st.terrainMesh.RecalculateBounds();
        }

        private static void EvalForestHeight(float x, float absX, float worldZ, float zEnv, out float y, out Color col)
        {
            if (absX <= 13.0f)
            {
                y = 0.14f;
                col = new Color(0.05f, 0.85f, 0f, 0.88f);
                return;
            }

            float shoulderT = SmoothStep01(12.7f, 18.0f, absX);
            float bankT = SmoothStep01(16.0f, 52.0f, absX);
            float hillT = SmoothStep01(55.0f, 210.0f, absX);

            float fbm = Fbm4(x * 0.008f + 5.3f, worldZ * 0.008f + 27.1f);
            float gentleRoll = Fbm3(x * 0.018f - 4.2f, worldZ * 0.018f + 12.6f);

            // Lush mossy forest road bank rising gently into wooded hills (so tall redwoods tower overhead!)
            float roadBank = bankT * (1.2f + 4.5f * gentleRoll) * zEnv;
            float forestHills = hillT * (6.0f + 22.0f * fbm) * zEnv;
            y = Mathf.Lerp(0.14f, shoulderT * 0.35f + roadBank + forestHills, shoulderT);

            float rockWeight = Mathf.Clamp01(hillT * 0.25f);
            float gravelWeight = 1.0f - SmoothStep01(13.5f, 22.0f, absX);
            float ao = Mathf.Lerp(0.68f, 0.96f, gentleRoll);
            col = new Color(rockWeight, gravelWeight, 0f, ao);
        }

        // =====================================================================
        // CONTINUOUS WORLD-SPACE MOUNTAIN PASS TERRAIN (SLOTS 24..36)
        // =====================================================================
        private void RebuildMountainTerrain(ChunkPoolState st, int worldSlot)
        {
            float slotStartZ = worldSlot * chunkLengthMeters;
            float cyclePos = ((worldSlot % cycleSlotCount) + cycleSlotCount) % cycleSlotCount;

            for (int side = 0; side < 2; side++)
            {
                bool leftSide = side == 0;
                int baseOffset = side * SideVertCount;

                for (int iz = 0; iz < GridZ; iz++)
                {
                    float localZ = (iz / (float)(GridZ - 1)) * chunkLengthMeters;
                    float worldZ = slotStartZ + localZ;
                    float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 24f, 36f);
                    float slotPos = cyclePos + localZ / chunkLengthMeters;
                    bool inTunnel = slotPos >= 28.92f && slotPos <= 32.08f;

                    for (int ix = 0; ix < GridX; ix++)
                    {
                        float absX = EvalXFromIndex(ix);
                        float x = leftSide ? -absX : absX;

                        EvalMountainHeight(x, absX, worldZ, zEnv, inTunnel, out float y, out Color col);

                        const float eps = 1.6f;
                        EvalMountainHeight(x + eps, Mathf.Max(RoadCurbX, Mathf.Abs(x + eps)), worldZ, zEnv, inTunnel, out float yxP, out _);
                        EvalMountainHeight(x - eps, Mathf.Max(RoadCurbX, Mathf.Abs(x - eps)), worldZ, zEnv, inTunnel, out float yxM, out _);
                        EvalMountainHeight(x, absX, worldZ + eps, EvalBiomeWorldEnvelope(cyclePos, localZ + eps, 24f, 36f), inTunnel, out float yzP, out _);
                        EvalMountainHeight(x, absX, worldZ - eps, EvalBiomeWorldEnvelope(cyclePos, localZ - eps, 24f, 36f), inTunnel, out float yzM, out _);

                        Vector3 n = new Vector3(-(yxP - yxM) / (2f * eps), 1f, -(yzP - yzM) / (2f * eps)).normalized;

                        int idx = baseOffset + iz * GridX + ix;
                        st.verts[idx] = new Vector3(x, y, localZ);
                        st.norms[idx] = n;
                        st.cols[idx] = col;
                    }
                }
            }

            st.terrainMesh.SetVertices(st.verts);
            st.terrainMesh.SetNormals(st.norms);
            st.terrainMesh.SetColors(st.cols);
            st.terrainMesh.RecalculateBounds();
        }

        private static void EvalMountainHeight(float x, float absX, float worldZ, float zEnv, bool inTunnel, out float y, out Color col)
        {
            if (absX <= (inTunnel ? 18.2f : 13.0f))
            {
                y = 0.14f;
                col = new Color(0.15f, 0.90f, 0f, 0.85f);
                return;
            }

            float shoulderT = SmoothStep01(inTunnel ? 18.2f : 12.7f, inTunnel ? 24.5f : 19.5f, absX);
            float midSlopeT = SmoothStep01(17.0f, 75.0f, absX);
            float peakT = SmoothStep01(42.0f, 225.0f, absX);

            // Domain-warped continuous world-space FBM + broad smooth alpine massifs (zero sharp skyline triangles)
            float warpX = Fbm3(x * 0.0040f + 7.2f, worldZ * 0.0040f - 3.8f) * 28f;
            float warpZ = Fbm3(x * 0.0040f - 11.4f, worldZ * 0.0040f + 9.1f) * 28f;

            float fbmBroad = Fbm4((x + warpX) * 0.0052f + 13.7f, (worldZ + warpZ) * 0.0052f + 41.2f);
            float fbmMid = Fbm3((x + warpX) * 0.0095f - 7.3f, (worldZ + warpZ) * 0.0095f + 19.8f);
            float microSlope = Fbm3(x * 0.018f + 5.1f, worldZ * 0.018f - 9.4f);

            bool isLeft = x < 0f;
            float sideScale = isLeft ? 1.0f : (inTunnel ? 0.90f : 0.72f);

            // Sweeping natural alpine foothills -> terraced shoulders -> smooth rounded peaks
            float roadShoulder = shoulderT * (0.40f + 1.3f * fbmBroad + (inTunnel ? 16.5f : 0f));
            float foothills = midSlopeT * (5.5f + 16.5f * fbmBroad + 2.8f * microSlope) * zEnv;
            float alpineMassif = peakT * sideScale * (20.0f + 54.0f * fbmBroad + 18.0f * fbmMid) * zEnv;

            // Gentle scenic side-valleys on the right
            if (!isLeft && !inTunnel)
            {
                float valleyMask = SmoothStep01(0.24f, 0.74f, Fbm3(worldZ * 0.0042f + 2.1f, absX * 0.0028f));
                alpineMassif *= Mathf.Lerp(0.35f, 1.0f, valleyMask);
            }

            y = Mathf.Lerp(0.14f, roadShoulder + foothills + alpineMassif, shoulderT);

            float rockWeight = Mathf.Clamp01(fbmMid * 0.72f + peakT * 0.42f - 0.12f + (inTunnel ? 0.25f : 0f));
            float gravelWeight = 1.0f - SmoothStep01(14f, 30f, absX);
            float snowWeight = SmoothStep01(48f, 76f, y) * zEnv;
            float ao = Mathf.Lerp(0.76f, 1.0f, Mathf.Clamp01(fbmBroad * 0.65f + fbmMid * 0.35f));
            col = new Color(rockWeight, gravelWeight, snowWeight, ao);
        }

        // =====================================================================
        // CONTINUOUS WORLD-SPACE RED-ROCK DESERT TERRAIN
        // =====================================================================
        private void RebuildDesertTerrain(ChunkPoolState st, int worldSlot)
        {
            float slotStartZ = worldSlot * chunkLengthMeters;
            float cyclePos = ((worldSlot % cycleSlotCount) + cycleSlotCount) % cycleSlotCount;

            for (int side = 0; side < 2; side++)
            {
                bool leftSide = side == 0;
                int baseOffset = side * SideVertCount;

                for (int iz = 0; iz < GridZ; iz++)
                {
                    float localZ = (iz / (float)(GridZ - 1)) * chunkLengthMeters;
                    float worldZ = slotStartZ + localZ;
                    float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 37f, 49f);

                    for (int ix = 0; ix < GridX; ix++)
                    {
                        float absX = EvalXFromIndex(ix);
                        float x = leftSide ? -absX : absX;

                        EvalDesertHeight(x, absX, worldZ, zEnv, out float y, out Color col);

                        const float eps = 1.6f;
                        EvalDesertHeight(x + eps, Mathf.Max(RoadCurbX, Mathf.Abs(x + eps)), worldZ, zEnv, out float yxP, out _);
                        EvalDesertHeight(x - eps, Mathf.Max(RoadCurbX, Mathf.Abs(x - eps)), worldZ, zEnv, out float yxM, out _);
                        EvalDesertHeight(x, absX, worldZ + eps, EvalBiomeWorldEnvelope(cyclePos, localZ + eps, 37f, 49f), out float yzP, out _);
                        EvalDesertHeight(x, absX, worldZ - eps, EvalBiomeWorldEnvelope(cyclePos, localZ - eps, 37f, 49f), out float yzM, out _);

                        Vector3 n = new Vector3(-(yxP - yxM) / (2f * eps), 1f, -(yzP - yzM) / (2f * eps)).normalized;

                        int idx = baseOffset + iz * GridX + ix;
                        st.verts[idx] = new Vector3(x, y, localZ);
                        st.norms[idx] = n;
                        st.cols[idx] = col;
                    }
                }
            }

            st.terrainMesh.SetVertices(st.verts);
            st.terrainMesh.SetNormals(st.norms);
            st.terrainMesh.SetColors(st.cols);
            st.terrainMesh.RecalculateBounds();
        }

        private static void EvalDesertHeight(float x, float absX, float worldZ, float zEnv, out float y, out Color col)
        {
            if (absX <= 13.0f)
            {
                y = 0.14f;
                col = new Color(0.10f, 0.92f, 0f, 0.88f);
                return;
            }

            float shoulderT = SmoothStep01(12.7f, 19.0f, absX);
            float duneT = SmoothStep01(17.0f, 75.0f, absX);
            float rimT = SmoothStep01(85.0f, 240.0f, absX);

            // Domain-warped wind-swept barchan sand dunes (organic multi-octave crests)
            float warpX = Fbm3(x * 0.011f + 3.1f, worldZ * 0.011f - 7.4f) * 52f;
            float warpZ = Fbm3(x * 0.011f - 12.2f, worldZ * 0.011f + 5.8f) * 52f;

            float wavePhase = (x + warpX) * 0.024f + (worldZ + warpZ) * 0.015f;
            float sharpCrest = 1.0f - Mathf.Abs(Mathf.Sin(wavePhase));
            sharpCrest = Mathf.Pow(sharpCrest, 1.35f) * Mathf.Lerp(0.45f, 1.0f, Fbm3(x * 0.008f + 19f, worldZ * 0.008f - 4f));

            float broadDune = Fbm4(x * 0.007f + 22f, worldZ * 0.007f + 9f);
            float canyonRim = RidgedFbm4(x * 0.009f - 15f, worldZ * 0.0085f + 31f);

            float desertFloor = duneT * (2.5f + 13.5f * sharpCrest + 9.0f * broadDune) * zEnv;
            float distantMesas = rimT * (x < 0f ? 1.0f : 0.65f) * (8.0f + 34.0f * canyonRim) * zEnv;

            y = Mathf.Lerp(0.14f, shoulderT * 0.4f + desertFloor + distantMesas, shoulderT);

            float rockWeight = Mathf.Clamp01(rimT * canyonRim * 1.15f + sharpCrest * 0.12f);
            float gravelWeight = 1.0f - SmoothStep01(14f, 34f, absX);
            float ao = Mathf.Lerp(0.76f, 1.0f, sharpCrest * 0.5f + broadDune * 0.5f);
            col = new Color(rockWeight, gravelWeight, 0f, ao);
        }

        // =====================================================================
        // UNIQUE NON-REPEATING PER-SLOT PROP POPULATORS
        // =====================================================================
        private void PopulateCityProps(ChunkPoolState st, int worldSlot)
        {
            var rng = new System.Random(unchecked(worldSlot * 73856093 ^ 19349663));
            float slotStartZ = worldSlot * chunkLengthMeters;
            int archCount = buildingArchetypes != null ? buildingArchetypes.Length : 8;
            if (archCount <= 0) return;

            // Left urban avenue skyline: 3 staggered rows of varied full-360 buildings
            float[] leftRows = { -32f, -64f, -104f };
            for (int r = 0; r < leftRows.Length; r++)
            {
                float zCursor = 6f + (float)rng.NextDouble() * 8f;
                while (zCursor < 110f)
                {
                    int arch = rng.Next(0, archCount);
                    float bx = leftRows[r] + (float)(rng.NextDouble() - 0.5) * 9.5f;
                    float sx = Mathf.Lerp(0.84f, 1.24f, (float)rng.NextDouble());
                    float sy = Mathf.Lerp(r == 0 ? 0.72f : 0.90f, r == 2 ? 1.58f : 1.28f, (float)rng.NextDouble());
                    float sz = Mathf.Lerp(0.84f, 1.24f, (float)rng.NextDouble());
                    float yaw = rng.Next(0, 4) * 90f;

                    st.buildingMatrices[arch].Add(Matrix4x4.TRS(
                        new Vector3(bx, -0.16f, slotStartZ + zCursor),
                        Quaternion.Euler(0f, yaw, 0f),
                        new Vector3(sx, sy, sz)));

                    zCursor += Mathf.Lerp(27f, 38f, (float)rng.NextDouble());
                }
            }

            // Right waterfront district: open ocean sightline bays mixed with mid-rise/tower clusters
            bool hasHarborPlazaGap = (Mathf.Abs(worldSlot) % 3 == 1);
            float rzCursor = 10f + (float)rng.NextDouble() * 10f;
            while (rzCursor < 108f)
            {
                if (hasHarborPlazaGap && rzCursor > 38f && rzCursor < 82f)
                {
                    rzCursor += 22f;
                    continue;
                }
                int arch = rng.Next(0, archCount);
                float bx = Mathf.Lerp(34f, 74f, (float)rng.NextDouble());
                float sx = Mathf.Lerp(0.80f, 1.15f, (float)rng.NextDouble());
                float sy = Mathf.Lerp(0.62f, 1.18f, (float)rng.NextDouble());
                float sz = Mathf.Lerp(0.80f, 1.15f, (float)rng.NextDouble());
                float yaw = rng.Next(0, 4) * 90f;

                st.buildingMatrices[arch].Add(Matrix4x4.TRS(
                    new Vector3(bx, -0.16f, slotStartZ + rzCursor),
                    Quaternion.Euler(0f, yaw, 0f),
                    new Vector3(sx, sy, sz)));

                rzCursor += Mathf.Lerp(30f, 44f, (float)rng.NextDouble());
            }

            // Roadside Downloaded Trees (Folder 1, Folder 3, Folder 4, Folder 5) & Evergreen Bushes — NO Palm Trees!
            for (int t = 0; t < 11; t++)
            {
                float tz = 5f + t * 10.4f + (float)(rng.NextDouble() - 0.5) * 3.0f;
                float lx = -16.8f - (float)rng.NextDouble() * 7.5f;
                float lYaw = (float)rng.NextDouble() * 360f;
                float lScale = Mathf.Lerp(0.85f, 1.24f, (float)rng.NextDouble());

                if (t == 4)
                    st.tree4Matrices.Add(Matrix4x4.TRS(new Vector3(lx, 0.35f, slotStartZ + tz), Quaternion.Euler(0f, lYaw, 0f), Vector3.one * lScale));
                else if (t % 3 == 0)
                    st.cityTreeMatrices.Add(Matrix4x4.TRS(new Vector3(lx, 0.35f, slotStartZ + tz), Quaternion.Euler(0f, lYaw, 0f), Vector3.one * lScale));
                else if (t % 3 == 1)
                    st.tree1Matrices[t % 2].Add(Matrix4x4.TRS(new Vector3(lx, 0.35f, slotStartZ + tz), Quaternion.Euler(0f, lYaw, 0f), Vector3.one * lScale));
                else
                    st.firMatrices[t % 3].Add(Matrix4x4.TRS(new Vector3(lx, 0.35f, slotStartZ + tz), Quaternion.Euler(0f, lYaw, 0f), Vector3.one * lScale));

                if (t % 2 == 0)
                {
                    float rx = 15.8f + (float)rng.NextDouble() * 4.5f;
                    float rYaw = (float)rng.NextDouble() * 360f;
                    float rScale = Mathf.Lerp(0.85f, 1.20f, (float)rng.NextDouble());
                    if (t % 4 == 0)
                        st.tree1Matrices[(t / 2) % 2].Add(Matrix4x4.TRS(new Vector3(rx, 0.25f, slotStartZ + tz + 2.5f), Quaternion.Euler(0f, rYaw, 0f), Vector3.one * rScale));
                    else
                        st.cityTreeMatrices.Add(Matrix4x4.TRS(new Vector3(rx, 0.25f, slotStartZ + tz + 2.5f), Quaternion.Euler(0f, rYaw, 0f), Vector3.one * rScale));
                }
            }

            for (int s = 0; s < 10; s++)
            {
                float sz = 6f + s * 11.2f + (float)(rng.NextDouble() - 0.5) * 2.5f;
                bool left = (s % 2 == 0);
                float sx = left ? (-15.0f - (float)rng.NextDouble() * 4.2f) : (14.8f + (float)rng.NextDouble() * 3.8f);
                st.bushMatrices[s % 2].Add(Matrix4x4.TRS(
                    new Vector3(sx, 0.22f, slotStartZ + sz),
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    Vector3.one * Mathf.Lerp(0.80f, 1.35f, (float)rng.NextDouble())));
            }
        }

        private void PopulateForestProps(ChunkPoolState st, int worldSlot)
        {
            var rng = new System.Random(unchecked(worldSlot * 53129 ^ 88411));
            float slotStartZ = worldSlot * chunkLengthMeters;
            float cyclePos = ((worldSlot % cycleSlotCount) + cycleSlotCount) % cycleSlotCount;

            // Towering Redwood/Fir Corridor lining BOTH sides of the highway (14..23m tall!)
            for (int i = 0; i < 30; i++)
            {
                bool left = (i % 2 == 0);
                float localZ = Mathf.Lerp(3f, 117f, (i + (float)rng.NextDouble() * 0.7f) / 30f);
                localZ = Mathf.Clamp(localZ, 3f, 117f);
                float worldZ = slotStartZ + localZ;
                float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 14f, 23f);

                float absX = Mathf.Lerp(14.8f, i < 14 ? 34f : 56f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                EvalForestHeight(x, absX, worldZ, zEnv, out float gy, out _);

                Quaternion rot = Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 3f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 3f);
                if (i < 12)
                {
                    // Tall towering fir/redwood trees framing the road
                    float scale = Mathf.Lerp(1.30f, 2.05f, (float)rng.NextDouble());
                    st.firMatrices[rng.Next(0, 3)].Add(Matrix4x4.TRS(new Vector3(x, gy - 0.3f, worldZ), rot, Vector3.one * scale));
                }
                else
                {
                    // Ultra-lightweight Trees/1 filling the deeper forest canopy
                    float scale = Mathf.Lerp(1.20f, 1.85f, (float)rng.NextDouble());
                    st.tree1Matrices[i % 2].Add(Matrix4x4.TRS(new Vector3(x, gy - 0.3f, worldZ), rot, Vector3.one * scale));
                }
            }

            // Lush roadside evergreen bushes & mossy boulders
            for (int b = 0; b < 18; b++)
            {
                bool left = (b % 2 == 0);
                float localZ = Mathf.Lerp(4f, 116f, (float)rng.NextDouble());
                float worldZ = slotStartZ + localZ;
                float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 14f, 23f);
                float absX = Mathf.Lerp(14.2f, 28f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                EvalForestHeight(x, absX, worldZ, zEnv, out float gy, out _);

                st.bushMatrices[b % 2].Add(Matrix4x4.TRS(
                    new Vector3(x, gy - 0.10f, worldZ),
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    Vector3.one * Mathf.Lerp(0.85f, 1.45f, (float)rng.NextDouble())));
            }

            for (int r = 0; r < 8; r++)
            {
                bool left = (r % 2 == 1);
                float localZ = Mathf.Lerp(8f, 112f, (float)rng.NextDouble());
                float worldZ = slotStartZ + localZ;
                float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 14f, 23f);
                float absX = Mathf.Lerp(15.2f, 26f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                EvalForestHeight(x, absX, worldZ, zEnv, out float gy, out _);
                float s = Mathf.Lerp(1.2f, 2.8f, (float)rng.NextDouble());
                st.mtnBoulderMatrices[r % 4].Add(Matrix4x4.TRS(
                    new Vector3(x, gy - s * 0.25f, worldZ),
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    new Vector3(s * 1.2f, s * 0.75f, s)));
            }
        }

        private void PopulateMountainProps(ChunkPoolState st, int worldSlot, bool isTunnelSpan)
        {
            var rng = new System.Random(unchecked(worldSlot * 48611 ^ 9721));
            float slotStartZ = worldSlot * chunkLengthMeters;
            float cyclePos = ((worldSlot % cycleSlotCount) + cycleSlotCount) % cycleSlotCount;
            // Inside the middle enclosed tunnel slot (30), outer terrain props sit behind solid concrete walls
            if (isTunnelSpan && cyclePos >= 29.8f && cyclePos <= 30.2f) return;
            float minClearX = isTunnelSpan ? 20.5f : 15.8f;

            // Boulders
            for (int i = 0; i < 20; i++)
            {
                bool left = (i % 3 != 2);
                float localZ = Mathf.Lerp(5f, 115f, (float)rng.NextDouble());
                float worldZ = slotStartZ + localZ;
                float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 24f, 36f);
                if (zEnv < 0.18f) continue;

                float absX = Mathf.Lerp(minClearX, left ? 58f : 48f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                EvalMountainHeight(x, absX, worldZ, zEnv, isTunnelSpan, out float gy, out _);

                int variant = rng.Next(0, 4);
                float s = Mathf.Lerp(1.8f, 5.2f, (float)rng.NextDouble()) * (0.55f + 0.45f * zEnv);
                st.mtnBoulderMatrices[variant].Add(Matrix4x4.TRS(
                    new Vector3(x, gy - s * 0.28f, worldZ),
                    Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 14f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 14f),
                    new Vector3(s * 1.15f, s * 0.85f, s)));
            }

            // Alpine Realistic Fir Forests (10 LOD2 firs + 12 ultra-lightweight Trees/1 = 70+ VR FPS!)
            for (int i = 0; i < 22; i++)
            {
                bool left = (i % 5 != 3);
                float localZ = Mathf.Lerp(4f, 116f, (float)rng.NextDouble());
                float worldZ = slotStartZ + localZ;
                float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 24f, 36f);
                if (zEnv < 0.12f) continue;

                float absX = Mathf.Lerp(minClearX, left ? 95f : 72f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                EvalMountainHeight(x, absX, worldZ, zEnv, isTunnelSpan, out float gy, out _);
                if (gy < -0.4f || gy > 46f) continue;

                float scale = Mathf.Lerp(0.84f, 1.38f, (float)rng.NextDouble());
                Quaternion rot = Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 4f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 4f);
                if (i < 10)
                    st.firMatrices[rng.Next(0, 3)].Add(Matrix4x4.TRS(new Vector3(x, gy - 0.25f, worldZ), rot, Vector3.one * scale));
                else
                    st.tree1Matrices[i % 2].Add(Matrix4x4.TRS(new Vector3(x, gy - 0.25f, worldZ), rot, Vector3.one * scale));
            }

            for (int b = 0; b < 14; b++)
            {
                bool left = (b % 2 == 0);
                float localZ = Mathf.Lerp(4f, 116f, (float)rng.NextDouble());
                float worldZ = slotStartZ + localZ;
                float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 24f, 36f);
                if (zEnv < 0.12f) continue;

                float absX = Mathf.Lerp(minClearX - 0.8f, 44f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                EvalMountainHeight(x, absX, worldZ, zEnv, isTunnelSpan, out float gy, out _);
                if (gy < -0.3f) continue;

                int variant = rng.Next(0, 2);
                float scale = Mathf.Lerp(0.75f, 1.40f, (float)rng.NextDouble());
                st.bushMatrices[variant].Add(Matrix4x4.TRS(
                    new Vector3(x, gy - 0.12f, worldZ),
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    Vector3.one * scale));
            }
        }

        private void PopulateDesertProps(ChunkPoolState st, int worldSlot)
        {
            var rng = new System.Random(unchecked(worldSlot * 91457 ^ 31337));
            float slotStartZ = worldSlot * chunkLengthMeters;
            float cyclePos = ((worldSlot % cycleSlotCount) + cycleSlotCount) % cycleSlotCount;

            // Hero Monument-Valley Mesas & Buttes (non-repeating per slot)
            int mesaCount = (cyclePos <= 37.5f || cyclePos >= 48.5f) ? 1 : 3;
            for (int m = 0; m < mesaCount; m++)
            {
                bool left = (m != 1);
                float localZ = Mathf.Lerp(18f, 102f, (m + 0.35f + (float)rng.NextDouble() * 0.3f) / mesaCount);
                float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 37f, 49f);
                if (zEnv < 0.25f) continue;

                float absX = Mathf.Lerp(80f, left ? 185f : 155f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                int variant = rng.Next(0, 4);
                float width = Mathf.Lerp(22f, 38f, (float)rng.NextDouble());
                float height = Mathf.Lerp(20f, 38f, (float)rng.NextDouble()) * zEnv;

                st.mesaMatrices[variant].Add(Matrix4x4.TRS(
                    new Vector3(x, -2.0f, slotStartZ + localZ),
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    new Vector3(width, height, width * Mathf.Lerp(0.82f, 1.18f, (float)rng.NextDouble()))));
            }

            // Iconic Sandstone Arch every ~3 desert chunks
            if (Mathf.Abs(worldSlot) % 3 == 2 && cyclePos >= 39f && cyclePos <= 47f)
            {
                float archZ = Mathf.Lerp(32f, 88f, (float)rng.NextDouble());
                bool left = (worldSlot % 2 == 0);
                float archX = left ? -48f : 48f;
                EvalDesertHeight(archX, Mathf.Abs(archX), slotStartZ + archZ, 1f, out float gy, out _);
                st.archMatrices.Add(Matrix4x4.TRS(
                    new Vector3(archX, gy - 2.5f, slotStartZ + archZ),
                    Quaternion.Euler(0f, left ? 68f : 108f, 0f),
                    Vector3.one * Mathf.Lerp(0.95f, 1.25f, (float)rng.NextDouble())));
            }

            // Roadside red sandstone boulders
            for (int i = 0; i < 16; i++)
            {
                bool left = (i % 2 == 0);
                float localZ = Mathf.Lerp(6f, 114f, (float)rng.NextDouble());
                float worldZ = slotStartZ + localZ;
                float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 37f, 49f);
                if (zEnv < 0.2f) continue;

                float absX = Mathf.Lerp(15.5f, 44f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                EvalDesertHeight(x, absX, worldZ, zEnv, out float gy, out _);

                int variant = rng.Next(0, 4);
                float s = Mathf.Lerp(1.2f, 3.6f, (float)rng.NextDouble());
                st.desBoulderMatrices[variant].Add(Matrix4x4.TRS(
                    new Vector3(x, gy - s * 0.22f, worldZ),
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    new Vector3(s * 1.25f, s * 0.72f, s)));
            }

            // Saguaro Cacti
            for (int c = 0; c < 20; c++)
            {
                bool left = (c % 2 == 0);
                float localZ = Mathf.Lerp(4f, 116f, (float)rng.NextDouble());
                float worldZ = slotStartZ + localZ;
                float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 37f, 49f);
                if (zEnv < 0.15f) continue;

                float absX = Mathf.Lerp(15.2f, 68f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                EvalDesertHeight(x, absX, worldZ, zEnv, out float gy, out _);

                int variant = rng.Next(0, 2);
                float scale = Mathf.Lerp(0.82f, 1.38f, (float)rng.NextDouble());
                st.saguaroMatrices[variant].Add(Matrix4x4.TRS(
                    new Vector3(x, gy - 0.12f, worldZ),
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    Vector3.one * scale));
            }

            // Agave Rosettes
            for (int a = 0; a < 26; a++)
            {
                bool left = (a % 2 == 1);
                float localZ = Mathf.Lerp(4f, 116f, (float)rng.NextDouble());
                float worldZ = slotStartZ + localZ;
                float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 37f, 49f);
                if (zEnv < 0.12f) continue;

                float absX = Mathf.Lerp(14.6f, 40f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                EvalDesertHeight(x, absX, worldZ, zEnv, out float gy, out _);

                float scale = Mathf.Lerp(0.75f, 1.35f, (float)rng.NextDouble());
                st.agaveMatrices.Add(Matrix4x4.TRS(
                    new Vector3(x, gy - 0.05f, worldZ),
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    Vector3.one * scale));
            }
        }

        // =====================================================================
        // CONTINUOUS WORLD-SPACE NOISE MATH (0 GC, SEAMLESS ACROSS CHUNKS)
        // =====================================================================
        private float EvalBiomeWorldEnvelope(float cycleSlot, float localZ, float startSlot, float endSlot)
        {
            float slotPos = cycleSlot + localZ / chunkLengthMeters;
            float distFromStart = (slotPos - startSlot) * chunkLengthMeters;
            float distToEnd = ((endSlot + 1f) - slotPos) * chunkLengthMeters;
            return SmoothStep01(0f, 105f, distFromStart) * SmoothStep01(0f, 105f, distToEnd);
        }

        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(edge0, edge1, x));
        }

        private static float Fbm3(float x, float y)
        {
            float sum = 0f, amp = 0.54f, norm = 0f;
            for (int o = 0; o < 3; o++)
            {
                sum += Mathf.PerlinNoise(x, y) * amp;
                norm += amp;
                x = x * 2.03f + 17.1f;
                y = y * 2.03f - 11.3f;
                amp *= 0.5f;
            }
            return sum / norm;
        }

        private static float Fbm4(float x, float y)
        {
            float sum = 0f, amp = 0.54f, norm = 0f;
            for (int o = 0; o < 4; o++)
            {
                sum += Mathf.PerlinNoise(x, y) * amp;
                norm += amp;
                x = x * 2.04f + 23.7f;
                y = y * 2.04f - 15.9f;
                amp *= 0.5f;
            }
            return sum / norm;
        }

        private static float SmoothRidgedFbm3(float x, float y)
        {
            float sum = 0f, amp = 0.56f, norm = 0f;
            for (int o = 0; o < 3; o++)
            {
                float d = Mathf.PerlinNoise(x, y) * 2.0f - 1.0f;
                // Smooth C1-continuous rounded alpine ridge (no sharp V-notch or sawtooth aliasing)
                float n = 1.0f - Mathf.Sqrt(d * d + 0.085f);
                n = Mathf.Clamp01(n / (1.0f - Mathf.Sqrt(0.085f)));
                sum += (n * n) * amp;
                norm += amp;
                x = x * 1.98f - 13.4f;
                y = y * 1.98f + 29.2f;
                amp *= 0.46f;
            }
            return sum / norm;
        }

        private static float RidgedFbm4(float x, float y)
        {
            float sum = 0f, amp = 0.54f, norm = 0f;
            for (int o = 0; o < 4; o++)
            {
                float n = 1.0f - Mathf.Abs(Mathf.PerlinNoise(x, y) * 2.0f - 1.0f);
                sum += (n * n) * amp;
                norm += amp;
                x = x * 2.07f - 13.4f;
                y = y * 2.07f + 29.2f;
                amp *= 0.5f;
            }
            return sum / norm;
        }
    }
}
