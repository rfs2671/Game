using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Resonance.Tests
{
    /// <summary>
    /// Close-up screenshots of effects the step tour can't show (nothing is held during the tour): the telekinesis
    /// hold (plain and charged), the energy-core beacons in the tunnels and the guide light sent by HINT.
    /// Saves to &lt;project&gt;/Screenshots/feature_*.png.
    /// Run: Unity -batchmode -projectPath . -runTests -testPlatform PlayMode -testFilter Resonance.Tests.FeatureShots
    /// </summary>
    [Explicit]
    public class FeatureShots
    {
        const int W = 1600, H = 900;
        RenderTexture rt;
        Texture2D tex;
        Camera cam;
        string dir;
        Scene previous;

        [UnityTest, Timeout(600000)]
        public IEnumerator HoldBeaconsAndGuide()
        {
            LogAssert.ignoreFailingMessages = true;
            dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Screenshots"));
            Directory.CreateDirectory(dir);
            rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            tex = new Texture2D(W, H, TextureFormat.RGB24, false);

            // ---- the hold, in the Quarry's throwing lesson
            yield return Boot(0, 4);
            yield return Seconds(2.5f);
            var hand = PowerSet.RightHand;
            Throwable stone = NearestLoose();
            Assert.IsNotNull(hand, "no right hand powers");
            Assert.IsNotNull(stone, "no loose stone to hold");
            hand.ForceHold(stone);
            yield return Seconds(0.12f);
            ShotAt(stone.transform.position, hand.transform.position, "feature_hold_grab");
            yield return Seconds(1.2f);
            ShotAt(stone.transform.position, hand.transform.position, "feature_hold");
            hand.ReleaseSilently();
            yield return Seconds(0.6f);
            Upgrades.Rank = 1;   // Resonant Throw
            stone = NearestLoose();
            hand.ForceHold(stone);
            yield return Seconds(Upgrades.ChargeTime + 0.5f);
            ShotAt(stone.transform.position, hand.transform.position, "feature_hold_charged");
            hand.ReleaseSilently();

            // ---- the cores and the guide light, in the tunnels
            yield return Boot(1, 2);
            yield return Seconds(3f);
            ShotForward("feature_cores");
            // Past the console, the way you see the bay when you look around it.
            cam.transform.position = Arena.W(0.4f, 2.0f, 1.3f);
            cam.transform.rotation = Quaternion.LookRotation(Arena.W(-0.1f, 0.9f, 4.4f) - cam.transform.position);
            cam.fieldOfView = 70f;
            Save("feature_cores_bay");
            foreach (var t in Throwable.All)
                if (t != null && t.keyId == "core") Debug.Log($"[Feature] core at {Arena.Local(t.transform.position)} kinematic={t.rb.isKinematic}");
            Assert.IsTrue(Guide.RequestHint(), "the cores step has no guide");
            yield return Seconds(0.8f);
            ShotForward("feature_guide_flying");
            yield return Seconds(1.1f);
            ShotForward("feature_guide_arrived");
            rt.Release();
        }

        IEnumerator Boot(int level, int step)
        {
            PlayerPrefs.DeleteAll();
            PlayerPrefs.SetInt("resonance.look", 1);
            PlayerPrefs.SetInt("resonance.area", 3);
            var scene = SceneManager.CreateScene($"Feature_{level}_{step}_{Time.frameCount}");
            SceneManager.SetActiveScene(scene);
            if (previous.IsValid() && previous.isLoaded) yield return SceneManager.UnloadSceneAsync(previous);
            previous = scene;
            var go = new GameObject("Resonance");
            go.SetActive(false);
            var boot = go.AddComponent<GameBootstrap>();
            boot.startLevel = level;
            boot.startStep = step;
            boot.forceSimulator = true;
            go.SetActive(true);
            float t = 0f;
            while ((Arena.I == null || !Arena.I.armed) && t < 10f) { t += Time.unscaledDeltaTime; yield return null; }
            if (Arena.I != null && !Arena.Placed) Arena.I.ForcePlace();
            t = 0f;
            while ((LevelBase.Current == null || LevelBase.Current.StepIndex != step) && t < 12f) { t += Time.unscaledDeltaTime; yield return null; }
            var camGo = new GameObject("FeatureCam");
            cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.nearClipPlane = 0.03f;
            cam.farClipPlane = 120f;
        }

        static IEnumerator Seconds(float s) { float t = 0f; while (t < s) { t += Time.deltaTime; yield return null; } }

        static Throwable NearestLoose()
        {
            Throwable best = null;
            float bd = float.MaxValue;
            Vector3 head = HandInput.Head.position;
            foreach (var t in Throwable.All)
            {
                if (t == null || !t.Grabbable || t.isKey || t.anchored || t.heavy || t.keyId != "" || t.twistable) continue;
                float d = (t.transform.position - head).sqrMagnitude;
                if (d < bd) { bd = d; best = t; }
            }
            return best;
        }

        /// <summary>From beside the eyes, framing the hand and the held stone.</summary>
        void ShotAt(Vector3 stone, Vector3 hand, string name)
        {
            var head = HandInput.Head;
            Vector3 toStone = (stone - head.position).normalized;
            cam.transform.position = stone - toStone * 1.0f + head.right * 0.3f + Vector3.up * 0.08f;
            cam.transform.rotation = Quaternion.LookRotation(stone - cam.transform.position);
            cam.fieldOfView = 50f;
            Save(name);
        }

        void ShotForward(string name)
        {
            var head = HandInput.Head;
            cam.transform.SetPositionAndRotation(head.position, Quaternion.LookRotation(Vec.FlatNorm(head.forward) + Vector3.down * 0.05f));
            cam.fieldOfView = 62f;
            Save(name);
        }

        void Save(string name)
        {
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
        }
    }
}
