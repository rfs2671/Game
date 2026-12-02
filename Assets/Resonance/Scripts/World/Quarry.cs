using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Procedural quarry built beyond the front edge of the play area: rising basalt columns with
    /// yellow fault-lines, blue mist, floodlights, a floating rock ring and a cable car.
    /// Also owns the opening "fracture" of the room and the end-of-level collapse.
    /// </summary>
    public class Quarry : Env
    {
        public static Quarry I { get; private set; }
        protected override string AmbienceClip => "amb_quarry";
        protected override AudioReverbPreset ReverbPreset => AudioReverbPreset.Quarry;
        protected override void BuildEnv() => BuildQuarry();

        class Column { public Transform t; public float height, delay, yaw; public Vector3 home; public float tilt; }

        readonly List<Column> columns = new List<Column>();
        readonly List<LineRenderer> cracks = new List<LineRenderer>();
        Transform ring, car;
        ParticleSystem mist;
        float revealT = -1f, collapseT = -1f;

        public static Quarry Create(Transform arena)
        {
            var q = Create<Quarry>("Quarry");
            I = q;
            return q;
        }

        // ---------------------------------------------------------------- fracture reveal
        /// <summary>Cracks spread across a virtual wall at the front of the room, it shatters, the quarry rises.</summary>
        public void Reveal()
        {
            Construct();
            revealT = 0f;
            for (int i = 0; i < 9; i++) cracks.Add(Crack(new Vector3(Random.Range(-0.4f, 0.4f), Random.Range(0.8f, 1.9f), 1.25f), i));
            Sfx.Play(Sound.Rumble, Arena.W(0, 1.5f, 1.3f), 1f);
        }

        LineRenderer Crack(Vector3 start, int seed)
        {
            // White-hot core fading to the fault yellow: reads as light leaking through a split in the air.
            var lr = Build.Line("Crack", root, Palette.Yellow, 0.012f);
            lr.startColor = Color.Lerp(Palette.Yellow, Palette.White, 0.6f);
            lr.endColor = new Color(Palette.Yellow.r, Palette.Yellow.g, Palette.Yellow.b, 0.5f);
            lr.useWorldSpace = false;
            var pts = new List<Vector3> { start };
            Vector3 dir = Quaternion.Euler(0, 0, Random.Range(0, 360f)) * Vector3.right;
            Vector3 p = start;
            for (int i = 0; i < 14; i++)
            {
                dir = Quaternion.Euler(0, 0, Random.Range(-40f, 40f)) * dir;
                p += dir * Random.Range(0.08f, 0.22f);
                p.z = 1.25f;
                p.x = Mathf.Clamp(p.x, -1.6f, 1.6f);
                p.y = Mathf.Clamp(p.y, 0.05f, 2.7f);
                pts.Add(p);
            }
            lr.positionCount = pts.Count;
            lr.SetPositions(pts.ToArray());
            lr.enabled = false;
            return lr;
        }

        void Shatter()
        {
            // The air itself shatters: jagged shards of light tumble away into the quarry and fade.
            var matA = Mats.Additive(Color.Lerp(Palette.Blue, Palette.White, 0.25f) * 0.55f);
            var matB = Mats.Additive(Color.Lerp(Palette.Yellow, Palette.White, 0.3f) * 0.45f);
            for (int i = 0; i < 46; i++)
            {
                Vector3 lp = new Vector3(Random.Range(-1.5f, 1.5f), Random.Range(0.1f, 2.6f), 1.25f);
                float s = Random.Range(0.1f, 0.38f);
                var shard = Build.Shape("WallShard", Meshes.GlassShard(i), i % 5 == 0 ? matB : matA, null, Arena.Root.TransformPoint(lp),
                    new Vector3(s, s * Random.Range(0.7f, 1.3f), s), Arena.Root.rotation * Quaternion.Euler(0, 0, Random.Range(0, 360f)));
                var rb = shard.AddComponent<Rigidbody>();
                rb.useGravity = true;
                rb.AddForce(Arena.Root.TransformDirection(new Vector3(Random.Range(-1f, 1f), Random.Range(0f, 1.5f), Random.Range(1f, 3f))), ForceMode.VelocityChange);
                rb.angularVelocity = Random.insideUnitSphere * 8f;
                shard.AddComponent<ShrinkAndDie>().Begin(Random.Range(1.2f, 2.2f), 0.6f);
            }
            Feel.Flash(Arena.W(0, 1.4f, 1.4f), Palette.Blue, 5f, 5f, 0.4f);
            Feel.Shake(0.015f);
            Build.Burst(Arena.W(0, 1.4f, 1.3f), Palette.Blue, 200, 3f, 0.05f);
            Sfx.Play(Sound.Thump, Arena.W(0, 1.4f, 1.3f), 1f);

            // Torn edge of the opening: flares, then burns out over a few seconds, shedding embers.
            var frame = Build.Line("FractureEdge", root, Color.Lerp(Palette.Yellow, Palette.White, 0.4f), 0.014f);
            frame.useWorldSpace = false;
            frame.loop = true;
            var pts = new List<Vector3>();
            for (int i = 0; i < 40; i++)
            {
                float a = i / 40f * Mathf.PI * 2f;
                float r = 1f + Random.Range(-0.12f, 0.12f);
                pts.Add(new Vector3(Mathf.Cos(a) * 1.75f * r, 1.35f + Mathf.Sin(a) * 1.45f * r, 1.3f));
            }
            frame.positionCount = pts.Count;
            frame.SetPositions(pts.ToArray());
            frame.gameObject.AddComponent<LineBurnout>().duration = 4.5f;
            for (int i = 0; i < pts.Count; i += 4)
                Build.Burst(root.TransformPoint(pts[i]), i % 8 == 0 ? Palette.Yellow : Palette.Blue, 14, 0.6f, 0.025f);
            foreach (var c in cracks) Destroy(c.gameObject);
            cracks.Clear();
        }

        // ---------------------------------------------------------------- environment
        // Night quarry: cold moonlight from over the left shoulder, sodium floodlights, the yellow fracture core.
        protected override Color AmbSky => new Color(0.20f, 0.25f, 0.34f);
        protected override Color AmbEquator => new Color(0.13f, 0.145f, 0.17f);
        protected override Color AmbGround => new Color(0.065f, 0.06f, 0.055f);
        protected override float FogDensity => 0.028f;
        static readonly Color Sodium = new Color(1f, 0.82f, 0.58f);

        void BuildQuarry()
        {
            var stone = Mats.Stone(Palette.Stone, Palette.Blue * 0.02f, Surface.Rock);
            var stoneB = Mats.Stone(Palette.StoneLight * 0.8f, Palette.Blue * 0.03f, Surface.Cliff);
            // Fault columns: the scan's real cracks burn yellow instead of a glowing bar stuck on the face.
            var fault = Mats.FaultVeins(Palette.StoneLight * 0.8f, Palette.Yellow * 1.35f);
            var ringStone = Mats.Veined(Palette.StoneLight * 0.85f, Palette.Yellow * 1.5f);
            var rng = new System.Random(3);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);

            for (int i = 0; i < 34; i++)
            {
                float z = R(3.5f, 20f);
                float x = R(-10f, 10f);
                if (Mathf.Abs(x) < 2.4f && z < 11f) x = Mathf.Sign(x == 0 ? 1 : x) * R(2.4f, 6f);
                float h = R(2.5f, 11f) * (z > 12 ? 1.3f : 1f);
                float w = R(0.9f, 2.6f), d = R(0.9f, 2.4f);
                float yaw = R(-20, 20);
                var col = Build.Shape("Column", Meshes.BasaltV(i), i % 3 == 0 ? fault : i % 5 == 1 ? stoneB : stone, root,
                    new Vector3(x, -h * 0.5f, z), new Vector3(w, h, d), Quaternion.Euler(0, yaw, 0), true);
                columns.Add(new Column { t = col.transform, height = h, yaw = yaw, delay = z * 0.08f + R(0, 0.4f), home = new Vector3(x, h * 0.5f, z) });
            }

            // Low slabs and rubble on the quarry floor.
            for (int i = 0; i < 18; i++)
            {
                float x = R(-6f, 6f), z = R(2f, 12f);
                if (Mathf.Abs(x) < 1.6f && z < 7f) continue;
                Build.Shape("Rubble", Meshes.Rock(i), stone, root, new Vector3(x, 0.15f, z), new Vector3(R(0.3f, 1.2f), R(0.2f, 0.5f), R(0.3f, 1.2f)),
                    Quaternion.Euler(0, R(0, 360), 0), true);
            }

            // Floodlight masts: three-head sodium lamp banks throwing long shafts down into the quarry toward the player.
            for (int i = 0; i < 3; i++)
            {
                Vector3 p = new Vector3(-7f + i * 7f, 0, 17f + i % 2 * 3f);
                Vector3 target = new Vector3(p.x * 0.35f, 0f, 7f);
                Vector3 lamp = Fixtures.Floodlight(root, p, target, Sodium);
                Vector3 aim = target - lamp;
                Shaft(lamp, aim, aim.magnitude * 0.95f, 2.6f, Sodium, 0.3f, 0.22f);
                PointLight("Flood", lamp + aim.normalized * 4f, Sodium, 16f, 1.7f);
            }
            KeyLight(new Color(0.58f, 0.70f, 1f), 0.85f, new Vector3(40, 28, 0));

            // Floating ring of rocks with a yellow fracture core, as in the concept art.
            ring = new GameObject("RockRing").transform;
            ring.SetParent(root, false);
            ring.localPosition = new Vector3(3.2f, 5.2f, 13f);
            for (int i = 0; i < 14; i++)
            {
                float a = i / 14f * Mathf.PI * 2f;
                Build.Shape("RingRock", Meshes.Rock(i), i % 2 == 0 ? ringStone : stoneB, ring, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * 2.1f,
                    new Vector3(0.5f, 0.9f, 0.4f) * R(0.7f, 1.3f), Quaternion.Euler(0, 0, a * Mathf.Rad2Deg + 90));
            }
            var ringGlow = Build.Particles("RingGlow", ring, Palette.Yellow * 0.6f, 0.35f, 0.05f, 2f, 30f, 2f, true);
            var rs = ringGlow.shape;
            rs.shapeType = ParticleSystemShapeType.Circle;
            ringGlow.Play();
            PointLight("RingCore", ring.localPosition, Palette.Yellow, 13f, 1.8f);

            // Cable car: trolley on the cable, hanger arm, cabin with lit windows and a headlamp, crawling across.
            var cable = Build.Line("Cable", root, new Color(0.55f, 0.6f, 0.7f) * 0.35f, 0.012f);
            cable.useWorldSpace = false;
            cable.SetPositions(new[] { new Vector3(-12f, 9f, 15f), new Vector3(12f, 8f, 11f) });
            car = new GameObject("CableCar").transform;
            car.SetParent(root, false);
            car.localPosition = new Vector3(0, 8.2f, 13f);
            car.localRotation = Quaternion.LookRotation(new Vector3(24f, -1f, -4f).normalized);
            var carSteel = Mats.Lit(new Color(0.2f, 0.21f, 0.23f), Color.black, 0.5f);
            var carTrim = Mats.Lit(new Color(0.4f, 0.41f, 0.43f), Color.black, 0.6f);
            var windows = Mats.Glow(new Color(1f, 0.86f, 0.62f) * 0.85f);
            Build.Box("Trolley", carSteel, car, new Vector3(0, 0.62f, 0), new Vector3(0.12f, 0.1f, 0.42f));
            Build.Shape("WheelF", Meshes.Cylinder, carTrim, car, new Vector3(0, 0.68f, 0.14f), new Vector3(0.1f, 0.02f, 0.1f), Quaternion.Euler(0, 0, 90));
            Build.Shape("WheelB", Meshes.Cylinder, carTrim, car, new Vector3(0, 0.68f, -0.14f), new Vector3(0.1f, 0.02f, 0.1f), Quaternion.Euler(0, 0, 90));
            Build.Shape("Hanger", Meshes.Cylinder, carTrim, car, new Vector3(0, 0.42f, 0), new Vector3(0.035f, 0.2f, 0.035f));
            Build.Box("Roof", carTrim, car, new Vector3(0, 0.22f, 0), new Vector3(0.5f, 0.05f, 0.95f));
            Build.Box("Cabin", carSteel, car, Vector3.zero, new Vector3(0.46f, 0.42f, 0.9f));
            Build.Box("Skirt", carTrim, car, new Vector3(0, -0.22f, 0), new Vector3(0.48f, 0.04f, 0.92f));
            for (int w = 0; w < 3; w++)
            {
                float z = -0.28f + w * 0.28f;
                Build.Box("WinL", windows, car, new Vector3(-0.235f, 0.04f, z), new Vector3(0.01f, 0.16f, 0.2f));
                Build.Box("WinR", windows, car, new Vector3(0.235f, 0.04f, z), new Vector3(0.01f, 0.16f, 0.2f));
            }
            Fixtures.Flare("CarLamp", car, new Vector3(0, -0.05f, 0.47f), new Color(1f, 0.9f, 0.7f) * 0.8f, 0.9f);

            // Mist: wide, low and slow.
            mist = Build.Particles("Mist", root, new Color(0.25f, 0.5f, 0.8f, 0.18f), 2.5f, 0.08f, 9f, 18f, 1f, true);
            mist.transform.localPosition = new Vector3(0, 0.4f, 9f);
            var ms = mist.shape;
            ms.shapeType = ParticleSystemShapeType.Box;
            ms.scale = new Vector3(18f, 0.6f, 16f);
            var mm = mist.main;
            mm.startSize = new ParticleSystem.MinMaxCurve(1.5f, 3.5f);
            mm.maxParticles = 250;
            mist.Play();
        }

        // ---------------------------------------------------------------- collapse
        public void Collapse() { collapseT = 0f; Sfx.Play(Sound.Rumble, Arena.W(0, 2, 6), 1f); }

        void Update()
        {
            float dt = Time.deltaTime;
            if (revealT >= 0f)
            {
                revealT += dt;
                // Cracks grow, then the wall shatters at 2.2 s.
                for (int i = 0; i < cracks.Count; i++)
                {
                    var c = cracks[i];
                    if (c == null) continue;
                    float k = Mathf.Clamp01((revealT - i * 0.15f) / 1.2f);
                    c.enabled = k > 0;
                    c.widthMultiplier = (0.006f + k * 0.02f) * (0.85f + 0.3f * Mathf.PerlinNoise(Time.time * 9f, i));
                }
                if (cracks.Count > 0 && revealT > 2.2f) Shatter();
                foreach (var c in columns)
                {
                    float k = Mathf.SmoothStep(0, 1, Mathf.Clamp01((revealT - 2.2f - c.delay) / 2.2f));
                    c.t.localPosition = new Vector3(c.home.x, Mathf.Lerp(-c.height * 0.5f - 0.1f, c.home.y, k), c.home.z);
                }
                if (revealT > 7f) revealT = -2f;
            }

            if (ring != null) ring.Rotate(0, 0, 9f * dt, Space.Self);
            if (car != null)
            {
                float k = Mathf.PingPong(Time.time * 0.02f, 1f);
                car.localPosition = Vector3.Lerp(new Vector3(-12f, 8.7f, 15f), new Vector3(12f, 7.7f, 11f), k);
            }

            if (collapseT >= 0f)
            {
                collapseT += dt;
                foreach (var c in columns)
                {
                    c.tilt = Mathf.Min(c.tilt + dt * (c.home.z < 9f ? 4f : 2f), c.home.x > 0 ? 18f : -18f);
                    c.t.localRotation = Quaternion.Euler(c.tilt * 0.3f, c.yaw, c.tilt);
                    c.t.localPosition = c.home + Random.insideUnitSphere * 0.03f + Vector3.down * collapseT * 0.08f;
                }
                if (Random.value < dt * 4f)
                {
                    var rock = Throwable.Create(Arena.W(Random.Range(-4f, 4f), 7f, Random.Range(3f, 9f)), Random.Range(0.2f, 0.45f));
                    Destroy(rock.gameObject, 6f);
                }
            }
        }
    }

    /// <summary>Flickers a line brighter for a moment, then fades it out and removes it.</summary>
    public class LineBurnout : MonoBehaviour
    {
        public float duration = 4f;
        LineRenderer lr;
        Color c0, c1;
        float t, w0;
        void Start() { lr = GetComponent<LineRenderer>(); c0 = lr.startColor; c1 = lr.endColor; w0 = lr.widthMultiplier; }
        void Update()
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / duration);
            float flicker = 0.75f + 0.25f * Mathf.PerlinNoise(Time.time * 14f, 0.3f);
            float a = (1f - k * k) * flicker * (t < 0.25f ? 1.6f : 1f);
            lr.startColor = new Color(c0.r, c0.g, c0.b, c0.a * a);
            lr.endColor = new Color(c1.r, c1.g, c1.b, c1.a * a);
            lr.widthMultiplier = w0 * (1f + k * 0.8f);
            if (k >= 1f) Destroy(gameObject);
        }
    }

    /// <summary>Colossal black stone hand that pushes out of the quarry wall during the collapse.</summary>
    public class StoneHand : MonoBehaviour
    {
        Transform[] fingers;
        float t;
        Vector3 from, to;

        public static StoneHand Spawn(Transform parent)
        {
            var go = new GameObject("StoneHand");
            go.transform.SetParent(parent, false);
            var h = go.AddComponent<StoneHand>();
            // Colossal hand of cracked basalt; the fault light runs through its real cracks.
            var stone = Mats.Stone(Palette.Stone * 0.8f, Palette.Blue * 0.02f, Surface.Cliff, 0.18f, Palette.Blue * 0.12f, 0f, Palette.Yellow * 1.8f);
            Build.Shape("Palm", Meshes.Rock(2), stone, go.transform, Vector3.zero, new Vector3(2.4f, 2.6f, 0.8f));
            Build.Shape("Wrist", Meshes.Rock(5), stone, go.transform, new Vector3(0, -2.2f, 0.4f), new Vector3(1.8f, 2.2f, 1.0f));
            h.fingers = new Transform[5];
            for (int i = 0; i < 5; i++)
            {
                bool thumb = i == 4;
                var piv = new GameObject("Finger" + i).transform;
                piv.SetParent(go.transform, false);
                piv.localPosition = thumb ? new Vector3(1.3f, -0.4f, 0) : new Vector3(-0.9f + i * 0.6f, 1.3f, 0);
                piv.localRotation = thumb ? Quaternion.Euler(0, 0, -50) : Quaternion.identity;
                for (int s = 0; s < 3; s++)
                    Build.Shape("Seg", Meshes.Rock(i * 3 + s), stone, piv, new Vector3(0, 0.45f + s * 0.75f, 0), new Vector3(0.45f, 0.7f, 0.45f));
                h.fingers[i] = piv;
            }
            h.from = new Vector3(0, 10f, 16f);
            h.to = new Vector3(0, 4.2f, 6.5f);
            go.transform.localPosition = h.from;
            go.transform.localRotation = Quaternion.Euler(35, 180, 0);
            return h;
        }

        void Update()
        {
            t += Time.deltaTime;
            float k = Mathf.SmoothStep(0, 1, Mathf.Clamp01(t / 6f));
            transform.localPosition = Vector3.Lerp(from, to, k) + Random.insideUnitSphere * 0.02f;
            float curl = Mathf.Lerp(0, 55, Mathf.Clamp01((t - 3f) / 5f));
            for (int i = 0; i < 4; i++) fingers[i].localRotation = Quaternion.Euler(-curl, 0, 0);
        }
    }

    /// <summary>Two walls closing the escape passage. The player holds both palms out to force them apart.</summary>
    public class Passage : MonoBehaviour
    {
        public float Progress { get; private set; }
        public bool Holding { get; private set; }
        Transform left, right, shaft, flare;
        float gap = 1.3f;
        LineRenderer lightBeam;
        Material shaftMat;
        AudioSource grind;

        public static Passage Spawn(Transform parent)
        {
            var go = new GameObject("Passage");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0, 0, 2.6f);
            var p = go.AddComponent<Passage>();
            // Closing walls: their cracks blaze yellow under the strain (replaces the glowing edge bars).
            var stone = Mats.FaultVeins(Palette.StoneLight, Palette.Yellow * 1.6f, Surface.Cliff, Palette.Blue * 0.03f, Palette.Yellow * 0.12f, 0.5f);
            p.left = Build.Box("WallL", stone, go.transform, Vector3.zero, new Vector3(2.4f, 3.2f, 0.5f), true).transform;
            p.right = Build.Box("WallR", stone, go.transform, Vector3.zero, new Vector3(2.4f, 3.2f, 0.5f), true).transform;
            // Light from beyond: a bright slit in the gap, a shaft pouring through it toward the player, dust in it.
            p.lightBeam = Build.Line("ExitLight", go.transform, Palette.White, 0.05f);
            p.lightBeam.useWorldSpace = false;
            p.lightBeam.SetPositions(new[] { new Vector3(0, 0, 0.4f), new Vector3(0, 3f, 0.4f) });
            var sh = Build.Shaft("ExitShaft", go.transform, new Vector3(0, 1.5f, 0.45f), Vector3.back, 2.6f, 1.2f, Palette.White, 0.3f, 0.6f);
            p.shaft = sh.transform;
            p.shaftMat = new Material(sh.GetComponent<MeshRenderer>().sharedMaterial);
            sh.GetComponent<MeshRenderer>().sharedMaterial = p.shaftMat;
            p.flare = Fixtures.Flare("ExitFlare", go.transform, new Vector3(0, 1.5f, 0.5f), Palette.White * 0.6f, 1.2f).transform;
            Build.Motes("ExitMotes", go.transform, new Vector3(0, 1.5f, -0.6f), new Vector3(0.6f, 2.4f, 1.6f), Palette.White * 0.5f, 10f);
            p.grind = Sfx.Loop("rumble", go.transform, 0f);
            return p;
        }

        void OnDestroy() { if (shaftMat != null) Destroy(shaftMat); }

        void Update()
        {
            float dt = Time.deltaTime;
            Holding = PowerSet.BothPalmsHeld;
            if (Holding) { gap = Mathf.Min(1.4f, gap + dt * 0.6f); Progress = Mathf.Min(1f, Progress + dt / 8f); }
            else { gap = Mathf.Max(0.12f, gap - dt * 0.25f); Progress = Mathf.Max(0f, Progress - dt / 20f); }
            float shake = Holding ? 0.015f : 0.005f;
            left.localPosition = new Vector3(-(gap * 0.5f + 1.2f), 1.6f, 0) + Random.insideUnitSphere * shake;
            right.localPosition = new Vector3(gap * 0.5f + 1.2f, 1.6f, 0) + Random.insideUnitSphere * shake;
            lightBeam.widthMultiplier = Mathf.Max(0.03f, gap * 0.5f);
            Color c = Color.Lerp(Palette.Blue, Palette.White, Progress) * (0.4f + Progress * 0.8f);
            lightBeam.startColor = lightBeam.endColor = c;
            // The shaft widens with the gap and burns brighter as the way opens.
            // (the cone points along -Z: local X is the width across the gap, local Z the height of the slit)
            if (shaft) shaft.localScale = new Vector3(Mathf.Max(0.1f, gap) * 1.4f, 2.6f + Progress * 1.5f, 2.8f);
            if (shaftMat) { shaftMat.SetColor("_Color", Color.Lerp(Palette.Blue, Palette.White, Progress)); shaftMat.SetFloat("_Intensity", 0.15f + Progress * 0.55f); }
            if (flare) flare.localScale = Vector3.one * (0.6f + gap * 0.6f + Progress * 0.8f);
            if (grind)
            {
                grind.volume = Mathf.MoveTowards(grind.volume, Holding ? 0.55f : 0.2f, dt * 2f);
                grind.pitch = Holding ? 0.75f + Progress * 0.2f : 0.6f;
            }
            if (Holding && Random.value < dt * 6f)
                Impact.Dust(transform.TransformPoint(new Vector3(Random.Range(-0.3f, 0.3f), Random.Range(0.3f, 2.8f), 0)), 0.3f);
        }
    }
}
