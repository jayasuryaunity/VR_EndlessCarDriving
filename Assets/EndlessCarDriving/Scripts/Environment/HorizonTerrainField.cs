using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace EndlessCarDriving.Environment
{
    /// <summary>
    /// The single world-space height field behind every piece of scenery terrain. Roadside chunks, distant
    /// mountains and prop placement all sample this one function, so neighbouring pieces always agree on
    /// height, colour and normal where they meet, whichever biome each belongs to.
    /// </summary>
    public static class HorizonTerrainField
    {
        public struct Sample
        {
            public float height;
            public float rock;    // 0 = soil / sand, 1 = bare rock
            public float gravel;  // road shoulder
            public float snow;
            public float ao;
            public float desert;  // 0 = alpine textures, 1 = desert textures
            public float canopy;  // distant conifer cover
        }

        // Biome layout inside one 76-slot loop, in metres. Must match HorizonProceduralBiomeRuntime.BiomeForCycle.
        private const float CycleLength = 9120f;
        private const float ForestStart = 1680f;
        private const float MountainStart = 2880f;
        private const float DesertStart = 4440f;
        private const float CoastStart = 6000f;
        private const float RedwoodStart = 7440f;
        private const float LandEnd = 8880f;

        private const float SeaBed = -7f;
        private const float RoadEdgeHeight = 0.14f;

        /// <summary>Half-width of the alpine/desert texture cross-fade. Stays inside the two slots that touch the joint.</summary>
        public const float DesertBlendHalfWidth = 118f;

        public static float SampleHeight(float x, float worldZ) => Evaluate(x, worldZ).height;

        public static Sample Evaluate(float x, float worldZ)
        {
            float a = math.abs(x);
            bool left = x < 0f;
            float2 p = new float2(x, worldZ);
            float c = worldZ - math.floor(worldZ / CycleLength) * CycleLength;

            // Shared relief, reused by every biome so their ridgelines run on through the joints
            float2 warp = new float2(Noise(p / 610f + 3.7f), Noise(p / 610f + new float2(-19.3f, 41.1f)));
            float2 q = p + warp * 130f;
            float cell = GridCell(a);
            float ridges = Ridged(q / 640f + 11.3f, 640f, cell);
            float eroded = Eroded(q / 720f - 7.9f, 720f, cell);
            float relief = math.saturate(ridges * 0.72f + eroded * 0.42f);
            float massif = math.lerp(0.42f, 1f, math.smoothstep(-0.45f, 0.55f, Noise(p / 1750f + 5.1f)));
            float peaks = relief * massif;
            // Buttresses and gullies cut into the high ground
            float crags = (Ridged(q / 230f - 31.7f, 230f, cell) - 0.3f) * math.smoothstep(0.12f, 0.42f, peaks);
            float rolling = Fbm01(p / 135f + 27.1f, 4);
            float edgeNoise = Fbm01(p / 95f - 61.7f, 3);

            // Biome weights over the land part of the loop
            float toMountain = math.smoothstep(MountainStart - 240f, MountainStart + 240f, c);
            float toDesert = math.smoothstep(DesertStart - 240f, DesertStart + 240f, c);
            float wForest = 1f - toMountain;
            float wMountain = toMountain * (1f - toDesert);
            float toCoast = math.smoothstep(CoastStart - 240f, CoastStart + 240f, c);
            float toRedwood = math.smoothstep(RedwoodStart - 240f, RedwoodStart + 240f, c);
            float wDesert = toDesert * (1f - toCoast);
            float wCoast = toCoast * (1f - toRedwood);
            float wRedwood = toRedwood;

            // Tunnel cutting: embankments climb to meet the portal instead of stepping up in one row
            float slot = c / 120f;
            float tunnel = math.smoothstep(28.78f, 28.96f, slot) * (1f - math.smoothstep(32.04f, 32.22f, slot));
            float roadEdge = math.lerp(12.7f, 18.2f, tunnel);
            float shoulder = math.smoothstep(roadEdge, roadEdge + 6.5f, a);

            float land = shoulder * (0.4f + 0.7f * rolling + 16.5f * tunnel);
            float dunes = 0f;
            float terrace = 0f;

            if (wForest > 0f)
            {
                float bank = math.smoothstep(16f, 60f, a) * (1.2f + 5.5f * rolling);
                float hills = math.smoothstep(55f, 250f, a) * (5f + 27f * rolling);
                float range = math.smoothstep(280f, 1050f, a) * (18f + 300f * peaks + 70f * crags);
                land += wForest * (bank + hills + range);
            }
            if (wMountain > 0f)
            {
                float sideScale = left ? 1f : 0.86f;
                float foothills = math.smoothstep(16f, 95f, a) * (5f + 17f * rolling);
                float range = math.smoothstep(52f, 540f, a) * sideScale * (30f + 430f * peaks + 125f * crags);
                land += wMountain * (foothills + range);
            }
            if (wDesert > 0f)
            {
                float2 dw = new float2(Noise(p / 92f + 3.1f), Noise(p / 92f - 12.2f)) * 26f;
                float crest = 1f - math.abs(math.sin((x + dw.x) * 0.024f + (worldZ + dw.y) * 0.015f));
                dunes = math.pow(math.max(crest, 1e-4f), 1.35f) * math.lerp(0.45f, 1f, edgeNoise);

                // Stepped canyon plateaus: flat benches separated by cliffs
                float level = math.saturate(relief * 0.75f + rolling * 0.3f) * 5f;
                float bench = math.floor(level);
                terrace = (bench + math.smoothstep(0.52f, 0.92f, level - bench)) / 5f;

                float floorH = math.smoothstep(17f, 75f, a) * (2.5f + 13f * dunes + 9f * rolling);
                float plateau = math.smoothstep(170f, 560f, a) * (8f + 215f * terrace * massif);
                land += wDesert * (floorH + plateau);
            }

            if (wCoast > 0f)
            {
                if (left)
                {
                    // Rounded dry hills
                    float bank = math.smoothstep(16f, 60f, a) * (1.0f + 5f * rolling);
                    float hills = math.smoothstep(42f, 230f, a) * (6f + 38f * rolling);
                    float range = math.smoothstep(260f, 950f, a) * (25f + 170f * peaks + 60f * rolling);
                    land += wCoast * (bank + hills + range);
                }
                else
                {
                    // An even beach that meets the water (y -2.35) about 62 m from the road. It stays this low so that the
                    // driver, 1.3 m up, sees the sea over the barrier.
                    float dune = math.smoothstep(17f, 25f, a) * (1f - math.smoothstep(30f, 44f, a)) * 0.45f * rolling;
                    land = math.lerp(land, shoulder * 0.12f + dune, wCoast);
                    land = math.lerp(land, SeaBed, wCoast * math.smoothstep(36f, 100f, a));
                }
            }
            if (wRedwood > 0f)
            {
                float bank = math.smoothstep(17f, 64f, a) * (1.0f + 7.5f * rolling);
                float hills = math.smoothstep(55f, 240f, a) * (6f + 36f * rolling);
                float range = math.smoothstep(280f, 1000f, a) * (20f + 260f * peaks + 60f * crags);
                land += wRedwood * (bank + hills + range);
            }

            // City ground plus the open bay; its mountains stand far behind downtown and across the water
            float cityNear = CityEdge(a, left);
            float cityRange = (left ? math.smoothstep(430f, 1050f, a) : math.smoothstep(900f, 1550f, a)) * (22f + 330f * peaks + 90f * crags);
            float city = cityNear + cityRange;

            // Coastline. Land is fully zero at the city joint near the road; the noise only ever delays it, so it cannot cross the joint.
            float far = math.smoothstep(300f, 720f, a);
            float shore = edgeNoise * 85f * math.smoothstep(31f, 110f, a) * (1f - far);
            float rise = math.smoothstep(math.lerp(ForestStart, ForestStart - 320f, far), math.lerp(ForestStart + 165f, ForestStart + 420f, far), c - shore);
            float fall = 1f - math.smoothstep(math.lerp(LandEnd - 165f, LandEnd - 420f, far), math.lerp(LandEnd, CycleLength - 5f, far), c + shore);
            float landMask = rise * fall;

            float h = math.lerp(city, math.lerp(RoadEdgeHeight, land, shoulder), landMask);

            // Outer rim slides under the sea so no terrain edge is ever exposed
            h = math.lerp(h, SeaBed, math.smoothstep(2150f, 2560f, a));
            if (a <= 13f) h = landMask > 0f ? RoadEdgeHeight : cityNear;

            Sample s;
            s.height = h;
            s.desert = math.smoothstep(DesertStart - DesertBlendHalfWidth, DesertStart + DesertBlendHalfWidth, c)
                     * (1f - math.smoothstep(CoastStart - DesertBlendHalfWidth, CoastStart + DesertBlendHalfWidth, c));

            float alpineRock = math.saturate(math.smoothstep(70f, 210f, h) * 0.75f + ridges * 0.55f - 0.28f) * math.smoothstep(30f, 120f, a);
            float desertRock = math.saturate(math.smoothstep(150f, 330f, a) * (0.35f + terrace) + dunes * 0.1f);
            alpineRock *= 1f - wCoast * (left ? 0.75f : 1f);
            s.rock = math.lerp(alpineRock, desertRock, s.desert);
            s.rock = math.max(s.rock, tunnel * math.smoothstep(18f, 26f, a) * 0.6f);
            s.gravel = 1f - math.smoothstep(13.5f, 26f, a);
            s.snow = math.smoothstep(135f, 235f, h + (edgeNoise - 0.5f) * 70f) * (1f - s.desert) * (1f - wCoast);
            s.canopy = (1f - math.smoothstep(95f, 175f, h + (rolling - 0.5f) * 80f)) * math.smoothstep(45f, 130f, a)
                     * math.smoothstep(0f, 8f, h) * (1f - s.desert) * (1f - 0.6f * wCoast);
            // Gullies sit in shade, crests catch the sky
            s.ao = math.lerp(1f, math.lerp(0.62f, 1.04f, math.saturate(ridges * 1.15f)), math.smoothstep(60f, 240f, a));
            return s;
        }

        // City cross-section in metres from the road centre. The ground mesh, the props and the first and last biome
        // chunks all use these, so they meet flush.
        public const float CityVergeInner = 13.1f;
        public const float CityVergeOuter = 18.0f;
        public const float CityGroundY = 0.16f;
        public const float CityLeftEdge = 178f;
        public const float CitySeawall = 78f;

        /// <summary>Height of the planted strip between the highway barrier and the footpath.</summary>
        public static float CityVergeHeight(float a)
        {
            float t = math.saturate((a - CityVergeInner) / (CityVergeOuter - CityVergeInner));
            return math.lerp(-0.04f, CityGroundY, t) + math.sin(t * math.PI) * 0.22f;
        }

        private static float CityEdge(float a, bool left)
        {
            float edge = left ? CityLeftEdge : CitySeawall;
            return math.lerp(CityVergeHeight(a), SeaBed, math.smoothstep(edge - 2f, edge + 9f, a));
        }

        // ---------------------------------------------------------------- noise

        private static float2 Gradient(int2 cell)
        {
            uint h = (uint)cell.x * 0x8da6b343u ^ (uint)cell.y * 0xd8163841u;
            h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15; h *= 0x27d4eb2du; h ^= h >> 14;
            return new float2(h & 0xffffu, h >> 16) * (2f / 65535f) - 1f;
        }

        // Gradient noise in roughly [-1, 1] (x) with analytic derivatives (yz)
        private static float3 NoiseD(float2 p)
        {
            float2 fl = math.floor(p);
            int2 i = (int2)fl;
            float2 f = p - fl;
            float2 u = f * f * f * (f * (f * 6f - 15f) + 10f);
            float2 du = 30f * f * f * (f * (f - 2f) + 1f);

            float2 ga = Gradient(i), gb = Gradient(i + new int2(1, 0)), gc = Gradient(i + new int2(0, 1)), gd = Gradient(i + new int2(1, 1));
            float va = math.dot(ga, f), vb = math.dot(gb, f - new float2(1f, 0f)), vc = math.dot(gc, f - new float2(0f, 1f)), vd = math.dot(gd, f - 1f);

            float k = va - vb - vc + vd;
            float v = va + u.x * (vb - va) + u.y * (vc - va) + u.x * u.y * k;
            float2 d = ga + u.x * (gb - ga) + u.y * (gc - ga) + u.x * u.y * (ga - gb - gc + gd) + du * (u.yx * k + new float2(vb, vc) - va);
            return new float3(v, d) * 1.6f;
        }

        private static float Noise(float2 p) => NoiseD(p).x;

        private static float2 NextOctave(float2 p) => new float2(1.6f * p.x + 1.2f * p.y, -1.2f * p.x + 1.6f * p.y) + 17.3f;

        private static float Fbm01(float2 p, int octaves)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                sum += Noise(p) * amp;
                norm += amp;
                amp *= 0.5f;
                p = NextOctave(p);
            }
            return math.saturate(0.5f + 0.75f * sum / norm);
        }

        // Rough mesh spacing at this distance from the road. Detail finer than the mesh can hold is faded out, because
        // it would only show up as random spikes and flat facets on the skyline.
        private static float GridCell(float a) => 7f + 0.024f * a;

        private static float OctaveWeight(float wavelength, float cell) => math.smoothstep(1.6f * cell, 4.2f * cell, wavelength);

        // Ridged multifractal: branching crests with weathered, rounded tops, and fine detail only where there already is a ridge
        private static float Ridged(float2 p, float wavelength, float cell)
        {
            float sum = 0f, amp = 0.5f, norm = 0f, carry = 1f, round = 0.10f;
            for (int o = 0; o < 6; o++)
            {
                float w = OctaveWeight(wavelength, cell);
                norm += amp;
                if (w > 0f)
                {
                    float n = Noise(p);
                    float r = math.saturate(1f - (math.sqrt(n * n + round * round) - round) * 1.5f);
                    r *= r;
                    sum += math.lerp(0.22f, r, w) * amp * carry;
                    carry = math.saturate(math.lerp(0.4f, r * 1.7f, w));
                }
                else sum += 0.22f * amp * carry;
                amp *= 0.5f;
                wavelength *= 0.5f;
                round = math.min(round * 1.45f, 0.4f);
                p = NextOctave(p);
            }
            return sum / norm;
        }

        // Slope-damped fbm: steep faces stay clean while flats collect detail, which reads as water erosion
        private static float Eroded(float2 p, float wavelength, float cell)
        {
            float sum = 0f, amp = 0.5f;
            float2 slope = 0f;
            for (int o = 0; o < 6; o++)
            {
                float3 n = NoiseD(p);
                float w = OctaveWeight(wavelength, cell);
                slope += n.yz * 0.6f * w;
                sum += amp * (n.x * 0.5f * w + 0.5f) / (1f + math.dot(slope, slope));
                amp *= 0.5f;
                wavelength *= 0.5f;
                p = NextOctave(p);
            }
            return math.saturate(sum * 1.6f);
        }

        // ---------------------------------------------------------------- mesh job

        /// <summary>Fills one terrain strip (both sides of the road). Normals use a one-cell border so strips shade continuously across joints.</summary>
        [BurstCompile]
        public struct BuildStripJob : IJob
        {
            public float zStart;
            public float zStep;
            public int rows;
            public bool distant;

            /// <summary>Distance from the road centre per column, with one extra border entry at each end.</summary>
            [ReadOnly] public NativeArray<float> columns;

            [WriteOnly] public NativeArray<float3> vertices;
            [WriteOnly] public NativeArray<float3> normals;
            [WriteOnly] public NativeArray<float4> colors;
            /// <summary>x = desert weight, y = conifer canopy, z = metres to tuck under the roadside chunks.</summary>
            [WriteOnly] public NativeArray<float3> uvs;
            /// <summary>x = lowest height, y = highest height, z = lowest desert weight, w = highest desert weight.</summary>
            [WriteOnly] public NativeArray<float4> range;

            public void Execute()
            {
                int cols = columns.Length - 2;
                int stride = cols + 2;
                var grid = new NativeArray<Sample>(stride * (rows + 2), Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                float4 r = new float4(float.MaxValue, float.MinValue, 1f, 0f);
                int skirtCols = distant ? 0 : 1;
                int vertsPerRow = cols + skirtCols;

                for (int side = 0; side < 2; side++)
                {
                    float sign = side == 0 ? -1f : 1f;
                    for (int iz = 0; iz < rows + 2; iz++)
                    {
                        float z = zStart + (iz - 1) * zStep;
                        for (int ix = 0; ix < stride; ix++)
                            grid[iz * stride + ix] = Evaluate(sign * columns[ix], z);
                    }

                    for (int iz = 0; iz < rows; iz++)
                    {
                        for (int ix = 0; ix < cols; ix++)
                        {
                            int g = (iz + 1) * stride + ix + 1;
                            Sample s = grid[g];
                            float a = columns[ix + 1];
                            float dhda = (grid[g + 1].height - grid[g - 1].height) / (columns[ix + 2] - columns[ix]);
                            float dhdz = (grid[g + stride].height - grid[g - stride].height) / (2f * zStep);
                            float3 n = math.normalize(new float3(-dhda * sign, 1f, -dhdz));

                            // Soil and trees cannot hold on steep faces
                            float steep = (1f - math.smoothstep(0.66f, 0.86f, n.y)) * math.smoothstep(35f, 110f, a) * (1f - s.desert);
                            s.rock = math.max(s.rock, steep);
                            s.canopy *= 1f - steep * 0.8f;

                            float tuck = distant && a < 284f ? math.lerp(2.4f, 26f, math.smoothstep(13f, 200f, a)) : 0f;
                            float y = distant && a <= 13f ? s.height - 0.8f : s.height; // stay below the asphalt deck
                            Write(side * rows * vertsPerRow + iz * vertsPerRow + ix, new float3(sign * a, y, iz * zStep), n, s, tuck);

                            r.x = math.min(r.x, s.height);
                            r.y = math.max(r.y, s.height);
                            r.z = math.min(r.z, s.desert);
                            r.w = math.max(r.w, s.desert);

                            // Hidden skirt closes any hairline between the roadside mesh and the coarser distant mesh
                            if (skirtCols == 1 && ix == cols - 1)
                                Write(side * rows * vertsPerRow + iz * vertsPerRow + cols, new float3(sign * (a + 1.5f), s.height - 22f, iz * zStep), n, s, 0f);
                        }
                    }
                }
                range[0] = r;
                grid.Dispose();
            }

            private void Write(int i, float3 v, float3 n, in Sample s, float tuck)
            {
                vertices[i] = v;
                normals[i] = n;
                colors[i] = new float4(s.rock, s.gravel, s.snow, s.ao);
                uvs[i] = new float3(s.desert, s.canopy, tuck);
            }
        }
    }
}
