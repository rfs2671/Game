using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Resonance
{
    /// <summary>
    /// Typography for the HUD and menus. Uses legacy TextMesh with the built-in runtime font (what already renders on
    /// the glasses; TextMeshPro is not referenced by the game assembly). Provides real metrics measured from the font
    /// (width-based word wrap instead of character counts), a self-calibration of TextMesh's world scale on first use,
    /// and the decode/type-on helpers the interface animates with.
    /// </summary>
    public static class UiText
    {
#if UNITY_2022_2_OR_NEWER
        const string FontName = "LegacyRuntime.ttf";
#else
        const string FontName = "Arial.ttf";
#endif
        // Glyphs used for the decode effect (no '<' or '>' so nothing can read as markup).
        const string Glyphs = "ABCDEFGHJKLMNPQRSTUVWXYZ0123456789#%&*+=/";

        static Font font;
        static bool calibrated;
        static float pxToWorld = 0.1f, lineEm = 1.15f;
        static readonly StringBuilder sb = new StringBuilder(256);

        public static Font Font
        {
            get
            {
                if (font == null) font = Resources.GetBuiltinResource<Font>(FontName);
                return font;
            }
        }

        /// <summary>TextMesh world units per font pixel at characterSize 1 (0.1 by Unity's convention; measured at runtime).</summary>
        public static float PxToWorld { get { Calibrate(); return pxToWorld; } }
        /// <summary>Line advance in ems.</summary>
        public static float LineEm { get { Calibrate(); return lineEm; } }

        public static float Em(int fontSize, float charSize) => fontSize * charSize * PxToWorld;
        public static float LineHeight(int fontSize, float charSize, float spacing = 1f) => Em(fontSize, charSize) * LineEm * spacing;

        public static TextMesh Make(Transform parent, string name, Vector3 pos, float size, Color c, TextAnchor anchor, FontStyle style, int fontSize = 64)
        {
            Calibrate();
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var t = go.AddComponent<TextMesh>();
            t.font = Font;
            t.fontSize = fontSize;
            t.characterSize = size;
            t.color = c;
            t.anchor = anchor;
            t.fontStyle = style;
            t.richText = false;
            t.alignment = anchor == TextAnchor.UpperCenter || anchor == TextAnchor.MiddleCenter || anchor == TextAnchor.LowerCenter ? TextAlignment.Center
                : anchor == TextAnchor.UpperRight || anchor == TextAnchor.MiddleRight || anchor == TextAnchor.LowerRight ? TextAlignment.Right
                : TextAlignment.Left;
            t.text = "";
            var r = go.GetComponent<MeshRenderer>();
            if (Font != null) r.sharedMaterial = Font.material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return t;
        }

        static float Advance(Font f, char ch, int size, FontStyle style)
            => f.GetCharacterInfo(ch, out CharacterInfo ci, size, style) ? ci.advance : size * 0.55f;

        /// <summary>Width of the longest line of s, in local units.</summary>
        public static float Width(string s, int fontSize, float charSize, FontStyle style)
        {
            var f = Font;
            if (f == null || string.IsNullOrEmpty(s)) return 0f;
            f.RequestCharactersInTexture(s, fontSize, style);
            float best = 0f, cur = 0f;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '\n') { if (cur > best) best = cur; cur = 0f; continue; }
                cur += Advance(f, ch, fontSize, style);
            }
            if (cur > best) best = cur;
            return best * charSize * PxToWorld;
        }

        /// <summary>Word wrap by measured width (keeps existing line breaks).</summary>
        public static string Wrap(string s, float maxWidth, int fontSize, float charSize, FontStyle style)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var f = Font;
            if (f == null) return s;
            f.RequestCharactersInTexture(s + " ", fontSize, style);
            float scale = charSize * PxToWorld;
            float space = Advance(f, ' ', fontSize, style) * scale;
            sb.Length = 0;
            var paragraphs = s.Split('\n');
            for (int p = 0; p < paragraphs.Length; p++)
            {
                if (p > 0) sb.Append('\n');
                var words = paragraphs[p].Split(' ');
                float line = 0f;
                bool first = true;
                for (int w = 0; w < words.Length; w++)
                {
                    string word = words[w];
                    if (word.Length == 0) continue;
                    float ww = 0f;
                    for (int i = 0; i < word.Length; i++) ww += Advance(f, word[i], fontSize, style) * scale;
                    if (!first && line + space + ww > maxWidth) { sb.Append('\n'); line = 0f; first = true; }
                    if (!first) { sb.Append(' '); line += space; }
                    sb.Append(word);
                    line += ww;
                    first = false;
                }
            }
            return sb.ToString();
        }

        public static int Lines(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int n = 1;
            for (int i = 0; i < s.Length; i++) if (s[i] == '\n') n++;
            return n;
        }

        /// <summary>Type-on: the first `chars` characters.</summary>
        public static string Prefix(string full, float chars)
        {
            if (string.IsNullOrEmpty(full) || chars <= 0f) return "";
            int k = Mathf.FloorToInt(chars);
            return k >= full.Length ? full : full.Substring(0, k);
        }

        /// <summary>Decode: the first `revealed` characters resolved, followed by a short tail of flickering glyphs.</summary>
        public static string Scramble(string full, float revealed, int tail, int seed)
        {
            if (string.IsNullOrEmpty(full) || revealed <= 0f) return "";
            int n = full.Length;
            int k = Mathf.Clamp(Mathf.FloorToInt(revealed), 0, n);
            if (k >= n) return full;
            int end = Mathf.Min(n, k + Mathf.Max(0, tail));
            sb.Length = 0;
            sb.Append(full, 0, k);
            for (int i = k; i < end; i++)
            {
                char c = full[i];
                if (c == ' ' || c == '\n') sb.Append(c);
                else sb.Append(Glyphs[Hash(i * 31 + seed * 7919) % Glyphs.Length]);
            }
            return sb.ToString();
        }

        public static int Hash(int x)
        {
            unchecked
            {
                x = (x ^ 61) ^ (x >> 16);
                x *= 9;
                x ^= x >> 4;
                x *= 0x27d4eb2d;
                x ^= x >> 15;
                return x & 0x7fffffff;
            }
        }

        /// <summary>
        /// Measure TextMesh once: the width gained by ten more 'H's against the font's advance gives world units per
        /// pixel; three lines against one give the line advance. Falls back to Unity's documented convention.
        /// </summary>
        static void Calibrate()
        {
            if (calibrated) return;
            calibrated = true;
            var f = Font;
            if (f == null) return;
            if (f.fontSize > 0 && f.lineHeight > 0) lineEm = Mathf.Clamp(f.lineHeight / (float)f.fontSize, 0.9f, 1.6f);
            if (!Application.isPlaying) return;
            GameObject go = null;
            try
            {
                go = new GameObject("UiTextProbe");
                go.hideFlags = HideFlags.HideAndDontSave;
                var tm = go.AddComponent<TextMesh>();
                tm.font = f;
                tm.fontSize = 64;
                tm.characterSize = 1f;
                tm.anchor = TextAnchor.UpperLeft;
                tm.richText = false;
                var r = go.GetComponent<MeshRenderer>();
                r.sharedMaterial = f.material;
                f.RequestCharactersInTexture("H", 64, FontStyle.Normal);
                tm.text = "HHHHHHHHHH"; float w10 = r.bounds.size.x;
                tm.text = "HHHHHHHHHHHHHHHHHHHH"; float w20 = r.bounds.size.x;
                tm.text = "H"; float h1 = r.bounds.size.y;
                tm.text = "H\nH\nH"; float h3 = r.bounds.size.y;
                if (f.GetCharacterInfo('H', out CharacterInfo ci, 64, FontStyle.Normal) && ci.advance > 0)
                {
                    float per = (w20 - w10) / (10f * ci.advance);
                    if (per > 0.02f && per < 0.5f) pxToWorld = per;
                }
                float em = 64f * pxToWorld;
                float lh = (h3 - h1) * 0.5f;
                if (lh > em * 0.8f && lh < em * 2f) lineEm = lh / em;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[Resonance] Text metrics probe failed, using defaults: " + e.Message);
            }
            finally
            {
                if (go != null) Object.DestroyImmediate(go);
            }
            Debug.Log($"[Resonance] Text metrics: {pxToWorld:0.0000} units/px, line {lineEm:0.00} em");
        }
    }

    /// <summary>A TextMesh with cached text, colour, position and visibility, so per-frame animation only touches the
    /// native component when something actually changes.</summary>
    public sealed class UiLabel
    {
        public readonly TextMesh TM;
        public readonly Transform Tr;
        readonly MeshRenderer rend;
        string text = "";
        Color color;
        bool colorSet, visible = true;
        Vector3 pos;
        int fontSize;
        float charSize;
        FontStyle style;

        public UiLabel(TextMesh t)
        {
            TM = t;
            Tr = t.transform;
            rend = t.GetComponent<MeshRenderer>();
            pos = Tr.localPosition;
            fontSize = t.fontSize;
            charSize = t.characterSize;
            style = t.fontStyle;
            color = t.color;
            colorSet = true;
        }

        public static UiLabel Make(Transform parent, string name, Vector3 pos, float size, Color c, TextAnchor anchor, FontStyle style, int fontSize = 64)
            => new UiLabel(UiText.Make(parent, name, pos, size, c, anchor, style, fontSize));

        public string Text
        {
            get => text;
            set { if (value == null) value = ""; if (value != text) { text = value; TM.text = value; } }
        }

        public Color Color
        {
            get => color;
            set { if (!colorSet || value != color) { color = value; colorSet = true; TM.color = value; } }
        }

        public Vector3 Pos
        {
            get => pos;
            set { if (value != pos) { pos = value; Tr.localPosition = value; } }
        }

        public bool Visible
        {
            get => visible;
            set { if (value != visible) { visible = value; rend.enabled = value; } }
        }

        public float Size
        {
            get => charSize;
            set { if (!Mathf.Approximately(value, charSize)) { charSize = value; TM.characterSize = value; } }
        }

        public float Em => UiText.Em(fontSize, charSize);
        public float LineH => UiText.LineHeight(fontSize, charSize, TM.lineSpacing);
        public float Measure(string s) => UiText.Width(s, fontSize, charSize, style);
        public string Wrap(string s, float width) => UiText.Wrap(s, width, fontSize, charSize, style);

        /// <summary>Sets the colour and hides the renderer while fully transparent.</summary>
        public void Show(Color c)
        {
            Color = c;
            Visible = c.a > 0.004f && text.Length > 0;
        }
    }
}
