using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Energy beam that reflects off BeamMirror pillars until it reaches the receiver. It charges, ignites with a
    /// sweep, then holds: a white-hot core inside a wide soft glow, sparkle along its length, a glint on every mirror
    /// it touches, and a burning hot spot with sparks and real light wherever it strikes stone.
    /// </summary>
    public class BeamEmitter : MonoBehaviour
    {
        public static readonly Color Cyan = new Color(0.4f, 0.9f, 1f);
        public Transform receiver;
        public bool Powered { get; private set; }
        public System.Action OnPowered;
        float igniteDelay = 0.5f;
        public bool Firing { get; private set; }

        LineRenderer core, glow;
        readonly List<Vector3> pts = new List<Vector3>();
        readonly List<BeamMirror> hitMirrors = new List<BeamMirror>();
        Vector3[] buf = new Vector3[8];
        readonly List<MeshRenderer> glints = new List<MeshRenderer>();
        MeshRenderer hotSpot, muzzleFlare, lensR;
        Light hotLight;
        ParticleSystem sparks, sparkle;
        AudioSource hum;
        float reach, sweep, sparkT;
        bool armed;
        Quaternion aim = Quaternion.identity;

        /// <summary>Emitter with its housing: pedestal, finned barrel, lens. `muzzleLocal`/`rot` place the beam origin.</summary>
        public static BeamEmitter Create(Transform parent, Vector3 muzzleLocal, Quaternion rot)
        {
            var steel = TunnelKit.Steel; var dark = TunnelKit.SteelDark;
            var baseT = new GameObject("EmitterBase").transform;
            baseT.SetParent(parent, false);
            baseT.localPosition = new Vector3(muzzleLocal.x, 0, muzzleLocal.z);
            baseT.localRotation = rot;
            TunnelKit.Part("Plinth", TunnelKit.Bevel(new Vector3(0.5f, 0.12f, 0.6f), 0.03f), TunnelKit.Concrete, baseT, new Vector3(0, 0.06f, -0.25f));
            TunnelKit.Part("Column", TunnelKit.Bevel(new Vector3(0.16f, muzzleLocal.y - 0.3f, 0.2f), 0.02f), TunnelKit.PaintBlue, baseT, new Vector3(0, 0.12f + (muzzleLocal.y - 0.3f) * 0.5f, -0.3f));
            TunnelKit.Part("Yoke", TunnelKit.Bevel(new Vector3(0.34f, 0.08f, 0.22f), 0.02f), dark, baseT, new Vector3(0, muzzleLocal.y - 0.16f, -0.3f));
            var cableA = new[] { new Vector3(0.05f, 0.3f, -0.42f), new Vector3(0.07f, 0.12f, -0.6f), new Vector3(0.12f, 0.03f, -0.9f), new Vector3(0.3f, 0.03f, -1.2f) };
            Build.Shape("EmitterCable", TunnelKit.Tube(cableA, 0.03f, 6), TunnelKit.Rubber, baseT, Vector3.zero, Vector3.one);
            MeshBatch.Freeze(baseT);

            var head = new GameObject("EmitterSource");
            head.transform.SetParent(parent, false);
            head.transform.localPosition = muzzleLocal;
            head.transform.localRotation = rot;
            var e = head.AddComponent<BeamEmitter>();
            e.aim = rot;    // captured here: the fold-in animates the head's rotation before Start runs
            var h = head.transform;
            TunnelKit.Part("Barrel", TunnelKit.Cyl(16), steel, h, new Vector3(0, 0, -0.22f), Quaternion.Euler(90, 0, 0), new Vector3(0.16f, 0.36f, 0.16f));
            for (int i = 0; i < 6; i++)
                TunnelKit.Part("Fin", TunnelKit.Cyl(16), dark, h, new Vector3(0, 0, -0.34f + i * 0.045f), Quaternion.Euler(90, 0, 0), new Vector3(0.22f, 0.012f, 0.22f));
            TunnelKit.Part("Muzzle", TunnelKit.Ring(0.07f, 0.018f, 20, 6), dark, h, new Vector3(0, 0, -0.03f));
            TunnelKit.Part("BackCap", TunnelKit.Bevel(new Vector3(0.2f, 0.2f, 0.08f), 0.02f), TunnelKit.PaintBlue, h, new Vector3(0, 0, -0.42f));
            e.lensR = TunnelKit.Part("Lens", TunnelKit.Cyl(16), TunnelKit.Lens(Cyan), h, new Vector3(0, 0, -0.035f), Quaternion.Euler(90, 0, 0), new Vector3(0.1f, 0.01f, 0.1f));
            TunnelKit.Emit(e.lensR, Cyan * 0.15f);
            e.muzzleFlare = TunnelKit.Glow("MuzzleFlare", h, new Vector3(0, 0, 0.01f), Cyan, 0.5f);
            TunnelKit.Additive(e.muzzleFlare, Color.black);
            MeshBatch.Freeze(h, e.lensR);
            return e;
        }

        void Start()
        {
            core = Build.Line("BeamCore", null, Color.Lerp(Cyan, Color.white, 0.6f), 0.008f);
            glow = Build.Line("BeamGlow", null, Cyan * 0.4f, 0.05f);
            core.positionCount = glow.positionCount = 0;
            core.numCapVertices = glow.numCapVertices = 4;
            if (muzzleFlare == null) muzzleFlare = TunnelKit.Glow("MuzzleFlare", transform, Vector3.zero, Cyan, 0.5f);
            hotSpot = TunnelKit.Glow("HotSpot", null, Vector3.zero, Cyan, 0.45f);
            hotSpot.enabled = false;
            hotLight = TunnelKit.PointLight("BeamHotLight", hotSpot.transform, Vector3.zero, Cyan, 1.8f, 0f);
            sparks = Build.Particles("BeamSparks", null, Cyan * 1.5f, 0.01f, 2.2f, 0.4f, 0f, 0.02f, true);
            var sm = sparks.main; sm.gravityModifier = 0.8f; sm.maxParticles = 60; sm.startLifetime = new ParticleSystem.MinMaxCurve(0.2f, 0.5f);
            var sr = sparks.GetComponent<ParticleSystemRenderer>(); sr.renderMode = ParticleSystemRenderMode.Stretch; sr.velocityScale = 0.05f; sr.lengthScale = 1.2f;
            var ssh = sparks.shape; ssh.shapeType = ParticleSystemShapeType.Cone; ssh.angle = 50f;
            sparks.Play();
            sparkle = Build.Particles("BeamSparkle", null, Cyan, 0.012f, 0f, 0.7f, 0f, 0.01f, true);
            var pm = sparkle.main; pm.maxParticles = 50;
            sparkle.Play();
        }

        /// <summary>Charge and fire after `delay` seconds (the beam stays dark until armed).</summary>
        public void Arm(float delay = 0.5f)
        {
            if (armed) return;
            armed = true;
            igniteDelay = delay;
            StartCoroutine(Ignite());
        }

        void OnDestroy()
        {
            if (core) Destroy(core.gameObject);
            if (glow) Destroy(glow.gameObject);
            if (hotSpot) Destroy(hotSpot.gameObject);
            if (sparks) Destroy(sparks.gameObject);
            if (sparkle) Destroy(sparkle.gameObject);
            foreach (var g in glints) if (g) Destroy(g.gameObject);
        }

        IEnumerator Ignite()
        {
            yield return new WaitForSeconds(igniteDelay);
            // Charge: the lens fills and energy is drawn into the muzzle.
            Sfx.Play(Sound.Charge, transform.position, 0.9f, 0.8f);
            var infall = Build.Particles("ChargeIn", transform, Cyan, 0.012f, -0.9f, 0.5f, 60f, 0.45f, true);
            var im = infall.main; im.simulationSpace = ParticleSystemSimulationSpace.Local;
            infall.Play();
            for (float t = 0; t < 1.3f; t += Time.deltaTime)
            {
                float k = t / 1.3f;
                TunnelKit.Emit(lensR, Cyan * (0.15f + k * 2.2f));
                TunnelKit.Additive(muzzleFlare, Cyan * k * k * (0.8f + 0.2f * Mathf.Sin(Time.time * 50f)));
                yield return null;
            }
            Destroy(infall.gameObject, 0.6f);
            var em = infall.emission; em.rateOverTime = 0;
            // Fire, starting a little off-axis, and sweep into line.
            Firing = true;
            sweep = 1f;
            Sfx.Play(Sound.Fire, transform.position, 1f, 0.7f);
            Feel.Flash(transform.position + transform.forward * 0.2f, Cyan, 4f, 3f, 0.3f);
            Feel.Shake(0.008f);
            RingPulse.Spawn(transform.position, transform.rotation, 0.05f, 0.5f, Cyan, 0.4f, 0.02f);
            hum = Sfx.Loop("tk_loop", transform, 0.18f);
            if (hum) hum.pitch = 1.7f;
        }

        void Update()
        {
            if (!Firing) return;
            float dt = Time.deltaTime;
            sweep = Mathf.MoveTowards(sweep, 0f, dt / 0.9f);
            float sw = Mathf.SmoothStep(0f, 1f, sweep);
            transform.localRotation = aim * Quaternion.Euler(sw * 4f, -sw * 28f, 0);
            reach = Mathf.Min(40f, reach + dt * 14f);

            pts.Clear();
            hitMirrors.Clear();
            Vector3 o = transform.position, d = transform.forward;
            pts.Add(o);
            bool hitReceiver = false, endsOnStone = false;
            Vector3 endNormal = -d;
            float travelled = 0f;
            for (int bounce = 0; bounce < 6; bounce++)
            {
                float left = reach - travelled;
                if (left <= 0.01f) break;
                if (!Physics.Raycast(o + d * 0.05f, d, out RaycastHit hit, Mathf.Min(30f, left), ~0, QueryTriggerInteraction.Ignore))
                {
                    pts.Add(o + d * Mathf.Min(30f, left));
                    break;
                }
                pts.Add(hit.point);
                travelled += hit.distance + 0.05f;
                if (receiver != null && hit.collider.transform.IsChildOf(receiver)) { hitReceiver = true; endNormal = hit.normal; break; }
                var m = hit.collider.GetComponentInParent<BeamMirror>();
                if (m == null) { endsOnStone = true; endNormal = hit.normal; break; }
                hitMirrors.Add(m);
                Vector3 n = m.Normal;
                if (Vector3.Dot(n, d) > 0) n = -n;
                d = Vector3.Reflect(d, n);
                o = hit.point;
            }
            // A mirror is "aligned" when the light it sends on lands on another mirror or the reactor.
            for (int i = 0; i < hitMirrors.Count; i++)
            {
                bool forward = i < hitMirrors.Count - 1 || hitReceiver;
                hitMirrors[i].Hit(pts[i + 1], forward);
            }
            Draw(endsOnStone || hitReceiver, endNormal, dt);

            if (hitReceiver && !Powered)
            {
                Powered = true;
                Impact.Spawn(pts[pts.Count - 1], endNormal, Cyan, ImpactKind.Energy, 2f);
                Sfx.Play(Sound.Unlock, receiver.position, 1f);
                OnPowered?.Invoke();
            }
        }

        void Draw(bool burning, Vector3 endNormal, float dt)
        {
            int n = pts.Count;
            if (buf.Length < n) buf = new Vector3[n];
            for (int i = 0; i < n; i++) buf[i] = pts[i];
            core.positionCount = glow.positionCount = n;
            core.SetPositions(buf);
            glow.SetPositions(buf);
            float f = 0.85f + 0.15f * Mathf.PerlinNoise(Time.time * 18f, 0.3f);
            core.widthMultiplier = 0.012f * f * (1f + sweep * 0.6f);
            glow.widthMultiplier = 0.085f * (0.9f + 0.1f * Mathf.Sin(Time.time * 31f));
            Color gc = Cyan * (0.35f + 0.05f * Mathf.Sin(Time.time * 7f));
            glow.startColor = glow.endColor = new Color(gc.r, gc.g, gc.b, 0.4f);
            TunnelKit.Additive(muzzleFlare, Cyan * (0.9f + 0.1f * f));

            // glints where the beam turns
            while (glints.Count < n - 1) { var g = TunnelKit.Glow("MirrorGlint", null, Vector3.zero, Color.white, 0.35f); glints.Add(g); }
            for (int i = 0; i < glints.Count; i++)
            {
                bool on = i < n - 2;
                glints[i].enabled = on;
                if (!on) continue;
                glints[i].transform.position = pts[i + 1];
                TunnelKit.Additive(glints[i], Color.Lerp(Cyan, Color.white, 0.5f) * (0.75f + 0.25f * Mathf.Sin(Time.time * 23f + i)));
            }

            // burning hot spot where it ends on stone or the intake
            Vector3 end = pts[n - 1];
            hotSpot.enabled = burning;
            hotLight.intensity = burning ? 1.4f * f : 0f;
            var em = sparks.emission; em.rateOverTime = burning ? 45f : 0f;
            if (burning)
            {
                hotSpot.transform.position = end + endNormal * 0.02f;
                sparks.transform.position = end + endNormal * 0.01f;
                sparks.transform.rotation = Quaternion.LookRotation(endNormal.sqrMagnitude > 0.01f ? endNormal : Vector3.up);
                TunnelKit.Additive(hotSpot, Color.Lerp(Cyan, Color.white, 0.4f) * f);
            }

            // sparkle drifting off the beam
            sparkT += dt * 26f;
            while (sparkT >= 1f && n >= 2)
            {
                sparkT -= 1f;
                int s = Random.Range(0, n - 1);
                var ep = new ParticleSystem.EmitParams
                {
                    position = Vector3.Lerp(pts[s], pts[s + 1], Random.value),
                    velocity = Random.insideUnitSphere * 0.06f + Vector3.up * 0.02f,
                    startLifetime = Random.Range(0.4f, 0.9f),
                    startSize = Random.Range(0.006f, 0.014f),
                    startColor = Color.Lerp(Cyan, Color.white, Random.value * 0.5f)
                };
                sparkle.Emit(ep, 1);
            }
        }
    }

    /// <summary>
    /// Pillar with a mirrored face. Grab it with telekinesis and twist: it ratchets through 22.5° detents (a click and a
    /// breath of grit at each), and on release it swings past and settles into the nearest one with a heavy thunk. The
    /// glass lights up where the beam strikes, and the plinth lamp turns from amber to cyan when the pillar sends the
    /// beam on to the next mirror.
    /// </summary>
    public class BeamMirror : MonoBehaviour
    {
        public Vector3 Normal => transform.forward;
        public bool Aligned { get; private set; }
        Throwable t;
        readonly List<MeshRenderer> glass = new List<MeshRenderer>();
        MeshRenderer statusLamp;
        Transform basePos;
        float glassLit, lastHit = -9f, alignedSince = -9f;
        bool hitForward, settling;
        int lastDetent;
        float settleT, settleFrom, settleTo;
        const float Step = 22.5f;
        static readonly Color Amber = new Color(1f, 0.6f, 0.2f);

        /// <summary>Build a mirror pillar (stone body, steel frame, mirror glass, turning collar) on a static plinth with an
        /// index plate (1-3 dots, matching the hidden marks). Returns the liftable pillar.</summary>
        public static Throwable CreatePillar(Transform parent, Vector3 local, float yaw, int index, Material stone)
        {
            Vector3 size = new Vector3(0.5f, 2.2f, 0.35f);
            var world = parent.TransformPoint(local);
            var p = Throwable.CreateWith("Pillar", Meshes.Cube, stone, world, size, parent.rotation * Quaternion.Euler(0, yaw, 0));
            p.rb.isKinematic = true; p.anchored = true; p.twistable = true; p.yawOnly = true;
            p.twistFollow = 4f;   // a stone pillar: it lags the wrist and settles with weight
            p.transform.SetParent(parent, true);
            // metric frame under the non-uniformly scaled body
            var frame = new GameObject("Frame").transform;
            frame.SetParent(p.transform, false);
            frame.localScale = new Vector3(1f / size.x, 1f / size.y, 1f / size.z);
            var steel = TunnelKit.Steel; var dark = TunnelKit.SteelDark;
            TunnelKit.Part("CapTop", TunnelKit.Bevel(new Vector3(0.58f, 0.1f, 0.42f), 0.025f), dark, frame, new Vector3(0, 1.1f, 0));
            TunnelKit.Part("CapBot", TunnelKit.Bevel(new Vector3(0.58f, 0.1f, 0.42f), 0.025f), dark, frame, new Vector3(0, -1.06f, 0));
            TunnelKit.Part("Collar", TunnelKit.Cyl(20), steel, frame, new Vector3(0, -1.13f, 0), null, new Vector3(0.62f, 0.05f, 0.62f));
            TunnelKit.Part("Pointer", TunnelKit.Bevel(new Vector3(0.05f, 0.03f, 0.14f), 0.008f), TunnelKit.Paint, frame, new Vector3(0, -1.13f, -0.36f));
            // Dark polished glass: it reads by its frame and the bright glint where the beam lands, never as a lit slab
            // (a flat emissive panel at arm's length filled the whole view on the glasses).
            var mirrorMat = Mats.Lit(new Color(0.16f, 0.2f, 0.24f), BeamEmitter.Cyan * 0.02f, 0.97f);
            var m = p.gameObject.AddComponent<BeamMirror>();
            var keep = new List<Renderer>();
            for (int s = -1; s <= 1; s += 2)
            {
                float z = s * 0.18f;
                var g = TunnelKit.Part("Mirror", TunnelKit.Cube, mirrorMat, frame, new Vector3(0, 0.05f, z), null, new Vector3(0.4f, 1.5f, 0.012f));
                m.glass.Add(g);
                keep.Add(g);
                TunnelKit.Part("FrameL", TunnelKit.Bevel(new Vector3(0.04f, 1.6f, 0.03f), 0.008f), steel, frame, new Vector3(-0.22f, 0.05f, z + s * 0.006f));
                TunnelKit.Part("FrameR", TunnelKit.Bevel(new Vector3(0.04f, 1.6f, 0.03f), 0.008f), steel, frame, new Vector3(0.22f, 0.05f, z + s * 0.006f));
                TunnelKit.Part("FrameT", TunnelKit.Bevel(new Vector3(0.48f, 0.04f, 0.03f), 0.008f), steel, frame, new Vector3(0, 0.83f, z + s * 0.006f));
                TunnelKit.Part("FrameB", TunnelKit.Bevel(new Vector3(0.48f, 0.04f, 0.03f), 0.008f), steel, frame, new Vector3(0, -0.73f, z + s * 0.006f));
            }
            // static plinth with detent ticks and the index plate
            var pl = new GameObject("Plinth").transform;
            pl.SetParent(parent, false);
            pl.localPosition = new Vector3(local.x, 0, local.z);
            TunnelKit.Part("Drum", TunnelKit.Cyl(24), TunnelKit.Concrete, pl, new Vector3(0, 0.12f, 0), null, new Vector3(0.82f, 0.24f, 0.82f));
            TunnelKit.Part("Race", TunnelKit.Ring(0.36f, 0.02f, 28, 6), dark, pl, new Vector3(0, 0.245f, 0), Quaternion.Euler(90, 0, 0));
            for (int i = 0; i < 16; i++)
            {
                var r = Quaternion.Euler(0, i * Step, 0);
                TunnelKit.Part("Tick", TunnelKit.Cube, i % 4 == 0 ? TunnelKit.Paint : steel, pl, r * new Vector3(0, 0.245f, 0.39f), r,
                    new Vector3(0.012f, 0.012f, i % 4 == 0 ? 0.06f : 0.035f));
            }
            Vector3 toward = -Vector3.forward;   // plate faces the player side of the hall
            TunnelKit.Part("IndexPlate", TunnelKit.Bevel(new Vector3(0.3f, 0.12f, 0.02f), 0.008f), dark, pl, new Vector3(0, 0.13f, -0.415f));
            var dots = GlyphTex.Quad("IndexDots", GlyphTex.Dot1 + Mathf.Clamp(index, 0, 2), pl, new Vector3(0, 0.13f, -0.43f), Quaternion.identity, new Vector2(0.26f, 0.1f), Amber * 0.7f);
            m.statusLamp = TunnelKit.Glow("StatusLamp", pl, new Vector3(0.24f, 0.2f, -0.36f) + toward * 0.01f, Amber, 0.16f);
            TunnelKit.Additive(m.statusLamp, Amber * 0.5f);
            m.basePos = pl;
            MeshBatch.Freeze(frame, keep.ToArray());
            MeshBatch.Freeze(pl, dots);
            return p;
        }

        void Start()
        {
            t = GetComponent<Throwable>();
            lastDetent = Mathf.RoundToInt(Yaw / Step);
            if (t != null) t.OnReleased += _ => BeginSettle();
        }

        float Yaw => transform.localEulerAngles.y;

        /// <summary>Called by the beam every frame it strikes this mirror.</summary>
        public void Hit(Vector3 point, bool sendsOn)
        {
            lastHit = Time.time;
            hitForward = sendsOn;
        }

        void BeginSettle()
        {
            settling = true;
            settleT = 0f;
            settleFrom = Yaw;
            settleTo = Mathf.Round(settleFrom / Step) * Step;
        }

        void Update()
        {
            bool held = t != null && t.held;
            if (held)
            {
                settling = false;
                int detent = Mathf.RoundToInt(Yaw / Step);
                if (detent != lastDetent)
                {
                    lastDetent = detent;
                    Sfx.Play(Sound.Button, transform.position, 0.35f, 0.55f);
                    if (basePos) Impact.Dust(basePos.position + Vector3.up * 0.25f, 0.18f);
                }
            }
            else if (settling)
            {
                settleT += Time.deltaTime;
                float delta = Mathf.DeltaAngle(settleTo, settleFrom);
                // swing past and settle: a damped spring onto the detent
                float off = delta * Mathf.Exp(-settleT * 9f) * Mathf.Cos(settleT * 26f);
                if (settleT > 0.06f && settleT - Time.deltaTime <= 0.06f)
                {
                    Sfx.Play(Sound.Thump, transform.position, 0.55f, 1.3f);
                    Sfx.Play(Sound.Button, transform.position, 0.5f, 0.5f);
                    if (basePos) { Impact.Dust(basePos.position + Vector3.up * 0.25f, 0.35f); RingPulse.Spawn(basePos.position + Vector3.up * 0.25f, basePos.rotation * Quaternion.Euler(90, 0, 0), 0.3f, 0.6f, Palette.Blue * 0.6f, 0.35f, 0.012f); }
                    Feel.Shake(0.002f);
                }
                if (settleT > 0.5f) { off = 0f; settling = false; }
                Quaternion parent = transform.parent != null ? transform.parent.rotation : Quaternion.identity;
                if (t != null) t.rb.MoveRotation(parent * Quaternion.Euler(0, settleTo + off, 0));
                lastDetent = Mathf.RoundToInt(settleTo / Step);
            }
            bool lit = Time.time - lastHit < 0.1f;
            glassLit = Mathf.MoveTowards(glassLit, lit ? 1f : 0f, Time.deltaTime * (lit ? 6f : 2f));
            float f = 0.85f + 0.15f * Mathf.Sin(Time.time * 29f);
            foreach (var g in glass) TunnelKit.Emit(g, BeamEmitter.Cyan * (0.02f + glassLit * 0.1f * f));

            bool aligned = lit && hitForward && !held && !settling;
            if (aligned != Aligned)
            {
                Aligned = aligned;
                if (aligned)
                {
                    alignedSince = Time.time;
                    Sfx.Play(Sound.Chime, transform.position, 0.45f, 1.3f);
                    RingPulse.Spawn(transform.position, Quaternion.LookRotation(Normal), 0.2f, 0.9f, BeamEmitter.Cyan, 0.5f, 0.015f);
                }
            }
            if (statusLamp)
            {
                float pulse = Aligned ? 1f + Mathf.Max(0f, 1f - (Time.time - alignedSince) * 2f) : 0.45f + 0.15f * Mathf.Sin(Time.time * 3f);
                TunnelKit.Additive(statusLamp, (Aligned ? BeamEmitter.Cyan : Amber) * pulse);
            }
        }
    }

    /// <summary>Only shows when the player stands in a given part of the play area (hidden symbols). With `color` set,
    /// it fades in and out (additive renderers); otherwise it toggles the renderers.</summary>
    public class ViewReveal : MonoBehaviour
    {
        public float minX = -9f, maxX = 9f, minZ = -9f, maxZ = 9f;
        public Color color = Color.clear;
        Renderer[] rends; bool shown = true;
        float k = -1f;
        void Start() { rends = GetComponentsInChildren<Renderer>(); }
        void Update()
        {
            if (!Arena.Placed || HandInput.I == null || HandInput.Head == null) return;
            var h = Arena.HeadLocal;
            bool v = h.x >= minX && h.x <= maxX && h.z >= minZ && h.z <= maxZ;
            if (color.a <= 0f)
            {
                if (v == shown) return;
                shown = v;
                foreach (var r in rends) if (r) r.enabled = v;
                return;
            }
            float want = v ? 1f : 0f;
            if (k < 0f) k = 0f;
            if (Mathf.Approximately(k, want) && shown == v) return;
            shown = v;
            k = Mathf.MoveTowards(k, want, Time.deltaTime * (v ? 2.2f : 1.6f));
            float flick = v && k < 1f ? 0.8f + 0.2f * Mathf.PerlinNoise(Time.time * 20f, 1f) : 1f;
            foreach (var r in rends)
            {
                if (!r) continue;
                r.enabled = k > 0.01f;
                TunnelKit.Additive(r, color * k * flick);
            }
        }
    }

    /// <summary>
    /// Survey drone: waits powered down on its ledge, boots (eye flickers on, rotors spool up, it lifts and scans),
    /// flies the path with easing and banking, then lands with a puff of dust.
    /// </summary>
    public class Drone : MonoBehaviour
    {
        public Vector3[] path;  // world points
        public bool go;
        public bool Arrived { get; private set; }
        int i;
        float boot = -1f, speed, scanT, hover;
        readonly List<Spinner> rotors = new List<Spinner>();
        readonly List<MeshRenderer> blurs = new List<MeshRenderer>();
        MeshRenderer eye, eyeFlare;
        Renderer scan;
        Transform body, scanPivot;
        Light lamp;
        AudioSource whine;
        bool landed = true;
        static readonly Color Cyan = new Color(0.4f, 0.9f, 1f);

        public static Drone Spawn(Vector3 pos)
        {
            var go = new GameObject("Drone");
            go.transform.position = pos;
            var d = go.AddComponent<Drone>();
            var b = new GameObject("Body").transform;
            b.SetParent(go.transform, false);
            d.body = b;
            var paint = TunnelKit.Paint; var dark = TunnelKit.SteelDark; var steel = TunnelKit.Steel;
            TunnelKit.Part("Hull", TunnelKit.Bevel(new Vector3(0.2f, 0.07f, 0.25f), 0.022f), paint, b, Vector3.zero);
            TunnelKit.Part("Shell", TunnelKit.Bevel(new Vector3(0.13f, 0.04f, 0.15f), 0.015f), dark, b, new Vector3(0, 0.05f, -0.02f));
            TunnelKit.Part("Battery", TunnelKit.Bevel(new Vector3(0.1f, 0.03f, 0.12f), 0.01f), steel, b, new Vector3(0, -0.05f, 0));
            TunnelKit.Part("EyeHousing", Meshes.Sphere, dark, b, new Vector3(0, -0.01f, 0.125f), null, Vector3.one * 0.065f);
            d.eye = TunnelKit.Part("EyeLens", Meshes.Sphere, Mats.Glow(Cyan), b, new Vector3(0, -0.012f, 0.15f), null, Vector3.one * 0.032f);
            d.eyeFlare = TunnelKit.Glow("EyeFlare", b, new Vector3(0, -0.012f, 0.17f), Cyan, 0.3f);
            for (int k = 0; k < 4; k++)
            {
                float sx = k % 2 == 0 ? -1 : 1, sz = k < 2 ? -1 : 1;
                Vector3 tip = new Vector3(sx * 0.15f, 0.015f, sz * 0.15f);
                TunnelKit.Part("Arm", TunnelKit.Cube, dark, b, tip * 0.5f, Quaternion.LookRotation(tip), new Vector3(0.022f, 0.016f, tip.magnitude));
                TunnelKit.Part("Motor", TunnelKit.Cyl(10), steel, b, tip, null, new Vector3(0.042f, 0.035f, 0.042f));
                var rot = new GameObject("Rotor").transform;
                rot.SetParent(b, false);
                rot.localPosition = tip + Vector3.up * 0.025f;
                for (int bl = 0; bl < 2; bl++)
                    TunnelKit.Part("Blade", TunnelKit.Cube, steel, rot, Vector3.zero, Quaternion.Euler(0, bl * 90f + 10f, 0), new Vector3(0.12f, 0.003f, 0.014f));
                var sp = rot.gameObject.AddComponent<Spinner>(); sp.accel = 1400f;
                d.rotors.Add(sp);
                var blur = Build.Shape("RotorBlur", Meshes.QuadMesh, Mats.Soft(Color.white), b, tip + Vector3.up * 0.026f, Vector3.one * 0.15f, Quaternion.Euler(90, 0, 0)).GetComponent<MeshRenderer>();
                TunnelKit.Additive(blur, Color.black);
                d.blurs.Add(blur);
                var nav = TunnelKit.Glow("Nav", b, tip + Vector3.down * 0.02f, sx < 0 ? Palette.Red : new Color(0.3f, 1f, 0.5f), 0.07f);
                var bk = nav.gameObject.AddComponent<Blinker>();
                bk.r = nav; bk.additive = true; bk.color = (sx < 0 ? Palette.Red : new Color(0.3f, 1f, 0.5f)) * 0.8f; bk.period = 1.2f; bk.phase = k * 0.1f; bk.duty = 0.2f; bk.low = 0f;
            }
            for (int s = -1; s <= 1; s += 2)
            {
                TunnelKit.Part("Skid", TunnelKit.Cyl(6), steel, b, new Vector3(s * 0.07f, -0.095f, 0), Quaternion.Euler(90, 0, 0), new Vector3(0.012f, 0.24f, 0.012f));
                TunnelKit.Part("Strut", TunnelKit.Cube, dark, b, new Vector3(s * 0.06f, -0.07f, 0.06f), null, new Vector3(0.008f, 0.05f, 0.008f));
                TunnelKit.Part("Strut", TunnelKit.Cube, dark, b, new Vector3(s * 0.06f, -0.07f, -0.06f), null, new Vector3(0.008f, 0.05f, 0.008f));
            }
            d.scanPivot = new GameObject("ScanPivot").transform;
            d.scanPivot.SetParent(b, false);
            d.scanPivot.localPosition = new Vector3(0, -0.012f, 0.16f);
            d.scan = Build.Shaft("ScanCone", d.scanPivot, Vector3.zero, new Vector3(0, -0.7f, 1f), 0.9f, 0.32f, Cyan, 0.35f, 0.05f).GetComponent<MeshRenderer>();
            d.scan.enabled = false;
            d.lamp = go.AddComponent<Light>(); d.lamp.type = LightType.Point; d.lamp.color = Cyan; d.lamp.range = 1.5f; d.lamp.intensity = 0.3f; d.lamp.shadows = LightShadows.None;
            d.SetEye(0.12f);
            var keepD = new List<Renderer> { d.eye };
            foreach (var bl in d.blurs) keepD.Add(bl);
            MeshBatch.Freeze(b, keepD.ToArray());
            return d;
        }

        /// <summary>Send it on a new flight (resets Arrived).</summary>
        public void FlyTo(Vector3[] newPath)
        {
            path = newPath; i = 0; Arrived = false; go = true;
        }

        void SetEye(float k)
        {
            if (eye) TunnelKit.GlowColor(eye, Cyan * (0.1f + 1.3f * k));
            if (eyeFlare) TunnelKit.Additive(eyeFlare, Cyan * 0.8f * k);
            if (lamp) lamp.intensity = 0.2f + 1.3f * k;
        }

        void SetRotors(float rpmK)
        {
            foreach (var r in rotors) if (r) r.target = 2400f * rpmK;
            if (whine) whine.volume = 0.16f * rpmK;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            for (int k = 0; k < rotors.Count; k++)
                if (rotors[k] && k < blurs.Count) TunnelKit.Additive(blurs[k], new Color(0.5f, 0.6f, 0.7f) * 0.18f * Mathf.Clamp01(Mathf.Abs(rotors[k].speed) / 2400f));

            if (!go || path == null || path.Length == 0)
            {
                if (boot >= 0f && !landed) body.localPosition = Vector3.up * Mathf.Sin(Time.time * 3f) * 0.01f;
                return;
            }
            if (landed && boot < 0f) boot = 0f;
            if (boot >= 0f && boot < 1.4f)
            {
                // boot: eye stutters on, rotors spool, a lift and a scan
                boot += dt;
                if (boot - dt <= 0f)
                {
                    Sfx.Play(Sound.Charge, transform.position, 0.5f, 1.6f);
                    if (whine == null) whine = Sfx.Loop("tk_loop", transform, 0f);
                    if (whine) whine.pitch = 2.4f;
                }
                SetEye(Mathf.PerlinNoise(Time.time * 30f, 4f) > 0.4f || boot > 0.7f ? Mathf.Clamp01(boot / 0.7f) : 0.1f);
                SetRotors(Mathf.Clamp01(boot / 0.9f));
                hover = Mathf.SmoothStep(0f, 0.12f, Mathf.Clamp01((boot - 0.5f) / 0.8f));
                body.localPosition = Vector3.up * hover;
                if (boot > 0.6f && landed) { landed = false; Impact.Dust(transform.position + Vector3.down * 0.08f, 0.45f); }
                scan.enabled = boot > 0.8f;
                if (boot >= 1.4f) speed = 0f;
                return;
            }
            if (Arrived) return;
            SetRotors(1f);
            SetEye(1f);
            // ease along the path
            Vector3 goal = path[i];
            Vector3 to = goal - transform.position;
            float remaining = to.magnitude;
            for (int k = i + 1; k < path.Length; k++) remaining += Vector3.Distance(path[k - 1], path[k]);
            float want = Mathf.Min(0.75f, remaining * 1.4f + 0.05f);
            speed = Mathf.MoveTowards(speed, want, dt * 0.9f);
            Vector3 step = to.sqrMagnitude > 1e-6f ? to.normalized * Mathf.Min(to.magnitude, speed * dt) : Vector3.zero;
            transform.position += step;
            Vector3 flat = Vec.Flat(to);
            if (flat.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat.normalized), dt * 3f);
            float bank = Mathf.Clamp(speed * 25f, 0f, 14f);
            body.localRotation = Quaternion.Slerp(body.localRotation, Quaternion.Euler(bank, 0, 0), dt * 4f);
            body.localPosition = Vector3.up * (hover + Mathf.Sin(Time.time * 3f) * 0.01f);
            scanT += dt;
            if (scanPivot) scanPivot.localRotation = Quaternion.Euler(0, Mathf.Sin(scanT * 2.2f) * 35f, 0);
            if (to.magnitude < 0.02f && ++i >= path.Length)
            {
                Arrived = true;
                go = false;
                StartCoroutine(Land());
            }
        }

        IEnumerator Land()
        {
            scan.enabled = false;
            float h0 = hover;
            for (float t = 0; t < 0.5f; t += Time.deltaTime)
            {
                hover = Mathf.Lerp(h0, 0f, t / 0.5f);
                body.localPosition = Vector3.up * hover;
                body.localRotation = Quaternion.Slerp(body.localRotation, Quaternion.identity, Time.deltaTime * 6f);
                yield return null;
            }
            body.localPosition = Vector3.zero;
            body.localRotation = Quaternion.identity;
            landed = true;
            boot = -1f;
            Impact.Dust(transform.position + Vector3.down * 0.08f, 0.4f);
            Sfx.Play(Sound.Chime, transform.position, 1f);
            Sfx.Play(Sound.Thump, transform.position, 0.3f, 1.6f);
            SetRotors(0.35f);
            yield return new WaitForSeconds(0.6f);
            SetRotors(0f);
            SetEye(0.6f);
        }

        void OnDestroy() { if (whine) Destroy(whine.gameObject); }
    }

    /// <summary>
    /// The survey reactor: a glass core column in a steel cage with three collar rings and an intake port facing the
    /// beam. It powers up in stages: the intake ignites, the rings spin up, the column fills with light from the bottom,
    /// then it surges and throws light up the hall.
    /// </summary>
    public class Reactor : MonoBehaviour
    {
        static readonly Color Cyan = new Color(0.4f, 0.9f, 1f);
        MeshRenderer column, plasma, intakeFlare, topFlare;
        Renderer topShaft;
        readonly List<Spinner> rings = new List<Spinner>();
        readonly List<MeshRenderer> nodes = new List<MeshRenderer>();
        Light coreLight;
        Transform plasmaT;
        AudioSource hum;
        public float Charge { get; private set; }
        public bool Online { get; private set; }
        float idleT;

        /// <summary>Build at `local` (floor centre) in `parent`; the intake points along the parent's +Z (toward the last mirror).</summary>
        public static Reactor Create(Transform parent, Vector3 local)
        {
            var go = new GameObject("Reactor");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            var r = go.AddComponent<Reactor>();
            var t = go.transform;
            var steel = TunnelKit.Steel; var dark = TunnelKit.SteelDark;
            TunnelKit.Part("Base", TunnelKit.Cyl(24), TunnelKit.Concrete, t, new Vector3(0, 0.1f, 0), null, new Vector3(0.84f, 0.2f, 0.84f));
            TunnelKit.Part("BaseRing", TunnelKit.Ring(0.4f, 0.03f, 28, 6), dark, t, new Vector3(0, 0.2f, 0), Quaternion.Euler(90, 0, 0));
            TunnelKit.Part("Socket", TunnelKit.Cyl(20), dark, t, new Vector3(0, 0.26f, 0), null, new Vector3(0.5f, 0.12f, 0.5f));
            TunnelKit.Part("Cap", TunnelKit.Cyl(20), dark, t, new Vector3(0, 1.78f, 0), null, new Vector3(0.6f, 0.12f, 0.6f));
            TunnelKit.Part("CapTop", TunnelKit.Cyl(16), steel, t, new Vector3(0, 1.88f, 0), null, new Vector3(0.36f, 0.08f, 0.36f));
            r.column = TunnelKit.Part("Column", TunnelKit.Cyl(18), TunnelKit.Lens(Cyan), t, new Vector3(0, 1.0f, 0), null, new Vector3(0.34f, 1.42f, 0.34f));
            TunnelKit.Emit(r.column, Cyan * 0.05f);
            r.plasmaT = new GameObject("PlasmaPivot").transform;
            r.plasmaT.SetParent(t, false);
            r.plasmaT.localPosition = new Vector3(0, 0.3f, 0);
            r.plasma = TunnelKit.Part("Plasma", TunnelKit.Cyl(12), Mats.Glow(Color.white), r.plasmaT, new Vector3(0, 0.5f, 0), null, new Vector3(0.15f, 1f, 0.15f));
            r.plasmaT.localScale = new Vector3(1f, 0.001f, 1f);
            for (int i = 0; i < 6; i++)
            {
                float a = i / 6f * Mathf.PI * 2f;
                TunnelKit.Part("CageBar", TunnelKit.Bevel(new Vector3(0.035f, 1.5f, 0.035f), 0.008f), steel, t, new Vector3(Mathf.Cos(a) * 0.235f, 1.0f, Mathf.Sin(a) * 0.235f));
            }
            for (int i = 0; i < 3; i++)
            {
                var ring = new GameObject("CollarRing").transform;
                ring.SetParent(t, false);
                ring.localPosition = new Vector3(0, 0.5f + i * 0.5f, 0);
                ring.localRotation = Quaternion.Euler(90f + (i - 1) * 4f, 0, (i - 1) * 3f);
                TunnelKit.Part("Torus", TunnelKit.Ring(0.31f, 0.024f, 28, 6), i == 1 ? TunnelKit.Paint : steel, ring, Vector3.zero);
                for (int c = 0; c < 3; c++)
                {
                    float a = c / 3f * Mathf.PI * 2f;
                    Vector3 p = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * 0.31f;
                    TunnelKit.Part("Clamp", TunnelKit.Bevel(new Vector3(0.07f, 0.07f, 0.07f), 0.012f), dark, ring, p, Quaternion.Euler(0, 0, a * Mathf.Rad2Deg));
                    var node = TunnelKit.Glow("Node", ring, p * 1.08f, Cyan, 0.16f);
                    TunnelKit.Additive(node, Color.black);
                    r.nodes.Add(node);
                }
                MeshBatch.Freeze(ring);
                var sp = ring.gameObject.AddComponent<Spinner>(); sp.axis = Vector3.forward; sp.accel = 60f;
                r.rings.Add(sp);
            }
            // intake port facing +Z (the last mirror): the beam's target, with the receiver collider
            var intake = new GameObject("Intake").transform;
            intake.SetParent(t, false);
            intake.localPosition = new Vector3(0, 1.4f, 0.3f);
            TunnelKit.Part("IntakeHousing", TunnelKit.Bevel(new Vector3(0.24f, 0.24f, 0.2f), 0.03f), dark, intake, Vector3.zero);
            TunnelKit.Part("IntakeFunnel", TunnelKit.Ring(0.085f, 0.025f, 20, 6), steel, intake, new Vector3(0, 0, 0.1f));
            var lens = TunnelKit.Part("IntakeLens", TunnelKit.Cyl(16), TunnelKit.Lens(Cyan), intake, new Vector3(0, 0, 0.09f), Quaternion.Euler(90, 0, 0), new Vector3(0.13f, 0.01f, 0.13f));
            TunnelKit.Emit(lens, Cyan * 0.15f);
            r.intakeFlare = TunnelKit.Glow("IntakeFlare", intake, new Vector3(0, 0, 0.12f), Cyan, 0.5f);
            TunnelKit.Additive(r.intakeFlare, Color.black);
            var col = intake.gameObject.AddComponent<BoxCollider>();
            col.size = new Vector3(0.3f, 0.3f, 0.24f);
            TunnelKit.Part("Feed", TunnelKit.Cube, dark, t, new Vector3(0, 1.4f, 0.17f), null, new Vector3(0.1f, 0.1f, 0.1f));
            // conduits off to the wall
            var conduit = new[] { new Vector3(0.22f, 0.3f, -0.1f), new Vector3(0.5f, 0.05f, -0.25f), new Vector3(0.75f, 0.04f, -0.4f), new Vector3(0.95f, 0.5f, -0.5f), new Vector3(0.98f, 2.6f, -0.5f) };
            Build.Shape("Conduit", TunnelKit.Tube(conduit, 0.035f, 6), TunnelKit.Rubber, t, Vector3.zero, Vector3.one);
            r.topFlare = TunnelKit.Glow("TopFlare", t, new Vector3(0, 1.95f, 0), Cyan, 1.0f);
            TunnelKit.Additive(r.topFlare, Color.black);
            r.topShaft = Build.Shaft("TopShaft", t, new Vector3(0, 1.92f, 0), Vector3.up, 1.6f, 0.6f, Cyan, 0.5f, 0.5f).GetComponent<MeshRenderer>();
            r.topShaft.enabled = false;
            r.coreLight = TunnelKit.PointLight("ReactorLight", t, new Vector3(0, 1.1f, 0), Cyan, 4f, 0f);
            MeshBatch.Freeze(t, r.column, r.topShaft);
            MeshBatch.Freeze(intake, lens);
            return r;
        }

        void Update()
        {
            idleT += Time.deltaTime;
            if (Online)
            {
                float f = 0.9f + 0.1f * Mathf.PerlinNoise(idleT * 6f, 0.5f);
                if (coreLight) coreLight.intensity = 2.2f * f;
                TunnelKit.GlowColor(plasma, Color.Lerp(Cyan, Color.white, 0.5f) * 1.4f * f);
                TunnelKit.Emit(column, Cyan * 0.8f * f);
            }
        }

        /// <summary>Staged power-up, ~4 s. Run it when the beam first strikes the intake.</summary>
        public IEnumerator PowerUp()
        {
            if (Online) yield break;
            Vector3 top = transform.TransformPoint(0, 1.9f, 0);
            // 1. intake ignites
            Sfx.Play(Sound.Charge, transform.position + Vector3.up, 1f, 0.6f);
            for (float t = 0; t < 0.6f; t += Time.deltaTime)
            {
                TunnelKit.Additive(intakeFlare, Cyan * (t / 0.6f) * (0.8f + 0.2f * Mathf.Sin(Time.time * 60f)));
                yield return null;
            }
            // 2. rings spin up, the column fills from the bottom
            hum = Sfx.Loop("tk_loop", transform, 0f);
            float[] speeds = { 70f, -110f, 160f };
            for (int i = 0; i < rings.Count; i++) rings[i].target = speeds[i % 3];
            Feel.Shake(0.006f);
            Sfx.Play(Sound.Rumble, transform.position, 0.7f, 1.3f);
            for (float t = 0; t < 2.2f; t += Time.deltaTime)
            {
                float k = t / 2.2f;
                Charge = k;
                float flick = Mathf.PerlinNoise(Time.time * 25f, 1.3f) > 0.3f ? 1f : 0.4f;
                plasmaT.localScale = new Vector3(1f, Mathf.Max(0.001f, Mathf.SmoothStep(0f, 1f, k) * 1.42f), 1f);
                TunnelKit.GlowColor(plasma, Cyan * (0.6f + k) * flick);
                TunnelKit.Emit(column, Cyan * (0.05f + k * 0.6f) * flick);
                if (coreLight) coreLight.intensity = 2f * k * flick;
                foreach (var n in nodes) TunnelKit.Additive(n, Cyan * k * 0.9f);
                if (hum) { hum.volume = 0.3f * k; hum.pitch = 0.4f + k * 0.5f; }
                yield return null;
            }
            // 3. surge
            Online = true;
            Charge = 1f;
            Feel.Flash(top, Cyan, 7f, 7f, 0.6f);
            Feel.Shake(0.03f);
            Feel.HitStop(0.06f);
            Impact.Spawn(top, Vector3.up, Cyan, ImpactKind.Energy, 2.2f);
            RingPulse.Spawn(transform.position + Vector3.up * 1.0f, transform.rotation * Quaternion.Euler(90, 0, 0), 0.3f, 3.5f, Cyan, 0.9f, 0.04f);
            Sfx.Play(Sound.Thump, transform.position, 1f, 0.5f);
            Sfx.Play(Sound.Unlock, top, 1f, 0.7f);
            if (topShaft) topShaft.enabled = true;
            for (float t = 0; t < 0.8f; t += Time.deltaTime)
            {
                float k = t / 0.8f;
                TunnelKit.Additive(topFlare, Cyan * (1.5f - k * 0.7f));
                if (hum) hum.pitch = 0.9f - k * 0.1f;
                yield return null;
            }
        }

        void OnDestroy() { if (hum) Destroy(hum.gameObject); }
    }
}
