using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Cast-concrete station console that rises out of the floor: chamfered foot with a steel kick ring, a tapered
    /// column whose cracks carry the station's power, a painted head with a steel top plate, a stencilled plate and a
    /// status lamp behind a lens (blinking red offline, amber while being repaired, cold white once online).
    /// </summary>
    public class StnPlinth : MonoBehaviour
    {
        public enum Status { Offline, Working, Online }
        public Status State { get; private set; }
        public bool Ready { get; private set; }
        public float TopY { get; private set; }
        Material veins;
        Renderer lens, halo;
        Color accent;
        float surge, phase;
        static readonly Color ColdWhite = new Color(0.85f, 0.93f, 1f);

        public static StnPlinth Create(Transform parent, Vector3 local, float topY, string label, Color accent, float delay)
        {
            var g = StnKit.Group("Plinth" + label, parent, local);
            var p = g.gameObject.AddComponent<StnPlinth>();
            p.accent = accent;
            p.TopY = topY;
            p.phase = Random.value;
            var concDark = Mats.Stone(Palette.Stone, Color.black, Surface.Concrete, 0.1f);
            p.veins = new Material(Mats.Stone(Palette.StoneLight, accent * 0.02f, Surface.Concrete, 0.2f, accent * 0.12f, 0f, accent * 0.4f));
            var s = StnKit.Group("Static", g, Vector3.zero);
            StnKit.Bev("Foot", concDark, s, new Vector3(0, 0.05f, 0), new Vector3(0.56f, 0.1f, 0.56f), 0.02f);
            StnKit.Bev("Kick", StnKit.SteelDark, s, new Vector3(0, 0.115f, 0), new Vector3(0.5f, 0.03f, 0.5f), 0.006f);
            float colH = Mathf.Max(0.2f, topY - 0.23f);
            Build.Shape("Column", StnKit.Frustum(0.4f, 0.4f, 0.32f, 0.32f, colH), p.veins, s, new Vector3(0, 0.13f, 0), Vector3.one);
            StnKit.Bev("Head", StnKit.Paint, s, new Vector3(0, topY - 0.05f, 0), new Vector3(0.42f, 0.1f, 0.42f), 0.012f);
            StnKit.Bev("TopPlate", StnKit.Steel, s, new Vector3(0, topY - 0.004f, 0), new Vector3(0.44f, 0.012f, 0.44f), 0.004f);
            StnKit.Bev("LabelPlate", StnKit.SteelDark, s, new Vector3(0, topY - 0.3f, -0.177f), new Vector3(0.2f, 0.07f, 0.01f), 0.003f);
            StnKit.Pipe("Conduit", StnKit.PaintDark, s, new Vector3(0.13f, 0.12f, 0.21f), new Vector3(0.13f, topY - 0.1f, 0.21f), 0.022f, 8);
            StnKit.Pipe("Conduit", StnKit.Steel, s, new Vector3(-0.1f, 0.12f, 0.21f), new Vector3(-0.1f, topY - 0.1f, 0.21f), 0.016f, 8);
            StnKit.Ring("LampBezel", StnKit.Machined, s, new Vector3(0.15f, topY - 0.05f, -0.212f), 0.02f, 0.005f, Quaternion.Euler(90, 0, 0), 14, 5);
            StnKit.Bake(s);
            StnKit.Text("Label", g, new Vector3(0, topY - 0.3f, -0.184f), Quaternion.identity, "STATION " + label, 0.0042f, new Color(0.72f, 0.72f, 0.68f));
            p.lens = Build.Shape("StatusLens", Meshes.Sphere, StnKit.Lens(Palette.Red), g, new Vector3(0.15f, topY - 0.05f, -0.214f), new Vector3(0.03f, 0.03f, 0.016f)).GetComponent<MeshRenderer>();
            p.halo = StnKit.Halo("StatusGlow", g, new Vector3(0.15f, topY - 0.05f, -0.23f), Color.white, 0.12f);
            StnRise.Begin(g, Vector3.down * (topY + 0.35f), 1.1f, delay, true, () =>
            {
                p.Ready = true;
                Sfx.Play(Sound.Thump, g.position, 0.6f, 0.8f);
                Feel.Shake(0.003f);
            });
            p.StartCoroutine(p.RiseSound(delay));
            return p;
        }

        IEnumerator RiseSound(float delay)
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);
            Sfx.Play(Sound.Rumble, transform.position, 0.45f, 1.5f);
            Sfx.Play(Sound.Pull, transform.position, 0.35f, 0.7f);
        }

        public void Set(Status s)
        {
            if (s == Status.Online && State != Status.Online)
            {
                surge = 1f;
                Vector3 p = transform.TransformPoint(new Vector3(0, TopY, 0));
                Feel.Flash(p, ColdWhite, 3f, 3f, 0.35f);
                Impact.Sparks(p, Vector3.up, accent, 30, 2.5f);
                StnShockRing.Spawn(transform.position, accent, 1.4f, 0.8f);
            }
            State = s;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            surge = Mathf.MoveTowards(surge, 0f, dt * 0.9f);
            Color c;
            float vein;
            switch (State)
            {
                case Status.Offline:
                    bool blink = Mathf.Repeat(Time.time * 0.8f + phase, 1f) < 0.16f;
                    c = Palette.Red * (blink ? 2.6f : 0.25f);
                    vein = 0.3f + 0.1f * Mathf.Sin(Time.time * 1.3f + phase * 6f);
                    break;
                case Status.Working:
                    c = accent * (1.3f + 0.4f * Mathf.Sin(Time.time * 2.4f + phase * 6f));
                    vein = 0.8f + 0.2f * Mathf.Sin(Time.time * 2.4f);
                    break;
                default:
                    c = ColdWhite * 1.9f;
                    vein = 1.5f;
                    break;
            }
            c += Color.white * surge * 3f;
            StnKit.Tint(lens, c, true);
            StnKit.Tint(halo, c * 0.13f);
            if (veins != null)
            {
                Color vc = State == Status.Online ? Color.Lerp(accent, ColdWhite, 0.35f) : accent;
                veins.SetColor("_VeinColor", vc * (vein + surge * 2.5f));
                veins.SetColor("_EmissionColor", accent * (0.02f + surge * 0.12f));
            }
        }

        void OnDestroy() { if (veins != null) Destroy(veins); }
    }

    // ==================================================================================================== Station A
    /// <summary>
    /// Station A: three heavy concrete rotors floating inside brass-terminalled stator rings on a steel mast. Each must
    /// be twisted until its contact arm points at its terminal. Twisting ratchets through detents (ticks, sparks off the
    /// rim, grinding when spun fast); the terminal lamp and an arc across the gap grow as the arm comes round; let go
    /// close enough and it snaps home: a small pull-back, a hard clunk, sparks, a dip and settle, then it locks and a
    /// steady current hangs across the gap.
    /// </summary>
    public class StnContactRig : MonoBehaviour
    {
        public readonly List<StnContact> contacts = new List<StnContact>();
        StnArc column;
        float completeT = -1f;
        Color accent;

        public bool AllLocked
        {
            get
            {
                if (contacts.Count == 0) return false;
                foreach (var c in contacts) if (c == null || !c.Locked) return false;
                return true;
            }
        }

        public static StnContactRig Create(Transform parent, Vector3 c, float chest, Color accent, float[] startYaw)
        {
            var g = StnKit.Group("ContactRig", parent, new Vector3(c.x, 0, c.z));
            var rig = g.gameObject.AddComponent<StnContactRig>();
            rig.accent = accent;
            var s = StnKit.Group("Static", g, Vector3.zero);
            float topY = chest - 0.25f;
            float mastTop = chest + 0.48f;
            StnKit.Bev("MastFoot", StnKit.SteelDark, s, new Vector3(0, topY + 0.02f, 0.2f), new Vector3(0.12f, 0.04f, 0.08f), 0.006f);
            StnKit.Bev("Mast", StnKit.SteelDark, s, new Vector3(0, (topY + mastTop) * 0.5f, 0.25f), new Vector3(0.035f, mastTop - topY, 0.035f), 0.006f);
            StnKit.Cyl("MastCap", StnKit.Machined, s, new Vector3(0, mastTop + 0.01f, 0.25f), 0.03f, 0.02f, 0.005f);
            var rotorMesh = StnKit.ChamferCylinder(0.13f, 0.05f, 0.008f, 24);
            var rotorMat = Mats.Stone(Palette.StoneLight, accent * 0.02f, Surface.Concrete, 0.25f, accent * 0.18f, 0f, accent * 0.9f);
            for (int i = 0; i < 3; i++)
            {
                float y = chest + 0.05f + i * 0.17f;
                // stator: open ring, gap at the back where the mast arm holds it
                StnKit.Ring("Stator", StnKit.Steel, s, new Vector3(0, y, 0), 0.168f, 0.011f, Quaternion.Euler(0, -120f, 0), 30, 6, 300f);
                StnKit.Bev("StatorArm", StnKit.SteelDark, s, new Vector3(0, y, 0.21f), new Vector3(0.028f, 0.02f, 0.085f), 0.004f);
                StnKit.Bev("Terminal", StnKit.Brass, s, new Vector3(0, y, -0.18f), new Vector3(0.045f, 0.05f, 0.03f), 0.006f);
                StnKit.Bev("TerminalClamp", StnKit.Machined, s, new Vector3(0, y + 0.03f, -0.182f), new Vector3(0.03f, 0.012f, 0.02f), 0.003f);
                var lens = Build.Shape("TerminalLens", Meshes.Sphere, StnKit.Lens(accent), g, new Vector3(0, y + 0.045f, -0.183f), Vector3.one * 0.018f).GetComponent<MeshRenderer>();
                var halo = StnKit.Halo("TerminalGlow", g, new Vector3(0, y + 0.045f, -0.19f), Color.white, 0.08f);
                var term = StnKit.Group("TerminalPoint", g, new Vector3(0, y, -0.165f));

                Vector3 world = parent.TransformPoint(new Vector3(c.x, y, c.z));
                var t = Throwable.CreateWith("Contact", rotorMesh, rotorMat, world, Vector3.one, parent.rotation * Quaternion.Euler(0, startYaw[i], 0));
                t.rb.isKinematic = true; t.anchored = true; t.twistable = true; t.yawOnly = true;
                t.transform.SetParent(g, true);   // shakes and folds with its station
                t.rb.interpolation = RigidbodyInterpolation.None;
                StnKit.Ring("Inlay", StnKit.Brass, t.transform, new Vector3(0, 0.0255f, 0), 0.1f, 0.005f, null, 24, 5);
                StnKit.Cyl("Hub", StnKit.Machined, t.transform, Vector3.zero, 0.034f, 0.07f, 0.006f, null, 16);
                StnKit.Bev("Arm", StnKit.Brass, t.transform, new Vector3(0, 0.004f, -0.11f), new Vector3(0.026f, 0.02f, 0.12f), 0.005f);
                var tip = Build.Shape("Electrode", Meshes.Sphere, StnKit.Copper, t.transform, new Vector3(0, 0.004f, -0.172f), Vector3.one * 0.022f).transform;
                var tipHalo = StnKit.Halo("ElectrodeGlow", t.transform, new Vector3(0, 0.004f, -0.172f), Color.white, 0.05f);
                var sc = t.gameObject.AddComponent<StnContact>();
                sc.Init(t, lens, halo, tipHalo, tip, term, accent, g);
                rig.contacts.Add(sc);
                StnGrow.In(t.transform, 0.45f, 0.1f + i * 0.12f);
            }
            StnKit.Bake(s);
            rig.column = StnArc.Create(g, accent, 0.012f, 12);
            rig.column.fromPoint = Vector3.zero;
            rig.column.jag = 0.02f;
            return rig;
        }

        /// <summary>All three seated: a current climbs the stack terminal to terminal.</summary>
        public void Complete()
        {
            completeT = 0f;
            if (contacts.Count >= 3 && contacts[0] != null && contacts[2] != null)
            {
                column.from = contacts[0].Terminal;
                column.to = contacts[2].Terminal;
                column.crackle = true;
            }
            Sfx.Play(Sound.Charge, transform.position + Vector3.up * 1.3f, 0.7f, 1.3f);
        }

        void Update()
        {
            if (completeT < 0f) return;
            completeT += Time.deltaTime;
            column.intensity = Mathf.Clamp01(completeT * 3f) * (completeT < 0.6f ? 1.4f : 0.55f + 0.1f * Mathf.Sin(Time.time * 9f));
        }

        void OnDestroy()
        {
            foreach (var c in contacts) if (c != null) Destroy(c.gameObject);
        }
    }

    /// <summary>Feel for one Station A rotor (lives on the Throwable).</summary>
    public class StnContact : MonoBehaviour
    {
        public bool Locked { get; private set; }
        public Transform Terminal => terminal;
        Throwable t;
        Renderer lens, halo, tipHalo;
        Transform tip, terminal;
        StnArc arc;
        Color accent;
        Vector3 home;
        float phase, lastYaw, travel, grindT, snapT = -1f, err0, dip, lockGlow, bobT;
        bool wasHeld, impacted;

        public void Init(Throwable t, Renderer lens, Renderer halo, Renderer tipHalo, Transform tip, Transform terminal, Color accent, Transform rigRoot)
        {
            this.t = t; this.lens = lens; this.halo = halo; this.tipHalo = tipHalo; this.tip = tip; this.terminal = terminal; this.accent = accent;
            home = t.transform.localPosition;
            phase = Random.value * 6f;
            lastYaw = transform.eulerAngles.y;
            arc = StnArc.Create(rigRoot, accent, 0.008f, 7);
            arc.from = tip;
            arc.to = terminal;
            arc.jag = 0.012f;
        }

        float RefYaw => Arena.Placed ? Arena.Root.eulerAngles.y : 0f;
        float Error => Mathf.DeltaAngle(RefYaw, transform.eulerAngles.y);

        void Update()
        {
            if (t == null || transform.lossyScale.sqrMagnitude < 1e-6f) return;
            float dt = Time.deltaTime;
            bool held = t.held;
            if (held != wasHeld) t.rb.interpolation = held ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
            float err = Error, aerr = Mathf.Abs(err);

            if (Locked)
            {
                lockGlow = Mathf.MoveTowards(lockGlow, 0f, dt * 1.6f);
                dip = Mathf.MoveTowards(dip, 0f, dt * 3f);
                bobT += dt;
                transform.localPosition = home + Vector3.down * (0.008f * dip * Mathf.Cos(bobT * 18f) * dip);
                arc.intensity = 0.32f + lockGlow * 0.9f + 0.05f * Mathf.Sin(Time.time * 11f + phase);
                StnKit.Tint(lens, accent * (2.4f + lockGlow * 3f), true);
                StnKit.Tint(halo, accent * (0.22f + lockGlow * 0.4f));
                StnKit.Tint(tipHalo, accent * (0.18f + lockGlow * 0.5f));
                wasHeld = held;
                return;
            }

            if (snapT >= 0f) { Snap(dt); wasHeld = held; return; }

            if (held)
            {
                float d = Mathf.DeltaAngle(lastYaw, transform.eulerAngles.y);
                travel += Mathf.Abs(d);
                if (travel >= 30f)
                {
                    // Detent: the ratchet clicks over, a few sparks jump off the rim.
                    travel -= 30f;
                    Sfx.Play(Sound.Button, tip.position, 0.24f, Random.Range(0.5f, 0.6f));
                    Impact.Sparks(tip.position, Vector3.up, accent, 4, 0.7f);
                }
                float speed = Mathf.Abs(d) / Mathf.Max(1e-4f, dt);
                grindT -= dt;
                if (speed > 140f && grindT <= 0f)
                {
                    grindT = 0.12f;
                    Vector3 tangent = Vector3.Cross(Vector3.up, tip.position - transform.position).normalized * Mathf.Sign(d);
                    Impact.Sparks(tip.position, tangent + Vector3.up * 0.3f, accent, 5, 1.4f);
                    if (Random.value < 0.3f) Sfx.Play(Sound.Debris, tip.position, 0.12f, 1.8f);
                }
            }
            else
            {
                bobT += dt;
                transform.localPosition = home + Vector3.up * Mathf.Sin(bobT * 1.7f + phase) * 0.003f;
                if ((wasHeld && aerr < 14f) || aerr < 9f) BeginSnap(err);
            }
            lastYaw = transform.eulerAngles.y;
            wasHeld = held;

            // Proximity: the terminal wakes as the arm comes round, an arc reaches across the gap.
            float k = 1f - Mathf.Clamp01(aerr / 35f);
            float call = held && aerr < 14f ? 0.6f + 0.4f * Mathf.Sin(Time.time * 18f) : 1f;
            StnKit.Tint(lens, accent * (0.22f + 2.2f * k * k) * call, true);
            StnKit.Tint(halo, accent * (0.03f + 0.25f * k * k) * call);
            StnKit.Tint(tipHalo, accent * 0.15f * k);
            arc.intensity = k > 0.62f ? (k - 0.62f) / 0.38f * (held ? 1f : 0.5f) : 0f;
            arc.crackle = k > 0.8f;
        }

        void BeginSnap(float err)
        {
            snapT = 0f;
            err0 = err;
            impacted = false;
            t.canGrab = () => false;
            t.rb.interpolation = RigidbodyInterpolation.None;
        }

        void Snap(float dt)
        {
            snapT += dt;
            float sign = err0 >= 0f ? 1f : -1f;
            float yaw;
            if (snapT < 0.05f) yaw = err0 + sign * 2.5f * Mathf.Sin(snapT / 0.05f * Mathf.PI * 0.5f);           // pulls back
            else if (snapT < 0.12f)
            {
                float u = (snapT - 0.05f) / 0.07f;
                yaw = Mathf.Lerp(err0 + sign * 2.5f, -sign * 3.5f, u * u);                                     // drives in
            }
            else
            {
                float u = snapT - 0.12f;
                yaw = -sign * 3.5f * Mathf.Exp(-u * 12f) * Mathf.Cos(u * 38f);                                   // rings out
                if (!impacted) { impacted = true; Clunk(); }
            }
            transform.rotation = Quaternion.Euler(0, RefYaw + yaw, 0);
            transform.localPosition = home + Vector3.down * (0.008f * dip);
            dip = Mathf.MoveTowards(dip, 0f, dt * 2.5f);
            arc.intensity = impacted ? 1.4f : 0.6f;
            if (snapT > 0.5f)
            {
                transform.rotation = Quaternion.Euler(0, RefYaw, 0);
                Locked = true;
                snapT = -1f;
                bobT = 0f;
            }
        }

        void Clunk()
        {
            Vector3 p = terminal.position;
            Sfx.Play(Sound.Thump, p, 0.85f, 1.45f);
            Sfx.Play(Sound.Insert, p, 0.55f, 1.25f);
            Feel.HitStop(0.035f);
            Feel.Shake(0.003f);
            Impact.Sparks(p, (p - transform.position).normalized + Vector3.up * 0.4f, accent, 28, 2.2f);
            Feel.Flash(p, accent, 2.5f, 2f, 0.22f);
            lockGlow = 1f;
            dip = 1f;
        }

        void OnDestroy() { if (arc != null) Destroy(arc.gameObject); }
    }

    // ==================================================================================================== Station B
    /// <summary>
    /// Station B: a breaker panel. Each switch button has a heavy knife lever beside it that throws when the button is
    /// pressed in the right order (lift, slam down, clunk, sparks off the pivot, its lamp ignites); a wrong press springs
    /// every lever back up with a buzz and a red flash.
    /// </summary>
    public class StnBreaker : MonoBehaviour
    {
        class Lever { public Transform pivot; public Renderer lamp, halo; public float from, to, t = -1f, delay; public bool down, impacted, reset; }
        readonly Lever[] levers = new Lever[4];
        readonly Renderer[] seq = new Renderer[4];
        Vector3 home;
        float jolt, failT = -1f, doneT = -1f;
        int progress;
        Color accent;
        const float Up = -35f, Down = -150f;

        public static StnBreaker Create(Transform parent, Vector3 c, float chest, Color accent)
        {
            var g = StnKit.Group("BreakerPanel", parent, new Vector3(c.x, 0, c.z));
            var b = g.gameObject.AddComponent<StnBreaker>();
            b.accent = accent;
            b.home = g.localPosition;
            var s = StnKit.Group("Static", g, Vector3.zero);
            float topY = chest - 0.25f;
            StnKit.Bev("Neck", StnKit.SteelDark, s, new Vector3(0, topY + 0.03f, -0.05f), new Vector3(0.2f, 0.06f, 0.16f), 0.008f);
            StnKit.Bev("Back", StnKit.Paint, s, new Vector3(0, chest + 0.05f, -0.14f), new Vector3(0.74f, 0.6f, 0.06f), 0.012f);
            StnKit.Bev("FrameT", StnKit.Steel, s, new Vector3(0, chest + 0.345f, -0.175f), new Vector3(0.74f, 0.022f, 0.016f), 0.004f);
            StnKit.Bev("FrameB", StnKit.Steel, s, new Vector3(0, chest - 0.245f, -0.175f), new Vector3(0.74f, 0.022f, 0.016f), 0.004f);
            StnKit.Bev("FrameL", StnKit.Steel, s, new Vector3(-0.36f, chest + 0.05f, -0.175f), new Vector3(0.022f, 0.6f, 0.016f), 0.004f);
            StnKit.Bev("FrameR", StnKit.Steel, s, new Vector3(0.36f, chest + 0.05f, -0.175f), new Vector3(0.022f, 0.6f, 0.016f), 0.004f);
            StnKit.Bev("Nameplate", StnKit.Brass, s, new Vector3(0, chest - 0.2f, -0.173f), new Vector3(0.2f, 0.04f, 0.006f), 0.002f);
            StnKit.Pipe("Conduit", StnKit.PaintDark, s, new Vector3(0.3f, chest - 0.25f, -0.12f), new Vector3(0.3f, 0.05f, -0.12f), 0.025f, 8);
            StnKit.Bev("Junction", StnKit.SteelDark, s, new Vector3(0.3f, 0.06f, -0.12f), new Vector3(0.12f, 0.12f, 0.1f), 0.01f);
            StnKit.Text("Name", g, new Vector3(0, chest - 0.2f, -0.177f), Quaternion.identity, "AUX BUS 7-B", 0.0032f, new Color(0.2f, 0.16f, 0.1f));
            for (int i = 0; i < 4; i++)
            {
                float bx = -0.18f + (i % 2) * 0.36f, by = chest - 0.03f + (i / 2) * 0.2f;
                float lx = bx + (i % 2 == 0 ? -0.13f : 0.13f);
                StnKit.Bev("PivotBlock", StnKit.SteelDark, s, new Vector3(lx, by, -0.18f), new Vector3(0.05f, 0.07f, 0.03f), 0.006f);
                StnKit.Cyl("PivotPin", StnKit.Machined, s, new Vector3(lx, by, -0.2f), 0.012f, 0.07f, 0.003f, Quaternion.Euler(0, 0, 90), 10);
                StnKit.Ring("LampBezel", StnKit.Machined, s, new Vector3(lx, by + 0.12f, -0.172f), 0.016f, 0.004f, Quaternion.Euler(90, 0, 0), 12, 4);
                var pivot = StnKit.Group("Lever", g, new Vector3(lx, by, -0.2f));
                pivot.localRotation = Quaternion.Euler(Up, 0, 0);
                StnKit.Bev("Arm", StnKit.Machined, pivot, new Vector3(0, 0.055f, 0), new Vector3(0.016f, 0.11f, 0.016f), 0.004f);
                Build.Shape("Knob", Meshes.Sphere, StnKit.HazardPaint, pivot, new Vector3(0, 0.115f, 0), Vector3.one * 0.032f);
                var lamp = Build.Shape("Lamp", Meshes.Sphere, StnKit.Lens(accent), g, new Vector3(lx, by + 0.12f, -0.176f), new Vector3(0.022f, 0.022f, 0.012f)).GetComponent<MeshRenderer>();
                var halo = StnKit.Halo("LampGlow", g, new Vector3(lx, by + 0.12f, -0.19f), Color.white, 0.07f);
                b.levers[i] = new Lever { pivot = pivot, lamp = lamp, halo = halo, from = Up, to = Up };
            }
            for (int k = 0; k < 4; k++)
            {
                StnKit.Ring("SeqBezel", StnKit.Machined, s, new Vector3(-0.06f + k * 0.04f, chest + 0.315f, -0.172f), 0.012f, 0.003f, Quaternion.Euler(90, 0, 0), 10, 4);
                b.seq[k] = Build.Shape("SeqLamp", Meshes.Sphere, StnKit.Lens(accent), g, new Vector3(-0.06f + k * 0.04f, chest + 0.315f, -0.175f), new Vector3(0.016f, 0.016f, 0.01f)).GetComponent<MeshRenderer>();
            }
            StnKit.Bake(s);
            StnGrow.In(g, 0.5f);
            return b;
        }

        /// <summary>Correct switch: its lever throws.</summary>
        public void Throw(int id)
        {
            if (id < 0 || id >= 4) return;
            var l = levers[id];
            if (l.down) return;
            l.down = true; l.reset = false; l.impacted = false;
            l.from = Up; l.to = Down; l.t = 0f; l.delay = 0f;
            progress = Mathf.Min(4, progress + 1);
        }

        /// <summary>Wrong switch: everything springs back.</summary>
        public void Fail()
        {
            failT = 0f;
            float d = 0f;
            for (int i = 0; i < 4; i++)
            {
                var l = levers[i];
                if (!l.down) continue;
                l.down = false; l.reset = true; l.impacted = false;
                l.from = Down; l.to = Up; l.t = 0f; l.delay = d;
                d += 0.07f;
            }
            progress = 0;
            Vector3 p = transform.TransformPoint(new Vector3(0, Arena.EyeHeight - 0.05f, -0.18f));
            Sfx.Play(Sound.Crack, p, 0.7f, 0.8f);
            StnKit.OneShot("dist_electric_buzz", p, 0.75f, 1.35f);
            Impact.Sparks(p + Vector3.up * 0.05f, Vector3.up, Palette.Red, 30, 2.2f);
            jolt = 1f;
        }

        public void Complete()
        {
            doneT = 0f;
            Vector3 p = transform.TransformPoint(new Vector3(0, Arena.EyeHeight - 0.3f, -0.18f));
            Sfx.Play(Sound.Thump, p, 1f, 0.7f);
            Feel.Shake(0.004f);
            jolt = 1.5f;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            for (int i = 0; i < 4; i++)
            {
                var l = levers[i];
                if (l.t >= 0f)
                {
                    if (l.delay > 0f) { l.delay -= dt; }
                    else
                    {
                        l.t += dt;
                        float a;
                        if (!l.reset)
                        {
                            // throw: lift (anticipation), slam through, overshoot, settle
                            if (l.t < 0.07f) a = Mathf.Lerp(l.from, l.from + 9f, Mathf.Sin(l.t / 0.07f * Mathf.PI * 0.5f));
                            else if (l.t < 0.15f) { float u = (l.t - 0.07f) / 0.08f; a = Mathf.Lerp(l.from + 9f, l.to - 9f, u * u); }
                            else
                            {
                                float u = l.t - 0.15f;
                                a = l.to - 9f * Mathf.Exp(-u * 11f) * Mathf.Cos(u * 30f);
                                if (!l.impacted) { l.impacted = true; LeverClunk(l, false); }
                            }
                        }
                        else
                        {
                            // spring back up
                            float u = Mathf.Clamp01(l.t / 0.11f);
                            a = l.t < 0.11f ? Mathf.Lerp(l.from, l.to + 7f, 1f - (1f - u) * (1f - u))
                                            : l.to + 7f * Mathf.Exp(-(l.t - 0.11f) * 12f) * Mathf.Cos((l.t - 0.11f) * 32f);
                            if (!l.impacted && l.t >= 0.11f) { l.impacted = true; LeverClunk(l, true); }
                        }
                        l.pivot.localRotation = Quaternion.Euler(a, 0, 0);
                        if (l.t > 0.6f) { l.pivot.localRotation = Quaternion.Euler(l.to, 0, 0); l.t = -1f; }
                    }
                }
                Color c;
                if (doneT >= 0f) c = Mathf.Clamp01(doneT * 6f - i * 0.6f) > 0f ? new Color(0.9f, 0.95f, 1f) * 2.2f : accent * 2f;
                else if (failT >= 0f && failT < 0.7f) c = Mathf.Repeat(failT * 5f, 1f) < 0.5f ? Palette.Red * 3f : Palette.Red * 0.1f;
                else c = l.down ? accent * 2.3f : accent * 0.12f;
                StnKit.Tint(l.lamp, c, true);
                StnKit.Tint(l.halo, c * 0.1f);
            }
            for (int k = 0; k < 4; k++)
            {
                Color c = doneT >= 0f ? new Color(0.9f, 0.95f, 1f) * 2f : (failT >= 0f && failT < 0.7f) ? Palette.Red * (Mathf.Repeat(failT * 5f, 1f) < 0.5f ? 2.5f : 0.1f)
                    : k < progress ? accent * 2f : accent * 0.08f;
                StnKit.Tint(seq[k], c, true);
            }
            if (failT >= 0f) failT += dt;
            if (doneT >= 0f) doneT += dt;
            jolt = Mathf.MoveTowards(jolt, 0f, dt * 6f);
            transform.localPosition = home + new Vector3(0, 0, 0.004f * jolt * Mathf.Sin(Time.time * 60f));
        }

        void LeverClunk(Lever l, bool up)
        {
            Vector3 p = l.pivot.position;
            Sfx.Play(Sound.Thump, p, up ? 0.45f : 0.8f, up ? 1.7f : 1.3f);
            Sfx.Play(Sound.Button, p, 0.6f, up ? 1.3f : 0.75f);
            if (!up)
            {
                Impact.Sparks(p + Vector3.back * 0.02f, Vector3.up + Vector3.back, accent, 16, 1.6f);
                Feel.Flash(p, accent, 1.5f, 1.5f, 0.15f);
                Feel.HitStop(0.03f);
                jolt = Mathf.Max(jolt, 0.8f);
            }
        }
    }

    /// <summary>The incident memo with the restart sequence, on a lit notice stand. It flickers for attention.</summary>
    public class StnMemo : MonoBehaviour
    {
        Renderer bulb, pool, flare;
        float attention, nextFlick;
        static readonly Color Lamp = new Color(1f, 0.82f, 0.6f);

        public static StnMemo Create(Transform parent, Vector3 boardPos, Vector3 textPos, string text)
        {
            var g = StnKit.Group("MemoStand", parent, boardPos);
            var m = g.gameObject.AddComponent<StnMemo>();
            var s = StnKit.Group("Static", g, Vector3.zero);
            float floorY = -boardPos.y;
            StnKit.Bev("Slate", StnKit.Lit(new Color(0.16f, 0.17f, 0.17f), Color.black, 0.3f), s, Vector3.zero, new Vector3(0.75f, 0.65f, 0.02f), 0.005f);
            StnKit.Bev("FrameT", StnKit.Steel, s, new Vector3(0, 0.335f, 0), new Vector3(0.79f, 0.025f, 0.035f), 0.006f);
            StnKit.Bev("FrameB", StnKit.Steel, s, new Vector3(0, -0.335f, 0), new Vector3(0.79f, 0.025f, 0.035f), 0.006f);
            StnKit.Bev("FrameL", StnKit.Steel, s, new Vector3(-0.385f, 0, 0), new Vector3(0.025f, 0.67f, 0.035f), 0.006f);
            StnKit.Bev("FrameR", StnKit.Steel, s, new Vector3(0.385f, 0, 0), new Vector3(0.025f, 0.67f, 0.035f), 0.006f);
            foreach (float x in new[] { -0.3f, 0.3f })
            {
                StnKit.Pipe("Leg", StnKit.SteelDark, s, new Vector3(x, -0.335f, 0.02f), new Vector3(x, floorY + 0.02f, 0.02f), 0.012f, 8);
                StnKit.Bev("FootBar", StnKit.SteelDark, s, new Vector3(x, floorY + 0.015f, 0.02f), new Vector3(0.05f, 0.03f, 0.4f), 0.006f);
            }
            // clip lamp over the board
            StnKit.Pipe("LampArm", StnKit.Machined, s, new Vector3(0, 0.345f, 0.01f), new Vector3(0, 0.45f, -0.12f), 0.006f, 6);
            StnKit.Cyl("LampShade", StnKit.PaintDark, s, new Vector3(0, 0.45f, -0.14f), 0.05f, 0.06f, 0.005f, Quaternion.Euler(-55, 0, 0), 14);
            StnKit.Bake(s);
            m.bulb = Build.Shape("Bulb", Meshes.Sphere, Mats.Glow(Color.white), g, new Vector3(0, 0.43f, -0.165f), Vector3.one * 0.025f).GetComponent<MeshRenderer>();
            m.flare = Fixtures.Flare("LampFlare", g, new Vector3(0, 0.425f, -0.17f), Color.white, 0.3f).GetComponent<MeshRenderer>();
            m.pool = Build.Shape("Wash", Meshes.QuadMesh, Mats.Soft(Color.white), g, new Vector3(0, 0.05f, -0.012f), new Vector3(0.85f, 0.75f, 1f)).GetComponent<MeshRenderer>();

            var memo = StnKit.Text("Memo", parent, textPos, Quaternion.identity, text, 0.012f, new Color(0.95f, 0.92f, 0.85f), TextAnchor.UpperLeft);
            memo.transform.SetParent(g, true);
            var stamp = StnKit.Text("Stamp", g, new Vector3(0.2f, 0.26f, -0.013f), Quaternion.Euler(0, 0, -9f), "INCIDENT", 0.006f, new Color(0.85f, 0.25f, 0.18f));
            stamp.fontStyle = FontStyle.Bold;
            StnGrow.In(g, 0.6f, 0.3f);
            return m;
        }

        public void Attention(float seconds = 1.5f) { attention = Mathf.Max(attention, seconds); }

        void Update()
        {
            float dt = Time.deltaTime;
            attention -= dt;
            float level = 1f;
            if (attention > 0f) level = Mathf.Repeat(Time.time * 7f, 1f) < 0.5f ? 1.4f : 0.15f;
            else if (Time.time > nextFlick) { nextFlick = Time.time + Random.Range(3f, 9f); level = 0.3f; }
            StnKit.Tint(bulb, Lamp * 1.3f * level);
            StnKit.Tint(flare, Lamp * 0.35f * level);
            StnKit.Tint(pool, Lamp * 0.06f * level);
        }
    }

    // ==================================================================================================== Station C
    /// <summary>
    /// Station C: a broken capacitor. Its glass core floats over a cradle; six machined housing segments drift around
    /// it in an exploded orbit, arcing. Hold the core and the segments are dragged in under strain (jitter, sparks
    /// from the seams, a stressed electrical buzz) and seat one by one with clicks; let go and they burst apart. The
    /// heavy hazard-amber plug hangs on a hook on its cable; plug it into the inlet while the core is held and it seats
    /// with a flash, the housing locks, the rotor spins up and power runs down the cable.
    /// </summary>
    public class StnCapacitor : MonoBehaviour
    {
        public Throwable core, plug;
        public Socket socket;
        public bool Plugged { get; private set; }
        /// <summary>Hand tracking drops for a moment now and then: the assembly holds for a short grace period
        /// (longer in the editor simulator, which only has one active hand).</summary>
        public bool CoreHeldRecently => core != null && (core.held || Time.time - lastHeld < grace);

        class Seg { public Transform t, tip; public float a, phase; public float seatAt; public bool seated; public Vector3 axis; }
        readonly List<Seg> segs = new List<Seg>();
        readonly List<Renderer> slits = new List<Renderer>();
        StnArc[] arcs;
        Renderer filament, coreHalo, inletRing;
        Light glow;
        AudioSource strainSrc;
        StnCable cable;
        Transform gyro, centreT;
        Color accent;
        float grace, lastHeld = -9f, together, prevTogether, plugT = -1f, burstCooldown, gyroSpeed, sparkT;

        public static StnCapacitor Create(Transform parent, Vector3 c, float chest, Color accent)
        {
            var g = StnKit.Group("Capacitor", parent, new Vector3(c.x, 0, c.z));
            var cap = g.gameObject.AddComponent<StnCapacitor>();
            cap.accent = accent;
            cap.grace = HandInput.Simulated ? 3f : 0.6f;
            float topY = chest - 0.25f;
            var s = StnKit.Group("Static", g, Vector3.zero);
            StnKit.Bev("Base", StnKit.SteelDark, s, new Vector3(0, topY + 0.03f, 0), new Vector3(0.34f, 0.06f, 0.34f), 0.008f);
            foreach (float x in new[] { -0.13f, 0.13f })
                foreach (float z in new[] { -0.13f, 0.13f })
                    StnKit.Cyl("Standoff", StnKit.Machined, s, new Vector3(x, topY + 0.13f, z), 0.012f, 0.14f, 0.003f, null, 10);
            StnKit.Cyl("Cradle", StnKit.Machined, s, new Vector3(0, chest + 0.075f, 0), 0.12f, 0.025f, 0.005f, null, 24);
            StnKit.Ring("CradleRing", StnKit.Brass, s, new Vector3(0, chest + 0.09f, 0), 0.1f, 0.007f, null, 24, 5);
            foreach (float x in new[] { -0.16f, 0.16f })
                StnKit.Pipe("Post", StnKit.SteelDark, s, new Vector3(x, topY + 0.06f, 0.12f), new Vector3(x, chest + 0.34f, 0.12f), 0.01f, 8);
            StnKit.Bev("Crossbar", StnKit.SteelDark, s, new Vector3(0, chest + 0.34f, 0.12f), new Vector3(0.34f, 0.02f, 0.02f), 0.004f);
            StnKit.Pipe("ElectrodeRod", StnKit.Machined, s, new Vector3(0, chest + 0.34f, 0.12f), new Vector3(0, chest + 0.31f, 0), 0.006f, 6);
            Build.Shape("Electrode", Meshes.Sphere, StnKit.Brass, s, new Vector3(0, chest + 0.305f, 0), Vector3.one * 0.03f);
            StnKit.Bev("Housing", StnKit.Paint, s, new Vector3(0, chest + 0.05f, -0.13f), new Vector3(0.3f, 0.2f, 0.12f), 0.012f);
            StnKit.Cyl("Inlet", StnKit.Machined, s, new Vector3(0, chest + 0.08f, -0.195f), 0.048f, 0.016f, 0.004f, null, 20, true);
            for (int k = 0; k < 3; k++)
            {
                float a = k / 3f * Mathf.PI * 2f + Mathf.PI * 0.5f;
                StnKit.Cyl("PinHole", StnKit.Lit(new Color(0.03f, 0.03f, 0.03f), Color.black, 0.1f), s, new Vector3(Mathf.Cos(a) * 0.017f, chest + 0.08f + Mathf.Sin(a) * 0.017f, -0.204f), 0.0065f, 0.004f, 0.001f, null, 8, true);
            }
            // hook for the plug, junction box for its cable
            StnKit.Bev("HookPlate", StnKit.SteelDark, s, new Vector3(0.205f, topY - 0.12f, 0), new Vector3(0.012f, 0.06f, 0.05f), 0.003f);
            StnKit.Bev("Hook", StnKit.Machined, s, new Vector3(0.235f, topY - 0.12f, 0), new Vector3(0.06f, 0.01f, 0.012f), 0.003f);
            StnKit.Bev("Junction", StnKit.SteelDark, s, new Vector3(0.32f, 0.06f, 0.2f), new Vector3(0.16f, 0.12f, 0.1f), 0.01f);
            StnKit.Pipe("Conduit", StnKit.PaintDark, s, new Vector3(0.24f, 0.08f, 0.2f), new Vector3(0.16f, 0.08f, 0.2f), 0.02f, 8);
            StnKit.Bake(s);
            cap.inletRing = StnKit.Ring("InletLamp", StnKit.Lens(accent), g, new Vector3(0, chest + 0.08f, -0.2f), 0.054f, 0.005f, Quaternion.Euler(90, 0, 0), 20, 5).GetComponent<MeshRenderer>();
            cap.centreT = StnKit.Group("Centre", g, new Vector3(0, chest + 0.2f, 0));

            // core: glass bulb with a filament flare and a wire cage (children inherit the 0.12 scale)
            Vector3 centreW = parent.TransformPoint(new Vector3(c.x, chest + 0.2f, c.z));
            cap.core = Throwable.CreateWith("MachineCore", Meshes.Sphere, StnKit.Lit(accent * 0.55f, accent * 1.1f, 0.92f), centreW, Vector3.one * 0.12f, parent.rotation);
            // anchored and twistable: it turns in place with your hand (and no velocity is ever pushed into the
            // kinematic body); twistable also keeps it out of the loose-stone count and Compression.
            cap.core.rb.isKinematic = true; cap.core.anchored = true; cap.core.twistable = true; cap.core.yawOnly = true;
            var ct = cap.core.transform;
            ct.SetParent(g, true);
            cap.filament = Fixtures.Flare("Filament", ct, Vector3.zero, Color.white, 2.6f).GetComponent<MeshRenderer>();
            cap.coreHalo = StnKit.Halo("CoreGlow", ct, Vector3.zero, Color.white, 3.2f);
            for (int k = 0; k < 3; k++)
                StnKit.Ring("Cage", StnKit.Steel, ct, Vector3.zero, 0.56f, 0.03f, Quaternion.Euler(90, k * 60f, 0), 24, 5);
            StnKit.Cyl("CapTop", StnKit.Brass, ct, new Vector3(0, 0.52f, 0), 0.22f, 0.12f, 0.03f, null, 16);
            StnKit.Cyl("CapBottom", StnKit.Brass, ct, new Vector3(0, -0.52f, 0), 0.22f, 0.12f, 0.03f, null, 16);
            StnGrow.In(ct, 0.5f, 0.2f);

            // housing segments
            var shell = StnKit.Shell(0.086f, 0.106f, 0.17f, 54f, 6);
            for (int i = 0; i < 6; i++)
            {
                var sg = new GameObject("Segment").transform;
                sg.SetParent(g, false);
                sg.gameObject.AddComponent<MeshFilter>().sharedMesh = shell;
                var mr = sg.gameObject.AddComponent<MeshRenderer>();
                mr.sharedMaterial = StnKit.Steel;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                StnKit.Bev("Winding", StnKit.Copper, sg, new Vector3(0.108f, 0, 0), new Vector3(0.006f, 0.05f, 0.07f), 0.002f);
                foreach (float y in new[] { -0.065f, 0.065f })
                    StnKit.Cyl("Rivet", StnKit.Machined, sg, new Vector3(0.106f, y, 0), 0.006f, 0.004f, 0.001f, Quaternion.Euler(0, 0, 90), 8);
                var tip = StnKit.Group("Tip", sg, new Vector3(0.09f, 0, 0));
                cap.segs.Add(new Seg { t = sg, tip = tip, a = i * 60f, phase = Random.value * 10f, seatAt = 0.86f + i * 0.022f, axis = Random.onUnitSphere });
                // the seam after this segment: light leaks out when the housing is closed
                float sa = (i * 60f + 30f) * Mathf.Deg2Rad;
                var slit = StnKit.Halo("SeamGlow", g, new Vector3(Mathf.Cos(sa) * 0.1f, chest + 0.2f, Mathf.Sin(sa) * 0.1f), Color.white, 1f);
                slit.transform.localScale = new Vector3(0.025f, 0.2f, 1f);
                cap.slits.Add(slit);
            }
            cap.arcs = new StnArc[3];
            for (int k = 0; k < 3; k++) { cap.arcs[k] = StnArc.Create(g, accent, 0.007f, 7); cap.arcs[k].jag = 0.03f; cap.arcs[k].crackle = k == 0; }
            cap.gyro = StnKit.Ring("Gyro", StnKit.Brass, g, new Vector3(0, chest + 0.2f, 0), 0.135f, 0.005f, null, 28, 4).transform;
            cap.glow = new GameObject("CapacitorLight").AddComponent<Light>();
            cap.glow.transform.SetParent(g, false);
            cap.glow.transform.localPosition = new Vector3(0, chest + 0.25f, -0.1f);
            cap.glow.type = LightType.Point; cap.glow.color = accent; cap.glow.range = 1.4f; cap.glow.intensity = 0.4f; cap.glow.shadows = LightShadows.None;
            cap.strainSrc = StnKit.LoopSource(g, new Vector3(0, chest + 0.2f, 0), Sfx.Clip("dist_electric_buzz"), 0f, 0.9f, 0.8f);

            // plug on its hook, with the cable down to the junction box
            Vector3 hookW = parent.TransformPoint(new Vector3(c.x + 0.25f, topY - 0.21f, c.z));
            cap.plug = Throwable.CreateWith("Plug", StnKit.ChamferCylinder(0.038f, 0.085f, 0.008f, 18, true), StnKit.HazardPaint, hookW, Vector3.one,
                parent.rotation * Quaternion.Euler(90, 0, 0));
            cap.plug.keyId = "plug";
            cap.plug.rb.isKinematic = true;
            cap.plug.tearable = true;
            var pt = cap.plug.transform;
            pt.SetParent(g, true);   // hangs on the station until it is torn off its hook
            StnKit.Cyl("Boot", StnKit.Rubber, pt, new Vector3(0, 0, -0.065f), 0.03f, 0.05f, 0.006f, null, 14, true);
            for (int k = 0; k < 3; k++) StnKit.Ring("Rib", StnKit.Rubber, pt, new Vector3(0, 0, -0.05f - k * 0.013f), 0.031f, 0.004f, Quaternion.Euler(90, 0, 0), 14, 4);
            StnKit.Cyl("Collar", StnKit.Machined, pt, new Vector3(0, 0, 0.049f), 0.04f, 0.014f, 0.003f, null, 18, true);
            for (int k = 0; k < 3; k++)
            {
                float a = k / 3f * Mathf.PI * 2f + Mathf.PI * 0.5f;
                StnKit.Cyl("Pin", StnKit.Brass, pt, new Vector3(Mathf.Cos(a) * 0.017f, Mathf.Sin(a) * 0.017f, 0.068f), 0.005f, 0.03f, 0.001f, null, 8, true);
            }
            var anchor = StnKit.Group("CableEnd", pt, new Vector3(0, 0, -0.092f));
            var box = StnKit.Group("CableRoot", g, new Vector3(0.24f, 0.08f, 0.2f));
            cap.cable = StnCable.Create(g, anchor, box, 1.55f, 0.011f, StnKit.Rubber);
            cap.cable.pulseColor = accent;

            cap.socket = Socket.Create(parent, new Vector3(c.x, chest + 0.08f, c.z - 0.24f), Quaternion.identity, "plug", accent, 0.05f);
            cap.socket.radius = 0.18f;
            cap.socket.accept = () => cap.CoreHeldRecently;
            return cap;
        }

        void Update()
        {
            if (core == null || transform.lossyScale.sqrMagnitude < 1e-6f) return;
            float dt = Time.deltaTime;
            if (core.held) lastHeld = Time.time;
            bool holding = CoreHeldRecently || Plugged;
            float target = holding ? 1f : 0f;
            together = Mathf.MoveTowards(together, target, dt * (target > together ? 1.1f : 2.6f));
            burstCooldown -= dt;
            if (!Plugged && prevTogether > 0.55f && together < prevTogether && !holding && burstCooldown <= 0f)
            {
                // Let go: the housing bursts apart.
                burstCooldown = 1f;
                Vector3 c0 = centreT.position;
                Impact.Sparks(c0, Vector3.up, accent, 40, 3f);
                Sfx.Play(Sound.Crack, c0, 0.9f, 1.2f);
                Feel.Flash(c0, accent, 2f, 2f, 0.2f);
                foreach (var sgm in segs) sgm.seated = false;
            }
            prevTogether = together;
            float strain = holding && !Plugged ? together : 0f;
            float e = StnKit.Smooth(together);
            Quaternion rot = transform.rotation;
            Vector3 centre = centreT.position;
            for (int i = 0; i < segs.Count; i++)
            {
                var sg = segs[i];
                bool wasSeated = sg.seated;
                sg.seated = Plugged || (together >= sg.seatAt);
                if (sg.seated && !wasSeated)
                {
                    Vector3 sp = sg.tip.position;
                    Sfx.Play(Sound.Button, sp, 0.45f, 0.65f + i * 0.04f);
                    Impact.Sparks(sp, (sp - centre).normalized, accent, 8, 1.2f);
                }
                float orbit = sg.a + (1f - e) * (Time.time * 24f + sg.phase * 10f);
                float r = sg.seated ? 0f : Mathf.Lerp(0.27f, 0.025f, e);
                float bob = sg.seated ? 0f : Mathf.Sin(Time.time * 1.3f + sg.phase) * 0.06f * (1f - e);
                Quaternion yaw = Quaternion.Euler(0, -orbit, 0);
                Vector3 jitter = strain > 0f && !sg.seated ? Random.insideUnitSphere * 0.004f * strain : Random.insideUnitSphere * 0.0012f * strain;
                sg.t.position = centre + rot * (yaw * Vector3.right * r + Vector3.up * bob) + jitter;
                Quaternion tumble = Quaternion.AngleAxis((1f - e) * (Time.time * 55f + sg.phase * 40f), sg.axis);
                sg.t.rotation = rot * yaw * (sg.seated ? Quaternion.identity : Quaternion.Slerp(tumble, Quaternion.identity, e));
            }
            // seams leak light only when the housing is closed; arcs crackle while it's open or straining
            float closed = Mathf.Clamp01((together - 0.92f) / 0.08f);
            float coreGlow = Plugged ? 1.6f : 0.6f + together * 0.6f;
            foreach (var sl in slits) StnKit.Tint(sl, accent * 0.35f * closed * coreGlow);
            float flick = Plugged ? 1f : 0.65f + 0.35f * Mathf.PerlinNoise(Time.time * (6f + strain * 14f), 0.2f);
            StnKit.Tint(filament, Color.Lerp(accent, Color.white, 0.4f) * 0.5f * coreGlow * flick);
            StnKit.Tint(coreHalo, accent * 0.12f * coreGlow * flick);
            glow.intensity = (0.35f + 0.9f * coreGlow * flick) * (Plugged ? 1.2f : 1f);
            for (int k = 0; k < arcs.Length; k++)
            {
                var a = arcs[k];
                if (Plugged) { a.intensity = 0f; continue; }
                var sg = segs[(k * 2 + Mathf.FloorToInt(Time.time * 3f + k)) % segs.Count];
                a.from = core.transform;
                a.to = sg.tip;
                float want = strain > 0f ? 0.4f + 0.6f * strain : (1f - together) * 0.7f;
                a.intensity = Random.value < 0.85f ? want : 0f;
            }
            if (strainSrc != null)
            {
                strainSrc.volume = Mathf.MoveTowards(strainSrc.volume, strain * 0.35f, dt * 1.5f);
                strainSrc.pitch = 0.7f + strain * 0.35f;
            }
            sparkT -= dt;
            if (strain > 0.3f && sparkT <= 0f)
            {
                sparkT = Random.Range(0.08f, 0.3f) / strain;
                var sg = segs[Random.Range(0, segs.Count)];
                Impact.Sparks(sg.tip.position, (sg.tip.position - centre).normalized + Vector3.up * 0.5f, accent, 6, 1.6f);
                if (Random.value < 0.25f) Sfx.Play(Sound.Crack, centre, 0.25f, 1.8f);
            }
            // inlet lamp: wakes when the plug comes near, flares when it seats
            float near = 0f;
            if (plug != null && !Plugged) near = 1f - Mathf.Clamp01((Vector3.Distance(plug.transform.position, socket.transform.position) - 0.1f) / 0.5f);
            float inlet = Plugged ? 2.2f + Mathf.Max(0f, 1f - plugT) * 4f : 0.25f + near * (CoreHeldRecently ? 2.2f : 0.8f) * (0.7f + 0.3f * Mathf.Sin(Time.time * 14f));
            StnKit.Tint(inletRing, (CoreHeldRecently || Plugged ? accent : Palette.Red) * inlet, true);
            if (Plugged)
            {
                plugT += dt;
                gyroSpeed = Mathf.MoveTowards(gyroSpeed, 720f, dt * 500f);
                cable.pulse = Mathf.Clamp01(plugT * 2f);
            }
            if (gyro != null) gyro.localRotation = Quaternion.Euler(Mathf.Sin(Time.time * 0.7f) * 20f, Time.time * gyroSpeed, 0);
        }

        /// <summary>The plug seated (the Socket already locked it in place).</summary>
        public void OnPlugged()
        {
            if (Plugged) return;
            Plugged = true;
            plugT = 0f;
            core.canGrab = () => false;
            Vector3 p = socket.transform.position;
            Feel.HitStop(0.05f);
            Feel.Flash(p, Color.Lerp(accent, Color.white, 0.5f), 4f, 3f, 0.3f);
            Impact.Sparks(p, -socket.transform.forward, accent, 50, 3f);
            Sfx.Play(Sound.Thump, p, 0.9f, 1.1f);
            Sfx.Play(Sound.Charge, centreT.position, 0.7f, 1.25f);
            StnShockRing.Spawn(transform.position, accent, 1.2f, 0.7f);
        }

        void OnDestroy()
        {
            if (core != null) Destroy(core.gameObject);
            if (plug != null) Destroy(plug.gameObject);
        }
    }
}
