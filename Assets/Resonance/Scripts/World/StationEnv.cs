using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Level 2: research station inside the quarry. A brutalist hall of board-formed concrete: pilastered walls with
    /// a shadow reveal and form-tie holes, a deep coffered ceiling hung with fluorescent troffers (louvres, diffusers,
    /// light shafts, pools of light on the polished floor), columns with flared capitals, rotating red emergency
    /// beacons, a lit observation gallery at the far end with someone standing in it, filing cabinets (one toppled,
    /// one drawer open), an abandoned desk with a warm lamp and tape reels that turn by themselves, paperwork and a
    /// chair floating in the air, and containment cell 07 with its blast door on an overhead rail.
    ///
    /// The hall's power is a live system: tubes ignite with a starter stutter, fault, dim near the Mimic, flicker with
    /// the generator's health and blow out in a chain when containment fails. Static set dressing is baked into one
    /// mesh per material per group so the hall stays cheap to draw.
    /// </summary>
    public class Station : Env
    {
        protected override string AmbienceClip => "amb_station";
        protected override AudioReverbPreset ReverbPreset => AudioReverbPreset.Hallway;
        public Transform containmentDoor;
        public Vector3 ChamberPos => Arena.W(2.6f, 0, 6.5f);
        /// <summary>The hall's root: station rigs are parented here so they fold and shake with the hall.</summary>
        public Transform Root => root;
        /// <summary>Floor point just outside the containment door (world).</summary>
        public Vector3 DoorwayPos => cell != null ? cell.TransformPoint(new Vector3(0.35f, 0, -1.1f)) : ChamberPos;
        /// <summary>Inside containment cell 07 (world), where the Mimic was held.</summary>
        public Vector3 CellInside => cell != null ? cell.TransformPoint(new Vector3(0.35f, 1.4f, 1.5f)) : ChamberPos + Vector3.up;
        public bool Breached { get; private set; }
        public int PowerStage { get; private set; }
        public StnPapers Papers => papers;
        /// <summary>0..1, set by the generator: the tubes fault more as it fails.</summary>
        public float Instability { get; set; }

        protected override Color AmbSky => new Color(0.21f, 0.22f, 0.24f);
        protected override Color AmbEquator => new Color(0.15f, 0.15f, 0.16f);
        protected override Color AmbGround => new Color(0.075f, 0.068f, 0.065f);
        protected override float FogDensity => 0.032f;

        static readonly Color Cold = new Color(0.86f, 0.92f, 1f);
        static readonly Color Warm = new Color(1f, 0.7f, 0.4f);
        static readonly Color Emergency = new Color(1f, 0.12f, 0.06f);

        // ---------------------------------------------------------------- live lighting
        enum LampMode { Off, Ignite, On, Dead }
        enum LampKind { Tube, Desk, Gallery }

        class Lamp
        {
            public LampKind kind;
            public Renderer diffuser, flare, pool, shaft;
            public Light light;
            public Color dOn, dOff, flareC, poolC, shaftC;
            public float shaftI, lightI;
            public Vector3 local;
            public int row;
            public bool ballast;
            public LampMode mode;
            public float level, shown = -1f, cap = 1f, warm = 1f, wait, timer, blinkLevel, fault, faultNext, faultLevel = 1f, ember;
            public float faultRate = 0.02f, baseFault = 0.02f;
            public int blinks;
            public bool blinkOn;
        }

        class Beacon
        {
            public Transform head;
            public Renderer dome, flare;
            public Renderer[] beams;
            public Light light;
            public float level, angle, lightI;
        }

        readonly List<Lamp> lamps = new List<Lamp>();
        readonly List<Beacon> beacons = new List<Beacon>();
        Light key;
        float keyTarget = 0.16f, surge = 1f, surgeTarget = 1f, blackoutUntil, beaconTarget, beaconSpin = 70f, klaxonTarget, cellLightTarget = 0.55f;
        AudioSource humSrc, klaxonSrc;
        StnPapers papers;
        GameObject observer;
        Lamp gallery;
        Vector3 influenceLocal;
        float influenceAmt, influenceAt = -9f;
        Transform cam;

        // containment cell
        Transform cell, doorWheel, cellAttractor;
        Transform[] bolts;
        Vector3[] boltHome;
        Vector3 doorHome;
        Renderer[] doorLamps;
        Renderer slotGlow, cellHalo, spillShaft, spillPool;
        readonly List<GameObject> glassParts = new List<GameObject>();
        Light cellLight;
        ParticleSystem spillMist;
        int doorLampMode;   // 0 locked, 1 alarm, 2 open
        Coroutine breachCo;

        protected override void BuildEnv() { foreach (var _ in BuildSteps()) { } }

        /// <summary>
        /// The same build spread over several frames, so the transition doesn't hitch on the glasses (the hall is
        /// over a thousand pieces before baking). The hall is held far out of sight until it's complete and activated;
        /// the level then folds it in.
        /// </summary>
        public IEnumerator ConstructRoutine()
        {
            Vector3 home = root.localPosition;
            root.localPosition = home + Vector3.down * 400f;
            foreach (var _ in BuildSteps()) yield return null;
            root.localPosition = home;
            Activate();
        }

        IEnumerable<int> BuildSteps()
        {
            key = KeyLight(new Color(0.78f, 0.82f, 0.9f), 0.16f, new Vector3(78, -25, 0));
            var conc = Mats.Stone(Palette.StoneLight * 1.12f, Color.black, Surface.Concrete, 0.12f);
            var concDark = Mats.Stone(Palette.Stone, Color.black, Surface.Concrete, 0.1f);
            BuildShell();
            yield return 0;
            BuildSideWall(-1f, conc, concDark);
            yield return 0;
            BuildSideWall(1f, conc, concDark);
            yield return 0;
            foreach (var s in BuildCeiling()) yield return s;
            foreach (var s in BuildColumns()) yield return s;
            BuildCell();
            yield return 0;
            BuildOffice();
            yield return 0;
            BuildAtmosphere();
            SetPower(0);
            foreach (var l in lamps) { l.level = 0f; ApplyLamp(l); }
        }

        void OnDestroy()
        {
            // baked hall meshes are runtime assets: free them with the hall
            StnKit.ReleaseMeshes();
        }

        // ================================================================ shell: floor, walls, gallery
        void BuildShell()
        {
            var floorMat = Mats.Stone(new Color(0.19f, 0.19f, 0.2f), Color.black, Surface.Floor, 0.78f);
            var conc = Mats.Stone(Palette.StoneLight * 1.12f, Color.black, Surface.Concrete, 0.12f);
            var concDark = Mats.Stone(Palette.Stone, Color.black, Surface.Concrete, 0.1f);

            // Floor: polished slab, drainage channels with grates along both walls, the generator's service hatch.
            var fl = StnKit.Group("Floor", root, new Vector3(0, 0, 8f));
            var fs = StnKit.Group("Static", fl, Vector3.zero);
            StnKit.Bev("Slab", floorMat, fs, new Vector3(0, -0.03f, 0), new Vector3(11f, 0.06f, 16f), 0.01f, null, true);
            foreach (float x in new[] { -4.85f, 4.85f })
            {
                StnKit.Bev("Channel", StnKit.SteelDark, fs, new Vector3(x, 0.003f, 0), new Vector3(0.32f, 0.006f, 15f), 0.002f);
                for (float z = -7.3f; z <= 7.3f; z += 0.34f)
                    StnKit.Bev("Grate", StnKit.Steel, fs, new Vector3(x, 0.011f, z), new Vector3(0.3f, 0.012f, 0.026f), 0.003f);
            }
            for (int i = 0; i < 16; i++)
            {
                float a = i / 16f * 360f;
                var q = Quaternion.Euler(0, a, 0);
                StnKit.Bev("HatchRim", StnKit.Steel, fs, new Vector3(0, 0.007f, -5.4f) + q * new Vector3(0, 0, 0.95f), new Vector3(0.38f, 0.014f, 0.09f), 0.004f, q);
                StnKit.Bev("HatchSeam", StnKit.SteelDark, fs, new Vector3(0, 0.004f, -5.4f) + q * new Vector3(0, 0, 0.85f), new Vector3(0.34f, 0.006f, 0.03f), 0.002f, q);
                if (i % 2 == 0) StnKit.Cyl("Bolt", StnKit.Machined, fs, new Vector3(0, 0.016f, -5.4f) + q * new Vector3(0, 0, 0.95f), 0.014f, 0.01f, 0.003f, null, 8);
            }
            StnKit.Bake(fs);

            // Back wall: the lit observation gallery band, a closed rolling shutter, the sector stencil.
            var bw = StnKit.Group("WallB", root, new Vector3(0, 0, 16f));
            var bs = StnKit.Group("Static", bw, Vector3.zero);
            StnKit.Bev("Lower", conc, bs, new Vector3(0, 2.3f, 0), new Vector3(11f, 4.6f, 0.4f), 0.02f, null, true);
            StnKit.Bev("Upper", conc, bs, new Vector3(0, 6.95f, 0), new Vector3(11f, 2.1f, 0.4f), 0.02f, null, true);
            StnKit.Bev("SideL", conc, bs, new Vector3(-4.35f, 5.25f, 0), new Vector3(2.3f, 1.3f, 0.4f), 0.02f);
            StnKit.Bev("SideR", conc, bs, new Vector3(4.35f, 5.25f, 0), new Vector3(2.3f, 1.3f, 0.4f), 0.02f);
            foreach (float x in new[] { -3.6f, 3.6f })
                StnKit.Bev("Pilaster", conc, bs, new Vector3(x, 4f, -0.32f), new Vector3(0.8f, 8f, 0.24f), 0.03f);
            foreach (float x in new[] { -3.7f, 3.7f })
                StnKit.Bev("Skirt", concDark, bs, new Vector3(x, 0.22f, -0.25f), new Vector3(3.6f, 0.44f, 0.1f), 0.01f);
            // gallery: floor, ceiling, consoles silhouetted against the lit back panel, mullions
            StnKit.Bev("GalFloor", concDark, bs, new Vector3(0, 4.55f, 0.5f), new Vector3(6.4f, 0.1f, 1.0f), 0.01f);
            StnKit.Bev("GalCeil", concDark, bs, new Vector3(0, 5.95f, 0.5f), new Vector3(6.4f, 0.1f, 1.0f), 0.01f);
            StnKit.Bev("GalSill", StnKit.SteelDark, bs, new Vector3(0, 4.62f, -0.2f), new Vector3(6.5f, 0.06f, 0.12f), 0.01f);
            for (int i = 0; i <= 8; i++)
                StnKit.Bev("Mullion", StnKit.SteelDark, bs, new Vector3(-3.2f + i * 0.8f, 5.25f, -0.12f), new Vector3(0.06f, 1.3f, 0.08f), 0.01f);
            StnKit.Bev("Transom", StnKit.SteelDark, bs, new Vector3(0, 5.5f, -0.12f), new Vector3(6.4f, 0.04f, 0.06f), 0.008f);
            var rnd = new System.Random(8);
            for (int i = 0; i < 6; i++)
                StnKit.Bev("Console", StnKit.PaintDark, bs, new Vector3(-2.7f + i * 1.05f + (float)rnd.NextDouble() * 0.3f, 4.88f, 0.45f),
                    new Vector3(0.7f + (float)rnd.NextDouble() * 0.3f, 0.5f + (float)rnd.NextDouble() * 0.25f, 0.4f), 0.02f);
            // rolling shutter
            StnKit.Bev("ShutterHead", StnKit.SteelDark, bs, new Vector3(0, 3.55f, -0.3f), new Vector3(3.9f, 0.3f, 0.22f), 0.02f);
            foreach (float x in new[] { -1.85f, 1.85f })
                StnKit.Bev("ShutterJamb", StnKit.SteelDark, bs, new Vector3(x, 1.7f, -0.25f), new Vector3(0.14f, 3.4f, 0.12f), 0.01f);
            for (int i = 0; i < 17; i++)
                StnKit.Bev("Slat", StnKit.Paint, bs, new Vector3(0, 0.1f + i * 0.2f, -0.24f), new Vector3(3.6f, 0.18f, 0.05f), 0.022f);
            StnKit.Text("Stencil", bw, new Vector3(0, 4.15f, -0.205f), Quaternion.identity, "SECTOR 7  ·  CONTAINMENT", 0.045f, new Color(0.4f, 0.4f, 0.38f));
            StnKit.Text("BayNo", bw, new Vector3(0, 3.55f, -0.415f), Quaternion.identity, "BAY 7", 0.022f, new Color(0.5f, 0.48f, 0.42f));
            StnKit.Bake(bs);

            // The gallery glow (a live lamp: it flickers and dies with the power) and the figure standing in it.
            var pane = Build.Shape("GalleryLight", StnKit.BevelBox(new Vector3(6.4f, 1.3f, 0.02f), 0.005f), Mats.Glow(Color.white), bw,
                new Vector3(0, 5.25f, 0.95f), Vector3.one).GetComponent<MeshRenderer>();
            var band = Build.Shape("GalleryBloom", Meshes.QuadMesh, Mats.Soft(Color.white), bw, new Vector3(0, 5.25f, -0.45f), new Vector3(7.4f, 2.0f, 1f)).GetComponent<MeshRenderer>();
            gallery = new Lamp
            {
                kind = LampKind.Gallery, diffuser = pane, pool = band, dOn = new Color(0.5f, 0.58f, 0.63f), dOff = new Color(0.03f, 0.035f, 0.04f),
                poolC = new Color(0.4f, 0.48f, 0.55f) * 0.14f, local = new Vector3(0, 5.25f, 16f), mode = LampMode.On, cap = 0.75f, faultRate = 0.12f, baseFault = 0.12f
            };
            lamps.Add(gallery);
            observer = new GameObject("Observer");
            observer.transform.SetParent(bw, false);
            observer.transform.localPosition = new Vector3(1.45f, 4.6f, 0.62f);
            var shadow = StnKit.Lit(new Color(0.03f, 0.03f, 0.035f), Color.black, 0.1f);
            StnKit.Bev("Body", shadow, observer.transform, new Vector3(0, 0.55f, 0), new Vector3(0.36f, 0.75f, 0.2f), 0.09f);
            StnKit.Bev("Legs", shadow, observer.transform, new Vector3(0, 0.12f, 0), new Vector3(0.28f, 0.3f, 0.16f), 0.05f);
            Build.Shape("Head", Meshes.Sphere, shadow, observer.transform, new Vector3(0, 1.04f, 0), new Vector3(0.19f, 0.23f, 0.2f));
        }

        void BuildSideWall(float side, Material conc, Material concDark)
        {
            var g = StnKit.Group(side < 0 ? "WallL" : "WallR", root, new Vector3(side * 5.5f, 0, 8f));
            var s = StnKit.Group("Static", g, Vector3.zero);
            float inX = -side;   // toward the hall
            StnKit.Bev("Core", conc, s, new Vector3(side * 0.05f, 4f, 0), new Vector3(0.3f, 8f, 16f), 0.02f, null, true);
            StnKit.Bev("FaceLow", conc, s, new Vector3(inX * 0.15f, 1.46f, 0), new Vector3(0.1f, 2.92f, 16f), 0.012f);
            StnKit.Bev("FaceHigh", conc, s, new Vector3(inX * 0.15f, 5.53f, 0), new Vector3(0.1f, 4.94f, 16f), 0.012f);
            StnKit.Bev("Skirt", concDark, s, new Vector3(inX * 0.25f, 0.22f, 0), new Vector3(0.1f, 0.44f, 16f), 0.01f);
            float[] pil = { -5f, -1.5f, 2f, 5.5f };
            foreach (float z in pil)
            {
                StnKit.Bev("Pilaster", conc, s, new Vector3(inX * 0.32f, 4f, z), new Vector3(0.24f, 8f, 0.8f), 0.03f);
                StnKit.Bev("Bracket", StnKit.SteelDark, s, new Vector3(inX * 0.52f, 5.85f, z), new Vector3(0.16f, 0.72f, 0.07f), 0.01f);
            }
            // Form-tie holes in a grid on the lower band (the hallmark of cast-in-place concrete).
            var tie = StnKit.ChamferCylinder(0.02f, 0.012f, 0.004f, 8);
            for (float z = -7.6f; z <= 7.6f; z += 0.6f)
            {
                bool nearPil = false;
                foreach (float pz in pil) if (Mathf.Abs(z - pz) < 0.6f) nearPil = true;
                if (nearPil) continue;
                for (int r = 0; r < 4; r++)
                    Build.Shape("Tie", tie, concDark, s, new Vector3(inX * 0.2f, 0.75f + r * 0.6f, z), Vector3.one, Quaternion.Euler(0, 0, 90));
            }
            // Service pipes on the pilaster brackets, with clamp rings.
            float[] py = { 5.6f, 5.85f, 6.1f };
            float[] pr = { 0.07f, 0.05f, 0.045f };
            Material[] pm = { StnKit.PaintDark, StnKit.Steel, StnKit.Copper };
            for (int i = 0; i < 3; i++)
            {
                StnKit.Pipe("Pipe", pm[i], s, new Vector3(inX * 0.62f, py[i], -7.9f), new Vector3(inX * 0.62f, py[i], 7.9f), pr[i], 12);
                foreach (float z in pil)
                    StnKit.Ring("Clamp", StnKit.SteelDark, s, new Vector3(inX * 0.62f, py[i], z), pr[i] + 0.008f, 0.01f, Quaternion.Euler(90, 0, 0), 14, 6);
            }
            // Vent grilles high on the wall.
            foreach (float z in new[] { -3.25f, 3.75f })
            {
                StnKit.Bev("VentFrame", StnKit.SteelDark, s, new Vector3(inX * 0.215f, 6.85f, z), new Vector3(0.04f, 0.62f, 1.0f), 0.01f);
                for (int k = 0; k < 6; k++)
                    StnKit.Bev("Slat", StnKit.Steel, s, new Vector3(inX * 0.24f, 6.62f + k * 0.09f, z), new Vector3(0.02f, 0.025f, 0.9f), 0.004f, Quaternion.Euler(0, 0, 35f * side));
            }
            StnKit.Bake(s);
        }

        // ================================================================ coffered ceiling and the fluorescent banks
        IEnumerable<int> BuildCeiling()
        {
            var concDark = Mats.Stone(Palette.Stone, Color.black, Surface.Concrete, 0.1f);
            var slab = StnKit.Group("Ceiling", root, new Vector3(0, 8.1f, 8f));
            var ss = StnKit.Group("Static", slab, Vector3.zero);
            StnKit.Bev("Slab", concDark, ss, new Vector3(0, 0.05f, 0), new Vector3(11f, 0.3f, 16f), 0.01f);
            StnKit.Bake(ss);

            float[] rows = { 2.5f, 6f, 9.5f, 13f };
            float[] xs = { -3.75f, -1.25f, 1.25f, 3.75f };
            var diffuserMat = Mats.Glow(Color.white);
            for (int i = 0; i < rows.Length; i++)
            {
                var g = StnKit.Group("CeilRow" + i, root, new Vector3(0, 7.7f, rows[i]));
                var s = StnKit.Group("Static", g, Vector3.zero);
                StnKit.Bev("BeamX", concDark, s, new Vector3(0, 0.01f, -1.75f), new Vector3(11f, 0.62f, 0.3f), 0.03f);
                if (i == rows.Length - 1) StnKit.Bev("BeamX", concDark, s, new Vector3(0, 0.01f, 1.75f), new Vector3(11f, 0.62f, 0.3f), 0.03f);
                foreach (float bx in new[] { -5f, -2.5f, 0f, 2.5f, 5f })
                    StnKit.Bev("BeamZ", concDark, s, new Vector3(bx, 0.01f, 0), new Vector3(0.3f, 0.62f, 3.22f), 0.03f);
                for (int j = 0; j < xs.Length; j++)
                {
                    float x = xs[j];
                    // Troffer: enamel reflector housing, end caps, side rails, louvre blades, suspension rods.
                    StnKit.Bev("Housing", StnKit.PaintPale, s, new Vector3(x, -0.1f, 0), new Vector3(1.5f, 0.08f, 0.36f), 0.012f);
                    foreach (float e in new[] { -0.745f, 0.745f })
                        StnKit.Bev("Cap", StnKit.SteelDark, s, new Vector3(x + e, -0.118f, 0), new Vector3(0.03f, 0.07f, 0.34f), 0.006f);
                    foreach (float e in new[] { -0.155f, 0.155f })
                        StnKit.Bev("Rail", StnKit.Steel, s, new Vector3(x, -0.15f, e), new Vector3(1.46f, 0.025f, 0.012f), 0.003f);
                    for (int k = 0; k < 5; k++)
                        StnKit.Bev("Louvre", StnKit.SteelDark, s, new Vector3(x - 0.56f + k * 0.28f, -0.152f, 0), new Vector3(0.012f, 0.035f, 0.3f), 0.003f);
                    foreach (float e in new[] { -0.6f, 0.6f })
                        StnKit.Pipe("Rod", StnKit.SteelDark, s, new Vector3(x + e, -0.06f, 0), new Vector3(x + e, 0.27f, 0), 0.006f, 6);

                    var diffuser = StnKit.Bev("Diffuser", diffuserMat, g, new Vector3(x, -0.137f, 0), new Vector3(1.42f, 0.012f, 0.28f), 0.004f).GetComponent<MeshRenderer>();
                    var flare = Fixtures.Flare("TubeFlare", g, new Vector3(x, -0.2f, 0), Color.white, 1.05f).GetComponent<MeshRenderer>();
                    var pool = StnKit.Pool("FloorPool", g, new Vector3(x, -7.688f, 0), Color.white, new Vector2(2.6f, 1.2f));
                    var l = new Lamp
                    {
                        kind = LampKind.Tube, diffuser = diffuser, flare = flare, pool = pool, row = i,
                        dOn = new Color(0.9f, 0.95f, 1f) * 1.35f, dOff = new Color(0.1f, 0.105f, 0.11f), flareC = Cold * 0.36f, poolC = Cold * 0.075f,
                        local = new Vector3(x, 7.55f, rows[i]), mode = LampMode.Off,
                        baseFault = (i * 4 + j) % 5 == 2 ? 0.35f : 0.02f,
                        ballast = (i == 1 && j == 1) || (i == 2 && j == 2)
                    };
                    l.faultRate = l.baseFault;
                    if ((i + j) % 2 == 0)
                    {
                        // volumetric shafts only on the middle rows (in view, but not filling the screen overhead)
                        if (i == 1 || i == 2)
                        {
                            l.shaft = Build.Shaft("Shaft", g, new Vector3(x, -0.17f, 0), Vector3.down, 6.9f, 1.35f, Cold, 1f, 0.32f).GetComponent<MeshRenderer>();
                            l.shaftC = Cold; l.shaftI = 0.16f;
                            if (j < 2) Build.Motes("ShaftMotes", g, new Vector3(x, -3.4f, 0), new Vector3(1.4f, 4f, 1.4f), Cold * 0.5f, 4f);
                        }
                        var pl = new GameObject("TubeLight").AddComponent<Light>();
                        pl.transform.SetParent(g, false);
                        pl.transform.localPosition = new Vector3(x, -0.55f, 0);
                        pl.type = LightType.Point; pl.color = new Color(0.85f, 0.9f, 1f); pl.range = 7.5f; pl.intensity = 0f; pl.shadows = LightShadows.None;
                        l.light = pl; l.lightI = 1.15f;
                    }
                    lamps.Add(l);
                }
                StnKit.Bake(s);
                yield return 0;
            }
        }

        // ================================================================ columns and emergency beacons
        IEnumerable<int> BuildColumns()
        {
            var concCol = Mats.Stone(Palette.StoneLight * 1.05f, Color.black, Surface.Concrete, 0.14f);
            var concDark = Mats.Stone(Palette.Stone, Color.black, Surface.Concrete, 0.1f);
            var capital = StnKit.Frustum(0.8f, 0.8f, 1.5f, 1.5f, 0.75f);
            int n = 0;
            foreach (float z in new[] { 3f, 6.5f, 10f, 13.5f })
                foreach (float side in new[] { -1f, 1f })
                {
                    n++;
                    var g = StnKit.Group("Column", root, new Vector3(side * 3.6f, 0, z));
                    var s = StnKit.Group("Static", g, Vector3.zero);
                    float inX = -side;
                    StnKit.Bev("Plinth", concDark, s, new Vector3(0, 0.18f, 0), new Vector3(1.1f, 0.36f, 1.1f), 0.04f);
                    StnKit.Bev("ShaftLow", concCol, s, new Vector3(0, 1.365f, 0), new Vector3(0.8f, 2.01f, 0.8f), 0.05f, null, true);
                    StnKit.Bev("Reveal", concDark, s, new Vector3(0, 2.4f, 0), new Vector3(0.74f, 0.06f, 0.74f), 0.01f);
                    StnKit.Bev("ShaftHigh", concCol, s, new Vector3(0, 4.54f, 0), new Vector3(0.8f, 4.22f, 0.8f), 0.05f, null, true);
                    Build.Shape("Capital", capital, concCol, s, new Vector3(0, 6.65f, 0), Vector3.one);
                    StnKit.Text("ColNo", g, new Vector3(inX * 0.404f, 1.95f, 0), Quaternion.Euler(0, side < 0 ? -90 : 90, 0),
                        "S7 · C" + n, 0.012f, new Color(0.45f, 0.45f, 0.42f));
                    if (z == 6.5f && side < 0)
                    {
                        // Spalled corner: the concrete broken away, rebar showing, rubble at the foot.
                        Build.Shape("Spall", Meshes.Rock(3), concDark, s, new Vector3(inX * 0.36f, 1.25f, -0.36f), new Vector3(0.32f, 0.5f, 0.3f), Quaternion.Euler(10, 40, 5));
                        for (int r = 0; r < 3; r++)
                            Build.Shape("RebarRod", StnKit.TubePath(new[] { new Vector3(inX * 0.33f, 0.95f, -0.3f + r * 0.08f), new Vector3(inX * 0.36f, 1.25f, -0.32f + r * 0.08f),
                                new Vector3(inX * 0.46f, 1.5f, -0.38f + r * 0.1f) }, 0.007f, 6), StnKit.SteelDark, s, Vector3.zero, Vector3.one);
                        for (int r = 0; r < 5; r++)
                            Build.Shape("Rubble", Meshes.Rock(10 + r), concDark, s, new Vector3(inX * (0.55f + r * 0.08f), 0.05f, -0.5f + r * 0.18f),
                                Vector3.one * (0.08f + r % 3 * 0.05f), Quaternion.Euler(r * 40, r * 70, 0));
                    }
                    if (z == 6.5f || z == 10f)
                    {
                        // Wall bracket carrying a rotating beacon toward the hall.
                        StnKit.Bev("BeaconPlate", StnKit.SteelDark, s, new Vector3(inX * 0.41f, 3.45f, 0), new Vector3(0.02f, 0.26f, 0.2f), 0.004f);
                        StnKit.Bev("BeaconArm", StnKit.SteelDark, s, new Vector3(inX * 0.5f, 3.38f, 0), new Vector3(0.18f, 0.03f, 0.07f), 0.006f);
                        AddBeacon(g, s, new Vector3(inX * 0.58f, 3.4f, 0), z == 6.5f);
                    }
                    StnKit.Bake(s);
                    if (n % 2 == 0) yield return 0;
                }
        }

        /// <summary>Rotating emergency beacon: base, red glass dome in a wire cage, a spinning reflector throwing two beams.</summary>
        void AddBeacon(Transform g, Transform staticParent, Vector3 basePos, bool withLight)
        {
            StnKit.Cyl("BeaconBase", StnKit.SteelDark, staticParent, basePos + Vector3.up * 0.025f, 0.075f, 0.05f, 0.006f);
            for (int k = 0; k < 3; k++)
                StnKit.Ring("Cage", StnKit.Steel, staticParent, basePos + Vector3.up * (0.08f + k * 0.045f), 0.072f - k * 0.008f, 0.004f, null, 16, 4);
            for (int k = 0; k < 4; k++)
            {
                var q = Quaternion.Euler(0, k * 90f + 45f, 0);
                StnKit.Bev("CageBar", StnKit.Steel, staticParent, basePos + Vector3.up * 0.11f + q * new Vector3(0, 0, 0.07f), new Vector3(0.006f, 0.12f, 0.006f), 0.001f, q);
            }
            var dome = Build.Shape("Dome", Meshes.Sphere, StnKit.Lens(Emergency), g, basePos + Vector3.up * 0.11f, new Vector3(0.12f, 0.14f, 0.12f)).GetComponent<MeshRenderer>();
            var head = new GameObject("Reflector").transform;
            head.SetParent(g, false);
            head.localPosition = basePos + Vector3.up * 0.11f;
            var flare = Fixtures.Flare("BeaconFlare", head, new Vector3(0, 0, 0.035f), Color.white, 0.9f).GetComponent<MeshRenderer>();
            var beam = Build.Shaft("Beam", head, new Vector3(0, 0, 0.03f), Vector3.forward, 4.2f, 0.75f, Emergency, 1f, 0.05f).GetComponent<MeshRenderer>();
            var b = new Beacon { head = head, dome = dome, flare = flare, beams = new Renderer[] { beam }, angle = Random.value * 360f };
            if (withLight)
            {
                var l = new GameObject("BeaconLight").AddComponent<Light>();
                l.transform.SetParent(g, false);
                l.transform.localPosition = basePos + Vector3.up * 0.11f;
                l.type = LightType.Point; l.color = Emergency; l.range = 5.5f; l.intensity = 0f; l.shadows = LightShadows.None;
                b.light = l; b.lightI = 2.2f;
            }
            beacons.Add(b);
        }

        // ================================================================ containment cell 07
        void BuildCell()
        {
            var conc = Mats.Stone(Palette.StoneLight * 1.08f, Color.black, Surface.Concrete, 0.12f);
            var concDark = Mats.Stone(Palette.Stone, Color.black, Surface.Concrete, 0.1f);
            var inner = Mats.Stone(Palette.Stone * 0.9f, Emergency * 0.02f, Surface.Concrete, 0.1f, Emergency * 0.15f, 0f, Emergency * 0.9f);
            cell = StnKit.Group("Cell", root, new Vector3(2.6f, 0, 7.0f), 16f);
            var s = StnKit.Group("Static", cell, Vector3.zero);

            // Front wall around the door opening (x -0.35..1.05) and a narrow observation window (x 1.32..1.66).
            StnKit.Bev("WallL", conc, s, new Vector3(-1.075f, 2.2f, 0), new Vector3(1.45f, 4.4f, 0.8f), 0.03f, null, true);
            StnKit.Bev("Lintel", conc, s, new Vector3(0.35f, 3.8f, 0), new Vector3(1.4f, 1.2f, 0.8f), 0.03f, null, true);
            StnKit.Bev("Pier", conc, s, new Vector3(1.185f, 2.2f, 0), new Vector3(0.27f, 4.4f, 0.8f), 0.03f, null, true);
            StnKit.Bev("SillWall", conc, s, new Vector3(1.49f, 0.65f, 0), new Vector3(0.34f, 1.3f, 0.8f), 0.02f, null, true);
            StnKit.Bev("HeadWall", conc, s, new Vector3(1.49f, 3.35f, 0), new Vector3(0.34f, 2.1f, 0.8f), 0.02f, null, true);
            StnKit.Bev("PierR", conc, s, new Vector3(1.73f, 2.2f, 0), new Vector3(0.14f, 4.4f, 0.8f), 0.02f, null, true);
            // Stepped architrave, canopy hood, threshold, the door's floor track and overhead rail.
            StnKit.Bev("JambL", concDark, s, new Vector3(-0.45f, 1.7f, -0.46f), new Vector3(0.2f, 3.4f, 0.12f), 0.02f);
            StnKit.Bev("JambR", concDark, s, new Vector3(1.15f, 1.7f, -0.46f), new Vector3(0.2f, 3.4f, 0.12f), 0.02f);
            StnKit.Bev("Head", concDark, s, new Vector3(0.35f, 3.3f, -0.46f), new Vector3(1.8f, 0.2f, 0.12f), 0.02f);
            StnKit.Bev("Canopy", conc, s, new Vector3(0, 4.55f, -0.3f), new Vector3(4.4f, 0.3f, 1.4f), 0.04f);
            StnKit.Bev("Fascia", concDark, s, new Vector3(0, 4.42f, -0.98f), new Vector3(4.4f, 0.08f, 0.06f), 0.01f);
            StnKit.Bev("Threshold", concDark, s, new Vector3(0.35f, 0.025f, -0.1f), new Vector3(1.6f, 0.05f, 1.0f), 0.01f);
            StnKit.Bev("Track", StnKit.Steel, s, new Vector3(-0.5f, 0.015f, -0.64f), new Vector3(3.5f, 0.03f, 0.06f), 0.005f);
            StnKit.Bev("Rail", StnKit.SteelDark, s, new Vector3(-0.5f, 3.55f, -0.64f), new Vector3(3.6f, 0.14f, 0.12f), 0.01f);
            foreach (float x in new[] { -1.7f, -0.6f, 0.9f })
                StnKit.Bev("RailBracket", StnKit.SteelDark, s, new Vector3(x, 3.55f, -0.49f), new Vector3(0.1f, 0.1f, 0.2f), 0.008f);
            foreach (float y in new[] { 0.62f, 1.72f, 2.82f })
                StnKit.Bev("Keeper", StnKit.SteelDark, s, new Vector3(1.17f, y, -0.575f), new Vector3(0.12f, 0.12f, 0.11f), 0.01f);
            // window frame
            StnKit.Bev("WinFrameL", StnKit.SteelDark, s, new Vector3(1.33f, 1.8f, -0.41f), new Vector3(0.03f, 1.04f, 0.04f), 0.005f);
            StnKit.Bev("WinFrameR", StnKit.SteelDark, s, new Vector3(1.65f, 1.8f, -0.41f), new Vector3(0.03f, 1.04f, 0.04f), 0.005f);
            StnKit.Bev("WinFrameT", StnKit.SteelDark, s, new Vector3(1.49f, 2.3f, -0.41f), new Vector3(0.35f, 0.03f, 0.04f), 0.005f);
            StnKit.Bev("WinFrameB", StnKit.SteelDark, s, new Vector3(1.49f, 1.3f, -0.41f), new Vector3(0.35f, 0.03f, 0.04f), 0.005f);
            // the cell body behind, lined inside with dark concrete whose cracks glow red
            StnKit.Bev("SideL", conc, s, new Vector3(-1.95f, 2.2f, 1.7f), new Vector3(0.3f, 4.4f, 2.6f), 0.03f, null, true);
            StnKit.Bev("SideR", conc, s, new Vector3(1.95f, 2.2f, 1.7f), new Vector3(0.3f, 4.4f, 2.6f), 0.03f, null, true);
            StnKit.Bev("Back", conc, s, new Vector3(0, 2.2f, 2.85f), new Vector3(4.2f, 4.4f, 0.3f), 0.03f, null, true);
            StnKit.Bev("Roof", conc, s, new Vector3(0, 4.55f, 1.7f), new Vector3(4.2f, 0.3f, 2.6f), 0.03f);
            StnKit.Bev("LineL", inner, s, new Vector3(-1.78f, 2.2f, 1.6f), new Vector3(0.04f, 4.4f, 2.4f), 0.01f);
            StnKit.Bev("LineR", inner, s, new Vector3(1.78f, 2.2f, 1.6f), new Vector3(0.04f, 4.4f, 2.4f), 0.01f);
            StnKit.Bev("LineB", inner, s, new Vector3(0, 2.2f, 2.68f), new Vector3(3.5f, 4.4f, 0.04f), 0.01f);
            StnKit.Bev("LineT", inner, s, new Vector3(0, 4.38f, 1.6f), new Vector3(3.5f, 0.04f, 2.4f), 0.01f);
            StnKit.Bev("LineF", inner, s, new Vector3(0, 0.012f, 1.5f), new Vector3(3.5f, 0.024f, 2.5f), 0.004f);
            // restraint plinth and broken shackles where it was held
            Build.Shape("Restraint", StnKit.Frustum(0.9f, 0.9f, 0.7f, 0.7f, 0.35f), concDark, s, new Vector3(0.35f, 0, 1.6f), Vector3.one);
            for (int k = 0; k < 4; k++)
            {
                var q = Quaternion.Euler(0, k * 90f + 20f, 0);
                StnKit.Bev("Shackle", StnKit.SteelDark, s, new Vector3(0.35f, 0.03f, 1.6f) + q * new Vector3(0, 0, 0.75f), new Vector3(0.18f, 0.06f, 0.1f), 0.01f, q);
            }
            // conduits from the cell up into the ceiling
            StnKit.Pipe("Conduit", StnKit.PaintDark, s, new Vector3(-1.0f, 4.7f, 1.0f), new Vector3(-1.0f, 7.45f, 1.0f), 0.08f);
            StnKit.Pipe("Conduit", StnKit.Steel, s, new Vector3(1.3f, 4.7f, 2.1f), new Vector3(1.3f, 7.45f, 2.1f), 0.06f);
            // status plate above the door
            StnKit.Bev("StatusPlate", StnKit.SteelDark, s, new Vector3(0.35f, 4.0f, -0.42f), new Vector3(0.9f, 0.36f, 0.04f), 0.008f);
            StnKit.Text("CellName", cell, new Vector3(0.35f, 4.1f, -0.445f), Quaternion.identity, "CONTAINMENT  07", 0.0055f, new Color(0.62f, 0.62f, 0.58f));
            // rubble already cracked off the portal
            for (int r = 0; r < 6; r++)
                Build.Shape("Rubble", Meshes.Rock(r + 4), concDark, s, new Vector3(-0.9f + r * 0.45f, 0.04f, -1.0f - (r % 3) * 0.3f),
                    Vector3.one * (0.06f + (r % 3) * 0.04f), Quaternion.Euler(r * 33, r * 77, 0));
            AddBeacon(cell, s, new Vector3(-1.35f, 4.7f, -0.75f), true);
            StnKit.Bake(s);

            // status lamps
            doorLamps = new Renderer[3];
            for (int k = 0; k < 3; k++)
            {
                StnKit.Ring("LampBezel", StnKit.Machined, cell, new Vector3(0.1f + k * 0.25f, 3.93f, -0.445f), 0.026f, 0.005f, Quaternion.Euler(90, 0, 0), 14, 5);
                doorLamps[k] = Build.Shape("StatusLamp", Meshes.Sphere, StnKit.Lens(Palette.Yellow), cell, new Vector3(0.1f + k * 0.25f, 3.93f, -0.45f), new Vector3(0.04f, 0.04f, 0.02f)).GetComponent<MeshRenderer>();
            }

            // The blast door: painted steel slab, raised frame, ribs, kick plate, vision slot, stencil, locking wheel,
            // three bolts into the keepers, trolleys riding the overhead rail.
            var door = StnKit.Group("ContDoor", cell, new Vector3(0.35f, 1.72f, -0.64f));
            containmentDoor = door;
            doorHome = door.localPosition;
            var ds = StnKit.Group("Static", door, Vector3.zero);
            var doorPaint = StnKit.Lit(new Color(0.3f, 0.32f, 0.31f), Color.black, 0.4f);
            StnKit.Bev("Slab", doorPaint, ds, Vector3.zero, new Vector3(1.6f, 3.32f, 0.16f), 0.02f, null, true);
            StnKit.Bev("FrameT", StnKit.Steel, ds, new Vector3(0, 1.6f, -0.09f), new Vector3(1.6f, 0.12f, 0.03f), 0.008f);
            StnKit.Bev("FrameB", StnKit.Steel, ds, new Vector3(0, -1.6f, -0.09f), new Vector3(1.6f, 0.12f, 0.03f), 0.008f);
            StnKit.Bev("FrameL", StnKit.Steel, ds, new Vector3(-0.74f, 0, -0.09f), new Vector3(0.12f, 3.32f, 0.03f), 0.008f);
            StnKit.Bev("FrameR", StnKit.Steel, ds, new Vector3(0.74f, 0, -0.09f), new Vector3(0.12f, 3.32f, 0.03f), 0.008f);
            StnKit.Bev("Rib", StnKit.Steel, ds, new Vector3(0, 0.55f, -0.1f), new Vector3(1.36f, 0.1f, 0.05f), 0.01f);
            StnKit.Bev("Rib", StnKit.Steel, ds, new Vector3(0, -0.55f, -0.1f), new Vector3(1.36f, 0.1f, 0.05f), 0.01f);
            StnKit.Bev("Kick", StnKit.HazardPaint, ds, new Vector3(0, -1.36f, -0.086f), new Vector3(1.36f, 0.34f, 0.012f), 0.004f);
            StnKit.Bev("SlotFrame", StnKit.SteelDark, ds, new Vector3(0, 0.95f, -0.088f), new Vector3(0.44f, 0.15f, 0.02f), 0.005f);
            StnKit.Bev("Handle", StnKit.Machined, ds, new Vector3(-0.64f, -0.1f, -0.15f), new Vector3(0.035f, 0.6f, 0.035f), 0.008f);
            foreach (float y in new[] { -0.36f, 0.16f })
                StnKit.Bev("Standoff", StnKit.Machined, ds, new Vector3(-0.64f, y, -0.12f), new Vector3(0.03f, 0.03f, 0.06f), 0.005f);
            foreach (float x in new[] { -0.55f, 0.55f })
            {
                StnKit.Bev("Trolley", StnKit.SteelDark, ds, new Vector3(x, 1.73f, 0), new Vector3(0.16f, 0.2f, 0.1f), 0.01f);
                StnKit.Cyl("TrolleyWheel", StnKit.Machined, ds, new Vector3(x, 1.83f, 0), 0.05f, 0.04f, 0.006f, null, 14, true);
            }
            for (int k = 0; k < 10; k++)
                StnKit.Cyl("Rivet", StnKit.Machined, ds, new Vector3(-0.6f + k * 0.133f, 1.6f, -0.107f), 0.012f, 0.008f, 0.003f, null, 8, true);
            StnKit.Bake(ds);
            StnKit.Text("Stencil", door, new Vector3(0, 1.2f, -0.1f), Quaternion.identity, "07", 0.05f, new Color(0.6f, 0.6f, 0.56f));
            slotGlow = StnKit.Bev("SlotGlow", Mats.Glow(Color.white), door, new Vector3(0, 0.95f, -0.1f), new Vector3(0.34f, 0.06f, 0.004f), 0.001f).GetComponent<MeshRenderer>();
            doorWheel = StnKit.Group("Wheel", door, new Vector3(0, -0.12f, -0.13f));
            StnKit.Ring("Rim", StnKit.Machined, doorWheel, Vector3.zero, 0.2f, 0.02f, Quaternion.Euler(90, 0, 0), 28, 8);
            for (int k = 0; k < 4; k++)
                StnKit.Bev("Spoke", StnKit.Steel, doorWheel, Vector3.zero, new Vector3(0.4f, 0.025f, 0.02f), 0.005f, Quaternion.Euler(0, 0, k * 45f));
            StnKit.Cyl("Hub", StnKit.Steel, doorWheel, Vector3.zero, 0.05f, 0.06f, 0.008f, null, 16, true);
            for (int k = 0; k < 6; k++)
            {
                float a = k / 6f * Mathf.PI * 2f;
                Build.Shape("Knob", StnKit.ChamferCylinder(0.016f, 0.04f, 0.006f, 10, true), StnKit.Bakelite, doorWheel, new Vector3(Mathf.Cos(a) * 0.2f, Mathf.Sin(a) * 0.2f, -0.02f), Vector3.one);
            }
            StnKit.Bake(doorWheel);
            bolts = new Transform[3];
            boltHome = new Vector3[3];
            for (int k = 0; k < 3; k++)
            {
                bolts[k] = StnKit.Bev("Bolt", StnKit.Machined, door, new Vector3(0.86f, -1.1f + k * 1.1f, -0.02f), new Vector3(0.32f, 0.07f, 0.07f), 0.012f).transform;
                boltHome[k] = bolts[k].localPosition;
            }

            // Window glass (it will blow out), the red interior glow and light, the restraint rings, interior haze.
            var glass = Build.Shape("Glass", Meshes.QuadMesh, StnKit.Glass(new Color(0.55f, 0.7f, 0.8f) * 0.16f), cell, new Vector3(1.49f, 1.8f, -0.1f), new Vector3(0.33f, 0.99f, 1f));
            glassParts.Add(glass);
            cellLight = new GameObject("CellLight").AddComponent<Light>();
            cellLight.transform.SetParent(cell, false);
            cellLight.transform.localPosition = new Vector3(0.35f, 3.0f, 1.5f);
            cellLight.type = LightType.Point; cellLight.color = Emergency; cellLight.range = 4.8f; cellLight.intensity = 0f; cellLight.shadows = LightShadows.None;
            cellHalo = StnKit.Halo("CellGlow", cell, new Vector3(0.35f, 1.7f, 1.7f), Color.white, 2.2f);
            var ring1 = StnKit.Ring("RestraintRing", StnKit.Brass, cell, new Vector3(0.35f, 1.5f, 1.6f), 0.55f, 0.035f, Quaternion.Euler(70, 0, 15), 32, 8);
            var sp1 = ring1.AddComponent<StnSpin>(); sp1.axis = Vector3.forward; sp1.speed = 9f; sp1.wobble = 6f;
            var ring2 = StnKit.Ring("RestraintRing", StnKit.Steel, cell, new Vector3(0.35f, 1.05f, 1.6f), 0.45f, 0.03f, Quaternion.Euler(-60, 40, 0), 28, 8, 250f);
            var sp2 = ring2.AddComponent<StnSpin>(); sp2.axis = Vector3.up; sp2.speed = -6f; sp2.wobble = 9f;
            var haze = Build.Particles("CellHaze", cell, new Color(0.55f, 0.08f, 0.05f, 0.22f), 0.9f, 0.03f, 5f, 5f, 0.8f, true);
            haze.transform.localPosition = new Vector3(0.35f, 1.4f, 1.6f);
            var hm = haze.main; hm.maxParticles = 30; hm.startSize = new ParticleSystem.MinMaxCurve(0.6f, 1.2f);
            haze.Play();

            // After the breach: red light spilling out of the doorway onto the floor, mist pouring over the threshold.
            spillShaft = Build.Shaft("Spill", cell, new Vector3(0.35f, 3.1f, -0.3f), new Vector3(0, -0.72f, -1f), 4.4f, 1.7f, Emergency, 1f, 0.45f).GetComponent<MeshRenderer>();
            StnKit.ShaftLevel(spillShaft, Emergency, 0f);
            spillPool = StnKit.Pool("SpillPool", cell, new Vector3(0.35f, 0.014f, -1.7f), Color.white, new Vector2(1.9f, 3.2f));
            StnKit.Tint(spillPool, Color.black);
            spillMist = Build.Particles("SpillMist", cell, new Color(0.6f, 0.1f, 0.06f, 0.2f), 0.7f, 0.25f, 4f, 0f, 0.4f, true);
            spillMist.transform.localPosition = new Vector3(0.35f, 0.15f, -0.4f);
            spillMist.transform.localRotation = Quaternion.Euler(0, 180f, 0);
            var smsh = spillMist.shape; smsh.shapeType = ParticleSystemShapeType.Box; smsh.scale = new Vector3(1.2f, 0.2f, 0.2f);
            var smm = spillMist.main; smm.maxParticles = 50; smm.startSize = new ParticleSystem.MinMaxCurve(0.5f, 1.0f); smm.gravityModifier = 0.01f;
            spillMist.Play();

            cellAttractor = StnKit.Group("CellPull", cell, new Vector3(0.35f, 0.4f, 0.6f));
            klaxonSrc = StnKit.LoopSource(cell, new Vector3(0.35f, 4.2f, -0.6f), StnKit.Klaxon, 0f, 0.8f, 3f);
        }

        // ================================================================ office: cabinets, desk, the floating chair
        void BuildOffice()
        {
            var bank = StnKit.Group("Cabinets", root, new Vector3(-3.3f, 0, 7.4f), -24f);
            var bs = StnKit.Group("Static", bank, Vector3.zero);
            for (int i = 0; i < 5; i++)
            {
                if (i == 3) continue;
                Cabinet(bs, new Vector3(-1.0f + i * 0.5f, 0, 0), Quaternion.identity, i == 1 ? 2 : -1);
            }
            // one toppled forward out of its slot, face down, its files fanned out across the floor
            Cabinet(bs, new Vector3(0.5f, 0.335f, -0.36f), Quaternion.Euler(-90, 14, 0), -1);
            for (int k = 0; k < 9; k++)
                StnKit.Bev("Spill", StnKit.Paper(k), bs, new Vector3(0.95f + k * 0.09f + (k % 2) * 0.05f, 0.004f + k * 0.0004f, -0.55f - (k % 3) * 0.35f),
                    new Vector3(0.21f, 0.297f, 0.0015f), 0.0004f, Quaternion.Euler(90, k * 47f, 0));
            var col = new GameObject("Collider").AddComponent<BoxCollider>();
            col.transform.SetParent(bank, false);
            col.center = new Vector3(0, 0.665f, 0); col.size = new Vector3(2.5f, 1.33f, 0.62f);
            StnKit.Bake(bs);

            // The desk, angled toward the hall: drawer pedestals, blotter, files, a telephone off the hook, a knocked-over
            // mug, a tape recorder whose reels still turn, and a warm desk lamp (the hall's one warm light).
            var desk = StnKit.Group("Desk", root, new Vector3(2.85f, 0, 4.3f), 33f);
            var ks = StnKit.Group("Static", desk, Vector3.zero);
            StnKit.Bev("Top", StnKit.Wood, ks, new Vector3(0, 0.735f, 0), new Vector3(1.5f, 0.035f, 0.75f), 0.006f, null, true);
            StnKit.Bev("Band", StnKit.SteelDark, ks, new Vector3(0, 0.705f, 0), new Vector3(1.52f, 0.03f, 0.77f), 0.006f);
            foreach (float x in new[] { -0.53f, 0.53f })
            {
                StnKit.Bev("Pedestal", StnKit.Paint, ks, new Vector3(x, 0.35f, 0), new Vector3(0.42f, 0.7f, 0.7f), 0.01f, null, true);
                for (int k = 0; k < 3; k++)
                {
                    float y = 0.13f + k * 0.205f;
                    StnKit.Bev("Drawer", StnKit.PaintPale, ks, new Vector3(x, y, -0.36f), new Vector3(0.38f, 0.185f, 0.02f), 0.005f);
                    StnKit.Bev("Pull", StnKit.Machined, ks, new Vector3(x, y + 0.04f, -0.378f), new Vector3(0.1f, 0.016f, 0.018f), 0.004f);
                }
            }
            StnKit.Bev("Modesty", StnKit.Paint, ks, new Vector3(0, 0.45f, 0.33f), new Vector3(0.66f, 0.5f, 0.02f), 0.005f);
            StnKit.Bev("Blotter", StnKit.Lit(new Color(0.14f, 0.22f, 0.18f), Color.black, 0.2f), ks, new Vector3(0.05f, 0.756f, -0.05f), new Vector3(0.55f, 0.006f, 0.38f), 0.002f);
            for (int f = 0; f < 3; f++)
                StnKit.Bev("Folder", StnKit.Manila, ks, new Vector3(-0.47f, 0.761f + f * 0.013f, 0.08f), new Vector3(0.24f, 0.012f, 0.32f), 0.003f, Quaternion.Euler(0, f * 7f - 5f, 0));
            for (int p = 0; p < 4; p++)
                StnKit.Bev("Sheet", StnKit.Paper(p), ks, new Vector3(0.02f + p * 0.07f, 0.7605f + p * 0.0005f, -0.06f + p * 0.03f), new Vector3(0.21f, 0.297f, 0.0015f), 0.0004f,
                    Quaternion.Euler(90, p * 23f - 20f, 0));
            StnKit.Bev("Phone", StnKit.Bakelite, ks, new Vector3(0.45f, 0.79f, 0.14f), new Vector3(0.2f, 0.07f, 0.17f), 0.025f);
            StnKit.Cyl("Dial", StnKit.Machined, ks, new Vector3(0.45f, 0.83f, 0.11f), 0.045f, 0.01f, 0.003f, Quaternion.Euler(-25, 0, 0), 18);
            StnKit.Bev("Handset", StnKit.Bakelite, ks, new Vector3(0.63f, 0.772f, -0.12f), new Vector3(0.05f, 0.03f, 0.2f), 0.012f, Quaternion.Euler(0, 40, 0));
            StnKit.Bev("Earpiece", StnKit.Bakelite, ks, new Vector3(0.57f, 0.78f, -0.19f), new Vector3(0.07f, 0.045f, 0.06f), 0.015f, Quaternion.Euler(0, 40, 0));
            StnKit.Bev("Mouthpiece", StnKit.Bakelite, ks, new Vector3(0.69f, 0.78f, -0.05f), new Vector3(0.07f, 0.045f, 0.06f), 0.015f, Quaternion.Euler(0, 40, 0));
            StnKit.Cyl("Mug", StnKit.Ceramic, ks, new Vector3(-0.12f, 0.795f, 0.24f), 0.04f, 0.09f, 0.004f, Quaternion.Euler(0, 30, 90), 14);
            StnKit.Bev("Recorder", StnKit.PaintDark, ks, new Vector3(-0.42f, 0.805f, -0.18f), new Vector3(0.36f, 0.09f, 0.24f), 0.015f);
            var lampGreen = StnKit.Lit(new Color(0.2f, 0.3f, 0.24f), Color.black, 0.5f);
            StnKit.Cyl("LampBase", lampGreen, ks, new Vector3(0.55f, 0.766f, -0.22f), 0.07f, 0.025f, 0.006f, null, 16);
            StnKit.Pipe("LampArmLow", StnKit.Machined, ks, new Vector3(0.55f, 0.78f, -0.22f), new Vector3(0.53f, 1.07f, -0.16f), 0.008f, 8);
            StnKit.Pipe("LampArmHigh", StnKit.Machined, ks, new Vector3(0.53f, 1.07f, -0.16f), new Vector3(0.33f, 1.0f, -0.06f), 0.008f, 8);
            StnKit.Cyl("LampHead", lampGreen, ks, new Vector3(0.31f, 0.985f, -0.05f), 0.065f, 0.09f, 0.006f, Quaternion.Euler(-12, 0, 22), 16);
            Chair(ks, new Vector3(-0.15f, 0.22f, -0.8f), Quaternion.Euler(0, 40, 84));
            StnKit.Bake(ks);
            foreach (float x in new[] { -0.48f, -0.34f })
            {
                var reel = StnKit.Group("Reel", desk, new Vector3(x, 0.856f, -0.18f));
                StnKit.Cyl("Disc", StnKit.Machined, reel, Vector3.zero, 0.06f, 0.008f, 0.002f, null, 18);
                StnKit.Ring("Tape", StnKit.Bakelite, reel, Vector3.up * 0.004f, 0.035f, 0.012f, null, 16, 5);
                StnKit.Cyl("Hub", StnKit.Brass, reel, Vector3.up * 0.008f, 0.012f, 0.012f, 0.003f, null, 10);
                for (int k = 0; k < 3; k++) StnKit.Bev("Spoke", StnKit.Steel, reel, Vector3.up * 0.005f, new Vector3(0.1f, 0.003f, 0.01f), 0.001f, Quaternion.Euler(0, k * 60f, 0));
                StnKit.Bake(reel);
                var spin = reel.gameObject.AddComponent<StnSpin>(); spin.speed = x < -0.4f ? -28f : -21f;
            }
            var bulb = Build.Shape("Bulb", Meshes.Sphere, Mats.Glow(Color.white), desk, new Vector3(0.31f, 0.94f, -0.05f), Vector3.one * 0.045f).GetComponent<MeshRenderer>();
            var dflare = Fixtures.Flare("LampFlare", desk, new Vector3(0.31f, 0.925f, -0.05f), Color.white, 0.55f).GetComponent<MeshRenderer>();
            var dpool = StnKit.Pool("LampPool", desk, new Vector3(0.22f, 0.758f, -0.03f), Color.white, new Vector2(0.75f, 0.6f));
            var dl = new GameObject("DeskLight").AddComponent<Light>();
            dl.transform.SetParent(desk, false);
            dl.transform.localPosition = new Vector3(0.31f, 0.88f, -0.05f);
            dl.type = LightType.Point; dl.color = Warm; dl.range = 2.6f; dl.intensity = 0f; dl.shadows = LightShadows.None;
            lamps.Add(new Lamp
            {
                kind = LampKind.Desk, diffuser = bulb, flare = dflare, pool = dpool, light = dl, lightI = 1.4f,
                dOn = new Color(1f, 0.78f, 0.5f) * 1.2f, dOff = new Color(0.08f, 0.06f, 0.05f), flareC = Warm * 0.55f, poolC = Warm * 0.18f,
                local = desk.localPosition + new Vector3(0, 0.94f, 0), mode = LampMode.On, cap = 1f, faultRate = 0.08f, baseFault = 0.08f
            });
            var dcol = new GameObject("Collider").AddComponent<BoxCollider>();
            dcol.transform.SetParent(desk, false);
            dcol.center = new Vector3(0, 0.38f, 0); dcol.size = new Vector3(1.5f, 0.76f, 0.75f);
        }

        /// <summary>Four-drawer filing cabinet. openDrawer: index of a drawer pulled out with hanging files, or -1.</summary>
        static void Cabinet(Transform parent, Vector3 pos, Quaternion rot, int openDrawer)
        {
            var c = StnKit.Group("Cabinet", parent, pos);
            c.localRotation = rot;
            StnKit.Bev("Body", StnKit.PaintDark, c, new Vector3(0, 0.665f, 0), new Vector3(0.47f, 1.33f, 0.62f), 0.012f);
            StnKit.Bev("Lip", StnKit.Paint, c, new Vector3(0, 1.335f, 0), new Vector3(0.48f, 0.015f, 0.63f), 0.004f);
            StnKit.Bev("Plinth", StnKit.SteelDark, c, new Vector3(0, 0.03f, -0.01f), new Vector3(0.43f, 0.06f, 0.6f), 0.004f);
            for (int k = 0; k < 4; k++)
            {
                float y = 0.075f + k * 0.31f + 0.15f;
                float out_ = k == openDrawer ? 0.34f : 0f;
                StnKit.Bev("Front", StnKit.Paint, c, new Vector3(0, y, -0.32f - out_), new Vector3(0.44f, 0.29f, 0.022f), 0.006f);
                StnKit.Bev("Pull", StnKit.Machined, c, new Vector3(0, y + 0.06f, -0.338f - out_), new Vector3(0.12f, 0.018f, 0.02f), 0.004f);
                StnKit.Bev("LabelFrame", StnKit.Brass, c, new Vector3(0, y + 0.1f, -0.333f - out_), new Vector3(0.08f, 0.034f, 0.004f), 0.001f);
                StnKit.Bev("Label", StnKit.PaintPale, c, new Vector3(0, y + 0.1f, -0.336f - out_), new Vector3(0.068f, 0.024f, 0.002f), 0.0005f);
                if (k == openDrawer)
                {
                    foreach (float sx in new[] { -0.2f, 0.2f })
                        StnKit.Bev("DrawerSide", StnKit.PaintDark, c, new Vector3(sx, y - 0.02f, -0.32f - out_ * 0.5f + 0.15f), new Vector3(0.012f, 0.24f, out_ + 0.3f), 0.003f);
                    for (int f = 0; f < 7; f++)
                        StnKit.Bev("File", f % 3 == 0 ? StnKit.Paper(f) : StnKit.Manila, c, new Vector3(-0.15f + f * 0.05f, y + 0.08f + (f % 2) * 0.03f, -0.36f - out_ * 0.5f),
                            new Vector3(0.012f, 0.27f, 0.3f), 0.002f, Quaternion.Euler(f * 3f - 8f, 0, f * 2f - 6f));
                }
            }
        }

        /// <summary>Office swivel chair (origin at the floor under its column).</summary>
        static void Chair(Transform parent, Vector3 pos, Quaternion rot)
        {
            var c = StnKit.Group("Chair", parent, pos);
            c.localRotation = rot;
            StnKit.Bev("Seat", StnKit.Fabric, c, new Vector3(0, 0.47f, 0), new Vector3(0.46f, 0.07f, 0.44f), 0.03f);
            StnKit.Bev("SeatPan", StnKit.SteelDark, c, new Vector3(0, 0.43f, 0), new Vector3(0.36f, 0.025f, 0.34f), 0.006f);
            StnKit.Bev("Back", StnKit.Fabric, c, new Vector3(0, 0.82f, 0.22f), new Vector3(0.44f, 0.46f, 0.06f), 0.03f, Quaternion.Euler(-8, 0, 0));
            StnKit.Bev("Spine", StnKit.SteelDark, c, new Vector3(0, 0.56f, 0.24f), new Vector3(0.06f, 0.3f, 0.025f), 0.006f, Quaternion.Euler(-8, 0, 0));
            foreach (float x in new[] { -0.24f, 0.24f })
            {
                StnKit.Bev("ArmPost", StnKit.SteelDark, c, new Vector3(x, 0.56f, 0.02f), new Vector3(0.025f, 0.18f, 0.03f), 0.005f);
                StnKit.Bev("ArmPad", StnKit.Rubber, c, new Vector3(x, 0.655f, 0), new Vector3(0.05f, 0.025f, 0.24f), 0.01f);
            }
            StnKit.Cyl("Column", StnKit.Machined, c, new Vector3(0, 0.27f, 0), 0.025f, 0.3f, 0.004f, null, 12);
            StnKit.Cyl("Shroud", StnKit.Rubber, c, new Vector3(0, 0.17f, 0), 0.034f, 0.12f, 0.006f, null, 12);
            for (int k = 0; k < 5; k++)
            {
                var q = Quaternion.Euler(0, k * 72f, 0);
                StnKit.Bev("Leg", StnKit.SteelDark, c, new Vector3(0, 0.075f, 0) + q * new Vector3(0, 0, 0.15f), new Vector3(0.04f, 0.03f, 0.3f), 0.008f, q);
                StnKit.Cyl("Caster", StnKit.Rubber, c, new Vector3(0, 0.03f, 0) + q * new Vector3(0, 0, 0.29f), 0.025f, 0.02f, 0.005f, q * Quaternion.Euler(0, 0, 90), 10);
            }
        }

        // ================================================================ haze, papers, hum
        void BuildAtmosphere()
        {
            // Haze kept thin and away from the player's face: it is additive overdraw on a mobile GPU.
            var haze = Build.Particles("Haze", root, new Color(0.55f, 0.58f, 0.64f, 0.12f), 1.8f, 0.03f, 10f, 4f, 1f, true);
            haze.transform.localPosition = new Vector3(0, 2.4f, 9.5f);
            var hs = haze.shape; hs.shapeType = ParticleSystemShapeType.Box; hs.scale = new Vector3(9f, 3.4f, 11f);
            var hm = haze.main; hm.maxParticles = 40; hm.startSize = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
            haze.Play();

            papers = StnPapers.Create(root, new[]
            {
                new Vector3(-2.0f, 2.4f, 5.2f), new Vector3(-2.6f, 1.7f, 6.0f), new Vector3(0.9f, 2.4f, 6.2f), new Vector3(0.2f, 3.3f, 10.8f)
            }, 34, 23);
            var chair = StnKit.Group("FloatingChair", papers.transform, new Vector3(-2.2f, 2.45f, 5.0f));
            Chair(chair, Vector3.zero, Quaternion.identity);
            chair.localRotation = Quaternion.Euler(25, 40, 12);
            StnKit.Bake(chair);
            papers.AddHeavy(chair, 0f, Quaternion.Euler(0, 55, 0));

            humSrc = StnKit.LoopSource(root, new Vector3(0, 6.5f, 6f), StnKit.Hum, 0f, 0.6f, 5f);
        }

        // ================================================================ power
        /// <summary>0: emergency only (two ballast-starved tubes, beacons, the gallery). 1..2: banks come back in
        /// order. 3: the whole hall, beacons off, mains hum. Tubes that change state ignite with a starter stutter.</summary>
        public void SetPower(int stage)
        {
            stage = Mathf.Clamp(stage, 0, 3);
            bool rising = stage > PowerStage;
            PowerStage = stage;
            float delay = 0f;
            bool any = false;
            foreach (var l in lamps)
            {
                if (l.kind == LampKind.Desk) continue;
                if (l.kind == LampKind.Gallery)
                {
                    l.cap = stage >= 3 ? 1f : 0.7f;
                    if (l.mode == LampMode.Off || l.mode == LampMode.Dead) Ignite(l, 0.4f);
                    continue;
                }
                int need = l.row == 0 ? 1 : l.row == 1 ? 2 : (l.row == 2 && l.local.x < 0f) ? 2 : 3;
                bool on = stage >= need;
                if (on || l.ballast)
                {
                    l.cap = on ? 1f : 0.32f;
                    l.faultRate = on ? l.baseFault : 0.7f;
                    if (l.mode == LampMode.Off || l.mode == LampMode.Dead)
                    {
                        Ignite(l, delay + Random.Range(0f, 0.25f));
                        delay += 0.12f;
                        any = true;
                    }
                }
                else if (l.mode != LampMode.Off && l.mode != LampMode.Dead) l.mode = LampMode.Off;
            }
            beaconTarget = stage >= 3 ? 0f : 0.85f;
            beaconSpin = 70f;
            keyTarget = Mathf.Lerp(0.16f, 0.34f, stage / 3f);
            if (any && rising) StartCoroutine(Breakers(Mathf.Max(1, Mathf.CeilToInt(delay / 0.5f))));
        }

        IEnumerator Breakers(int count)
        {
            for (int i = 0; i < Mathf.Min(count, 4); i++)
            {
                Sfx.Play(Sound.Thump, Arena.W(Random.Range(-3f, 3f), 6.5f, Random.Range(4f, 12f)), 0.45f, 0.55f + i * 0.05f);
                yield return new WaitForSeconds(0.35f);
            }
        }

        void Ignite(Lamp l, float wait)
        {
            l.mode = LampMode.Ignite;
            l.wait = wait;
            l.blinks = Random.Range(2, 6);
            l.blinkOn = false;
            l.timer = 0f;
        }

        /// <summary>Lighting for the Mimic fight: most tubes are blown, a few struggle on, the beacons sweep.</summary>
        public void FightLights()
        {
            foreach (var l in lamps)
            {
                if (l.kind != LampKind.Tube) continue;
                bool struggle = (l.row == 1 || l.row == 2) && Mathf.Abs(l.local.x) < 2f;
                if (struggle)
                {
                    l.cap = 0.7f; l.faultRate = 0.9f;
                    if (l.mode == LampMode.Off || l.mode == LampMode.Dead) Ignite(l, Random.Range(1.5f, 4f));
                }
            }
            beaconTarget = 1f;
            beaconSpin = 150f;
            keyTarget = 0.14f;
        }

        /// <summary>Lights die for a moment (the Mimic breaking apart, its death).</summary>
        public void Blackout(float seconds) { blackoutUntil = Mathf.Max(blackoutUntil, Time.time + seconds); }

        /// <summary>Called every frame by the Mimic: tubes near it dim and stutter.</summary>
        public void Influence(Vector3 world, float amount)
        {
            influenceLocal = root.InverseTransformPoint(world);
            influenceAmt = Mathf.Clamp01(amount);
            influenceAt = Time.time;
        }

        public void Klaxon(float level) { klaxonTarget = Mathf.Clamp01(level); }
        public void Beacons(float level, float spin) { beaconTarget = Mathf.Clamp01(level); beaconSpin = spin; }

        float DrainAt(Lamp l)
        {
            if (influenceAmt <= 0.01f) return 0f;
            float dx = l.local.x - influenceLocal.x, dz = l.local.z - influenceLocal.z;
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            return influenceAmt * Mathf.Clamp01(1.2f - d / 4.5f);
        }

        void Burst(Lamp l)
        {
            Vector3 p = root.TransformPoint(l.local + Vector3.down * 0.06f);
            Impact.Sparks(p, Vector3.down, Cold, 36, 3.2f);
            Feel.Flash(p, Cold, 3f, 6f, 0.14f);
            Sfx.Play(Sound.Crack, p, 0.8f, Random.Range(1.6f, 1.9f));
            if (Random.value < 0.5f) Sfx.Play(Sound.Debris, p, 0.35f, 1.8f);
            for (int i = 0; i < 3; i++)
            {
                var go = Build.Shape("TubeShard", Meshes.QuadMesh, StnKit.Glass(Cold * 0.3f), null, p + Random.insideUnitSphere * 0.3f,
                    new Vector3(0.05f, 0.08f, 1f), Random.rotation);
                var rb = go.AddComponent<Rigidbody>();
                rb.mass = 0.02f;
                Phys.SetVel(rb, Random.insideUnitSphere * 1.5f);
                rb.angularVelocity = Random.insideUnitSphere * 14f;
                go.AddComponent<ShrinkAndDie>().Begin(2.2f, 0.4f);
            }
            l.level = 1.8f;
            l.mode = LampMode.Dead;
            l.ember = 1f;
        }

        // ================================================================ per-frame
        void Update()
        {
            float dt = Time.deltaTime;
            if (Time.time - influenceAt > 0.25f) influenceAmt = Mathf.MoveTowards(influenceAmt, 0f, dt * 1.5f);
            surge = Mathf.MoveTowards(surge, surgeTarget, dt * 1.4f);
            bool black = Time.time < blackoutUntil;
            int lit = 0, tubes = 0;
            foreach (var l in lamps)
            {
                StepLamp(l, dt, black);
                if (l.kind == LampKind.Tube) { tubes++; if (l.level > 0.4f) lit++; }
            }
            if (cam == null && HandInput.I != null && HandInput.Head != null) cam = HandInput.Head;
            foreach (var b in beacons) StepBeacon(b, dt, black);
            if (key) key.intensity = Mathf.MoveTowards(key.intensity, keyTarget * (black ? 0.35f : 1f), dt * 0.4f);
            if (humSrc) humSrc.volume = Mathf.MoveTowards(humSrc.volume, tubes > 0 ? 0.16f * lit / tubes : 0f, dt * 0.3f);
            if (klaxonSrc) klaxonSrc.volume = Mathf.MoveTowards(klaxonSrc.volume, klaxonTarget * 0.5f, dt * 0.6f);
            if (cellLight)
            {
                float f = 0.85f + 0.15f * Mathf.PerlinNoise(Time.time * 3.1f, 0.4f);
                cellLight.intensity = Mathf.MoveTowards(cellLight.intensity, cellLightTarget * 2.2f * f * (black ? 0.2f : 1f), dt * 3f);
                StnKit.Tint(cellHalo, Emergency * 0.16f * cellLight.intensity / 2.2f);
                StnKit.Tint(slotGlow, Emergency * (0.25f + 0.5f * cellLight.intensity / 2.2f) * f);
            }
            if (doorLamps != null)
                for (int k = 0; k < doorLamps.Length; k++)
                {
                    Color c;
                    if (doorLampMode == 0) c = Palette.Yellow * 1.6f;
                    else if (doorLampMode == 1) c = Mathf.Repeat(Time.time * 2.2f + k * 0.33f, 1f) < 0.5f ? Emergency * 3f : Emergency * 0.1f;
                    else c = Emergency * (1.6f + Mathf.Sin(Time.time * 3f) * 0.4f);
                    StnKit.Tint(doorLamps[k], c * (black ? 0.2f : 1f), true);
                }
        }

        void StepLamp(Lamp l, float dt, bool black)
        {
            float target = 0f;
            float drain = DrainAt(l);
            switch (l.mode)
            {
                case LampMode.Ignite:
                    if (l.wait > 0f) { l.wait -= dt; break; }
                    l.timer -= dt;
                    if (l.timer <= 0f)
                    {
                        if (l.blinks > 0)
                        {
                            l.blinkOn = !l.blinkOn;
                            if (l.blinkOn)
                            {
                                l.blinks--;
                                l.timer = Random.Range(0.03f, 0.09f);
                                l.blinkLevel = Random.Range(0.45f, 1.05f);
                                if (l.kind == LampKind.Tube && Random.value < 0.45f) Sfx.Play(Sound.Button, root.TransformPoint(l.local), 0.12f, Random.Range(1.8f, 2.4f));
                            }
                            else l.timer = Random.Range(0.05f, 0.28f);
                        }
                        else { l.mode = LampMode.On; l.warm = 0.7f; }
                    }
                    target = l.blinkOn ? l.blinkLevel * l.cap : 0.02f;
                    break;
                case LampMode.On:
                    l.warm = Mathf.MoveTowards(l.warm, 1f, dt * 0.5f);
                    target = l.cap * l.warm;
                    float rate = l.faultRate + Instability * (l.kind == LampKind.Tube ? 1.1f : 0.4f) + drain * 6f;
                    if (l.fault > 0f)
                    {
                        l.fault -= dt;
                        if (Time.time > l.faultNext) { l.faultNext = Time.time + Random.Range(0.03f, 0.09f); l.faultLevel = Random.Range(0.02f, 0.55f); }
                        target *= l.faultLevel;
                        if (l.fault <= 0f && l.kind == LampKind.Gallery && observer != null && observer.activeSelf && !Breached && Random.value < 0.5f)
                            observer.transform.localPosition = new Vector3(Random.Range(-2.6f, 2.6f), 4.6f, 0.62f);   // it moved while the lights were off
                    }
                    else if (Random.value < dt * rate) l.fault = Random.Range(0.05f, 0.4f);
                    break;
            }
            target *= (1f - drain * 0.85f) * surge;
            if (black) target *= 0.03f;
            l.level = Mathf.MoveTowards(l.level, target, dt * (target > l.level ? 28f : 11f));
            if (l.ember > 0f) l.ember = Mathf.MoveTowards(l.ember, 0f, dt * 0.55f);
            ApplyLamp(l);
        }

        void ApplyLamp(Lamp l)
        {
            if (Mathf.Abs(l.level - l.shown) < 0.004f && l.ember <= 0f) return;
            l.shown = l.level;
            float k = Mathf.Max(0f, l.level);
            Color d = Color.Lerp(l.dOff, l.dOn, Mathf.Clamp01(k)) * Mathf.Max(1f, k);
            if (l.ember > 0f) d += new Color(1f, 0.35f, 0.12f) * 0.45f * l.ember * l.ember;
            StnKit.Tint(l.diffuser, d);
            if (l.flare != null)
            {
                bool on = k > 0.015f;
                if (l.flare.enabled != on) l.flare.enabled = on;
                if (on) StnKit.Tint(l.flare, l.flareC * k);
            }
            if (l.pool != null)
            {
                bool on = k > 0.015f;
                if (l.pool.enabled != on) l.pool.enabled = on;
                if (on) StnKit.Tint(l.pool, l.poolC * k);
            }
            if (l.shaft != null) StnKit.ShaftLevel(l.shaft, l.shaftC, l.shaftI * Mathf.Min(k, 1.6f));
            if (l.light != null)
            {
                bool on = k > 0.015f;
                if (l.light.enabled != on) l.light.enabled = on;
                l.light.intensity = l.lightI * Mathf.Min(k, 1.8f);
            }
        }

        void StepBeacon(Beacon b, float dt, bool black)
        {
            float drain = influenceAmt > 0.01f ? influenceAmt * Mathf.Clamp01(1.2f - Vector3.Distance(root.InverseTransformPoint(b.head.position), influenceLocal) / 4.5f) : 0f;
            float want = beaconTarget * (black ? 0.2f : 1f) * (1f - drain * 0.6f);
            b.level = Mathf.MoveTowards(b.level, want, dt * (want > b.level ? 1.5f : 0.8f));
            b.angle += beaconSpin * dt * Mathf.Clamp01(b.level * 3f);
            b.head.localRotation = Quaternion.Euler(0, b.angle, 0);
            float flash = 0f;
            if (cam != null)
            {
                Vector3 to = (cam.position - b.head.position).normalized;
                float f = Mathf.Max(0f, Vector3.Dot(b.head.forward, to));
                flash = Mathf.Pow(f, 8f);
            }
            float k = b.level;
            StnKit.Tint(b.dome, Emergency * k * (0.7f + 2.2f * flash), true);
            bool on = k > 0.01f;
            if (b.flare.enabled != on) b.flare.enabled = on;
            if (on) StnKit.Tint(b.flare, Emergency * k * (0.18f + 1.1f * flash));
            foreach (var beam in b.beams) StnKit.ShaftLevel(beam, Emergency, 0.24f * k);
            if (b.light != null)
            {
                if (b.light.enabled != on) b.light.enabled = on;
                b.light.intensity = b.lightI * k * (0.6f + 0.4f * flash);
            }
        }

        // ================================================================ the containment breach
        public void BeginBreach()
        {
            if (Breached || breachCo != null) return;
            breachCo = StartCoroutine(BreachSequence());
        }

        /// <summary>Skip straight to the state after the breach (step skipped mid-sequence, or a later start step).</summary>
        public void ForceBreached()
        {
            if (Breached) return;
            if (breachCo != null) { StopCoroutine(breachCo); breachCo = null; }
            foreach (var l in lamps) if (l.kind == LampKind.Tube || l.kind == LampKind.Gallery) { l.mode = LampMode.Dead; l.level = 0f; }
            surgeTarget = surge = 1f;
            if (observer) observer.SetActive(false);
            if (doorWheel) doorWheel.localRotation = Quaternion.Euler(0, 0, -300f);
            if (bolts != null) for (int k = 0; k < bolts.Length; k++) if (bolts[k]) bolts[k].localPosition = boltHome[k] + Vector3.left * 0.26f;
            if (containmentDoor) containmentDoor.localPosition = doorHome + Vector3.left * 1.55f;
            foreach (var g in glassParts) if (g) Destroy(g);
            glassParts.Clear();
            OpenSpill(1f);
            beaconTarget = 1f; beaconSpin = 160f; klaxonTarget = 0.35f; cellLightTarget = 1f; doorLampMode = 2; keyTarget = 0.12f;
            if (papers) papers.SetAttractor(cellAttractor, 0.5f);
            Breached = true;
        }

        void OpenSpill(float k)
        {
            StnKit.ShaftLevel(spillShaft, Emergency, 0.3f * k);
            StnKit.Tint(spillPool, Emergency * 0.22f * k);
            if (spillMist) { var em = spillMist.emission; em.rateOverTime = 9f * k; }
        }

        IEnumerator BreachSequence()
        {
            Vector3 doorW = containmentDoor.position;
            Vector3 front = -cell.forward;
            AudioDirector.SetTension(0.7f);

            // 1. The restored power surges: every tube over-brightens with a rising whine.
            surgeTarget = 1.6f;
            Sfx.Play(Sound.Charge, Arena.W(0, 6f, 7f), 0.85f, 0.5f);
            StnKit.OneShot("dist_electric_buzz", Arena.W(0, 6f, 6f), 0.7f, 0.8f);
            Feel.Shake(0.004f);
            yield return new WaitForSeconds(1.2f);

            // 2. Tubes blow one after another, running out of the cell toward the player.
            var order = new List<Lamp>();
            foreach (var l in lamps) if (l.kind == LampKind.Tube) order.Add(l);
            Vector3 cl = cell.localPosition;
            order.Sort((a, b) => Vector3.Distance(a.local, cl).CompareTo(Vector3.Distance(b.local, cl)));
            foreach (var l in order)
            {
                if (l.mode == LampMode.Off || l.mode == LampMode.Dead) { l.mode = LampMode.Dead; continue; }
                Burst(l);
                yield return new WaitForSeconds(Random.Range(0.06f, 0.13f));
            }
            surgeTarget = 1f;
            gallery.mode = LampMode.Dead;
            if (observer) observer.SetActive(false);
            keyTarget = 0.12f;
            Feel.Shake(0.006f);
            yield return new WaitForSeconds(0.7f);

            // 3. Emergency: beacons spin up, the klaxon starts, the cell's interior burns red.
            beaconTarget = 1f; beaconSpin = 160f; klaxonTarget = 1f; cellLightTarget = 1f; doorLampMode = 1;
            AudioDirector.ForceCombat(5f);
            yield return new WaitForSeconds(1.0f);

            // 4. The locking wheel spins (anticipation), then the bolts retract one by one with heavy clunks.
            Sfx.Play(Sound.Pull, doorWheel.position, 0.9f, 0.6f);
            float t = 0f, lastTick = 0f;
            while (t < 1.0f)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / 1.0f);
                float e = k < 0.15f ? -0.06f * Mathf.Sin(k / 0.15f * Mathf.PI) : StnKit.Smooth((k - 0.15f) / 0.85f);
                float ang = -300f * e;
                doorWheel.localRotation = Quaternion.Euler(0, 0, ang);
                if (Mathf.Abs(ang - lastTick) > 30f) { lastTick = ang; Sfx.Play(Sound.Button, doorWheel.position, 0.35f, 0.6f); }
                yield return null;
            }
            Sfx.Play(Sound.Thump, doorWheel.position, 0.7f, 0.9f);
            for (int b = 0; b < bolts.Length; b++)
            {
                float bt = 0f;
                Vector3 h = boltHome[b];
                while (bt < 0.2f)
                {
                    bt += Time.deltaTime;
                    float k = Mathf.Clamp01(bt / 0.2f);
                    float e = k < 0.3f ? -0.012f * (k / 0.3f) : -0.012f + (0.272f) * StnKit.Smooth((k - 0.3f) / 0.7f);
                    bolts[b].localPosition = h + Vector3.left * e;
                    yield return null;
                }
                Vector3 bp = bolts[b].position;
                Sfx.Play(Sound.Thump, bp, 0.9f, 0.75f + b * 0.05f);
                Impact.Sparks(bp + cell.right * 0.2f, front, new Color(1f, 0.6f, 0.3f), 14, 1.8f);
                Feel.Shake(0.006f);
                yield return new WaitForSeconds(0.16f);
            }

            // 5. Pressure: gas hisses from the seams, the window cracks with red light, then blows out.
            for (int k = 0; k < 3; k++)
                StnFx.Steam(cell.TransformPoint(new Vector3(1.08f, 0.5f + k * 1.1f, -0.6f)), front + cell.right * 0.3f, 1f, 10);
            Sfx.Play(Sound.Rupture, doorW, 0.6f, 1.3f);
            Vector3 winLocal = new Vector3(1.49f, 1.8f, -0.11f);
            var cracks = new List<LineRenderer>();
            for (int k = 0; k < 6; k++)
            {
                var lr = Build.Line("GlassCrack", cell, Color.Lerp(Emergency, Color.white, 0.5f), 0.004f);
                lr.useWorldSpace = false;
                var pts = new List<Vector3> { winLocal + new Vector3(0.02f, 0.1f, -0.005f) };
                Vector2 dir = Random.insideUnitCircle.normalized;
                Vector3 p = pts[0];
                for (int s = 0; s < 5; s++)
                {
                    dir = (Quaternion.Euler(0, 0, Random.Range(-35f, 35f)) * dir);
                    p += new Vector3(dir.x, dir.y, 0) * Random.Range(0.04f, 0.1f);
                    p.x = Mathf.Clamp(p.x, 1.34f, 1.64f);
                    p.y = Mathf.Clamp(p.y, 1.32f, 2.28f);
                    pts.Add(p);
                }
                lr.positionCount = pts.Count;
                lr.SetPositions(pts.ToArray());
                cracks.Add(lr);
                glassParts.Add(lr.gameObject);
                Sfx.Play(Sound.Crack, cell.TransformPoint(winLocal), 0.5f, 1.9f + k * 0.05f);
                yield return new WaitForSeconds(0.07f);
            }
            yield return new WaitForSeconds(0.35f);
            StnFx.ShatterGlass(cell.TransformPoint(new Vector3(1.49f, 1.8f, -0.1f)), cell.rotation, new Vector2(0.33f, 0.99f), front * 3.2f, new Color(0.6f, 0.75f, 0.85f) * 0.35f, 18);
            foreach (var g in glassParts) if (g) Destroy(g);
            glassParts.Clear();
            Feel.Flash(cell.TransformPoint(new Vector3(1.49f, 1.8f, -0.6f)), Emergency, 3f, 4f, 0.3f);
            Feel.Shake(0.012f);
            yield return new WaitForSeconds(0.45f);

            // 6. The door grinds open along its rail: a stiction jolt, then a heavy slide with judder, dust raining from
            //    the lintel, sparks off the trolleys, chunks dropping from the ceiling.
            Sfx.Play(Sound.Door, doorW, 1f, 0.72f);
            Sfx.Play(Sound.Rumble, doorW, 0.9f, 0.8f);
            AudioDirector.ForceCombat(7f);
            t = 0f;
            float dur = 2.6f, nextDust = 0f, nextShake = 0f;
            bool debris1 = false, debris2 = false;
            while (t < dur)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / dur);
                float e = k < 0.12f ? (k / 0.12f) * 0.025f : 0.025f + StnKit.Smooth((k - 0.12f) / 0.88f) * 0.975f;
                Vector3 judder = new Vector3(0, Mathf.Sin(t * 37f) * 0.004f, Mathf.Sin(t * 23f) * 0.003f) * (1f - k);
                containmentDoor.localPosition = doorHome + Vector3.left * 1.55f * e + judder;
                OpenSpill(Mathf.Clamp01(e * 1.4f));
                if (t > nextDust)
                {
                    nextDust = t + 0.12f;
                    Impact.Dust(cell.TransformPoint(new Vector3(Random.Range(-0.4f, 1.1f), 3.3f, -0.6f)), 0.35f);
                    if (Random.value < 0.5f) Impact.Sparks(cell.TransformPoint(new Vector3(0.35f - 1.55f * e + (Random.value < 0.5f ? -0.55f : 0.55f), 3.55f, -0.64f)),
                        Vector3.down, new Color(1f, 0.6f, 0.3f), 8, 1.4f);
                }
                if (t > nextShake) { nextShake = t + 0.16f; Feel.Shake(0.004f); }
                if (!debris1 && k > 0.3f) { debris1 = true; Impact.Debris(Arena.W(Random.Range(-1f, 2f), 7.2f, Random.Range(5f, 7f)), Vector3.down, 5, 0.8f); Sfx.Play(Sound.Debris, Arena.W(1f, 6f, 6f), 0.6f); }
                if (!debris2 && k > 0.65f) { debris2 = true; Impact.Debris(Arena.W(Random.Range(-2f, 1f), 7.2f, Random.Range(3f, 5f)), Vector3.down, 4, 0.7f); }
                yield return null;
            }
            containmentDoor.localPosition = doorHome + Vector3.left * 1.55f;
            Sfx.Play(Sound.Thump, doorW, 1f, 0.55f);
            Feel.Shake(0.016f);
            Impact.Dust(cell.TransformPoint(new Vector3(-1.2f, 0.05f, -0.7f)), 1.1f);
            doorLampMode = 2;
            OpenSpill(1f);

            // 7. Uncanny stillness: every floating sheet stops dead. Then they're drawn toward the open cell.
            if (papers) papers.Freeze(1.8f);
            klaxonTarget = 0.55f;
            yield return new WaitForSeconds(1.8f);
            if (papers) papers.SetAttractor(cellAttractor, 0.55f);
            Breached = true;
            breachCo = null;
        }

        /// <summary>The Mimic's influence on the paperwork.</summary>
        public void PapersFollow(Transform t, float strength)
        {
            if (papers) papers.SetAttractor(t != null ? t : strength > 0f ? cellAttractor : null, strength);
        }
    }
}
