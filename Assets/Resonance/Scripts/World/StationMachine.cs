using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// The station's failing generator, which the player defends from waves of creatures. It rises out of the floor
    /// hatch on its lift platform: a slatted housing glowing from inside, four copper-wound coil towers on ceramic
    /// insulators, and a glass containment column holding a plasma core inside two gyro rings. Its health is readable
    /// at a glance: the core drifts from amber to red and beats faster, arcs leap more often (and to the floor when it's
    /// critical), the ring of lamps round the platform goes out lamp by lamp, the hall's tubes flicker with it and a
    /// warning beep starts below 30%. Hits punch the core and throw sparks. It dies in an overload: the core swells
    /// white-hot, then the towers are blown off. Held to the end, it stabilises and discharges a cold shockwave.
    /// </summary>
    public class UnstableMachine : MonoBehaviour, IDamageable
    {
        public float health = 100f;
        public bool Alive => health > 0;
        /// <summary>Damage multiplier (lowered on retries: the station reinforces it).</summary>
        public float damageScale = 1f;
        public bool Ready { get; private set; }
        public bool Stable { get; private set; }
        public float Instability => Stable ? 0f : Mathf.Clamp01(1f - health / 100f);

        static readonly Color Amber = new Color(1f, 0.55f, 0.2f);
        static readonly Color ColdCore = new Color(0.7f, 0.88f, 1f);

        Transform lift, core, gyroA, gyroB, topLamp;
        Material coreMat;
        Renderer coreFlare, coreHalo, innerGlow, column, topLens;
        readonly List<Renderer> rimLamps = new List<Renderer>();
        readonly List<Transform> towers = new List<Transform>();
        readonly List<Transform> electrodes = new List<Transform>();
        readonly List<Renderer> electrodeHalos = new List<Renderer>();
        StnArc[] arcs;
        float[] arcLife;
        StnArc floorArc;
        Light coreLight;
        AudioSource hum;
        float punch, arcT, beepT, sparkT, gyroAngA, gyroAngB, deathT = -1f;
        Color shownColor = Amber;

        public static UnstableMachine Spawn(Transform parent, Vector3 local)
        {
            var go = new GameObject("UnstableMachine");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            var m = go.AddComponent<UnstableMachine>();
            m.Construct();
            return m;
        }

        void Construct()
        {
            lift = StnKit.Group("Lift", transform, Vector3.zero);
            var s = StnKit.Group("Static", lift, Vector3.zero);
            StnKit.Cyl("Platform", StnKit.SteelDark, s, new Vector3(0, 0.06f, 0), 0.88f, 0.12f, 0.02f, null, 36);
            StnKit.Cyl("Deck", StnKit.Steel, s, new Vector3(0, 0.125f, 0), 0.84f, 0.012f, 0.003f, null, 36);
            StnKit.Cyl("BaseRingLow", StnKit.Steel, s, new Vector3(0, 0.15f, 0), 0.56f, 0.04f, 0.008f, null, 28);
            StnKit.Cyl("BaseRingHigh", StnKit.Steel, s, new Vector3(0, 0.62f, 0), 0.56f, 0.04f, 0.008f, null, 28);
            for (int i = 0; i < 12; i++)
            {
                float a = i / 12f * Mathf.PI * 2f;
                Vector3 dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                StnKit.Bev("Stave", StnKit.Paint, s, dir * 0.51f + Vector3.up * 0.385f, new Vector3(0.22f, 0.44f, 0.05f), 0.012f, Quaternion.LookRotation(dir));
                StnKit.Bev("Bolt", StnKit.Machined, s, dir * 0.54f + Vector3.up * 0.58f, new Vector3(0.03f, 0.03f, 0.012f), 0.004f, Quaternion.LookRotation(dir));
            }
            // glass containment column with steel rings and struts
            StnKit.Ring("GlassRingLow", StnKit.Steel, s, new Vector3(0, 0.65f, 0), 0.235f, 0.03f, null, 28, 8);
            StnKit.Ring("GlassRingHigh", StnKit.Steel, s, new Vector3(0, 1.92f, 0), 0.235f, 0.03f, null, 28, 8);
            for (int i = 0; i < 4; i++)
            {
                float a = (i / 4f + 0.125f) * Mathf.PI * 2f;
                StnKit.Bev("Strut", StnKit.SteelDark, s, new Vector3(Mathf.Cos(a) * 0.24f, 1.285f, Mathf.Sin(a) * 0.24f), new Vector3(0.03f, 1.27f, 0.03f), 0.006f);
            }
            // top cap with radiator fins and a vent stack
            StnKit.Cyl("Cap", StnKit.Paint, s, new Vector3(0, 2.0f, 0), 0.34f, 0.1f, 0.015f, null, 28);
            for (int i = 0; i < 8; i++)
            {
                var q = Quaternion.Euler(0, i * 45f, 0);
                StnKit.Bev("Fin", StnKit.SteelDark, s, new Vector3(0, 2.11f, 0) + q * new Vector3(0, 0, 0.2f), new Vector3(0.02f, 0.12f, 0.24f), 0.004f, q);
            }
            StnKit.Cyl("Stack", StnKit.SteelDark, s, new Vector3(0, 2.15f, 0), 0.06f, 0.2f, 0.01f, null, 14);
            // conduits from the housing down onto the deck
            for (int i = 0; i < 4; i++)
            {
                float a = (i / 4f + 0.0625f) * Mathf.PI * 2f;
                Vector3 d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                Build.Shape("Cable", StnKit.TubePath(new[] { d * 0.5f + Vector3.up * 0.3f, d * 0.62f + Vector3.up * 0.25f, d * 0.7f + Vector3.up * 0.15f, d * 0.78f + Vector3.up * 0.14f }, 0.028f, 8),
                    StnKit.Rubber, s, Vector3.zero, Vector3.one);
            }
            StnKit.Bake(s);

            // coil towers (each its own group so the overload can throw them)
            for (int i = 0; i < 4; i++)
            {
                float a = (i / 4f + 0.125f) * Mathf.PI * 2f;
                var tw = StnKit.Group("CoilTower", lift, new Vector3(Mathf.Cos(a) * 0.62f, 0, Mathf.Sin(a) * 0.62f));
                var ts = StnKit.Group("Static", tw, Vector3.zero);
                StnKit.Cyl("Foot", StnKit.SteelDark, ts, new Vector3(0, 0.15f, 0), 0.08f, 0.05f, 0.01f, null, 14);
                StnKit.Cyl("Post", StnKit.SteelDark, ts, new Vector3(0, 1.02f, 0), 0.032f, 1.72f, 0.006f, null, 12);
                for (int k = 0; k < 6; k++) StnKit.Ring("Winding", StnKit.Copper, ts, new Vector3(0, 0.95f + k * 0.12f, 0), 0.066f, 0.024f, null, 18, 7);
                foreach (float y in new[] { 0.74f, 1.74f })
                {
                    StnKit.Cyl("Insulator", StnKit.Ceramic, ts, new Vector3(0, y, 0), 0.085f, 0.03f, 0.01f, null, 16);
                    StnKit.Cyl("InsulatorRib", StnKit.Ceramic, ts, new Vector3(0, y + 0.04f, 0), 0.065f, 0.02f, 0.008f, null, 14);
                }
                Build.Shape("Electrode", Meshes.Sphere, StnKit.Brass, ts, new Vector3(0, 1.93f, 0), Vector3.one * 0.11f);
                StnKit.Bake(ts);
                var ep = StnKit.Group("ElectrodePoint", tw, new Vector3(0, 1.93f, 0));
                electrodes.Add(ep);
                electrodeHalos.Add(StnKit.Halo("ElectrodeGlow", tw, new Vector3(0, 1.93f, 0), Color.white, 0.22f));
                towers.Add(tw);
            }

            // live parts: inner glow behind the staves, glass, plasma core, gyros, energy column, health lamps
            innerGlow = Build.Shape("InnerGlow", StnKit.ChamferCylinder(0.47f, 0.44f, 0.01f, 20), Mats.Glow(Color.white), lift, new Vector3(0, 0.385f, 0), Vector3.one).GetComponent<MeshRenderer>();
            Build.Shape("Glass", StnKit.ChamferCylinder(0.22f, 1.26f, 0.01f, 24), StnKit.Glass(new Color(0.55f, 0.7f, 0.8f) * 0.1f), lift, new Vector3(0, 1.285f, 0), Vector3.one);
            coreMat = new Material(Mats.Lit(Amber, Amber * 2f, 0.9f));
            core = Build.Shape("Core", Meshes.Sphere, coreMat, lift, new Vector3(0, 1.28f, 0), Vector3.one * 0.26f).transform;
            coreFlare = Fixtures.Flare("CoreFlare", lift, new Vector3(0, 1.28f, 0), Color.white, 1.4f).GetComponent<MeshRenderer>();
            coreHalo = StnKit.Halo("CoreHalo", lift, new Vector3(0, 1.28f, 0), Color.white, 0.95f);
            gyroA = StnKit.Ring("GyroA", StnKit.Brass, lift, new Vector3(0, 1.28f, 0), 0.19f, 0.009f, null, 30, 5).transform;
            gyroB = StnKit.Ring("GyroB", StnKit.Machined, lift, new Vector3(0, 1.28f, 0), 0.165f, 0.008f, null, 28, 5).transform;
            column = Build.Shaft("EnergyColumn", lift, new Vector3(0, 1.9f, 0), Vector3.down, 1.24f, 0.16f, Amber, 1f, 0.9f).GetComponent<MeshRenderer>();
            for (int i = 0; i < 12; i++)
            {
                float a = (i / 12f) * Mathf.PI * 2f;
                rimLamps.Add(Build.Shape("RimLamp", Meshes.Sphere, StnKit.Lens(Amber), lift, new Vector3(Mathf.Cos(a) * 0.8f, 0.135f, Mathf.Sin(a) * 0.8f), new Vector3(0.05f, 0.022f, 0.05f)).GetComponent<MeshRenderer>());
            }
            topLens = Build.Shape("TopLamp", Meshes.Sphere, StnKit.Lens(Amber), lift, new Vector3(0, 2.29f, 0), Vector3.one * 0.07f).GetComponent<MeshRenderer>();
            topLamp = topLens.transform;
            arcs = new StnArc[4];
            arcLife = new float[4];
            for (int i = 0; i < 4; i++) { arcs[i] = StnArc.Create(lift, Amber, 0.011f, 10); arcs[i].crackle = true; arcs[i].jag = 0.05f; }
            floorArc = StnArc.Create(lift, Amber, 0.012f, 12);
            floorArc.jag = 0.08f;
            coreLight = new GameObject("CoreLight").AddComponent<Light>();
            coreLight.transform.SetParent(lift, false);
            coreLight.transform.localPosition = new Vector3(0, 1.3f, 0);
            coreLight.type = LightType.Point; coreLight.color = Amber; coreLight.range = 4.5f; coreLight.intensity = 0f; coreLight.shadows = LightShadows.None;
            var col = gameObject.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0, 1.05f, 0); col.height = 2.1f; col.radius = 0.6f;
            var rb = gameObject.AddComponent<Rigidbody>(); rb.isKinematic = true;

            // Rise out of the floor hatch.
            Sfx.Play(Sound.Rumble, transform.position, 0.9f, 0.9f);
            Sfx.Play(Sound.Pull, transform.position, 0.7f, 0.6f);
            StnShockRing.Spawn(transform.position, Amber, 1.2f, 1.2f);
            Impact.Dust(transform.position + Vector3.up * 0.04f, 1.4f);
            StartCoroutine(RiseRoutine());
        }

        IEnumerator RiseRoutine()
        {
            float t = 0f, dur = 2.4f, nextFx = 0f;
            Vector3 from = Vector3.down * 2.35f;
            while (t < dur)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / dur);
                lift.localPosition = from * (1f - StnKit.EaseOutBack(k, 0.35f));
                if (t > nextFx)
                {
                    nextFx = t + 0.14f;
                    float a = Random.value * Mathf.PI * 2f;
                    Vector3 rim = transform.TransformPoint(new Vector3(Mathf.Cos(a) * 0.93f, 0.03f, Mathf.Sin(a) * 0.93f));
                    Impact.Sparks(rim, Vector3.up, Amber, 8, 1.6f);
                    Feel.Shake(0.003f);
                }
                yield return null;
            }
            lift.localPosition = Vector3.zero;
            Sfx.Play(Sound.Thump, transform.position, 1f, 0.6f);
            Sfx.Play(Sound.Charge, transform.position + Vector3.up * 1.3f, 0.7f, 0.8f);
            Feel.Shake(0.01f);
            Impact.Dust(transform.position + Vector3.up * 0.05f, 1.2f);
            hum = Sfx.Loop("dist_electric_buzz", core, 0.2f);
            Ready = true;
        }

        public void Damage(int amount, Vector3 point, Vector3 dir)
        {
            if (!Alive || !Ready || Stable) return;
            health = Mathf.Max(0f, health - amount * damageScale);
            punch = 1f;
            // the hit lands on the machine's skin, on the side it came from
            Vector3 c = transform.position + Vector3.up * 1.1f;
            Vector3 side = Vec.FlatNorm(point - c);
            Vector3 p = c + side * 0.45f;
            Color col = Color.Lerp(Amber, Palette.Red, Instability);
            Impact.Spawn(p, side, col, ImpactKind.Energy, 0.9f);
            Impact.Sparks(p, side + Vector3.up * 0.4f, col, 24, 2.6f);
            Sfx.Play(Sound.Hit, p, 0.8f, 0.8f);
            Feel.Shake(0.002f * amount);
            if (amount >= 12) Feel.HitStop(0.03f);
            Strike(Random.Range(0, arcs.Length), 0.25f);
            if (health <= 0f) Overload();
        }

        void Strike(int i, float life)
        {
            if (arcs == null || i < 0 || i >= arcs.Length) return;
            arcs[i].from = electrodes[i];
            arcs[i].to = core;
            arcLife[i] = life;
        }

        void Update()
        {
            if (deathT >= 0f) return;
            float dt = Time.deltaTime;
            float k = Instability;
            punch = Mathf.MoveTowards(punch, 0f, dt * 3f);
            float freq = Stable ? 0.4f : 1.1f + k * 5f;
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * freq * Mathf.PI * 2f);
            float flick = Stable ? 1f : 1f - k * 0.5f * Mathf.PerlinNoise(Time.time * 17f, 0.3f);
            Color want = Stable ? ColdCore : Color.Lerp(Amber, Palette.Red, Mathf.Pow(k, 1.2f));
            shownColor = Color.Lerp(shownColor, want, dt * 2f);
            Color cc = shownColor;
            float glow = (1.6f + pulse * (0.6f + k * 2f) + punch * 3f) * flick;
            coreMat.SetColor("_EmissionColor", cc * glow);
            core.localScale = Vector3.one * 0.26f * (1f + punch * 0.25f + Mathf.Sin(Time.time * (6f + k * 20f)) * 0.02f * (1f + k * 3f));
            StnKit.Tint(coreFlare, cc * 0.32f * glow);
            StnKit.Tint(coreHalo, cc * 0.1f * glow);
            StnKit.Tint(innerGlow, cc * (0.22f + 0.1f * pulse + punch * 0.4f) * flick);
            StnKit.ShaftLevel(column, cc, 0.22f * glow / 2.2f);
            coreLight.color = cc;
            coreLight.intensity = Ready ? (1.3f + 0.6f * pulse + punch * 2f) * flick : 0.6f;

            float spin = Stable ? 40f : 90f + k * 420f;
            gyroAngA += spin * dt; gyroAngB -= spin * 1.3f * dt;
            float wob = (Stable ? 0f : 8f + k * 25f) + punch * 20f;
            gyroA.localRotation = Quaternion.Euler(70f + Mathf.Sin(Time.time * 2.1f) * wob, gyroAngA, 0);
            gyroB.localRotation = Quaternion.Euler(Mathf.Cos(Time.time * 1.7f) * wob, gyroAngB, 70f);

            // arcs between the coil towers and the core; to the floor when critical
            if (Ready && !Stable)
            {
                arcT -= dt;
                if (arcT <= 0f)
                {
                    arcT = Mathf.Lerp(1.4f, 0.12f, k) * Random.Range(0.5f, 1.5f);
                    Strike(Random.Range(0, arcs.Length), Random.Range(0.08f, 0.22f));
                }
                if (k > 0.6f && Random.value < dt * (k - 0.5f) * 3f)
                {
                    int e = Random.Range(0, electrodes.Count);
                    floorArc.from = electrodes[e];
                    Vector3 fp = electrodes[e].position; fp.y = transform.position.y + 0.02f;
                    floorArc.toPoint = fp + Vec.FlatNorm(fp - transform.position) * 0.6f;
                    floorArc.to = null;
                    floorArc.intensity = 1.2f;
                    Impact.Sparks(floorArc.toPoint, Vector3.up, cc, 14, 2f);
                    Sfx.Play(Sound.Crack, floorArc.toPoint, 0.5f, 1.5f);
                }
                sparkT -= dt;
                if (sparkT <= 0f)
                {
                    sparkT = Mathf.Lerp(1.6f, 0.3f, k) * Random.Range(0.6f, 1.4f);
                    Vector3 sp = transform.TransformPoint(new Vector3(Random.Range(-0.2f, 0.2f), Random.value < 0.5f ? 0.65f : 1.92f, Random.Range(-0.2f, 0.2f)));
                    Impact.Sparks(sp, Random.onUnitSphere + Vector3.up, cc, 10, 2f);
                }
            }
            floorArc.intensity = Mathf.MoveTowards(floorArc.intensity, 0f, dt * 6f);
            for (int i = 0; i < arcs.Length; i++)
            {
                arcLife[i] -= dt;
                arcs[i].color = cc;
                arcs[i].intensity = arcLife[i] > 0f ? 1.1f : 0f;
                StnKit.Tint(electrodeHalos[i], cc * (0.06f + (arcLife[i] > 0f ? 0.35f : 0f)));
            }

            // health ring: lamps go out one by one; the last blinks when it's critical
            int lit = Stable ? 12 : Mathf.CeilToInt(health / 100f * 12f);
            for (int i = 0; i < rimLamps.Count; i++)
            {
                Color c;
                if (Stable) c = ColdCore * 1.6f;
                else if (i >= lit) c = Palette.Red * 0.05f;
                else if (i == lit - 1 && k > 0.65f) c = Mathf.Repeat(Time.time * 3f, 1f) < 0.5f ? Palette.Red * 2.5f : Palette.Red * 0.2f;
                else c = Color.Lerp(Amber, Palette.Red, k) * 1.6f;
                StnKit.Tint(rimLamps[i], c, true);
            }
            bool critical = !Stable && Ready && health < 30f;
            StnKit.Tint(topLens, critical ? (Mathf.Repeat(Time.time * 2.5f, 1f) < 0.4f ? Palette.Red * 3f : Palette.Red * 0.1f) : cc * 0.8f, true);
            if (critical)
            {
                beepT -= dt;
                if (beepT <= 0f)
                {
                    beepT = Mathf.Lerp(1.0f, 0.35f, (30f - health) / 30f);
                    StnKit.OneShot(StnKit.Beep, topLamp.position, 0.45f, 1f);
                }
            }
            if (hum != null)
            {
                hum.volume = Mathf.MoveTowards(hum.volume, Stable ? 0.08f : 0.16f + k * 0.2f, dt);
                hum.pitch = Stable ? 0.6f : 0.8f + k * 0.6f;
            }
            if (Env.Current is Station st) st.Instability = Ready ? k : 0f;
        }

        /// <summary>Held to the end: arcs die, the core cools to white, a cold shockwave rolls out, steam vents.</summary>
        public void Stabilise()
        {
            if (Stable || !Alive) return;
            Stable = true;
            foreach (var a in arcs) a.intensity = 0f;
            Vector3 c = core.position;
            Feel.Flash(c, ColdCore, 6f, 8f, 0.6f);
            Feel.Shake(0.015f);
            StnShockRing.Spawn(transform.position, ColdCore, 6f, 1.3f);
            Build.Burst(c, ColdCore, 90, 2.5f, 0.04f);
            Sfx.Play(Sound.PushHeavy, c, 1f, 0.8f);
            for (int i = 0; i < 4; i++)
            {
                var q = Quaternion.Euler(0, i * 90f + 22f, 0);
                StnFx.Steam(transform.TransformPoint(q * new Vector3(0, 2.12f, 0.25f)), transform.TransformDirection(q * new Vector3(0, 1f, 0.6f)), 1.3f, 14);
            }
            if (Env.Current is Station st) st.Instability = 0f;
        }

        /// <summary>Health gone: the core swells white-hot, then blows the towers off the platform.</summary>
        public void Overload()
        {
            if (deathT >= 0f) return;
            deathT = 0f;
            health = 0f;
            StartCoroutine(OverloadRoutine());
        }

        IEnumerator OverloadRoutine()
        {
            Vector3 c = core.position;
            Sfx.Play(Sound.Charge, c, 1f, 0.7f);
            Sfx.Play(Sound.Rupture, c, 0.8f, 1.2f);
            float t = 0f;
            while (t < 1.1f)
            {
                t += Time.deltaTime;
                float k = t / 1.1f;
                Color w = Color.Lerp(Palette.Red, Color.white, k);
                coreMat.SetColor("_EmissionColor", w * (3f + k * 6f) * Random.Range(0.6f, 1.2f));
                core.localScale = Vector3.one * 0.26f * (1f + k * 0.7f + Random.Range(-0.05f, 0.05f));
                StnKit.Tint(coreFlare, w * (0.4f + k * 1.2f));
                StnKit.Tint(innerGlow, w * (0.4f + k));
                coreLight.color = w; coreLight.intensity = 2f + k * 5f;
                for (int i = 0; i < arcs.Length; i++) { arcs[i].from = electrodes[i]; arcs[i].to = core; arcs[i].color = w; arcs[i].intensity = Random.value < 0.8f ? 1.4f : 0f; }
                if (Random.value < 0.4f) Feel.Shake(0.004f + k * 0.006f);
                if (Random.value < 0.25f) Impact.Sparks(c + Random.onUnitSphere * 0.25f, Random.onUnitSphere, w, 12, 3f);
                yield return null;
            }
            c = core.position;
            Impact.Spawn(c, Vector3.up, Palette.Red, ImpactKind.Death);
            Vortex.Spawn(c, Vector3.up, Palette.Red, 1.2f, 0.9f, 20);
            Feel.Flash(c, new Color(1f, 0.6f, 0.4f), 8f, 9f, 0.5f);
            Feel.Shake(0.05f);
            StnShockRing.Spawn(transform.position, Palette.Red, 5f, 1.1f);
            Sfx.Play(Sound.PushHeavy, c, 1f, 0.6f);
            foreach (var a in arcs) a.intensity = 0f;
            if (hum != null) Destroy(hum.gameObject);
            coreLight.intensity = 0f;
            foreach (var r in new[] { coreFlare, coreHalo }) if (r) r.enabled = false;
            StnKit.ShaftLevel(column, Palette.Red, 0f);
            StnKit.Tint(innerGlow, Palette.Red * 0.08f);
            foreach (var tw in towers)
            {
                if (tw == null) continue;
                tw.SetParent(null, true);
                var rb = tw.gameObject.AddComponent<Rigidbody>();
                var bc = tw.gameObject.AddComponent<BoxCollider>();
                bc.center = new Vector3(0, 1f, 0); bc.size = new Vector3(0.18f, 1.9f, 0.18f);
                Vector3 outDir = Vec.FlatNorm(tw.position - transform.position);
                Phys.SetVel(rb, outDir * Random.Range(2.5f, 4f) + Vector3.up * Random.Range(2f, 4f));
                rb.angularVelocity = Random.insideUnitSphere * 6f;
                tw.gameObject.AddComponent<ShrinkAndDie>().Begin(Random.Range(2.2f, 3.2f), 0.6f);
            }
            towers.Clear();
            core.gameObject.SetActive(false);
            if (Env.Current is Station st) { st.Instability = 0f; st.Blackout(0.6f); }
            // smouldering
            for (float s = 0f; s < 2.5f; s += 0.3f)
            {
                Impact.Sparks(transform.TransformPoint(new Vector3(Random.Range(-0.3f, 0.3f), Random.Range(0.4f, 1.9f), Random.Range(-0.3f, 0.3f))), Vector3.up, Palette.Red, 8, 1.5f);
                yield return new WaitForSeconds(0.3f);
            }
        }

        void OnDestroy()
        {
            foreach (var tw in towers) if (tw != null && tw.parent == null) Destroy(tw.gameObject);
            if (coreMat != null) Destroy(coreMat);
            if (Env.Current is Station st) st.Instability = 0f;
        }
    }
}
