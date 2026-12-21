using System;
using System.Collections.Generic;
using UnityEngine;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// High-resolution procedural laminated safety-glass shatter mesh builder.
    /// Produces ultra-crisp razor-thin jagged fractures, recursive micro-branching hairlines,
    /// irregular multi-segment concave cobweb plates, grainy chalky-aqua crushed impact craters,
    /// and tilted Voronoi shard normals scaled dynamically by speed, angle, and hit location.
    /// </summary>
    public sealed class ProceduralGlassFractureGenerator
    {
        private readonly List<Vector3> verts = new List<Vector3>(8192);
        private readonly List<Vector3> normals = new List<Vector3>(8192);
        private readonly List<Vector2> uv0 = new List<Vector2>(8192);
        private readonly List<Vector2> uv1 = new List<Vector2>(8192);
        private readonly List<Color> colors = new List<Color>(8192);
        private readonly List<int> tris = new List<int>(16384);

        private readonly Vector2[,] rayPoints = new Vector2[52, 24];
        private readonly float[,] rayRadNorm = new float[52, 24];
        private readonly int[] rayStepCounts = new int[52];

        public Mesh BuildImpactMesh(
            Mesh targetMesh,
            Vector2 centerUV,
            float paneWidthM,
            float paneHeightM,
            float severity01,
            Vector2 biasDirMetric,
            int seed)
        {
            if (targetMesh == null)
            {
                targetMesh = new Mesh { name = "ProceduralGlassFractureMesh" };
                targetMesh.MarkDynamic();
                targetMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }
            else
            {
                targetMesh.Clear();
                if (targetMesh.indexFormat != UnityEngine.Rendering.IndexFormat.UInt32)
                    targetMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }

            verts.Clear();
            normals.Clear();
            uv0.Clear();
            uv1.Clear();
            colors.Clear();
            tris.Clear();

            var rng = new System.Random(seed);
            float sev = Mathf.Clamp(severity01, 0.10f, 1.0f);

            AddFractureCluster(
                rng,
                centerUV,
                paneWidthM,
                paneHeightM,
                sev,
                biasDirMetric,
                rOffsetBias: 0f,
                rScaleFactor: 1.0f);

            // High-speed impacts trigger secondary structural crush nodes along cowl / A-pillar / roof header
            if (sev >= 0.56f)
            {
                int secondaryCount = sev >= 0.82f ? 2 : 1;
                for (int s = 0; s < secondaryCount; s++)
                {
                    float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float offsetScale = Mathf.Lerp(0.18f, 0.34f, (float)rng.NextDouble());
                    Vector2 secUV = new Vector2(
                        Mathf.Clamp(centerUV.x + Mathf.Cos(ang) * offsetScale * 1.15f, 0.08f, 0.92f),
                        Mathf.Clamp(centerUV.y + Mathf.Sin(ang) * offsetScale * 0.85f + 0.11f * (s == 0 ? 1f : -0.4f), 0.10f, 0.92f));

                    float secSev = sev * Mathf.Lerp(0.38f, 0.56f, (float)rng.NextDouble());
                    AddFractureCluster(
                        rng,
                        secUV,
                        paneWidthM,
                        paneHeightM,
                        secSev,
                        new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)),
                        rOffsetBias: 0.14f,
                        rScaleFactor: 0.86f);
                }
            }

            targetMesh.SetVertices(verts);
            targetMesh.SetNormals(normals);
            targetMesh.SetUVs(0, uv0);
            targetMesh.SetUVs(1, uv1);
            targetMesh.SetColors(colors);
            targetMesh.SetTriangles(tris, 0);
            return targetMesh;
        }

        private void AddFractureCluster(
            System.Random rng,
            Vector2 centerUV,
            float paneW,
            float paneH,
            float sev,
            Vector2 biasDir,
            float rOffsetBias,
            float rScaleFactor)
        {
            Vector2 centerM = new Vector2(centerUV.x * paneW, centerUV.y * paneH);
            Vector2 biasNorm = biasDir.sqrMagnitude > 0.001f ? biasDir.normalized : Vector2.right;

            // Scale reach, crater size, and hairline thickness cleanly to pane size (2K windshield vs side glass vs mirror)
            float paneScale = Mathf.Clamp(Mathf.Sqrt((paneW * paneH) / (1.76f * 0.95f)), 0.16f, 1.0f);
            float minReach = Mathf.Lerp(0.18f, 0.66f, sev) * paneScale;
            float maxReach = Mathf.Lerp(0.30f, 1.48f, sev) * paneScale;
            float coreRadiusM = Mathf.Lerp(0.030f, 0.105f, sev) * paneScale;

            // Smooth sub-pixel AA hairline widths (at 2048px wide, >=2.2 texels half-width prevents diagonal stipple)
            float minLineHalfW = Mathf.Max(0.00055f, 0.00195f * paneScale);

            int rayCount = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(18f, 38f, sev)) + rng.Next(-2, 4), 14, 48);
            int maxSteps = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(9f, 18f, sev)), 7, 20);

            float phaseA = (float)(rng.NextDouble() * Mathf.PI * 2.0);
            float phaseB = (float)(rng.NextDouble() * Mathf.PI * 2.0);
            float phaseC = (float)(rng.NextDouble() * Mathf.PI * 2.0);
            float baseAngle = (float)(rng.NextDouble() * Mathf.PI * 2.0);
            float sector = (Mathf.PI * 2f) / rayCount;

            for (int i = 0; i < rayCount; i++)
            {
                float jitter = ((float)rng.NextDouble() - 0.5f) * sector * 0.72f;
                float theta = baseAngle + i * sector + jitter;

                Vector2 dir = new Vector2(Mathf.Cos(theta), Mathf.Sin(theta));
                float dirDot = Mathf.Clamp01(Vector2.Dot(dir, biasNorm) * 0.5f + 0.5f);
                float lobe = 1.0f
                    + 0.26f * Mathf.Cos(2f * theta - phaseA)
                    + 0.18f * Mathf.Cos(3f * theta - phaseB)
                    + 0.12f * Mathf.Cos(5f * theta - phaseC);

                float spearChance = rng.NextDouble() < 0.24 ? Mathf.Lerp(1.14f, 1.42f, sev) : 1.0f;
                float rayReach = Mathf.Lerp(minReach, maxReach, (float)rng.NextDouble())
                    * Mathf.Clamp(lobe, 0.42f, 1.45f)
                    * Mathf.Lerp(0.84f, 1.20f, dirDot)
                    * spearChance;

                int stepsHere = Mathf.Clamp(
                    Mathf.RoundToInt(maxSteps * Mathf.Clamp(rayReach / maxReach, 0.45f, 1.0f)),
                    4, maxSteps);
                rayStepCounts[i] = stepsHere;

                Vector2 curPos = centerM + dir * (coreRadiusM * 0.22f);
                float curTheta = theta;
                float accumDist = coreRadiusM * 0.22f;

                rayPoints[i, 0] = curPos;
                rayRadNorm[i, 0] = rOffsetBias;

                // Ultra-dense concentric crush lattice near core, long sweeping hairline spears outside
                float stepWeightSum = 0f;
                for (int s = 1; s <= stepsHere; s++)
                {
                    float f = s / (float)stepsHere;
                    stepWeightSum += 0.18f + 1.50f * Mathf.Pow(f, 1.75f);
                }

                for (int s = 1; s <= stepsHere; s++)
                {
                    float frac = s / (float)stepsHere;
                    float segWeight = (0.18f + 1.50f * Mathf.Pow(frac, 1.75f)) / stepWeightSum;
                    float segLen = rayReach * segWeight * Mathf.Lerp(0.76f, 1.26f, (float)rng.NextDouble());

                    // Crystalline micro-jog per step for organic jagged fractures
                    float kinkDeg = ((float)rng.NextDouble() - 0.5f) * Mathf.Lerp(24f, 9f, frac);
                    curTheta += kinkDeg * Mathf.Deg2Rad;
                    Vector2 stepDir = new Vector2(Mathf.Cos(curTheta), Mathf.Sin(curTheta));

                    Vector2 nextPos = curPos + stepDir * segLen;
                    accumDist += segLen;
                    float rNorm = Mathf.Clamp01(rOffsetBias + (accumDist / Mathf.Max(0.12f, maxReach)) * rScaleFactor);

                    rayPoints[i, s] = nextPos;
                    rayRadNorm[i, s] = rNorm;

                    // Crisp razor-thin primary fracture edge tapering down to surgical tip
                    float widthDecay = Mathf.Lerp(1.0f, 0.38f, frac);
                    float halfWidth = Mathf.Clamp(Mathf.Lerp(0.0020f, 0.0038f, sev) * paneScale * widthDecay, minLineHalfW, 0.0042f);

                    float crackStr = Mathf.Lerp(1.00f, 0.54f, Mathf.Pow(frac, 1.25f)) * Mathf.Lerp(0.82f, 1.0f, sev);
                    float tirStr = Mathf.Lerp(0.98f, 0.45f, frac) * Mathf.Lerp(0.78f, 1.0f, sev);
                    float marginFrost = frac < 0.38f ? Mathf.Lerp(0.78f, 0.04f, frac / 0.38f) * sev : 0f;
                    float bevelSign = ((i + s) & 1) == 0 ? 1f : -1f;

                    AddCrackSegment(
                        curPos, nextPos, paneW, paneH,
                        halfWidth, rayRadNorm[i, s - 1], rNorm,
                        crackStr, tirStr, marginFrost, bevelSign);

                    // Fine parallel stress splinters along inner primary cleavage lines
                    if (s <= 6 && sev > 0.25f && rng.NextDouble() < 0.48)
                    {
                        Vector2 rDir = nextPos - curPos;
                        Vector2 rPerp = rDir.sqrMagnitude > 0.0001f ? new Vector2(-rDir.y, rDir.x).normalized : Vector2.up;
                        float offsetDist = ((float)rng.NextDouble() * 0.55f + 0.25f) * (0.0065f * paneScale) * (rng.NextDouble() < 0.5 ? 1f : -1f);
                        AddCrackSegment(
                            curPos + rPerp * offsetDist,
                            nextPos + rPerp * (offsetDist * 1.35f),
                            paneW, paneH, minLineHalfW * 0.85f, rayRadNorm[i, s - 1], rNorm,
                            crackStr * 0.66f, tirStr * 0.62f, marginFrost * 0.50f, -bevelSign);
                    }

                    // Recursive Y-branch forks & fine feathery sub-hairlines
                    if (s >= 2 && s < stepsHere && rng.NextDouble() < Mathf.Lerp(0.24f, 0.52f, sev))
                    {
                        float branchSide = rng.NextDouble() < 0.5 ? 1f : -1f;
                        float branchAngle = curTheta + branchSide * Mathf.Lerp(14f, 38f, (float)rng.NextDouble()) * Mathf.Deg2Rad;
                        int branchSteps = rng.Next(2, Mathf.Max(3, (stepsHere - s) / 2 + 2));
                        float branchSegLen = segLen * Mathf.Lerp(0.55f, 0.92f, (float)rng.NextDouble());
                        AddBranchWalk(
                            rng, nextPos, branchAngle, branchSteps, branchSegLen, rNorm,
                            paneW, paneH, paneScale, minLineHalfW, sev, crackStr * 0.88f, tirStr * 0.86f, bevelSign * -1f);
                    }

                    curPos = nextPos;
                }
            }

            // Curved organic cobweb cross-cracks + tilted Voronoi shard plates
            for (int i = 0; i < rayCount; i++)
            {
                int nextI = (i + 1) % rayCount;
                int commonSteps = Mathf.Min(rayStepCounts[i], rayStepCounts[nextI]);
                float sectorFrostBoost = Mathf.Lerp(0.50f, 1.15f, (float)rng.NextDouble());

                for (int s = 1; s <= commonSteps; s++)
                {
                    float frac = s / (float)Mathf.Max(1, maxSteps);
                    Vector2 p00 = rayPoints[i, s - 1];
                    Vector2 p10 = rayPoints[nextI, s - 1];
                    Vector2 p01 = rayPoints[i, s];
                    Vector2 p11 = rayPoints[nextI, s];

                    float r0 = Mathf.Min(rayRadNorm[i, s - 1], rayRadNorm[nextI, s - 1]);
                    float r1 = Mathf.Max(rayRadNorm[i, s], rayRadNorm[nextI, s]);

                    // Subtle polygonal shard tilt for realistic glass sky/sunlight glints
                    float tiltAmp = Mathf.Lerp(0.32f, 0.08f, frac) * Mathf.Lerp(0.60f, 1.0f, sev);
                    Vector2 shardTilt = new Vector2(
                        ((float)rng.NextDouble() - 0.5f) * 2f * tiltAmp,
                        ((float)rng.NextDouble() - 0.5f) * 2f * tiltAmp);

                    float innerCrush = frac < 0.30f
                        ? Mathf.Lerp(0.56f, 0.05f, frac / 0.30f) * sev * sectorFrostBoost
                        : 0f;

                    AddShardQuad(
                        p00, p10, p11, p01,
                        paneW, paneH,
                        r0, r1, frac, innerCrush, shardTilt,
                        writeAlpha: Mathf.Lerp(0.94f, 0.70f, frac));

                    // Smooth 4-segment concave bowed cobweb bridge + diagonal shear jumps
                    double keepProb = s <= 4 ? 0.92 : Mathf.Lerp(0.74f, 0.34f, frac);
                    if (rng.NextDouble() < keepProb)
                    {
                        Vector2 pTarget = p11;
                        float rTarget = rayRadNorm[nextI, s];
                        if (s > 2 && s < commonSteps && rng.NextDouble() < 0.28)
                        {
                            int stepShift = rng.NextDouble() < 0.5 ? 1 : -1;
                            pTarget = rayPoints[nextI, s + stepShift];
                            rTarget = rayRadNorm[nextI, s + stepShift];
                        }

                        float chordLen = Vector2.Distance(p01, pTarget);
                        float maxSag = Mathf.Clamp(chordLen * Mathf.Lerp(0.08f, 0.22f, (float)rng.NextDouble()), 0f, 0.048f * paneScale);

                        float cwHalfW = Mathf.Clamp(Mathf.Lerp(0.0014f, 0.0024f, sev) * paneScale * Mathf.Lerp(0.95f, 0.52f, frac), minLineHalfW * 0.85f, 0.0026f);
                        float cwCrack = Mathf.Lerp(0.88f, 0.42f, frac) * Mathf.Lerp(0.78f, 1.0f, sev);
                        float cwTir = Mathf.Lerp(0.84f, 0.36f, frac);
                        float cwFrost = frac < 0.28f ? 0.40f * sev : 0f;
                        float rA = rayRadNorm[i, s];
                        float bevelSign = (s & 1) == 0 ? 1f : -1f;

                        Vector2 prevPt = p01;
                        float prevR = rA;
                        const int arcSegs = 4;
                        float jitterAmp = 0.006f * paneScale;
                        for (int k = 1; k <= arcSegs; k++)
                        {
                            float u = k / (float)arcSegs;
                            Vector2 pt = Vector2.Lerp(p01, pTarget, u);
                            if (k < arcSegs)
                            {
                                float arch = Mathf.Sin(u * Mathf.PI) * maxSag;
                                Vector2 toC = centerM - pt;
                                if (toC.sqrMagnitude > 0.0001f)
                                    pt += toC.normalized * arch;
                                pt += new Vector2(((float)rng.NextDouble() - 0.5f) * jitterAmp, ((float)rng.NextDouble() - 0.5f) * jitterAmp);
                            }
                            float rPt = Mathf.Lerp(rA, rTarget, u);
                            AddCrackSegment(prevPt, pt, paneW, paneH, cwHalfW, prevR, rPt, cwCrack, cwTir, cwFrost, bevelSign);
                            prevPt = pt;
                            prevR = rPt;
                        }
                    }
                }
            }

            // Crushed chalk-white / aqua PVB pulverized star crater
            AddPulverizedCore(rng, centerM, coreRadiusM, paneW, paneH, sev, rOffsetBias);
        }

        private void AddBranchWalk(
            System.Random rng,
            Vector2 startM,
            float startTheta,
            int steps,
            float baseSegLen,
            float startRNorm,
            float paneW,
            float paneH,
            float paneScale,
            float minLineHalfW,
            float sev,
            float baseCrack,
            float baseTir,
            float bevelSign)
        {
            Vector2 cur = startM;
            float theta = startTheta;
            float curR = startRNorm;

            for (int b = 0; b < steps; b++)
            {
                float t = b / (float)Mathf.Max(1, steps);
                theta += ((float)rng.NextDouble() - 0.5f) * 18f * Mathf.Deg2Rad;
                float len = baseSegLen * Mathf.Lerp(0.95f, 0.55f, t);
                Vector2 next = cur + new Vector2(Mathf.Cos(theta), Mathf.Sin(theta)) * len;
                float nextR = Mathf.Min(1.0f, curR + 0.075f);

                float hw = Mathf.Max(minLineHalfW * 0.85f, Mathf.Lerp(0.0020f, 0.0013f, t) * paneScale);
                float cStr = baseCrack * Mathf.Lerp(0.94f, 0.36f, t);
                float tStr = baseTir * Mathf.Lerp(0.90f, 0.30f, t);

                AddCrackSegment(cur, next, paneW, paneH, hw, curR, nextR, cStr, tStr, 0f, bevelSign);

                if (sev > 0.35f && rng.NextDouble() < 0.50)
                {
                    float spurAng = theta + (rng.NextDouble() < 0.5 ? 1f : -1f) * Mathf.Lerp(0.32f, 0.68f, (float)rng.NextDouble());
                    Vector2 spurEnd = next + new Vector2(Mathf.Cos(spurAng), Mathf.Sin(spurAng)) * (len * 0.72f);
                    AddCrackSegment(next, spurEnd, paneW, paneH, minLineHalfW * 0.80f, nextR, Mathf.Min(1f, nextR + 0.05f), cStr * 0.65f, tStr * 0.60f, 0f, -bevelSign);
                }

                cur = next;
                curR = nextR;
            }
        }

        private void AddPulverizedCore(
            System.Random rng,
            Vector2 centerM,
            float coreRadiusM,
            float paneW,
            float paneH,
            float sev,
            float rOffsetBias)
        {
            for (int layer = 0; layer < 3; layer++)
            {
                int petals = layer == 0 ? 18 : (layer == 1 ? 26 : 32);
                float radScale = layer == 0 ? 0.55f : (layer == 1 ? 1.15f : 1.95f);
                float frostCenter = layer == 0 ? Mathf.Lerp(0.84f, 1.00f, sev)
                                  : (layer == 1 ? Mathf.Lerp(0.55f, 0.84f, sev) : Mathf.Lerp(0.26f, 0.52f, sev));
                float baseAng = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                int baseIdx = verts.Count;

                verts.Add(new Vector3(centerM.x / paneW, centerM.y / paneH, 0f));
                normals.Add(new Vector3(0.05f, -0.05f, 1f));
                uv0.Add(new Vector2(0.0f, 2.0f));
                uv1.Add(new Vector2(rOffsetBias, 1f));
                colors.Add(new Color(
                    Mathf.Lerp(0.50f, 0.92f, sev) * (layer == 0 ? 1f : 0.72f),
                    Mathf.Lerp(0.25f, 0.58f, sev),
                    frostCenter,
                    1.0f));

                for (int p = 0; p < petals; p++)
                {
                    float ang = baseAng + (p / (float)petals) * Mathf.PI * 2f;
                    float spiky = (p & 1) == 0 ? 1.48f : 0.64f;
                    float r = coreRadiusM * radScale * spiky * Mathf.Lerp(0.60f, 1.55f, (float)rng.NextDouble());
                    Vector2 pt = centerM + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * r;

                    verts.Add(new Vector3(pt.x / paneW, pt.y / paneH, 0f));
                    normals.Add(new Vector3(Mathf.Cos(ang) * 0.25f, Mathf.Sin(ang) * 0.25f, 1f));
                    uv0.Add(new Vector2(1.0f, 2.0f));
                    uv1.Add(new Vector2(Mathf.Clamp01(rOffsetBias + 0.08f), 1f));
                    colors.Add(new Color(0.24f, 0.12f, Mathf.Lerp(0.14f, 0.36f, sev) * (layer == 0 ? 1f : 0.52f), 0.7f));
                }

                for (int p = 0; p < petals; p++)
                {
                    int i1 = baseIdx + 1 + p;
                    int i2 = baseIdx + 1 + ((p + 1) % petals);
                    tris.Add(baseIdx);
                    tris.Add(i1);
                    tris.Add(i2);
                }
            }
        }

        private void AddCrackSegment(
            Vector2 aM,
            Vector2 bM,
            float paneW,
            float paneH,
            float halfWidthM,
            float rNormA,
            float rNormB,
            float crackStrength,
            float tirStrength,
            float frostStrength,
            float bevelSign)
        {
            Vector2 d = bM - aM;
            float len = d.magnitude;
            if (len < 0.0003f) return;

            Vector2 dir = d / len;
            Vector2 perp = new Vector2(-dir.y, dir.x);
            float capPad = halfWidthM * 0.50f;
            Vector2 aExt = aM - dir * capPad;
            Vector2 bExt = bM + dir * capPad;

            Vector2 aL = aExt - perp * halfWidthM;
            Vector2 aR = aExt + perp * halfWidthM;
            Vector2 bR = bExt + perp * halfWidthM;
            Vector2 bL = bExt - perp * halfWidthM;

            Color cA = new Color(crackStrength, tirStrength, frostStrength, 0.94f);
            Color cB = new Color(crackStrength * 0.96f, tirStrength * 0.96f, frostStrength * 0.92f, 0.94f);
            Vector3 edgeNorm = new Vector3(perp.x * bevelSign * 0.48f, perp.y * bevelSign * 0.48f, 1f);

            int idx = verts.Count;
            verts.Add(new Vector3(aL.x / paneW, aL.y / paneH, 0f));
            verts.Add(new Vector3(aR.x / paneW, aR.y / paneH, 0f));
            verts.Add(new Vector3(bR.x / paneW, bR.y / paneH, 0f));
            verts.Add(new Vector3(bL.x / paneW, bL.y / paneH, 0f));

            normals.Add(edgeNorm);
            normals.Add(edgeNorm);
            normals.Add(edgeNorm);
            normals.Add(edgeNorm);

            uv0.Add(new Vector2(-1f, 0f));
            uv0.Add(new Vector2(+1f, 0f));
            uv0.Add(new Vector2(+1f, 0f));
            uv0.Add(new Vector2(-1f, 0f));

            uv1.Add(new Vector2(rNormA, bevelSign));
            uv1.Add(new Vector2(rNormA, bevelSign));
            uv1.Add(new Vector2(rNormB, bevelSign));
            uv1.Add(new Vector2(rNormB, bevelSign));

            colors.Add(cA);
            colors.Add(cA);
            colors.Add(cB);
            colors.Add(cB);

            tris.Add(idx);
            tris.Add(idx + 1);
            tris.Add(idx + 2);
            tris.Add(idx);
            tris.Add(idx + 2);
            tris.Add(idx + 3);
        }

        private void AddShardQuad(
            Vector2 p00M,
            Vector2 p10M,
            Vector2 p11M,
            Vector2 p01M,
            float paneW,
            float paneH,
            float r0,
            float r1,
            float ringFrac,
            float crushFrost,
            Vector2 tiltXY,
            float writeAlpha)
        {
            int idx = verts.Count;
            verts.Add(new Vector3(p00M.x / paneW, p00M.y / paneH, 0f));
            verts.Add(new Vector3(p10M.x / paneW, p10M.y / paneH, 0f));
            verts.Add(new Vector3(p11M.x / paneW, p11M.y / paneH, 0f));
            verts.Add(new Vector3(p01M.x / paneW, p01M.y / paneH, 0f));

            Vector3 tNorm = new Vector3(tiltXY.x, tiltXY.y, 1f);
            normals.Add(tNorm);
            normals.Add(tNorm);
            normals.Add(tNorm);
            normals.Add(tNorm);

            uv0.Add(new Vector2(ringFrac, 1f));
            uv0.Add(new Vector2(ringFrac, 1f));
            uv0.Add(new Vector2(ringFrac, 1f));
            uv0.Add(new Vector2(ringFrac, 1f));

            uv1.Add(new Vector2(r0, 1f));
            uv1.Add(new Vector2(r0, 1f));
            uv1.Add(new Vector2(r1, 1f));
            uv1.Add(new Vector2(r1, 1f));

            Color cInner = new Color(0f, 0f, crushFrost, writeAlpha);
            Color cOuter = new Color(0f, 0f, crushFrost * 0.45f, writeAlpha * 0.90f);
            colors.Add(cInner);
            colors.Add(cInner);
            colors.Add(cOuter);
            colors.Add(cOuter);

            tris.Add(idx);
            tris.Add(idx + 1);
            tris.Add(idx + 2);
            tris.Add(idx);
            tris.Add(idx + 2);
            tris.Add(idx + 3);
        }
    }
}
