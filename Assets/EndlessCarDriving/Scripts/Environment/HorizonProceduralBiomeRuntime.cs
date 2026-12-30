using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.Environment
{
    /// <summary>
    /// Runtime procedural biome terrain &amp; GPU-instanced prop generator for the 12-chunk highway pool.
    /// Drives a 76-slot (9,120m) continuous scenic loop: city, forest, mountain pass, desert, palm coast, redwoods.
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
            Forest = 3,
            Coast = 4,
            Redwood = 5
        }

        /// <summary>Light props of the coast, the redwoods and the high desert. Built by ScenicPropsBuilder.</summary>
        public enum ScenicKind
        {
            Palm, RedwoodTrunk, RedwoodCrown, RedwoodCrownFar, UtilityPole, LogPile, JoshuaTree, FerrisWheel,
            PalmLeaning, PalmFar, PalmLeaningFar, Count
        }

        [System.Serializable]
        public sealed class ScenicProp
        {
            public Mesh mesh;
            public Material[] materials; // one per submesh
            public int slotsAhead;       // drawn up to this many chunks ahead
        }

        public const int CycleSlots = 76;
        public const float PoleSpacing = 40f;
        private const int FirstPoleSlot = 44, EndPoleSlot = 62; // high desert and the whole coast
        private const int FirstJoshuaSlot = 44;
        private const int FerrisWheelSlot = 55;
        private const float PalmDetailDistance = 70f; // light palms take over from here on

        /// <summary>The loop plan. HorizonTerrainField and URP_CoastalOcean use the same slots.</summary>
        public static BiomeKind BiomeForCycle(int cycle)
        {
            if (cycle < 14 || cycle >= 74) return BiomeKind.City; // 74, 75, 0-13
            if (cycle < 24) return BiomeKind.Forest;
            if (cycle < 37) return BiomeKind.Mountain;
            if (cycle < 50) return BiomeKind.Desert;
            if (cycle < 62) return BiomeKind.Coast;
            return BiomeKind.Redwood;
        }

        public static int WrapSlot(int worldSlot) => ((worldSlot % CycleSlots) + CycleSlots) % CycleSlots;

        [Header("Loop Configuration")]
        [SerializeField] private float chunkLengthMeters = 120f;

        [Header("Pooled Chunk References")]
        [SerializeField] private Transform[] chunkRoots;
        [SerializeField] private GameObject[] cityChunkVisuals;
        [SerializeField] private GameObject[] streetFurnitureVisuals;
        [SerializeField] private MeshFilter[] biomeTerrainFilters;
        [SerializeField] private MeshRenderer[] biomeTerrainRenderers;
        [SerializeField] private GameObject[] biomeGutterObjects;

        [Header("Roadside Barriers (built by RoadsideBarrierBuilder)")]
        [SerializeField] private MeshFilter[] barrierFilters; // one per chunk
        [SerializeField] private Mesh guardrailMesh;          // steel rail on posts: open country
        [SerializeField] private Mesh guardrailDistantMesh;
        [SerializeField] private Mesh parapetMesh;            // concrete with a handrail: city and bridge
        [SerializeField] private Mesh tunnelParapetMesh;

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
        [SerializeField] private Mesh tunnelSegmentDistantMesh; // light versions, built by TunnelLodBuilder
        [SerializeField] private Mesh tunnelFanDistantMesh;
        [SerializeField] private Material tunnelFanMaterial;
        [SerializeField] private Mesh flyoverInterchangeMesh;

        [Header("Terrain Materials")]
        [SerializeField] private Material mountainTerrainMaterial;
        [SerializeField] private Material desertTerrainMaterial;

        [Header("City Instanced Meshes & Materials")]
        [SerializeField] private Mesh[] buildingArchetypes;        // 8 building types with full street-level detail
        [SerializeField] private Mesh[] buildingDistantArchetypes; // same 8, few triangles, for back rows and far slots
        [SerializeField] private Mesh[] streetPropMeshes;          // footpath furniture for one side of a chunk, 2 variants
        [SerializeField] private Mesh promenadePropMesh;           // sea railing, lamps and benches
        [SerializeField] private Material streetPropMaterial;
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
        [SerializeField] private Mesh[] mesaMeshes;         // 4 buttes, about 1 wide and 2.2 high
        [SerializeField] private Mesh sandstoneArchMesh;
        [SerializeField] private Mesh[] saguaroMeshes;      // 2 fluted saguaro variants
        [SerializeField] private Mesh agaveMesh;
        [SerializeField] private Material desertFloraMaterial;

        [Header("Coast, Redwood & High Desert Props (indexed by ScenicKind)")]
        [SerializeField] private ScenicProp[] scenicProps;

        // Roadside terrain grid per side. HorizonFarTerrain continues the same height field beyond TerrainMaxX.
        private const int GridX = 36;
        private const int GridZ = 41;
        private const float RoadCurbX = 12.70f;
        private const float TerrainMaxX = 285f;

        private NativeArray<float> terrainColumns;
        private Material biomeBlendMaterial;
        private Material mountainGroundMaterial; // the terrain materials are shared with the boulders, which have no relief map
        private Material desertGroundMaterial;
        private HorizonFarTerrain farTerrain;

        private sealed class ChunkPoolState
        {
            public int assignedWorldSlot = int.MinValue;
            public BiomeKind biome = BiomeKind.City;
            public HorizonTerrainStrip terrain;

            public readonly List<Matrix4x4>[] buildingMatrices = new List<Matrix4x4>[8];     // facing the road
            public readonly List<Matrix4x4>[] backBuildingMatrices = new List<Matrix4x4>[8]; // rows behind
            public readonly List<Matrix4x4>[] streetPropMatrices = { new List<Matrix4x4>(2), new List<Matrix4x4>(2) };
            public readonly List<Matrix4x4> promenadeMatrices = new List<Matrix4x4>(1);
            public readonly List<Matrix4x4>[] scenicMatrices = new List<Matrix4x4>[(int)ScenicKind.Count];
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
                for (int i = 0; i < scenicMatrices.Length; i++) scenicMatrices[i] = new List<Matrix4x4>(16);
                for (int i = 0; i < 8; i++)
                {
                    buildingMatrices[i] = new List<Matrix4x4>(8);
                    backBuildingMatrices[i] = new List<Matrix4x4>(12);
                }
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
                for (int i = 0; i < 8; i++)
                {
                    buildingMatrices[i].Clear();
                    backBuildingMatrices[i].Clear();
                }
                for (int i = 0; i < 2; i++) streetPropMatrices[i].Clear();
                promenadeMatrices.Clear();
                for (int i = 0; i < scenicMatrices.Length; i++) scenicMatrices[i].Clear();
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
            EnableInstancing(streetPropMaterial);
            EnableInstancing(mountainTerrainMaterial);
            EnableInstancing(desertTerrainMaterial);
            EnableInstancing(shrubMaterial);
            EnableInstancing(desertFloraMaterial);
            if (scenicProps != null)
                foreach (ScenicProp prop in scenicProps)
                    if (prop.materials != null) foreach (var m in prop.materials) EnableInstancing(m);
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

            biomeBlendMaterial = CreateBiomeBlendMaterial();
            mountainGroundMaterial = CreateGroundMaterial(mountainTerrainMaterial);
            desertGroundMaterial = CreateGroundMaterial(desertTerrainMaterial);
            terrainColumns = BuildTerrainColumns();
            int[] terrainTriangles = HorizonTerrainStrip.BuildTriangles(terrainColumns.Length, GridZ, distant: false);

            int n = chunkRoots != null ? chunkRoots.Length : 0;
            poolStates = new ChunkPoolState[n];
            for (int i = 0; i < n; i++)
            {
                var st = new ChunkPoolState
                {
                    terrain = new HorizonTerrainStrip($"ProceduralBiomeMesh_{i:00}", terrainColumns, GridZ, chunkLengthMeters, false, terrainTriangles)
                };

                if (biomeTerrainFilters != null && i < biomeTerrainFilters.Length && biomeTerrainFilters[i] != null)
                {
                    biomeTerrainFilters[i].sharedMesh = st.terrain.Mesh;
                }

                poolStates[i] = st;
            }

            if (Application.isPlaying)
            {
                farTerrain = gameObject.AddComponent<HorizonFarTerrain>();
                farTerrain.Initialize(mountainTerrainMaterial, desertTerrainMaterial, biomeBlendMaterial);
            }
        }

        private void OnDestroy()
        {
            if (poolStates != null)
                foreach (ChunkPoolState st in poolStates) st.terrain.Dispose();
            if (terrainColumns.IsCreated) terrainColumns.Dispose();
            DestroyRuntime(biomeBlendMaterial);
            DestroyRuntime(mountainGroundMaterial);
            DestroyRuntime(desertGroundMaterial);
        }

        /// <summary>Uploads finished terrain jobs and keeps the distant ranges around the player. Pass wait to finish everything now.</summary>
        public void UpdateTerrain(float playerZ, bool wait)
        {
            EnsureInitialized();
            for (int i = 0; i < poolStates.Length; i++)
            {
                ChunkPoolState st = poolStates[i];
                if (st.terrain.TryFinish(wait) && st.biome != BiomeKind.City && biomeTerrainRenderers[i] != null)
                    biomeTerrainRenderers[i].enabled = true;
            }
            if (farTerrain != null) farTerrain.Refresh(playerZ, wait);
        }

        private static void DestroyRuntime(Material m)
        {
            if (m == null) return;
            if (Application.isPlaying) Destroy(m);
            else DestroyImmediate(m);
        }

        private static Material CreateGroundMaterial(Material source)
        {
            var m = new Material(source) { name = source.name + " (Ground)", hideFlags = HideFlags.DontSave };
            m.SetFloat(HorizonTerrainRelief.UseReliefId, 1f);
            return m;
        }

        // The alpine material plus the desert textures, used only where the two biomes meet
        private Material CreateBiomeBlendMaterial()
        {
            var m = new Material(mountainTerrainMaterial) { name = "Mat_Env_BiomeBlend (Runtime)", hideFlags = HideFlags.DontSave };
            m.EnableKeyword("_BIOME_BLEND");
            m.SetFloat(HorizonTerrainRelief.UseReliefId, 1f);
            m.SetTexture("_DesertFlatAlbedo", desertTerrainMaterial.GetTexture("_PrimaryAlbedo"));
            m.SetTexture("_DesertSteepAlbedo", desertTerrainMaterial.GetTexture("_SteepAlbedo"));
            m.SetFloat("_DesertFlatScale", desertTerrainMaterial.GetFloat("_FlatScale"));
            m.SetFloat("_DesertSteepScale", desertTerrainMaterial.GetFloat("_SteepScale"));
            return m;
        }

        private static NativeArray<float> BuildTerrainColumns()
        {
            var columns = new NativeArray<float>(GridX + 2, Allocator.Persistent);
            for (int ix = -1; ix <= GridX; ix++)
            {
                float t = ix / (float)(GridX - 1);
                // Dense next to the highway shoulder, wider towards the outer edge
                columns[ix + 1] = Mathf.LerpUnclamped(RoadCurbX, TerrainMaxX, Mathf.LerpUnclamped(t, t * Mathf.Abs(t), 0.62f));
            }
            return columns;
        }

        private static void EnableInstancing(Material mat)
        {
            if (mat != null && !mat.enableInstancing)
                mat.enableInstancing = true;
        }

        public BiomeKind GetBiomeForSlot(int worldSlot) => BiomeForCycle(WrapSlot(worldSlot));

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

            int cycleSlot = WrapSlot(worldSlot);
            bool isBridgeSpan = isCity && (cycleSlot >= 7 && cycleSlot <= 9);
            bool isTunnelSpan = isMtn && (cycleSlot >= 29 && cycleSlot <= 31);
            bool isFlyoverSlot = isCity && (cycleSlot == 3 || cycleSlot == 11);

            if (cityChunkVisuals != null && poolIdx < cityChunkVisuals.Length && cityChunkVisuals[poolIdx] != null)
                cityChunkVisuals[poolIdx].SetActive(isCity && !isBridgeSpan);

            if (streetFurnitureVisuals != null && poolIdx < streetFurnitureVisuals.Length && streetFurnitureVisuals[poolIdx] != null)
                streetFurnitureVisuals[poolIdx].SetActive(!isTunnelSpan);

            if (biomeGutterObjects != null && poolIdx < biomeGutterObjects.Length && biomeGutterObjects[poolIdx] != null)
                biomeGutterObjects[poolIdx].SetActive(false); // the guardrail mesh brings its own gravel shoulder

            if (biomeTerrainRenderers != null && poolIdx < biomeTerrainRenderers.Length && biomeTerrainRenderers[poolIdx] != null)
            {
                biomeTerrainRenderers[poolIdx].gameObject.SetActive(!isCity);
                if (!isCity)
                {
                    bool touchesDesertJoint = isDes != (GetBiomeForSlot(worldSlot - 1) == BiomeKind.Desert)
                                           || isDes != (GetBiomeForSlot(worldSlot + 1) == BiomeKind.Desert);
                    biomeTerrainRenderers[poolIdx].sharedMaterial = touchesDesertJoint ? biomeBlendMaterial : isDes ? desertGroundMaterial : mountainGroundMaterial;
                    biomeTerrainRenderers[poolIdx].enabled = false; // shown again by UpdateTerrain once the new mesh is in
                    st.terrain.Schedule(worldSlot * chunkLengthMeters);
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
                PopulateForestProps(st, worldSlot);
            }
            else if (isMtn)
            {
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
                PopulateDesertProps(st, worldSlot);
            }
            else if (biome == BiomeKind.Coast) PopulateCoastProps(st, worldSlot);
            else PopulateRedwoodProps(st, worldSlot);

            PlaceUtilityPoles(st, cycleSlot, slotStartZ);
        }

        private void RefreshBarriers()
        {
            for (int i = 0; barrierFilters != null && i < barrierFilters.Length && i < poolStates.Length; i++)
            {
                ChunkPoolState st = poolStates[i];
                if (barrierFilters[i] == null || st.assignedWorldSlot == int.MinValue) continue;
                int cycle = WrapSlot(st.assignedWorldSlot);
                Mesh mesh = st.biome == BiomeKind.City ? parapetMesh
                    : cycle >= 29 && cycle <= 31 ? tunnelParapetMesh
                    : st.assignedWorldSlot > currentAnchorSlot + 1 ? guardrailDistantMesh : guardrailMesh;
                if (barrierFilters[i].sharedMesh != mesh) barrierFilters[i].sharedMesh = mesh;
            }
        }

        private void LateUpdate()
        {
            if (!initialized || poolStates == null) return;
            RefreshBarriers();

            int minNear = currentAnchorSlot - 1;
            int maxNear = currentAnchorSlot + 3;
            int maxHero = currentAnchorSlot + 2;
            int maxLandmarkSlot = currentAnchorSlot + 4;
            RefreshCullViews();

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

            // 1. City buildings. Full detail only for the row facing the road in the nearest slots; everything else uses
            //    the light version. Layer 9 is what the rear mirrors skip.
            if (buildingMaterial != null)
            {
                for (int a = 0; a < 8; a++)
                {
                    Mesh near = PickMesh(buildingArchetypes, a), distant = PickMesh(buildingDistantArchetypes, a) ?? near;
                    ClearBatches();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.biome != BiomeKind.City || ps.assignedWorldSlot < minNear || ps.assignedWorldSlot > maxHero) continue;
                        bool ahead = ps.assignedWorldSlot > currentAnchorSlot;
                        AddVisible(ahead ? batchAheadBuffer : batchBuffer, ps.buildingMatrices[a], near, !ahead);
                    }
                    RenderRoadside(near, buildingMaterial, 0);
                    RenderBatch(near, buildingMaterial, 0, batchAheadBuffer, EnvMainOnlyLayer);

                    ClearBatches();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.biome != BiomeKind.City || ps.assignedWorldSlot < minNear) continue;
                        bool ahead = ps.assignedWorldSlot > currentAnchorSlot;
                        List<Matrix4x4> target = ahead ? batchAheadBuffer : batchBuffer;
                        AddVisible(target, ps.backBuildingMatrices[a], distant, !ahead);
                        if (ps.assignedWorldSlot > maxHero) AddVisible(target, ps.buildingMatrices[a], distant, !ahead);
                    }
                    RenderRoadside(distant, buildingMaterial, 0);
                    RenderBatch(distant, buildingMaterial, 0, batchAheadBuffer, EnvMainOnlyLayer);
                }
            }

            // Footpath furniture and the promenade
            if (streetPropMaterial != null)
            {
                RenderLandmarkPool(PickMesh(streetPropMeshes, 0), streetPropMaterial, 0, s => s.streetPropMatrices[0], minNear, currentAnchorSlot, maxHero);
                RenderLandmarkPool(PickMesh(streetPropMeshes, 1), streetPropMaterial, 0, s => s.streetPropMatrices[1], minNear, currentAnchorSlot, maxHero);
                RenderLandmarkPool(promenadePropMesh, streetPropMaterial, 0, s => s.promenadeMatrices, minNear, currentAnchorSlot, maxHero);
            }
            // 2. Downloaded Trees (Folder 1, Folder 3, Folder 4, Folder 5 LOD2) & Bushes
            if (tree1Meshes != null && tree1Materials != null && tree1Materials.Length >= 2)
            {
                int tCount = Mathf.Min(2, tree1Meshes.Length);
                for (int t = 0; t < tCount; t++)
                {
                    if (tree1Meshes[t] == null) continue;
                    ClearBatches();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.biome == BiomeKind.Desert) continue;
                        if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= currentAnchorSlot)
                            AddVisible(batchBuffer, ps.tree1Matrices[t], tree1Meshes[t], true);
                        else if (ps.assignedWorldSlot > currentAnchorSlot && ps.assignedWorldSlot <= maxNear)
                            AddVisible(batchAheadBuffer, ps.tree1Matrices[t], tree1Meshes[t], false);
                    }
                    RenderRoadside(tree1Meshes[t], tree1Materials[0], 0);
                    RenderRoadside(tree1Meshes[t], tree1Materials[1], 1);
                    RenderBatch(tree1Meshes[t], tree1Materials[0], 0, batchAheadBuffer, EnvMainOnlyLayer);
                    RenderBatch(tree1Meshes[t], tree1Materials[1], 1, batchAheadBuffer, EnvMainOnlyLayer);
                }
            }

            if (tree4Mesh != null && tree4Materials != null && tree4Materials.Length >= 2)
            {
                ClearBatches();
                for (int p = 0; p < poolStates.Length; p++)
                {
                    var ps = poolStates[p];
                    if (ps.assignedWorldSlot >= currentAnchorSlot && ps.assignedWorldSlot <= currentAnchorSlot + 1 && ps.biome == BiomeKind.City)
                        AddVisible(batchBuffer, ps.tree4Matrices, tree4Mesh, false);
                }
                RenderBatch(tree4Mesh, tree4Materials[0], 0, batchBuffer, EnvMainOnlyLayer);
                RenderBatch(tree4Mesh, tree4Materials[1], 1, batchBuffer, EnvMainOnlyLayer);
            }

            if (cityDeciduousTreeMesh != null && cityDeciduousTreeMaterials != null && cityDeciduousTreeMaterials.Length >= 2)
            {
                ClearBatches();
                for (int p = 0; p < poolStates.Length; p++)
                {
                    var ps = poolStates[p];
                    if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= currentAnchorSlot)
                        AddVisible(batchBuffer, ps.cityTreeMatrices, cityDeciduousTreeMesh, true);
                    else if (ps.assignedWorldSlot > currentAnchorSlot && ps.assignedWorldSlot <= maxHero)
                        AddVisible(batchAheadBuffer, ps.cityTreeMatrices, cityDeciduousTreeMesh, false);
                }
                RenderRoadside(cityDeciduousTreeMesh, cityDeciduousTreeMaterials[0], 0);
                RenderRoadside(cityDeciduousTreeMesh, cityDeciduousTreeMaterials[1], 1);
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
                    ClearBatches();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.biome == BiomeKind.Desert) continue;
                        if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= currentAnchorSlot)
                            AddVisible(batchBuffer, ps.firMatrices[f], firTreeMeshes[f], true);
                        else if (ps.assignedWorldSlot > currentAnchorSlot && ps.assignedWorldSlot <= maxHero)
                            AddVisible(batchAheadBuffer, ps.firMatrices[f], firTreeMeshes[f], false);
                    }
                    RenderRoadside(firTreeMeshes[f], firTreeMaterials[0], 0);
                    RenderRoadside(firTreeMeshes[f], firTreeMaterials[1], 1);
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
                    ClearBatches();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= maxHero && ps.biome != BiomeKind.Desert)
                            AddVisible(batchBuffer, ps.bushMatrices[b], bushMeshes[b], false);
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
                    ClearBatches();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= maxHero && ps.biome != BiomeKind.Desert && ps.biome != BiomeKind.City)
                            AddVisible(batchBuffer, ps.mtnBoulderMatrices[b], boulderMeshes[b], false);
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
                        ClearBatches();
                        for (int p = 0; p < poolStates.Length; p++)
                        {
                            var ps = poolStates[p];
                            if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= maxHero && ps.biome == BiomeKind.Desert)
                                AddVisible(batchBuffer, ps.desBoulderMatrices[b], boulderMeshes[b], false);
                        }
                        RenderBatch(boulderMeshes[b], desertTerrainMaterial, 0, batchBuffer, EnvMainOnlyLayer);
                    }
                }

                for (int m = 0; mesaMeshes != null && m < Mathf.Min(4, mesaMeshes.Length); m++) RenderDesertRocks(mesaMeshes[m], m);
                RenderDesertRocks(sandstoneArchMesh, -1);
            }

            if (desertFloraMaterial != null)
            {
                if (saguaroMeshes != null)
                {
                    int sCount = Mathf.Min(2, saguaroMeshes.Length);
                    for (int s = 0; s < sCount; s++)
                    {
                        if (saguaroMeshes[s] == null) continue;
                        ClearBatches();
                        for (int p = 0; p < poolStates.Length; p++)
                        {
                            var ps = poolStates[p];
                            if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= maxHero && ps.biome == BiomeKind.Desert)
                                AddVisible(batchBuffer, ps.saguaroMatrices[s], saguaroMeshes[s], false);
                        }
                        RenderBatch(saguaroMeshes[s], desertFloraMaterial, 0, batchBuffer, EnvMainOnlyLayer);
                    }
                }

                if (agaveMesh != null)
                {
                    ClearBatches();
                    for (int p = 0; p < poolStates.Length; p++)
                    {
                        var ps = poolStates[p];
                        if (ps.assignedWorldSlot >= minNear && ps.assignedWorldSlot <= maxHero && ps.biome == BiomeKind.Desert)
                            AddVisible(batchBuffer, ps.agaveMatrices, agaveMesh, false);
                    }
                    RenderBatch(agaveMesh, desertFloraMaterial, 0, batchBuffer, EnvMainOnlyLayer);
                }
            }

            // Coast, redwood and high desert props
            for (int k = 0; scenicProps != null && k < scenicProps.Length; k++)
            {
                ScenicProp prop = scenicProps[k];
                if (prop.mesh == null || prop.materials == null) continue;
                // The light crowns take over where the full ones stop
                int first = k == (int)ScenicKind.RedwoodCrownFar ? currentAnchorSlot + scenicProps[(int)ScenicKind.RedwoodCrown].slotsAhead + 1 : minNear;
                // Palms change to their light version one by one, by distance
                bool palm = k == (int)ScenicKind.Palm || k == (int)ScenicKind.PalmLeaning, palmFar = k == (int)ScenicKind.PalmFar || k == (int)ScenicKind.PalmLeaningFar;
                int source = !palmFar ? k : k == (int)ScenicKind.PalmFar ? (int)ScenicKind.Palm : (int)ScenicKind.PalmLeaning;
                ClearBatches();
                for (int p = 0; p < poolStates.Length; p++)
                {
                    var ps = poolStates[p];
                    if (ps.assignedWorldSlot < first || ps.assignedWorldSlot > currentAnchorSlot + prop.slotsAhead) continue;
                    bool ahead = ps.assignedWorldSlot > currentAnchorSlot;
                    List<Matrix4x4> target = ahead ? batchAheadBuffer : batchBuffer, list = ps.scenicMatrices[source];
                    if (!palm && !palmFar) { AddVisible(target, list, prop.mesh, !ahead); continue; }
                    for (int i = 0; i < list.Count; i++)
                    {
                        bool close = mainView.active ? Mathf.Abs(list[i].m23 - mainView.origin.z) < PalmDetailDistance : !ahead;
                        if (close == palm) AddVisible(target, list[i], prop.mesh, !ahead);
                    }
                }
                for (int sm = 0; sm < Mathf.Min(prop.mesh.subMeshCount, prop.materials.Length); sm++)
                {
                    RenderRoadside(prop.mesh, prop.materials[sm], sm);
                    RenderBatch(prop.mesh, prop.materials[sm], sm, batchAheadBuffer, EnvMainOnlyLayer);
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
                // The last slot starts at least 120 m ahead, where the merged details are about two pixels in size
                Mesh far = tunnelSegmentDistantMesh != null ? tunnelSegmentDistantMesh : tunnelSegmentMesh;
                int farSlot = currentAnchorSlot + 2;
                for (int sm = 0; sm < count; sm++)
                {
                    RenderLandmarkPool(tunnelSegmentMesh, downloadedTunnelMaterials[sm], sm, s => s.tunnelSegMatrices, minNear, currentAnchorSlot, farSlot - 1);
                    RenderLandmarkPool(far, downloadedTunnelMaterials[sm], sm, s => s.tunnelSegMatrices, int.MaxValue, farSlot - 1, farSlot);
                }
            }
            if (tunnelFanMesh != null && tunnelFanMaterial != null)
            {
                Mesh far = tunnelFanDistantMesh != null ? tunnelFanDistantMesh : tunnelFanMesh;
                ClearBatches();
                for (int p = 0; p < poolStates.Length; p++)
                {
                    var ps = poolStates[p];
                    // Fans up to the first 60 m tile of the next chunk (<= 3 banks = 180 m ahead)
                    int banks = ps.assignedWorldSlot == currentAnchorSlot ? 2 : ps.assignedWorldSlot == currentAnchorSlot + 1 ? 1 : 0;
                    for (int i = 0; i < Mathf.Min(banks, ps.tunnelFanMatrices.Count); i++)
                    {
                        Matrix4x4 m = ps.tunnelFanMatrices[i];
                        if (!IsVisible(m, tunnelFanMesh)) continue;
                        bool close = !mainView.active || m.m23 - mainView.origin.z < 55f;
                        (close ? batchBuffer : batchAheadBuffer).Add(m);
                    }
                }
                RenderBatch(tunnelFanMesh, tunnelFanMaterial, 0, batchBuffer, EnvMainOnlyLayer);
                RenderBatch(far, tunnelFanMaterial, 0, batchAheadBuffer, EnvMainOnlyLayer);
            }
        }

        // =====================================================================
        // PER-INSTANCE CULLING
        // =====================================================================
        // RenderMeshInstanced only culls a whole batch, so everything behind the driver used to be drawn as well.
        private struct CullView
        {
            public Vector3 origin, forward;
            public Vector3 left, right, bottom, top; // inward normals
            public float range;
            public bool active;

            public bool Contains(Vector3 centre, float radius)
            {
                Vector3 d = centre - origin;
                float depth = Vector3.Dot(d, forward);
                return depth > -radius && depth < range + radius && Vector3.Dot(d, left) > -radius && Vector3.Dot(d, right) > -radius
                    && Vector3.Dot(d, bottom) > -radius && Vector3.Dot(d, top) > -radius;
            }
        }

        private const float HeadTurnMargin = 7f; // degrees: the head moves on between this test and the frame reaching the display
        private const float EyeOffsetMargin = 0.1f;

        private readonly List<Matrix4x4> mirrorBuffer = new List<Matrix4x4>(256);
        private CullView mirrorView;
        private readonly Dictionary<Mesh, Vector4> meshSpheres = new Dictionary<Mesh, Vector4>();
        private CullView mainView;
        private bool cullProps = true;
        private Camera mainCamera;
        private Vehicle.VehicleRearMirrorSystem mirrors;

