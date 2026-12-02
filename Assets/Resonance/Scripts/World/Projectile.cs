using UnityEngine;
using UnityEngine.Rendering;

namespace Resonance
{
    /// <summary>Manually stepped projectile. Enemy shots are caught by Rock Shields and hurt the player's head;
    /// player shards damage anything implementing IDamageable.
    ///
    /// Enemy shots read as danger from across the room: a dark rock whose cracks burn white-hot, a fierce core flare,
    /// a soft halo (fake bloom), a star glint that twinkles faster as the shot closes in, a burning trail, drifting
    /// embers and a little light of its own; a low burning hum rises in pitch and level on approach and a whoosh fires
    /// just before it arrives. Player shards are bright, white-cored tracers with a long streak.
    /// On impact or catch the trails and embers are released into the world and fade out instead of vanishing.</summary>
    public class Projectile : MonoBehaviour
    {
        public static System.Action OnBlocked;
        public static readonly System.Collections.Generic.List<Projectile> All = new System.Collections.Generic.List<Projectile>();
        public bool catchable;
        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        /// <summary>Pinch an incoming rock out of the air: it becomes a throwable you can send back.</summary>
        public static Throwable TryCatch(Vector3 pinch, Vector3 aim)
        {
            foreach (var p in All)
            {
                if (p == null || p.fromPlayer || !p.catchable || p.dead) continue;
                Vector3 to = p.transform.position - pinch;
                if (to.magnitude > 2.2f || Vector3.Angle(aim, to) > 30f) continue;
                var t = Throwable.Create(p.transform.position, p.radius * 2.6f);
                Impact.Sparks(p.transform.position, -to.normalized, Palette.Blue, 40, 3f);
                Sfx.Play(Sound.Grab, p.transform.position, 1f, 0.8f);
                Feel.HitStop(0.05f);
                p.Kill(false);
                return t;
            }
            return null;
        }

        public bool fromPlayer;
        public float radius = 0.07f, gravity;
        public int damage = 1;
        public ITarget homing;
        public Transform owner;
        Vector3 vel;
        float life = 7f, age, seed;
        bool dead, whooshed;
        Color glow, hot;
        Transform rock, halo, core, glint;
        MeshRenderer glintR;
        TrailRenderer trail, trailCore;
        ParticleSystem embers;
        Light lamp;
        AudioSource hum;
        MaterialPropertyBlock mpb;
        Vector3 rockScale;
        static Transform cam;

        public static Projectile Spawn(Vector3 pos, Vector3 dir, float speed, bool fromPlayer, Color glow, float size,
            Transform owner = null, float gravity = 0f)
        {
            var go = new GameObject(fromPlayer ? "Shard" : "EnemyShot");
            go.transform.position = pos;
            var p = go.AddComponent<Projectile>();
            p.fromPlayer = fromPlayer;
            p.vel = dir.normalized * speed;
            p.radius = size;
            p.owner = owner;
            p.gravity = gravity;
            p.Construct(glow, size);
            return p;
        }

