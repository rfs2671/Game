using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Resonance
{
    /// <summary>
    /// Level 2 construction kit: real-size procedural meshes (chamfered boxes and cylinders, tori, tapered blocks,
    /// curved shell segments) whose bevels catch the light, instanced paint/metal materials, paper documents,
    /// glass, soft halos, stencil text, a mesh baker that merges static set dressing into one draw per material,
    /// and procedural audio (klaxon, mains hum, warning beep).
    /// Every mesh is built in metres and used at scale 1, so the object-space triplanar concrete keeps square texels.
    /// </summary>
    public static class StnKit
    {
        // ================================================================ meshes
        static readonly Dictionary<string, Mesh> meshCache = new Dictionary<string, Mesh>();

        static string Key(string kind, float a, float b = 0, float c = 0, float d = 0, float e = 0, float f = 0)
            => kind + "_" + Mathf.RoundToInt(a * 1000f) + "_" + Mathf.RoundToInt(b * 1000f) + "_" + Mathf.RoundToInt(c * 1000f)
               + "_" + Mathf.RoundToInt(d * 1000f) + "_" + Mathf.RoundToInt(e * 1000f) + "_" + Mathf.RoundToInt(f * 1000f);

        class MB
        {
            public readonly List<Vector3> v = new List<Vector3>();
            public readonly List<Vector3> n = new List<Vector3>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<int> t = new List<int>();

            /// <summary>Flat polygon (3 or 4 points) facing `outward` (any vector on the outer side).</summary>
            public void Poly(Vector3 outward, Vector3 size, params Vector3[] p)
            {
                Vector3 nn = Vector3.Cross(p[1] - p[0], p[2] - p[0]);
                if (nn.sqrMagnitude < 1e-12f && p.Length == 4) nn = Vector3.Cross(p[2] - p[0], p[3] - p[0]);
                bool flip = Vector3.Dot(nn, outward) < 0f;
                if (flip) nn = -nn;
                nn = nn.sqrMagnitude > 1e-12f ? nn.normalized : outward.normalized;
                int dom = Mathf.Abs(nn.x) > Mathf.Abs(nn.y) ? (Mathf.Abs(nn.x) > Mathf.Abs(nn.z) ? 0 : 2) : (Mathf.Abs(nn.y) > Mathf.Abs(nn.z) ? 1 : 2);
                int ua = (dom + 1) % 3, wa = (dom + 2) % 3;
                int i0 = v.Count;
                for (int i = 0; i < p.Length; i++)
                {
                    v.Add(p[i]);
                    n.Add(nn);
                    uv.Add(new Vector2(p[i][ua] / Mathf.Max(0.001f, size[ua]) + 0.5f, p[i][wa] / Mathf.Max(0.001f, size[wa]) + 0.5f));
                }
                for (int i = 1; i + 1 < p.Length; i++)
                {
                    if (flip) { t.Add(i0); t.Add(i0 + i + 1); t.Add(i0 + i); }
                    else { t.Add(i0); t.Add(i0 + i); t.Add(i0 + i + 1); }
                }
            }

            /// <summary>Smooth quad strip between two rings (normals given per ring vertex).</summary>
            public void Strip(Vector3[] a, Vector3[] b, Vector3[] na, Vector3[] nb, bool closed)
            {
                int count = a.Length;
                int i0 = v.Count;
                for (int i = 0; i < count; i++) { v.Add(a[i]); n.Add(na[i]); uv.Add(new Vector2(i / (float)count, 0)); }
                for (int i = 0; i < count; i++) { v.Add(b[i]); n.Add(nb[i]); uv.Add(new Vector2(i / (float)count, 1)); }
                int segs = closed ? count : count - 1;
                for (int i = 0; i < segs; i++)
                {
                    int j = (i + 1) % count;
                    int a0 = i0 + i, a1 = i0 + j, b0 = i0 + count + i, b1 = i0 + count + j;
                    Vector3 want = na[i] + nb[i];
                    Vector3 cr = Vector3.Cross(v[a1] - v[a0], v[b0] - v[a0]);
                    if (Vector3.Dot(cr, want) >= 0f) { t.Add(a0); t.Add(a1); t.Add(b0); t.Add(a1); t.Add(b1); t.Add(b0); }
                    else { t.Add(a0); t.Add(b0); t.Add(a1); t.Add(a1); t.Add(b0); t.Add(b1); }
                }
            }

            /// <summary>Flat fan cap.</summary>
            public void Fan(Vector3 centre, Vector3[] ring, Vector3 normal)
            {
                int i0 = v.Count;
                v.Add(centre); n.Add(normal); uv.Add(new Vector2(0.5f, 0.5f));
                for (int i = 0; i < ring.Length; i++)
                {
                    v.Add(ring[i]); n.Add(normal);
                    float a = i / (float)ring.Length * Mathf.PI * 2f;
                    uv.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
                }
                for (int i = 0; i < ring.Length; i++)
                {
                    int a0 = i0 + 1 + i, a1 = i0 + 1 + (i + 1) % ring.Length;
                    Vector3 cr = Vector3.Cross(v[a0] - v[i0], v[a1] - v[i0]);
                    if (Vector3.Dot(cr, normal) >= 0f) { t.Add(i0); t.Add(a0); t.Add(a1); }
                    else { t.Add(i0); t.Add(a1); t.Add(a0); }
                }
            }

            public Mesh Make(string name)
            {
                var m = new Mesh { name = name };
                if (v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(v);
                m.SetNormals(n);
                m.SetUVs(0, uv);
                m.SetTriangles(t, 0);
                m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>Box with chamfered edges (flat-shaded: the narrow chamfers catch highlights like cast or machined
        /// edges). Centred on the origin, size in metres. ~44 triangles.</summary>
        public static Mesh BevelBox(Vector3 size, float bevel)
        {
            size = Vector3.Max(size, Vector3.one * 0.002f);
            float b = Mathf.Clamp(bevel, 0.0004f, Mathf.Min(size.x, Mathf.Min(size.y, size.z)) * 0.45f);
            string key = Key("BB", size.x, size.y, size.z, b);
            if (meshCache.TryGetValue(key, out var cached) && cached != null) return cached;
            Vector3 h = size * 0.5f;
            var mb = new MB();
            Vector3 C(Vector3 s, int axis)
            {
                var p = new Vector3(s.x * (h.x - b), s.y * (h.y - b), s.z * (h.z - b));
                p[axis] = s[axis] * h[axis];
                return p;
            }
            for (int axis = 0; axis < 3; axis++)
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    int u = (axis + 1) % 3, w = (axis + 2) % 3;
                    Vector3 S(int su, int sw) { var s = Vector3.zero; s[axis] = sign; s[u] = su; s[w] = sw; return s; }
                    var o = Vector3.zero; o[axis] = sign;
                    mb.Poly(o, size, C(S(-1, -1), axis), C(S(1, -1), axis), C(S(1, 1), axis), C(S(-1, 1), axis));
                }
            for (int e = 0; e < 3; e++)
            {
                int a1 = (e + 1) % 3, a2 = (e + 2) % 3;
                for (int s1 = -1; s1 <= 1; s1 += 2)
                    for (int s2 = -1; s2 <= 1; s2 += 2)
                    {
                        Vector3 lo = Vector3.zero, hi = Vector3.zero;
                        lo[e] = -1; hi[e] = 1; lo[a1] = hi[a1] = s1; lo[a2] = hi[a2] = s2;
                        var o = Vector3.zero; o[a1] = s1; o[a2] = s2;
                        mb.Poly(o, size, C(lo, a1), C(hi, a1), C(hi, a2), C(lo, a2));
                    }
            }
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        var s = new Vector3(sx, sy, sz);
                        mb.Poly(s, size, C(s, 0), C(s, 1), C(s, 2));
                    }
            var m = mb.Make(key);
            meshCache[key] = m;
            return m;
        }

        /// <summary>Cylinder along Y (or Z) with chamfered rims, centred. Smooth sides, flat caps.</summary>
        public static Mesh ChamferCylinder(float radius, float height, float bevel, int segments = 18, bool alongZ = false)
        {
            float b = Mathf.Clamp(bevel, 0.0002f, Mathf.Min(radius * 0.45f, height * 0.45f));
            string key = Key(alongZ ? "CCZ" : "CC", radius, height, b, segments);
            if (meshCache.TryGetValue(key, out var cached) && cached != null) return cached;
            float hh = height * 0.5f;
            Vector3[] Ring(float r, float y)
            {
                var a = new Vector3[segments];
                for (int i = 0; i < segments; i++) { float ang = i / (float)segments * Mathf.PI * 2f; a[i] = new Vector3(Mathf.Cos(ang) * r, y, Mathf.Sin(ang) * r); }
                return a;
            }
            Vector3[] Norm(Vector3[] ring, float up)
            {
                var a = new Vector3[ring.Length];
                for (int i = 0; i < ring.Length; i++) a[i] = (new Vector3(ring[i].x, 0, ring[i].z).normalized + Vector3.up * up).normalized;
                return a;
            }
            var mb = new MB();
            var bIn = Ring(radius - b, -hh); var bOut = Ring(radius, -hh + b); var tOut = Ring(radius, hh - b); var tIn = Ring(radius - b, hh);
            mb.Fan(new Vector3(0, -hh, 0), bIn, Vector3.down);
            mb.Strip(bIn, bOut, Norm(bIn, -1f), Norm(bOut, -1f), true);
            mb.Strip(bOut, tOut, Norm(bOut, 0f), Norm(tOut, 0f), true);
            mb.Strip(tOut, tIn, Norm(tOut, 1f), Norm(tIn, 1f), true);
            mb.Fan(new Vector3(0, hh, 0), tIn, Vector3.up);
            if (alongZ)
            {
                var q = Quaternion.Euler(90, 0, 0);
                for (int i = 0; i < mb.v.Count; i++) { mb.v[i] = q * mb.v[i]; mb.n[i] = q * mb.n[i]; }
            }
            var m = mb.Make(key);
            meshCache[key] = m;
            return m;
        }

        /// <summary>Torus in the XZ plane (ring radius R, tube radius r). arc &lt; 360 makes an open ring segment.</summary>
        public static Mesh Torus(float R, float r, int segU = 24, int segV = 8, float arcDeg = 360f)
        {
            string key = Key("TO", R, r, segU, segV, arcDeg);
            if (meshCache.TryGetValue(key, out var cached) && cached != null) return cached;
            bool closed = arcDeg >= 359.9f;
            int rings = closed ? segU : segU + 1;
            var mb = new MB();
            Vector3[][] pts = new Vector3[rings][];
            Vector3[][] nrm = new Vector3[rings][];
            for (int i = 0; i < rings; i++)
            {
                float a = i / (float)segU * arcDeg * Mathf.Deg2Rad;
                Vector3 c = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                pts[i] = new Vector3[segV];
                nrm[i] = new Vector3[segV];
                for (int j = 0; j < segV; j++)
                {
                    float bAng = j / (float)segV * Mathf.PI * 2f;
                    Vector3 nn = c * Mathf.Cos(bAng) + Vector3.up * Mathf.Sin(bAng);
                    pts[i][j] = c * R + nn * r;
                    nrm[i][j] = nn;
                }
            }
            int strips = closed ? segU : segU;
            for (int i = 0; i < strips; i++)
            {
                int k = (i + 1) % rings;
                if (!closed && i + 1 >= rings) break;
                mb.Strip(pts[i], pts[k], nrm[i], nrm[k], true);
            }
            if (!closed)
            {
                Vector3 c0 = new Vector3(R, 0, 0);
                float ae = arcDeg * Mathf.Deg2Rad;
                Vector3 c1 = new Vector3(Mathf.Cos(ae), 0, Mathf.Sin(ae)) * R;
                mb.Fan(c0, pts[0], Vector3.back);
                mb.Fan(c1, pts[rings - 1], new Vector3(-Mathf.Sin(ae), 0, Mathf.Cos(ae)));
            }
            var m = mb.Make(key);
            meshCache[key] = m;
            return m;
        }

        /// <summary>Tapered block: bottom (w0, d0) at y = 0, top (w1, d1) at y = height. Pivot at the base centre.</summary>
        public static Mesh Frustum(float w0, float d0, float w1, float d1, float height)
        {
            string key = Key("FR", w0, d0, w1, d1, height);
            if (meshCache.TryGetValue(key, out var cached) && cached != null) return cached;
            var mb = new MB();
            Vector3 size = new Vector3(Mathf.Max(w0, w1), height, Mathf.Max(d0, d1));
            Vector3 B(int sx, int sz) => new Vector3(sx * w0 * 0.5f, 0, sz * d0 * 0.5f);
            Vector3 T(int sx, int sz) => new Vector3(sx * w1 * 0.5f, height, sz * d1 * 0.5f);
            Vector3 mid = new Vector3(0, height * 0.5f, 0);
            void F(params Vector3[] p) { Vector3 c = Vector3.zero; foreach (var q in p) c += q; c /= p.Length; mb.Poly(c - mid, size, p); }
            F(B(-1, -1), B(1, -1), B(1, 1), B(-1, 1));
            F(T(-1, -1), T(1, -1), T(1, 1), T(-1, 1));
            F(B(-1, -1), B(1, -1), T(1, -1), T(-1, -1));
            F(B(-1, 1), B(1, 1), T(1, 1), T(-1, 1));
            F(B(-1, -1), B(-1, 1), T(-1, 1), T(-1, -1));
            F(B(1, -1), B(1, 1), T(1, 1), T(1, -1));
            var m = mb.Make(key);
            meshCache[key] = m;
            return m;
        }

        /// <summary>Curved shell segment (part of a cylindrical housing) centred on angle 0 (+X), spanning `spanDeg`,
        /// between radii ri..ro, centred vertically.</summary>
        public static Mesh Shell(float ri, float ro, float height, float spanDeg, int segs = 6)
        {
            string key = Key("SH", ri, ro, height, spanDeg, segs);
            if (meshCache.TryGetValue(key, out var cached) && cached != null) return cached;
            var mb = new MB();
            float hh = height * 0.5f;
            int n = segs + 1;
            Vector3[] Arc(float r, float y)
            {
                var a = new Vector3[n];
                for (int i = 0; i < n; i++) { float ang = (-spanDeg * 0.5f + spanDeg * i / segs) * Mathf.Deg2Rad; a[i] = new Vector3(Mathf.Cos(ang) * r, y, Mathf.Sin(ang) * r); }
                return a;
            }
            Vector3[] Rad(Vector3[] a, float s) { var o = new Vector3[a.Length]; for (int i = 0; i < a.Length; i++) o[i] = new Vector3(a[i].x, 0, a[i].z).normalized * s; return o; }
            Vector3[] Same(int count, Vector3 d) { var o = new Vector3[count]; for (int i = 0; i < count; i++) o[i] = d; return o; }
            var ob = Arc(ro, -hh); var ot = Arc(ro, hh); var ib = Arc(ri, -hh); var it = Arc(ri, hh);
            mb.Strip(ob, ot, Rad(ob, 1f), Rad(ot, 1f), false);
            mb.Strip(ib, it, Rad(ib, -1f), Rad(it, -1f), false);
            mb.Strip(it, ot, Same(n, Vector3.up), Same(n, Vector3.up), false);
            mb.Strip(ib, ob, Same(n, Vector3.down), Same(n, Vector3.down), false);
            Vector3 sz = new Vector3(ro * 2f, height, ro * 2f);
            float a0 = -spanDeg * 0.5f * Mathf.Deg2Rad, a1 = spanDeg * 0.5f * Mathf.Deg2Rad;
            mb.Poly(new Vector3(Mathf.Sin(a0), 0, -Mathf.Cos(a0)), sz, ib[0], ob[0], ot[0], it[0]);
            mb.Poly(new Vector3(-Mathf.Sin(a1), 0, Mathf.Cos(a1)), sz, ib[n - 1], ob[n - 1], ot[n - 1], it[n - 1]);
            var m = mb.Make(key);
            meshCache[key] = m;
            return m;
        }

        /// <summary>Static tube through a polyline (pipes, cables). Points in the object's local space.</summary>
        public static Mesh TubePath(Vector3[] pts, float radius, int sides = 8)
        {
            var mb = new MB();
            var rings = new Vector3[pts.Length][];
            var norms = new Vector3[pts.Length][];
            Vector3 prevN = Vector3.zero;
            for (int i = 0; i < pts.Length; i++)
            {
                Vector3 fwd = i == 0 ? pts[1] - pts[0] : i == pts.Length - 1 ? pts[i] - pts[i - 1] : pts[i + 1] - pts[i - 1];
                fwd = fwd.sqrMagnitude > 1e-8f ? fwd.normalized : Vector3.forward;
                Vector3 side = i == 0 ? Vector3.Cross(fwd, Mathf.Abs(fwd.y) > 0.9f ? Vector3.right : Vector3.up).normalized
                                      : Vector3.Cross(fwd, Vector3.Cross(prevN, fwd)).normalized;
                if (side.sqrMagnitude < 0.5f) side = Vector3.Cross(fwd, Vector3.up).normalized;
                prevN = side;
                Vector3 up = Vector3.Cross(side, fwd);
                rings[i] = new Vector3[sides];
                norms[i] = new Vector3[sides];
                for (int j = 0; j < sides; j++)
                {
                    float a = j / (float)sides * Mathf.PI * 2f;
                    Vector3 d = side * Mathf.Cos(a) + up * Mathf.Sin(a);
                    rings[i][j] = pts[i] + d * radius;
                    norms[i][j] = d;
                }
            }
            for (int i = 0; i + 1 < pts.Length; i++) mb.Strip(rings[i], rings[i + 1], norms[i], norms[i + 1], true);
            mb.Fan(pts[0], rings[0], (pts[0] - pts[1]).normalized);
            mb.Fan(pts[pts.Length - 1], rings[pts.Length - 1], (pts[pts.Length - 1] - pts[pts.Length - 2]).normalized);
            var tube = mb.Make("Tube");
            owned.Add(tube);
            return tube;
        }

        // ================================================================ materials
        static readonly Dictionary<string, Material> matCache = new Dictionary<string, Material>();

        /// <summary>Standard-shader paint or metal with GPU instancing on (cached).</summary>
        public static Material Lit(Color c, Color emission, float smooth)
        {
            string key = "L" + c + emission + smooth;
            if (matCache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(Mats.Lit(c, emission, smooth)) { enableInstancing = true, name = "StnLit" };
            matCache[key] = m;
            return m;
        }

        public static Material Paint => Lit(new Color(0.37f, 0.40f, 0.38f), Color.black, 0.32f);          // institutional grey-green
        public static Material PaintDark => Lit(new Color(0.22f, 0.235f, 0.23f), Color.black, 0.3f);
        public static Material PaintPale => Lit(new Color(0.66f, 0.68f, 0.66f), Color.black, 0.4f);       // enamel reflectors
        public static Material Steel => Lit(new Color(0.48f, 0.49f, 0.51f), Color.black, 0.55f);
        public static Material SteelDark => Lit(new Color(0.2f, 0.205f, 0.215f), Color.black, 0.45f);
        public static Material Machined => Lit(new Color(0.64f, 0.65f, 0.67f), Color.black, 0.78f);
        public static Material Brass => Lit(new Color(0.74f, 0.56f, 0.3f), Color.black, 0.66f);
        public static Material Copper => Lit(new Color(0.76f, 0.42f, 0.25f), Color.black, 0.62f);
        public static Material Rubber => Lit(new Color(0.13f, 0.13f, 0.135f), Color.black, 0.22f);
        public static Material Ceramic => Lit(new Color(0.84f, 0.82f, 0.77f), Color.black, 0.72f);
        public static Material Wood => Lit(new Color(0.38f, 0.25f, 0.15f), Color.black, 0.42f);
        public static Material Bakelite => Lit(new Color(0.16f, 0.13f, 0.11f), Color.black, 0.7f);
        public static Material Fabric => Lit(new Color(0.27f, 0.29f, 0.31f), Color.black, 0.12f);
        public static Material Manila => Lit(new Color(0.74f, 0.64f, 0.44f), Color.black, 0.2f);
        public static Material HazardPaint => Lit(new Color(0.86f, 0.6f, 0.2f), Color.black, 0.45f);

        /// <summary>Lit lens or dome whose emission is driven per renderer (MaterialPropertyBlock _EmissionColor).</summary>
        public static Material Lens(Color c) => Lit(c * 0.6f, c * 0.2f, 0.85f);

        static Texture2D[] docTex;
        /// <summary>Printed documents (memo, form, chart): off-white paper, type lines, a red stamp. Procedural.</summary>
        public static Material Paper(int variant)
        {
            variant = Mathf.Abs(variant) % 3;
            string key = "PAPER" + variant;
            if (matCache.TryGetValue(key, out var m) && m != null) return m;
            if (docTex == null) docTex = new Texture2D[3];
            if (docTex[variant] == null) docTex[variant] = MakeDoc(variant);
            m = new Material(Mats.Lit(new Color(0.92f, 0.9f, 0.84f), new Color(0.05f, 0.05f, 0.048f), 0.12f)) { enableInstancing = true, name = "Paper" };
            m.SetTexture("_MainTex", docTex[variant]);
            m.SetTexture("_BaseMap", docTex[variant]);
            matCache[key] = m;
            return m;
        }

        static Texture2D MakeDoc(int variant)
        {
            const int w = 96, h = 128;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "Doc" + variant };
            var px = new Color[w * h];
            var rnd = new System.Random(91 + variant * 17);
            Color paper = new Color(0.95f, 0.93f, 0.87f), ink = new Color(0.32f, 0.32f, 0.34f), red = new Color(0.78f, 0.2f, 0.16f);
            for (int i = 0; i < px.Length; i++)
            {
                float g = 0.97f + (float)rnd.NextDouble() * 0.03f;
                px[i] = paper * g;
            }
            void Rect(int x0, int y0, int x1, int y1, Color c, float a)
            {
                for (int y = Mathf.Max(0, y0); y < Mathf.Min(h, y1); y++)
                    for (int x = Mathf.Max(0, x0); x < Mathf.Min(w, x1); x++)
                        px[y * w + x] = Color.Lerp(px[y * w + x], c, a);
            }
            // header block and rule
            Rect(8, h - 16, 52, h - 10, ink, 0.85f);
            Rect(8, h - 20, w - 8, h - 19, ink, 0.6f);
            if (variant == 2)
            {
                // chart: axes, gridlines and a jagged trace
                Rect(12, 40, 13, 100, ink, 0.8f); Rect(12, 40, 84, 41, ink, 0.8f);
                for (int gx = 20; gx < 84; gx += 8) Rect(gx, 41, gx + 1, 100, ink, 0.15f);
                int py = 60;
                for (int x = 13; x < 84; x++) { py = Mathf.Clamp(py + rnd.Next(-3, 4), 44, 96); Rect(x, py, x + 1, py + 2, red, 0.85f); }
            }
            else
            {
                for (int line = 0; line < 13; line++)
                {
                    int y = h - 30 - line * 6;
                    int x = 8;
                    int end = w - 8 - (line % 4 == 3 ? rnd.Next(20, 40) : 0);
                    while (x < end)
                    {
                        int word = rnd.Next(3, 10);
                        Rect(x, y, Mathf.Min(x + word, end), y + 2, ink, 0.55f + (float)rnd.NextDouble() * 0.2f);
                        x += word + 2;
                    }
                }
                if (variant == 1)
                    for (int bx = 0; bx < 3; bx++) { Rect(8 + bx * 28, 18, 30 + bx * 28, 19, ink, 0.6f); Rect(8 + bx * 28, 30, 30 + bx * 28, 31, ink, 0.6f); }
            }
            // rubber stamp: a red ring with a bar
            int cx = w - 26, cy = 24, r0 = 13;
            for (int y = cy - r0 - 1; y <= cy + r0 + 1; y++)
                for (int x = cx - r0 - 1; x <= cx + r0 + 1; x++)
                {
                    if (x < 0 || y < 0 || x >= w || y >= h) continue;
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    float a = Mathf.Clamp01(1.4f - Mathf.Abs(d - r0 + 1.2f)) * 0.75f;
                    if (Mathf.Abs(y - cy) < 3 && Mathf.Abs(x - cx) < r0 - 2) a = Mathf.Max(a, 0.65f);
                    if (a > 0) px[y * w + x] = Color.Lerp(px[y * w + x], red, a * (0.7f + 0.3f * (float)rnd.NextDouble()));
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        static Texture2D glassTex;
        /// <summary>Additive glass: faint tint plus two soft diagonal reflection bands (reads as a pane on the glasses).</summary>
        public static Material Glass(Color tint)
        {
            string key = "GLASS" + tint;
            if (matCache.TryGetValue(key, out var m) && m != null) return m;
            if (glassTex == null)
            {
                const int n = 64;
                glassTex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "GlassStreak" };
                var px = new Color[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float u = x / (float)(n - 1), v = y / (float)(n - 1);
                        float d = u + v;
                        float band = Mathf.Exp(-(d - 0.7f) * (d - 0.7f) / 0.004f) * 0.9f + Mathf.Exp(-(d - 0.86f) * (d - 0.86f) / 0.0015f) * 0.5f;
                        float edge = Mathf.Clamp01(1f - Mathf.Min(Mathf.Min(u, 1 - u), Mathf.Min(v, 1 - v)) * 14f) * 0.35f;
                        float a = Mathf.Clamp01(0.22f + band + edge);
                        px[y * n + x] = new Color(a, a, a, a);
                    }
                glassTex.SetPixels(px);
                glassTex.Apply(true);
            }
            m = new Material(Mats.Additive(tint)) { name = "Glass" };
            m.SetTexture("_MainTex", glassTex);
            m.SetTexture("_BaseMap", glassTex);
            matCache[key] = m;
            return m;
        }

        // ================================================================ builders
        public static Transform Group(string name, Transform parent, Vector3 localPos, float yaw = 0f)
        {
            var g = new GameObject(name).transform;
            g.SetParent(parent, false);
            g.localPosition = localPos;
            g.localRotation = Quaternion.Euler(0, yaw, 0);
            return g;
        }

        /// <summary>Bevelled box at real size (scale 1).</summary>
        public static GameObject Bev(string name, Material m, Transform parent, Vector3 pos, Vector3 size, float bevel = 0.015f,
            Quaternion? rot = null, bool collider = false)
            => Build.Shape(name, BevelBox(size, bevel), m, parent, pos, Vector3.one, rot, collider);

        /// <summary>Chamfered cylinder at real size: radius, height (along local Y unless alongZ).</summary>
        public static GameObject Cyl(string name, Material m, Transform parent, Vector3 pos, float radius, float height, float bevel = 0.004f,
            Quaternion? rot = null, int segments = 16, bool alongZ = false)
            => Build.Shape(name, ChamferCylinder(radius, height, bevel, segments, alongZ), m, parent, pos, Vector3.one, rot);

        public static GameObject Ring(string name, Material m, Transform parent, Vector3 pos, float R, float r, Quaternion? rot = null,
            int segU = 24, int segV = 8, float arc = 360f)
            => Build.Shape(name, Torus(R, r, segU, segV, arc), m, parent, pos, Vector3.one, rot);

        /// <summary>Straight pipe from a to b (parent space).</summary>
        public static GameObject Pipe(string name, Material m, Transform parent, Vector3 a, Vector3 b, float radius, int segments = 10)
        {
            Vector3 d = b - a;
            var rot = Quaternion.FromToRotation(Vector3.up, d.sqrMagnitude > 1e-8f ? d.normalized : Vector3.up);
            return Build.Shape(name, ChamferCylinder(radius, d.magnitude, radius * 0.12f, segments), m, parent, (a + b) * 0.5f, Vector3.one, rot);
        }

        /// <summary>Soft round glow (fake bloom) that faces the eyes.</summary>
        public static MeshRenderer Halo(string name, Transform parent, Vector3 pos, Color c, float size)
        {
            var go = Build.Shape(name, Meshes.QuadMesh, Mats.Soft(c), parent, pos, Vector3.one * size);
            go.AddComponent<Billboard>();
            return go.GetComponent<MeshRenderer>();
        }

        /// <summary>Soft glow lying flat on a surface (light pooling on polished concrete, spill on a desk).</summary>
        public static MeshRenderer Pool(string name, Transform parent, Vector3 pos, Color c, Vector2 size, float yaw = 0f)
        {
            var go = Build.Shape(name, Meshes.QuadMesh, Mats.Soft(c), parent, pos, new Vector3(size.x, size.y, 1f), Quaternion.Euler(90, yaw, 0));
            return go.GetComponent<MeshRenderer>();
        }

        static Font font;
        public static TextMesh Text(string name, Transform parent, Vector3 pos, Quaternion rot, string text, float charSize, Color c,
            TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            var tm = new GameObject(name).AddComponent<TextMesh>();
            tm.transform.SetParent(parent, false);
            tm.transform.localPosition = pos;
            tm.transform.localRotation = rot;
            tm.text = text;
            tm.fontSize = 64;
            tm.characterSize = charSize;
            tm.anchor = anchor;
            tm.alignment = TextAlignment.Left;
            tm.color = c;
            if (font == null)
            {
#if UNITY_2022_2_OR_NEWER
                font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
                font = Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
            }
            if (font != null) { tm.font = font; tm.GetComponent<MeshRenderer>().sharedMaterial = font.material; }
            return tm;
        }

        /// <summary>
        /// Merge every static mesh under `group` into one mesh per material (one draw call each), parented to the group
        /// so it still folds and shakes with it. Objects that carry colliders keep them (renderer removed); billboards and
        /// non-readable meshes are left alone.
        /// </summary>
        public static void Bake(Transform group)
        {
            var byMat = new Dictionary<Material, List<CombineInstance>>();
            var counts = new Dictionary<Material, int>();
            var done = new List<MeshFilter>();
            Matrix4x4 inv = group.worldToLocalMatrix;
            foreach (var mf in group.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.transform == group || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || mr.sharedMaterial == null || mf.GetComponent<Billboard>() != null) continue;
                var mat = mr.sharedMaterial;
                if (!byMat.TryGetValue(mat, out var list)) { list = new List<CombineInstance>(); byMat[mat] = list; counts[mat] = 0; }
                int vc = mf.sharedMesh.vertexCount;
                if (counts[mat] + vc > 60000) { Emit(group, mat, list); list.Clear(); counts[mat] = 0; }
                list.Add(new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = 0, transform = inv * mf.transform.localToWorldMatrix });
                counts[mat] += vc;
                done.Add(mf);
            }
            foreach (var kv in byMat) if (kv.Value.Count > 0) Emit(group, kv.Key, kv.Value);
            foreach (var mf in done)
            {
                if (mf == null) continue;
                var go = mf.gameObject;
                if (go.GetComponentInChildren<Collider>(true) != null || go.transform.childCount > 0)
                {
                    Object.Destroy(go.GetComponent<MeshRenderer>());
                    Object.Destroy(mf);
                }
                else Object.Destroy(go);
            }
        }

        static readonly List<Mesh> owned = new List<Mesh>();

        /// <summary>Frees every baked and one-off mesh the kit created (called when the station is torn down).</summary>
        public static void ReleaseMeshes()
        {
            foreach (var m in owned) if (m != null) Object.Destroy(m);
            owned.Clear();
        }

        static void Emit(Transform group, Material mat, List<CombineInstance> list)
        {
            var mesh = new Mesh { name = group.name + "_baked" };
            owned.Add(mesh);
            int total = 0;
            foreach (var ci in list) total += ci.mesh.vertexCount;
            if (total > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.CombineMeshes(list.ToArray(), true, true, false);
            mesh.RecalculateBounds();
            var go = new GameObject("Baked");
            go.transform.SetParent(group, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        // ================================================================ per-renderer colour (MaterialPropertyBlock)
        static MaterialPropertyBlock mpb;
        /// <summary>Drive a renderer's glow without new materials: sets the colour on every property the game's
        /// shaders read (_Color, _BaseColor, _TintColor for additive, _EmissionColor for lit lenses).</summary>
        public static void Tint(Renderer r, Color c, bool emission = false)
        {
            if (r == null) return;
            if (mpb == null) mpb = new MaterialPropertyBlock();
            mpb.Clear();
            if (emission) mpb.SetColor("_EmissionColor", c);
            else
            {
                mpb.SetColor("_Color", c);
                mpb.SetColor("_BaseColor", c);
                mpb.SetColor("_TintColor", c * 0.5f);
            }
            r.SetPropertyBlock(mpb);
        }

        /// <summary>Volumetric shaft brightness (Resonance/Shaft _Intensity; additive fallback via _TintColor).</summary>
        public static void ShaftLevel(Renderer r, Color c, float intensity)
        {
            if (r == null) return;
            if (mpb == null) mpb = new MaterialPropertyBlock();
            mpb.Clear();
            mpb.SetFloat("_Intensity", intensity);
            mpb.SetColor("_Color", c);
            mpb.SetColor("_TintColor", c * intensity * 0.125f);
            r.SetPropertyBlock(mpb);
            bool on = intensity > 0.004f;
            if (r.enabled != on) r.enabled = on;
        }

        // ================================================================ audio
        static AudioClip klaxon, hum, beep;
        const int Rate = 22050;

        /// <summary>Two-tone containment klaxon, 1.2 s seamless loop.</summary>
        public static AudioClip Klaxon
        {
            get
            {
                if (klaxon != null) return klaxon;
                int n = (int)(Rate * 1.2f);
                var d = new float[n];
                double ph = 0;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)Rate;
                    bool hi = t < 0.6f;
                    float f = hi ? 660f : 494f;
                    float local = hi ? t : t - 0.6f;
                    float env = Mathf.Clamp01(local / 0.012f) * Mathf.Clamp01((0.6f - local) / 0.03f);
                    ph += 2.0 * System.Math.PI * f / Rate;
                    float s = (float)System.Math.Tanh(2.4 * System.Math.Sin(ph)) * 0.55f + (float)System.Math.Sin(ph * 2.0) * 0.15f
                              + (float)System.Math.Sin(ph * 3.0 + 0.4) * 0.08f;
                    float trem = 0.85f + 0.15f * Mathf.Sin(t * Mathf.PI * 2f * 18f);
                    d[i] = s * env * trem * 0.7f;
                }
                klaxon = AudioClip.Create("stn_klaxon", n, 1, Rate, false);
                klaxon.SetData(d, 0);
                return klaxon;
            }
        }

        /// <summary>Mains hum of the fluorescent banks (50 Hz and harmonics), 1 s seamless loop.</summary>
        public static AudioClip Hum
        {
            get
            {
                if (hum != null) return hum;
                int n = Rate;
                var d = new float[n];
                for (int i = 0; i < n; i++)
                {
                    // every component completes whole cycles in the 1 s loop, so it repeats without a click
                    float t = i / (float)Rate;
                    float s = Mathf.Sin(t * Mathf.PI * 2f * 50f) * 0.35f + Mathf.Sin(t * Mathf.PI * 2f * 100f) * 0.5f
                              + Mathf.Sin(t * Mathf.PI * 2f * 150f) * 0.18f + Mathf.Sin(t * Mathf.PI * 2f * 200f) * 0.1f
                              + Mathf.Sin(t * Mathf.PI * 2f * 350f + 0.7f) * 0.04f;
                    float am = 0.85f + 0.15f * Mathf.Sin(t * Mathf.PI * 2f * 3f);
                    d[i] = s * am * 0.36f;
                }
                hum = AudioClip.Create("stn_hum", n, 1, Rate, false);
                hum.SetData(d, 0);
                return hum;
            }
        }

        /// <summary>Short warning blip (generator critical).</summary>
        public static AudioClip Beep
        {
            get
            {
                if (beep != null) return beep;
                int n = (int)(Rate * 0.16f);
                var d = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)Rate;
                    float env = Mathf.Clamp01(t / 0.004f) * Mathf.Clamp01((0.16f - t) / 0.05f);
                    d[i] = (Mathf.Sin(t * Mathf.PI * 2f * 1046f) * 0.6f + Mathf.Sin(t * Mathf.PI * 2f * 2092f) * 0.15f) * env * 0.6f;
                }
                beep = AudioClip.Create("stn_beep", n, 1, Rate, false);
                beep.SetData(d, 0);
                return beep;
            }
        }

        /// <summary>Looping 3D source on a transform (klaxon, hum, drones).</summary>
        public static AudioSource LoopSource(Transform parent, Vector3 localPos, AudioClip clip, float vol, float spatial = 0.85f, float minDist = 1.5f)
        {
            var go = new GameObject("Loop_" + (clip != null ? clip.name : "none"));
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var a = go.AddComponent<AudioSource>();
            a.clip = clip;
            a.loop = true;
            a.volume = vol;
            a.spatialBlend = spatial;
            a.rolloffMode = AudioRolloffMode.Logarithmic;
            a.minDistance = minDist;
            a.maxDistance = 40f;
            a.dopplerLevel = 0f;
            a.playOnAwake = false;
            if (clip != null) a.Play();
            return a;
        }

        static readonly List<AudioSource> oneShots = new List<AudioSource>();
        static Transform oneShotRoot;
        /// <summary>One-shot of any clip (procedural, or a named Resources/Audio clip) with pitch control.</summary>
        public static void OneShot(AudioClip clip, Vector3 pos, float vol, float pitch = 1f)
        {
            if (clip == null) return;
            if (oneShotRoot == null)
            {
                oneShotRoot = new GameObject("StnOneShots").transform;
                Object.DontDestroyOnLoad(oneShotRoot.gameObject);
                oneShots.Clear();
            }
            AudioSource src = null;
            foreach (var s in oneShots) if (s != null && !s.isPlaying) { src = s; break; }
            if (src == null)
            {
                if (oneShots.Count >= 8) src = oneShots[Random.Range(0, oneShots.Count)];
                else
                {
                    var go = new GameObject("Src");
                    go.transform.SetParent(oneShotRoot, false);
                    src = go.AddComponent<AudioSource>();
                    src.playOnAwake = false;
                    src.spatialBlend = 0.85f;
                    src.rolloffMode = AudioRolloffMode.Logarithmic;
                    src.minDistance = 1.2f;
                    src.maxDistance = 40f;
                    src.dopplerLevel = 0f;
                    oneShots.Add(src);
                }
            }
            src.transform.position = pos;
            src.clip = clip;
            src.volume = Mathf.Clamp01(vol);
            src.pitch = pitch * Random.Range(0.95f, 1.05f);
            src.Play();
        }

        public static void OneShot(string clipName, Vector3 pos, float vol, float pitch = 1f) => OneShot(Sfx.Clip(clipName), pos, vol, pitch);

        // ================================================================ maths
        public static float EaseOutBack(float k, float overshoot = 1.4f)
        {
            float c3 = overshoot + 1f, x = k - 1f;
            return 1f + c3 * x * x * x + overshoot * x * x;
        }

        public static float Smooth(float k) => k * k * (3f - 2f * k);
    }
}