#if UNITY_EDITOR
        // An open Scene view looks at the same instances. Without its own test, props behind the car blink there,
        // because they are only submitted on the frames a mirror renders.
        private readonly List<CullView> sceneViews = new List<CullView>();

        private void RefreshSceneViews()
        {
            sceneViews.Clear();
            foreach (object o in UnityEditor.SceneView.sceneViews)
                if (o is UnityEditor.SceneView v && v.camera != null) sceneViews.Add(MakeView(v.camera, 15f, 100000f));
        }
#endif

        private Camera stereoInitCamera;
        private int stereoInitRenderedFrame = -1;

        private void RefreshCullViews()
        {
#if UNITY_EDITOR
            RefreshSceneViews();
#endif
            if (mainCamera == null || !mainCamera.isActiveAndEnabled) mainCamera = Camera.main;
            if (mirrors == null) mirrors = FindAnyObjectByType<Vehicle.VehicleRearMirrorSystem>();
            if (mainCamera != stereoInitCamera)
            {
                stereoInitCamera = mainCamera;
                stereoInitRenderedFrame = Time.renderedFrameCount;
            }
            bool allowStereo = mainCamera != null && Time.renderedFrameCount > stereoInitRenderedFrame;
            mainView = MakeView(mainCamera, HeadTurnMargin, 100000f, allowStereo);
            Camera mirror = mirrors != null ? mirrors.MirrorCamera : null;
            mirrorView = mirror != null && mirror.enabled ? MakeView(mirror, 2f, mirror.farClipPlane, false) : default;
        }

        private static CullView MakeView(Camera c, float marginDegrees, float range, bool allowStereo = true)
        {
            if (c == null) return default;
            Matrix4x4 p = c.projectionMatrix;
            if (Mathf.Abs(p.m00) < 1e-5f || Mathf.Abs(p.m11) < 1e-5f) return default;
            float l = (p.m02 - 1f) / p.m00, r = (p.m02 + 1f) / p.m00, b = (p.m12 - 1f) / p.m11, t = (p.m12 + 1f) / p.m11;
            if (allowStereo && c.stereoEnabled && UnityEngine.XR.XRSettings.isDeviceActive)
            {
                for (int e = 0; e < 2; e++)
                {
                    Matrix4x4 ep = c.GetStereoProjectionMatrix((Camera.StereoscopicEye)e);
                    if (Mathf.Abs(ep.m00) < 1e-5f || Mathf.Abs(ep.m11) < 1e-5f) continue;
                    l = Mathf.Min(l, (ep.m02 - 1f) / ep.m00); r = Mathf.Max(r, (ep.m02 + 1f) / ep.m00);
                    b = Mathf.Min(b, (ep.m12 - 1f) / ep.m11); t = Mathf.Max(t, (ep.m12 + 1f) / ep.m11);
                }
            }
            float m = marginDegrees * Mathf.Deg2Rad;
            float al = Mathf.Atan(l) - m, ar = Mathf.Atan(r) + m, ab = Mathf.Atan(b) - m, at = Mathf.Atan(t) + m;
            Transform tr = c.transform;
            Vector3 f = tr.forward, x = tr.right, y = tr.up;
            return new CullView
            {
                active = true, range = range, forward = f, origin = tr.position,
                left = x * Mathf.Cos(al) - f * Mathf.Sin(al), right = f * Mathf.Sin(ar) - x * Mathf.Cos(ar),
                bottom = y * Mathf.Cos(ab) - f * Mathf.Sin(ab), top = f * Mathf.Sin(at) - y * Mathf.Cos(at)
            };
        }

        /// <summary>True when the driver can see the object.</summary>
        private bool IsVisible(in Matrix4x4 m, Mesh mesh)
        {
            if (!cullProps || !mainView.active) return true;
            Vector4 s = WorldSphere(m, mesh);
            if (mainView.Contains(s, s.w)) return true;
#if UNITY_EDITOR
            for (int i = 0; i < sceneViews.Count; i++)
                if (sceneViews[i].Contains(s, s.w)) return true;
#endif
            return false;
        }

        private Vector4 WorldSphere(in Matrix4x4 m, Mesh mesh)
        {
            if (!meshSpheres.TryGetValue(mesh, out Vector4 s))
            {
                Bounds bounds = mesh.bounds;
                s = new Vector4(bounds.center.x, bounds.center.y, bounds.center.z, bounds.extents.magnitude);
                meshSpheres[mesh] = s;
            }
            Vector4 centre = m.MultiplyPoint3x4(s);
            float sx = m.m00 * m.m00 + m.m10 * m.m10 + m.m20 * m.m20, sy = m.m01 * m.m01 + m.m11 * m.m11 + m.m21 * m.m21, sz = m.m02 * m.m02 + m.m12 * m.m12 + m.m22 * m.m22;
            centre.w = s.w * Mathf.Sqrt(Mathf.Max(sx, Mathf.Max(sy, sz))) + EyeOffsetMargin;
            return centre;
        }

        // Objects the mirrors show go into mirrorBuffer, whether the driver sees them directly or not
        private void AddVisible(List<Matrix4x4> target, in Matrix4x4 m, Mesh mesh, bool inMirrors)
        {
            if (IsVisible(m, mesh)) target.Add(m);
            if (!inMirrors || !mirrorView.active) return;
            Vector4 s = WorldSphere(m, mesh);
            if (mirrorView.Contains(s, s.w)) mirrorBuffer.Add(m);
        }

        private void AddVisible(List<Matrix4x4> target, List<Matrix4x4> source, Mesh mesh, bool inMirrors)
        {
            if (mesh == null) return;
            for (int i = 0; i < source.Count; i++) AddVisible(target, source[i], mesh, inMirrors);
        }

        private void ClearBatches()
        {
            batchBuffer.Clear();
            batchAheadBuffer.Clear();
            mirrorBuffer.Clear();
        }

        /// <summary>Draws the collected objects near the car: once for the driver, and those in the mirrors only in the mirrors.</summary>
        private void RenderRoadside(Mesh mesh, Material mat, int submeshIndex)
        {
            RenderBatch(mesh, mat, submeshIndex, batchBuffer, EnvMainOnlyLayer);
            if (mirrorBuffer.Count > 0) RenderBatch(mesh, mat, submeshIndex, mirrorBuffer, 0, mirrors.MirrorCamera);
        }

        private static Mesh PickMesh(Mesh[] meshes, int index) => meshes != null && index < meshes.Length ? meshes[index] : null;

        private void RenderLandmarkPool(Mesh mesh, Material mat, int submeshIndex, System.Func<ChunkPoolState, List<Matrix4x4>> selector, int minMirrorSlot, int maxMirrorSlot, int maxMainSlot)
        {
            if (mesh == null || mat == null) return;
            ClearBatches();
            for (int p = 0; p < poolStates.Length; p++)
            {
                var ps = poolStates[p];
                var list = selector(ps);
                if (list.Count == 0) continue;
                if (ps.assignedWorldSlot >= minMirrorSlot && ps.assignedWorldSlot <= maxMirrorSlot)
                    AddVisible(batchBuffer, list, mesh, true);
                else if (ps.assignedWorldSlot > maxMirrorSlot && ps.assignedWorldSlot <= maxMainSlot)
                    AddVisible(batchAheadBuffer, list, mesh, false);
            }
            RenderRoadside(mesh, mat, submeshIndex);
            RenderBatch(mesh, mat, submeshIndex, batchAheadBuffer, EnvMainOnlyLayer);
        }

        // Last slot ahead of the car that still gets the full rock, and the last one that gets the lighter one.
        // Counted in slots, so a rock changes once as the car drives up and never flips back and forth with the head.
        private static readonly int[] RockLodSlots = { 2, 4 };

        /// <summary>Buttes of one variant, or the arches for variant -1, each slot with the submesh that suits its distance.</summary>
        private void RenderDesertRocks(Mesh mesh, int variant)
        {
            if (mesh == null) return;
            int lodCount = Mathf.Min(RockLodSlots.Length + 1, mesh.subMeshCount);
            for (int lod = 0; lod < lodCount; lod++)
            {
                ClearBatches();
                for (int p = 0; p < poolStates.Length; p++)
                {
                    var ps = poolStates[p];
                    if (ps.biome != BiomeKind.Desert) continue;
                    int ahead = ps.assignedWorldSlot - currentAnchorSlot;
                    int wanted = ahead < -1 || ahead > RockLodSlots[0] ? (ahead > RockLodSlots[1] ? 2 : 1) : 0;
                    if (Mathf.Min(wanted, lodCount - 1) != lod) continue;
                    var list = variant < 0 ? ps.archMatrices : ps.mesaMatrices[variant];
                    AddVisible(ahead <= 0 ? batchBuffer : batchAheadBuffer, list, mesh, ahead <= 0);
                }
                RenderRoadside(mesh, desertTerrainMaterial, lod);
                RenderBatch(mesh, desertTerrainMaterial, lod, batchAheadBuffer, EnvMainOnlyLayer);
            }
        }

        private static void RenderBatch(Mesh mesh, Material mat, int submeshIndex, List<Matrix4x4> matrices, int layer, Camera onlyIn = null)
        {
            if (mesh == null || mat == null || matrices.Count == 0) return;
            var rp = new RenderParams(mat)
            {
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                layer = layer,
                camera = onlyIn
            };
            Graphics.RenderMeshInstanced(rp, mesh, submeshIndex, matrices);
        }

        // =====================================================================
        // UNIQUE NON-REPEATING PER-SLOT PROP POPULATORS
        // =====================================================================
        // City plan, in metres. Blocks are split by the side street at local z 55-65 and, on the left, by avenues at
        // x 56-66 and 129-139. CityBlockBuilder paves the same plan. Every building fills one lot and faces the road.
        private const float LotSpacing = 26f;
        private const float LotDepth = 20.8f;
        private static readonly float[] LotCentersZ = { 14.5f, 40.5f, 79.5f, 105.5f };
        private static readonly float[] LeftRowFronts = { 26.5f, 68.5f, 99f, 142f };
        private const float RightRowFront = 26.8f;
        private const int BalconyFlats = 5; // floors are modelled, so this type is never stretched

        private static readonly int[] FrontTypes = { 4, 6, 5, 1, 7, 2, 6, 5, 0, 4, 3 };
        private static readonly int[] TowerTypes = { 0, 1, 2, 3, 7, 4, 3, 2 };

        private void PopulateCityProps(ChunkPoolState st, int worldSlot)
        {
            var rng = new System.Random(unchecked(worldSlot * 73856093 ^ 19349663));
            float slotStartZ = worldSlot * chunkLengthMeters;
            int cycleSlot = WrapSlot(worldSlot);
            const float ground = HorizonTerrainField.CityGroundY;
            float R(float lo, float hi) => Mathf.Lerp(lo, hi, (float)rng.NextDouble());

            // Walking on by an odd step means neighbours along the road never share a type
            int walk = worldSlot * 4;
            for (int r = 0; r < LeftRowFronts.Length; r++)
                for (int i = 0; i < LotCentersZ.Length; i++)
                {
                    float x = -(LeftRowFronts[r] + LotDepth * 0.5f);
                    bool underDeck = UnderFlyover(cycleSlot, x, LotCentersZ[i]);
                    if (underDeck || r == 0 && rng.NextDouble() < 0.09)
                    {
                        if (r == 0) AddPocketPark(st, x, slotStartZ + LotCentersZ[i], underDeck ? 0.72f : 0.95f, rng);
                        continue;
                    }
                    int[] types = r == 0 ? FrontTypes : TowerTypes;
                    int type = types[(((walk + i) * 3 + r * 5) % types.Length + types.Length) % types.Length];
                    float floors = r == 0 ? 0.50f + 0.25f * rng.Next(0, 3) : 0.75f + 0.25f * (r + rng.Next(0, 3));
                    AddBuilding(st, type, x, ground, slotStartZ + LotCentersZ[i], floors, r > 0, rng);
                }

            // Waterfront: one row of lower buildings, with open lots that keep the sea in view
            for (int i = 0; i < LotCentersZ.Length; i++)
            {
                float x = RightRowFront + LotDepth * 0.5f;
                bool underDeck = UnderFlyover(cycleSlot, x, LotCentersZ[i]);
                if (underDeck || ((worldSlot * 4 + i) % 3 + 3) % 3 == 1)
                {
                    AddPocketPark(st, x, slotStartZ + LotCentersZ[i], underDeck ? 0.72f : 0.95f, rng);
                    continue;
                }
                int type = FrontTypes[(((walk + i) * 3 + 4) % FrontTypes.Length + FrontTypes.Length) % FrontTypes.Length];
                AddBuilding(st, type, x, ground, slotStartZ + LotCentersZ[i], 0.50f + 0.25f * rng.Next(0, 3), false, rng);
            }

            // Footpath furniture on both sides, promenade by the water
            int variant = worldSlot & 1;
            st.streetPropMatrices[variant].Add(Matrix4x4.Translate(new Vector3(0f, 0f, slotStartZ)));
            st.streetPropMatrices[1 - variant].Add(Matrix4x4.TRS(new Vector3(0f, 0f, slotStartZ + chunkLengthMeters), Quaternion.Euler(0f, 180f, 0f), Vector3.one));
            st.promenadeMatrices.Add(Matrix4x4.Translate(new Vector3(0f, 0f, slotStartZ)));

            // Street trees in the verge, clear of the lamps on both sides of them and of the side street
            for (int side = -1; side <= 1; side += 2)
            {
                for (int t = 0; t < VergeTreeZ.Length; t++)
                {
                    float a = R(15.4f, 16.0f);
                    AddTree(st, (t + worldSlot + side) & 1, side * a, HorizonTerrainField.CityVergeHeight(a), slotStartZ + VergeTreeZ[t] + R(-0.8f, 0.8f), R(0.80f, 1.0f), rng);
                }
                foreach (float z in HedgeZ)
                    for (int s = 0; s < 3; s++)
                    {
                        float a = R(16.0f, 16.7f);
                        AddBush(st, s & 1, side * a, HorizonTerrainField.CityVergeHeight(a) - 0.08f, slotStartZ + z + s * 1.15f, R(0.62f, 0.85f), rng);
                    }
                foreach (float z in PlanterZ)
                    for (int k = -1; k <= 1; k += 2)
                        AddBush(st, k < 0 ? 0 : 1, side * 19.4f, ground + 0.55f, slotStartZ + z + k * 0.55f, R(0.34f, 0.42f), rng);
            }
            foreach (float z in PromenadeTreeZ)
                AddTree(st, 1, 57f + R(-1f, 1f), ground, slotStartZ + z, R(0.85f, 1.05f), rng);
            foreach (float z in PromenadePlanterZ)
                for (int k = -1; k <= 1; k += 2)
                    AddBush(st, k < 0 ? 0 : 1, 66.5f, ground + 0.55f, slotStartZ + z + k * 0.55f, R(0.34f, 0.42f), rng);
        }

        private static readonly float[] VergeTreeZ = { 3.5f, 15f, 25f, 40f, 80f, 95f, 105f };
        private static readonly float[] HedgeZ = { 8f, 32f, 86f };
        private static readonly float[] PlanterZ = { 25f, 45f, 75f, 95f }; // planters in CityBlockBuilder.BuildStreetProps
        private static readonly float[] PromenadeTreeZ = { 12f, 36f, 84f, 108f };
        private static readonly float[] PromenadePlanterZ = { 30f, 60f, 90f };

        private void AddBuilding(ChunkPoolState st, int type, float x, float ground, float z, float floors, bool backRow, System.Random rng)
        {
            if (type == BalconyFlats) floors = 1f;
            float size = Mathf.Lerp(0.95f, 1.05f, (float)rng.NextDouble());
            Quaternion rot = Quaternion.Euler(0f, rng.Next(0, 2) == 0 ? 90f : 270f, 0f);
            (backRow ? st.backBuildingMatrices : st.buildingMatrices)[type].Add(
                Matrix4x4.TRS(new Vector3(x, ground, z), rot, new Vector3(size, floors, size)));
        }

        private static void AddTree(ChunkPoolState st, int kind, float x, float y, float z, float scale, System.Random rng)
        {
            var m = Matrix4x4.TRS(new Vector3(x, y - 0.05f, z), Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), Vector3.one * scale);
            if (kind == 0) st.cityTreeMatrices.Add(m);
            else st.tree1Matrices[rng.Next(0, 2)].Add(m);
        }

        private static void AddBush(ChunkPoolState st, int kind, float x, float y, float z, float scale, System.Random rng) =>
            st.bushMatrices[kind].Add(Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), Vector3.one * scale));

        // Open lot with a few trees. Under the flyover they are kept short enough to clear the deck.
        private static void AddPocketPark(ChunkPoolState st, float x, float z, float size, System.Random rng)
        {
            for (int i = 0; i < 4; i++)
                AddTree(st, i == 0 ? 0 : 1, x + (i < 2 ? -5f : 5f), HorizonTerrainField.CityGroundY, z + ((i & 1) == 0 ? -6f : 6f), size * Mathf.Lerp(0.9f, 1.12f, (float)rng.NextDouble()), rng);
        }

        // The interchange deck in HorizonLandmarkBuilder.BuildFlyoverInterchangeMesh sweeps over some lots
        private static bool UnderFlyover(int cycleSlot, float x, float localZ)
        {
            if (cycleSlot != 3 && cycleSlot != 11) return false;
            if (cycleSlot == 11) { x = -x; localZ = 120f - localZ; }
            const float reachX = LotDepth * 0.5f + 5f, reachZ = LotSpacing * 0.5f + 6.5f;
            for (int i = 0; i <= 40; i++)
            {
                float t = i / 40f;
                float sx = Mathf.Lerp(-82f, 82f, t);
                float sz = 54f + Mathf.Sin(t * Mathf.PI * 1.1f - 0.35f) * 26f + (t - 0.5f) * 28f;
                if (Mathf.Abs(sx - x) < reachX && Mathf.Abs(sz - localZ) < reachZ) return true;
            }
            return false;
        }
        private void PopulateForestProps(ChunkPoolState st, int worldSlot)
        {
            var rng = new System.Random(unchecked(worldSlot * 53129 ^ 88411));
            float slotStartZ = worldSlot * chunkLengthMeters;
            float cyclePos = WrapSlot(worldSlot);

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
                float gy = HorizonTerrainField.SampleHeight(x, worldZ);
                if (gy < -0.5f) continue;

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
                float gy = HorizonTerrainField.SampleHeight(x, worldZ);
                if (gy < -0.5f) continue;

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
                float gy = HorizonTerrainField.SampleHeight(x, worldZ);
                if (gy < -0.5f) continue;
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
            float cyclePos = WrapSlot(worldSlot);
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
                float gy = HorizonTerrainField.SampleHeight(x, worldZ);
                if (gy < -0.5f) continue;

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
                float gy = HorizonTerrainField.SampleHeight(x, worldZ);
                if (gy < -0.4f || gy > 70f) continue;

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
                float gy = HorizonTerrainField.SampleHeight(x, worldZ);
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
            float cyclePos = WrapSlot(worldSlot);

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

                // Stand it on the lowest sand around its foot, so the rubble slope shows but never floats
                float footY = float.MaxValue;
                for (int k = 0; k < 8; k++)
                {
                    float angle = k * Mathf.PI * 0.25f, reach = width * 1.25f;
                    footY = Mathf.Min(footY, HorizonTerrainField.SampleHeight(x + Mathf.Cos(angle) * reach, slotStartZ + localZ + Mathf.Sin(angle) * reach));
                }

                st.mesaMatrices[variant].Add(Matrix4x4.TRS(
                    new Vector3(x, Mathf.Max(-2f, footY - 2f), slotStartZ + localZ),
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    new Vector3(width, height, width * Mathf.Lerp(0.82f, 1.18f, (float)rng.NextDouble()))));
            }

            // Iconic Sandstone Arch every ~3 desert chunks
            if (Mathf.Abs(worldSlot) % 3 == 2 && cyclePos >= 39f && cyclePos <= 47f)
            {
                float archZ = Mathf.Lerp(32f, 88f, (float)rng.NextDouble());
                bool left = (worldSlot % 2 == 0);
                float archX = left ? -48f : 48f;
                float gy = HorizonTerrainField.SampleHeight(archX, slotStartZ + archZ);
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
                float gy = HorizonTerrainField.SampleHeight(x, worldZ);
                if (gy < -0.5f) continue;

                int variant = rng.Next(0, 4);
                float s = Mathf.Lerp(1.2f, 3.6f, (float)rng.NextDouble());
                st.desBoulderMatrices[variant].Add(Matrix4x4.TRS(
                    new Vector3(x, gy - s * 0.22f, worldZ),
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    new Vector3(s * 1.25f, s * 0.72f, s)));
            }

            // The last part is high desert: Joshua trees take over from most of the saguaros
            bool highDesert = cyclePos >= FirstJoshuaSlot;
            for (int j = 0; highDesert && j < 15; j++)
            {
                float localZ = Mathf.Lerp(3f, 117f, (j + (float)rng.NextDouble()) / 15f);
                float absX = Mathf.Lerp(16.5f, 72f, Mathf.Pow((float)rng.NextDouble(), 1.4f));
                AddScenic(st, ScenicKind.JoshuaTree, (j & 1) == 0 ? -absX : absX, slotStartZ + localZ, Mathf.Lerp(0.85f, 1.45f, (float)rng.NextDouble()), 0.1f, rng);
            }

            // Saguaro Cacti
            for (int c = 0; c < (highDesert ? 6 : 20); c++)
            {
                bool left = (c % 2 == 0);
                float localZ = Mathf.Lerp(4f, 116f, (float)rng.NextDouble());
                float worldZ = slotStartZ + localZ;
                float zEnv = EvalBiomeWorldEnvelope(cyclePos, localZ, 37f, 49f);
                if (zEnv < 0.15f) continue;

                float absX = Mathf.Lerp(15.2f, 68f, (float)rng.NextDouble());
                float x = left ? -absX : absX;
                float gy = HorizonTerrainField.SampleHeight(x, worldZ);
                if (gy < -0.5f) continue;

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
                float gy = HorizonTerrainField.SampleHeight(x, worldZ);
                if (gy < -0.5f) continue;

                float scale = Mathf.Lerp(0.75f, 1.35f, (float)rng.NextDouble());
                st.agaveMatrices.Add(Matrix4x4.TRS(
                    new Vector3(x, gy - 0.05f, worldZ),
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    Vector3.one * scale));
            }
        }

        // Beach and palms on the right, dry hills with scattered trees on the left
        private void PopulateCoastProps(ChunkPoolState st, int worldSlot)
        {
            var rng = new System.Random(unchecked(worldSlot * 67867 ^ 52361));
            float slotStartZ = worldSlot * chunkLengthMeters;
            int cycleSlot = WrapSlot(worldSlot);
            float R(float lo, float hi) => Mathf.Lerp(lo, hi, (float)rng.NextDouble());

            for (int i = 0; i < 9; i++)
                AddPalm(st, i % 3 == 2 ? R(24f, 40f) : R(16.2f, 19f), slotStartZ + (i + R(0.15f, 0.85f)) * 13.3f, rng);
            for (int i = 0; i < 5; i++)
                AddPalm(st, -R(21.5f, 34f), slotStartZ + (i + R(0.1f, 0.9f)) * 24f, rng);

            for (int i = 0; i < 9; i++)
            {
                float x = -R(26f, 95f), z = slotStartZ + (i + R(0f, 1f)) * 13.3f;
                AddTree(st, i % 3 == 0 ? 0 : 1, x, HorizonTerrainField.SampleHeight(x, z) - 0.2f, z, R(0.7f, 1.15f), rng);
            }
            for (int i = 0; i < 16; i++)
            {
                float x = (i & 1) == 0 ? -R(14.8f, 40f) : R(14.6f, 20f), z = slotStartZ + R(2f, 118f);
                AddBush(st, (i >> 1) & 1, x, HorizonTerrainField.SampleHeight(x, z) - 0.1f, z, R(0.5f, 1.0f), rng);
            }
            for (int i = 0; i < 5; i++)
            {
                // Rocks on the hill side and a few at the water's edge
                float x = i < 3 ? -R(17f, 46f) : R(52f, 66f), z = slotStartZ + R(4f, 116f), s = R(1.0f, 2.6f);
                st.mtnBoulderMatrices[i & 3].Add(Matrix4x4.TRS(new Vector3(x, HorizonTerrainField.SampleHeight(x, z) - s * 0.2f, z), Quaternion.Euler(0f, R(0f, 360f), 0f), new Vector3(s * 1.2f, s * 0.75f, s)));
            }

            if (cycleSlot == FerrisWheelSlot)
                st.scenicMatrices[(int)ScenicKind.FerrisWheel].Add(Matrix4x4.Translate(new Vector3(74f, 0.4f, slotStartZ + 60f)));
        }

        // Giant trunks close to the road, ferns between them, log piles on the verge
        private void PopulateRedwoodProps(ChunkPoolState st, int worldSlot)
        {
            var rng = new System.Random(unchecked(worldSlot * 39119 ^ 71933));
            float slotStartZ = worldSlot * chunkLengthMeters;
            float cyclePos = WrapSlot(worldSlot);
            float R(float lo, float hi) => Mathf.Lerp(lo, hi, (float)rng.NextDouble());

            float pileZ = (worldSlot & 1) == 0 ? R(30f, 90f) : -1000f;
            float pileSide = (worldSlot & 2) == 0 ? 1f : -1f;
            if (pileZ > 0f)
            {
                float x = pileSide * 20.2f, z = slotStartZ + pileZ;
                // The pile lies on the slope of the ground
                float xLo = HorizonTerrainField.SampleHeight(x - 2.4f, z), xHi = HorizonTerrainField.SampleHeight(x + 2.4f, z), zLo = HorizonTerrainField.SampleHeight(x, z - 4.5f), zHi = HorizonTerrainField.SampleHeight(x, z + 4.5f);
                float y = Mathf.Min(HorizonTerrainField.SampleHeight(x, z), (xLo + xHi + zLo + zHi) * 0.25f);
                Quaternion lie = Quaternion.FromToRotation(Vector3.up, new Vector3((xLo - xHi) / 4.8f, 1f, (zLo - zHi) / 9f));
                st.scenicMatrices[(int)ScenicKind.LogPile].Add(Matrix4x4.TRS(new Vector3(x, y - 0.05f, z), lie * Quaternion.Euler(0f, R(-3f, 3f), 0f), Vector3.one));
            }

            const int trunks = 24;
            for (int i = 0; i < trunks; i++)
            {
                float side = (i & 1) == 0 ? -1f : 1f;
                float localZ = (i + R(0.1f, 0.9f)) * 120f / trunks;
                float x = side * (i % 4 < 2 ? R(17.2f, 23f) : R(26f, 58f)), z = slotStartZ + localZ;
                float turn = R(0f, 360f), size = R(0.8f, 1.2f), crownTurn = R(0f, 360f), pick = R(0f, 1f);
                if (pick > EvalBiomeWorldEnvelope(cyclePos, localZ, 62f, 73f) + 0.15f) continue;
                if (side == pileSide && Mathf.Abs(x) < 26f && Mathf.Abs(localZ - pileZ) < 9f) continue;

                float y = HorizonTerrainField.SampleHeight(x, z);
                if (y < -0.5f) continue;
                Vector3 root = new Vector3(x, y - 0.2f, z), crown = root + Vector3.up * 12.5f * size;
                st.scenicMatrices[(int)ScenicKind.RedwoodTrunk].Add(Matrix4x4.TRS(root, Quaternion.Euler(0f, turn, 0f), Vector3.one * size));
                Quaternion crownRot = Quaternion.Euler(0f, crownTurn, 0f);
                Matrix4x4 lightCrown = Matrix4x4.TRS(crown, crownRot, new Vector3(2.1f, 2.8f, 2.1f) * size);
                if (Mathf.Abs(x) < 25f)
                {
                    st.scenicMatrices[(int)ScenicKind.RedwoodCrown].Add(Matrix4x4.TRS(crown, crownRot, new Vector3(2.1f, 2.7f, 2.1f) * size));
                    st.scenicMatrices[(int)ScenicKind.RedwoodCrownFar].Add(lightCrown);
                }
                else st.tree1Matrices[0].Add(lightCrown); // the back row always has the light crown
            }

            for (int i = 0; i < 16; i++)
            {
                float x = ((i & 1) == 0 ? -1f : 1f) * (i % 4 < 2 ? R(19f, 36f) : R(36f, 74f)), z = slotStartZ + (i + R(0f, 1f)) * 7.5f;
                AddTree(st, 1, x, HorizonTerrainField.SampleHeight(x, z) - 0.2f, z, R(0.9f, 1.6f), rng);
            }
            for (int i = 0; i < 20; i++)
            {
                float x = ((i & 1) == 0 ? -1f : 1f) * R(14.6f, 30f), z = slotStartZ + R(2f, 118f);
                AddBush(st, (i >> 1) & 1, x, HorizonTerrainField.SampleHeight(x, z) - 0.1f, z, R(0.55f, 1.1f), rng);
            }
        }

        // A coconut palm, tall or leaning. The leaning one bends towards -x in its mesh and never over the road.
        private static void AddPalm(ChunkPoolState st, float x, float z, System.Random rng)
        {
            float y = HorizonTerrainField.SampleHeight(x, z);
            if (y < -0.5f) return;
            float R(float lo, float hi) => Mathf.Lerp(lo, hi, (float)rng.NextDouble());
            bool leaning = rng.NextDouble() < 0.4;
            float size = leaning ? R(1.55f, 1.95f) : R(1.15f, 1.6f), stretch = R(0.95f, 1.12f);
            float turn = leaning ? (x > 0f ? 180f : 0f) + R(-75f, 75f) : R(0f, 360f);
            st.scenicMatrices[(int)(leaning ? ScenicKind.PalmLeaning : ScenicKind.Palm)].Add(Matrix4x4.TRS(new Vector3(x, y - 0.15f, z),
                Quaternion.Euler(R(-3f, 3f), turn, R(-3f, 3f)), new Vector3(size, size * stretch, size)));
        }

        private void AddScenic(ChunkPoolState st, ScenicKind kind, float x, float z, float scale, float sink, System.Random rng)
        {
            float y = HorizonTerrainField.SampleHeight(x, z);
            if (y < -0.5f) return;
            st.scenicMatrices[(int)kind].Add(Matrix4x4.TRS(new Vector3(x, y - sink, z),
                Quaternion.Euler(((float)rng.NextDouble() - 0.5f) * 5f, (float)rng.NextDouble() * 360f, ((float)rng.NextDouble() - 0.5f) * 5f), Vector3.one * scale));
        }

        // One line of wooden poles on the left. The wires belong to the pole mesh and run to the next pole, so the
        // matrix is sheared to follow the ground. The line ends with one pole turned around.
        private void PlaceUtilityPoles(ChunkPoolState st, int cycleSlot, float slotStartZ)
        {
            const float x = -18.6f;
            if (cycleSlot < FirstPoleSlot || cycleSlot > EndPoleSlot) return;
            bool last = cycleSlot == EndPoleSlot;
            for (int i = 0; i < (last ? 1 : 3); i++)
            {
                float z = slotStartZ + i * PoleSpacing, dir = last ? -1f : 1f;
                float y = HorizonTerrainField.SampleHeight(x, z);
                Matrix4x4 m = Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.Euler(0f, last ? 180f : 0f, 0f), Vector3.one);
                m.m12 = (HorizonTerrainField.SampleHeight(x, z + dir * PoleSpacing) - y) / PoleSpacing;
                st.scenicMatrices[(int)ScenicKind.UtilityPole].Add(m);
            }
        }

        // =====================================================================
        // PROP DENSITY ENVELOPE (thins props out towards the biome joints)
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
    }
}
