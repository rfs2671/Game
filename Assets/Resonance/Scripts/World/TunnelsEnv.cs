using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Level 1: an abandoned survey facility. A corridor running forward from the room, built from real parts:
    /// I-beam arch sets with base plates and knee braces, flanged pipe runs on strap brackets, a ladder cable tray
    /// with sagging cables, a narrow-gauge track, survey cabinets, a generator with a turning fan, a broken transformer
    /// spitting sparks, caged bulkhead lamps with shafts and floor light pools, emergency beacons, the gravity anomaly
    /// (floating debris round a pulsing core) and the reactor hall's end wall. Static parts are merged per 3 m bay so the
    /// whole tunnel is a few dozen draw calls.
    /// </summary>
    public class Tunnels : Env
    {
        protected override string AmbienceClip => "amb_tunnel";
        protected override AudioReverbPreset ReverbPreset => AudioReverbPreset.SewerPipe;
        public readonly List<Light> stripLights = new List<Light>();
        public readonly List<MeshRenderer> stripRenderers = new List<MeshRenderer>();
        public readonly List<TunnelLamp> lamps = new List<TunnelLamp>();
        readonly List<GameObject> beacons = new List<GameObject>();

        public const float DarkStart = 8f, DarkEnd = 13.5f, GravityStart = 14f, ReactorStart = 21f, Length = 30f;

        /// <summary>The lamp hanging loose in the dark section (sputters to reveal what's there).</summary>
        public TunnelLamp hangingLamp;
        /// <summary>Generator fan (spins up when the panel restores power).</summary>
        public Spinner generatorFan;
        /// <summary>The anomaly core in the gravity room.</summary>
        public AnomalyCore anomaly;
        /// <summary>Shutter between the gravity room and the reactor hall, and its control-box lamp.</summary>
        public Transform shutter;
        public MeshRenderer shutterLamp;
        public bool ShutterOpen { get; private set; }

        float power = 1f;
        bool dark;

        // Enclosed rock: cold and close, the lamps do most of the work. Lifted enough that the rock still reads on the
        // additive glasses while the mains are down (near-black simply vanishes into the room).
        protected override Color AmbSky => new Color(0.19f, 0.23f, 0.31f);
        protected override Color AmbEquator => new Color(0.17f, 0.185f, 0.215f);
        protected override Color AmbGround => new Color(0.085f, 0.085f, 0.095f);
        protected override float FogDensity => 0.05f;

        MeshBatch[] bays;
        MeshBatch Bay(float z) => bays[Mathf.Clamp(Mathf.FloorToInt((z - 0.5f) / 3f), 0, bays.Length - 1)];
        void Add(Mesh m, Material mat, Vector3 p, Vector3 s, Quaternion? r = null) => Bay(p.z).Add(m, mat, p, r ?? Quaternion.identity, s);
        void Add(Mesh m, Material mat, Vector3 p, Quaternion? r = null) => Bay(p.z).Add(m, mat, p, r ?? Quaternion.identity, Vector3.one);
        static Mesh Bev(float x, float y, float z, float b = 0.01f) => TunnelKit.Bevel(new Vector3(x, y, z), b);
        static Mesh Box => TunnelKit.Cube;

        void ColliderBox(string name, Vector3 pos, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = pos;
            go.AddComponent<BoxCollider>().size = size;
        }

        protected override void BuildEnv()
        {
            var rock = Mats.Stone(new Color(0.22f, 0.23f, 0.26f), Palette.Blue * 0.015f, Surface.Cliff);
            // Inside the anomaly the rock's own cracks carry a cold violet charge.
            var rockCharged = Mats.Stone(new Color(0.22f, 0.23f, 0.27f), Palette.Blue * 0.02f, Surface.Cliff, 0.18f,
                new Color(0.45f, 0.55f, 1f) * 0.18f, 0f, new Color(0.5f, 0.6f, 1f) * 0.9f);
            var conc = Mats.Stone(new Color(0.26f, 0.26f, 0.27f), Color.black, Surface.Floor, 0.3f);
            KeyLight(new Color(0.55f, 0.65f, 0.85f), 0.35f, new Vector3(72, 15, 0));
            var rng = new System.Random(11);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);

            bays = new MeshBatch[11];
            for (int k = 0; k < bays.Length; k++) bays[k] = new MeshBatch("Bay" + k, root, new Vector3(0, 0, 2f + k * 3f));

            Build.Box("Floor", conc, root, new Vector3(0, -0.02f, Length * 0.5f + 1.2f), new Vector3(4.4f, 0.04f, Length), true);
            ColliderBox("WallColL", new Vector3(-2.65f, 1.7f, Length * 0.5f + 1.2f), new Vector3(0.6f, 3.6f, Length));
            ColliderBox("WallColR", new Vector3(2.65f, 1.7f, Length * 0.5f + 1.2f), new Vector3(0.6f, 3.6f, Length));
            ColliderBox("RoofCol", new Vector3(0, 3.75f, Length * 0.5f + 1.2f), new Vector3(4.6f, 0.4f, Length));

            // ---- rock walls and roof (scanned boulders, merged per bay)
            for (int i = 0; i < 80; i++)
            {
                float z = R(1.4f, Length); float side = rng.NextDouble() < 0.5 ? -1 : 1;
                var p = new Vector3(side * R(2.35f, 2.8f), R(0.1f, 3.2f), z);
                Add(Meshes.Rock(i), z > GravityStart && z < ReactorStart ? rockCharged : rock, p, Vector3.one * R(0.7f, 1.3f),
                    Quaternion.Euler(R(0, 360), R(0, 360), R(0, 360)));
            }
            for (int i = 0; i < 40; i++)
            {
                var p = new Vector3(R(-2.1f, 2.1f), R(3.4f, 3.8f), R(1.4f, Length));
                Add(Meshes.Rock(i + 40), rock, p, Vector3.one * R(0.8f, 1.5f), Quaternion.Euler(R(0, 360), R(0, 360), R(0, 360)));
            }
            // floor rubble along the walls
            for (int i = 0; i < 34; i++)
            {
                float side = i % 2 == 0 ? -1 : 1;
                var p = new Vector3(side * R(1.35f, 2.05f), 0.03f, R(1.6f, Length));
                float s = R(0.07f, 0.24f);
                Add(Meshes.Rock(i + 3), rock, p + Vector3.up * s * 0.3f, new Vector3(s, s * 0.7f, s), Quaternion.Euler(R(0, 30), R(0, 360), R(0, 30)));
            }

            BuildTrack();
            for (int k = 0; k < 10; k++) Rib(2f + k * 3f, k % 3 == 1);
            BuildPipes();
            BuildTray();
            BuildMachines();
            BuildLamps();
            BuildGravityRoom(rockCharged);
            BuildShutter();
            BuildReactorHall();

            var haze = Build.Particles("Haze", root, new Color(0.35f, 0.6f, 0.9f, 0.1f), 1.6f, 0.03f, 8f, 9f, 1f, true);
            haze.transform.localPosition = new Vector3(0, 1.2f, Length * 0.5f);
            var hs = haze.shape; hs.shapeType = ParticleSystemShapeType.Box; hs.scale = new Vector3(3.6f, 2f, Length);
            var hm = haze.main; hm.maxParticles = 90;
            haze.Play();

            foreach (var b in bays) b.Finish();
        }

        // ---------------------------------------------------------------- structure
        void Rib(float z, bool rusty)
        {
            var post = rusty ? TunnelKit.Rust : TunnelKit.SteelWorn;
            var dark = TunnelKit.SteelDark;
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * 1.95f;
                Add(Bev(0.03f, 3.1f, 0.24f, 0.008f), post, new Vector3(x - s * 0.1f, 1.57f, z));
                Add(Bev(0.03f, 3.1f, 0.24f, 0.008f), post, new Vector3(x + s * 0.1f, 1.57f, z));
                Add(Box, post, new Vector3(x, 1.57f, z), new Vector3(0.2f, 3.1f, 0.03f));
                Add(Bev(0.44f, 0.035f, 0.42f, 0.01f), dark, new Vector3(x, 0.018f, z));
                for (int b = 0; b < 4; b++)
                    Add(TunnelKit.Cyl(6), TunnelKit.Steel, new Vector3(x + (b < 2 ? -0.16f : 0.16f), 0.045f, z + (b % 2 == 0 ? -0.15f : 0.15f)), new Vector3(0.04f, 0.025f, 0.04f));
                // faded safety band on the inner flange
                Add(Bev(0.036f, 0.32f, 0.25f, 0.006f), TunnelKit.Paint, new Vector3(x - s * 0.1f, 0.55f, z));
                // knee brace into the crown beam
                Vector3 a = new Vector3(x - s * 0.12f, 2.72f, z), e = new Vector3(s * 1.45f, 3.12f, z);
                Add(Box, post, (a + e) * 0.5f, new Vector3((e - a).magnitude, 0.07f, 0.05f), Quaternion.FromToRotation(Vector3.right, e - a));
                Add(Bev(0.05f, 0.36f, 0.3f, 0.01f), dark, new Vector3(x - s * 0.13f, 3.12f, z));
                ColliderBox("RibCol", new Vector3(x, 1.6f, z), new Vector3(0.22f, 3.2f, 0.28f));
            }
            Add(Bev(4.1f, 0.03f, 0.24f, 0.008f), post, new Vector3(0, 3.13f, z));
            Add(Box, post, new Vector3(0, 3.25f, z), new Vector3(4.1f, 0.2f, 0.03f));
            Add(Bev(4.1f, 0.03f, 0.24f, 0.008f), post, new Vector3(0, 3.37f, z));
        }

        void BuildTrack()
        {
            var sleeper = Mats.Lit(new Color(0.2f, 0.16f, 0.12f), Color.black, 0.15f);
            for (float z = 1.5f; z < Length + 1f; z += 0.62f)
                Add(Bev(1.35f, 0.07f, 0.17f, 0.012f), sleeper, new Vector3(0, 0.035f, z), Quaternion.Euler(0, (z * 37f) % 4f - 2f, 0));
            for (int k = 0; k < 10; k++)
            {
                float z0 = Mathf.Max(1.3f, 0.5f + 3f * k), z1 = 3.5f + 3f * k;
                for (int s = -1; s <= 1; s += 2)
                {
                    Add(Box, TunnelKit.Steel, new Vector3(s * 0.5f, 0.095f, (z0 + z1) * 0.5f), new Vector3(0.035f, 0.05f, z1 - z0));
                    Add(Box, TunnelKit.SteelDark, new Vector3(s * 0.5f, 0.077f, (z0 + z1) * 0.5f), new Vector3(0.07f, 0.014f, z1 - z0));
                }
            }
        }

        void Pipe(float x, float y, float r, Material m, float zFrom, float zTo)
        {
            for (int k = 0; k < 10; k++)
            {
                float z0 = Mathf.Max(zFrom, 0.5f + 3f * k), z1 = Mathf.Min(zTo, 3.5f + 3f * k);
                if (z1 - z0 < 0.05f) continue;
                Add(TunnelKit.Cyl(12, false), m, new Vector3(x, y, (z0 + z1) * 0.5f), new Vector3(r * 2f, z1 - z0, r * 2f), Quaternion.Euler(90, 0, 0));
                // bolted flange at each joint, strap bracket at each arch
                Add(TunnelKit.Cyl(12), TunnelKit.SteelDark, new Vector3(x, y, z1), new Vector3(r * 2.7f, 0.05f, r * 2.7f), Quaternion.Euler(90, 0, 0));
                float zr = 2f + 3f * k;
                if (zr > z0 && zr < z1)
                {
                    Add(TunnelKit.Ring(r + 0.012f, 0.012f, 16, 4), TunnelKit.SteelDark, new Vector3(x, y, zr + 0.35f));
                    float wallX = Mathf.Sign(x) * 2.2f;
                    Add(Box, TunnelKit.SteelDark, new Vector3((x + wallX) * 0.5f, y - r - 0.01f, zr + 0.35f), new Vector3(Mathf.Abs(wallX - x), 0.035f, 0.05f));
                }
            }
        }

        void BuildPipes()
        {
            Pipe(-1.75f, 0.6f, 0.12f, TunnelKit.Steel, 1.2f, Length + 1.2f);
            Pipe(-1.78f, 0.95f, 0.075f, TunnelKit.PaintBlue, 1.2f, Length + 1.2f);
            Pipe(-1.72f, 2.6f, 0.18f, TunnelKit.Rust, 1.2f, Length + 1.2f);
            Pipe(1.75f, 0.6f, 0.12f, TunnelKit.Steel, 1.2f, Length + 1.2f);
            Pipe(1.72f, 2.6f, 0.18f, TunnelKit.Rust, 1.2f, Length + 1.2f);

            // valve wheels and a pressure gauge
            foreach (var (p, side) in new[] { (new Vector3(-1.62f, 0.95f, 4.1f), -1f), (new Vector3(1.55f, 0.6f, 17.2f), 1f) })
            {
                var rot = Quaternion.Euler(0, 90, 0);
                Add(TunnelKit.Cyl(8), TunnelKit.SteelDark, p + new Vector3(-side * 0.06f, 0, 0), new Vector3(0.03f, 0.12f, 0.03f), Quaternion.Euler(0, 0, 90));
                Add(TunnelKit.Ring(0.11f, 0.012f, 20, 6), TunnelKit.Paint, p + new Vector3(-side * 0.13f, 0, 0), rot);
                for (int i = 0; i < 3; i++)
                    Add(Box, TunnelKit.Paint, p + new Vector3(-side * 0.13f, 0, 0), new Vector3(0.012f, 0.2f, 0.012f), rot * Quaternion.Euler(0, 0, i * 60f));
            }
            // riser with gauge by the gate
            Add(TunnelKit.Cyl(10, false), TunnelKit.Steel, new Vector3(-1.75f, 1.6f, 6.0f), new Vector3(0.1f, 2.0f, 0.1f));
            Add(TunnelKit.Cyl(14), TunnelKit.SteelDark, new Vector3(-1.66f, 1.45f, 6.0f), new Vector3(0.16f, 0.04f, 0.16f), Quaternion.Euler(0, 0, 90));
            var dial = TunnelKit.Part("GaugeDial", TunnelKit.Cyl(14), TunnelKit.Lens(new Color(0.9f, 0.85f, 0.6f)), root, new Vector3(-1.635f, 1.45f, 6.0f),
                Quaternion.Euler(0, 0, 90), new Vector3(0.13f, 0.01f, 0.13f));
            TunnelKit.Emit(dial, new Color(0.5f, 0.45f, 0.3f) * 0.4f);
            // Swing captures its rest pose in Start, so it lives below a holder (the fold animates the holder).
            var needleMount = new GameObject("GaugeNeedleMount").transform;
            needleMount.SetParent(root, false);
            needleMount.localPosition = new Vector3(-1.628f, 1.45f, 6.0f);
            var needlePivot = new GameObject("Pivot").transform;
            needlePivot.SetParent(needleMount, false);
            needlePivot.localRotation = Quaternion.Euler(-35, 0, 0);
            TunnelKit.Part("GaugeNeedle", Box, Mats.Glow(Palette.Red * 0.9f), needlePivot, new Vector3(0, 0.022f, 0), null, new Vector3(0.004f, 0.045f, 0.006f));
            needlePivot.gameObject.AddComponent<Swing>().amplitude = 6f;

            // leaks: one hissing by the start, one in the dark
            SteamVent.Create(root, new Vector3(-1.6f, 2.45f, 3.3f), new Vector3(0.6f, -0.3f, 0.2f), new Color(0.55f, 0.7f, 0.85f, 0.16f));
            SteamVent.Create(root, new Vector3(1.58f, 0.68f, 12.6f), new Vector3(-0.7f, 0.5f, 0f), new Color(0.45f, 0.6f, 0.8f, 0.12f), 0.8f);
        }

        void BuildTray()
        {
            var cable = Mats.Lit(new Color(0.12f, 0.12f, 0.13f), Color.black, 0.45f);
            var hv = Mats.Lit(new Color(0.48f, 0.2f, 0.06f), Color.black, 0.4f);
            for (int k = 0; k < 10; k++)
            {
                float z0 = Mathf.Max(1.2f, 0.5f + 3f * k), z1 = 3.5f + 3f * k, zc = (z0 + z1) * 0.5f;
                Add(Box, TunnelKit.SteelWorn, new Vector3(1.4f, 2.03f, zc), new Vector3(0.02f, 0.07f, z1 - z0));
                Add(Box, TunnelKit.SteelWorn, new Vector3(1.7f, 2.03f, zc), new Vector3(0.02f, 0.07f, z1 - z0));
                for (float z = z0 + 0.15f; z < z1; z += 0.3f)
                    Add(Box, TunnelKit.SteelDark, new Vector3(1.55f, 2.0f, z), new Vector3(0.3f, 0.012f, 0.025f));
                Add(Box, TunnelKit.SteelDark, new Vector3(1.95f, 1.97f, 2f + 3f * k + 0.4f), new Vector3(0.5f, 0.04f, 0.05f));
                for (int c = 0; c < 3; c++)
                {
                    var pts = new List<Vector3>();
                    for (float z = z0; z <= z1 + 0.01f; z += 0.5f)
                        pts.Add(new Vector3(1.47f + c * 0.08f + Mathf.Sin(z * 1.7f + c) * 0.012f, 2.025f + c % 2 * 0.012f, Mathf.Min(z, z1)));
                    if (pts.Count >= 2) Bay(zc).Add(TunnelKit.Tube(pts, c == 1 ? 0.022f : 0.017f, 6), c == 1 ? hv : cable, Vector3.zero, Quaternion.identity, Vector3.one);
                }
                // sagging feeds along the left crown
                for (int c = 0; c < 2; c++)
                {
                    float zr = 2f + 3f * k;
                    if (zr + 3f > Length + 1f) break;
                    var pts = TunnelKit.Sag(new Vector3(-1.55f - c * 0.07f, 3.02f, zr), new Vector3(-1.55f - c * 0.07f, 3.02f, zr + 3f), 0.12f + c * 0.06f, 8);
                    Bay(zr + 1.5f).Add(TunnelKit.Tube(pts, 0.016f, 5), cable, Vector3.zero, Quaternion.identity, Vector3.one);
                }
            }
        }

        void BuildMachines()
        {
            var steel = TunnelKit.Steel; var dark = TunnelKit.SteelDark;
            // --- survey cabinet (left, z 5.5): door seams, vents, a live oscilloscope, blinking status LEDs
            Vector3 cab = new Vector3(-1.32f, 0.72f, 5.5f);
            Add(Bev(0.78f, 1.3f, 1.25f, 0.025f), TunnelKit.PaintBlue, cab);
            for (int f = 0; f < 4; f++) Add(Box, dark, cab + new Vector3(f < 2 ? -0.3f : 0.3f, -0.69f, f % 2 == 0 ? -0.5f : 0.5f), new Vector3(0.08f, 0.08f, 0.08f));
            Add(Box, dark, cab + new Vector3(0.392f, 0.0f, 0.0f), new Vector3(0.006f, 1.2f, 0.012f));          // door seam
            for (int v = 0; v < 6; v++) Add(Box, dark, cab + new Vector3(0.392f, -0.42f + v * 0.045f, 0.32f), new Vector3(0.006f, 0.018f, 0.42f));
            Add(Bev(0.05f, 0.4f, 0.6f, 0.012f), dark, cab + new Vector3(0.4f, 0.2f, -0.28f));                  // screen bezel
            var screen = TunnelKit.Part("CabScreen", Box, TunnelKit.Lens(new Color(0.25f, 0.6f, 0.8f)), root, cab + new Vector3(0.425f, 0.2f, -0.28f), null, new Vector3(0.006f, 0.32f, 0.5f));
            TunnelKit.Emit(screen, new Color(0.08f, 0.25f, 0.35f));
            var wave = ScreenWave.Create(root, cab + new Vector3(0.432f, 0.2f, -0.28f), Quaternion.Euler(0, 90, 0), 0.44f, 0.24f, new Color(0.45f, 0.95f, 1f));
            wave.amp = 0.5f; wave.speed = 3f;
            for (int i = 0; i < 3; i++)
            {
                var led = TunnelKit.Glow("CabLed", root, cab + new Vector3(0.41f, 0.5f, 0.1f + i * 0.09f), i == 2 ? Palette.Red : new Color(0.4f, 0.9f, 1f), 0.09f);
                var b = led.gameObject.AddComponent<Blinker>();
                b.r = led; b.additive = true; b.color = (i == 2 ? Palette.Red : new Color(0.4f, 0.9f, 1f)) * 0.8f; b.period = 0.9f + i * 0.55f; b.phase = i * 0.3f; b.duty = 0.3f;
            }
            Bay(cab.z).Add(TunnelKit.Tube(TunnelKit.Sag(cab + new Vector3(0.1f, 0.65f, 0.3f), new Vector3(-1.6f, 3.0f, 5.9f), 0.2f, 8), 0.025f, 6), TunnelKit.Rubber, Vector3.zero, Quaternion.identity, Vector3.one);

            // --- generator (right, z 4.4): the second core rests on top; its fan turns once power returns
            Vector3 gen = new Vector3(1.48f, 0.56f, 4.4f);
            Add(Bev(0.72f, 1.08f, 1.05f, 0.03f), TunnelKit.Paint, gen);
            // Solid: without it the core that rests on top fell straight through and hid inside the casing.
            ColliderBox("GeneratorCol", gen + new Vector3(0, 0.03f, 0), new Vector3(0.8f, 1.14f, 1.12f));
            Add(Bev(0.8f, 0.06f, 1.12f, 0.015f), dark, gen + new Vector3(0, 0.56f, 0));
            for (int f = 0; f < 8; f++) Add(Box, dark, gen + new Vector3(-0.37f, -0.3f + f * 0.08f, 0.3f), new Vector3(0.03f, 0.025f, 0.36f));
            Add(TunnelKit.Ring(0.21f, 0.018f, 24, 6), dark, gen + new Vector3(-0.37f, 0.12f, -0.2f), Quaternion.Euler(0, 90, 0));
            var fan = new GameObject("GenFan").transform;
            fan.SetParent(root, false);
            fan.localPosition = gen + new Vector3(-0.35f, 0.12f, -0.2f);
            fan.localRotation = Quaternion.Euler(0, 90, 0);
            for (int i = 0; i < 5; i++)
                TunnelKit.Part("Blade", Bev(0.07f, 0.19f, 0.012f, 0.004f), TunnelKit.SteelWorn, fan, Quaternion.Euler(0, 0, i * 72f) * new Vector3(0, 0.1f, 0),
                    Quaternion.Euler(0, 0, i * 72f) * Quaternion.Euler(0, 25f, 0));
            TunnelKit.Part("Hub", TunnelKit.Cyl(10), dark, fan, Vector3.zero, Quaternion.Euler(90, 0, 0), new Vector3(0.06f, 0.03f, 0.06f));
            MeshBatch.Freeze(fan);
            generatorFan = fan.gameObject.AddComponent<Spinner>();
            generatorFan.axis = Vector3.forward; generatorFan.target = 25f; generatorFan.speed = 25f; generatorFan.accel = 200f;
            for (int g = 0; g < 4; g++) Add(Box, dark, gen + new Vector3(-0.385f, 0.12f, -0.2f), new Vector3(0.01f, 0.4f, 0.012f), Quaternion.Euler(g * 45f, 0, 0));

            // --- broken transformer in the dark (right, z 10.4)
            Vector3 tr = new Vector3(1.6f, 0.72f, 10.4f);
            Add(Bev(0.62f, 1.44f, 0.86f, 0.03f), TunnelKit.SteelWorn, tr);
            for (int f = 0; f < 7; f++) Add(Box, dark, tr + new Vector3(-0.33f, 0, -0.33f + f * 0.11f), new Vector3(0.05f, 1.2f, 0.02f));
            var ceramic = Mats.Lit(new Color(0.62f, 0.6f, 0.55f), Color.black, 0.8f);
            for (int i = 0; i < 3; i++)
                for (int d = 0; d < 3; d++)
                    Add(TunnelKit.Cyl(10), ceramic, tr + new Vector3(-0.1f, 0.78f + d * 0.05f, -0.25f + i * 0.25f), new Vector3(0.09f - d * 0.015f, 0.035f, 0.09f - d * 0.015f));
            var spark = new GameObject("TransformerSparks");
            spark.transform.SetParent(root, false);
            spark.transform.localPosition = tr + new Vector3(-0.1f, 0.95f, 0.25f);
            spark.transform.localRotation = Quaternion.LookRotation(new Vector3(-1f, 0.4f, 0f));
            var sp = spark.AddComponent<Sparker>(); sp.minGap = 2.2f; sp.maxGap = 6f; sp.color = new Color(0.6f, 0.85f, 1f);

            // --- toppled survey tripod (left, z 12)
            var tripod = TunnelKit.SteelWorn;
            Vector3 tp = new Vector3(-1.25f, 0.12f, 12.1f);
            for (int i = 0; i < 3; i++)
            {
                var dir = Quaternion.Euler(0, i * 25f - 25f, 0) * new Vector3(0.2f, 0.06f, 1f).normalized;
                Add(TunnelKit.Cyl(5), tripod, tp + dir * 0.55f, new Vector3(0.025f, 1.1f, 0.025f), Quaternion.FromToRotation(Vector3.up, dir));
            }
            Add(Bev(0.2f, 0.16f, 0.14f, 0.02f), TunnelKit.Paint, tp + new Vector3(0, 0.02f, -0.1f), Quaternion.Euler(10, 30, 80));
            Add(TunnelKit.Cyl(10), dark, tp + new Vector3(0.1f, 0.03f, -0.2f), new Vector3(0.06f, 0.12f, 0.06f), Quaternion.Euler(0, 0, 80));

            // --- barrels
            var drum = Mats.Lit(new Color(0.35f, 0.24f, 0.12f), Color.black, 0.35f);
            Add(TunnelKit.Cyl(14), drum, new Vector3(-1.5f, 0.43f, 13.1f), new Vector3(0.52f, 0.86f, 0.52f));
            Add(TunnelKit.Cyl(14), drum, new Vector3(-1.45f, 0.26f, 13.75f), new Vector3(0.52f, 0.86f, 0.52f), Quaternion.Euler(0, 20, 90));
        }

        // ---------------------------------------------------------------- lamps
        void BuildLamps()
        {
            var glassMat = Mats.Glow(Palette.Blue * 1.3f);
            for (int k = 0; k < 10; k++)
            {
                float z = 2f + k * 3f;
                var lamp = Lamp(new Vector3(0, 3.07f, z + 0.2f), glassMat, k % 2 == 0, k % 2 == 0, k % 4 == 0);
                lamp.faulty = k == 1 || k == 6;
                // conduit back to the next lamp
                if (k < 9) Add(TunnelKit.Cyl(6, false), TunnelKit.SteelDark, new Vector3(0.22f, 3.12f, z + 1.7f), new Vector3(0.03f, 3f, 0.03f), Quaternion.Euler(90, 0, 0));
                Add(Bev(0.12f, 0.08f, 0.12f, 0.01f), TunnelKit.SteelDark, new Vector3(0.22f, 3.1f, z + 0.2f));
            }

            // a lamp torn half off its mount in the dark, hanging on its cable
            var mount = new GameObject("HangingLampMount").transform;
            mount.SetParent(root, false);
            mount.localPosition = new Vector3(0.75f, 3.1f, 11.7f);
            var pivot = new GameObject("HangingLampPivot").transform;
            pivot.SetParent(mount, false);
            var cable = Mats.Lit(new Color(0.12f, 0.12f, 0.13f), Color.black, 0.45f);
            var cm = TunnelKit.Part("LampCable", TunnelKit.Cyl(5), cable, pivot, new Vector3(0, -0.35f, 0), null, new Vector3(0.015f, 0.7f, 0.015f));
            var lampGo = new GameObject("HangingLamp");
            lampGo.transform.SetParent(pivot, false);
            lampGo.transform.localPosition = new Vector3(0, -0.74f, 0);
            lampGo.transform.localRotation = Quaternion.Euler(0, 30, 18);
            var glass = Fixtures.Bulkhead(lampGo.transform, Vector3.zero, glassMat, Palette.Blue, out var fl);
            MeshBatch.Freeze(lampGo.transform, glass, fl);
            hangingLamp = lampGo.AddComponent<TunnelLamp>();
            hangingLamp.glass = glass; hangingLamp.flare = fl; hangingLamp.color = new Color(0.55f, 0.85f, 1f);
            hangingLamp.lightRef = TunnelKit.PointLight("HangLight", lampGo.transform, new Vector3(0, -0.2f, 0), hangingLamp.color, 3.6f, 1.8f);
            hangingLamp.lightIntensity = 1.8f;
            hangingLamp.flareK = 0.9f;
            hangingLamp.Snap(0f);   // dead until something makes it stutter
            var sw = pivot.gameObject.AddComponent<Swing>(); sw.amplitude = 3f; sw.period = 2.6f;
            var sparks = new GameObject("MountSparks");
            sparks.transform.SetParent(root, false);
            sparks.transform.localPosition = new Vector3(0.75f, 3.08f, 11.7f);
            sparks.transform.localRotation = Quaternion.LookRotation(Vector3.down);
            var spk = sparks.AddComponent<Sparker>(); spk.minGap = 3f; spk.maxGap = 8f; spk.volume = 0.14f; spk.color = new Color(0.7f, 0.9f, 1f);
            lamps.Add(hangingLamp);
            stripRenderers.Add(glass);
            if (cm) cm.name = "LampCable";

            Beacon(new Vector3(-1.62f, 2.86f, 5.25f));
            Beacon(new Vector3(1.62f, 2.86f, 22.3f));
        }

        TunnelLamp Lamp(Vector3 pos, Material glassMat, bool withLight, bool withShaft, bool motes)
        {
            var go = new GameObject("Lamp");
            go.transform.SetParent(root, false);
            go.transform.localPosition = pos;
            var glass = Fixtures.Bulkhead(go.transform, Vector3.zero, glassMat, Palette.Blue, out var flare);
            Bay(pos.z).Harvest(go.transform, glass, flare);
            var lamp = go.AddComponent<TunnelLamp>();
            lamp.glass = glass; lamp.flare = flare; lamp.color = Palette.Blue;
            lamp.pool = TunnelsFxUtil.Pool(go.transform, new Vector3(0, -pos.y + 0.015f, 0), Quaternion.Euler(90, 0, 0), 2.6f, Palette.Blue * 0.08f);
            lamp.poolK = withLight ? 0.1f : 0.06f;
            if (withLight)
            {
                lamp.lightRef = TunnelKit.PointLight("StripLight", go.transform, new Vector3(0, -0.27f, 0), Palette.Blue, 5f, 1.4f);
                stripLights.Add(lamp.lightRef);
            }
            if (withShaft)
            {
                lamp.shaft = Build.Shaft("Shaft", go.transform, new Vector3(0, -0.02f, 0), Vector3.down, 2.9f, 0.9f, Palette.Blue, 0.22f, 0.5f).GetComponent<MeshRenderer>();
                if (motes) Build.Motes("ShaftMotes", go.transform, new Vector3(0, -1.3f, 0), Vector3.one * 0.9f, Palette.Blue * 0.6f, 5f);
            }
            lamps.Add(lamp);
            stripRenderers.Add(glass);
            return lamp;
        }

        void Beacon(Vector3 pos)
        {
            var amber = new Color(1f, 0.55f, 0.15f);
            var go = new GameObject("Beacon");
            go.transform.SetParent(root, false);
            go.transform.localPosition = pos;
            TunnelKit.Part("BeaconBase", TunnelKit.Cyl(10), TunnelKit.SteelDark, go.transform, Vector3.zero, null, new Vector3(0.13f, 0.05f, 0.13f));
            TunnelKit.Part("BeaconArm", Box, TunnelKit.SteelDark, go.transform, new Vector3(-Mathf.Sign(pos.x) * -0.15f, -0.02f, 0), null, new Vector3(0.3f, 0.03f, 0.05f));
            var dome = TunnelKit.Part("BeaconDome", Meshes.Sphere, TunnelKit.Lens(amber), go.transform, new Vector3(0, 0.06f, 0), null, new Vector3(0.11f, 0.1f, 0.11f));
            TunnelKit.Emit(dome, amber * 0.8f);
            var rotor = new GameObject("BeaconRotor").transform;
            rotor.SetParent(go.transform, false);
            rotor.localPosition = new Vector3(0, 0.06f, 0);
            Build.Shaft("BeaconBeam", rotor, Vector3.zero, Vector3.forward, 2.4f, 0.5f, amber, 0.3f, 0.12f);
            Build.Shaft("BeaconBeam", rotor, Vector3.zero, Vector3.back, 2.4f, 0.5f, amber, 0.3f, 0.12f);
            var spin = rotor.gameObject.AddComponent<Spinner>(); spin.target = spin.speed = 220f;
            TunnelKit.Glow("BeaconFlare", go.transform, new Vector3(0, 0.06f, 0), amber * 0.6f, 0.35f);
            // The sweep actually lights the rock: an amber light that swells each time a beam passes the player.
            var sweep = TunnelKit.PointLight("BeaconLight", go.transform, new Vector3(0, -0.1f, 0), amber, 4.5f, 0.9f);
            var pulse = go.AddComponent<BeaconPulse>();
            pulse.l = sweep; pulse.rotor = rotor;
            beacons.Add(go);
        }

        /// <summary>Emergency beacons (amber, sweeping) on or off.</summary>
        public void SetBeacons(bool on) { foreach (var b in beacons) if (b) b.SetActive(on); }

        // ---------------------------------------------------------------- gravity anomaly
        void BuildGravityRoom(Material rockCharged)
        {
            var rng = new System.Random(5);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            // Floaty captures its home in Start: keep the floaters under a group so the fold moves the group, not them.
            var debris = new GameObject("FloatingDebris").transform;
            debris.SetParent(root, false);
            debris.localPosition = new Vector3(0, 0, 17.5f);
            for (int i = 0; i < 26; i++)
            {
                var g = Build.Shape("Floating", Meshes.Rock(i + 7), rockCharged, debris, new Vector3(R(-1.8f, 1.8f), R(0.7f, 3f), R(GravityStart + 0.5f, ReactorStart - 1f)),
                    Vector3.one * R(0.08f, 0.36f), Quaternion.Euler(R(0, 360), R(0, 360), R(0, 360)));
                g.transform.localPosition -= new Vector3(0, 0, 17.5f);
                var f = g.AddComponent<Floaty>(); f.amp = R(0.08f, 0.2f); f.speed = R(0.25f, 0.7f); f.spin = R(5, 25);
            }
            // a drum and a sleeper adrift
            var drum = Build.Shape("FloatingDrum", TunnelKit.Cyl(14), Mats.Lit(new Color(0.35f, 0.24f, 0.12f), Color.black, 0.35f), debris,
                new Vector3(-1.3f, 2.1f, 1.7f), new Vector3(0.5f, 0.82f, 0.5f), Quaternion.Euler(35, 20, 60));
            var fd = drum.AddComponent<Floaty>(); fd.amp = 0.12f; fd.speed = 0.3f; fd.spin = 6f;
            var plank = Build.Shape("FloatingSleeper", TunnelKit.Bevel(new Vector3(1.3f, 0.07f, 0.17f), 0.012f), Mats.Lit(new Color(0.2f, 0.16f, 0.12f), Color.black, 0.15f), debris,
                new Vector3(1.1f, 2.6f, 0.1f), Vector3.one, Quaternion.Euler(10, 70, 25));
            var fp = plank.AddComponent<Floaty>(); fp.amp = 0.1f; fp.speed = 0.35f; fp.spin = 8f;

            var go = new GameObject("AnomalyCore");
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(0.1f, 2.75f, 18.4f);
            anomaly = go.AddComponent<AnomalyCore>();
            anomaly.Construct(rockCharged);

            // cracked roof letting a cold shaft down; lit motes rising against gravity
            Shaft(new Vector3(-0.7f, 3.45f, 16.9f), new Vector3(0.15f, -1f, 0.1f), 3.4f, 0.8f, new Color(0.6f, 0.7f, 1f), 0.16f, 0.3f, false);
            var rise = Build.Particles("RisingMotes", root, new Color(0.55f, 0.7f, 1f, 0.8f), 0.01f, 0.25f, 5f, 9f, 0.1f, true);
            rise.transform.localPosition = new Vector3(0, 0.1f, 17.6f);
            rise.transform.localRotation = Quaternion.Euler(-90, 0, 0);
            var rs = rise.shape; rs.shapeType = ParticleSystemShapeType.Box; rs.scale = new Vector3(3.4f, 5f, 0.1f);
            var rm = rise.main; rm.startSize = new ParticleSystem.MinMaxCurve(0.004f, 0.012f); rm.maxParticles = 60;
            var rn = rise.noise; rn.enabled = true; rn.strength = 0.08f; rn.frequency = 0.4f;
            rise.Play();
        }

        // ---------------------------------------------------------------- shutter to the reactor hall
        void BuildShutter()
        {
            const float z = 20.75f;
            var frame = TunnelKit.SteelWorn; var dark = TunnelKit.SteelDark;
            for (int s = -1; s <= 1; s += 2)
            {
                Add(Bev(0.26f, 3.3f, 0.36f, 0.02f), frame, new Vector3(s * 1.62f, 1.65f, z));
                Add(Box, dark, new Vector3(s * 1.47f, 1.6f, z), new Vector3(0.05f, 3.2f, 0.12f));
                Add(Bev(0.04f, 0.5f, 0.38f, 0.01f), TunnelKit.Paint, new Vector3(s * 1.5f, 0.5f, z - 0.01f));
            }
            Add(Bev(3.6f, 0.4f, 0.5f, 0.03f), frame, new Vector3(0, 3.2f, z));
            shutter = new GameObject("Shutter").transform;
            shutter.SetParent(root, false);
            shutter.localPosition = new Vector3(0, 0, z);
            for (int i = 0; i < 14; i++)
            {
                TunnelKit.Part("Slat", Bev(2.96f, 0.2f, 0.05f, 0.015f), i % 5 == 4 ? TunnelKit.Rust : TunnelKit.SteelWorn, shutter, new Vector3(0, 0.12f + i * 0.21f, (i % 2) * 0.012f));
            }
            TunnelKit.Part("BottomBar", Bev(3.0f, 0.08f, 0.1f, 0.02f), TunnelKit.Paint, shutter, new Vector3(0, 0.04f, 0));
            MeshBatch.Freeze(shutter);
            // light leaking under the shutter and through a torn slat
            var leak = Build.Shaft("UnderLeak", shutter, new Vector3(0, 0.02f, 0.1f), new Vector3(0, 0, -1f), 1.6f, 1.3f, new Color(0.45f, 0.8f, 1f), 0.12f, 0.9f);
            leak.transform.localScale = new Vector3(2.8f, 1.6f, 0.12f);
            // control box on the right wall: the drone docks here
            Vector3 cb = new Vector3(1.86f, 1.25f, 20.25f);
            Add(Bev(0.16f, 0.42f, 0.32f, 0.02f), TunnelKit.PaintBlue, cb);
            Add(Bev(0.03f, 0.12f, 0.12f, 0.01f), dark, cb + new Vector3(-0.09f, -0.06f, 0));
            shutterLamp = TunnelKit.Glow("ShutterLamp", root, cb + new Vector3(-0.1f, 0.13f, 0), Palette.Red * 0.7f, 0.16f);
            var bl = shutterLamp.gameObject.AddComponent<Blinker>(); bl.r = shutterLamp; bl.additive = true; bl.color = Palette.Red * 0.8f; bl.period = 1.1f; bl.duty = 0.5f;
        }

        /// <summary>World position of the shutter's control box port (where the drone docks).</summary>
        public Vector3 ShutterPort => T(1.72f, 1.2f, 20.25f);

        public IEnumerator OpenShutter()
        {
            if (ShutterOpen || shutter == null) yield break;
            ShutterOpen = true;
            if (shutterLamp)
            {
                var bl = shutterLamp.GetComponent<Blinker>(); if (bl) Destroy(bl);
                TunnelKit.Additive(shutterLamp, new Color(0.4f, 1f, 0.6f) * 0.9f);
            }
            Vector3 home = shutter.localPosition;
            Sfx.Play(Sound.Unlock, shutter.position + Vector3.up, 0.8f, 0.8f);
            // the motor bites: a shudder, a jolt, then a grinding climb with a stutter halfway
            for (float t = 0; t < 0.45f; t += Time.deltaTime) { shutter.localPosition = home + Random.insideUnitSphere * 0.01f; yield return null; }
            Sfx.Play(Sound.Door, shutter.position + Vector3.up, 1f, 0.85f);
            Sfx.Play(Sound.Rumble, shutter.position, 0.7f, 1.2f);
            Feel.Shake(0.008f);
            float y = 0;
            bool stuttered = false;
            while (y < 3.0f)
            {
                float speed = y < 0.3f ? 0.6f : 1.4f;
                if (!stuttered && y > 1.2f)
                {
                    stuttered = true;
                    Sfx.Play(Sound.Thump, shutter.position + Vector3.up * 2f, 0.7f, 0.7f);
                    Impact.Sparks(T(-1.47f, 1.4f, 20.6f), Vector3.right, new Color(1f, 0.75f, 0.4f), 26, 2.5f);
                    Impact.Sparks(T(1.47f, 1.4f, 20.6f), Vector3.left, new Color(1f, 0.75f, 0.4f), 26, 2.5f);
                    TunnelsFxUtil.DustFall(T(0, 3.2f, 20.5f), 1.2f, 2.6f);
                    for (float t = 0; t < 0.35f; t += Time.deltaTime) { shutter.localPosition = home + Vector3.up * y + Random.insideUnitSphere * 0.012f; yield return null; }
                }
                y = Mathf.Min(3.0f, y + speed * Time.deltaTime);
                shutter.localPosition = home + Vector3.up * y + Random.insideUnitSphere * 0.003f;
                yield return null;
            }
            shutter.localPosition = home + Vector3.up * 3.0f;
            Sfx.Play(Sound.Thump, shutter.position, 0.8f, 0.6f);
        }

        // ---------------------------------------------------------------- reactor hall
        void BuildReactorHall()
        {
            var conc = TunnelKit.Concrete;
            // bulkhead end wall the hint marks are painted on
            Add(Bev(4.6f, 3.6f, 0.4f, 0.04f), conc, new Vector3(0, 1.8f, 27.6f));
            for (int i = 0; i < 4; i++) Add(Box, TunnelKit.SteelDark, new Vector3(-1.65f + i * 1.1f, 1.8f, 27.39f), new Vector3(0.05f, 3.5f, 0.02f));
            Add(Bev(4.6f, 0.18f, 0.14f, 0.02f), TunnelKit.Paint, new Vector3(0, 0.09f, 27.36f));
            // floor plates of the hall
            for (int i = 0; i < 3; i++)
                Add(Bev(3.4f, 0.025f, 1.9f, 0.01f), TunnelKit.SteelDark, new Vector3(0, 0.013f, 22.1f + i * 1.95f));
        }

        // ---------------------------------------------------------------- runtime API
        /// <summary>Tunnel-space point to world (sections are laid out along tunnel z).</summary>
        public Vector3 T(float x, float y, float z) => root.TransformPoint(new Vector3(x, y, z));
        public Transform Root => root;

        static bool InDark(float z) => z > DarkStart - 1f && z < DarkEnd + 1.2f;

        /// <summary>Mains power for all lamps (the dark section stays dark while SetSectionDark is on). Lamps follow in a
        /// cascade from the room outward, `stagger` seconds per metre.</summary>
        public void SetPower(float level, float stagger = 0.12f, bool instant = false)
        {
            power = Mathf.Clamp01(level);
            float near = -root.localPosition.z;   // tunnel z level with the player
            foreach (var l in lamps)
            {
                if (l == null || l == hangingLamp) continue;
                float z = root.InverseTransformPoint(l.transform.position).z;
                float goal = dark && InDark(z) ? 0f : power;
                if (instant) l.Snap(goal);
                else l.Set(goal, Mathf.Max(0f, z - near) * stagger + Random.Range(0f, 0.1f), 0.3f + Random.Range(0f, 0.3f));
            }
        }

        /// <summary>Kill (or restore) the lamps of the dark section: a rolling failure that runs away down the tunnel.</summary>
        public void SetSectionDark(bool on)
        {
            dark = on;
            foreach (var l in lamps)
            {
                if (l == null || l == hangingLamp) continue;
                float z = root.InverseTransformPoint(l.transform.position).z;
                if (!InDark(z)) continue;
                float delay = on ? Mathf.Max(0f, z - DarkStart + 1f) * 0.35f : Mathf.Max(0f, z - DarkStart + 1f) * 0.18f;
                l.Set(on ? 0f : power, delay, on ? 0.6f : 0.4f);
            }
        }

        /// <summary>The hanging lamp stutters on for a moment (what was standing there is suddenly visible).</summary>
        public void FlashHangingLamp(float seconds = 0.6f)
        {
            if (hangingLamp == null) return;
            hangingLamp.Set(1f, 0f, seconds);
            StartCoroutine(HangOff(seconds + 0.1f));
            var sw = hangingLamp.GetComponentInParent<Swing>();
            if (sw) sw.Kick(10f);
        }

        IEnumerator HangOff(float after)
        {
            yield return new WaitForSeconds(after);
            if (hangingLamp) hangingLamp.Set(0f, 0f, 0.2f);
        }

        /// <summary>Slide the whole tunnel toward the player: the next section arrives while they stay in their play area.</summary>
        public IEnumerator Advance(float dist, float duration = 3.5f)
        {
            Sfx.Play(Sound.Rumble, Arena.W(0, 1.5f, 3f), 0.9f);
            Feel.Shake(0.006f);
            TunnelsFxUtil.DustFall(Arena.W(0, 3.2f, 1.2f), 0.8f, 2.2f);
            foreach (var s in GetComponentsInChildren<Swing>()) s.Kick(6f);
            float moved = 0;
            bool midDust = false;
            while (moved < dist)
            {
                float k = Mathf.Sin(Mathf.Clamp01(moved / dist) * Mathf.PI) * 0.8f + 0.2f;
                float step = Mathf.Min(dist - moved, dist / duration * 1.6f * k * Time.deltaTime);
                root.localPosition += Vector3.back * step;
                moved += step;
                if (!midDust && moved > dist * 0.5f)
                {
                    midDust = true;
                    TunnelsFxUtil.DustFall(Arena.W(Random.Range(-1f, 1f), 3.2f, 2f), 0.6f, 1.6f);
                    Sfx.Play(Sound.Debris, Arena.W(0, 3f, 2f), 0.35f, 0.8f);
                }
                yield return null;
            }
            Sfx.Play(Sound.Thump, Arena.W(0, 0.2f, 1.5f), 0.6f, 0.55f);
            Feel.Shake(0.004f);
        }
    }

    /// <summary>The gravity anomaly: a breathing knot of light with rock fragments in orbit and slow distortion rings.</summary>
    public class AnomalyCore : MonoBehaviour
    {
        public static readonly Color Tint = new Color(0.55f, 0.65f, 1f);
        Light l;
        MeshRenderer glow, halo;
        readonly List<LineRenderer> rings = new List<LineRenderer>();
        Spinner orbit;
        float t, surge;
        /// <summary>0..1 how stirred the anomaly is (rises as the bridge is built).</summary>
        public float stir;

        public void Construct(Material rock)
        {
            glow = TunnelKit.Glow("AnomalyGlow", transform, Vector3.zero, Tint, 1.1f);
            halo = Build.Shape("AnomalyHalo", Meshes.QuadMesh, Mats.Soft(Color.white), transform, Vector3.zero, Vector3.one * 1.8f).GetComponent<MeshRenderer>();
            halo.gameObject.AddComponent<Billboard>();
            l = TunnelKit.PointLight("AnomalyLight", transform, Vector3.zero, Tint, 4.5f, 1.2f);
            for (int i = 0; i < 3; i++)
            {
                var ring = new GameObject("DistortionRing").transform;
                ring.SetParent(transform, false);
                ring.localRotation = Quaternion.Euler(i * 55f + 20f, i * 70f, i * 30f);
                var lr = Build.Line("Ring", ring, Tint * 0.45f, 0.005f);
                lr.useWorldSpace = false; lr.loop = true; lr.positionCount = 40;
                float r = 0.5f + i * 0.22f;
                for (int k = 0; k < 40; k++) { float a = k / 40f * Mathf.PI * 2f; lr.SetPosition(k, new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r * 0.92f, 0)); }
                var sp = ring.gameObject.AddComponent<Spinner>(); sp.axis = Vector3.forward; sp.speed = sp.target = (i % 2 == 0 ? 1 : -1) * (14f + i * 9f);
                rings.Add(lr);
            }
            var ob = new GameObject("Orbit").transform;
            ob.SetParent(transform, false);
            ob.localRotation = Quaternion.Euler(18f, 0, 12f);
            for (int i = 0; i < 9; i++)
            {
                float a = i / 9f * Mathf.PI * 2f, r = 0.55f + (i % 3) * 0.2f;
                Build.Shape("OrbitRock", Meshes.Rock(i + 60), rock, ob, new Vector3(Mathf.Cos(a) * r, (i % 2 - 0.5f) * 0.12f, Mathf.Sin(a) * r),
                    Vector3.one * (0.06f + (i % 4) * 0.025f), Quaternion.Euler(i * 40f, i * 70f, 0));
            }
            orbit = ob.gameObject.AddComponent<Spinner>(); orbit.speed = orbit.target = 22f;
            var infall = Build.Particles("Infall", transform, Tint * 0.8f, 0.012f, -0.5f, 1.6f, 14f, 1.3f, true);
            var im = infall.main; im.maxParticles = 30; im.simulationSpace = ParticleSystemSimulationSpace.Local;
            infall.Play();
        }

        /// <summary>A shock through the anomaly (a stone locks into the bridge).</summary>
        public void Surge(float amount = 1f) { surge = Mathf.Max(surge, amount); }

        void Update()
        {
            t += Time.deltaTime;
            surge = Mathf.MoveTowards(surge, 0f, Time.deltaTime * 1.2f);
            float b = 0.8f + 0.2f * Mathf.Sin(t * 1.3f) + 0.15f * Mathf.PerlinNoise(t * 0.9f, 2f) + surge * 1.2f + stir * 0.3f;
            if (l) l.intensity = 1.1f * b;
            if (glow) { TunnelKit.Additive(glow, Tint * 0.9f * b); glow.transform.localScale = Vector3.one * 1.1f * (0.92f + 0.08f * Mathf.Sin(t * 2.1f) + surge * 0.3f); }
            if (halo) TunnelKit.Additive(halo, Tint * (0.05f + 0.03f * b));
            if (orbit) orbit.target = 22f + stir * 30f + surge * 80f;
            for (int i = 0; i < rings.Count; i++)
            {
                var lr = rings[i];
                if (lr == null) continue;
                Color c = Tint * (0.35f + 0.25f * Mathf.Sin(t * 0.8f + i * 2f) + surge * 0.8f);
                lr.startColor = lr.endColor = c;
            }
        }
    }
}
