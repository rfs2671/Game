using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Resonance
{
    /// <summary>Colour palette pulled from the concept art. Optical see-through glasses are additive:
    /// black renders as transparent, so everything readable must be bright or emissive.</summary>
    public static class Palette
    {
        public static readonly Color Blue = new Color(0.35f, 0.75f, 1.00f);
        public static readonly Color BlueDeep = new Color(0.10f, 0.30f, 0.55f);
        public static readonly Color Yellow = new Color(1.00f, 0.78f, 0.20f);
        public static readonly Color Red = new Color(1.00f, 0.18f, 0.10f);
        public static Color Stone = new Color(0.30f, 0.32f, 0.36f);        // set by Look.Apply
        public static Color StoneLight = new Color(0.48f, 0.50f, 0.55f);
        public static readonly Color White = new Color(0.92f, 0.96f, 1.00f);
    }

    /// <summary>Which scanned texture set a stone material uses (CC0 scans from Poly Haven, packed by Tools/art).</summary>
    public enum Surface { Rock, Cliff, Concrete, Floor }

    /// <summary>Runtime material factory. Works in URP or the built-in pipeline.
    /// Run Resonance > Setup Project once so these shaders are included in device builds.</summary>
    public static class Mats
    {
        static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();
        public static bool URP => GraphicsSettings.currentRenderPipeline != null;

        public static readonly string[] ShaderNamesURP =
        {
            "Universal Render Pipeline/Lit", "Universal Render Pipeline/Unlit", "Universal Render Pipeline/Particles/Unlit"
        };
        public static readonly string[] ShaderNamesBuiltin =
        {
            "Standard", "Unlit/Color", "Legacy Shaders/Particles/Additive"
        };
        /// <summary>The game's own shaders (Assets/Resonance/Shaders), kept in Always Included by ResonanceSetup.</summary>
        public static readonly string[] ShaderNamesCustom = { "Resonance/Stone", "Resonance/Shaft" };

        static Shader stoneShader, shaftShader;
        static bool shadersLooked;
        static void LookUpShaders()
        {
            if (shadersLooked) return;
            shadersLooked = true;
            stoneShader = Shader.Find(ShaderNamesCustom[0]);
            shaftShader = Shader.Find(ShaderNamesCustom[1]);
            if (stoneShader != null && !stoneShader.isSupported) stoneShader = null;
            if (shaftShader != null && !shaftShader.isSupported) shaftShader = null;
        }
        public static Shader StoneShader { get { LookUpShaders(); return stoneShader; } }

        static readonly Dictionary<Surface, Texture2D[]> surfaceTex = new Dictionary<Surface, Texture2D[]>();
        static Texture2D[] SurfaceTex(Surface s)
        {
            if (surfaceTex.TryGetValue(s, out var t)) return t;
            string n = s.ToString().ToLowerInvariant();
            t = new[] { Resources.Load<Texture2D>("Textures/" + n + "_c"), Resources.Load<Texture2D>("Textures/" + n + "_n") };
            surfaceTex[s] = t;
            return t;
        }

        /// <summary>True when the scanned textures and the stone shader are both available on this device.</summary>
        public static bool Realistic { get { var t = SurfaceTex(Surface.Rock); return StoneShader != null && t[0] != null && t[1] != null; } }

        // tiling (metres per tile), saturation, contrast, specular, macro variation, normal strength
        static readonly Dictionary<Surface, float[]> surfaceLook = new Dictionary<Surface, float[]>
        {
            { Surface.Rock,     new[] { 1.5f, 0.45f, 1.20f, 0.30f, 0.40f, 1.15f } },
            { Surface.Cliff,    new[] { 2.4f, 0.50f, 1.25f, 0.25f, 0.45f, 1.20f } },
            { Surface.Concrete, new[] { 2.8f, 0.22f, 1.10f, 0.35f, 0.30f, 0.90f } },
            { Surface.Floor,    new[] { 2.2f, 0.25f, 1.10f, 0.60f, 0.35f, 0.80f } },
        };

        /// <summary>Subtle cold edge light on all stone: reads as a faint supernatural sheen and keeps silhouettes
        /// visible on the additive display.</summary>
        public static readonly Color DefaultRim = new Color(0.35f, 0.75f, 1f) * 0.07f;

        static Shader Find(int i)
        {
            Shader s = Shader.Find(URP ? ShaderNamesURP[i] : ShaderNamesBuiltin[i]);
            if (s == null) s = Shader.Find(ShaderNamesBuiltin[i]);
            if (s == null) s = Shader.Find("Sprites/Default");
            return s;
        }

        static Texture2D stoneTex;
        /// <summary>Tileable greyscale grain so stone surfaces aren't flat colour.</summary>
        public static Texture2D StoneTex
        {
            get
            {
                if (stoneTex != null) return stoneTex;
                const int n = 128;
                stoneTex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
                var px = new Color[n * n];
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = x / (float)n * 6.2832f, v = y / (float)n * 6.2832f;
                    // tileable by sampling noise on a torus
                    float a = Mathf.PerlinNoise(Mathf.Cos(u) * 1.5f + 10, Mathf.Sin(u) * 1.5f + Mathf.Cos(v) * 1.5f + 3);
                    float b = Mathf.PerlinNoise(Mathf.Cos(u) * 5f + 4 + Mathf.Sin(v) * 5f, Mathf.Sin(u) * 5f + 7);
                    float g = 0.62f + 0.3f * a + 0.18f * (b - 0.5f);
                    px[y * n + x] = new Color(g, g, g * 1.02f, 1);
                }
                stoneTex.SetPixels(px); stoneTex.Apply(true);
                return stoneTex;
            }
        }

        /// <summary>Stone: scanned rock texture, lit, low smoothness, optional emission.</summary>
        public static Material Stone(Color baseColor, Color emission, float smooth = 0.18f)
            => Stone(baseColor, emission, Surface.Rock, smooth);

        /// <summary>
        /// Realistic stone or concrete (Resonance/Stone shader: triplanar scan textures, normal maps, per-pixel lights).
        /// rim: edge glow colour (default: faint cold sheen; pass Color.black for none). pulse: 0..1 rim breathing,
        /// used for "you can lift this" highlights. vein: glow colour for the scan's real cracks (energised fault
        /// lines; Surface.Cliff has the richest crack network). Falls back to the old grain material if the shader
        /// or textures are missing.
        /// </summary>
        public static Material Stone(Color baseColor, Color emission, Surface surface, float smooth = 0.18f,
            Color rim = default, float pulse = 0f, Color vein = default)
        {
            string key = "ST" + baseColor + emission + smooth + surface + rim + pulse + vein;
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            var tex = SurfaceTex(surface);
            Color rimC = rim == default ? DefaultRim : rim;
            if (StoneShader == null || tex[0] == null || tex[1] == null)
            {
                m = new Material(Lit(baseColor, emission + rimC * 0.5f + vein * 0.15f, smooth));
                m.SetTexture("_BaseMap", StoneTex);
                m.SetTexture("_MainTex", StoneTex);
                cache[key] = m;
                return m;
            }
            var look = surfaceLook[surface];
            m = new Material(StoneShader) { name = "Stone_" + surface, enableInstancing = true };
            m.SetTexture("_MainTex", tex[0]);
            m.SetTexture("_DataTex", tex[1]);
            m.SetColor("_Color", baseColor);
            m.SetFloat("_Tiling", look[0]);
            m.SetFloat("_Saturation", look[1]);
            m.SetFloat("_Contrast", look[2]);
            m.SetFloat("_Specular", Mathf.Clamp01(look[3] + (smooth - 0.18f) * 0.8f));
            m.SetFloat("_Macro", look[4]);
            m.SetFloat("_NormalStrength", look[5]);
            m.SetColor("_EmissionColor", emission);
            m.SetColor("_RimColor", rimC);
            m.SetFloat("_Pulse", pulse);
            m.SetColor("_VeinColor", vein);
            cache[key] = m;
            return m;
        }

        /// <summary>Stone whose real cracks glow (fault lines). Cliff scan, energy flowing through the veins.</summary>
        public static Material Veined(Color baseColor, Color veinColor, Surface surface = Surface.Cliff)
            => Stone(baseColor, Color.black, surface, 0.18f, default, 0f, veinColor);

        /// <summary>Glowing cracks for big static surfaces (fault columns, walls): only scattered fault zones carry
        /// light, thinner and at varied strength, laid out in world space so nothing repeats. Not for moving objects
        /// (the zones would slide across them).</summary>
        public static Material FaultVeins(Color baseColor, Color veinColor, Surface surface = Surface.Cliff,
            Color emission = default, Color rim = default, float pulse = 0f)
        {
            string key = "FV" + baseColor + veinColor + surface + emission + rim + pulse;
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(Stone(baseColor, emission, surface, 0.18f, rim, pulse, veinColor)) { name = "FaultVeins_" + surface };
            m.SetFloat("_VeinNoise", 1f);
            m.SetFloat("_VeinPatch", 0.15f);   // the world-space zones do the gathering; keep the scan's own cracks
            cache[key] = m;
            return m;
        }

        /// <summary>Liftable rock states. Idle rocks carry a faint blue rim and a trace of blue in their cracks so the
        /// player can spot what telekinesis can lift; the aimed-at rock pulses; the held rock burns bright.</summary>
        public static Material LiftableRock => Stone(Palette.Stone, Palette.Blue * 0.02f, Surface.Rock, 0.18f, Palette.Blue * 0.3f, 0.35f, Palette.Blue * 0.6f);
        public static Material LiftableAimed => Stone(Palette.StoneLight, Palette.Blue * 0.12f, Surface.Rock, 0.18f, Palette.Blue * 1.3f, 1f, Palette.Blue * 1.6f);
        // Held: still clearly stone. A cold rim and lit cracks carry the power, not a blue wash over the whole rock.
        public static Material LiftableHeld => Stone(Palette.StoneLight, Palette.Blue * 0.05f, Surface.Rock, 0.18f,
            Palette.Blue * 0.75f + new Color(0.08f, 0.08f, 0.08f), 0.35f, Palette.Blue * 1.5f + new Color(0.25f, 0.25f, 0.25f));
        /// <summary>Resonant Throw: a charged stone, cracks white-hot and a hard cold rim.</summary>
        public static Material LiftableCharged => Stone(Palette.StoneLight, new Color(0.5f, 0.6f, 0.7f) * 0.25f, Surface.Rock, 0.18f,
            new Color(0.75f, 0.9f, 1f) * 2.2f, 0.9f, new Color(0.85f, 0.95f, 1f) * 3.4f);
        public static Material LiftableLocked =>Stone(Palette.StoneLight, Palette.Yellow * 0.25f, Surface.Rock, 0.18f, Palette.Yellow * 0.9f, 0f, Palette.Yellow * 1.8f);

        static Material softLine;
        /// <summary>Soft glowing line material (gaussian cross-section) used by Build.Line, so lines read as light
        /// rather than flat strips.</summary>
        public static Material SoftLine
        {
            get
            {
                if (softLine != null) return softLine;
                var tex = new Texture2D(4, 32, TextureFormat.RGBA32, false) { wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, name = "SoftLine" };
                var px = new Color[4 * 32];
                for (int y = 0; y < 32; y++)
                {
                    float v = (y + 0.5f) / 32f - 0.5f;
                    float a = Mathf.Exp(-v * v / (2f * 0.17f * 0.17f));
                    a = Mathf.Clamp01(a * 1.15f);
                    for (int x = 0; x < 4; x++) px[y * 4 + x] = new Color(a, a, a, a);
                }
                tex.SetPixels(px);
                tex.Apply();
                softLine = new Material(Additive(Color.white)) { name = "SoftLine", mainTexture = tex };
                return softLine;
            }
        }

        static Texture2D flareTex;
        /// <summary>Lens flare sprite: bright core, soft halo and a horizontal anamorphic streak.</summary>
        public static Texture2D FlareTex
        {
            get
            {
                if (flareTex != null) return flareTex;
                const int n = 128;
                flareTex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "Flare" };
                var px = new Color[n * n];
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float core = Mathf.Exp(-r * r / 0.004f);
                    float halo = Mathf.Exp(-r * r / 0.06f) * 0.35f;
                    float streak = Mathf.Exp(-dy * dy / 0.0006f) * Mathf.Exp(-dx * dx / 0.5f) * 0.55f;
                    float vstreak = Mathf.Exp(-dx * dx / 0.0004f) * Mathf.Exp(-dy * dy / 0.05f) * 0.12f;
                    float a = Mathf.Clamp01(core + halo + streak + vstreak) * Mathf.Clamp01((1f - r) * 3f);
                    px[y * n + x] = new Color(a, a, a, a);
                }
                flareTex.SetPixels(px);
                flareTex.Apply(true);
                return flareTex;
            }
        }

        static Material shieldDisc;
        /// <summary>Energy barrier for the Rock Shield: bright rim, faint concentric ripples, soft core. Tinted per
        /// renderer through _TintColor (MaterialPropertyBlock).</summary>
        public static Material ShieldDisc
        {
            get
            {
                if (shieldDisc != null) return shieldDisc;
                const int n = 128;
                var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "ShieldDisc" };
                var px = new Color[n * n];
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float rim = Mathf.Exp(-(r - 0.9f) * (r - 0.9f) / 0.0018f);
                    float rings = 0.16f * (0.5f + 0.5f * Mathf.Cos(r * 44f)) * Mathf.Clamp01((0.88f - r) * 3f);
                    float hex = 0.08f * Mathf.Abs(Mathf.Sin(dx * 18f) * Mathf.Sin((dx * 0.5f + dy * 0.866f) * 18f) * Mathf.Sin((dx * 0.5f - dy * 0.866f) * 18f));
                    float core = 0.18f * Mathf.Exp(-r * r / 0.08f);
                    float a = Mathf.Clamp01(rim + rings + hex + core) * (r < 0.98f ? 1f : 0f);
                    px[y * n + x] = new Color(a, a, a, a);
                }
                tex.SetPixels(px);
                tex.Apply(true);
                shieldDisc = new Material(Additive(Color.white)) { name = "ShieldDisc", mainTexture = tex };
                return shieldDisc;
            }
        }

        /// <summary>Additive lens-flare material (cached by colour).</summary>
        public static Material Flare(Color c)
        {
            string key = "FL" + c;
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(Additive(c)) { name = "Flare", mainTexture = FlareTex };
            cache[key] = m;
            return m;
        }

        /// <summary>Additive volumetric light shaft (Resonance/Shaft), for cone meshes from Meshes.ShaftCone.</summary>
        public static Material Shaft(Color c, float intensity)
        {
            string key = "SH" + c + intensity;
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            LookUpShaders();
            if (shaftShader == null) m = new Material(Additive(c * intensity * 0.25f));
            else
            {
                m = new Material(shaftShader) { name = "Shaft", enableInstancing = true };
                m.SetColor("_Color", c);
                m.SetFloat("_Intensity", intensity);
            }
            cache[key] = m;
            return m;
        }

        /// <summary>Lit surface with optional emission.</summary>
        public static Material Lit(Color baseColor, Color emission, float smooth = 0.25f)
        {
            string key = "L" + baseColor + emission + smooth;
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(Find(0));
            m.SetColor("_BaseColor", baseColor);
            m.SetColor("_Color", baseColor);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Glossiness", smooth);
            if (emission.maxColorComponent > 0.001f)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            cache[key] = m;
            return m;
        }

        /// <summary>Flat bright colour. Reads well on additive displays.</summary>
        public static Material Glow(Color c)
        {
            string key = "G" + c;
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(Find(1));
            m.SetColor("_BaseColor", c);
            m.SetColor("_Color", c);
            cache[key] = m;
            return m;
        }

        static Texture2D soft;
        /// <summary>Radial falloff texture so particles read as soft glows instead of squares.</summary>
        public static Texture2D SoftTex
        {
            get
            {
                if (soft != null) return soft;
                const int n = 64;
                soft = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                var px = new Color[n * n];
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    a = a * a;
                    px[y * n + x] = new Color(a, a, a, a);
                }
                soft.SetPixels(px);
                soft.Apply();
                return soft;
            }
        }

        /// <summary>Additive with a soft round texture, for particles.</summary>
        public static Material Soft(Color c)
        {
            string key = "S" + c;
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(Additive(c));
            m.SetTexture("_BaseMap", SoftTex);
            m.SetTexture("_MainTex", SoftTex);
            cache[key] = m;
            return m;
        }

        /// <summary>Additive transparent: particles, beams, mist, HUD panels.</summary>
        public static Material Additive(Color c)
        {
            string key = "A" + c;
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(Find(2));
            if (URP)
            {
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 2f);
                m.SetFloat("_SrcBlend", (float)BlendMode.One);
                m.SetFloat("_DstBlend", (float)BlendMode.One);
                m.SetFloat("_ZWrite", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetColor("_BaseColor", c);
            }
            else
            {
                m.SetColor("_TintColor", c * 0.5f);
            }
            m.SetColor("_Color", c);
            m.renderQueue = 3000;
            cache[key] = m;
            return m;
        }
    }

    /// <summary>Procedural meshes so the slice needs no imported art.</summary>
    public static class Meshes
    {
        static Mesh cube, sphere;
        static readonly List<Mesh> rocks = new List<Mesh>();

        static Mesh Primitive(PrimitiveType t)
        {
            var go = GameObject.CreatePrimitive(t);
            var mesh = go.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(go);
            return mesh;
        }

        public static Mesh Cube => cube != null ? cube : (cube = Primitive(PrimitiveType.Cube));
        public static Mesh Sphere => sphere != null ? sphere : (sphere = Primitive(PrimitiveType.Sphere));
        static Mesh cylinder;
        public static Mesh Cylinder => cylinder != null ? cylinder : (cylinder = Primitive(PrimitiveType.Cylinder));

        /// <summary>Scenery rock: a scanned CC0 boulder reduced to ~420 triangles (12 variants: 4 scans x 3 proportions).
        /// Falls back to the procedural faceted boulder when the scan data is missing. About 1 unit across.</summary>
        public static Mesh Rock(int seed)
        {
            LoadScannedRocks();
            if (scannedLo != null) return scannedLo[Mathf.Abs(seed) % scannedLo.Length];
            return ProceduralRock(seed);
        }

        /// <summary>Close-up rock for things the player lifts and throws: the scans at ~1600 triangles (8 variants).</summary>
        public static Mesh RockHi(int seed)
        {
            LoadScannedRocks();
            if (scannedHi != null) return scannedHi[Mathf.Abs(seed) % scannedHi.Length];
            return Rock(seed);
        }

        /// <summary>The original procedural boulder (subdivided icosahedron, fractal displacement, flat-shaded).</summary>
        public static Mesh ProceduralRock(int seed)
        {
            if (rocks.Count == 0)
                for (int s = 0; s < 30; s++) rocks.Add(BuildRock(s));
            return rocks[Mathf.Abs(seed) % rocks.Count];
        }

        static Mesh[] scannedHi, scannedLo;
        static bool scannedTried;

        /// <summary>Reads Resources/Meshes/rocks.bytes (written by Tools/art/decimate_rocks.py).</summary>
        static void LoadScannedRocks()
        {
            if (scannedTried) return;
            scannedTried = true;
            var asset = Resources.Load<TextAsset>("Meshes/rocks");
            if (asset == null) return;
            try
            {
                var hi = new List<Mesh>();
                var lo = new List<Mesh>();
                var rnd = new System.Random(77);
                using (var br = new System.IO.BinaryReader(new System.IO.MemoryStream(asset.bytes)))
                {
                    string magic = System.Text.Encoding.ASCII.GetString(br.ReadBytes(4));
                    int version = br.ReadInt32(), count = br.ReadInt32();
                    if (magic != "RSRK" || version != 1) { Debug.LogWarning("[Resonance] rocks.bytes: unknown format"); return; }
                    for (int k = 0; k < count; k++)
                    {
                        string name = System.Text.Encoding.UTF8.GetString(br.ReadBytes(br.ReadInt32()));
                        int vc = br.ReadInt32(), ic = br.ReadInt32();
                        var v = new Vector3[vc];
                        var n = new Vector3[vc];
                        for (int i = 0; i < vc; i++)
                        {
                            v[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                            n[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                        }
                        var idx = new int[ic];
                        for (int i = 0; i < ic; i++) idx[i] = br.ReadUInt16();
                        // Scans of lying rocks are flat; pull each axis halfway toward a round boulder so a "size"
                        // still reads as a boulder of that size, keeping each scan's character. Largest side stays 1.
                        Vector3 lo3 = v[0], hi3 = v[0];
                        foreach (var p in v) { lo3 = Vector3.Min(lo3, p); hi3 = Vector3.Max(hi3, p); }
                        Vector3 ext = Vector3.Max(hi3 - lo3, Vector3.one * 0.05f);
                        Vector3 round = new Vector3(1f / Mathf.Sqrt(ext.x), 1f / Mathf.Sqrt(ext.y), 1f / Mathf.Sqrt(ext.z));
                        round /= Mathf.Max(ext.x * round.x, Mathf.Max(ext.y * round.y, ext.z * round.z));
                        bool isHi = name.EndsWith("_hi");
                        int variants = isHi ? 2 : 3;
                        for (int j = 0; j < variants; j++)
                        {
                            Vector3 st = j == 0 ? Vector3.one : new Vector3(0.8f + (float)rnd.NextDouble() * 0.4f,
                                0.75f + (float)rnd.NextDouble() * 0.4f, 0.8f + (float)rnd.NextDouble() * 0.4f);
                            (isHi ? hi : lo).Add(Stretched(name + "_" + j, v, n, idx, Vector3.Scale(round, st)));
                        }
                    }
                }
                if (hi.Count > 0) scannedHi = hi.ToArray();
                if (lo.Count > 0) scannedLo = lo.ToArray();
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[Resonance] Scanned rocks failed to load, using procedural rocks: " + e.Message);
                scannedHi = scannedLo = null;
            }
        }

        static Mesh Stretched(string name, Vector3[] v, Vector3[] n, int[] idx, Vector3 st)
        {
            var vv = new Vector3[v.Length];
            var nn = new Vector3[n.Length];
            for (int i = 0; i < v.Length; i++)
            {
                vv[i] = Vector3.Scale(v[i], st);
                nn[i] = new Vector3(n[i].x / st.x, n[i].y / st.y, n[i].z / st.z).normalized;
            }
            var m = new Mesh { name = name, vertices = vv, normals = nn, triangles = idx };
            m.RecalculateBounds();
            return m;
        }

        static Mesh BuildRock(int s)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            Vector3[] v0 = { new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1) };
            int[] f0 = { 0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1 };
            foreach (var v in v0) verts.Add(v.normalized);
            tris.AddRange(f0);
            var cache = new Dictionary<long, int>();
            for (int it = 0; it < 2; it++)
            {
                var nt = new List<int>();
                for (int i = 0; i < tris.Count; i += 3)
                {
                    int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                    int ab = Mid(a, b, verts, cache), bc = Mid(b, c, verts, cache), ca = Mid(c, a, verts, cache);
                    nt.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                tris = nt;
                cache.Clear();
            }
            var rnd = new System.Random(s * 7919 + 13);
            Vector3 stretch = new Vector3(0.75f + (float)rnd.NextDouble() * 0.5f, 0.65f + (float)rnd.NextDouble() * 0.45f, 0.75f + (float)rnd.NextDouble() * 0.5f);
            Vector3 off = new Vector3((float)rnd.NextDouble() * 50f, (float)rnd.NextDouble() * 50f, (float)rnd.NextDouble() * 50f);
            // a couple of flat "cleavage planes" make it read as fractured stone rather than a lumpy ball
            Vector3 RandDir() => new Vector3((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f).normalized;
            Vector3 cut1 = RandDir(), cut2 = RandDir();
            for (int i = 0; i < verts.Count; i++)
            {
                Vector3 p = verts[i];
                float n = Fbm(p * 1.7f + off) * 0.38f + Fbm(p * 4.3f + off * 2f) * 0.12f;
                p *= 0.5f * (1f + n);
                float d1 = Vector3.Dot(p, cut1); if (d1 > 0.28f) p -= cut1 * (d1 - 0.28f);
                float d2 = Vector3.Dot(p, cut2); if (d2 > 0.33f) p -= cut2 * (d2 - 0.33f);
                verts[i] = Vector3.Scale(p, stretch);
            }
            // unweld for flat shading
            var fv = new Vector3[tris.Count];
            var fi = new int[tris.Count];
            var uv = new Vector2[tris.Count];
            for (int i = 0; i < tris.Count; i++) { fv[i] = verts[tris[i]]; fi[i] = i; uv[i] = new Vector2(fv[i].x + 0.5f, fv[i].y + 0.5f); }
            var m = new Mesh { name = "Rock" + s, vertices = fv, triangles = fi, uv = uv };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        static int Mid(int a, int b, List<Vector3> verts, Dictionary<long, int> cache)
        {
            long key = a < b ? ((long)a << 32) + b : ((long)b << 32) + a;
            if (cache.TryGetValue(key, out int i)) return i;
            verts.Add(((verts[a] + verts[b]) * 0.5f).normalized);
            cache[key] = verts.Count - 1;
            return verts.Count - 1;
        }

        static float Fbm(Vector3 p)
        {
            float sum = 0, amp = 1, norm = 0;
            for (int o = 0; o < 3; o++)
            {
                sum += (Perlin3(p) - 0.5f) * 2f * amp; norm += amp;
                p *= 2.03f; amp *= 0.5f;
            }
            return sum / norm;
        }

        static float Perlin3(Vector3 p)
        {
            float xy = Mathf.PerlinNoise(p.x, p.y), yz = Mathf.PerlinNoise(p.y, p.z), xz = Mathf.PerlinNoise(p.x, p.z);
            float yx = Mathf.PerlinNoise(p.y, p.x), zy = Mathf.PerlinNoise(p.z, p.y), zx = Mathf.PerlinNoise(p.z, p.x);
            return (xy + yz + xz + yx + zy + zx) / 6f;
        }

        static readonly Dictionary<int, Mesh> basalts = new Dictionary<int, Mesh>();
        /// <summary>Basalt column, variant 0. Unit height, ~1 wide.</summary>
        public static Mesh Basalt => BasaltV(0);

        /// <summary>
        /// Basalt column (8 variants): an irregular hexagon with narrow chamfers on every vertical edge (they catch
        /// light like real columnar joints), stacked drums separated by shallow cross-joint grooves, a slight taper,
        /// and a tilted, faceted top with one chipped corner. Flat-shaded, ~250 triangles. Unit height, ~1 wide.
        /// </summary>
        public static Mesh BasaltV(int seed)
        {
            int k = Mathf.Abs(seed) % 8;
            if (basalts.TryGetValue(k, out var m) && m != null) return m;
            m = BuildBasalt(k);
            basalts[k] = m;
            return m;
        }

        static Mesh BuildBasalt(int seed)
        {
            var rnd = new System.Random(seed * 131 + 5);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);

            // Irregular hexagon, then cut each corner with a chamfer: 12-point profile in the XZ plane.
            var corner = new Vector2[6];
            for (int i = 0; i < 6; i++)
            {
                float a = (i + R(-0.08f, 0.08f)) / 6f * Mathf.PI * 2f;
                float r = 0.5f * R(0.93f, 1.04f);
                corner[i] = new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r);
            }
            var prof = new Vector2[12];
            for (int i = 0; i < 6; i++)
            {
                Vector2 c = corner[i], p = corner[(i + 5) % 6], n = corner[(i + 1) % 6];
                float t = R(0.06f, 0.1f);
                prof[i * 2] = c + (p - c) * t;
                prof[i * 2 + 1] = c + (n - c) * t;
            }

            // Rings bottom to top: (y, scale, offset). Drums with grooves between them.
            var rings = new List<(float y, float s, Vector2 o)>();
            int drums = 2 + rnd.Next(2);
            float y0 = -0.5f, scale = 1f;
            Vector2 off = Vector2.zero;
            for (int d = 0; d < drums; d++)
            {
                float y1 = d == drums - 1 ? 0.47f : Mathf.Lerp(-0.5f, 0.47f, (d + 1f) / drums) + R(-0.05f, 0.05f);
                rings.Add((y0, scale, off));
                float mid = (y0 + y1) * 0.5f;
                rings.Add((mid, scale * R(0.99f, 1.015f), off));
                if (d < drums - 1)
                {
                    rings.Add((y1 - 0.006f, scale * 0.985f, off));
                    rings.Add((y1, scale * 0.955f, off));     // the joint groove
                    scale *= R(0.965f, 0.995f);               // slight taper
                    off += new Vector2(R(-0.012f, 0.012f), R(-0.012f, 0.012f));
                    rings.Add((y1 + 0.006f, scale * 0.985f, off));
                }
                else rings.Add((y1, scale, off));
                y0 = y1 + 0.006f;
            }

            var v = new List<Vector3>();
            var tr = new List<int>();
            Vector3 P(int ring, int i) { var rg = rings[ring]; var q = prof[i] * rg.s + rg.o; return new Vector3(q.x, rg.y, q.y); }
            for (int r = 0; r < rings.Count - 1; r++)
                for (int i = 0; i < 12; i++)
                {
                    int j = (i + 1) % 12;
                    Quad(v, tr, P(r, i), P(r, j), P(r + 1, j), P(r + 1, i));
                }

            // Tilted, faceted top with one chipped corner.
            int last = rings.Count - 1;
            float tilt = R(0.015f, 0.035f), phi = R(0f, Mathf.PI * 2f);
            int chip = rnd.Next(12);
            var top = new Vector3[12];
            for (int i = 0; i < 12; i++)
            {
                Vector3 q = P(last, i);
                q.y = 0.5f - 0.02f - tilt * (q.x * Mathf.Cos(phi) + q.z * Mathf.Sin(phi)) * 2f;
                if (i == chip || i == (chip + 1) % 12) q.y -= R(0.015f, 0.03f);
                top[i] = q;
            }
            for (int i = 0; i < 12; i++)
            {
                int j = (i + 1) % 12;
                Quad(v, tr, P(last, i), P(last, j), top[j], top[i]);
            }
            var rg0 = rings[last];
            Vector3 topC = new Vector3(rg0.o.x + R(-0.04f, 0.04f), 0.5f - 0.015f + R(-0.008f, 0.008f), rg0.o.y + R(-0.04f, 0.04f));
            for (int i = 0; i < 12; i++) Tri(v, tr, top[i], top[(i + 1) % 12], topC);
            Vector3 botC = new Vector3(0, -0.5f, 0);
            for (int i = 0; i < 12; i++) Tri(v, tr, P(0, (i + 1) % 12), P(0, i), botC);

            var m = new Mesh { name = "Basalt" + seed, vertices = v.ToArray(), triangles = tr.ToArray() };
            OrientOutward(m, new Vector3(0, 0, 0));
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>For convex shapes: make every triangle face away from the centre (fixes any winding slip).</summary>
        static void OrientOutward(Mesh m, Vector3 centre)
        {
            var v = m.vertices;
            var t = m.triangles;
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a);
                Vector3 outward = (a + b + c) / 3f - centre;
                if (Vector3.Dot(n, outward) < 0) { int tmp = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = tmp; }
            }
            m.triangles = t;
        }

        static Mesh quad;
        public static Mesh QuadMesh => quad != null ? quad : (quad = Primitive(PrimitiveType.Quad));

        static readonly Dictionary<int, Mesh> crystals = new Dictionary<int, Mesh>();
        /// <summary>Crystal shard (6 variants): an irregular hexagonal prism with a faceted point. Base at the origin,
        /// pointing up +Y, unit length, ~0.22 wide. Flat-shaded so every facet catches light.</summary>
        public static Mesh CrystalShard(int seed)
        {
            int k = Mathf.Abs(seed) % 6;
            if (crystals.TryGetValue(k, out var m) && m != null) return m;
            var rnd = new System.Random(k * 977 + 3);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            var v = new List<Vector3>(); var tr = new List<int>();
            var b0 = new Vector3[6]; var b1 = new Vector3[6];
            float shoulder = R(0.62f, 0.78f);
            for (int i = 0; i < 6; i++)
            {
                float a = (i + R(-0.12f, 0.12f)) / 6f * Mathf.PI * 2f;
                float r = 0.11f * R(0.85f, 1.15f);
                b0[i] = new Vector3(Mathf.Cos(a) * r * 0.9f, 0f, Mathf.Sin(a) * r * 0.9f);
                b1[i] = new Vector3(Mathf.Cos(a) * r, shoulder + R(-0.04f, 0.04f), Mathf.Sin(a) * r);
            }
            Vector3 apex = new Vector3(R(-0.02f, 0.02f), 1f, R(-0.02f, 0.02f));
            for (int i = 0; i < 6; i++)
            {
                int j = (i + 1) % 6;
                Quad(v, tr, b0[i], b0[j], b1[j], b1[i]);
                Tri(v, tr, b1[i], b1[j], apex);
                Tri(v, tr, b0[j], b0[i], Vector3.zero);
            }
            m = new Mesh { name = "Crystal" + k, vertices = v.ToArray(), triangles = tr.ToArray() };
            OrientOutward(m, new Vector3(0, 0.45f, 0));
            m.RecalculateNormals();
            m.RecalculateBounds();
            crystals[k] = m;
            return m;
        }

        static readonly Dictionary<int, Mesh> glassShards = new Dictionary<int, Mesh>();
        /// <summary>Thin jagged triangular shard (8 variants) for shattered surfaces. ~1 unit across, 0.04 thick.</summary>
        public static Mesh GlassShard(int seed)
        {
            int k = Mathf.Abs(seed) % 8;
            if (glassShards.TryGetValue(k, out var m) && m != null) return m;
            var rnd = new System.Random(k * 613 + 11);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            var p = new Vector3[3];
            for (int i = 0; i < 3; i++)
            {
                float a = (i / 3f + R(-0.08f, 0.08f)) * Mathf.PI * 2f;
                p[i] = new Vector3(Mathf.Cos(a) * R(0.35f, 0.6f), Mathf.Sin(a) * R(0.35f, 0.6f), 0f);
            }
            var f = new Vector3(0, 0, 0.02f);
            var v = new List<Vector3>(); var tr = new List<int>();
            Tri(v, tr, p[0] - f, p[1] - f, p[2] - f);
            Tri(v, tr, p[0] + f, p[2] + f, p[1] + f);
            for (int i = 0; i < 3; i++) { int j = (i + 1) % 3; Quad(v, tr, p[i] - f, p[i] + f, p[j] + f, p[j] - f); }
            m = new Mesh { name = "GlassShard" + k, vertices = v.ToArray(), triangles = tr.ToArray() };
            OrientOutward(m, Vector3.zero);
            m.RecalculateNormals();
            m.RecalculateBounds();
            glassShards[k] = m;
            return m;
        }

        static readonly Dictionary<int, Mesh> cones = new Dictionary<int, Mesh>();
        /// <summary>Open cone for light shafts: apex ring at the origin (radius topRatio/2), base ring 1 unit down
        /// (radius 0.5). uv.y runs 0 at the lamp to 1 at the far end; normals point outward.</summary>
        public static Mesh ShaftCone(float topRatio)
        {
            int key = Mathf.RoundToInt(topRatio * 100f);
            if (cones.TryGetValue(key, out var m) && m != null) return m;
            const int seg = 20;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tr = new List<int>();
            for (int ring = 0; ring < 2; ring++)
                for (int i = 0; i <= seg; i++)
                {
                    float a = i / (float)seg * Mathf.PI * 2f;
                    float r = ring == 0 ? 0.5f * topRatio : 0.5f;
                    var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                    v.Add(dir * r + Vector3.down * ring);
                    n.Add(dir);
                    uv.Add(new Vector2(i / (float)seg, ring));
                }
            for (int i = 0; i < seg; i++)
            {
                int a = i, b = i + 1, c = seg + 1 + i, d = seg + 2 + i;
                tr.AddRange(new[] { a, c, b, b, c, d });
            }
            m = new Mesh { name = "ShaftCone" };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tr, 0);
            m.RecalculateBounds();
            cones[key] = m;
            return m;
        }

        static void Tri(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c)
        {
            int i = v.Count; v.Add(a); v.Add(c); v.Add(b); t.Add(i); t.Add(i + 1); t.Add(i + 2);
        }
        static void Quad(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Tri(v, t, a, b, c); Tri(v, t, a, c, d);
        }

        static float Hash(Vector3 p, int seed, int axis)
        {
            int x = Mathf.RoundToInt(p.x * 2f), y = Mathf.RoundToInt(p.y * 2f), z = Mathf.RoundToInt(p.z * 2f);
            int h = x * 73856093 ^ y * 19349663 ^ z * 83492791 ^ (seed + 1) * 2654435 ^ axis * 97;
            h = (h << 13) ^ h;
            return ((h * (h * h * 15731 + 789221) + 1376312589) & 0x7fffffff) / 2147483647f;
        }
    }

    public static class Build
    {
        /// <summary>Make a mesh object with a renderer and optional collider.</summary>
        public static GameObject Shape(string name, Mesh mesh, Material mat, Transform parent, Vector3 localPos,
            Vector3 scale, Quaternion? rot = null, bool collider = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (collider)
            {
                if (mesh == Meshes.Sphere) go.AddComponent<SphereCollider>();
                else go.AddComponent<BoxCollider>();
            }
            return go;
        }

        public static GameObject Box(string name, Material mat, Transform parent, Vector3 localPos, Vector3 scale,
            bool collider = false, Quaternion? rot = null)
            => Shape(name, Meshes.Cube, mat, parent, localPos, scale, rot, collider);

        public static LineRenderer Line(string name, Transform parent, Color c, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            // Soft gaussian cross-section: lines read as light, not flat strips (wider to keep the same weight).
            lr.sharedMaterial = Mats.SoftLine;
            lr.startColor = lr.endColor = c;
            lr.widthMultiplier = width * 1.6f;
            lr.numCapVertices = 2;
            lr.positionCount = 2;
            lr.useWorldSpace = true;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        /// <summary>Small additive particle burst or emitter.</summary>
        public static ParticleSystem Particles(string name, Transform parent, Color c, float size, float speed,
            float lifetime, float rate, float radius, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = loop;
            main.duration = loop ? 5f : 0.5f;
            main.startLifetime = lifetime;
            main.startSpeed = speed;
            main.startSize = size;
            main.startColor = c;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 400;
            main.playOnAwake = false;
            var em = ps.emission;
            em.rateOverTime = rate;
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = radius;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.15f), new GradientAlphaKey(0, 1) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = Mats.Soft(Color.white);
            r.shadowCastingMode = ShadowCastingMode.Off;
            return ps;
        }

        /// <summary>Volumetric light shaft hanging from localPos along `dir` (in parent space). radius is at the far end.</summary>
        public static GameObject Shaft(string name, Transform parent, Vector3 localPos, Vector3 dir, float length, float radius,
            Color c, float intensity, float topRatio = 0.2f)
        {
            var rot = Quaternion.FromToRotation(Vector3.down, dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.down);
            return Shape(name, Meshes.ShaftCone(topRatio), Mats.Shaft(c, intensity), parent, localPos,
                new Vector3(radius * 2f, length, radius * 2f), rot);
        }

        /// <summary>Slow dust motes drifting in a box (light shafts, dark halls). Sizes in metres.</summary>
        public static ParticleSystem Motes(string name, Transform parent, Vector3 localPos, Vector3 size, Color c, float rate = 8f)
        {
            var ps = Particles(name, parent, c, 0.006f, 0.02f, 6f, rate, 0.1f, true);
            ps.transform.localPosition = localPos;
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = size;
            var main = ps.main;
            main.startSize = new ParticleSystem.MinMaxCurve(0.003f, 0.009f);
            main.maxParticles = 80;
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.05f;
            noise.frequency = 0.3f;
            ps.Play();
            return ps;
        }

        public static void Burst(Vector3 pos, Color c, int count, float speed = 2f, float size = 0.04f)
        {
            var ps = Particles("Burst", null, c, size, speed, 0.6f, 0, 0.05f, false);
            ps.transform.position = pos;
            ps.Emit(count);
            Object.Destroy(ps.gameObject, 1.5f);
        }
    }

    public static class Find
    {
        public static T[] All<T>() where T : Object
        {
#if UNITY_2023_1_OR_NEWER
            return Object.FindObjectsByType<T>(FindObjectsSortMode.None);
#else
            return Object.FindObjectsOfType<T>();
#endif
        }

        public static T One<T>() where T : Object
        {
#if UNITY_2023_1_OR_NEWER
            return Object.FindFirstObjectByType<T>();
#else
            return Object.FindObjectOfType<T>();
#endif
        }
    }

    public static class Vec
    {
        public static Vector3 Flat(Vector3 v) { v.y = 0; return v; }
        public static Vector3 FlatNorm(Vector3 v) { v.y = 0; return v.sqrMagnitude < 1e-6f ? Vector3.forward : v.normalized; }
    }
    public static class Phys
    {
        public static Vector3 Vel(Rigidbody rb)
        {
#if UNITY_6000_0_OR_NEWER
            return rb.linearVelocity;
#else
            return rb.velocity;
#endif
        }

        public static void SetVel(Rigidbody rb, Vector3 v)
        {
#if UNITY_6000_0_OR_NEWER
            rb.linearVelocity = v;
#else
            rb.velocity = v;
#endif
        }

        public static void SetDrag(Rigidbody rb, float d)
        {
#if UNITY_6000_0_OR_NEWER
            rb.linearDamping = d;
#else
            rb.drag = d;
#endif
        }
    }
}