        void Construct(Color g, float size)
        {
            glow = g;
            seed = Random.value * 100f;
            mpb = new MaterialPropertyBlock();
            var t = transform;
            rockScale = Vector3.one * size * 2f;
            if (!fromPlayer)
            {
                hot = Color.Lerp(g, new Color(1f, 0.93f, 0.72f), 0.55f);
                // Dark stone with white-hot cracks and a breathing rim: a rock burning from inside.
                var mat = Mats.Stone(new Color(0.16f, 0.13f, 0.12f), g * 0.25f, Surface.Cliff, 0.18f, hot * 1.1f, 0.85f, hot * 2.6f);
                rock = Build.Shape("Rock", Meshes.Rock(Random.Range(0, 12)), mat, t, Vector3.zero, rockScale, Random.rotation).transform;
                halo = Quad("Halo", Mats.Soft(g * 0.5f), size * 9f);
                core = Quad("Core", Mats.Flare(hot), size * 7f);
                glint = Quad("Glint", Mats.Flare(Color.Lerp(hot, Color.white, 0.5f)), size * 10f);
                trail = Trail("Trail", 0.34f, size * 2.3f, hot, g, 0.9f);
                trailCore = Trail("TrailCore", 0.12f, size * 0.9f, Color.white, hot, 1f);
                embers = Embers(size);
                lamp = gameObject.AddComponent<Light>();
                lamp.type = LightType.Point;
                lamp.color = g;
                lamp.range = 1.6f;
                lamp.intensity = 1.2f;
                lamp.shadows = LightShadows.None;
                lamp.renderMode = LightRenderMode.ForceVertex;   // never steals the scene's pixel light
                hum = Sfx.Loop("tk_loop", t, 0f);
                if (hum != null)
                {
                    hum.pitch = 0.5f;
                    hum.spatialBlend = 1f;
                    hum.minDistance = 0.5f;
                    hum.maxDistance = 14f;
                    hum.rolloffMode = AudioRolloffMode.Logarithmic;
                }
            }
            else
            {
                hot = Color.Lerp(g, Color.white, 0.6f);
                var mat = Mats.Stone(Palette.StoneLight, g * 0.45f, Surface.Rock, 0.18f, hot * 1.6f, 0f, hot * 2.4f);
                rock = Build.Shape("Rock", Meshes.Rock(Random.Range(0, 12)), mat, t, Vector3.zero, rockScale, Random.rotation).transform;
                core = Quad("Core", Mats.Flare(hot), size * 8f);
                glint = Quad("Glint", Mats.Flare(Color.white), size * 6f);
                trail = Trail("Streak", 0.075f, size * 2.6f, Color.white, g, 1f);
                trailCore = Trail("StreakGlow", 0.05f, size * 7f, g * 0.6f, g * 0.2f, 0.45f);
            }
            glintR = glint.GetComponent<MeshRenderer>();
        }

        Transform Quad(string name, Material m, float size)
            => Build.Shape(name, Meshes.QuadMesh, m, transform, Vector3.zero, Vector3.one * size).transform;

