using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>Unlock flags plus two-hand coordination (merged pushes, both-palm hold).</summary>
    public partial class PowerSet : MonoBehaviour
    {
        public static bool Telekinesis, Push, Shield, Gravity, Compress;
        public static HandPowers LeftHand, RightHand;
        public static System.Action<bool> OnPush;          // heavy?
        public static System.Action OnShardVolley;

        static readonly float[] pending = { -1, -1 };
        const float MergeWindow = 0.12f;

        /// <summary>Both open palms facing forward and held still (used to hold the passage open).</summary>
        public static bool BothPalmsHeld => HandInput.Left.tracked && HandInput.Right.tracked
                                            && HandInput.Left.shieldPose && HandInput.Right.shieldPose;

        public static void QueuePush(Hand h) => pending[(int)h] = Time.time;

        void Update()
        {
            if (Menu.Blocking) return;
            if (Compress && HandInput.CompressGesture) DoCompress(HandInput.CompressPoint);
            float now = Time.time;
            bool l = pending[0] >= 0, r = pending[1] >= 0;
            if (!l && !r) return;
            if (l && r)
            {
                pending[0] = pending[1] = -1;
                var a = HandInput.Left; var b = HandInput.Right;
                Vector3 origin = (a.palm + b.palm) * 0.5f;
                Vector3 dir = ((a.palmNormal + b.palmNormal) * 0.5f + HandInput.Head.forward).normalized;
                HandPowers.DoPush(origin, dir, 13f, true);
                pending[0] = pending[1] = -1;
                return;
            }
            int i = l ? 0 : 1;
            if (now - pending[i] < MergeWindow) return;
            pending[i] = -1;
            var s = HandInput.Get((Hand)i);
            Vector3 d = (s.palmNormal + s.aimDir + HandInput.Head.forward * 0.6f).normalized;
            HandPowers.DoPush(s.palm, d, 7.5f, false);
        }
    }

    public interface ICompressible { Vector3 Point { get; } bool CanCompress { get; } void Compress(); }

    public static class Compressibles
    {
        public static readonly List<ICompressible> All = new List<ICompressible>();
    }

    public partial class PowerSet
    {
        /// <summary>Compression: crush a held stone into a dense shard, or crush armour/heavy rock in front of you.</summary>
        static void DoCompress(Vector3 point)
        {
            HandPowers holder = null;
            foreach (var h in HandPowers.All)
            {
                var ht = h.HeldObject;
                if (ht != null && !ht.anchored && !ht.isKey && !ht.twistable && !ht.dense && ht.keyId == "") { holder = h; break; }
            }
            Vector3 fx = point;
            if (holder != null)
            {
                var t = holder.HeldObject;
                fx = t.transform.position;
                holder.ReleaseSilently();
                Destroy(t.gameObject);
                var dense = Throwable.CreateDense(fx);
                holder.ForceHold(dense);
            }
            else
            {
                ICompressible best = null; float bestA = 22f;
                var head = HandInput.Head;
                foreach (var c in Compressibles.All)
                {
                    if (c == null || (c is Object o && o == null) || !c.CanCompress) continue;
                    Vector3 to = c.Point - head.position;
                    if (to.magnitude > 7f) continue;
                    float a = Vector3.Angle(head.forward, to);
                    if (a < bestA) { bestA = a; best = c; }
                }
                if (best == null) { Implode(point, 0.4f); Sfx.Play(Sound.Compress, point, 0.4f); return; }
                fx = best.Point;
                best.Compress();
            }
            Implode(fx, 1f);
            Sfx.Play(Sound.Compress, fx, 1f);
            Feel.HitStop(0.07f);
            Feel.Shake(0.01f);
        }

        static void Implode(Vector3 p, float power)
        {
            var ps = Build.Particles("Implode", null, new Color(1f, 0.55f, 0.25f), 0.02f, -3f * power, 0.3f, 0, 0.6f * power, false);
            ps.transform.position = p;
            ps.Emit((int)(90 * power));
            Object.Destroy(ps.gameObject, 1f);
            Feel.Flash(p, new Color(1f, 0.6f, 0.3f), 4f * power, 3f, 0.3f);
            Impact.Sparks(p, Vector3.up, new Color(1f, 0.6f, 0.3f), (int)(40 * power), 3f);
            Vortex.Spawn(p, HandInput.Head.forward, new Color(1f, 0.45f, 0.2f), 0.5f * power + 0.2f, 0.5f, (int)(24 * power), false, null, 1f);
        }
    }

    /// <summary>
    /// Per-hand powers. Pinch = telekinesis grab, release = throw. Open-palm thrust = Force Push.
    /// Still open palm = Rock Shield; thrusting through a raised shield fires its shards.
    /// </summary>
    public class HandPowers : MonoBehaviour
    {
        public static readonly List<HandPowers> All = new List<HandPowers>();
        public Hand hand;

        // Telekinesis
        Throwable target, held;
        float holdDist, reachAtGrab;
        LineRenderer tether;
        readonly LineRenderer[] strands = new LineRenderer[2];
        ParticleSystem aura;
        public bool Holding => held != null;
        public Throwable HeldObject => held;
        Quaternion twistOffset;
        AudioSource hum;
        HoldField field;
        AimRay aimRay;
        bool aimShown, throwShown;
        // Throw targeting: what a release will hit, and how that target is moving (for leading the shot).
        ITarget throwTarget;
        Vector3 throwTargetLast, throwTargetVel;
        float throwTargetRadius = 0.2f;
        // Resonant Throw (upgrade rank 1): holding a stone charges it.
        float heldFor, chargeK, chargeCrackle;
        bool charged;

        // Gravity Pull
        readonly List<Throwable> pulled = new List<Throwable>();
        float pullGrace;
        public bool Pulling => pulled.Count > 0;

        // Shield
        public bool ShieldUp { get; private set; }
        public Vector3 ShieldCenter { get; private set; }
        /// <summary>A shield rock: ripped from the floor, flown into the palm on an arc, then held in formation.</summary>
        class Shard
        {
            public Transform t; public MeshRenderer r;
            public Vector3 from, ctrl, kick;
            public float delay, flight, k;
            public bool arrived;
        }
        readonly List<Shard> shards = new List<Shard>();
        int charge, arrivedCount;
        float shieldGrace, shieldAge, hitFlash, barrierK;
        bool formed;
        Vector3 shieldNormal = Vector3.forward;
        LineRenderer shieldRing;
        Transform barrier;
        MeshRenderer barrierRend;
        MaterialPropertyBlock barrierMpb;
        AudioSource shieldHum;

        void Start()
        {
            All.Add(this);
            if (hand == Hand.Left) PowerSet.LeftHand = this; else PowerSet.RightHand = this;
            tether = Build.Line("Tether", transform, Palette.Blue, 0.008f);
            tether.positionCount = 8;
            HideTether();
            for (int i = 0; i < strands.Length; i++)
            {
                strands[i] = Build.Line("TetherStrand", transform, Color.Lerp(Palette.Blue, Palette.White, 0.3f) * 0.6f, 0.0035f);
                strands[i].positionCount = 12;
                strands[i].enabled = false;
            }
            aura = Build.Particles("HandAura", transform, Palette.Blue, 0.018f, 0.05f, 0.5f, 25f, 0.05f, true);
            aura.Play();
            shieldRing = Build.Line("ShieldRing", transform, Palette.Yellow, 0.006f);
            shieldRing.positionCount = 32;
            shieldRing.loop = true;
            shieldRing.enabled = false;
            aimRay = AimRay.Create(transform);
            field = HoldField.Create(transform);
        }

        void OnDestroy() => All.Remove(this);

        void Update()
        {
            if (Menu.Blocking) { if (aimRay != null && HandInput.I != null) aimRay.Hide(HandInput.Get(hand)); return; }
            var s = HandInput.Get(hand);
            aimShown = false;
            throwShown = false;
            if (!s.tracked)
            {
                if (held != null) Release(s, false);
                SetTarget(null);
                if (ShieldUp) DropShield(false);
                SetAura(false, Palette.Blue, 0);
                aimRay?.Hide(s);
                return;
            }
            transform.position = s.palm;

            // Thrust: a raised shield is blasted outward (knockback + small damage, more if charged by blocks);
            // otherwise it's a Force Push.
            if (s.thrust && held == null)
            {
                if (pulled.Count > 0) LaunchPulled(s);
                else if (ShieldUp) ShieldBlast(s);
                else if (PowerSet.Push) PowerSet.QueuePush(hand);
            }

            UpdateGravity(s);
            UpdateShield(s);
            if (!ShieldUp && pulled.Count == 0) UpdateTelekinesis(s);
            if (hum != null) hum.volume = Mathf.MoveTowards(hum.volume, held != null || pulled.Count > 0 ? 0.35f : 0f, Time.deltaTime * 2f);

            Color c = ShieldUp ? Palette.Yellow : Palette.Blue;
            float intensity = held != null ? 1f : ShieldUp ? 0.8f : target != null ? 0.6f : 0.25f;
            // Push anticipation: an open palm accelerating forward gathers energy before the thrust releases it.
            if (PowerSet.Push && !ShieldUp && held == null && s.openness > 0.5f)
            {
                float pre = Mathf.Clamp01(Vector3.Dot(s.velocity, HandInput.Head.forward) / Tuning.ThrustSpeed);
                if (pre > 0.3f) { intensity = Mathf.Max(intensity, pre * 1.2f); c = Color.Lerp(c, Palette.White, pre * 0.35f); }
            }
            SetAura(true, c, intensity);
            if (!aimShown) aimRay?.Hide(s);
            if (!throwShown) { throwTarget = null; aimRay?.TickThrow(Vector3.zero, null, 0f); }
        }

        void SetAura(bool on, Color c, float intensity)
        {
            var em = aura.emission;
            em.rateOverTime = on ? 10f + 60f * intensity : 0f;
            var main = aura.main;
            main.startColor = c * (0.5f + intensity);
        }

        // ---------------------------------------------------------------- telekinesis
        void UpdateTelekinesis(HandState s)
        {
            if (!PowerSet.Telekinesis) { SetTarget(null); HideTether(); return; }

            if (held == null)
            {
                SetTarget(FindTarget(s));
                // Aim ray: shown while the hand is free to grab (not a fist, not raising a shield).
                bool showRay = !s.fist && !s.shieldPose && s.shieldHeld < Tuning.ShieldHoldTime * 0.6f;
                aimRay?.Tick(s, showRay ? target : null, showRay);
                aimShown = true;
                if (s.pinchDown && target == null)
                {
                    var caught = Projectile.TryCatch(s.pinchPoint, s.aimDir);
                    if (caught != null) target = caught;
                }
                if (s.pinchDown && target != null) Grab(s, target);
                HideTether();
                return;
            }

            if (held.locked || held == null) { held = null; HideTether(); return; }

            float reach = Vector3.Distance(HandInput.Head.position, s.pinchPoint);
            float dist = Mathf.Clamp(holdDist + (reach - reachAtGrab) * 5f, 0.35f, 7f);
            Vector3 goal = s.aimOrigin + s.aimDir * dist;
            var rb = held.rb;
            // Weight: big stones lag the hand more, and everything trembles a little under the load.
            float heft = Mathf.InverseLerp(0.15f, 0.5f, held.transform.lossyScale.x);
            Vector3 tremor = new Vector3(Mathf.PerlinNoise(Time.time * 17f, 1.3f) - 0.5f, Mathf.PerlinNoise(2.1f, Time.time * 17f) - 0.5f,
                                         Mathf.PerlinNoise(Time.time * 15f, 4.7f) - 0.5f) * (0.008f + chargeK * 0.012f);
            if (!held.anchored) Phys.SetVel(rb, Vector3.ClampMagnitude((goal + tremor - rb.position) * Mathf.Lerp(13f, 7.5f, heft), 18f));
            if (held.twistable)
            {
                // Puzzle pieces follow the hand's rotation (yaw only when constrained).
                Quaternion want = s.palmRot * twistOffset;
                if (s.simulated)
                {
                    float spin = (SimIn.Held(KeyCode.Z) ? -90f : 0f) + (SimIn.Held(KeyCode.X) ? 90f : 0f);
                    want = Quaternion.Euler(0, spin * Time.deltaTime, 0) * rb.rotation;
                }
                if (held.yawOnly) want = Quaternion.Euler(0, want.eulerAngles.y, 0);
                if (!rb.isKinematic) rb.angularVelocity = Vector3.zero;
                rb.MoveRotation(Quaternion.Slerp(rb.rotation, want, Time.deltaTime * held.twistFollow));
            }
            else
            {
                float shiver = Mathf.Sin(Time.time * 37f) * (0.6f + chargeK * 2.4f);
                if (!rb.isKinematic)
                    rb.angularVelocity = Vector3.Lerp(rb.angularVelocity, new Vector3(0.4f + shiver, 0.8f, 0.2f), Time.deltaTime * 2f);
            }

            UpdateCharge(rb.position);
            field.Tick(s.pinchPoint, rb.position, held.anchored ? 0.3f : (goal - rb.position).magnitude / 0.35f, chargeK);
            if (!held.anchored && !held.isKey)
            {
                UpdateThrowTarget(s, rb.position);
                aimRay?.TickThrow(rb.position, throwTarget, throwTargetRadius);
                throwShown = true;
            }
            // With a lock, any release moving forward counts as a throw (a timid flick still flies true).
            bool locked = throwTarget != null && throwTarget.Alive;
            if (s.pinchUp) Release(s, s.IsThrowRelease || (locked && !s.simulated && s.ForwardSpeed > 0.25f));
        }

        bool Chargeable(Throwable t) => Upgrades.ChargedThrow && t != null && !t.anchored && !t.isKey && !t.twistable && !t.dense
                                         && !t.heavy && t.keyId == "";

        /// <summary>Resonant Throw: the held stone gathers charge (the tether whitens and tightens, the stone shivers),
        /// then locks in with a crack and a flash; from then on it crackles until thrown.</summary>
        void UpdateCharge(Vector3 at)
        {
            if (!Chargeable(held)) { chargeK = 0f; return; }
            float dt = Time.deltaTime;
            heldFor += dt;
            chargeK = charged ? 1f : Mathf.Clamp01(heldFor / Upgrades.ChargeTime);
            if (!charged && heldFor >= Upgrades.ChargeTime)
            {
                charged = true;
                held.SetCharged(true);
                Color c = Upgrades.ChargeColor;
                RingPulse.Spawn(at, Quaternion.LookRotation((at - HandInput.Head.position).normalized), 0.05f, 0.45f, c, 0.35f, 0.012f);
                Impact.Sparks(at, Vector3.up, c, 40, 2.6f);
                Feel.Flash(at, c, 2.5f, 2f, 0.18f);
                Sfx.Play(Sound.Charge, at, 0.7f, 1.6f);
                Sfx.Play(Sound.Crack, at, 0.4f, 1.8f);
            }
            if (charged)
            {
                chargeCrackle -= dt;
                if (chargeCrackle <= 0f) { chargeCrackle = Random.Range(0.08f, 0.22f); Impact.Sparks(at, Random.onUnitSphere, Upgrades.ChargeColor, 4, 1.2f); }
            }
            if (hum != null) hum.pitch = 1f + chargeK * 0.35f;
        }

        void ClearCharge(Throwable t)
        {
            if (t != null && charged) t.SetCharged(false);
            charged = false;
            heldFor = chargeK = 0f;
            if (hum != null) hum.pitch = 1f;
        }

        /// <summary>Pick what a throw would hit: near the hand's aim and the gaze, sticky once locked.</summary>
        void UpdateThrowTarget(HandState s, Vector3 from)
        {
            ITarget best = null;
            float bestScore = 20f;
            var head = HandInput.Head;
            for (int i = Targets.All.Count - 1; i >= 0; i--)
            {
                var t = Targets.All[i];
                if (t == null || (t is Object o && o == null) || !t.Alive) continue;
                Vector3 to = t.AimPoint - from;
                float d = to.magnitude;
                if (d < 0.5f || d > 16f) continue;
                float score = Vector3.Angle(s.aimDir, to) * 0.7f + Vector3.Angle(head.forward, t.AimPoint - head.position) * 0.3f;
                if (t == throwTarget) score -= 4f;
                if (score < bestScore) { bestScore = score; best = t; }
            }
            if (best != throwTarget)
            {
                throwTarget = best;
                throwTargetVel = Vector3.zero;
                if (best != null)
                {
                    throwTargetLast = best.AimPoint;
                    var comp = best as Component;
                    var r = comp != null ? comp.GetComponentInChildren<Renderer>() : null;
                    throwTargetRadius = r != null ? Mathf.Clamp(r.bounds.extents.magnitude * 0.6f, 0.12f, 0.7f) : 0.2f;
                }
            }
            else if (best != null && Time.deltaTime > 1e-4f)
            {
                Vector3 p = best.AimPoint;
                throwTargetVel = Vector3.Lerp(throwTargetVel, (p - throwTargetLast) / Time.deltaTime, 0.25f);
                throwTargetLast = p;
            }
        }

        Throwable FindTarget(HandState s)
        {
            Throwable best = null;
            float bestScore = 10f; // degrees
            foreach (var t in Throwable.All)
            {
                if (!t.Grabbable || t.heavy) continue;
                Vector3 to = t.transform.position - s.aimOrigin;
                float d = to.magnitude;
                if (d > 14f) continue;
                if (d < 0.3f) return t;
                float a = Vector3.Angle(s.aimDir, to) + d * 0.15f; // prefer nearer when similar
                if (t == target) a -= 2.5f;                       // sticky: the locked target doesn't flicker away
                if (a < bestScore) { bestScore = a; best = t; }
            }
            return best;
        }

        void SetTarget(Throwable t)
        {
            if (target == t) return;
            if (target != null) target.SetHighlight(false);
            target = t;
            if (target != null) target.SetHighlight(true);
        }

        void Grab(HandState s, Throwable t)
        {
            SetTarget(null);
            charged = false;
            heldFor = chargeK = 0f;
            held = t;
            t.SetHeld(true);
            holdDist = Mathf.Clamp(Vector3.Distance(s.aimOrigin, t.transform.position), 0.5f, 3f);
            reachAtGrab = Vector3.Distance(HandInput.Head.position, s.pinchPoint);
            twistOffset = Quaternion.Inverse(s.palmRot) * t.transform.rotation;
            // Torn loose: dust and grit fall away from where it rested.
            if (!t.anchored && !t.rb.isKinematic)
            {
                Vector3 under = t.transform.position + Vector3.down * t.transform.localScale.y * 0.45f;
                Impact.Dust(under, 0.35f);
                Impact.Debris(under, Vector3.up, 2, 0.4f);
            }
            Sfx.Play(Sound.Grab, t.transform.position, 0.8f);
            Impact.Sparks(t.transform.position, -s.aimDir, Palette.Blue, 16, 1.6f);
            Feel.Flash(t.transform.position, Palette.Blue, 1.2f, 2f, 0.15f);
            field.Begin(t);
            EnsureHum(t.transform);
        }

        void Release(HandState s, bool doThrow)
        {
            var t = held;
            held = null;
            HideTether();
            bool wasCharged = charged;
            if (t == null || t.locked) { charged = false; heldFor = chargeK = 0f; return; }
            if (!doThrow) ClearCharge(t);
            else { charged = false; heldFor = chargeK = 0f; if (hum != null) hum.pitch = 1f; }
            t.SetHeld(false);
            if (t.anchored) return;
            if (doThrow)
            {
                Vector3 p0 = t.transform.position;
                float speed = (t.dense ? 18f : 12f) + s.ForwardSpeed * 4f;
                if (wasCharged)
                {
                    // A charged stone leaves the hand faster and harder, and will burst where it lands.
                    speed *= 1.18f;
                    t.bonusDamage = 1;
                    t.burstRadius = 1.15f;
                    Impact.Sparks(p0, s.aimDir, Upgrades.ChargeColor, 40, 4f);
                    Feel.Flash(p0, Upgrades.ChargeColor, 2.5f, 2f, 0.15f);
                    Sfx.Play(Sound.Fire, p0, 0.5f, 1.5f);
                }
                var aim = throwTarget != null && throwTarget.Alive ? throwTarget : Targets.Best(p0, s.aimDir, 14f);
                if (aim != null)
                {
                    // Ballistic shot that leads a moving target: solve for the launch velocity that arrives at the
                    // target's predicted position under gravity, then let a gentle homing correct the rest.
                    Vector3 aimP = aim.AimPoint;
                    float flight = Mathf.Max(0.08f, Vector3.Distance(p0, aimP) / speed);
                    aimP += (aim == throwTarget ? throwTargetVel : Vector3.zero) * flight;
                    Vector3 g = t.rb.useGravity ? Physics.gravity : Vector3.zero;
                    Phys.SetVel(t.rb, (aimP - p0) / flight - 0.5f * g * flight);
                    t.homing = aim;
                    t.homingUntil = Time.time + 1.3f;
                }
                else Phys.SetVel(t.rb, s.aimDir * speed);
                t.rb.angularVelocity = Random.insideUnitSphere * 12f;
                t.thrownUntil = Time.time + 2f;
                t.ShowTrail(true);
                Sfx.Play(Sound.Whoosh, p0, 0.9f);
                field.Throw(s.pinchPoint, p0, Phys.Vel(t.rb).normalized, wasCharged);
            }
            else
            {
                Phys.SetVel(t.rb, Vector3.ClampMagnitude(s.velocity * 1.5f, 3f));
            }
        }

        public void ForceHold(Throwable t)
        {
            var s = HandInput.Get(hand);
            if (held != null) Release(s, false);
            Grab(s, t);
        }

        public void ReleaseSilently()
        {
            ClearCharge(held);
            if (held != null) held.SetHeld(false);
            held = null;
            HideTether();
        }

        void EnsureHum(Transform t)
        {
            if (hum == null) hum = Sfx.Loop("tk_loop", transform, 0f);
        }

        // ---------------------------------------------------------------- gravity pull
        void UpdateGravity(HandState s)
        {
            if (!PowerSet.Gravity) return;
            if (s.grabAir && held == null && !ShieldUp && pulled.Count == 0)
            {
                foreach (var t in Throwable.All)
                {
                    if (pulled.Count >= 6) break;
                    if (t.held || t.locked || t.isKey || t.rb.isKinematic || t.heavy) continue;
                    Vector3 to = t.transform.position - s.palm;
                    if (to.magnitude > 10f || Vector3.Angle(s.aimDir, to) > 40f) continue;
                    pulled.Add(t);
                }
                foreach (var t in pulled) { t.SetHeld(true); Impact.Sparks(t.transform.position, -s.aimDir, Palette.Blue, 12, 2f); }
                if (pulled.Count > 0) { Sfx.Play(Sound.Pull, s.palm, 1f); EnsureHum(transform); }
            }
            if (pulled.Count == 0) return;
            pulled.RemoveAll(t => t == null || t.locked);
            Vector3 center = s.palm + s.aimDir * 0.75f + Vector3.up * 0.05f;
            for (int i = 0; i < pulled.Count; i++)
            {
                float a = Time.time * 3f + i * Mathf.PI * 2f / pulled.Count;
                Vector3 goal = center + Quaternion.LookRotation(s.aimDir) * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * 0.32f;
                var rb = pulled[i].rb;
                Phys.SetVel(rb, Vector3.ClampMagnitude((goal - rb.position) * 9f, 16f));
            }
            DrawTether(s.palm, center);
            if (s.fist) pullGrace = 0.4f;
            else
            {
                pullGrace -= Time.deltaTime;
                if (pullGrace <= 0) { foreach (var t in pulled) t.SetHeld(false); pulled.Clear(); HideTether(); }
            }
        }

        void LaunchPulled(HandState s)
        {
            int i = 0;
            foreach (var t in pulled)
            {
                t.SetHeld(false);
                Vector3 dir = (s.palmNormal + s.aimDir).normalized;
                var aim = Targets.Best(t.transform.position, dir, 30f);
                if (aim != null) dir = (aim.AimPoint - t.transform.position).normalized;
                dir = Quaternion.Euler(Random.Range(-4f, 4f), Random.Range(-4f, 4f), 0) * dir;
                Phys.SetVel(t.rb, dir * (14f + i * 0.8f));
                t.thrownUntil = Time.time + 2f;
                t.ShowTrail(true);
                i++;
            }
            pulled.Clear();
            HideTether();
            Sfx.Play(Sound.Volley, s.palm, 1f);
            Sfx.Play(Sound.Push, s.palm, 0.6f);
            Feel.Shake(0.006f);
        }

        void DrawTether(Vector3 a, Vector3 b)
        {
            tether.enabled = true;
            tether.startColor = tether.endColor = Palette.Blue * 0.7f;
            tether.widthMultiplier = 0.008f * 1.6f;
            int n = tether.positionCount;
            for (int i = 0; i < n; i++)
            {
                float k = i / (n - 1f);
                Vector3 p = Vector3.Lerp(a, b, k);
                float wob = Mathf.Sin(k * Mathf.PI) * 0.03f;
                p += new Vector3(Mathf.Sin(Time.time * 23f + i * 1.7f), Mathf.Cos(Time.time * 19f + i * 2.3f), 0) * wob;
                tether.SetPosition(i, p);
            }
            // Two thin strands spiral around the main tether, crackling at different rates.
            Vector3 axis = (b - a).normalized;
            Vector3 side = Vector3.Cross(axis, Vector3.up);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(axis, Vector3.right);
            side.Normalize();
            Vector3 up = Vector3.Cross(side, axis);
            for (int s = 0; s < strands.Length; s++)
            {
                var lr = strands[s];
                lr.enabled = true;
                int m = lr.positionCount;
                float ph = Time.time * (11f + s * 5f) + s * 2.1f;
                for (int i = 0; i < m; i++)
                {
                    float k = i / (m - 1f);
                    float env = Mathf.Sin(k * Mathf.PI);
                    float ang = ph + k * (9f + s * 4f);
                    float jitter = Mathf.PerlinNoise(Time.time * 30f + s * 10f, k * 6f) - 0.5f;
                    Vector3 off = (side * Mathf.Cos(ang) + up * Mathf.Sin(ang)) * (0.018f + 0.012f * jitter) * env;
                    lr.SetPosition(i, Vector3.Lerp(a, b, k) + off);
                }
                float flick = 0.55f + 0.45f * Mathf.PerlinNoise(Time.time * 18f, s);
                Color c = Color.Lerp(Palette.Blue, Palette.White, 0.35f) * flick;
                lr.startColor = new Color(c.r, c.g, c.b, 0.2f);
                lr.endColor = new Color(c.r, c.g, c.b, 0.85f * flick);
            }
        }

        void HideTether()
        {
            if (field != null) field.Hide();
            if (tether) tether.enabled = false;
            foreach (var s in strands) if (s) s.enabled = false;
        }

        // ---------------------------------------------------------------- shield
        // Raise: rocks rip out of the floor in front of you and whip into the palm on arcs, each landing with a clack;
        // when the last one locks in, an energy barrier snaps on between them. Blocks ripple the barrier, jolt the
        // rocks and charge it (veins burn hotter, the ring spins faster, the hum climbs). Lower the hand and the rocks
        // lose their power and crumble to the floor. Thrust through a charged shield and the rocks themselves fly.

        static Material ShardMat(int charge)
            => Mats.Stone(Palette.StoneLight, Palette.Yellow * 0.04f, Surface.Cliff, 0.18f, Palette.Yellow * (0.25f + charge * 0.12f), 0f,
                Palette.Yellow * (1.2f + charge * 0.45f));

        void UpdateShield(HandState s)
        {
            float dt = Time.deltaTime;
            bool canRaise = PowerSet.Shield && held == null && pulled.Count == 0 && s.shieldPose;
            if (!ShieldUp && canRaise) RaiseShield(s);
            if (shieldHum != null)
            {
                shieldHum.volume = Mathf.MoveTowards(shieldHum.volume, ShieldUp && formed ? 0.22f + charge * 0.03f : 0f, dt * 3f);
                shieldHum.pitch = 0.55f + charge * 0.06f + hitFlash * 0.12f;
            }
            if (!ShieldUp) return;

            shieldAge += dt;
            hitFlash = Mathf.MoveTowards(hitFlash, 0f, dt * 4f);
            if (s.shieldHold || s.shieldPose) shieldGrace = 0.6f;
            else
            {
                shieldGrace -= dt;
                if (shieldGrace <= 0) { DropShield(false); return; }
            }

            Vector3 n = s.palmNormal.sqrMagnitude > 0.1f ? s.palmNormal : HandInput.Head.forward;
            shieldNormal = Vector3.Slerp(shieldNormal, n, 1f - Mathf.Exp(-dt * 12f)).normalized;
            ShieldCenter = Vector3.Lerp(ShieldCenter, s.palm + shieldNormal * 0.26f, 1f - Mathf.Exp(-dt * 20f));
            Quaternion rot = Quaternion.LookRotation(shieldNormal, Vector3.up);
            float radius = 0.17f + charge * 0.012f;
            float spin = Time.time * (25f + charge * 14f);
            int ring = Mathf.Max(1, shards.Count - 1);
            for (int i = 0; i < shards.Count; i++)
            {
                var sh = shards[i];
                if (sh.t == null) continue;
                Vector3 local = i == 0 ? Vector3.zero : Quaternion.Euler(0, 0, i * (360f / ring) + spin) * new Vector3(radius, 0, 0);
                float strain = 0.004f + charge * 0.003f;
                local += new Vector3(Mathf.PerlinNoise(Time.time * 7f, i) - 0.5f, Mathf.PerlinNoise(i * 3.1f, Time.time * 7f) - 0.5f, 0) * strain * 2f;
                sh.kick = Vector3.Lerp(sh.kick, Vector3.zero, dt * 8f);
                Vector3 goal = ShieldCenter + rot * local + sh.kick;
                if (!sh.arrived)
                {
                    if (shieldAge < sh.delay) continue;
                    sh.k = Mathf.Min(1f, sh.k + dt / sh.flight);
                    float e = sh.k * sh.k;                        // slow tear-free, then whipped into the hand
                    float u = 1f - e;
                    sh.t.position = u * u * sh.from + 2f * u * e * sh.ctrl + e * e * goal;
                    sh.t.Rotate(520f * dt, 300f * dt, 0, Space.Self);
                    if (sh.k >= 1f) Arrive(sh, i);
                }
                else
                {
                    sh.t.position = Vector3.Lerp(sh.t.position, goal, dt * 16f);
                    sh.t.rotation = Quaternion.Slerp(sh.t.rotation, rot * Quaternion.Euler(0, 0, i * 40f + spin * 0.5f), dt * 8f);
                }
            }
            if (!formed && arrivedCount >= shards.Count) Form();

            // Barrier: pops in with an overshoot, breathes, flares on every block.
            barrierK = Mathf.MoveTowards(barrierK, formed ? 1f : 0f, dt * 5f);
            float pop = barrierK < 1f ? Mathf.Sin(barrierK * Mathf.PI * 0.5f) * (1f + 0.25f * Mathf.Sin(barrierK * Mathf.PI)) : 1f;
            float breathe = 1f + 0.035f * Mathf.Sin(Time.time * 6f) + hitFlash * 0.12f;
            barrier.position = ShieldCenter;
            barrier.rotation = rot;
            barrier.localScale = Vector3.one * (radius * 2f + 0.2f) * pop * breathe;
            Color shieldTint = Upgrades.MirrorShield ? Color.Lerp(Palette.Yellow, Palette.White, 0.3f) : Palette.Yellow;
            Color bc = shieldTint * ((0.16f + charge * 0.045f + hitFlash * 0.6f) * barrierK);
            barrierMpb.SetColor("_TintColor", bc);
            barrierRend.SetPropertyBlock(barrierMpb);
            barrierRend.enabled = barrierK > 0.01f;

            for (int i = 0; i < 32; i++)
            {
                float a = i / 32f * Mathf.PI * 2f + spin * Mathf.Deg2Rad * 0.3f;
                shieldRing.SetPosition(i, ShieldCenter + rot * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * (radius + 0.075f) * pop);
            }
            Color rc = shieldTint * ((0.35f + 0.65f * Mathf.Clamp01(charge / 4f) + hitFlash) * barrierK);
            shieldRing.startColor = shieldRing.endColor = rc;
        }

        void Arrive(Shard sh, int i)
        {
            sh.arrived = true;
            arrivedCount++;
            Vector3 p = sh.t.position;
            Sfx.Play(Sound.Hit, p, 0.22f, 1.45f + i * 0.04f);
            Impact.Sparks(p, -shieldNormal, Palette.Yellow, 8, 1.4f);
        }

        void Form()
        {
            formed = true;
            Sfx.Play(Sound.Shield, ShieldCenter, 0.9f);
            Feel.Flash(ShieldCenter + shieldNormal * 0.1f, Palette.Yellow, 2.5f, 2.5f, 0.2f);
            Build.Burst(ShieldCenter, Palette.Yellow, 30, 1.2f, 0.025f);
        }

        void EnsureBarrier()
        {
            if (barrier != null) return;
            var go = Build.Shape("ShieldBarrier", Meshes.QuadMesh, Mats.ShieldDisc, null, Vector3.zero, Vector3.one * 0.1f);
            barrier = go.transform;
            barrierRend = go.GetComponent<MeshRenderer>();
            barrierMpb = new MaterialPropertyBlock();
            barrierRend.enabled = false;
        }

        void RaiseShield(HandState s)
        {
            ShieldUp = true;
            shieldAge = 0;
            bool mirror = Upgrades.MirrorShield;
            charge = mirror ? 2 : 0;   // Mirror Shield: it rises already charged
            arrivedCount = 0;
            formed = false;
            barrierK = 0;
            hitFlash = 0;
            shieldNormal = s.palmNormal.sqrMagnitude > 0.1f ? s.palmNormal : HandInput.Head.forward;
            ShieldCenter = s.palm + shieldNormal * 0.26f;
            shieldRing.enabled = true;
            EnsureBarrier();
            if (shieldHum == null) { shieldHum = Sfx.Loop("tk_loop", transform, 0f); shieldHum.pitch = 0.55f; }

            // Tear the rocks out of the floor in an arc in front of the player.
            Vector3 head = HandInput.Head.position;
            Vector3 fwd = Vec.FlatNorm(shieldNormal);
            float floorY = Arena.Placed ? Arena.Root.position.y : s.palm.y - 1.2f;
            for (int i = 0; i < 9; i++)
            {
                float ang = (i - 4) * 17f + Random.Range(-6f, 6f);
                Vector3 dir = Quaternion.Euler(0, ang, 0) * fwd;
                Vector3 from = new Vector3(head.x, floorY - 0.05f, head.z) + dir * Random.Range(0.9f, 1.9f);
                var go = Build.Shape("ShieldShard", Meshes.Rock(i + 3), ShardMat(charge), null, from,
                    Vector3.one * (i == 0 ? 0.13f : 0.09f), Random.rotation);
                var sh = new Shard
                {
                    t = go.transform, r = go.GetComponent<MeshRenderer>(), from = from,
                    delay = (i * 0.04f + Random.Range(0f, 0.03f)) * (mirror ? 0.6f : 1f),
                    flight = Random.Range(0.28f, 0.4f) * (mirror ? 0.65f : 1f),
                };
                sh.ctrl = Vector3.Lerp(from, ShieldCenter, 0.35f) + Vector3.up * Random.Range(0.5f, 0.9f);
                shards.Add(sh);
                Vector3 ground = new Vector3(from.x, floorY + 0.02f, from.z);
                Impact.Dust(ground, 0.45f);
                Impact.Debris(ground, Vector3.up, 2, 0.45f);
                if (i % 3 == 0) Sfx.Play(Sound.Crack, ground, 0.35f, 0.8f);
            }
            Sfx.Play(Sound.Pull, s.palm, 0.75f, 0.85f);
        }

        void EndShield()
        {
            ShieldUp = false;
            formed = false;
            charge = 0;
            arrivedCount = 0;
            shieldRing.enabled = false;
            if (barrierRend != null) barrierRend.enabled = false;
            barrierK = 0;
        }

        /// <summary>The rocks lose their power: veins go dark, they drop and crumble away.</summary>
        void DropShield(bool silent)
        {
            var spent = Mats.Stone(Palette.Stone, Color.black, Surface.Cliff);
            foreach (var sh in shards)
            {
                if (sh.t == null) continue;
                var go = sh.t.gameObject;
                if (sh.r) sh.r.sharedMaterial = spent;
                var rb = go.AddComponent<Rigidbody>();
                rb.mass = 0.2f;
                go.AddComponent<SphereCollider>();
                Phys.SetVel(rb, Random.insideUnitSphere * 0.6f + Vector3.down * 0.4f);
                rb.angularVelocity = Random.insideUnitSphere * 6f;
                go.AddComponent<ShrinkAndDie>().Begin(2.2f, 0.7f);
            }
            shards.Clear();
            if (!silent && formed)
            {
                Sfx.Play(Sound.Debris, ShieldCenter, 0.5f);
                Build.Burst(ShieldCenter, Palette.Yellow * 0.6f, 25, 0.8f, 0.02f);
            }
            EndShield();
        }

        /// <summary>Called by enemy projectiles. Returns true if this shield caught it.</summary>
        public bool TryBlock(Vector3 p, float radius)
        {
            if (!ShieldUp || arrivedCount < Mathf.Max(1, shards.Count / 2)) return false;
            if (Vector3.Distance(p, ShieldCenter) > 0.3f + radius + charge * 0.012f + (Upgrades.MirrorShield ? 0.08f : 0f)) return false;
            charge = Mathf.Min(charge + 1, 6);
            hitFlash = 1f;
            var mat = ShardMat(charge);
            foreach (var sh in shards)
            {
                sh.kick = -shieldNormal * 0.05f + Random.insideUnitSphere * 0.015f;
                if (sh.r) sh.r.sharedMaterial = mat;
            }
            Vector3 onPlane = p - shieldNormal * Vector3.Dot(p - ShieldCenter, shieldNormal);
            ShieldRipple.Spawn(onPlane, Quaternion.LookRotation(shieldNormal, Vector3.up), 0.26f, Palette.Yellow);
            Impact.Spawn(p, (p - ShieldCenter).normalized, Palette.Yellow, ImpactKind.Shield);
            Sfx.Play(Sound.Thump, p, 0.5f, 1.3f);
            Feel.HitStop(0.05f);
            Feel.Shake(0.006f);
            Projectile.OnBlocked?.Invoke();
            return true;
        }

        /// <summary>
        /// Shooting the shield: the barrier detonates outward in a gold cone. Everything in it is thrown back and takes
        /// small damage (1, rising to 3 as blocked shots charge the shield) while the shield's rocks fly with the blast
        /// as shrapnel. A defensive counter, distinct from throwing rocks (the main damage) and Force Push (control).
        /// </summary>
        void ShieldBlast(HandState s)
        {
            Vector3 c = ShieldCenter;
            Vector3 dir = (shieldNormal * 0.6f + s.aimDir * 0.2f + HandInput.Head.forward * 0.4f).normalized;
            float power = 1f + charge * 0.2f;
            int damage = Mathf.Min(3, 1 + charge / 2);
            float range = 5f + charge * 0.5f;
            float cos = Mathf.Cos(40f * Mathf.Deg2Rad);
            var done = new HashSet<object>();
            bool hit = false;
            foreach (var col in Physics.OverlapSphere(c, range, ~0, QueryTriggerInteraction.Ignore))
            {
                Vector3 to = col.bounds.center - c;
                float dist = to.magnitude;
                if (dist > 0.3f && Vector3.Dot(to / dist, dir) < cos) continue;
                if (col.GetComponentInParent<Cover>() != null) continue;
                float fall = 1f - Mathf.Clamp01(dist / range) * 0.5f;
                var dmg = col.GetComponentInParent<IDamageable>();
                var push = col.GetComponentInParent<IPushable>();
                object key = (object)dmg ?? push;
                if (key != null)
                {
                    if (!done.Add(key)) continue;
                    hit = true;
                    push?.Push(dir * 11f * power * fall, false);       // the throw-back (no damage of its own)
                    dmg?.Damage(damage, col.bounds.center, dir);      // the blast's small bite
                    continue;
                }
                var rb = col.attachedRigidbody;
                if (rb == null || rb.isKinematic || !done.Add(rb)) continue;
                var t = rb.GetComponent<Throwable>();
                if (t != null && (t.held || t.locked)) continue;
                rb.AddForce(dir * 9f * power * fall + Vector3.up * 1.5f, ForceMode.VelocityChange);
            }
            // The rocks go with it.
            foreach (var sh in shards)
            {
                if (sh.t == null) continue;
                var go = sh.t.gameObject;
                var rb = go.AddComponent<Rigidbody>();
                rb.mass = 0.3f;
                go.AddComponent<SphereCollider>();
                Phys.SetVel(rb, (dir + Random.insideUnitSphere * 0.25f).normalized * Random.Range(9f, 13f));
                rb.angularVelocity = Random.insideUnitSphere * 15f;
                go.AddComponent<ShrinkAndDie>().Begin(1.4f, 0.5f);
                var tr = go.AddComponent<TrailRenderer>();
                tr.sharedMaterial = Mats.SoftLine;
                tr.time = 0.18f;
                tr.startWidth = sh.t.localScale.x * 0.8f;
                tr.endWidth = 0f;
                tr.startColor = Palette.Yellow;
                tr.endColor = new Color(Palette.Yellow.r, Palette.Yellow.g, Palette.Yellow.b, 0f);
            }
            shards.Clear();
            PressureCone.Spawn(c, dir, range * 0.8f, Palette.Yellow);
            PushWave.Spawn(c, dir, range * 0.5f, true);
            Build.Burst(c, Palette.Yellow, 60, 3f, 0.03f);
            Impact.Sparks(c, dir, Palette.Yellow, 90 + charge * 20, 7f);
            Feel.Flash(c + dir * 0.3f, Palette.Yellow, 5f + charge, 4f, 0.25f);
            Feel.Shake(0.014f + charge * 0.002f);
            Feel.HitStop(hit ? 0.07f : 0.045f);
            Sfx.Play(Sound.Volley, c, 1f);
            Sfx.Play(Sound.PushHeavy, c, 0.7f, 1.1f);
            if (hit) Sfx.Play(Sound.Thump, c + dir * 2f, 0.8f, 0.8f);
            EndShield();
            PowerSet.OnShardVolley?.Invoke();
        }

        // ---------------------------------------------------------------- force push
        public static void DoPush(Vector3 origin, Vector3 dir, float strength, bool heavy)
        {
            // Shockwave (upgrade rank 2): further, wider, harder, and it wounds what it throws back.
            bool shock = Upgrades.Shockwave;
            float range = (heavy ? 9f : 6f) * (shock ? 1.25f : 1f);
            float cos = Mathf.Cos(((heavy ? 42f : 32f) + (shock ? 6f : 0f)) * Mathf.Deg2Rad);
            if (shock) strength *= 1.3f;
            var done = new HashSet<object>();
            bool hitSomething = false;
            foreach (var c in Physics.OverlapSphere(origin, range, ~0, QueryTriggerInteraction.Ignore))
            {
                Vector3 to = c.bounds.center - origin;
                float dist = to.magnitude;
                if (dist > 0.4f && Vector3.Dot(to / dist, dir) < cos) continue;
                float fall = 1f - Mathf.Clamp01(dist / range) * 0.6f;
                var pushable = c.GetComponentInParent<IPushable>();
                if (pushable != null)
                {
                    if (done.Add(pushable))
                    {
                        pushable.Push(dir * strength * fall, heavy);
                        // Wounds the rank and file; the Mimic and the chamber's guardian only open to their own puzzles.
                        if (shock && (pushable is Creature || pushable is Launcher)) ((IDamageable)pushable).Damage(1, c.bounds.center, dir);
                        hitSomething = true;
                    }
                    continue;
                }
                var rb = c.attachedRigidbody;
                if (rb == null || rb.isKinematic || !done.Add(rb)) continue;
                var t = rb.GetComponent<Throwable>();
                if (t != null && (t.held || t.locked)) continue;
                rb.AddForce(dir * strength * fall * 1.3f + Vector3.up * 1.2f, ForceMode.VelocityChange);
                if (t != null) t.thrownUntil = Time.time + 1f;
                hitSomething = true;
            }
            // Pressure wave you can see: an expanding cone of displaced air, and the floor kicked up ahead.
            PressureCone.Spawn(origin, dir, range * (heavy ? 0.85f : 0.7f), heavy ? Color.Lerp(Palette.Blue, Palette.White, 0.4f) : Palette.Blue);
            if (Arena.Placed)
            {
                Vector3 flat = Vec.FlatNorm(dir);
                Vector3 floor = new Vector3(origin.x, Arena.Root.position.y + 0.03f, origin.z);
                for (int k = 1; k <= (heavy ? 3 : 2); k++)
                {
                    Vector3 p = floor + flat * (0.5f + k * 0.55f);
                    Impact.Dust(p, heavy ? 0.7f : 0.45f);
                    Impact.Debris(p, (flat + Vector3.up).normalized, heavy ? 3 : 2, heavy ? 0.9f : 0.6f);
                }
            }
            if (hitSomething) { Feel.HitStop(heavy ? 0.07f : 0.035f); Sfx.Play(Sound.Thump, origin + dir * 1.5f, 0.6f, 0.8f); }
            PushWave.Spawn(origin, dir, range * 0.55f, heavy);
            if (shock)
            {
                // The shockwave front: a second, white ring racing ahead, and a ring of force across the floor.
                PushWave.Spawn(origin + dir * 0.4f, dir, range * 0.8f, true);
                if (Arena.Placed)
                {
                    Vector3 floorAt = new Vector3(origin.x, Arena.Root.position.y + 0.03f, origin.z) + Vec.FlatNorm(dir) * 0.8f;
                    RingPulse.Spawn(floorAt, Quaternion.Euler(90, 0, 0), 0.2f, range * 0.45f, Color.Lerp(Palette.Blue, Palette.White, 0.5f), 0.5f, 0.025f);
                }
                Sfx.Play(Sound.Rupture, origin + dir, heavy ? 0.6f : 0.4f, 1.2f);
            }
            Impact.Sparks(origin + dir * 0.3f, dir, Palette.Blue, heavy ? 120 : 50, heavy ? 9f : 6f);
            Feel.Flash(origin + dir * 0.5f, Palette.Blue, heavy ? 6f : 3f, heavy ? 6f : 3.5f, 0.3f);
            Sfx.Play(heavy ? Sound.PushHeavy : Sound.Push, origin, 1f);
            Feel.Shake(heavy ? 0.02f : 0.008f);
            if (heavy) Feel.HitStop(0.05f);
            Vortex.Spawn(origin + dir * (heavy ? 1.6f : 1.1f), dir, Palette.Blue, heavy ? 1.1f : 0.6f, heavy ? 0.9f : 0.6f, heavy ? 44 : 20);
            PowerSet.OnPush?.Invoke(heavy);
        }
    }

    /// <summary>Expanding ring that visualises a Force Push.</summary>
    public class PushWave : MonoBehaviour
    {
        LineRenderer lr;
        Vector3 origin, dir;
        float maxR, t;
        bool heavy;

        public static void Spawn(Vector3 origin, Vector3 dir, float maxR, bool heavy)
        {
            var w = new GameObject("PushWave").AddComponent<PushWave>();
            w.origin = origin; w.dir = dir; w.maxR = maxR; w.heavy = heavy;
            w.lr = Build.Line("Ring", w.transform, Palette.Blue, heavy ? 0.04f : 0.025f);
            w.lr.positionCount = 40;
            w.lr.loop = true;
            var ps = Build.Particles("Dust", w.transform, Palette.Blue * 0.8f, 0.03f, heavy ? 6f : 4f, 0.5f, 0, 0.1f, false);
            ps.transform.position = origin;
            ps.transform.rotation = Quaternion.LookRotation(dir);
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = heavy ? 40f : 28f;
            ps.Emit(heavy ? 120 : 60);
        }

        void Update()
        {
            t += Time.deltaTime / 0.35f;
            if (t >= 1f) { Destroy(gameObject); return; }
            float e = 1f - (1f - t) * (1f - t);
            Vector3 c = origin + dir * (e * maxR);
            float r = 0.1f + e * maxR * 0.6f;
            var rot = Quaternion.LookRotation(dir);
            for (int i = 0; i < 40; i++)
            {
                float a = i / 40f * Mathf.PI * 2f;
                lr.SetPosition(i, c + rot * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * r);
            }
            Color col = (heavy ? Palette.White : Palette.Blue) * (1f - t);
            lr.startColor = lr.endColor = col;
        }
    }
}
