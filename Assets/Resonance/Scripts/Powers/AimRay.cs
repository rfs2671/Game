using UnityEngine;
using UnityEngine.Rendering;

namespace Resonance
{
    /// <summary>
    /// Telekinesis aim feedback. Idle: a short, faint feeler beam from the pinch point along the aim, so the player
    /// always sees where the hand points. When FindTarget picks an object the beam bends onto it (quadratic curve,
    /// "magnetic" snap), brightens, energy pulses run toward it, and a bracket reticle snaps in around it with a soft
    /// tick. Hidden while holding (the tether takes over), shielding, pulling, or with a closed fist.
    /// </summary>
    public class AimRay : MonoBehaviour
    {
        const int N = 20, RingN = 40;
        static Material beamMat, ringMat;
        static Texture2D beamTex, dashTex;
        static int lastScrollFrame = -1;

        LineRenderer core, glow, ring, throwRing, throwGuide;
        float throwK;
        ITarget lastThrowTarget;
        Transform tip;
        MeshRenderer tipRend;
        MaterialPropertyBlock mpb;
        readonly Vector3[] pts = new Vector3[N];
        readonly Vector3[] ringPts = new Vector3[RingN];
        float vis, lockK;
        Throwable lastTarget;
        Vector3 end;
        bool hasEnd;

        /// <summary>Length of the idle feeler beam (m).</summary>
        public static float IdleLength = 1.1f;

        public static AimRay Create(Transform parent)
        {
            var go = new GameObject("AimRay");
            go.transform.SetParent(parent, false);
            return go.AddComponent<AimRay>();
        }

        void Awake()
        {
            EnsureMaterials();
            core = MakeLine("AimCore", beamMat, N);
            glow = MakeLine("AimGlow", beamMat, N);
            ring = MakeLine("AimReticle", ringMat, RingN);
            ring.loop = true;
            throwRing = MakeLine("ThrowLock", ringMat, RingN);
            throwRing.loop = true;
            throwRing.enabled = false;
            throwGuide = MakeLine("ThrowGuide", beamMat, N);
            throwGuide.enabled = false;
            var t = Build.Shape("AimTip", Meshes.QuadMesh, Mats.Soft(Color.white), null, Vector3.zero, Vector3.one * 0.03f);
            tip = t.transform;
            tip.SetParent(transform, true);
            tipRend = t.GetComponent<MeshRenderer>();
            mpb = new MaterialPropertyBlock();
            SetVisible(false);
        }

        void OnDestroy() { if (tip != null) Destroy(tip.gameObject); }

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
            // Beam: soft gaussian cross-section, one bright pulse per tile along the length.
            beamTex = new Texture2D(128, 16, TextureFormat.RGBA32, false) { wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, name = "AimBeam" };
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
            beamMat = new Material(Mats.Additive(Color.white)) { name = "AimBeam" };
            beamMat.mainTexture = beamTex;
            beamMat.mainTextureScale = new Vector2(3f, 1f);

