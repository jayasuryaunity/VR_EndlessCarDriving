using UnityEngine;
using UnityEngine.UI;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// The straight race path: a glowing trail up to the car behind, orange dashes and arrows across the gap,
    /// and a thin line from the car in front to the finish mark.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class RacePathGraphic : MaskableGraphic
    {
        private static readonly Color Cyan = new Color(0.416f, 0.929f, 0.937f, 1f); // the colour of the speed HUD
        private static readonly Color Ahead = new Color(0.86f, 0.97f, 1.00f, 0.80f);

        private float rearTail, frontNose, gapFrom, gapTo, labelHalf, gapAlpha;
        private Color gapColor = Color.white;

        /// <summary>All positions are in the local space of this rect.</summary>
        public void Set(float rearCarTail, float frontCarNose, float gapStart, float gapEnd, float gapLabelHalfWidth, float alpha, Color gapTint)
        {
            if (Mathf.Abs(rearCarTail - rearTail) + Mathf.Abs(frontCarNose - frontNose) + Mathf.Abs(gapStart - gapFrom) + Mathf.Abs(gapEnd - gapTo)
                + Mathf.Abs(gapLabelHalfWidth - labelHalf) < 0.3f && Mathf.Abs(alpha - gapAlpha) < 0.01f && gapTint == gapColor) return;
            rearTail = rearCarTail;
            frontNose = frontCarNose;
            gapFrom = gapStart;
            gapTo = gapEnd;
            labelHalf = gapLabelHalfWidth;
            gapAlpha = alpha;
            gapColor = gapTint;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            float y = r.center.y;

            if (rearTail > r.xMin + 2f)
            {
                Color none = new Color(Cyan.r, Cyan.g, Cyan.b, 0f);
                Line(vh, r.xMin, rearTail, y, 0.5f, 7f, none, new Color(Cyan.r, Cyan.g, Cyan.b, 0.55f));
                Line(vh, r.xMin, rearTail, y, 1.4f, 0.8f, new Color(Cyan.r, Cyan.g, Cyan.b, 0.35f), Color.Lerp(Cyan, Color.white, 0.15f));
            }
            if (frontNose < r.xMax - 1f)
                Line(vh, frontNose, r.xMax, y, 0.8f, 0.8f, Ahead, Ahead);
            Line(vh, r.xMax - 0.9f, r.xMax + 0.9f, y, 8f, 0.8f, Color.white, Color.white); // the finish mark

            if (gapAlpha <= 0.01f) return;
            Color c = gapColor;
            c.a = gapAlpha;
            float middle = (gapFrom + gapTo) * 0.5f, arrow = middle - labelHalf - 4f;
            Arrow(vh, arrow, y, -1f, c);
            Arrow(vh, 2f * middle - arrow, y, 1f, c);
            for (float x = arrow - 11f; x - 5f >= gapFrom; x -= 9f)
            {
                Line(vh, x - 5f, x, y, 0.7f, 0.7f, c, c);
                Line(vh, 2f * middle - x, 2f * middle - x + 5f, y, 0.7f, 0.7f, c, c);
            }
        }

        private void Arrow(VertexHelper vh, float x, float y, float side, Color col)
        {
            col *= color;
            int v = vh.currentVertCount;
            vh.AddVert(new Vector2(x + side * 7f, y), col, Vector2.zero);
            vh.AddVert(new Vector2(x, y + 5f), col, Vector2.zero);
            vh.AddVert(new Vector2(x, y - 5f), col, Vector2.zero);
            vh.AddTriangle(v, v + 1, v + 2);
        }

        /// <summary>A level line with a solid core that fades out above and below.</summary>
        private void Line(VertexHelper vh, float from, float to, float y, float core, float fade, Color left, Color right)
        {
            left *= color;
            right *= color;
            Color leftEnd = new Color(left.r, left.g, left.b, 0f), rightEnd = new Color(right.r, right.g, right.b, 0f);
            int v = vh.currentVertCount;
            for (int i = 0; i < 4; i++)
            {
                float dy = i == 0 ? -core - fade : i == 1 ? -core : i == 2 ? core : core + fade;
                bool edge = i == 0 || i == 3;
                vh.AddVert(new Vector2(from, y + dy), edge ? leftEnd : left, Vector2.zero);
                vh.AddVert(new Vector2(to, y + dy), edge ? rightEnd : right, Vector2.zero);
                if (i == 0) continue;
                int k = v + i * 2;
                vh.AddTriangle(k - 2, k, k + 1);
                vh.AddTriangle(k - 2, k + 1, k - 1);
            }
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
}
