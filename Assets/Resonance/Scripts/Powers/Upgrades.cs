using System.Collections;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Power progression: every level you finish deepens one of the powers you already have, on top of the new power
    /// each level teaches.
    ///  Rank 1, after the Quarry: RESONANT THROW. Hold a stone a moment and it charges white-hot; a charged stone
    ///          strikes harder and bursts on impact, throwing back and wounding whatever stands near.
    ///  Rank 2, after the Tunnels: SHOCKWAVE. Force Push reaches further, hits harder and wounds what it hits.
    ///  Rank 3, after the Station: MIRROR SHIELD. The shield tears up and forms faster, catches wider, starts charged,
    ///          and every shot it blocks flies back at whoever fired it.
    /// The rank is the number of levels behind you, so a level played from Level Select or a checkpoint has exactly
    /// the powers it was balanced for.
    /// </summary>
    public static class Upgrades
    {
        public static int Rank;
        public static bool ChargedThrow => Rank >= 1;
        public static bool Shockwave => Rank >= 2;
        public static bool MirrorShield => Rank >= 3;

        /// <summary>Seconds a stone must be held before it is charged.</summary>
        public const float ChargeTime = 0.85f;
        public static readonly Color ChargeColor = new Color(0.78f, 0.93f, 1f);

        static readonly string[] Names = { "", "RESONANT THROW", "SHOCKWAVE", "MIRROR SHIELD" };
        static readonly string[] Hows =
        {
            "",
            "Hold a stone a moment before you throw it. It charges white-hot, strikes harder and bursts on impact.",
            "Force Push reaches further, hits harder and now wounds whatever it hits.",
            "Your shield forms faster and starts charged. Every shot it blocks flies back at whoever fired it."
        };
        static readonly string[] Lines =
        {
            "",
            "The stone listens longer now.",
            "The air remembers how hard you pushed.",
            "What is thrown at you can be sent back."
        };
        static readonly Color[] Tints = { Palette.Blue, Palette.Blue, Palette.Blue, Palette.Yellow };

        public static string Name(int rank) => rank >= 1 && rank < Names.Length ? Names[rank] : "";
        public static string How(int rank) => rank >= 1 && rank < Hows.Length ? Hows[rank] : "";

        /// <summary>
        /// Between levels: energy is drawn into both hands from the dark, holds, then detonates outward as the power
        /// deepens (rings, a flash, a stinger), and the new ability is named.
        /// </summary>
        public static IEnumerator Awaken(int rank)
        {
            Rank = Mathf.Clamp(rank, 0, Names.Length - 1);
            if (rank < 1 || rank >= Names.Length || HandInput.Head == null) yield break;
            Color c = Color.Lerp(Tints[rank], Palette.White, 0.35f);
            var head = HandInput.Head;
            Vector3[] at = Palms();

            // Gather: motes spiral in to the palms.
            Sfx.Play(Sound.Charge, head.position + head.forward * 0.5f, 0.9f, 0.7f);
            foreach (var p in at) Vortex.Spawn(p, (head.position - p).normalized, c, 0.45f, 1.3f, 26, false, null, 1f);
            for (float t = 0; t < 1.3f; t += Time.deltaTime)
            {
                at = Palms();
                foreach (var p in at) if (Random.value < 0.35f) Impact.Sparks(p, Random.onUnitSphere, c, 2, 0.6f);
                yield return null;
            }

            // Release.
            at = Palms();
            foreach (var p in at)
            {
                Quaternion face = Quaternion.LookRotation((p - head.position).normalized);
                RingPulse.Spawn(p, face, 0.04f, 0.6f, c, 0.55f, 0.012f);
                RingPulse.Spawn(p, face, 0.02f, 1.1f, c * 0.6f, 0.8f, 0.008f);
                Build.Burst(p, c, 60, 2.2f, 0.025f);
                Impact.Sparks(p, (p - head.position).normalized, c, 50, 4f);
                Feel.Flash(p, c, 3f, 3f, 0.3f);
            }
            if (Arena.Placed)
                RingPulse.Spawn(Arena.Root.position + Vector3.up * 0.03f, Arena.Root.rotation * Quaternion.Euler(90, 0, 0), 0.2f, 3.2f, c * 0.7f, 1.1f, 0.02f);
            Feel.Shake(0.01f);
            Feel.HitStop(0.06f);
            Sfx.Play(Sound.Unlock, head.position, 1f);
            Sfx.Play(Sound.PushHeavy, head.position + head.forward * 0.4f, 0.5f, 1.25f);
            AudioDirector.Stinger(AudioDirector.StingerClips[1], 0.75f);
            Hud.Toast("POWER DEEPENED  ·  " + Names[rank], Hows[rank], 5.5f);
            Hud.Say(Lines[rank], 3f);
            yield return new WaitForSeconds(3.2f);
        }

        /// <summary>Both palms when tracked, otherwise two points in front of the eyes.</summary>
        static Vector3[] Palms()
        {
            var head = HandInput.Head;
            var l = HandInput.Left; var r = HandInput.Right;
            Vector3 fallL = head.position + head.forward * 0.45f - head.right * 0.16f - Vector3.up * 0.2f;
            Vector3 fallR = head.position + head.forward * 0.45f + head.right * 0.16f - Vector3.up * 0.2f;
            return new[] { l != null && l.tracked ? l.palm : fallL, r != null && r.tracked ? r.palm : fallR };
        }
    }
}
