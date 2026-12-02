using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// A tunnel lamp as one thing: glass, lens flare, light shaft, floor light pool and point light all follow one
    /// level (0..1). Power changes never pop: lamps sputter and buzz on, or flicker, spit sparks and die.
    /// </summary>
    public class TunnelLamp : MonoBehaviour
    {
        public MeshRenderer glass, flare, pool;
        public Renderer shaft;
        public Light lightRef;
        public Color color = Palette.Blue;
        public float lightIntensity = 1.4f, shaftIntensity = 0.22f, flareK = 0.6f, poolK = 0.1f;
        /// <summary>Worn lamp: drops out for a moment every few seconds while on.</summary>
        public bool faulty;
        public float Level { get; private set; } = 1f;
        public float Target => target;
        float target = 1f, delay, sputter, nextFault, faultT, seed;
        bool sputterSound, dirty = true;

        void Start() { seed = Random.value * 50f; nextFault = Random.Range(2f, 7f); }

        /// <summary>Move to a power level after `after` seconds, sputtering for `sputterTime` first.</summary>
        public void Set(float to, float after = 0f, float sputterTime = 0.35f)
        {
            target = Mathf.Clamp01(to);
            delay = Mathf.Max(0f, after);
            sputter = sputterTime;
            sputterSound = false;
        }

        public void Snap(float v) { Level = target = Mathf.Clamp01(v); sputter = delay = 0; Apply(Level); }

        void Update()
        {
            float dt = Time.deltaTime;
            if (delay > 0f) { delay -= dt; if (dirty) { Apply(Level); dirty = false; } return; }
            float goal = target;
            if (sputter > 0f)
            {
                sputter -= dt;
                if (!sputterSound)
                {
                    sputterSound = true;
                    Vector3 p = glass != null ? glass.transform.position : transform.position;
                    if (target > Level) Sfx.Play(Sound.LightOn, p, 0.35f, Random.Range(0.9f, 1.15f));
                    else
                    {
                        Sfx.Play(Sound.Crack, p, 0.3f, Random.Range(1.5f, 1.9f));
                        Impact.Sparks(p, Vector3.down, color, 14, 1.6f);
                    }
                }
                bool on = Mathf.PerlinNoise(Time.time * 24f, seed) > 0.48f;
                goal = on ? Mathf.Max(target, Level, 0.7f) : 0.04f;
            }
            else if (faulty && target > 0.5f)
            {
                nextFault -= dt;
                if (nextFault <= 0f) { faultT = Random.Range(0.08f, 0.35f); nextFault = Random.Range(2.5f, 8f); }
                if (faultT > 0f) { faultT -= dt; goal = Mathf.PerlinNoise(Time.time * 30f, seed) > 0.5f ? target * 0.3f : 0.03f; }
            }
            float before = Level;
            Level = Mathf.MoveTowards(Level, goal, dt * (goal > Level ? 14f : 7f));
            if (dirty || Mathf.Abs(before - Level) > 1e-4f) { Apply(Level); dirty = false; }
        }

        void Apply(float k)
        {
            if (glass) TunnelKit.GlowColor(glass, Color.Lerp(color * 0.05f, color * 1.35f, k));
            if (flare) { flare.enabled = k > 0.02f; TunnelKit.Additive(flare, color * flareK * k); }
            if (shaft) { shaft.enabled = k > 0.05f; TunnelKit.SetFloat(shaft, "_Intensity", shaftIntensity * k * k); TunnelKit.Additive(shaft, color * shaftIntensity * k * k); }
            if (pool) { pool.enabled = k > 0.02f; TunnelKit.Additive(pool, color * poolK * k); }
            if (lightRef) { lightRef.enabled = k > 0.02f; lightRef.intensity = lightIntensity * k; }
        }
    }

    /// <summary>Luminescent survey paint: fades in under the hand light (never pops), shimmers, and keeps a faint
    /// afterglow once found.</summary>
    public class LightFade : MonoBehaviour
    {
        public float radius = 2.6f;
        public Color color = Palette.Blue;
        /// <summary>Minimum brightness once found (0 = fully hidden in the dark).</summary>
        public float afterglow;
        float k, boost, seed;
        Renderer[] rends;

        void Start() { rends = GetComponentsInChildren<Renderer>(); seed = Random.value * 20f; Apply(0f); }

        /// <summary>Flare up (found).</summary>
        public void Charge() { boost = 1.6f; }

        void Update()
        {
            float d = HandLight.On ? Vector3.Distance(HandLight.Position, transform.position) : 99f;
            float want = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(radius * 0.5f, radius, d));
            want = Mathf.Max(want, afterglow);
            k = Mathf.MoveTowards(k, want, Time.deltaTime * (want > k ? 2.5f : 1.2f));
            boost = Mathf.MoveTowards(boost, 0f, Time.deltaTime * 1.1f);
            float shimmer = 0.82f + 0.18f * Mathf.PerlinNoise(Time.time * 2.3f, seed);
            Apply(k * shimmer * (1f + boost));
        }

        void Apply(float v)
        {
            if (rends == null) return;
            foreach (var r in rends) if (r) { r.enabled = v > 0.01f; TunnelKit.Additive(r, color * v); }
        }
    }

    /// <summary>Procedural paint/etch glyph textures (soft brushed strokes with a hot core, not hard lines).</summary>
    public static class GlyphTex
    {
        public const int Benchmark = 0, Tally = 1, Eye = 2, Arrow = 3, Dot1 = 4, Dot2 = 5, Dot3 = 6, Chevrons = 7, Ring = 8;
        static readonly Dictionary<int, Texture2D> cache = new Dictionary<int, Texture2D>();
        static readonly Dictionary<int, Material> mats = new Dictionary<int, Material>();

        /// <summary>Additive material carrying the glyph (tint per renderer with TunnelKit.Additive).</summary>
        public static Material Mat(int kind)
        {
            if (mats.TryGetValue(kind, out var m) && m != null) return m;
            m = new Material(Mats.Additive(Color.white)) { name = "Glyph" + kind };
            var t = Get(kind);
            m.SetTexture("_MainTex", t);
            m.SetTexture("_BaseMap", t);
            mats[kind] = m;
            return m;
        }

        public static Texture2D Get(int kind)
        {
            if (cache.TryGetValue(kind, out var t) && t != null) return t;
            var s = new List<Vector4>();   // segment (ax, ay, bx, by), width in z of a parallel list
            var w = new List<float>();
            void Seg(float ax, float ay, float bx, float by, float width) { s.Add(new Vector4(ax, ay, bx, by)); w.Add(width); }
            void Arc(float cx, float cy, float rx, float ry, float a0, float a1, float width, int n = 14)
            {
                for (int i = 0; i < n; i++)
                {
                    float u0 = Mathf.Lerp(a0, a1, i / (float)n) * Mathf.Deg2Rad, u1 = Mathf.Lerp(a0, a1, (i + 1) / (float)n) * Mathf.Deg2Rad;
                    Seg(cx + Mathf.Cos(u0) * rx, cy + Mathf.Sin(u0) * ry, cx + Mathf.Cos(u1) * rx, cy + Mathf.Sin(u1) * ry, width);
                }
            }
            void Dot(float cx, float cy, float r) { Seg(cx - 0.001f, cy, cx + 0.001f, cy, r); }
            switch (kind)
            {
                case Benchmark:
                    Arc(0.42f, 0.58f, 0.2f, 0.2f, 0f, 360f, 0.022f, 20);
                    Seg(0.18f, 0.58f, 0.66f, 0.58f, 0.018f); Seg(0.42f, 0.34f, 0.42f, 0.82f, 0.018f);
                    Seg(0.2f, 0.2f, 0.78f, 0.2f, 0.024f); Seg(0.78f, 0.2f, 0.66f, 0.29f, 0.022f); Seg(0.78f, 0.2f, 0.66f, 0.11f, 0.022f);
                    Dot(0.86f, 0.72f, 0.03f);
                    break;
                case Tally:
                    for (int i = 0; i < 4; i++) Seg(0.14f + i * 0.1f, 0.3f, 0.16f + i * 0.1f, 0.74f, 0.02f);
                    Seg(0.08f, 0.36f, 0.5f, 0.66f, 0.02f);
                    Seg(0.62f, 0.72f, 0.84f, 0.52f, 0.026f); Seg(0.84f, 0.52f, 0.62f, 0.32f, 0.026f);
                    Seg(0.2f, 0.16f, 0.8f, 0.16f, 0.012f);
                    break;
                case Eye:
                    Arc(0.5f, 0.36f, 0.36f, 0.26f, 35f, 145f, 0.022f);
                    Arc(0.5f, 0.64f, 0.36f, 0.26f, 215f, 325f, 0.022f);
                    Dot(0.5f, 0.5f, 0.065f);
                    for (int i = 0; i < 5; i++)
                    {
                        float a = (60f + i * 15f) * Mathf.Deg2Rad;
                        Seg(0.5f + Mathf.Cos(a) * 0.3f, 0.55f + Mathf.Sin(a) * 0.3f, 0.5f + Mathf.Cos(a) * 0.4f, 0.55f + Mathf.Sin(a) * 0.4f, 0.014f);
                    }
                    Seg(0.3f, 0.14f, 0.7f, 0.14f, 0.016f); Seg(0.36f, 0.08f, 0.64f, 0.08f, 0.012f);
                    break;
                case Arrow:
                    Seg(0.1f, 0.5f, 0.86f, 0.5f, 0.03f);
                    Seg(0.88f, 0.5f, 0.66f, 0.68f, 0.03f); Seg(0.88f, 0.5f, 0.66f, 0.32f, 0.03f);
                    Seg(0.1f, 0.4f, 0.1f, 0.6f, 0.02f);
                    break;
                case Dot1: Dot(0.5f, 0.5f, 0.07f); break;
                case Dot2: Dot(0.32f, 0.5f, 0.07f); Dot(0.68f, 0.5f, 0.07f); break;
                case Dot3: Dot(0.2f, 0.5f, 0.07f); Dot(0.5f, 0.5f, 0.07f); Dot(0.8f, 0.5f, 0.07f); break;
                case Chevrons:
                    for (int i = 0; i < 3; i++)
                    {
                        float x = 0.2f + i * 0.25f;
                        Seg(x, 0.25f, x + 0.16f, 0.5f, 0.035f); Seg(x + 0.16f, 0.5f, x, 0.75f, 0.035f);
                    }
                    break;
                case Ring:
                    Arc(0.5f, 0.5f, 0.4f, 0.4f, 0f, 360f, 0.02f, 32);
                    Arc(0.5f, 0.5f, 0.28f, 0.28f, 0f, 360f, 0.01f, 24);
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * 45f * Mathf.Deg2Rad;
                        Seg(0.5f + Mathf.Cos(a) * 0.3f, 0.5f + Mathf.Sin(a) * 0.3f, 0.5f + Mathf.Cos(a) * 0.38f, 0.5f + Mathf.Sin(a) * 0.38f, 0.012f);
                    }
                    break;
            }
            t = Raster(s, w, 128, kind * 7.3f);
            cache[kind] = t;
            return t;
        }

        static Texture2D Raster(List<Vector4> segs, List<float> widths, int n, float seed)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "Glyph" };
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    Vector2 p = new Vector2((x + 0.5f) / n, (y + 0.5f) / n);
                    float a = 0f;
                    for (int i = 0; i < segs.Count; i++)
                    {
                        var sg = segs[i];
                        float wd = widths[i];
                        Vector2 A = new Vector2(sg.x, sg.y), B = new Vector2(sg.z, sg.w);
                        Vector2 ab = B - A;
                        float k = Mathf.Clamp01(Vector2.Dot(p - A, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                        float d = (p - (A + ab * k)).magnitude;
                        if (d > wd * 3.5f) continue;
                        float core = Mathf.Exp(-d * d / (2f * wd * wd * 0.35f));
                        float halo = Mathf.Exp(-d * d / (2f * wd * wd * 2.2f)) * 0.35f;
                        a = Mathf.Max(a, core + halo);
                    }
                    // brushed paint: streaky density and a few dry gaps
                    float brush = 0.7f + 0.3f * Mathf.PerlinNoise(p.x * 9f + seed, p.y * 40f + seed);
                    a = Mathf.Clamp01(a * brush) * Mathf.Clamp01(Mathf.Min(Mathf.Min(p.x, 1 - p.x), Mathf.Min(p.y, 1 - p.y)) * 20f);
                    px[y * n + x] = new Color(a, a, a, a);
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        /// <summary>A glyph quad in the parent's space. Quad faces -Z; Cull Off, so either side works.</summary>
        public static MeshRenderer Quad(string name, int kind, Transform parent, Vector3 pos, Quaternion rot, Vector2 size, Color c)
        {
            var r = Build.Shape(name, Meshes.QuadMesh, Mat(kind), parent, pos, new Vector3(size.x, size.y, 1f), rot).GetComponent<MeshRenderer>();
            TunnelKit.Additive(r, c);
            return r;
        }
    }

    /// <summary>Broken wiring: spits a spray of sparks and a crackle every few seconds.</summary>
    public class Sparker : MonoBehaviour
    {
        public Color color = new Color(1f, 0.75f, 0.4f);
        public float minGap = 1.8f, maxGap = 5f, volume = 0.2f;
        public bool flash = true;
        float t;
        void Start() { t = Random.Range(0.5f, maxGap); }
        void Update()
        {
            if ((t -= Time.deltaTime) > 0f) return;
            t = Random.Range(minGap, maxGap);
            Vector3 p = transform.position;
            Impact.Sparks(p, transform.forward, color, Random.Range(8, 20), Random.Range(1.2f, 2.2f));
            Sfx.Play(Sound.Crack, p, volume, Random.Range(1.6f, 2.1f));
            if (flash) Feel.Flash(p, color, 1.4f, 1.6f, 0.09f);
        }
    }

    /// <summary>Leaking pipe: hissing bursts of lit steam.</summary>
    public class SteamVent : MonoBehaviour
    {
        ParticleSystem ps;
        public float onTime = 1.6f, offMin = 2.5f, offMax = 6f, rate = 16f, volume = 0.18f;
        float t; bool on;

        public static SteamVent Create(Transform parent, Vector3 localPos, Vector3 localDir, Color c, float scale = 1f)
        {
            var go = new GameObject("SteamVent");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.LookRotation(localDir.sqrMagnitude > 1e-4f ? localDir.normalized : Vector3.up);
            var v = go.AddComponent<SteamVent>();
            var ps = Build.Particles("Steam", go.transform, c, 0.12f * scale, 1.1f * scale, 1.3f, 0f, 0.02f, true);
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 12f; sh.radius = 0.02f;
            var main = ps.main;
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f * scale, 0.16f * scale);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.7f * scale, 1.4f * scale);
            main.maxParticles = 40;
            main.gravityModifier = -0.04f;
            var sz = ps.sizeOverLifetime; sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.6f, 1, 3.2f));
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.25f; noise.frequency = 0.8f;
            var lv = ps.limitVelocityOverLifetime; lv.enabled = true; lv.limit = 0.5f * scale; lv.dampen = 0.08f;
            ps.Play();
            v.ps = ps;
            return v;
        }

        public void Burst(float seconds) { t = seconds; SetOn(true); }

        void Start() { t = Random.Range(0.5f, offMax); }

        void SetOn(bool v)
        {
            on = v;
            var em = ps.emission; em.rateOverTime = v ? rate : 0f;
            if (v) Sfx.Play(Sound.Whoosh, transform.position, volume, Random.Range(0.4f, 0.55f));
        }

        void Update()
        {
            if (ps == null) return;
            if ((t -= Time.deltaTime) > 0f) return;
            if (on) { SetOn(false); t = Random.Range(offMin, offMax); }
            else { SetOn(true); t = onTime * Random.Range(0.7f, 1.3f); }
        }
    }

    /// <summary>Expanding soft ring (shockwave, socket lock, mirror click).</summary>
    public class RingPulse : MonoBehaviour
    {
        LineRenderer lr;
        float t, dur, r0, r1, w;
        Color c;
        const int N = 40;

        public static void Spawn(Vector3 pos, Quaternion rot, float r0, float r1, Color c, float dur = 0.45f, float width = 0.02f)
        {
            var go = new GameObject("RingPulse");
            go.transform.SetPositionAndRotation(pos, rot);
            var p = go.AddComponent<RingPulse>();
            p.r0 = r0; p.r1 = r1; p.c = c; p.dur = Mathf.Max(0.05f, dur); p.w = width;
            p.lr = Build.Line("Ring", go.transform, c, width);
            p.lr.useWorldSpace = false;
            p.lr.loop = true;
            p.lr.positionCount = N;
            p.Update();
        }

        void Update()
        {
            t += Time.unscaledDeltaTime / dur;
            if (t >= 1f) { Destroy(gameObject); return; }
            float e = 1f - (1f - t) * (1f - t);
            float r = Mathf.Lerp(r0, r1, e);
            for (int i = 0; i < N; i++)
            {
                float a = i / (float)N * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0));
            }
            float fade = (1f - t) * (1f - t);
            lr.startColor = lr.endColor = new Color(c.r * fade, c.g * fade, c.b * fade, fade);
            lr.widthMultiplier = w * 1.6f * (1f - 0.6f * t);
        }
    }

    /// <summary>A pulse of light running along a path in a parent's space (power flowing down a cable).</summary>
    public class TravelPulse : MonoBehaviour
    {
        Vector3[] pts;
        float[] cum;
        float d, speed;
        Color c;
        LineRenderer trail;
        MeshRenderer flare;
        System.Action onArrive;
        bool arrived;
        float fade = 1f;
        const int TrailN = 8;

        public static TravelPulse Spawn(Transform parent, IList<Vector3> localPts, Color c, float speed, float size = 0.3f, System.Action onArrive = null)
        {
            if (localPts == null || localPts.Count < 2) { onArrive?.Invoke(); return null; }
            var go = new GameObject("TravelPulse");
            go.transform.SetParent(parent, false);
            var p = go.AddComponent<TravelPulse>();
            p.pts = new Vector3[localPts.Count];
            localPts.CopyTo(p.pts, 0);
            p.cum = new float[p.pts.Length];
            for (int i = 1; i < p.pts.Length; i++) p.cum[i] = p.cum[i - 1] + Vector3.Distance(p.pts[i - 1], p.pts[i]);
            p.speed = speed; p.c = c; p.onArrive = onArrive;
            p.flare = TunnelKit.Glow("PulseFlare", go.transform, Vector3.zero, c, size);
            p.trail = Build.Line("PulseTrail", parent, c, 0.012f);
            p.trail.useWorldSpace = false;
            p.trail.positionCount = TrailN;
            p.Update();
            return p;
        }

        Vector3 Eval(float x)
        {
            x = Mathf.Clamp(x, 0f, cum[cum.Length - 1]);
            for (int i = 1; i < pts.Length; i++)
                if (x <= cum[i]) return Vector3.Lerp(pts[i - 1], pts[i], (x - cum[i - 1]) / Mathf.Max(1e-5f, cum[i] - cum[i - 1]));
            return pts[pts.Length - 1];
        }

        void Update()
        {
            if (pts == null) return;
            float len = cum[cum.Length - 1];
            d += speed * Time.deltaTime;
            if (d >= len && !arrived) { arrived = true; onArrive?.Invoke(); }
            if (arrived) fade -= Time.deltaTime * 4f;
            if (fade <= 0f) { if (trail) Destroy(trail.gameObject); Destroy(gameObject); return; }
            transform.localPosition = Eval(d);
            for (int i = 0; i < TrailN; i++) trail.SetPosition(i, Eval(d - (TrailN - 1 - i) * 0.07f));
            Color tc = c * fade;
            trail.startColor = new Color(tc.r, tc.g, tc.b, 0f);
            trail.endColor = new Color(tc.r, tc.g, tc.b, fade);
            TunnelKit.Additive(flare, c * fade * (0.8f + 0.2f * Mathf.Sin(Time.time * 40f)));
        }

        void OnDestroy() { if (trail) Destroy(trail.gameObject); }
    }

    /// <summary>Spins a transform about a local axis, easing toward a target speed (rotors, rings, fans).</summary>
    public class Spinner : MonoBehaviour
    {
        public Vector3 axis = Vector3.up;
        public float speed, target, accel = 180f;
        void Update()
        {
            speed = Mathf.MoveTowards(speed, target, accel * Time.deltaTime);
            if (Mathf.Abs(speed) > 0.01f) transform.Rotate(axis, speed * Time.deltaTime, Space.Self);
        }
    }

    /// <summary>Emergency beacon light: swells as either of the rotor's two beams sweeps toward the player.</summary>
    public class BeaconPulse : MonoBehaviour
    {
        public Light l;
        public Transform rotor;
        public float baseIntensity = 0.35f, peak = 1.1f;
        void Update()
        {
            if (l == null || rotor == null || HandInput.Head == null) return;
            Vector3 to = HandInput.Head.position - rotor.position;
            to.y = 0f;
            Vector3 f = rotor.forward; f.y = 0f;
            if (to.sqrMagnitude < 1e-4f || f.sqrMagnitude < 1e-4f) { l.intensity = baseIntensity; return; }
            float d = Mathf.Abs(Vector3.Dot(f.normalized, to.normalized));   // both beams: forward and back
            l.intensity = baseIntensity + peak * Mathf.Pow(d, 6f);
        }
    }

    /// <summary>Indicator LED: blinks a renderer's glow (emissive or additive).</summary>
    public class Blinker : MonoBehaviour
    {
        public Renderer r;
        public Color color = Palette.Blue;
        public float period = 1.4f, duty = 0.12f, phase, low = 0.08f;
        public bool additive, emissive;
        int state = -1;
        void Update()
        {
            float f = Mathf.Repeat(Time.time / Mathf.Max(0.05f, period) + phase, 1f);
            int s = f < duty ? 1 : 0;
            if (s == state || r == null) return;
            state = s;
            Color c = color * (s == 1 ? 1f : low);
            if (additive) TunnelKit.Additive(r, c);
            else if (emissive) TunnelKit.Emit(r, c);
            else TunnelKit.GlowColor(r, c);
        }
    }

    /// <summary>Oscilloscope trace on a machine screen (local space, screen plane XY).</summary>
    public class ScreenWave : MonoBehaviour
    {
        LineRenderer lr;
        public float width = 0.3f, height = 0.08f, amp = 0.6f, speed = 2f, noise = 0.25f, freq = 3f, brightness = 1f;
        public Color color = Palette.Blue;
        const int N = 28;

        public static ScreenWave Create(Transform parent, Vector3 localPos, Quaternion localRot, float w, float h, Color c)
        {
            var go = new GameObject("ScreenWave");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            var s = go.AddComponent<ScreenWave>();
            s.width = w; s.height = h; s.color = c;
            s.lr = Build.Line("Trace", go.transform, c, 0.004f);
            s.lr.useWorldSpace = false;
            s.lr.positionCount = N;
            return s;
        }

        void Update()
        {
            if (lr == null) return;
            float t = Time.time * speed;
            for (int i = 0; i < N; i++)
            {
                float x = i / (N - 1f);
                float y = Mathf.Sin(x * freq * 6.283f + t) * amp + (Mathf.PerlinNoise(x * 6f + t * 1.7f, 3.1f) - 0.5f) * 2f * noise;
                lr.SetPosition(i, new Vector3((x - 0.5f) * width, Mathf.Clamp(y, -1f, 1f) * height * 0.5f, 0f));
            }
            Color c = color * brightness;
            lr.startColor = new Color(c.r, c.g, c.b, 0.15f * brightness);
            lr.endColor = new Color(c.r, c.g, c.b, brightness);
        }
    }

    /// <summary>Damped pendulum (hanging lamps, chains). Kick() sets it swinging.</summary>
    public class Swing : MonoBehaviour
    {
        public float amplitude = 4f, period = 2.2f, damping = 0.25f;
        float a, phase;
        Quaternion home;
        void Start() { home = transform.localRotation; a = amplitude; }
        public void Kick(float degrees) { a = Mathf.Max(a, degrees); }
        void Update()
        {
            phase += Time.deltaTime * Mathf.PI * 2f / period;
            a = Mathf.MoveTowards(a, amplitude * 0.25f, Time.deltaTime * damping * Mathf.Max(1f, a));
            transform.localRotation = home * Quaternion.Euler(Mathf.Sin(phase) * a, 0, Mathf.Sin(phase * 0.7f + 1f) * a * 0.5f);
        }
    }

    public static class TunnelsFxUtil
    {
        /// <summary>Dust and grit sifting down from the roof (tunnel shakes, gate slams).</summary>
        public static void DustFall(Vector3 pos, float amount = 1f, float width = 1.2f)
        {
            var ps = Build.Particles("DustFall", null, new Color(0.5f, 0.55f, 0.62f, 0.25f), 0.05f, 0.1f, 1.8f, 0, 0.1f, false);
            ps.transform.position = pos;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(width, 0.05f, width * 0.6f);
            var main = ps.main;
            main.gravityModifier = 0.25f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.06f);
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
            ps.Emit(Mathf.Clamp((int)(30 * amount), 4, 90));
            Object.Destroy(ps.gameObject, 3f);
        }

        /// <summary>Soft light-pool decal on a surface (fake bounce light; helps dark floors read on the glasses).</summary>
        public static MeshRenderer Pool(Transform parent, Vector3 pos, Quaternion rot, float size, Color c)
        {
            var r = Build.Shape("LightPool", Meshes.QuadMesh, Mats.Soft(Color.white), parent, pos, new Vector3(size, size, 1f), rot).GetComponent<MeshRenderer>();
            TunnelKit.Additive(r, c);
            return r;
        }
    }
}
