using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// World-space button operated by hand: aim and pinch, or poke it with a fingertip. Mouse click in the simulator.
    /// Light, not a box: an accent spine, hairlines that extend on hover, corner ticks and a faint underglow. Hover
    /// ticks softly and slides the label; a press sinks the button, flashes a sweep along it and clicks; letting go
    /// springs it back with a lighter tick. "LABEL  ·  VALUE  (note)" renders as a label, a right-aligned value in the
    /// accent and a small note under the label.
    /// </summary>
    public class MenuButton : MonoBehaviour
    {
        public Action onClick;
        public bool Hovered { get; private set; }

        internal float width, height = Menu.ButtonHeight;
        internal bool centered;
        internal int index;
        internal float appearDelay;
        internal bool interactable = true;
        internal float hoverK, pressK, flashK, releaseK;
        UiLabel label, value, note;
        BoxCollider col;
        MenuPanel panel;
        GlowInk ownInk;
        float cooldown, clickIn = -1f, pressedFor;
        bool held, primed;
        HandState presser;
        readonly bool[] poking = new bool[2];

        public static MenuButton Create(Transform parent, Vector3 local, string text, float width = 0.34f)
        {
            var go = new GameObject("Btn_" + text);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            var b = go.AddComponent<MenuButton>();
            b.width = width;
            b.col = go.AddComponent<BoxCollider>();
            b.col.size = new Vector3(width, b.height, 0.03f);
            b.label = UiLabel.Make(go.transform, "Label", Vector3.zero, 0.0036f, Palette.White, TextAnchor.MiddleLeft, FontStyle.Bold);
            b.value = UiLabel.Make(go.transform, "Value", Vector3.zero, 0.0033f, Menu.Accent, TextAnchor.MiddleRight, FontStyle.Bold);
            b.note = UiLabel.Make(go.transform, "Note", Vector3.zero, 0.0021f, Palette.White, TextAnchor.MiddleLeft, FontStyle.Normal);
            b.label.Visible = b.value.Visible = b.note.Visible = false;
            b.SetText(text);
            b.panel = parent != null ? parent.GetComponentInParent<MenuPanel>() : null;
            if (b.panel != null) b.panel.Register(b);
            else b.ownInk = GlowInk.Create("ButtonInk", go.transform);
            return b;
        }

        public void SetText(string t)
        {
            t = t ?? "";
            string l = t, v = "", n = "";
            int sep = t.IndexOf("  ·  ", StringComparison.Ordinal);
            if (sep >= 0)
            {
                l = t.Substring(0, sep);
                v = t.Substring(sep + 5);
                int open = v.IndexOf("  (", StringComparison.Ordinal);
                if (open >= 0)
                {
                    n = v.Substring(open + 3).TrimEnd(')', ' ');
                    v = v.Substring(0, open);
                }
            }
            label.Text = l;
            value.Text = v;
            note.Text = n.ToUpperInvariant();
            Fit(0.0036f);
        }

        /// <summary>Shrink the label (never below a readable size) so it always fits inside the button.</summary>
        void Fit(float size)
        {
            label.Size = size;
            float avail = centered ? width - 0.012f : width - 0.045f - (value.Text.Length > 0 ? value.Measure(value.Text) + 0.02f : 0f);
            float w = label.Measure(label.Text);
            if (w > avail && w > 0f) label.Size = Mathf.Max(0.0024f, size * avail / w);
            float nw = note.Measure(note.Text), navail = width - 0.045f;
            if (nw > navail && nw > 0f) note.Size = Mathf.Max(0.0017f, 0.0021f * navail / nw);
        }

        /// <summary>Centred label (secondary row on the title screen).</summary>
        internal void SetCentered(float labelSize)
        {
            centered = true;
            label.TM.anchor = TextAnchor.MiddleCenter;
            label.TM.alignment = TextAlignment.Center;
            Fit(labelSize);
        }

        internal void DisableCollider() { if (col != null) col.enabled = false; }

        bool Ready => panel == null || panel.ButtonReady(this);

        void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            cooldown -= dt;
            bool hov = false, press = false, anyPoke = false;
            HandState by = null;
            if (interactable && col != null && col.enabled && HandInput.I != null)
            {
                for (int k = 0; k < 2; k++)
                {
                    var h = k == 0 ? HandInput.Right : HandInput.Left;
                    if (h == null || !h.tracked) { poking[k] = false; continue; }
                    var ray = new Ray(h.aimOrigin - h.aimDir * 0.05f, h.aimDir);
                    bool aimed = col.Raycast(ray, out RaycastHit hit, 6f);
                    bool poked = col.bounds.Contains(h.indexTip);
                    if (aimed) Menu.ReportHover(h, hit.point);
                    if (aimed || poked)
                    {
                        hov = true;
                        // A fingertip already inside the button when it appears does not count as a poke.
                        if (primed && (h.pinchDown || (poked && !poking[k]))) { press = true; by = h; }
                    }
                    if (poked) anyPoke = true;
                    poking[k] = poked;
                }
                primed = true;
            }
            else { poking[0] = poking[1] = false; }

            bool pressed = false;
            if (press && cooldown <= 0f && clickIn < 0f && Ready && (panel == null || panel.TryLock(this)))
            {
                pressed = true;
                cooldown = 0.35f;
                clickIn = 0.11f;          // let the press read before the menu reacts
                held = true;
                presser = by;
                pressedFor = 0f;
                flashK = 1f;
                Sfx.Play(Sound.Button, transform.position, 0.9f);
            }
            if (hov && !Hovered && interactable && !pressed) Sfx.Play(Sound.Button, transform.position, 0.12f, 1.85f);
            Hovered = hov;

            if (held)
            {
                pressedFor += dt;
                bool still = presser != null && presser.tracked && (presser.pinching || anyPoke);
                if (!still && pressedFor > 0.06f)
                {
                    held = false;
                    releaseK = 1f;
                    Sfx.Play(Sound.Button, transform.position, 0.26f, 1.45f);
                }
            }
            if (clickIn >= 0f)
            {
                clickIn -= dt;
                if (clickIn < 0f) { clickIn = -1f; onClick?.Invoke(); }
            }

            hoverK = Mathf.MoveTowards(hoverK, Hovered ? 1f : 0f, dt * 7f);
            pressK = Mathf.MoveTowards(pressK, held ? 1f : 0f, dt * (held ? 22f : 5f));
            flashK = Mathf.MoveTowards(flashK, 0f, dt * 2.2f);
            releaseK = Mathf.MoveTowards(releaseK, 0f, dt * 3.5f);
        }

        void LateUpdate()
        {
            if (ownInk == null) return;
            ownInk.Begin();
            Draw(ownInk, Vector3.zero, 1f, 1f, false);
            ownInk.End();
        }

        static Vector3 P(float x, float y, float z) => new Vector3(x, y, z);
        static Color A(Color c, float a) { c.a = Mathf.Clamp01(c.a * a); return c; }
        static float Ease(float x) { x = Mathf.Clamp01(x); float u = 1f - x; return 1f - u * u * u; }

        /// <summary>Draw into the panel's ink. o: this button's centre in the ink's space.</summary>
        internal void Draw(GlowInk ink, Vector3 o, float alpha, float appear, bool chosen)
        {
            float a = alpha * appear;
            if (chosen) a = Mathf.Max(a, flashK);
            if (a <= 0.003f) { label.Visible = value.Visible = note.Visible = false; return; }
            float hv = Ease(hoverK), fl = flashK;
            float slide = (1f - appear) * 0.02f;
            float z = 0.006f * pressK - 0.004f * Mathf.Sin(releaseK * Mathf.PI);
            Vector3 c = o + P(slide, 0f, z);
            float hw = width * 0.5f, hh = height * 0.5f;
            Color acc = Menu.Accent, W = Palette.White;
            float x0 = c.x - hw, x1 = c.x + hw, yT = c.y + hh, yB = c.y - hh;

            // soft underglow: the lit button's own light, never a filled box
            if (hv + fl > 0.01f) ink.Line(P(x0 + 0.02f, c.y, z), P(x1 - 0.02f, c.y, z), height * 1.15f, A(acc, a * (0.045f * hv + 0.12f * fl)));

            if (!centered)
            {
                ink.Line(P(x0, yB + 0.005f, z), P(x0, yT - 0.005f, z), 0.011f, A(acc, a * (0.1f + 0.3f * hv + 0.5f * fl)));
                ink.Line(P(x0, yB + 0.005f, z), P(x0, yT - 0.005f, z), 0.0038f, A(Color.Lerp(acc, W, fl * 0.6f), a * (0.6f + 0.4f * hv)));
                float reach = 0.3f + 0.7f * hv;
                ink.Line(P(x0, yT, z), P(x0 + width * reach, yT, z), 0.0024f, A(W, a * (0.22f + 0.3f * hv)), A(W, a * 0.02f));
                Color bc = Color.Lerp(W, acc, hv);
                ink.Line(P(x0, yB, z), P(x0 + width * reach, yB, z), 0.0024f, A(bc, a * (0.22f + 0.4f * hv)), A(bc, a * 0.02f));
                if (hv > 0.01f)
                {
                    // chevron in front of the label
                    float cx = x0 + 0.011f;
                    ink.Line(P(cx - 0.0025f, c.y + 0.005f, z), P(cx + 0.0025f, c.y, z), 0.0028f, A(acc, a * hv));
                    ink.Line(P(cx + 0.0025f, c.y, z), P(cx - 0.0025f, c.y - 0.005f, z), 0.0028f, A(acc, a * hv));
                }
            }
            else
            {
                float reach = hw * (0.45f + 0.55f * hv);
                for (int s = -1; s <= 1; s += 2)
                {
                    ink.Line(P(c.x, yB, z), P(c.x + s * reach, yB, z), 0.0024f, A(Color.Lerp(W, acc, hv), a * (0.3f + 0.4f * hv)), A(W, a * 0.03f));
                    ink.Line(P(c.x + s * hw, yT, z), P(c.x + s * hw, yT - hh * 0.6f, z), 0.0024f, A(W, a * (0.18f + 0.3f * hv)), A(W, 0f));
                }
                ink.Dot(P(c.x, yB, z), 0.008f, A(acc, a * (0.5f + 0.5f * hv)));
            }
            if (hv > 0.01f)
            {
                ink.Bracket(P(x1, yT, z), -1f, -1f, 0.012f, 0.0026f, A(acc, a * 0.7f), hv);
                ink.Bracket(P(x1, yB, z), -1f, 1f, 0.012f, 0.0026f, A(acc, a * 0.7f), hv);
            }
            if (fl > 0.01f)
            {
                float sx = Mathf.Lerp(x0, x1, Ease(1f - fl));
                ink.Line(P(sx - 0.05f, yB, z), P(sx, yB, z), 0.0045f, A(W, 0f), A(W, a * fl));
                ink.Line(P(sx - 0.05f, yT, z), P(sx, yT, z), 0.0045f, A(W, 0f), A(W, a * fl));
                ink.Dot(P(sx, yB, z), 0.014f, A(W, a * fl));
                ink.Dot(P(sx, yT, z), 0.014f, A(W, a * fl));
            }

            bool hasNote = note.Text.Length > 0;
            float lx = centered ? 0f : -hw + 0.022f + 0.008f * hv;
            label.Pos = P(lx + slide, hasNote ? 0.0055f : 0f, z - 0.002f);
            label.Show(A(Color.Lerp(new Color(0.86f, 0.9f, 0.95f), W, Mathf.Max(hv, fl)), a));
            value.Pos = P(hw - 0.016f + slide, 0f, z - 0.002f);
            value.Show(A(Color.Lerp(acc, W, fl * 0.5f + 0.15f * hv), a));
            note.Pos = P(lx + slide, -0.0095f, z - 0.002f);
            note.Show(A(W, a * 0.42f));
        }
    }

    /// <summary>
    /// One open menu: frame brackets that draw in, a scan sweep, a decoding title with an accent rule, body lines that
    /// fade in one by one (rows written "GESTURE ... effect" become two aligned columns), staggered buttons. Closes by
    /// receding and fading while the chosen button keeps glowing.
    /// </summary>
    public class MenuPanel : MonoBehaviour
    {
        internal Menu.PanelKind kind;
        internal string titleFull = "";
        internal readonly List<MenuButton> buttons = new List<MenuButton>();
        Transform content;
        Vector3 contentBase;
        GlowInk ink;
        UiLabel kicker, title, footer;
        string kickerFull = "", footerFull = "";
        class BodyLine { public UiLabel l, r; public Vector3 lp, rp; public float delay; }
        readonly List<BodyLine> body = new List<BodyLine>();
        float left = -0.17f, right = 0.17f, top, bottom, underlineY, dividerY = 99f;
        float age, fade, closeT;
        bool closing, refresh;
        MenuButton locked;

        internal void Register(MenuButton b) { b.index = buttons.Count; buttons.Add(b); }
        internal bool TryLock(MenuButton b) { if (closing || locked != null) return false; locked = b; return true; }
        internal bool ButtonReady(MenuButton b) => !closing && (refresh || age > b.appearDelay + 0.15f);

        internal void BeginExit()
        {
            closing = true;
            foreach (var b in buttons) { if (b == null) continue; b.interactable = false; b.DisableCollider(); }
        }

        static Vector3 P(float x, float y) => new Vector3(x, y, 0f);
        static Color A(Color c, float a) { c.a = Mathf.Clamp01(c.a * a); return c; }
        static float Ease(float x) { x = Mathf.Clamp01(x); float u = 1f - x; return 1f - u * u * u; }

        internal void Layout(string titleText, string bodyText, string[] options, Menu.PanelKind k, bool isRefresh, int flashIndex, float yOffset)
        {
            kind = k;
            refresh = isRefresh;
            titleFull = titleText ?? "";
            options = options ?? new string[0];
            content = new GameObject("Content").transform;
            content.SetParent(transform, false);
            ink = GlowInk.Create("MenuInk", content);
            int n = options.Length;
            float h = Menu.ButtonHeight, pitch = Menu.ButtonPitch;
            float y = 0f;

            if (kind == Menu.PanelKind.Standard)
            {
                int cols = n > 5 ? 2 : 1;
                float colW = cols == 2 ? 0.29f : Menu.ColumnW, gap = 0.02f;
                float w = cols * colW + (cols - 1) * gap;
                // Bodies written as "KEY ... text" rows lay out as two columns and need the room.
                if (!string.IsNullOrEmpty(bodyText) && bodyText.IndexOf("...", StringComparison.Ordinal) > 0) w = Mathf.Max(w, 0.56f);
                left = -w * 0.5f; right = w * 0.5f;
                kickerFull = "RESONANCE  ·  ACT I";
                kicker = UiLabel.Make(content, "Kicker", P(left, y), 0.0024f, Menu.Accent, TextAnchor.UpperLeft, FontStyle.Bold);
                kicker.Visible = false;
                y -= kicker.LineH + 0.003f;
                title = UiLabel.Make(content, "Title", P(left - 0.002f, y), 0.0052f, Palette.White, TextAnchor.UpperLeft, FontStyle.Bold, 96);
                title.Visible = false;
                float tw = title.Measure(titleFull);
                if (tw > w) title.Size = 0.0052f * w / tw;
                y -= title.LineH * 0.92f;
                underlineY = y;
                y -= 0.02f;
                if (!string.IsNullOrEmpty(bodyText)) y = LayoutBody(bodyText, y, w) - 0.018f;
                int rows = cols == 2 ? (n + 1) / 2 : n;
                bool lastAlone = cols == 2 && n % 2 == 1;
                for (int i = 0; i < n; i++)
                {
                    int r = cols == 2 ? i / 2 : i, c = cols == 2 ? i % 2 : 0;
                    float bx = cols == 2 ? left + colW * 0.5f + c * (colW + gap) : 0f;
                    if (lastAlone && i == n - 1) bx = 0f;
                    MenuButton.Create(content, P(bx, y - h * 0.5f - r * pitch), options[i], colW);
                }
                bottom = y - h - Mathf.Max(0, rows - 1) * pitch;
                top = 0f;
            }
            else if (kind == Menu.PanelKind.Title)
            {
                int sec = n > 4 ? 4 : 0, prim = n - sec;
                left = -0.3f; right = 0.3f;
                for (int i = 0; i < prim; i++) MenuButton.Create(content, P(0f, -h * 0.5f - i * pitch), options[i], 0.3f);
                float rowY = -h * 0.5f - Mathf.Max(0, prim - 1) * pitch - h - 0.03f;
                dividerY = rowY + h * 0.5f + 0.014f;
                for (int i = 0; i < sec; i++)
                {
                    var b = MenuButton.Create(content, P((i - (sec - 1) * 0.5f) * 0.15f, rowY), options[prim + i], 0.14f);
                    b.SetCentered(0.0025f);
                }
                float fy = (sec > 0 ? rowY : -h * 0.5f - Mathf.Max(0, prim - 1) * pitch) - h * 0.5f - 0.014f;
                footerFull = bodyText ?? "";
                footer = UiLabel.Make(content, "Footer", P(0f, fy), 0.0024f, Palette.White, TextAnchor.UpperCenter, FontStyle.Normal);
                footer.Text = footerFull;
                footer.Visible = false;
                top = 0f;
                bottom = fy - 0.02f;
            }
            else
            {
                for (int i = 0; i < n; i++) MenuButton.Create(content, P(0f, -h * 0.5f - i * pitch), options[i], Menu.ColumnW);
                top = 0f;
                bottom = -h - Mathf.Max(0, n - 1) * pitch;
            }

            float shift = kind == Menu.PanelKind.Title ? 0.06f : -(top + bottom) * 0.5f;
            shift = Mathf.Min(shift, 0.25f - top);
            contentBase = P(0f, shift + yOffset);
            content.localPosition = contentBase;
            for (int i = 0; i < buttons.Count; i++) buttons[i].appearDelay = (kind == Menu.PanelKind.Standard ? 0.2f : 0.05f) + 0.045f * i;
            if (refresh)
            {
                age = 5f;
                fade = 1f;
                if (flashIndex >= 0 && flashIndex < buttons.Count)
                {
                    var b = buttons[flashIndex];
                    b.flashK = 0.85f; b.pressK = 0.7f; b.releaseK = 1f; b.hoverK = 1f;
                }
            }
        }

        float LayoutBody(string text, float y, float w)
        {
            float size = 0.0034f;
            var raw = text.Split('\n');
            int est = 0;
            for (int i = 0; i < raw.Length; i++)
                est += raw[i].IndexOf("...", StringComparison.Ordinal) > 0 ? 1 : Mathf.Max(1, UiText.Lines(UiText.Wrap(raw[i], w, 64, size, FontStyle.Normal)));
            const float maxH = 0.27f;
            float lineH = UiText.LineHeight(64, size);
            if (est * lineH > maxH) size = Mathf.Max(0.0025f, size * maxH / (est * lineH));
            lineH = UiText.LineHeight(64, size);

            float colX = 0f;
            for (int i = 0; i < raw.Length; i++)
            {
                int d = raw[i].IndexOf("...", StringComparison.Ordinal);
                if (d > 0) colX = Mathf.Max(colX, UiText.Width(raw[i].Substring(0, d).Trim(), 64, size * 0.92f, FontStyle.Bold));
            }
            colX = Mathf.Min(colX + 0.022f, w * 0.55f);

            int idx = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                string line = raw[i];
                if (line.Trim().Length == 0) { y -= lineH * 0.55f; continue; }
                var bl = new BodyLine { delay = 0.18f + idx * 0.04f };
                int d = line.IndexOf("...", StringComparison.Ordinal);
                if (d > 0)
                {
                    string l = line.Substring(0, d).Trim();
                    string r = line.Substring(d).TrimStart('.', ' ').Trim();
                    bl.lp = P(left, y);
                    bl.rp = P(left + colX, y);
                    bl.l = UiLabel.Make(content, "RowKey", bl.lp, size * 0.92f, Menu.Accent, TextAnchor.UpperLeft, FontStyle.Bold);
                    bl.r = UiLabel.Make(content, "RowText", bl.rp, size, Palette.White, TextAnchor.UpperLeft, FontStyle.Normal);
                    bl.l.Text = l;
                    bl.r.Text = UiText.Wrap(r, w - colX, 64, size, FontStyle.Normal);
                    bl.r.Visible = false;
                    y -= lineH * Mathf.Max(1, UiText.Lines(bl.r.Text));
                }
                else
                {
                    string wrapped = UiText.Wrap(line, w, 64, size, FontStyle.Normal);
                    bl.lp = P(left, y);
                    bl.l = UiLabel.Make(content, "Body", bl.lp, size, Palette.White, TextAnchor.UpperLeft, FontStyle.Normal);
                    bl.l.Text = wrapped;
                    y -= lineH * Mathf.Max(1, UiText.Lines(wrapped));
                }
                bl.l.Visible = false;
                body.Add(bl);
                idx++;
            }
            return y;
        }

        void LateUpdate()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            age += dt;
            if (closing)
            {
                closeT += dt;
                fade = 1f - Ease(closeT / 0.22f);
                if (closeT >= 0.24f) { Destroy(gameObject); return; }
            }
            else fade = Mathf.MoveTowards(fade, 1f, dt / 0.12f);
            content.localPosition = contentBase + new Vector3(0f, 0f, 0.035f * (1f - fade));
            int seed = (int)(Time.unscaledTime * 24f);

            ink.Begin();
            ink.Alpha = fade;
            if (kind == Menu.PanelKind.Standard) DrawStandard(fade, seed);
            else if (kind == Menu.PanelKind.Title) DrawTitle(fade);
            ink.Alpha = 1f;
            for (int i = 0; i < buttons.Count; i++)
            {
                var b = buttons[i];
                if (b == null) continue;
                float appear = refresh ? 1f : Ease((age - b.appearDelay) / 0.28f);
                b.Draw(ink, b.transform.localPosition, fade, appear, b == locked);
            }
            ink.End();
        }

        void DrawStandard(float a, int seed)
        {
            Color acc = Menu.Accent, W = Palette.White;
            float L = left - 0.03f, R = right + 0.03f, T = top + 0.022f, B = bottom - 0.024f;
            float fk = refresh ? 1f : Ease(age / 0.45f);
            ink.Bracket(P(L, T), 1f, -1f, 0.032f, 0.0042f, A(W, 0.42f), fk);
            ink.Bracket(P(R, T), -1f, -1f, 0.032f, 0.0042f, A(W, 0.42f), fk);
            ink.Bracket(P(L, B), 1f, 1f, 0.032f, 0.0042f, A(W, 0.42f), fk);
            ink.Bracket(P(R, B), -1f, 1f, 0.032f, 0.0042f, A(W, 0.42f), fk);
            ink.Dot(P(L, T), 0.012f, A(acc, 0.6f * fk));
            ink.Draw(P(L, T - 0.045f), P(L, B + 0.045f), fk, 0.0022f, A(W, 0.08f));
            if (!refresh && age < 0.6f)
            {
                float k = Ease(age / 0.6f);
                float yy = Mathf.Lerp(T, B, k);
                ink.Line(P(L, yy), P(R, yy), 0.004f, A(acc, 0.55f * (1f - k)));
                ink.Streak(P((L + R) * 0.5f, yy), (R - L) * 1.1f, 0.05f, A(acc, 0.18f * (1f - k)));
            }

            kicker.Text = refresh ? kickerFull : UiText.Scramble(kickerFull, (age - 0.05f) * 40f, 3, seed);
            kicker.Show(A(acc, a * 0.9f));
            float trev = refresh ? 999f : (age - 0.08f) * 32f;
            bool typing = trev < titleFull.Length + 3;
            title.Text = typing ? UiText.Scramble(titleFull, trev, 3, seed) : titleFull;
            title.Show(A(W, a));
            Vector3 tp = title.Pos;
            if (typing && trev > 0f)
            {
                float cx = tp.x + title.Measure(title.Text) + 0.005f;
                ink.Line(P(cx, tp.y - title.Em * 0.2f), P(cx, tp.y - title.Em * 0.92f), 0.0065f, A(acc, 1f));
            }
            float uk = refresh ? 1f : Ease((age - 0.12f) / 0.35f);
            ink.Line(P(left, underlineY), P(left + 0.05f * uk, underlineY), 0.016f, A(acc, 0.16f));
            ink.Line(P(left, underlineY), P(left + 0.05f * uk, underlineY), 0.0055f, A(acc, 1f));
            float hk = refresh ? 1f : Ease((age - 0.2f) / 0.5f);
            ink.Draw(P(left + 0.06f, underlineY), P(right, underlineY), hk, 0.0022f, A(W, 0.18f), 1f);

            for (int i = 0; i < body.Count; i++)
            {
                var bl = body[i];
                float e = refresh ? 1f : Ease((age - bl.delay) / 0.25f);
                Vector3 off = P(0.008f * (1f - e), 0f);
                bl.l.Pos = bl.lp + off;
                bl.l.Show(bl.r != null ? A(acc, a * e * 0.95f) : A(W, a * e * 0.84f));
                if (bl.r != null)
                {
                    bl.r.Pos = bl.rp + off;
                    bl.r.Show(A(W, a * e * 0.86f));
                    ink.Dot(P(left - 0.012f, bl.lp.y - bl.l.Em * 0.55f), 0.006f, A(acc, e * 0.8f));
                }
            }
        }

        void DrawTitle(float a)
        {
            Color acc = Menu.Accent, W = Palette.White;
            if (dividerY < 90f)
            {
                float k = refresh ? 1f : Ease((age - 0.25f) / 0.5f);
                for (int s = -1; s <= 1; s += 2)
                    ink.Line(P(0f, dividerY), P(s * 0.29f * k, dividerY), 0.0022f, A(W, 0.2f), A(W, 0f));
                ink.Star(P(0f, dividerY), 0.012f, A(acc, 0.8f * k));
            }
            if (footer != null)
            {
                float e = refresh ? 1f : Ease((age - 0.6f) / 0.5f);
                footer.Show(A(W, a * e * 0.45f));
            }
        }
    }

    /// <summary>
    /// Title screen, level select, settings, how-to-play, pause and credits. All world-space, hand-operated,
    /// usable while the game is paused (timeScale 0).
    /// </summary>
    public static class Menu
    {
        public static Color Accent = new Color(1f, 0.25f, 0.12f);
        /// <summary>True while any menu is open: gameplay input is ignored.</summary>
        public static bool Blocking { get; private set; }

        public enum PanelKind { Standard, Title, ButtonsOnly }
        /// <summary>Layout of the menu currently open.</summary>
        public static PanelKind CurrentKind { get; private set; }
        /// <summary>The open menu's root (its plane faces the player), or null.</summary>
        public static Transform ActiveRoot => root;

        internal const float ButtonHeight = 0.042f, ButtonPitch = 0.054f, ColumnW = 0.34f, Dist = 1.2f;

        static Transform root;
        static MenuPanel current, exiting;
        static Vector3 lastPos;
        static Quaternion lastRot = Quaternion.identity;
        static float lastClose = -99f;
        static string lastTitle = "";
        static PanelKind lastKind;
        static int lastPick = -1;

        public static TextMesh Text(Transform parent, Vector3 pos, string text, float size, Color c, TextAnchor anchor, FontStyle style)
        {
            var t = UiText.Make(parent, "Text", pos, size, c, anchor, style);
            t.text = text ?? "";
            return t;
        }

        public static void ReportHover(HandState h, Vector3 point) => MenuPointer.Report(h, point);

        static MenuPanel Open(string title, string body, string[] options, PanelKind kind, float yOffset)
        {
            float t = Time.unscaledTime;
            bool recent = t - lastClose < 0.6f;
            bool refresh = recent && kind == lastKind && (title ?? "") == lastTitle;
            if (root != null) Close();
            if (refresh && exiting != null) { UnityEngine.Object.Destroy(exiting.gameObject); exiting = null; }
            Blocking = true;
            CurrentKind = kind;
            MenuPointer.Ensure();
            var head = HandInput.Head;
            root = new GameObject("Menu").transform;
            if (recent) root.SetPositionAndRotation(lastPos, lastRot);
            else
            {
                Vector3 fwd = Vec.FlatNorm(head.forward);
                root.SetPositionAndRotation(head.position + fwd * Dist + Vector3.down * 0.06f, Quaternion.LookRotation(fwd));
            }
            current = root.gameObject.AddComponent<MenuPanel>();
            current.Layout(title, body, options, kind, refresh, refresh ? lastPick : -1, yOffset);
            if (!refresh) Sfx.Play(Sound.Button, root.position, 0.3f, 0.72f);
            return current;
        }

        public static void Close()
        {
            if (root != null)
            {
                lastPos = root.position;
                lastRot = root.rotation;
                lastClose = Time.unscaledTime;
                if (current != null)
                {
                    lastTitle = current.titleFull;
                    lastKind = current.kind;
                    if (exiting != null) UnityEngine.Object.Destroy(exiting.gameObject);
                    exiting = current;
                    current.BeginExit();
                }
                else UnityEngine.Object.Destroy(root.gameObject);
            }
            root = null;
            current = null;
            Blocking = false;
        }

        /// <summary>Show a list of options; yields until one is chosen. result receives its index.</summary>
        public static IEnumerator Choose(string title, string body, string[] options, Action<int> result, float startY = 0.1f)
            => ChooseCore(title, body, options, result, PanelKind.Standard, 0f);

        static IEnumerator ChooseCore(string title, string body, string[] options, Action<int> result, PanelKind kind, float yOffset)
        {
            var panel = Open(title, body, options, kind, yOffset);
            int chosen = -1;
            for (int i = 0; i < panel.buttons.Count; i++)
            {
                int idx = i;
                panel.buttons[i].onClick = () => chosen = idx;
            }
            while (chosen < 0) yield return null;
            lastPick = chosen;
            Close();
            result(chosen);
        }

        static IEnumerator WaitUnscaled(float seconds)
        {
            float t = 0f;
            while (t < seconds) { t += Time.unscaledDeltaTime; yield return null; }
        }

        // ---------------------------------------------------------------- screens
        static readonly string[] LevelNames = { "THE QUARRY", "THE SURVEY TUNNELS", "THE RESEARCH STATION", "THE FRACTURE CHAMBER" };

        /// <summary>"CONTINUE · LEVEL 1 · GRAVITY ROOM" (the step is left out at a level's start).</summary>
        static string ContinueLabel()
        {
            int l = Mathf.Clamp(Save.LastLevel, 0, LevelNames.Length - 1);
            string step = Save.LastStep > 0 ? Save.Pretty(Save.LastStepName) : "";
            return step.Length > 0 ? $"CONTINUE  ·  LEVEL {l}  ·  {step}" : $"CONTINUE  ·  LEVEL {l}";
        }

        /// <summary>Title screen. `startLevel(level, step)`: level -1 = System Check.</summary>
        public static IEnumerator Title(Action<int, int> startLevel)
        {
            var scenery = TitleScenery.Spawn();
            Sfx.Ambience("amb_station", 0.3f);
            Blocking = true;                        // the intro plays before the buttons arrive
            CurrentKind = PanelKind.Title;
            yield return WaitUnscaled(TitleScenery.IntroTime - 0.3f);
            while (true)
            {
                var opts = new List<string>();
                var acts = new List<int>();
                if (Save.HasProgress) { opts.Add(Save.Completed ? "REPLAY ACT I" : ContinueLabel()); acts.Add(0); }
                opts.Add("NEW GAME"); acts.Add(1);
                if (Save.Unlocked > 0) { opts.Add("LEVEL SELECT"); acts.Add(2); }
                opts.Add("HOW TO PLAY"); acts.Add(3);
                opts.Add("SETTINGS"); acts.Add(4);
                opts.Add("SYSTEM CHECK"); acts.Add(5);
                opts.Add("QUIT"); acts.Add(6);
                int pick = -1;
                yield return ChooseCore("RESONANCE", "Aim with your hand and pinch, or touch a button.", opts.ToArray(), i => pick = acts[i], PanelKind.Title, 0f);
                switch (pick)
                {
                    case 0:
                        Finish(scenery);
                        if (Save.Completed) startLevel(0, 0); else startLevel(Save.LastLevel, Save.LastStep);
                        yield break;
                    case 1:
                        if (Save.HasProgress)
                        {
                            int c = -1;
                            yield return Choose("NEW GAME", "This clears your progress.", new[] { "START OVER", "BACK" }, i => c = i);
                            if (c != 0) break;
                        }
                        Save.ResetProgress();
                        Finish(scenery); startLevel(0, 0); yield break;
                    case 2:
                        {
                            var list = new List<string>();
                            for (int l = 0; l <= Save.Unlocked; l++) list.Add($"{l} · {LevelNames[l]}");
                            list.Add("BACK");
                            int c = -1;
                            yield return Choose("LEVEL SELECT", "", list.ToArray(), i => c = i);
                            if (c >= 0 && c < list.Count - 1) { Finish(scenery); startLevel(c, 0); yield break; }
                            break;
                        }
                    case 3: yield return HowToPlay(); break;
                    case 4: yield return Settings(); break;
                    case 5: Finish(scenery); startLevel(-1, 0); yield break;   // system check
                    case 6:
                        Application.Quit();
#if UNITY_EDITOR
                        UnityEditor.EditorApplication.isPlaying = false;
#endif
                        break;
                }
            }
        }

        static void Finish(TitleScenery s) { if (s != null) s.Outro(); }

        public static IEnumerator HowToPlay()
        {
            int c = -1;
            yield return Choose("HOW TO PLAY",
                "Clear your play space. Keep your hands in front of you at chest height.\n\n" +
                "PINCH + RELEASE ... lift and throw (telekinesis)\n" +
                "OPEN PALM + THRUST ... Force Push (both hands = heavy)\n" +
                "HOLD PALM STILL ... Rock Shield (thrust to fire shards)\n" +
                "OPEN PALM → FIST ... Gravity Pull (thrust to launch)\n" +
                "BOTH FISTS TOGETHER ... Compression\n" +
                "TWIST WRIST ... rotate held puzzle pieces\n" +
                "LOOK AT YOUR LEFT PALM ... pause (hold 1 s)\n" +
                "CHARGED THROW ... hold a stone, then throw (after Level 0)\n" +
                "SHOCKWAVE ... Force Push wounds (after Level 1)\n" +
                "MIRROR SHIELD ... blocked shots fly back (after Level 2)",
                new[] { "BACK" }, i => c = i, -0.2f);
        }

        public static IEnumerator Settings()
        {
            while (true)
            {
                string[] sens = { "RELAXED", "NORMAL", "STRICT" };
                string[] look = { "AUTO", "CINEMATIC", "GLASSES" };
                string[] area = { "2 x 2 m", "3 x 3 m", "4 x 4 m" };
                int pa = Save.PlayArea;
                var opts = new[]
                {
                    $"VOLUME  ·  {Mathf.RoundToInt(Save.Master * 100)}%",
                    $"AMBIENCE  ·  {Mathf.RoundToInt(Save.Ambience * 100)}%",
                    $"GESTURES  ·  {sens[Save.Sensitivity]}",
                    $"SUBTITLES  ·  {(Save.Subtitles ? "ON" : "OFF")}",
                    $"LOOK  ·  {look[Save.LookChoice + 1]}  (applies after a restart)",
                    $"PLAY AREA  ·  {(pa >= 2 && pa <= 4 ? area[pa - 2] : "NOT SET")}  (applies at next area placement)",
                    "BACK"
                };
                int c = -1;
                yield return Choose("SETTINGS", "Tap an option to change it.", opts, i => c = i);
                switch (c)
                {
                    case 0: Save.Master = Save.Master >= 0.99f ? 0.2f : Save.Master + 0.1f; break;
                    case 1: Save.Ambience = Save.Ambience >= 0.99f ? 0f : Save.Ambience + 0.1f; break;
                    case 2: Save.Sensitivity = (Save.Sensitivity + 1) % 3; break;
                    case 3: Save.Subtitles = !Save.Subtitles; break;
                    case 4: Save.LookChoice = Save.LookChoice >= 1 ? -1 : Save.LookChoice + 1; break;
                    case 5: Save.PlayArea = pa >= 2 && pa < 4 ? pa + 1 : 2; break;
                    default: yield break;
                }
            }
        }

        public static IEnumerator Credits()
        {
            var sc = CreditsScenery.Spawn();
            Blocking = true;
            CurrentKind = PanelKind.ButtonsOnly;
            while (sc != null && sc.Age < sc.ReadyTime) yield return null;
            int c = -1;
            yield return ChooseCore("ACT I COMPLETE", "", new[] { "BACK TO TITLE" }, i => c = i, PanelKind.ButtonsOnly, -0.12f);
            if (sc != null) sc.Outro();
            yield return WaitUnscaled(0.45f);
        }
    }

    /// <summary>Pause: look at your left palm (palm facing your eyes) for a second, or press Esc in the simulator.
    /// A ring fills around the palm while you hold it, with a pause glyph that brightens; it bursts when the menu opens.</summary>
    public class PauseWatcher : MonoBehaviour
    {
        public static bool Paused { get; private set; }
        public static Action OnRestart, OnRestartCheckpoint, OnQuitToTitle;
        float hold, visK, flash;
        bool ticked;
        GlowInk ink;
        Vector3 ringPos;

        void Start()
        {
            ink = GlowInk.Create("PauseRing", transform);
        }

        void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            HandState h = HandInput.I != null ? HandInput.Left : null;
            if (Paused || Menu.Blocking || !Arena.Placed || h == null || HandInput.Head == null) hold = 0f;
            else
            {
                bool look = false;
                if (h.tracked && !h.simulated)
                {
                    Vector3 toEye = (HandInput.Head.position - h.palm).normalized;
                    look = h.openPalm && Vector3.Dot(h.palmNormal, toEye) > 0.6f && h.velocity.magnitude < 0.35f;
                }
                // Esc in the simulator; on the Beam Pro the Android Back button arrives as Escape too.
                if (SimIn.Down(KeyCode.Escape)) hold = 1f;
                hold = look ? hold + Time.unscaledDeltaTime : (hold >= 1f ? hold : 0f);
            }
            Draw(h, dt);
            if (hold >= 1f) { hold = 0f; flash = 1f; StartCoroutine(PauseMenu()); }
        }

        static Color A(Color c, float a) { c.a = Mathf.Clamp01(c.a * a); return c; }
        static float Ease(float x) { x = Mathf.Clamp01(x); float u = 1f - x; return 1f - u * u * u; }

        void Draw(HandState h, float dt)
        {
            if (ink == null) return;
            float k = Mathf.Clamp01(hold);
            bool show = k > 0.05f && h != null && h.tracked;
            visK = Mathf.MoveTowards(visK, show ? 1f : 0f, dt * (show ? 8f : 5f));
            flash = Mathf.MoveTowards(flash, 0f, dt / 0.45f);
            if (show && !ticked) { ticked = true; Sfx.Play(Sound.Button, h.palm, 0.15f, 1.6f); }
            if (!show) ticked = false;
            ink.Begin();
            var head = HandInput.I != null ? HandInput.Head : null;
            if (head != null && (visK > 0.01f || flash > 0.01f))
            {
                if (show) ringPos = h.palm + h.palmNormal * 0.04f;
                ink.transform.SetPositionAndRotation(ringPos, Quaternion.LookRotation(ringPos - head.position));
                Color acc = Menu.Accent, W = Palette.White;
                float a = visK;
                const float r = 0.05f;
                ink.Ring(Vector3.zero, r, 0.004f, A(W, a * 0.2f), 48);
                for (int i = 0; i < 12; i++)
                {
                    float ang = i / 12f * Mathf.PI * 2f;
                    Vector3 d = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
                    ink.Line(d * (r + 0.008f), d * (r + 0.013f), 0.0025f, A(W, a * 0.25f));
                }
                if (k > 0.01f)
                {
                    float a0 = Mathf.PI * 0.5f, a1 = a0 - k * Mathf.PI * 2f;
                    ink.Arc(Vector3.zero, r, a0, a1, 0.016f, A(acc, a * 0.15f), A(acc, a * 0.35f));
                    ink.Arc(Vector3.zero, r, a0, a1, 0.006f, A(acc, a * 0.6f), A(Color.Lerp(acc, W, 0.4f), a));
                    Vector3 tip = new Vector3(Mathf.Cos(a1), Mathf.Sin(a1), 0f) * r;
                    ink.Dot(tip, 0.024f, A(acc, a * 0.7f));
                    ink.Star(tip, 0.022f, A(W, a));
                }
                float g = Mathf.Max(a * (0.3f + 0.7f * k), flash);
                ink.Line(new Vector3(-0.008f, -0.012f, 0f), new Vector3(-0.008f, 0.012f, 0f), 0.0065f, A(W, g));
                ink.Line(new Vector3(0.008f, -0.012f, 0f), new Vector3(0.008f, 0.012f, 0f), 0.0065f, A(W, g));
                if (flash > 0.01f)
                {
                    float e = Ease(1f - flash);
                    ink.Ring(Vector3.zero, r + 0.09f * e, 0.009f * flash + 0.002f, A(acc, flash));
                    ink.Dot(Vector3.zero, 0.05f + 0.2f * e, A(acc, flash * 0.35f));
                }
            }
            ink.End();
        }

        IEnumerator PauseMenu()
        {
            Paused = true;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            while (true)
            {
                int c = -1;
                string objective = Hud.LastHint.Length > 0 ? Hud.LastHint : "Progress is saved at every checkpoint.";
                yield return Menu.Choose("PAUSED", objective,
                    new[] { "RESUME", "HINT", "RESTART CHECKPOINT", "RESTART LEVEL", "HOW TO PLAY", "SETTINGS", "QUIT TO TITLE" }, i => c = i);
                if (c == 4) { yield return Menu.HowToPlay(); continue; }
                if (c == 5) { yield return Menu.Settings(); continue; }
                Time.timeScale = 1f;
                AudioListener.pause = false;
                Paused = false;
                if (c == 1)
                {
                    // Point the way when the step has something to find; otherwise read the objective out.
                    if (!Guide.RequestHint() && Hud.LastHint.Length > 0) Hud.Say(Hud.LastHint, 6f);
                }
                if (c == 2) OnRestartCheckpoint?.Invoke();
                if (c == 3) OnRestart?.Invoke();
                if (c == 6) OnQuitToTitle?.Invoke();
                yield break;
            }
        }
    }
}
