using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Visual building blocks for the Fracture Chamber and The Formation: tinted soft glows and flares (so a light can
    /// breathe and fade without a material per object), dust rings, blast waves and ember bursts. Everything is additive
    /// and soft-edged: on the glasses it reads as light in the room, never as a flat shape.
    /// </summary>
    public static class CFx
    {
        static MaterialPropertyBlock mpb;

        /// <summary>Per-renderer colour for the additive materials (built-in _TintColor, URP _BaseColor).</summary>
        public static void Tint(Renderer r, Color c)
        {
            if (r == null) return;
            if (mpb == null) mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            mpb.SetColor("_TintColor", c * 0.5f);
            mpb.SetColor("_BaseColor", c);
            mpb.SetColor("_Color", c);
            r.SetPropertyBlock(mpb);
        }

        /// <summary>Soft radial glow quad (lying flat with rot = Euler(90,0,0), or a billboard).</summary>
        public static MeshRenderer Glow(string name, Transform parent, Vector3 localPos, Quaternion rot, Vector3 scale, Color c, bool billboard = false)
        {
            var go = Build.Shape(name, Meshes.QuadMesh, Mats.Soft(Color.white), parent, localPos, scale, rot);
            if (billboard) go.AddComponent<Billboard>();
            var r = go.GetComponent<MeshRenderer>();
            Tint(r, c);
            return r;
        }

        /// <summary>Lens flare (billboard) whose colour can be animated per renderer.</summary>
        public static MeshRenderer Flare(string name, Transform parent, Vector3 localPos, Color c, float size)
        {
            var go = Fixtures.Flare(name, parent, localPos, Color.white, size);
            var r = go.GetComponent<MeshRenderer>();
            Tint(r, c);
            return r;
        }

        /// <summary>Volumetric cone with its own material instance so its intensity can be animated.</summary>
        public static Material ShaftInstance(Transform parent, Vector3 localPos, Vector3 dir, float length, float radius, Color c, float intensity,
            float topRatio, out GameObject go)
        {
            go = Build.Shaft("Shaft", parent, localPos, dir, length, radius, c, intensity, topRatio);
            var r = go.GetComponent<MeshRenderer>();
            var m = new Material(r.sharedMaterial);
            r.sharedMaterial = m;
            go.AddComponent<DestroyMaterialWith>().m = m;
            return m;
        }

        public static void SetShaft(Material m, Color c, float intensity)
        {
            if (m == null) return;
            m.SetFloat("_Intensity", intensity);
            m.SetColor("_Color", c);
            m.SetColor("_TintColor", c * intensity * 0.125f);
        }

        /// <summary>Ground-hugging ring of dust rolling outward from a point (shockwaves, slams, eruptions).</summary>
        public static void DustRing(Vector3 centre, Color c, float speed, int count, float size, float life = 1.4f)
        {
            var ps = Build.Particles("DustRing", null, c, size, speed, life, 0, 0.2f, false);
            ps.transform.position = centre + Vector3.up * 0.05f;
            ps.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);   // local +Z (emission axis) points up
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = 0.25f; sh.radiusThickness = 0.2f;
            var main = ps.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.6f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size * 1.3f);
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life);
            main.gravityModifier = -0.015f;
            main.maxParticles = Mathf.Max(count, 10);
            var lim = ps.limitVelocityOverLifetime; lim.enabled = true; lim.limit = speed * 0.25f; lim.dampen = 0.08f;
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.6f, 1, 1.8f));
            ps.Emit(count);
            Object.Destroy(ps.gameObject, life + 0.5f);
        }

        /// <summary>Glowing embers thrown upward and drifting down again.</summary>
        public static void Embers(Vector3 pos, Color c, int count, float speed, float radius, float life = 1.6f)
        {
            var ps = Build.Particles("Embers", null, c * 1.4f, 0.02f, speed, life, 0, radius, false);
            ps.transform.position = pos;
            ps.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);   // local +Z (emission axis) points up
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 35f; sh.radius = radius;
            var main = ps.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(0.01f, 0.03f);
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.5f, life);
            main.gravityModifier = 0.25f;
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.25f; noise.frequency = 0.8f;
            ps.Emit(count);
            Object.Destroy(ps.gameObject, life + 0.5f);
        }

        /// <summary>A bright soft sphere of light that swells and fades (detonations, core hits).</summary>
        public static void Blast(Vector3 pos, Color c, float from, float to, float dur)
        {
            var r = Glow("Blast", null, Vector3.zero, Quaternion.identity, Vector3.one * from, c, true);
            r.transform.position = pos;
            var f = r.gameObject.AddComponent<GlowFade>();
            f.color = c; f.from = from; f.to = to; f.duration = dur;
        }

        /// <summary>Expanding ring of light lying on the ground (the shield-disc texture has a bright rim).</summary>
        public static void GroundRing(Vector3 pos, Color c, float to, float dur)
        {
            var go = Build.Shape("GroundRing", Meshes.QuadMesh, Mats.ShieldDisc, null, pos + Vector3.up * 0.02f, Vector3.one * 0.2f, Quaternion.Euler(90, 0, 0));
            var f = go.AddComponent<GlowFade>();
            f.color = c; f.from = 0.2f; f.to = to; f.duration = dur;
        }

        /// <summary>Stone chunk that falls under gravity (no physics), tumbles and shrinks away.</summary>
        public static FallingDebris Debris(Mesh mesh, Material mat, Vector3 pos, Vector3 scale, Quaternion rot, Vector3 vel, float life)
        {
            var go = Build.Shape("Falling", mesh, mat, null, pos, scale, rot);
            var d = go.AddComponent<FallingDebris>();
            d.vel = vel;
            d.spin = Random.insideUnitSphere * Random.Range(40f, 160f);
            d.life = life;
            return d;
        }

        static Texture2D windowTex;
        /// <summary>Soft-edged rectangle: lit office windows that read as light, not as flat cards.</summary>
        public static Texture2D WindowTex
        {
            get
            {
                if (windowTex != null) return windowTex;
                const int n = 32;
                windowTex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "Window" };
                var px = new Color[n * n];
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = Mathf.Abs((x + 0.5f) / n * 2f - 1f), dy = Mathf.Abs((y + 0.5f) / n * 2f - 1f);
                    float ex = Mathf.Clamp01((1f - dx) / 0.35f), ey = Mathf.Clamp01((1f - dy) / 0.25f);
                    float a = Mathf.SmoothStep(0, 1, ex) * Mathf.SmoothStep(0, 1, ey);
                    // A brighter lower band, like a lit ceiling seen from below.
                    a *= 0.75f + 0.25f * Mathf.Clamp01(1f - (y + 0.5f) / n);
                    px[y * n + x] = new Color(a, a, a, a);
                }
                windowTex.SetPixels(px);
                windowTex.Apply(true);
                return windowTex;
            }
        }
    }

    /// <summary>Destroys a runtime material instance together with its object.</summary>
    public class DestroyMaterialWith : MonoBehaviour
    {
        public Material m;
        void OnDestroy() { if (m != null) Destroy(m); }
    }

    /// <summary>Scales a soft glow from `from` to `to` while its colour fades out, then removes it.</summary>
    public class GlowFade : MonoBehaviour
    {
        public Color color; public float from = 1f, to = 2f, duration = 0.5f;
        float t;
        Renderer r;
        void Start() { r = GetComponent<Renderer>(); }
        void Update()
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / Mathf.Max(0.01f, duration));
            float e = 1f - (1f - k) * (1f - k);
            transform.localScale = Vector3.one * Mathf.Lerp(from, to, e);
            CFx.Tint(r, color * (1f - k) * (1f - k * 0.5f));
            if (k >= 1f) Destroy(gameObject);
        }
    }

    /// <summary>Ballistic stone (no rigidbody): falls, tumbles, and crumbles away. Used for debris over the abyss,
    /// where a physics floor would leave rocks resting on nothing.</summary>
    public class FallingDebris : MonoBehaviour
    {
        public Vector3 vel, spin;
        public float gravity = 9.81f, life = 4f, drag = 0f;
        float t;
        Vector3 s0;
        void Start() { s0 = transform.localScale; }
        void Update()
        {
            float dt = Time.deltaTime;
            t += dt;
            vel += Vector3.down * gravity * dt;
            if (drag > 0f) vel *= Mathf.Max(0f, 1f - drag * dt);
            transform.position += vel * dt;
            transform.Rotate(spin * dt, Space.World);
            float fadeStart = life * 0.7f;
            if (t > fadeStart) transform.localScale = s0 * Mathf.Max(0f, 1f - (t - fadeStart) / (life - fadeStart));
            if (t >= life) Destroy(gameObject);
        }
    }

    /// <summary>Animates a Stone-shader material's vein glow and rim toward a target (cooling or heating rock).</summary>
    public class VeinFade : MonoBehaviour
    {
        public Material m;
        public Color veinFrom, veinTo, rimFrom, rimTo;
        public float duration = 1f, delay;
        float t;
        void Update()
        {
            if (m == null) { Destroy(this); return; }
            t += Time.deltaTime;
            float k = Mathf.Clamp01((t - delay) / Mathf.Max(0.01f, duration));
            m.SetColor("_VeinColor", Color.Lerp(veinFrom, veinTo, k));
            m.SetColor("_RimColor", Color.Lerp(rimFrom, rimTo, k));
            if (k >= 1f) Destroy(this);
        }
    }
}
