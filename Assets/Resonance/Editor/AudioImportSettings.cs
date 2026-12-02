using UnityEditor;
using UnityEngine;

namespace Resonance.EditorTools
{
    /// <summary>
    /// Import settings for the AudioDirector's clips in Resources/Audio, enforced whatever the .meta says (fresh
    /// checkouts and CI regenerate metas). Ambience beds (amb_*) stream as Vorbis so only a small buffer is resident
    /// on the device. Music layers (mus_*), stingers (stg_*) and distant one-shots (dist_*) stay Vorbis compressed in
    /// memory: the lock-stepped music loops sample-accurately, and one-shots decode on the audio thread while they
    /// play instead of stalling the main thread on first use. Everything else (gameplay SFX) keeps Unity's defaults
    /// (Decompress On Load), which the EditMode tests rely on to read samples.
    /// Clips come from Tools/audio/generate_audio.py, which writes matching .meta files.
    /// </summary>
    public class AudioImportSettings : AssetPostprocessor
    {
        const string Folder = "Assets/Resonance/Resources/Audio/";

        public override uint GetVersion() { return 2; }

        static bool Is(string name, string prefix) => name.StartsWith(prefix, System.StringComparison.Ordinal);

        void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith(Folder, System.StringComparison.Ordinal)) return;
            var importer = assetImporter as AudioImporter;
            if (importer == null) return;
            string name = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            var s = importer.defaultSampleSettings;
            if (Is(name, "amb_"))
            {
                s.loadType = AudioClipLoadType.Streaming;
                s.quality = 0.5f;
            }
            else if (Is(name, "mus_"))
            {
                s.loadType = AudioClipLoadType.CompressedInMemory;
                s.quality = 0.6f;
            }
            else if (Is(name, "stg_") || Is(name, "dist_"))
            {
                s.loadType = AudioClipLoadType.CompressedInMemory;
                s.quality = 0.7f;
            }
            else return;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            importer.defaultSampleSettings = s;
        }
    }
}
