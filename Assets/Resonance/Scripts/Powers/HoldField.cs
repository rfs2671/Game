using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// The telekinesis hold, built so the power sits in the object, not in a bright line.
    ///  * The link: one hair-thin, mostly transparent thread that bends under load, with pulses of energy flowing out
    ///    from the hand to the stone (faster and brighter as it strains or charges).
    ///  * The stone: a ring of grit and chips spinning around it, a faint cold halo behind it, chips and dust shed off it
    ///    while it is held, and it trembles under the load.
    ///  * The moments: a hard lift on grab (shock ring, dust, a deep thoom, a tick of hit-stop), and a crack of force on
    ///    a throw (ring at the stone, a shove of air from the hand).
    /// </summary>
    public class HoldField : MonoBehaviour
    {
        const int Points = 14;
        static readonly Color Cold = new Color(0.62f, 0.82f, 1f);

        LineRenderer line;
        readonly LineRenderer[] rings = new LineRenderer[2];
        const int RingPoints = 28;
        readonly Vector3[] ringPts = new Vector3[RingPoints];
        ParticleSystem grit;
        Transform gritT;
        MeshRenderer halo;
        readonly Vector3[] pts = new Vector3[Points];
        Gradient grad;
        GradientColorKey[] ck;
        GradientAlphaKey[] ak;
        float flow, shed, size = 0.25f, strainK, showK;
        bool active;

        public static HoldField Create(Transform parent)
        {
            var f = new GameObject("HoldField").AddComponent<HoldField>();
            f.transform.SetParent(parent, false);
            f.Construct();
            return f;
        }

        void Construct()
        {
            line = Build.Line("HoldLink", transform, Cold, 0.0035f);
            line.positionCount = Points;
            line.numCapVertices = 0;
            line.widthCurve = new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(0.7f, 0.8f), new Keyframe(1f, 1.25f));
            line.enabled = false;
            for (int i = 0; i < rings.Length; i++)
            {
                rings[i] = Build.Line("HoldRing", transform, Cold, 0.003f);
                rings[i].positionCount = RingPoints;
                rings[i].loop = true;
                rings[i].numCapVertices = 0;
                rings[i].enabled = false;
            }
            grad = new Gradient();
            ck = new[] { new GradientColorKey(Cold, 0f), new GradientColorKey(Color.white, 0.5f), new GradientColorKey(Cold, 1f) };
            ak = new GradientAlphaKey[6];

            gritT = new GameObject("HoldGrit").transform;
            gritT.SetParent(null, false);
            grit = Build.Particles("Grit", gritT, new Color(0.6f, 0.72f, 0.85f) * 0.8f, 0.016f, 0f, 0.9f, 0f, 0.2f, true);
            var main = grit.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.009f, 0.022f);
            main.maxParticles = 80;
            var sh = grit.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radiusThickness = 0.15f;   // a shell, not a cloud
            var vel = grit.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.orbitalY = new ParticleSystem.MinMaxCurve(3.2f, 5.5f);
            vel.orbitalX = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
            vel.orbitalZ = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.radial = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
            vel.x = vel.y = vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

            halo = Fixtures.Flare("HoldHalo", gritT, Vector3.zero, Cold, 1f).GetComponent<MeshRenderer>();
            halo.enabled = false;
        }

        void OnDestroy() { if (gritT != null) Destroy(gritT.gameObject); }

        /// <summary>The stone is caught: it rips up with a shock.</summary>
        public void Begin(Throwable t)
        {
            if (t == null) return;
            active = true;
            showK = 0f;
            size = Mathf.Clamp(t.transform.lossyScale.x, 0.08f, 0.6f);
            Vector3 p = t.transform.position;
            gritT.position = p;
            var sh = grit.shape;
            sh.radius = size * 0.85f;
            var em = grit.emission;
            em.rateOverTime = 40f + size * 120f;
            grit.Play();
            if (!t.anchored)
            {
                Quaternion up = Quaternion.Euler(90, 0, 0);
                RingPulse.Spawn(p - Vector3.up * size * 0.4f, up, size * 0.4f, size * 2.6f, Cold * 0.8f, 0.35f, 0.012f);
                Feel.Shake(0.005f);
                Feel.HitStop(0.03f);
                Sfx.Play(Sound.PushHeavy, p, 0.35f, 0.55f);
            }
        }

        /// <summary>Every frame while held. strain 0..1 (how hard the stone fights the hand), charge 0..1.</summary>
        public void Tick(Vector3 hand, Vector3 stone, float strain, float charge)
        {
            if (!active) return;
            float dt = Time.deltaTime;
            showK = Mathf.MoveTowards(showK, 1f, dt * 6f);
            strainK = Mathf.Lerp(strainK, Mathf.Clamp01(strain), 1f - Mathf.Exp(-dt * 10f));
            float load = Mathf.Clamp01(strainK * 0.8f + charge * 0.6f);

            // Link: a thread that sags toward the floor and bows under load, with a pulse travelling hand to stone.
            line.enabled = true;
            Vector3 d = stone - hand;
            float len = d.magnitude;
            Vector3 side = Vector3.Cross(d.normalized, Vector3.up);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
            side.Normalize();
            Vector3 bow = Vector3.down * (0.02f + 0.03f * len) * (1f - load * 0.6f)
                          + side * Mathf.Sin(Time.time * 1.7f) * 0.012f * len;
            for (int i = 0; i < Points; i++)
            {
                float k = i / (Points - 1f);
                float env = 4f * k * (1f - k);
                float jit = (Mathf.PerlinNoise(Time.time * 22f, k * 5f) - 0.5f) * 0.012f * load * env;
                pts[i] = Vector3.Lerp(hand, stone, k) + bow * env + side * jit;
            }
            line.SetPositions(pts);
            line.widthMultiplier = 0.0035f * 1.6f * (1f + load * 0.8f);
            flow = Mathf.Repeat(flow + dt * (1.1f + load * 2.2f), 1f);
            float baseA = (0.13f + 0.12f * load) * showK, peakA = (0.6f + 0.35f * load) * showK;
            ak[0] = new GradientAlphaKey(baseA * 0.4f, 0f);
            ak[1] = new GradientAlphaKey(baseA, Mathf.Clamp01(flow - 0.16f));
            ak[2] = new GradientAlphaKey(peakA, Mathf.Clamp01(flow));
            ak[3] = new GradientAlphaKey(baseA, Mathf.Clamp01(flow + 0.12f));
            ak[4] = new GradientAlphaKey(baseA * 1.4f, 0.92f);
            ak[5] = new GradientAlphaKey(baseA * 0.6f, 1f);
            ck[1] = new GradientColorKey(Color.Lerp(Color.white, Upgrades.ChargeColor, charge), Mathf.Clamp01(flow));
            grad.SetKeys(ck, ak);
            line.colorGradient = grad;

            // Stone: grit shell spinning faster under load, a cold halo, chips shed from the strain.
            gritT.position = stone;
            var main = grit.main;
            main.startColor = Color.Lerp(new Color(0.6f, 0.72f, 0.85f) * 0.85f, Upgrades.ChargeColor, charge);
            var vel = grit.velocityOverLifetime;
            float spin = 3.2f + load * 5f;
            vel.orbitalY = new ParticleSystem.MinMaxCurve(spin, spin * 1.7f);
            halo.enabled = true;
            halo.transform.localScale = Vector3.one * size * (3.2f + load * 1.2f + Mathf.Sin(Time.time * 5f) * 0.15f);
            TunnelKit.Additive(halo, Color.Lerp(Cold, Upgrades.ChargeColor, charge) * (0.26f + 0.18f * load + 0.25f * charge) * showK);
            // Two rings of force spin round the stone like a gyroscope, tighter and faster under load.
            for (int r = 0; r < rings.Length; r++)
            {
                var lr = rings[r];
                lr.enabled = true;
                float rad = size * (0.75f + r * 0.18f) * (1f - load * 0.12f) * (0.6f + 0.4f * showK);
                Quaternion tilt = Quaternion.Euler(Time.time * (40f + r * 23f) * (1f + load), Time.time * (55f - r * 31f), r * 60f + 20f);
                for (int i = 0; i < RingPoints; i++)
                {
                    float a = i / (float)RingPoints * Mathf.PI * 2f;
                    ringPts[i] = stone + tilt * new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * rad;
                }
                lr.SetPositions(ringPts);
                lr.widthMultiplier = 0.003f * 1.6f * (1f + load);
                Color rc = Color.Lerp(Cold, Upgrades.ChargeColor, charge) * (0.6f + 0.4f * load + 0.3f * charge) * showK;
                rc.a = 0.7f;
                lr.startColor = lr.endColor = rc;
            }
            shed -= dt;
            if (shed <= 0f)
            {
                shed = Random.Range(0.35f, 0.7f) / (1f + load * 2f);
                Vector3 under = stone + Vector3.down * size * 0.5f;
                Impact.Debris(under, Vector3.down, 1, 0.25f);
                if (load > 0.4f) Impact.Dust(under, size * 0.6f);
            }
        }

        /// <summary>Thrown: a crack of force at the stone and a shove of air off the hand.</summary>
        public void Throw(Vector3 hand, Vector3 stone, Vector3 dir, bool charged)
        {
            Color c = charged ? Upgrades.ChargeColor : Cold;
            Quaternion face = Quaternion.LookRotation(dir.sqrMagnitude > 0.01f ? dir : Vector3.forward);
            RingPulse.Spawn(stone, face, size * 0.5f, size * 2.4f + 0.2f, c, 0.28f, 0.014f);
            RingPulse.Spawn(hand + dir * 0.08f, face, 0.03f, 0.22f, c * 0.7f, 0.22f, 0.008f);
            Impact.Sparks(stone, dir, c, charged ? 40 : 22, 3.5f);
            Feel.Shake(charged ? 0.008f : 0.004f);
            Sfx.Play(Sound.Push, hand, 0.35f, 1.35f);
            Hide();
        }

        /// <summary>Let go (or nothing held): the link and the grit shell go out.</summary>
        public void Hide()
        {
            if (!active && (line == null || !line.enabled)) return;
            active = false;
            strainK = 0f;
            if (line) line.enabled = false;
            foreach (var lr in rings) if (lr) lr.enabled = false;
            if (halo) halo.enabled = false;
            if (grit) grit.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
    }
}
