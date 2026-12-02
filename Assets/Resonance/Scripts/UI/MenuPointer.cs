using UnityEngine;
using UnityEngine.Rendering;

namespace Resonance
{
    /// <summary>
    /// Menu pointer in the AimRay style: from each tracked hand a soft beam with energy pulses running along it, bending
    /// onto the hovered button, a spark at its tip and a dashed bracket reticle that snaps in tight around the hit
    /// point. While a menu is open but nothing is hovered the beam is a faint feeler that lands on the panel plane, so
    /// the player always sees where the hand points. Unscaled time: works while the game is paused.
    /// </summary>
    public class MenuPointer : MonoBehaviour
    {
        const int N = 16, RingN = 36;
        static MenuPointer I;
        static Material beamMat, ringMat;

        class Beam
        {
            public LineRenderer core, glow, ring;
            public Transform tip;
            public MeshRenderer tipR;
            public float vis, lockK;
            public Vector3 end, hover;
            public bool hasEnd;
            public int hoverFrame = -10;
            public readonly Vector3[] pts = new Vector3[N];
            public readonly Vector3[] ringPts = new Vector3[RingN];
        }
        readonly Beam[] beams = new Beam[2];
        MaterialPropertyBlock mpb;

        public static void Ensure()
        {
            if (I != null) return;
            new GameObject("MenuPointer").AddComponent<MenuPointer>();
        }

        /// <summary>A button reports that this hand's aim ray hits it at `point` this frame.</summary>
        public static void Report(HandState h, Vector3 point)
        {
            if (h == null) return;
            Ensure();
            var b = I.beams[(int)h.side];
            b.hover = point;
            b.hoverFrame = Time.frameCount;
        }

        void Awake()
        {
            I = this;
            EnsureMaterials();
            mpb = new MaterialPropertyBlock();
            for (int i = 0; i < 2; i++)
            {
                var b = new Beam
                {
                    core = MakeLine("PointerCore", beamMat, N),
                    glow = MakeLine("PointerGlow", beamMat, N),
                    ring = MakeLine("PointerReticle", ringMat, RingN),
                };
                b.ring.loop = true;
                var t = Build.Shape("PointerTip", Meshes.QuadMesh, Mats.Soft(Color.white), transform, Vector3.zero, Vector3.one * 0.02f);
                b.tip = t.transform;
                b.tipR = t.GetComponent<MeshRenderer>();
                beams[i] = b;
                Show(b, false);
            }
        }

        void OnDestroy() { if (I == this) I = null; }

        LineRenderer MakeLine(string name, Material m, int count)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = m;
            lr.positionCount = count;
            lr.useWorldSpace = true;
            lr.textureMode = LineTextureMode.Stretch;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        static void EnsureMaterials()
        {
            if (beamMat != null) return;
            // Same construction as the telekinesis aim beam: gaussian cross-section, one bright pulse per tile.
            var beamTex = new Texture2D(128, 16, TextureFormat.RGBA32, false) { wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, name = "MenuBeam" };
            var px = new Color[128 * 16];
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 128; x++)
            {
                float v = (y + 0.5f) / 16f - 0.5f;
                float cross = Mathf.Exp(-v * v / (2f * 0.16f * 0.16f));
                float u = x / 128f;
                float pulse = 0.5f + 0.5f * Mathf.Pow(0.5f + 0.5f * Mathf.Cos(u * Mathf.PI * 2f), 10f) * 1.6f;
                float a = Mathf.Clamp01(cross * pulse);
                px[y * 128 + x] = new Color(a, a, a, a);
            }
            beamTex.SetPixels(px);
            beamTex.Apply();
            beamMat = new Material(Mats.Additive(Color.white)) { name = "MenuBeam", mainTexture = beamTex };
            beamMat.mainTextureScale = new Vector2(3f, 1f);

