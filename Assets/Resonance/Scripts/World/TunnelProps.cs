using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>Level 1 hero props: the restart console, energy cells, the power board, the blast gate, survey marks and
    /// the anomaly ledges. Positions are in the tunnel root's space.</summary>
    public static class TunnelProps
    {
        public static readonly Color Cyan = new Color(0.4f, 0.9f, 1f);
        public static readonly Color Amber = new Color(1f, 0.6f, 0.2f);

        // ---------------------------------------------------------------- restart console
        public class Console
        {
            public Transform root;
            public Vector3 deskCentre;
            public Quaternion deskRot;
            public TextMesh text;
            public ScreenWave wave;
            public MeshRenderer screen, alarm;
            public readonly List<MeshRenderer> leds = new List<MeshRenderer>();
            public Vector3 ButtonLocal(float x) => deskCentre + deskRot * new Vector3(x, 0, -0.036f);
        }

        public static Console BuildConsole(Transform parent, float chest, float z)
        {
            var c = new Console();
            var go = new GameObject("Console");
            go.transform.SetParent(parent, false);
            c.root = go.transform;
            var t = c.root;
            var dark = TunnelKit.SteelDark; var paint = TunnelKit.PaintBlue;
            float deskY = chest - 0.08f;
            TunnelKit.Part("Foot", TunnelKit.Bevel(new Vector3(0.62f, 0.05f, 0.5f), 0.015f), dark, t, new Vector3(0, 0.025f, z + 0.12f));
            TunnelKit.Part("Kick", TunnelKit.Bevel(new Vector3(0.4f, 0.12f, 0.02f), 0.006f), TunnelKit.Paint, t, new Vector3(0, 0.11f, z - 0.035f));
            TunnelKit.Part("Pedestal", TunnelKit.Bevel(new Vector3(0.38f, deskY - 0.2f, 0.32f), 0.025f), paint, t, new Vector3(0, 0.05f + (deskY - 0.2f) * 0.5f, z + 0.12f));
            c.deskRot = Quaternion.Euler(35, 0, 0);
            c.deskCentre = new Vector3(0, deskY, z + 0.02f);
            TunnelKit.Part("Desk", TunnelKit.Bevel(new Vector3(0.8f, 0.36f, 0.06f), 0.02f), dark, t, c.deskCentre + c.deskRot * new Vector3(0, 0, 0.03f), c.deskRot);
            TunnelKit.Part("DeskTrim", TunnelKit.Bevel(new Vector3(0.84f, 0.03f, 0.07f), 0.01f), TunnelKit.Steel, t, c.deskCentre + c.deskRot * new Vector3(0, -0.19f, 0.03f), c.deskRot);
            for (int s = -1; s <= 1; s += 2)
                TunnelKit.Part("Cheek", TunnelKit.Bevel(new Vector3(0.04f, 0.34f, 0.4f), 0.012f), paint, t, new Vector3(s * 0.42f, deskY + 0.02f, z + 0.12f));
            // low back housing with the status screen (kept below the sight line to the board)
            var hq = Quaternion.Euler(-12, 0, 0);
            Vector3 hp = new Vector3(0, deskY + 0.13f, z + 0.24f);
            TunnelKit.Part("Housing", TunnelKit.Bevel(new Vector3(0.8f, 0.2f, 0.16f), 0.02f), paint, t, hp, hq);
            TunnelKit.Part("Bezel", TunnelKit.Bevel(new Vector3(0.56f, 0.15f, 0.02f), 0.01f), dark, t, hp + hq * new Vector3(0, 0, -0.085f), hq);
            c.screen = TunnelKit.Part("Screen", TunnelKit.Cube, TunnelKit.Lens(Cyan), t, hp + hq * new Vector3(0, 0, -0.095f), hq, new Vector3(0.5f, 0.11f, 0.004f));
            TunnelKit.Emit(c.screen, Cyan * 0.06f);
            var tm = new GameObject("ScreenText").AddComponent<TextMesh>();
            tm.transform.SetParent(t, false);
            tm.transform.localPosition = hp + hq * new Vector3(-0.235f, 0.04f, -0.1f);
            tm.transform.localRotation = hq;
            tm.fontSize = 48; tm.characterSize = 0.0042f; tm.anchor = TextAnchor.UpperLeft; tm.color = Amber;
#if UNITY_2022_2_OR_NEWER
            tm.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
            tm.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
            if (tm.font) tm.GetComponent<MeshRenderer>().sharedMaterial = tm.font.material;
            tm.text = "SURVEY GRID 04\nAUX BUS  OFFLINE";
            c.text = tm;
            c.wave = ScreenWave.Create(t, hp + hq * new Vector3(0.14f, -0.01f, -0.1f), hq, 0.18f, 0.07f, Amber);
            c.wave.amp = 0.05f; c.wave.noise = 0.15f; c.wave.brightness = 0.5f;
            for (int i = 0; i < 5; i++)
            {
                var led = TunnelKit.Glow("Led", t, hp + hq * new Vector3(-0.3f + i * 0.15f, -0.085f, -0.085f), Amber, 0.05f);
                TunnelKit.Additive(led, Amber * 0.25f);
                c.leds.Add(led);
            }
            c.alarm = TunnelKit.Glow("Alarm", t, new Vector3(0.36f, deskY + 0.26f, z + 0.24f), Palette.Red, 0.14f);
            var bl = c.alarm.gameObject.AddComponent<Blinker>(); bl.r = c.alarm; bl.additive = true; bl.color = Palette.Red * 0.9f; bl.period = 1.0f; bl.duty = 0.45f;
            TunnelKit.Part("AlarmCap", TunnelKit.Cyl(10), TunnelKit.Lens(Palette.Red), t, new Vector3(0.36f, deskY + 0.25f, z + 0.24f), null, new Vector3(0.04f, 0.03f, 0.04f));
            // feed cable into the tunnel floor
            var cable = new[] { new Vector3(0.12f, 0.1f, z + 0.27f), new Vector3(0.2f, 0.03f, z + 0.45f), new Vector3(0.45f, 0.03f, z + 0.9f), new Vector3(1.2f, 0.03f, z + 1.4f), new Vector3(1.55f, 0.4f, z + 1.6f) };
            Build.Shape("ConsoleCable", TunnelKit.Tube(cable, 0.03f, 6), TunnelKit.Rubber, t, Vector3.zero, Vector3.one);
            MeshBatch.Freeze(t, c.screen);
            return c;
        }

        /// <summary>The console wakes: screen and LEDs ripple from amber to cyan.</summary>
        public static IEnumerator ConsoleOnline(Console c)
        {
            if (c == null) yield break;
            if (c.alarm) { var bl = c.alarm.GetComponent<Blinker>(); if (bl) Object.Destroy(bl); TunnelKit.Additive(c.alarm, Color.black); c.alarm.enabled = false; }
            if (c.text) { c.text.color = Cyan; c.text.text = "SURVEY GRID 04\nAUX BUS  ONLINE"; }
            if (c.wave) { c.wave.color = Cyan; c.wave.amp = 0.6f; c.wave.brightness = 1f; }
            for (int i = 0; i < c.leds.Count; i++)
            {
                TunnelKit.Additive(c.leds[i], Cyan * 1.2f);
                Sfx.Play(Sound.Button, c.leds[i].transform.position, 0.25f, 1.6f + i * 0.08f);
                yield return new WaitForSeconds(0.07f);
                TunnelKit.Additive(c.leds[i], Cyan * 0.6f);
            }
            for (float t = 0; t < 0.6f; t += Time.deltaTime) { TunnelKit.Emit(c.screen, Cyan * Mathf.Lerp(0.8f, 0.35f, t / 0.6f)); yield return null; }
        }

        // ---------------------------------------------------------------- energy cells
        /// <summary>Glows and flickers with the cell (the liftable root's material is swapped by telekinesis highlights).</summary>
        public class CellGlow : MonoBehaviour
        {
            public MeshRenderer flare; public Light l; public float unstable; float seed;
            void Start() { seed = Random.value * 9f; }
            void Update()
            {
                float n = Mathf.PerlinNoise(Time.time * (4f + unstable * 14f), seed);
                float k = 0.75f + 0.35f * n - (unstable > 0 && n < 0.25f ? 0.5f : 0f);
                if (flare) TunnelKit.Additive(flare, Cyan * 0.8f * k);
                if (l) l.intensity = 1.2f * k;
            }
        }

        /// <summary>
        /// Makes a loose core findable from anywhere in the tunnel: a column of its light (rising from a core low down,
        /// pouring down from one jammed overhead), a wide soft glow, and a quiet resonant ping every few seconds that
        /// you can follow by ear. Goes dark while the core is in your hand and for good once it is seated.
        /// </summary>
        public class CoreBeacon : MonoBehaviour
        {
            Throwable t;
            Transform rig;
            MeshRenderer beam, glow;
            float ping, seed;

            public static void Attach(Throwable core)
            {
                if (core == null || core.GetComponent<CoreBeacon>() != null) return;
                var b = core.gameObject.AddComponent<CoreBeacon>();
                b.t = core;
                b.seed = Random.value * 10f;
                b.ping = 1f + Random.value * 2f;
                b.rig = new GameObject("CoreBeacon").transform;
                b.beam = Build.Shaft("CoreColumn", b.rig, Vector3.zero, Vector3.up, 2.3f, 0.16f, Cyan, 0.22f, 0.2f).GetComponent<MeshRenderer>();
                b.glow = TunnelKit.Glow("CoreHalo", b.rig, Vector3.zero, Cyan, 0.9f);
            }

            void Update()
            {
                if (t == null || t.locked) { Destroy(this); return; }
                Vector3 p = t.transform.position;
                float floor = Arena.Placed ? Arena.Root.position.y : 0f;
                bool high = p.y - floor > 1.8f;
                rig.position = p;
                rig.rotation = high ? Quaternion.Euler(180f, 0f, 0f) : Quaternion.identity;
                bool show = !t.held;
                float k = 0.75f + 0.25f * Mathf.Sin(Time.time * 2.4f + seed);
                beam.enabled = show;
                glow.enabled = show;
                if (show)
                {
                    TunnelKit.SetFloat(beam, "_Intensity", 0.32f * k);
                    TunnelKit.Additive(beam, Cyan * 0.34f * k);
                    TunnelKit.Additive(glow, Cyan * 0.3f * k);
                    ping -= Time.deltaTime;
                    if (ping <= 0f)
                    {
                        ping = 3.4f;
                        Sfx.Play(Sound.Chime, p, 0.2f, 1.9f);
                        var head = HandInput.Head;
                        if (head != null) RingPulse.Spawn(p, Quaternion.LookRotation((p - head.position).normalized), 0.04f, 0.42f, Cyan * 0.7f, 0.55f, 0.006f);
                    }
                }
            }

            void OnDestroy() { if (rig != null) Destroy(rig.gameObject); }
        }

        public static Material CellMat => Mats.Lit(Cyan, Cyan * 2.2f, 0.7f);
        public static Material CellSeated => Mats.Lit(Color.Lerp(Cyan, Color.white, 0.4f), Cyan * 3.2f, 0.7f);

        public static Throwable BuildCell(Vector3 world, Quaternion rot)
        {
            Vector3 scale = new Vector3(0.05f, 0.2f, 0.05f);
            var c = Throwable.CreateWith("EnergyCore", TunnelKit.Cyl(12), CellMat, world, scale, rot);
            var bc = c.GetComponent<BoxCollider>();
            if (bc) bc.size = new Vector3(2.4f, 1.2f, 2.4f);
            c.keyId = "core";
            var frame = new GameObject("Frame").transform;
            frame.SetParent(c.transform, false);
            frame.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
            var steel = TunnelKit.Steel; var dark = TunnelKit.SteelDark;
            for (int s = -1; s <= 1; s += 2)
            {
                TunnelKit.Part("Cap", TunnelKit.Cyl(14), dark, frame, new Vector3(0, s * 0.105f, 0), null, new Vector3(0.11f, 0.03f, 0.11f));
                TunnelKit.Part("Ridge", TunnelKit.Ring(0.05f, 0.007f, 16, 4), steel, frame, new Vector3(0, s * 0.085f, 0), Quaternion.Euler(90, 0, 0));
                TunnelKit.Part("Contact", TunnelKit.Cyl(8), TunnelKit.Copper, frame, new Vector3(0, s * 0.125f, 0), null, new Vector3(0.03f, 0.012f, 0.03f));
            }
            for (int i = 0; i < 3; i++)
            {
                float a = i / 3f * Mathf.PI * 2f;
                TunnelKit.Part("CageBar", TunnelKit.Bevel(new Vector3(0.012f, 0.18f, 0.012f), 0.003f), steel, frame, new Vector3(Mathf.Cos(a) * 0.047f, 0, Mathf.Sin(a) * 0.047f));
            }
            TunnelKit.Part("Band", TunnelKit.Ring(0.05f, 0.006f, 16, 4), TunnelKit.Paint, frame, Vector3.zero, Quaternion.Euler(90, 0, 0));
            MeshBatch.Freeze(frame);
            var g = c.gameObject.AddComponent<CellGlow>();
            g.flare = TunnelKit.Glow("CellFlare", frame, Vector3.zero, Cyan, 0.32f);
            g.l = TunnelKit.PointLight("CellLight", frame, Vector3.zero, Cyan, 1.4f, 1.2f);
            return c;
        }

        // ---------------------------------------------------------------- power board
        public class Board
        {
            public readonly List<Socket> sockets = new List<Socket>();
            public readonly List<MeshRenderer> bars = new List<MeshRenderer>();
            public Vector3[] feed;   // tunnel-space path from the board to the gate motor
        }

        public static Board BuildBoard(Transform parent, Vector3 centre)
        {
            var b = new Board();
            var dark = TunnelKit.SteelDark;
            var sockParent = parent;
            var boardRoot = new GameObject("Board").transform;
            boardRoot.SetParent(parent, false);
            parent = boardRoot;
            TunnelKit.Part("BoardFrame", TunnelKit.Bevel(new Vector3(1.74f, 0.9f, 0.12f), 0.03f), dark, parent, centre + new Vector3(0, 0, 0.06f));
            TunnelKit.Part("BoardFace", TunnelKit.Bevel(new Vector3(1.58f, 0.74f, 0.04f), 0.012f), TunnelKit.PaintBlue, parent, centre + new Vector3(0, 0, -0.01f));
            for (int s = -1; s <= 1; s += 2)
            {
                TunnelKit.Part("BoardLeg", TunnelKit.Bevel(new Vector3(0.08f, centre.y - 0.45f, 0.1f), 0.015f), dark, parent, new Vector3(centre.x + s * 0.78f, (centre.y - 0.45f) * 0.5f, centre.z + 0.06f));
                TunnelKit.Part("BoardFoot", TunnelKit.Bevel(new Vector3(0.22f, 0.03f, 0.3f), 0.01f), dark, parent, new Vector3(centre.x + s * 0.78f, 0.015f, centre.z + 0.06f));
            }
            TunnelKit.Part("BoardCap", TunnelKit.Bevel(new Vector3(1.8f, 0.05f, 0.18f), 0.015f), TunnelKit.Steel, parent, centre + new Vector3(0, 0.47f, 0.04f));
            for (int i = 0; i < 3; i++)
            {
                Vector3 sp = centre + new Vector3(-0.5f + i * 0.5f, 0, -0.07f);
                var s = Socket.Create(sockParent, sp, Quaternion.identity, "core", Cyan, 0.12f);
                s.radius = 0.3f;
                s.lockedColor = Cyan;
                s.seatedMaterial = CellSeated;
                b.sockets.Add(s);
                TunnelKit.Part("BarHousing", TunnelKit.Bevel(new Vector3(0.28f, 0.05f, 0.03f), 0.01f), dark, parent, centre + new Vector3(-0.5f + i * 0.5f, 0.27f, -0.035f));
                var bar = TunnelKit.Part("Bar", TunnelKit.Cube, TunnelKit.Lens(Amber), parent, centre + new Vector3(-0.5f + i * 0.5f, 0.27f, -0.05f), null, new Vector3(0.22f, 0.022f, 0.006f));
                TunnelKit.Emit(bar, Amber * 0.5f);
                b.bars.Add(bar);
            }
            // conduit from the board up into the tray and along to the gate motor
            b.feed = new[]
            {
                centre + new Vector3(0.8f, 0.3f, 0.06f), centre + new Vector3(1.2f, 0.45f, 0.06f), new Vector3(1.5f, 2.04f, centre.z + 0.1f),
                new Vector3(1.55f, 2.05f, 4.0f), new Vector3(1.55f, 2.05f, 6.1f), new Vector3(1.45f, 2.9f, 6.35f), new Vector3(1.2f, 3.3f, 6.45f)
            };
            Build.Shape("BoardConduit", TunnelKit.Tube(new[] { b.feed[0], b.feed[1], b.feed[2] }, 0.03f, 6), TunnelKit.Rubber, parent, Vector3.zero, Vector3.one);
            Build.Shape("GateFeed", TunnelKit.Tube(new[] { b.feed[4], b.feed[5], b.feed[6] }, 0.03f, 6), TunnelKit.Rubber, parent, Vector3.zero, Vector3.one);
            MeshBatch.Freeze(boardRoot, b.bars.ToArray());
            return b;
        }

        public static void BoardSlotLit(Board b, int i)
        {
            if (b == null || i < 0 || i >= b.bars.Count) return;
            TunnelKit.Emit(b.bars[i], Cyan * 2.2f);
        }

        // ---------------------------------------------------------------- the ceiling junction where a cell is jammed
        public static void BuildJunction(Transform parent, Vector3 at)
        {
            var dark = TunnelKit.SteelDark;
            TunnelKit.Part("CrossPipe", TunnelKit.Cyl(12, false), TunnelKit.Rust, parent, new Vector3(0, at.y + 0.2f, at.z), Quaternion.Euler(0, 0, 90), new Vector3(0.14f, 3.5f, 0.14f));
            TunnelKit.Part("Junction", TunnelKit.Bevel(new Vector3(0.3f, 0.22f, 0.26f), 0.03f), dark, parent, new Vector3(at.x, at.y + 0.2f, at.z));
            for (int s = -1; s <= 1; s += 2)
                TunnelKit.Part("Clamp", TunnelKit.Ring(0.075f, 0.014f, 16, 4), TunnelKit.Steel, parent, new Vector3(at.x + s * 0.06f, at.y + 0.02f, at.z), Quaternion.Euler(0, 90, 0));
            TunnelKit.Part("Hanger", TunnelKit.Cyl(6), dark, parent, new Vector3(at.x, at.y + 0.55f, at.z), null, new Vector3(0.02f, 0.5f, 0.02f));
        }

        // ---------------------------------------------------------------- survey marks
        public class Mark : MonoBehaviour { public float seen; public bool found; public LightFade fade; }

        public static Mark BuildMark(Transform parent, Vector3 at, int glyph, int i)
        {
            float side = at.x < 0 ? -1f : 1f;
            var g = new GameObject("Marking" + i);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = at;
            g.transform.localRotation = Quaternion.LookRotation(new Vector3(side, 0, 0));
            // a shotcrete patch on the rock to carry the paint
            TunnelKit.Part("Patch", TunnelKit.Bevel(new Vector3(0.95f, 1.05f, 0.12f), 0.05f), TunnelKit.Concrete, g.transform, new Vector3(0, 0, 0.07f), Quaternion.Euler(0, 0, (i - 1) * 6f));
            var quad = new GameObject("Paint");
            quad.transform.SetParent(g.transform, false);
            var r = GlyphTex.Quad("Glyph", glyph, quad.transform, new Vector3(0, 0, 0.0f), Quaternion.identity, new Vector2(0.62f * (side < 0 ? -1f : 1f), 0.62f), Cyan);
            r.transform.localScale = new Vector3(side > 0 ? -0.62f : 0.62f, 0.62f, 1f);
            var fade = quad.AddComponent<LightFade>();
            fade.radius = 2.6f; fade.color = Color.Lerp(Cyan, Color.white, 0.25f);
            var m = g.AddComponent<Mark>();
            m.fade = fade;
            return m;
        }

        // ---------------------------------------------------------------- anomaly ledges
        public static void BuildLedge(Transform parent, Vector3 centre, float inward)
        {
            var dark = TunnelKit.SteelDark;
            Build.Shape("Ledge", TunnelKit.Bevel(new Vector3(0.9f, 0.9f, 0.9f), 0.05f), TunnelKit.Concrete, parent, centre, Vector3.one, null, true);
            TunnelKit.Part("Deck", TunnelKit.Bevel(new Vector3(0.86f, 0.04f, 0.86f), 0.012f), dark, parent, centre + new Vector3(0, 0.47f, 0));
            for (int i = 0; i < 4; i++)
                TunnelKit.Part("Rebar", TunnelKit.Cyl(5), TunnelKit.Rust, parent, centre + new Vector3(inward * 0.5f, -0.3f + i * 0.17f, -0.3f + (i % 2) * 0.5f),
                    Quaternion.Euler(0, 0, 90 + (i - 1.5f) * 9f), new Vector3(0.016f, 0.24f, 0.016f));
            var pad = TunnelKit.Glow("PadLight", parent, centre + new Vector3(inward * 0.38f, 0.5f, 0.38f), Cyan, 0.12f);
            var bl = pad.gameObject.AddComponent<Blinker>(); bl.r = pad; bl.additive = true; bl.color = Cyan * 0.8f; bl.period = 1.6f; bl.duty = 0.2f; bl.low = 0.1f;
            TunnelKit.Part("Projector", TunnelKit.Bevel(new Vector3(0.1f, 0.1f, 0.12f), 0.02f), dark, parent, centre + new Vector3(inward * 0.47f, 0.38f, 0), Quaternion.Euler(0, 90, 0));
        }
    }

    /// <summary>
    /// Blast gate jammed by fallen rock. Pushing while rock is piled against it only thuds; a one-hand push lifts it a
    /// hand's width before it slams back; a two-hand push bursts it open: it strains, then shoots up into its header,
    /// rebounds and settles, shedding sparks from the guides and dust from the roof.
    /// </summary>
    public class JammedGate : MonoBehaviour, IPushable
    {
        public System.Func<bool> cleared;
        public bool Open { get; private set; }
        public System.Action OnOpened;
        /// <summary>Until armed (the Gate step), pushes only thud against it.</summary>
        public bool armed;
        Transform leaf;
        MeshRenderer slit, slitFlare;
        Renderer leak;
        float lift, liftV, shudder, glow = 0.25f;
        bool busy;

        public static JammedGate Create(Transform parent, Vector3 centre)
        {
            var go = new GameObject("Gate");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = centre;
            var g = go.AddComponent<JammedGate>();
            var t = go.transform;
            var dark = TunnelKit.SteelDark; var paint = TunnelKit.PaintBlue;
            // frame: posts with guide channels and racks, header with the drive motor
            for (int s = -1; s <= 1; s += 2)
            {
                TunnelKit.Part("Post", TunnelKit.Bevel(new Vector3(0.28f, 3.4f, 0.42f), 0.03f), paint, t, new Vector3(s * 2.02f, 0.1f, 0));
                TunnelKit.Part("Guide", TunnelKit.Bevel(new Vector3(0.08f, 3.3f, 0.32f), 0.012f), dark, t, new Vector3(s * 1.91f, 0.05f, 0));
                TunnelKit.Part("Hazard", TunnelKit.Bevel(new Vector3(0.3f, 0.5f, 0.44f), 0.02f), TunnelKit.Paint, t, new Vector3(s * 2.02f, -1.25f, 0));
                for (int k = 0; k < 14; k++)
                    TunnelKit.Part("RackTooth", TunnelKit.Cube, TunnelKit.Steel, t, new Vector3(s * 1.865f, -1.4f + k * 0.21f, -0.12f), null, new Vector3(0.02f, 0.07f, 0.05f));
            }
            TunnelKit.Part("Header", TunnelKit.Bevel(new Vector3(4.3f, 0.5f, 0.56f), 0.04f), paint, t, new Vector3(0, 1.82f, 0));
            TunnelKit.Part("HeaderLip", TunnelKit.Bevel(new Vector3(4.1f, 0.08f, 0.1f), 0.02f), TunnelKit.Paint, t, new Vector3(0, 1.58f, -0.26f));
            TunnelKit.Part("Motor", TunnelKit.Cyl(16), dark, t, new Vector3(1.2f, 1.75f, -0.42f), Quaternion.Euler(0, 0, 90), new Vector3(0.3f, 0.5f, 0.3f));
            TunnelKit.Part("MotorBox", TunnelKit.Bevel(new Vector3(0.36f, 0.3f, 0.3f), 0.03f), paint, t, new Vector3(0.82f, 1.75f, -0.42f));
            for (int f = 0; f < 6; f++)
                TunnelKit.Part("MotorFin", TunnelKit.Cyl(16), TunnelKit.SteelWorn, t, new Vector3(1.0f + f * 0.07f, 1.75f, -0.42f), Quaternion.Euler(0, 0, 90), new Vector3(0.34f, 0.012f, 0.34f));
            TunnelKit.Part("Gear", TunnelKit.Ring(0.16f, 0.03f, 24, 6), TunnelKit.Steel, t, new Vector3(1.55f, 1.75f, -0.42f), Quaternion.Euler(0, 90, 0));

            // the leaf
            g.leaf = new GameObject("Leaf").transform;
            g.leaf.SetParent(t, false);
            var l = g.leaf;
            TunnelKit.Part("Plate", TunnelKit.Bevel(new Vector3(3.76f, 3.1f, 0.12f), 0.03f), TunnelKit.SteelWorn, l, Vector3.zero);
            for (int i = 0; i < 5; i++)
                TunnelKit.Part("Rib", TunnelKit.Bevel(new Vector3(3.7f, 0.12f, 0.1f), 0.025f), i == 0 ? TunnelKit.Paint : TunnelKit.Rust, l, new Vector3(0, -1.42f + i * 0.72f, -0.1f));
            for (int i = 0; i < 4; i++)
                TunnelKit.Part("Stiffener", TunnelKit.Bevel(new Vector3(0.1f, 2.95f, 0.07f), 0.02f), TunnelKit.Rust, l, new Vector3(-1.35f + i * 0.9f, 0, -0.085f));
            for (int i = 0; i < 18; i++)
                TunnelKit.Part("Bolt", TunnelKit.Cyl(6), TunnelKit.Steel, l, new Vector3(-1.6f + (i % 9) * 0.4f, i < 9 ? -1.32f : 1.42f, -0.16f), Quaternion.Euler(90, 0, 0), new Vector3(0.04f, 0.02f, 0.04f));
            TunnelKit.Part("SlitFrame", TunnelKit.Bevel(new Vector3(0.9f, 0.16f, 0.1f), 0.02f), TunnelKit.SteelDark, l, new Vector3(-0.9f, 0.86f, -0.07f));
            g.slit = TunnelKit.Part("Slit", TunnelKit.Cube, TunnelKit.Lens(TunnelProps.Amber), l, new Vector3(-0.9f, 0.86f, -0.122f), null, new Vector3(0.76f, 0.06f, 0.004f));
            g.slitFlare = TunnelKit.Glow("SlitGlow", l, new Vector3(-0.9f, 0.86f, -0.17f), TunnelProps.Amber, 0.8f);
            var leak = Build.Shaft("UnderLeak", t, new Vector3(0, -1.56f, -0.1f), new Vector3(0, 0, -1f), 1.8f, 1.4f, TunnelProps.Amber, 0.14f, 0.9f);
            leak.transform.localScale = new Vector3(3.4f, 1.8f, 0.12f);
            g.leak = leak.GetComponent<MeshRenderer>();
            MeshBatch.Freeze(t, g.leak);
            MeshBatch.Freeze(l, g.slit);
            var col = l.gameObject.AddComponent<BoxCollider>();   // on the leaf, so it rises with it
            col.size = new Vector3(3.8f, 3.2f, 0.25f);
            g.Apply();
            return g;
        }

        void Apply()
        {
            float f = 0.85f + 0.15f * Mathf.PerlinNoise(Time.time * 5f, 2f);
            TunnelKit.Emit(slit, TunnelProps.Amber * glow * 1.6f * f);
            TunnelKit.Additive(slitFlare, TunnelProps.Amber * glow * 0.7f * f);
            if (leak) TunnelKit.SetFloat(leak, "_Intensity", 0.14f * glow * 2f * f);
        }

        /// <summary>Already open (debug start past the gate).</summary>
        public void SetOpen() { Open = true; busy = false; lift = 3.05f; liftV = 0f; glow = 0.6f; }

        /// <summary>Power reaches the motor, which tries and fails: the leaf judders, the motor sparks, it drops back.</summary>
        public IEnumerator Strain()
        {
            if (Open) yield break;
            busy = true;
            Vector3 motor = transform.TransformPoint(1.2f, 1.75f, -0.42f);
            Sfx.Play(Sound.Charge, motor, 0.8f, 0.5f);
            for (float t = 0; t < 1.1f; t += Time.deltaTime)
            {
                shudder = 0.012f;
                lift = Mathf.Lerp(0f, 0.04f, t / 1.1f);
                if (Random.value < Time.deltaTime * 6f) Impact.Sparks(motor, -transform.forward + Vector3.up, new Color(1f, 0.75f, 0.4f), 10, 2f);
                yield return null;
            }
            Sfx.Play(Sound.Crack, motor, 0.8f, 0.7f);
            Impact.Sparks(motor, -transform.forward, new Color(1f, 0.75f, 0.4f), 40, 3f);
            Feel.Flash(motor, new Color(1f, 0.7f, 0.4f), 2.5f, 2.5f, 0.15f);
            lift = 0f; liftV = -0.6f;
            yield return new WaitForSeconds(0.12f);
            Sfx.Play(Sound.Thump, transform.position, 0.9f, 0.6f);
            Feel.Shake(0.008f);
            TunnelsFxUtil.DustFall(transform.TransformPoint(0, 1.9f, -0.3f), 1f, 3f);
            busy = false;
        }

        public void Push(Vector3 impulse, bool heavy)
        {
            if (Open || busy) return;
            if (!armed)
            {
                shudder = 0.015f;
                Sfx.Play(Sound.Thump, transform.position, 0.5f);
                return;
            }
            if (cleared != null && !cleared())
            {
                shudder = 0.02f;
                Sfx.Play(Sound.Thump, transform.position, 0.6f);
                Impact.Dust(transform.TransformPoint(0, -1.5f, -0.3f), 0.8f);
                Hud.Say("Rocks are still jamming it.", 2f);
                return;
            }
            if (!heavy)
            {
                // it gives a hand's width, then slams back down
                liftV = 1.1f;
                Feel.Shake(0.01f);
                Sfx.Play(Sound.Thump, transform.position, 0.8f);
                Impact.Sparks(transform.TransformPoint(-1.9f, -1.2f, -0.1f), Vector3.right, new Color(1f, 0.75f, 0.4f), 16, 2f);
                Impact.Sparks(transform.TransformPoint(1.9f, -1.2f, -0.1f), Vector3.left, new Color(1f, 0.75f, 0.4f), 16, 2f);
                Hud.Say("It moves. Push with both hands.", 2f);
                return;
            }
            Open = true;
            StartCoroutine(Burst());
        }

        IEnumerator Burst()
        {
            busy = true;
            // anticipation: the leaf takes the load and bows
            Feel.HitStop(0.07f);
            Sfx.Play(Sound.PushHeavy, transform.position, 0.8f, 0.7f);
            for (float t = 0; t < 0.18f; t += Time.deltaTime) { shudder = 0.03f; leaf.localScale = new Vector3(1f, 1f, 1f + t * 2f); yield return null; }
            leaf.localScale = Vector3.one;
            // impact
            Impact.Spawn(transform.position + Vector3.down * 0.5f, -transform.forward, Palette.Blue, ImpactKind.Heavy, 2f);
            Sfx.Play(Sound.Door, transform.position, 1f);
            Sfx.Play(Sound.Rumble, transform.position, 0.8f, 1.1f);
            Feel.Shake(0.03f);
            glow = 1f;
            // follow-through: shoots up into the header, rebounds, settles
            float y = lift, v = 9f;
            for (float t = 0; t < 1.4f; t += Time.deltaTime)
            {
                float dt = Time.deltaTime;
                v -= 14f * dt;
                y += v * dt;
                if (y > 3.15f) { y = 3.15f; if (v > 0.5f) { Sfx.Play(Sound.Thump, transform.position + Vector3.up * 1.8f, 1f, 0.5f); TunnelsFxUtil.DustFall(transform.TransformPoint(0, 2.0f, -0.3f), 1.5f, 3.6f); Feel.Shake(0.015f); } v = -v * 0.25f; }
                if (y < 2.9f && v < 0f && t > 0.3f) { y = 2.9f; v = Mathf.Abs(v) * 0.3f; }
                if (Random.value < dt * 30f)
                {
                    float sx = Random.value < 0.5f ? -1.9f : 1.9f;
                    Impact.Sparks(transform.TransformPoint(sx, y - 1.5f, -0.1f), new Vector3(-sx, 0.4f, -0.5f), new Color(1f, 0.75f, 0.4f), 8, 2.5f);
                }
                lift = y;
                yield return null;
            }
            for (float t = 0; t < 0.5f; t += Time.deltaTime) { lift = Mathf.Lerp(lift, 3.05f, t * 2f); yield return null; }
            lift = 3.05f;
            busy = false;
            OnOpened?.Invoke();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (!Open && !busy)
            {
                // spring back down onto the jam (a one-hand push only lifts it for a moment)
                liftV -= 9.8f * dt;
                lift += liftV * dt;
                if (lift < 0f)
                {
                    if (liftV < -0.8f) { Sfx.Play(Sound.Thump, transform.position, 0.7f, 0.7f); Impact.Dust(transform.TransformPoint(0, -1.55f, -0.2f), 0.6f); Feel.Shake(0.006f); }
                    lift = 0f; liftV = 0f;
                }
            }
            shudder = Mathf.MoveTowards(shudder, 0f, dt * 0.08f);
            leaf.localPosition = Vector3.up * lift + (shudder > 0f ? Random.insideUnitSphere * shudder : Vector3.zero);
            glow = Mathf.MoveTowards(glow, Open ? 0.6f : 0.25f, dt * 0.5f);
            Apply();
        }
    }
}
