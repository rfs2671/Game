using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// The Formation — Level 3 boss. A colossal, constantly shifting mass of basalt held together around a molten
    /// core: a ribcage of columns radiating from the core, a head with two burning eyes that never leave you, a crown
    /// of horns, two arms of loose boulders that grip the platform's lip, and a tail of rock trailing down into the
    /// abyss it rose from. Its core sits behind an iris of six stone petals.
    ///
    /// Attacks (all telegraphed, all in front of the player):
    ///  Rock barrage — it tears rocks up out of the abyss into an arc in front of it, they heat white, each glints
    ///    before it flies. Shield them, or pinch them out of the air and throw them back.
    ///  Ground rupture — it rears an arm and slams the lip; a fissure races into one half of your space, which heats
    ///    and trembles, then basalt spikes burst out of it. Step to the other half.
    ///  Compression pull — arms flung wide, it tears rocks out of the floor and drags them into itself to heal.
    ///    Force Push them (or knock them down with stones) before three reach it.
    /// Break all six petals and the core is bare for a few seconds: hit it. Each phase is harder (faster tells,
    /// fans and lobs, crusted petals that take two hits, combos), and between phases it screams, rebuilds itself from
    /// the abyss and burns hotter. Final phase: rip its petals off with telekinesis, then shatter it with a
    /// two-handed Force Push.
    /// </summary>
    public class Formation : MonoBehaviour, IDamageable, IPushable, ITarget
    {
        // ---------------------------------------------------------------- public API
        public System.Action OnDefeated;
        /// <summary>Raised when a new phase begins (1, 2, or 3 = final).</summary>
        public System.Action<int> OnPhaseChanged;
        public int maxHp = 9;
        public int Hp { get; private set; }
        public bool Alive => Hp > 0 && !emerging;
        public bool Exposed { get; private set; }
        public bool FinalPhase => Hp <= 1;
        public bool Emerging => emerging;
        public bool Dying => dying;
        /// <summary>0, 1, 2, then 3 = final.</summary>
        public int Phase => Hp > 6 ? 0 : Hp > 3 ? 1 : Hp > 1 ? 2 : 3;
        public string Status => Time.time < statusUntil ? statusHold : status;
        public Vector3 AimPoint => core != null ? core.position : transform.position;
        public float ExposedLeft => Exposed && !FinalPhase ? Mathf.Max(0f, exposedTimer) : 0f;
        public int PlatesLeft { get { int n = 0; foreach (var p in plates) if (p != null && !p.off) n++; return n; } }
        public int PlateCount => plates.Count;

        static readonly Color Ember = new Color(1f, 0.45f, 0.14f);
        static readonly Color Dust = new Color(0.6f, 0.6f, 0.66f, 0.35f);
        static Color PhaseColor(int p) => p == 0 ? new Color(1f, 0.62f, 0.18f) : p == 1 ? new Color(1f, 0.5f, 0.13f)
            : p == 2 ? new Color(1f, 0.36f, 0.09f) : new Color(1f, 0.78f, 0.5f);
        /// <summary>The phase's colour, for cached (shared) materials: the live core colour drifts every frame.</summary>
        Color KeyColor => PhaseColor(Phase);
        static float Cooldown(int p) => p == 0 ? 4.6f : p == 1 ? 3.7f : p == 2 ? 2.9f : 5.5f;
        static int CrustCount(int p) => p == 1 ? 2 : p == 2 ? 4 : 0;

        // Shoulder poses (Euler, shoulder space). z is "inward" for the left shoulder; the right one is mirrored.
        static readonly Vector3 PoseRest = new Vector3(-37f, 0f, 10f), PoseRaise = new Vector3(-150f, 0f, 14f),
            PoseSlam = new Vector3(-41f, 0f, 8f), PoseGather = new Vector3(-80f, 0f, 18f), PoseSpread = new Vector3(-75f, 0f, -35f),
            PoseDroop = new Vector3(-22f, 0f, 6f), PoseReach = new Vector3(-170f, 0f, -10f);

        class Part
        {
            public Transform t, bone;
            public Vector3 home, pos, off, vel;
            public Quaternion homeRot, rot;
            public float follow, wob, phase, delay, speed, orbit;
            public bool gone;
        }
        enum Attack { None, Barrage, Rupture, Pull, BarrageRupture, DoubleRupture }

        readonly List<Part> parts = new List<Part>();
        readonly List<ArmorPlate> plates = new List<ArmorPlate>();
        readonly List<Collider> bodyCols = new List<Collider>();
        readonly List<Material> mats = new List<Material>();
        readonly List<GameObject> temp = new List<GameObject>();
        Transform torso, head, shL, shR, tail, core;
        Part fistL, fistR;
        Material bodyMat, accentMat, coreMat, holdMat;
        Light coreLight;
        MeshRenderer coreFlare, coreGlow, eyeL, eyeR, maw;
        Chamber ch;
        GroundRupture rupture;
        Transform ruptureArm;
        float lastRuptureSide = 1f;
        Vector3 basePos, knock, knockVel, armLGoal = PoseReach, armRGoal = PoseReach;
        float armLRate = 2f, armRRate = 2f;
        Color coreColor, colorTarget;
        string status = "", statusHold = "";
        float statusUntil, flash, exposedTimer, attackCooldown = 2.4f, eyeBlaze, eyeIgnite, coreIgnite, blinkT, nextBlink = 3f,
            twitchT = 4f, groanT = 5f, attackGlow, sag, lean, headUp, stunned, implode, emergeT;
        int deathStage;   // 0 alive, 1 imploding, 2 breath, 3 gone
        bool emerging = true, transitioning, dying, warnedReturn;
        int epoch, attacksInPhase, absorbed;
        Attack lastAttack = Attack.None;
        bool barrageIntroduced, ruptureIntroduced, pullIntroduced;

        // ---------------------------------------------------------------- spawn + body
        public static Formation Spawn(Vector3 pos, Quaternion facing)
        {
            var go = new GameObject("TheFormation");
            go.transform.SetPositionAndRotation(pos, facing);
            var f = go.AddComponent<Formation>();
            f.Hp = f.maxHp;
            f.basePos = pos;
            f.coreColor = f.colorTarget = PhaseColor(0);
            f.BuildBody();
            Targets.All.Add(f);
            f.StartCoroutine(f.Brain());
            return f;
        }

        Material Inst(Material m) { var i = new Material(m); mats.Add(i); return i; }

        Transform Bone(string name, Vector3 local)
        {
            var t = new GameObject(name).transform;
            t.SetParent(transform, false);
            t.localPosition = local;
            return t;
        }

        Part AddPart(Transform bone, Mesh mesh, Material m, Vector3 home, Vector3 scale, Quaternion rot, float follow, float wob, bool collider)
        {
            var go = Build.Shape("Rock", mesh, m, transform, Vector3.zero, scale, rot, collider);
            var p = new Part { t = go.transform, bone = bone, home = home, homeRot = rot, follow = follow, wob = wob, phase = Random.value * 10f };
            p.pos = bone != null ? bone.localPosition + bone.localRotation * home : home;
            p.rot = rot;
            go.transform.localPosition = p.pos;
            if (collider) bodyCols.Add(go.GetComponent<Collider>());
            parts.Add(p);
            return p;
        }

        void BuildBody()
        {
            var rb = gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            Color cc = coreColor;
            bodyMat = Inst(Mats.Stone(Palette.Stone * 0.95f, Color.black, Surface.Cliff, 0.18f, cc * 0.1f, 0f, cc * 1.1f));
            accentMat = Inst(Mats.Stone(Palette.StoneLight * 0.72f, cc * 0.03f, Surface.Cliff, 0.18f, cc * 0.2f, 0f, cc * 2.2f));
            holdMat = Inst(Mats.Stone(Palette.StoneLight, Color.black, Surface.Cliff, 0.2f, cc * 0.3f, 0f, cc));
            coreMat = Inst(Mats.Lit(new Color(1f, 0.75f, 0.3f), cc * 3f));

            torso = Bone("Torso", Vector3.zero);
            head = Bone("Head", new Vector3(0f, 1.6f, -0.1f));
            shL = Bone("ShoulderL", new Vector3(-2.0f, 0.95f, -0.1f));
            shR = Bone("ShoulderR", new Vector3(2.0f, 0.95f, -0.1f));
            tail = Bone("Tail", new Vector3(0f, -1.3f, -0.45f));
            shL.localRotation = Quaternion.Euler(armLGoal);
            shR.localRotation = Quaternion.Euler(Mirror(armRGoal));

            var rnd = new System.Random(9);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            Quaternion RR() => Quaternion.Euler(R(0, 360), R(0, 360), R(0, 360));

            // The molten core: a white-hot sphere, its inner glow, a flare that leaks through the gaps in the armour.
            core = Build.Shape("Core", Meshes.Sphere, coreMat, torso, Vector3.zero, Vector3.one * 0.9f, null, true).transform;
            bodyCols.Add(core.GetComponent<Collider>());
            coreGlow = CFx.Glow("CoreGlow", torso, Vector3.zero, Quaternion.identity, Vector3.one * 2.6f, Color.black, true);
            // Just in front of the sphere, just behind the petals: it leaks through their seams and blazes when they are gone.
            coreFlare = CFx.Flare("CoreFlare", torso, new Vector3(0, 0, 0.47f), Color.black, 3.4f);
            coreLight = core.gameObject.AddComponent<Light>();
            coreLight.type = LightType.Point;
            coreLight.color = cc;
            coreLight.range = 16f;
            coreLight.intensity = 0f;
            coreLight.shadows = LightShadows.None;

            // Ribcage: basalt columns radiating out of the core, swept back.
            for (int i = 0; i < 8; i++)
            {
                float a = (i * 45f + R(-12f, 12f)) * Mathf.Deg2Rad;
                Vector3 d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                Vector3 axis = (d + Vector3.back * 0.65f).normalized;
                float len = R(2.0f, 2.9f);
                AddPart(torso, Meshes.BasaltV(i), i % 2 == 0 ? accentMat : bodyMat, d * 1.05f + axis * (len * 0.4f) + Vector3.back * 0.3f,
                    new Vector3(R(0.65f, 1.0f), len, R(0.65f, 0.95f)), Quaternion.FromToRotation(Vector3.up, axis), 6f, 0.03f, true);
            }
            // The mass behind: heavy boulders.
            for (int i = 0; i < 10; i++)
            {
                Vector3 d = Quaternion.Euler(R(-60f, 60f), 180f + R(-70f, 70f), 0) * Vector3.forward;
                float s = R(0.8f, 1.4f);
                AddPart(torso, Meshes.Rock(i + 10), bodyMat, d * R(1.2f, 1.7f) + Vector3.back * 0.4f, new Vector3(s, s * R(0.8f, 1.1f), s), RR(), 5f, 0.04f, i < 4);
            }
            // A collar of stones framing the iris.
            for (int i = 0; i < 7; i++)
            {
                float a = (i / 7f * 360f + 15f) * Mathf.Deg2Rad;
                Vector3 d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                AddPart(torso, Meshes.Rock(30 + i), i % 3 == 0 ? accentMat : bodyMat, d * R(1.0f, 1.15f) + Vector3.forward * 0.05f,
                    new Vector3(R(0.45f, 0.65f), R(0.4f, 0.6f), R(0.4f, 0.55f)), RR(), 7f, 0.02f, false);
            }

            // Head: a heavy brow and jaw with a slit of light between them, cheekbones, two burning eyes, horns.
            AddPart(head, Meshes.Rock(41), bodyMat, new Vector3(0, 0.22f, 0.12f), new Vector3(1.25f, 0.55f, 0.85f), Quaternion.Euler(-8f, 0, 0), 7f, 0.015f, true);
            AddPart(head, Meshes.Rock(42), bodyMat, new Vector3(0, -0.34f, 0.08f), new Vector3(1.05f, 0.5f, 0.8f), Quaternion.Euler(10f, 0, 0), 6f, 0.02f, true);
            AddPart(head, Meshes.Rock(43), accentMat, new Vector3(-0.6f, -0.02f, -0.02f), new Vector3(0.55f, 0.6f, 0.6f), RR(), 6f, 0.02f, false);
            AddPart(head, Meshes.Rock(44), accentMat, new Vector3(0.6f, -0.02f, -0.02f), new Vector3(0.55f, 0.6f, 0.6f), RR(), 6f, 0.02f, false);
            for (int i = 0; i < 5; i++)
            {
                float x = (i - 2) * 0.32f;
                Vector3 axis = new Vector3(x * 0.9f, 1f, -0.55f - Mathf.Abs(x) * 0.2f).normalized;
                float len = R(1.2f, 2.2f) * (i == 2 ? 1.25f : 1f);
                AddPart(head, Meshes.BasaltV(i + 2), accentMat, new Vector3(x, 0.45f, -0.25f) + axis * (len * 0.5f),
                    new Vector3(R(0.22f, 0.36f), len, R(0.22f, 0.34f)), Quaternion.FromToRotation(Vector3.up, axis), 5f, 0.02f, false);
            }
            eyeL = CFx.Flare("EyeL", head, new Vector3(-0.3f, -0.03f, 0.62f), Color.black, 0.75f);
            eyeR = CFx.Flare("EyeR", head, new Vector3(0.3f, -0.03f, 0.62f), Color.black, 0.75f);
            eyeL.transform.localScale = eyeR.transform.localScale = Vector3.zero;
            maw = CFx.Glow("Maw", head, new Vector3(0, -0.08f, 0.5f), Quaternion.identity, new Vector3(0.8f, 0.13f, 1f), Color.black);

            // Shoulders and arms: loose boulders on a chain, a fist of three at the end.
            float[] ys = { -0.6f, -1.2f, -1.8f, -2.35f, -2.9f };
            float[] ss = { 0.85f, 0.78f, 0.7f, 0.64f, 0.58f };
            for (int s = 0; s < 2; s++)
            {
                var sh = s == 0 ? shL : shR;
                float outward = s == 0 ? -1f : 1f;
                AddPart(sh, Meshes.Rock(50 + s), bodyMat, new Vector3(0, 0.1f, 0), Vector3.one * R(1.05f, 1.2f), RR(), 6f, 0.03f, true);
                AddPart(sh, Meshes.Rock(52 + s), accentMat, new Vector3(outward * 0.35f, 0.5f, -0.25f), Vector3.one * R(0.7f, 0.85f), RR(), 6f, 0.03f, false);
                for (int k = 0; k < ys.Length; k++)
                    AddPart(sh, Meshes.Rock(54 + s * 8 + k), k % 2 == 0 ? bodyMat : accentMat, new Vector3(R(-0.08f, 0.08f), ys[k], R(-0.08f, 0.08f)),
                        Vector3.one * ss[k] * R(0.9f, 1.1f), RR(), 7f - k * 0.8f, 0.03f, false);
                var fist = AddPart(sh, Meshes.Rock(70 + s), bodyMat, new Vector3(0, -3.45f, 0.1f), Vector3.one * 0.82f, RR(), 3.6f, 0.02f, false);
                AddPart(sh, Meshes.Rock(72 + s), accentMat, new Vector3(0.22f, -3.6f, 0.32f), Vector3.one * 0.55f, RR(), 3.4f, 0.02f, false);
                AddPart(sh, Meshes.Rock(74 + s), bodyMat, new Vector3(-0.2f, -3.62f, 0.26f), Vector3.one * 0.5f, RR(), 3.4f, 0.02f, false);
                if (s == 0) fistL = fist; else fistR = fist;
            }

            // The tail: rock trailing down into the abyss, swaying and dripping molten light.
            for (int i = 0; i < 10; i++)
            {
                float u = i / 9f;
                float sz = Mathf.Lerp(1.05f, 0.35f, u) * R(0.85f, 1.15f);
                AddPart(tail, Meshes.Rock(80 + i), i % 4 == 0 ? accentMat : bodyMat,
                    new Vector3(R(-0.5f, 0.5f) * (1f - u * 0.5f), -0.2f - u * u * 6.5f - u * 0.5f, R(-0.4f, 0.4f)), Vector3.one * sz, RR(),
                    Mathf.Lerp(4f, 1.4f, u), 0.05f + u * 0.1f, false);
            }
            var drips = Build.Particles("Drips", tail, cc, 0.03f, 0.2f, 1.6f, 10f, 0.8f, true);
            drips.transform.localPosition = new Vector3(0, -0.6f, 0);
            var dm = drips.main; dm.gravityModifier = 0.8f; dm.maxParticles = 60;
            dm.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.045f);
            drips.Play();

            // Loose stones orbiting the mass.
            for (int i = 0; i < 20; i++)
            {
                float s = R(0.15f, 0.4f);
                var p = AddPart(null, Meshes.Rock(100 + i), i % 4 == 0 ? accentMat : bodyMat, new Vector3(R(2.2f, 3.4f), R(-1.2f, 2.6f), R(-1.2f, -0.2f)),
                    Vector3.one * s, RR(), 2.5f, 0f, false);
                p.speed = R(0.15f, 0.45f) * (rnd.NextDouble() < 0.5 ? -1f : 1f);
                p.orbit = R(0f, 6.28f);
            }

            // The iris: six stone petals over the core, their seams leaking its light.
            for (int i = 0; i < 6; i++)
            {
                float a = (i * 60f + 30f) * Mathf.Deg2Rad;
                Vector3 radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                Vector3 n = (radial * 0.55f + Vector3.forward).normalized;
                Vector3 home = radial * 0.42f + Vector3.forward * 0.5f;
                Quaternion rot = Quaternion.LookRotation(n, radial);
                var m = Inst(Mats.Stone(Palette.StoneLight * 0.9f, cc * 0.04f, Surface.Cliff, 0.2f, cc * 0.25f, 0f, cc * 2.2f));
                var go = Build.Shape("Plate", Meshes.Rock(500 + i), m, torso, home, new Vector3(0.62f, 0.8f, 0.3f), rot, true);
                var pl = go.AddComponent<ArmorPlate>();
                pl.owner = this; pl.home = home; pl.homeRot = rot; pl.mat = m;
                pl.rb = go.AddComponent<Rigidbody>();
                pl.rb.isKinematic = true;
                pl.col = go.GetComponent<Collider>();
                pl.rend = go.GetComponent<MeshRenderer>();
                plates.Add(pl);
                bodyCols.Add(pl.col);
            }
        }

        static Vector3 Mirror(Vector3 e) => new Vector3(e.x, -e.y, -e.z);

        /// <summary>The platform floor under a fist (clamped onto the causeway in front of the player).</summary>
        static Vector3 FloorUnder(Vector3 world)
        {
            Vector3 l = Arena.Local(world);
            l.x = Mathf.Clamp(l.x, -3f, 3f);
            l.y = 0f;
            l.z = Mathf.Clamp(l.z, 1.8f, Chamber.EdgeZ - 0.15f);
            return Arena.Root.TransformPoint(l);
        }

        void SetArms(Vector3 left, Vector3 right, float rate) { armLGoal = left; armRGoal = right; armLRate = armRRate = rate; }
        void SetArm(Transform sh, Vector3 pose, float rate)
        {
            if (sh == shL) { armLGoal = pose; armLRate = rate; }
            else { armRGoal = pose; armRRate = rate; }
        }

        /// <summary>The shoulder that sits over a given half of the player's space (arena x sign).</summary>
        Transform ShoulderOver(float side)
        {
            float l = Arena.Local(shL.position).x, r = Arena.Local(shR.position).x;
            return Mathf.Sign(l) == side ? shL : Mathf.Sign(r) == side ? shR : (side > 0 ? (l > r ? shL : shR) : (l < r ? shL : shR));
        }

        void SetStatus(string s, float hold = 0f)
        {
            if (hold > 0f) { statusHold = s; statusUntil = Time.time + hold; }
            else status = s;
        }

        // ---------------------------------------------------------------- brain
        IEnumerator Brain()
        {
            yield return Emerge();
            while (!dying)
            {
                if (transitioning || Exposed || stunned > 0f) { yield return null; continue; }
                attackCooldown -= Time.deltaTime;
                if (attackCooldown > 0f) { yield return null; continue; }
                var a = Pick();
                lastAttack = a;
                attacksInPhase++;
                int ep = epoch, p = Phase;
                switch (a)
                {
                    case Attack.Barrage: yield return Barrage(ep, p, 0, null); break;
                    case Attack.Rupture: yield return RuptureAttack(ep, p, 0f, true); break;
                    case Attack.Pull: yield return PullAttack(ep, p); break;
                    case Attack.BarrageRupture: yield return BarrageRupture(ep, p); break;
                    case Attack.DoubleRupture: yield return DoubleRupture(ep, p); break;
                }
                if (dying) yield break;
                if (!Exposed) SetArms(PoseRest, PoseRest, 2.2f);
                lean = 0f; headUp = 0f;
                status = Exposed ? status : "";
                attackCooldown = Cooldown(Phase);
            }
        }

        bool Aborted(int ep) => ep != epoch || dying || transitioning || Exposed;

        Attack Pick()
        {
            int p = Phase;
            if (p == 3) return Attack.Barrage;
            if (p == 0)
            {
                // Teach: two barrages first, then the rupture, then alternate.
                if (attacksInPhase < 2) return Attack.Barrage;
                if (!ruptureIntroduced) return Attack.Rupture;
                return lastAttack == Attack.Rupture ? Attack.Barrage : Random.value < 0.55f ? Attack.Rupture : Attack.Barrage;
            }
            if (p == 1)
            {
                if (!pullIntroduced) return Attack.Pull;
                return Weighted(new[] { Attack.Barrage, Attack.Rupture, Attack.Pull }, new[] { 2f, 1.6f, 1f });
            }
            if (attacksInPhase == 0) return Attack.BarrageRupture;     // announce the escalation
            return Weighted(new[] { Attack.Barrage, Attack.Rupture, Attack.Pull, Attack.BarrageRupture, Attack.DoubleRupture },
                new[] { 1.6f, 1.2f, 1.1f, 1.5f, 1.2f });
        }

        Attack Weighted(Attack[] a, float[] w)
        {
            float sum = 0f;
            for (int i = 0; i < a.Length; i++) if (a[i] != lastAttack) sum += w[i];
            float r = Random.value * sum;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == lastAttack) continue;
                r -= w[i];
                if (r <= 0f) return a[i];
            }
            return a[0] != lastAttack ? a[0] : a[1];
        }

        // ---------------------------------------------------------------- entrance
        IEnumerator Emerge()
        {
            emerging = true;
            ch = Env.Current as Chamber;
            Vector3 deep = basePos + Vector3.down * 11f;
            transform.position = deep;
            foreach (var p in parts)
            {
                p.pos = new Vector3(Random.Range(-4f, 4f), Random.Range(-14f, -5f), Random.Range(-3f, 3f));
                p.delay = p.bone == head ? Random.Range(0.1f, 0.6f)
                    : p.bone == shL || p.bone == shR ? Random.Range(0.8f, 1.6f)
                    : p.bone == torso ? Random.Range(1.2f, 2.4f)
                    : p.bone == tail ? Random.Range(1.8f, 3f) : Random.Range(1.6f, 3.4f);
                p.t.localPosition = p.pos;
            }
            foreach (var pl in plates) pl.transform.localPosition = pl.home + Vector3.down * 9f;
            SetArms(PoseReach, PoseReach, 2f);
            Sfx.Play(Sound.Rumble, basePos + Vector3.down * 6f, 1f, 0.42f);
            Sfx.Play(Sound.Assemble, basePos + Vector3.down * 4f, 1f, 0.5f);
            bool gripped = false, landed = false, ignited = false, roared = false;
            const float T = 5.8f;
            for (emergeT = 0f; emergeT < T; emergeT += Time.deltaTime)
            {
                float k = Mathf.Clamp01(emergeT / 4.3f);
                float e = 1f - Mathf.Pow(1f - k, 3f);
                transform.position = Vector3.Lerp(deep, basePos, e);
                FacePlayer(Time.deltaTime, 1.5f);
                float pk = Mathf.SmoothStep(0, 1, Mathf.Clamp01((emergeT - 2.6f) / 1.3f));
                foreach (var pl in plates) if (pl != null) pl.transform.localPosition = Vector3.Lerp(pl.home + Vector3.down * 9f, pl.home, pk);
                if (!gripped && emergeT > 2.3f) { gripped = true; SetArms(PoseRest, PoseRest, 4.5f); Sfx.Play(Sound.Whoosh, AimPoint, 0.8f, 0.45f); }
                if (gripped && !landed && emergeT > 3.0f)
                {
                    // Its fists come down on the lip.
                    landed = true;
                    foreach (var f in new[] { fistL, fistR })
                    {
                        if (f == null || f.t == null) continue;
                        Vector3 hp = FloorUnder(f.t.position);
                        Impact.Dust(hp, 1.5f);
                        Impact.Sparks(hp, Vector3.up, Ember, 30, 3f);
                        if (ch != null) ch.CrumbleAt(ch.EdgePoint(Arena.Local(hp).x), 7, 2f);
                        Sfx.Play(Sound.Thump, hp, 1f, 0.5f);
                    }
                    Feel.Shake(0.02f);
                    JoltAll(Vector3.up * 0.6f);
                }
                if (!ignited && emergeT > 3.6f) { ignited = true; Sfx.Play(Sound.Charge, AimPoint, 0.8f, 0.4f); }
                if (ignited) coreIgnite = Mathf.Clamp01((emergeT - 3.6f) / 0.8f);
                if (!roared && emergeT > 4.5f)
                {
                    roared = true;
                    eyeBlaze = 1f;
                    headUp = 0.9f;
                    Sfx.Play(Sound.Roar, AimPoint, 1f, 0.72f);
                    Sfx.Play(Sound.Rumble, AimPoint, 1f, 0.5f);
                    Feel.Shake(0.045f);
                    Feel.Flash(AimPoint + transform.forward, coreColor, 9f, 30f, 1.2f);
                    CFx.Blast(AimPoint, coreColor, 1f, 9f, 0.7f);
                    CFx.DustRing(Arena.W(0, 0, Chamber.EdgeZ - 0.4f), Dust, 4.5f, 60, 0.55f, 2.2f);
                    CFx.GroundRing(Arena.W(0, 0, Chamber.EdgeZ - 0.2f), coreColor * 0.8f, 14f, 1.1f);
                    if (ch != null) ch.Pulse(coreColor, 1.2f);
                    AudioDirector.ForceCombat(14f);
                    knockVel += Vector3.up * 0.8f;
                }
                if (roared) eyeIgnite = Mathf.Clamp01((emergeT - 4.5f) / 0.15f);
                yield return null;
            }
            foreach (var pl in plates) if (pl != null) pl.transform.localPosition = pl.home;
            coreIgnite = eyeIgnite = 1f;
            headUp = 0f;
            emerging = false;
            attackCooldown = 2.2f;
        }

        // ---------------------------------------------------------------- attacks
        IEnumerator Wait(float s, int ep)
        {
            for (float t = 0f; t < s; t += Time.deltaTime) { if (Aborted(ep)) yield break; yield return null; }
        }

        IEnumerator Barrage(int ep, int p, int countOverride, Transform oneArm)
        {
            int count = countOverride > 0 ? countOverride : p == 0 ? 3 : p == 1 ? 4 : p == 2 ? 5 : 3;
            float tell = p == 0 ? 1.4f : p == 1 ? 1.05f : p == 2 ? 0.85f : 1.1f;
            float interval = p == 0 ? 0.7f : p == 1 ? 0.52f : p == 2 ? 0.4f : 0.6f;
            float speed = p == 0 ? 4.2f : p == 1 ? 4.8f : p == 2 ? 5.4f : 4.4f;
            if (oneArm == null)
            {
                SetStatus(!barrageIntroduced ? "It's gathering rocks to throw. Raise an open palm to shield, or pinch one out of the air and throw it back."
                    : p >= 1 ? "Rock barrage — they're spreading out: move your shield!" : "Rock barrage!");
                SetArms(PoseGather, PoseGather, 3f);
            }
            else SetArm(oneArm, PoseGather, 3f);
            barrageIntroduced = true;
            eyeBlaze = 1f; attackGlow = 1f; lean = 0.6f;
            Sfx.Play(Sound.Charge, AimPoint, 0.9f, 0.55f);
            Sfx.Play(Sound.Growl, AimPoint, 0.8f, 0.48f);

            // Rocks tear up out of the abyss into an arc in front of it.
            var rocks = new List<Transform>();
            var homes = new List<Vector3>();
            var from = new List<Vector3>();
            for (int i = 0; i < count; i++)
            {
                float u = count == 1 ? 0f : i / (count - 1f) - 0.5f;
                Vector3 hold = new Vector3(u * 1.9f, 0.35f + Mathf.Cos(u * Mathf.PI) * 0.3f, 1.2f);
                Vector3 start = hold + new Vector3(u * 3f, -7f - Random.value * 2f, -0.5f);
                var r = Build.Shape("Gathered", Meshes.Rock(Random.Range(0, 30)), holdMat, transform, start, Vector3.one * 0.3f, Random.rotation).transform;
                rocks.Add(r); homes.Add(hold); from.Add(start); temp.Add(r.gameObject);
            }
            for (float t = 0f; t < tell; t += Time.deltaTime)
            {
                if (Aborted(ep)) { DropRocks(rocks); yield break; }
                for (int i = 0; i < rocks.Count; i++)
                {
                    if (rocks[i] == null) continue;
                    float k = Mathf.Clamp01((t - i * 0.08f) / (tell * 0.6f));
                    float e = 1f - Mathf.Pow(1f - k, 3f);
                    rocks[i].localPosition = Vector3.Lerp(from[i], homes[i], e) + Random.insideUnitSphere * (0.018f * t / tell);
                    rocks[i].Rotate(90f * Time.deltaTime, 60f * Time.deltaTime, 0, Space.Self);
                }
                float heat = t / tell;
                holdMat.SetColor("_VeinColor", coreColor * Mathf.Lerp(0.5f, 3.4f, heat));
                holdMat.SetColor("_EmissionColor", coreColor * (0.35f * heat));
                yield return null;
            }
            for (int i = 0; i < rocks.Count; i++)
            {
                if (Aborted(ep)) { DropRocks(rocks); yield break; }
                var r = rocks[i];
                if (r == null) continue;
                // It glints white a beat before it flies.
                CFx.Flare("Glint", r, Vector3.zero, Palette.White, 3f);
                Sfx.Play(Sound.Charge, r.position, 0.35f, 1.6f);
                for (float g = 0f; g < 0.15f; g += Time.deltaTime) { if (Aborted(ep)) { DropRocks(rocks); yield break; } yield return null; }
                if (HandInput.I == null || HandInput.Head == null) break;
                Vector3 pos = r.position;
                Vector3 target = HandInput.Head.position;
                if (p >= 1 && i % 2 == 1) target += HandInput.Head.right * (i % 4 == 1 ? 0.38f : -0.38f);   // fan: sweep the shield
                bool lob = p == 2 && i == rocks.Count - 1;                                                     // and one dropping from above
                float g2 = lob ? 2.4f : 0f;
                Vector3 aim = target - pos;
                if (lob) { float flight = aim.magnitude / speed; aim = target + Vector3.up * (0.5f * g2 * flight * flight) - pos; }
                FormationShots.Fire(pos, aim, speed, KeyColor, transform, g2);
                Sfx.Play(Sound.Fire, pos, 0.9f, 0.6f);
                Sfx.Play(Sound.Whoosh, pos, 0.6f, 0.7f);
                Impact.Sparks(pos, (target - pos).normalized, coreColor, 14, 2.5f);
                temp.Remove(r.gameObject);
                Destroy(r.gameObject);
                rocks[i] = null;
                knockVel -= transform.forward * 0.25f;   // recoil
                yield return Wait(interval, ep);
            }
            lean = 0f;
        }

        void DropRocks(List<Transform> rocks)
        {
            var cold = Mats.Stone(Palette.Stone, Color.black, Surface.Cliff);
            foreach (var r in rocks)
            {
                if (r == null) continue;
                temp.Remove(r.gameObject);
                r.SetParent(null, true);
                var mr = r.GetComponent<MeshRenderer>();
                if (mr) mr.sharedMaterial = cold;
                var d = r.gameObject.AddComponent<FallingDebris>();
                d.vel = Vector3.down * 0.5f + Random.insideUnitSphere;
                d.spin = Random.insideUnitSphere * 120f;
                d.life = 3f;
            }
            rocks.Clear();
        }

        IEnumerator RuptureAttack(int ep, int p, float forcedSide, bool waitForEruption)
        {
            if (HandInput.I == null || HandInput.Head == null) yield break;
            float side = forcedSide != 0f ? forcedSide : (Arena.HeadLocal.x >= 0f ? 1f : -1f);
            float tell = forcedSide != 0f ? 1.5f : p == 0 ? 2.4f : p == 1 ? 2.0f : 1.6f;
            SetStatus(!ruptureIntroduced ? "It's going to break the floor on your side. Step across to the other half of your space!"
                : forcedSide != 0f ? "Again: step back across!" : "Ground rupture: step across!");
            ruptureIntroduced = true;
            var sh = ShoulderOver(side);
            ruptureArm = sh;
            // Wind-up: it rears back with one arm high.
            SetArm(sh, PoseRaise, 3.2f);
            headUp = 1f; lean = -0.6f; eyeBlaze = 1f; attackGlow = 1f;
            Sfx.Play(Sound.Growl, AimPoint, 1f, 0.45f);
            yield return Wait(0.75f, ep);
            if (Aborted(ep)) yield break;
            // The slam.
            SetArm(sh, PoseSlam, 16f);
            lean = 0.9f; headUp = 0f;
            Sfx.Play(Sound.Whoosh, sh.position, 0.9f, 0.5f);
            yield return Wait(0.22f, ep);
            if (Aborted(ep)) yield break;
            var fist = sh == shL ? fistL : fistR;
            Vector3 hit = FloorUnder(fist != null && fist.t != null ? fist.t.position : sh.position);
            Impact.Spawn(hit, Vector3.up, Ember, ImpactKind.Heavy, 1.4f);
            CFx.DustRing(hit, Dust, 3f, 30, 0.45f);
            Sfx.Play(Sound.Thump, hit, 1f, 0.45f);
            Feel.Shake(0.02f);
            if (ch != null) { ch.CrumbleAt(ch.EdgePoint(Arena.Local(hit).x), 8, 2f); ch.Rumble(0.004f, tell); }
            JoltAll(Vector3.up * 0.5f);
            lastRuptureSide = side;
            var rp = GroundRupture.Spawn(side, tell, hit, 2);
            rupture = rp;
            if (!waitForEruption) yield break;
            while (rp != null && !rp.Erupted)
            {
                if (Aborted(ep)) { rp.Cancel(); yield break; }
                yield return null;
            }
            lean = 0f;
            SetArm(sh, PoseRest, 2.5f);
            yield return Wait(0.6f, ep);
        }

        IEnumerator BarrageRupture(int ep, int p)
        {
            yield return RuptureAttack(ep, p, 0f, false);
            if (Aborted(ep)) { if (rupture != null) rupture.Cancel(); yield break; }
            var rp = rupture;
            var other = ruptureArm == shL ? shR : shL;
            SetStatus("Step across — and stop its rocks!");
            yield return Barrage(ep, p, 3, other);
            while (rp != null && !rp.Done)
            {
                if (Aborted(ep)) { rp.Cancel(); yield break; }
                yield return null;
            }
        }

        IEnumerator DoubleRupture(int ep, int p)
        {
            yield return RuptureAttack(ep, p, 0f, true);
            if (Aborted(ep)) yield break;
            yield return RuptureAttack(ep, p, -lastRuptureSide, true);
        }

        IEnumerator PullAttack(int ep, int p)
        {
            int count = p >= 2 ? 5 : 4;
            float speed = p >= 2 ? 1.5f : 1.15f;
            SetStatus(!pullIntroduced ? "It's tearing up the floor to feed on it and heal. Force Push the rocks away, or knock them down with stones!"
                : "It's feeding: push the rocks away!");
            pullIntroduced = true;
            SetArms(PoseSpread, PoseSpread, 2.5f);
            headUp = 0.6f; eyeBlaze = 1f; attackGlow = 1f;
            Sfx.Play(Sound.Pull, AimPoint, 1f, 0.5f);
            Sfx.Play(Sound.Roar, AimPoint, 0.7f, 0.62f);
            var vortex = Vortex.Spawn(AimPoint + transform.forward * 0.9f, transform.forward, coreColor, 1.5f, 0f, 30, true, transform, 1f);
            temp.Add(vortex.gameObject);
            absorbed = 0;
            var rocks = new List<PullRock>();
            for (int i = 0; i < count; i++)
            {
                float u = count == 1 ? 0.5f : i / (count - 1f);
                Vector3 local = new Vector3(Mathf.Lerp(-1.7f, 1.7f, u) + Random.Range(-0.2f, 0.2f), 0f, Random.Range(1.6f, 3.3f));
                rocks.Add(PullRock.Create(this, Arena.Root.TransformPoint(local), speed, i * 0.3f, KeyColor));
            }
            for (float t = 0f; t < 14f; t += Time.deltaTime)
            {
                if (Aborted(ep)) break;
                bool any = false;
                foreach (var r in rocks) if (r != null) { any = true; break; }
                if (!any) break;
                yield return null;
            }
            foreach (var r in rocks) if (r != null) r.Drop();
            if (vortex != null) { temp.Remove(vortex.gameObject); Destroy(vortex.gameObject); }
            if (Aborted(ep)) yield break;
            SetArms(PoseGather, PoseGather, 4f);    // it closes on what it caught
            yield return Wait(0.5f, ep);
            if (Aborted(ep)) yield break;
            if (absorbed >= 3) Heal();
            else
            {
                stunned = 1.4f;
                Sfx.Play(Sound.Growl, AimPoint, 1f, 1.15f);
                SetStatus("You starved it.", 2f);
                knockVel -= transform.forward * 0.8f;
                JoltAll(-transform.forward * 0.8f);
            }
        }

        void Heal()
        {
            int ceiling = Phase == 0 ? 9 : Phase == 1 ? 6 : 3;
            Hp = Mathf.Min(ceiling, Hp + 1);
            Hud.Say("It drank them in and healed.", 2.5f);
            Grow(3);
            attackGlow = 1f;
            Sfx.Play(Sound.Assemble, AimPoint, 1f, 0.7f);
            Feel.Flash(AimPoint, coreColor, 5f, 10f, 0.6f);
            if (ch != null) ch.Pulse(coreColor, 0.6f);
        }

        /// <summary>Called by a PullRock that reached the core.</summary>
        public void Absorb()
        {
            absorbed++;
            attackGlow = 1f;
            Sfx.Play(Sound.Compress, AimPoint, 0.7f, 0.7f);
            Impact.Sparks(AimPoint + transform.forward * 0.6f, transform.forward, coreColor, 30, 3f);
            Feel.Flash(AimPoint + transform.forward * 0.5f, coreColor, 3f, 6f, 0.3f);
            JoltAll(-transform.forward * 0.5f);
            Grow(1);
        }

        // ---------------------------------------------------------------- body reactions
        void JoltAll(Vector3 worldDir)
        {
            Vector3 l = transform.InverseTransformDirection(worldDir);
            foreach (var p in parts) if (!p.gone) p.vel += l * Random.Range(0.6f, 1.3f);
        }

        void Grow(int n)
        {
            for (int i = 0; i < n && parts.Count < 120; i++)
            {
                Vector3 d = Quaternion.Euler(Random.Range(-70f, 70f), 180f + Random.Range(-80f, 80f), 0) * Vector3.forward;
                float s = Random.Range(0.55f, 1.1f);
                var p = AddPart(torso, Meshes.Rock(Random.Range(0, 30)), Random.value < 0.3f ? accentMat : bodyMat, d * Random.Range(1.3f, 2f) + Vector3.back * 0.3f,
                    Vector3.one * s, Random.rotation, Random.Range(1.6f, 2.6f), 0.04f, false);
                p.pos = p.home + new Vector3(Random.Range(-3f, 3f), -Random.Range(9f, 14f), Random.Range(-1f, 2f));
                p.t.localPosition = p.pos;
            }
        }

        /// <summary>Chunks of the mass blown off by a hit: they tumble away into the abyss, their light going out.</summary>
        void LoseChunks(int n, Vector3 dir)
        {
            var cold = Mats.Stone(Palette.Stone * 0.9f, Color.black, Surface.Cliff, 0.18f, default, 0f, KeyColor * 0.4f);
            for (int tries = 0; tries < n * 4 && n > 0; tries++)
            {
                var p = parts[Random.Range(0, parts.Count)];
                if (p.gone || p.t == null || (p.bone != torso && p.bone != null)) continue;
                n--;
                p.gone = true;
                var col = p.t.GetComponent<Collider>();
                if (col != null) { bodyCols.Remove(col); Destroy(col); }
                p.t.SetParent(null, true);
                var mr = p.t.GetComponent<MeshRenderer>();
                if (mr) mr.sharedMaterial = cold;
                var d = p.t.gameObject.AddComponent<FallingDebris>();
                d.vel = (p.t.position - AimPoint).normalized * Random.Range(2f, 5f) + dir * 2f + Vector3.up * 1.5f;
                d.spin = Random.insideUnitSphere * 200f;
                d.gravity = 8f;
                d.life = 4f;
            }
        }

        void PlateLost(ArmorPlate p)
        {
            knockVel -= transform.forward * 0.6f;
            JoltAll(-transform.forward * 0.6f);
            eyeBlaze = Mathf.Max(eyeBlaze, 0.6f);
            Sfx.Play(Sound.Growl, AimPoint, 0.9f, 1.12f);
            if (PlatesLeft == 0) Expose();
        }

        void Expose()
        {
            if (Exposed || dying) return;
            Exposed = true;
            epoch++;
            if (rupture != null) rupture.Cancel();
            exposedTimer = Phase == 0 ? 8f : Phase == 1 ? 7f : 6f;
            warnedReturn = false;
            Feel.HitStop(0.12f);
            Feel.Flash(AimPoint + transform.forward * 0.4f, coreColor, 8f, 14f, 0.9f);
            CFx.Blast(AimPoint, coreColor, 1f, 6f, 0.5f);
            Vortex.Spawn(AimPoint, transform.forward, coreColor, 1.7f, 1.6f, 40);
            Sfx.Play(Sound.Roar, AimPoint, 1f, 1.2f);
            Sfx.Play(Sound.Rupture, AimPoint, 0.6f, 1.4f);
            Feel.Shake(0.025f);
            knockVel += -transform.forward * 1.2f + Vector3.up * 0.4f;
            SetArms(PoseDroop, PoseDroop, 3f);
            headUp = 0f; lean = 0f;
            SetStatus(FinalPhase ? "The core is bare. Shatter it with a TWO-HANDED Force Push!" : "Its core is exposed: throw everything you have at it!");
            AudioDirector.ForceCombat(8f);
            if (ch != null) ch.Pulse(coreColor, 0.7f);
        }

        /// <summary>The petals fly back from wherever they fell (out of the abyss if need be) and the iris closes.</summary>
        void Regenerate(int crust = -1)
        {
            Exposed = false;
            warnedReturn = false;
            int k = 0;
            int c = crust >= 0 ? crust : CrustCount(Phase);
            foreach (var p in plates)
            {
                if (p == null) continue;
                bool withCrust = c-- > 0;
                if (p.off && !p.returning) StartCoroutine(ReturnPlate(p, k++ * 0.07f, 0.85f, withCrust));
                else if (!p.off && !p.returning) { p.SetCrust(withCrust); p.hits = withCrust ? 2 : 1; }
            }
            Sfx.Play(Sound.Assemble, AimPoint, 1f, 0.75f);
            Sfx.Play(Sound.Roar, AimPoint, 0.6f, 0.85f);
            attackCooldown = Mathf.Max(attackCooldown, 2.5f);
            SetArms(PoseRest, PoseRest, 2.2f);
            status = "";
        }

        IEnumerator ReturnPlate(ArmorPlate p, float delay, float dur, bool crust)
        {
            p.returning = true;
            for (float t = 0f; t < delay; t += Time.deltaTime) yield return null;
            if (p == null || dying) yield break;
            p.Restore();
            Vector3 from = p.transform.position;
            Quaternion fromRot = p.transform.rotation;
            for (float t = 0f; t < 0.2f; t += Time.deltaTime)
            {
                if (p == null || dying) yield break;
                p.transform.position = from + Random.insideUnitSphere * 0.02f;
                yield return null;
            }
            if (Arena.Placed && from.y > Arena.Root.position.y - 1f) Impact.Dust(from, 0.4f);
            for (float k = 0f; k < 1f; )
            {
                if (p == null || dying) yield break;
                k = Mathf.Min(1f, k + Time.deltaTime / dur);
                float e = k * k * (3f - 2f * k);
                Vector3 to = torso.TransformPoint(p.home);
                Vector3 ctrl = (from + to) * 0.5f + Vector3.up * 1.4f;
                float u = 1f - e;
                p.transform.position = u * u * from + 2f * u * e * ctrl + e * e * to;
                p.transform.rotation = Quaternion.Slerp(fromRot, torso.rotation * p.homeRot, e);
                yield return null;
            }
            if (p == null || dying) yield break;
            p.transform.SetParent(torso, true);
            p.transform.localPosition = p.home;
            p.transform.localRotation = p.homeRot;
            p.off = false;
            p.returning = false;
            p.SetCrust(crust);
            p.hits = crust ? 2 : 1;
            Impact.Sparks(p.transform.position, transform.forward, coreColor, 14, 2f);
            Sfx.Play(Sound.Hit, p.transform.position, 0.45f, 1.25f);
            if (FinalPhase) MakeTearable(p);
        }

        /// <summary>Final phase: the petals can be ripped off with telekinesis.</summary>
        void MakeTearable(ArmorPlate p)
        {
            if (p == null || p.GetComponent<Throwable>() != null) return;
            // A shared (cached) material: the torn petal outlives the boss as a throwable stone. Its rim breathes:
            // "you can take this".
            Color kc = KeyColor;
            p.rend.sharedMaterial = Mats.Stone(Palette.StoneLight * 0.9f, kc * 0.06f, Surface.Cliff, 0.2f, kc * 0.55f, 0.8f, kc * 2.6f);
            p.SetCrust(false);
            var th = p.gameObject.AddComponent<Throwable>();
            th.rb = p.rb;
            th.tearable = true;
            th.damage = 1;
            th.spawnPoint = Arena.W(0f, 1.2f, 1.8f);
            p.rb.mass = 3f;
            var plate = p;
            th.OnTorn += _ => Torn(plate);
        }

        void Torn(ArmorPlate plate)
        {
            if (plate == null) return;
            Vector3 socket = torso.TransformPoint(plate.home);
            plate.off = true;
            if (plate.col != null) foreach (var bc in bodyCols) if (bc != null && bc != plate.col) Physics.IgnoreCollision(plate.col, bc);
            // It is dragged toward you as the petal rips out, molten light spraying from the socket.
            knockVel += transform.forward * 0.9f;
            JoltAll(transform.forward * 1.5f);
            Sfx.Play(Sound.Roar, AimPoint, 0.9f, 1.3f);
            Sfx.Play(Sound.Rupture, socket, 0.6f, 1.2f);
            Feel.HitStop(0.08f);
            Feel.Shake(0.02f);
            CFx.Embers(socket, coreColor, 50, 4f, 0.2f);
            Impact.Sparks(socket, transform.forward, coreColor, 60, 5f);
            Feel.Flash(socket, coreColor, 4f, 6f, 0.4f);
            eyeBlaze = 1f;
            Destroy(plate);
            if (PlatesLeft == 0) Expose();
            else SetStatus($"Rip it away! {PlatesLeft} left.", 1.5f);
        }

        // ---------------------------------------------------------------- damage
        public void Damage(int amount, Vector3 point, Vector3 dir)
        {
            if (!Alive || dying || transitioning) return;
            if (FinalPhase || !Exposed || Vector3.Distance(point, AimPoint) > 1.15f) { Deflect(point, dir); return; }
            int floor = Phase == 0 ? 6 : Phase == 1 ? 3 : 1;
            Hp = Mathf.Max(floor, Hp - Mathf.Max(1, amount));
            CoreHit(point, dir);
            if (Hp == floor) StartCoroutine(PhaseShift());
        }

        void Deflect(Vector3 point, Vector3 dir)
        {
            Impact.Sparks(point, -dir, Palette.White, 20, 3f);
            Sfx.Play(Sound.Crack, point, 0.6f, 0.7f);
            JoltAll(dir.normalized * 0.25f);
        }

        /// <summary>The payoff: white flash, hit-stop, a scream, chunks blown off the mass.</summary>
        void CoreHit(Vector3 point, Vector3 dir)
        {
            flash = 0.25f;
            Vector3 n = dir.sqrMagnitude > 0.01f ? -dir.normalized : transform.forward;
            Feel.HitStop(0.09f);
            Feel.Shake(0.03f);
            Feel.Flash(AimPoint + n * 0.4f, Palette.White, 9f, 16f, 0.5f);
            CFx.Blast(AimPoint, Color.Lerp(coreColor, Palette.White, 0.5f), 0.8f, 5f, 0.4f);
            Impact.Spawn(AimPoint + n * 0.3f, n, coreColor, ImpactKind.Heavy, 1.6f);
            CFx.Embers(AimPoint, coreColor, 60, 4f, 0.3f);
            Sfx.Play(Sound.Roar, AimPoint, 1f, 1.35f);
            Sfx.Play(Sound.Rupture, AimPoint, 0.6f, 1.3f);
            knockVel += -n * 1.2f + Vector3.up * 0.3f;
            JoltAll(-n * 1.6f);
            LoseChunks(3, -n);
            if (ch != null) ch.Pulse(coreColor, 0.6f);
        }

        /// <summary>Between phases: it screams, the shock rolls over the platform, it rebuilds itself from the abyss
        /// bigger and hotter, and the iris closes again — crusted.</summary>
        IEnumerator PhaseShift()
        {
            transitioning = true;
            epoch++;
            int p = Phase;
            if (rupture != null) rupture.Cancel();
            status = "";
            yield return new WaitForSeconds(0.35f);
            if (dying) yield break;
            SetArms(PoseRaise, PoseRaise, 4f);
            headUp = 1f; lean = -0.8f; eyeBlaze = 1f; attackGlow = 1f;
            Sfx.Play(Sound.Roar, AimPoint, 1f, 0.7f);
            Sfx.Play(Sound.Rumble, AimPoint, 1f, 0.5f);
            Feel.Shake(0.04f);
            Feel.Flash(AimPoint + transform.forward, coreColor, 8f, 25f, 1.2f);
            CFx.Blast(AimPoint, coreColor, 1f, 10f, 0.8f);
            CFx.DustRing(Arena.W(0, 0, Chamber.EdgeZ - 0.3f), Dust, 4.5f, 60, 0.5f, 2.2f);
            CFx.GroundRing(Arena.W(0, 0, Chamber.EdgeZ - 0.2f), coreColor, 12f, 1f);
            if (ch != null) { ch.Pulse(coreColor, 1.2f); ch.Rumble(0.006f, 3f); }
            AudioDirector.Stinger("stg_engage", 0.85f);
            AudioDirector.ForceCombat(12f);
            OnPhaseChanged?.Invoke(p);
            colorTarget = PhaseColor(p);
            yield return new WaitForSeconds(1.3f);
            if (dying) yield break;
            Grow(p == 3 ? 3 : 7);
            Exposed = true;            // so Regenerate brings every petal home
            Regenerate(CrustCount(p));
            yield return new WaitForSeconds(1.6f);
            if (dying) yield break;
            SetArms(PoseRest, PoseRest, 2f);
            headUp = 0f; lean = 0f;
            SetStatus(p == 1 ? "It's rebuilt its armour, and some petals are crusted over: those take two hits. Compression crushes straight through."
                : p == 2 ? "It's burning hotter and faster. Keep moving, keep breaking it."
                : "It's holding itself together by force. Grab its petals with telekinesis and RIP them away.", 4f);
            attackCooldown = 2.2f;
            attacksInPhase = 0;
            lastAttack = Attack.None;
            transitioning = false;
        }

        public void Push(Vector3 impulse, bool heavy)
        {
            if (!Alive || dying || transitioning) return;
            if (FinalPhase && Exposed)
            {
                if (heavy) { StartCoroutine(Shatter()); return; }
                Hud.Say("Both hands. All at once.", 2f);
                flash = 0.1f;
                JoltAll(impulse.normalized * 0.4f);
                return;
            }
            // It feels it, but it does not move.
            JoltAll(impulse.normalized * (heavy ? 0.6f : 0.3f));
            Sfx.Play(Sound.Crack, AimPoint, 0.5f, 0.7f);
        }

        /// <summary>The player died: it closes up and gives them a moment.</summary>
        public void OnPlayerDied()
        {
            if (dying || emerging) return;
            epoch++;
            if (rupture != null) rupture.Cancel();
            if (Exposed && !FinalPhase) Regenerate();
            attackCooldown = 4.5f;
            Sfx.Play(Sound.Growl, AimPoint, 1f, 0.5f);
        }

        // ---------------------------------------------------------------- death
        IEnumerator Shatter()
        {
            dying = true;
            epoch++;
            Hp = 0;
            Targets.All.Remove(this);
            status = ""; statusUntil = 0f;
            if (rupture != null) rupture.Cancel();
            Vector3 c0 = AimPoint;
            Vector3 toPlayer = transform.forward;
            // The push lands.
            Feel.HitStop(0.15f);
            Feel.Shake(0.04f);
            Feel.Flash(c0 + toPlayer * 0.5f, Color.Lerp(Palette.Blue, Palette.White, 0.5f), 8f, 14f, 0.5f);
            Sfx.Play(Sound.PushHeavy, c0, 1f, 0.6f);
            Sfx.Play(Sound.Roar, c0, 1f, 0.55f);
            Vortex.Spawn(c0, toPlayer, coreColor, 3f, 1.25f, 60, false, null, 1f);
            if (ch != null) ch.Rumble(0.006f, 1.5f);
            SetArms(PoseSpread, PoseSpread, 6f);
            headUp = 1f; eyeBlaze = 1f;
            // Implosion: the mass is dragged into the core and the light drains into it.
            deathStage = 1;
            for (float t = 0f; t < 1.15f; t += Time.deltaTime)
            {
                implode = Mathf.SmoothStep(0f, 1f, t / 1.15f);
                if (core) core.localScale = Vector3.one * Mathf.Lerp(0.9f, 0.3f, implode);
                if (Random.value < Time.deltaTime * 10f)
                {
                    Vector3 s = c0 + Random.onUnitSphere * 2.5f;
                    Impact.Sparks(s, (c0 - s).normalized, coreColor, 12, 4f);
                }
                yield return null;
            }
            // A held breath.
            deathStage = 2;
            for (float t = 0f; t < 0.22f; t += Time.deltaTime) yield return null;
            // Detonation.
            deathStage = 3;
            Vector3 c = AimPoint;
            Feel.HitStop(0.12f);
            Feel.Shake(0.08f);
            Feel.Flash(c, Palette.White, 14f, 45f, 1.6f);
            Feel.Flash(c + toPlayer * 2f, coreColor, 10f, 30f, 2.8f);
            CFx.Blast(c, Palette.White, 1f, 26f, 0.9f);
            CFx.Blast(c, coreColor, 2f, 18f, 1.8f);
            CFx.GroundRing(Arena.W(0, 0, Chamber.EdgeZ - 0.2f), coreColor, 22f, 1.3f);
            CFx.DustRing(Arena.W(0, 0, Chamber.EdgeZ - 0.4f), Dust, 6f, 80, 0.6f, 2.5f);
            CFx.Embers(c, coreColor, 200, 9f, 1f, 4f);
            Impact.Spawn(c, toPlayer, coreColor, ImpactKind.Death);
            Sfx.Play(Sound.Death, c, 1f, 0.55f);
            Sfx.Play(Sound.Rupture, c, 1f, 0.7f);
            Sfx.Play(Sound.Debris, c, 1f, 0.6f);
            Sfx.Play(Sound.Thump, c, 1f, 0.45f);
            if (ch != null) { ch.Pulse(Palette.White, 1.5f); ch.Rumble(0.01f, 2f); }

            // The remains keep this boss's materials alive until the last piece has gone, then cool and clean up.
            var remains = new GameObject("FormationRemains");
            var reaper = remains.AddComponent<MaterialReaper>();
            reaper.mats.AddRange(mats);
            mats.Clear();
            foreach (var m in new[] { bodyMat, accentMat })
            {
                var cool = remains.AddComponent<VeinFade>();
                cool.m = m; cool.veinFrom = coreColor * 3f; cool.veinTo = Color.black; cool.rimFrom = coreColor * 0.3f; cool.rimTo = Color.black;
                cool.duration = 3f; cool.delay = 0.6f;
            }
            Destroy(remains, 8f);

            // Every piece is blasted outward and rains down into the abyss.
            foreach (var p in parts)
            {
                if (p.gone || p.t == null) continue;
                p.gone = true;
                var col = p.t.GetComponent<Collider>();
                if (col != null) Destroy(col);
                p.t.SetParent(null, true);
                Vector3 d = p.t.position - c;
                d = d.sqrMagnitude > 0.01f ? d.normalized : Random.onUnitSphere;
                var fd = p.t.gameObject.AddComponent<FallingDebris>();
                fd.vel = d * Random.Range(7f, 16f) + Vector3.up * Random.Range(1f, 4f) + toPlayer * Random.Range(0f, 2f);
                fd.spin = Random.insideUnitSphere * Random.Range(120f, 420f);
                fd.gravity = 7f;
                fd.drag = 0.4f;
                fd.life = Random.Range(4f, 6f);
            }
            foreach (var pl in plates)
            {
                if (pl == null || pl.transform.parent != torso) continue;
                pl.transform.SetParent(null, true);
                if (pl.rb != null) pl.rb.isKinematic = true;
                var fd = pl.gameObject.AddComponent<FallingDebris>();
                fd.vel = (pl.transform.position - c).normalized * Random.Range(8f, 14f) + Vector3.up * 2f;
                fd.spin = Random.insideUnitSphere * 300f;
                fd.gravity = 7f;
                fd.life = 5f;
            }
            if (core) core.gameObject.SetActive(false);
            foreach (var r in new Renderer[] { coreFlare, coreGlow, eyeL, eyeR, maw }) if (r) r.enabled = false;
            OnDefeated?.Invoke();

            // Secondary bursts through the debris cloud.
            for (int i = 0; i < 4; i++)
            {
                for (float t = 0f; t < 0.17f; t += Time.deltaTime) yield return null;
                Vector3 b = c + Random.insideUnitSphere * 2.5f;
                Impact.Spawn(b, Random.onUnitSphere, coreColor, ImpactKind.Stone, 1.6f);
                Feel.Flash(b, coreColor, 5f, 10f, 0.5f);
                Sfx.Play(Sound.Debris, b, 0.8f, Random.Range(0.6f, 0.8f));
            }
            for (float t = 0f; t < 3f; t += Time.deltaTime) yield return null;
            Destroy(gameObject);
        }

        void OnDestroy()
        {
            Targets.All.Remove(this);
            if (rupture != null) rupture.Cancel();
            foreach (var g in temp) if (g != null) Destroy(g);
            if (!dying) foreach (var p in plates) if (p != null && p.transform.parent == null) Destroy(p.gameObject);
            foreach (var m in mats) if (m != null) Destroy(m);
        }

        // ---------------------------------------------------------------- per frame
        void FacePlayer(float dt, float rate)
        {
            if (HandInput.I == null || HandInput.Head == null) return;
            Vector3 to = Vec.FlatNorm(HandInput.Head.position - basePos);
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(to), 1f - Mathf.Exp(-rate * dt));
        }

        void Update()
        {
            float dt = Time.deltaTime;
            float T = Time.time;
            flash -= dt;
            attackGlow = Mathf.MoveTowards(attackGlow, 0f, dt * 0.6f);
            stunned -= dt;
            coreColor = Color.Lerp(coreColor, colorTarget, 1f - Mathf.Exp(-dt * 0.8f));
            float breath = Mathf.Sin(T * 1.14f);

            if (!emerging && !dying)
            {
                knockVel += (-knock * 16f - knockVel * 5f) * dt;
                knock += knockVel * dt;
                sag = Mathf.MoveTowards(sag, Exposed ? 1f : stunned > 0f ? 0.6f : 0f, dt * 2f);
                transform.position = basePos + Vector3.up * (breath * 0.12f) + knock + Vector3.down * (sag * 0.35f);
                FacePlayer(dt, 0.7f);

                if (Exposed && !FinalPhase && !transitioning)
                {
                    exposedTimer -= dt;
                    if (!warnedReturn && exposedTimer < 1.6f)
                    {
                        warnedReturn = true;
                        SetStatus("It's pulling its armour back!", 1.6f);
                        Sfx.Play(Sound.Assemble, AimPoint, 0.8f, 0.7f);
                    }
                    if (exposedTimer <= 0f) Regenerate();
                }
                Menace(dt);
            }

            // Bones.
            torso.localPosition = new Vector3(0f, breath * 0.04f - sag * 0.2f, -lean * 0.1f);
            torso.localRotation = Quaternion.Slerp(torso.localRotation,
                Quaternion.Euler(lean * 12f + sag * 10f, Mathf.Sin(T * 0.3f) * 3f, Mathf.Sin(T * 0.23f) * 2f), 1f - Mathf.Exp(-3f * dt));
            head.localPosition = new Vector3(0f, 1.6f - sag * 0.3f, -0.1f + lean * 0.12f);
            if (HandInput.I != null && HandInput.Head != null)
            {
                Vector3 look = HandInput.Head.position - head.position;
                if (look.sqrMagnitude > 0.01f)
                {
                    var want = Quaternion.Inverse(transform.rotation) * Quaternion.LookRotation(look)
                               * Quaternion.Euler(-headUp * 25f + sag * 25f, 0f, Mathf.Sin(T * 0.5f) * 10f);
                    head.localRotation = Quaternion.Slerp(head.localRotation, want, 1f - Mathf.Exp(-2f * dt));
                }
            }
            shL.localRotation = Quaternion.Slerp(shL.localRotation, Quaternion.Euler(armLGoal), 1f - Mathf.Exp(-armLRate * dt));
            shR.localRotation = Quaternion.Slerp(shR.localRotation, Quaternion.Euler(Mirror(armRGoal)), 1f - Mathf.Exp(-armRRate * dt));
            tail.localPosition = new Vector3(Mathf.Sin(T * 0.4f) * 0.35f, -1.3f, -0.45f + Mathf.Sin(T * 0.33f) * 0.2f);
            tail.localRotation = Quaternion.Euler(Mathf.Sin(T * 0.3f) * 6f, 0f, Mathf.Sin(T * 0.45f) * 8f);

            UpdateParts(dt, T, breath);
            UpdateLight(dt, T, breath);
        }

        void Menace(float dt)
        {
            // Wrongness: sudden jolts through the mass, the head snapping, low groans.
            if ((twitchT -= dt) <= 0f)
            {
                twitchT = Random.Range(2.5f, 5.5f) / (1f + Phase * 0.3f);
                Vector3 j = Random.onUnitSphere * Random.Range(1.5f, 3f);
                Transform group = Random.value < 0.5f ? head : Random.value < 0.5f ? shL : shR;
                foreach (var p in parts) if (!p.gone && (p.bone == group || Random.value < 0.15f)) p.vel += j * Random.Range(0.6f, 1.2f);
                if (group == head) head.localRotation *= Quaternion.Euler(Random.Range(-15f, 15f), Random.Range(-20f, 20f), Random.Range(-15f, 15f));
                Sfx.Play(Sound.Crack, AimPoint + Random.insideUnitSphere * 1.5f, 0.45f, 0.5f);
            }
            if ((groanT -= dt) <= 0f)
            {
                groanT = Random.Range(4f, 8f);
                Sfx.Play(Random.value < 0.5f ? Sound.Growl : Sound.Rumble, AimPoint, 0.55f, Random.Range(0.4f, 0.5f));
            }
        }

        void UpdateParts(float dt, float T, float breath)
        {
            Vector3 coreL = torso.localPosition;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.gone || p.t == null) continue;
                Vector3 target;
                Quaternion trot;
                if (p.bone == null)
                {
                    p.orbit += dt * p.speed;
                    float a = p.orbit;
                    target = new Vector3(Mathf.Cos(a) * p.home.x, p.home.y + Mathf.Sin(a * 0.7f + p.phase) * 0.35f, Mathf.Sin(a) * p.home.x * 0.55f + p.home.z);
                    trot = Quaternion.Euler(T * 20f * p.speed, T * 14f, 0f) * p.homeRot;
                }
                else
                {
                    Vector3 h = p.home;
                    if (p.bone == torso) h = Quaternion.Euler(0f, 0f, Mathf.Sin(T * 0.13f + p.phase) * 6f) * h * (1f + breath * 0.025f);
                    h += new Vector3(Mathf.Sin(T * 0.7f + p.phase), Mathf.Sin(T * 0.9f + p.phase * 1.3f), Mathf.Sin(T * 0.6f + p.phase * 0.7f)) * p.wob;
                    target = p.bone.localPosition + p.bone.localRotation * h;
                    trot = p.bone.localRotation * p.homeRot;
                }
                if (implode > 0f) target = Vector3.Lerp(target, coreL, implode * 0.8f);
                float f = emerging && emergeT < p.delay ? 0.35f : implode > 0f ? p.follow + implode * 6f : p.follow;
                float k = 1f - Mathf.Exp(-f * dt);
                p.pos = Vector3.Lerp(p.pos, target, k);
                p.rot = Quaternion.Slerp(p.rot, trot, k);
                p.vel += (-p.off * 55f - p.vel * 6f) * dt;
                p.off += p.vel * dt;
                p.t.localPosition = p.pos + p.off;
                p.t.localRotation = p.rot;
            }
        }

        void UpdateLight(float dt, float T, float breath)
        {
            // Eyes: they ignite at the roar, blink now and then, blaze before attacks, flicker when hurt.
            eyeBlaze = Mathf.MoveTowards(eyeBlaze, 0f, dt * 0.7f);
            if ((nextBlink -= dt) <= 0f) { blinkT = 0.14f; nextBlink = Random.Range(3f, 7f); }
            blinkT -= dt;
            float open = blinkT > 0f ? 0.05f : 1f;
            float hurt = flash > 0f ? Random.Range(0.3f, 1.6f) : 1f;
            float dim = dying ? (deathStage >= 2 ? 0f : 1.5f) : Exposed || stunned > 0f ? 0.45f + Random.value * 0.3f : 1f;
            float es = 0.75f * eyeIgnite * (1f + eyeBlaze * 0.9f) * open * hurt * dim;
            if (eyeL) eyeL.transform.localScale = Vector3.one * es;
            if (eyeR) eyeR.transform.localScale = Vector3.one * es;
            Color ec = Color.Lerp(coreColor, Palette.White, 0.35f + eyeBlaze * 0.3f);
            CFx.Tint(eyeL, ec * (0.9f + eyeBlaze));
            CFx.Tint(eyeR, ec * (0.9f + eyeBlaze));
            CFx.Tint(maw, coreColor * (0.35f + eyeBlaze * 0.7f + attackGlow * 0.4f) * coreIgnite);

            // Core: leaking through the petals, blazing when bare, white on a hit, drained in death.
            float bare = plates.Count > 0 ? 1f - PlatesLeft / (float)plates.Count : 0f;
            float pulseX = Exposed ? 0.5f + 0.5f * Mathf.Sin(T * (FinalPhase ? 9f : 14f)) : 0f;
            float flick = 0.88f + 0.12f * Mathf.PerlinNoise(T * 8f, 0.7f);
            float glow = flash > 0f ? 9f : Exposed ? 5f + pulseX * 2f : 2.4f + attackGlow * 2f + bare * 1.5f;
            Color cc = flash > 0f ? Palette.White : coreColor;
            float ig = coreIgnite;
            if (dying)
            {
                cc = Color.Lerp(coreColor, Palette.White, implode);
                glow = deathStage == 1 ? 5f + implode * 10f : deathStage == 2 ? 2f : 0f;
                ig = deathStage == 2 ? 0.35f : 1f;
            }
            coreMat.SetColor("_EmissionColor", cc * glow * ig * flick);
            coreMat.SetColor("_Color", cc);
            coreMat.SetColor("_BaseColor", cc);
            if (coreLight)
            {
                coreLight.color = cc;
                coreLight.intensity = dying && deathStage >= 2 ? 0f : (1.6f + glow * 0.5f) * ig * flick;
            }
            float fl = Exposed ? 1.6f + pulseX : 0.55f + bare * 0.7f + attackGlow * 0.6f;
            if (dying) fl = deathStage == 1 ? 1.5f + implode * 3f : deathStage == 2 ? 0.25f : 0f;
            CFx.Tint(coreFlare, cc * fl * ig * flick);
            CFx.Tint(coreGlow, cc * (Exposed ? 0.45f + pulseX * 0.2f : 0.16f + bare * 0.2f) * ig);

            // Veins: the whole mass breathes with the core and flares when it strikes or is struck.
            if (!dying || deathStage < 3)
            {
                float v = (1f + 0.25f * breath + attackGlow * 1.2f + (flash > 0f ? 3f : 0f) + (dying ? implode * 3f : 0f)) * Mathf.Max(0.15f, ig);
                bodyMat.SetColor("_VeinColor", coreColor * 1.1f * v);
                bodyMat.SetColor("_RimColor", coreColor * (0.1f + attackGlow * 0.15f));
                accentMat.SetColor("_VeinColor", coreColor * 2.2f * v);
                foreach (var p in plates)
                {
                    if (p == null || p.mat == null || p.rend == null || p.rend.sharedMaterial != p.mat) continue;
                    if (!p.off) p.mat.SetColor("_VeinColor", coreColor * (2.2f + attackGlow + (flash > 0f ? 6f : 0f)) * Mathf.Max(0.2f, ig));
                    else if (p.returning || (warnedReturn && Exposed))
                        p.mat.SetColor("_VeinColor", coreColor * (1.6f + Mathf.Sin(T * 30f + p.GetInstanceID()) * 0.8f));
                }
            }
        }

        // ---------------------------------------------------------------- armour
        /// <summary>A petal of the iris over the core. Breaks off with weight: it tears loose, tumbles, its light
        /// cools, and it lands with a thud (or falls into the abyss) until the boss calls it back.</summary>
        public class ArmorPlate : MonoBehaviour, IDamageable, ICompressible
        {
            public Formation owner;
            public Vector3 home;
            public Quaternion homeRot = Quaternion.identity;
            public bool off;
            /// <summary>Crusted petals take two hits (Compression crushes straight through).</summary>
            public int hits = 1;
            internal bool returning, sunk;
            internal Material mat;
            internal Rigidbody rb;
            internal Collider col;
            internal MeshRenderer rend;
            Transform crust;
            float lastThud;

            public Vector3 Point => transform.position;
            public bool CanCompress => PowerSet.Compress && owner != null && !off && !returning && !owner.FinalPhase && !owner.emerging
                                       && !owner.dying && !owner.transitioning;
            void OnEnable() => Compressibles.All.Add(this);
            void OnDisable() => Compressibles.All.Remove(this);

            public void Damage(int amount, Vector3 point, Vector3 dir)
            {
                if (owner == null || owner.FinalPhase || owner.emerging || owner.dying || owner.transitioning) return;
                Hit(dir, amount);
            }

            public void Compress() => Break(owner != null ? -owner.transform.forward : Vector3.up);

            void Hit(Vector3 dir, int amount)
            {
                if (off || returning) return;
                if (hits > 1 && amount < 5) { hits--; CrackCrust(dir); return; }
                Break(dir);
            }

            void CrackCrust(Vector3 dir)
            {
                var cold = Mats.Stone(Palette.Stone * 0.7f, Color.black, Surface.Rock);
                if (crust != null)
                {
                    Vector3 cp = crust.position;
                    for (int i = 0; i < 3; i++)
                    {
                        var d = CFx.Debris(Meshes.Rock(Random.Range(0, 30)), cold, cp + Random.insideUnitSphere * 0.15f, Vector3.one * Random.Range(0.14f, 0.24f),
                            Random.rotation, -dir.normalized * Random.Range(1f, 2.5f) + Random.insideUnitSphere * 1.5f + Vector3.up, 3f);
                        d.gravity = 9f;
                    }
                    Destroy(crust.gameObject);
                    crust = null;
                }
                Vector3 p = transform.position;
                Impact.Sparks(p, -dir, owner.coreColor, 40, 3.5f);
                Impact.Dust(p, 0.6f);
                Sfx.Play(Sound.Crack, p, 1f, 0.85f);
                Sfx.Play(Sound.Hit, p, 0.9f, 0.7f);
                Feel.HitStop(0.04f);
                owner.JoltAll(dir.normalized * 0.4f);
            }

            public void Break(Vector3 dir)
            {
                if (off || owner == null) return;
                off = true;
                SetCrust(false);
                Vector3 pos = transform.position;
                Vector3 fwd = owner.transform.forward;
                Vector3 radial = pos - owner.AimPoint;
                radial -= Vector3.Project(radial, fwd);
                radial = radial.sqrMagnitude > 1e-4f ? radial.normalized : Vector3.up;
                Vector3 socket = owner.torso.TransformPoint(home);
                transform.SetParent(null, true);
                if (col != null) foreach (var bc in owner.bodyCols) if (bc != null && bc != col) Physics.IgnoreCollision(col, bc);
                rb.isKinematic = false;
                rb.useGravity = true;
                rb.mass = 30f;
                rb.maxDepenetrationVelocity = 1f;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                Phys.SetVel(rb, radial * Random.Range(2f, 3f) + fwd * Random.Range(1.2f, 2.2f) + Vector3.up * Random.Range(1.2f, 2.2f));
                rb.angularVelocity = Vector3.Cross(radial, fwd) * Random.Range(2f, 4f) + Random.insideUnitSphere;
                var cool = gameObject.AddComponent<VeinFade>();
                cool.m = mat;
                cool.veinFrom = owner.coreColor * 4f; cool.veinTo = owner.coreColor * 0.15f;
                cool.rimFrom = owner.coreColor * 0.5f; cool.rimTo = Color.black;
                cool.duration = 1.8f;
                Impact.Spawn(pos, dir.sqrMagnitude > 0.01f ? -dir.normalized : fwd, owner.coreColor, ImpactKind.Heavy, 1.3f);
                CFx.Embers(socket, owner.coreColor, 36, 3.5f, 0.15f);
                Sfx.Play(Sound.Crack, pos, 1f, 0.6f);
                Sfx.Play(Sound.Debris, pos, 0.7f, 0.7f);
                owner.PlateLost(this);
            }

            internal void SetCrust(bool on)
            {
                if (on && crust == null)
                {
                    var m = Mats.Stone(Palette.Stone * 0.7f, Color.black, Surface.Rock, 0.15f, Color.black, 0f, new Color(1f, 0.45f, 0.14f) * 0.35f);
                    crust = Build.Shape("Crust", Meshes.Rock(Random.Range(0, 30)), m, transform, new Vector3(0f, 0f, 0.45f), new Vector3(1.12f, 1.05f, 0.75f)).transform;
                }
                else if (!on && crust != null) { Destroy(crust.gameObject); crust = null; }
            }

            internal void Restore()
            {
                sunk = false;
                if (rend) rend.enabled = true;
                if (rb != null)
                {
                    if (!rb.isKinematic) Phys.SetVel(rb, Vector3.zero);
                    rb.isKinematic = true;
                    rb.useGravity = false;
                    rb.interpolation = RigidbodyInterpolation.None;
                }
                var vf = GetComponent<VeinFade>();
                if (vf) Destroy(vf);
            }

            void OnCollisionEnter(Collision c)
            {
                if (!off || returning) return;
                float v = c.relativeVelocity.magnitude;
                if (v < 1.2f || Time.time - lastThud < 0.2f) return;
                lastThud = Time.time;
                Vector3 p = c.contactCount > 0 ? c.GetContact(0).point : transform.position;
                Sfx.Play(Sound.Hit, p, Mathf.Clamp01(v / 6f), 0.5f);
                if (v > 2.5f) { Impact.Dust(p, 0.7f); Feel.Shake(0.004f); Sfx.Play(Sound.Thump, p, Mathf.Clamp01(v / 8f), 0.6f); }
            }

            void Update()
            {
                // Fell into the abyss: rest out of sight until it is called back.
                if (off && !sunk && !returning && rb != null && !rb.isKinematic && Arena.Placed && transform.position.y < Arena.Root.position.y - 7f)
                {
                    sunk = true;
                    rb.isKinematic = true;
                    if (rend) rend.enabled = false;
                }
            }
        }

        /// <summary>A rock torn out of the floor and dragged toward the core during the Compression pull. Force Push it
        /// (or hit it with a stone) and it bursts apart.</summary>
        public class PullRock : MonoBehaviour, IPushable, IDamageable
        {
            public Formation owner;
            public float speed = 1.4f;
            float delay, t, endT;
            bool pushed, dropped, emerged;
            Vector3 floor, vel, spin;
            Color color;
            MeshRenderer flare;
            TrailRenderer trail;

            public static PullRock Create(Formation owner, Vector3 floorWorld, float speed, float delay, Color c)
            {
                float s = Random.Range(0.3f, 0.4f);
                var go = Build.Shape("Pulled", Meshes.RockHi(Random.Range(0, 30)), Mats.Stone(Palette.Stone, c * 0.05f, Surface.Cliff, 0.18f, c * 0.3f, 0.6f, c * 1.8f),
                    null, floorWorld + Vector3.down * 0.4f, Vector3.one * s, Random.rotation, true);
                var rb = go.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                var pr = go.AddComponent<PullRock>();
                pr.owner = owner; pr.speed = speed; pr.delay = delay; pr.color = c; pr.floor = floorWorld;
                pr.flare = CFx.Flare("Glow", go.transform, Vector3.zero, Color.black, 0.9f / s);
                pr.trail = go.AddComponent<TrailRenderer>();
                pr.trail.sharedMaterial = Mats.Additive(Color.white);
                pr.trail.startColor = c * 0.6f;
                pr.trail.endColor = new Color(c.r, c.g, c.b, 0f);
                pr.trail.time = 0.45f;
                pr.trail.startWidth = s * 0.7f;
                pr.trail.endWidth = 0f;
                pr.trail.emitting = false;
                return pr;
            }

            void Update()
            {
                float dt = Time.deltaTime;
                t += dt;
                if (pushed || dropped)
                {
                    vel += Vector3.down * 9.81f * dt;
                    transform.position += vel * dt;
                    transform.Rotate(spin * dt, Space.World);
                    float k = (t - endT) / 1.6f;
                    if (k > 0.6f) transform.localScale *= Mathf.Max(0f, 1f - dt * 3f);
                    if (k >= 1f) Destroy(gameObject);
                    return;
                }
                if (owner == null || owner.dying) { Drop(); return; }
                float u = t - delay;
                if (u < 0f) return;
                if (u < 0.5f)
                {
                    // Torn out of the floor.
                    if (!emerged)
                    {
                        emerged = true;
                        Impact.Dust(floor + Vector3.up * 0.03f, 0.6f);
                        Impact.Debris(floor + Vector3.up * 0.05f, Vector3.up, 3, 0.6f);
                        Sfx.Play(Sound.Crack, floor, 0.8f, 0.7f);
                    }
                    float e = 1f - Mathf.Pow(1f - u / 0.5f, 3f);
                    transform.position = Vector3.Lerp(floor + Vector3.down * 0.4f, floor + Vector3.up * 0.45f, e) + Random.insideUnitSphere * 0.01f;
                    CFx.Tint(flare, color * (0.6f * e));
                    return;
                }
                if (trail) trail.emitting = true;
                Vector3 to = owner.AimPoint - transform.position;
                float d = to.magnitude;
                if (d < 0.9f)
                {
                    owner.Absorb();
                    Destroy(gameObject);
                    return;
                }
                float s = speed * (0.55f + Mathf.Clamp01((u - 0.5f) / 2.5f) * 0.6f);
                transform.position += to / d * s * dt + Random.insideUnitSphere * 0.004f;
                transform.Rotate(70f * dt, 45f * dt, 0f, Space.Self);
                CFx.Tint(flare, color * (0.5f + 0.3f * Mathf.Sin(t * 9f)));
            }

            public void Push(Vector3 impulse, bool heavy)
            {
                if (pushed || dropped) return;
                pushed = true;
                endT = t;
                Vector3 d = impulse.sqrMagnitude > 1e-4f ? impulse.normalized : Vector3.forward;
                Vector3 p = transform.position;
                Impact.Spawn(p, -d, Palette.Blue, ImpactKind.Stone, 0.9f);
                Sfx.Play(Sound.Crack, p, 0.8f, 1.1f);
                // It bursts apart; the pieces tumble away and fall.
                var cold = Mats.Stone(Palette.Stone, Color.black, Surface.Cliff);
                float s = transform.localScale.x;
                for (int i = 0; i < 5; i++)
                {
                    var fd = CFx.Debris(Meshes.Rock(Random.Range(0, 30)), cold, p + Random.insideUnitSphere * s * 0.3f, Vector3.one * s * Random.Range(0.3f, 0.5f),
                        Random.rotation, d * Random.Range(4f, 8f) + Random.insideUnitSphere * 3f + Vector3.up * 2f, 2.5f);
                    fd.gravity = 9.81f;
                }
                Destroy(gameObject);
            }

            public void Damage(int amount, Vector3 point, Vector3 dir) => Push(dir, false);

            /// <summary>Released (the attack ended or the boss is gone): it drops and crumbles.</summary>
            public void Drop()
            {
                if (pushed || dropped) return;
                dropped = true;
                endT = t;
                vel = Vector3.down * 0.5f;
                spin = Random.insideUnitSphere * 120f;
                if (trail) trail.emitting = false;
                CFx.Tint(flare, Color.black);
            }
        }
    }
}
