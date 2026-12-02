using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Level 3, The Fracture Chamber: free three mechanism parts from their stone casings with Compression,
    /// turn each so its connector faces the frame, slot them in, then face The Formation.
    /// Teaching before testing: the mechanism has no threat and hints follow what you are doing (crush, lift, twist,
    /// seat); the boss introduces its attacks one at a time and only combines them in its last phase.
    /// </summary>
    public class Level3Chamber : LevelBase
    {
        Chamber ch;
        MechFrame frame;
        Formation boss;
        Action died;

        static readonly Color[] PartColors = { Palette.Yellow, Palette.Blue, new Color(1f, 0.45f, 0.2f) };

        protected override Func<IEnumerator>[] Steps() => new Func<IEnumerator>[] { Transition, Mechanism, Reshape, Boss, Collapse };

        protected override void OnBegin() { Hud.Section("LEVEL 3 · THE FRACTURE CHAMBER"); Hud.Accent(new Color(1f, 0.55f, 0.15f)); }

        protected override void OnEnd()
        {
            CleanupBoss();
            AudioDirector.SetTension(0f);
        }

        void Ensure(bool reveal = false)
        {
            if (ch != null) return;
            ch = Env.Create<Chamber>("Chamber");
            ch.Construct();
            if (!reveal) ch.ShowInstantly();
        }

        IEnumerator Transition()
        {
            Hud.Objective("", "", null);
            if (Env.Current != null && !(Env.Current is Chamber)) yield return Env.Current.FoldOut(2f);
            Cleanup.Level();
            AudioDirector.SetTension(0.3f);
            Ensure(true);
            yield return ch.Rise(5f);
            Hud.Say("A hollow chamber over nothing. Something enormous turns overhead.", 4f);
            yield return Wait(2.5f);
        }

        // ---------------------------------------------------------------- the mechanism
        IEnumerator Mechanism()
        {
            Ensure();
            PowerSet.Compress = true;
            AudioDirector.SetTension(0.35f);
            Hud.Toast("COMPRESSION", "Both fists together, fast: crush what you face", 3.5f);
            Vector3[] slotLocal = { new Vector3(-0.65f, 1.05f, -0.18f), new Vector3(0f, 1.05f, -0.18f), new Vector3(0.65f, 1.05f, -0.18f) };
            // Built into the chamber (its root is arena space), so it shakes with the floor it stands on.
            frame = MechFrame.Create(ch.transform, new Vector3(0, 0, 3.4f), PartColors, slotLocal);
            int placed = 0;
            frame.OnSeated += s =>
            {
                placed++;
                // The whole chamber answers each part.
                if (ch != null) { ch.Pulse(s.color, 0.6f + placed * 0.2f); ch.Rumble(0.003f + placed * 0.001f, 1.2f); }
                AudioDirector.Stinger(placed < 3 ? "stg_clear" : "stg_engage", placed < 3 ? 0.45f : 0.8f);
                Hud.Say(placed == 1 ? "It took it. Something in the chamber answered." : placed == 2 ? "Two. The rings are listening." : "All three.", 2.5f);
            };

            Vector3[] partAt = { new Vector3(-2.3f, 0.45f, 2.8f), new Vector3(0, 0.45f, Chamber.EdgeZ - 0.6f), new Vector3(2.3f, 0.45f, 2.8f) };
            var parts = new List<MechPart>();
            var casings = new List<MechCasing>();
            for (int i = 0; i < 3; i++)
            {
                // Each part starts turned away from you, so it has to be twisted before it will seat.
                var part = MechPart.Create(i, PartColors[i], R.TransformPoint(partAt[i]), R.rotation * Quaternion.Euler(0, 110f + i * 65f, 0));
                parts.Add(part);
                casings.Add(MechCasing.Create(ch.transform, partAt[i], part, 40 + i));
            }
            StartRockSupply(2, 0.8f, 2.4f, 1.5f);
            while (placed < 3 && !skip)
            {
                int crushed = 0;
                foreach (var c in casings) if (c == null || c.Crushed) crushed++;
                bool held = false, heldAligned = false, nearWrong = false, free = false;
                foreach (var p in parts)
                {
                    if (p == null || p.th == null || p.Seated) continue;
                    if (p.Free) free = true;
                    if (p.th.held)
                    {
                        held = true;
                        heldAligned = Mathf.Abs(Mathf.DeltaAngle(p.transform.eulerAngles.y, R.eulerAngles.y)) <= 25f;
                    }
                }
                if (frame != null) foreach (var s in frame.slots) if (s != null && s.PartNearMisaligned) nearWrong = true;
                string twist = HandInput.Simulated ? "Z / X" : "your hand";
                string hint = crushed == 0
                        ? "Three parts are sealed in rock. Face a casing with empty hands, close both into fists and bring them together hard: Compression cracks it open."
                    : nearWrong ? $"Turn it with {twist}: the glowing lens must face you, or the cradle won't take it."
                    : held && !heldAligned ? $"Twist it with {twist} until its glowing lens faces you."
                    : held ? "That's it. Bring it to the cradle of the same colour in the frame."
                    : free ? "The part is free. Pinch it to lift it with telekinesis."
                    : "Crush the next casing with Compression.";
                Hud.Objective("THE MECHANISM", hint, new[]
                {
                    Hud.Check(crushed >= 3, $"Free the parts ({crushed}/3)"),
                    Hud.Check(placed >= 3, $"Seat them in the frame ({placed}/3)")
                });
                Hud.Progress((crushed + placed * 2f) / 9f);
                yield return null;
            }
            StopRockSupply();
            if (placed >= 3 && frame != null)
            {
                Hud.Objective("THE MECHANISM", "", new[] { Hud.Check(true, "Free the parts (3/3)"), Hud.Check(true, "Seat them in the frame (3/3)") });
                Hud.Progress(1f);
                yield return frame.Activate(ch.transform.TransformPoint(Chamber.RingCentre));
            }
        }

        // ---------------------------------------------------------------- the chamber wakes
        IEnumerator Reshape()
        {
            Ensure();
            StopRockSupply();
            Hud.Objective("", "", null);
            AudioDirector.SetTension(0.75f);
            AudioDirector.ForceCombat(6f);
            Hud.Say("The chamber is changing shape.", 3f);
            if (frame != null) frame.StartCoroutine(frame.Sink(3.2f));   // runs on the frame: stops if it is cleaned up
            frame = null;
            yield return ch.Reshape(6f);
            CleanupMechanism();
        }

        // ---------------------------------------------------------------- the boss
        IEnumerator Boss()
        {
            Ensure();
            CleanupMechanism();
            Hud.Section("THE FORMATION");
            Hud.Objective("THE FORMATION", "", null);
            Player.I.forgiving = false;
            Player.I.Heal();
            AudioDirector.SetTension(1f);
            ch.BossRising();
            Hud.Say("Something is climbing out of the abyss.", 3f);
            yield return Wait(1.2f);

            Vector3 pos = R.TransformPoint(Chamber.BossHome);
            boss = Formation.Spawn(pos, Quaternion.LookRotation(Vec.FlatNorm(Arena.Feet - pos)));
            bool won = false;
            boss.OnDefeated += () => won = true;
            boss.OnPhaseChanged += p =>
            {
                if (ch != null) { ch.SetMood(1f, 0.6f); ch.RingSpeed = 1.8f + p * 0.5f; }
                Hud.Say(p == 3 ? "It's holding itself together by force. Tear it apart." : p == 2 ? "It's burning hotter." : "It's angry now.", 2.5f);
            };
            if (died != null) Player.I.OnDied -= died;
            died = () =>
            {
                Hud.Say("Resonance lost. It reforms. Again.", 3f);
                Player.I.Heal();
                if (boss != null) boss.OnPlayerDied();
            };
            Player.I.OnDied += died;

            bool supply = false;
            while (!won && !skip && boss != null)
            {
                if (!supply && !boss.Emerging) { supply = true; StartRockSupply(4, 0.8f, 2.6f, 1.6f); }
                string hint;
                if (boss.Emerging) hint = "Something enormous is climbing out of the abyss.";
                else if (boss.Exposed && !boss.FinalPhase && !boss.Status.StartsWith("It's pulling"))
                    hint = $"Its core is exposed: throw everything you have at it! ({Mathf.CeilToInt(boss.ExposedLeft)} s)";
                else if (boss.Status != "") hint = boss.Status;
                else hint = boss.Phase == 0 ? "Break the six stone petals over its core: throw stones, catch its rocks and throw them back, or crush a petal with Compression."
                    : boss.Phase == 1 ? "Break its petals again. Crusted ones take two hits; Compression crushes straight through."
                    : boss.Phase == 2 ? "Break its petals. It's faster now: watch its arms and keep moving."
                    : "Grab its petals with telekinesis and RIP them away.";
                string phase = boss.Emerging ? "The Formation" : boss.FinalPhase ? "FINAL PHASE" : $"Phase {boss.Phase + 1} of 3";
                string armour = boss.Exposed ? "Core exposed" : $"Armour {boss.PlatesLeft}/{boss.PlateCount}";
                Hud.Objective("THE FORMATION", hint, new[] { Hud.Check(false, phase), Hud.Check(boss.Exposed, armour) });
                Hud.Progress(1f - (boss.Hp - 1f) / (boss.maxHp - 1f));
                yield return null;
            }
            if (died != null) { Player.I.OnDied -= died; died = null; }
            Player.I.forgiving = true;
            StopRockSupply();
            if (!won && boss != null && !boss.Dying) Destroy(boss.gameObject);
            if (won)
            {
                Hud.Objective("THE FORMATION", "", new[] { Hud.Check(true, "Shattered") });
                Hud.Progress(1f);
            }
            yield return Wait(4.5f);   // let the shatter play out
        }

        // ---------------------------------------------------------------- the end of the chamber
        IEnumerator Collapse()
        {
            Ensure();
            CleanupBoss();
            Hud.Section("THE FRACTURE CHAMBER");
            Hud.Objective("", "", null);
            Hud.Say("The chamber is coming apart.", 3f);
            AudioDirector.SetTension(0.7f);
            ch.BeginCollapse();
            yield return Wait(2.5f);
            yield return ch.RaiseComplex(10f);
            Hud.Say("Beyond the quarry: something that was built to hold all of this.", 4f);
            yield return Wait(4f);
            AudioDirector.SetTension(0f);
        }

        // ---------------------------------------------------------------- cleanup (steps can be skipped mid-way)
        void CleanupMechanism()
        {
            foreach (var th in Throwable.All.ToArray()) if (th != null && th.keyId != null && th.keyId.StartsWith("m")) Destroy(th.gameObject);
            foreach (var c in Find.All<MechCasing>()) if (c != null) Destroy(c.gameObject);
            foreach (var f in Find.All<MechFrame>()) if (f != null) Destroy(f.gameObject);
            frame = null;
        }

        void CleanupBoss()
        {
            StopRockSupply();
            if (Player.I != null)
            {
                if (died != null) { Player.I.OnDied -= died; died = null; }
                Player.I.forgiving = true;
            }
            foreach (var f in Find.All<Formation>()) if (f != null && !f.Dying) Destroy(f.gameObject);
            foreach (var g in Find.All<GroundRupture>()) if (g != null) Destroy(g.gameObject);
            foreach (var pr in Find.All<Formation.PullRock>()) if (pr != null) Destroy(pr.gameObject);
            foreach (var p in Projectile.All.ToArray()) if (p != null && !p.fromPlayer) Destroy(p.gameObject);
        }
    }
}
