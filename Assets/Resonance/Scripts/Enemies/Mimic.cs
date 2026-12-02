using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// The Mimic: a tall, voiceless figure of broken station concrete with a pale blank mask split by one vertical slit,
    /// hovering just off the floor, its legs hanging. It copies you, wrongly. Its long arms follow your hands from a
    /// delayed recording of them, mirrored like a reflection, down to the fingers (open, fist, pinch); the delay drifts,
    /// sometimes it holds a pose dead still and then snaps to catch up, and later it starts moving a beat before you do.
    /// It mirrors where you stand, and steps closer when you do. The tubes over it dim and stutter, the paperwork orbits it.
    ///
    /// Its core sits in a cage of stone ribs that only unfold when its arms go up: raise both hands above your head and,
    /// a moment later, it does too. Ribs can also be crushed one by one with Compression. A throw into the exposed core is
    /// a powerful hit: hit-stop, its body flies apart and reforms, and it reels, still open, for a follow-up.
    ///
    /// The fight escalates in three phases, each ended by a break (it bursts apart and hangs in the air in silence while
    /// the lights die, then snaps back together):
    /// 1. it mirrors and fires telegraphed bolts from its palm (the palm turns to you and gathers red light);
    /// 2. it learns: the ribs close again after a few seconds even with your hands up, motion goes stop-motion, and it
    ///    lunges: it glitches across the floor to you, rears back with both arms (Force Push now staggers it open), and slashes;
    /// 3. it opens only briefly, fires two bolts at once, lunges more often, and sometimes moves before you do.
    /// Its death: everything freezes, the lights go out, the body implodes into the core and detonates.
    /// </summary>
    public class Mimic : MonoBehaviour, IDamageable, ITarget, IPushable
    {
        public System.Action OnDied;
        public int hp = 12;
        public const int MaxHp = 12;
        public bool Alive => hp > 0 && state != State.Dying;
        public Vector3 AimPoint => core != null ? core.position : transform.position + Vector3.up * 1.5f;
        public bool Exposed { get; private set; }
        /// <summary>1..3: escalation phase.</summary>
        public int Phase { get; private set; } = 1;
        public bool Formed => state != State.Forming;
        /// <summary>It has stopped copying a raised-hands pose (phase 2+).</summary>
        public bool Refusing => Time.time < refuseUntil;
        public bool Lunging => state == State.Blink || state == State.Windup || state == State.Slash;
        public bool WindingUp => state == State.Windup;
        /// <summary>Hits its ribs turned away (the level escalates its hints with this).</summary>
        public int Deflects { get; private set; }
        public int CoreHits { get; private set; }

        enum State { Forming, Mirror, Charge, Blink, Windup, Slash, Recover, Stagger, Break, Dying }
        State state = State.Forming;
        float stateT;

        static readonly Color CoreColor = new Color(1f, 0.26f, 0.1f);
        static readonly Color Pale = new Color(0.9f, 0.93f, 1f);

        // ---------------------------------------------------------------- body
        class Part
        {
            public Transform t;
            public Vector3 home, scatterDir, glitch, baseScale, formStart, formCtrl;
            public Quaternion homeRot, spin;
            public float delay, scatterK;
            public bool arm;
            public Plate plate;
        }
        readonly List<Part> parts = new List<Part>();
        readonly List<Part> chips = new List<Part>();

        class Arm
        {
            public float side;
            public Transform upper, elbow, fore, palm;
            public Transform[] knuckle = new Transform[5], mid = new Transform[5];
            public Vector3 hand, handSmooth, fingersDir = Vector3.up, palmDir = Vector3.forward;
            public float open = 1f, pinch, gather;
            public Renderer gatherHalo;
        }
        readonly Arm armL = new Arm { side = -1f }, armR = new Arm { side = 1f };

        class Plate : MonoBehaviour, ICompressible
        {
            public Mimic owner;
            public Vector3 home, outDir;
            public Quaternion homeRot;
            public bool gone;
            public Renderer rend;
            public Vector3 Point => transform.position;
            public bool CanCompress => PowerSet.Compress && !gone && owner != null && owner.Alive && owner.Formed && owner.state != State.Break;
            void OnEnable() => Compressibles.All.Add(this);
            void OnDisable() => Compressibles.All.Remove(this);
            public void Compress()
            {
                if (gone) return;
                gone = true;
                Impact.Spawn(transform.position, owner.transform.forward, Palette.Red, ImpactKind.Heavy, 1.2f);
                Vortex.Spawn(transform.position, owner.transform.forward, Palette.Red, 0.3f, 0.4f, 8, false, null, 1f);
                Sfx.Play(Sound.Rupture, transform.position, 0.7f, 1.4f);
                gameObject.SetActive(false);
                owner.OnPlateCrushed(this);
            }
        }
        readonly List<Plate> plates = new List<Plate>();

        Transform rig, core, head, slit;
        Renderer slitR, slitHalo, coreFlare, coreHalo;
        Material coreMat, bodyMat;
        Light coreLight;
        Vortex vortex;
        AudioSource drone;
        MaterialPropertyBlock mpb;

        // ---------------------------------------------------------------- the recording it copies from
        struct Sample
        {
            public float t;
            public Vector3 lPos, rPos, lN, rN, lF, rF, headLocal;
            public float lOpen, rOpen, lPinch, rPinch, roll;
            public bool lTr, rTr, lUp, rUp;
        }
        readonly Sample[] buf = new Sample[200];
        int bufHead = -1, bufCount;
        Sample pose;
        float nextPoseAt, holdUntil, holdAt = -1f, precogUntil, nextGlitch, glitchUntil;

        // ---------------------------------------------------------------- fight state
        float boltTimer = 3.5f, lungeTimer = 5f, open, openFor, refuseUntil, staggerExposed, scatter, scatterTarget, flash, lean, recoil;
        float lookAtImpactUntil, wrongTilt, wrongTiltTarget, nextWrongTilt = 6f, hoverPhase;
        Vector3 lookAtImpact, home, blinkFrom, blinkTo, knock;
        int boltHand;
        bool bothBolts, plateRegrowDone;
        Vector3 emergeFrom;

        Station St => Env.Current as Station;

        public static Mimic Spawn(Vector3 pos, Quaternion facing, Vector3? emergeFrom = null)
        {
            var go = new GameObject("Mimic");
            go.transform.SetPositionAndRotation(pos, facing);
            var m = go.AddComponent<Mimic>();
            m.emergeFrom = emergeFrom ?? pos + Vector3.down * 0.5f;
            m.BuildBody();
            Targets.All.Add(m);
            return m;
        }

        // ================================================================ construction
        void BuildBody()
        {
            mpb = new MaterialPropertyBlock();
            home = transform.position;
            bodyMat = new Material(Mats.Stone(Palette.Stone * 1.05f, CoreColor * 0.015f, Surface.Concrete, 0.15f, CoreColor * 0.22f, 0f, CoreColor * 0.9f));
            var maskMat = Mats.Stone(Palette.StoneLight * 1.25f, Pale * 0.02f, Surface.Concrete, 0.3f, Pale * 0.15f);
            var plateMat = Mats.Stone(Palette.StoneLight * 0.85f, CoreColor * 0.04f, Surface.Cliff, 0.18f, CoreColor * 0.3f, 0f, CoreColor * 1.8f);
            var rnd = new System.Random(4);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);

            rig = new GameObject("Rig").transform;
            rig.SetParent(transform, false);

            // pelvis, spine behind the core, collarbones, neck
            AddPart(Rock(1, new Vector3(0, 1.05f, 0), new Vector3(0.34f, 0.2f, 0.22f)), 0.45f);
            for (int i = 0; i < 4; i++)
                AddPart(Rock(20 + i, new Vector3(R(-0.03f, 0.03f), 1.2f + i * 0.17f, -0.06f), new Vector3(R(0.14f, 0.2f), 0.15f, R(0.12f, 0.16f))), 0.6f + i * 0.08f);
            foreach (float sd in new[] { -1f, 1f })
            {
                AddPart(Rock(sd < 0 ? 30 : 31, new Vector3(sd * 0.17f, 1.9f, -0.02f), new Vector3(0.24f, 0.09f, 0.12f)), 1.0f);
                AddPart(Rock(sd < 0 ? 32 : 33, new Vector3(sd * 0.3f, 1.92f, 0), new Vector3(0.14f, 0.13f, 0.14f)), 1.05f);
                // legs hang: thigh, shin, a point where the foot should be
                AddPart(Rock(sd < 0 ? 40 : 41, new Vector3(sd * 0.12f, 0.78f, 0), new Vector3(0.11f, 0.42f, 0.11f)), 0.05f);
                AddPart(Rock(sd < 0 ? 42 : 43, new Vector3(sd * 0.13f, 0.36f, 0.02f), new Vector3(0.08f, 0.44f, 0.08f)), 0.0f);
                AddPart(Rock(sd < 0 ? 44 : 45, new Vector3(sd * 0.14f, 0.07f, 0.05f), new Vector3(0.05f, 0.12f, 0.06f)), 0.0f);
            }
            AddPart(Rock(50, new Vector3(0, 2.03f, -0.01f), new Vector3(0.08f, 0.14f, 0.08f)), 1.6f);

            // the mask: a pale blank slab with one vertical slit of light
            head = new GameObject("Head").transform;
            head.SetParent(rig, false);
            head.localPosition = new Vector3(0, 2.22f, 0.02f);
            Build.Shape("Mask", StnKit.BevelBox(new Vector3(0.24f, 0.32f, 0.1f), 0.04f), maskMat, head, Vector3.zero, Vector3.one);
            Build.Shape("Brow", Meshes.Rock(51), bodyMat, head, new Vector3(0, 0.12f, -0.04f), new Vector3(0.22f, 0.1f, 0.12f));
            var slitGo = Build.Shape("Slit", Meshes.QuadMesh, Mats.Additive(Color.white), head, new Vector3(0, 0.0f, 0.052f), new Vector3(0.012f, 0.22f, 1f), Quaternion.Euler(0, 180f, 0));
            slit = slitGo.transform;
            slitR = slitGo.GetComponent<MeshRenderer>();
            slitHalo = StnKit.Halo("SlitGlow", head, new Vector3(0, 0, 0.09f), Color.white, 0.35f);
            var hp0 = new Part { t = head, home = head.localPosition, homeRot = Quaternion.identity, baseScale = Vector3.one, delay = 1.9f };
            parts.Add(hp0);

            // the core and its cage of ribs
            coreMat = new Material(Mats.Lit(CoreColor, CoreColor * 3f, 0.9f));
            core = Build.Shape("Core", Meshes.Sphere, coreMat, rig, new Vector3(0, 1.5f, 0.06f), Vector3.one * 0.19f).transform;
            var coreCol = core.gameObject.AddComponent<SphereCollider>();
            coreCol.radius = 0.85f;   // ~0.16 m: a throw near the core lands on it
            coreFlare = Fixtures.Flare("CoreFlare", core, Vector3.zero, Color.white, 6f).GetComponent<MeshRenderer>();
            coreHalo = StnKit.Halo("CoreHalo", core, Vector3.zero, Color.white, 4f);
            coreLight = core.gameObject.AddComponent<Light>();
            coreLight.type = LightType.Point; coreLight.color = CoreColor; coreLight.range = 3.2f; coreLight.intensity = 0f; coreLight.shadows = LightShadows.None;
            parts.Add(new Part { t = core, home = core.localPosition, homeRot = Quaternion.identity, baseScale = core.localScale, delay = 2.3f });
            for (int i = 0; i < 6; i++)
            {
                float a = i / 6f * Mathf.PI * 2f + 0.26f;
                var go = Build.Shape("Rib", Meshes.Rock(300 + i), plateMat, rig, Vector3.zero, new Vector3(0.24f, 0.22f, 0.09f), null, true);
                var p = go.AddComponent<Plate>();
                p.owner = this;
                p.outDir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                p.home = new Vector3(Mathf.Cos(a) * 0.14f, 1.5f + Mathf.Sin(a) * 0.15f, 0.21f);
                p.homeRot = Quaternion.Euler(0, 0, a * Mathf.Rad2Deg);
                p.rend = go.GetComponent<MeshRenderer>();
                go.transform.localPosition = p.home;
                go.transform.localRotation = p.homeRot;
                plates.Add(p);
                parts.Add(new Part { t = go.transform, home = p.home, homeRot = p.homeRot, baseScale = go.transform.localScale, delay = 1.25f + i * 0.04f, plate = p });
            }

            // arms: long two-bone limbs ending in palms with long jointed fingers
            BuildArm(armL);
            BuildArm(armR);

            // orbiting debris and a few sheets of station paperwork caught in it
            for (int i = 0; i < 9; i++)
            {
                Transform t;
                if (i < 6) t = Build.Shape("Chip", Meshes.Rock(60 + i), bodyMat, rig, Vector3.zero, Vector3.one * R(0.04f, 0.08f), Quaternion.Euler(R(0, 360), R(0, 360), 0)).transform;
                else t = Build.Shape("Sheet", StnKit.BevelBox(new Vector3(0.21f, 0.297f, 0.0015f), 0.0004f), StnKit.Paper(i), rig, Vector3.zero, Vector3.one, Quaternion.Euler(R(0, 360), R(0, 360), 0)).transform;
                var cp = new Part { t = t, home = new Vector3(R(0.35f, 0.6f), R(0.9f, 2.1f), R(0f, Mathf.PI * 2f)), homeRot = t.localRotation, baseScale = t.localScale, delay = R(0.2f, 1.6f) };
                chips.Add(cp);
                parts.Add(cp);
            }

            // colliders: lower body capsule, the core sphere (above), the ribs (boxes), the mask
            var col = gameObject.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0, 0.85f, 0); col.height = 1.5f; col.radius = 0.24f;
            var hb = head.gameObject.AddComponent<BoxCollider>();
            hb.size = new Vector3(0.26f, 0.34f, 0.12f);
            var rb = gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;

            foreach (var p in parts)
            {
                p.scatterDir = p.arm ? (Random.onUnitSphere + Vector3.up * 0.3f).normalized
                                     : (p.home - new Vector3(0, 1.5f, 0)).normalized + Random.insideUnitSphere * 0.4f;
                p.scatterK = Random.Range(0.6f, 1.3f);
                p.spin = Random.rotation;
                p.formStart = emergeFrom + Random.insideUnitSphere * 0.6f;
                p.formCtrl = Vector3.Lerp(p.formStart, transform.position + Vector3.up * 1.5f, 0.5f) + Vector3.up * Random.Range(0.6f, 1.4f) + Random.insideUnitSphere * 0.7f;
                p.t.position = p.formStart;
            }
            drone = Sfx.Loop("dist_pressure_swell", rig, 0f);
            if (drone != null) drone.pitch = 0.45f;
            Sfx.Play(Sound.Assemble, emergeFrom, 1f, 0.7f);
            Sfx.Play(Sound.Rumble, emergeFrom, 0.8f, 0.7f);
            nextGlitch = Time.time + 6f;
            hoverPhase = Random.value * 10f;
        }

        Transform Rock(int seed, Vector3 local, Vector3 scale)
            => Build.Shape("Fragment", Meshes.Rock(seed), bodyMat, rig, local, scale, Quaternion.Euler(Random.Range(-15f, 15f), Random.Range(0, 360f), Random.Range(-15f, 15f))).transform;

        void AddPart(Transform t, float delay)
            => parts.Add(new Part { t = t, home = t.localPosition, homeRot = t.localRotation, baseScale = t.localScale, delay = delay });

        void BuildArm(Arm a)
        {
            var finger = StnKit.BevelBox(new Vector3(0.017f, 0.07f, 0.017f), 0.005f);
            var tipMesh = StnKit.BevelBox(new Vector3(0.015f, 0.06f, 0.015f), 0.005f);
            a.upper = Build.Shape("UpperArm", Meshes.Rock(a.side < 0 ? 70 : 71), bodyMat, rig, Vector3.zero, new Vector3(0.085f, 0.085f, 0.5f)).transform;
            a.elbow = Build.Shape("Elbow", Meshes.Rock(a.side < 0 ? 72 : 73), bodyMat, rig, Vector3.zero, Vector3.one * 0.085f).transform;
            a.fore = Build.Shape("Forearm", Meshes.Rock(a.side < 0 ? 74 : 75), bodyMat, rig, Vector3.zero, new Vector3(0.07f, 0.07f, 0.56f)).transform;
            a.palm = Build.Shape("Palm", StnKit.BevelBox(new Vector3(0.09f, 0.11f, 0.03f), 0.01f), bodyMat, rig, Vector3.zero, Vector3.one).transform;
            for (int f = 0; f < 5; f++)
            {
                bool thumb = f == 4;
                var k = new GameObject("Knuckle").transform;
                k.SetParent(a.palm, false);
                k.localPosition = thumb ? new Vector3(a.side * -0.05f, -0.01f, 0.005f) : new Vector3(-0.033f + f * 0.022f, 0.055f, 0);
                k.localRotation = thumb ? Quaternion.Euler(0, 0, a.side * 55f) : Quaternion.identity;
                Build.Shape("Phalanx", finger, bodyMat, k, new Vector3(0, 0.035f, 0), Vector3.one);
                var m = new GameObject("Joint").transform;
                m.SetParent(k, false);
                m.localPosition = new Vector3(0, thumb ? 0.06f : 0.07f, 0);
                Build.Shape("Tip", tipMesh, bodyMat, m, new Vector3(0, 0.03f, 0), Vector3.one);
                a.knuckle[f] = k;
                a.mid[f] = m;
            }
            a.gatherHalo = StnKit.Halo("Gather", a.palm, new Vector3(0, 0.02f, 0.05f), Color.white, 1f);
            a.gatherHalo.enabled = false;
            a.hand = a.handSmooth = new Vector3(a.side * 0.42f, 1.0f, 0.05f);
            foreach (var t in new[] { a.upper, a.elbow, a.fore, a.palm })
                parts.Add(new Part { t = t, baseScale = t.localScale, arm = true, delay = 1.35f + Random.Range(0f, 0.3f) });
        }

        // ================================================================ recording
        void Record()
        {
            var h = HandInput.Head;
            if (h == null || HandInput.I == null) return;
            var L = HandInput.Left; var Rh = HandInput.Right;
            Quaternion inv = Quaternion.Inverse(Quaternion.Euler(0, h.eulerAngles.y, 0));
            var s = new Sample { t = Time.time };
            s.lTr = L.tracked; s.rTr = Rh.tracked;
            s.lPos = inv * (L.palm - h.position); s.rPos = inv * (Rh.palm - h.position);
            s.lN = inv * L.palmNormal; s.rN = inv * Rh.palmNormal;
            Vector3 lf = L.indexTip - L.wrist, rf = Rh.indexTip - Rh.wrist;
            s.lF = lf.sqrMagnitude > 1e-4f ? inv * lf.normalized : Vector3.up;
            s.rF = rf.sqrMagnitude > 1e-4f ? inv * rf.normalized : Vector3.up;
            s.lOpen = L.fist ? 0f : Mathf.Clamp01(L.openness * 0.8f + 0.2f);
            s.rOpen = Rh.fist ? 0f : Mathf.Clamp01(Rh.openness * 0.8f + 0.2f);
            s.lPinch = L.pinching ? 1f : 0f; s.rPinch = Rh.pinching ? 1f : 0f;
            s.lUp = L.tracked && L.palm.y > h.position.y + 0.02f;
            s.rUp = Rh.tracked && Rh.palm.y > h.position.y + 0.02f;
            s.headLocal = Arena.Placed ? Arena.Local(h.position) : h.position;
            s.roll = Mathf.DeltaAngle(0f, h.eulerAngles.z);
            bufHead = (bufHead + 1) % buf.Length;
            buf[bufHead] = s;
            bufCount = Mathf.Min(bufCount + 1, buf.Length);
        }

        Sample Latest => bufHead >= 0 ? buf[bufHead] : default;

        /// <summary>The recording at time t (interpolated); before the start, the oldest sample.</summary>
        Sample At(float t)
        {
            if (bufCount == 0) return default;
            for (int i = 0; i < bufCount; i++)
            {
                int idx = (bufHead - i + buf.Length) % buf.Length;
                if (buf[idx].t <= t)
                {
                    if (i == 0) return buf[idx];
                    int nxt = (idx + 1) % buf.Length;
                    var a = buf[idx]; var b = buf[nxt];
                    float k = Mathf.InverseLerp(a.t, b.t, t);
                    return Lerp(a, b, k);
                }
            }
            return buf[(bufHead - bufCount + 1 + buf.Length) % buf.Length];
        }

        static Sample Lerp(Sample a, Sample b, float k)
        {
            var s = k < 0.5f ? a : b;
            s.lPos = Vector3.Lerp(a.lPos, b.lPos, k); s.rPos = Vector3.Lerp(a.rPos, b.rPos, k);
            s.lN = Vector3.Slerp(a.lN, b.lN, k); s.rN = Vector3.Slerp(a.rN, b.rN, k);
            s.lF = Vector3.Slerp(a.lF, b.lF, k); s.rF = Vector3.Slerp(a.rF, b.rF, k);
            s.lOpen = Mathf.Lerp(a.lOpen, b.lOpen, k); s.rOpen = Mathf.Lerp(a.rOpen, b.rOpen, k);
            s.headLocal = Vector3.Lerp(a.headLocal, b.headLocal, k);
            s.roll = Mathf.Lerp(a.roll, b.roll, k);
            return s;
        }

        /// <summary>The copy's wrong timing: a drifting delay, held poses that snap, and (later) moving first.</summary>
        Sample Copy()
        {
            float now = Time.time;
            if (now < holdUntil) return At(holdAt);
            if (now < precogUntil && bufCount > 8)
            {
                var latest = Latest;
                var back = At(now - 0.12f);
                var s = latest;
                float lead = 0.25f / 0.12f;
                s.lPos = latest.lPos + (latest.lPos - back.lPos) * lead;
                s.rPos = latest.rPos + (latest.rPos - back.rPos) * lead;
                s.headLocal = latest.headLocal + (latest.headLocal - back.headLocal) * lead;
                return s;
            }
            float baseDelay = Phase == 1 ? 0.32f : Phase == 2 ? 0.42f : 0.52f;
            float drift = (Mathf.PerlinNoise(now * 0.55f, 7.3f) - 0.5f) * 0.36f;
            return At(now - Mathf.Max(0.05f, baseDelay + drift));
        }

        // ================================================================ per-frame
        void Update()
        {
            if (state == State.Dying) return;
            float dt = Time.deltaTime;
            stateT += dt;
            Record();
            flash -= dt;
            staggerExposed -= dt;
            recoil = Mathf.MoveTowards(recoil, 0f, dt * 3f);
            scatter = Mathf.MoveTowards(scatter, scatterTarget, dt * (scatterTarget > scatter ? 9f : 2.4f));

            // stop-motion in later phases: the copied pose only updates a few times a second
            float stepHz = Phase == 1 ? 0f : Phase == 2 ? 15f : 10f;
            if (stepHz <= 0f || Time.time >= nextPoseAt)
            {
                pose = Copy();
                nextPoseAt = Time.time + (stepHz > 0f ? 1f / stepHz * Random.Range(0.8f, 1.25f) : 0f);
            }

            if (state != State.Forming && state != State.Break) Glitches();
            switch (state)
            {
                case State.Forming: Forming(); break;
                case State.Mirror: MirrorState(dt); break;
                case State.Charge: ChargeState(dt); break;
                case State.Blink: BlinkState(); break;
                case State.Windup: WindupState(); break;
                case State.Slash: if (stateT > 0.35f) Go(State.Recover); break;
                case State.Recover: if (stateT > 0.45f) BeginBlink(home, State.Mirror); break;
                case State.Stagger: if (stateT > (Phase >= 3 ? 1.8f : 2.2f)) BeginBlink(home, State.Mirror); break;
                case State.Break: BreakState(); break;
            }
            UpdateExposure(dt);
            Locomote(dt);
            PoseArms(dt);
            PoseBody(dt);
            if (state == State.Forming) FormOverride();
            Glow(dt);

            var st = St;
            if (st != null && state != State.Forming)
            {
                float infl = state == State.Windup || state == State.Charge ? 1f : Phase >= 3 ? 0.8f : 0.6f;
                st.Influence(transform.position, infl);
            }
            if (drone != null) drone.volume = Mathf.MoveTowards(drone.volume, state == State.Forming ? 0.15f : 0.3f + (Phase - 1) * 0.08f, dt * 0.5f);
        }

        void Go(State s) { state = s; stateT = 0f; }

        // ---------------------------------------------------------------- forming out of the cell
        void Forming()
        {
            if (stateT > 1.95f && stateT - Time.deltaTime <= 1.95f) Sfx.Play(Sound.Assemble, transform.position + Vector3.up * 1.4f, 0.8f, 0.55f);
            if (stateT < 3.35f) return;
            Go(State.Mirror);
            Vector3 c = AimPoint;
            Build.Burst(c, CoreColor, 60, 2.4f);
            Feel.Flash(c + transform.forward * 0.3f, CoreColor, 5f, 5f, 0.4f);
            Feel.Shake(0.012f);
            Sfx.Play(Sound.Rupture, c, 0.9f, 0.55f);
            vortex = Vortex.Spawn(c, transform.forward, new Color(1f, 0.22f, 0.08f), 0.45f, 0f, 14, true, rig);
            var st = St;
            if (st != null) st.PapersFollow(rig, 0.5f);
            boltTimer = 3.2f;
            AudioDirector.ForceCombat(4f);
        }

        void FormOverride()
        {
            float t = stateT;
            foreach (var p in parts)
            {
                float k = Mathf.Clamp01((t - p.delay) / 0.95f);
                if (k >= 1f) { p.t.localScale = p.baseScale; continue; }
                float e = 1f - (1f - k) * (1f - k) * (1f - k);
                Vector3 goal = p.t.position;
                Vector3 a = Vector3.Lerp(p.formStart, p.formCtrl, e), b = Vector3.Lerp(p.formCtrl, goal, e);
                p.t.position = Vector3.Lerp(a, b, e);
                p.t.rotation = Quaternion.Slerp(p.spin, p.t.rotation, e) * Quaternion.AngleAxis((1f - e) * 540f, Vector3.up);
                p.t.localScale = p.baseScale * Mathf.Lerp(0.4f, 1f, e);
                if (k > 0f && k < 0.05f && Random.value < 0.3f) Impact.Dust(p.formStart, 0.25f);
            }
        }

        // ---------------------------------------------------------------- mirroring and the bolt
        void MirrorState(float dt)
        {
            if (!HasTarget) return;
            boltTimer -= dt * (Exposed ? 0.7f : 1f);
            if (Phase >= 2) lungeTimer -= dt;
            if (Phase >= 2 && lungeTimer <= 0f && Exposed == false)
            {
                lungeTimer = Phase == 2 ? Random.Range(8f, 10f) : Random.Range(6f, 7.5f);
                Vector3 to = Vec.FlatNorm(transform.position - Arena.Feet);
                Vector3 target = Arena.Feet + to * 1.45f;
                if (Arena.Placed)
                {
                    Vector3 l = Arena.Local(target);
                    l.z = Mathf.Max(l.z, 1.6f); l.x = Mathf.Clamp(l.x, -1.8f, 1.8f); l.y = 0f;
                    target = Arena.Root.TransformPoint(l);
                }
                BeginBlink(target, State.Windup);
                return;
            }
            if (boltTimer <= 0f)
            {
                boltTimer = (Phase == 1 ? 4.6f : Phase == 2 ? 3.8f : 3.3f) + Random.Range(-0.6f, 0.6f);
                bothBolts = Phase >= 3;
                boltHand = 1 - boltHand;
                Go(State.Charge);
                Sfx.Play(Sound.Charge, AimPoint, 0.75f, 0.8f + Phase * 0.08f);
            }
        }

        float ChargeTime => Phase == 1 ? 0.95f : Phase == 2 ? 0.8f : 0.7f;

        void ChargeState(float dt)
        {
            float k = Mathf.Clamp01(stateT / ChargeTime);
            foreach (var a in CastingArms()) a.gather = k;
            if (Random.value < dt * 7f * k)
                foreach (var a in CastingArms())
                {
                    Vector3 off = Random.onUnitSphere * 0.25f;
                    Impact.Sparks(a.palm.position + off, -off.normalized, CoreColor, 3, 1.2f);   // light drawn into the palm
                }
            if (stateT < ChargeTime) return;
            float speed = Phase == 1 ? 3.3f : Phase == 2 ? 3.9f : 4.3f;
            foreach (var a in CastingArms())
            {
                Vector3 from = a.palm.position + a.palm.forward * 0.08f;
                Vector3 aim = HandInput.Head.position + Random.insideUnitSphere * 0.05f - from;
                Projectile.Spawn(from, aim, speed, false, Palette.Red, 0.09f, transform).catchable = true;
                Feel.Flash(from, CoreColor, 2.5f, 2.5f, 0.15f);
                Impact.Sparks(from, aim.normalized, CoreColor, 14, 2.5f);
                a.gather = 0f;
                a.handSmooth -= transform.InverseTransformDirection(aim.normalized) * 0.12f;   // recoil
            }
            Sfx.Play(Sound.Fire, AimPoint, 0.85f, 0.85f);
            Go(State.Mirror);
        }

        IEnumerable<Arm> CastingArms()
        {
            if (bothBolts) { yield return armL; yield return armR; }
            else yield return boltHand == 0 ? armL : armR;
        }

        // ---------------------------------------------------------------- the lunge
        State afterBlink;
        void BeginBlink(Vector3 target, State after)
        {
            blinkFrom = transform.position;
            blinkTo = target;
            afterBlink = after;
            GhostHere(0.5f);
            Sfx.Play(Sound.Crack, transform.position + Vector3.up * 1.4f, 0.6f, 1.9f);
            StnKit.OneShot("dist_electric_arc", transform.position + Vector3.up * 1.4f, 0.5f, 1.4f);
            Go(State.Blink);
        }

        void BlinkState()
        {
            // Not a walk: three stuttering jumps across the floor with the body smeared apart.
            const float dur = 0.32f;
            float k = Mathf.Clamp01(stateT / dur);
            float stepped = Mathf.Floor(k * 3f + 0.0001f) / 3f;
            transform.position = Vector3.Lerp(blinkFrom, blinkTo, StnKit.Smooth(stepped));
            scatterTarget = k < 1f ? 0.35f : 0f;
            if (k >= 1f)
            {
                transform.position = blinkTo;
                scatterTarget = 0f;
                GhostHere(0.35f);
                Go(afterBlink);
                if (afterBlink == State.Windup)
                {
                    Sfx.Play(Sound.Charge, AimPoint, 0.9f, 1.6f);
                    Sfx.Play(Sound.Rupture, AimPoint, 0.5f, 1.8f);
                    AudioDirector.ForceCombat(3f);
                }
            }
        }

        float WindupTime => Phase >= 3 ? 0.8f : 1.0f;

        void WindupState()
        {
            if (stateT < WindupTime) return;
            SlashArc.Spawn(transform, Palette.Red, 1.25f);
            Sfx.Play(Sound.Whoosh, AimPoint, 1f, 0.6f);
            if (HandInput.Head != null && Vector3.Distance(Vec.Flat(HandInput.Head.position), Vec.Flat(transform.position)) < 2.3f)
            {
                Player.I.Damage(1, AimPoint);
                Feel.Shake(0.02f);
                Feel.HitStop(0.06f);
            }
            Sfx.Play(Sound.Thump, AimPoint, 0.8f, 0.7f);
            Go(State.Slash);
        }

        public void Push(Vector3 impulse, bool heavy)
        {
            if (!Alive || state == State.Forming || state == State.Break) return;
            if (state == State.Windup)
            {
                // Read the telegraph, answer it: the ribs blow open and it reels.
                Go(State.Stagger);
                staggerExposed = 2.4f;
                knock += Vec.Flat(impulse) * 0.05f;
                lean = -25f;
                scatterTarget = 0f;
                scatter = 0.25f;
                Impact.Sparks(AimPoint, impulse.normalized, Palette.Blue, 50, 4f);
                Sfx.Play(Sound.Rupture, AimPoint, 0.9f, 1.2f);
                Feel.HitStop(0.06f);
                Build.Burst(AimPoint, CoreColor, 40, 2.5f);
                return;
            }
            // Otherwise it copies you: a red pressure wave comes straight back.
            knock += Vec.Flat(impulse) * 0.02f;
            recoil = 1f;
            if (Phase >= 2 && HandInput.Head != null)
            {
                Vector3 dir = (HandInput.Head.position - AimPoint).normalized;
                PressureCone.Spawn(AimPoint + dir * 0.3f, dir, 3.2f, Palette.Red);
                Feel.Shake(0.008f);
                Sfx.Play(Sound.Push, AimPoint, 0.8f, 0.7f);
            }
        }

        // ---------------------------------------------------------------- exposure
        bool MirrorUp => pose.lUp && pose.rUp;

        void UpdateExposure(float dt)
        {
            bool allowed = state == State.Mirror || state == State.Charge;
            bool want = allowed && MirrorUp && !Refusing;
            if (want) openFor += dt; else openFor = 0f;
            float limit = Phase == 1 ? 999f : Phase == 2 ? 4f : 2f;
            if (want && openFor > limit)
            {
                // It learns: the ribs slam shut and it stops copying the raised pose for a while.
                refuseUntil = Time.time + 2.6f;
                openFor = 0f;
                want = false;
                Sfx.Play(Sound.Thump, AimPoint, 0.9f, 0.9f);
                Sfx.Play(Sound.Crack, AimPoint, 0.6f, 0.7f);
                Impact.Sparks(AimPoint + transform.forward * 0.2f, transform.forward, Pale, 20, 2f);
                GhostHere(0.3f);
            }
            bool stagger = state == State.Stagger && staggerExposed > 0f;
            float target = want || stagger ? 1f : 0f;
            open = Mathf.MoveTowards(open, target, dt * (target > open ? 2.6f : 7f));
            bool platesGone = plates.TrueForAll(p => p.gone);
            bool was = Exposed;
            Exposed = state != State.Forming && state != State.Break && (open > 0.55f || platesGone || stagger);
            if (Exposed && !was) Sfx.Play(Sound.Crack, AimPoint, 0.5f, 0.6f);
        }

        // ---------------------------------------------------------------- glitches and stillness
        void Glitches()
        {
            float now = Time.time;
            if (now < nextGlitch) return;
            nextGlitch = now + (Phase == 1 ? Random.Range(5f, 9f) : Phase == 2 ? Random.Range(3.5f, 6.5f) : Random.Range(2.5f, 5f));
            float roll = Random.value;
            if (roll < 0.4f && state == State.Mirror)
            {
                // dead still... then it snaps to where you are now
                holdAt = now - 0.3f;
                holdUntil = now + Random.Range(0.6f, 1.2f);
                var st = St;
                if (st != null && st.Papers != null) st.Papers.Freeze(holdUntil - now);
                StartCoroutine(SnapAfter(holdUntil - now));
            }
            else if (roll < 0.7f || Phase == 1) Slice();
            else
            {
                precogUntil = now + 1.4f;
                Slice();
            }
        }

        IEnumerator SnapAfter(float s)
        {
            yield return new WaitForSeconds(s);
            if (state == State.Dying) yield break;
            Slice();
            nextPoseAt = 0f;
        }

        void Slice()
        {
            float y0 = Random.Range(0.3f, 2.2f), y1 = y0 + Random.Range(0.25f, 0.6f);
            Vector3 off = transform.right * Random.Range(0.06f, 0.16f) * (Random.value < 0.5f ? -1f : 1f);
            foreach (var p in parts)
            {
                if (p.arm) continue;
                p.glitch = p.home.y > y0 && p.home.y < y1 ? transform.InverseTransformDirection(off) : Vector3.zero;
            }
            glitchUntil = Time.time + Random.Range(0.08f, 0.16f);
            GhostHere(0.25f);
            StnKit.OneShot("dist_electric_arc", AimPoint, 0.3f, Random.Range(1.9f, 2.4f));
            flash = Mathf.Max(flash, 0.05f);
        }

        void GhostHere(float duration)
        {
            var pts = new List<Vector3>();
            foreach (var p in parts) if (p.t != null && Random.value < 0.35f) pts.Add(p.t.position);
            if (pts.Count > 0) StnGhost.Spawn(pts.ToArray(), new Color(1f, 0.25f, 0.15f) * 0.5f, 0.22f, duration);
        }

        // ---------------------------------------------------------------- movement
        bool HasTarget => HandInput.I != null && HandInput.Head != null && Arena.Placed;

        void Locomote(float dt)
        {
            if (!HasTarget) return;
            knock = Vector3.Lerp(knock, Vector3.zero, dt * 3f);
            if (state == State.Mirror || state == State.Charge)
            {
                // A reflection: same side as you, and it steps toward you when you step toward it.
                Vector3 hl = pose.headLocal;
                float x = Mathf.Clamp(hl.x, -1.6f, 1.6f);
                float z = Mathf.Clamp(4.2f - hl.z * 0.8f, 3.6f, 4.9f);
                home = Arena.Root.TransformPoint(new Vector3(x, 0, z));
                float speed = Phase >= 3 ? 1.3f : 0.9f;
                transform.position = Vector3.MoveTowards(transform.position, home, speed * dt);
            }
            if (state != State.Blink) transform.position += knock * dt;
            Vector3 local = Arena.Local(transform.position);
            local.y = 0f;
            local.x = Mathf.Clamp(local.x, -3f, 3f);
            local.z = Mathf.Clamp(local.z, 1.4f, 7f);
            transform.position = Arena.Root.TransformPoint(local);
            if (Time.time >= holdUntil)
            {
                Vector3 to = Vec.FlatNorm(HandInput.Head.position - transform.position);
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(to), dt * (Phase >= 3 ? 7f : 4f));
            }
        }

        // ---------------------------------------------------------------- arms
        static Vector3 MapHand(Vector3 rel)
        {
            Vector3 m = new Vector3(-rel.x, rel.y, rel.z);
            return new Vector3(m.x * 1.8f, 1.98f + m.y * 2.1f, 0.18f + (m.z - 0.3f) * 1.6f);
        }

        void PoseArms(float dt)
        {
            bool frozen = Time.time < holdUntil;
            PoseArm(armL, pose.rTr, pose.rPos, pose.rN, pose.rF, pose.rOpen, pose.rPinch, dt, frozen);   // your right hand is its left
            PoseArm(armR, pose.lTr, pose.lPos, pose.lN, pose.lF, pose.lOpen, pose.lPinch, dt, frozen);
        }

        void PoseArm(Arm a, bool tracked, Vector3 rel, Vector3 n, Vector3 f, float openAmt, float pinch, float dt, bool frozen)
        {
            Vector3 shoulder = new Vector3(a.side * 0.3f, 1.92f, 0f);
            Vector3 target;
            Vector3 fingers, palmN;
            float wantOpen = openAmt, wantPinch = pinch;
            bool casting = state == State.Charge && (bothBolts || (a == armL ? boltHand == 0 : boltHand == 1));
            if (state == State.Forming || state == State.Break || state == State.Dying)
            {
                target = new Vector3(a.side * 0.45f, 1.05f, 0.05f); fingers = Vector3.down; palmN = new Vector3(-a.side, 0, 0); wantOpen = 0.6f; wantPinch = 0f;
            }
            else if (state == State.Windup)
            {
                float k = Mathf.Clamp01(stateT / WindupTime);
                target = Vector3.Lerp(new Vector3(a.side * 0.45f, 1.6f, 0.2f), new Vector3(a.side * 0.55f, 2.7f, -0.35f), StnKit.Smooth(k)) + Random.insideUnitSphere * 0.01f * k;
                fingers = new Vector3(a.side * 0.2f, 1f, 0.3f).normalized; palmN = Vector3.forward; wantOpen = 1f; wantPinch = 0f;
            }
            else if (state == State.Slash || state == State.Recover)
            {
                float k = Mathf.Clamp01(stateT / 0.15f);
                target = Vector3.Lerp(new Vector3(a.side * 0.55f, 2.7f, -0.35f), new Vector3(-a.side * 0.3f, 0.9f, 0.75f), 1f - (1f - k) * (1f - k));
                fingers = new Vector3(-a.side, -1f, 0.6f).normalized; palmN = new Vector3(0, -0.3f, 1f).normalized; wantOpen = 1f; wantPinch = 0f;
            }
            else if (state == State.Stagger)
            {
                target = new Vector3(a.side * 0.7f, 1.6f + Mathf.Sin(Time.time * 9f + a.side) * 0.25f, -0.3f);
                fingers = new Vector3(a.side, 0.4f, 0).normalized; palmN = Vector3.forward; wantOpen = 1f; wantPinch = 0f;
            }
            else if (casting)
            {
                float k = Mathf.Clamp01(stateT / ChargeTime);
                target = shoulder + new Vector3(-a.side * 0.05f, -0.12f + k * 0.05f, 0.62f);
                fingers = Vector3.up; palmN = Vector3.forward; wantOpen = 1f; wantPinch = 0f;
            }
            else if (!tracked || Refusing)
            {
                target = new Vector3(a.side * 0.42f, 1.02f + Mathf.Sin(Time.time * 0.9f + a.side) * 0.03f, 0.06f);
                fingers = Vector3.down; palmN = new Vector3(-a.side, 0, 0); wantOpen = 0.55f; wantPinch = 0f;
            }
            else
            {
                target = MapHand(rel);
                fingers = new Vector3(-f.x, f.y, f.z);
                palmN = new Vector3(-n.x, n.y, n.z);
                if (fingers.sqrMagnitude < 0.01f) fingers = Vector3.up;
                if (palmN.sqrMagnitude < 0.01f) palmN = Vector3.forward;
            }
            if (!frozen)
            {
                a.hand = target;
                float follow = Phase == 1 ? 9f : 30f;
                a.handSmooth = Vector3.Lerp(a.handSmooth, a.hand, Mathf.Clamp01(dt * follow));
                a.fingersDir = Vector3.Slerp(a.fingersDir, fingers.normalized, Mathf.Clamp01(dt * 10f));
                a.palmDir = Vector3.Slerp(a.palmDir, palmN.normalized, Mathf.Clamp01(dt * 10f));
                a.open = Mathf.MoveTowards(a.open, wantOpen, dt * 4f);
                a.pinch = Mathf.MoveTowards(a.pinch, wantPinch, dt * 5f);
            }

            // two-bone IK (upper 0.5, fore 0.56), elbow bending out, down and back
            const float la = 0.5f, lb = 0.56f;
            Vector3 d = a.handSmooth - shoulder;
            float dist = Mathf.Clamp(d.magnitude, 0.12f, la + lb - 0.01f);
            Vector3 dir = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.down;
            Vector3 hand = shoulder + dir * dist;
            float cosA = Mathf.Clamp((la * la + dist * dist - lb * lb) / (2f * la * dist), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
            Vector3 pole = new Vector3(a.side, -0.6f, -0.5f);
            Vector3 perp = pole - dir * Vector3.Dot(pole, dir);
            perp = perp.sqrMagnitude > 1e-6f ? perp.normalized : Vector3.Cross(dir, Vector3.forward).normalized;
            Vector3 elbow = shoulder + dir * (la * cosA) + perp * (la * sinA);

            Place(a.upper, (shoulder + elbow) * 0.5f, elbow - shoulder);
            Place(a.fore, (elbow + hand) * 0.5f, hand - elbow);
            a.elbow.localPosition = elbow;
            Vector3 fd = a.fingersDir;
            Vector3 pn = a.palmDir - fd * Vector3.Dot(a.palmDir, fd);
            if (pn.sqrMagnitude < 1e-4f) pn = Vector3.forward;
            a.palm.localPosition = hand + fd * 0.05f;
            a.palm.localRotation = Quaternion.LookRotation(pn.normalized, fd);
            for (int i = 0; i < 5; i++)
            {
                bool thumb = i == 4;
                float curl = (1f - a.open);
                if (a.pinch > 0f) curl = i == 0 || thumb ? Mathf.Lerp(curl, 0.75f, a.pinch) : Mathf.Lerp(curl, 0.25f, a.pinch);
                float spread = (i - 1.5f) * 6f * a.open;
                a.knuckle[i].localRotation = (thumb ? Quaternion.Euler(0, 0, a.side * 55f) : Quaternion.Euler(0, 0, -spread)) * Quaternion.Euler(curl * 70f, 0, 0);
                a.mid[i].localRotation = Quaternion.Euler(curl * 85f, 0, 0);
            }
            bool showGather = a.gather > 0.01f;
            if (a.gatherHalo.enabled != showGather) a.gatherHalo.enabled = showGather;
            if (showGather)
            {
                a.gatherHalo.transform.localScale = Vector3.one * (0.05f + 0.35f * a.gather);
                StnKit.Tint(a.gatherHalo, CoreColor * (0.2f + 0.6f * a.gather));
            }
        }

        void Place(Transform t, Vector3 mid, Vector3 along)
        {
            t.localPosition = mid;
            if (along.sqrMagnitude > 1e-6f) t.localRotation = Quaternion.LookRotation(along.normalized, Vector3.up);
        }

        // ---------------------------------------------------------------- body
        void PoseBody(float dt)
        {
            bool frozen = Time.time < holdUntil;
            if (Time.time > glitchUntil) foreach (var p in parts) p.glitch = Vector3.zero;
            float jitter = Phase >= 3 ? 0.006f : 0f;
            if (!frozen) hoverPhase += dt;
            // hovering, swaying as if hung from something above its head
            float wantLean = state == State.Windup ? -18f : state == State.Stagger ? -25f : state == State.Slash ? 22f : state == State.Charge ? 6f : 0f;
            lean = Mathf.Lerp(lean, wantLean - recoil * 14f, dt * 6f);
            if (!frozen)
            {
                float sway = Mathf.Sin(hoverPhase * 0.7f) * 2.5f;
                rig.localRotation = Quaternion.Euler(lean, 0, sway);
                rig.localPosition = new Vector3(0, 0.05f + Mathf.Sin(hoverPhase * 1.3f) * 0.025f, 0);
            }
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.arm)
                {
                    if (scatter > 0.001f) p.t.localPosition += p.scatterDir * scatter * p.scatterK * 0.7f;
                    continue;
                }
                if (p.t == core || p.t == head) continue;
                if (chips.Contains(p))
                {
                    float ang = p.home.z + hoverPhase * (0.6f + p.home.x);
                    p.t.localPosition = new Vector3(Mathf.Cos(ang) * p.home.x, p.home.y + Mathf.Sin(hoverPhase * 0.8f + p.home.z) * 0.08f, Mathf.Sin(ang) * p.home.x * 0.6f)
                                        + p.scatterDir * scatter * p.scatterK * 0.6f;
                    if (!frozen) p.t.Rotate(30f * dt, 50f * dt, 0, Space.Self);
                    continue;
                }
                if (frozen && scatter < 0.01f) continue;
                var plate = p.plate;
                Vector3 pos = p.home;
                Quaternion rot = p.homeRot;
                if (plate != null)
                {
                    if (plate.gone) continue;
                    // ribs unfold outward on a hinge
                    pos = plate.home + (plate.outDir * 0.42f + Vector3.up * 0.06f + Vector3.forward * 0.05f) * open;
                    rot = Quaternion.AngleAxis(open * 75f, Vector3.Cross(Vector3.forward, plate.outDir).normalized) * plate.homeRot;
                }
                else if (p.home.y < 0.9f)
                {
                    // dangling legs
                    float swing = Mathf.Sin(hoverPhase * 1.1f + p.home.x * 9f) * 0.03f * (1f - p.home.y);
                    pos += new Vector3(0, 0, swing);
                }
                pos += p.glitch + p.scatterDir * scatter * p.scatterK * 0.7f + Random.insideUnitSphere * jitter;
                p.t.localPosition = pos;
                p.t.localRotation = rot;
            }
            core.localPosition = new Vector3(0, 1.5f, 0.06f) + Random.insideUnitSphere * (flash > 0f ? 0.01f : 0f);
            // the mask holds you in its stare, with a slow wrong tilt that sometimes snaps back
            if (Time.time > nextWrongTilt)
            {
                nextWrongTilt = Time.time + Random.Range(5f, 10f);
                wrongTiltTarget = wrongTiltTarget == 0f ? Random.Range(25f, 42f) * (Random.value < 0.5f ? -1f : 1f) : 0f;
                if (wrongTiltTarget == 0f) wrongTilt = 0f;    // snaps back
            }
            wrongTilt = Mathf.MoveTowards(wrongTilt, wrongTiltTarget, dt * 9f);
            if (!frozen && HandInput.Head != null)
            {
                Vector3 lookAt = Time.time < lookAtImpactUntil ? lookAtImpact : HandInput.Head.position;
                Vector3 to = lookAt - head.position;
                if (to.sqrMagnitude > 0.01f)
                {
                    var want = Quaternion.LookRotation(to) * Quaternion.Euler(0, 0, -pose.roll * 1.4f + wrongTilt);
                    head.rotation = Quaternion.Slerp(head.rotation, want, dt * (Time.time < lookAtImpactUntil ? 18f : 6f));
                }
            }
            head.localPosition = new Vector3(0, 2.22f, 0.02f) + Vector3.up * scatter * 0.45f;
        }

        // ---------------------------------------------------------------- light
        void Glow(float dt)
        {
            float beat = Phase == 1 ? 0.9f : Phase == 2 ? 1.25f : 1.7f;
            if (state == State.Windup || state == State.Charge) beat *= 2.2f;
            // heartbeat: lub-dub
            float ph = Mathf.Repeat(Time.time * beat, 1f);
            float hb = Mathf.Exp(-ph * 14f) + 0.6f * Mathf.Exp(-Mathf.Abs(ph - 0.22f) * 18f);
            float formK = state == State.Forming ? Mathf.Clamp01((stateT - 2.3f) / 0.8f) : 1f;
            float baseGlow = Exposed ? 3.2f + Mathf.Sin(Time.time * 18f) * 0.6f : 1.4f;
            float glow = (baseGlow + hb * 1.6f) * formK;
            Color cc = flash > 0f ? Color.white : CoreColor;
            if (flash > 0f) glow = 6f;
            coreMat.SetColor("_EmissionColor", cc * glow);
            StnKit.Tint(coreFlare, Color.Lerp(cc, Color.white, 0.3f) * 0.12f * glow);
            StnKit.Tint(coreHalo, cc * 0.06f * glow * (Exposed ? 1.6f : 0.6f));
            coreLight.color = cc;
            coreLight.intensity = (0.6f + glow * 0.45f) * (Time.time < glitchUntil ? Random.Range(0f, 0.6f) : 1f);
            // the slit: a hairline normally, wide open and blazing when it attacks
            float slitOpen = state == State.Windup ? 0.6f + Mathf.Clamp01(stateT / WindupTime) * 1.6f : state == State.Charge ? 0.8f
                : state == State.Stagger ? 0.3f + Random.value * 0.8f : state == State.Forming ? (stateT > 3.0f ? 1.5f : 0f) : Phase >= 3 ? 0.5f : 0.25f;
            slit.localScale = new Vector3(0.006f + 0.012f * slitOpen, 0.22f, 1f);
            Color sc = Color.Lerp(CoreColor, Color.white, 0.5f) * (0.5f + slitOpen * 1.1f) * formK;
            StnKit.Tint(slitR, sc);
            StnKit.Tint(slitHalo, CoreColor * 0.1f * slitOpen * formK);
            // ribs: rim of warning light while they're shut, flash white when something bounces off
            for (int i = 0; i < plates.Count; i++)
            {
                var p = plates[i];
                if (p.gone || p.rend == null) continue;
                mpb.Clear();
                mpb.SetColor("_EmissionColor", flash > 0f && !Exposed ? Pale * 0.8f : CoreColor * (0.04f + open * 0.25f));
                p.rend.SetPropertyBlock(mpb);
            }
            if (bodyMat != null)
            {
                float vein = (0.7f + (Phase - 1) * 0.45f + hb * 0.3f) * formK;
                bodyMat.SetColor("_VeinColor", CoreColor * vein);
                bodyMat.SetColor("_RimColor", CoreColor * (0.18f + (Phase - 1) * 0.08f));
            }
        }

        // ================================================================ damage
        public void Damage(int amount, Vector3 point, Vector3 dir)
        {
            if (!Alive) return;
            if (state == State.Forming || state == State.Break || !Exposed)
            {
                // Turned away by the ribs: white sparks, a clang, its mask snaps to where you hit it.
                Deflects++;
                flash = 0.1f;
                Vector3 back = dir.sqrMagnitude > 1e-4f ? -dir : transform.forward;
                Impact.Sparks(point, back, Pale, 24, 3f);
                Sfx.Play(Sound.Block, point, 0.8f, 0.7f);
                Sfx.Play(Sound.Crack, point, 0.6f, 1.1f);
                LookAtImpact(point);
                recoil = 0.6f;
                return;
            }
            if (dir.sqrMagnitude < 1e-4f) dir = -transform.forward;
            bool coreHit = core != null && Vector3.Distance(point, core.position) < 0.34f;
            int dmg = amount + (coreHit ? 1 : 0);
            int floor = Phase == 1 ? 8 : Phase == 2 ? 4 : 0;   // a phase can't be skipped by one big hit
            hp = Mathf.Max(floor, hp - dmg);
            flash = 0.16f;
            recoil = 1f;
            scatter = coreHit ? 0.45f : 0.22f;
            scatterTarget = 0f;
            Sfx.Play(Sound.Hit, point, 1f, 0.75f);
            Sfx.Play(Sound.Rupture, AimPoint, coreHit ? 0.9f : 0.5f, coreHit ? 1.0f : 1.4f);
            Feel.Shake(coreHit ? 0.02f : 0.01f);
            var st = St;
            if (st != null) st.Blackout(coreHit ? 0.25f : 0.1f);
            if (coreHit)
            {
                // The reward: a powerful hit straight into the core.
                CoreHits++;
                Feel.HitStop(0.11f);
                Feel.Flash(AimPoint, Color.white, 6f, 5f, 0.3f);
                Impact.Spawn(AimPoint, -dir, CoreColor, ImpactKind.Heavy, 1.4f);
                Vortex.Spawn(AimPoint, -dir, CoreColor, 0.7f, 0.5f, 12);
                StnShockRing.Spawn(transform.position, CoreColor, 2.6f, 0.7f);
                GhostHere(0.5f);
            }
            else Impact.Spawn(point, -dir, CoreColor, ImpactKind.Energy, 1f);
            if (hp <= 0) { Die(dir); return; }
            if (hp <= floor && Phase < 3) { BeginBreak(); return; }
            if (coreHit && state != State.Stagger)
            {
                Go(State.Stagger);
                staggerExposed = 1.6f;
            }
        }

        void LookAtImpact(Vector3 p) { lookAtImpact = p; lookAtImpactUntil = Time.time + 0.5f; }

        void OnPlateCrushed(Plate p)
        {
            flash = 0.1f;
            recoil = 0.8f;
            GhostHere(0.3f);
            Sfx.Play(Sound.Crack, AimPoint, 0.8f, 0.6f);
        }

        /// <summary>Kept for older callers: its "voice" is stone and current, never a cry.</summary>
        public void Growl() { Sfx.Play(Sound.Debris, AimPoint, 0.5f, 0.6f); }

        // ---------------------------------------------------------------- phase break
        void BeginBreak()
        {
            Go(State.Break);
            scatterTarget = 1f;
            plateRegrowDone = false;
            var st = St;
            if (st != null)
            {
                st.Blackout(1.5f);
                if (st.Papers != null) st.Papers.Burst(AimPoint, 2.2f);
            }
            Sfx.Play(Sound.Rupture, AimPoint, 1f, 0.6f);
            Sfx.Play(Sound.Rumble, AimPoint, 0.9f, 0.7f);
            Impact.Spawn(AimPoint, transform.forward, CoreColor, ImpactKind.Heavy, 1.3f);
            Feel.Shake(0.025f);
            StnShockRing.Spawn(transform.position, CoreColor, 4f, 1f);
            AudioDirector.ForceCombat(5f);
            AudioDirector.Stinger("stg_engage", 0.7f);
        }

        void BreakState()
        {
            // bursts apart (0-0.25 s), hangs dead still in silence (to 1.6 s), snaps back together (to 2.1 s)
            if (stateT < 0.25f) scatterTarget = 1f;
            else if (stateT < 1.6f) { scatterTarget = scatter = 1f; }
            else
            {
                scatterTarget = 0f;
                if (!plateRegrowDone)
                {
                    plateRegrowDone = true;
                    int regrow = 2;
                    foreach (var p in plates)
                    {
                        if (!p.gone || regrow <= 0) continue;
                        regrow--;
                        p.gone = false;
                        p.gameObject.SetActive(true);
                        StnGrow.In(p.transform, 0.5f, 0.1f);
                    }
                    Sfx.Play(Sound.Assemble, AimPoint, 0.9f, 0.6f + Phase * 0.1f);
                }
            }
            if (stateT < 2.2f) return;
            Phase = Mathf.Min(3, Phase + 1);
            refuseUntil = 0f;
            lungeTimer = 4f;
            boltTimer = 2.5f;
            Feel.Flash(AimPoint, CoreColor, 4f, 4f, 0.3f);
            GhostHere(0.4f);
            Go(State.Mirror);
        }

        // ---------------------------------------------------------------- death
        void Die(Vector3 dir)
        {
            Go(State.Dying);
            Targets.All.Remove(this);
            foreach (var p in plates) if (p != null) p.gone = true;
            StartCoroutine(DeathRoutine(dir));
        }

        IEnumerator DeathRoutine(Vector3 dir)
        {
            var st = St;
            Vector3 c = AimPoint;
            // 1. Everything stops. The lights go out. Silence but for the core.
            Feel.HitStop(0.12f);
            if (st != null) st.Blackout(1.9f);
            if (st != null && st.Papers != null) st.Papers.Freeze(1.3f);
            if (drone != null) drone.volume = 0f;
            coreMat.SetColor("_EmissionColor", Color.white * 8f);
            StnKit.Tint(coreFlare, Color.white * 0.9f);
            coreLight.color = Color.white;
            coreLight.intensity = 4f;
            Sfx.Play(Sound.Rupture, c, 1f, 0.5f);
            yield return new WaitForSecondsRealtime(0.55f);

            // 2. It implodes into the core.
            var starts = new List<Vector3>();
            var rends = new List<Transform>();
            if (slit != null) Destroy(slit.gameObject);
            foreach (var p in parts)
            {
                // the body's own pieces (fingers, mask and brow travel with their palm and head)
                if (p.t == null || p.t == core || !p.t.gameObject.activeInHierarchy) continue;
                rends.Add(p.t);
                starts.Add(p.t.position);
            }
            Vortex.Spawn(c, transform.forward, CoreColor, 0.9f, 0.6f, 16, false, null, 1f);
            Sfx.Play(Sound.Compress, c, 1f, 0.6f);
            float t = 0f;
            while (t < 0.45f)
            {
                t += Time.deltaTime;
                float k = t / 0.45f;
                float e = k * k * k;
                for (int i = 0; i < rends.Count; i++)
                    if (rends[i] != null) rends[i].position = Vector3.Lerp(starts[i], c, e * 0.85f) + Random.insideUnitSphere * 0.01f;
                core.localScale = Vector3.one * 0.19f * (1f - k * 0.6f);
                coreLight.intensity = 4f + k * 6f;
                yield return null;
            }

            // 3. Detonation.
            c = core.position;
            Impact.Spawn(c, -dir, CoreColor, ImpactKind.Death);
            Feel.Flash(c, new Color(1f, 0.6f, 0.5f), 9f, 9f, 0.6f);
            Feel.Shake(0.045f);
            Build.Burst(c, CoreColor, 160, 4f, 0.05f);
            StnShockRing.Spawn(transform.position, CoreColor, 5.5f, 1.2f);
            Vortex.Spawn(c, -dir, CoreColor, 1.1f, 1f, 24);
            Sfx.Play(Sound.Death, c, 1f, 0.7f);
            Sfx.Play(Sound.PushHeavy, c, 1f, 0.55f);
            if (vortex != null) Destroy(vortex.gameObject);
            var spent = Mats.Stone(Palette.Stone, Color.black, Surface.Concrete);
            foreach (var mr in GetComponentsInChildren<MeshRenderer>())
                if (mr.sharedMaterial == bodyMat) mr.sharedMaterial = spent;      // the light goes out of its cracks
            if (st != null)
            {
                if (st.Papers != null) st.Papers.Drop();
                st.PapersFollow(null, 0f);
            }
            OnDied?.Invoke();
            if (drone != null) Destroy(drone.gameObject);
            core.gameObject.SetActive(false);
            // thrown apart over a few frames rather than all in one physics step
            int n = 0;
            foreach (var tr in rends)
            {
                if (tr == null) continue;
                tr.SetParent(null, true);
                var col = tr.GetComponent<Collider>();
                if (col == null) tr.gameObject.AddComponent<BoxCollider>();
                var rb = tr.GetComponent<Rigidbody>();
                if (rb == null) rb = tr.gameObject.AddComponent<Rigidbody>();
                rb.isKinematic = false;
                rb.mass = 0.3f;
                Phys.SetVel(rb, ((tr.position - c).normalized + Vector3.up * 0.6f + Random.insideUnitSphere * 0.5f) * Random.Range(3f, 6f));
                rb.angularVelocity = Random.insideUnitSphere * 12f;
                tr.gameObject.AddComponent<ShrinkAndDie>().Begin(Random.Range(2.2f, 3.6f), 0.7f);
                if (++n % 20 == 0) yield return null;
            }
            Destroy(gameObject, 0.2f);
        }

        /// <summary>Removes it without a death (a skipped step): it crumbles to dust.</summary>
        public void Dismiss()
        {
            if (state == State.Dying) return;
            Go(State.Dying);
            Targets.All.Remove(this);
            Impact.Dust(transform.position + Vector3.up * 1.2f, 1.5f);
            if (vortex != null) Destroy(vortex.gameObject);
            Destroy(gameObject);
        }

        void OnDestroy()
        {
            Targets.All.Remove(this);
            if (coreMat != null) Destroy(coreMat);
            if (bodyMat != null) Destroy(bodyMat);
        }
    }
}
