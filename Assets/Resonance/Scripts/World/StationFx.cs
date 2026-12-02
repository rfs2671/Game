using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Electric arc between two points: a jagged soft-glow line re-struck ~20 times a second, a white-hot core inside a
    /// coloured glow, and contact glows at both ends. Intensity 0 hides it.
    /// </summary>
    public class StnArc : MonoBehaviour
    {
        public Transform from, to;
        public Vector3 fromPoint, toPoint;   // world, used when the transforms are null
        public Color color = Palette.Red;
        public float intensity, jag = 0.035f, rate = 22f, width = 0.01f;
        public bool crackle;
        LineRenderer glow, core;
        MeshRenderer endA, endB;
        Vector3[] pts, offs;
        float next, nextSound;

        public static StnArc Create(Transform parent, Color c, float width = 0.01f, int segments = 9)
        {
            var go = new GameObject("Arc");
            go.transform.SetParent(parent, false);
            var a = go.AddComponent<StnArc>();
            a.color = c;
            a.width = width;
            a.pts = new Vector3[segments];
            a.offs = new Vector3[segments];
            a.glow = Build.Line("ArcGlow", go.transform, c, width * 3.2f);
            a.core = Build.Line("ArcCore", go.transform, Color.white, width);
            a.glow.positionCount = a.core.positionCount = segments;
            a.endA = StnKit.Halo("ArcEndA", go.transform, Vector3.zero, Color.white, 0.09f);
            a.endB = StnKit.Halo("ArcEndB", go.transform, Vector3.zero, Color.white, 0.09f);
            a.SetVisible(false);
            return a;
        }

        void SetVisible(bool on)
        {
            if (glow.enabled == on) return;
            glow.enabled = core.enabled = on;
            endA.enabled = endB.enabled = on;
        }

        void Update()
        {
            if (intensity <= 0.01f) { SetVisible(false); return; }
            SetVisible(true);
            Vector3 a = from != null ? from.position : fromPoint, b = to != null ? to.position : toPoint;
            Vector3 d = b - a;
            float len = d.magnitude;
            if (Time.time >= next)
            {
                next = Time.time + 1f / rate * Random.Range(0.6f, 1.4f);
                Vector3 dir = len > 1e-4f ? d / len : Vector3.up;
                Vector3 s1 = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up).normalized, s2 = Vector3.Cross(dir, s1);
                for (int i = 0; i < offs.Length; i++)
                {
                    float k = i / (offs.Length - 1f);
                    float env = Mathf.Sin(k * Mathf.PI);
                    offs[i] = (s1 * Random.Range(-1f, 1f) + s2 * Random.Range(-1f, 1f)) * jag * env * Mathf.Clamp(len * 3f, 0.3f, 1.6f);
                }
                if (crackle && Time.time > nextSound && intensity > 0.3f)
                {
                    nextSound = Time.time + Random.Range(0.25f, 0.7f);
                    StnKit.OneShot("dist_electric_arc", (a + b) * 0.5f, 0.12f + intensity * 0.18f, Random.Range(1.3f, 1.8f));
                }
            }
            for (int i = 0; i < pts.Length; i++) pts[i] = Vector3.Lerp(a, b, i / (pts.Length - 1f)) + offs[i];
            glow.SetPositions(pts);
            core.SetPositions(pts);
            float flick = intensity * Random.Range(0.7f, 1.1f);
            Color g = color * flick; g.a = Mathf.Clamp01(flick);
            glow.startColor = glow.endColor = g;
            Color w = Color.Lerp(color, Color.white, 0.7f) * flick; w.a = Mathf.Clamp01(flick);
            core.startColor = core.endColor = w;
            endA.transform.position = a; endB.transform.position = b;
            StnKit.Tint(endA, color * flick * 0.8f);
            StnKit.Tint(endB, color * flick * 0.8f);
        }
    }

    /// <summary>Rises an object out of the floor (or slides it in from an offset) with a slight overshoot and settle.</summary>
    public class StnRise : MonoBehaviour
    {
        Vector3 home, offset;
        float t, delay, duration, overshoot;
        bool started, dust;
        System.Action done;

        public static StnRise Begin(Transform tr, Vector3 offset, float duration, float delay = 0f, bool dust = true, System.Action done = null, float overshoot = 0.9f)
        {
            var r = tr.gameObject.AddComponent<StnRise>();
            r.home = tr.localPosition;
            r.offset = offset;
            r.duration = Mathf.Max(0.05f, duration);
            r.delay = delay;
            r.dust = dust;
            r.done = done;
            r.overshoot = overshoot;
            tr.localPosition = r.home + offset;
            return r;
        }

        void Update()
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01((t - delay) / duration);
            if (k > 0f && !started)
            {
                started = true;
                if (dust)
                {
                    Vector3 p = transform.parent != null ? transform.parent.TransformPoint(new Vector3(home.x, 0.03f, home.z)) : home;
                    Impact.Dust(p, 0.6f);
                    Impact.Debris(p, Vector3.up, 3, 0.5f);
                }
            }
            float e = StnKit.EaseOutBack(k, overshoot);
            transform.localPosition = home + offset * (1f - e);
            if (k >= 1f)
            {
                transform.localPosition = home;
                done?.Invoke();
                Destroy(this);
            }
        }
    }

    /// <summary>
    /// Sends a console back into the floor once its job is done: a small lift as the locks let go, then it grinds
    /// down with a shudder, dust and a rumble, and is removed. Keeps the hall clear for the fights that follow.
    /// </summary>
    public class StnSink : MonoBehaviour
    {
        Vector3 home;
        float t, delay, duration, depth, phase;
        bool started;

        public static void Begin(Transform tr, float depth, float duration, float delay = 0f)
        {
            if (tr == null || tr.GetComponent<StnSink>() != null) return;
            var rise = tr.GetComponent<StnRise>();
            if (rise != null) Destroy(rise);
            var s = tr.gameObject.AddComponent<StnSink>();
            s.home = tr.localPosition;
            s.depth = depth;
            s.duration = Mathf.Max(0.1f, duration);
            s.delay = delay;
            s.phase = Random.value * 10f;
        }

        void Update()
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01((t - delay) / duration);
            if (k <= 0f) return;
            if (!started)
            {
                started = true;
                Vector3 p = transform.parent != null ? transform.parent.TransformPoint(new Vector3(home.x, 0.03f, home.z)) : home;
                Impact.Dust(p, 0.5f);
                Impact.Debris(p, Vector3.up, 2, 0.4f);
                Sfx.Play(Sound.Rumble, p, 0.4f, 1.3f);
                Sfx.Play(Sound.Pull, p, 0.3f, 0.6f);
            }
            const float LiftEnd = 0.14f;
            float lift = k < LiftEnd ? Mathf.Sin(k / LiftEnd * Mathf.PI * 0.5f) * 0.025f : 0.025f * (1f - (k - LiftEnd) / (1f - LiftEnd));
            float u = k < LiftEnd ? 0f : (k - LiftEnd) / (1f - LiftEnd);
            float down = u * u * (3f - 2f * u);
            float shudder = k > LiftEnd && k < 0.95f ? Mathf.Sin(Time.time * 47f + phase) * 0.0025f : 0f;
            transform.localPosition = home + Vector3.up * (lift - depth * down) + Vector3.right * shudder;
            if (k >= 1f) Destroy(gameObject);
        }
    }

    /// <summary>Grows an object from nothing to its scale (or shrinks it away and removes it) with an eased overshoot.</summary>
    public class StnGrow : MonoBehaviour
    {
        Vector3 target;
        float t, duration, delay;
        bool shrink;

        public static StnGrow In(Transform tr, float duration, float delay = 0f)
        {
            var g = tr.gameObject.AddComponent<StnGrow>();
            g.target = tr.localScale;
            g.duration = duration;
            g.delay = delay;
            tr.localScale = Vector3.zero;
            return g;
        }

        public static void Out(Transform tr, float duration)
        {
            if (tr == null) return;
            var g = tr.gameObject.AddComponent<StnGrow>();
            g.target = tr.localScale;
            g.duration = duration;
            g.shrink = true;
        }

        void Update()
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01((t - delay) / Mathf.Max(0.01f, duration));
            if (shrink)
            {
                float e = k < 0.25f ? 1f + k * 0.4f : (1.1f) * (1f - StnKit.Smooth((k - 0.25f) / 0.75f));
                transform.localScale = target * e;
                if (k >= 1f) Destroy(gameObject);
                return;
            }
            transform.localScale = target * StnKit.EaseOutBack(k, 1.6f);
            if (k >= 1f) { transform.localScale = target; Destroy(this); }
        }
    }

    /// <summary>Constant spin (tape reels, gyro rings, restraint rings), with optional wobble.</summary>
    public class StnSpin : MonoBehaviour
    {
        public Vector3 axis = Vector3.up;
        public float speed = 30f, wobble;
        float phase;
        Quaternion baseRot;
        void Start() { baseRot = transform.localRotation; phase = Random.value * 10f; }
        void Update()
        {
            baseRot = baseRot * Quaternion.AngleAxis(speed * Time.deltaTime, axis);
            transform.localRotation = wobble > 0f ? baseRot * Quaternion.Euler(Mathf.Sin(Time.time * 0.7f + phase) * wobble, 0, Mathf.Cos(Time.time * 0.53f + phase) * wobble) : baseRot;
        }
    }

    /// <summary>Expanding ring of light across the floor (shockwaves, discharges).</summary>
    public class StnShockRing : MonoBehaviour
    {
        LineRenderer ring;
        MeshRenderer glow;
        float t, duration, maxR;
        Color col;
        readonly Vector3[] pts = new Vector3[48];

        public static void Spawn(Vector3 worldPos, Color c, float maxRadius, float duration)
        {
            var go = new GameObject("ShockRing");
            go.transform.position = worldPos + Vector3.up * 0.02f;
            go.transform.rotation = Arena.Placed ? Arena.Root.rotation : Quaternion.identity;
            var s = go.AddComponent<StnShockRing>();
            s.col = c; s.maxR = maxRadius; s.duration = duration;
            s.ring = Build.Line("Ring", go.transform, c, 0.03f);
            s.ring.useWorldSpace = false;
            s.ring.loop = true;
            s.ring.positionCount = 48;
            var g = Build.Shape("Glow", Meshes.QuadMesh, new Material(Mats.Soft(c)), go.transform, Vector3.zero, Vector3.one, Quaternion.Euler(90, 0, 0));
            s.glow = g.GetComponent<MeshRenderer>();
        }

        void Update()
        {
            t += Time.unscaledDeltaTime / duration;
            if (t >= 1f) { Destroy(gameObject); return; }
            float e = 1f - (1f - t) * (1f - t) * (1f - t);
            float r = 0.05f + maxR * e;
            for (int i = 0; i < 48; i++)
            {
                float a = i / 48f * Mathf.PI * 2f;
                pts[i] = new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r);
            }
            ring.SetPositions(pts);
            float fade = (1f - t) * (1f - t);
            Color c = col * fade; c.a = fade;
            ring.startColor = ring.endColor = c;
            ring.widthMultiplier = 0.05f * (1f - t * 0.6f);
            glow.transform.localScale = Vector3.one * r * 2.2f;
            var m = glow.sharedMaterial;
            m.SetColor("_TintColor", col * 0.25f * fade);
            m.SetColor("_Color", col * 0.5f * fade);
        }

        void OnDestroy() { if (glow != null && glow.sharedMaterial != null) Destroy(glow.sharedMaterial); }
    }

    /// <summary>Heavy rubber cable that sags between two points, rebuilt every frame; optional pulses of light
    /// running along it (power flowing).</summary>
    public class StnCable : MonoBehaviour
    {
        public Transform a, b;
        public float length = 1.4f, radius = 0.012f;
        public float floorY;                // world height of the floor
        public float pulse;                 // 0..1, light running from b to a
        public Color pulseColor = new Color(1f, 0.6f, 0.25f);
        const int N = 14, Sides = 6;
        Mesh mesh;
        Vector3[] verts, norms, pts;
        MeshRenderer[] beads;
        float beadT;

        public static StnCable Create(Transform parent, Transform a, Transform b, float length, float radius, Material mat)
        {
            var go = new GameObject("Cable");
            go.transform.SetParent(parent, false);
            var c = go.AddComponent<StnCable>();
            c.a = a; c.b = b; c.length = length; c.radius = radius;
            c.floorY = Arena.Placed ? Arena.Root.position.y : 0f;
            c.mesh = new Mesh { name = "Cable" };
            c.mesh.MarkDynamic();
            c.verts = new Vector3[N * Sides];
            c.norms = new Vector3[N * Sides];
            c.pts = new Vector3[N];
            var tris = new List<int>();
            for (int i = 0; i + 1 < N; i++)
                for (int j = 0; j < Sides; j++)
                {
                    int j1 = (j + 1) % Sides;
                    int a0 = i * Sides + j, a1 = i * Sides + j1, b0 = (i + 1) * Sides + j, b1 = (i + 1) * Sides + j1;
                    tris.Add(a0); tris.Add(b0); tris.Add(a1);
                    tris.Add(a1); tris.Add(b0); tris.Add(b1);
                }
            c.mesh.vertices = c.verts;
            c.mesh.normals = c.norms;
            c.mesh.SetTriangles(tris, 0);
            go.AddComponent<MeshFilter>().sharedMesh = c.mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            c.beads = new MeshRenderer[2];
            for (int i = 0; i < 2; i++) { c.beads[i] = StnKit.Halo("Pulse", go.transform, Vector3.zero, Color.white, 0.07f); c.beads[i].enabled = false; }
            c.Rebuild();
            return c;
        }

        void LateUpdate()
        {
            // folding away (zero scale): the inverse transform is singular
            if (a != null && b != null && transform.lossyScale.sqrMagnitude > 1e-6f) Rebuild();
        }

        void OnDestroy() { if (mesh != null) Destroy(mesh); }

        void Rebuild()
        {
            if (a == null || b == null) return;
            Vector3 pa = transform.InverseTransformPoint(a.position), pb = transform.InverseTransformPoint(b.position);
            float d = Vector3.Distance(pa, pb);
            float sag = 0.5f * Mathf.Sqrt(Mathf.Max(0f, length * length - d * d));
            float floorLocal = transform.InverseTransformPoint(new Vector3(0, floorY + radius, 0)).y;
            for (int i = 0; i < N; i++)
            {
                float s = i / (N - 1f);
                Vector3 p = Vector3.Lerp(pa, pb, s) + Vector3.down * sag * 4f * s * (1f - s);
                p.y = Mathf.Max(p.y, floorLocal);
                pts[i] = p;
            }
            Vector3 prev = Vector3.up;
            for (int i = 0; i < N; i++)
            {
                Vector3 fwd = (i == N - 1 ? pts[i] - pts[i - 1] : pts[i + 1] - pts[i]);
                fwd = fwd.sqrMagnitude > 1e-8f ? fwd.normalized : Vector3.forward;
                Vector3 side = Vector3.Cross(fwd, prev);
                if (side.sqrMagnitude < 1e-6f) side = Vector3.Cross(fwd, Vector3.right);
                side.Normalize();
                Vector3 up = Vector3.Cross(side, fwd);
                prev = up;
                for (int j = 0; j < Sides; j++)
                {
                    float ang = j / (float)Sides * Mathf.PI * 2f;
                    Vector3 n = side * Mathf.Cos(ang) + up * Mathf.Sin(ang);
                    verts[i * Sides + j] = pts[i] + n * radius;
                    norms[i * Sides + j] = n;
                }
            }
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.RecalculateBounds();

            bool show = pulse > 0.01f;
            beadT += Time.deltaTime * 0.9f;
            for (int k = 0; k < beads.Length; k++)
            {
                if (beads[k].enabled != show) beads[k].enabled = show;
                if (!show) continue;
                float s = 1f - Mathf.Repeat(beadT + k * 0.5f, 1f);
                int i = Mathf.Clamp(Mathf.FloorToInt(s * (N - 1)), 0, N - 2);
                float f = s * (N - 1) - i;
                beads[k].transform.localPosition = Vector3.Lerp(pts[i], pts[i + 1], f);
                float fade = Mathf.Sin(s * Mathf.PI);
                StnKit.Tint(beads[k], pulseColor * pulse * fade);
            }
        }
    }

    /// <summary>Fading afterimage: soft red ghosts left where the Mimic's body was a moment ago.</summary>
    public class StnGhost : MonoBehaviour
    {
        Material mat;
        Color col;
        float t, duration;

        public static void Spawn(Vector3[] points, Color c, float size, float duration)
        {
            var go = new GameObject("Afterimage");
            var g = go.AddComponent<StnGhost>();
            g.mat = new Material(Mats.Soft(c));
            g.col = c;
            g.duration = duration;
            foreach (var p in points)
            {
                var q = Build.Shape("Ghost", Meshes.QuadMesh, g.mat, go.transform, p, Vector3.one * size * Random.Range(0.7f, 1.3f));
                q.AddComponent<Billboard>();
            }
        }

        void Update()
        {
            t += Time.deltaTime / duration;
            if (t >= 1f) { Destroy(gameObject); return; }
            float k = (1f - t) * (1f - t);
            mat.SetColor("_TintColor", col * 0.5f * k);
            mat.SetColor("_Color", col * k);
            transform.position += Vector3.up * Time.deltaTime * 0.05f;
        }

        void OnDestroy() { if (mat != null) Destroy(mat); }
    }

    /// <summary>
    /// The station's floating paperwork (and one office chair): sheets drift in slow eddies, flutter and turn. Now and
    /// then the whole field stops dead, perfectly still, then carries on. It can be drawn into orbit around an
    /// attractor (the Mimic), burst outward, or released so every sheet drops to the floor.
    /// </summary>
    public class StnPapers : MonoBehaviour
    {
        class Sheet
        {
            public Transform t;
            public Vector3 home, pos, vel, axis;
            public float r, a, speed, bob, phase, spin, pull, landY;
            public int eddy;
            public bool heavy, down;
            public Quaternion rot, landRot;
        }

        readonly List<Sheet> sheets = new List<Sheet>();
        public Vector3[] eddies = new Vector3[0];
        Transform attractor;
        float attractStrength, freezeUntil, nextStill = 20f, clock;
        bool dropped;

        public static StnPapers Create(Transform parent, Vector3[] eddies, int count, int seed)
        {
            var go = new GameObject("Papers");
            go.transform.SetParent(parent, false);
            var p = go.AddComponent<StnPapers>();
            p.eddies = eddies;
            p.nextStill = Time.time + Random.Range(14f, 24f);
            var rnd = new System.Random(seed);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            var mesh = StnKit.BevelBox(new Vector3(0.21f, 0.297f, 0.0015f), 0.0004f);
            for (int i = 0; i < count; i++)
            {
                int e = i % Mathf.Max(1, eddies.Length);
                var go2 = Build.Shape("Sheet", mesh, StnKit.Paper(i), go.transform, Vector3.zero, Vector3.one * R(0.85f, 1.1f),
                    Quaternion.Euler(R(0, 360), R(0, 360), R(0, 360)));
                var s = new Sheet
                {
                    t = go2.transform, eddy = e, r = R(0.35f, 1.4f), a = R(0, Mathf.PI * 2f), speed = R(0.08f, 0.22f) * (rnd.Next(2) == 0 ? 1 : -1),
                    bob = R(0.15f, 0.6f), phase = R(0, 10f), spin = R(8f, 30f), axis = new Vector3(R(-1, 1), R(-1, 1), R(-1, 1)).normalized,
                    landY = 0.003f + R(0f, 0.004f)
                };
                s.home = new Vector3(0, R(-0.6f, 0.9f), 0);
                s.rot = go2.transform.localRotation;
                s.landRot = Quaternion.Euler(0, R(0, 360), 0) * Quaternion.Euler(90, 0, 0);
                s.pos = eddies.Length > 0 ? eddies[e] + new Vector3(Mathf.Cos(s.a) * s.r, s.home.y, Mathf.Sin(s.a) * s.r) : Vector3.zero;
                go2.transform.localPosition = s.pos;
                p.sheets.Add(s);
            }
            return p;
        }

        /// <summary>Adds a heavy floating object (the chair) to the field: it drifts slowly and crashes down on Drop().</summary>
        public void AddHeavy(Transform t, float landY, Quaternion landRot)
        {
            var s = new Sheet { t = t, heavy = true, pos = t.localPosition, rot = t.localRotation, home = t.localPosition, landY = landY, landRot = landRot,
                speed = 0.05f, bob = 0.08f, phase = Random.value * 10f, spin = 4f, axis = Vector3.up, eddy = -1 };
            sheets.Add(s);
        }

        public void Freeze(float seconds) { freezeUntil = Mathf.Max(freezeUntil, Time.time + seconds); }
        public bool Frozen => Time.time < freezeUntil;
        public void SetAttractor(Transform t, float strength) { attractor = t; attractStrength = strength; }

        /// <summary>Blast sheets outward from a world point.</summary>
        public void Burst(Vector3 world, float strength)
        {
            Vector3 c = transform.InverseTransformPoint(world);
            foreach (var s in sheets)
            {
                if (s.down) continue;
                Vector3 d = s.pos - c;
                float dist = d.magnitude;
                if (dist > 6f) continue;
                s.vel += (d / Mathf.Max(0.3f, dist) + Vector3.up * 0.3f) * strength * (s.heavy ? 0.2f : 1f) * (1f - dist / 6f);
            }
            freezeUntil = 0;
        }

        /// <summary>The influence ends: everything falls.</summary>
        public void Drop()
        {
            if (dropped) return;
            dropped = true;
            freezeUntil = 0;
            attractor = null;
            foreach (var s in sheets) s.vel = new Vector3(Random.Range(-0.2f, 0.2f), Random.Range(-0.2f, 0.4f), Random.Range(-0.2f, 0.2f));
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (transform.lossyScale.sqrMagnitude < 1e-6f) return;   // folding away
            if (Time.time < freezeUntil) return;          // dead still: not a flutter
            if (!dropped && attractor == null && Time.time > nextStill)
            {
                nextStill = Time.time + Random.Range(18f, 34f);
                freezeUntil = Time.time + Random.Range(2.2f, 3.6f);
                return;
            }
            clock += dt;
            Vector3 attractLocal = attractor != null ? transform.InverseTransformPoint(attractor.position + Vector3.up * 1.4f) : Vector3.zero;
            foreach (var s in sheets)
            {
                if (s.t == null) continue;
                if (dropped)
                {
                    if (s.down) continue;
                    // Paper falls slowly and swings; the chair drops like what it is.
                    float g = s.heavy ? 9f : 1.4f;
                    s.vel += Vector3.down * g * dt;
                    if (!s.heavy)
                    {
                        s.vel = Vector3.Lerp(s.vel, new Vector3(Mathf.Sin(clock * 3f + s.phase) * 0.35f, Mathf.Max(s.vel.y, -0.55f), Mathf.Cos(clock * 2.3f + s.phase) * 0.25f), dt * 3f);
                        s.t.localRotation = Quaternion.Slerp(s.t.localRotation, s.landRot * Quaternion.Euler(Mathf.Sin(clock * 4f + s.phase) * 25f, 0, 0), dt * 2.2f);
                    }
                    else s.t.localRotation = Quaternion.Slerp(s.t.localRotation, s.landRot, dt * 3f);
                    s.pos += s.vel * dt;
                    if (s.pos.y <= s.landY)
                    {
                        s.pos.y = s.landY;
                        s.down = true;
                        s.t.localRotation = s.landRot;
                        if (s.heavy)
                        {
                            Vector3 w = transform.TransformPoint(s.pos);
                            Sfx.Play(Sound.Hit, w, 1f, 0.6f);
                            Sfx.Play(Sound.Debris, w, 0.5f, 1.2f);
                            Impact.Dust(w, 0.8f);
                            Feel.Shake(0.006f);
                        }
                    }
                    s.t.localPosition = s.pos;
                    continue;
                }

                Vector3 goal;
                if (s.heavy) goal = s.home + new Vector3(Mathf.Sin(clock * 0.21f + s.phase) * 0.12f, Mathf.Sin(clock * 0.37f + s.phase) * s.bob, Mathf.Cos(clock * 0.17f + s.phase) * 0.1f);
                else
                {
                    s.a += s.speed * dt;
                    Vector3 c = eddies.Length > 0 ? eddies[s.eddy] : Vector3.zero;
                    goal = c + new Vector3(Mathf.Cos(s.a) * s.r, s.home.y + Mathf.Sin(clock * 0.4f + s.phase) * s.bob, Mathf.Sin(s.a) * s.r * 0.7f);
                }
                if (attractor != null && !s.heavy)
                {
                    float near = 1f - Mathf.Clamp01((Vector3.Distance(s.pos, attractLocal) - 1f) / 5f);
                    s.pull = Mathf.MoveTowards(s.pull, attractStrength * near, dt * 0.6f);
                    if (s.pull > 0.001f)
                    {
                        float ang = clock * (0.9f + s.speed * 3f) + s.phase;
                        Vector3 orbit = attractLocal + new Vector3(Mathf.Cos(ang) * (0.7f + s.r * 0.5f), Mathf.Sin(ang * 0.7f) * 0.8f, Mathf.Sin(ang) * (0.5f + s.r * 0.3f));
                        goal = Vector3.Lerp(goal, orbit, s.pull);
                    }
                }
                else s.pull = Mathf.MoveTowards(s.pull, 0f, dt * 0.3f);
                s.vel = Vector3.Lerp(s.vel, Vector3.zero, dt * 1.2f);
                s.pos = Vector3.Lerp(s.pos, goal, dt * (s.heavy ? 0.4f : 0.9f)) + s.vel * dt;
                s.t.localPosition = s.pos;
                s.t.localRotation = s.t.localRotation * Quaternion.AngleAxis(s.spin * dt * (1f + s.pull * 3f), s.axis);
            }
        }
    }

    /// <summary>
    /// Where a creature is about to break through: the floor glows from beneath, chips lift and spin, a column of red
    /// light climbs out of the ground with a rumble. Then the chips are thrown aside and the glow dies away.
    /// </summary>
    public class StnPortent : MonoBehaviour
    {
        public bool Done { get; private set; }
        MeshRenderer pool, shaft;
        Material poolMat;
        readonly List<Transform> chips = new List<Transform>();
        readonly List<Vector3> chipHome = new List<Vector3>();
        Light glowLight;
        bool countedLight;
        Color col;
        float t, duration;
        static int live;

        public static StnPortent Spawn(Vector3 world, Color c, float duration)
        {
            var go = new GameObject("Portent");
            go.transform.position = world;
            go.transform.rotation = Arena.Placed ? Arena.Root.rotation : Quaternion.identity;
            var p = go.AddComponent<StnPortent>();
            p.col = c;
            p.duration = duration;
            p.poolMat = new Material(Mats.Soft(c));
            p.pool = Build.Shape("Glow", Meshes.QuadMesh, p.poolMat, go.transform, Vector3.up * 0.015f, Vector3.one * 0.1f, Quaternion.Euler(90, 0, 0)).GetComponent<MeshRenderer>();
            p.shaft = Build.Shaft("Rise", go.transform, Vector3.up * 0.02f, Vector3.up, 2.4f, 0.55f, c, 1f, 0.6f).GetComponent<MeshRenderer>();
            StnKit.ShaftLevel(p.shaft, c, 0f);
            var chipMat = Mats.Veined(Palette.StoneLight * 0.8f, c * 1.4f, Surface.Concrete);
            for (int i = 0; i < 7; i++)
            {
                float a = i / 7f * Mathf.PI * 2f + Random.value * 0.5f;
                Vector3 home = new Vector3(Mathf.Cos(a), 0.03f, Mathf.Sin(a)) * Random.Range(0.25f, 0.6f);
                var ch = Build.Shape("Chip", Meshes.Rock(Random.Range(0, 12)), chipMat, go.transform, home, Vector3.one * Random.Range(0.06f, 0.13f), Random.rotation);
                p.chips.Add(ch.transform);
                p.chipHome.Add(home);
            }
            if (live < 2)
            {
                p.glowLight = new GameObject("PortentLight").AddComponent<Light>();
                p.glowLight.transform.SetParent(go.transform, false);
                p.glowLight.transform.localPosition = Vector3.up * 0.4f;
                p.glowLight.type = LightType.Point;
                p.glowLight.color = c;
                p.glowLight.range = 2.6f;
                p.glowLight.intensity = 0f;
                p.glowLight.shadows = LightShadows.None;
                p.countedLight = true;
                live++;
            }
            Sfx.Play(Sound.Rumble, world, 0.55f, 1.35f);
            Impact.Dust(world + Vector3.up * 0.03f, 0.5f);
            return p;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            t += dt;
            float k = Mathf.Clamp01(t / duration);
            float pulse = 0.75f + 0.25f * Mathf.Sin(t * (8f + k * 14f));
            if (!Done)
            {
                pool.transform.localScale = Vector3.one * (0.3f + 1.3f * StnKit.Smooth(k));
                poolMat.SetColor("_TintColor", col * 0.35f * k * pulse);
                StnKit.ShaftLevel(shaft, col, 0.28f * k * k * pulse);
                if (glowLight) glowLight.intensity = 2.2f * k * pulse;
                for (int i = 0; i < chips.Count; i++)
                {
                    float lift = StnKit.Smooth(Mathf.Clamp01(k * 1.4f - i * 0.05f)) * (0.12f + 0.06f * i);
                    chips[i].localPosition = chipHome[i] + Vector3.up * lift + Random.insideUnitSphere * 0.006f * k;
                    chips[i].Rotate(40f * dt, 70f * dt, 0, Space.Self);
                }
                if (Random.value < dt * 6f * k) Impact.Sparks(transform.position + Vector3.up * 0.05f, Vector3.up, col, 6, 1.5f);
                if (k >= 1f)
                {
                    Done = true;
                    t = 0f;
                    foreach (var ch in chips)
                    {
                        ch.SetParent(null, true);
                        var rb = ch.gameObject.AddComponent<Rigidbody>();
                        ch.gameObject.AddComponent<BoxCollider>();
                        Vector3 outDir = (ch.position - transform.position); outDir.y = 0;
                        Phys.SetVel(rb, (outDir.normalized * 1.6f + Vector3.up * 2.2f) * Random.Range(0.7f, 1.2f));
                        rb.angularVelocity = Random.insideUnitSphere * 10f;
                        ch.gameObject.AddComponent<ShrinkAndDie>().Begin(Random.Range(1.2f, 2f), 0.5f);
                    }
                    chips.Clear();
                }
                return;
            }
            // After the break-through: the glow sinks back into the floor.
            float f = 1f - Mathf.Clamp01(t / 0.9f);
            poolMat.SetColor("_TintColor", col * 0.35f * f);
            StnKit.ShaftLevel(shaft, col, 0.3f * f * f);
            if (glowLight) glowLight.intensity = 2.5f * f;
            if (f <= 0f) Destroy(gameObject);
        }

        void OnDestroy()
        {
            if (poolMat != null) Destroy(poolMat);
            if (countedLight) { countedLight = false; live = Mathf.Max(0, live - 1); }
        }
    }

    /// <summary>One-shot station effects.</summary>
    public static class StnFx
    {
        /// <summary>Burst of steam or pressurised gas (pale, soft, expanding).</summary>
        public static void Steam(Vector3 pos, Vector3 dir, float size = 1f, int count = 14)
        {
            var ps = Build.Particles("Steam", null, new Color(0.75f, 0.8f, 0.85f, 0.22f), 0.12f * size, 1.4f * size, 1.4f, 0, 0.03f, false);
            ps.transform.position = pos;
            ps.transform.rotation = Quaternion.LookRotation(dir.sqrMagnitude > 1e-4f ? dir : Vector3.up);
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 18f; sh.radius = 0.02f;
            var main = ps.main;
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f * size, 0.2f * size);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f * size, 1.6f * size);
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.6f);
            main.gravityModifier = -0.05f;
            var sz = ps.sizeOverLifetime; sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0, 0.4f, 1, 3.2f));
            var lv = ps.limitVelocityOverLifetime; lv.enabled = true; lv.limit = 0.25f; lv.dampen = 0.08f;
            ps.Emit(count);
            Object.Destroy(ps.gameObject, 2.2f);
        }

        /// <summary>A pane bursting: thin glinting shards thrown along `push`, tumbling, then crumbling away.</summary>
        public static void ShatterGlass(Vector3 centre, Quaternion rot, Vector2 size, Vector3 push, Color tint, int count = 16)
        {
            var mat = StnKit.Glass(tint);
            for (int i = 0; i < count; i++)
            {
                Vector3 lp = new Vector3(Random.Range(-0.5f, 0.5f) * size.x, Random.Range(-0.5f, 0.5f) * size.y, 0);
                var go = Build.Shape("GlassShard", Meshes.QuadMesh, mat, null, centre + rot * lp,
                    new Vector3(Random.Range(0.04f, 0.14f), Random.Range(0.05f, 0.2f), 1f), rot * Quaternion.Euler(0, 0, Random.Range(0, 360f)));
                var rb = go.AddComponent<Rigidbody>();
                rb.mass = 0.05f;
                var col = go.AddComponent<BoxCollider>();
                col.size = new Vector3(1f, 1f, 0.05f);
                Phys.SetVel(rb, push * Random.Range(0.6f, 1.4f) + Random.insideUnitSphere * 1.2f + Vector3.up * Random.Range(0f, 1.5f));
                rb.angularVelocity = Random.insideUnitSphere * 16f;
                go.AddComponent<ShrinkAndDie>().Begin(Random.Range(1.6f, 2.6f), 0.4f);
            }
            Impact.Sparks(centre, push.normalized, Color.Lerp(tint, Color.white, 0.6f), 40, 3f);
            Sfx.Play(Sound.Crack, centre, 1f, 1.7f);
            Sfx.Play(Sound.Debris, centre, 0.7f, 1.6f);
        }
    }
}
