using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Resonance.Tests
{
    /// <summary>
    /// Every step is a checkpoint (Continue on the title, Restart Checkpoint when paused), so every step must be a valid
    /// place to start the game cold. For each level and step this boots the game in a fresh scene straight into that
    /// checkpoint (as Continue does after a scene reload), lets it run, and checks: no errors, the step is reached, its
    /// world is built, the checkpoint was saved, and the powers the level has taught by then are in hand.
    /// Run: Unity -batchmode -projectPath . -runTests -testPlatform PlayMode -testFilter Resonance.Tests.CheckpointResumeTest
    /// (about 4 minutes).
    /// </summary>
    [Explicit]
    public class CheckpointResumeTest
    {
        static readonly int[] StepCounts = { 16, 8, 6, 5 };
        const float RunFor = 4f;

        [UnityTest, Timeout(1800000)]
        public IEnumerator EveryCheckpointResumes()
        {
            var problems = new List<string>();
            string current = "";
            Application.LogCallback onLog = (msg, stack, type) =>
            {
                if (type != LogType.Error && type != LogType.Exception) return;
                if (msg.Contains("XREALXRPlugin")) return;   // editor-only native plugin load failure
                if (problems.Count < 40) problems.Add($"{current}: {msg}");
            };
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += onLog;
            Scene previous = default;
            int cases = 0;
            try
            {
                for (int level = 0; level < StepCounts.Length; level++)
                {
                    for (int step = 0; step < StepCounts[level]; step++)
                    {
                        current = $"L{level} step {step}";
                        PlayerPrefs.DeleteAll();
                        PlayerPrefs.SetInt("resonance.look", 1);
                        PlayerPrefs.SetInt("resonance.area", 3);

                        // A clean scene per checkpoint, like the scene reload behind Continue / Restart Checkpoint.
                        var scene = SceneManager.CreateScene($"Checkpoint_{level}_{step}");
                        SceneManager.SetActiveScene(scene);
                        if (previous.IsValid() && previous.isLoaded) yield return SceneManager.UnloadSceneAsync(previous);
                        previous = scene;
                        Time.timeScale = 1f;

                        var go = new GameObject("Resonance");
                        go.SetActive(false);   // Awake runs on activation, after the start point is set
                        var boot = go.AddComponent<GameBootstrap>();
                        boot.startLevel = level;
                        boot.startStep = step;
                        boot.forceSimulator = true;
                        go.SetActive(true);

                        float t = 0f;
                        while ((Arena.I == null || !Arena.I.armed) && t < 10f) { t += Time.unscaledDeltaTime; yield return null; }
                        if (Arena.I == null || !Arena.I.armed) { problems.Add($"{current}: the arena never asked to be placed"); continue; }
                        if (!Arena.Placed) Arena.I.ForcePlace();

                        t = 0f;
                        while (!AtStep(level, step) && t < 12f) { t += Time.unscaledDeltaTime; yield return null; }
                        if (!AtStep(level, step))
                        {
                            problems.Add($"{current}: never reached (at {(LevelBase.Current != null ? LevelBase.Current.StepName : "nothing")})");
                            continue;
                        }
                        current = $"L{level} step {step} ({LevelBase.Current.StepName})";
                        if (Save.LastLevel != level || Save.LastStep != step)
                            problems.Add($"{current}: checkpoint not saved (saved L{Save.LastLevel} step {Save.LastStep})");
                        if (Upgrades.Rank != level) problems.Add($"{current}: power rank {Upgrades.Rank}, expected {level}");

                        t = 0f;
                        while (t < RunFor && GameFlow.I != null && !GameFlow.I.Finished) { t += Time.unscaledDeltaTime; yield return null; }

                        // A level's last step may finish inside the window (its world folds away, the next rank is
                        // awarded): only judge the world while the checkpoint's step is still running.
                        if (AtStep(level, step) && Env.Current == null) problems.Add($"{current}: no world built");
                        if (level > 0 && !(PowerSet.Telekinesis && PowerSet.Push && PowerSet.Shield)) problems.Add($"{current}: Quarry powers missing");
                        if (level > 1 && !PowerSet.Gravity) problems.Add($"{current}: Gravity Pull missing");
                        if (level == 2 && step > 2 && !PowerSet.Compress) problems.Add($"{current}: Compression missing");
                        if (level > 2 && !PowerSet.Compress) problems.Add($"{current}: Compression missing");
                        cases++;
                        Object.Destroy(go);
                        yield return null;
                    }
                }
            }
            finally
            {
                Application.logMessageReceived -= onLog;
                Time.timeScale = 1f;
            }
            Debug.Log($"[Checkpoint] {cases} checkpoints resumed, {problems.Count} problems");
            foreach (var p in problems) Debug.Log("[Checkpoint] " + p);
            Assert.AreEqual(0, problems.Count, "Checkpoint problems:\n" + string.Join("\n", problems));
            Assert.AreEqual(35, cases, "Not every checkpoint was tried");
        }

        static bool AtStep(int level, int step)
            => GameFlow.I != null && GameFlow.I.CurrentLevel == level && LevelBase.Current != null && LevelBase.Current.StepIndex == step;
    }
}
