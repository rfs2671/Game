using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Level 1, The Survey Tunnels. Sections slide toward the player so the whole level fits a 2 x 2 m room:
    /// control panel (restores the lamps) → three energy cores (power runs to the gate, which strains and brings the
    /// roof down on itself) → jammed gate (clear the rock, two-hand push) → dark section: the lamps die, the hand light
    /// finds the survey marks, the lurkers come one, then another, then two → gravity room bridge for the drone, which
    /// opens the shutter → three-pillar beam puzzle, staged reactor power-up → fold → Gravity Pull.
    /// Every prop is built with the tunnel, so it folds in with it instead of appearing later.
    /// </summary>
    public class Level1Tunnels : LevelBase
    {
        Tunnels tun;
        static readonly Color Cyan = new Color(0.4f, 0.9f, 1f);
        static readonly Color EyeCol = Color.Lerp(new Color(0.4f, 0.9f, 1f), Palette.White, 0.25f);

        // props (built once with the tunnel)
        TunnelProps.Console console;
        readonly List<PressButton> buttons = new List<PressButton>();
        TunnelProps.Board board;
        readonly List<Throwable> cells = new List<Throwable>();
        Sparker jamSparks;
        JammedGate gate;
        readonly List<Throwable> gateRocks = new List<Throwable>();
        readonly List<TunnelProps.Mark> marks = new List<TunnelProps.Mark>();
        Drone drone;
        readonly List<Throwable> floaters = new List<Throwable>();
        BeamEmitter beam;
        Reactor reactor;

        protected override Func<IEnumerator>[] Steps() => new Func<IEnumerator>[]
        {
            Transition, ControlPanel, Cores, Gate, DarkSection, GravityRoom, BeamPuzzle, GravityPull
        };

        protected override void OnBegin()
        {
            Hud.Section("LEVEL 1 · THE SURVEY TUNNELS");
            Hud.Accent(Cyan);
            Player.I.forgiving = true;
        }

        protected override void OnEnd() { AudioDirector.SetTension(0f); }

        IEnumerator Transition()
        {
            Hud.Objective("", "", null);
            AudioDirector.SetTension(0.15f);
            if (Quarry.I != null) yield return Quarry.I.FoldOut(2.5f);
            Cleanup.Level();
            PlaceBasics();
            yield return tun.FoldIn(3.2f);
            Hud.Say("An old survey facility. Nobody has worked here in a very long time.", 4f);
            yield return Wait(2f);
        }

        void PlaceBasics()
        {
            if (tun != null) return;
            tun = Env.Create<Tunnels>("Tunnels");
            tun.Construct();
            BuildProps();
            bool fresh = StepIndex <= 1;
            // Before the restart only the emergency circuit runs: lamps at a dim, faulty glow, beacons sweeping.
            tun.SetPower(fresh ? 0.38f : 1f, 0f, true);
            tun.SetBeacons(fresh);
            if (tun.generatorFan) tun.generatorFan.speed = tun.generatorFan.target = fresh ? 25f : 420f;
            if (!fresh) foreach (var b in buttons) b.latched = true;
            if (StepIndex > 2) for (int i = 0; i < cells.Count && i < board.sockets.Count; i++) { ReleaseCell(cells[i]); board.sockets[i].Fill(cells[i]); TunnelProps.BoardSlotLit(board, i); }
            if (StepIndex > 3) gate.SetOpen();
            if (StepIndex > 5) StartCoroutine(tun.OpenShutter());
        }

        /// <summary>Snap the tunnel to a section if it isn't there yet (debug start, or a skipped step).</summary>
        void At(float z)
        {
            if (tun != null && tun.Root.localPosition.z > -z + 0.05f) tun.Root.localPosition = new Vector3(0, 0, -z);
        }

        void BuildProps()
        {
            var T = tun.Root;
            // control console with the three restart buttons
            console = TunnelProps.BuildConsole(T, Chest, 0.62f);
            string[] labels = { "I", "II", "III" };
            for (int i = 0; i < 3; i++)
                buttons.Add(PressButton.Create(T, console.ButtonLocal(-0.22f + i * 0.22f), console.deskRot, i, Cyan, labels[i]));

            // power board, the ceiling junction and the three cells
            board = TunnelProps.BuildBoard(T, new Vector3(0, 1.5f, 2.6f));
            TunnelProps.BuildJunction(T, new Vector3(0.2f, 2.55f, 5.0f));
            TunnelKit.Part("Crate", TunnelKit.Bevel(new Vector3(0.6f, 0.42f, 0.5f), 0.025f), Mats.Lit(new Color(0.3f, 0.24f, 0.16f), Color.black, 0.2f), T,
                new Vector3(-1.62f, 0.21f, 3.55f), Quaternion.Euler(0, 24, 0));
            TunnelKit.Part("CrateLid", TunnelKit.Bevel(new Vector3(0.62f, 0.04f, 0.52f), 0.01f), Mats.Lit(new Color(0.3f, 0.24f, 0.16f), Color.black, 0.2f), T,
                new Vector3(-1.15f, 0.04f, 3.1f), Quaternion.Euler(4, 70, 8));
            Vector3[] cellAt = { new Vector3(-1.2f, 0.12f, 3.4f), new Vector3(1.3f, 1.25f, 4.4f), new Vector3(0.2f, 2.55f, 5.0f) };
            Quaternion[] cellRot = { Quaternion.Euler(84, 20, 0), Quaternion.Euler(90, 70, 0), Quaternion.Euler(80, 20, 0) };
            for (int i = 0; i < 3; i++)
            {
                var c = TunnelProps.BuildCell(tun.T(cellAt[i].x, cellAt[i].y, cellAt[i].z), T.rotation * cellRot[i]);
                c.rb.isKinematic = true;
                c.transform.SetParent(T, true);
                cells.Add(c);
            }
            cells[2].GetComponent<TunnelProps.CellGlow>().unstable = 1f;
            var js = new GameObject("JamSparks");
            js.transform.SetParent(T, false);
            js.transform.localPosition = new Vector3(0.2f, 2.68f, 5.0f);
            js.transform.localRotation = Quaternion.LookRotation(Vector3.down + Vector3.back * 0.3f);
            jamSparks = js.AddComponent<Sparker>();
            jamSparks.color = Cyan; jamSparks.minGap = 1.4f; jamSparks.maxGap = 3.5f; jamSparks.volume = 0.16f;

            gate = JammedGate.Create(T, new Vector3(0, 1.6f, 6.6f));
            gate.cleared = GateCleared;

            // survey marks in the dark (invisible until the hand light finds them)
            Vector3[] markAt = { new Vector3(-1.98f, 1.6f, 8.7f), new Vector3(1.98f, 1.45f, 9.6f), new Vector3(-1.98f, 1.85f, 10.5f) };
            int[] glyph = { GlyphTex.Benchmark, GlyphTex.Tally, GlyphTex.Eye };
            for (int i = 0; i < 3; i++) marks.Add(TunnelProps.BuildMark(T, markAt[i], glyph[i], i));

            // gravity room: ledges, the drone asleep on ledge A, rocks adrift
            TunnelProps.BuildLedge(T, new Vector3(-1.6f, 0.45f, 16.5f), 1f);
            TunnelProps.BuildLedge(T, new Vector3(1.6f, 0.45f, 16.5f), -1f);
            drone = Drone.Spawn(tun.T(-1.6f, 1.05f, 16.5f));
            drone.transform.SetParent(T, true);
            drone.transform.localRotation = Quaternion.Euler(0, 90, 0);
            var rng = new System.Random(21);
            var floatGroup = new GameObject("AdriftRocks").transform;   // Floaty keeps its Start pose: the fold moves the group
            floatGroup.SetParent(T, false);
            for (int i = 0; i < 6; i++)
            {
                var p = new Vector3(-1.5f + (float)rng.NextDouble() * 3f, 1.4f + (float)rng.NextDouble() * 1.4f, 17.5f + (float)rng.NextDouble() * 2f);
                var t = Throwable.Create(tun.T(p.x, p.y, p.z), 0.32f, false, i * 7 + 3);
                t.rb.isKinematic = true;
                t.isKey = true;                 // spared by ClearLooseStones until the room is reached
                t.canGrab = () => false;
                t.transform.SetParent(floatGroup, true);
                var f = t.gameObject.AddComponent<Floaty>(); f.amp = 0.12f; f.speed = 0.3f + i * 0.05f; f.spin = 10f;
                floaters.Add(t);
            }

            // reactor hall: emitter, three mirror pillars, the reactor, hidden marks on the end wall
            reactor = Reactor.Create(T, new Vector3(1.2f, 0f, 23.15f));
            beam = BeamEmitter.Create(T, new Vector3(-1.25f, 1.4f, 22.5f), Quaternion.Euler(0, 90, 0));
            beam.receiver = reactor.transform;
            var stone = Mats.Stone(new Color(0.28f, 0.29f, 0.32f), Palette.Blue * 0.03f, Surface.Concrete);
            // correct yaws are 135/135/45 (mod 180); start them wrong
            Vector3[] at = { new Vector3(0, 1.4f, 22.5f), new Vector3(0, 1.4f, 25.5f), new Vector3(1.2f, 1.4f, 25.5f) };
            float[] startYaw = { 0f, 90f, 157.5f };
            float[] correct = { 135f, 135f, 45f };
            for (int i = 0; i < 3; i++)
            {
                BeamMirror.CreatePillar(T, at[i], startYaw[i], i, stone);
                // Hidden mark on the end wall: an arrow giving the face angle, with dots naming the pillar. Only
                // readable from one part of the room.
                var hint = new GameObject("Hint" + i);
                hint.transform.SetParent(T, false);
                hint.transform.localPosition = new Vector3(at[i].x, 2.75f, 27.37f);
                var arrow = new GameObject("Arrow").transform;
                arrow.SetParent(hint.transform, false);
                arrow.localRotation = Quaternion.Euler(0, 0, -correct[i] + 90f);
                GlyphTex.Quad("ArrowPaint", GlyphTex.Arrow, arrow, Vector3.zero, Quaternion.identity, new Vector2(0.7f, 0.7f), Palette.Yellow);
                GlyphTex.Quad("DotsPaint", GlyphTex.Dot1 + i, hint.transform, new Vector3(0, -0.48f, 0), Quaternion.identity, new Vector2(0.4f, 0.15f), Palette.Yellow);
                var vr = hint.AddComponent<ViewReveal>();
                vr.minX = i == 0 ? -1.2f : i == 1 ? -0.35f : 0.35f;
                vr.maxX = i == 0 ? -0.35f : i == 1 ? 0.35f : 1.2f;
                vr.color = Palette.Yellow * 0.9f;
            }
        }

        bool GateCleared()
        {
            foreach (var r in gateRocks)
                if (r != null && Mathf.Abs(tun.Root.InverseTransformPoint(r.transform.position).z - 6.2f) < 0.9f) return false;
            return true;
        }

        void ReleaseCell(Throwable c)
        {
            if (c == null || c.locked) return;
            c.transform.SetParent(null, true);
            c.rb.isKinematic = false;
            c.spawnPoint = c.transform.position;
        }

        // ---------------------------------------------------------------- control panel
        IEnumerator ControlPanel()
        {
            PlaceBasics();
            At(0f);
            int next = 0;
            foreach (var b in buttons)
                b.OnPressed += pb =>
                {
                    if (next >= 3) return;
                    if (pb.id == next)
                    {
                        next++;
                        if (console != null && pb.id < console.leds.Count) TunnelKit.Additive(console.leds[pb.id], Cyan);
                    }
                    else
                    {
                        next = 0;
                        foreach (var x in buttons) x.Reset();
                        Sfx.Play(Sound.Hurt, pb.transform.position, 0.4f, 1.5f);
                        if (console != null && console.text) console.text.text = "SURVEY GRID 04\nSEQUENCE FAULT";
                        if (console != null) foreach (var l in console.leds) TunnelKit.Additive(l, TunnelProps.Amber * 0.25f);
                    }
                };
            while (next < 3 && !skip)
            {
                for (int i = 0; i < 3; i++) buttons[i].SetHint(i == next);
                Hud.Objective("CONTROL PANEL", "Reach out and press the panel's buttons in order: I, II, III.",
                    new[] { Hud.Check(next >= 3, $"Restart the panel ({next}/3)") });
                yield return null;
            }
            foreach (var b in buttons) b.SetHint(false);
            // Payoff: the console wakes, the breakers thump, and the lamps come on down the tunnel.
            Vector3 cp = tun.T(0, Chest, 0.8f);
            Sfx.Play(Sound.LightOn, cp, 1f);
            StartCoroutine(TunnelProps.ConsoleOnline(console));
            yield return Wait(0.5f);
            Sfx.Play(Sound.Thump, tun.T(1.5f, 2f, 3f), 0.7f, 0.6f);
            Sfx.Play(Sound.Rumble, tun.T(0, 2f, 8f), 0.5f, 1.4f);
            Feel.Shake(0.004f);
            tun.SetPower(1f, 0.11f);
            if (tun.generatorFan) tun.generatorFan.target = 420f;
            yield return Wait(1.6f);
            tun.SetBeacons(false);
            Hud.Say("Partial power. Three energy cores are missing from the board.", 3.5f);
            yield return Wait(1f);
        }

        // ---------------------------------------------------------------- energy cores
        IEnumerator Cores()
        {
            PlaceBasics();
            At(0f);
            AudioDirector.SetTension(0.2f);
            ReleaseCell(cells[0]);
            ReleaseCell(cells[1]);
            var jammed = cells[2];
            if (jammed != null && !jammed.locked)
            {
                jammed.tearable = true;      // jammed in the ceiling pipes: rip it out
                jammed.OnTorn += t =>
                {
                    if (jamSparks) Destroy(jamSparks.gameObject);
                    var glow = t.GetComponent<TunnelProps.CellGlow>(); if (glow) glow.unstable = 0f;
                    Vector3 p = tun.T(0.2f, 2.72f, 5.0f);
                    Impact.Sparks(p, Vector3.down, Cyan, 60, 3f);
                    Feel.Flash(p, Cyan, 3f, 3f, 0.2f);
                    Sfx.Play(Sound.Crack, p, 0.9f, 0.9f);
                    TunnelsFxUtil.DustFall(p + Vector3.up * 0.2f, 1f, 0.8f);
                    SteamVent.Create(tun.Root, new Vector3(0.05f, 2.75f, 5.0f), new Vector3(-0.3f, -1f, -0.4f), new Color(0.55f, 0.7f, 0.85f, 0.16f)).Burst(2.5f);
                };
            }
            int filled = 0;
            for (int i = 0; i < board.sockets.Count; i++)
            {
                int idx = i;
                if (board.sockets[i].Filled) { filled++; continue; }
                board.sockets[i].OnFilled += (s, __) =>
                {
                    filled++;
                    TunnelProps.BoardSlotLit(board, idx);
                    Feel.Flash(s.transform.position - s.transform.forward * 0.2f, Cyan, 2.5f, 2f, 0.3f);
                };
            }
            // Make every loose core findable (a column of light, a glow and a ping you can hear), and guide the
            // player to the nearest one if they get stuck.
            string[] places = { "on the floor beside the old crate", "on top of the generator", "jammed in the ceiling pipes" };
            var targets = new List<Guide.Target>();
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                if (c == null || c.locked) continue;
                TunnelProps.CoreBeacon.Attach(c);
                Vector3 home = c.transform.position;
                string place = i < places.Length ? places[i] : "";
                targets.Add(new Guide.Target(() => c == null || c.locked, () => c.transform.position,
                    () => c != null && Vector3.Distance(c.transform.position, home) < 0.6f ? place : ""));
            }
            Guide.Begin("A core", targets.ToArray());
            while (filled < 3 && !skip)
            {
                Hud.Objective("ENERGY CORES", "Three glowing cores: one on the floor by the old crate (left), one on top of the generator (right), one jammed in the ceiling pipes overhead (grab it and tear it free). Lift each and set it into the board.",
                    new[] { Hud.Check(filled >= 3, $"Insert cores ({filled}/3)") });
                Hud.Progress(filled / 3f);
                yield return null;
            }
            Hud.Progress(-1);
            // Power runs from the board, along the tray, to the gate motor... which tries, and fails.
            Sfx.Play(Sound.Unlock, tun.T(0, 1.5f, 2.6f), 0.9f);
            bool arrived = false;
            TravelPulse.Spawn(tun.Root, board.feed, Cyan, 3.2f, 0.35f, () => arrived = true);
            float wait = 0f;
            while (!arrived && wait < 4f && !skip) { wait += Time.deltaTime; yield return null; }
            yield return gate.Strain();
            AudioDirector.SetTension(0.3f);
            yield return CaveIn();
            Hud.Say("The gate tried to open. The roof came down on it.", 3f);
            yield return Wait(1f);
        }

        /// <summary>Rock shaken loose by the gate motor drops in front of it.</summary>
        IEnumerator CaveIn()
        {
            Sfx.Play(Sound.Rumble, tun.T(0, 3f, 6.2f), 1f, 0.9f);
            Feel.Shake(0.01f);
            for (int i = 0; i < 6 && !skip; i++)
            {
                float x = -1.3f + i * 0.52f + UnityEngine.Random.Range(-0.12f, 0.12f);
                var p = tun.T(x, 2.85f, 6.05f + UnityEngine.Random.Range(-0.12f, 0.08f));
                gateRocks.Add(Throwable.Create(p, UnityEngine.Random.Range(0.3f, 0.45f)));
                TunnelsFxUtil.DustFall(p + Vector3.up * 0.2f, 0.8f, 0.6f);
                Sfx.Play(Sound.Debris, p, 0.6f, UnityEngine.Random.Range(0.8f, 1.1f));
                yield return Wait(0.14f);
            }
            yield return Wait(0.6f);
            Impact.Dust(tun.T(0, 0.2f, 6.1f), 2f);
        }

        // ---------------------------------------------------------------- jammed gate
        IEnumerator Gate()
        {
            PlaceBasics();
            At(0f);
            AudioDirector.SetTension(0.3f);
            gate.armed = true;
            if (gateRocks.Count == 0)
                for (int i = 0; i < 6; i++)
                    gateRocks.Add(Throwable.Create(tun.T(UnityEngine.Random.Range(-1.4f, 1.4f), 0.3f + (i % 2) * 0.35f, 6.2f), UnityEngine.Random.Range(0.3f, 0.45f)));
            while (!gate.Open && !skip)
            {
                int left = 0;
                foreach (var r in gateRocks) if (r != null && Mathf.Abs(tun.Root.InverseTransformPoint(r.transform.position).z - 6.2f) < 0.9f) left++;
                Hud.Objective("THE GATE", left > 0 ? "Pull the fallen rocks away from the gate." : "Thrust both palms at once to force it open.",
                    new[] { Hud.Check(left == 0, $"Clear the rocks ({gateRocks.Count - left}/{gateRocks.Count})"), Hud.Check(false, "Two-handed push") });
                yield return null;
            }
            yield return Wait(2.2f);
            ClearLooseStones();
            yield return tun.Advance(7f);
        }

        // ---------------------------------------------------------------- dark section
        IEnumerator DarkSection()
        {
            PlaceBasics();
            At(7f);
            AudioDirector.SetTension(0.35f);
            // The power fails down the tunnel, lamp by lamp.
            tun.SetSectionDark(true);
            Sfx.Play(Sound.Thump, tun.T(0, 3f, 12f), 0.6f, 0.45f);
            yield return Wait(1.4f);
            HandLight.SetOn(true);
            Hud.Say("The lights are failing. Raise your hand.", 2.5f);
            string[] markPlaces = { "on the left wall", "on the right wall", "higher up on the left wall, further in" };
            var markTargets = new List<Guide.Target>();
            for (int i = 0; i < marks.Count; i++)
            {
                var mk = marks[i];
                if (mk == null || mk.found) continue;
                markTargets.Add(new Guide.Target(() => mk == null || mk.found, () => mk.transform.position, i < markPlaces.Length ? markPlaces[i] : ""));
            }
            Guide.Begin("A marking", markTargets.ToArray());
            int found = 0;
            bool farEyes = false, nearEyes = false;
            while (found < 3 && !skip)
            {
                found = 0;
                foreach (var m in marks)
                {
                    if (!m.found && HandLight.On && Vector3.Distance(HandLight.Position, m.transform.position) < 2.6f) m.seen += Time.deltaTime;
                    if (!m.found && m.seen > 0.6f)
                    {
                        m.found = true;
                        if (m.fade) { m.fade.Charge(); m.fade.afterglow = 0.22f; }
                        Sfx.Play(Sound.Chime, m.transform.position, 0.45f, 0.75f + marks.IndexOf(m) * 0.08f);
                    }
                    if (m.found) found++;
                }
                // The tunnel answers each find: something far off watches, then something closer.
                if (found >= 2 && !farEyes)
                {
                    farEyes = true;
                    StartCoroutine(Eyes(new Vector3(0.5f, 0, 6.2f), 1.3f, 0.7f));
                    Sfx.Play(Sound.Growl, Arena.W(0.5f, 1.4f, 6.2f), 0.35f, 0.6f);
                    AudioDirector.SetTension(0.45f);
                }
                Hud.Objective("SURVEY MARKINGS", "Hold your hand toward the walls. The light reveals what was written there.",
                    new[] { Hud.Check(found >= 3, $"Find the markings ({found}/3)") });
                yield return null;
            }
            if (!nearEyes)
            {
                nearEyes = true;
                tun.FlashHangingLamp(0.7f);
                Sfx.Play(Sound.Growl, Arena.W(0.6f, 1.4f, 4.8f), 0.6f, 0.7f);
            }
            Hud.Say("Something moved. It only exists where the light touches it.", 3.5f);
            AudioDirector.SetTension(0.5f);
            StartRockSupply(3, 0.8f, 3f, 1.6f);
            yield return Wait(1.2f);
            // The threat ramps: one, slow and far; another, closer; then two, one after the other.
            yield return Lurkers(new[] { new Vector3(-0.6f, 0, 5.2f) }, 0f, "LURKER", "Keep your light on it. Throw stones or push it away.");
            AudioDirector.SetTension(0.55f);
            yield return Wait(2.5f);
            yield return Lurkers(new[] { new Vector3(1.3f, 0, 4.0f) }, 0f, "LURKER", "Another one. Find it with the light.");
            AudioDirector.SetTension(0.6f);
            tun.FlashHangingLamp(0.5f);
            yield return Wait(2f);
            yield return Lurkers(new[] { new Vector3(-1.2f, 0, 4.6f), new Vector3(1.0f, 0, 5.4f) }, 6f, "LURKERS", "Two of them. Keep turning the light.");
            StopRockSupply();
            AudioDirector.SetTension(0.25f);
            Hud.Say("Quiet again.", 2f);
            tun.SetSectionDark(false);
            yield return Wait(1.6f);
            HandLight.SetOn(false);
            ClearLooseStones();
            yield return tun.Advance(7f);
        }

        /// <summary>Lurkers at arena-local spots. Each is announced by its eyes in the dark a moment before it forms. With a
        /// stagger, the next comes when the previous dies or after `stagger` seconds, whichever is first.</summary>
        IEnumerator Lurkers(Vector3[] spots, float stagger, string title, string hint)
        {
            var alive = new List<Creature>();
            int spawned = 0, dead = 0;
            float sinceSpawn = 0f, pending = -1f;
            while (dead < spots.Length && !skip)
            {
                sinceSpawn += Time.deltaTime;
                alive.RemoveAll(c => c == null || !c.Alive);
                bool due = spawned < spots.Length && pending < 0f && (spawned == 0 || alive.Count == 0 || (stagger > 0f && sinceSpawn >= stagger));
                if (due)
                {
                    pending = 0.8f;
                    StartCoroutine(Eyes(spots[spawned], 1.1f, 1f));
                    Sfx.Play(Sound.Growl, R.TransformPoint(spots[spawned] + Vector3.up * 1.4f), 0.55f, 0.7f);
                }
                if (pending >= 0f)
                {
                    pending -= Time.deltaTime;
                    if (pending < 0f)
                    {
                        var c = Creature.Spawn(CreatureKind.Lurker, R.TransformPoint(spots[spawned]), Cyan);
                        c.OnDied += _ => dead++;
                        alive.Add(c);
                        spawned++;
                        sinceSpawn = 0f;
                    }
                }
                Hud.Objective(title, hint, new[] { Hud.Check(false, spots.Length > 1 ? $"Neutralise the forms ({dead}/{spots.Length})" : "Neutralise the form") });
                yield return null;
            }
            foreach (var c in alive) if (c != null && c.Alive) Destroy(c.gameObject);
            yield return Wait(1.5f);
        }

        /// <summary>Two eyes open in the dark, blink once and are gone (arena-local feet position).</summary>
        IEnumerator Eyes(Vector3 local, float seconds, float strength)
        {
            var a = TunnelKit.Glow("LurkEyeL", R, local + new Vector3(-0.07f, 1.42f, 0), EyeCol, 0.4f);
            var b = TunnelKit.Glow("LurkEyeR", R, local + new Vector3(0.07f, 1.42f, 0), EyeCol, 0.4f);
            for (float t = 0; t < seconds && a != null && b != null; t += Time.deltaTime)
            {
                float k = Mathf.Clamp01(t / 0.25f) * Mathf.Clamp01((seconds - t) / 0.3f);
                if (t > seconds * 0.45f && t < seconds * 0.45f + 0.1f) k *= 0.05f;   // a blink
                TunnelKit.Additive(a, EyeCol * k * strength);
                TunnelKit.Additive(b, EyeCol * k * strength);
                yield return null;
            }
            if (a) Destroy(a.gameObject);
            if (b) Destroy(b.gameObject);
        }

        // ---------------------------------------------------------------- gravity room
        IEnumerator GravityRoom()
        {
            PlaceBasics();
            At(14f);
            // leave the dark behind even if that step was skipped
            StopRockSupply();
            foreach (var c in Find.All<Creature>()) Destroy(c.gameObject);
            tun.SetSectionDark(false);
            HandLight.SetOn(false);
            AudioDirector.SetTension(0.2f);

            // The rocks drifting in the anomaly come loose.
            foreach (var t in floaters)
            {
                if (t == null) continue;
                var f = t.GetComponent<Floaty>(); if (f) Destroy(f);
                t.transform.SetParent(null, true);
                t.isKey = false;
                t.canGrab = null;
                t.zeroG = true;
                t.rb.isKinematic = false;
                t.rb.useGravity = false;
                Phys.SetDrag(t.rb, 3f);
                Phys.SetVel(t.rb, UnityEngine.Random.insideUnitSphere * 0.1f);
                t.rb.angularVelocity = UnityEngine.Random.insideUnitSphere;
                t.spawnPoint = t.transform.position;
            }
            // The ledge projectors throw three cradles of light across the gap.
            var spots = new[] { new Vector3(-0.8f, 0.85f, 16.5f), new Vector3(0f, 0.85f, 16.5f), new Vector3(0.8f, 0.85f, 16.5f) };
            var links = new List<LineRenderer>();
            var chain = new[] { new Vector3(-1.15f, 0.85f, 16.5f), spots[0], spots[1], spots[2], new Vector3(1.15f, 0.85f, 16.5f) };
            for (int i = 0; i < 4; i++)
            {
                var lr = Build.Line("BridgeLink", tun.Root, Cyan * 0.12f, 0.01f);
                lr.useWorldSpace = false;
                lr.SetPositions(new[] { chain[i], chain[i + 1] });
                links.Add(lr);
            }
            int placed = 0;
            var filled = new bool[3];
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                var s = Socket.Create(tun.Root, spots[i], Quaternion.Euler(90, 0, 0), "", Palette.Blue, 0.22f, SocketStyle.Field);
                s.radius = 0.35f;
                s.lockedColor = Cyan;
                s.OnFilled += (_, __) =>
                {
                    placed++;
                    filled[idx] = true;
                    if (tun.anomaly) { tun.anomaly.Surge(0.8f); tun.anomaly.stir = placed / 3f; }
                    for (int k = 0; k < 4; k++)
                    {
                        bool a = k == 0 || filled[k - 1], b = k == 3 || filled[k];
                        if (a && b) links[k].startColor = links[k].endColor = Cyan * 0.6f;
                    }
                };
                Sfx.Play(Sound.Button, tun.T(spots[i].x, spots[i].y, spots[i].z), 0.4f, 1.2f + i * 0.1f);
                RingPulse.Spawn(tun.T(spots[i].x, spots[i].y, spots[i].z), tun.Root.rotation * Quaternion.Euler(90, 0, 0), 0.05f, 0.4f, Palette.Blue, 0.4f, 0.01f);
                yield return Wait(0.25f);
            }
            Hud.Say("Gravity doesn't hold here. The drone needs a way across.", 3.5f);
            while (placed < 3 && !skip)
            {
                Hud.Objective("GRAVITY ANOMALY", "Guide three floating rocks into the gaps between the ledges to build a bridge.",
                    new[] { Hud.Check(placed >= 3, $"Bridge stones ({placed}/3)") });
                Hud.Progress(placed / 3f);
                yield return null;
            }
            Hud.Progress(-1);
            // The bridge closes: light runs across it, and the drone wakes.
            bool across = false;
            TravelPulse.Spawn(tun.Root, chain, Cyan, 2.2f, 0.4f, () => across = true);
            Sfx.Play(Sound.Unlock, tun.T(0, 1f, 16.5f), 0.7f, 1.2f);
            float w = 0f;
            while (!across && w < 3f && !skip) { w += Time.deltaTime; yield return null; }
            foreach (var l in links) if (l) l.startColor = l.endColor = Cyan * 0.9f;
            drone.FlyTo(new[] { tun.T(-0.8f, 1.05f, 16.5f), tun.T(0f, 1.05f, 16.5f), tun.T(0.8f, 1.05f, 16.5f), tun.T(1.6f, 1.05f, 16.5f) });
            yield return Until(() => drone.Arrived);
            Hud.Say("The drone opens the way to the reactor.", 2.5f);
            yield return Wait(1.2f);
            Vector3 port = tun.ShutterPort;
            drone.FlyTo(new[] { tun.T(1.5f, 1.5f, 17.2f), tun.T(1.4f, 1.4f, 19.6f), port + tun.Root.rotation * new Vector3(-0.12f, 0, -0.08f) });
            yield return Until(() => drone.Arrived);
            Impact.Sparks(port, -tun.Root.right, Cyan, 30, 1.5f);
            Sfx.Play(Sound.Insert, port, 0.8f, 1.2f);
            yield return Wait(0.5f);
            yield return tun.OpenShutter();
            ClearLooseStones();
            yield return tun.Advance(7f);
        }

        // ---------------------------------------------------------------- beam puzzle
        IEnumerator BeamPuzzle()
        {
            PlaceBasics();
            At(21f);
            AudioDirector.SetTension(0.3f);
            bool powered = false;
            beam.OnPowered += () => powered = true;
            beam.Arm(0.8f);
            Hud.Say("A reactor. The beam has to find its way in.", 3f);
            var mirrors = new List<BeamMirror>(tun.Root.GetComponentsInChildren<BeamMirror>());
            while (!powered && !skip)
            {
                int aligned = 0;
                foreach (var m in mirrors) if (m != null && m.Aligned) aligned++;
                Hud.Objective("THE REACTOR", "Grab a pillar and twist your hand to turn it. Step left, centre and right to see the marks on the far wall; the dots say which pillar.",
                    new[] { Hud.Check(aligned >= 3, $"Mirrors aligned ({Mathf.Min(aligned, 3)}/3)"), Hud.Check(false, "Route the beam into the reactor") });
                yield return null;
            }
            AudioDirector.SetTension(0.15f);
            if (!skip) yield return reactor.PowerUp();
            AudioDirector.Stinger(AudioDirector.StingerClips[1], 0.7f);
            Hud.Say("Power. The tunnel is folding.", 3f);
            yield return Wait(1.5f);
        }

        // ---------------------------------------------------------------- gravity pull
        class Grow : MonoBehaviour
        {
            float t; Vector3 s0;
            void Start() { s0 = transform.localScale; transform.localScale = Vector3.zero; }
            void Update()
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / 0.6f), u = k - 1f;
                transform.localScale = s0 * (1f + 2.70158f * u * u * u + 1.70158f * u * u);   // ease out, slight overshoot
                if (k >= 1f) { transform.localScale = s0; Destroy(this); }
            }
        }

        IEnumerator GravityPull()
        {
            PlaceBasics();
            At(21f);
            PowerSet.Gravity = true;
            AudioDirector.SetTension(0.2f);
            yield return Unlock("GRAVITY PULL", "Open your palm at loose objects, then snap it shut. Open and thrust to launch them.");
            // stones shaken down from the roof, crystals condensing out of the air
            for (int i = 0; i < 6; i++)
            {
                var p = Arena.W(UnityEngine.Random.Range(-1.2f, 1.2f), 2.7f, UnityEngine.Random.Range(2f, 3f));
                Throwable.Create(p, 0.2f);
                TunnelsFxUtil.DustFall(p + Vector3.up * 0.2f, 0.5f, 0.5f);
                if (i % 2 == 0) Sfx.Play(Sound.Debris, p, 0.5f);
            }
            int broken = 0;
            for (int i = 0; i < 3; i++)
            {
                var pos = Arena.W(-1.2f + i * 1.2f, Eye + 0.1f, 5f);
                var cr = Crystal.Create(pos);
                cr.OnBroken += _ => broken++;
                cr.gameObject.AddComponent<Grow>();
                Build.Burst(pos, Palette.Blue, 30, 1.2f, 0.02f);
                Sfx.Play(Sound.Chime, pos, 0.4f, 1.4f + i * 0.1f);
                yield return Wait(0.2f);
            }
            while (broken < 3 && !skip)
            {
                Hud.Objective("GRAVITY PULL", "Snap your open hand into a fist to pull several stones at once. Open and thrust to launch them.",
                    new[] { Hud.Check(false, $"Shatter the crystals ({broken}/3)") });
                yield return null;
            }
            Hud.Toast("LEVEL 1 COMPLETE", "Unlocked: Gravity Pull", 4f);
            AudioDirector.SetTension(0f);
            yield return Wait(2f);
            yield return tun.FoldOut(2.5f);
        }
    }
}
