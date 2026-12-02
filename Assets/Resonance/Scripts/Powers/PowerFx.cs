using UnityEngine;

namespace Resonance
{
    /// <summary>Waits, then shrinks the object away and destroys it (spent rocks crumble instead of popping out).</summary>
    public class ShrinkAndDie : MonoBehaviour
    {
        float wait, shrink, t;
        Vector3 s0;
        public void Begin(float waitSeconds, float shrinkSeconds) { wait = waitSeconds; shrink = Mathf.Max(0.05f, shrinkSeconds); s0 = transform.localScale; }
        void Update()
        {
            t += Time.deltaTime;
            if (t < wait) return;
            float k = (t - wait) / shrink;
            transform.localScale = s0 * Mathf.Max(0f, 1f - k);
            if (k >= 1f) Destroy(gameObject);
        }
    }

    /// <summary>Expanding ring in the shield's plane where a shot struck it.</summary>
    public class ShieldRipple : MonoBehaviour
    {
        LineRenderer lr;
        Vector3 centre;
        Quaternion rot;
        float t, maxR;
        Color col;

        public static void Spawn(Vector3 centre, Quaternion rot, float maxRadius, Color c)
        {
            var go = new GameObject("ShieldRipple");
            var r = go.AddComponent<ShieldRipple>();
            r.centre = centre; r.rot = rot; r.maxR = maxRadius; r.col = c;
            r.lr = Build.Line("Ring", go.transform, c, 0.006f);
            r.lr.positionCount = 32;
            r.lr.loop = true;
        }

        void Update()
        {
            t += Time.unscaledDeltaTime / 0.32f;
            if (t >= 1f) { Destroy(gameObject); return; }
            float e = 1f - (1f - t) * (1f - t);
            float rr = 0.02f + maxR * e;
            for (int i = 0; i < 32; i++)
            {
                float a = i / 32f * Mathf.PI * 2f;
                lr.SetPosition(i, centre + rot * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * rr);
            }
            float a1 = 1f - t;
            lr.startColor = lr.endColor = new Color(col.r, col.g, col.b, a1);
            lr.widthMultiplier = 0.012f * (1f - t * 0.5f);
        }
    }

    /// <summary>A Force Push you can see: a cone of displaced air bursting out from the palm and fading.</summary>
    public class PressureCone : MonoBehaviour
    {
        Material m;
        float t, len, rad;
        const float Duration = 0.3f;

        public static void Spawn(Vector3 origin, Vector3 dir, float length, Color c)
        {
            if (dir.sqrMagnitude < 1e-4f) return;
            var go = Build.Shape("PressureCone", Meshes.ShaftCone(0.12f), null, null, origin, Vector3.one * 0.01f,
                Quaternion.FromToRotation(Vector3.down, dir.normalized));
            var pc = go.AddComponent<PressureCone>();
            pc.m = new Material(Mats.Shaft(c, 1.2f));
            go.GetComponent<MeshRenderer>().sharedMaterial = pc.m;
            pc.len = length;
            pc.rad = length * 0.42f;
        }

        void Update()
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / Duration);
            float e = 1f - (1f - k) * (1f - k);
            transform.localScale = new Vector3(rad * 2f * e + 0.05f, len * e + 0.05f, rad * 2f * e + 0.05f);
            if (m != null) m.SetFloat("_Intensity", 1.2f * (1f - k) * (1f - k));
            if (k >= 1f) Destroy(gameObject);
        }

        void OnDestroy() { if (m != null) Destroy(m); }
    }
}
