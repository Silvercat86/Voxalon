#if UNITY_EDITOR
using UnityEditor;

public sealed class ContentTextureImporter : AssetPostprocessor
{
    private void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith("Assets/Game/ContentPacks/VoxelClient/Content/")) return;
        var importer = (TextureImporter)assetImporter;
        importer.isReadable = true;
        importer.mipmapEnabled = false;
        importer.filterMode = UnityEngine.FilterMode.Point;
        importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
    }
}
#endif
