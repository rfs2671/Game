using System;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Escalating help for a search step (cores to find, marks to read...). It watches how many targets are still
    /// open; while the player makes no progress:
    ///  * after 20 s a voice line says where the nearest one is, in words ("on the floor beside the crate, ahead to your
    ///    left"),
    ///  * after 35 s, and every 9 s after that, a guide light flies from the player's hand to it, circles it and chimes
    ///    there (follow it with your eyes, or by ear).
    /// Any progress resets the clock. HINT in the pause menu asks for both at once. Steps without targets still get
    /// their objective read out again when the player is stuck (see LevelBase).
    /// </summary>
    public class Guide : MonoBehaviour
    {
        public struct Target
        {
            public Func<bool> done;
            public Func<Vector3> pos;
            /// <summary>Where it is, in words: "on the floor beside the crate" (empty once it has been moved).</summary>
            public Func<string> place;
            public Target(Func<bool> done, Func<Vector3> pos, string place) { this.done = done; this.pos = pos; this.place = () => place; }
            public Target(Func<bool> done, Func<Vector3> pos, Func<string> place) { this.done = done; this.pos = pos; this.place = place; }
        }

        public const float SayAfter = 20f, WispAfter = 35f, WispEvery = 9f;
        public static Guide Current { get; private set; }

        readonly List<Target> targets = new List<Target>();
        string thing = "One";
        float idle, nextWisp;
        int lastOpen = -1, stage;

        /// <summary>Start guiding toward `targets` ("A core" + place + direction). Replaces any earlier guide.</summary>
        public static Guide Begin(string thing, params Target[] targets)
        {
            End();
            var g = new GameObject("Guide").AddComponent<Guide>();
            g.thing = thing;
            g.targets.AddRange(targets);
            Current = g;
            return g;
        }

        public static void End()
        {
            if (Current != null) Destroy(Current.gameObject);
            Current = null;
        }

        /// <summary>The pause menu's HINT: say where the nearest open target is and send the light now.</summary>
        public static bool RequestHint()
        {
            if (Current == null) return false;
            var t = Current.Nearest(out Vector3 p);
            if (t == null) return false;
            Current.Say(t.Value, p);
            GuideWisp.Send(p);
            Current.stage = 2;
            Current.nextWisp = Time.time + WispEvery;
            return true;
        }

        void Update()
        {
            int open = 0;
            foreach (var t in targets) if (t.done == null || !t.done()) open++;
            if (open == 0) { End(); return; }
            if (open != lastOpen) { lastOpen = open; idle = 0f; stage = 0; }
            if (Menu.Blocking) return;
            idle += Time.deltaTime;
            if (stage == 0 && idle > SayAfter)
            {
                stage = 1;
                var t = Nearest(out Vector3 p);
                if (t != null) Say(t.Value, p);
            }
            if (idle > WispAfter && Time.time >= nextWisp)
            {
                var t = Nearest(out Vector3 p);
                if (t != null)
                {
                    GuideWisp.Send(p);
                    if (stage < 2) { stage = 2; Say(t.Value, p); }
                }
                nextWisp = Time.time + WispEvery;
            }
        }

        Target? Nearest(out Vector3 pos)
        {
            pos = Vector3.zero;
            if (HandInput.Head == null) return null;
            Vector3 head = HandInput.Head.position;
            Target? best = null;
            float bestD = float.MaxValue;
            foreach (var t in targets)
            {
                if (t.pos == null || (t.done != null && t.done())) continue;
                Vector3 p = t.pos();
                float d = (p - head).sqrMagnitude;
                if (d < bestD) { bestD = d; best = t; pos = p; }
            }
            return best;
        }

        void Say(Target t, Vector3 p)
        {
            string place = t.place != null ? t.place() : "";
            Hud.Say(string.IsNullOrEmpty(place) ? $"{thing} is {Direction(p)}." : $"{thing} is {place}, {Direction(p)}.", 5f);
        }

        /// <summary>"ahead to your left", "behind you", "up above you"...</summary>
        public static string Direction(Vector3 p)
        {
            var head = HandInput.Head;
            if (head == null) return "nearby";
            Vector3 to = p - head.position;
            Vector3 f = Vec.FlatNorm(head.forward), r = Vec.FlatNorm(head.right);
            float ahead = Vector3.Dot(to, f), side = Vector3.Dot(to, r);
            float flat = Mathf.Sqrt(ahead * ahead + side * side);
            string h = to.y > 0.9f && flat < 2.5f ? "up above you" : to.y > 0.7f ? "up high" : "";
            string d;
            if (flat < 0.6f) d = "right next to you";
            else if (ahead < -0.3f * flat) d = side > 0 ? "behind you on your right" : "behind you on your left";
            else if (Mathf.Abs(side) < 0.35f * Mathf.Max(0.01f, ahead)) d = "straight ahead";
            else d = (ahead > 0 ? "ahead to your " : "to your ") + (side > 0 ? "right" : "left");
            return h.Length > 0 ? $"{d}, {h}" : d;
        }
    }

    /// <summary>A guide light: leaves the hand, arcs to the target, circles it twice, rings and chimes there.</summary>
    public class GuideWisp : MonoBehaviour
    {
        static readonly Color C = new Color(0.85f, 0.95f, 1f);
        Vector3 from, ctrl, to;
        float t;
        const float Flight = 1.5f, Orbit = 1.3f;
        Transform flare;
        MeshRenderer flareR;
        TrailRenderer trail;
        bool rang;

        public static void Send(Vector3 target)
        {
            var head = HandInput.Head;
            if (head == null) return;
            var hand = HandInput.Right != null && HandInput.Right.tracked ? HandInput.Right
                     : HandInput.Left != null && HandInput.Left.tracked ? HandInput.Left : null;
            Vector3 start = hand != null ? hand.palm + hand.palmNormal * 0.05f : head.position + head.forward * 0.5f - Vector3.up * 0.18f;
            var w = new GameObject("GuideWisp").AddComponent<GuideWisp>();
            w.from = start;
            w.to = target;
            float d = Vector3.Distance(start, target);
            w.ctrl = Vector3.Lerp(start, target, 0.45f) + Vector3.up * (0.3f + d * 0.15f);
            w.transform.position = start;
            w.flare = Fixtures.Flare("WispFlare", w.transform, Vector3.zero, C, 0.16f).transform;
            w.flareR = w.flare.GetComponent<MeshRenderer>();
            w.trail = w.gameObject.AddComponent<TrailRenderer>();
            w.trail.sharedMaterial = Mats.Additive(Color.white);
            w.trail.time = 0.45f;
            w.trail.startWidth = 0.018f;
            w.trail.endWidth = 0f;
            w.trail.startColor = C;
            w.trail.endColor = new Color(C.r, C.g, C.b, 0f);
            Sfx.Play(Sound.Chime, start, 0.25f, 1.6f);
        }

        void Update()
        {
            t += Time.deltaTime;
            if (t < Flight)
            {
                float k = t / Flight;
                float e = k < 0.5f ? 2f * k * k : 1f - Mathf.Pow(-2f * k + 2f, 2f) * 0.5f;
                float u = 1f - e;
                transform.position = u * u * from + 2f * u * e * ctrl + e * e * to;
                TunnelKit.Additive(flareR, C * (0.7f + 0.3f * Mathf.Sin(t * 20f)));
                return;
            }
            float o = (t - Flight) / Orbit;
            if (!rang)
            {
                rang = true;
                Sfx.Play(Sound.Chime, to, 0.7f, 1.25f);
                RingPulse.Spawn(to, Quaternion.LookRotation((to - (HandInput.Head ? HandInput.Head.position : from)).normalized), 0.05f, 0.5f, C, 0.6f, 0.01f);
                Impact.Sparks(to, Vector3.up, C, 20, 1.5f);
            }
            float a = o * Mathf.PI * 4f;
            float r = 0.18f * (1f - o * 0.4f);
            transform.position = to + new Vector3(Mathf.Cos(a), Mathf.Sin(a * 0.5f) * 0.3f, Mathf.Sin(a)) * r;
            TunnelKit.Additive(flareR, C * Mathf.Clamp01(1.2f - o));
            if (o >= 1f) Destroy(gameObject);
        }
    }
}
