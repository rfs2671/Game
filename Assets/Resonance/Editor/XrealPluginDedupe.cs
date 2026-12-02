#if UNITY_ANDROID && !UNITY_6000_0_OR_NEWER
using System.IO;
using System.Linq;
using UnityEditor.Android;
using UnityEngine;

namespace Resonance.EditorTools
{
    /// <summary>
    /// XREAL SDK 3.1 ships two builds of its activity plugin: nractivitylife-release (Unity 2022) and
    /// nractivitylife_6-release (Unity 6). On Unity 2022 both can end up in the exported Gradle project, which then
    /// fails with "Duplicate class ai.nreal.activitylife.*". After Unity generates the Gradle project, drop the Unity 6
    /// variant (its .aar in unityLibrary/libs and its implementation line in unityLibrary/build.gradle).
    /// </summary>
    public class XrealPluginDedupe : IPostGenerateGradleAndroidProject
    {
        const string Unity6Plugin = "nractivitylife_6-release";
        public int callbackOrder => 10000;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            // `path` is the unityLibrary module.
            string aar = Path.Combine(path, "libs", Unity6Plugin + ".aar");
            string gradle = Path.Combine(path, "build.gradle");
            bool changed = false;
            if (File.Exists(gradle))
            {
                var lines = File.ReadAllLines(gradle);
                var kept = lines.Where(l => !l.Contains("'" + Unity6Plugin + "'") && !l.Contains("\"" + Unity6Plugin + "\"")).ToArray();
                if (kept.Length != lines.Length) { File.WriteAllLines(gradle, kept); changed = true; }
            }
            if (File.Exists(aar)) { File.Delete(aar); changed = true; }
            if (changed) Debug.Log("[Resonance] Removed the Unity 6 XREAL activity plugin from the Gradle project (duplicate classes on Unity 2022).");
        }
    }
}
#endif
