using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Level 2, The Abandoned Research Station: three repair stations inside the play area (each one brings a bank of
    /// the hall's lights back), the containment breach set piece and the Mimic (three escalating phases), Compression,
    /// and defending the unstable generator through three waves that ramp in count, mix and spacing.
    /// </summary>
    public class Level2Station : LevelBase
    {
        Station st;
        static readonly Color Amber = new Color(1f, 0.6f, 0.25f);
        readonly List<Coroutine> stationCos = new List<Coroutine>();
        /// <summary>Everything the three repair stations put on the floor; sunk back into it once power is restored.</summary>
        readonly List<Transform> stationProps = new List<Transform>();
        StnPlinth plinthA, plinthB, plinthC;
        int stationsDone;
        UnstableMachine machine;
        readonly List<Creature> live = new List<Creature>();
        int waveToken;

        protected override Func<IEnumerator>[] Steps() => new Func<IEnumerator>[] { Transition, Stations, Breach, MimicFight, Machine, Finish };

        protected override void OnBegin()
        {
            Hud.Section("LEVEL 2 · THE RESEARCH STATION");
            Hud.Accent(Palette.Red);
            if (startStep > 2) PowerSet.Compress = true;   // resumed after the breach (Compression is unlocked there)
        }
        protected override void OnEnd() { AudioDirector.SetTension(0f); }

        IEnumerator Transition()
        {
            Hud.Objective("", "", null);
            if (Env.Current != null && !(Env.Current is Station)) yield return Env.Current.FoldOut(2f);
            Cleanup.Level();
            if (st == null)
            {
                st = Env.Create<Station>("Station");
                yield return st.ConstructRoutine();
            }
            AudioDirector.SetTension(0.25f);
            yield return st.FoldIn(3.2f);
            Hud.Say("A research station, built into the rock. The power is out.", 3.5f);
            yield return Wait(2f);
        }

        void Ensure() { if (st == null) { st = Env.Create<Station>("Station"); st.Construct(); } }

        // ---------------------------------------------------------------- stations
        IEnumerator Stations()
        {
            Ensure();
            bool a = false, b = false, c = false;
            stationsDone = 0;
            stationCos.Add(StartCoroutine(StationA(() => { a = true; StationOnline(); })));
            stationCos.Add(StartCoroutine(StationB(() => { b = true; StationOnline(); })));
            stationCos.Add(StartCoroutine(StationC(() => { c = true; StationOnline(); })));
            Hud.Say("Three stations. Each one has to come back online.", 3f);
            while (!(a && b && c) && !skip)
            {
                Hud.Objective("RESTORE POWER", "Walk to each station in your space and repair it.", new[]
                {
                    Hud.Check(a, "A · Align the floating contacts"),
                    Hud.Check(b, "B · Throw the switches in the right order"),
                    Hud.Check(c, "C · Hold the machine together and reconnect it")
                });
                yield return null;
            }
            AudioDirector.SetTension(0.35f);
            yield return Wait(1.5f);
        }

        /// <summary>Each repaired station brings another bank of the hall's tubes back.</summary>
        void StationOnline()
        {
            stationsDone++;
            if (st != null) st.SetPower(stationsDone);
            if (stationsDone == 1) Hud.Say("One bank of lights back.", 2f);
        }

        void FinishStations()
        {
            foreach (var co in stationCos) if (co != null) StopCoroutine(co);
            stationCos.Clear();
            foreach (var p in new[] { plinthA, plinthB, plinthC }) if (p != null) p.Set(StnPlinth.Status.Online);
            if (st != null && st.PowerStage < 3) st.SetPower(3);
        }

        /// <summary>The consoles have done their job: they grind back into the floor one after another, leaving the
        /// hall open for the Mimic and the waves (they stood at chest height right in the line of sight).</summary>
        void RetractStations(float delay = 0f)
        {
            stationProps.RemoveAll(t => t == null);
            for (int i = 0; i < stationProps.Count; i++)
                StnSink.Begin(stationProps[i], 2.2f, 1.5f, delay + (i % 4) * 0.12f + (i / 4) * 0.35f);
            stationProps.Clear();
        }

        void Keep(Component c) { if (c != null) stationProps.Add(c.transform); }

        IEnumerator StationA(Action done)
        {
            Vector3 c = new Vector3(-0.75f, 0, 0.75f);
            plinthA = StnPlinth.Create(st.Root, c, Chest - 0.25f, "A", Amber, 0f);
            Keep(plinthA);
            while (!plinthA.Ready) yield return null;
            var rig = StnContactRig.Create(st.Root, c, Chest, Amber, new[] { 40f, 135f, 260f });
            Keep(rig);
            plinthA.Set(StnPlinth.Status.Working);
            while (!rig.AllLocked) yield return null;
            yield return new WaitForSeconds(0.3f);
            rig.Complete();
            plinthA.Set(StnPlinth.Status.Online);
            Sfx.Play(Sound.Unlock, R.TransformPoint(c + Vector3.up * Chest), 0.7f);
            done();
        }

        IEnumerator StationB(Action done)
        {
            Vector3 c = new Vector3(0, 0, 1.0f);
            plinthB = StnPlinth.Create(st.Root, c, Chest - 0.25f, "B", Amber, 0.35f);
            Keep(plinthB);
            string[] sym = { "▲", "■", "●", "◆" };
            int[] order = { 2, 0, 3, 1 };   // ● ▲ ◆ ■
            var memo = StnMemo.Create(st.Root, new Vector3(-1.75f, Eye + 0.05f, 3.1f), new Vector3(-2.05f, Eye + 0.3f, 3.05f),
                "INCIDENT MEMO 7-B\nRestart sequence for\nauxiliary bus:\n\n●   ▲   ◆   ■\n\nDo not deviate.");
            while (!plinthB.Ready) yield return null;
            var panel = StnBreaker.Create(st.Root, c, Chest, Amber);
            Keep(panel);
            var buttons = new List<PressButton>();
            for (int i = 0; i < 4; i++)
            {
                var pb = PressButton.Create(st.Root, new Vector3(c.x - 0.18f + (i % 2) * 0.36f, Chest - 0.03f + (i / 2) * 0.2f, c.z - 0.2f), Quaternion.identity, i, Amber, sym[i]);
                StnGrow.In(pb.transform, 0.4f, 0.15f + i * 0.08f);
                buttons.Add(pb);
                Keep(pb);
            }
            plinthB.Set(StnPlinth.Status.Working);
            memo.Attention(2.5f);
            int step = 0;
            foreach (var b in buttons) b.OnPressed += pb =>
            {
                if (step >= order.Length) return;                          // already restarted
                if (pb.id == order[step]) { panel.Throw(pb.id); step++; return; }
                if (Array.IndexOf(order, pb.id) < step) return;             // pressing a thrown switch again doesn't reset
                step = 0;
                foreach (var x in buttons) x.Reset();
                panel.Fail();
                memo.Attention();
                Hud.Say("Wrong order. Read the memo.", 2f);
            };
            while (step < 4) yield return null;
            yield return new WaitForSeconds(0.45f);
            panel.Complete();
            plinthB.Set(StnPlinth.Status.Online);
            Sfx.Play(Sound.Unlock, R.TransformPoint(c + Vector3.up * Chest), 0.7f);
            done();
        }

        IEnumerator StationC(Action done)
        {
            Vector3 c = new Vector3(0.75f, 0, 0.75f);
            plinthC = StnPlinth.Create(st.Root, c, Chest - 0.25f, "C", Amber, 0.7f);
            Keep(plinthC);
            while (!plinthC.Ready) yield return null;
            var cap = StnCapacitor.Create(st.Root, c, Chest, Amber);
            Keep(cap);
            Keep(cap.socket);
            plinthC.Set(StnPlinth.Status.Working);
            bool plugged = false;
            cap.socket.OnFilled += (_, __) => { plugged = true; cap.OnPlugged(); };
            while (!plugged) yield return null;
            yield return new WaitForSeconds(0.6f);
            plinthC.Set(StnPlinth.Status.Online);
            Sfx.Play(Sound.Unlock, R.TransformPoint(c + Vector3.up * Chest), 0.7f);
            done();
        }

        // ---------------------------------------------------------------- breach + mimic
        IEnumerator Breach()
        {
            Ensure();
            FinishStations();
            RetractStations(0.9f);
            Hud.Objective("CONTAINMENT 07", "Stay back from the cell.", null);
            Hud.Say("Main power restored.", 2f);
            st.BeginBreach();
            float t = 0f;
            bool said1 = false, said2 = false;
            while (!st.Breached && !skip)
            {
                t += Time.deltaTime;
                if (!said1 && t > 1.6f) { said1 = true; Hud.Say("Power surge. Containment 07 is failing.", 3f); }
                if (!said2 && t > 7.2f) { said2 = true; Hud.Say("Containment door 7 is opening.", 3f); }
                yield return null;
            }
            PowerSet.Compress = true;
            yield return Unlock("COMPRESSION", "Close both hands and bring them together fast. Crush a held stone into a dense shard, or crush armour in front of you.");
        }

        IEnumerator MimicFight()
        {
            Ensure();
            RetractStations();
            st.ForceBreached();
            st.FightLights();
            st.Klaxon(0.4f);
            PowerSet.Compress = true;
            Vector3 pos = Arena.W(0.2f, 0, 4.2f);
            var m = Mimic.Spawn(pos, Quaternion.LookRotation(Vec.FlatNorm(Arena.Feet - pos)), st.CellInside);
            bool dead = false;
            m.OnDied += () => dead = true;
            StartRockSupply(3, 0.8f, 2.6f, 1.6f);
            AudioDirector.SetTension(0.6f);
            Hud.Say("Something is coming out of the cell.", 2.5f);
            float t = 0f, phaseT = 0f, exposedSeen = 0f;
            int lastPhase = 1;
            while (!dead && !skip && m != null)
            {
                float dt = Time.deltaTime;
                t += dt; phaseT += dt;
                if (m.Exposed) exposedSeen += dt;
                if (t > 7f) st.Klaxon(0f);
                if (m.Phase != lastPhase)
                {
                    lastPhase = m.Phase;
                    phaseT = 0f;
                    Hud.Say(m.Phase == 2 ? "It's learning." : "It's moving before you do.", 2.5f);
                    AudioDirector.SetTension(m.Phase == 2 ? 0.7f : 0.85f);
                }
                Hud.Objective("THE MIMIC", MimicHint(m, t, phaseT, exposedSeen), new[]
                {
                    Hud.Check(false, m.Exposed ? "Core exposed: strike now!" : "Expose the core"),
                    Hud.Check(false, "Its hold on the station: " + new string('■', 4 - m.Phase) + new string('□', m.Phase - 1))
                });
                yield return null;
            }
            StopRockSupply();
            if (dead)
            {
                AudioDirector.SetTension(0.3f);
                yield return Wait(1.6f);
                st.SetPower(3);
                st.Beacons(0f, 70f);
                Hud.Say("Backup power. The lights are coming back.", 3f);
            }
            yield return Wait(1.5f);
        }

        static string MimicHint(Mimic m, float t, float phaseT, float exposedSeen)
        {
            if (!m.Formed) return "Something is coming out of the cell.";
            if (m.Exposed) return "Its ribs are open: throw a stone into the core.";
            if (m.WindingUp) return "It's rearing back: push it!";
            if (m.Refusing) return "It stopped copying you. Wait, then raise your hands again.";
            switch (m.Phase)
            {
                case 1:
                    if (m.Deflects >= 3 || t > 40f) return "Raise both hands high to make it expose its core, then throw. Or crush its ribs with Compression.";
                    if (exposedSeen > 0f) return "It opens when it copies your raised hands. Throw a stone into the core while it's open.";
                    return t < 16f ? "It copies your hands. Its core is shielded."
                                   : "It mirrors everything you do. What would make it open up? Raise both hands above your head.";
                case 2:
                    return phaseT < 10f ? "It's learning: it closes up again. Be quick. When it lunges and rears back, push it."
                                        : "Raise your hands, throw the moment it opens. Push it when it rears back.";
                default:
                    return "It only opens for a moment now. Time your throw, or crush the ribs.";
            }
        }

        // ---------------------------------------------------------------- the unstable machine
        struct SpawnEv
        {
            public float t, x, z;
            public CreatureKind kind;
            public int wave;
            public SpawnEv(float t, CreatureKind k, float x, float z, int wave) { this.t = t; kind = k; this.x = x; this.z = z; this.wave = wave; }
        }

        // Three waves on one clock: count 2 → 4 → 5, mix walkers → + a charger → chargers and a thrower, spacing
        // ~6 s → ~4 s → ~2.8 s, with breathers between. A spawn waits while the floor is full, so it never spikes.
        static readonly SpawnEv[] Schedule =
        {
            new SpawnEv(1.5f, CreatureKind.Walker, -0.9f, 6.0f, 0),
            new SpawnEv(7.5f, CreatureKind.Walker, 1.2f, 6.2f, 0),
            new SpawnEv(17f, CreatureKind.Walker, -1.6f, 5.8f, 1),
            new SpawnEv(20f, CreatureKind.Walker, 1.6f, 5.9f, 1),
            new SpawnEv(24.5f, CreatureKind.Charger, 0.2f, 6.6f, 1),
            new SpawnEv(29f, CreatureKind.Walker, -0.6f, 6.2f, 1),
            new SpawnEv(35f, CreatureKind.Charger, -1.4f, 6.4f, 2),
            new SpawnEv(37.5f, CreatureKind.Walker, 1.4f, 5.8f, 2),
            new SpawnEv(40f, CreatureKind.Thrower, 0.4f, 6.8f, 2),
            new SpawnEv(43f, CreatureKind.Walker, -1.8f, 6.0f, 2),
            new SpawnEv(46f, CreatureKind.Charger, 1.1f, 6.4f, 2),
        };
        const float HoldTime = 54f;
        static readonly float[] WaveStart = { 0f, 16f, 34f };
        static int MaxAlive(int wave) => wave == 0 ? 2 : 3;

        static int WaveAt(float t) => t >= WaveStart[2] ? 2 : t >= WaveStart[1] ? 1 : 0;

        static string WaveHint(int wave)
        {
            switch (wave)
            {
                case 0: return "Forms are breaking through the floor. Stop them reaching the generator.";
                case 1: return "More of them. Push a charger in mid-charge to crack its armour.";
                default: return "The last wave. Block thrown stones with a Rock Shield. Keep it alive.";
            }
        }

        IEnumerator Machine()
        {
            Ensure();
            foreach (var mm in Find.All<Mimic>()) if (mm != null) mm.Dismiss();   // a skipped fight
            st.ForceBreached();
            st.Klaxon(0f);
            st.PapersFollow(null, 0f);
            if (st.PowerStage < 3) st.SetPower(3);
            st.Beacons(0f, 70f);
            Hud.Say("The station's generator is failing. Keep it alive.", 3f);
            AudioDirector.SetTension(0.45f);
            int attempt = 0;
            while (!skip)
            {
                machine = UnstableMachine.Spawn(st.Root, new Vector3(0, 0, 2.6f));
                machine.damageScale = attempt == 0 ? 1f : attempt == 1 ? 0.8f : 0.65f;   // the station reinforces it each time
                while (machine != null && !machine.Ready && !skip)
                {
                    Hud.Objective("UNSTABLE MACHINE", "The generator is coming up.", null);
                    yield return null;
                }
                if (skip) break;
                StartRockSupply(4, 0.7f, 2.0f, 1.8f);
                int token = ++waveToken;
                float t = 0f;
                int next = 0, wave = -1, pending = 0;
                live.Clear();
                while (t < HoldTime && machine.Alive && !skip)
                {
                    t += Time.deltaTime;
                    live.RemoveAll(cr => cr == null || !cr.Alive);
                    int w = WaveAt(t);
                    if (w != wave)
                    {
                        wave = w;
                        Hud.Say(w == 0 ? "They're coming for the generator." : w == 1 ? "Second wave." : "Last wave.", 2f);
                        AudioDirector.ForceCombat(5f);
                        AudioDirector.SetTension(0.45f + w * 0.15f);
                        if (w == 2) AudioDirector.Stinger("stg_engage", 0.6f);
                    }
                    while (next < Schedule.Length && t >= Schedule[next].t && live.Count + pending < MaxAlive(Schedule[next].wave))
                    {
                        var ev = Schedule[next++];
                        pending++;
                        StartCoroutine(SpawnWithPortent(ev, token, () => pending--));
                    }
                    Hud.Objective("UNSTABLE MACHINE", WaveHint(wave), new[]
                    {
                        Hud.Check(false, $"Hold out: {Mathf.CeilToInt(HoldTime - t)} s"),
                        Hud.Check(false, $"Generator: {Mathf.CeilToInt(machine.health)}%"),
                        Hud.Check(false, $"Wave {wave + 1} of 3")
                    });
                    Hud.Progress(t / HoldTime);
                    yield return null;
                }
                waveToken++;   // cancels portents still in progress
                StopRockSupply();
                if (machine.Alive || skip)
                {
                    // Held: the generator stabilises and its discharge shatters whatever is left.
                    machine.Stabilise();
                    yield return Wait(0.2f);
                    foreach (var cr in live) Shatter(cr, machine.transform.position);
                    live.Clear();
                    Sfx.Play(Sound.Unlock, HandInput.Head.position, 1f);
                    Hud.Say("The generator is stable.", 2.5f);
                    AudioDirector.SetTension(0.2f);
                    yield return Wait(1.5f);
                    break;
                }
                // Lost: the overload takes the remaining forms with it, then the station brings up a new one.
                machine.Overload();
                yield return Wait(1.2f);
                foreach (var cr in live) Shatter(cr, machine.transform.position);
                live.Clear();
                Hud.Say("It's gone. The station resets it. Again.", 3f);
                yield return Wait(2.2f);
                if (machine != null) Destroy(machine.gameObject);
                attempt++;
                yield return Wait(0.8f);
            }
        }

        IEnumerator SpawnWithPortent(SpawnEv ev, int token, Action onDone)
        {
            Vector3 pos = R.TransformPoint(new Vector3(ev.x, 0, ev.z));
            var p = StnPortent.Spawn(pos, Palette.Red, ev.kind == CreatureKind.Charger ? 1.8f : 1.5f);
            if (ev.kind == CreatureKind.Charger) Sfx.Play(Sound.Thump, pos, 0.7f, 0.5f);
            while (p != null && !p.Done && token == waveToken) yield return null;
            onDone();
            if (token != waveToken || machine == null || !machine.Alive) yield break;
            var c = Creature.Spawn(ev.kind, pos, Palette.Red);
            c.targetOverride = machine.transform;
            c.targetDamage = machine;
            live.Add(c);
        }

        static void Shatter(Creature c, Vector3 from)
        {
            if (c == null) return;
            if (c.Alive) c.Damage(99, c.AimPoint, Vec.FlatNorm(c.transform.position - from));
            if (c != null && c.Alive)
            {
                // still rising out of the floor: it collapses back into dust
                Impact.Spawn(c.transform.position + Vector3.up, Vector3.up, Palette.Red, ImpactKind.Energy, 1f);
                Destroy(c.gameObject);
            }
        }

        IEnumerator Finish()
        {
            // A skipped generator fight: clear what's left.
            foreach (var cr in live) Shatter(cr, machine != null ? machine.transform.position : HandInput.Head.position);
            live.Clear();
            foreach (var mm in Find.All<Mimic>()) if (mm != null) mm.Dismiss();
            if (machine != null && machine.Alive && !machine.Stable) machine.Stabilise();
            StopRockSupply();
            AudioDirector.SetTension(0f);
            Hud.Toast("LEVEL 2 COMPLETE", "Unlocked: Compression", 4f);
            yield return Wait(2.5f);
            if (st != null) yield return st.FoldOut(2.5f);
        }
    }
}
