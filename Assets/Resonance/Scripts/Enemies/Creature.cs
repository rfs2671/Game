using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    public enum CreatureKind { Walker, Charger, Thrower, Lurker }

    /// <summary>
    /// Rock creature with a glowing core. It erupts out of the ground piece by piece and ignites with a roar, its eyes
    /// track the player, its core lights its own cracks, and it moves wrong: it stalks, twitches and stutters, then
    /// suddenly lunges. Every attack is telegraphed (it rears back, eyes and core blaze, a growl) so the player can read
    /// and answer it.
    /// Walker: closes in and slashes (Force Push interrupts the wind-up).
    /// Charger: armoured; push it during its charge to stagger it, knock the armour aside and expose the core.
    /// Thrower: keeps distance and lobs rocks; block with Rock Shield and return fire.
    /// Lurker: only visible inside the hand light, except for its eyes.
    /// Encounters stay 2-5 m away so they fit the glasses' narrow field of view.
    /// </summary>
    public class Creature : MonoBehaviour, IDamageable, IPushable, ITarget
    {
        enum State { Assembling, Moving, Windup, Charging, Recover, Stagger, Dead }

        /// <summary>
        /// Challenge curve, set by the game flow per level (and per fight in the tutorial): 0.7 = first contact, slow and
        /// clearly telegraphed; 1.0 = standard; 1.4 = the end of the game. Scales speed, wind-up (telegraph) time,
        /// attack cooldowns and toughness smoothly, so difficulty rises without spikes.
        /// </summary>
        public static float Difficulty = 1f;
        static float D01 => Mathf.InverseLerp(0.7f, 1.4f, Difficulty);
        static float SpeedMul => Mathf.Lerp(0.8f, 1.25f, D01);
        static float WindupMul => Mathf.Lerp(1.4f, 0.8f, D01);
        static float CooldownMul => Mathf.Lerp(1.5f, 0.75f, D01);

        public CreatureKind kind;
        /// <summary>Lurkers are only visible inside the hand light's reach (their eyes always show).</summary>
        public bool lightOnly;
        /// <summary>Attack this instead of the player (e.g. the unstable machine).</summary>
        public Transform targetOverride;
        public IDamageable targetDamage;
        Renderer[] rends;
        readonly HashSet<Renderer> alwaysVisible = new HashSet<Renderer>();
        bool visible = true;
        public System.Action<Creature> OnDied;
        public bool Alive => state != State.Dead;
        public Vector3 AimPoint => core != null ? core.position : transform.position + Vector3.up;
        public bool Exposed => exposedTimer > 0;

        class Part { public Transform t; public Vector3 home, start; public float delay; }

        State state;
        float stateTime, attackCooldown, exposedTimer, flashTimer, strafeDir = 1f;
        int hp;
        Vector3 knock, chargeDir;
        Transform core, body, head, armL, armR, legL, legR, carried, armour, eyeL, eyeR;
        Vector3 armourHome;
        Light coreLight;
        Material coreMat;
        Color coreColor;
        readonly List<Part> parts = new List<Part>();
        float scale = 1f;

        // Menace
        float twitchTimer, lurchTimer, lurchT, growlTimer, blinkT, nextBlink, lastStep, dustTimer, eyeBlaze;
        bool roared;

        public static Creature Spawn(CreatureKind kind, Vector3 pos, Color core)
        {
            var go = new GameObject("Creature_" + kind);
            go.transform.position = pos;
            var c = go.AddComponent<Creature>();
            c.kind = kind;
            c.coreColor = core;
            c.BuildBody();
            Targets.All.Add(c);
            return c;
        }

        void BuildBody()
        {
            hp = (kind == CreatureKind.Charger ? 4 : kind == CreatureKind.Lurker ? 2 : 3) + (Difficulty >= 1.15f ? 1 : 0);
            scale = kind == CreatureKind.Charger ? 1.12f : kind == CreatureKind.Thrower ? 0.95f : kind == CreatureKind.Lurker ? 0.8f : 1.0f;
            if (kind == CreatureKind.Lurker) lightOnly = true;
            transform.localScale = Vector3.one * scale;
            if (Arena.Placed) transform.rotation = Quaternion.LookRotation(Vec.FlatNorm(Arena.Feet - transform.position));
            // Rock body whose cracks carry the core's light.
            var stone = Mats.Stone(Palette.Stone, Palette.Blue * 0.02f, Surface.Cliff, 0.18f, default, 0f, coreColor * 1.4f);
            coreMat = new Material(Mats.Lit(coreColor, coreColor * 2f));

            body = new GameObject("Body").transform;
            body.SetParent(transform, false);
            // +Z faces the player: the core and the eyes are on the front.
            AddPart(Build.Shape("Hips", Meshes.Rock(1), stone, body, new Vector3(0, 0.95f, 0), new Vector3(0.38f, 0.2f, 0.24f)));
            AddPart(Build.Shape("Torso", Meshes.Rock(2), stone, body, new Vector3(0, 1.28f, 0), new Vector3(0.5f, 0.45f, 0.3f)));
            var headGo = Build.Shape("Head", Meshes.Rock(4), stone, body, new Vector3(0, 1.7f, 0.02f), new Vector3(0.22f, 0.24f, 0.22f));
            head = headGo.transform;
            AddPart(headGo);
            var coreGo = Build.Shape("Core", Meshes.Sphere, coreMat, body, new Vector3(0, 1.3f, 0.15f), Vector3.one * 0.13f);
            core = coreGo.transform;
            AddPart(coreGo);
            if (kind == CreatureKind.Charger)
            {
                var a = Build.Shape("Armour", Meshes.Rock(6), stone, body, new Vector3(0, 1.33f, 0.27f), new Vector3(0.62f, 0.5f, 0.14f));
                armour = a.transform;
                armourHome = armour.localPosition;
                AddPart(a);
            }

            armL = Limb("ArmL", new Vector3(-0.33f, 1.45f, 0), 0.62f, 0.11f, stone);
            armR = Limb("ArmR", new Vector3(0.33f, 1.45f, 0), 0.62f, 0.11f, stone);
            legL = Limb("LegL", new Vector3(-0.13f, 0.88f, 0), 0.82f, 0.13f, stone);
            legR = Limb("LegR", new Vector3(0.13f, 0.88f, 0), 0.82f, 0.13f, stone);

            // Eyes: two burning points on the front of the head (flares face the player wherever they stand).
            Color eye = Color.Lerp(coreColor, Palette.White, 0.25f);
            eyeL = Fixtures.Flare("EyeL", head, new Vector3(-0.2f, 0.08f, 0.58f), eye, 0.5f).transform;
            eyeR = Fixtures.Flare("EyeR", head, new Vector3(0.2f, 0.08f, 0.58f), eye, 0.5f).transform;
            eyeL.localScale = eyeR.localScale = Vector3.zero;   // they ignite when it finishes forming

            coreLight = core.gameObject.AddComponent<Light>();
            coreLight.type = LightType.Point;
            coreLight.color = coreColor;
            coreLight.range = 2.4f * scale;
            coreLight.intensity = 0f;
            coreLight.shadows = LightShadows.None;

            var col = gameObject.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0, 0.95f, 0);
            col.height = 1.9f;
            col.radius = 0.32f;
            var rb = gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;

            // Emergence: every piece starts buried around the spawn point, lowest pieces rise first, the core last.
            foreach (var p in parts)
            {
                Vector2 ring = Random.insideUnitCircle.normalized * Random.Range(0.4f, 1.3f);
                p.start = transform.position + new Vector3(ring.x, -0.45f, ring.y);
                float h = p.t.parent.TransformPoint(p.home).y - transform.position.y;
                p.delay = Mathf.Clamp01(h / (2f * scale)) * 1.1f + Random.Range(0f, 0.15f) + (p.t == core ? 0.5f : 0f);
                p.t.position = p.start;
            }
            state = State.Assembling;
            Sfx.Play(Sound.Rumble, transform.position, 0.9f, 1.2f);
            Sfx.Play(Sound.Assemble, transform.position, 1f, 0.85f);
            Impact.Dust(transform.position + Vector3.up * 0.05f, 1.6f);
            Impact.Debris(transform.position + Vector3.up * 0.05f, Vector3.up, 6, 1f);
            Feel.Shake(0.006f);
            rends = GetComponentsInChildren<Renderer>();
            foreach (var r in rends) if (r.transform == core || r.transform == eyeL || r.transform == eyeR) alwaysVisible.Add(r);
            twitchTimer = Random.Range(1.5f, 3f);
            lurchTimer = Random.Range(2f, 4f);
            growlTimer = Random.Range(2f, 4f);
            nextBlink = Random.Range(2f, 5f);
        }

        Transform Limb(string name, Vector3 pivot, float length, float thick, Material m)
        {
            var piv = new GameObject(name).transform;
            piv.SetParent(body, false);
            piv.localPosition = pivot;
            AddPart(Build.Shape(name + "Upper", Meshes.Rock(name.Length + 3), m, piv, new Vector3(0, -length * 0.27f, 0), new Vector3(thick, length * 0.5f, thick)));
            AddPart(Build.Shape(name + "Lower", Meshes.Rock(name.Length + 5), m, piv, new Vector3(0, -length * 0.75f, 0), new Vector3(thick * 0.9f, length * 0.48f, thick * 0.9f)));
            return piv;
        }

        void AddPart(GameObject g) => parts.Add(new Part { t = g.transform, home = g.transform.localPosition });

        void Update()
        {
            if (state == State.Dead || !Arena.Placed) return;
            float dt = Time.deltaTime;
            stateTime += dt;
            attackCooldown -= dt;
            exposedTimer -= dt;
            flashTimer -= dt;

            Vector3 feet = targetOverride != null ? targetOverride.position : Arena.Feet;
            Vector3 to = Vec.Flat(feet - transform.position);
            float dist = to.magnitude;
            Vector3 dirToPlayer = dist > 0.01f ? to / dist : transform.forward;

            switch (state)
            {
                case State.Assembling: Assemble(); break;
                case State.Moving: Move(dirToPlayer, dist, dt); break;
                case State.Windup: Windup(dirToPlayer, dist); break;
                case State.Charging: Charge(dist, dt); break;
                case State.Recover: if (stateTime > 1.1f) Go(State.Moving); break;
                case State.Stagger: if (stateTime > (Exposed ? 2.4f : 0.8f)) Go(State.Moving); break;
            }

            // Knockback, ground clamp and arena limits (they can enter the room but not stand on the player).
            transform.position += knock * dt;
            knock = Vector3.Lerp(knock, Vector3.zero, dt * 3.5f);
            Vector3 local = Arena.Local(transform.position);
            local.x = Mathf.Clamp(local.x, -5f, 5f);
            local.z = Mathf.Clamp(local.z, -0.5f, 12f);
            local.y = 0;
            transform.position = Arena.Root.TransformPoint(local);
            if (state != State.Charging && state != State.Assembling && dist > 0.1f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dirToPlayer), dt * 5f);

            if (state != State.Assembling) Menace(dt, dist);
            Animate(dt, dist);
            if (lightOnly)
            {
                bool lit = (HandLight.On && Vector3.Distance(HandLight.Position, AimPoint) < 3.2f) || flashTimer > 0;
                if (lit != visible) { visible = lit; foreach (var r in rends) if (r) r.enabled = lit || alwaysVisible.Contains(r); }
            }

            float glow = flashTimer > 0 ? 4f : Exposed ? 3f + Mathf.Sin(Time.time * 20f) : state == State.Windup ? 2f + stateTime * 3f : 1.4f;
            float flicker = 0.85f + 0.15f * Mathf.PerlinNoise(Time.time * 9f, transform.position.x);
            Color cc = flashTimer > 0 ? Palette.White : coreColor;
            coreMat.SetColor("_EmissionColor", cc * glow * flicker);
            coreMat.SetColor("_BaseColor", cc);
            coreMat.SetColor("_Color", cc);
            if (coreLight)
            {
                coreLight.color = cc;
                float lightK = state == State.Assembling ? Mathf.Clamp01((stateTime - 1.6f) / 0.6f) : 1f;
                coreLight.intensity = (0.8f + glow * 0.35f) * flicker * lightK;
            }
            if (armour)
            {
                float k = Mathf.Clamp01(exposedTimer / 0.4f);
                armour.localPosition = Vector3.Lerp(armourHome, armourHome + new Vector3(0.3f, -0.22f, 0.05f), k);
                armour.localRotation = Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(0, 0, -40f), k);
            }
        }

        void Go(State s) { state = s; stateTime = 0; }

        void Assemble()
        {
            const float rise = 0.55f;
            bool done = true;
            foreach (var p in parts)
            {
                float k = Mathf.Clamp01((stateTime - p.delay) / rise);
                if (k < 1f) done = false;
                Vector3 goal = p.t.parent.TransformPoint(p.home);
                float e = 1f - (1f - k) * (1f - k) * (1f - k);             // bursts up, then settles
                // Spiral up from the buried start: a quarter turn around the body axis on the way.
                Vector3 s0 = new Vector3(p.start.x - transform.position.x, 0f, p.start.z - transform.position.z);
                Vector3 swirl = Quaternion.Euler(0, (1f - e) * 90f, 0) * s0;
                Vector3 from = new Vector3(transform.position.x, p.start.y, transform.position.z) + swirl;
                p.t.position = Vector3.Lerp(from, goal, e) + Vector3.up * Mathf.Sin(e * Mathf.PI) * 0.25f;
                if (k > 0f && k < 0.08f && Random.value < 0.2f) Impact.Dust(new Vector3(p.start.x, transform.position.y + 0.03f, p.start.z), 0.3f);
            }
            if (done)
            {
                foreach (var p in parts) p.t.localPosition = p.home;
                Ignite();
                Go(State.Moving);
                attackCooldown = 1.2f * CooldownMul;
            }
        }

        /// <summary>Formed: the core and eyes ignite and it roars.</summary>
        void Ignite()
        {
            if (roared) return;
            roared = true;
            Build.Burst(AimPoint, coreColor, 50, 2.2f);
            Feel.Flash(AimPoint + transform.forward * 0.3f, coreColor, 4f, 4f, 0.35f);
            Feel.Shake(0.01f);
            Sfx.Play(Sound.Growl, AimPoint, 1f, 0.62f);
            eyeBlaze = 1f;
        }

        float DesiredRange => kind == CreatureKind.Walker || kind == CreatureKind.Lurker ? 1.7f : kind == CreatureKind.Charger ? 3.6f : 4.5f;

        void Move(Vector3 dir, float dist, float dt)
        {
            float speed = (kind == CreatureKind.Charger ? 1.1f : 0.55f) * SpeedMul;
            if (kind == CreatureKind.Thrower)
            {
                Vector3 side = Vector3.Cross(Vector3.up, dir) * strafeDir;
                Vector3 v = side * 0.5f + dir * Mathf.Clamp(dist - DesiredRange, -1f, 1f) * 0.8f;
                transform.position += v * dt;
                if (Random.value < dt * 0.3f) strafeDir = -strafeDir;
            }
            else if (dist > DesiredRange)
            {
                // Stalk slowly, then without warning lurch forward.
                if (lurchT > 0f) { lurchT -= dt; speed = 2.6f * SpeedMul; }
                else if (kind != CreatureKind.Charger && (lurchTimer -= dt) <= 0f && dist > DesiredRange + 0.6f)
                {
                    lurchTimer = Random.Range(2.2f, 4.5f);
                    lurchT = 0.4f;
                    Sfx.Play(Sound.Growl, AimPoint, 0.7f, Random.Range(0.85f, 1f));
                    eyeBlaze = Mathf.Max(eyeBlaze, 0.6f);
                }
                transform.position += AvoidCover(dir) * speed * dt;
            }

            if (attackCooldown <= 0 && dist < DesiredRange + 0.6f) Go(State.Windup);
        }

        /// <summary>Steer around cover in the way instead of walking through it.</summary>
        Vector3 AvoidCover(Vector3 dir)
        {
            if (Cover.All.Count == 0) return dir;
            Vector3 eye = transform.position + Vector3.up * 0.8f * scale;
            if (Physics.SphereCast(eye, 0.3f * scale, dir, out RaycastHit hit, 1.4f, ~0, QueryTriggerInteraction.Ignore)
                && hit.collider.GetComponentInParent<Cover>() != null)
            {
                Vector3 side = Vector3.Cross(Vector3.up, dir);
                Vector3 toCentre = hit.collider.bounds.center - transform.position;
                if (Vector3.Dot(side, toCentre) > 0f) side = -side;   // go round the near end
                return (side * 1.2f + dir * 0.35f).normalized;
            }
            return dir;
        }

        void Windup(Vector3 dir, float dist)
        {
            float time = (kind == CreatureKind.Charger ? 1.1f : kind == CreatureKind.Thrower ? 0.8f : 0.9f) * WindupMul;
            if (stateTime < 0.02f)
            {
                Sfx.Play(Sound.Growl, AimPoint, 1f, kind == CreatureKind.Charger ? 0.6f : 0.78f);
                if (kind == CreatureKind.Charger) { Sfx.Play(Sound.Thump, transform.position, 0.7f, 0.55f); Feel.Shake(0.006f); }
            }
            eyeBlaze = Mathf.Max(eyeBlaze, Mathf.Clamp01(stateTime / time));
            if (kind == CreatureKind.Thrower && carried == null)
            {
                carried = Build.Shape("Carried", Meshes.Rock(7), Mats.Stone(Palette.StoneLight, Palette.Red * 0.2f, Surface.Cliff, 0.18f, Palette.Red * 0.4f, 0.8f, Palette.Red * 2f),
                    transform, new Vector3(0, 2.15f, 0), Vector3.one * 0.25f).transform;
            }
            if (stateTime < time) return;

            switch (kind)
            {
                case CreatureKind.Walker:
                case CreatureKind.Lurker:
                    // Lunge and slash.
                    knock += dir * 3.2f;
                    SlashArc.Spawn(transform, coreColor, scale);
                    Sfx.Play(Sound.Whoosh, AimPoint, 0.9f, 0.7f);
                    if (dist < 2.2f)
                    {
                        // Cover between us takes the blow instead.
                        var cover = targetDamage == null && HandInput.Head != null ? Cover.Between(AimPoint, HandInput.Head.position) : null;
                        if (cover != null) { cover.Hit(2, cover.transform.position + Vector3.up * 0.6f, transform.forward); Feel.Shake(0.01f); }
                        else if (targetDamage != null) targetDamage.Damage(8, AimPoint, transform.forward);
                        else
                        {
                            Player.I.Damage(1, AimPoint);
                            Feel.Shake(0.02f);
                            Feel.HitStop(0.06f);
                        }
                    }
                    Sfx.Play(Sound.Thump, AimPoint, 0.8f);
                    attackCooldown = 2.2f * CooldownMul;
                    Go(State.Recover);
                    break;
                case CreatureKind.Charger:
                    chargeDir = dir;
                    Go(State.Charging);
                    break;
                case CreatureKind.Thrower:
                    Vector3 from = carried != null ? carried.position : AimPoint + Vector3.up * 0.6f;
                    if (carried != null) Destroy(carried.gameObject);
                    carried = null;
                    // Lead the lob so gravity drops it onto the player's head.
                    Vector3 target = HandInput.Head.position;
                    float flight = Vector3.Distance(from, target) / 4.2f;
                    Vector3 aim = target + Vector3.up * (0.5f * 0.6f * flight * flight) - from;
                    Projectile.Spawn(from, aim, 4.2f, false, Palette.Red, 0.09f, transform, 0.6f).catchable = true;
                    Sfx.Play(Sound.Whoosh, from, 0.8f, 0.8f);
                    attackCooldown = 3.2f * CooldownMul;
                    Go(State.Recover);
                    break;
            }
        }

        void Charge(float dist, float dt)
        {
            transform.position += chargeDir * 4.5f * SpeedMul * dt;
            transform.rotation = Quaternion.LookRotation(chargeDir);
            if ((dustTimer -= dt) <= 0f) { dustTimer = 0.08f; Impact.Dust(transform.position + Vector3.up * 0.05f, 0.5f); }
            // Rammed into cover: the cover cracks and the charger staggers with its core exposed.
            if (Cover.All.Count > 0 && Physics.SphereCast(transform.position + Vector3.up * 0.9f * scale, 0.35f * scale, chargeDir,
                    out RaycastHit hit, 0.7f, ~0, QueryTriggerInteraction.Ignore))
            {
                var cover = hit.collider.GetComponentInParent<Cover>();
                if (cover != null)
                {
                    cover.Hit(5, hit.point, chargeDir);
                    knock = -chargeDir * 2.5f;
                    exposedTimer = 3f;
                    Impact.Spawn(hit.point, -chargeDir, coreColor, ImpactKind.Heavy, 1.4f);
                    Sfx.Play(Sound.Growl, AimPoint, 1f, 1.15f);
                    Feel.Shake(0.02f);
                    attackCooldown = 2.5f * CooldownMul;
                    Go(State.Stagger);
                    return;
                }
            }
            if (dist < 0.75f)
            {
                if (targetDamage != null) targetDamage.Damage(15, AimPoint, chargeDir);
                else { Player.I.Damage(1, AimPoint); Feel.Shake(0.03f); Feel.HitStop(0.08f); }
                knock = -chargeDir * 3f;
                attackCooldown = 2.5f * CooldownMul;
                Go(State.Recover);
            }
            else if (stateTime > 1.2f)
            {
                attackCooldown = 2f * CooldownMul;
                Go(State.Recover);
            }
        }

        /// <summary>The wrongness: glitch twitches, growls while stalking, blinking eyes that blaze before attacks.</summary>
        void Menace(float dt, float dist)
        {
            if ((twitchTimer -= dt) <= 0f && state != State.Charging)
            {
                twitchTimer = Random.Range(1.4f, 3.8f);
                body.localRotation = Quaternion.Euler(Random.Range(-14f, 10f), Random.Range(-28f, 28f), Random.Range(-14f, 14f)) * body.localRotation;
                if (kind == CreatureKind.Lurker || Random.value < 0.35f)
                    transform.position += Vec.Flat(Random.insideUnitSphere) * 0.09f;    // a stutter in space
            }
            if (state == State.Moving && (growlTimer -= dt) <= 0f)
            {
                growlTimer = Random.Range(3f, 7f);
                Sfx.Play(Sound.Growl, AimPoint, Mathf.Lerp(0.8f, 0.35f, Mathf.InverseLerp(2f, 9f, dist)), Random.Range(0.68f, 0.9f));
            }

            // Eyes: blink now and then, blaze before attacks, flicker when hurt.
            eyeBlaze = Mathf.MoveTowards(eyeBlaze, 0f, dt * 0.8f);
            nextBlink -= dt;
            if (nextBlink <= 0f) { blinkT = 0.12f; nextBlink = Random.Range(2.5f, 6f); }
            blinkT -= dt;
            float open = blinkT > 0f ? 0.05f : 1f;
            float hurt = flashTimer > 0f ? Random.Range(0.3f, 1.5f) : 1f;
            float s = 0.5f * (1f + eyeBlaze * 0.9f) * open * hurt;
            if (eyeL) eyeL.localScale = Vector3.one * s;
            if (eyeR) eyeR.localScale = Vector3.one * s;
        }

        void Animate(float dt, float dist)
        {
            if (state == State.Assembling) return;
            float t = Time.time * (state == State.Charging ? 14f : lurchT > 0f ? 11f : 6.5f);
            bool moving = state == State.Moving || state == State.Charging;
            float swing = moving ? 30f : 4f;
            float step = Mathf.Sin(t);
            legL.localRotation = Quaternion.Euler(step * swing, 0, 0);
            legR.localRotation = Quaternion.Euler(-step * swing, 0, 0);
            // Heavy footfalls: each time a leg passes the ground, a thud, dust, and the world shakes if it's close.
            if (moving && Mathf.Sign(step) != Mathf.Sign(lastStep))
            {
                float vol = Mathf.Lerp(0.4f, 0.12f, Mathf.InverseLerp(1.5f, 8f, dist)) * scale;
                Sfx.Play(Sound.Thump, transform.position, vol, Random.Range(0.5f, 0.62f));
                Impact.Dust(transform.position + transform.right * (step > 0 ? 0.13f : -0.13f) * scale + Vector3.up * 0.03f, 0.22f * scale);
                if (dist < 3f) Feel.Shake(0.0015f * scale);
            }
            lastStep = step;
            float armRaise = state == State.Windup ? -Mathf.Lerp(0, 150f, stateTime * 1.5f) : -step * swing * 0.7f;
            armL.localRotation = Quaternion.Euler(armRaise, 0, -8f);
            armR.localRotation = Quaternion.Euler(state == State.Windup ? armRaise : step * swing * 0.7f, 0, 8f);
            float lean = state == State.Charging ? 25f : state == State.Stagger ? -20f
                : state == State.Windup ? (kind == CreatureKind.Charger ? 15f : -16f) : lurchT > 0f ? 14f : 4f;
            body.localRotation = Quaternion.Slerp(body.localRotation, Quaternion.Euler(lean, 0, 0), dt * 6f);
            body.localPosition = new Vector3(0, moving ? Mathf.Abs(step) * 0.05f : Mathf.Sin(Time.time * 1.6f) * 0.02f,
                state == State.Windup && kind != CreatureKind.Charger ? -0.12f * Mathf.Clamp01(stateTime * 2f) : 0f);

            // The head finds the player and holds them, with a slow wrong tilt.
            if (head != null && HandInput.Head != null)
            {
                Vector3 look = HandInput.Head.position - head.position;
                if (look.sqrMagnitude > 0.01f)
                {
                    var want = Quaternion.LookRotation(look) * Quaternion.Euler(0, 0, Mathf.Sin(Time.time * 0.6f + transform.position.z) * 14f);
                    head.rotation = Quaternion.Slerp(head.rotation, want, dt * 5f);
                }
            }
        }

        public void Push(Vector3 impulse, bool heavy)
        {
            if (state == State.Dead || state == State.Assembling) return;
            knock += Vec.Flat(impulse) * (heavy ? 0.9f : 0.6f);
            bool interrupt = state == State.Windup || state == State.Charging;
            if (kind == CreatureKind.Charger && interrupt)
            {
                exposedTimer = 3f;
                Build.Burst(AimPoint, coreColor, 50, 3f);
                Sfx.Play(Sound.Crack, AimPoint, 1f, 0.8f);
            }
            if (carried != null) { Destroy(carried.gameObject); carried = null; }
            Go(State.Stagger);
            Impact.Sparks(AimPoint, impulse.normalized, Palette.Blue, 40, 4f);
            attackCooldown = Mathf.Max(attackCooldown, 1.5f);
            // Force Push is control: it knocks back and interrupts. Only a heavy two-hand push wounds.
            Damage(heavy ? 1 : 0, AimPoint, impulse.normalized, true);
        }

        public void Damage(int amount, Vector3 point, Vector3 dir) => Damage(amount, point, dir, false);

        void Damage(int amount, Vector3 point, Vector3 dir, bool fromPush)
        {
            if (state == State.Dead || state == State.Assembling) return;
            if (kind == CreatureKind.Charger && !fromPush) amount = Exposed ? amount + 1 : Mathf.Max(0, amount - 1);
            flashTimer = 0.12f;
            knock += Vec.Flat(dir) * 1.2f;
            Sfx.Play(Sound.Hit, point, 1f);
            Impact.Debris(point, -dir, 3, 0.6f);                                       // chips knocked off it
            body.localRotation = Quaternion.Euler(-16f, Random.Range(-12f, 12f), 0) * body.localRotation;
            if (amount <= 0)
            {
                Build.Burst(point, Palette.White, 10, 1.5f); // armour deflect
                return;
            }
            hp -= amount;
            if (hp <= 0) Die(dir);
            else Sfx.Play(Sound.Growl, AimPoint, 0.8f, Random.Range(1.05f, 1.2f));   // pained snarl
        }

        void Die(Vector3 dir)
        {
            Go(State.Dead);
            Targets.All.Remove(this);
            GetComponent<Collider>().enabled = false;
            Impact.Spawn(AimPoint, -dir, coreColor, ImpactKind.Death);
            Vortex.Spawn(AimPoint, -dir, coreColor, 0.8f, 0.9f, 30);
            if (eyeL) Destroy(eyeL.gameObject);
            if (eyeR) Destroy(eyeR.gameObject);
            if (coreLight) Destroy(coreLight);
            var spent = Mats.Stone(Palette.Stone, Color.black, Surface.Cliff);
            foreach (var p in parts)
            {
                if (p.t == null) continue;
                p.t.SetParent(null, true);
                var r = p.t.GetComponent<MeshRenderer>();
                if (r && p.t != core) r.sharedMaterial = spent;   // the light goes out of its cracks
                var rb = p.t.gameObject.AddComponent<Rigidbody>();
                p.t.gameObject.AddComponent<BoxCollider>();
                rb.AddForce((Random.insideUnitSphere + dir + Vector3.up) * 3f, ForceMode.VelocityChange);
                p.t.gameObject.AddComponent<ShrinkAndDie>().Begin(Random.Range(2.5f, 3.5f), 0.8f);
            }
            if (carried != null) Destroy(carried.gameObject);
            OnDied?.Invoke(this);
            Destroy(gameObject, 0.1f);
        }
    }

    /// <summary>A claw swipe you can see: a curved streak through the space in front of the creature.</summary>
    public class SlashArc : MonoBehaviour
    {
        LineRenderer core, glow;
        float t;
        Color col;
        Vector3[] pts = new Vector3[16];

        public static void Spawn(Transform creature, Color c, float scale)
        {
            var go = new GameObject("SlashArc");
            go.transform.SetPositionAndRotation(creature.position + Vector3.up * 1.25f * scale + creature.forward * 0.55f * scale, creature.rotation);
            go.transform.localScale = Vector3.one * scale;
            var s = go.AddComponent<SlashArc>();
            s.col = c;
            s.glow = Build.Line("SlashGlow", go.transform, c * 0.6f, 0.05f);
            s.core = Build.Line("SlashCore", go.transform, Color.Lerp(c, Palette.White, 0.6f), 0.012f);
            foreach (var l in new[] { s.glow, s.core }) { l.useWorldSpace = false; l.positionCount = s.pts.Length; }
        }

        void Update()
        {
            t += Time.unscaledDeltaTime / 0.3f;
            if (t >= 1f) { Destroy(gameObject); return; }
            // Sweep from upper right to lower left; the drawn part trails behind the leading edge.
            float head = Mathf.Clamp01(t * 1.8f), tail = Mathf.Clamp01(t * 1.8f - 0.55f);
            for (int i = 0; i < pts.Length; i++)
            {
                float u = Mathf.Lerp(tail, head, i / (pts.Length - 1f));
                float a = Mathf.Lerp(40f, 220f, u) * Mathf.Deg2Rad;
                pts[i] = new Vector3(Mathf.Cos(a) * 0.55f, Mathf.Sin(a) * 0.45f, 0.1f + Mathf.Sin(u * Mathf.PI) * 0.25f);
            }
            core.SetPositions(pts);
            glow.SetPositions(pts);
            float a1 = 1f - t;
            core.startColor = new Color(col.r, col.g, col.b, 0f);
            core.endColor = new Color(1f, 1f, 1f, a1);
            glow.startColor = new Color(col.r, col.g, col.b, 0f);
            glow.endColor = new Color(col.r, col.g, col.b, a1 * 0.7f);
        }
    }
}
