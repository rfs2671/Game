using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Resonance
{
    /// <summary>
    /// Soft-light vector ink: lines with round glowing caps, arcs, rings, glow dots, star glints and anamorphic
    /// streaks, batched into one dynamic mesh (one draw call) that its owner rebuilds every frame (Begin ... End).
    /// Everything is drawn in the object's local XY plane, so +Z of the object should point away from the viewer.
    /// Built for the additive see-through display: no filled panels, only light. Each stroke has a hot core and a soft
    /// halo baked into its cross-section, which stands in for bloom (there is no post-processing on the glasses).
    /// Overlay ink (HUD, menus) uses the font's shader so it draws on top of the world exactly like the text does;
    /// world ink (enemy telegraphs) is additive and depth-tested.
    /// </summary>
    [DisallowMultipleComponent]
    public class GlowInk : MonoBehaviour
    {
        const int N = 128;
        const float T = 1f / N;
        // Line region: rows 0..31; u 0..32 left cap, 32..96 body, 96..128 right cap. Sample texel centres only.
        const float LU0 = 0.5f * T, LU1 = 32f * T, LU2 = 96f * T, LU3 = (N - 0.5f) * T, LV0 = 0.5f * T, LV1 = 31.5f * T;
        // Sprite regions (texel x, y, size): dot, star, flare, streak.
        static readonly int[] RX = { 0, 32, 0, 64 }, RY = { 32, 32, 64, 64 }, RS = { 32, 32, 64, 64 };

        static Texture2D atlas;
        static Material overlayMat, worldMat;

        Mesh mesh;
        MeshRenderer rend;
        readonly List<Vector3> verts = new List<Vector3>(1024);
        readonly List<Color> cols = new List<Color>(1024);
        readonly List<Vector2> uvs = new List<Vector2>(1024);
        readonly List<int> tris = new List<int>(2048);
        static readonly List<Vector3> pts = new List<Vector3>(96);
        static readonly List<Color> ptCols = new List<Color>(96);

        /// <summary>Multiplies the alpha of everything drawn while it is set. Reset to 1 by Begin.</summary>
        public float Alpha = 1f;

        public static GlowInk Create(string name, Transform parent, bool overlay = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ink = go.AddComponent<GlowInk>();
            ink.Init(overlay);
            return ink;
        }

        void Init(bool overlay)
        {
            mesh = new Mesh { name = "GlowInk" };
            mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            rend = gameObject.AddComponent<MeshRenderer>();
            rend.sharedMaterial = overlay ? OverlayMaterial : WorldMaterial;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
            rend.lightProbeUsage = LightProbeUsage.Off;
            rend.reflectionProbeUsage = ReflectionProbeUsage.Off;
            rend.enabled = false;
        }

        void OnDestroy() { if (mesh != null) Destroy(mesh); }

        // ---------------------------------------------------------------- materials
        /// <summary>Draws over the world (ZTest Always), alpha-blended, just before the text so text stays crisp on top.</summary>
        public static Material OverlayMaterial
        {
            get
            {
                if (overlayMat != null) return overlayMat;
                var f = UiText.Font;
                var fm = f != null ? f.material : null;
                if (fm != null && fm.shader != null && fm.shader.isSupported)
                {
                    overlayMat = new Material(fm) { name = "GlowInkOverlay" };
                    overlayMat.mainTexture = Atlas;
                    if (overlayMat.HasProperty("_Color")) overlayMat.SetColor("_Color", Color.white);
                    overlayMat.renderQueue = 2990;
                }
                else overlayMat = WorldMaterial;
                return overlayMat;
            }
        }

        /// <summary>Additive and depth-tested, for light that lives in the world.</summary>
        public static Material WorldMaterial
        {
            get
            {
                if (worldMat != null) return worldMat;
                worldMat = new Material(Mats.Additive(Color.white)) { name = "GlowInkWorld" };
                worldMat.mainTexture = Atlas;
                return worldMat;
            }
        }

        static float Glow(float d)
        {
            if (d >= 1f) return 0f;
            float core = Mathf.Exp(-d * d / (2f * 0.15f * 0.15f));
            float halo = Mathf.Exp(-d * d / (2f * 0.42f * 0.42f));
            float edge = Mathf.Clamp01((1f - d) * 5f);
            return (0.62f * core + 0.38f * halo) * edge * edge;
        }

        static byte B(float a) => (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f);

        static Texture2D Atlas
        {
            get
            {
                if (atlas != null) return atlas;
                atlas = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "GlowInkAtlas", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                var px = new Color32[N * N];
                for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 0);
                // Line with round caps.
                for (int y = 0; y < 32; y++)
                for (int x = 0; x < N; x++)
                {
                    float ny = ((y + 0.5f) / 32f - 0.5f) * 2f;
                    float nx = x < 32 ? 1f - (x + 0.5f) / 32f : x >= 96 ? (x - 96 + 0.5f) / 32f : 0f;
                    px[y * N + x].a = B(Glow(Mathf.Sqrt(nx * nx + ny * ny)));
                }
                for (int r = 0; r < 4; r++)
                {
                    int s = RS[r];
                    for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float dx = ((x + 0.5f) / s - 0.5f) * 2f, dy = ((y + 0.5f) / s - 0.5f) * 2f;
                        float rr = Mathf.Sqrt(dx * dx + dy * dy);
                        float box = Mathf.Clamp01((1f - Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy))) * 7f);
                        float a;
                        switch (r)
                        {
                            case 0: a = Mathf.Exp(-rr * rr / (2f * 0.3f * 0.3f)) * Mathf.Clamp01((1f - rr) * 4f); break;
                            case 1:
                                a = 0.85f * Mathf.Exp(-rr * rr / (2f * 0.07f * 0.07f)) + 0.28f * Mathf.Exp(-rr * rr / (2f * 0.26f * 0.26f))
                                    + 0.5f * Mathf.Exp(-dy * dy / (2f * 0.025f * 0.025f)) * Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(dx)), 2.5f)
                                    + 0.5f * Mathf.Exp(-dx * dx / (2f * 0.025f * 0.025f)) * Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(dy)), 2.5f);
                                a *= box; break;
                            case 2:
                                a = Mathf.Exp(-rr * rr / 0.004f) + Mathf.Exp(-rr * rr / 0.06f) * 0.35f
                                    + Mathf.Exp(-dy * dy / 0.0006f) * Mathf.Exp(-dx * dx / 0.5f) * 0.55f
                                    + Mathf.Exp(-dx * dx / 0.0004f) * Mathf.Exp(-dy * dy / 0.05f) * 0.12f;
                                a *= box; break;
                            default:
                                a = (0.8f * Mathf.Exp(-dy * dy / (2f * 0.07f * 0.07f)) + 0.2f * Mathf.Exp(-dy * dy / (2f * 0.22f * 0.22f)))
                                    * Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(dx)), 1.6f) * Mathf.Clamp01((1f - Mathf.Abs(dy)) * 6f);
                                break;
                        }
                        px[(RY[r] + y) * N + RX[r] + x].a = B(a);
                    }
                }
                atlas.SetPixels32(px);
                atlas.Apply(false, true);
                return atlas;
            }
        }

        // ---------------------------------------------------------------- frame
        public void Begin()
        {
            verts.Clear(); cols.Clear(); uvs.Clear(); tris.Clear();
            Alpha = 1f;
        }

        public void End()
        {
            if (mesh == null) return;
            mesh.Clear();
            if (tris.Count == 0) { if (rend.enabled) rend.enabled = false; return; }
            mesh.SetVertices(verts);
            mesh.SetColors(cols);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 40f);
            if (!rend.enabled) rend.enabled = true;
        }

        void V(Vector3 p, float u, float v, Color c) { verts.Add(p); uvs.Add(new Vector2(u, v)); cols.Add(c); }
        void Q(int a, int b, int c, int d) { tris.Add(a); tris.Add(b); tris.Add(c); tris.Add(a); tris.Add(c); tris.Add(d); }
        static Vector3 Perp(Vector3 t) => new Vector3(-t.y, t.x, 0f);
        static Vector3 Dir(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a; d.z = 0f;
            float m = d.magnitude;
            return m > 1e-6f ? d / m : Vector3.right;
        }

        // ---------------------------------------------------------------- primitives
        /// <summary>Glowing stroke from a to b; width is the full glow width (the bright core is about a third).</summary>
        public void Line(Vector3 a, Vector3 b, float width, Color ca, Color cb)
        {
            ca.a *= Alpha; cb.a *= Alpha;
            if (ca.a < 0.003f && cb.a < 0.003f) return;
            Vector3 dir = Dir(a, b);
            float h = width * 0.5f;
            Vector3 n = Perp(dir) * h, cap = dir * h;
            int i = verts.Count;
            V(a - cap - n, LU0, LV0, ca); V(a - cap + n, LU0, LV1, ca);
            V(a - n, LU1, LV0, ca); V(a + n, LU1, LV1, ca);
            V(b - n, LU2, LV0, cb); V(b + n, LU2, LV1, cb);
            V(b + cap - n, LU3, LV0, cb); V(b + cap + n, LU3, LV1, cb);
            Q(i, i + 1, i + 3, i + 2); Q(i + 2, i + 3, i + 5, i + 4); Q(i + 4, i + 5, i + 7, i + 6);
        }

        public void Line(Vector3 a, Vector3 b, float width, Color c) => Line(a, b, width, c, c);

        /// <summary>Line from a toward b, drawn to fraction k (0..1) with an optional bright head while it grows.</summary>
        public void Draw(Vector3 a, Vector3 b, float k, float width, Color c, float headGlow = 0f)
        {
            if (k <= 0.001f) return;
            Vector3 e = Vector3.LerpUnclamped(a, b, k);
            Line(a, e, width, c);
            if (headGlow > 0f && k < 0.999f) Dot(e, width * 3.5f, new Color(1f, 1f, 1f, c.a * headGlow * (1f - k)));
        }

        void Strip(List<Vector3> p, List<Color> c, float width, bool closed)
        {
            int n = p.Count;
            if (n < 2) return;
            float h = width * 0.5f;
            int start = verts.Count;
            if (!closed)
            {
                Vector3 t0 = Dir(p[0], p[1]), nn = Perp(t0) * h;
                V(p[0] - t0 * h - nn, LU0, LV0, c[0]); V(p[0] - t0 * h + nn, LU0, LV1, c[0]);
            }
            for (int i = 0; i < n; i++)
            {
                Vector3 t = closed ? Dir(p[(i - 1 + n) % n], p[(i + 1) % n])
                    : i == 0 ? Dir(p[0], p[1]) : i == n - 1 ? Dir(p[n - 2], p[n - 1]) : Dir(p[i - 1], p[i + 1]);
                Vector3 nn = Perp(t) * h;
                float u = !closed && i == n - 1 ? LU2 : LU1;
                V(p[i] - nn, u, LV0, c[i]); V(p[i] + nn, u, LV1, c[i]);
            }
            if (!closed)
            {
                Vector3 t1 = Dir(p[n - 2], p[n - 1]), nn = Perp(t1) * h;
                V(p[n - 1] + t1 * h - nn, LU3, LV0, c[n - 1]); V(p[n - 1] + t1 * h + nn, LU3, LV1, c[n - 1]);
            }
            int pairs = (verts.Count - start) / 2;
            for (int i = 0; i < pairs - 1; i++) { int a = start + i * 2; Q(a, a + 1, a + 3, a + 2); }
            if (closed) { int a = start + (pairs - 1) * 2; Q(a, a + 1, start + 1, start); }
        }

        /// <summary>Arc from angle a0 to a1 (radians, counter-clockwise from +X) with a colour gradient along it.</summary>
        public void Arc(Vector3 c, float r, float a0, float a1, float width, Color c0, Color c1, int seg = 0)
        {
            c0.a *= Alpha; c1.a *= Alpha;
            if (c0.a < 0.003f && c1.a < 0.003f) return;
            if (seg <= 0) seg = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(a1 - a0) / (Mathf.PI * 2f) * 56f), 3, 72);
            pts.Clear(); ptCols.Clear();
            for (int i = 0; i <= seg; i++)
            {
                float k = i / (float)seg, a = Mathf.Lerp(a0, a1, k);
                pts.Add(c + new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f));
                ptCols.Add(Color.Lerp(c0, c1, k));
            }
            Strip(pts, ptCols, width, false);
        }

        public void Arc(Vector3 c, float r, float a0, float a1, float width, Color col) => Arc(c, r, a0, a1, width, col, col);

        public void Ring(Vector3 c, float r, float width, Color col, int seg = 56)
        {
            col.a *= Alpha;
            if (col.a < 0.003f || r <= 0f) return;
            pts.Clear(); ptCols.Clear();
            for (int i = 0; i < seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                pts.Add(c + new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f));
                ptCols.Add(col);
            }
            Strip(pts, ptCols, width, true);
        }

        /// <summary>Polyline through the given points (local space), colour graded from c0 to c1.</summary>
        public void Polyline(List<Vector3> p, float width, Color c0, Color c1)
        {
            c0.a *= Alpha; c1.a *= Alpha;
            if ((c0.a < 0.003f && c1.a < 0.003f) || p.Count < 2) return;
            ptCols.Clear();
            for (int i = 0; i < p.Count; i++) ptCols.Add(Color.Lerp(c0, c1, i / (p.Count - 1f)));
            Strip(p, ptCols, width, false);
        }

        /// <summary>Outline rectangle of four strokes (their caps overlap into soft corner glints).</summary>
        public void Rect(Vector3 c, float w, float h, float width, Color col)
        {
            float x = w * 0.5f, y = h * 0.5f;
            Vector3 a = c + new Vector3(-x, -y, 0f), b = c + new Vector3(x, -y, 0f), d = c + new Vector3(x, y, 0f), e = c + new Vector3(-x, y, 0f);
            Line(a, b, width, col); Line(b, d, width, col); Line(d, e, width, col); Line(e, a, width, col);
        }

        /// <summary>Corner bracket: an L at `corner` with arms toward +sx (x) and +sy (y), each fading toward its tip.</summary>
        public void Bracket(Vector3 corner, float sx, float sy, float len, float width, Color col, float k = 1f)
        {
            if (k <= 0.001f) return;
            Color tip = new Color(col.r, col.g, col.b, col.a * 0.2f);
            Line(corner, corner + new Vector3(sx * len * k, 0f, 0f), width, col, tip);
            Line(corner, corner + new Vector3(0f, sy * len * k, 0f), width, col, tip);
        }

        void Sprite(Vector3 p, float sx, float sy, Color c, int r, float rot)
        {
            c.a *= Alpha;
            if (c.a < 0.003f || sx <= 0f || sy <= 0f) return;
            float u0 = (RX[r] + 0.5f) * T, u1 = (RX[r] + RS[r] - 0.5f) * T, v0 = (RY[r] + 0.5f) * T, v1 = (RY[r] + RS[r] - 0.5f) * T;
            float cs = Mathf.Cos(rot), sn = Mathf.Sin(rot);
            Vector3 ax = new Vector3(cs, sn, 0f) * (sx * 0.5f), ay = new Vector3(-sn, cs, 0f) * (sy * 0.5f);
            int i = verts.Count;
            V(p - ax - ay, u0, v0, c); V(p - ax + ay, u0, v1, c); V(p + ax + ay, u1, v1, c); V(p + ax - ay, u1, v0, c);
            Q(i, i + 1, i + 2, i + 3);
        }

        /// <summary>Soft round glow; size is the full diameter of the halo.</summary>
        public void Dot(Vector3 p, float size, Color c) => Sprite(p, size, size, c, 0, 0f);
        /// <summary>Hard-cored four-point glint.</summary>
        public void Star(Vector3 p, float size, Color c, float rot = 0f) => Sprite(p, size, size, c, 1, rot);
        /// <summary>Lens flare: core, halo and an anamorphic horizontal streak.</summary>
        public void Flare(Vector3 p, float sx, float sy, Color c, float rot = 0f) => Sprite(p, sx, sy, c, 2, rot);
        /// <summary>Thin horizontal light streak with tapered ends.</summary>
        public void Streak(Vector3 p, float sx, float sy, Color c, float rot = 0f) => Sprite(p, sx, sy, c, 3, rot);
    }
}
