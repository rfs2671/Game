using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Quarry sentinel that lobs slow, readable projectiles at the player's head: an ancient stone turret.
    /// An octagonal plinth with a glowing seam, a column braced by leaning buttresses with lit channels, a turntable
    /// with carved glyphs, and a heavy head on trunnions: brow, jaw, rear counterweight with heat vents, and a stone
    /// barrel whose muzzle holds a burning eye inside four petal plates. Three stones orbit the head.
    /// It rises out of the ground, powers up with a stutter and turns to find you. Before each shot it telegraphs:
    /// the petals open, the cracks and seams heat up, embers are drawn into the muzzle, the orbiting stones speed in
    /// and a dashed aperture ring closes around the eye until it flashes. Firing kicks the head and slams the barrel
    /// back on a spring. Hits break plates off; at zero it overloads, explodes into physics debris and the burnt-out
    /// base sinks back into the quarry floor.
    /// </summary>
    public class Launcher : MonoBehaviour, IDamageable, IPushable, ITarget
    {
        public System.Action OnDestroyed;
        public bool firing;
        public float interval = 2.4f;
        public bool Alive => hp > 0;
        public Vector3 AimPoint => headT != null ? headT.position : transform.position;

        static readonly Color Hot = new Color(1f, 0.72f, 0.42f);
        const float BarrelZ = 0.3f, Telegraph = 0.9f;

        int hp = 3;
        float timer, rise, flash, awake, charge, fireFlash, deathT = -1f, wreckT, dustT;
        float yaw, pitch = 32f, petalOpen, orbitA;
        float recoil, recoilVel, kick, kickVel, wobble, wobbleVel;
        bool charging, exploded, landed;
        Vector3 riseTarget;
        Transform yawT, headT, barrelT, muzzle, brow, flareT;
        MeshRenderer flareR;
        readonly Transform[] petals = new Transform[4];
        readonly bool[] petalGone = new bool[4];
        readonly Transform[] orbiters = new Transform[3];
        readonly List<Transform> debris = new List<Transform>();
        Material eyeMat, glowMat, veinMat;
        Light lamp;
        GlowInk ring;
        ParticleSystem gather, sputter;
        MaterialPropertyBlock mpb;

        public static Launcher Spawn(Vector3 pos, Quaternion rot)
        {
            var go = new GameObject("Launcher");
            go.transform.SetPositionAndRotation(pos, rot);
            var l = go.AddComponent<Launcher>();
            l.Construct();
            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            Targets.All.Add(l);
            go.transform.position = pos + Vector3.down * 2.2f;
            l.riseTarget = pos;
            Sfx.Play(Sound.Rumble, pos, 0.8f);
            Impact.Dust(pos + Vector3.up * 0.1f, 2.2f);
            Impact.Debris(pos + Vector3.up * 0.15f, Vector3.up, 8, 1.1f);
            Feel.Shake(0.01f);
            return l;
        }

        Transform Part(GameObject go) { debris.Add(go.transform); return go.transform; }

        void Construct()
        {
            mpb = new MaterialPropertyBlock();
            var stone = Mats.Stone(Palette.Stone, Color.black, Surface.Cliff);
            var dark = Mats.Stone(new Color(Palette.Stone.r * 0.7f, Palette.Stone.g * 0.7f, Palette.Stone.b * 0.7f), Color.black, Surface.Rock);
            veinMat = new Material(Mats.Veined(Palette.Stone, Palette.Red * 0.6f)) { name = "SentinelVeins" };
            glowMat = new Material(Mats.Glow(Palette.Red)) { name = "SentinelGlow" };
            eyeMat = new Material(Mats.Lit(new Color(0.2f, 0.05f, 0.03f), Hot * 2f)) { name = "SentinelEye" };
            var t = transform;
            var r45 = Quaternion.Euler(0f, 45f, 0f);

            // Base: octagonal plinth and tier (a box and its 45° twin), glowing seam, column, leaning buttresses.
            Build.Box("PlinthA", stone, t, new Vector3(0f, 0.11f, 0f), new Vector3(1.15f, 0.22f, 1.15f), true);
            Build.Box("PlinthB", stone, t, new Vector3(0f, 0.11f, 0f), new Vector3(1.15f, 0.22f, 1.15f), false, r45);
            Build.Box("Seam", glowMat, t, new Vector3(0f, 0.232f, 0f), new Vector3(0.9f, 0.022f, 0.9f));
            Build.Box("Seam45", glowMat, t, new Vector3(0f, 0.232f, 0f), new Vector3(0.9f, 0.022f, 0.9f), false, r45);
            Build.Box("TierA", veinMat, t, new Vector3(0f, 0.39f, 0f), new Vector3(0.82f, 0.3f, 0.82f), true);
            Build.Box("TierB", veinMat, t, new Vector3(0f, 0.39f, 0f), new Vector3(0.82f, 0.3f, 0.82f), false, r45);
            Build.Shape("Column", Meshes.Cylinder, veinMat, t, new Vector3(0f, 0.86f, 0f), new Vector3(0.5f, 0.33f, 0.5f), null, true);
            for (int i = 0; i < 4; i++)
            {
                var rot = Quaternion.Euler(0f, 45f + i * 90f, 0f);
                Vector3 radial = rot * Vector3.forward;
                var lean = rot * Quaternion.Euler(-7f, 0f, 0f);
                Build.Box("Buttress", stone, t, radial * 0.34f + Vector3.up * 0.8f, new Vector3(0.1f, 0.62f, 0.3f), false, lean);
                Build.Box("Channel", glowMat, t, radial * 0.495f + Vector3.up * 0.81f, new Vector3(0.014f, 0.42f, 0.014f), false, lean);
            }
            Build.Shape("Collar", Meshes.Cylinder, dark, t, new Vector3(0f, 1.2f, 0f), new Vector3(0.74f, 0.03f, 0.74f));

            // Turntable with carved, lit glyphs on the cheeks that carry the head.
            yawT = new GameObject("Yaw").transform;
            yawT.SetParent(t, false);
            yawT.localPosition = new Vector3(0f, 1.24f, 0f);
            Part(Build.Shape("GlowRing", Meshes.Cylinder, glowMat, yawT, new Vector3(0f, -0.012f, 0f), new Vector3(0.71f, 0.006f, 0.71f)));
            Part(Build.Shape("Turntable", Meshes.Cylinder, stone, yawT, new Vector3(0f, 0.03f, 0f), new Vector3(0.66f, 0.035f, 0.66f), null, true));
            for (int s = -1; s <= 1; s += 2)
            {
                Part(Build.Box("Cheek", veinMat, yawT, new Vector3(s * 0.37f, 0.3f, 0f), new Vector3(0.13f, 0.5f, 0.44f), true));
                Part(Build.Box("CheekCap", stone, yawT, new Vector3(s * 0.37f, 0.585f, -0.02f), new Vector3(0.15f, 0.07f, 0.34f)));
                Part(Build.Box("Glyph", glowMat, yawT, new Vector3(s * 0.437f, 0.3f, 0.1f), new Vector3(0.006f, 0.3f, 0.008f)));
                Part(Build.Box("Glyph", glowMat, yawT, new Vector3(s * 0.437f, 0.26f, -0.1f), new Vector3(0.006f, 0.22f, 0.008f)));
                Part(Build.Box("GlyphBar", glowMat, yawT, new Vector3(s * 0.437f, 0.45f, 0f), new Vector3(0.006f, 0.008f, 0.24f)));
            }

            // Head on trunnions: block, brow, jaw, counterweight with heat vents, side runes.
            headT = new GameObject("Head").transform;
            headT.SetParent(yawT, false);
            headT.localPosition = new Vector3(0f, 0.33f, 0f);
            Part(Build.Box("Core", veinMat, headT, Vector3.zero, new Vector3(0.52f, 0.4f, 0.6f), true));
            brow = Part(Build.Box("Brow", stone, headT, new Vector3(0f, 0.225f, 0.04f), new Vector3(0.56f, 0.09f, 0.52f)));
            Part(Build.Box("Jaw", stone, headT, new Vector3(0f, -0.225f, 0.03f), new Vector3(0.44f, 0.09f, 0.5f)));
            Part(Build.Box("Counterweight", stone, headT, new Vector3(0f, 0.02f, -0.38f), new Vector3(0.46f, 0.32f, 0.2f)));
            for (int i = -1; i <= 1; i++)
                Part(Build.Box("Vent", glowMat, headT, new Vector3(0f, 0.02f + i * 0.075f, -0.482f), new Vector3(0.32f, 0.018f, 0.008f)));
            for (int s = -1; s <= 1; s += 2)
            {
                Part(Build.Shape("Trunnion", Meshes.Cylinder, dark, headT, new Vector3(s * 0.285f, 0f, 0f), new Vector3(0.17f, 0.03f, 0.17f), Quaternion.Euler(0f, 0f, 90f)));
                Part(Build.Box("Rune", glowMat, headT, new Vector3(s * 0.262f, 0.03f, 0.12f), new Vector3(0.006f, 0.2f, 0.006f)));
                Part(Build.Box("RuneBar", glowMat, headT, new Vector3(s * 0.262f, 0.13f, -0.02f), new Vector3(0.006f, 0.006f, 0.28f)));
            }

            // Barrel (slides on recoil): stone tube, muzzle collar, glowing iris, the eye, four petal plates.
            barrelT = new GameObject("Barrel").transform;
            barrelT.SetParent(headT, false);
            barrelT.localPosition = new Vector3(0f, 0f, BarrelZ);
            var alongZ = Quaternion.Euler(90f, 0f, 0f);
            Part(Build.Shape("Tube", Meshes.Cylinder, veinMat, barrelT, new Vector3(0f, 0f, 0.1f), new Vector3(0.27f, 0.16f, 0.27f), alongZ));
            Part(Build.Shape("MuzzleCollar", Meshes.Cylinder, stone, barrelT, new Vector3(0f, 0f, 0.25f), new Vector3(0.34f, 0.04f, 0.34f), alongZ));
            Part(Build.Shape("Iris", Meshes.Cylinder, glowMat, barrelT, new Vector3(0f, 0f, 0.292f), new Vector3(0.19f, 0.004f, 0.19f), alongZ));
            Part(Build.Shape("Eye", Meshes.Sphere, eyeMat, barrelT, new Vector3(0f, 0f, 0.27f), Vector3.one * 0.15f));
            for (int i = 0; i < 4; i++)
            {
                float ang = 45f + i * 90f;
                var hinge = new GameObject("PetalHinge").transform;
                hinge.SetParent(barrelT, false);
                hinge.localPosition = Quaternion.Euler(0f, 0f, ang) * new Vector3(0f, 0.15f, 0f) + new Vector3(0f, 0f, 0.2f);
                hinge.localRotation = Quaternion.Euler(0f, 0f, ang);
                Part(Build.Box("Petal", stone, hinge, new Vector3(0f, 0.012f, 0.1f), new Vector3(0.13f, 0.035f, 0.22f)));
                Part(Build.Box("PetalGlow", glowMat, hinge, new Vector3(0f, -0.009f, 0.11f), new Vector3(0.07f, 0.006f, 0.17f)));
                petals[i] = hinge;
            }
            muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(barrelT, false);
            muzzle.localPosition = new Vector3(0f, 0f, 0.36f);
            var flare = Fixtures.Flare("MuzzleFlare", muzzle, Vector3.zero, Hot, 1f);
            flareT = flare.transform;
            flareR = flare.GetComponent<MeshRenderer>();
            lamp = muzzle.gameObject.AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.color = Palette.Red;
            lamp.range = 3f;
            lamp.intensity = 0f;
            lamp.shadows = LightShadows.None;
            lamp.renderMode = LightRenderMode.ForceVertex;

            var orbMat = Mats.Stone(Palette.StoneLight, Palette.Red * 0.05f, Surface.Rock, 0.18f, Palette.Red * 0.6f, 0.5f, Palette.Red * 1.4f);
            for (int i = 0; i < orbiters.Length; i++)
                orbiters[i] = Part(Build.Shape("Orbiter", Meshes.Rock(i + 4), orbMat, headT, Vector3.zero, Vector3.one * (0.07f + 0.025f * i), Random.rotation));

            ring = GlowInk.Create("ChargeRing", t, false);

            // Embers drawn into the muzzle while it charges.
            gather = Build.Particles("Gather", muzzle, Hot, 0.03f, 0f, 0.45f, 0f, 0.55f, true);
            var gm = gather.main;
            gm.simulationSpace = ParticleSystemSimulationSpace.Local;
            gm.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.035f);
            var gs = gather.shape;
            gs.radiusThickness = 0.15f;
            var gv = gather.velocityOverLifetime;
            gv.enabled = true;
            gv.space = ParticleSystemSimulationSpace.Local;
            // every orbital/linear/radial curve must use the same mode (two constants)
            gv.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            gv.y = new ParticleSystem.MinMaxCurve(0f, 0f);
            gv.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            gv.orbitalX = new ParticleSystem.MinMaxCurve(0f, 0f);
            gv.orbitalY = new ParticleSystem.MinMaxCurve(0f, 0f);
            gv.orbitalZ = new ParticleSystem.MinMaxCurve(1f, 2.5f);
            gv.radial = new ParticleSystem.MinMaxCurve(-1.4f, -1f);
            gather.Play();

            // Sparks spitting from the cracks once it is damaged.
            sputter = Build.Particles("Sputter", headT, Hot, 0.012f, 1.4f, 0.45f, 0f, 0.12f, true);
            sputter.transform.localPosition = new Vector3(0.12f, 0.2f, 0.2f);
            var sm = sputter.main;
            sm.gravityModifier = 0.9f;
            sm.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 2f);
            var sr = sputter.GetComponent<ParticleSystemRenderer>();
            sr.renderMode = ParticleSystemRenderMode.Stretch;
            sr.velocityScale = 0.05f;
            sr.lengthScale = 1.2f;
            sputter.Play();
            SetRate(gather, 0f);
            SetRate(sputter, 0f);
        }

        static void SetRate(ParticleSystem ps, float r)
        {
            if (ps == null) return;
            var em = ps.emission;
            em.rateOverTime = r;
        }

        static float Ease(float x) { x = Mathf.Clamp01(x); float u = 1f - x; return 1f - u * u * u; }
        static Color A(Color c, float a) { c.a = Mathf.Clamp01(c.a * a); return c; }

        static void Spring(ref float x, ref float v, float k, float zeta, float dt)
        {
            int n = Mathf.Max(1, Mathf.CeilToInt(dt / 0.01f));
            float h = dt / n, c = 2f * zeta * Mathf.Sqrt(k);
            for (int i = 0; i < n; i++) { v += (-k * x - c * v) * h; x += v * h; }
        }

        // ---------------------------------------------------------------- behaviour
        void Update()
        {
            float dt = Time.deltaTime;
            if (deathT >= 0f) { UpdateDeath(dt); return; }
            if (rise < 1f) { UpdateRise(dt); Animate(dt, 0f); return; }

            awake = Mathf.MoveTowards(awake, 1f, dt / 0.8f);
            Aim(dt);
            flash -= dt;

            float tele = Mathf.Min(Telegraph, interval * 0.6f);
            if (!firing) { timer = 0; charging = false; }
            else
            {
                timer += dt;
                if (!charging && timer > interval - tele) { charging = true; Sfx.Play(Sound.Charge, AimPoint, 0.8f); }
                if (timer >= interval) { timer = 0; charging = false; Fire(); }
            }
            charge = charging ? Mathf.Clamp01((timer - (interval - tele)) / tele) : Mathf.MoveTowards(charge, 0f, dt * 6f);
            Animate(dt, charge);
        }

        void UpdateRise(float dt)
        {
            rise = Mathf.Min(1f, rise + dt / 1.7f);
            float e = Mathf.SmoothStep(0f, 1f, rise);
            Vector3 jitter = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)) * 0.012f * (1f - rise);
            transform.position = Vector3.Lerp(riseTarget + Vector3.down * 2.2f, riseTarget, e) + jitter;
            dustT -= dt;
            if (dustT <= 0f && rise < 0.95f)
            {
                dustT = 0.22f;
                Vector2 d = Random.insideUnitCircle * 0.5f;
                Impact.Dust(riseTarget + new Vector3(d.x, 0.05f, d.y), 0.7f);
            }
            if (rise >= 1f && !landed)
            {
                landed = true;
                transform.position = riseTarget;
                Sfx.Play(Sound.Thump, riseTarget, 0.9f, 0.7f);
                Sfx.Play(Sound.Charge, riseTarget + Vector3.up * 1.5f, 0.45f, 0.55f);   // powering up
                Feel.Shake(0.012f);
                Impact.Dust(riseTarget + Vector3.up * 0.05f, 1.6f);
            }
        }

        void Aim(float dt)
        {
            if (HandInput.I == null || HandInput.Head == null) return;
            Vector3 headPos = HandInput.Head.position;
            Vector3 lp = transform.InverseTransformPoint(headPos) - yawT.localPosition;
            float wantYaw = Mathf.Atan2(lp.x, lp.z) * Mathf.Rad2Deg;
            Vector3 to = headPos - headT.position;
            float horiz = new Vector2(to.x, to.z).magnitude;
            float wantPitch = -Mathf.Atan2(to.y, Mathf.Max(0.01f, horiz)) * Mathf.Rad2Deg;
            float dy = Mathf.DeltaAngle(yaw, wantYaw);
            float speed = Mathf.Lerp(35f, 150f, Mathf.Clamp01(Mathf.Abs(dy) / 50f)) * awake;
            yaw = Mathf.MoveTowardsAngle(yaw, wantYaw, speed * dt);
            pitch = Mathf.MoveTowards(pitch, wantPitch, 70f * awake * dt);
        }

        void Fire()
        {
            Vector3 from = muzzle.position;
            Vector3 dir = HandInput.Head.position - from;
            Projectile.Spawn(from, dir, 3.4f, false, Palette.Red, 0.08f, transform).catchable = true;
            Sfx.Play(Sound.Fire, from, 0.9f);
            Sfx.Play(Sound.Thump, from, 0.45f, 1.3f);
            Feel.Flash(from, Palette.Red, 3f, 3f, 0.15f);
            Feel.Shake(0.004f);
            Vector3 d = dir.sqrMagnitude > 1e-6f ? dir.normalized : muzzle.forward;
            Impact.Sparks(from, d, Hot, 26, 3.5f);
            ShieldRipple.Spawn(from + d * 0.05f, Quaternion.LookRotation(d), 0.42f, Hot);
            Impact.Dust(transform.position + Vector3.up * 0.05f, 0.6f);
            recoilVel = -1.7f;
            kickVel = -110f;
            fireFlash = 1f;
        }

        void Animate(float dt, float c)
        {
            float tt = Time.time;
            fireFlash = Mathf.MoveTowards(fireFlash, 0f, dt / 0.25f);
            Spring(ref recoil, ref recoilVel, 260f, 0.5f, dt);
            Spring(ref kick, ref kickVel, 140f, 0.45f, dt);
            Spring(ref wobble, ref wobbleVel, 120f, 0.35f, dt);
            float shiver = (Mathf.PerlinNoise(tt * 30f, 0.3f) - 0.5f) * 1.6f * c * c;
            yawT.localRotation = Quaternion.Euler(0f, yaw + wobble, 0f);
            headT.localRotation = Quaternion.Euler(pitch + kick + shiver, 0f, 0f);
            barrelT.localPosition = new Vector3(0f, 0f, BarrelZ + recoil);

            // Heat: idle breathing (with a power-up stutter), climbing hard through the telegraph.
            float idle = awake * (0.42f + 0.05f * Mathf.Sin(tt * 2.1f));
            if (awake > 0f && awake < 1f && Random.value < 0.25f) idle *= 0.25f;
            float level = idle + c * c * 2.6f + fireFlash * 2f;
            Color gc = Color.Lerp(Palette.Red, Hot, Mathf.Clamp01(c * 0.8f + fireFlash * 0.5f));
            bool hit = flash > 0f;
            if (hit) { gc = Color.white; level = 3f; }
            glowMat.SetColor("_Color", gc * level);
            glowMat.SetColor("_BaseColor", gc * level);
            Color vein = Palette.Red * (0.35f + 0.25f * idle + 2.2f * c * c + 1.5f * fireFlash) * awake;
            if (hit) vein = Color.white * 2f;
            veinMat.SetColor("_VeinColor", vein);
            veinMat.SetColor("_EmissionColor", Mats.Realistic ? Palette.Red * (0.02f + 0.1f * c * c) * awake : vein * 0.15f);
            eyeMat.SetColor("_EmissionColor", hit ? Color.white * 5f : Color.Lerp(Palette.Red, Hot, c) * (1f + 5f * c * c + 3f * fireFlash) * Mathf.Max(0.05f, awake));

            float fs = (0.45f + 1.8f * c * c + 2.5f * fireFlash) * awake + (hit ? 0.8f : 0f);
            flareT.localScale = Vector3.one * Mathf.Max(0.001f, fs);
            mpb.SetColor("_TintColor", Color.Lerp(Palette.Red, Hot, c) * (0.3f + 0.6f * c + fireFlash) * 0.5f);
            flareR.SetPropertyBlock(mpb);
            lamp.color = Color.Lerp(Palette.Red, Hot, c);
            lamp.intensity = awake * (0.25f + 3f * c * c + 4f * fireFlash);

            // Petals open through the telegraph and slam shut on the shot.
            float want = charging ? 38f * Ease(c) : 0f;
            petalOpen = Mathf.MoveTowards(petalOpen, want, (charging ? 120f : 420f) * dt);
            for (int i = 0; i < 4; i++)
            {
                if (petals[i] == null || petalGone[i]) continue;
                float jit = c > 0.8f ? (Mathf.PerlinNoise(tt * 40f, i) - 0.5f) * 6f : 0f;
                petals[i].localRotation = Quaternion.Euler(0f, 0f, 45f + i * 90f) * Quaternion.Euler(-(petalOpen + jit), 0f, 0f);
            }

            // Orbiting stones speed up and pull in as it charges.
            orbitA += (0.7f + 8f * c) * dt;
            float orad = 0.44f - 0.14f * c;
            for (int i = 0; i < orbiters.Length; i++)
            {
                var o = orbiters[i];
                if (o == null) continue;
                float a = orbitA + i * 2.094f;
                o.localPosition = new Vector3(Mathf.Cos(a) * orad, Mathf.Sin(a) * orad * 0.8f + 0.05f, 0.3f + Mathf.Sin(a * 2f + i) * 0.05f);
                o.Rotate(60f * dt, 90f * dt, 0f, Space.Self);
            }

            SetRate(gather, charging ? 80f * c : 0f);
            SetRate(sputter, hp <= 1 ? 16f : hp == 2 ? 5f : 0f);
            DrawRing(c);
        }

        /// <summary>Aperture ring around the muzzle, facing the player: dashes close in until it flashes and fires.</summary>
        void DrawRing(float c)
        {
            if (ring == null) return;
            ring.Begin();
            if (c > 0.01f && HandInput.I != null && HandInput.Head != null && muzzle != null)
            {
                Vector3 mp = muzzle.position + muzzle.forward * 0.04f;
                ring.transform.SetPositionAndRotation(mp, Quaternion.LookRotation(mp - HandInput.Head.position));
                float r = Mathf.Lerp(0.55f, 0.12f, Ease(c));
                Color col = Color.Lerp(Palette.Red, Hot, c);
                float a = Mathf.Clamp01(c * 1.4f);
                float rot = Time.time * (1.2f + 5f * c);
                for (int i = 0; i < 6; i++)
                {
                    float a0 = rot + i * Mathf.PI / 3f;
                    ring.Arc(Vector3.zero, r, a0, a0 + 0.55f, 0.024f, A(col, a), A(col, a * 0.25f), 8);
                }
                ring.Ring(Vector3.zero, 0.55f, 0.012f, A(col, a * 0.3f), 48);
                for (int i = 0; i < 3; i++)
                {
                    float ang = -rot * 0.6f + i * Mathf.PI * 2f / 3f;
                    Vector3 d = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
                    ring.Line(d * (r + 0.07f), d * (r + 0.02f), 0.022f, A(Hot, a));
                }
                ring.Dot(Vector3.zero, 0.15f + 0.35f * c * c, A(col, a * 0.5f));
                if (c > 0.82f)
                {
                    float w = (c - 0.82f) / 0.18f;
                    ring.Ring(Vector3.zero, r * 0.8f, 0.03f, A(Color.white, w), 40);
                    ring.Star(Vector3.zero, 0.5f * w, A(Color.white, w));
                }
            }
            ring.End();
        }

        // ---------------------------------------------------------------- damage
        public void Damage(int amount, Vector3 point, Vector3 dir)
        {
            if (!Alive) return;
            hp -= amount;
            flash = 0.15f;
            Sfx.Play(Sound.Hit, point, 1f);
            Sfx.Play(Sound.Crack, point, 0.55f, 0.9f);
            Build.Burst(point, Palette.Yellow, 25, 2.5f);
            Vector3 n = point - AimPoint;
            n = n.sqrMagnitude > 1e-4f ? n.normalized : (dir.sqrMagnitude > 1e-6f ? -dir.normalized : Vector3.up);
            Impact.Debris(point, n, 4, 0.8f);
            Impact.Sparks(point, n, Hot, 30, 3f);
            wobbleVel += (Random.value < 0.5f ? -1f : 1f) * 90f;
            kickVel += Random.Range(-60f, 60f);
            Feel.Shake(0.006f);
            if (hp <= 2) { BreakPetal(0); BreakPetal(2); }
            if (hp <= 1)
            {
                BreakPetal(1);
                if (brow != null) { debris.Remove(brow); Fling(brow, AimPoint, 1.2f); brow = null; }
            }
            if (hp <= 0) Die();
        }

        public void Push(Vector3 impulse, bool heavy) => Damage(1, AimPoint, impulse.normalized);

        void BreakPetal(int i)
        {
            if (petalGone[i] || petals[i] == null) return;
            petalGone[i] = true;
            foreach (var r in petals[i].GetComponentsInChildren<MeshRenderer>())
            {
                debris.Remove(r.transform);
                Fling(r.transform, AimPoint, 1f);
            }
        }

        Material Spent(Material m)
        {
            if (m == veinMat) return Mats.Stone(Palette.Stone, Color.black, Surface.Cliff, 0.18f, default, 0f, Palette.Red * 0.9f);
            if (m == glowMat) return Mats.Glow(Palette.Red * 0.35f);
            if (m == eyeMat) return Mats.Lit(new Color(0.15f, 0.04f, 0.03f), Hot * 0.6f);
            return m;
        }

        /// <summary>Tear a part off as physics debris (shared, cached materials only, so it outlives this object).</summary>
        void Fling(Transform p, Vector3 from, float power)
        {
            if (p == null) return;
            p.SetParent(null, true);
            var r = p.GetComponent<MeshRenderer>();
            if (r != null) r.sharedMaterial = Spent(r.sharedMaterial);
            if (p.GetComponent<Collider>() == null) p.gameObject.AddComponent<BoxCollider>();
            var rb = p.gameObject.AddComponent<Rigidbody>();
            Vector3 s = p.lossyScale;
            rb.mass = Mathf.Clamp(Mathf.Abs(s.x * s.y * s.z) * 400f, 0.2f, 30f);
            Vector3 away = p.position - from;
            away = away.sqrMagnitude > 1e-4f ? away.normalized : Random.onUnitSphere;
            Phys.SetVel(rb, (away * Random.Range(2.5f, 5.5f) + Vector3.up * Random.Range(2f, 4.5f)) * power);
            rb.angularVelocity = Random.insideUnitSphere * 9f;
            p.gameObject.AddComponent<ShrinkAndDie>().Begin(Random.Range(2.2f, 3.4f), 0.6f);
        }

        void Die()
        {
            Targets.All.Remove(this);
            firing = false;
            charging = false;
            deathT = 0f;
            Sfx.Play(Sound.Charge, AimPoint, 0.9f, 1.4f);   // overload whine
            Feel.HitStop(0.06f);
            OnDestroyed?.Invoke();
        }

        void UpdateDeath(float dt)
        {
            deathT += dt;
            if (!exploded)
            {
                // Overload: everything climbs to white heat, the head shudders, sparks pour out of the cracks.
                float k = Mathf.Clamp01(deathT / 0.6f);
                float tt = Time.time;
                float w = (Mathf.PerlinNoise(tt * 25f, 1f) - 0.5f) * 10f * k;
                float sh = (Mathf.PerlinNoise(1f, tt * 25f) - 0.5f) * 8f * k;
                yawT.localRotation = Quaternion.Euler(0f, yaw + w, 0f);
                headT.localRotation = Quaternion.Euler(pitch + sh, 0f, 0f);
                Color gc = Color.Lerp(Hot, Color.white, k);
                glowMat.SetColor("_Color", gc * (2f + 4f * k));
                glowMat.SetColor("_BaseColor", gc * (2f + 4f * k));
                veinMat.SetColor("_VeinColor", Color.Lerp(Palette.Red, Hot, k) * (2f + 3f * k));
                eyeMat.SetColor("_EmissionColor", gc * (4f + 6f * k));
                if (flareT != null) flareT.localScale = Vector3.one * (1.2f + 3f * k * k);
                if (lamp != null) { lamp.color = gc; lamp.intensity = 2f + 5f * k; }
                for (int i = 0; i < 4; i++)
                    if (petals[i] != null && !petalGone[i])
                        petals[i].localRotation = Quaternion.Euler(0f, 0f, 45f + i * 90f) * Quaternion.Euler(-(15f + 25f * Mathf.PerlinNoise(tt * 30f, i)), 0f, 0f);
                SetRate(sputter, 70f);
                SetRate(gather, 0f);
                if (ring != null) { ring.Begin(); ring.End(); }
                if (deathT >= 0.6f) Explode();
                return;
            }
            // Smoulder, then sink back into the floor.
            wreckT += dt;
            float glowK = Mathf.Clamp01(1f - wreckT / 2.5f);
            veinMat.SetColor("_VeinColor", Palette.Red * (0.8f * glowK));
            veinMat.SetColor("_EmissionColor", Palette.Red * (0.03f * glowK));
            glowMat.SetColor("_Color", Palette.Red * (0.5f * glowK * glowK));
            glowMat.SetColor("_BaseColor", Palette.Red * (0.5f * glowK * glowK));
            if (wreckT > 2.5f)
            {
                transform.position += Vector3.down * 0.3f * dt;
                dustT -= dt;
                if (dustT <= 0f) { dustT = 0.4f; Impact.Dust(riseTarget + Vector3.up * 0.05f, 0.6f); }
            }
            if (wreckT > 6.5f) Destroy(gameObject);
        }

        void Explode()
        {
            exploded = true;
            Vector3 c = AimPoint;
            Impact.Spawn(c, Vector3.up, Palette.Red, ImpactKind.Death);
            Impact.Sparks(c, Vector3.up, Hot, 120, 6f);
            Vortex.Spawn(c, Vector3.up, Hot, 0.9f, 0.9f, 24);
            ShieldRipple.Spawn(new Vector3(c.x, riseTarget.y + 0.1f, c.z), Quaternion.LookRotation(Vector3.up), 1.6f, Hot);
            Feel.Flash(c, Hot, 6f, 7f, 0.45f);
            Sfx.Play(Sound.Debris, c, 0.9f);
            if (gather != null) Destroy(gather.gameObject);
            if (ring != null) Destroy(ring.gameObject);
            if (lamp != null) Destroy(lamp);
            if (flareT != null) Destroy(flareT.gameObject);
            if (sputter != null)
            {
                sputter.transform.SetParent(null, true);
                SetRate(sputter, 0f);
                Destroy(sputter.gameObject, 1f);
            }
            for (int i = 0; i < debris.Count; i++)
            {
                var p = debris[i];
                if (p == null) continue;
                bool isHead = p.name == "Core";
                Fling(p, c, isHead ? 1.3f : 1f);
            }
            debris.Clear();
        }

        void OnDestroy()
        {
            Targets.All.Remove(this);
            if (veinMat != null) Destroy(veinMat);
            if (glowMat != null) Destroy(glowMat);
            if (eyeMat != null) Destroy(eyeMat);
        }
    }
}