        TrailRenderer Trail(string name, float time, float width, Color head, Color tail, float alpha)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var tr = go.AddComponent<TrailRenderer>();
            tr.sharedMaterial = Mats.SoftLine;
            tr.time = time;
            tr.minVertexDistance = 0.025f;
            tr.widthMultiplier = width;
            tr.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.2f, 0.75f), new Keyframe(1f, 0f));
            var gr = new Gradient();
            gr.SetKeys(
                new[] { new GradientColorKey(head, 0f), new GradientColorKey(tail, 0.35f), new GradientColorKey(tail * 0.6f, 1f) },
                new[] { new GradientAlphaKey(alpha, 0f), new GradientAlphaKey(alpha * 0.6f, 0.35f), new GradientAlphaKey(0f, 1f) });
            tr.colorGradient = gr;
            tr.textureMode = LineTextureMode.Stretch;
            tr.numCapVertices = 2;
            tr.shadowCastingMode = ShadowCastingMode.Off;
            tr.receiveShadows = false;
            return tr;
        }

        ParticleSystem Embers(float size)
        {
            var ps = Build.Particles("Embers", transform, Color.white, 0.02f, 0.2f, 0.55f, 0f, size * 0.6f, true);
            var main = ps.main;
            main.startSize = new ParticleSystem.MinMaxCurve(0.008f, 0.026f);
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.75f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.35f);
            main.gravityModifier = -0.04f;
            main.maxParticles = 80;
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.rateOverDistance = 22f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var gr = new Gradient();
            gr.SetKeys(
                new[] { new GradientColorKey(hot, 0f), new GradientColorKey(glow, 0.35f), new GradientColorKey(glow * 0.5f, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.8f, 0.4f), new GradientAlphaKey(0f, 1f) });
            col.color = gr;
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.25f;
            noise.frequency = 1.5f;
            noise.quality = ParticleSystemNoiseQuality.Low;
            ps.Play();
            return ps;
        }

        /// <summary>
        /// Mirror Shield: the blocked shot turns gold and flies back at whoever fired it (or the nearest enemy in
        /// front of you), faster than it came and hitting harder. Returns false when there is nobody to send it to.
        /// </summary>
        bool Reflect(Vector3 at)
        {
            ITarget back = owner != null ? owner.GetComponentInParent<ITarget>() : null;
            if (back == null || !back.Alive || (back is Object o && o == null))
                back = Targets.Best(at, HandInput.Head != null ? HandInput.Head.forward : -vel.normalized, 25f);
            if (back == null) return false;
            fromPlayer = true;
            owner = null;
            homing = back;
            catchable = false;
            gravity = 0f;
            damage = 2;
            life = 3.5f;
            transform.position = at;
            vel = (back.AimPoint - at).normalized * Mathf.Max(9f, vel.magnitude * 1.6f);
            Color gold = Palette.Yellow;
            hot = Color.Lerp(gold, Color.white, 0.5f);
            glow = gold;
            if (lamp != null) lamp.color = gold;
            foreach (var tr in new[] { trail, trailCore })
            {
                if (tr == null) continue;
                tr.Clear();
                tr.startColor = tr == trailCore ? Color.white : hot;
                tr.endColor = new Color(gold.r, gold.g, gold.b, 0f);
            }
            Impact.Sparks(at, vel.normalized, gold, 34, 3.5f);
            Feel.Flash(at, gold, 2.5f, 2f, 0.15f);
            Sfx.Play(Sound.Whoosh, at, 0.8f, 1.35f);
            return true;
        }

        /// <summary>Release trails and embers into the world (they fade out on their own), then remove the shot.</summary>
        void Kill(bool fizzle)
        {
            if (dead) return;
            dead = true;
            Release(trail);
            Release(trailCore);
            if (embers != null)
            {
                embers.transform.SetParent(null, true);
                var em = embers.emission;
                em.enabled = false;
                Destroy(embers.gameObject, 0.9f);
            }
            if (fizzle) Build.Burst(transform.position, glow, fromPlayer ? 6 : 14, 0.6f, 0.02f);
            Destroy(gameObject);
        }

        static void Release(TrailRenderer t)
        {
            if (t == null) return;
            t.transform.SetParent(null, true);
            t.emitting = false;
            Destroy(t.gameObject, t.time + 0.05f);
        }

        void Update()
        {
            if (dead) return;
            float dt = Time.deltaTime;
            age += dt;
            life -= dt;
            if (life < 0) { Kill(true); return; }

            if (homing != null && homing.Alive && fromPlayer)
            {
                Vector3 want = (homing.AimPoint - transform.position).normalized * vel.magnitude;
                vel = Vector3.RotateTowards(vel, want, 3f * dt, 0);
            }
            vel += Vector3.down * gravity * dt;
            Vector3 step = vel * dt;
            Vector3 pos = transform.position;

            if (!fromPlayer)
            {
                for (int k = 1; k <= 3; k++)
                {
                    Vector3 p = pos + step * (k / 3f);
                    foreach (var h in HandPowers.All)
                        if (h.TryBlock(p, radius))
                        {
                            if (Upgrades.MirrorShield && Reflect(p)) return;
                            Kill(false);
                            return;
                        }
                    if (Vector3.Distance(p, HandInput.Head.position) < 0.2f + radius)
                    {
                        Player.I.Damage(damage, p);
                        Kill(false);
                        return;
                    }
                }
            }

            if (Physics.SphereCast(pos, radius, step.normalized, out RaycastHit hit, step.magnitude, ~0, QueryTriggerInteraction.Ignore))
            {
                if (owner == null || !hit.collider.transform.IsChildOf(owner))
                {
                    if (fromPlayer)
                    {
                        var d = hit.collider.GetComponentInParent<IDamageable>();
                        d?.Damage(damage, hit.point, vel.normalized);
                    }
                    else
                    {
                        // Enemy shots chip destructible cover; player shots never do.
                        var cover = hit.collider.GetComponentInParent<Cover>();
                        if (cover != null) cover.Hit(damage, hit.point, vel.normalized);
                    }
                    Impact.Spawn(hit.point, hit.normal, fromPlayer ? Palette.Yellow : Palette.Red, fromPlayer ? ImpactKind.Stone : ImpactKind.Energy, 0.8f);
                    Kill(false);
                    return;
                }
            }
            transform.position = pos + step;
            if (rock != null) rock.Rotate(400f * dt, 250f * dt, 0);
            // Missed shots burn out over their last moments instead of blinking away.
            float fade = Mathf.Clamp01(life / 0.35f);
            if (fade < 1f && rock != null) rock.localScale = rockScale * fade;
        }

        void LateUpdate()
        {
            if (dead) return;
            if (cam == null)
            {
                if (HandInput.I != null && HandInput.Head != null) cam = HandInput.Head;
                else { var c = Camera.main; if (c == null) return; cam = c.transform; }
            }
            Vector3 toCam = cam.position - transform.position;
            float dist = toCam.magnitude;
            Quaternion face = Quaternion.LookRotation(-toCam, cam.up);
            float fade = Mathf.Clamp01(life / 0.35f) * Mathf.Clamp01(age / 0.05f + 0.3f);
            float flick = 0.85f + 0.3f * Mathf.PerlinNoise(seed, age * 9f);

            if (!fromPlayer)
            {
                float close = 1f - Mathf.Clamp01((dist - 0.6f) / 5f);
                // Warning glint: sharp periodic twinkles, faster as the shot closes in; a big one as it leaves the muzzle.
                float freq = Mathf.Lerp(2.2f, 6f, close);
                float tw = Mathf.Pow(0.5f + 0.5f * Mathf.Sin(age * freq * Mathf.PI * 2f + seed), 12f);
                float launch = Mathf.Clamp01(1f - age / 0.2f);
                float g = Mathf.Max(tw, launch * 1.5f);
                glint.SetPositionAndRotation(transform.position, face * Quaternion.Euler(0f, 0f, 45f + age * 40f));
                glint.localScale = Vector3.one * radius * (5f + 11f * g) * fade;
                mpb.SetColor("_TintColor", Color.Lerp(hot, Color.white, 0.5f) * (0.2f + 0.6f * g) * 0.5f);
                glintR.SetPropertyBlock(mpb);
                core.SetPositionAndRotation(transform.position, face);
                core.localScale = Vector3.one * radius * (6.5f + 1.5f * flick + 2f * close) * fade;
                halo.SetPositionAndRotation(transform.position, face);
                halo.localScale = Vector3.one * radius * (9f + 4f * close) * fade;
                if (lamp != null) lamp.intensity = (0.9f + 0.6f * flick + 0.8f * close) * fade;
                if (hum != null)
                {
                    hum.pitch = Mathf.Lerp(0.5f, 1.15f, close * close);
                    hum.volume = Mathf.Lerp(0.08f, 0.55f, close) * fade;
                }
                if (!whooshed && dist < 3f)
                {
                    float closing = Vector3.Dot(vel, toCam / Mathf.Max(dist, 0.01f));
                    if (closing > 0.1f && dist / closing < 0.55f)
                    {
                        whooshed = true;
                        Sfx.Play(Sound.Whoosh, transform.position, 0.75f, 1.25f);
                    }
                }
            }
            else
            {
                core.SetPositionAndRotation(transform.position, face);
                core.localScale = Vector3.one * radius * (7f + 2f * flick) * fade;
                glint.SetPositionAndRotation(transform.position, face * Quaternion.Euler(0f, 0f, age * 220f));
                glint.localScale = Vector3.one * radius * (5f + 3f * flick) * fade;
            }
        }
    }
}
