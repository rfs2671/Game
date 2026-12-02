using UnityEngine;

namespace Resonance
{
    /// <summary>
    /// Drop this on one empty GameObject in a scene that has an XR Origin (AR) from the XREAL SDK.
    /// It creates every system the slice needs. With no camera in the scene it builds a simulator rig,
    /// so you can press Play in an empty scene and test with mouse and keyboard.
    /// </summary>
    public class GameBootstrap : MonoBehaviour
    {
        [Tooltip("-1 = title menu (shipping). 0 Quarry · 1 Survey Tunnels · 2 Research Station · 3 Fracture Chamber skip the menu (dev).")]
        public int startLevel = -1;
        [Tooltip("Jump to a step inside the start level (testing).")]
        public int startStep = 0;
        public bool forceSimulator = false;
        [Tooltip("Cinematic = dark Control-style grade (editor, recordings). Glasses = lifted for the Air 2 Ultra's see-through display.")]
        public LookMode look = LookMode.Cinematic;
        [Tooltip("Use the Glasses look automatically when running on the device.")]
        public bool glassesLookOnDevice = true;

        void Awake()
        {
            Application.targetFrameRate = 60;
            Time.timeScale = 1f;
            var cam = Camera.main;
            if (cam == null)
            {
                var rig = new GameObject("SimulatorRig").transform;
                var c = new GameObject("Main Camera");
                c.tag = "MainCamera";
                c.transform.SetParent(rig, false);
                c.transform.localPosition = new Vector3(0, 1.6f, 0);
                cam = c.AddComponent<Camera>();
                c.AddComponent<AudioListener>();
            }
            // See-through: clear to TRANSPARENT black. Additive glasses show black as the room; passthrough
            // compositors (OpenXR / Meta) need alpha 0 to show the room behind the game.
            RuntimeRig.ClearTransparent(cam);
            cam.nearClipPlane = 0.05f;
            var lookMode = Save.LookChoice == 0 ? LookMode.Cinematic : Save.LookChoice == 1 ? LookMode.Glasses
                : glassesLookOnDevice && !Application.isEditor ? LookMode.Glasses : look;
            Look.Apply(lookMode, cam);
            cam.farClipPlane = 120f;

            var hi = gameObject.AddComponent<HandInput>();
            hi.forceSimulator = forceSimulator || GameFlow.TestMode;
            gameObject.AddComponent<HandVisuals>();
            gameObject.AddComponent<Hud>();
            gameObject.AddComponent<Player>();
            gameObject.AddComponent<Arena>();
            gameObject.AddComponent<PowerSet>();
            gameObject.AddComponent<Feel>();
            gameObject.AddComponent<PauseWatcher>();
            new GameObject("LeftHandPowers").AddComponent<HandPowers>().hand = Hand.Left;
            new GameObject("RightHandPowers").AddComponent<HandPowers>().hand = Hand.Right;
            // Dev jump on a device: <persistentDataPath>/dev-start.txt containing "level step" (e.g. "0 6" = Quarry,
            // Rock Shield training) skips the menu and starts there. Push it with adb; delete it to get the menu back.
            string dev = System.IO.Path.Combine(Application.persistentDataPath, "dev-start.txt");
            if (startLevel < 0 && System.IO.File.Exists(dev))
            {
                var parts = System.IO.File.ReadAllText(dev).Trim().Split(new[] { ' ', ',', '\n', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 && int.TryParse(parts[0], out int lv)) startLevel = Mathf.Clamp(lv, 0, 3);
                if (parts.Length > 1 && int.TryParse(parts[1], out int st)) startStep = Mathf.Max(0, st);
                Debug.Log($"[Resonance] dev-start.txt: level {startLevel}, step {startStep}");
            }
            var flow = gameObject.AddComponent<GameFlow>();
            flow.startLevel = startLevel;
            flow.startStep = startStep;
        }
    }
}
