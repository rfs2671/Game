using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Player health and damage feedback. On see-through glasses a flat red overlay would just tint the room, so a hit
    /// shows as a soft red glow around the edge of view that flares brightest on the side the hit came from, plus a
    /// heavy thud. Low health keeps a slow heartbeat pulse at the edges.
    /// </summary>
    public class Player : MonoBehaviour
    {
        public static Player I { get; private set; }
        public int maxHealth = 5;
        public int Health { get; private set; }
        /// <summary>Training mode: damage never drops health below 1.</summary>
        public bool forgiving = true;
        public System.Action OnDied;

        float invuln, flash, beatTimer;
        Vector2 hitDir;
        GameObject edge;
        MeshRenderer edgeRend;
        MaterialPropertyBlock mpb;
        static Material edgeMat;

        void Awake() { I = this; Health = maxHealth; }

        void Start()
        {
            edge = Build.Shape("HurtEdge", Meshes.QuadMesh, EdgeMat, null, Vector3.zero, Vector3.one);
            edgeRend = edge.GetComponent<MeshRenderer>();
            mpb = new MaterialPropertyBlock();
            edge.SetActive(false);
        }

        /// <summary>Soft frame: clear in the middle, glowing toward the edges (a vignette made of light).</summary>
        static Material EdgeMat
        {
            get
            {
                if (edgeMat != null) return edgeMat;
                const int w = 128, h = 80;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "HurtEdge" };
                var px = new Color[w * h];
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w * 2f - 1f, v = (y + 0.5f) / h * 2f - 1f;
                    float d = Mathf.Max(Mathf.Abs(u), Mathf.Abs(v) * 1.05f);
                    float a = Mathf.Clamp01((d - 0.55f) / 0.4f);
                    a = a * a * Mathf.Clamp01((1f - d) * 8f);
                    px[y * w + x] = new Color(a, a, a, a);
                }
                tex.SetPixels(px);
                tex.Apply(true);
                edgeMat = new Material(Mats.Additive(Color.white)) { name = "HurtEdge", mainTexture = tex };
                return edgeMat;
            }
        }

        public void Heal() { Health = maxHealth; Hud.Health(Health, maxHealth); }

        public void Damage(int amount, Vector3 from)
        {
            if (invuln > 0) return;
            invuln = 0.7f;
            Health -= amount;
            if (forgiving) Health = Mathf.Max(1, Health);
            flash = 1f;
            var head = HandInput.Head;
            if (head != null)
            {
                Vector3 local = head.InverseTransformDirection(from - head.position);
                hitDir = new Vector2(local.x, local.y).normalized;
            }
            Sfx.Play(Sound.Hurt, HandInput.Head.position, 1f);
            Sfx.Play(Sound.Thump, HandInput.Head.position, 0.6f, 0.6f);
            Hud.Health(Health, maxHealth);
            if (Health <= 0)
            {
                OnDied?.Invoke();
                Health = maxHealth;
                Hud.Health(Health, maxHealth);
            }
        }

        void LateUpdate()
        {
            invuln -= Time.deltaTime;
            var h = HandInput.Head;
            bool low = Health <= Mathf.Max(1, maxHealth / 3) && Health < maxHealth;
            float beat = 0f;
            if (low)
            {
                beatTimer -= Time.deltaTime;
                if (beatTimer <= 0f)
                {
                    beatTimer = 1.1f;
                    if (h != null) Sfx.Play(Sound.Thump, h.position, 0.25f, 0.5f);
                }
                beat = Mathf.Pow(Mathf.Clamp01(1f - (1.1f - beatTimer) / 0.35f), 2f) * 0.35f;
            }
            if ((flash <= 0 && beat <= 0.001f) || h == null) { if (edge.activeSelf) edge.SetActive(false); return; }
            flash -= Time.deltaTime * 2.2f;
            edge.SetActive(true);
            // Slightly off-centre toward the hit, so the edge burns hardest on that side.
            Vector3 off = new Vector3(hitDir.x, hitDir.y, 0f) * 0.03f * Mathf.Clamp01(flash);
            edge.transform.SetPositionAndRotation(h.position + h.rotation * (Vector3.forward * 0.32f + off), h.rotation);
            edge.transform.localScale = new Vector3(0.62f, 0.42f, 1f);
            Color c = Palette.Red * Mathf.Max(Mathf.Clamp01(flash) * 0.85f, beat);
            mpb.SetColor("_TintColor", c * 0.5f);
            edgeRend.SetPropertyBlock(mpb);
        }
    }
}
