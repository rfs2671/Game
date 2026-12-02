using UnityEngine;
#if RESONANCE_XRHANDS
using System.Collections.Generic;
using UnityEngine.XR.Hands;
#endif

namespace Resonance
{
    /// <summary>
    /// Energy on the player's real hands (the glasses are see-through, so the hand itself is already visible):
    /// a point of light on each fingertip, faint light along the fingers and a palm glow, all reacting to the power in
    /// use: thumb and index flare when pinching, the palm burns gold with a Rock Shield, blue when pulling or
    /// gathering a push. Poses go to world space with the same transform HandInput.TryPose uses. Hidden when a hand
    /// is not tracked. Without XR Hands (editor simulator) it does nothing.
    /// </summary>
    public class HandVisuals : MonoBehaviour
    {
        /// <summary>Master toggle, default on.</summary>
        public static bool Visible = true;

#if RESONANCE_XRHANDS
        const int JointCount = 26;   // Wrist .. LittleTip
        const float BoneWidth = 0.0028f;

        // Bone chains as joint-id pairs (parent, child).
        static readonly XRHandJointID[,] Bones =
        {
            { XRHandJointID.Wrist, XRHandJointID.Palm },
            { XRHandJointID.Wrist, XRHandJointID.ThumbMetacarpal },
            { XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal },
            { XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal },
            { XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip },
            { XRHandJointID.Wrist, XRHandJointID.IndexMetacarpal },
            { XRHandJointID.IndexMetacarpal, XRHandJointID.IndexProximal },
            { XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate },
            { XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal },
            { XRHandJointID.IndexDistal, XRHandJointID.IndexTip },
            { XRHandJointID.Wrist, XRHandJointID.MiddleMetacarpal },
            { XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal },
            { XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate },
            { XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal },
            { XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip },
            { XRHandJointID.Wrist, XRHandJointID.RingMetacarpal },
            { XRHandJointID.RingMetacarpal, XRHandJointID.RingProximal },
            { XRHandJointID.RingProximal, XRHandJointID.RingIntermediate },
            { XRHandJointID.RingIntermediate, XRHandJointID.RingDistal },
            { XRHandJointID.RingDistal, XRHandJointID.RingTip },
            { XRHandJointID.Wrist, XRHandJointID.LittleMetacarpal },
            { XRHandJointID.LittleMetacarpal, XRHandJointID.LittleProximal },
            { XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate },
            { XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal },
            { XRHandJointID.LittleDistal, XRHandJointID.LittleTip },
        };

        static readonly XRHandJointID[] Tips =
            { XRHandJointID.ThumbTip, XRHandJointID.IndexTip, XRHandJointID.MiddleTip, XRHandJointID.RingTip, XRHandJointID.LittleTip };

        class Rig
        {
            public GameObject root;
            public Vector3[] pos = new Vector3[JointCount];
            public bool[] have = new bool[JointCount];
            public LineRenderer[] lines;
            public Transform[] tips = new Transform[5];
            public MeshRenderer[] tipRends = new MeshRenderer[5];
            public Transform palm;
            public MeshRenderer palmRend;
            public bool shown;
            public float energy, gold, pinchK;
        }

        readonly Rig[] rigs = new Rig[2];
        XRHandSubsystem sub;
        static readonly List<XRHandSubsystem> subs = new List<XRHandSubsystem>();
        MaterialPropertyBlock mpb;

        static int Idx(XRHandJointID id) => (int)id - (int)XRHandJointID.Wrist;

        void Awake()
        {
            mpb = new MaterialPropertyBlock();
            for (int h = 0; h < 2; h++) rigs[h] = BuildRig(h == 0 ? "LeftHandVisual" : "RightHandVisual");
        }

        Rig BuildRig(string name)
        {
            var r = new Rig { root = new GameObject(name) };
            r.root.transform.SetParent(transform, false);
            var flare = Mats.Flare(Color.white);
            for (int i = 0; i < 5; i++)
            {
                var go = Build.Shape("Tip" + i, Meshes.QuadMesh, flare, r.root.transform, Vector3.zero, Vector3.one * 0.02f);
                go.AddComponent<Billboard>();
                r.tips[i] = go.transform;
                r.tipRends[i] = go.GetComponent<MeshRenderer>();
            }
            var palm = Build.Shape("PalmGlow", Meshes.QuadMesh, flare, r.root.transform, Vector3.zero, Vector3.one * 0.06f);
            palm.AddComponent<Billboard>();
            r.palm = palm.transform;
            r.palmRend = palm.GetComponent<MeshRenderer>();
            r.lines = new LineRenderer[Bones.GetLength(0)];
            for (int b = 0; b < r.lines.Length; b++)
                r.lines[b] = Build.Line("B" + b, r.root.transform, Palette.Blue * 0.2f, BoneWidth);
            r.root.SetActive(false);
            return r;
        }

