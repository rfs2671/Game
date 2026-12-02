using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// A big letter-spaced word with one TextMesh per letter, so each letter can decode, drop in, catch a light sweep
    /// and ripple on its own (a single proportional-font string would jitter while it decodes).
    /// </summary>
    public class HeroWord
    {
        static readonly string[] Glyphs = { "A", "B", "C", "D", "E", "F", "G", "H", "K", "M", "N", "R", "S", "X", "Z", "0", "3", "5", "7", "8", "#", "%", "&", "+", "=", "/" };
        public readonly Transform Root;
        readonly string[] chars;
        public readonly float Width, Em;
        readonly UiLabel[] letters;
        readonly float[] xs;
        readonly int[] rank;
        readonly string word;
        public readonly float Duration;

        public HeroWord(Transform parent, Vector3 localPos, string word, float em, float tracking, int fontSize = 128)
        {
            this.word = word;
            Em = em;
            Root = new GameObject("Word_" + word).transform;
            Root.SetParent(parent, false);
            Root.localPosition = localPos;
            float cs = em / (fontSize * UiText.PxToWorld);
            int n = word.Length;
            letters = new UiLabel[n];
            chars = new string[n];
            for (int i = 0; i < n; i++) chars[i] = word[i].ToString();
            xs = new float[n];
            rank = new int[n];
            var adv = new float[n];
            float total = 0f;
            for (int i = 0; i < n; i++)
            {
                adv[i] = word[i] == ' ' ? em * 0.32f : UiText.Width(chars[i], fontSize, cs, FontStyle.Bold);
                total += adv[i] + (i < n - 1 ? tracking : 0f);
            }
            Width = total;
            float x = -total * 0.5f;
            int maxRank = 0;
            for (int i = 0; i < n; i++)
            {
                xs[i] = x + adv[i] * 0.5f;
                x += adv[i] + tracking;
                rank[i] = Mathf.RoundToInt(Mathf.Abs(i - (n - 1) * 0.5f));
                maxRank = Mathf.Max(maxRank, rank[i]);
                letters[i] = UiLabel.Make(Root, "L" + i, new Vector3(xs[i], 0f, 0f), cs, Palette.White, TextAnchor.MiddleCenter, FontStyle.Bold, fontSize);
                letters[i].Visible = false;
            }
            Duration = 0.25f + maxRank * 0.11f + 0.35f;
        }

        public int Count => letters.Length;
        public float LetterX(int i) => xs[i];
        public float Start(int i) => 0.25f + rank[i] * 0.11f;

        /// <summary>age: seconds since the word started; sweepX: x of a passing light (or a big number for none);
        /// wave: 0..1 phase of a ripple travelling across the letters (negative for none).</summary>
        public void Animate(float age, float alpha, Color c, float sweepX, float wave, GlowInk ink, int seed)
        {
            for (int i = 0; i < letters.Length; i++)
            {
                var l = letters[i];
                if (word[i] == ' ') { l.Visible = false; continue; }
                float k = age - Start(i);
                if (k <= 0f || alpha <= 0.003f) { l.Visible = false; continue; }
                float appear = Mathf.Clamp01(k / 0.15f);
                bool resolved = k > 0.2f;
                l.Text = resolved ? chars[i] : Glyphs[UiText.Hash(i * 13 + seed) % Glyphs.Length];
                float drop = 1f - Ease(k / 0.4f);
                float ripple = 0f;
                if (wave >= 0f)
                {
                    float d = wave * (letters.Length + 4) - 2f - i;
                    ripple = Mathf.Exp(-d * d * 0.6f);
                }
                float sweep = Mathf.Exp(-Mathf.Pow((xs[i] - sweepX) / (Em * 0.9f), 2f));
                float breathe = 0.9f + 0.1f * Mathf.Sin(Time.unscaledTime * 1.3f + i * 0.7f);
                Color lc = Color.Lerp(c, Palette.White, 0.55f * sweep + 0.3f * ripple + (resolved ? 0f : 0.4f));
                l.Pos = new Vector3(xs[i], Em * (0.18f * drop + 0.09f * ripple), 0f);
                l.Show(new Color(lc.r, lc.g, lc.b, alpha * appear * breathe));
                if (ink != null)
                {
                    float spark = resolved ? Mathf.Clamp01(1f - (k - 0.2f) / 0.4f) : 0f;
                    Vector3 p = new Vector3(xs[i], 0f, 0f) + Root.localPosition;
                    if (spark > 0f) ink.Star(p, Em * 1.4f * spark, new Color(1f, 1f, 1f, alpha * spark));
                    if (sweep > 0.05f) ink.Dot(p, Em * 1.6f, new Color(c.r, c.g, c.b, alpha * 0.18f * sweep));
                }
            }
        }

        public void Hide() { for (int i = 0; i < letters.Length; i++) letters[i].Visible = false; }

        static float Ease(float x) { x = Mathf.Clamp01(x); float u = 1f - x; return 1f - u * u * u; }
    }

    /// <summary>
    /// The first impression. RESONANCE decodes letter by letter from the centre out at ~1.9 m, a light sweeps across
    /// it, a rule draws out under it and the act title types on. Behind it, a slow vortex of stone with a burning core,
    /// floating veined monoliths and drifting embers; every few seconds a resonance wave rings out from the word and
    /// ripples through its letters. Dims while a sub-menu is open; plays an outro when the game starts.
    /// </summary>
    public class TitleScenery : MonoBehaviour
    {
        static readonly Color Ember = new Color(1f, 0.25f, 0.1f);
        GlowInk ink;
        HeroWord word;
        UiLabel sub;
        Transform heroRoot, coreT;
        MeshRenderer coreR;
        Vortex vortex;
        MaterialPropertyBlock mpb;
        struct Mono { public Transform t; public Vector3 basePos, spin; public float phase, scale; }
        readonly List<Mono> monoliths = new List<Mono>();
        float age, dim = 1f, outro = -1f, waveT = -1f, nextWave = 3.4f;
        bool chimed;
        const string SubText = "ACT I  ·  THE BLACK QUARRY";
        const float HeroZ = 1.9f, HeroY = 0.155f;

        /// <summary>Seconds until the word, rule and subtitle have landed.</summary>
        public const float IntroTime = 1.7f;

        public static TitleScenery Spawn()
        {
            var head = HandInput.Head;
            var go = new GameObject("TitleScenery");
            Vector3 fwd = Vec.FlatNorm(head.forward);
            go.transform.SetPositionAndRotation(head.position, Quaternion.LookRotation(fwd));
            var s = go.AddComponent<TitleScenery>();
            s.Construct(fwd);
            return s;
        }

        void Construct(Vector3 fwd)
        {
            mpb = new MaterialPropertyBlock();
            heroRoot = new GameObject("Hero").transform;
            heroRoot.SetParent(transform, false);
            heroRoot.localPosition = new Vector3(0f, 0f, HeroZ);
            ink = GlowInk.Create("HeroInk", heroRoot);
            word = new HeroWord(heroRoot, new Vector3(0f, HeroY, 0f), "RESONANCE", 0.1f, 0.028f);
            sub = UiLabel.Make(heroRoot, "Act", new Vector3(0f, HeroY - 0.095f, 0f), 0.0046f, Menu.Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
            sub.Visible = false;

            Vector3 vc = new Vector3(0f, 0.2f, 3.4f);
            vortex = Vortex.Spawn(transform.TransformPoint(vc), -fwd, Ember, 1.3f, 0f, 80, true, transform);
            var core = Fixtures.Flare("TitleCore", transform, vc, Ember * 1.2f, 1.4f);
            coreT = core.transform;
            coreR = core.GetComponent<MeshRenderer>();
            Build.Motes("TitleEmbers", transform, new Vector3(0f, 0.2f, 2.9f), new Vector3(4f, 2.4f, 3f), Ember * 0.7f, 14f);

            var mat = Mats.Veined(Palette.Stone, Ember * 1.1f);
            Vector3[] spots = { new Vector3(-1.25f, -0.35f, 3.3f), new Vector3(1.35f, 0.45f, 3.7f), new Vector3(-1.05f, 0.85f, 4.1f), new Vector3(1.1f, -0.75f, 3.0f) };
            for (int i = 0; i < spots.Length; i++)
            {
                float sc = 0.32f + 0.08f * i;
                var go = Build.Shape("Monolith", Meshes.RockHi(i * 3 + 1), mat, transform, spots[i] + Vector3.down * 1.2f,
                    new Vector3(sc * 0.8f, sc * 1.5f, sc * 0.8f), Random.rotation);
                monoliths.Add(new Mono { t = go.transform, basePos = spots[i], spin = Random.onUnitSphere * Random.Range(6f, 14f), phase = i * 1.7f, scale = sc });
            }
            Sfx.Play(Sound.Rumble, transform.TransformPoint(vc), 0.35f, 0.8f);
        }

        /// <summary>Fade everything out and remove it.</summary>
        public void Outro() { if (outro < 0f) outro = 0f; }

        static float Ease(float x) { x = Mathf.Clamp01(x); float u = 1f - x; return 1f - u * u * u; }
        static Color A(Color c, float a) { c.a = Mathf.Clamp01(c.a * a); return c; }

        void LateUpdate()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            age += dt;
            float outK = 1f;
            if (outro >= 0f)
            {
                outro += dt;
                outK = 1f - Ease(outro / 0.7f);
                if (vortex != null) vortex.transform.localScale = Vector3.one * Mathf.Max(0.001f, outK);
                heroRoot.localPosition = new Vector3(0f, 0.04f * (1f - outK), HeroZ);
                if (outro >= 0.75f) { Destroy(gameObject); return; }
            }
            bool sub2 = Menu.Blocking && Menu.CurrentKind != Menu.PanelKind.Title && age > IntroTime;
            dim = Mathf.MoveTowards(dim, sub2 ? 0.1f : 1f, dt * 3f);
            float a = dim * outK;
            Color acc = Menu.Accent;

            if (!chimed && age > 0.7f) { chimed = true; Sfx.Play(Sound.Unlock, heroRoot.position, 0.4f, 0.9f); }

            // resonance wave every few seconds once the intro has landed
            if (age > nextWave) { waveT = 0f; nextWave = age + 5.5f; }
            float wave = -1f;
            if (waveT >= 0f) { waveT += dt; wave = waveT / 1.4f; if (wave > 1f) { waveT = -1f; wave = -1f; } }

            ink.Begin();
            float sweepT = (age - 0.95f) / 0.75f;
            float sweepX = sweepT > 0f && sweepT < 1f ? Mathf.Lerp(-word.Width * 0.6f, word.Width * 0.6f, sweepT) : 99f;
            word.Animate(age, a, Color.Lerp(Palette.White, acc, 0.12f), sweepX, wave, ink, (int)(Time.unscaledTime * 20f));
            if (sweepX < 90f)
            {
                Vector3 sp = new Vector3(sweepX, HeroY, 0f);
                ink.Streak(sp, 0.45f, 0.06f, A(acc, a * 0.5f));
                ink.Streak(sp, 0.2f, 0.018f, A(Palette.White, a * 0.6f));
            }

            // rule under the word, drawn from the centre out, with a glint at its heart
            float rk = Ease((age - 1.1f) / 0.5f);
            float ry = HeroY - word.Em * 0.62f;
            float half = word.Width * 0.5f + 0.03f;
            if (rk > 0f)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    ink.Line(new Vector3(0f, ry, 0f), new Vector3(s * half * rk, ry, 0f), 0.006f, A(acc, a * 0.9f), A(acc, a * 0.1f));
                    ink.Line(new Vector3(0f, ry, 0f), new Vector3(s * half * rk, ry, 0f), 0.018f, A(acc, a * 0.1f), A(acc, 0f));
                }
                float glint = 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 1.7f);
                ink.Flare(new Vector3(0f, ry, 0f), 0.34f * rk, 0.05f, A(acc, a * 0.55f * glint));
                ink.Star(new Vector3(0f, ry, 0f), 0.03f, A(Palette.White, a * 0.8f * glint));
                // fine end marks
                for (int s = -1; s <= 1; s += 2)
                    ink.Line(new Vector3(s * half * rk, ry - 0.008f, 0f), new Vector3(s * half * rk, ry + 0.008f, 0f), 0.003f, A(Palette.White, a * 0.6f * rk));
            }

            // act title types on under the rule
            float srev = (age - 1.3f) * 36f;
            sub.Text = UiText.Scramble(SubText, srev, 3, (int)(Time.unscaledTime * 24f));
            sub.Show(A(acc, a * 0.95f));

            // resonance rings
            if (wave >= 0f)
            {
                for (int i = 0; i < 3; i++)
                {
                    float w = Mathf.Clamp01(wave * 1.3f - i * 0.15f);
                    if (w <= 0f || w >= 1f) continue;
                    float e = Ease(w);
                    ink.Ring(new Vector3(0f, HeroY - 0.02f, 0.02f), 0.06f + 0.8f * e, 0.007f * (1f - e) + 0.002f, A(acc, a * 0.45f * (1f - e)), 64);
                }
            }
            ink.End();

            // backdrop: breathing core, drifting monoliths that rise into place
            if (coreT != null)
            {
                float pulse = 1f + 0.12f * Mathf.Sin(Time.unscaledTime * 1.6f) + (wave >= 0f ? 0.35f * Mathf.Exp(-wave * 4f) : 0f);
                coreT.localScale = Vector3.one * 1.4f * pulse * Mathf.Max(0.001f, outK);
                mpb.SetColor("_TintColor", Ember * 0.6f * (0.7f + 0.3f * pulse) * dim * outK);
                coreR.SetPropertyBlock(mpb);
            }
            float t = Time.unscaledTime;
            float riseK = Ease(age / 2.4f);
            for (int i = 0; i < monoliths.Count; i++)
            {
                var m = monoliths[i];
                if (m.t == null) continue;
                Vector3 bob = new Vector3(0f, Mathf.Sin(t * 0.45f + m.phase) * 0.06f, 0f);
                m.t.localPosition = m.basePos + bob + Vector3.down * (1.2f * (1f - riseK) + 1.5f * (1f - outK));
                m.t.Rotate(m.spin * dt, Space.Self);
            }
        }
    }

    /// <summary>
    /// End of Act I: the act line, RESONANCE, then the credits resolve row by row (role in the accent, name in white)
    /// in front of a slow vortex, closing on THANK YOU FOR PLAYING. The BACK TO TITLE button follows below.
    /// </summary>
    public class CreditsScenery : MonoBehaviour
    {
        static readonly string[,] Rows =
        {
            { "DESIGN", "Roy" },
            { "CODE, SOUND AND EFFECTS", "built with Claude" },
            { "HAND MODEL", "W3C WebXR generic hand (W3C licence)" },
            { "STONE SCANS AND TEXTURES", "Poly Haven (CC0)" },
        };
        const float Z = 1.7f;
        const string Kicker = "ACT I  ·  COMPLETE", Sub = "THE BLACK QUARRY", Thanks = "THANK YOU FOR PLAYING";
        static readonly Color Ember = new Color(1f, 0.25f, 0.1f);

        GlowInk ink;
        HeroWord word;
        UiLabel kicker, sub, thanks;
        UiLabel[] roles, names;
        Transform block;
        Vortex vortex;
        float age, outro = -1f;

        /// <summary>When the roll has landed and the button can appear.</summary>
        public float ReadyTime => 2.0f + Rows.GetLength(0) * 0.55f + 0.6f;
        public float Age => age;

        public static CreditsScenery Spawn()
        {
            var head = HandInput.Head;
            var go = new GameObject("CreditsScenery");
            Vector3 fwd = Vec.FlatNorm(head.forward);
            go.transform.SetPositionAndRotation(head.position, Quaternion.LookRotation(fwd));
            var s = go.AddComponent<CreditsScenery>();
            s.Construct(fwd);
            return s;
        }

        void Construct(Vector3 fwd)
        {
            block = new GameObject("Credits").transform;
            block.SetParent(transform, false);
            block.localPosition = new Vector3(0f, 0f, Z);
            ink = GlowInk.Create("CreditsInk", block);
            kicker = UiLabel.Make(block, "Kicker", new Vector3(0f, 0.235f, 0f), 0.0034f, Menu.Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
            word = new HeroWord(block, new Vector3(0f, 0.178f, 0f), "RESONANCE", 0.075f, 0.022f);
            sub = UiLabel.Make(block, "Sub", new Vector3(0f, 0.118f, 0f), 0.0032f, Menu.Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
            thanks = UiLabel.Make(block, "Thanks", new Vector3(0f, -0.098f, 0f), 0.0044f, Palette.White, TextAnchor.MiddleCenter, FontStyle.Bold);
            int n = Rows.GetLength(0);
            roles = new UiLabel[n];
            names = new UiLabel[n];
            for (int i = 0; i < n; i++)
            {
                float y = 0.064f - i * 0.034f;
                roles[i] = UiLabel.Make(block, "Role" + i, new Vector3(-0.014f, y, 0f), 0.0027f, Menu.Accent, TextAnchor.MiddleRight, FontStyle.Bold);
                names[i] = UiLabel.Make(block, "Name" + i, new Vector3(0.014f, y, 0f), 0.0036f, Palette.White, TextAnchor.MiddleLeft, FontStyle.Normal);
            }
            foreach (var l in new[] { kicker, sub, thanks }) l.Visible = false;
            Vector3 vc = new Vector3(0f, 0.25f, 3.6f);
            vortex = Vortex.Spawn(transform.TransformPoint(vc), -fwd, Ember, 1.4f, 0f, 70, true, transform);
            Fixtures.Flare("CreditsCore", transform, vc, Ember, 1.3f);
            Build.Motes("CreditsEmbers", transform, new Vector3(0f, 0.2f, 2.8f), new Vector3(4f, 2.4f, 3f), Ember * 0.6f, 12f);
            Sfx.Play(Sound.Unlock, block.position, 0.45f, 0.8f);
        }

        public void Outro() { if (outro < 0f) outro = 0f; }

        static float Ease(float x) { x = Mathf.Clamp01(x); float u = 1f - x; return 1f - u * u * u; }
        static Color A(Color c, float a) { c.a = Mathf.Clamp01(c.a * a); return c; }

        void LateUpdate()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            age += dt;
            float outK = 1f;
            if (outro >= 0f)
            {
                outro += dt;
                outK = 1f - Ease(outro / 0.6f);
                if (vortex != null) vortex.transform.localScale = Vector3.one * Mathf.Max(0.001f, outK);
                if (outro > 0.65f) { Destroy(gameObject); return; }
            }
            float a = outK;
            Color acc = Menu.Accent;
            int seed = (int)(Time.unscaledTime * 24f);
            ink.Begin();
            kicker.Text = UiText.Scramble(Kicker, (age - 0.15f) * 34f, 3, seed);
            kicker.Show(A(acc, a));
            word.Animate(age - 0.3f, a, Color.Lerp(Palette.White, acc, 0.1f), 99f, -1f, ink, seed);
            sub.Text = UiText.Scramble(Sub, (age - 1.35f) * 34f, 3, seed);
            sub.Show(A(acc, a * 0.9f));
            float rk = Ease((age - 1.45f) / 0.5f);
            float half = word.Width * 0.5f;
            for (int s = -1; s <= 1; s += 2)
                ink.Line(new Vector3(0f, 0.098f, 0f), new Vector3(s * half * rk, 0.098f, 0f), 0.004f, A(acc, a * 0.85f), A(acc, a * 0.05f));
            ink.Star(new Vector3(0f, 0.098f, 0f), 0.022f * rk, A(Palette.White, a * 0.8f));

            int n = Rows.GetLength(0);
            for (int i = 0; i < n; i++)
            {
                float k = age - (2.0f + i * 0.55f);
                float e = Ease(k / 0.35f);
                roles[i].Text = UiText.Scramble(Rows[i, 0], k * 50f, 3, seed + i);
                names[i].Text = UiText.Prefix(Rows[i, 1], k * 60f);
                roles[i].Pos = new Vector3(-0.014f - 0.01f * (1f - e), 0.064f - i * 0.034f, 0f);
                names[i].Pos = new Vector3(0.014f + 0.01f * (1f - e), 0.064f - i * 0.034f, 0f);
                roles[i].Show(A(acc, a * e * 0.95f));
                names[i].Show(A(Palette.White, a * e));
                if (k > 0f) ink.Dot(new Vector3(0f, 0.064f - i * 0.034f, 0f), 0.008f, A(acc, a * e * 0.7f));
            }
            float tk = age - (2.0f + n * 0.55f + 0.2f);
            thanks.Text = UiText.Scramble(Thanks, tk * 30f, 3, seed);
            thanks.Show(A(Palette.White, a));
            if (tk > 0f)
            {
                float te = Ease(tk / 0.6f);
                ink.Flare(new Vector3(0f, -0.098f, 0f), 0.5f * te, 0.06f, A(acc, a * 0.35f * (1.2f - te)));
            }
            ink.End();
        }
    }
}
