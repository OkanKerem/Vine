using UnityEditor;

namespace Vineyard.EditorTools
{
    /// <summary>
    /// Import settings for the recipe-book pictures (Resources/UI/Drinks, rendered by Art/drink_icons.py): UI sprites
    /// with a clean alpha edge, no mipmaps, clamped, high-quality compression.
    /// </summary>
    public class DrinkIconImporter : AssetPostprocessor
    {
        const string Folder = "Assets/_Project/Resources/UI/Drinks/";

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder)) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.wrapMode = UnityEngine.TextureWrapMode.Clamp;
            ti.maxTextureSize = 512;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
        }
    }
}
