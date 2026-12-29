using EndlessCarDriving.Environment;
using UnityEngine;
using UnityEngine.UI;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Vector-crisp glowing 3D Live Track curve generated procedurally from the actual upcoming
    /// highway terrain and biome zones between StartZ and FinishZ.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class ProceduralRaceTrackGraphic : MaskableGraphic
    {
        private const int SampleCount = 68;
        private readonly Vector2[] normPts = new Vector2[SampleCount];
        private bool hasProfile;

        private static float Smooth01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static readonly Color CyanGlow = new Color(0.24f, 0.90f, 1.00f, 0.34f);
        private static readonly Color CyanBody = new Color(0.45f, 0.95f, 1.00f, 0.92f);
        private static readonly Color CyanCore = new Color(0.88f, 0.99f, 1.00f, 0.98f);
        private static readonly Color GoldFinish = new Color(1.00f, 0.78f, 0.24f, 0.96f);
        private static readonly Color GoldFinishGlow = new Color(1.00f, 0.74f, 0.18f, 0.48f);

        public void BuildRoadProfile(float startZ, float lengthMetres)
        {
            float safeLen = Mathf.Max(200f, lengthMetres);
            float[] raw = new float[SampleCount];

            for (int i = 0; i < SampleCount; i++)
            {
                float t = i / (float)(SampleCount - 1);
                float wz = startZ + t * safeLen;

                // Blend real surrounding terrain ridge height, biome elevation character, and subtle scenic sweep
                float valleyL = HorizonTerrainField.SampleHeight(-38f, wz);
                float valleyR = HorizonTerrainField.SampleHeight(38f, wz);
                float avgRelief = Mathf.Clamp((valleyL + valleyR) * 0.025f, 0f, 1f);

                int slot = HorizonProceduralBiomeRuntime.WrapSlot(Mathf.FloorToInt(wz / 120f));
                var biome = HorizonProceduralBiomeRuntime.BiomeForCycle(slot);
                float biomeSway = biome switch
                {
                    HorizonProceduralBiomeRuntime.BiomeKind.Mountain => 0.18f + 0.16f * Mathf.Sin(wz * 0.0052f),
                    HorizonProceduralBiomeRuntime.BiomeKind.Forest   => 0.10f * Mathf.Sin(wz * 0.0044f + 0.8f),
                    HorizonProceduralBiomeRuntime.BiomeKind.Desert   => -0.08f + 0.12f * Mathf.Cos(wz * 0.0038f),
                    HorizonProceduralBiomeRuntime.BiomeKind.Coast    => -0.10f + 0.08f * Mathf.Sin(wz * 0.0062f),
                    HorizonProceduralBiomeRuntime.BiomeKind.Redwood  => 0.12f * Mathf.Sin(wz * 0.0048f + 1.5f),
                    _                                                => 0.06f * Mathf.Sin(wz * 0.0075f)
                };

                // Signature sleek highway wave climbing smoothly from bottom-left START toward elevated FINISH
                float horizonClimb = Mathf.Lerp(0.14f, 0.72f, Smooth01(0f, 1f, t));
                float scenicWave = Mathf.Sin(t * Mathf.PI * 2.15f - 0.55f) * 0.24f
                                 + Mathf.Sin(t * Mathf.PI * 4.10f) * 0.06f;

                raw[i] = Mathf.Clamp01(horizonClimb + scenicWave * 0.68f + (avgRelief - 0.35f) * 0.28f + biomeSway * 0.55f);
            }

            // 3-pass smoothing + anchor endpoints cleanly to Start (bottom-left) & Finish (upper-mid right)
            float[] smooth = new float[SampleCount];
            for (int pass = 0; pass < 3; pass++)
            {
                for (int i = 0; i < SampleCount; i++)
                {
                    float a = raw[Mathf.Max(0, i - 1)];
                    float b = raw[i];
                    float c = raw[Mathf.Min(SampleCount - 1, i + 1)];
                    smooth[i] = a * 0.25f + b * 0.5f + c * 0.25f;
                }
                for (int i = 0; i < SampleCount; i++) raw[i] = smooth[i];
            }

            float minH = float.MaxValue, maxH = float.MinValue;
            for (int i = 0; i < SampleCount; i++)
            {
                if (raw[i] < minH) minH = raw[i];
                if (raw[i] > maxH) maxH = raw[i];
            }
            float span = Mathf.Max(0.15f, maxH - minH);

            for (int i = 0; i < SampleCount; i++)
            {
                float t = i / (float)(SampleCount - 1);
                float hNorm = (raw[i] - minH) / span;
                // Shape crisp endpoints: starts low-left (~0.10), ends clean elevated-right (~0.56)
                float startBlend = 1f - Smooth01(0f, 0.14f, t);
                float endBlend = Smooth01(0.84f, 1f, t);
                float y = Mathf.Lerp(0.14f + hNorm * 0.72f, 0.10f, startBlend);
                y = Mathf.Lerp(y, 0.56f, endBlend);
                normPts[i] = new Vector2(t, Mathf.Clamp01(y));
            }

            hasProfile = true;
            SetVerticesDirty();
        }

        public Vector2 EvaluateLocalPoint(float progress01, out float slopeDeg)
        {
            if (!hasProfile) BuildRoadProfile(0f, 2000f);
            float t = Mathf.Clamp01(progress01);
            float f = t * (SampleCount - 1);
            int i0 = Mathf.Clamp(Mathf.FloorToInt(f), 0, SampleCount - 2);
            float frac = f - i0;
            Vector2 pNorm = Vector2.Lerp(normPts[i0], normPts[i0 + 1], frac);

            Rect r = rectTransform.rect;
            Vector2 pos = new Vector2(Mathf.Lerp(r.xMin, r.xMax, pNorm.x), Mathf.Lerp(r.yMin, r.yMax, pNorm.y));

            int iPrev = Mathf.Max(0, i0 - 1);
            int iNext = Mathf.Min(SampleCount - 1, i0 + 2);
            Vector2 dNorm = normPts[iNext] - normPts[iPrev];
            Vector2 dPx = new Vector2(dNorm.x * r.width, dNorm.y * r.height);
            slopeDeg = dPx.sqrMagnitude > 1e-4f ? Mathf.Atan2(dPx.y, dPx.x) * Mathf.Rad2Deg : 0f;
            return pos;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (!hasProfile) BuildRoadProfile(0f, 2000f);

            Rect r = rectTransform.rect;
            if (r.width <= 1f || r.height <= 1f) return;

            var pxPts = new Vector2[SampleCount];
            for (int i = 0; i < SampleCount; i++)
                pxPts[i] = new Vector2(Mathf.Lerp(r.xMin, r.xMax, normPts[i].x), Mathf.Lerp(r.yMin, r.yMax, normPts[i].y));

            // 1. Soft feathered cyan/gold ambient track glow + crisp core road ribbon
            AddFeatheredRibbon(vh, pxPts, 9.0f, CyanGlow, GoldFinishGlow);
            AddFeatheredRibbon(vh, pxPts, 4.2f, CyanBody, GoldFinish);
            AddRibbon(vh, pxPts, 1.8f, CyanCore, Color.Lerp(GoldFinish, Color.white, 0.5f));

            // 2. Crisp Start dot & radiant Gold Finish waypoint dot
            AddDisc(vh, pxPts[0], 3.5f, CyanCore, 12);
            Vector2 fin = pxPts[SampleCount - 1];
            AddDisc(vh, fin, 11.5f, new Color(GoldFinish.r, GoldFinish.g, GoldFinish.b, 0.24f), 16);
            AddDisc(vh, fin, 6.2f, GoldFinish, 14);
            AddDisc(vh, fin, 3.0f, Color.white, 10);
        }

        private void AddFeatheredRibbon(VertexHelper vh, Vector2[] pts, float halfWidth, Color cyanCol, Color goldCol)
        {
            Color c = color;
            cyanCol *= c;
            goldCol *= c;
            Color edgeTrans = new Color(0f, 0f, 0f, 0f);

            int baseVert = vh.currentVertCount;
            for (int i = 0; i < SampleCount; i++)
            {
                Vector2 tangent = ComputeTangent(pts, i);
                Vector2 n = new Vector2(-tangent.y, tangent.x);
                float t = i / (float)(SampleCount - 1);
                float goldMix = Smooth01(0.82f, 0.94f, t);
                Color midCol = Color.Lerp(cyanCol, goldCol, goldMix);
                Color outCol = new Color(midCol.r, midCol.g, midCol.b, 0f);
                outCol.a = edgeTrans.a;

                vh.AddVert(pts[i] - n * halfWidth, outCol, Vector2.zero);
                vh.AddVert(pts[i], midCol, Vector2.zero);
                vh.AddVert(pts[i] + n * halfWidth, outCol, Vector2.zero);
            }

            for (int i = 0; i < SampleCount - 1; i++)
            {
                int row0 = baseVert + i * 3;
                int row1 = row0 + 3;
                vh.AddTriangle(row0 + 0, row0 + 1, row1 + 1);
                vh.AddTriangle(row0 + 0, row1 + 1, row1 + 0);
                vh.AddTriangle(row0 + 1, row0 + 2, row1 + 2);
                vh.AddTriangle(row0 + 1, row1 + 2, row1 + 1);
            }
        }

        private void AddRibbon(VertexHelper vh, Vector2[] pts, float halfWidth, Color cyanCol, Color goldCol)
        {
            cyanCol *= color;
            goldCol *= color;
            int baseVert = vh.currentVertCount;
            for (int i = 0; i < SampleCount; i++)
            {
                Vector2 tangent = ComputeTangent(pts, i);
                Vector2 n = new Vector2(-tangent.y, tangent.x);
                float t = i / (float)(SampleCount - 1);
                Color col = Color.Lerp(cyanCol, goldCol, Smooth01(0.82f, 0.94f, t));
                vh.AddVert(pts[i] - n * halfWidth, col, Vector2.zero);
                vh.AddVert(pts[i] + n * halfWidth, col, Vector2.zero);
            }

            for (int i = 0; i < SampleCount - 1; i++)
            {
                int r0 = baseVert + i * 2;
                int r1 = r0 + 2;
                vh.AddTriangle(r0, r0 + 1, r1 + 1);
                vh.AddTriangle(r0, r1 + 1, r1);
            }
        }

        private static Vector2 ComputeTangent(Vector2[] pts, int i)
        {
            Vector2 d = i == 0 ? (pts[1] - pts[0])
                      : (i == pts.Length - 1 ? (pts[i] - pts[i - 1]) : (pts[i + 1] - pts[i - 1]));
            return d.sqrMagnitude > 1e-6f ? d.normalized : Vector2.right;
        }

        private void AddDisc(VertexHelper vh, Vector2 center, float radius, Color col, int segs)
        {
            col *= color;
            int cIdx = vh.currentVertCount;
            vh.AddVert(center, col, Vector2.zero);
            for (int i = 0; i <= segs; i++)
            {
                float a = i / (float)segs * Mathf.PI * 2f;
                vh.AddVert(center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, col, Vector2.zero);
            }
            for (int i = 0; i < segs; i++)
                vh.AddTriangle(cIdx, cIdx + 1 + i, cIdx + 2 + i);
        }
    }

    /// <summary>
    /// Live performance telemetry sparkline showing real speed/pace history with shaded area fill
    /// and a glowing live leading dot.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class ProceduralPerfGraphGraphic : MaskableGraphic
    {
        private const int MaxSamples = 28;
        private readonly float[] samples = new float[MaxSamples];
        private int count;

        public void ResetSamples(float initialValue01 = 0.08f)
        {
            for (int i = 0; i < MaxSamples; i++) samples[i] = Mathf.Clamp01(initialValue01);
            count = 2;
            SetVerticesDirty();
        }

        public void PushSample(float value01)
        {
            float v = Mathf.Clamp(value01, 0.04f, 1f);
            if (count < MaxSamples)
            {
                samples[count++] = v;
            }
            else
            {
                for (int i = 0; i < MaxSamples - 1; i++) samples[i] = samples[i + 1];
                samples[MaxSamples - 1] = v;
            }
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            if (r.width <= 1f || r.height <= 1f) return;

            Color c = color;
            // Subtle horizontal reference gridlines
            Color gridCol = new Color(0.55f, 0.88f, 1f, 0.16f) * c;
            for (int g = 0; g < 3; g++)
            {
                float gy = Mathf.Lerp(r.yMin + 2f, r.yMax - 4f, g * 0.5f);
                AddQuad(vh, new Vector2(r.xMin, gy - 0.6f), new Vector2(r.xMax, gy + 0.6f), gridCol);
            }

            int n = Mathf.Max(2, count);
            var pts = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                float x = Mathf.Lerp(r.xMin + 2f, r.xMax - 4f, i / (float)(MaxSamples - 1));
                float y = Mathf.Lerp(r.yMin + 3f, r.yMax - 5f, samples[i]);
                pts[i] = new Vector2(x, y);
            }

            // Shaded teal area gradient underneath speed line
            Color topFill = new Color(0.24f, 0.90f, 0.82f, 0.36f) * c;
            Color botFill = new Color(0.06f, 0.42f, 0.52f, 0.05f) * c;
            int fillBase = vh.currentVertCount;
            for (int i = 0; i < n; i++)
            {
                vh.AddVert(new Vector2(pts[i].x, r.yMin + 2f), botFill, Vector2.zero);
                vh.AddVert(pts[i], topFill, Vector2.zero);
            }
            for (int i = 0; i < n - 1; i++)
            {
                int r0 = fillBase + i * 2;
                int r1 = r0 + 2;
                vh.AddTriangle(r0, r0 + 1, r1 + 1);
                vh.AddTriangle(r0, r1 + 1, r1);
            }

            // Glowing crisp sparkline stroke
            Color lineCol = new Color(0.40f, 0.98f, 0.86f, 0.98f) * c;
            int lineBase = vh.currentVertCount;
            for (int i = 0; i < n; i++)
            {
                Vector2 dir = i == 0 ? (pts[1] - pts[0]) : (i == n - 1 ? (pts[i] - pts[i - 1]) : (pts[i + 1] - pts[i - 1]));
                Vector2 dirN = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector2.right;
                Vector2 norm = new Vector2(-dirN.y, dirN.x) * 1.45f;
                vh.AddVert(pts[i] - norm, lineCol, Vector2.zero);
                vh.AddVert(pts[i] + norm, lineCol, Vector2.zero);
            }
            for (int i = 0; i < n - 1; i++)
            {
                int r0 = lineBase + i * 2;
                int r1 = r0 + 2;
                vh.AddTriangle(r0, r0 + 1, r1 + 1);
                vh.AddTriangle(r0, r1 + 1, r1);
            }

            // Bright leading orange-white data dot
            Vector2 tip = pts[n - 1];
            AddDisc(vh, tip, 4.8f, new Color(1.0f, 0.65f, 0.22f, 0.45f) * c);
            AddDisc(vh, tip, 2.8f, new Color(1.0f, 0.78f, 0.30f, 1.0f) * c);
        }

        private static void AddQuad(VertexHelper vh, Vector2 min, Vector2 max, Color col)
        {
            int idx = vh.currentVertCount;
            vh.AddVert(new Vector2(min.x, min.y), col, Vector2.zero);
            vh.AddVert(new Vector2(min.x, max.y), col, Vector2.zero);
            vh.AddVert(new Vector2(max.x, max.y), col, Vector2.zero);
            vh.AddVert(new Vector2(max.x, min.y), col, Vector2.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
            vh.AddTriangle(idx, idx + 2, idx + 3);
        }

        private static void AddDisc(VertexHelper vh, Vector2 center, float radius, Color col)
        {
            const int segs = 10;
            int cIdx = vh.currentVertCount;
            vh.AddVert(center, col, Vector2.zero);
            for (int i = 0; i <= segs; i++)
            {
                float a = i / (float)segs * Mathf.PI * 2f;
                vh.AddVert(center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, col, Vector2.zero);
            }
            for (int i = 0; i < segs; i++)
                vh.AddTriangle(cIdx, cIdx + 1 + i, cIdx + 2 + i);
        }
    }

    /// <summary>
    /// Procedural SDF rasterizers generating crisp anti-aliased 3/4 miniature sports coupe sprites
    /// and checkered racing finish flags with mipmaps & Trilinear filtering for zero VR shimmer.
    /// </summary>
    public static class RaceHudProceduralSprites
    {
        public static Sprite CreateMiniCarSprite(Color paintColor, out Texture2D tex)
        {
            const int W = 160;
            const int H = 96;
            tex = new Texture2D(W, H, TextureFormat.RGBA32, true, false)
            {
                name = "Tex_ProceduralMiniCar",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                mipMapBias = -0.25f
            };

            Color[] px = new Color[W * H];
            Color shadowCol = new Color(0.02f, 0.04f, 0.06f, 0.52f);
            Color darkRubber = new Color(0.09f, 0.10f, 0.12f, 1f);
            Color rimSilver = new Color(0.84f, 0.89f, 0.94f, 1f);
            Color glassTint = new Color(0.11f, 0.17f, 0.23f, 0.96f);
            Color headlightGlow = new Color(0.82f, 0.97f, 1.00f, 1f);
            Color taillightGlow = new Color(1.00f, 0.24f, 0.18f, 1f);

            for (int y = 0; y < H; y++)
            {
                float ny = (y / (float)(H - 1)) * 2f - 1f; // -1 bottom .. +1 top
                for (int x = 0; x < W; x++)
                {
                    float nx = (x / (float)(W - 1)) * 2f - 1f; // -1 tail .. +1 nose

                    // 1. Soft asphalt contact drop shadow
                    float shDist = EllipticSdf(nx + 0.01f, ny + 0.34f, 0.80f, 0.22f);
                    float shAlpha = Mathf.Clamp01(1f - shDist * 2.6f) * 0.55f;
                    Color outC = new Color(shadowCol.r, shadowCol.g, shadowCol.b, shAlpha);

                    // 2. Sculpted Lexus LC 500 coupe body silhouette (facing right -> +X)
                    float roofEnv = ny > 0.02f ? (nx > 0.18f ? 0.56f - (nx - 0.18f) * 0.45f : 0.62f - Mathf.Max(0f, -0.35f - nx) * 0.32f) : 0f;
                    float bodyTop = nx < -0.58f ? 0.28f : (nx < 0.24f ? Mathf.Lerp(0.32f, 0.56f, 1f - Mathf.Abs(nx + 0.12f) * 1.15f) : Mathf.Lerp(0.30f, 0.08f, (nx - 0.24f) / 0.62f));
                    bodyTop = Mathf.Max(bodyTop, roofEnv);
                    float bodyDist = CapsuleBodySdf(nx, ny, -0.78f, 0.78f, -0.22f, bodyTop);
                    float bodyMask = 1f - Smooth01(-0.025f, 0.025f, bodyDist);

                    if (bodyMask > 0.001f)
                    {
                        // 3/4 metallic paint lighting (bright top hood/roof highlight + rich mid-flank + crisp shoulder line)
                        float topCrown = Mathf.Clamp01((ny + 0.12f) / 0.55f);
                        float sheen = Mathf.Exp(-Mathf.Pow((ny - 0.14f - nx * 0.08f) * 4.5f, 2f)) * 0.45f;
                        float lowerShade = Mathf.Clamp01((ny + 0.22f) / 0.18f);
                        Color carShade = Color.Lerp(paintColor * 0.45f, paintColor * 1.14f, topCrown * 0.72f + lowerShade * 0.28f);
                        carShade = Color.Lerp(carShade, Color.white, sheen * 0.55f);

                        // Dark tinted greenhouse cabin (windshield & side window strip)
                        float cabin = BoxSdf(nx + 0.05f, ny - 0.22f, 0.42f, 0.19f, 0.11f);
                        float cabinMask = 1f - Smooth01(-0.025f, 0.025f, cabin);
                        if (cabinMask > 0.01f)
                        {
                            Color glassCol = Color.Lerp(glassTint, new Color(0.58f, 0.85f, 0.98f, 1f), Mathf.Clamp01(0.25f + ny * 0.6f + (nx > 0.08f ? 0.28f : 0f)));
                            carShade = Color.Lerp(carShade, glassCol, cabinMask);
                        }

                        // Headlights & Taillights
                        float headD = EllipticSdf(nx - 0.71f, ny + 0.02f, 0.09f, 0.06f);
                        float tailD = EllipticSdf(nx + 0.73f, ny - 0.01f, 0.07f, 0.06f);
                        carShade = Color.Lerp(carShade, headlightGlow, 1f - Smooth01(-0.02f, 0.03f, headD));
                        carShade = Color.Lerp(carShade, taillightGlow, 1f - Smooth01(-0.02f, 0.03f, tailD));
                        carShade.a = bodyMask;

                        outC = AlphaBlend(outC, carShade);
                    }

                    // 3. Front & Rear alloy wheels with bright rim center
                    foreach (float wx in new[] { -0.46f, 0.44f })
                    {
                        float wd = EllipticSdf(nx - wx, ny + 0.21f, 0.165f, 0.165f);
                        float tireMask = 1f - Smooth01(-0.02f, 0.025f, wd);
                        if (tireMask > 0.001f)
                        {
                            float rd = EllipticSdf(nx - wx, ny + 0.21f, 0.092f, 0.092f);
                            float rimMask = 1f - Smooth01(-0.015f, 0.02f, rd);
                            Color wCol = Color.Lerp(darkRubber, rimSilver, rimMask);
                            wCol.a = tireMask;
                            outC = AlphaBlend(outC, wCol);
                        }
                    }

                    px[y * W + x] = outC;
                }
            }

            tex.SetPixels(px);
            tex.Apply(true, false);
            return Sprite.Create(tex, new Rect(0f, 0f, W, H), new Vector2(0.5f, 0.36f), 100f);
        }

        public static Sprite CreateCheckeredFlagSprite(out Texture2D tex)
        {
            const int S = 96;
            tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
            {
                name = "Tex_ProceduralFinishFlag",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4
            };

            Color[] px = new Color[S * S];
            Color poleCol = new Color(0.84f, 0.90f, 0.96f, 1f);
            Color darkSq = new Color(0.10f, 0.12f, 0.15f, 0.96f);
            Color lightSq = new Color(0.95f, 0.97f, 1.00f, 0.98f);

            for (int y = 0; y < S; y++)
            {
                float v = y / (float)(S - 1);
                for (int x = 0; x < S; x++)
                {
                    float u = x / (float)(S - 1);

                    // Subtle tilted pole (bottom-left at x~0.24, top at x~0.30)
                    float poleX = Mathf.Lerp(0.24f, 0.30f, v);
                    float poleMask = (v > 0.08f && v < 0.90f) ? (1f - Smooth01(0.015f, 0.032f, Mathf.Abs(u - poleX))) : 0f;

                    // Waving checkered banner extending right of pole in upper half
                    float fx = (u - poleX) / 0.56f;
                    float wave = Mathf.Sin(fx * Mathf.PI * 1.8f) * 0.045f * Mathf.Clamp01(fx);
                    float fy = (v - (0.45f + wave + fx * 0.04f)) / 0.40f;

                    Color col = new Color(0f, 0f, 0f, 0f);
                    if (fx >= 0f && fx <= 1f && fy >= 0f && fy <= 1f)
                    {
                        int cx = Mathf.Clamp(Mathf.FloorToInt(fx * 5f), 0, 4);
                        int cy = Mathf.Clamp(Mathf.FloorToInt(fy * 3f), 0, 2);
                        bool whiteCell = ((cx + cy) & 1) == 0;
                        float clothShade = 0.88f + 0.12f * Mathf.Cos(fx * Mathf.PI * 1.8f);
                        col = (whiteCell ? lightSq : darkSq) * clothShade;
                        float edgeFade = Mathf.Clamp01(Mathf.Min(fx, 1f - fx) * 18f) * Mathf.Clamp01(Mathf.Min(fy, 1f - fy) * 14f);
                        col.a *= edgeFade;
                    }

                    if (poleMask > 0.01f)
                        col = AlphaBlend(col, new Color(poleCol.r, poleCol.g, poleCol.b, poleMask));

                    px[y * S + x] = col;
                }
            }

            tex.SetPixels(px);
            tex.Apply(true, false);
            return Sprite.Create(tex, new Rect(0f, 0f, S, S), new Vector2(0.26f, 0.12f), 100f);
        }

        private static float Smooth01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float EllipticSdf(float x, float y, float rx, float ry)
        {
            float px = x / Mathf.Max(0.01f, rx);
            float py = y / Mathf.Max(0.01f, ry);
            return (Mathf.Sqrt(px * px + py * py) - 1f) * Mathf.Min(rx, ry);
        }

        private static float BoxSdf(float x, float y, float hx, float hy, float skewX)
        {
            float sx = x - y * skewX;
            float dx = Mathf.Abs(sx) - hx;
            float dy = Mathf.Abs(y) - hy;
            return new Vector2(Mathf.Max(dx, 0f), Mathf.Max(dy, 0f)).magnitude + Mathf.Min(Mathf.Max(dx, dy), 0f);
        }

        private static float CapsuleBodySdf(float x, float y, float xMin, float xMax, float yMin, float yMax)
        {
            float cx = (xMin + xMax) * 0.5f;
            float cy = (yMin + yMax) * 0.5f;
            float hx = (xMax - xMin) * 0.5f;
            float hy = Mathf.Max(0.05f, (yMax - yMin) * 0.5f);
            return BoxSdf(x - cx, y - cy, hx, hy, 0f) - 0.03f;
        }

        private static Color AlphaBlend(Color dst, Color src)
        {
            float a = src.a + dst.a * (1f - src.a);
            if (a < 1e-4f) return Color.clear;
            return new Color(
                (src.r * src.a + dst.r * dst.a * (1f - src.a)) / a,
                (src.g * src.a + dst.g * dst.a * (1f - src.a)) / a,
                (src.b * src.a + dst.b * dst.a * (1f - src.a)) / a,
                a);
        }
    }
}