            var dashTex = new Texture2D(64, 8, TextureFormat.RGBA32, false) { wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, name = "MenuDash" };
            var dp = new Color[64 * 8];
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 64; x++)
            {
                float v = (y + 0.5f) / 8f - 0.5f;
                float a = Mathf.Clamp01(1f - Mathf.Abs(v) * 2.2f) * (x < 38 ? 1f : 0f);
                dp[y * 64 + x] = new Color(a, a, a, a);
            }
            dashTex.SetPixels(dp);
            dashTex.Apply();
            ringMat = new Material(Mats.Additive(Color.white)) { name = "MenuReticle", mainTexture = dashTex };
            ringMat.mainTextureScale = new Vector2(4f, 1f);
        }

        static void Show(Beam b, bool beam, bool tip = false, bool ring = false)
        {
            if (b.core.enabled != beam) { b.core.enabled = beam; b.glow.enabled = beam; }
            if (b.tip.gameObject.activeSelf != tip) b.tip.gameObject.SetActive(tip);
            if (b.ring.enabled != ring) b.ring.enabled = ring;
        }

        void LateUpdate()
        {
            float t = Time.unscaledTime;
            beamMat.mainTextureOffset = new Vector2(-t * 1.8f, 0f);
            ringMat.mainTextureOffset = new Vector2(t * 0.35f, 0f);
            for (int i = 0; i < 2; i++) Tick(beams[i], i);
        }

        void Tick(Beam b, int side)
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            var hi = HandInput.I;
            HandState h = hi != null ? HandInput.Get((Hand)side) : null;
            var root = Menu.ActiveRoot;
            Transform head = hi != null ? HandInput.Head : null;
            bool show = Menu.Blocking && root != null && h != null && h.tracked && head != null;
            bool hovering = show && Time.frameCount - b.hoverFrame <= 1;
            b.vis = Mathf.MoveTowards(b.vis, show ? 1f : 0f, dt * (show ? 6f : 9f));
            b.lockK = Mathf.MoveTowards(b.lockK, hovering ? 1f : 0f, dt * (hovering ? 10f : 6f));
            if (b.vis < 0.01f || h == null || head == null) { Show(b, false); b.hasEnd = false; return; }

            Vector3 p0 = h.aimOrigin, dir = h.aimDir.sqrMagnitude > 1e-6f ? h.aimDir.normalized : head.forward;
            Vector3 want;
            float landed = 0f;
            if (hovering) { want = b.hover; landed = 1f; }
            else
            {
                want = p0 + dir * 0.6f;
                if (root != null)
                {
                    var plane = new Plane(root.forward, root.position);
                    var ray = new Ray(p0, dir);
                    if (plane.Raycast(ray, out float d) && d < 3f) { want = ray.GetPoint(d); landed = 0.5f; }
                }
            }
            b.end = b.hasEnd ? Vector3.Lerp(b.end, want, 1f - Mathf.Exp(-dt * 22f)) : want;
            b.hasEnd = true;

            float len = Vector3.Distance(p0, b.end);
            Vector3 p1 = p0 + dir * (len * 0.55f);
            for (int i = 0; i < N; i++)
            {
                float k = i / (N - 1f), u = 1f - k;
                b.pts[i] = u * u * p0 + 2f * u * k * p1 + k * k * b.end;
            }

            Color accent = Menu.Accent;
            Color idle = Color.Lerp(accent, Palette.White, 0.25f) * 0.6f;
            Color locked = Color.Lerp(accent, Palette.White, 0.45f) * 1.15f;
            Color col = Color.Lerp(idle, locked, b.lockK);
            float a0 = b.vis * Mathf.Lerp(0.7f, 1f, b.lockK);
            float a1 = b.vis * Mathf.Lerp(0.15f + 0.25f * landed, 0.95f, b.lockK);
            bool beam = !h.simulated;
            Show(b, beam, true, b.lockK > 0.05f);
            if (beam)
            {
                b.core.SetPositions(b.pts);
                b.glow.SetPositions(b.pts);
                b.core.startColor = new Color(col.r, col.g, col.b, a0);
                b.core.endColor = new Color(col.r, col.g, col.b, a1);
                b.glow.startColor = new Color(col.r * 0.6f, col.g * 0.6f, col.b * 0.6f, a0 * 0.5f);
                b.glow.endColor = new Color(col.r * 0.6f, col.g * 0.6f, col.b * 0.6f, a1 * 0.5f);
                b.core.widthMultiplier = Mathf.Lerp(0.0022f, 0.0034f, b.lockK);
                b.glow.widthMultiplier = Mathf.Lerp(0.009f, 0.016f, b.lockK);
            }

            b.tip.position = b.end;
            b.tip.rotation = Quaternion.LookRotation(b.end - head.position);
            b.tip.localScale = Vector3.one * Mathf.Lerp(0.016f + 0.01f * landed, 0.04f, b.lockK) * b.vis;
            mpb.SetColor("_TintColor", col * (0.22f + 0.3f * b.lockK));
            b.tipR.SetPropertyBlock(mpb);

            if (b.lockK > 0.05f)
            {
                float rad = Mathf.Lerp(0.034f, 0.016f, Mathf.SmoothStep(0f, 1f, b.lockK));
                var rot = Quaternion.LookRotation(b.end - head.position);
                for (int i = 0; i < RingN; i++)
                {
                    float a = i / (float)RingN * Mathf.PI * 2f;
                    b.ringPts[i] = b.end + rot * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * rad;
                }
                b.ring.SetPositions(b.ringPts);
                Color rc = locked * b.lockK * b.vis;
                b.ring.startColor = b.ring.endColor = new Color(rc.r, rc.g, rc.b, b.lockK * b.vis);
                b.ring.widthMultiplier = 0.0028f;
            }
        }
    }
}
