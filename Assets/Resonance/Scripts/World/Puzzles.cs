using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Industrial push button pressed by reaching out (fingertip or palm). A bezelled housing with side guards and a
    /// translucent cap lit from inside. The cap leans in as a finger approaches, drops with a clunk and a flash when
    /// pressed, springs back, and the light stays latched. Reset() blinks the panel red (wrong order).
    /// </summary>
    public class PressButton : MonoBehaviour
    {
        public System.Action<PressButton> OnPressed;
        public int id;
        public bool latched;
        Transform cap;
        MeshRenderer capR, glowR, ledR;
        Color col;
        float cooldown, near, flash, travel, travelV, errorT;
        bool hinting;
        const float CapRest = -0.017f, CapDown = -0.006f;

        public static PressButton Create(Transform parent, Vector3 local, Quaternion rot, int id, Color c, string label = null)
        {
            var go = new GameObject("Button" + id);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local; go.transform.localRotation = rot;
            var b = go.AddComponent<PressButton>();
            b.id = id;
            b.col = c;
            var t = go.transform;
            var dark = TunnelKit.SteelDark;
            TunnelKit.Part("Housing", TunnelKit.Bevel(new Vector3(0.15f, 0.15f, 0.045f), 0.012f), dark, t, new Vector3(0, 0, 0.022f));
            TunnelKit.Part("Bezel", TunnelKit.Ring(0.056f, 0.008f, 24, 6), TunnelKit.Steel, t, new Vector3(0, 0, -0.004f));
            TunnelKit.Part("Well", TunnelKit.Cyl(20), TunnelKit.Rubber, t, new Vector3(0, 0, -0.002f), Quaternion.Euler(90, 0, 0), new Vector3(0.106f, 0.004f, 0.106f));
            for (int s = -1; s <= 1; s += 2)
                TunnelKit.Part("Guard", TunnelKit.Bevel(new Vector3(0.018f, 0.13f, 0.045f), 0.006f), TunnelKit.Paint, t, new Vector3(s * 0.069f, 0, -0.012f));
            b.capR = TunnelKit.Part("Cap", TunnelKit.Cyl(20), TunnelKit.Lens(c), t, new Vector3(0, 0, CapRest), Quaternion.Euler(90, 0, 0), new Vector3(0.088f, 0.026f, 0.088f));
            b.cap = b.capR.transform;
            b.glowR = TunnelKit.Glow("CapGlow", t, new Vector3(0, 0, -0.045f), c, 0.2f);
            b.ledR = TunnelKit.Glow("Led", t, new Vector3(0.05f, -0.058f, -0.006f), c, 0.05f);
            if (label != null)
            {
                TunnelKit.Part("LabelPlate", TunnelKit.Bevel(new Vector3(0.075f, 0.036f, 0.006f), 0.003f), dark, t, new Vector3(0, 0.104f, 0.003f));
                var tm = new GameObject("Label").AddComponent<TextMesh>();
                tm.transform.SetParent(go.transform, false);
                tm.transform.localPosition = new Vector3(0, 0.104f, -0.002f);
                tm.text = label; tm.fontSize = 64; tm.characterSize = 0.0055f; tm.anchor = TextAnchor.MiddleCenter; tm.color = c;
#if UNITY_2022_2_OR_NEWER
                tm.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
                tm.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
                if (tm.font) tm.GetComponent<MeshRenderer>().sharedMaterial = tm.font.material;
            }
            MeshBatch.Freeze(t, b.capR);
            b.Apply();
            return b;
        }

        public void SetHint(bool on) { hinting = on; }
        public void Reset() { latched = false; errorT = 0.6f; }

        void Update()
        {
            float dt = Time.deltaTime;
            cooldown -= dt;
            flash = Mathf.MoveTowards(flash, 0f, dt * 2.5f);
            errorT -= dt;
            float closest = 9f;
            bool pressed = false;
            if (HandInput.I != null && !Menu.Blocking)
            {
                Vector3 p = cap.position;
                foreach (var h in new[] { HandInput.Left, HandInput.Right })
                {
                    if (!h.tracked) continue;
                    closest = Mathf.Min(closest, Mathf.Min(Vector3.Distance(h.indexTip, p), Vector3.Distance(h.palm, p)));
                    if (cooldown > 0) continue;
                    bool press = Vector3.Distance(h.indexTip, p) < 0.07f || Vector3.Distance(h.palm, p) < 0.08f;
                    if (h.simulated && h.pinchDown && Vector3.Angle(h.aimDir, p - h.aimOrigin) < 5f && Vector3.Distance(h.aimOrigin, p) < 2.5f) press = true;
                    if (press && !pressed) { pressed = true; Press(p); }
                }
            }
            near = Mathf.MoveTowards(near, Mathf.Clamp01(1f - (closest - 0.07f) / 0.16f), dt * 5f);

            // cap travel: leans in with the approaching finger, slams down on a press, springs back with overshoot
            float goal = cooldown > 0.35f ? 1f : near * 0.25f;
            travelV += ((goal - travel) * 900f - travelV * 38f) * dt;
            travel += travelV * dt;
            if (cooldown > 0.35f) travel = Mathf.Max(travel, 0.85f);
            cap.localPosition = new Vector3(0, 0, Mathf.LerpUnclamped(CapRest, CapDown, travel));
            Apply();
        }

        void Press(Vector3 p)
        {
            cooldown = 0.6f;
            latched = true;
            flash = 1f;
            travel = 1f; travelV = 0f;
            Sfx.Play(Sound.Button, p, 1f);
            Sfx.Play(Sound.Thump, p, 0.35f, 1.7f);
            Impact.Sparks(p, -transform.forward, col, 12, 1f);
            Feel.Flash(p - transform.forward * 0.06f, col, 1.6f, 1.2f, 0.18f);
            RingPulse.Spawn(p - transform.forward * 0.02f, transform.rotation, 0.05f, 0.14f, col, 0.3f, 0.006f);
            OnPressed?.Invoke(this);
        }

        void Apply()
        {
            float breath = 0.5f + 0.5f * Mathf.Sin(Time.time * 4f);
            Color c;
            float glow;
            if (errorT > 0f)
            {
                bool on = Mathf.Repeat(errorT, 0.2f) > 0.1f;
                c = Palette.Red; glow = on ? 1.2f : 0.1f;
            }
            else if (latched) { c = col; glow = 1.2f + flash * 2.5f; }
            else if (hinting) { c = col; glow = 0.35f + breath * 0.5f + near * 0.4f; }
            else { c = col; glow = 0.08f + near * 0.35f; }
            TunnelKit.Emit(capR, c * glow);
            TunnelKit.Additive(glowR, c * Mathf.Min(1.4f, glow * 0.55f));
            if (glowR) glowR.enabled = glow > 0.12f;
            TunnelKit.Additive(ledR, (latched ? col : errorT > 0f ? Palette.Red : col * 0.15f) * (latched || errorT > 0f ? 0.9f : 0.5f));
        }
    }

    public enum SocketStyle { Collar, Field }

    /// <summary>
    /// Receptacle for a throwable with a matching key. Optional yaw alignment requirement. A machined collar with clamp
    /// jaws and an energy well (or, Field style, a projected cradle of light). A matching object near it draws a
    /// flickering field line and is pulled in; on contact it is drawn the last few centimetres home, the jaws bite, and
    /// it locks with a flash, a shockwave ring and a thunk.
    /// </summary>
    public class Socket : MonoBehaviour
    {
        public System.Action<Socket, Throwable> OnFilled;
        public string keyId = "";
        public float radius = 0.4f;
        public float requireYawWithin = -1f;    // degrees; <0 = any rotation
        public System.Func<bool> accept;
        public bool Filled { get; private set; }
        public Throwable Content { get; private set; }
        /// <summary>Colour of the seated state (default: the game's yellow "locked" colour).</summary>
        public Color lockedColor = Palette.Yellow;
        /// <summary>Optional material for the seated object (non-stone objects otherwise take the yellow locked look).</summary>
        public Material seatedMaterial;
        /// <summary>Pull matching, released objects in when they come close.</summary>
        public bool magnet = true;
        LineRenderer ring, tether, ring2;
        MeshRenderer well, led;
        readonly List<Transform> jaws = new List<Transform>();
        readonly List<Vector3> jawHome = new List<Vector3>();
        ParticleSystem motes;
        Color col;
        float size, prox, surge, jawK;
        SocketStyle style;

        public static Socket Create(Transform parent, Vector3 local, Quaternion rot, string key, Color c, float size = 0.3f)
            => Create(parent, local, rot, key, c, size, SocketStyle.Collar);

        public static Socket Create(Transform parent, Vector3 local, Quaternion rot, string key, Color c, float size, SocketStyle style)
        {
            var go = new GameObject("Socket_" + key);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local; go.transform.localRotation = rot;
            var s = go.AddComponent<Socket>();
            s.keyId = key;
            s.col = c;
            s.size = size;
            s.style = style;
            var t = go.transform;
            if (style == SocketStyle.Collar)
            {
                TunnelKit.Part("Collar", TunnelKit.Ring(size, Mathf.Max(0.006f, size * 0.16f), 28, 6), TunnelKit.Steel, t, Vector3.zero);
                TunnelKit.Part("BackPlate", TunnelKit.Bevel(new Vector3(size * 2.7f, size * 2.7f, size * 0.35f), size * 0.12f), TunnelKit.SteelDark, t, new Vector3(0, 0, size * 0.3f));
                TunnelKit.Part("Well", TunnelKit.Cyl(20), TunnelKit.Rubber, t, new Vector3(0, 0, size * 0.1f), Quaternion.Euler(90, 0, 0), new Vector3(size * 1.75f, size * 0.05f, size * 1.75f));
                for (int i = 0; i < 3; i++)
                {
                    var q = Quaternion.Euler(0, 0, i * 120f + 90f);
                    var jaw = TunnelKit.Part("Jaw", TunnelKit.Bevel(new Vector3(size * 0.34f, size * 0.3f, size * 0.3f), size * 0.06f), TunnelKit.Paint, t,
                        q * new Vector3(size * 1.22f, 0, 0) + new Vector3(0, 0, -size * 0.05f), q).transform;
                    s.jaws.Add(jaw);
                    s.jawHome.Add(jaw.localPosition);
                }
                s.led = TunnelKit.Glow("Led", t, new Vector3(size * 1.1f, size * 1.1f, -size * 0.1f), c, Mathf.Max(0.05f, size * 0.5f));
            }
            s.well = Build.Shape("EnergyWell", Meshes.QuadMesh, Mats.Soft(Color.white), t, new Vector3(0, 0, -0.003f), Vector3.one * size * 2.4f).GetComponent<MeshRenderer>();
            s.ring = Build.Line("Ring", t, c, 0.008f);
            s.ring.useWorldSpace = false; s.ring.loop = true; s.ring.positionCount = 32;
            for (int i = 0; i < 32; i++)
            {
                float a = i / 32f * Mathf.PI * 2f;
                s.ring.SetPosition(i, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * size * (style == SocketStyle.Collar ? 0.82f : 1f));
            }
            if (style == SocketStyle.Field)
            {
                s.ring2 = Build.Line("Ring2", t, c, 0.006f);
                s.ring2.useWorldSpace = false; s.ring2.loop = true; s.ring2.positionCount = 6;
                for (int i = 0; i < 6; i++)
                {
                    float a = i / 6f * Mathf.PI * 2f;
                    s.ring2.SetPosition(i, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * size * 1.25f);
                }
                s.ring2.gameObject.AddComponent<Spinner>().target = 0f;
                var sp = s.ring2.GetComponent<Spinner>(); sp.axis = Vector3.forward; sp.speed = sp.target = 30f;
                s.motes = Build.Particles("FieldMotes", t, c * 0.8f, 0.01f, 0.04f, 1.4f, 10f, size, true);
                var sh = s.motes.shape; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = size;
                var mm = s.motes.main; mm.maxParticles = 20; mm.gravityModifier = -0.06f;
                s.motes.Play();
            }
            s.tether = Build.Line("FieldLine", t, c, 0.006f);
            s.tether.positionCount = 8;
            s.tether.enabled = false;
            if (style == SocketStyle.Collar)
            {
                var keep = new List<Renderer> { s.well };
                foreach (var j in s.jaws) keep.Add(j.GetComponent<MeshRenderer>());
                MeshBatch.Freeze(t, keep.ToArray());
            }
            return s;
        }

        bool Matches(Throwable t)
        {
            if (t == null || t.locked) return false;
            return keyId == "" || t.keyId == keyId;
        }

        bool YawOk(Throwable t)
        {
            if (requireYawWithin < 0) return true;
            return Mathf.Abs(Mathf.DeltaAngle(t.transform.eulerAngles.y, transform.eulerAngles.y)) <= requireYawWithin;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            surge = Mathf.MoveTowards(surge, 0f, dt * 1.5f);
            if (Filled) { Visuals(dt, null, 99f); return; }
            Throwable nearest = null;
            float nd = 99f;
            foreach (var t in Throwable.All)
            {
                if (!Matches(t)) continue;
                float d = Vector3.Distance(t.transform.position, transform.position);
                if (d < nd) { nd = d; nearest = t; }
                if (d > radius || t.held) continue;
                if (!YawOk(t)) continue;
                if (accept != null && !accept()) continue;
                Fill(t);
                return;
            }
            // magnetic pull on a released object hovering close
            if (magnet && nearest != null && !nearest.held && !nearest.rb.isKinematic && nd < radius * 2.2f && YawOk(nearest) && (accept == null || accept()))
            {
                Vector3 pull = (transform.position - nearest.transform.position) * 5f;
                Phys.SetVel(nearest.rb, Vector3.Lerp(Phys.Vel(nearest.rb), pull, dt * 6f));
            }
            Visuals(dt, nearest, nd);
        }

        void Visuals(float dt, Throwable nearest, float nd)
        {
            float want = Filled ? 0f : Mathf.Clamp01(1f - (nd - radius) / (radius * 3f + 0.3f));
            prox = Mathf.MoveTowards(prox, want, dt * 3f);
            Color c = Filled ? lockedColor : col;
            float breath = 0.5f + 0.5f * Mathf.Sin(Time.time * (2.5f + prox * 8f));
            float k = Filled ? 0.75f + surge * 2f : 0.3f + 0.25f * breath + prox * 1.0f;
            ring.widthMultiplier = size * (0.04f + prox * 0.05f + surge * 0.1f) * 1.6f;
            ring.startColor = ring.endColor = c * k;
            if (ring2) ring2.startColor = ring2.endColor = c * (0.4f + prox * 0.8f + surge);
            TunnelKit.Additive(well, c * (Filled ? 0.35f + surge * 1.2f : 0.12f + 0.12f * breath + prox * 0.4f));
            if (led) TunnelKit.Additive(led, Filled ? lockedColor * 0.9f : (Mathf.Repeat(Time.time, 1.2f) < 0.15f ? col * 0.9f : col * 0.12f));
            if (motes) { var em = motes.emission; em.rateOverTime = Filled ? 4f : 8f + prox * 30f; }
            jawK = Mathf.MoveTowards(jawK, Filled ? 1f : 0f, dt * 8f);
            for (int i = 0; i < jaws.Count; i++)
                if (jaws[i]) jaws[i].localPosition = Vector3.Lerp(jawHome[i], jawHome[i] * 0.84f + new Vector3(0, 0, -size * 0.12f), jawK);

            bool showTether = !Filled && nearest != null && nd < radius * 3f && nd > radius * 0.3f;
            tether.enabled = showTether;
            if (showTether)
            {
                Vector3 a = transform.position, b = nearest.transform.position;
                Vector3 side = Vector3.Cross((b - a).normalized, Vector3.up);
                for (int i = 0; i < 8; i++)
                {
                    float u = i / 7f;
                    float wob = Mathf.Sin(u * Mathf.PI) * (0.02f + 0.03f * Mathf.PerlinNoise(Time.time * 7f, u * 3f));
                    tether.SetPosition(i, Vector3.Lerp(a, b, u) + side * wob * Mathf.Sin(Time.time * 13f + u * 6f));
                }
                Color tc = col * (0.3f + prox * 0.7f) * (0.7f + 0.3f * Mathf.PerlinNoise(Time.time * 15f, 0.7f));
                tether.startColor = new Color(tc.r, tc.g, tc.b, 0.9f);
                tether.endColor = new Color(tc.r, tc.g, tc.b, 0.1f);
            }
        }

        public void Fill(Throwable t)
        {
            if (Filled || t == null) return;
            Filled = true; Content = t;
            Vector3 fromPos = t.transform.position;
            Quaternion fromRot = t.transform.rotation;
            t.Lock(transform.position, transform.rotation);
            t.rb.interpolation = RigidbodyInterpolation.None;   // it is animated by transform from here on
            if (seatedMaterial != null) { var r = t.GetComponent<MeshRenderer>(); if (r) r.sharedMaterial = seatedMaterial; }
            t.transform.SetParent(transform, true);   // travels with its section
            t.transform.SetPositionAndRotation(fromPos, fromRot);
            if (tether) tether.enabled = false;
            StartCoroutine(Seat(t, fromPos, fromRot));
        }

        IEnumerator Seat(Throwable t, Vector3 fromPos, Quaternion fromRot)
        {
            Vector3 localFrom = transform.InverseTransformPoint(fromPos);
            Quaternion localRotFrom = Quaternion.Inverse(transform.rotation) * fromRot;
            Sfx.Play(Sound.Grab, transform.position, 0.5f, 1.4f);
            const float dur = 0.22f;
            for (float u = 0; u < dur && t != null; u += Time.deltaTime)
            {
                float k = u / dur;
                float e = k * k * k;   // accelerates home: drawn in, not placed
                t.transform.localPosition = Vector3.Lerp(localFrom, Vector3.zero, e);
                t.transform.localRotation = Quaternion.Slerp(localRotFrom, Quaternion.identity, Mathf.SmoothStep(0f, 1f, k));
                yield return null;
            }
            if (t != null) t.transform.SetPositionAndRotation(transform.position, transform.rotation);
            surge = 1f;
            Color c = lockedColor;
            Impact.Spawn(transform.position, -transform.forward, c, ImpactKind.Energy, 0.8f);
            RingPulse.Spawn(transform.position - transform.forward * 0.01f, transform.rotation, size * 0.8f, size * 4f, c, 0.5f, Mathf.Max(0.008f, size * 0.08f));
            Sfx.Play(Sound.Insert, transform.position, 1f);
            Sfx.Play(Sound.Thump, transform.position, 0.45f, 1.3f);
            Feel.Shake(0.004f);
            OnFilled?.Invoke(this, t);
            // the seated object settles with a small recoil
            for (float u = 0; u < 0.25f && t != null; u += Time.deltaTime)
            {
                float k = u / 0.25f;
                t.transform.localPosition = new Vector3(0, 0, -Mathf.Sin(k * Mathf.PI) * size * 0.08f * (1f - k));
                yield return null;
            }
            if (t != null) t.transform.SetPositionAndRotation(transform.position, transform.rotation);
        }
    }

    /// <summary>Removes everything a level spawned, keeping the arena, floor and current environment.</summary>
    public static class Cleanup
    {
        public static void Level(Env keep = null)
        {
            foreach (var t in Throwable.All.ToArray()) if (t) Object.Destroy(t.gameObject);
            foreach (var p in Projectile.All.ToArray()) if (p) Object.Destroy(p.gameObject);
            foreach (var c in Find.All<Creature>()) Object.Destroy(c.gameObject);
            foreach (var l in Find.All<Launcher>()) Object.Destroy(l.gameObject);
            foreach (var d in Find.All<StoneDoor>()) Object.Destroy(d.gameObject);
            foreach (var c in Find.All<Crystal>()) Object.Destroy(c.gameObject);
            if (!Arena.Placed) return;
            foreach (Transform child in Arena.Root)
            {
                if (child.name == "FloorCollider" || child.name == "PlayBorder") continue;
                var env = child.GetComponent<Env>();
                if (env != null) continue;
                Object.Destroy(child.gameObject);
            }
        }
    }
}
