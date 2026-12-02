using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Resonance
{
    /// <summary>
    /// Level 1 construction kit: procedural meshes with real bevels (chamfered boxes catch a specular edge the way
    /// machined steel does), tubes for cables and conduits, tori for collars and valve wheels, a shared material set,
    /// MaterialPropertyBlock helpers so per-object glow can animate without touching the cached Mats materials, and
    /// <see cref="MeshBatch"/>, which merges static parts into one mesh per material so the tunnel stays a few dozen
    /// draw calls on the Beam Pro.
    /// </summary>
    public static class TunnelKit
    {
        // ---------------------------------------------------------------- materials
        public static Material Steel => Mats.Lit(new Color(0.36f, 0.37f, 0.39f), Color.black, 0.62f);
        public static Material SteelDark => Mats.Lit(new Color(0.15f, 0.155f, 0.165f), Color.black, 0.5f);
        public static Material SteelWorn => Mats.Lit(new Color(0.30f, 0.29f, 0.27f), Color.black, 0.42f);
        public static Material Rust => Mats.Lit(new Color(0.34f, 0.19f, 0.10f), Color.black, 0.28f);
        public static Material Paint => Mats.Lit(new Color(0.58f, 0.44f, 0.16f), Color.black, 0.35f);       // faded safety yellow
        public static Material PaintBlue => Mats.Lit(new Color(0.16f, 0.25f, 0.33f), Color.black, 0.4f);
        public static Material Rubber => Mats.Lit(new Color(0.07f, 0.07f, 0.075f), Color.black, 0.2f);
        public static Material Copper => Mats.Lit(new Color(0.55f, 0.32f, 0.2f), Color.black, 0.7f);
        public static Material Concrete => Mats.Stone(new Color(0.27f, 0.27f, 0.28f), Color.black, Surface.Concrete, 0.2f);
        /// <summary>Glossy lens / glass whose glow is driven per renderer through _EmissionColor.</summary>
        public static Material Lens(Color c) => Mats.Lit(c * 0.35f, c * 0.6f, 0.92f);

        // ---------------------------------------------------------------- property blocks
        static MaterialPropertyBlock mpb;
        public static void SetColor(Renderer r, string prop, Color c)
        {
            if (r == null) return;
            if (mpb == null) mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            mpb.SetColor(prop, c);
            r.SetPropertyBlock(mpb);
        }
        public static void SetFloat(Renderer r, string prop, float f)
        {
            if (r == null) return;
            if (mpb == null) mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            mpb.SetFloat(prop, f);
            r.SetPropertyBlock(mpb);
        }
        /// <summary>Tint an additive renderer (legacy particle shader halves _TintColor).</summary>
        public static void Additive(Renderer r, Color c)
        {
            if (r == null) return;
            if (mpb == null) mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            mpb.SetColor("_TintColor", c * 0.5f);
            mpb.SetColor("_BaseColor", c);
            r.SetPropertyBlock(mpb);
        }
        /// <summary>Emission of a Standard material created with non-zero emission (keyword on).</summary>
        public static void Emit(Renderer r, Color c) => SetColor(r, "_EmissionColor", c);
        /// <summary>Unlit/Color glow.</summary>
        public static void GlowColor(Renderer r, Color c) => SetColor(r, "_Color", c);

        // ---------------------------------------------------------------- scene helpers
        public static MeshRenderer Part(string name, Mesh mesh, Material mat, Transform parent, Vector3 pos, Quaternion? rot = null, Vector3? scale = null)
            => Build.Shape(name, mesh, mat, parent, pos, scale ?? Vector3.one, rot).GetComponent<MeshRenderer>();

        /// <summary>Soft additive glow sprite (fake bloom), facing the eyes.</summary>
        public static MeshRenderer Glow(string name, Transform parent, Vector3 pos, Color c, float size)
            => Fixtures.Flare(name, parent, pos, c, size).GetComponent<MeshRenderer>();

        public static Light PointLight(string name, Transform parent, Vector3 pos, Color c, float range, float intensity)
        {
            var l = new GameObject(name).AddComponent<Light>();
            l.transform.SetParent(parent, false);
            l.transform.localPosition = pos;
            l.type = LightType.Point; l.color = c; l.range = range; l.intensity = intensity; l.shadows = LightShadows.None;
            return l;
        }

        // ---------------------------------------------------------------- meshes
        static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();

        class MB
        {
            public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<int> t = new List<int>();
            public int V(Vector3 p, Vector3 nn, Vector2 u) { v.Add(p); n.Add(nn); uv.Add(u); return v.Count - 1; }
            public void Tri(int a, int b, int c, Vector3 outward)
            {
                if (Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), outward) < 0) { t.Add(a); t.Add(c); t.Add(b); }
                else { t.Add(a); t.Add(b); t.Add(c); }
            }
            public void Quad(int a, int b, int c, int d, Vector3 outward) { Tri(a, b, c, outward); Tri(a, c, d, outward); }
            /// <summary>Flat convex polygon (points in loop order), flat normal facing `outward`.</summary>
            public void Face(Vector3[] p, Vector3 outward)
            {
                Vector3 nn = Vector3.Cross(p[1] - p[0], p[2] - p[0]).normalized;
                if (Vector3.Dot(nn, outward) < 0) nn = -nn;
                int i0 = v.Count;
                Vector3 ax = (p[1] - p[0]).normalized, ay = Vector3.Cross(nn, ax);
                foreach (var q in p) V(q, nn, new Vector2(Vector3.Dot(q, ax), Vector3.Dot(q, ay)));
                for (int i = 1; i < p.Length - 1; i++) Tri(i0, i0 + i, i0 + i + 1, nn);
            }
            public Mesh Make(string name)
            {
                var m = new Mesh { name = name };
                if (v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
                m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>Unit cube (no tangents, so it batches with the other kit meshes).</summary>
        public static Mesh Cube => Bevel(Vector3.one, 0f);

        /// <summary>Box of `size` metres with chamfered edges and corners (26 flat faces, 44 triangles).</summary>
        public static Mesh Bevel(Vector3 size, float bevel)
        {
            string key = "BV" + size.x.ToString("F3") + "," + size.y.ToString("F3") + "," + size.z.ToString("F3") + "," + bevel.ToString("F3");
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            Vector3 h = size * 0.5f;
            float b = Mathf.Clamp(bevel, 0f, Mathf.Min(h.x, Mathf.Min(h.y, h.z)) * 0.9f);
            var mb = new MB();
            if (b <= 0.0001f)
            {
                for (int a = 0; a < 3; a++)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        int a1 = (a + 1) % 3, a2 = (a + 2) % 3;
                        var pts = new Vector3[4];
                        for (int k = 0; k < 4; k++)
                        {
                            var q = Vector3.zero;
                            q[a] = s * h[a];
                            q[a1] = (k == 0 || k == 3 ? -1 : 1) * h[a1];
                            q[a2] = (k < 2 ? -1 : 1) * h[a2];
                            pts[k] = q;
                        }
                        var o = Vector3.zero; o[a] = s;
                        mb.Face(pts, o);
                    }
                m = mb.Make("KitBox");
                cache[key] = m;
                return m;
            }
            Vector3 hi = h - Vector3.one * b;
            // main faces
            for (int a = 0; a < 3; a++)
                for (int s = -1; s <= 1; s += 2)
                {
                    int a1 = (a + 1) % 3, a2 = (a + 2) % 3;
                    var pts = new Vector3[4];
                    for (int k = 0; k < 4; k++)
                    {
                        var q = Vector3.zero;
                        q[a] = s * h[a];
                        q[a1] = (k == 0 || k == 3 ? -1 : 1) * hi[a1];
                        q[a2] = (k < 2 ? -1 : 1) * hi[a2];
                        pts[k] = q;
                    }
                    var o = Vector3.zero; o[a] = s;
                    mb.Face(pts, o);
                }
            // edge strips
            for (int a = 0; a < 3; a++)
            {
                int c = (a + 1) % 3, d = (a + 2) % 3;
                for (int sa = -1; sa <= 1; sa += 2)
                    for (int sc = -1; sc <= 1; sc += 2)
                    {
                        Vector3 P(float fa, float fc, float fd) { var q = Vector3.zero; q[a] = fa; q[c] = fc; q[d] = fd; return q; }
                        var pts = new[]
                        {
                            P(sa * h[a], sc * hi[c], -hi[d]), P(sa * h[a], sc * hi[c], hi[d]),
                            P(sa * hi[a], sc * h[c], hi[d]), P(sa * hi[a], sc * h[c], -hi[d])
                        };
                        var o = Vector3.zero; o[a] = sa; o[c] = sc;
                        mb.Face(pts, o);
                    }
            }
            // corners
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        var pts = new[]
                        {
                            new Vector3(sx * h.x, sy * hi.y, sz * hi.z), new Vector3(sx * hi.x, sy * h.y, sz * hi.z), new Vector3(sx * hi.x, sy * hi.y, sz * h.z)
                        };
                        mb.Face(pts, new Vector3(sx, sy, sz));
                    }
            m = mb.Make("KitBevel");
            cache[key] = m;
            return m;
        }

        /// <summary>Unit cylinder along Y (diameter 1, height 1, centred), smooth sides, flat caps.</summary>
        public static Mesh Cyl(int sides = 12, bool caps = true)
        {
            string key = "CY" + sides + caps;
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            var mb = new MB();
            int[] bot = new int[sides + 1], top = new int[sides + 1];
            for (int i = 0; i <= sides; i++)
            {
                float a = i / (float)sides * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                bot[i] = mb.V(dir * 0.5f + Vector3.down * 0.5f, dir, new Vector2(i / (float)sides, 0));
                top[i] = mb.V(dir * 0.5f + Vector3.up * 0.5f, dir, new Vector2(i / (float)sides, 1));
            }
            for (int i = 0; i < sides; i++)
            {
                float a = (i + 0.5f) / sides * Mathf.PI * 2f;
                mb.Quad(bot[i], bot[i + 1], top[i + 1], top[i], new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)));
            }
            if (caps)
                for (int s = -1; s <= 1; s += 2)
                {
                    var pts = new Vector3[sides];
                    for (int i = 0; i < sides; i++)
                    {
                        float a = i / (float)sides * Mathf.PI * 2f;
                        pts[i] = new Vector3(Mathf.Cos(a) * 0.5f, s * 0.5f, Mathf.Sin(a) * 0.5f);
                    }
                    mb.Face(pts, Vector3.up * s);
                }
            m = mb.Make("KitCyl");
            cache[key] = m;
            return m;
        }

        /// <summary>Torus in the local XY plane (axis = local Z): collars, flanges, valve wheels, reactor rings.</summary>
        public static Mesh Ring(float major, float minor, int segs = 24, int sides = 8)
        {
            string key = "RG" + major.ToString("F3") + "," + minor.ToString("F3") + "," + segs + "," + sides;
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            var mb = new MB();
            var idx = new int[segs + 1, sides + 1];
            for (int i = 0; i <= segs; i++)
            {
                float u = i / (float)segs * Mathf.PI * 2f;
                var c = new Vector3(Mathf.Cos(u), Mathf.Sin(u), 0);
                for (int j = 0; j <= sides; j++)
                {
                    float w = j / (float)sides * Mathf.PI * 2f;
                    var nn = c * Mathf.Cos(w) + Vector3.forward * Mathf.Sin(w);
                    idx[i, j] = mb.V(c * major + nn * minor, nn, new Vector2(i / (float)segs, j / (float)sides));
                }
            }
            for (int i = 0; i < segs; i++)
                for (int j = 0; j < sides; j++)
                {
                    Vector3 o = mb.n[idx[i, j]] + mb.n[idx[i + 1, j + 1]];
                    mb.Quad(idx[i, j], idx[i + 1, j], idx[i + 1, j + 1], idx[i, j + 1], o);
                }
            m = mb.Make("KitRing");
            cache[key] = m;
            return m;
        }

        /// <summary>Tube along a path (cables, conduits, hoses). Unique mesh, in the path's space.</summary>
        public static Mesh Tube(IList<Vector3> path, float radius, int sides = 6)
        {
            var mb = new MB();
            int n = path.Count;
            var rings = new int[n, sides + 1];
            Vector3 prevUp = Vector3.up;
            for (int i = 0; i < n; i++)
            {
                Vector3 tan = (path[Mathf.Min(n - 1, i + 1)] - path[Mathf.Max(0, i - 1)]).normalized;
                if (tan.sqrMagnitude < 1e-6f) tan = Vector3.forward;
                Vector3 side = Vector3.Cross(prevUp, tan);
                if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(Vector3.right, tan);
                side.Normalize();
                Vector3 up = Vector3.Cross(tan, side).normalized;
                prevUp = up;
                for (int j = 0; j <= sides; j++)
                {
                    float a = j / (float)sides * Mathf.PI * 2f;
                    Vector3 nn = side * Mathf.Cos(a) + up * Mathf.Sin(a);
                    rings[i, j] = mb.V(path[i] + nn * radius, nn, new Vector2(j / (float)sides, i));
                }
            }
            for (int i = 0; i < n - 1; i++)
                for (int j = 0; j < sides; j++)
                    mb.Quad(rings[i, j], rings[i + 1, j], rings[i + 1, j + 1], rings[i, j + 1], mb.n[rings[i, j]] + mb.n[rings[i + 1, j + 1]]);
            return mb.Make("KitTube");
        }

        /// <summary>Hanging cable between two points: a catenary-ish sag.</summary>
        public static Vector3[] Sag(Vector3 a, Vector3 b, float sag, int segs = 8)
        {
            var p = new Vector3[segs + 1];
            for (int i = 0; i <= segs; i++)
            {
                float k = i / (float)segs;
                p[i] = Vector3.Lerp(a, b, k) + Vector3.down * sag * 4f * k * (1f - k);
            }
            return p;
        }
    }

    /// <summary>
    /// Collects static parts and merges them into one mesh per material (and vertex layout) under a chunk object.
    /// Positions are in the chunk parent's space (the environment root), so callers don't think about chunks.
    /// </summary>
    public class MeshBatch
    {
        public readonly Transform chunk;
        readonly Dictionary<(Material, int), List<CombineInstance>> parts = new Dictionary<(Material, int), List<CombineInstance>>();
        readonly Dictionary<(Material, int), int> verts = new Dictionary<(Material, int), int>();

        public MeshBatch(string name, Transform parent, Vector3 origin)
        {
            chunk = new GameObject(name).transform;
            chunk.SetParent(parent, false);
            chunk.localPosition = origin;
        }

        static int Layout(Mesh m)
        {
            int f = 0;
            if (m.HasVertexAttribute(VertexAttribute.TexCoord0)) f |= 1;
            if (m.HasVertexAttribute(VertexAttribute.Tangent)) f |= 2;
            if (m.HasVertexAttribute(VertexAttribute.Color)) f |= 4;
            if (m.HasVertexAttribute(VertexAttribute.TexCoord1)) f |= 8;
            return f;
        }

        /// <summary>Add a part; pos/rot/scale in the parent (environment root) space.</summary>
        public void Add(Mesh mesh, Material mat, Vector3 pos, Quaternion rot, Vector3 scale)
            => AddMatrix(mesh, mat, Matrix4x4.TRS(pos - chunk.localPosition, rot, scale));

        public void Add(Mesh mesh, Material mat, Vector3 pos, Vector3 scale) => Add(mesh, mat, pos, Quaternion.identity, scale);
        public void Add(Mesh mesh, Material mat, Vector3 pos) => Add(mesh, mat, pos, Quaternion.identity, Vector3.one);

        public void AddMatrix(Mesh mesh, Material mat, Matrix4x4 chunkLocal)
        {
            if (mesh == null || mat == null) return;
            var key = (mat, Layout(mesh));
            if (!parts.TryGetValue(key, out var list)) { list = new List<CombineInstance>(); parts[key] = list; verts[key] = 0; }
            list.Add(new CombineInstance { mesh = mesh, subMeshIndex = 0, transform = chunkLocal });
            verts[key] += mesh.vertexCount;
        }

        /// <summary>Fold the static parts of an existing hierarchy (e.g. a Fixtures lamp) into the batch and destroy them.
        /// Only plain mesh objects are taken; anything with behaviour, lights or other renderers is left alone.</summary>
        public void Harvest(Transform under, params Renderer[] keep)
        {
            var list = new List<MeshRenderer>(under.GetComponentsInChildren<MeshRenderer>());
            foreach (var r in list)
            {
                if (r == null || System.Array.IndexOf(keep, r) >= 0) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || r.transform.childCount > 0) continue;
                if (r.GetComponents<Component>().Length != 3) continue;     // Transform, MeshFilter, MeshRenderer only
                AddMatrix(mf.sharedMesh, r.sharedMaterial, chunk.worldToLocalMatrix * r.transform.localToWorldMatrix);
                Object.Destroy(r.gameObject);
            }
        }

        /// <summary>Like Harvest, but only the direct children of `parent` (moving sub-assemblies are left alone).</summary>
        public void HarvestDirect(Transform parent, params Renderer[] keep)
        {
            var list = new List<MeshRenderer>();
            for (int i = 0; i < parent.childCount; i++)
            {
                var r = parent.GetChild(i).GetComponent<MeshRenderer>();
                if (r != null) list.Add(r);
            }
            foreach (var r in list)
            {
                if (r == null || System.Array.IndexOf(keep, r) >= 0) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || r.transform.childCount > 0) continue;
                if (r.GetComponents<Component>().Length != 3) continue;
                AddMatrix(mf.sharedMesh, r.sharedMaterial, chunk.worldToLocalMatrix * r.transform.localToWorldMatrix);
                Object.Destroy(r.gameObject);
            }
        }

        /// <summary>Merge the plain static parts directly under `parent` into one mesh per material (kept renderers and
        /// anything with behaviour stay separate). The merged mesh is a child of `parent`, so it moves with it.</summary>
        public static void Freeze(Transform parent, params Renderer[] keep)
        {
            if (parent == null) return;
            var mb = new MeshBatch("Merged", parent, Vector3.zero);
            mb.HarvestDirect(parent, keep);
            mb.Finish();
        }

        public void Finish()
        {
            foreach (var kv in parts)
            {
                var m = new Mesh { name = chunk.name + "_" + kv.Key.Item1.name };
                if (verts[kv.Key] > 65000) m.indexFormat = IndexFormat.UInt32;
                m.CombineMeshes(kv.Value.ToArray(), true, true);
                m.RecalculateBounds();
                var go = new GameObject("Batch");
                go.transform.SetParent(chunk, false);
                go.AddComponent<MeshFilter>().sharedMesh = m;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = kv.Key.Item1;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            parts.Clear();
            verts.Clear();
        }
    }
}
