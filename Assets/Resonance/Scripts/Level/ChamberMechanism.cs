using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// The Fracture Chamber's mechanism: a monumental basalt frame (pillars, lintel, plinth, a receiver beam with three
    /// stone cradles) and a dormant heart of orbiting stones between the pillars. A matching part brought close and
    /// turned the right way is seized by the cradle: torn out of your grip, pulled in faster and faster, slammed home
    /// past its seat and settled back, the jaws clamping shut. Its energy races up the frame to the heart, and the
    /// whole chamber answers. Three parts, and the heart fires a beam into the structure overhead.
    /// </summary>
    public class MechFrame : MonoBehaviour
    {
        public readonly List<MechSlot> slots = new List<MechSlot>();
        public System.Action<MechSlot> OnSeated;
        public int Seated { get; private set; }

        Material pillarMat;
        Color veinBase = Palette.Yellow * 0.5f;
        Transform heart;
        readonly List<Transform> orbit = new List<Transform>();
        MeshRenderer heartFlare, heartGlow, floorGlow;
        Light heartLight;
        Color heartColor = Palette.Yellow;
        float energy, energyShown, surge, spin;
        bool firing;

        public static MechFrame Create(Transform arenaRoot, Vector3 local, Color[] colors, Vector3[] slotLocal)
        {
            var go = new GameObject("MechFrame");
            go.transform.SetParent(arenaRoot, false);
            go.transform.localPosition = local;
            var f = go.AddComponent<MechFrame>();
            f.BuildFrame(colors, slotLocal);
            return f;
        }

        void BuildFrame(Color[] colors, Vector3[] slotLocal)
        {
            var t = transform;
            pillarMat = new Material(Mats.Stone(Palette.StoneLight * 0.7f, Color.black, Surface.Cliff, 0.2f, default, 0f, veinBase));
            gameObject.AddComponent<DestroyMaterialWith>().m = pillarMat;
            var beamMat = Mats.Stone(Palette.Stone * 0.95f, Color.black, Surface.Rock, 0.3f);
            var dark = Mats.Stone(Palette.Stone * 0.8f, Color.black, Surface.Cliff, 0.2f);
            var lying = Quaternion.Euler(0, 0, 90);   // a basalt column on its side: its length runs along X

            Build.Shape("Plinth", Meshes.BasaltV(2), beamMat, t, new Vector3(0, 0.27f, 0.05f), new Vector3(0.55f, 3.1f, 0.85f), lying, true);
            Build.Shape("PillarL", Meshes.BasaltV(5), pillarMat, t, new Vector3(-1.32f, 1.3f, 0.05f), new Vector3(0.5f, 2.6f, 0.5f), Quaternion.Euler(0, 8f, 0), true);
            Build.Shape("PillarR", Meshes.BasaltV(6), pillarMat, t, new Vector3(1.32f, 1.3f, 0.05f), new Vector3(0.5f, 2.6f, 0.5f), Quaternion.Euler(0, -8f, 0), true);
            Build.Shape("Lintel", Meshes.BasaltV(3), pillarMat, t, new Vector3(0, 2.66f, 0.05f), new Vector3(0.46f, 3.3f, 0.56f), lying * Quaternion.Euler(0, 6f, 0), true);
            Build.Shape("Receiver", Meshes.BasaltV(7), beamMat, t, new Vector3(0, slotLocal[0].y, 0.1f), new Vector3(0.3f, 2.35f, 0.34f), lying, true);
            // Capstones where the lintel meets the pillars.
            for (int s = -1; s <= 1; s += 2)
                Build.Shape("Cap", Meshes.Rock(s + 4), dark, t, new Vector3(s * 1.32f, 2.66f, 0.02f), new Vector3(0.62f, 0.5f, 0.66f), Quaternion.Euler(0, s * 20f, 0));

            floorGlow = CFx.Glow("FloorGlow", t, new Vector3(0, 0.012f, -0.6f), Quaternion.Euler(90, 0, 0), new Vector3(3.6f, 1.6f, 1f), Color.black);

            for (int i = 0; i < slotLocal.Length; i++)
                slots.Add(MechSlot.Create(this, i, slotLocal[i], colors[i], dark));

            // The heart: a dormant knot of stones between the pillars that wakes with every part.
            heart = new GameObject("Heart").transform;
            heart.SetParent(t, false);
            heart.localPosition = new Vector3(0, 1.86f, 0.02f);
            for (int i = 0; i < 9; i++)
            {
                float s = Random.Range(0.06f, 0.11f);
                orbit.Add(Build.Shape("Orbit", Meshes.Rock(60 + i), i % 3 == 0 ? pillarMat : dark, heart, Vector3.zero, new Vector3(s, s * 0.8f, s), Random.rotation).transform);
            }
            heartGlow = CFx.Glow("HeartGlow", heart, Vector3.zero, Quaternion.identity, Vector3.one * 1.1f, Color.black, true);
            heartFlare = CFx.Flare("HeartFlare", heart, Vector3.zero, Color.black, 0.9f);
            heartLight = heart.gameObject.AddComponent<Light>();
            heartLight.type = LightType.Point;
            heartLight.range = 4.5f;
            heartLight.intensity = 0f;
            heartLight.shadows = LightShadows.None;
        }

        /// <summary>Called by a slot when its part is home: energy races up the frame to the heart.</summary>
        internal void NotifySeated(MechSlot s)
        {
            Seated++;
            Vector3 sp = s.transform.localPosition;
            float side = Mathf.Abs(sp.x) < 0.1f ? (Seated % 2 == 0 ? -1f : 1f) : Mathf.Sign(sp.x);
            float px = side * 1.32f;
            var path = new[]
            {
                sp, new Vector3(sp.x, 0.56f, -0.1f), new Vector3(px, 0.56f, -0.2f), new Vector3(px, 2.45f, -0.22f),
                new Vector3(0, 2.66f, -0.3f), heart.localPosition + Vector3.back * 0.05f
            };
            Bead.Launch(transform, path, s.color, 1.05f, () =>
            {
                energy = Seated / (float)Mathf.Max(1, slots.Count);
                surge = 1f;
                heartColor = Color.Lerp(heartColor, s.color, 0.5f);
                Sfx.Play(Sound.Charge, heart.position, 0.7f, 0.6f + Seated * 0.15f);
                Feel.Flash(heart.position, s.color, 3f, 4f, 0.4f);
                Impact.Sparks(heart.position, Vector3.back, s.color, 40, 2.5f);
            });
            OnSeated?.Invoke(s);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            energyShown = Mathf.MoveTowards(energyShown, energy, dt * 0.8f);
            surge = Mathf.MoveTowards(surge, 0f, dt * 1.5f);
            float e = energyShown + surge * 0.6f + (firing ? 1.2f : 0f);
            spin += dt * (20f + energyShown * 160f + surge * 200f + (firing ? 500f : 0f));
            for (int i = 0; i < orbit.Count; i++)
            {
                var o = orbit[i];
                if (o == null) continue;
                float a = (spin + i * 40f) * Mathf.Deg2Rad;
                float r = 0.3f - energyShown * 0.08f + Mathf.Sin(Time.time * 1.3f + i) * 0.02f;
                o.localPosition = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r * 0.9f, Mathf.Sin(a * 0.5f + i) * 0.06f);
                o.Rotate(40f * dt, 70f * dt, 0, Space.Self);
            }
            float flick = 0.9f + 0.1f * Mathf.PerlinNoise(Time.time * 7f, 0.3f);
            CFx.Tint(heartFlare, heartColor * (0.08f + e * 1.1f) * flick);
            CFx.Tint(heartGlow, heartColor * (0.03f + e * 0.25f) * flick);
            CFx.Tint(floorGlow, Palette.Yellow * (0.05f + e * 0.08f));
            heartLight.color = heartColor;
            heartLight.intensity = e * 2.2f * flick;
            pillarMat.SetColor("_VeinColor", veinBase * (0.6f + e * 3f) + heartColor * surge);
        }

        /// <summary>All three seated: the heart spins up and fires a beam into the core of the structure overhead.</summary>
        public IEnumerator Activate(Vector3 targetWorld)
        {
            energy = 1f;
            Sfx.Play(Sound.Charge, heart.position, 1f, 0.45f);
            foreach (var s in slots) s.Vibrate(1.4f);
            for (float t = 0; t < 1.4f; t += Time.deltaTime)
            {
                surge = Mathf.Max(surge, t / 1.4f);
                if (Random.value < Time.deltaTime * 14f) Impact.Sparks(heart.position + Random.insideUnitSphere * 0.3f, Random.onUnitSphere, heartColor, 10, 2f);
                yield return null;
            }
            firing = true;
            Vector3 dir = targetWorld - heart.position;
            var up = CFx.ShaftInstance(heart, Vector3.zero, heart.InverseTransformDirection(dir), dir.magnitude * 0.6f, 0.9f,
                Color.Lerp(heartColor, Palette.White, 0.4f), 0.9f, 0.05f, out var upGo);
            var down = CFx.ShaftInstance(null, Vector3.zero, -dir, dir.magnitude * 0.6f, 1.6f, Palette.Yellow, 0.7f, 0.05f, out var downGo);
            downGo.transform.position = targetWorld;
            Impact.Spawn(heart.position, Vector3.back, heartColor, ImpactKind.Energy, 1.6f);
            Feel.Flash(heart.position, Palette.White, 7f, 8f, 0.8f);
            Feel.HitStop(0.08f);
            Feel.Shake(0.02f);
            Sfx.Play(Sound.Unlock, heart.position, 1f, 0.8f);
            Sfx.Play(Sound.PushHeavy, heart.position, 0.8f, 0.6f);
            CFx.Blast(heart.position, heartColor, 0.5f, 5f, 0.6f);
            for (float t = 0; t < 2.6f; t += Time.deltaTime)
            {
                float k = t < 0.2f ? t / 0.2f : 1f - Mathf.Clamp01((t - 1.8f) / 0.8f);
                CFx.SetShaft(up, Color.Lerp(heartColor, Palette.White, 0.4f), 0.9f * k * (0.85f + 0.15f * Mathf.Sin(Time.time * 30f)));
                CFx.SetShaft(down, Palette.Yellow, 0.7f * k);
                yield return null;
            }
            Destroy(upGo);
            Destroy(downGo);
            firing = false;
        }

        /// <summary>The frame sinks into the causeway with its parts, shedding dust.</summary>
        public IEnumerator Sink(float duration)
        {
            Vector3 p0 = transform.localPosition;
            Sfx.Play(Sound.Rumble, transform.position, 0.9f, 0.7f);
            Sfx.Play(Sound.Door, transform.position, 0.8f, 0.6f);
            float dustT = 0f;
            for (float t = 0; t < duration; t += Time.deltaTime)
            {
                float k = Mathf.SmoothStep(0, 1, t / duration);
                transform.localPosition = p0 + Vector3.down * (3.1f * k) + Random.insideUnitSphere * 0.006f * (1f - k);
                if ((dustT -= Time.deltaTime) <= 0f && transform.parent != null)
                {
                    dustT = 0.25f;
                    Impact.Dust(transform.parent.TransformPoint(new Vector3(p0.x + Random.Range(-1.5f, 1.5f), 0.03f, p0.z + Random.Range(-0.45f, 0.45f))), 0.6f);
                }
                yield return null;
            }
            Destroy(gameObject);
        }
    }

    /// <summary>A light bead that races along a path through the frame (energy of a seated part).</summary>
    public class Bead : MonoBehaviour
    {
        Vector3[] path;
        float[] cum;
        float t, dur;
        System.Action done;
        readonly MeshRenderer[] trail = new MeshRenderer[4];
        readonly Vector3[] hist = new Vector3[4];
        Color c;

        public static void Launch(Transform space, Vector3[] localPath, Color c, float duration, System.Action onArrive)
        {
            var go = new GameObject("Bead");
            go.transform.SetParent(space, false);
            var b = go.AddComponent<Bead>();
            b.path = localPath; b.c = c; b.dur = duration; b.done = onArrive;
            b.cum = new float[localPath.Length];
            for (int i = 1; i < localPath.Length; i++) b.cum[i] = b.cum[i - 1] + Vector3.Distance(localPath[i - 1], localPath[i]);
            for (int i = 0; i < b.trail.Length; i++)
            {
                b.trail[i] = CFx.Flare("BeadFlare", go.transform, localPath[0], c * (1.2f - i * 0.25f), 0.5f - i * 0.09f);
                b.hist[i] = localPath[0];
            }
            Sfx.Play(Sound.Whoosh, space.TransformPoint(localPath[0]), 0.5f, 1.4f);
        }

        Vector3 At(float u)
        {
            float d = u * cum[cum.Length - 1];
            for (int i = 1; i < path.Length; i++)
                if (d <= cum[i]) return Vector3.Lerp(path[i - 1], path[i], Mathf.InverseLerp(cum[i - 1], cum[i], d));
            return path[path.Length - 1];
        }

        void Update()
        {
            t += Time.deltaTime / dur;
            float u = Mathf.Clamp01(t);
            float e = u * u * (3f - 2f * u);
            for (int i = 0; i < trail.Length; i++)
            {
                Vector3 p = At(Mathf.Clamp01(e - i * 0.035f));
                if (trail[i]) trail[i].transform.localPosition = p;
            }
            if (t >= 1f) { done?.Invoke(); Destroy(gameObject); }
        }
    }

    /// <summary>
    /// A stone cradle in the frame. Idle it glows faintly in its part's colour; as the matching part approaches the
    /// jaws open and the glow quickens; turned the right way it seizes the part (magnetic pull, overshoot, clamp).
    /// Turned the wrong way, the glow stutters: it will not take it.
    /// </summary>
    public class MechSlot : MonoBehaviour
    {
        public string keyId = "";
        public Color color;
        public int index;
        public float captureRadius = 0.36f, pullRadius = 0.9f, yawTolerance = 25f;
        public bool Filled { get; private set; }
        public Throwable Content { get; private set; }
        /// <summary>The matching part is close but facing the wrong way (for hints).</summary>
        public bool PartNearMisaligned { get; private set; }

        MechFrame frame;
        readonly Transform[] jaws = new Transform[4];
        readonly Vector3[] jawHome = new Vector3[4], jawOut = new Vector3[4];
        MeshRenderer glow, receptorFlare;
        Material receptorMat;
        float near, aligned01, clampK, seatFlash, vibrate, sparkT;
        bool seating;

        public static MechSlot Create(MechFrame frame, int index, Vector3 local, Color c, Material jawMat)
        {
            var go = new GameObject("Slot" + index);
            go.transform.SetParent(frame.transform, false);
            go.transform.localPosition = local;
            var s = go.AddComponent<MechSlot>();
            s.frame = frame; s.index = index; s.color = c; s.keyId = "m" + index;
            Vector3[] dirs = { Vector3.left, Vector3.right, Vector3.up, Vector3.down };
            for (int i = 0; i < 4; i++)
            {
                float sz = Random.Range(0.13f, 0.17f);
                var j = Build.Shape("Jaw", Meshes.Rock(70 + index * 4 + i), jawMat, go.transform, dirs[i] * 0.215f + Vector3.forward * 0.03f,
                    new Vector3(sz, sz, sz * 1.2f), Quaternion.Euler(Random.Range(0, 360), Random.Range(0, 360), Random.Range(0, 360)));
                s.jaws[i] = j.transform;
                s.jawHome[i] = j.transform.localPosition;
                s.jawOut[i] = dirs[i];
            }
            s.receptorMat = new Material(Mats.Lit(c * 0.6f, c * 0.6f));
            go.AddComponent<DestroyMaterialWith>().m = s.receptorMat;
            // Set into the receiver beam's face (the beam's front is 0.11 m behind the slot centre).
            Build.Shape("Receptor", Meshes.Sphere, s.receptorMat, go.transform, new Vector3(0, 0, 0.1f), new Vector3(0.13f, 0.13f, 0.04f));
            s.receptorFlare = CFx.Flare("ReceptorFlare", go.transform, new Vector3(0, 0, 0.06f), Color.black, 0.55f);
            s.glow = CFx.Glow("SlotGlow", go.transform, new Vector3(0, 0, 0.08f), Quaternion.identity, Vector3.one * 0.85f, Color.black);
            return s;
        }

        public void Vibrate(float seconds) => vibrate = Mathf.Max(vibrate, seconds);

        void Update()
        {
            float dt = Time.deltaTime;
            if (!Filled && !seating) Seek(dt);
            seatFlash = Mathf.MoveTowards(seatFlash, 0f, dt * 1.6f);
            vibrate -= dt;

            // Jaws: open as the part approaches (anticipation), snap shut when it lands.
            float open = Filled ? -0.025f * clampK : seating ? 0.06f : near * 0.035f + aligned01 * 0.025f;
            clampK = Mathf.MoveTowards(clampK, Filled ? 1f : 0f, dt * 14f);
            for (int i = 0; i < 4; i++)
            {
                if (jaws[i] == null) continue;
                Vector3 jit = vibrate > 0f ? Random.insideUnitSphere * 0.004f : Vector3.zero;
                jaws[i].localPosition = Vector3.Lerp(jaws[i].localPosition, jawHome[i] + jawOut[i] * open + jit, dt * 18f);
            }

            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * (3f + aligned01 * 12f));
            float stutter = PartNearMisaligned ? (Mathf.PerlinNoise(Time.time * 18f, index) > 0.55f ? 1f : 0.2f) : 1f;
            float g = Filled ? 0.55f + seatFlash * 2f : (0.12f + near * 0.35f + aligned01 * 0.45f * pulse) * stutter;
            CFx.Tint(glow, color * g);
            CFx.Tint(receptorFlare, color * (Filled ? 0.9f + seatFlash * 2.5f : 0.2f + near * 0.5f + aligned01 * pulse * 0.6f) * stutter);
            receptorMat.SetColor("_EmissionColor", color * (Filled ? 2.5f + seatFlash * 4f : 0.5f + near * 1.2f + aligned01 * 1.5f * pulse));
        }

        void Seek(float dt)
        {
            Throwable best = null;
            float bestD = 99f;
            foreach (var t in Throwable.All)
            {
                if (t == null || t.locked || t.keyId != keyId) continue;
                float d = Vector3.Distance(t.transform.position, transform.position);
                if (d < bestD) { bestD = d; best = t; }
            }
            float nearT = best != null ? Mathf.Clamp01(1f - (bestD - captureRadius) / 1.4f) : 0f;
            near = Mathf.MoveTowards(near, nearT, dt * 3f);
            if (best == null || best.rb == null || best.rb.isKinematic) { PartNearMisaligned = false; aligned01 = Mathf.MoveTowards(aligned01, 0f, dt * 4f); return; }
            float dy = Mathf.Abs(Mathf.DeltaAngle(best.transform.eulerAngles.y, transform.eulerAngles.y));
            bool ok = dy <= yawTolerance;
            PartNearMisaligned = bestD < pullRadius && !ok;
            aligned01 = Mathf.MoveTowards(aligned01, ok && bestD < pullRadius ? 1f : 0f, dt * 4f);
            if (ok && bestD < captureRadius) { StartCoroutine(Seat(best)); return; }
            if (ok && bestD < pullRadius)
            {
                // Magnetism: sparks are drawn across the gap; a free-floating part is drawn in.
                if ((sparkT -= dt) <= 0f)
                {
                    sparkT = Random.Range(0.08f, 0.2f);
                    Impact.Sparks(best.transform.position, (transform.position - best.transform.position).normalized, color, 6, 2.5f);
                }
                if (!best.held)
                {
                    Vector3 to = transform.position - best.transform.position;
                    Phys.SetVel(best.rb, Vector3.Lerp(Phys.Vel(best.rb), to.normalized * Mathf.Min(1.4f, to.magnitude * 3.5f), dt * 6f));
                }
            }
        }

        IEnumerator Seat(Throwable t)
        {
            seating = true;
            PartNearMisaligned = false;
            var part = t.GetComponent<MechPart>();
            Vector3 p0 = t.transform.position;
            Quaternion q0 = t.transform.rotation;
            t.rb.interpolation = RigidbodyInterpolation.None;   // we drive the transform now
            t.Lock(p0, q0);                                      // torn out of the hand
            if (part != null) part.OnCaptured();
            Sfx.Play(Sound.Pull, transform.position, 0.7f, 1.5f);
            float dur = Mathf.Lerp(0.16f, 0.34f, Mathf.Clamp01(Vector3.Distance(p0, transform.position) / captureRadius));
            Vector3 home = transform.position;
            Vector3 deep = home + transform.forward * 0.035f;    // driven past its seat, then it settles back
            for (float k = 0f; k < 1f; )
            {
                k = Mathf.Min(1f, k + Time.deltaTime / dur);
                float e = k * k * k;                             // accelerates as the pull takes over
                if (t == null) { seating = false; yield break; }
                t.transform.position = Vector3.LerpUnclamped(p0, deep, e);
                t.transform.rotation = Quaternion.Slerp(q0, transform.rotation, Mathf.SmoothStep(0, 1, k));
                yield return null;
            }
            if (t == null) { seating = false; yield break; }
            // Contact.
            Filled = true;
            Content = t;
            seatFlash = 1f;
            clampK = 0f;
            Vector3 n = -transform.forward;
            Impact.Spawn(home + n * 0.1f, n, color, ImpactKind.Energy, 1f);
            Impact.Sparks(home, n, Color.Lerp(color, Palette.White, 0.4f), 70, 3.5f);
            Sfx.Play(Sound.Insert, home, 1f);
            Sfx.Play(Sound.Thump, home, 0.9f, 0.6f);
            Feel.Flash(home + n * 0.3f, color, 5f, 4f, 0.45f);
            Feel.HitStop(0.07f);
            Feel.Shake(0.012f);
            for (float k = 0f; k < 1f; )
            {
                k = Mathf.Min(1f, k + Time.deltaTime / 0.18f);
                if (t == null) break;
                t.transform.position = Vector3.Lerp(deep, home, Mathf.SmoothStep(0, 1, k));
                t.transform.rotation = transform.rotation;
                yield return null;
            }
            seating = false;
            if (t == null) yield break;
            t.transform.SetParent(transform, true);
            if (part != null) part.OnSeated();
            frame.NotifySeated(this);
        }
    }

    /// <summary>
    /// A mechanism part: a carved basalt block whose cracks carry its colour, with one connector lens set into its
    /// face. The lens throws a short beam of light the way it faces and blazes when it looks straight at you, so you
    /// can read its rotation while you twist it. Hovers once freed from its casing.
    /// </summary>
    public class MechPart : MonoBehaviour
    {
        public const float Size = 0.3f;
        public Color color;
        public Throwable th;
        public bool Free { get; private set; }
        public bool Revealed { get; private set; }
        public bool Seated { get; private set; }

        Material bodyMat, seatedMat, lensMat, beamMat;
        MeshRenderer flare, rend;
        float bloom, seatT, phase;

        public static MechPart Create(int index, Color c, Vector3 worldPos, Quaternion rot)
        {
            var body = Mats.Stone(Palette.StoneLight * 0.85f, c * 0.03f, Surface.Rock, 0.35f, c * 0.18f, 0f, c * 1.5f);
            var th = Throwable.CreateWith("Part" + index, Meshes.BasaltV(index + 3), body, worldPos, Vector3.one * Size, rot);
            th.keyId = "m" + index; th.twistable = true; th.yawOnly = true; th.heavy = true;
            th.twistFollow = 6f;
            th.rb.isKinematic = true;
            th.rb.interpolation = RigidbodyInterpolation.None;
            th.rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            var p = th.gameObject.AddComponent<MechPart>();
            p.th = th; p.color = c; p.bodyMat = body; p.phase = index * 1.7f;
            p.seatedMat = Mats.Stone(Palette.StoneLight * 0.9f, c * 0.08f, Surface.Rock, 0.35f, c * 0.5f, 0f, c * 2.6f);
            p.rend = th.GetComponent<MeshRenderer>();
            p.BuildConnector();
            return p;
        }

        void BuildConnector()
        {
            // Local space is the unit mesh scaled by Size: divide world sizes by Size.
            float k = 1f / Size;
            var t = transform;
            var bezel = Mats.Stone(Palette.Stone * 0.75f, Color.black, Surface.Cliff, 0.3f);
            Build.Shape("Bezel", Meshes.Rock(90), bezel, t, new Vector3(0, 0.02f, -0.47f), new Vector3(0.16f, 0.16f, 0.05f) * k);
            lensMat = new Material(Mats.Lit(color, color * 2f, 0.8f));
            gameObject.AddComponent<DestroyMaterialWith>().m = lensMat;
            Build.Shape("Lens", Meshes.Sphere, lensMat, t, new Vector3(0, 0.02f, -0.53f), new Vector3(0.1f, 0.1f, 0.035f) * k);
            flare = CFx.Flare("LensFlare", t, new Vector3(0, 0.02f, -0.62f), Color.black, 0.55f * k);
            beamMat = CFx.ShaftInstance(t, new Vector3(0, 0.02f, -0.6f), Vector3.back, 0.85f * k, 0.13f * k, color, 0f, 0.3f, out _);
        }

        /// <summary>Freed from the casing: it rises, turns once and blooms (still kinematic).</summary>
        public void Reveal() { Revealed = true; bloom = 1f; }

        /// <summary>Released to the player: hovers in zero-g and can be lifted and twisted.</summary>
        public void Release()
        {
            Free = true;
            th.heavy = false;
            th.zeroG = true;
            th.rb.isKinematic = false;
            th.rb.useGravity = false;
            th.rb.interpolation = RigidbodyInterpolation.Interpolate;
            Phys.SetDrag(th.rb, 3f);
#if UNITY_6000_0_OR_NEWER
            th.rb.angularDamping = 6f;
#else
            th.rb.angularDrag = 6f;
#endif
            Phys.SetVel(th.rb, Vector3.zero);
        }

        public void OnCaptured()
        {
            if (rend) rend.sharedMaterial = seatedMat;
            bloom = 1f;
        }

        public void OnSeated()
        {
            Seated = true;
            if (rend) rend.sharedMaterial = seatedMat;
            seatT = 1f;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            bloom = Mathf.MoveTowards(bloom, 0f, dt * 1.2f);
            seatT = Mathf.MoveTowards(seatT, 0f, dt * 0.8f);
            if (th != null && th.locked && rend != null && rend.sharedMaterial != seatedMat) rend.sharedMaterial = seatedMat;

            // How squarely the connector looks at the player's eyes: the lens and its flare blaze when it does.
            float face = 0f;
            if (HandInput.I != null && HandInput.Head != null)
            {
                Vector3 n = -transform.forward;
                Vector3 to = (HandInput.Head.position - transform.position).normalized;
                face = Mathf.Clamp01(Vector3.Dot(n, to));
            }
            float f4 = face * face * face * face;
            float shown = Revealed ? 1f : 0.35f;                // inside the casing: light only leaks out
            CFx.Tint(flare, color * ((0.12f + f4 * 1.3f) * shown + bloom * 1.5f + seatT));
            lensMat.SetColor("_EmissionColor", color * (1.2f + f4 * 2.5f + bloom * 3f + seatT * 3f));
            CFx.SetShaft(beamMat, color, Revealed && !Seated ? 0.22f + face * 0.25f + bloom * 0.5f : seatT * 0.4f);
        }

        void FixedUpdate()
        {
            if (Free && th != null && !th.held && !th.locked && !th.rb.isKinematic)
            {
                // Hover: a slow breathing bob.
                th.rb.AddForce(Vector3.up * Mathf.Sin(Time.time * 1.6f + phase) * 0.25f, ForceMode.Acceleration);
            }
        }
    }

    /// <summary>
    /// A rock casing sealing a part: a lumpy shell of fractured stone whose cracks leak the part's colour, light
    /// seeping out between the pieces, and a slow inward drift of motes (the Compression tell: squeeze it). Every
    /// few seconds it tightens, as if under pressure. Crushed, it squeezes, bursts outward in heavy pieces that
    /// tumble and cool, and the part rises out of the dust.
    /// </summary>
    public class MechCasing : MonoBehaviour, ICompressible
    {
        public MechPart part;
        public Color color;
        public System.Action<MechCasing> OnCrushed;
        public Vector3 Point => transform.position;
        public bool CanCompress => PowerSet.Compress && !crushed;
        public bool Crushed => crushed;

        readonly List<Transform> shards = new List<Transform>();
        readonly List<Vector3> home = new List<Vector3>();
        Material shellMat;
        MeshRenderer leak, floorGlow;
        ParticleSystem motes;
        Color veinBase;
        float squeezeT, nextSqueeze = 2f, flash;
        bool crushed;

        void OnEnable() => Compressibles.All.Add(this);
        void OnDisable() => Compressibles.All.Remove(this);

        public static MechCasing Create(Transform parent, Vector3 local, MechPart part, int seed)
        {
            var go = new GameObject("Casing");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            go.transform.localRotation = Quaternion.Euler(0, seed * 50f, 0);
            var c = go.AddComponent<MechCasing>();
            c.part = part; c.color = part.color;
            c.BuildShell(seed);
            return c;
        }

        void BuildShell(int seed)
        {
            veinBase = color * 1.3f;
            shellMat = new Material(Mats.Stone(Palette.Stone, color * 0.02f, Surface.Cliff, 0.18f, color * 0.12f, 0.35f, veinBase));
            gameObject.AddComponent<DestroyMaterialWith>().m = shellMat;
            var rnd = new System.Random(seed * 17 + 3);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            Vector3[] dirs =
            {
                Vector3.left, Vector3.right, Vector3.forward, Vector3.back, Vector3.up,
                new Vector3(0.7f, 0.7f, 0.3f), new Vector3(-0.6f, 0.75f, -0.4f), new Vector3(0.2f, 0.6f, -0.8f), new Vector3(0, -0.6f, 0)
            };
            for (int i = 0; i < dirs.Length; i++)
            {
                Vector3 d = dirs[i].normalized;
                float s = i == dirs.Length - 1 ? 0.62f : R(0.4f, 0.54f);
                var sh = Build.Shape("Shell", Meshes.Rock(seed * 9 + i), shellMat, transform, d * (i == dirs.Length - 1 ? 0.16f : 0.22f),
                    i == dirs.Length - 1 ? new Vector3(s, s * 0.45f, s) : new Vector3(s, s * R(0.8f, 1.05f), s * R(0.85f, 1.1f)),
                    Quaternion.Euler(R(0, 360), R(0, 360), R(0, 360)));
                shards.Add(sh.transform);
                home.Add(sh.transform.localPosition);
            }
            var col = gameObject.AddComponent<BoxCollider>();
            col.size = Vector3.one * 0.7f;
            leak = CFx.Flare("Leak", transform, Vector3.zero, Color.black, 1.3f);
            floorGlow = CFx.Glow("FloorGlow", transform, new Vector3(0, -transform.localPosition.y + 0.015f, 0), Quaternion.Euler(90, 0, 0), Vector3.one * 1.4f, Color.black);
            motes = Build.Particles("Squeeze", transform, color * 0.9f, 0.018f, -0.5f, 1.0f, 7f, 0.8f, true);
            var mm = motes.main; mm.maxParticles = 20;
            motes.Play();
        }

        void Update()
        {
            if (crushed) return;
            float dt = Time.deltaTime;
            flash = Mathf.MoveTowards(flash, 0f, dt * 2f);
            // Every few seconds the shell tightens under pressure: the cue for Compression.
            if ((nextSqueeze -= dt) <= 0f) { nextSqueeze = Random.Range(2.4f, 3.4f); squeezeT = 0.35f; }
            squeezeT -= dt;
            float sq = squeezeT > 0f ? Mathf.Sin((1f - squeezeT / 0.35f) * Mathf.PI) : 0f;
            for (int i = 0; i < shards.Count; i++)
                if (shards[i] != null) shards[i].localPosition = home[i] * (1f - 0.05f * sq);
            float breathe = 0.8f + 0.2f * Mathf.Sin(Time.time * 2.2f + transform.position.x);
            shellMat.SetColor("_VeinColor", veinBase * (breathe + sq * 0.8f + flash * 2f));
            CFx.Tint(leak, color * (0.35f + sq * 0.5f));
            CFx.Tint(floorGlow, color * (0.1f + sq * 0.08f));
        }

        public void Compress()
        {
            if (crushed) return;
            crushed = true;
            StartCoroutine(Crush());
        }

        IEnumerator Crush()
        {
            Vector3 c = transform.position;
            if (motes) motes.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            var own = GetComponent<Collider>();
            if (own) own.enabled = false;
            var partCol = part != null ? part.GetComponent<Collider>() : null;
            Sfx.Play(Sound.Crack, c, 1f, 0.75f);
            // Anticipation: the shell is squeezed and its cracks go white-hot.
            for (float t = 0f; t < 0.14f; t += Time.deltaTime)
            {
                float k = t / 0.14f;
                for (int i = 0; i < shards.Count; i++)
                    if (shards[i] != null) shards[i].localPosition = home[i] * (1f - 0.16f * k) + Random.insideUnitSphere * 0.008f;
                shellMat.SetColor("_VeinColor", Color.Lerp(veinBase, Palette.White * 3f, k));
                CFx.Tint(leak, Color.Lerp(color, Palette.White, k) * (0.6f + k * 2f));
                yield return null;
            }
            // Burst: heavy pieces thrown out, tumbling, their light cooling as they land.
            Vector3 up = Vector3.up;
            foreach (var s in shards)
            {
                if (s == null) continue;
                Vector3 d = (s.position - c); d.y = Mathf.Max(d.y, 0.05f);
                s.SetParent(null, true);
                var rb = s.gameObject.AddComponent<Rigidbody>();
                rb.mass = 2f;
                rb.maxDepenetrationVelocity = 1.5f;   // the pieces start interlocked: no explosive separation
                var sc = s.gameObject.AddComponent<BoxCollider>();
                if (partCol != null) Physics.IgnoreCollision(sc, partCol);
                Phys.SetVel(rb, d.normalized * Random.Range(2.2f, 4f) + up * Random.Range(1.2f, 2.6f));
                rb.angularVelocity = Random.insideUnitSphere * 9f;
                s.gameObject.AddComponent<ShrinkAndDie>().Begin(Random.Range(2.6f, 3.6f), 0.9f);
            }
            shards.Clear();
            var cool = gameObject.AddComponent<VeinFade>();
            cool.m = shellMat; cool.veinFrom = Palette.White * 2.5f; cool.veinTo = Color.black;
            cool.rimFrom = color * 0.3f; cool.rimTo = Color.black; cool.duration = 1.4f;
            Impact.Spawn(c, up, color, ImpactKind.Heavy, 1.3f);
            Impact.Sparks(c, up, Color.Lerp(color, Palette.White, 0.3f), 70, 4f);
            CFx.DustRing(new Vector3(c.x, Arena.Placed ? Arena.Root.position.y : c.y - 0.45f, c.z), new Color(0.6f, 0.62f, 0.7f, 0.35f), 1.8f, 24, 0.3f);
            CFx.Blast(c, color, 0.3f, 2.2f, 0.35f);
            Feel.Flash(c + up * 0.3f, color, 5f, 4f, 0.45f);
            Sfx.Play(Sound.Debris, c, 0.9f, 0.85f);

            // The part rises out of the dust, turns once and blooms.
            var t0 = part != null ? part.transform : null;
            if (t0 != null)
            {
                part.Reveal();
                Sfx.Play(Sound.Chime, c, 0.8f, 0.8f);
                Vector3 p0 = t0.position;
                Vector3 p1 = p0 + Vector3.up * 0.5f;
                float yaw0 = t0.eulerAngles.y;
                for (float t = 0f; t < 1f; )
                {
                    t = Mathf.Min(1f, t + Time.deltaTime / 0.9f);
                    float e = 1f - Mathf.Pow(1f - t, 3f);
                    if (t0 == null) break;
                    t0.position = Vector3.Lerp(p0, p1, e);
                    t0.rotation = Quaternion.Euler(0, yaw0 + e * 360f, 0);
                    CFx.Tint(leak, color * (1.6f * (1f - t)));
                    CFx.Tint(floorGlow, color * (0.3f * (1f - t)));
                    yield return null;
                }
                if (part != null) part.Release();
            }
            OnCrushed?.Invoke(this);
            if (leak) leak.enabled = false;
            if (floorGlow) floorGlow.enabled = false;
            Destroy(gameObject, 5f);   // after the last piece has crumbled: they share this casing's material
        }
    }
}
