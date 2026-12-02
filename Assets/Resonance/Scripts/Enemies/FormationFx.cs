using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// The Formation's ground rupture, as a readable sequence. A fissure of molten light races from where its fist hit
    /// the lip across the causeway into one half of the player's space and branches there; that half heats up (a pool
    /// of ember light on the floor, a curtain of embers and heat rising to eye height, flickering faster and faster,
    /// the floor trembling) and then basalt spikes burst out of it. Step to the other half before it goes.
    /// </summary>
    public class GroundRupture : MonoBehaviour
    {
        public bool Erupted { get; private set; }
        public bool Done { get; private set; }
        public float Side => side;

        static readonly Color Ember = new Color(1f, 0.42f, 0.12f);
        class Blob { public MeshRenderer r; public float at, len, width, bright; }
        class Spike { public Transform t; public Vector3 basePos; public float h, delay; public Quaternion rot; }

        readonly List<Blob> blobs = new List<Blob>();
        readonly List<Spike> spikes = new List<Spike>();
        readonly List<Material> heat = new List<Material>();
        MeshRenderer pool;
        ParticleSystem curtain;
        Material spikeMat;
        float side, tell, t, eruptAt, cancelAt = -1f, crackTick, shakeTick, travel;
        int damage;
        Vector3 startL;

        public static GroundRupture Spawn(float side, float tell, Vector3 fromWorld, int damage)
        {
            var go = new GameObject("GroundRupture");
            go.transform.SetParent(Arena.Root, false);
            var g = go.AddComponent<GroundRupture>();
            g.side = side >= 0 ? 1f : -1f;
            g.tell = Mathf.Max(0.8f, tell);
            g.damage = damage;
            g.startL = Arena.Local(fromWorld);
            g.startL.y = 0.012f;
            g.BuildFx();
            return g;
        }

        void BuildFx()
        {
            travel = Mathf.Min(0.75f, tell * 0.32f);
            // The main fissure, from the lip to the danger half, jagged.
            Vector3 end = new Vector3(side * 0.5f, 0.012f, 0.3f);
            var pts = Jagged(startL, end, 16, 0.22f);
            AddCrack(pts, 0f, travel, 0.1f, 1f);
            // It splinters across the danger half.
            for (int b = 0; b < 6; b++)
            {
                Vector3 s = new Vector3(side * Random.Range(0.25f, 0.75f), 0.012f, Random.Range(-0.6f, 0.6f));
                Vector3 e = new Vector3(side * Random.Range(0.05f, 0.98f), 0.012f, Random.Range(-0.98f, 0.98f));
                AddCrack(Jagged(s, e, 6, 0.08f), travel * (0.8f + b * 0.06f), tell * 0.25f, 0.06f, 0.75f);
            }
            pool = CFx.Glow("HeatPool", transform, new Vector3(side * 0.5f, 0.01f, 0f), Quaternion.Euler(90, 0, 0), new Vector3(1.3f, 2.3f, 1f), Color.black);
            curtain = Build.Particles("HeatCurtain", transform, Ember, 0.03f, 0.05f, 1.8f, 0f, 0.1f, true);
            curtain.transform.localPosition = new Vector3(side * 0.5f, 0.02f, 0f);
            var cs = curtain.shape; cs.shapeType = ParticleSystemShapeType.Box; cs.scale = new Vector3(0.9f, 0.02f, 1.8f);
            var cm = curtain.main;
            cm.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.04f);
            cm.gravityModifier = -0.32f;
            cm.maxParticles = 140;
            var cn = curtain.noise; cn.enabled = true; cn.strength = 0.2f; cn.frequency = 1.1f;
            curtain.Play();
            for (int i = 0; i < 3; i++)
            {
                var m = CFx.ShaftInstance(transform, new Vector3(side * Random.Range(0.25f, 0.8f), 0.01f, -0.6f + i * 0.6f + Random.Range(-0.15f, 0.15f)),
                    Vector3.up, 2.3f, 0.42f, Ember, 0f, 0.55f, out _);
                heat.Add(m);
            }
            Sfx.Play(Sound.Rumble, Arena.W(side * 0.5f, 0, 0), 0.9f, 0.8f);
        }

        static List<Vector3> Jagged(Vector3 a, Vector3 b, int n, float amp)
        {
            var pts = new List<Vector3>();
            Vector3 d = b - a; d.y = 0;
            Vector3 perp = new Vector3(-d.z, 0, d.x).normalized;
            float drift = 0f;
            for (int i = 0; i <= n; i++)
            {
                float u = i / (float)n;
                drift = Mathf.Clamp(drift + Random.Range(-1f, 1f) * amp * 0.7f, -amp, amp);
                float taper = Mathf.Sin(u * Mathf.PI);
                pts.Add(Vector3.Lerp(a, b, u) + perp * drift * taper);
            }
            return pts;
        }

        void AddCrack(List<Vector3> pts, float start, float dur, float width, float bright)
        {
            for (int i = 0; i < pts.Count - 1; i++)
            {
                Vector3 a = pts[i], b = pts[i + 1];
                Vector3 d = b - a; d.y = 0;
                float len = d.magnitude;
                if (len < 0.01f) continue;
                var rot = Quaternion.LookRotation(d / len, Vector3.up) * Quaternion.Euler(90, 0, 0);
                var r = CFx.Glow("Crack", transform, (a + b) * 0.5f, rot, new Vector3(width, len * 1.5f, 1f), Color.black);
                blobs.Add(new Blob { r = r, at = start + dur * i / Mathf.Max(1, pts.Count - 1), len = len * 1.5f, width = width * Random.Range(0.8f, 1.3f), bright = bright });
            }
        }

        /// <summary>Called off (the boss was interrupted): the heat drains away without erupting.</summary>
        public void Cancel()
        {
            if (Erupted || cancelAt >= 0f) return;
            cancelAt = t;
            if (curtain) curtain.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            t += dt;
            bool cancelled = cancelAt >= 0f;
            float fade = cancelled ? Mathf.Clamp01(1f - (t - cancelAt) / 0.4f)
                : Erupted ? Mathf.Clamp01(1f - (t - eruptAt - 0.3f) / 1.4f) : 1f;
            float heatK = Erupted ? 1f : Mathf.Clamp01((t - travel) / Mathf.Max(0.1f, tell - travel));
            float freq = Mathf.Lerp(3f, 17f, heatK);
            float flick = 0.72f + 0.28f * Mathf.Sin(t * freq * Mathf.PI * 2f);

            foreach (var b in blobs)
            {
                if (b.r == null) continue;
                float k = Mathf.Clamp01((t - b.at) / 0.12f);
                b.r.transform.localScale = new Vector3(b.width * (1f + heatK * 0.6f), b.len * Mathf.Max(0.01f, k), 1f);
                CFx.Tint(b.r, Ember * (b.bright * k * (0.6f + heatK * 1.3f) * flick * fade + (Erupted ? 0.6f * fade : 0f)));
            }
            CFx.Tint(pool, Ember * ((0.04f + heatK * heatK * 0.32f) * flick * fade));
            if (curtain && !cancelled && !Erupted) { var em = curtain.emission; em.rateOverTime = 8f + heatK * 70f; }
            foreach (var m in heat) CFx.SetShaft(m, Ember, heatK * heatK * 0.32f * flick * fade);

            if (!Erupted && !cancelled)
            {
                if (t < travel + 0.1f && (crackTick -= dt) <= 0f)
                {
                    crackTick = 0.11f;
                    Vector3 front = Vector3.Lerp(startL, new Vector3(side * 0.5f, 0, 0.3f), Mathf.Clamp01(t / travel));
                    Vector3 w = Arena.Root.TransformPoint(front);
                    Sfx.Play(Sound.Crack, w, 0.35f, Random.Range(0.6f, 0.8f));
                    Impact.Sparks(w, Vector3.up, Ember, 8, 1.5f);
                }
                if ((shakeTick -= dt) <= 0f) { shakeTick = 0.18f; Feel.Shake(0.0015f + heatK * 0.004f); }
                if (t >= tell) Erupt();
            }

            // Spikes: burst up with an overshoot, hold, then crack and sink back into the floor.
            for (int i = 0; i < spikes.Count; i++)
            {
                var s = spikes[i];
                if (s.t == null) continue;
                // y = height of the spike's top face above the floor (the slab hides whatever is below 0).
                float u = t - eruptAt - s.delay;
                float y;
                if (u < 0f) y = -0.1f;
                else if (u < 0.09f) y = Mathf.Lerp(-0.1f, s.h * 1.1f, u / 0.09f);
                else if (u < 0.2f) y = Mathf.Lerp(s.h * 1.1f, s.h, (u - 0.09f) / 0.11f);
                else if (u < 1.15f) y = s.h + Mathf.Sin(u * 60f) * 0.004f * (1.15f - u);
                else y = Mathf.Lerp(s.h, -0.15f, Mathf.SmoothStep(0f, 1f, (u - 1.15f) / 0.6f));
                s.t.localPosition = s.basePos + s.rot * Vector3.up * y;
            }
            if (spikeMat != null && Erupted)
                spikeMat.SetColor("_VeinColor", Ember * Mathf.Lerp(3f, 0.15f, Mathf.Clamp01((t - eruptAt) / 1.6f)));

            if ((cancelled && t - cancelAt > 0.5f) || (Erupted && t - eruptAt > 2.2f))
            {
                Done = true;
                Destroy(gameObject);
            }
        }

        void Erupt()
        {
            Erupted = true;
            eruptAt = t;
            if (curtain) curtain.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            Vector3 c = Arena.W(side * 0.5f, 0, 0);
            spikeMat = new Material(Mats.Veined(Palette.StoneLight * 0.75f, Ember * 3f));
            gameObject.AddComponent<DestroyMaterialWith>().m = spikeMat;
            for (int i = 0; i < 6; i++)
            {
                float h = Random.Range(0.7f, 1.5f), w = Random.Range(0.22f, 0.38f);
                Vector3 bp = new Vector3(side * Random.Range(0.12f, 0.92f), 0f, Random.Range(-0.85f, 0.85f));
                var rot = Quaternion.Euler(Random.Range(-12f, 12f), Random.Range(0f, 360f), Random.Range(-12f, 12f));
                // Pivot at the top face: localPosition = base + up * offset, the column hangs below it.
                var piv = new GameObject("SpikePivot").transform;
                piv.SetParent(transform, false);
                piv.localPosition = bp;
                piv.localRotation = rot;
                Build.Shape("Spike", Meshes.BasaltV(i), spikeMat, piv, Vector3.down * (h * 0.5f), new Vector3(w, h, w));
                spikes.Add(new Spike { t = piv, basePos = bp, h = h, delay = i * 0.03f, rot = rot });
                if (i % 2 == 0) Impact.Dust(Arena.Root.TransformPoint(bp) + Vector3.up * 0.03f, 0.55f);
                Impact.Sparks(Arena.Root.TransformPoint(bp), Vector3.up, Ember, 22, 4f);
            }
            Impact.Spawn(c, Vector3.up, Ember, ImpactKind.Heavy, 1.4f);
            CFx.Embers(c, Ember, 80, 5f, 0.6f);
            CFx.DustRing(c, new Color(0.6f, 0.55f, 0.5f, 0.35f), 2.5f, 30, 0.35f);
            Sfx.Play(Sound.Rupture, c, 1f);
            Feel.Shake(0.03f);
            Feel.Flash(c + Vector3.up * 0.5f, Ember, 6f, 5f, 0.5f);

            // Loose stones on that side are thrown up by the eruption.
            foreach (var th in Throwable.All)
            {
                if (th == null || th.held || th.locked || th.rb == null || th.rb.isKinematic) continue;
                Vector3 l = Arena.Local(th.transform.position);
                if (Mathf.Sign(l.x) != side || Mathf.Abs(l.x) > 1.2f || Mathf.Abs(l.z) > 1.2f || l.y > 0.6f) continue;
                th.rb.AddForce(Vector3.up * Random.Range(2.5f, 4f) + Random.insideUnitSphere, ForceMode.VelocityChange);
            }

            Vector3 head = Arena.HeadLocal;
            if (Mathf.Sign(head.x) == side && Mathf.Abs(head.x) > 0.05f && Player.I != null)
            {
                Player.I.Damage(damage, Arena.Feet);
                Feel.HitStop(0.08f);
                Feel.Shake(0.02f);
            }
        }
    }

    /// <summary>Owns runtime material instances until the debris that uses them is gone.</summary>
    public class MaterialReaper : MonoBehaviour
    {
        public readonly List<Material> mats = new List<Material>();
        void OnDestroy() { foreach (var m in mats) if (m != null) Destroy(m); }
    }

    /// <summary>Styling for The Formation's thrown rocks: hot stone with a glow of their own.</summary>
    public static class FormationShots
    {
        public static Projectile Fire(Vector3 from, Vector3 dir, float speed, Color c, Transform owner, float gravity)
        {
            const float size = 0.14f;
            var p = Projectile.Spawn(from, dir, speed, false, c, size, owner, gravity);
            p.catchable = true;
            var r = p.GetComponent<MeshRenderer>();
            if (r) r.sharedMaterial = Mats.Stone(Palette.StoneLight, c * 0.35f, Surface.Cliff, 0.2f, c * 0.6f, 0f, c * 3f);
            CFx.Flare("Heat", p.transform, Vector3.zero, c * 0.9f, 0.6f / (size * 2f));
            return p;
        }
    }
}
