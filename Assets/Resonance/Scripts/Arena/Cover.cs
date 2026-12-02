using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Destructible stone cover inside the play area. It rises out of the floor when a fight starts and sinks away
    /// when it ends (Arena drives that from AudioDirector's threat level). Enemy shots break on it, walkers path
    /// around it and their slashes hit it instead of you, and a charger that rams it stuns itself with its core
    /// exposed. Each hit chips it and makes its cracks glow ember-hot; enough hits and it bursts into rubble.
    /// The player's own thrown rocks don't damage it.
    /// </summary>
    public class Cover : MonoBehaviour
    {
        public static readonly List<Cover> All = new List<Cover>();
        /// <summary>A cover set is in play for the current fight (broken pieces stay broken until it ends).</summary>
        public static bool Up { get; private set; }
        static bool told;

        int hp, maxHp;
        float rise, delay, shake;
        bool lowering, broken;
        float sinkT;
        readonly List<MeshRenderer> rends = new List<MeshRenderer>();
        Transform visual;
        int damageStage = -1;

        static Material Mat(int stage)
        {
            float k = stage / 3f;
            Color ember = new Color(1f, 0.42f, 0.12f);
            return Mats.Stone(Palette.StoneLight * 0.9f, Palette.Blue * 0.015f, Surface.Cliff, 0.18f, Palette.Blue * 0.12f, k * 0.6f, ember * (k * 1.8f));
        }

        // ---------------------------------------------------------------- placement
        /// <summary>Raise a cover layout scaled to the play area (half-size in metres). Front corners first; bigger
        /// areas add pillars to move between.</summary>
        public static void RaiseSet(Transform arena, float half)
        {
            if (Up) return;
            Up = true;
            float h = Mathf.Max(1f, half);
            Spawn(arena, new Vector3(-0.62f * h, 0, 0.58f * h), 18f, false, 0, 0f);
            Spawn(arena, new Vector3(0.62f * h, 0, 0.5f * h), -22f, false, 1, 0.15f);
            if (h >= 1.45f) Spawn(arena, new Vector3(-0.82f * h, 0, -0.12f * h), 0f, true, 2, 0.3f);
            if (h >= 1.95f)
            {
                Spawn(arena, new Vector3(0.82f * h, 0, 0.12f * h), 0f, true, 3, 0.45f);
                Spawn(arena, new Vector3(0.12f * h, 0, 0.88f * h), 4f, false, 4, 0.6f);
            }
            Sfx.Play(Sound.Rumble, arena.TransformPoint(new Vector3(0, 0.3f, 0.6f * h)), 0.9f, 1.25f);
            if (!told) { told = true; Hud.Say("Stone rises around you. Get behind it to break their shots.", 3f); }
        }

        /// <summary>New arena (scene reload, restart): forget any previous cover set.</summary>
        public static void ResetState() { Up = false; }

        public static void LowerAll()
        {
            Up = false;
            foreach (var c in All.ToArray()) c.Lower();
        }

        /// <summary>The first cover piece on the straight line between two points, if any.</summary>
        public static Cover Between(Vector3 a, Vector3 b)
        {
            if (All.Count == 0) return null;
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 0.01f) return null;
            foreach (var hit in Physics.RaycastAll(a, d / len, len, ~0, QueryTriggerInteraction.Ignore))
            {
                var c = hit.collider.GetComponentInParent<Cover>();
                if (c != null && !c.broken && !c.lowering) return c;
            }
            return null;
        }

        static void Spawn(Transform arena, Vector3 local, float yaw, bool tall, int seed, float delay)
        {
            var go = new GameObject(tall ? "CoverPillar" : "CoverWall");
            go.transform.SetParent(arena, false);
            go.transform.localPosition = local;
            go.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            var c = go.AddComponent<Cover>();
            c.delay = delay;
            c.maxHp = c.hp = tall ? 14 : 10;
            c.visual = new GameObject("Visual").transform;
            c.visual.SetParent(go.transform, false);
            var mat = Mat(0);
            var rnd = new System.Random(seed * 53 + 9);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            if (tall)
            {
                c.Part(Meshes.BasaltV(seed + 3), mat, new Vector3(0, 0.93f, 0), new Vector3(0.58f, 1.86f, 0.56f), Quaternion.Euler(0, R(0, 60), 0));
                for (int i = 0; i < 3; i++)
                {
                    float a = i * 2.1f + R(0, 1);
                    c.Part(Meshes.RockHi(seed * 7 + i), mat, new Vector3(Mathf.Cos(a) * 0.36f, 0.09f, Mathf.Sin(a) * 0.36f), Vector3.one * R(0.2f, 0.3f), Quaternion.Euler(R(0, 360), R(0, 360), 0));
                }
                var col = go.AddComponent<BoxCollider>();
                col.center = new Vector3(0, 0.93f, 0);
                col.size = new Vector3(0.62f, 1.86f, 0.62f);
            }
            else
            {
                // Two basalt logs stacked on their sides, wedged with boulders: a chest-high wall to crouch behind.
                c.Part(Meshes.BasaltV(seed), mat, new Vector3(0, 0.23f, 0), new Vector3(0.46f, 1.2f, 0.4f), Quaternion.Euler(0, 0, 90));
                c.Part(Meshes.BasaltV(seed + 1), mat, new Vector3(R(-0.06f, 0.06f), 0.64f, 0.02f), new Vector3(0.4f, 1.0f, 0.36f), Quaternion.Euler(0, R(-6f, 6f), 90));
                c.Part(Meshes.RockHi(seed * 5), mat, new Vector3(-0.62f, 0.2f, 0.05f), Vector3.one * R(0.32f, 0.4f), Quaternion.Euler(0, R(0, 360), 0));
                c.Part(Meshes.RockHi(seed * 5 + 1), mat, new Vector3(0.6f, 0.17f, -0.04f), Vector3.one * R(0.28f, 0.36f), Quaternion.Euler(0, R(0, 360), 0));
                c.Part(Meshes.RockHi(seed * 5 + 2), mat, new Vector3(R(-0.3f, 0.3f), 0.92f, 0f), Vector3.one * R(0.18f, 0.24f), Quaternion.Euler(R(0, 360), R(0, 360), 0));
                var col = go.AddComponent<BoxCollider>();
                col.center = new Vector3(0, 0.48f, 0);
                col.size = new Vector3(1.35f, 0.96f, 0.44f);
            }
            c.visual.localPosition = Vector3.down * 1.3f;
        }

        void Part(Mesh mesh, Material mat, Vector3 pos, Vector3 scale, Quaternion rot)
        {
            var p = Build.Shape("Piece", mesh, mat, visual, pos, scale, rot);
            rends.Add(p.GetComponent<MeshRenderer>());
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        // ---------------------------------------------------------------- damage
        /// <summary>Hit by an enemy (shot, slash, charge). Chips it; enough hits and it breaks.</summary>
        public void Hit(int amount, Vector3 point, Vector3 dir)
        {
            if (broken || lowering) return;
            hp -= Mathf.Max(1, amount);
            shake = 0.25f;
            Impact.Debris(point, -dir, 3 + amount, 0.7f);
            Impact.Dust(point, 0.5f + amount * 0.15f);
            Sfx.Play(Sound.Hit, point, 0.8f, 0.85f);
            Sfx.Play(Sound.Crack, point, 0.4f, 0.9f);
            int stage = Mathf.Clamp(3 - Mathf.CeilToInt(hp / (float)maxHp * 3f), 0, 3);
            if (stage != damageStage)
            {
                damageStage = stage;
                var m = Mat(stage);
                foreach (var r in rends) if (r) r.sharedMaterial = m;
            }
            if (hp <= 0) Break(dir);
        }

        void Break(Vector3 dir)
        {
            broken = true;
            Vector3 c = transform.TransformPoint(new Vector3(0, 0.6f, 0));
            Impact.Spawn(c, -dir, new Color(1f, 0.45f, 0.15f), ImpactKind.Heavy, 1.4f);
            Sfx.Play(Sound.Debris, c, 1f);
            foreach (var r in rends)
            {
                if (r == null) continue;
                var t = r.transform;
                t.SetParent(null, true);
                var rb = t.gameObject.AddComponent<Rigidbody>();
                t.gameObject.AddComponent<BoxCollider>();
                Phys.SetVel(rb, (dir + Random.insideUnitSphere * 0.8f + Vector3.up * 0.6f) * Random.Range(1.5f, 3.5f));
                rb.angularVelocity = Random.insideUnitSphere * 6f;
                t.gameObject.AddComponent<ShrinkAndDie>().Begin(Random.Range(2f, 3.2f), 0.8f);
            }
            Destroy(gameObject);
        }

        void Lower()
        {
            if (lowering || broken) return;
            lowering = true;
            sinkT = 0f;
            Impact.Dust(transform.position + Vector3.up * 0.05f, 0.8f);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (lowering)
            {
                sinkT += dt / 0.9f;
                float e = sinkT * sinkT;
                visual.localPosition = Vector3.down * 1.3f * e + Random.insideUnitSphere * 0.01f;
                if (sinkT >= 1f) Destroy(gameObject);
                return;
            }
            if (rise < 1f)
            {
                if (delay > 0f) { delay -= dt; return; }
                if (rise == 0f) { Impact.Dust(transform.position + Vector3.up * 0.05f, 1f); Impact.Debris(transform.position + Vector3.up * 0.05f, Vector3.up, 4, 0.8f); Feel.Shake(0.004f); }
                rise = Mathf.Min(1f, rise + dt / 0.85f);
                float e = 1f - Mathf.Pow(1f - rise, 3f);
                visual.localPosition = Vector3.down * 1.3f * (1f - e) + Random.insideUnitSphere * 0.015f * (1f - rise);
                if (rise >= 1f) Sfx.Play(Sound.Thump, transform.position, 0.6f, 0.6f);
                return;
            }
            if (shake > 0f)
            {
                shake -= dt;
                visual.localPosition = Random.insideUnitSphere * 0.02f * (shake / 0.25f);
            }
            else visual.localPosition = Vector3.zero;
        }
    }
}
