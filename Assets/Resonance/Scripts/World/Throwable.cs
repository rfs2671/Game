using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    public interface IDamageable { void Damage(int amount, Vector3 point, Vector3 dir); }
    public interface IPushable { void Push(Vector3 impulse, bool heavy); }
    public interface ITarget { Vector3 AimPoint { get; } bool Alive { get; } }

    /// <summary>Registry used for aim assist on throws and shard volleys.</summary>
    public static class Targets
    {
        public static readonly List<ITarget> All = new List<ITarget>();

        public static ITarget Best(Vector3 origin, Vector3 dir, float maxAngle, float maxDist = 20f)
        {
            ITarget best = null;
            float bestAngle = maxAngle;
            for (int i = All.Count - 1; i >= 0; i--)
            {
                var t = All[i];
                if (t == null || (t is Object o && o == null)) { All.RemoveAt(i); continue; }
                if (!t.Alive) continue;
                Vector3 to = t.AimPoint - origin;
                if (to.magnitude > maxDist) continue;
                float a = Vector3.Angle(dir, to);
                if (a < bestAngle) { bestAngle = a; best = t; }
            }
            return best;
        }
    }

    /// <summary>Anything the player can lift with telekinesis.</summary>
    [RequireComponent(typeof(Rigidbody))]
    public class Throwable : MonoBehaviour
    {
        public static readonly List<Throwable> All = new List<Throwable>();

        public Rigidbody rb;
        public bool held, locked, isKey;
        public bool twistable, yawOnly, heavy, dense;
        /// <summary>How quickly a twistable piece follows the wrist (lower = heavier, it lags and settles).</summary>
        public float twistFollow = 10f;
        /// <summary>anchored: rotates in place when held (puzzle pillars). zeroG: floats after release.
        /// tearable: kinematic until grabbed, then rips free (armour plates).</summary>
        public bool anchored, zeroG, tearable;
        public System.Action<Throwable> OnTorn, OnReleased;
        public System.Func<bool> canGrab;
        public string keyId = "";
        TrailRenderer trail;
        public float thrownUntil;
        /// <summary>Gentle in-flight steering toward the locked throw target (cleared on the first impact).</summary>
        public ITarget homing;
        public float homingUntil;
        public int damage = 2;
        public Vector3 spawnPoint;
        /// <summary>Resonant Throw: a charged stone adds this to its damage and bursts on its first impact.</summary>
        public int bonusDamage;
        public float burstRadius;
        public bool Charged { get; private set; }

        MeshRenderer rend;
        Material normalMat, hiMat, heldMat;
        bool highlighted;
        float lastImpactSfx;

        public static Throwable Create(Vector3 pos, float size, bool key = false, int seed = -1)
        {
            if (seed < 0) seed = Random.Range(0, 1000);
            var mesh = key ? Meshes.Cube : Meshes.RockHi(seed);
            // Keystones: cut blocks whose real cracks burn yellow (no painted-on glyph bars).
            var mat = key ? Mats.Stone(Palette.StoneLight, Palette.Yellow * 0.04f, Surface.Cliff, 0.18f, Palette.Yellow * 0.35f, 0f, Palette.Yellow * 2.2f)
                          : Mats.LiftableRock;
            var go = Build.Shape(key ? "Keystone" : "Rock", mesh, mat, null, pos,
                key ? new Vector3(size * 1.4f, size, size) : Vector3.one * size, Random.rotation, key);
            if (!key)
            {
                // Convex hull of the scanned rock: rolls and settles like a rock, not a box.
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = mesh;
                mc.convex = true;
            }
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = Mathf.Max(0.5f, size * 10f);
            Phys.SetDrag(rb, 0.15f);
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            var t = go.AddComponent<Throwable>();
            t.rb = rb;
            t.isKey = key;
            t.spawnPoint = pos;
            // Thrown objects are the main way to hurt things: big rocks hit harder.
            t.damage = size >= 0.3f ? 3 : 2;
            if (key) go.transform.rotation = Quaternion.identity;
            return t;
        }

        /// <summary>Compression result: a small, white-hot, very heavy projectile that punches through armour.</summary>
        public static Throwable CreateDense(Vector3 pos)
        {
            var t = Create(pos, 0.12f, false, 3);
            var r = t.GetComponent<MeshRenderer>();
            t.dense = true;
            t.damage = 5;
            t.rb.mass = 6f;
            r.sharedMaterial = Mats.Lit(new Color(1f, 0.7f, 0.4f), new Color(1f, 0.45f, 0.15f) * 2.5f);
            var glow = Build.Particles("DenseGlow", t.transform, new Color(1f, 0.5f, 0.2f), 0.03f, 0.05f, 0.4f, 40f, 0.05f, true);
            glow.Play();
            return t;
        }

        public void ShowTrail(bool on)
        {
            if (trail == null)
            {
                trail = gameObject.AddComponent<TrailRenderer>();
                trail.sharedMaterial = Mats.Additive(Color.white);
                Color c = dense ? new Color(1f, 0.5f, 0.2f) : Palette.Blue;
                trail.startColor = c * 0.8f; trail.endColor = new Color(c.r, c.g, c.b, 0f);
                trail.time = 0.22f;
                trail.startWidth = transform.localScale.x * 0.6f; trail.endWidth = 0f;
            }
            trail.emitting = on;
        }

        void Awake()
        {
            rend = GetComponent<MeshRenderer>();
            if (rb == null) rb = GetComponent<Rigidbody>();
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        bool StoneLook => normalMat != null && Mats.StoneShader != null && normalMat.shader == Mats.StoneShader;

        void Start()
        {
            normalMat = rend.sharedMaterial;
            // Scanned-stone objects keep their texture and gain an energy rim; other liftables (cores, plugs) glow.
            hiMat = StoneLook ? Mats.LiftableAimed : Mats.Lit(Palette.StoneLight, Palette.Blue * 0.9f);
            heldMat = StoneLook ? Mats.LiftableHeld : Mats.Lit(Palette.StoneLight, Palette.Blue * 1.6f);
        }

        public void SetHighlight(bool on)
        {
            if (on == highlighted || held) return;
            highlighted = on;
            rend.sharedMaterial = on ? hiMat : normalMat;
        }

        /// <summary>Charged look: the cracks burn white-hot (Resonant Throw). Cleared by its burst or a drop.</summary>
        public void SetCharged(bool on)
        {
            if (Charged == on) return;
            Charged = on;
            if (rend == null) return;
            rend.sharedMaterial = on ? Mats.LiftableCharged : held ? heldMat : normalMat;
            if (!on) { bonusDamage = 0; burstRadius = 0f; }
        }

        public void SetHeld(bool on)
        {
            if (on && tearable && rb.isKinematic)
            {
                tearable = false;
                rb.isKinematic = false;
                transform.SetParent(null, true);
                Impact.Spawn(transform.position, Vector3.up, Palette.Yellow, ImpactKind.Stone, 1f);
                OnTorn?.Invoke(this);
            }
            held = on;
            highlighted = false;
            rend.sharedMaterial = Charged ? Mats.LiftableCharged : on ? heldMat : normalMat;
            if (!anchored)
            {
                rb.useGravity = !on && !zeroG;
                Phys.SetDrag(rb, on ? 2f : zeroG ? 3f : 0.15f);
            }
            if (!on) OnReleased?.Invoke(this);
        }

        public bool Grabbable => !held && !locked && (!rb.isKinematic || anchored || tearable) && (canGrab == null || canGrab());

        /// <summary>Custom-shaped liftable object (energy cores, plugs, machine parts).</summary>
        public static Throwable CreateWith(string name, Mesh mesh, Material mat, Vector3 pos, Vector3 scale, Quaternion rot)
        {
            var go = Build.Shape(name, mesh, mat, null, pos, scale, rot, true);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 1f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            var t = go.AddComponent<Throwable>();
            t.rb = rb; t.spawnPoint = pos; t.damage = 1;
            return t;
        }

        public void Lock(Vector3 pos, Quaternion rot)
        {
            locked = true;
            if (held) SetHeld(false);
            rb.isKinematic = true;
            transform.SetPositionAndRotation(pos, rot);
            rend.sharedMaterial = StoneLook ? Mats.LiftableLocked : Mats.Lit(Palette.StoneLight, Palette.Yellow * 0.8f);
        }

        void FixedUpdate()
        {
            if (homing == null || held || rb.isKinematic) return;
            if (Time.time > homingUntil || !homing.Alive || (homing is Object o && o == null)) { homing = null; return; }
            Vector3 v = Phys.Vel(rb);
            float speed = v.magnitude;
            if (speed < 2f) return;
            Vector3 want = (homing.AimPoint - rb.position).normalized * speed;
            Phys.SetVel(rb, Vector3.RotateTowards(v, want, 3.2f * Time.fixedDeltaTime, 0f));
        }

        void OnCollisionEnter(Collision c)
        {
            homing = null;
            float v = c.relativeVelocity.magnitude;
            Vector3 p = c.contactCount > 0 ? c.GetContact(0).point : transform.position;
            Vector3 n = c.contactCount > 0 ? c.GetContact(0).normal : Vector3.up;
            bool thrown = Time.time < thrownUntil;
            if (v > 3f && Time.time - lastImpactSfx > 0.15f)
            {
                lastImpactSfx = Time.time;
                if (thrown && v > 7f) Impact.Spawn(p, n, Palette.Blue * 0.8f, ImpactKind.Stone, Mathf.Clamp(v / 14f, 0.4f, 1.2f));
                else Sfx.Play(Sound.Hit, p, Mathf.Clamp01(v / 12f) * 0.7f);
            }
            if (!thrown || v < 2.5f) return;
            if (trail) trail.emitting = false;
            var d = c.collider.GetComponentInParent<IDamageable>();
            bool hitTarget = d != null && !(d is Object o && o == this);
            if (hitTarget)
            {
                thrownUntil = 0;
                d.Damage(damage + bonusDamage, p, Phys.Vel(rb).normalized);
                Impact.Spawn(p, n, dense ? new Color(1f, 0.55f, 0.2f) : Palette.Yellow, ImpactKind.Heavy, dense ? 1.5f : 1f);
            }
            if (burstRadius > 0f) Burst(p, n, hitTarget ? d : null);
            if (hitTarget && dense) Destroy(gameObject, 0.05f);
        }

        /// <summary>A charged stone's impact: a white-hot shock that throws back and wounds everything close by
        /// (the stone's direct target already took the full hit).</summary>
        void Burst(Vector3 p, Vector3 n, IDamageable direct)
        {
            float r = burstRadius;
            SetCharged(false);
            Color c = Upgrades.ChargeColor;
            var done = new HashSet<object>();
            if (direct != null) done.Add(direct);
            foreach (var col in Physics.OverlapSphere(p, r, ~0, QueryTriggerInteraction.Ignore))
            {
                if (col.attachedRigidbody == rb) continue;
                var dmg = col.GetComponentInParent<IDamageable>();
                var push = col.GetComponentInParent<IPushable>();
                object key = (object)dmg ?? push;
                if (key == null || !done.Add(key) || (dmg is Object od && od == this) || dmg is UnstableMachine) continue;   // never the generator you defend
                if (dmg is Mimic || dmg is Formation) dmg = null;   // the bosses only open to their own weak points: shove them, no chip
                Vector3 away = Vec.FlatNorm(col.bounds.center - p);
                if (away.sqrMagnitude < 0.01f) away = Vec.FlatNorm(-n);
                push?.Push(away * 5f, false);
                dmg?.Damage(1, col.bounds.center, away);
            }
            Quaternion face = Quaternion.LookRotation(n.sqrMagnitude > 0.01f ? n : Vector3.up);
            RingPulse.Spawn(p + n * 0.02f, face, 0.05f, r * 1.1f, c, 0.4f, 0.02f);
            RingPulse.Spawn(p + n * 0.02f, face, 0.02f, r * 0.7f, Palette.White, 0.25f, 0.012f);
            Impact.Spawn(p, n, c, ImpactKind.Energy, 1.3f);
            Impact.Sparks(p, n, c, 60, 4.5f);
            Feel.Flash(p, c, 4f, 3.5f, 0.25f);
            Feel.Shake(0.008f);
            Feel.HitStop(0.04f);
            Sfx.Play(Sound.PushHeavy, p, 0.55f, 1.4f);
            Sfx.Play(Sound.Crack, p, 0.7f, 1.2f);
        }

        void Update()
        {
            if (Charged && !held && Time.time > thrownUntil + 0.5f) SetCharged(false);   // thrown and spent without a burst
            if (Arena.Placed && !rb.isKinematic && transform.position.y < Arena.Root.position.y - 4f)
            {
                // Fell out of the world: put it back where it started.
                rb.isKinematic = false;
                Phys.SetVel(rb, Vector3.zero);
                transform.position = spawnPoint + Vector3.up * 0.5f;
            }
        }
    }

    /// <summary>Boulder too heavy to lift. Compression cracks it into liftable pieces.</summary>
    public class HeavyRock : MonoBehaviour, ICompressible
    {
        public System.Action OnCrushed;
        public Vector3 Point => transform.position;
        public bool CanCompress => PowerSet.Compress;
        void OnEnable() => Compressibles.All.Add(this);
        void OnDisable() => Compressibles.All.Remove(this);

        public static HeavyRock Create(Vector3 pos, float size)
        {
            // Too heavy to lift: its cracks glow yellow, the sign that Compression can split it.
            var go = Build.Shape("HeavyRock", Meshes.RockHi(Random.Range(0, 30)),
                Mats.Stone(Palette.Stone, Palette.Yellow * 0.03f, Surface.Cliff, 0.18f, Palette.Yellow * 0.18f, 0.3f, Palette.Yellow * 1.8f), null, pos,
                Vector3.one * size, Random.rotation, true);
            var rb = go.AddComponent<Rigidbody>(); rb.isKinematic = true;
            return go.AddComponent<HeavyRock>();
        }

        public void Compress()
        {
            float s = transform.localScale.x;
            for (int i = 0; i < 4; i++)
                Throwable.Create(transform.position + Random.insideUnitSphere * s * 0.3f, s * 0.35f);
            Impact.Spawn(transform.position, Vector3.up, Palette.Yellow, ImpactKind.Heavy, 1.3f);
            OnCrushed?.Invoke();
            Destroy(gameObject);
        }
    }

    /// <summary>Floating crystal for throw practice.</summary>
    public class Crystal : MonoBehaviour, IDamageable, ITarget
    {
        public System.Action<Crystal> OnBroken;
        public bool Alive { get; private set; } = true;
        public Vector3 AimPoint => transform.position;
        Vector3 home;
        float phase;

        /// <summary>
        /// A cluster of faceted crystal shards growing out of a scrap of rock, lit from inside: a point light, a lens
        /// flare at the heart and a few drifting motes. Returns the cluster root. Used for targets and the mineral.
        /// </summary>
        public static Transform Cluster(Transform parent, Vector3 localPos, float size, Color glow, int seed)
        {
            var root = new GameObject("CrystalCluster").transform;
            root.SetParent(parent, false);
            root.localPosition = localPos;
            var rnd = new System.Random(seed * 31 + 7);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            var crystal = Mats.Lit(Color.Lerp(glow, Palette.White, 0.55f), glow * 1.1f, 0.92f);
            var hot = Mats.Lit(Palette.White, Color.Lerp(glow, Palette.White, 0.4f) * 1.8f, 0.95f);
            Build.Shape("Base", Meshes.Rock(seed), Mats.Stone(Palette.Stone, glow * 0.02f, Surface.Cliff, 0.18f, glow * 0.25f, 0f, glow * 1.6f),
                root, new Vector3(0, -0.35f, 0) * size, new Vector3(0.6f, 0.35f, 0.6f) * size, Quaternion.Euler(0, R(0, 360), 0));
            int n = 5 + rnd.Next(3);
            for (int i = 0; i < n; i++)
            {
                float len = (i == 0 ? 1f : R(0.45f, 0.8f)) * size;
                var tilt = i == 0 ? Quaternion.Euler(R(-6, 6), R(0, 360), R(-6, 6)) : Quaternion.Euler(R(-45f, 45f), R(0, 360), R(-45f, 45f));
                Build.Shape("Shard", Meshes.CrystalShard(seed + i), i == 0 ? hot : crystal, root,
                    new Vector3(R(-0.06f, 0.06f), -0.3f, R(-0.06f, 0.06f)) * size, new Vector3(len * 1.1f, len, len * 1.1f), tilt);
            }
            var l = root.gameObject.AddComponent<Light>();
            l.type = LightType.Point; l.color = glow; l.range = 1.3f * size + 0.6f; l.intensity = 1.4f; l.shadows = LightShadows.None;
            Fixtures.Flare("Heart", root, new Vector3(0, 0.05f, 0) * size, glow * 0.8f, 0.45f * size + 0.1f);
            var motes = Build.Particles("Motes", root, Color.Lerp(glow, Palette.White, 0.3f), 0.008f, 0.03f, 1.6f, 10f, 0.15f * size + 0.05f, true);
            motes.Play();
            return root;
        }

        public static Crystal Create(Vector3 pos)
        {
            var go = new GameObject("Crystal");
            go.transform.position = pos;
            Cluster(go.transform, Vector3.zero, 0.32f, Palette.Blue, Random.Range(0, 1000));
            var col = go.AddComponent<SphereCollider>();
            col.radius = 0.22f;
            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            var c = go.AddComponent<Crystal>();
            c.home = pos;
            c.phase = Random.value * 6f;
            Targets.All.Add(c);
            return c;
        }

        void Update()
        {
            transform.position = home + Vector3.up * Mathf.Sin(Time.time * 1.4f + phase) * 0.06f;
            transform.Rotate(0, 40f * Time.deltaTime, 0);
        }

        public void Damage(int amount, Vector3 point, Vector3 dir)
        {
            if (!Alive) return;
            Alive = false;
            Impact.Spawn(transform.position, -dir, Palette.Blue, ImpactKind.Energy, 1.2f);
            Sfx.Play(Sound.Chime, transform.position, 0.8f);
            Sfx.Play(Sound.Crack, transform.position, 0.7f, 1.4f);
            Feel.HitStop(0.05f);
            // Shatter: every shard flies off with real physics, the light dies, the pieces fade.
            foreach (var r in GetComponentsInChildren<MeshRenderer>())
            {
                if (r.GetComponent<Billboard>() != null) continue;
                var t = r.transform;
                t.SetParent(null, true);
                var rb = t.gameObject.AddComponent<Rigidbody>();
                rb.mass = 0.1f;
                t.gameObject.AddComponent<BoxCollider>();
                Phys.SetVel(rb, ((t.position - transform.position).normalized + dir * 0.8f + Vector3.up * 0.4f) * Random.Range(2f, 4.5f));
                rb.angularVelocity = Random.insideUnitSphere * 14f;
                t.gameObject.AddComponent<ShrinkAndDie>().Begin(Random.Range(0.8f, 1.6f), 0.5f);
            }
            OnBroken?.Invoke(this);
            Targets.All.Remove(this);
            Destroy(gameObject);
        }
    }

    /// <summary>Glowing mineral the player reaches out and touches. It brightens as a hand approaches so the player
    /// can feel the distance, and the touch counts from any fingertip, the pinch point or the palm.</summary>
    public class Touchable : MonoBehaviour
    {
        public System.Action OnTouched;
        public ParticleSystem glow;
        public Light glowLight;
        /// <summary>Touch radius around the object's centre (m). Generous: hand tracking at arm's length wobbles.</summary>
        public float radius = 0.15f;
        public bool Touched => done;
        bool done;
        float near;

        void Update()
        {
            if (done || HandInput.I == null || Menu.Blocking) return;
            Vector3 p = transform.position;
            float closest = 9f;
            foreach (var h in new[] { HandInput.Left, HandInput.Right })
            {
                if (!h.tracked) continue;
                float d = Mathf.Min(Mathf.Min(Vector3.Distance(h.indexTip, p), Vector3.Distance(h.thumbTip, p)),
                    Mathf.Min(Vector3.Distance(h.pinchPoint, p), Vector3.Distance(h.palm, p)));
                closest = Mathf.Min(closest, d);
            }
            near = Mathf.MoveTowards(near, Mathf.Clamp01(1f - (closest - radius) / 0.45f), Time.deltaTime * 4f);
            if (glowLight) glowLight.intensity = 0.6f + near * 2.4f;
            if (glow) { var em = glow.emission; em.rateOverTime = 20f + near * 60f; }

            foreach (var h in new[] { HandInput.Left, HandInput.Right })
            {
                if (!h.tracked) continue;
                bool touch = Vector3.Distance(h.indexTip, p) < radius || Vector3.Distance(h.thumbTip, p) < radius
                             || Vector3.Distance(h.pinchPoint, p) < radius || Vector3.Distance(h.palm, p) < radius;
                if (h.simulated && h.pinchDown && Vector3.Angle(h.aimDir, p - h.aimOrigin) < 6f
                    && Vector3.Distance(h.aimOrigin, p) < 1.6f) touch = true;
                if (touch)
                {
                    done = true;
                    Build.Burst(p, Palette.Blue, 80, 2.5f, 0.05f);
                    Sfx.Play(Sound.Chime, p, 1f);
                    OnTouched?.Invoke();
                    return;
                }
            }
        }
    }
}
