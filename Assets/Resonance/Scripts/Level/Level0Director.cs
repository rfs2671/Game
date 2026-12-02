using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Resonance
{
    /// <summary>
    /// Level 0, The Quarry: the training sequence from the design doc.
    /// Walk → touch → grab → throw → push → shield → block → return fire → door puzzle →
    /// three encounters (walker, charger, thrower) → collapse → hold the passage → escape.
    /// All positions are arena-local metres: x right, y up from the floor, z forward. The room is |x|,|z| ≤ 1.
    /// </summary>
    public class Level0Director : LevelBase
    {
        protected override Func<IEnumerator>[] Steps() => new Func<IEnumerator>[]
        {
            Fracture, Walk, Touch, Grab, Throw, Push, Shield, Block, ReturnFire, Door,
            WalkerFight, ChargerFight, ThrowerFight, Collapse, Escape, Complete
        };

        protected override void OnBegin()
        {
            Hud.Accent(Palette.Yellow);
            Quarry.Create(R);
            if (startStep > 0) Quarry.I.Reveal();
            PowerSet.Telekinesis = startStep > 3;
            PowerSet.Push = startStep > 5;
            PowerSet.Shield = startStep > 6;
        }

        T Keep<T>(T c) where T : Component => c;

        // ---------------------------------------------------------------- steps
        IEnumerator Fracture()
        {
            Hud.Section("THE QUARRY");
            Hud.Objective("", "", null);
            Quarry.I.Reveal();
            yield return new WaitForSeconds(2.4f);
            Hud.Say("Your hands aren't weapons. They're instruments.", 3.5f);
            Hud.Say("Learn to control what answers them.", 3.5f);
            yield return new WaitForSeconds(5f);
        }

        IEnumerator Walk()
        {
            Build.Box("Pedestal", Mats.Stone(Palette.StoneLight, Palette.Blue * 0.03f, Surface.Cliff, 0.18f, Palette.Blue * 0.15f, 0f, Palette.Blue * 1.2f), R,
                new Vector3(0, (Chest - 0.08f) * 0.5f, 0.75f), new Vector3(0.32f, Chest - 0.08f, 0.32f), true);
            var mineral = new GameObject("Mineral");
            mineral.transform.SetParent(R, false);
            mineral.transform.localPosition = new Vector3(0, Chest + 0.03f, 0.75f);
            Crystal.Cluster(mineral.transform, Vector3.zero, 0.17f, Palette.Blue, 5);
            var glow = Build.Particles("MineralGlow", mineral.transform, Palette.Blue, 0.05f, 0.05f, 1f, 20f, 0.05f, true);
            glow.Play();
            var touch = mineral.AddComponent<Touchable>();
            touch.glow = glow;
            touch.glowLight = mineral.AddComponent<Light>();
            touch.glowLight.type = LightType.Point;
            touch.glowLight.color = Palette.Blue;
            touch.glowLight.range = 1.2f;
            touch.glowLight.intensity = 0.6f;
            touch.glowLight.shadows = LightShadows.None;

            Hud.Objective("WALK", "Step forward to the pedestal.", null);
            yield return Until(() => Arena.HeadLocal.z > 0.3f && Mathf.Abs(Arena.HeadLocal.x) < 0.7f);
        }

        IEnumerator Touch()
        {
            var t = Find.One<Touchable>();
            // The mineral can be touched while still walking up to it: count a touch that already happened.
            bool touched = t == null || t.Touched;
            if (t != null) t.OnTouched += () => touched = true;
            Hud.Objective("TOUCH", "Reach out and touch the glowing mineral.", null);
            yield return Until(() => touched);
            Hud.Say("It answered you. Good.", 2.5f);
            yield return new WaitForSeconds(1f);
        }

        IEnumerator Grab()
        {
            PowerSet.Telekinesis = true;
            Hud.Section("TRAINING 01");
            Hud.Toast("TELEKINESIS", "Grab and throw objects", 3f);
            Vector3[] spots = { new Vector3(-0.7f, 0, 2.2f), new Vector3(0, 0, 2.6f), new Vector3(0.7f, 0, 2.2f) };
            foreach (var s in spots)
            {
                Build.Box("Slab", Mats.Stone(Palette.Stone, Palette.Blue * 0.02f, Surface.Concrete), R, s + new Vector3(0, 0.4f, 0), new Vector3(0.5f, 0.8f, 0.5f), true);
                Throwable.Create(R.TransformPoint(s + new Vector3(0, 0.95f, 0)), 0.22f);
            }
            Hud.Objective("TELEKINESIS", "Aim at a stone and pinch your thumb and index finger to lift it.", null);
            yield return Until(() => HandPowers.All.Exists(h => h.Holding));
        }

        IEnumerator Throw()
        {
            int broken = 0;
            Vector3[] spots = { new Vector3(-1.3f, Eye, 5f), new Vector3(0, Eye + 0.3f, 5.6f), new Vector3(1.3f, Eye, 5f) };
            foreach (var s in spots) Crystal.Create(R.TransformPoint(s)).OnBroken += _ => broken++;
            StartRockSupply(3);
            while (broken < 3 && !skip)
            {
                Hud.Objective("TELEKINESIS", "Move your hand toward a crystal and release the pinch to throw.",
                    new[] { Hud.Check(false, $"Shatter the crystals ({broken}/3)") });
                Hud.Progress(broken / 3f);
                yield return null;
            }
        }

        IEnumerator Push()
        {
            PowerSet.Push = true;
            Hud.Toast("FORCE PUSH", "Open your palm and thrust", 3f);
            var stack = new List<Throwable>();
            var start = new List<Vector3>();
            Vector3[] spots =
            {
                new Vector3(-0.4f, 0.2f, 2.9f), new Vector3(0, 0.2f, 2.9f), new Vector3(0.4f, 0.2f, 2.9f),
                new Vector3(-0.2f, 0.6f, 2.9f), new Vector3(0.2f, 0.6f, 2.9f), new Vector3(0, 1.0f, 2.9f)
            };
            foreach (var s in spots)
            {
                var t = Throwable.Create(R.TransformPoint(s), 0.36f, false, 0);
                t.transform.rotation = R.rotation;
                stack.Add(t);
                start.Add(t.transform.position);
            }
            yield return new WaitForSeconds(0.8f);
            int moved = 0;
            while (moved < 3 && !skip)
            {
                moved = 0;
                for (int i = 0; i < stack.Count; i++)
                    if (stack[i] != null && Vector3.Distance(stack[i].transform.position, start[i]) > 0.6f) moved++;
                Hud.Objective("FORCE PUSH", "Open your palm toward the stack and thrust it forward.",
                    new[] { Hud.Check(moved >= 3, "Knock the stack down") });
                yield return null;
            }
            Hud.Say("Push with both hands at once for a heavier wave.", 3.5f);
        }

        IEnumerator Shield()
        {
            PowerSet.Shield = true;
            Hud.Toast("ROCK SHIELD", "Raise an open palm and hold it still", 3f);
            float held = 0;
            while (held < 1.2f && !skip)
            {
                held = HandPowers.All.Exists(h => h.ShieldUp) ? held + Time.deltaTime : 0;
                Hud.Objective("ROCK SHIELD", "Raise an open palm toward the quarry and hold it still.", null);
                Hud.Progress(held / 1.2f);
                yield return null;
            }
        }

        Launcher launcher;

        IEnumerator Block()
        {
            launcher = Keep(Launcher.Spawn(Arena.W(0, 0, 6.5f), R.rotation));
            int blocked = 0;
            Action onBlock = () => blocked++;
            Projectile.OnBlocked += onBlock;
            Hud.Say("Something in the quarry has noticed you.", 3f);
            yield return new WaitForSeconds(2f);
            launcher.firing = true;
            while (blocked < 3 && !skip && launcher != null)
            {
                Hud.Objective("ROCK SHIELD", "Block the machine's projectiles with your shield.",
                    new[] { Hud.Check(false, $"Block ({blocked}/3)") });
                Hud.Progress(blocked / 3f);
                yield return null;
            }
            Projectile.OnBlocked -= onBlock;
        }

        IEnumerator ReturnFire()
        {
            while (launcher != null && launcher.Alive && !skip)
            {
                Hud.Objective("ROCK SHIELD", "Every blocked shot charges the shield. Thrust your palm to blast it at the machine.",
                    new[] { Hud.Check(false, "Destroy the machine") });
                yield return null;
            }
            if (launcher != null && launcher.Alive) Destroy(launcher.gameObject);
            Hud.Say("Hold the shield to defend. Blast it to break their footing. Throw stone to wound.", 4f);
            yield return new WaitForSeconds(1.5f);
        }

        IEnumerator Door()
        {
            var door = StoneDoor.Spawn(Arena.W(0, 0, 4.6f), R.rotation);
            Vector3[] spots = { new Vector3(-1.7f, 0, 3.2f), new Vector3(1.7f, 0, 3.2f) };
            foreach (var s in spots)
            {
                Build.Box("Plinth", Mats.Stone(Palette.Stone, Palette.Yellow * 0.05f, Surface.Concrete, 0.18f, Palette.Yellow * 0.15f), R, s + new Vector3(0, 0.25f, 0), new Vector3(0.6f, 0.5f, 0.6f), true);
                Throwable.Create(R.TransformPoint(s + new Vector3(0, 0.75f, 0)), 0.3f, true).damage = 0;
            }
            Hud.Say("A sealed door. It wants something back.", 3f);
            while (!door.Open && !skip)
            {
                string hint = door.Ready ? "Both keys are set. Force Push the door open."
                    : "Lift the yellow keystones into the sockets on the door frame. Move your hand closer or further to adjust distance.";
                Hud.Objective("THE DOOR", hint, new[]
                {
                    Hud.Check(door.Ready, $"Place the keystones ({door.Filled}/2)"),
                    Hud.Check(false, "Push the door open")
                });
                yield return null;
            }
            yield return new WaitForSeconds(2f);
        }

        IEnumerator FightL0(CreatureKind kind, string title, string hint, Color core)
        {
            Hud.Section("TRAINING 02");
            if (rockSupply == null) StartRockSupply(4);
            // The three training forms each push a little harder than the one before.
            Creature.Difficulty = kind == CreatureKind.Walker ? 0.7f : kind == CreatureKind.Charger ? 0.75f : 0.8f;
            Hud.Say("The cracks are waking up.", 2.5f);
            yield return Fight(kind, new Vector3(UnityEngine.Random.Range(-1f, 1f), 0, 7f), title, hint, core);
        }

        IEnumerator WalkerFight() => FightL0(CreatureKind.Walker, "EMERGENT FORM",
            "Throw stones at its glowing core to wound it. Push it back when it rears up to strike, or keep the stone cover between you.", Palette.Yellow);

        IEnumerator ChargerFight() => FightL0(CreatureKind.Charger, "ARMOURED FORM",
            "Stones glance off its armour. Push it as it charges, or let it ram the cover, then throw at the exposed core.", Palette.Yellow);

        IEnumerator ThrowerFight() => FightL0(CreatureKind.Thrower, "DISTANT FORM",
            "Duck behind cover or raise your shield to catch its rocks, blast the shield back at it, then finish it with thrown stone.", Palette.Yellow);

        IEnumerator Collapse()
        {
            StopRockSupply();
            Hud.Section("THE QUARRY");
            Quarry.I.Collapse();
            Hud.Say("The quarry is closing. You won't beat what's coming. Hold the way open.", 4f);
            StoneHand.Spawn(Quarry.I.transform);
            if (Arena.HeadLocal.z > 0.35f)
            {
                Hud.Objective("STEP BACK", "Step back to the centre of your space.", null);
                yield return Until(() => Arena.HeadLocal.z < 0.15f);
            }
            var passage = Passage.Spawn(Quarry.I.transform);
            while (passage.Progress < 1f && !skip)
            {
                Hud.Objective("HOLD THE PASSAGE", passage.Holding ? "Hold steady…" : "Raise BOTH open palms toward the walls and hold them still.",
                    new[] { Hud.Check(false, "Keep the passage open") });
                Hud.Progress(passage.Progress);
                yield return null;
            }
            Sfx.Play(Sound.Chime, HandInput.Head.position, 1f);
        }

        IEnumerator Escape()
        {
            Hud.Objective("ESCAPE", "Walk forward into the light.", null);
            yield return Until(() => Arena.HeadLocal.z > 0.6f);
            Build.Burst(HandInput.Head.position + HandInput.Head.forward * 0.6f, Palette.White, 300, 4f, 0.06f);
            Sfx.Play(Sound.Thump, HandInput.Head.position, 1f);
        }

        IEnumerator Complete()
        {
            Hud.Toast("LEVEL 0 COMPLETE", "Unlocked: Telekinesis · Force Push · Rock Shield", 5f);
            Sfx.Play(Sound.Unlock, HandInput.Head.position, 1f);
            Hud.Objective("", "", null);
            yield return Wait(4f);
        }
    }
}
