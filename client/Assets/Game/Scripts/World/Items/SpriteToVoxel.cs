using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class SpriteToVoxel : MonoBehaviour
{
    public Texture sourceTexture;
    public float voxelSize = 0.1f;
    public string targetLayerName = "Items";
    public Vector3 rotationEuler = Vector3.zero;
    public int targetResolution = 32;

    [ContextMenu("Generate Voxel Sprite")]
    public void GenerateVoxelSprite()
    {
        if (sourceTexture == null)
        {
            Debug.LogError("No source texture assigned.");
            return;
        }

        Texture2D tex2D = ConvertToTexture2D(sourceTexture);
        if (tex2D == null)
        {
            Debug.LogError("Failed to convert texture.");
            return;
        }

        Texture2D scaledTex = ResizePoint(tex2D, targetResolution, targetResolution);

        Color32[] pixels = scaledTex.GetPixels32();
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i].a < 255)
                pixels[i] = new Color32(0, 0, 0, 0); // убираем color bleeding
        }

        int width = scaledTex.width;
        int height = scaledTex.height;

        float adjustedVoxelSize = voxelSize;

        MeshFilter meshFilter = GetComponent<MeshFilter>();
        MeshRenderer meshRenderer = GetComponent<MeshRenderer>();

        Mesh mesh = meshFilter.sharedMesh;
        if (mesh == null)
        {
            mesh = new Mesh();
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            meshFilter.sharedMesh = mesh;
        }
        else
        {
            mesh.Clear();
        }

        Mesh cubeMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        Vector3[] baseVertices = cubeMesh.vertices;
        int[] baseTriangles = cubeMesh.triangles;

        List<Vector3> vertices = new();
        List<int> triangles = new();
        List<Color> colors = new();

        float xOffset = (width - 1) / 2f;
        float yOffset = (height - 1) / 2f;
        Quaternion meshRotation = Quaternion.Euler(rotationEuler);

        int vertOffset = 0;

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Color32 color = pixels[x + y * width];
                if (color.a < 255) continue;

                Vector3 offset = new Vector3(
                    (x - xOffset) * adjustedVoxelSize,
                    0,
                    (y - yOffset) * adjustedVoxelSize);

                foreach (Vector3 vert in baseVertices)
                {
                    vertices.Add(meshRotation * (offset + vert * adjustedVoxelSize));
                    colors.Add(color);
                }

                foreach (int tri in baseTriangles)
                {
                    triangles.Add(vertOffset + tri);
                }

                vertOffset += baseVertices.Length;
            }
        }

        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.SetColors(colors);
        mesh.RecalculateNormals();

     //   Debug.Log("SSSSSSSSSSSSSS.");


        int layer = LayerMask.NameToLayer(targetLayerName);
        if (layer != -1)
            gameObject.layer = layer;

        if (meshRenderer.sharedMaterial == null)
        {
            Shader shader = Shader.Find("Minecraft/Mobs");
            if (shader != null)
                meshRenderer.sharedMaterial = new Material(shader);
        }


    }

    private Texture2D ConvertToTexture2D(Texture source)
    {
        if (source is Texture2D tex2D)
            return tex2D;

        if (source is RenderTexture rt)
        {
            RenderTexture currentRT = RenderTexture.active;
            RenderTexture.active = rt;

            Texture2D result = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            result.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            result.Apply();

            RenderTexture.active = currentRT;
            return result;
        }

        Debug.LogWarning("Unsupported texture type: " + source.GetType());
        return null;
    }

    private Texture2D ResizePoint(Texture2D source, int width, int height)
    {
        RenderTexture rt = RenderTexture.GetTemporary(width, height);
        rt.filterMode = FilterMode.Point;

        RenderTexture.active = rt;
        Graphics.Blit(source, rt);

        Texture2D result = new Texture2D(width, height, TextureFormat.RGBA32, false);
        result.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        result.Apply();

        RenderTexture.active = null;
        RenderTexture.ReleaseTemporary(rt);
        return result;
    }
}
