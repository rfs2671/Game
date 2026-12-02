using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Resonance.Tests
{
    /// <summary>
    /// Screenshot tour (not part of the normal test run: [Explicit]). Plays the whole game in the simulator with the
    /// Glasses look, holds each step long enough for its environment to fold in and enemies to form, and saves PNGs:
    /// the player's eye view at two moments of every step plus a wider establishing shot from behind. Rendered over
    /// black, which is roughly how the additive glasses look in a dark room.
    /// Run: Unity -batchmode -projectPath . -runTests -testPlatform PlayMode -testFilter Resonance.Tests.CaptureScreenshots
    /// Output: <project>/Screenshots/
    /// </summary>
    [Explicit]
    public class CaptureScreenshots
    {
        const int W = 1600, H = 900;
        const float EarlyShot = 2.5f, LateShot = 5.5f, Dwell = 6.2f;

        [UnityTest, Timeout(1800000)]
        public IEnumerator TourEveryStep()
        {
            PlayerPrefs.DeleteAll();
            PlayerPrefs.SetInt("resonance.look", 1);       // Glasses look
            PlayerPrefs.SetInt("resonance.area", 3);       // 3 x 3 m play area
            LogAssert.ignoreFailingMessages = true;
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Screenshots"));
            Directory.CreateDirectory(dir);

            GameFlow.TestMode = true;
            var go = new GameObject("Resonance");
            go.AddComponent<GameBootstrap>();
            // Drive the steps ourselves, slower than the system check, so everything has time to appear.
            while (SystemCheck.I == null) yield return null;
            Object.Destroy(SystemCheck.I);
            yield return null;

            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            var wideGo = new GameObject("WideCam");
            var wide = wideGo.AddComponent<Camera>();
            wide.enabled = false;
            wide.clearFlags = CameraClearFlags.SolidColor;
            wide.backgroundColor = Color.black;
            wide.nearClipPlane = 0.05f;
            wide.farClipPlane = 150f;
            wide.fieldOfView = 62f;

            // Optional: RESONANCE_CAPTURE_LEVELS="0,3" photographs only those levels and races through the rest.
            string only = System.Environment.GetEnvironmentVariable("RESONANCE_CAPTURE_LEVELS");
            bool Wanted(int level) => string.IsNullOrEmpty(only) || System.Array.IndexOf(only.Split(','), level.ToString()) >= 0;

            string last = "";
            float t = 0f, total = 0f;
            bool early = false, late = false;
            int index = 0;
            while ((GameFlow.I == null || !GameFlow.I.Finished) && total < 1700f)
            {
                total += Time.unscaledDeltaTime;
                var lv = LevelBase.Current;
                if (lv == null) { yield return null; continue; }
                if (lv.StepName != last) { last = lv.StepName; t = 0f; early = late = false; index++; }
                t += Time.unscaledDeltaTime;
                string name = $"{index:D2}_{GameFlow.I.CurrentLevel}_{last.Replace("Director", "").Replace("Level", "L")}";
                if (!Wanted(GameFlow.I.CurrentLevel))
                {
                    if (t > 0.6f) { lv.SkipStep(); t = -0.5f; }
                    yield return null;
                    continue;
                }
                var cam = Camera.main;
                if (!early && t > EarlyShot && cam != null) { early = true; Shot(cam, rt, tex, Path.Combine(dir, name + "_a.png"), 50f); }
                if (!late && t > LateShot && cam != null)
                {
                    late = true;
                    Shot(cam, rt, tex, Path.Combine(dir, name + "_b.png"), 50f);
                    // Establishing shot: from behind and above the player, looking down the level.
                    Vector3 fwd = Arena.Placed ? Arena.Root.forward : Vector3.forward;
                    Vector3 basePos = Arena.Placed ? Arena.Root.position : Vector3.zero;
                    wide.transform.position = basePos - fwd * 2.6f + Vector3.up * 2.3f;
                    wide.transform.rotation = Quaternion.LookRotation(basePos + fwd * 5f + Vector3.up * 0.9f - wide.transform.position);
                    Shot(wide, rt, tex, Path.Combine(dir, name + "_wide.png"), 62f);
                }
                if (t > Dwell) { lv.SkipStep(); t = -0.5f; }
                yield return null;
            }
            GameFlow.TestMode = false;
            Debug.Log($"[Capture] {index} steps captured to {dir}");
            Object.Destroy(go);
            Object.Destroy(wideGo);
            rt.Release();
            Assert.Greater(index, 30, "The tour did not reach most steps");
        }

        static void Shot(Camera cam, RenderTexture rt, Texture2D tex, string path, float fov)
        {
            var prevTarget = cam.targetTexture;
            float prevFov = cam.fieldOfView;
            var prevFlags = cam.clearFlags;
            var prevBg = cam.backgroundColor;
            cam.targetTexture = rt;
            cam.fieldOfView = fov;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.Render();
            var prevActive = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prevActive;
            cam.targetTexture = prevTarget;
            cam.fieldOfView = prevFov;
            cam.clearFlags = prevFlags;
            cam.backgroundColor = prevBg;
            File.WriteAllBytes(path, tex.EncodeToPNG());
        }
    }
}
