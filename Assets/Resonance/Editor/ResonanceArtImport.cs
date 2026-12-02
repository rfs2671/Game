using System.IO;
using UnityEditor;
using UnityEngine;

namespace Resonance.EditorTools
{
    /// <summary>
    /// Import rules for the packed stone textures in Resources/Textures (see Tools/art/pack_textures.py):
    /// *_c = albedo + AO (sRGB), *_n = normal XY + roughness (linear data). Repeat wrap, trilinear, mips,
    /// ASTC on Android (finer blocks for the normal/data maps).
    /// </summary>
    public class ResonanceArtImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            string p = assetPath.Replace('\\', '/');
            if (!p.Contains("/Resonance/Resources/Textures/")) return;
            var ti = (TextureImporter)assetImporter;
            bool data = Path.GetFileNameWithoutExtension(p).EndsWith("_n");
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = !data;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = false;
            ti.mipmapEnabled = true;
            ti.wrapMode = TextureWrapMode.Repeat;
            ti.filterMode = FilterMode.Trilinear;
            ti.anisoLevel = 2;
            ti.maxTextureSize = 1024;
            ti.textureCompression = TextureImporterCompression.Compressed;

            var android = ti.GetPlatformTextureSettings("Android");
            android.overridden = true;
            android.maxTextureSize = 1024;
            android.format = data ? TextureImporterFormat.ASTC_5x5 : TextureImporterFormat.ASTC_6x6;
            android.compressionQuality = 50;
            ti.SetPlatformTextureSettings(android);
        }
    }
}