        void LateUpdate()
        {
            var hi = HandInput.I;
            if (!Visible || hi == null || hi.PoseSpace == null) { HideAll(); return; }
            if (sub == null || !sub.running)
            {
                sub = null;
                SubsystemManager.GetSubsystems(subs);
                foreach (var s in subs) if (s.running) { sub = s; break; }
            }
            if (sub == null) { HideAll(); return; }
            Draw(0, sub.leftHand, hi.PoseSpace);
            Draw(1, sub.rightHand, hi.PoseSpace);
        }

        void HideAll()
        {
            for (int h = 0; h < 2; h++) SetShown(rigs[h], false);
        }

        static void SetShown(Rig r, bool on)
        {
            if (r == null || r.shown == on) return;
            r.shown = on;
            r.root.SetActive(on);
        }

        void Tint(Renderer rend, Color c)
        {
            mpb.SetColor("_TintColor", c * 0.5f);
            rend.SetPropertyBlock(mpb);
        }

        void Draw(int h, XRHand hand, Transform space)
        {
            var r = rigs[h];
            if (!hand.isTracked) { SetShown(r, false); return; }

            // Same transform as HandInput.TryPose: space.TransformPoint(joint position).
            int got = 0;
            for (int i = 0; i < JointCount; i++)
            {
                var id = (XRHandJointID)(i + (int)XRHandJointID.Wrist);
                if (hand.GetJoint(id).TryGetPose(out Pose p)) { r.pos[i] = space.TransformPoint(p.position); r.have[i] = true; got++; }
                else r.have[i] = false;
            }
            if (got == 0) { SetShown(r, false); return; }
            SetShown(r, true);

            // What the hand is doing decides how it burns.
            var st = HandInput.Get(h == 0 ? Hand.Left : Hand.Right);
            var powers = h == 0 ? PowerSet.LeftHand : PowerSet.RightHand;
            bool shield = powers != null && powers.ShieldUp;
            bool holding = powers != null && (powers.Holding || powers.Pulling);
            float dt = Time.deltaTime;
            float wantEnergy = holding || shield ? 1f : st != null && (st.pinching || st.fist) ? 0.8f
                : st != null && PowerSet.Push && st.openness > 0.5f ? 0.45f : 0.2f;
            r.energy = Mathf.MoveTowards(r.energy, wantEnergy, dt * 4f);
            r.gold = Mathf.MoveTowards(r.gold, shield ? 1f : 0f, dt * 5f);
            r.pinchK = Mathf.MoveTowards(r.pinchK, st != null && st.pinching ? 1f : 0f, dt * 10f);
            Color baseC = Color.Lerp(Palette.Blue, Palette.Yellow, r.gold);
            Color hot = Color.Lerp(baseC, Palette.White, 0.45f);
            float flick = 0.9f + 0.1f * Mathf.PerlinNoise(Time.time * 6f, h);

            for (int b = 0; b < r.lines.Length; b++)
            {
                int a = Idx(Bones[b, 0]), c = Idx(Bones[b, 1]);
                bool ok = r.have[a] && r.have[c];
                if (r.lines[b].enabled != ok) r.lines[b].enabled = ok;
                if (!ok) continue;
                r.lines[b].SetPosition(0, r.pos[a]);
                r.lines[b].SetPosition(1, r.pos[c]);
                // Light runs from the wrist out to the fingertips.
                Color lc = baseC * (0.12f + 0.3f * r.energy);
                r.lines[b].startColor = new Color(lc.r, lc.g, lc.b, 0.15f + 0.25f * r.energy);
                r.lines[b].endColor = new Color(lc.r, lc.g, lc.b, 0.3f + 0.5f * r.energy);
            }

            for (int i = 0; i < 5; i++)
            {
                int j = Idx(Tips[i]);
                bool ok = r.have[j];
                if (r.tipRends[i].enabled != ok) r.tipRends[i].enabled = ok;
                if (!ok) continue;
                r.tips[i].position = r.pos[j];
                bool pinchTip = i < 2;
                float k = pinchTip ? r.pinchK : 0f;
                r.tips[i].localScale = Vector3.one * (0.014f + 0.012f * r.energy + 0.03f * k) * flick;
                Tint(r.tipRends[i], Color.Lerp(baseC * (0.5f + 0.6f * r.energy), hot * 1.4f, k));
            }

            int palmIdx = Idx(XRHandJointID.Palm);
            bool palmOk = r.have[palmIdx];
            if (r.palmRend.enabled != palmOk) r.palmRend.enabled = palmOk;
            if (palmOk)
            {
                r.palm.position = r.pos[palmIdx];
                r.palm.localScale = Vector3.one * (0.03f + 0.07f * r.energy + 0.05f * r.gold) * flick;
                Tint(r.palmRend, baseC * (0.25f + 0.8f * r.energy));
            }
        }
#endif
    }
}
