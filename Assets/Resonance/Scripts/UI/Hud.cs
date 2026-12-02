using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// World-space HUD that lazily follows the head (no head-locked UI: it is uncomfortable on glasses), built as light
    /// on nothing for the additive see-through display: emissive type and soft glowing strokes, no filled panels.
    /// Layout echoes the concept art: corner brackets, location tag top-left, resonance meter top-centre, the objective
    /// card on the right (section tag, title, hint, check items, progress), toasts and warnings centred, subtitles low,
    /// integrity bottom-left, telemetry bottom-right. Everything animates in and out: brackets draw in, titles decode,
    /// hints type on, checks fill with a burst, the progress bar springs and pulses, damage cracks the integrity cells.
    /// Kept inside the Air 2 Ultra's ~52° diagonal field of view at 1.4 m.
    /// </summary>
    public class Hud : MonoBehaviour
    {
        static Hud I;
        const float Distance = 1.4f;
        const float FrameW = 0.46f, FrameH = 0.245f;
        const float CardX = 0.155f, CardTop = 0.205f, CardW = 0.27f;
        const float LocX = -0.446f, LocY = 0.236f;
        const float MeterY = 0.228f;
        const float HealthX = -0.446f, HealthY = -0.214f;
        const float ReadX = 0.305f, ReadY = -0.168f;
        static readonly Vector3 ToastC = new Vector3(0f, 0.075f, 0f);
        static readonly Vector3 WarnC = new Vector3(0f, 0.035f, 0f);
        static readonly Vector3 SubC = new Vector3(0f, -0.168f, 0f);
        const float TwoPi = Mathf.PI * 2f;

        Transform panel;
        GlowInk ink;
        UiLabel loc, header, title, hint, warnText, subText, toastBig, toastSmall, toastLabel, healthLabel, readout, meterLabel, progText;

        // follow
        Vector3 anchor;
        Quaternion anchorRot = Quaternion.identity;
        bool recentre = true, anchored;

        float now, dt, vis = 1f;
        Color accent = Palette.Yellow, accentFrom = Palette.Yellow, accentTo = Palette.Yellow;
        float accentK = 1f;
        float frameK, frameFlash, hurtFlash, panelShake;

        // location / section
        string locFull = "", headerFull = "";
        float locAge = 99f, headerAge = 99f, locW, headerW;

        // objective card
        class Item
        {
            public UiLabel label;
            public string text = "", wrapped = "";
            public bool done;
            public float age, flash, doneK = 0f;
            public int lines = 1;
        }
        readonly List<Item> items = new List<Item>();
        int itemCount;
        string titleFull = "", hintRaw = "", hintWrapped = "";
        bool cardOn;
        float cardAge = 99f, cardVis, hintAge = 99f, hintRate = 95f, cardFlash, cardDim = 1f;
        int hintLines;

        // progress
        float progTarget = -1f, progShown, progVis, progPulse = 1f, progFlash;
        int lastPct = -1;

        // toast
        string toastBigFull = "", toastSmallFull = "", toastLabelFull = "";
        float toastAge = 99f, toastDur, toastBigW;
        bool toastFanfare;

        // warning
        string warnFull = "";
        bool warnOn;
        float warnK, warnFlash, warnW, warnHalfH = 0.015f;

        // subtitles
        readonly Queue<(string, float)> lines = new Queue<(string, float)>();
        string subFull = "";
        float subTimer, subAge, subLinesH;

        // health
        int hp = -1, maxHp = 5;
        float[] cellFill = new float[0], cellTarget = new float[0], cellStart = new float[0], cellFlash = new float[0];
        float healthShake, critical;
        struct Shard { public Vector3 p, v; public float life; }
        readonly List<Shard> shards = new List<Shard>();

        // meter / telemetry
        float energy, peak, peakHold, readoutTimer;
        static readonly List<Vector3> wave = new List<Vector3>(40);

        void Awake()
        {
            I = this;
            panel = new GameObject("HudPanel").transform;
            panel.SetParent(transform, false);
            ink = GlowInk.Create("HudInk", panel);

            loc = Label("Location", new Vector3(LocX, LocY, 0), 0.0032f, TextAnchor.UpperLeft, FontStyle.Bold);
            header = Label("Header", new Vector3(CardX, CardTop, 0), 0.0029f, TextAnchor.UpperLeft, FontStyle.Bold);
            title = Label("Title", new Vector3(CardX, CardTop, 0), 0.0047f, TextAnchor.UpperLeft, FontStyle.Bold, 96);
            hint = Label("Hint", new Vector3(CardX, CardTop, 0), 0.0035f, TextAnchor.UpperLeft, FontStyle.Normal);
            progText = Label("ProgressPct", Vector3.zero, 0.0026f, TextAnchor.MiddleRight, FontStyle.Bold);
            warnText = Label("Warning", WarnC, 0.0046f, TextAnchor.MiddleCenter, FontStyle.Bold);
            subText = Label("Subtitle", SubC, 0.0043f, TextAnchor.MiddleCenter, FontStyle.Normal);
            toastBig = Label("ToastBig", ToastC, 0.0039f, TextAnchor.MiddleLeft, FontStyle.Bold, 128);
            toastSmall = Label("ToastSmall", ToastC, 0.0036f, TextAnchor.UpperCenter, FontStyle.Normal);
            toastLabel = Label("ToastLabel", ToastC, 0.0026f, TextAnchor.MiddleCenter, FontStyle.Bold);
            healthLabel = Label("Integrity", new Vector3(HealthX, HealthY + 0.019f, 0), 0.0024f, TextAnchor.UpperLeft, FontStyle.Bold);
            readout = Label("Telemetry", new Vector3(ReadX, ReadY, 0), 0.0022f, TextAnchor.UpperLeft, FontStyle.Normal);
            meterLabel = Label("MeterLabel", new Vector3(0f, MeterY - 0.0075f, 0), 0.0019f, TextAnchor.UpperCenter, FontStyle.Bold);
            meterLabel.Text = "RESONANCE";
            healthLabel.Text = "INTEGRITY";
            frameK = 0f;
        }

        UiLabel Label(string name, Vector3 pos, float size, TextAnchor a, FontStyle s, int fontSize = 64)
        {
            var l = UiLabel.Make(panel, name, pos, size, Palette.White, a, s, fontSize);
            l.Visible = false;
            return l;
        }

        // ---------------------------------------------------------------- helpers
        static Color A(Color c, float a) { c.a = Mathf.Clamp01(c.a * a); return c; }
        static float Ease(float x) { x = Mathf.Clamp01(x); float u = 1f - x; return 1f - u * u * u; }
        static float Clamp01(float x) => Mathf.Clamp01(x);
        int Seed => (int)(now * 24f);
        static Vector3 P(float x, float y) => new Vector3(x, y, 0f);

        Vector3 HeadPos => HandInput.I != null && HandInput.Head != null ? HandInput.Head.position : transform.position;

        // ---------------------------------------------------------------- frame
        void LateUpdate()
        {
            if (HandInput.I == null) return;
            var head = HandInput.Head;
            if (head == null) return;
            now = Time.unscaledTime;
            dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);

            Follow(head);
            vis = Mathf.MoveTowards(vis, Menu.Blocking ? 0.1f : 1f, dt * 3f);
            accentK = Mathf.MoveTowards(accentK, 1f, dt / 0.8f);
            accent = Color.Lerp(accentFrom, accentTo, Ease(accentK));
            UpdateEnergy();
            UpdateSubtitleQueue();

            ink.Begin();
            DrawFrame();
            DrawLocation();
            DrawMeter();
            DrawReticle();
            float cardBottom = DrawCard();
            DrawProgress(cardBottom);
            DrawToast();
            DrawWarning();
            DrawSubtitle();
            DrawHealth();
            DrawReadout();
            ink.End();
        }

        void Follow(Transform head)
        {
            Vector3 fwd = Vec.FlatNorm(head.forward);
            Vector3 want = head.position + fwd * Distance + Vector3.down * 0.05f;
            // Only recentre when the view has drifted sideways (yaw) or the player walked off, so text doesn't swim
            // with every head motion, and looking down at your hands doesn't drag the HUD around.
            float off = anchored ? Vector3.Angle(Vec.FlatNorm(anchor - head.position), fwd) : 180f;
            float far = anchored ? Vector3.Distance(anchor, want) : 9f;
            if (off > 18f || far > 0.45f) recentre = true;
            else if (off < 3f && far < 0.1f) recentre = false;
            if (!anchored) { anchor = want; anchorRot = Quaternion.LookRotation(fwd); anchored = true; }
            if (recentre)
            {
                float k = 1f - Mathf.Exp(-dt * 2.5f);
                anchor = Vector3.Lerp(anchor, want, k);
                anchorRot = Quaternion.Slerp(anchorRot, Quaternion.LookRotation(fwd), k);
            }
            panelShake = Mathf.MoveTowards(panelShake, 0f, dt * 3.5f);
            Vector3 jitter = panelShake > 0.001f ? anchorRot * new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), 0f) * (0.004f * panelShake * panelShake) : Vector3.zero;
            panel.SetPositionAndRotation(anchor + jitter, anchorRot);
        }

        void UpdateEnergy()
        {
            // resonance meter: how much power is in your hands right now
            float power = 0f;
            foreach (var pw in HandPowers.All)
                if (pw != null) power = Mathf.Max(power, pw.Holding ? 0.75f : pw.Pulling ? 0.9f : pw.ShieldUp ? 1f : 0.15f);
            energy = Mathf.MoveTowards(energy, power, Time.deltaTime * 2f + dt * 0.2f);
            if (energy >= peak) { peak = energy; peakHold = 0.9f; }
            else if ((peakHold -= dt) <= 0f) peak = Mathf.MoveTowards(peak, energy, dt * 0.35f);
        }

        // ---------------------------------------------------------------- chrome
        void DrawFrame()
        {
            frameK = Mathf.MoveTowards(frameK, 1f, dt / 0.9f);
            frameFlash = Mathf.MoveTowards(frameFlash, 0f, dt / 0.7f);
            hurtFlash = Mathf.MoveTowards(hurtFlash, 0f, dt / 0.45f);
            float k = Ease(frameK);
            Color c = Color.Lerp(Color.Lerp(Palette.White, accent, 0.3f), Palette.Red, hurtFlash);
            float a = vis * (0.32f + 0.45f * frameFlash + 0.55f * hurtFlash);
            const float L = 0.042f;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            {
                Vector3 corner = P(sx * FrameW, sy * FrameH);
                ink.Bracket(corner, -sx, -sy, L, 0.0046f, A(c, a), k);
                Vector3 inset = P(-sx * 0.0075f, -sy * 0.0075f);
                ink.Line(corner + inset, corner + inset + P(-sx * 0.013f * k, 0f), 0.0026f, A(c, a * 0.4f));
                ink.Dot(corner, 0.011f, A(c, a * 0.5f));
                if (k < 1f)
                {
                    ink.Dot(corner + P(-sx * L * k, 0f), 0.014f, A(Palette.White, vis * (1f - k)));
                    ink.Dot(corner + P(0f, -sy * L * k), 0.014f, A(Palette.White, vis * (1f - k)));
                }
            }
            // Fine scale ticks along the top and bottom edges, drawn from the centre outward.
            for (int i = -3; i <= 3; i++)
            {
                if (i == 0) continue;
                float tk = Clamp01(k * 4f - Mathf.Abs(i) * 0.4f);
                float x = i * 0.04f;
                ink.Line(P(x, -FrameH), P(x, -FrameH + 0.005f * tk), 0.002f, A(c, a * 0.35f));
            }
        }

        void DrawLocation()
        {
            locAge += dt;
            if (locFull.Length == 0) { loc.Visible = false; return; }
            float rev = (locAge - 0.05f) * 34f;
            loc.Text = UiText.Scramble(locFull, rev, 3, Seed);
            loc.Pos = P(LocX + 0.012f, LocY);
            loc.Show(A(Palette.White, vis * 0.86f * Clamp01(locAge * 6f)));
            float lineY = LocY - loc.LineH - 0.002f;
            float k = Ease((locAge - 0.08f) / 0.55f);
            ink.Draw(P(LocX, lineY), P(LocX + locW + 0.03f, lineY), k, 0.0028f, A(accent, vis * 0.7f), 1f);
            ink.Line(P(LocX + (locW + 0.03f) * k, lineY), P(LocX + (locW + 0.07f) * k, lineY), 0.0022f, A(accent, vis * 0.25f), A(accent, 0f));
            float pip = 0.6f + 0.4f * Mathf.Sin(now * 2.2f);
            ink.Dot(P(LocX + 0.004f, LocY - loc.Em * 0.55f), 0.009f, A(accent, vis * pip));
            ink.Star(P(LocX + 0.004f, LocY - loc.Em * 0.55f), 0.008f, A(Palette.White, vis * 0.5f * pip));
        }

        void DrawMeter()
        {
            const int n = 12;
            const float pitch = 0.0145f;
            float x0 = -(n - 1) * pitch * 0.5f;
            float a = vis;
            float lit = energy * n;
            Color dim = A(Palette.White, a * 0.1f);
            for (int i = 0; i < n; i++)
            {
                float f = Clamp01(lit - i);
                float x = x0 + i * pitch;
                float h = 0.0036f + 0.0012f * f;
                Vector3 b = P(x - 0.0016f, MeterY - h), t = P(x + 0.0016f, MeterY + h);
                if (f > 0.01f)
                {
                    float shimmer = i == Mathf.FloorToInt(lit) ? 0.75f + 0.25f * Mathf.Sin(now * 18f) : 1f;
                    ink.Line(b, t, 0.012f, A(accent, a * 0.16f * f));
                    ink.Line(b, t, 0.0044f, Color.Lerp(dim, A(accent, a * (0.35f + 0.6f * f) * shimmer), f));
                }
                else ink.Line(b, t, 0.0044f, dim);
            }
            ink.Line(P(x0 - 0.006f, MeterY - 0.0062f), P(-x0 + 0.006f, MeterY - 0.0062f), 0.0018f, A(Palette.White, a * 0.12f));
            ink.Line(P(x0 - 0.009f, MeterY - 0.005f), P(x0 - 0.009f, MeterY + 0.005f), 0.0022f, A(Palette.White, a * 0.28f));
            ink.Line(P(-x0 + 0.009f, MeterY - 0.005f), P(-x0 + 0.009f, MeterY + 0.005f), 0.0022f, A(Palette.White, a * 0.28f));
            if (peak > 0.02f)
            {
                float px = x0 + (peak * n - 0.5f) * pitch;
                ink.Dot(P(px, MeterY + 0.0075f), 0.007f, A(Palette.White, a * 0.6f));
            }
            meterLabel.Show(A(Palette.White, a * 0.32f));
        }

        void DrawReticle()
        {
            float e = energy;
            float r = 0.015f + 0.006f * e;
            float rot = now * (0.2f + 1.1f * e);
            Color c = A(Color.Lerp(Palette.White, accent, e), vis * (0.16f + 0.36f * e));
            for (int i = 0; i < 4; i++)
            {
                float a0 = rot + i * TwoPi / 4f;
                ink.Arc(Vector3.zero, r, a0, a0 + 0.8f, 0.0022f, c, A(c, 0.3f), 8);
            }
            ink.Dot(Vector3.zero, 0.004f, A(Palette.White, vis * 0.24f));
        }

        // ---------------------------------------------------------------- objective card
        float DrawCard()
        {
            // An unlock moment or a warning takes the focus: the card dims, and a new card waits for the toast to land.
            bool toastBusy = toastFanfare && toastAge < toastDur;
            float cdt = toastBusy && toastAge < 1.2f ? 0f : dt;
            cardDim = Mathf.MoveTowards(cardDim, toastBusy || warnOn ? 0.3f : 1f, dt * 3f);
            cardAge += cdt; hintAge += cdt; headerAge += dt;
            cardFlash = Mathf.MoveTowards(cardFlash, 0f, dt / 0.6f);
            cardVis = Mathf.MoveTowards(cardVis, cardOn ? 1f : 0f, dt / (cardOn ? 0.18f : 0.3f));
            if (cardVis <= 0.001f)
            {
                header.Visible = title.Visible = hint.Visible = false;
                for (int i = 0; i < items.Count; i++) items[i].label.Visible = false;
                return CardTop - 0.02f;
            }
            float a = vis * cardVis * cardDim;
            float x = CardX, y = CardTop;

            // section tag
            header.Text = UiText.Scramble(headerFull, headerAge * 40f, 2, Seed);
            header.Pos = P(x + 0.014f, y);
            header.Show(A(accent, a * 0.95f));
            float hy = y - header.Em * 0.55f;
            ink.Dot(P(x + 0.005f, hy), 0.008f, A(accent, a));
            float hx0 = x + 0.014f + headerW + 0.01f, hx1 = x + CardW - 0.004f;
            if (hx1 > hx0) ink.Draw(P(hx0, hy), P(hx1, hy), Ease((cardAge - 0.1f) / 0.5f), 0.0022f, A(Palette.White, a * 0.16f));
            y -= header.LineH + 0.001f;

            // title: decodes left to right behind a glowing cursor
            float trev = (cardAge - 0.05f) * 30f;
            bool typing = trev < titleFull.Length + 3;
            title.Text = typing ? UiText.Scramble(titleFull, trev, 3, Seed) : titleFull;
            title.Pos = P(x + 0.011f, y);
            title.Show(A(Palette.White, a));
            if (typing && trev > 0f)
            {
                float cx = x + 0.011f + title.Measure(title.Text) + 0.004f;
                float em = title.Em;
                ink.Line(P(cx, y - em * 0.2f), P(cx, y - em * 0.92f), 0.006f, A(accent, a));
                ink.Dot(P(cx, y - em * 0.55f), 0.03f, A(accent, a * 0.25f));
            }
            y -= title.LineH * 0.96f;

            // hint types on
            if (hintWrapped.Length > 0)
            {
                hint.Text = UiText.Prefix(hintWrapped, hintAge * hintRate);
                hint.Pos = P(x + 0.012f, y);
                hint.Show(A(Palette.White, a * 0.8f));
                y -= hintLines * hint.LineH + 0.007f;
            }
            else { hint.Visible = false; y -= 0.003f; }

            // check items
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (i >= itemCount) { it.label.Visible = false; continue; }
                it.age += cdt;
                it.flash = Mathf.MoveTowards(it.flash, 0f, dt / 0.5f);
                it.doneK = Mathf.MoveTowards(it.doneK, it.done ? 1f : 0f, dt / 0.3f);
                float ia = Ease(it.age / 0.25f);
                float ix = x + 0.012f + (1f - ia) * 0.014f;
                float em = it.label.Em;
                Vector3 box = P(ix + 0.005f, y - em * 0.56f);
                float s = 0.0088f;
                Color boxC = Color.Lerp(Palette.White, accent, it.doneK);
                ink.Rect(box, s, s, 0.0024f, A(boxC, a * ia * (0.55f + 0.35f * it.doneK)));
                if (it.doneK > 0.01f)
                {
                    float d = Ease(it.doneK);
                    ink.Line(box - P(s * 0.16f, 0f), box + P(s * 0.16f, 0f), s * 0.95f * d, A(accent, a * ia * d));
                    if (it.done && it.doneK < 1f) ink.Ring(box, s * (0.7f + 1.8f * d), 0.003f, A(Palette.White, a * (1f - d)), 20);
                }
                it.label.Pos = P(ix + 0.016f, y);
                Color tc = it.done ? A(Color.Lerp(Palette.White, accent, 0.6f), 0.62f) : A(Palette.White, 0.92f);
                it.label.Show(A(Color.Lerp(tc, Palette.White, it.flash), a * ia));
                if (it.flash > 0.01f) ink.Dot(box, 0.03f, A(accent, a * it.flash * 0.5f));
                y -= Mathf.Max(it.lines * it.label.LineH, 0.019f) + 0.004f;
            }

            float bottom = y - 0.004f;
            if (progVis > 0.001f) bottom -= 0.026f * Ease(progVis);

            // accent rail down the left edge, corner brackets on the right
            float rk = Ease(cardAge / 0.3f) * Ease(cardVis);
            Vector3 top = P(x, CardTop + 0.004f), bot = P(x, bottom);
            Vector3 railEnd = Vector3.Lerp(top, bot, rk);
            ink.Line(top, railEnd, 0.011f, A(accent, a * (0.12f + 0.35f * cardFlash)));
            ink.Line(top, railEnd, 0.0036f, A(accent, a * 0.9f), A(accent, a * 0.35f));
            if (rk < 0.999f) ink.Dot(railEnd, 0.014f, A(Palette.White, a * (1f - rk)));
            float bk = Ease((cardAge - 0.15f) / 0.4f) * cardVis;
            ink.Bracket(P(x + CardW, CardTop + 0.004f), -1f, -1f, 0.018f, 0.0028f, A(Palette.White, a * 0.32f), bk);
            ink.Bracket(P(x + CardW, bottom), -1f, 1f, 0.018f, 0.0028f, A(Palette.White, a * 0.32f), bk);
            return bottom;
        }

        void SetItems(string[] src, bool fresh)
        {
            int n = src == null ? 0 : src.Length;
            while (items.Count < n)
            {
                var it = new Item { label = Label("Item" + items.Count, Vector3.zero, 0.0035f, TextAnchor.UpperLeft, FontStyle.Normal) };
                items.Add(it);
            }
            for (int i = 0; i < n; i++)
            {
                string s = src[i] ?? "";
                bool marked = s.Length > 0 && (s[0] == '■' || s[0] == '□');
                bool done = s.Length > 0 && s[0] == '■';
                string text = marked ? s.Substring(s.Length > 1 && s[1] == ' ' ? 2 : 1) : s;
                var it = items[i];
                if (i >= itemCount || fresh)
                {
                    it.text = text; it.done = done; it.doneK = done ? 1f : 0f; it.flash = 0f;
                    it.age = fresh ? -(0.3f + i * 0.08f) : -0.02f;
                    Rewrap(it);
                    continue;
                }
                if (text != it.text) { it.text = text; it.flash = 1f; Rewrap(it); }
                if (done != it.done)
                {
                    it.done = done;
                    it.flash = 1f;
                    if (done) Sfx.Play(Sound.Button, HeadPos, 0.32f, 1.3f);
                }
            }
            itemCount = n;
        }

        void Rewrap(Item it)
        {
            it.wrapped = it.label.Wrap(it.text, CardW - 0.04f);
            it.lines = Mathf.Max(1, UiText.Lines(it.wrapped));
            it.label.Text = it.wrapped;
        }

        // ---------------------------------------------------------------- progress
        void DrawProgress(float cardBottom)
        {
            bool want = progTarget >= 0f;
            progVis = Mathf.MoveTowards(progVis, want ? 1f : 0f, dt / (want ? 0.25f : 0.3f));
            progFlash = Mathf.MoveTowards(progFlash, 0f, dt / 0.7f);
            if (progVis <= 0.001f) { progText.Visible = false; return; }
            if (want) progShown += (progTarget - progShown) * (1f - Mathf.Exp(-dt * 9f));
            float a = vis * progVis;
            float py = cardBottom + 0.016f;
            float x0 = CardX + 0.013f, x1 = CardX + CardW - 0.052f, len = x1 - x0;
            float draw = Ease(progVis);
            Color fc = Color.Lerp(accent, Palette.White, progFlash * 0.75f);

            ink.Line(P(x0, py), P(x0 + len * draw, py), 0.0026f, A(Palette.White, a * 0.16f));
            for (int i = 1; i < 4; i++)
            {
                float tx = x0 + len * i * 0.25f;
                if (tx <= x0 + len * draw) ink.Line(P(tx, py - 0.0032f), P(tx, py + 0.0032f), 0.0018f, A(Palette.White, a * 0.22f));
            }
            ink.Line(P(x0, py - 0.0045f), P(x0, py + 0.0045f), 0.0022f, A(Palette.White, a * 0.35f));
            ink.Line(P(x1, py - 0.0045f), P(x1, py + 0.0045f), 0.0022f, A(Palette.White, a * 0.35f * draw));

            float f = Clamp01(progShown);
            float hx = x0 + len * f * draw;
            if (f > 0.002f)
            {
                ink.Line(P(x0, py), P(hx, py), 0.013f, A(fc, a * 0.1f), A(fc, a * 0.3f));
                ink.Line(P(x0, py), P(hx, py), 0.0044f, A(fc, a * 0.55f), A(fc, a));
                // a slow highlight travels along the fill
                float sp = Mathf.Repeat(now * 0.55f, 1.5f) - 0.25f;
                if (sp > 0f && sp < 1f)
                {
                    float sx = Mathf.Lerp(x0, hx, sp);
                    ink.Line(P(sx - 0.014f, py), P(sx, py), 0.005f, A(Palette.White, 0f), A(Palette.White, a * 0.45f));
                    ink.Line(P(sx, py), P(sx + 0.014f, py), 0.005f, A(Palette.White, a * 0.45f), A(Palette.White, 0f));
                }
                ink.Dot(P(hx, py), 0.017f, A(fc, a * 0.5f));
                ink.Star(P(hx, py), 0.022f + 0.02f * progFlash, A(Palette.White, a * (0.5f + 0.2f * Mathf.Sin(now * 7f) + 0.3f * progFlash)));
            }
            if (progPulse < 1f)
            {
                progPulse = Mathf.Min(1f, progPulse + dt / 0.4f);
                float px = Mathf.Lerp(x0, hx, Ease(progPulse));
                ink.Dot(P(px, py), 0.024f, A(Palette.White, a * (1f - progPulse) * 0.8f));
            }
            if (progFlash > 0.01f) ink.Streak(P(hx, py), 0.12f * progFlash + 0.02f, 0.016f, A(fc, a * progFlash));

            int pct = Mathf.RoundToInt(f * 100f);
            if (pct != lastPct) { lastPct = pct; progText.Text = pct + "%"; }
            progText.Pos = P(CardX + CardW - 0.003f, py);
            progText.Show(A(accent, a * 0.85f));
        }

        // ---------------------------------------------------------------- toast (unlock moment)
        void DrawToast()
        {
            toastAge += dt;
            if (toastAge >= toastDur || toastBigFull.Length == 0)
            {
                toastBig.Visible = toastSmall.Visible = toastLabel.Visible = false;
                return;
            }
            float remain = toastDur - toastAge;
            float outK = Clamp01(remain / 0.45f);
            float a = vis * Ease(outK);
            Vector3 c = ToastC;
            float age = toastAge;

            if (toastFanfare)
            {
                // burst: anamorphic streak, shockwave ring, radial sparks
                float e = Ease(age / 0.55f);
                if (age < 0.7f)
                {
                    ink.Streak(c, 0.06f + 0.75f * e, 0.05f, A(accent, vis * (1f - e)));
                    ink.Streak(c, 0.03f + 0.4f * e, 0.016f, A(Palette.White, vis * (1f - e)));
                    ink.Ring(c, 0.02f + 0.26f * e, 0.006f * (1f - e) + 0.002f, A(accent, vis * 0.7f * (1f - e)));
                    for (int i = 0; i < 16; i++)
                    {
                        float ang = i / 16f * TwoPi + 0.2f;
                        float ei = Ease((age - 0.03f * (i % 3)) / 0.6f);
                        Vector3 d = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang) * 0.55f, 0f);
                        ink.Line(c + d * (0.03f + 0.17f * ei), c + d * (0.045f + 0.21f * ei), 0.004f, A(Palette.White, vis * (1f - ei) * 0.9f));
                    }
                }
                ink.Flare(c, 0.5f, 0.12f, A(accent, a * (0.08f + 0.06f * Mathf.Sin(now * 2f))));
            }

            // rule lines above and below the word, drawn out from the centre and pulled back in at the end
            float half = Mathf.Max(toastBigW * 0.5f + 0.04f, 0.16f);
            float lk = Ease((age - 0.05f) / 0.4f) * Ease(outK * 1.4f);
            float yUp = c.y + 0.036f, yDn = c.y - 0.034f;
            for (int s = -1; s <= 1; s += 2)
            {
                ink.Line(P(0f, yUp), P(s * half * lk, yUp), 0.0034f, A(accent, a * 0.9f), A(accent, a * 0.2f));
                ink.Line(P(0f, yDn), P(s * half * lk * 0.75f, yDn), 0.0026f, A(accent, a * 0.55f), A(accent, a * 0.05f));
                ink.Dot(P(s * half * lk, yUp), 0.01f, A(Palette.White, a * 0.8f));
            }
            ink.Star(P(0f, yUp), 0.016f, A(Palette.White, a * 0.8f));

            // label, word, description
            if (toastLabelFull.Length > 0)
            {
                toastLabel.Text = UiText.Scramble(toastLabelFull, (age - 0.08f) * 40f, 3, Seed);
                toastLabel.Pos = P(0f, yUp + 0.011f);
                toastLabel.Show(A(accent, a));
            }
            else toastLabel.Visible = false;

            float rev = toastFanfare ? (age - 0.12f) * 24f : age * 60f;
            toastBig.Text = UiText.Scramble(toastBigFull, rev, 3, Seed);
            toastBig.Pos = P(-toastBigW * 0.5f, c.y);
            toastBig.Show(A(Color.Lerp(Palette.White, accent, 0.12f), a));
            if (rev > 0f && rev < toastBigFull.Length + 3)
            {
                float cx = -toastBigW * 0.5f + toastBig.Measure(toastBig.Text) + 0.006f;
                ink.Line(P(cx, c.y - 0.022f), P(cx, c.y + 0.022f), 0.008f, A(accent, a));
            }

            float sk = Ease((age - (toastFanfare ? 0.12f + toastBigFull.Length / 24f : 0.05f)) / 0.35f);
            toastSmall.Pos = P(0f, yDn - 0.008f - 0.004f * (1f - sk));
            toastSmall.Show(A(Palette.White, a * 0.85f * sk));
        }

        // ---------------------------------------------------------------- warning
        void DrawWarning()
        {
            warnK = Mathf.MoveTowards(warnK, warnOn ? 1f : 0f, dt / (warnOn ? 0.15f : 0.25f));
            warnFlash = Mathf.MoveTowards(warnFlash, 0f, dt / 0.4f);
            if (warnK <= 0.001f) { warnText.Visible = false; return; }
            float pulse = 0.62f + 0.38f * (0.5f + 0.5f * Mathf.Cos(now * TwoPi * 1.6f));
            float a = vis * Ease(warnK);
            Color red = Palette.Red;
            warnText.Pos = WarnC;
            warnText.Show(A(Color.Lerp(red, Palette.White, warnFlash * 0.6f + 0.15f), a * pulse));
            float hw = warnW * 0.5f;
            float spread = (1f - Ease(warnK)) * 0.03f;
            for (int s = -1; s <= 1; s += 2)
            {
                for (int j = 0; j < 3; j++)
                {
                    float x = s * (hw + 0.02f + j * 0.012f + spread);
                    float k = 0.25f + 0.75f * Mathf.Pow(0.5f + 0.5f * Mathf.Sin(now * 8f - j * 1.3f), 2f);
                    Color cc = A(red, a * k);
                    // chevrons point inward at the text
                    ink.Line(P(x + s * 0.004f, WarnC.y + 0.0065f), P(x - s * 0.003f, WarnC.y), 0.0036f, cc);
                    ink.Line(P(x - s * 0.003f, WarnC.y), P(x + s * 0.004f, WarnC.y - 0.0065f), 0.0036f, cc);
                }
                float ry = warnHalfH + 0.008f;
                ink.Line(P(0f, WarnC.y + ry), P(s * (hw + 0.06f) * Ease(warnK), WarnC.y + ry), 0.0026f, A(red, a * pulse * 0.6f), A(red, 0f));
                ink.Line(P(0f, WarnC.y - ry), P(s * (hw + 0.06f) * Ease(warnK), WarnC.y - ry), 0.0026f, A(red, a * pulse * 0.6f), A(red, 0f));
            }
            ink.Flare(WarnC, warnW + 0.2f, 0.06f + warnHalfH * 2f, A(red, a * (0.07f + 0.25f * warnFlash)));
        }

        // ---------------------------------------------------------------- subtitles
        void UpdateSubtitleQueue()
        {
            float gdt = Time.deltaTime;   // game time: subtitles pause with the game
            subTimer -= gdt;
            subAge += gdt;
            if (subTimer <= 0f)
            {
                if (lines.Count > 0)
                {
                    var (l, s) = lines.Dequeue();
                    subFull = subText.Wrap(l ?? "", 0.54f);
                    subLinesH = Mathf.Max(1, UiText.Lines(subFull)) * subText.LineH;
                    subText.Text = subFull;
                    subTimer = s;
                    subAge = 0f;
                }
                else if (subFull.Length > 0) { subFull = ""; subText.Text = ""; }
            }
        }

        void DrawSubtitle()
        {
            if (subFull.Length == 0) { subText.Visible = false; return; }
            float fin = Ease(subAge / 0.2f), fout = Clamp01(subTimer / 0.22f);
            float a = Mathf.Max(vis, 0.6f) * fin * fout;
            subText.Pos = SubC + P(0f, -0.004f * (1f - fin));
            subText.Show(A(Palette.White, a * 0.94f));
            float topY = SubC.y + subLinesH * 0.5f + 0.008f;
            float dk = Ease((subAge - 0.05f) / 0.3f);
            ink.Line(P(-0.014f * dk, topY), P(0.014f * dk, topY), 0.0032f, A(accent, a * 0.6f));
            ink.Dot(P(0f, topY), 0.008f, A(accent, a * 0.5f));
        }

        // ---------------------------------------------------------------- integrity
        void EnsureCells(int max)
        {
            if (cellFill.Length == max) return;
            System.Array.Resize(ref cellFill, max);
            System.Array.Resize(ref cellTarget, max);
            System.Array.Resize(ref cellStart, max);
            System.Array.Resize(ref cellFlash, max);
        }

        void SetHealth(int value, int max)
        {
            max = Mathf.Clamp(max, 1, 12);
            value = Mathf.Clamp(value, 0, max);
            EnsureCells(max);
            maxHp = max;
            float t = Time.unscaledTime;
            if (hp < 0)
            {
                for (int i = 0; i < max; i++) { cellTarget[i] = i < value ? 1f : 0f; cellStart[i] = t + 0.4f + i * 0.08f; }
            }
            else if (value < hp)
            {
                for (int i = value; i < Mathf.Min(hp, max); i++)
                {
                    cellTarget[i] = 0f; cellStart[i] = t; cellFlash[i] = 1f;
                    Vector3 c = CellCentre(i);
                    for (int k = 0; k < 7; k++)
                    {
                        float ang = Random.Range(0.15f, Mathf.PI - 0.15f) + (k % 2 == 0 ? 0f : Mathf.PI);
                        shards.Add(new Shard { p = c, v = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang) * 0.8f, 0f) * Random.Range(0.06f, 0.16f), life = 1f });
                    }
                }
                for (int i = 0; i < value; i++) cellFlash[i] = Mathf.Max(cellFlash[i], 0.6f);
                healthShake = 1f;
                hurtFlash = 1f;
                panelShake = 1f;
            }
            else if (value > hp)
            {
                for (int i = 0; i < max; i++)
                {
                    float target = i < value ? 1f : 0f;
                    if (target > cellTarget[i]) { cellStart[i] = t + (i - Mathf.Max(0, hp)) * 0.09f; cellFlash[i] = 0.8f; }
                    cellTarget[i] = target;
                }
            }
            hp = value;
        }

        Vector3 CellCentre(int i) => P(HealthX + 0.0085f + i * 0.0215f, HealthY);

        void DrawHealth()
        {
            if (hp < 0) { healthLabel.Visible = false; return; }
            healthShake = Mathf.MoveTowards(healthShake, 0f, dt / 0.5f);
            bool crit = hp <= 1 && maxHp > 1;
            critical = Mathf.MoveTowards(critical, crit ? 1f : 0f, dt * 2f);
            float t = Time.unscaledTime;
            Vector3 jit = healthShake > 0.01f ? P(Random.Range(-1f, 1f), Random.Range(-1f, 1f)) * (0.004f * healthShake * healthShake) : Vector3.zero;
            float pulse = 0.5f + 0.5f * Mathf.Sin(now * TwoPi * 2.2f);
            Color baseC = Color.Lerp(Palette.Blue, Palette.Red, critical);
            float a = vis;

            healthLabel.Text = crit ? "INTEGRITY  ·  CRITICAL" : "INTEGRITY";
            healthLabel.Pos = P(HealthX, HealthY + 0.019f) + jit;
            healthLabel.Show(A(Color.Lerp(Palette.White, Palette.Red, critical), a * (0.45f + 0.4f * critical * pulse)));

            const float w = 0.017f, h = 0.0064f;
            for (int i = 0; i < maxHp; i++)
            {
                if (t >= cellStart[i]) cellFill[i] = Mathf.MoveTowards(cellFill[i], cellTarget[i], dt * (cellTarget[i] > cellFill[i] ? 5f : 4f));
                cellFlash[i] = Mathf.MoveTowards(cellFlash[i], 0f, dt / 0.45f);
                Vector3 c = CellCentre(i) + jit;
                float f = cellFill[i];
                bool lastAlive = crit && i == 0 && cellTarget[i] > 0.5f;
                float cellA = a * (lastAlive ? 0.55f + 0.45f * pulse : 1f);
                ink.Rect(c, w, h, 0.0022f, A(Color.Lerp(Palette.White, baseC, 0.5f), a * (0.22f + 0.25f * f)));
                if (f > 0.01f)
                {
                    Vector3 l = c - P(w * 0.5f - 0.0028f, 0f);
                    Vector3 r = l + P((w - 0.0056f) * f, 0f);
                    ink.Line(l, r, 0.014f, A(baseC, cellA * 0.14f * f));
                    ink.Line(l, r, 0.0052f, A(Color.Lerp(baseC, Palette.White, cellFlash[i] * 0.7f), cellA * (0.6f + 0.4f * f)));
                }
                else ink.Line(c + P(-0.003f, -0.002f), c + P(0.003f, 0.002f), 0.0018f, A(baseC, a * 0.25f));   // crack mark
                if (cellFlash[i] > 0.01f) ink.Dot(c, 0.03f, A(cellTarget[i] > 0.5f ? Palette.White : Palette.Red, a * cellFlash[i] * 0.55f));
            }
            for (int i = shards.Count - 1; i >= 0; i--)
            {
                var s = shards[i];
                s.life -= dt / 0.55f;
                if (s.life <= 0f) { shards.RemoveAt(i); continue; }
                s.v += Vector3.down * 0.18f * dt;
                s.p += s.v * dt;
                shards[i] = s;
                ink.Line(s.p, s.p - s.v * 0.06f, 0.003f, A(Color.Lerp(Palette.Red, Palette.White, s.life), a * s.life));
            }
        }

        // ---------------------------------------------------------------- telemetry
        void DrawReadout()
        {
            readoutTimer -= dt;
            if (readoutTimer <= 0f)
            {
                readoutTimer = 0.35f;
                var hl = Arena.Placed ? Arena.HeadLocal : Vector3.zero;
                readout.Text = $"RES FIELD   {Random.Range(92, 99)}.{Random.Range(0, 9)}%\nPOS  {hl.x:+0.00;-0.00} {hl.z:+0.00;-0.00}\nLINK XR-HANDS  {(HandInput.Left.tracked ? "L" : "-")}{(HandInput.Right.tracked ? "R" : "-")}\nANOMALY  {Random.Range(310, 999)} Hz"
                    + (Time.unscaledTime - checkpointAt < 3.5f ? "\nCHECKPOINT  ·  SAVED" : "\nMENU + HINT  ·  LEFT PALM");
            }
            readout.Show(A(Palette.White, vis * 0.42f));
            // live waveform of the field: calm at rest, agitated when power is in your hands
            wave.Clear();
            float amp = 0.0025f + 0.008f * energy;
            float y0 = ReadY - 0.066f;
            for (int i = 0; i < 30; i++)
            {
                float u = i / 29f;
                float x = ReadX + u * 0.13f;
                float env = Mathf.Sin(u * Mathf.PI);
                float s = Mathf.Sin(u * 21f - now * 5.5f) * 0.6f + Mathf.Sin(u * 47f + now * 9f) * 0.25f * (0.4f + energy) + (Mathf.PerlinNoise(u * 6f, now * 2.5f) - 0.5f) * 0.6f;
                wave.Add(P(x, y0 + s * amp * env));
            }
            ink.Polyline(wave, 0.0024f, A(accent, vis * 0.2f), A(accent, vis * 0.55f));
            ink.Line(P(ReadX, y0 - 0.011f), P(ReadX + 0.13f, y0 - 0.011f), 0.0016f, A(Palette.White, vis * 0.1f));
        }

        // ---------------------------------------------------------------- static API
        public static void Section(string tag)
        {
            if (!I) return;
            tag = tag ?? "";
            if (tag == I.locFull) return;
            I.locFull = tag; I.locAge = 0f; I.locW = I.loc.Measure(tag);
            I.headerFull = tag; I.headerAge = 0f; I.headerW = I.header.Measure(tag);
            I.frameFlash = 1f;
        }

        /// <summary>Per-level accent colour (brackets, card rail, checks, meter, progress). Blends over 0.8 s.</summary>
        public static void Accent(Color c)
        {
            if (!I) return;
            I.accentFrom = I.accent;
            I.accentTo = c;
            I.accentK = 0f;
            I.frameFlash = 1f;
        }

        /// <summary>The accent colour currently shown.</summary>
        public static Color CurrentAccent => I ? I.accent : Palette.Yellow;

        /// <summary>The current objective's hint text (read out when the player is stuck or asks for a hint).</summary>
        public static string LastHint { get; private set; } = "";

        public static void Objective(string name, string hintText, string[] items)
        {
            if (!I) return;
            name = name ?? "";
            hintText = hintText ?? "";
            LastHint = name.Length == 0 ? "" : hintText;
            if (name.Length == 0)
            {
                I.cardOn = false;
                return;
            }
            bool fresh = name != I.titleFull || !I.cardOn;
            if (fresh)
            {
                I.titleFull = name;
                I.cardOn = true;
                I.cardAge = 0f;
                I.cardFlash = 1f;
                I.headerAge = 0f;
                I.SetHint(hintText, -0.22f, 95f);
                I.itemCount = 0;
                I.SetItems(items, true);
                Sfx.Play(Sound.Button, I.HeadPos, 0.16f, 1.6f);
                return;
            }
            if (hintText != I.hintRaw) I.SetHint(hintText, 0f, 170f);
            I.SetItems(items, false);
        }

        void SetHint(string raw, float age, float rate)
        {
            hintRaw = raw;
            // Long instructions set a little smaller so the card stays compact inside the view.
            hint.Size = 0.0035f;
            hintWrapped = hint.Wrap(raw, CardW - 0.022f);
            hintLines = UiText.Lines(hintWrapped);
            if (hintLines > 5)
            {
                hint.Size = 0.003f;
                hintWrapped = hint.Wrap(raw, CardW - 0.022f);
                hintLines = UiText.Lines(hintWrapped);
            }
            hintAge = age;
            hintRate = rate;
        }

        public static void Progress(float p)
        {
            if (!I) return;
            if (p < 0f) { I.progTarget = -1f; return; }
            if (I.progTarget < 0f) { I.progShown = 0f; I.progPulse = 1f; }
            else if (p > I.progTarget + 0.02f) I.progPulse = 0f;
            if (p >= 0.999f && I.progTarget < 0.999f) I.progFlash = 1f;
            I.progTarget = Mathf.Clamp01(p);
        }

        public static void Warning(string text)
        {
            if (!I) return;
            if (string.IsNullOrEmpty(text)) { I.warnOn = false; return; }
            if (!I.warnOn || text != I.warnFull)
            {
                if (!I.warnOn) Sfx.Play(Sound.Button, I.HeadPos, 0.4f, 0.55f);
                I.warnFlash = 1f;
            }
            if (text != I.warnFull)
            {
                I.warnFull = text;
                string wrapped = I.warnText.Wrap(text, 0.34f);
                I.warnText.Text = wrapped;
                I.warnW = I.warnText.Measure(wrapped);
                I.warnHalfH = UiText.Lines(wrapped) * I.warnText.LineH * 0.5f;
            }
            I.warnOn = true;
        }

        public static void Say(string line, float seconds = 4f) { if (I && Save.Subtitles) I.lines.Enqueue((line, seconds)); }

        public static void ClearSay()
        {
            if (!I) return;
            I.lines.Clear();
            I.subTimer = Mathf.Min(I.subTimer, 0.2f);   // let the current line fade out instead of vanishing
        }

        public static void Toast(string big, string small, float seconds = 4f)
        {
            if (!I) return;
            big = big ?? "";
            small = small ?? "";
            bool active = I.toastAge < I.toastDur;
            if (active && big == I.toastBigFull)
            {
                // Same toast refreshed (System Check updates it every frame): update the line, keep the animation.
                if (small != I.toastSmallFull) { I.toastSmallFull = small; I.toastSmall.Text = I.toastSmall.Wrap(small, 0.42f); }
                I.toastDur = Mathf.Max(I.toastDur, I.toastAge + seconds);
                return;
            }
            I.toastBigFull = big;
            I.toastSmallFull = small;
            I.toastBig.Text = "";
            I.toastSmall.Text = I.toastSmall.Wrap(small, 0.42f);
            I.toastBigW = I.toastBig.Measure(big);
            I.toastAge = 0f;
            I.toastDur = Mathf.Max(0.5f, seconds);
            I.toastFanfare = seconds >= 1.5f;
            bool complete = big.Contains("COMPLETE");
            I.toastLabelFull = I.toastFanfare && !complete ? "NEW ABILITY" : "";
            if (I.toastFanfare)
            {
                I.frameFlash = 1f;
                if (!complete) Sfx.Play(Sound.Chime, I.HeadPos, 0.28f, 1.15f);
            }
        }

        public static void Health(int hp, int max)
        {
            if (!I) return;
            I.SetHealth(hp, max);
        }

        public static string Check(bool done, string text) => (done ? "■ " : "□ ") + text;

        static float checkpointAt = -99f;
        /// <summary>A quiet "checkpoint saved" line in the telemetry block for a few seconds.</summary>
        public static void CheckpointSaved()
        {
            checkpointAt = Time.unscaledTime;
            if (I) I.readoutTimer = 0f;
        }
    }
}
