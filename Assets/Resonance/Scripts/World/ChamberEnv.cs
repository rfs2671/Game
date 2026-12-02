using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Level 3: the Fracture Chamber. A causeway of basalt column tops over an abyss: the platform's lip breaks into
    /// columns that drop away into a glowing rift far below, colossal column formations rise out of the depths on
    /// both sides, and overhead an impossibly large gyroscope of stone rings turns around a burning core.
    /// The chamber is alive: it pulses when the mechanism takes a part, wakes when the boss rises (the rift turns
    /// molten), reshapes itself, sheds stone over the edge, and at the end comes apart while an administrative
    /// complex rises out of the dark. Everything important is lit or emissive (black is transparent on the glasses).
    /// </summary>
    public class Chamber : Env
    {
        protected override string AmbienceClip => "amb_chamber";
        protected override AudioReverbPreset ReverbPreset => AudioReverbPreset.Arena;

        /// <summary>Colossal column clusters (one transform per cluster); the reshape moves them.</summary>
        public readonly List<Transform> formations = new List<Transform>();

        /// <summary>Front lip of the platform (arena-local z). Beyond it: the abyss.</summary>
        public const float EdgeZ = 5.0f;
        /// <summary>Where The Formation hovers (arena-local): just past the lip, core near eye level, inside the view, its
        /// petals within Compression's 7 m reach from anywhere in the room.</summary>
        public static readonly Vector3 BossHome = new Vector3(0f, 1.95f, 6.2f);
        public static readonly Vector3 RingCentre = new Vector3(0f, 19f, 34f);

        // Colossal space: cold blue key from above, the yellow core burning overhead, warm bounce from the rift below.
        protected override Color AmbSky => new Color(0.15f, 0.19f, 0.30f);
        protected override Color AmbEquator => new Color(0.12f, 0.12f, 0.15f);
        protected override Color AmbGround => new Color(0.10f, 0.08f, 0.045f);
        protected override float FogDensity => 0.016f;

        // ---------------------------------------------------------------- state
        class Riser { public Transform t; public Vector3 home, from; public Quaternion rot, fromRot; public float delay, dur; }
        class Scaler { public Transform t; public Vector3 scale; public float delay; }
        readonly List<Riser> risers = new List<Riser>();
        readonly List<Scaler> scalers = new List<Scaler>();
        readonly List<Material> instances = new List<Material>();
        readonly List<Transform> frontOuter = new List<Transform>(), sideOuter = new List<Transform>();
        readonly List<Vector3> edgePoints = new List<Vector3>();
        readonly List<Transform> ringSegs = new List<Transform>();

        Transform gPlatform, gEdge, gAbyss, gForm, gRings, gComplex;
        Transform gimA, gimB, gimC, ringA, ringB, ringC, coreCage;
        Light key, coreLight, underLight;
        Material faultMat, edgeMat, ringVeinA, ringVeinB, ringVeinC, coreShaft, riftShaftA, riftShaftB;
        MeshRenderer coreFlare, coreHalo, abyssWide, rift, riftCore;
        readonly List<MeshRenderer> ringNodes = new List<MeshRenderer>();
        ParticleSystem embers;
        Material dark, basalt, basaltB;

        static readonly Color Cold = new Color(0.6f, 0.74f, 1f);
        static readonly Color Ember = new Color(1f, 0.45f, 0.14f);
        Color faultBase, edgeBase, ringABase, ringBBase, ringCBase;

        float revealK = 1f, mood, moodTarget, moodSpeed = 0.25f, pulse, collapseK, collapseT = -1f;
        Color pulseColor = Palette.Yellow;
        float ringSpeed = 1f, ringSpeedTarget = 1f, crumbleRate = 0.25f, crumbleTimer = 2f, crumbleBoostUntil;
        readonly List<Vector2> rumbles = new List<Vector2>();   // (amplitude, until)
        float rumbleTick, segDropTimer;
        bool revealed = true;
        Collider arenaFloor;
        bool restoreFloor;
        System.Random rng;
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        /// <summary>Multiplier on the overhead rings' rotation (0 stops them).</summary>
        public float RingSpeed { get => ringSpeedTarget; set => ringSpeedTarget = value; }

        // ---------------------------------------------------------------- build
        protected override void BuildEnv()
        {
            rng = new System.Random(31);
            basalt = Mats.Stone(Palette.Stone, Palette.Blue * 0.015f, Surface.Rock);
            basaltB = Mats.Stone(Palette.StoneLight * 0.75f, Palette.Blue * 0.02f, Surface.Cliff);
            dark = Mats.Stone(Palette.Stone * 0.85f, Color.black, Surface.Cliff);
            faultBase = Palette.Yellow * 1.6f;
            faultMat = Inst(Mats.FaultVeins(Palette.StoneLight * 0.72f, faultBase));
            edgeBase = Ember * 0.9f;
            edgeMat = Inst(Mats.Stone(Palette.Stone * 0.95f, Color.black, Surface.Cliff, 0.18f, default, 0f, edgeBase));

            BuildPlatform();
            BuildAbyss();
            BuildFormations();
            BuildRings();
            BuildLights();
            DisableArenaFloor();
            ApplyRise(0f);     // hidden until Rise() or ShowInstantly()
            revealK = 0f;
            revealed = false;
        }

        Material Inst(Material m) { var i = new Material(m); instances.Add(i); return i; }

        Transform Group(string name, Transform parent = null, Vector3 pos = default, Quaternion? rot = null)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent != null ? parent : root, false);
            t.localPosition = pos;
            t.localRotation = rot ?? Quaternion.identity;
            return t;
        }

        void AddRiser(Transform t, Vector3 offset, float delay, float dur, Quaternion? fromRot = null)
        {
            risers.Add(new Riser { t = t, home = t.localPosition, from = t.localPosition + offset, rot = t.localRotation,
                fromRot = fromRot ?? t.localRotation, delay = delay, dur = dur });
        }

        void AddScaler(Transform t, float delay) => scalers.Add(new Scaler { t = t, scale = t.localScale, delay = delay });

        /// <summary>A basalt column hanging from `top` (its top face) down `length` metres, tilted by `tilt`.</summary>
        Transform Column(Transform parent, Vector3 top, float width, float length, Quaternion tilt, Material m)
        {
            Vector3 axis = tilt * Vector3.up;
            var go = Build.Shape("Column", Meshes.BasaltV(rng.Next(8)), m, parent, top - axis * (length * 0.5f),
                new Vector3(width, length, width * R(0.9f, 1.1f)), tilt);
            return go.transform;
        }

        void BuildPlatform()
        {
            gPlatform = Group("Platform");
            gEdge = Group("Edge");
            var floorMat = Mats.Stone(Palette.Stone * 0.62f, Color.black, Surface.Floor, 0.5f);
            var inlay = Mats.Stone(Palette.Stone * 0.7f, Color.black, Surface.Rock, 0.3f);
            var inlayVein = Mats.Stone(Palette.Stone * 0.72f, Color.black, Surface.Cliff, 0.2f, default, 0f, Ember * 0.6f);

            // Worn central floor (where you stand and work) with a physics collider.
            var slab = Build.Box("Slab", floorMat, gPlatform, new Vector3(0, -0.4f, (EdgeZ - 3.5f) * 0.5f), new Vector3(11.2f, 0.8f, EdgeZ + 3.5f), true);
            AddRiser(slab.transform, new Vector3(0, -3f, 0), 0.1f, 1.8f);

            // Around it the floor turns into raw basalt column tops: a causeway, rougher and higher toward the edge.
            const float Rh = 0.62f;
            float dx = 1.732f * Rh, dz = 1.5f * Rh;
            int row = 0;
            for (float z = -1.6f; z < EdgeZ - 0.3f; z += dz, row++)
                for (float x = -5.25f + (row % 2) * dx * 0.5f; x < 5.3f; x += dx)
                {
                    if (Mathf.Abs(x) < 2.3f && z < EdgeZ - 0.1f) continue;   // a worn processional floor from you to the lip
                    float edgeK = Mathf.Clamp01(Mathf.Max((z - (EdgeZ - 1.6f)) / 1.6f, (Mathf.Abs(x) - 3.6f) / 1.6f));
                    float top = 0.01f + R(0f, 0.03f) + edgeK * R(0f, 0.11f);
                    bool vein = R(0f, 1f) < 0.12f + edgeK * 0.25f;
                    var go = Build.Shape("Inlay", Meshes.BasaltV(rng.Next(8)), vein ? inlayVein : inlay, gPlatform,
                        new Vector3(x + R(-0.04f, 0.04f), top - 0.35f, z + R(-0.04f, 0.04f)), new Vector3(Rh * 2f, 0.7f, Rh * 2f),
                        Quaternion.Euler(R(-1.2f, 1.2f), 30f + R(-4f, 4f), R(-1.2f, 1.2f)));
                    AddRiser(go.transform, new Vector3(0, -R(2.5f, 4.5f), 0), 0.3f + new Vector2(x, z).magnitude * 0.09f, 1.3f);
                }

            // The lip: an inner row flush with the floor, then columns stepping down and leaning out over the abyss,
            // their shafts dropping out of sight. Their cracks carry a little of the rift's ember light.
            for (float x = -5.6f; x <= 5.65f; x += 1.05f)
            {
                float w = R(0.95f, 1.35f);
                bool v = R(0f, 1f) < 0.4f;
                var a = Column(gEdge, new Vector3(x + R(-0.1f, 0.1f), R(-0.05f, 0.14f), EdgeZ + R(0.0f, 0.25f)), w, R(10f, 24f),
                    Quaternion.Euler(R(-1f, 3f), R(-15f, 15f), R(-2f, 2f)), v ? edgeMat : basalt);
                AddRiser(a, new Vector3(0, -R(6f, 10f), 0), 0.6f + Mathf.Abs(x) * 0.08f, 1.6f);
                edgePoints.Add(new Vector3(x, -0.1f, EdgeZ + 0.5f));
                if (R(0f, 1f) < 0.85f)
                {
                    var b = Column(gEdge, new Vector3(x + R(-0.3f, 0.3f), R(-1.5f, -0.25f), EdgeZ + R(0.85f, 1.3f)), w * R(0.8f, 1.1f), R(8f, 20f),
                        Quaternion.Euler(R(2f, 9f), R(-20f, 20f), R(-4f, 4f)), R(0f, 1f) < 0.5f ? edgeMat : dark);
                    AddRiser(b, new Vector3(0, -R(8f, 12f), 0), 0.8f + Mathf.Abs(x) * 0.08f, 1.7f);
                    frontOuter.Add(b);
                }
                if (R(0f, 1f) < 0.45f)
                {
                    var c = Column(gEdge, new Vector3(x + R(-0.4f, 0.4f), R(-5f, -2.2f), EdgeZ + R(1.9f, 2.9f)), w * R(0.7f, 1f), R(7f, 16f),
                        Quaternion.Euler(R(4f, 14f), R(-25f, 25f), R(-6f, 6f)), dark);
                    AddRiser(c, new Vector3(0, -R(10f, 14f), 0), 1.0f + Mathf.Abs(x) * 0.08f, 1.8f);
                    frontOuter.Add(c);
                }
            }
            for (int side = -1; side <= 1; side += 2)
                for (float z = -3.3f; z < EdgeZ; z += 1.05f)
                {
                    float w = R(0.95f, 1.3f);
                    float xs = side * (5.6f + R(-0.05f, 0.2f));
                    var a = Column(gEdge, new Vector3(xs, R(-0.05f, 0.14f), z + R(-0.1f, 0.1f)), w, R(9f, 20f),
                        Quaternion.Euler(R(-2f, 2f), R(-15f, 15f), -side * R(-1f, 3f)), R(0f, 1f) < 0.3f ? edgeMat : basalt);
                    AddRiser(a, new Vector3(0, -R(6f, 10f), 0), 0.7f + Mathf.Abs(z - 2f) * 0.06f, 1.6f);
                    if (z > -0.5f) edgePoints.Add(new Vector3(side * 6.1f, -0.1f, z));
                    if (R(0f, 1f) < 0.8f)
                    {
                        var b = Column(gEdge, new Vector3(side * R(6.4f, 6.9f), R(-1.6f, -0.3f), z + R(-0.3f, 0.3f)), w * R(0.8f, 1.1f), R(8f, 18f),
                            Quaternion.Euler(R(-3f, 3f), R(-20f, 20f), -side * R(2f, 9f)), R(0f, 1f) < 0.4f ? edgeMat : dark);
                        AddRiser(b, new Vector3(0, -R(8f, 12f), 0), 0.9f + Mathf.Abs(z - 2f) * 0.06f, 1.7f);
                        sideOuter.Add(b);
                    }
                }
            for (float x = -5.6f; x <= 5.65f; x += 1.1f)
            {
                var a = Column(gEdge, new Vector3(x + R(-0.1f, 0.1f), R(-0.05f, 0.12f), -3.55f + R(-0.15f, 0.05f)), R(0.95f, 1.3f), R(8f, 16f),
                    Quaternion.Euler(-R(0f, 4f), R(-15f, 15f), R(-2f, 2f)), basalt);
                AddRiser(a, new Vector3(0, -R(6f, 9f), 0), 0.9f, 1.6f);
            }

            // Rubble lying on the causeway (never inside the room or the frame area).
            for (int i = 0; i < 18; i++)
            {
                float x = R(-5.2f, 5.2f), z = R(-1f, EdgeZ - 0.4f);
                if (Mathf.Abs(x) < 2.4f) continue;
                float s = R(0.12f, 0.45f);
                var go = Build.Shape("Rubble", Meshes.Rock(rng.Next(30)), R(0f, 1f) < 0.5f ? basalt : basaltB, gPlatform,
                    new Vector3(x, s * 0.28f, z), new Vector3(s, s * R(0.5f, 0.8f), s * R(0.8f, 1.2f)), Quaternion.Euler(R(-10, 10), R(0, 360), R(-10, 10)));
                AddRiser(go.transform, new Vector3(0, -3f, 0), 0.1f, 1.8f);   // rides up with the slab
            }
        }

        void BuildAbyss()
        {
            gAbyss = Group("Abyss");
            var flat = Quaternion.Euler(90, 0, 0);
            // Deep glow at the bottom, a molten rift running across it, light rising out of the rift.
            abyssWide = CFx.Glow("AbyssGlow", gAbyss, new Vector3(0, -38f, 26f), flat, new Vector3(120f, 100f, 1f), Color.black);
            rift = CFx.Glow("Rift", gAbyss, new Vector3(2f, -30f, 17f), Quaternion.Euler(90, 8f, 0), new Vector3(95f, 12f, 1f), Color.black);
            riftCore = CFx.Glow("RiftCore", gAbyss, new Vector3(2f, -29.8f, 17f), Quaternion.Euler(90, 8f, 0), new Vector3(75f, 2.6f, 1f), Color.black);
            riftShaftA = CFx.ShaftInstance(gAbyss, new Vector3(-9f, -30f, 15f), Vector3.up, 30f, 7f, Ember, 0.03f, 0.25f, out _);
            riftShaftB = CFx.ShaftInstance(gAbyss, new Vector3(11f, -30f, 19f), new Vector3(-0.1f, 1f, 0f), 32f, 8f, Ember, 0.03f, 0.25f, out _);
            instances.Add(riftShaftA); instances.Add(riftShaftB);

            // Embers rising out of the depths past the lip.
            embers = Build.Particles("AbyssEmbers", gAbyss, new Color(1f, 0.55f, 0.2f), 0.03f, 0.05f, 9f, 6f, 1f, true);
            embers.transform.localPosition = new Vector3(0, -9f, 13f);
            var es = embers.shape; es.shapeType = ParticleSystemShapeType.Box; es.scale = new Vector3(30f, 10f, 14f);
            var em = embers.main;
            em.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.05f);
            em.gravityModifier = -0.035f;
            em.maxParticles = 150;
            var en = embers.noise; en.enabled = true; en.strength = 0.3f; en.frequency = 0.25f;
            embers.Play();

            // Mist sheets drifting below the lip.
            var mist = Build.Particles("AbyssMist", gAbyss, new Color(0.3f, 0.42f, 0.65f, 0.06f), 4f, 0.05f, 12f, 3f, 1f, true);
            mist.transform.localPosition = new Vector3(0, -3.6f, 15f);
            var ms = mist.shape; ms.shapeType = ParticleSystemShapeType.Box; ms.scale = new Vector3(34f, 1.5f, 18f);
            var mm = mist.main; mm.startSize = new ParticleSystem.MinMaxCurve(3f, 6.5f); mm.maxParticles = 36;
            mist.Play();

            // Islands of rock hanging at different depths: parallax that sells how far down it goes.
            for (int i = 0; i < 14; i++)
            {
                float side = i % 2 == 0 ? -1f : 1f;
                float s = R(1.2f, 4f);
                var go = Build.Shape("Island", Meshes.Rock(rng.Next(30)), R(0f, 1f) < 0.35f ? edgeMat : dark, gAbyss,
                    new Vector3(side * R(2.5f, 20f), R(-30f, -6f), R(8f, 32f)), new Vector3(s, s * R(0.6f, 1.1f), s), Quaternion.Euler(R(0, 360), R(0, 360), R(0, 360)));
                var f = go.AddComponent<Floaty>(); f.amp = R(0.2f, 0.6f); f.speed = R(0.08f, 0.2f); f.spin = R(0.5f, 2.5f);
                AddScaler(go.transform, 1.5f + R(0f, 1.5f));
            }

            var haze = Build.Particles("Haze", root, new Color(0.45f, 0.55f, 0.85f, 0.06f), 4f, 0.05f, 12f, 4f, 1f, true);
            haze.transform.localPosition = new Vector3(0, 5f, 30f);
            var hs = haze.shape; hs.shapeType = ParticleSystemShapeType.Box; hs.scale = new Vector3(44f, 14f, 30f);
            var hm = haze.main; hm.startSize = new ParticleSystem.MinMaxCurve(3f, 6f); hm.maxParticles = 40;
            haze.Play();
        }

        void BuildFormations()
        {
            gForm = Group("Formations");
            Vector2[] spots =
            {
                new Vector2(-9.5f, 9f), new Vector2(-12.5f, 17f), new Vector2(-17f, 27f), new Vector2(-11f, 38f), new Vector2(-23f, 45f),
                new Vector2(10f, 10f), new Vector2(13.5f, 19f), new Vector2(17.5f, 29f), new Vector2(12f, 40f), new Vector2(24f, 46f),
                new Vector2(-5f, 56f), new Vector2(6.5f, 59f),
            };
            for (int c = 0; c < spots.Length; c++)
            {
                var cl = Group("Formation", gForm, new Vector3(spots[c].x, 0, spots[c].y));
                int n = 3 + rng.Next(3);
                float baseTop = R(4f, 16f) + spots[c].y * 0.12f;
                for (int i = 0; i < n; i++)
                {
                    float w = R(1.6f, 3.8f);
                    float top = baseTop + R(-4f, 9f);
                    bool broken = R(0f, 1f) < 0.2f;
                    var tilt = Quaternion.Euler(R(-3f, 3f) * (broken ? 3f : 1f), R(0f, 60f), R(-3f, 3f) * (broken ? 3f : 1f));
                    float roll = R(0f, 1f);
                    var m = roll < 0.35f ? faultMat : roll < 0.6f ? basaltB : basalt;
                    Column(cl, new Vector3(R(-1.8f, 1.8f) * w, top, R(-1.8f, 1.8f) * w), w, top + 45f, tilt, m);
                }
                formations.Add(cl);
                AddRiser(cl, new Vector3(0, -R(35f, 45f), 0), 0.9f + spots[c].magnitude * 0.03f, 3.2f);
            }
            // Shards of the chamber hanging between the formations.
            for (int i = 0; i < 10; i++)
            {
                float side = i % 2 == 0 ? -1f : 1f;
                float s = R(1.2f, 3.4f);
                var go = Build.Shape("Shard", Meshes.Rock(rng.Next(30)), R(0f, 1f) < 0.4f ? faultMat : basaltB, gForm,
                    new Vector3(side * R(7f, 18f), R(4f, 16f), R(9f, 40f)), new Vector3(s, s * R(1.2f, 2f), s * R(0.7f, 1f)), Quaternion.Euler(R(0, 360), R(0, 360), R(0, 360)));
                var f = go.AddComponent<Floaty>(); f.amp = R(0.3f, 0.8f); f.speed = R(0.1f, 0.25f); f.spin = R(1f, 3f);
                AddScaler(go.transform, 2.2f + R(0f, 1.2f));
            }
        }

        void BuildRings()
        {
            gRings = Group("Structure", null, RingCentre);
            ringABase = Palette.Yellow * 2f;
            ringBBase = Palette.Blue * 1.8f;
            ringCBase = Color.Lerp(Palette.Yellow, Palette.White, 0.4f) * 2f;
            ringVeinA = Inst(Mats.Veined(Palette.StoneLight * 0.8f, ringABase));
            ringVeinB = Inst(Mats.Veined(Palette.StoneLight * 0.75f, ringBBase));
            ringVeinC = Inst(Mats.Veined(Palette.StoneLight * 0.85f, ringCBase));

            gimA = Group("GimbalA", gRings, Vector3.zero, Quaternion.Euler(-18f, 0, 0));
            ringA = Group("RingA", gimA);
            Segments(ringA, 13f, 44, 1.5f, 2.2f, basalt, ringVeinA, 4);
            gimB = Group("GimbalB", gRings, Vector3.zero, Quaternion.Euler(10f, 35f, 0));
            ringB = Group("RingB", gimB);
            Segments(ringB, 9.2f, 32, 1.15f, 1.6f, basaltB, ringVeinB, 3);
            gimC = Group("GimbalC", gRings, Vector3.zero, Quaternion.Euler(62f, 0, 20f));
            ringC = Group("RingC", gimC);
            Segments(ringC, 5.6f, 20, 0.85f, 1.2f, basalt, ringVeinC, 2);

            // Nodes where the ring segments carry the light: they sparkle as the rings turn.
            for (int i = 0; i < 6; i++)
            {
                float a = i / 6f * Mathf.PI * 2f + 0.3f;
                ringNodes.Add(CFx.Flare("Node", ringA, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * 13f + Vector3.back * 1.2f, Palette.Yellow, 2.4f));
            }
            for (int i = 0; i < 4; i++)
            {
                float a = i / 4f * Mathf.PI * 2f;
                ringNodes.Add(CFx.Flare("Node", ringB, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * 9.2f + Vector3.back * 0.9f, Palette.Blue, 1.8f));
            }

            // The burning core, caged by stone fingers pointing at it.
            coreCage = Group("CoreCage", gRings);
            for (int i = 0; i < 7; i++)
            {
                Vector3 d = Quaternion.Euler(R(-60f, 60f), i * (360f / 7f), 0) * Vector3.forward;
                var rot = Quaternion.FromToRotation(Vector3.up, -d);
                Build.Shape("Finger", Meshes.BasaltV(i), i % 2 == 0 ? ringVeinC : basalt, coreCage, d * 3.4f, new Vector3(0.6f, 2.6f, 0.6f), rot);
            }
            coreHalo = CFx.Glow("CoreHalo", gRings, Vector3.zero, Quaternion.identity, Vector3.one * 16f, Color.black, true);
            coreFlare = CFx.Flare("CoreFlare", gRings, Vector3.zero, Color.black, 9f);
            // It descends out of the dark above while it turns.
            AddRiser(gRings, new Vector3(0, 26f, 6f), 1.0f, 3.4f);
        }

        void Segments(Transform ring, float r, int count, float thick, float depth, Material a, Material vein, int veinEvery)
        {
            float seg = 2f * Mathf.PI * r / count;
            for (int i = 0; i < count; i++)
            {
                if (i % 11 == 7) continue;                       // broken gaps
                bool drift = i % 11 == 8 && R(0f, 1f) < 0.7f;   // ...and a segment drifting out of each gap
                float ang = (i + R(-0.06f, 0.06f)) / count * Mathf.PI * 2f;
                Vector3 radial = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0);
                float rr = r + R(-0.15f, 0.15f) * thick + (drift ? R(1.5f, 3.5f) : 0f);
                var go = Build.Shape("Seg", Meshes.BasaltV(rng.Next(8)), i % veinEvery == 0 ? vein : a, ring,
                    radial * rr + Vector3.forward * R(-0.2f, 0.2f) * depth,
                    new Vector3(thick * R(0.9f, 1.1f), seg * R(0.98f, 1.08f), depth * R(0.9f, 1.1f)),
                    Quaternion.Euler(R(-3f, 3f), R(-3f, 3f), ang * Mathf.Rad2Deg + (drift ? R(-25f, 25f) : 0f)));
                ringSegs.Add(go.transform);
            }
        }

        void BuildLights()
        {
            key = KeyLight(new Color(0.45f, 0.6f, 1f), 0.75f, new Vector3(55, 30, 0));
            coreLight = PointLight("YellowCore", RingCentre, Palette.Yellow, 60f, 2f);
            underLight = PointLight("AbyssLight", new Vector3(0, -5f, 9.5f), new Color(0.35f, 0.5f, 0.9f), 18f, 0.8f);
            // Cold god rays from the dark far above, and a column of the core's light falling onto the platform.
            AddScaler(Shaft(new Vector3(-6f, 28f, 10f), new Vector3(0.2f, -1f, -0.12f), 29f, 3.4f, Cold, 0.13f, 0.15f).transform, 2.6f);
            AddScaler(Shaft(new Vector3(5f, 30f, 14f), new Vector3(-0.14f, -1f, -0.22f), 32f, 4f, Cold, 0.11f, 0.15f).transform, 3.0f);
            Vector3 toFloor = new Vector3(0.5f, 0f, 3.5f) - RingCentre;
            coreShaft = CFx.ShaftInstance(root, RingCentre, toFloor, toFloor.magnitude * 0.97f, 5.5f, Palette.Yellow, 0.06f, 0.1f, out _);
            instances.Add(coreShaft);
        }

        void DisableArenaFloor()
        {
            // Beyond the lip there is nothing: the arena's invisible floor would leave rocks resting on air.
            var fc = Arena.Placed ? Arena.Root.Find("FloorCollider") : null;
            arenaFloor = fc != null ? fc.GetComponent<Collider>() : null;
            if (arenaFloor != null && arenaFloor.enabled) { arenaFloor.enabled = false; restoreFloor = true; }
        }

        void OnDestroy()
        {
            if (restoreFloor && arenaFloor != null) arenaFloor.enabled = true;
            foreach (var m in instances) if (m != null) Destroy(m);
        }

        // ---------------------------------------------------------------- reveal
        void ApplyRise(float t)
        {
            foreach (var r in risers)
            {
                if (r.t == null) continue;
                float k = Mathf.Clamp01((t - r.delay) / r.dur);
                float e = 1f - Mathf.Pow(1f - k, 3f);
                r.t.localPosition = Vector3.LerpUnclamped(r.from, r.home, e);
                r.t.localRotation = Quaternion.Slerp(r.fromRot, r.rot, e);
            }
            foreach (var s in scalers)
            {
                if (s.t == null) continue;
                float k = Mathf.SmoothStep(0, 1, Mathf.Clamp01((t - s.delay) / 1.2f));
                s.t.localScale = s.scale * k;
            }
        }

        /// <summary>Opening set-piece: the causeway assembles under your feet out of the depths, the lip and the
        /// formations rise, the rift and the core overhead ignite.</summary>
        public IEnumerator Rise(float duration)
        {
            float maxEnd = 0f;
            foreach (var r in risers) maxEnd = Mathf.Max(maxEnd, r.delay + r.dur);
            foreach (var s in scalers) maxEnd = Mathf.Max(maxEnd, s.delay + 1.2f);
            float speed = maxEnd / Mathf.Max(1f, duration);
            Sfx.Play(Sound.Rumble, Arena.W(0, -2f, 5f), 1f, 0.7f);
            Rumble(0.004f, duration * 0.8f);
            float t = 0f;
            bool dust1 = false, dust2 = false, core = false;
            while (t < maxEnd)
            {
                t += Time.deltaTime * speed;
                ApplyRise(t);
                revealK = Mathf.Clamp01(t / maxEnd);
                if (!dust1 && t > 1.4f) { dust1 = true; foreach (var p in new[] { -3f, 0f, 3f }) Impact.Dust(root.TransformPoint(new Vector3(p, 0.05f, EdgeZ)), 1.2f); }
                if (!dust2 && t > 2.2f) { dust2 = true; Sfx.Play(Sound.Debris, Arena.W(0, 0, EdgeZ), 0.6f, 0.7f); }
                if (!core && t > 2.4f) { core = true; Pulse(Palette.Yellow, 0.8f); }
                yield return null;
            }
            ShowInstantly();
        }

        public void ShowInstantly()
        {
            ApplyRise(1000f);
            risers.Clear();      // pieces may be re-parented later (the lip breaking away): never snap them back
            scalers.Clear();
            revealK = 1f;
            revealed = true;
        }

        // ---------------------------------------------------------------- reactions
        /// <summary>Chamber-wide reaction: fault lines and ring nodes flare, the rings surge, the core flashes, stone
        /// sheds from the structure overhead.</summary>
        public void Pulse(Color c, float strength)
        {
            pulse = Mathf.Max(pulse, strength);
            pulseColor = c;
            Sfx.Play(Sound.Rumble, root.TransformPoint(RingCentre), Mathf.Clamp01(0.5f * strength + 0.2f), 0.55f);
            if (ringSegs.Count > 0 && revealed)
                for (int i = 0; i < Mathf.RoundToInt(3 + strength * 4); i++)
                {
                    var s = ringSegs[Random.Range(0, ringSegs.Count)];
                    if (s == null) continue;
                    CFx.Debris(Meshes.Rock(Random.Range(0, 30)), dark, s.position + Random.insideUnitSphere, Vector3.one * Random.Range(0.3f, 0.9f),
                        Random.rotation, Random.insideUnitSphere * 1.5f, 6f).gravity = 6f;
                }
        }

        /// <summary>0 = the sleeping chamber (cold, blue depths), 1 = awake (the rift molten, the lip glowing).</summary>
        public void SetMood(float target, float speed = 0.25f) { moodTarget = Mathf.Clamp01(target); moodSpeed = speed; }

        /// <summary>World rumble: small kicks to the environment shake root (the player's head never moves).</summary>
        public void Rumble(float amplitude, float seconds) => rumbles.Add(new Vector2(amplitude, Time.time + seconds));

        /// <summary>The abyss answers The Formation: the rift turns molten, embers surge, the lip sheds stone.</summary>
        public void BossRising()
        {
            SetMood(1f, 0.6f);
            Pulse(Ember, 1f);
            crumbleBoostUntil = Time.time + 7f;
            Rumble(0.005f, 6f);
            CFx.Embers(root.TransformPoint(new Vector3(0, -4f, EdgeZ + 2f)), Ember, 120, 6f, 3f, 3f);
            Sfx.Play(Sound.Rumble, root.TransformPoint(new Vector3(0, -6f, EdgeZ + 2f)), 1f, 0.5f);
        }

        /// <summary>Stone breaking off the lip near a point and dropping into the abyss.</summary>
        public void CrumbleAt(Vector3 world, int count, float power = 1f)
        {
            Vector3 outward = root.TransformDirection(Vector3.forward);
            for (int i = 0; i < count; i++)
            {
                float s = Random.Range(0.05f, 0.22f) * Mathf.Sqrt(power);
                CFx.Debris(Meshes.Rock(Random.Range(0, 30)), i % 3 == 0 ? edgeMat : dark, world + Random.insideUnitSphere * 0.4f,
                    new Vector3(s, s * 0.8f, s), Random.rotation, outward * Random.Range(0.3f, 1.4f) * power + Random.insideUnitSphere * 0.6f + Vector3.up * 0.8f, 3.5f);
            }
            if (count >= 3) Sfx.Play(Sound.Debris, world, Mathf.Clamp01(0.25f * power), Random.Range(0.6f, 0.8f));
        }

        /// <summary>The lip point nearest a world position (for slams and debris).</summary>
        public Vector3 EdgePoint(float x) => root.TransformPoint(new Vector3(Mathf.Clamp(x, -5.4f, 5.4f), 0f, EdgeZ + 0.1f));

        // ---------------------------------------------------------------- reshape
        /// <summary>The mechanism wakes the chamber: the rings grind to a halt and swing into a new alignment, the
        /// formations slide and sink, the lip in front breaks away to open the stage, and the depths turn molten.</summary>
        public IEnumerator Reshape(float duration)
        {
            int n = formations.Count;
            var p0 = new Vector3[n]; var p1 = new Vector3[n];
            var r0 = new Quaternion[n]; var r1 = new Quaternion[n];
            var delay = new float[n];
            for (int i = 0; i < n; i++)
            {
                var f = formations[i];
                if (f == null) continue;
                p0[i] = f.localPosition; r0[i] = f.localRotation;
                float side = Mathf.Sign(p0[i].x == 0 ? 1f : p0[i].x);
                p1[i] = p0[i] + new Vector3(side * Random.Range(2f, 6f), i % 3 == 0 ? -Random.Range(6f, 12f) : Random.Range(2f, 8f), Random.Range(-3f, 4f));
                r1[i] = r0[i] * Quaternion.Euler(Random.Range(-4f, 4f), Random.Range(-15f, 15f), Random.Range(-4f, 4f));
                delay[i] = Random.Range(0f, 1.2f);
            }
            Quaternion ga0 = gimA.localRotation, gb0 = gimB.localRotation, gc0 = gimC.localRotation;
            Quaternion ga1 = Quaternion.Euler(-62f, 0, 0), gb1 = Quaternion.Euler(70f, 90f, 0), gc1 = Quaternion.Euler(-20f, 45f, 0);
            ringSpeedTarget = 0f;
            SetMood(0.85f, 0.2f);
            Rumble(0.005f, duration);
            Sfx.Play(Sound.Rumble, root.TransformPoint(RingCentre), 1f, 0.5f);
            bool broke = false, spun = false;
            float t = 0f;
            while (t < duration)
            {
                t += Time.deltaTime;
                float u = t / duration;
                for (int i = 0; i < n; i++)
                {
                    if (formations[i] == null) continue;
                    float k = Mathf.SmoothStep(0, 1, Mathf.Clamp01((t - delay[i]) / (duration * 0.75f)));
                    formations[i].localPosition = Vector3.Lerp(p0[i], p1[i], k);
                    formations[i].localRotation = Quaternion.Slerp(r0[i], r1[i], k);
                }
                float g = Mathf.SmoothStep(0, 1, Mathf.Clamp01((u - 0.2f) / 0.6f));
                gimA.localRotation = Quaternion.Slerp(ga0, ga1, g);
                gimB.localRotation = Quaternion.Slerp(gb0, gb1, g);
                gimC.localRotation = Quaternion.Slerp(gc0, gc1, g);
                if (!spun && u > 0.3f) { spun = true; ringSpeedTarget = 1.8f; Pulse(Palette.Yellow, 1f); }
                if (!broke && u > 0.35f) { broke = true; BreakFrontLip(); }
                if (Random.value < Time.deltaTime * 1.5f)
                {
                    var f = formations[Random.Range(0, n)];
                    if (f != null) CrumbleAt(f.position + Vector3.up * Random.Range(4f, 14f), 4, 3f);
                }
                yield return null;
            }
        }

        /// <summary>The outer columns of the front lip shear off and fall into the abyss.</summary>
        void BreakFrontLip()
        {
            Sfx.Play(Sound.Rupture, root.TransformPoint(new Vector3(0, -1f, EdgeZ + 1f)), 1f, 0.6f);
            Sfx.Play(Sound.Debris, root.TransformPoint(new Vector3(0, -1f, EdgeZ + 1f)), 1f, 0.6f);
            Rumble(0.008f, 1.5f);
            int i = 0;
            foreach (var c in frontOuter)
            {
                if (c == null) continue;
                c.SetParent(null, true);
                var d = c.gameObject.AddComponent<FallingDebris>();
                d.vel = Vector3.down * Random.Range(0f, 1f) + root.TransformDirection(Vector3.forward) * Random.Range(0.2f, 0.8f);
                d.spin = root.TransformDirection(Vector3.right) * Random.Range(4f, 14f) + Random.insideUnitSphere * 3f;
                d.gravity = 5f;
                d.life = 7f + (i++ % 4) * 0.4f;
                if (i % 3 == 0) Impact.Dust(c.position + Vector3.up * 3f, 1.2f);
            }
            frontOuter.Clear();
            foreach (var p in new[] { -4f, -1.5f, 1.5f, 4f }) CrumbleAt(root.TransformPoint(new Vector3(p, 0f, EdgeZ + 0.6f)), 5, 1.5f);
        }

        // ---------------------------------------------------------------- collapse + the complex
        /// <summary>Everything comes apart: formations topple into the depths, the rings shed their segments, the
        /// lip crumbles. The platform under the player holds.</summary>
        public void BeginCollapse()
        {
            if (collapseT >= 0f) return;
            collapseT = 0f;
            SetMood(1f, 0.5f);
            ringSpeedTarget = 2.6f;
            Rumble(0.004f, 30f);
            Pulse(Ember, 1f);
            Sfx.Play(Sound.Rumble, Arena.W(0, 3, 10), 1f, 0.6f);
        }

        Transform complexBeacon;
        readonly List<(Transform t, float delay, MeshRenderer windows, float baseY)> towers = new List<(Transform, float, MeshRenderer, float)>();
        Light complexA, complexB;
        Material windowMat;

        void BuildComplex()
        {
            if (gComplex != null) return;
            gComplex = Group("AdministrativeComplex");
            var conc = Mats.Stone(Palette.StoneLight * 0.78f, Color.black, Surface.Concrete, 0.12f);
            var concDark = Mats.Stone(Palette.Stone * 0.9f, Color.black, Surface.Concrete, 0.1f);
            windowMat = Inst(Mats.Additive(Color.white));
            windowMat.SetTexture("_MainTex", CFx.WindowTex);
            windowMat.SetTexture("_BaseMap", CFx.WindowTex);
            var rnd = new System.Random(77);
            float Rn(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            const int count = 15;
            for (int i = 0; i < count; i++)
            {
                bool centre = i == count / 2;
                float u = i / (count - 1f) * 2f - 1f;
                float x = u * 72f + Rn(-5f, 5f);
                float z = 82f + Mathf.Abs(u) * 18f + Rn(-8f, 8f) + (centre ? 6f : 0f);
                float w = centre ? 26f : Rn(10f, 20f), d = centre ? 22f : Rn(9f, 16f);
                float h = centre ? 120f : Rn(55f, 100f) * (1.15f - Mathf.Abs(u) * 0.3f);
                var t = Group("Tower", gComplex, new Vector3(x, -h - 40f, z), Quaternion.Euler(0, Rn(-6f, 6f) - u * 12f, 0));
                Build.Box("Block", conc, t, new Vector3(0, h * 0.5f, 0), new Vector3(w, h, d));
                Build.Box("Setback", concDark, t, new Vector3(0, h + h * 0.06f, d * 0.08f), new Vector3(w * 0.72f, h * 0.12f, d * 0.7f));
                int fins = centre ? 7 : 4 + rnd.Next(3);
                for (int f = 0; f < fins; f++)
                {
                    float fx = Mathf.Lerp(-w * 0.5f + 0.5f, w * 0.5f - 0.5f, f / (fins - 1f));
                    Build.Box("Fin", concDark, t, new Vector3(fx, h * 0.48f, -d * 0.5f - 0.6f), new Vector3(0.9f, h * 0.96f, 1.2f));
                }
                Build.Box("Ledge", concDark, t, new Vector3(0, h * 0.33f, -d * 0.5f - 0.5f), new Vector3(w + 1f, 1.1f, 1.4f));
                var win = WindowMesh(w, h, d, fins, rnd, centre);
                var wgo = new GameObject("Windows");
                wgo.transform.SetParent(t, false);
                wgo.AddComponent<MeshFilter>().sharedMesh = win;
                var wr = wgo.AddComponent<MeshRenderer>();
                wr.sharedMaterial = windowMat;
                wr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                wr.receiveShadows = false;
                CFx.Tint(wr, Color.black);
                if (centre)
                {
                    complexBeacon = Group("Beacon", t, new Vector3(0, h * 1.13f, 0));
                    CFx.Flare("BeaconFlare", complexBeacon, Vector3.zero, new Color(1f, 0.85f, 0.6f), 9f);
                    Build.Shaft("BeaconBeam", complexBeacon, Vector3.zero, Vector3.up, 140f, 7f, new Color(1f, 0.88f, 0.7f), 0.18f, 0.08f);
                    complexBeacon.gameObject.SetActive(false);
                }
                towers.Add((t, centre ? 4.2f : (1f - Mathf.Abs(u)) * 2.5f + Rn(0f, 1.2f), wr, -h * 0.55f - 30f));
            }
            var mist = Build.Particles("ComplexMist", gComplex, new Color(0.55f, 0.5f, 0.45f, 0.07f), 14f, 0.3f, 14f, 3f, 1f, true);
            mist.transform.localPosition = new Vector3(0, -12f, 92f);
            var ms = mist.shape; ms.shapeType = ParticleSystemShapeType.Box; ms.scale = new Vector3(150f, 8f, 30f);
            var mm = mist.main; mm.startSize = new ParticleSystem.MinMaxCurve(10f, 22f); mm.maxParticles = 30;
            mist.Play();
            complexA = PointLight("ComplexLightA", new Vector3(-28f, -6f, 72f), new Color(1f, 0.8f, 0.55f), 70f, 0f);
            complexB = PointLight("ComplexLightB", new Vector3(30f, -6f, 76f), new Color(1f, 0.8f, 0.55f), 70f, 0f);
        }

        /// <summary>Office windows: a grid of soft-edged lit panes on the front and sides, some floors dark, some
        /// fluorescent-cold, the rest warm. One mesh per tower.</summary>
        static Mesh WindowMesh(float w, float h, float d, int fins, System.Random rnd, bool centre)
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color>(); var tri = new List<int>();
            const float floorH = 3.6f, paneH = 1.9f;
            int floors = Mathf.FloorToInt(h * 0.97f / floorH);
            Color warm = new Color(1f, 0.82f, 0.56f), cold = new Color(0.72f, 0.88f, 1f);
            void Quad(Vector3 c, Vector3 right, Vector3 up, Color k)
            {
                int i = v.Count;
                v.Add(c - right - up); v.Add(c - right + up); v.Add(c + right + up); v.Add(c + right - up);
                uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(0, 1)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(1, 0));
                for (int q = 0; q < 4; q++) col.Add(k);
                tri.Add(i); tri.Add(i + 1); tri.Add(i + 2); tri.Add(i); tri.Add(i + 2); tri.Add(i + 3);
            }
            for (int f = 1; f < floors; f++)
            {
                double floorRoll = rnd.NextDouble();
                if (floorRoll < 0.12) continue;                                  // a dark floor
                Color tint = floorRoll < 0.3 ? cold : warm;
                float y = f * floorH + 1.4f;
                int bays = Mathf.Max(2, fins - 1) * 2;
                for (int b = 0; b < bays; b++)
                {
                    if (rnd.NextDouble() < 0.38) continue;
                    float x = Mathf.Lerp(-w * 0.5f + 1.2f, w * 0.5f - 1.2f, (b + 0.5f) / bays);
                    float k = 0.45f + (float)rnd.NextDouble() * 0.55f;
                    Quad(new Vector3(x, y, -d * 0.5f - 0.08f), new Vector3(w / bays * 0.36f, 0, 0), new Vector3(0, paneH * 0.5f, 0), tint * k);
                }
                for (int s = -1; s <= 1; s += 2)
                {
                    int sb = Mathf.Max(2, Mathf.RoundToInt(d / 3f));
                    for (int b = 0; b < sb; b++)
                    {
                        if (rnd.NextDouble() < 0.5) continue;
                        float z = Mathf.Lerp(-d * 0.5f + 1f, d * 0.5f - 1f, (b + 0.5f) / sb);
                        float k = 0.3f + (float)rnd.NextDouble() * 0.45f;
                        Quad(new Vector3(s * (w * 0.5f + 0.08f), y, z), new Vector3(0, 0, d / sb * 0.32f), new Vector3(0, paneH * 0.5f, 0), tint * k);
                    }
                }
            }
            var m = new Mesh { name = "Windows" };
            if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v); m.SetUVs(0, uv); m.SetColors(col); m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>An impossible administrative complex rises out of the dark: towers emerge from the depths,
        /// their floors lighting up as they clear the mist; the great central tower last, its beacon igniting.</summary>
        public IEnumerator RaiseComplex(float duration)
        {
            BuildComplex();
            var start = new List<float>();
            foreach (var tw in towers) start.Add(tw.t.localPosition.y);
            float t = 0f, rise = duration * 0.6f;
            bool beacon = false;
            var lit = new bool[towers.Count];
            Sfx.Play(Sound.Rumble, root.TransformPoint(new Vector3(0, -10f, 70f)), 1f, 0.45f);
            while (t < duration)
            {
                t += Time.deltaTime;
                float fog = Mathf.Lerp(0.016f, 0.0085f, Mathf.SmoothStep(0, 1, t / duration));
                Look.SetFog(fog);
                for (int i = 0; i < towers.Count; i++)
                {
                    var tw = towers[i];
                    if (tw.t == null) continue;
                    float span = duration - tw.delay * (duration / 6f);
                    float k = Mathf.Clamp01((t - tw.delay * (duration / 6f)) / Mathf.Min(rise, Mathf.Max(0.5f, span)));
                    float e = 1f - Mathf.Pow(1f - k, 3f);
                    var p = tw.t.localPosition;
                    p.y = Mathf.Lerp(start[i], tw.baseY, e);
                    tw.t.localPosition = p;
                    // Windows flicker on as the tower clears the mist, fluorescent-style.
                    float on = Mathf.Clamp01((k - 0.45f) / 0.35f);
                    if (on > 0f && !lit[i]) { lit[i] = true; Sfx.Play(Sound.LightOn, tw.t.position + Vector3.up * 40f, 0.5f, 0.6f); }
                    float flick = on > 0f && on < 1f ? (Random.value < 0.35f ? 0.15f : 1f) : 1f;
                    CFx.Tint(tw.windows, Color.white * on * flick);
                }
                float lk = Mathf.Clamp01(t / duration);
                if (complexA) complexA.intensity = lk * 1.6f;
                if (complexB) complexB.intensity = lk * 1.6f;
                if (!beacon && t > duration * 0.82f && complexBeacon != null)
                {
                    beacon = true;
                    complexBeacon.gameObject.SetActive(true);
                    Sfx.Play(Sound.Unlock, root.TransformPoint(new Vector3(0, 10f, 60f)), 1f, 0.5f);
                    Feel.Flash(complexBeacon.position, new Color(1f, 0.85f, 0.6f), 6f, 120f, 1.5f);
                }
                yield return null;
            }
            for (int i = 0; i < towers.Count; i++)
            {
                var tw = towers[i];
                if (tw.t == null) continue;
                var p = tw.t.localPosition; p.y = tw.baseY; tw.t.localPosition = p;
                CFx.Tint(tw.windows, Color.white);
            }
            if (complexBeacon != null) complexBeacon.gameObject.SetActive(true);
        }

        // ---------------------------------------------------------------- per frame
        void Update()
        {
            float dt = Time.deltaTime;
            mood = Mathf.MoveTowards(mood, moodTarget, dt * moodSpeed);
            pulse = Mathf.MoveTowards(pulse, 0f, dt * 0.7f);
            ringSpeed = Mathf.MoveTowards(ringSpeed, ringSpeedTarget, dt * 0.6f);

            float sp = ringSpeed * (1f + pulse * 1.2f);
            if (ringA) ringA.Rotate(0, 0, 3f * sp * dt, Space.Self);
            if (ringB) ringB.Rotate(0, 0, -4.5f * sp * dt, Space.Self);
            if (ringC) ringC.Rotate(0, 0, 7f * sp * dt, Space.Self);
            if (gimB) gimB.Rotate(0, 2f * sp * dt, 0, Space.World);
            if (coreCage) coreCage.Rotate(3f * sp * dt, 5f * sp * dt, 0, Space.Self);

            ApplyLook();

            if ((rumbleTick -= dt) <= 0f && rumbles.Count > 0)
            {
                rumbleTick = 0.1f;
                float amp = 0f;
                for (int i = rumbles.Count - 1; i >= 0; i--)
                {
                    if (Time.time > rumbles[i].y) { rumbles.RemoveAt(i); continue; }
                    amp = Mathf.Max(amp, rumbles[i].x);
                }
                if (amp > 0f) Feel.Shake(amp);
            }

            if (revealed)
            {
                float rate = Time.time < crumbleBoostUntil ? 2.5f : crumbleRate * (1f + mood * 1.5f) + (collapseT >= 0f ? 3f : 0f);
                if ((crumbleTimer -= dt) <= 0f && edgePoints.Count > 0)
                {
                    crumbleTimer = Random.Range(0.4f, 1.6f) / Mathf.Max(0.05f, rate);
                    var p = edgePoints[Random.Range(0, edgePoints.Count)];
                    CrumbleAt(root.TransformPoint(p + new Vector3(Random.Range(-0.4f, 0.4f), 0, Random.Range(-0.2f, 0.2f))), Random.Range(1, 4), 0.8f);
                }
            }
            if (collapseT >= 0f) UpdateCollapse(dt);
        }

        void ApplyLook()
        {
            float rk = revealK;
            float p = pulse;
            float c = collapseK;
            Color deep = Color.Lerp(new Color(0.02f, 0.055f, 0.15f), new Color(0.13f, 0.045f, 0.02f), mood);
            CFx.Tint(abyssWide, deep * rk * (1f + p * 0.5f));
            CFx.Tint(rift, Color.Lerp(new Color(0.12f, 0.05f, 0.03f), new Color(0.55f, 0.18f, 0.05f), mood) * rk * (1f + p * 0.6f + c * 0.5f));
            CFx.Tint(riftCore, Color.Lerp(new Color(0.25f, 0.12f, 0.05f), new Color(1f, 0.55f, 0.2f), mood) * rk * (1f + p * 0.8f + c * 0.5f));
            float shaftI = (0.02f + mood * 0.09f + p * 0.05f) * rk;
            CFx.SetShaft(riftShaftA, Ember, shaftI);
            CFx.SetShaft(riftShaftB, Ember, shaftI * 0.8f);
            CFx.SetShaft(coreShaft, Palette.Yellow, (0.05f + p * 0.08f) * rk * (1f - c * 0.6f));
            if (key) key.intensity = Mathf.Lerp(0.75f, 0.58f, mood) * rk;
            if (underLight)
            {
                underLight.color = Color.Lerp(new Color(0.35f, 0.5f, 0.9f), Ember, mood);
                underLight.intensity = (Mathf.Lerp(0.8f, 2.2f, mood) + p * 1.2f) * rk;
            }
            if (coreLight) coreLight.intensity = (2f + p * 2.5f) * rk * (1f - c * 0.5f);
            Color coreC = Color.Lerp(Palette.Yellow, pulseColor, p * 0.5f);
            CFx.Tint(coreFlare, coreC * (1.1f + p * 1.4f) * rk * (1f - c * 0.4f));
            CFx.Tint(coreHalo, coreC * (0.16f + p * 0.2f) * rk * (1f - c * 0.4f));
            foreach (var n in ringNodes)
            {
                if (n == null) continue;
                float tw = 0.75f + 0.25f * Mathf.Sin(Time.time * 2.3f + n.transform.position.x);
                CFx.Tint(n, (n.transform.parent == ringB ? Palette.Blue : Palette.Yellow) * (0.7f * tw + p * 1.5f) * rk);
            }
            Color pc = pulseColor * p;
            if (faultMat) faultMat.SetColor("_VeinColor", faultBase * (0.8f + mood * 0.5f + p * 1.1f) * rk + pc);
            if (edgeMat) edgeMat.SetColor("_VeinColor", edgeBase * (0.4f + mood * 1.3f + p * 0.8f + c) * rk);
            if (ringVeinA) ringVeinA.SetColor("_VeinColor", ringABase * (1f + p * 1.2f) * rk + pc * 0.5f);
            if (ringVeinB) ringVeinB.SetColor("_VeinColor", ringBBase * (1f + p * 1.2f) * rk);
            if (ringVeinC) ringVeinC.SetColor("_VeinColor", ringCBase * (1f + p * 1.5f) * rk + pc * 0.5f);
            if (embers) { var em = embers.emission; em.rateOverTime = (5f + mood * 22f + c * 30f) * rk; }
        }

        void UpdateCollapse(float dt)
        {
            collapseT += dt;
            collapseK = Mathf.Clamp01(collapseT / 6f);
            // Formations lean and slide into the depths, one after another.
            for (int i = 0; i < formations.Count; i++)
            {
                var f = formations[i];
                if (f == null) continue;
                float start = i * 0.7f;
                if (collapseT < start) continue;
                float k = collapseT - start;
                float side = Mathf.Sign(f.localPosition.x == 0 ? 1f : f.localPosition.x);
                f.localRotation = f.localRotation * Quaternion.Euler(0, 0, -side * Mathf.Min(6f, 0.8f + k * 0.9f) * dt);
                f.localPosition += Vector3.down * Mathf.Min(9f, k * 1.4f) * dt;
            }
            // The rings shed their segments.
            if ((segDropTimer -= dt) <= 0f && ringSegs.Count > 0)
            {
                segDropTimer = Random.Range(0.08f, 0.25f);
                int idx = Random.Range(0, ringSegs.Count);
                var s = ringSegs[idx];
                ringSegs.RemoveAt(idx);
                if (s != null)
                {
                    s.SetParent(null, true);
                    var d = s.gameObject.AddComponent<FallingDebris>();
                    d.vel = (s.position - root.TransformPoint(RingCentre)).normalized * Random.Range(0.5f, 2f);
                    d.spin = Random.insideUnitSphere * Random.Range(5f, 25f);
                    d.gravity = 4.5f;
                    d.life = 9f;
                }
            }
            // The outer columns along the sides go next.
            if (collapseT > 2f && sideOuter.Count > 0 && Random.value < dt * 2f)
            {
                int idx = Random.Range(0, sideOuter.Count);
                var c = sideOuter[idx];
                sideOuter.RemoveAt(idx);
                if (c != null)
                {
                    c.SetParent(null, true);
                    var d = c.gameObject.AddComponent<FallingDebris>();
                    d.vel = Vector3.down * 0.5f;
                    d.spin = Random.insideUnitSphere * 8f;
                    d.gravity = 5f;
                    d.life = 7f;
                    Sfx.Play(Sound.Debris, c.position + Vector3.up * 5f, 0.5f, 0.6f);
                }
            }
        }
    }
}
