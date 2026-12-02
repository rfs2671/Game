using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Layered background audio. An ambience bed per environment (equal-power crossfade on change) plus two music
    /// layers that loop in lock-step: mus_tension (sparse pulses, low strings, risers) and mus_combat (ostinato,
    /// heavy hits, metallic stabs). Their levels follow an intensity value measured from live enemies near the
    /// listener, with hold and smoothing so the score never flickers. Also beat-quantised stingers and a scheduler
    /// that places distant one-shots (dist_*) 8-25 m around the listener.
    /// Created on demand by <see cref="Sfx.Ambience"/>, kept across scene reloads. Respects Sfx.AmbienceLevel
    /// (Settings > Ambience) and the pause menu (AudioListener.pause pauses every layer).
    /// </summary>
    public class AudioDirector : MonoBehaviour
    {
        // ---------------------------------------------------------------- public API
        public const float Bpm = 84f;
        public static readonly string[] MusicClips = { "mus_tension", "mus_combat" };
        public static readonly string[] StingerClips = { "stg_engage", "stg_clear" };
        public static readonly string[] DistantClips =
        {
            "dist_metal_groan_1", "dist_metal_groan_2", "dist_concrete_settle", "dist_thud_far", "dist_thud_double",
            "dist_electric_buzz", "dist_electric_arc", "dist_pressure_swell", "dist_debris_trickle_1",
            "dist_debris_trickle_2", "dist_pipe_knock", "dist_structure_stress", "dist_bulkhead", "dist_resonance",
        };

        /// <summary>Scripted tension floor, 0..1 (0 = let the director decide). Stays until changed.</summary>
        public static void SetTension(float t) { manualTension = Mathf.Clamp01(t); }

        /// <summary>Hold the combat layer up for a while, e.g. a scripted sequence with no enemies in the scene.</summary>
        public static void ForceCombat(float seconds) { forceUntil = Mathf.Max(forceUntil, Time.unscaledTime + seconds); }

        /// <summary>Smoothed combat intensity, 0..1.</summary>
        public static float Combat => I != null ? I.combat : 0f;
        /// <summary>Smoothed tension, 0..1.</summary>
        public static float Tension => I != null ? I.tension : 0f;
        /// <summary>Distant one-shots around the listener.</summary>
        public static bool DistantSounds = true;
        /// <summary>Automatic stingers when combat starts (stg_engage) and when the area is cleared (stg_clear).</summary>
        public static bool AutoStingers = true;

        /// <summary>Play a 2D stinger from Resources/Audio, by default landing on the next beat of the music.</summary>
        public static void Stinger(string clipName = "stg_engage", float volume = 0.8f, bool onBeat = true)
        {
            var d = Ensure();
            if (d == null || string.IsNullOrEmpty(clipName)) return;
            var clip = Sfx.Clip(clipName);
            if (clip == null) return;
            double now = AudioSettings.dspTime;
            double when = now + 0.02;
            var m = d.tensionSrc;
            if (onBeat && m != null && m.clip != null && m.isPlaying && now > d.startDsp)
            {
                double beat = 60.0 / Bpm;
                double pos = (double)m.timeSamples / m.clip.frequency;
                double next = System.Math.Ceiling(pos / beat + 0.08) * beat;   // at least ~60 ms of lead time
                when = now + (next - pos);
            }
            var s = d.stingSrc[d.stingIdx];
            d.stingIdx = (d.stingIdx + 1) % d.stingSrc.Length;
            s.Stop();
            s.clip = clip;
            s.volume = Mathf.Clamp01(volume * Level);
            s.PlayScheduled(when);
        }

        /// <summary>The distant one-shots that suit an ambience bed (all of them for an unknown bed).</summary>
        public static string[] DistantPool(string bed)
        {
            return bed != null && Pools.TryGetValue(bed, out var p) ? p : DistantClips;
        }

        /// <summary>Entry point used by Sfx.Ambience: crossfade to a bed and start the score if needed.</summary>
        internal static void Bed(string clipName, float vol)
        {
            var d = Ensure();
            if (d != null) d.SetBed(clipName, vol);
        }

        // ---------------------------------------------------------------- tuning
        const float BedFade = 3f;          // s, bed crossfade
        const float CombatAttack = 2.5f;   // s, 0 -> 1
        const float CombatRelease = 5f;    // s, 1 -> 0
        const float CombatHold = 6f;       // s at the last peak before releasing
        const float TensionTime = 4f;      // s for a full swing
        const float TensionMax = 0.55f, CombatMax = 0.75f;

        static readonly Dictionary<string, string[]> Pools = new Dictionary<string, string[]>
        {
            { "amb_quarry", new[] { "dist_thud_far", "dist_thud_double", "dist_concrete_settle", "dist_debris_trickle_1",
                "dist_debris_trickle_2", "dist_pressure_swell", "dist_structure_stress", "dist_metal_groan_2", "dist_resonance" } },
            { "amb_tunnel", new[] { "dist_metal_groan_1", "dist_metal_groan_2", "dist_pipe_knock", "dist_debris_trickle_1",
                "dist_debris_trickle_2", "dist_thud_far", "dist_structure_stress", "dist_concrete_settle" } },
            { "amb_station", new[] { "dist_electric_buzz", "dist_electric_arc", "dist_metal_groan_1", "dist_pipe_knock",
                "dist_bulkhead", "dist_concrete_settle", "dist_thud_far", "dist_resonance", "dist_pressure_swell" } },
            { "amb_chamber", new[] { "dist_pressure_swell", "dist_thud_far", "dist_thud_double", "dist_resonance",
                "dist_debris_trickle_1", "dist_debris_trickle_2", "dist_structure_stress", "dist_concrete_settle", "dist_metal_groan_1" } },
        };

        // ---------------------------------------------------------------- state
        static AudioDirector I;
        static float manualTension, forceUntil = -1f;

        AudioSource bedA, bedB, tensionSrc, combatSrc;
        readonly AudioSource[] stingSrc = new AudioSource[2];
        readonly AudioSource[] distSrc = new AudioSource[3];
        int stingIdx, distIdx;
        bool bedOnA = true;
        float bedFade = 1f, bedVol = 0.45f;
        string bedName;
        double startDsp;

        float combat, combatGain, tension, threat, hurt, heldTarget, holdUntil;
        float explore = 0.25f, exploreNext, quietFor, lastEngage = -999f;
        float scanTimer, findAt, distTimer = 8f, resyncTimer = 1f;
        bool engaged;
        int lastHealth = int.MinValue;
        Player lastPlayer;
        string lastDist;
        Transform listener;
        Creature[] creatures = new Creature[0];
        Launcher[] launchers = new Launcher[0];
        Mimic[] mimics = new Mimic[0];
        Formation[] formations = new Formation[0];

        static float Level => Mathf.Clamp(Sfx.AmbienceLevel * 2f, 0f, 2f);   // 0.5 = designed level

        static AudioDirector Ensure()
        {
            if (I != null) return I;
            if (!Application.isPlaying) return null;
            var go = new GameObject("AudioDirector");
            DontDestroyOnLoad(go);
            I = go.AddComponent<AudioDirector>();
            I.Build();
            return I;
        }

        void OnDestroy() { if (I == this) I = null; }

        AudioSource Layer(int priority)
        {
            var a = gameObject.AddComponent<AudioSource>();
            a.playOnAwake = false;
            a.loop = true;
            a.spatialBlend = 0f;
            a.volume = 0f;
            a.priority = priority;          // never stolen by the SFX pool
            a.dopplerLevel = 0f;
            a.bypassReverbZones = true;     // beds and score carry their own space
            return a;
        }

        void Build()
        {
            bedA = Layer(0);
            bedB = Layer(0);
            tensionSrc = Layer(1);
            combatSrc = Layer(1);
            for (int i = 0; i < stingSrc.Length; i++) { stingSrc[i] = Layer(2); stingSrc[i].loop = false; }
            for (int i = 0; i < distSrc.Length; i++)
            {
                var go = new GameObject("Distant" + i);
                go.transform.SetParent(transform, false);
                var a = go.AddComponent<AudioSource>();
                a.playOnAwake = false;
                a.loop = false;
                a.spatialBlend = 1f;
                a.rolloffMode = AudioRolloffMode.Logarithmic;
                a.minDistance = 7f;
                a.maxDistance = 80f;
                a.spread = 40f;
                a.dopplerLevel = 0f;
                a.priority = 96;
                distSrc[i] = a;
            }
            StartScore(0.25);
            distTimer = Random.Range(5f, 10f);
            exploreNext = Time.unscaledTime + Random.Range(35f, 70f);
        }

        /// <summary>Start both music layers on the same DSP tick so they stay sample-locked.</summary>
        void StartScore(double lead)
        {
            tensionSrc.clip = Sfx.Clip(MusicClips[0]);
            combatSrc.clip = Sfx.Clip(MusicClips[1]);
            // Load both before taking the start time, so a slow first load cannot push one layer past the tick.
            if (tensionSrc.clip != null) tensionSrc.clip.LoadAudioData();
            if (combatSrc.clip != null) combatSrc.clip.LoadAudioData();
            startDsp = AudioSettings.dspTime + lead;
            if (tensionSrc.clip != null) tensionSrc.PlayScheduled(startDsp);
            if (combatSrc.clip != null) combatSrc.PlayScheduled(startDsp);
        }

        void SetBed(string clipName, float vol)
        {
            bedVol = vol;
            engaged = false;                            // a new space: no "cleared" stinger for the last one
            if (clipName == bedName) return;            // same bed: keep it running, just retarget the level
            bedName = clipName;
            var clip = string.IsNullOrEmpty(clipName) ? null : Sfx.Clip(clipName);
            var next = bedOnA ? bedB : bedA;
            next.Stop();
            next.clip = clip;
            next.volume = 0f;
            if (clip != null)
            {
                if (AudioSettings.dspTime < startDsp) next.PlayScheduled(startDsp);
                else next.Play();
            }
            bedOnA = !bedOnA;
            bedFade = 0f;
            distTimer = Mathf.Min(distTimer, Random.Range(4f, 9f));
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;     // hit-stop slows timeScale; fades should not
            float now = Time.unscaledTime;
            bool paused = AudioListener.pause;
            float level = Level;

            if (!paused)
            {
                scanTimer -= dt;
                if (scanTimer <= 0f) { scanTimer = 0.25f; Scan(now); }
                UpdateIntensity(dt, now);
            }
            combatGain = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.75f, combat));

            // Beds: equal-power crossfade, ducked a little under combat.
            var cur = bedOnA ? bedA : bedB;
            var old = bedOnA ? bedB : bedA;
            if (bedFade < 1f && !paused)
            {
                bedFade = Mathf.Min(1f, bedFade + dt / BedFade);
                if (bedFade >= 1f) old.Stop();
            }
            float bv = bedVol * level * (1f - 0.25f * combatGain);
            cur.volume = bv * Mathf.Sin(bedFade * Mathf.PI * 0.5f);
            old.volume = bedFade < 1f ? bv * Mathf.Cos(bedFade * Mathf.PI * 0.5f) : 0f;

            // Score.
            tensionSrc.volume = TensionMax * level * Mathf.Sin(tension * Mathf.PI * 0.5f) * (1f - 0.3f * combatGain);
            combatSrc.volume = CombatMax * level * combatGain;

            if (paused) return;
            resyncTimer -= dt;
            if (resyncTimer <= 0f) { resyncTimer = 1f; KeepScoreLocked(); }

            if (DistantSounds && bedName != null && level > 0.01f)
            {
                distTimer -= dt;
                if (distTimer <= 0f)
                {
                    distTimer = Random.Range(6f, 20f) * (combatGain > 0.5f ? 1.5f : 1f);
                    PlayDistant(level);
                }
            }
        }

        void KeepScoreLocked()
        {
            if (AudioSettings.dspTime < startDsp + 0.5) return;
            var t = tensionSrc;
            var c = combatSrc;
            if (t.clip == null || c.clip == null) return;
            if (!t.isPlaying || !c.isPlaying) { t.Stop(); c.Stop(); StartScore(0.1); return; }
            int n = t.clip.samples;
            if (n <= 0 || c.clip.samples != n) return;
            int d = Mathf.Abs(t.timeSamples - c.timeSamples);
            if (Mathf.Min(d, n - d) > 2048) c.timeSamples = t.timeSamples;
        }

        // ---------------------------------------------------------------- intensity
        void Scan(float now)
        {
            if (now >= findAt || listener == null)
            {
                findAt = now + 0.5f;
                creatures = FindObjectsOfType<Creature>();
                launchers = FindObjectsOfType<Launcher>();
                mimics = FindObjectsOfType<Mimic>();
                formations = FindObjectsOfType<Formation>();
                if (listener == null)
                {
                    var l = FindObjectOfType<AudioListener>();
                    listener = l != null ? l.transform : null;
                }
            }
            Vector3 p = ListenerPos();
            float t = 0f;
            foreach (var c in creatures)
                if (c != null && c.Alive) t += (c.kind == CreatureKind.Charger ? 0.95f : 0.8f) * Near(p, c.transform.position, 3.5f, 14f);
            foreach (var l in launchers)
                if (l != null && l.Alive) t += (l.firing ? 0.7f : 0.3f) * Near(p, l.transform.position, 4f, 16f);
            foreach (var m in mimics)
                if (m != null && m.Alive) t += 1f;
            foreach (var f in formations)
                if (f != null && f.Alive) t += 1.2f;
            threat = t;

            var pl = Player.I;
            if (pl != lastPlayer)
            {
                // New scene (restart, quit to title): forget the old fight so no "cleared" stinger fires for it.
                lastPlayer = pl;
                lastHealth = int.MinValue;
                engaged = false;
            }
            if (pl != null)
            {
                if (lastHealth != int.MinValue && pl.Health < lastHealth) hurt = Mathf.Min(0.6f, hurt + 0.35f);
                lastHealth = pl.Health;
            }
        }

        static float Near(Vector3 a, Vector3 b, float full, float none)
        {
            return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(full, none, Vector3.Distance(a, b)));
        }

        Vector3 ListenerPos()
        {
            if (listener != null) return listener.position;
            var cam = Camera.main;
            return cam != null ? cam.transform.position : Vector3.zero;
        }

        void UpdateIntensity(float dt, float now)
        {
            hurt = Mathf.MoveTowards(hurt, 0f, dt * 0.08f);
            float target = Mathf.Clamp01(threat + hurt);
            if (now < forceUntil) target = 1f;
            if (target >= heldTarget) { heldTarget = target; holdUntil = now + CombatHold; }
            else if (now > holdUntil) heldTarget = Mathf.MoveTowards(heldTarget, target, dt * 0.2f);
            combat = Mathf.MoveTowards(combat, heldTarget, dt / (heldTarget > combat ? CombatAttack : CombatRelease));

            if (now > exploreNext) { explore = Random.Range(0.1f, 0.45f); exploreNext = now + Random.Range(35f, 75f); }
            float goal = Mathf.Max(manualTension, explore + (1f - explore) * Mathf.Clamp01(threat * 1.6f), combat);
            tension = Mathf.MoveTowards(tension, goal, dt / TensionTime);

            if (!AutoStingers) return;
            quietFor = threat > 0.001f || now < forceUntil ? 0f : quietFor + dt;
            if (!engaged && target > 0.45f)
            {
                engaged = true;
                if (now - lastEngage > 20f) { lastEngage = now; Stinger(StingerClips[0], 0.7f); }
            }
            else if (engaged && quietFor > 2.5f)
            {
                engaged = false;
                Stinger(StingerClips[1], 0.6f);
            }
        }

        // ---------------------------------------------------------------- distant one-shots
        void PlayDistant(float level)
        {
            var pool = DistantPool(bedName);
            string pick = pool[Random.Range(0, pool.Length)];
            for (int i = 0; i < 3 && pick == lastDist && pool.Length > 1; i++) pick = pool[Random.Range(0, pool.Length)];
            lastDist = pick;
            var clip = Sfx.Clip(pick);
            if (clip == null) return;
            AudioSource src = null;
            for (int i = 0; i < distSrc.Length && src == null; i++)
            {
                var s = distSrc[(distIdx + i) % distSrc.Length];
                if (!s.isPlaying) { src = s; distIdx = (distIdx + i + 1) % distSrc.Length; }
            }
            if (src == null) return;
            Vector2 d = Random.insideUnitCircle;
            if (d.sqrMagnitude < 1e-4f) d = Vector2.right;
            d.Normalize();
            src.transform.position = ListenerPos() + new Vector3(d.x, 0f, d.y) * Random.Range(8f, 25f) + Vector3.up * Random.Range(-1.5f, 5f);
            src.clip = clip;
            src.pitch = Random.Range(0.86f, 1.1f);
            src.volume = Mathf.Clamp01(Random.Range(0.55f, 0.9f) * level * (1f - 0.4f * combatGain));
            src.Play();
        }
    }
}