            // Reticle: four bracket dashes around the ring.
            dashTex = new Texture2D(64, 8, TextureFormat.RGBA32, false) { wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, name = "AimDash" };
            var dp = new Color[64 * 8];
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 64; x++)
            {
                float v = (y + 0.5f) / 8f - 0.5f;
                float cross = Mathf.Clamp01(1f - Mathf.Abs(v) * 2.2f);
                float on = x < 38 ? 1f : 0f;
                float a = cross * on;
                dp[y * 64 + x] = new Color(a, a, a, a);
            }
            dashTex.SetPixels(dp);
            dashTex.Apply();
            ringMat = new Material(Mats.Additive(Color.white)) { name = "AimReticle" };
            ringMat.mainTexture = dashTex;
            ringMat.mainTextureScale = new Vector2(4f, 1f);
        }

        void SetVisible(bool on)
        {
            core.enabled = glow.enabled = on;
            if (tip) tip.gameObject.SetActive(on);
            if (!on) ring.enabled = false;
        }

        /// <summary>Fade the ray out (hand busy, untracked, menu open).</summary>
        public void Hide(HandState s) => Tick(s, null, false);

        /// <summary>
        /// While a rock is held: lock-on reticle around the target the throw will hit, plus a faint guide arc from the
        /// rock to it, so the player knows exactly what a release will hit. Pass target null to fade it out.
        /// </summary>
        public void TickThrow(Vector3 from, ITarget target, float targetRadius)
        {
            float dt = Time.deltaTime;
            bool on = target != null && target.Alive && HandInput.Head != null;
            if (target != lastThrowTarget)
            {
                if (on) { Sfx.Play(Sound.Button, target.AimPoint, 0.16f, 1.4f); throwK = 0f; }
                lastThrowTarget = target;
            }
            throwK = Mathf.MoveTowards(throwK, on ? 1f : 0f, dt * (on ? 7f : 6f));
            bool vis = throwK > 0.01f && on;
            throwRing.enabled = throwGuide.enabled = vis;
            if (!vis) return;
            EnsureMaterials();
            Vector3 c = target.AimPoint;
            var head = HandInput.Head;
            float rad = (targetRadius + 0.05f) * Mathf.Lerp(2.2f, 1f, Mathf.SmoothStep(0, 1, throwK));
            var rot = Quaternion.LookRotation(c - head.position);
            float spin = Time.time * 90f;
            for (int i = 0; i < RingN; i++)
            {
                float a = (i / (float)RingN * 360f + spin) * Mathf.Deg2Rad;
                ringPts[i] = c + rot * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * rad;
            }
            throwRing.SetPositions(ringPts);
            Color lockC = Color.Lerp(Palette.Yellow, Palette.White, 0.3f) * 1.2f;
            throwRing.startColor = throwRing.endColor = new Color(lockC.r, lockC.g, lockC.b, throwK);
            throwRing.widthMultiplier = 0.005f;

            // Guide: a shallow arc from the rock to the lock, brightest near the target.
            Vector3 mid = (from + c) * 0.5f + Vector3.up * Vector3.Distance(from, c) * 0.06f;
            for (int i = 0; i < N; i++)
            {
                float t = i / (N - 1f), u = 1f - t;
                pts[i] = u * u * from + 2f * u * t * mid + t * t * c;
            }
            throwGuide.SetPositions(pts);
            throwGuide.startColor = new Color(lockC.r, lockC.g, lockC.b, 0f);
            throwGuide.endColor = new Color(lockC.r, lockC.g, lockC.b, 0.45f * throwK);
            throwGuide.widthMultiplier = 0.004f;
        }

        /// <summary>Call every frame for this hand.</summary>
        public void Tick(HandState s, Throwable target, bool show)
        {
            float dt = Time.deltaTime;
            vis = Mathf.MoveTowards(vis, show ? 1f : 0f, dt * (show ? 5f : 9f));
            lockK = Mathf.MoveTowards(lockK, show && target != null ? 1f : 0f, dt * (target != null ? 8f : 5f));
            if (target != lastTarget)
            {
                if (target != null && show) Sfx.Play(Sound.Button, target.transform.position, 0.12f, 1.9f);   // soft lock-on tick
                lastTarget = target;
            }
            bool on = vis > 0.01f && s != null;
            SetVisible(on);
            if (!on) { hasEnd = false; return; }

            if (Time.frameCount != lastScrollFrame)
            {
                lastScrollFrame = Time.frameCount;
                beamMat.mainTextureOffset = new Vector2(-Time.time * 1.8f, 0f);
                ringMat.mainTextureOffset = new Vector2(Time.time * 0.35f, 0f);
            }

            Vector3 p0 = s.aimOrigin, dir = s.aimDir;
            Vector3 idleEnd = p0 + dir * IdleLength;
            Vector3 want = idleEnd;
            float radius = 0.1f;
            if (target != null)
            {
                var r = target.GetComponent<Renderer>();
                Vector3 c = r != null ? r.bounds.center : target.transform.position;
                radius = r != null ? Mathf.Max(r.bounds.extents.x, Mathf.Max(r.bounds.extents.y, r.bounds.extents.z)) : 0.1f;
                want = Vector3.Lerp(idleEnd, c, lockK);
            }
            end = hasEnd ? Vector3.Lerp(end, want, 1f - Mathf.Exp(-dt * 22f)) : want;
            hasEnd = true;

            float len = Vector3.Distance(p0, end);
            Vector3 p1 = p0 + dir * (len * 0.55f);
            for (int i = 0; i < N; i++)
            {
                float t = i / (N - 1f), u = 1f - t;
                pts[i] = u * u * p0 + 2f * u * t * p1 + t * t * end;
            }
            core.SetPositions(pts);
            glow.SetPositions(pts);

            Color idle = Palette.Blue * 0.6f;
            Color locked = Color.Lerp(Palette.Blue, Palette.White, 0.45f) * 1.15f;
            Color col = Color.Lerp(idle, locked, lockK);
            float a0 = vis * Mathf.Lerp(0.75f, 1f, lockK);
            float a1 = vis * Mathf.Lerp(0f, 0.95f, lockK);       // idle beam fades out; a locked beam reaches the target
            core.startColor = new Color(col.r, col.g, col.b, a0);
            core.endColor = new Color(col.r, col.g, col.b, a1);
            glow.startColor = new Color(col.r * 0.6f, col.g * 0.6f, col.b * 0.6f, a0 * 0.5f);
            glow.endColor = new Color(col.r * 0.6f, col.g * 0.6f, col.b * 0.6f, a1 * 0.5f);
            core.widthMultiplier = Mathf.Lerp(0.0022f, 0.0035f, lockK);
            glow.widthMultiplier = Mathf.Lerp(0.009f, 0.018f, lockK);

            // Soft spark where the beam ends.
            var head = HandInput.Head;
            tip.position = end;
            if (head != null) tip.rotation = Quaternion.LookRotation(end - head.position);
            tip.localScale = Vector3.one * Mathf.Lerp(0.02f, 0.05f, lockK) * vis;
            mpb.SetColor("_TintColor", col * (0.25f + 0.25f * lockK));
            tipRend.SetPropertyBlock(mpb);

            // Bracket reticle: snaps in from wide to tight as the lock completes, slowly turning.
            ring.enabled = target != null && lockK > 0.05f && head != null;
            if (ring.enabled)
            {
                var r = target.GetComponent<Renderer>();
                Vector3 c = r != null ? r.bounds.center : target.transform.position;
                float rad = (radius * 1.15f + 0.03f) * Mathf.Lerp(1.9f, 1f, Mathf.SmoothStep(0, 1, lockK));
                var rot = Quaternion.LookRotation(c - head.position);
                for (int i = 0; i < RingN; i++)
                {
                    float a = i / (float)RingN * Mathf.PI * 2f;
                    ringPts[i] = c + rot * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * rad;
                }
                ring.SetPositions(ringPts);
                Color rc = locked * lockK * vis;
                ring.startColor = ring.endColor = new Color(rc.r, rc.g, rc.b, lockK * vis);
                ring.widthMultiplier = 0.0035f;
            }
        }
    }
}
