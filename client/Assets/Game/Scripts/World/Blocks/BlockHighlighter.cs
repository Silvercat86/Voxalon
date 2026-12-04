using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class BlockHighlighter : MonoBehaviour
{
    private static readonly int MainTextureId = Shader.PropertyToID("_MainTex");
    public byte blockId;
    public byte blockState;
    public Vector3 inflateAmount = Vector3.one * 0.01f;

    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private Mesh generatedMesh;
    private MaterialPropertyBlock textureProperties;

    private Texture2D[] breakTextures;
    private Texture2D outlineTexture;

    private int currentBreakStage = -2;

    void Awake()
    {
        meshFilter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>();
        textureProperties = new MaterialPropertyBlock();

        meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
    }

    public void Configure(Material material, Texture2D outline, Texture2D[] stages)
    {
        meshRenderer.sharedMaterial = material != null ? material : throw new System.ArgumentNullException(nameof(material));
        outlineTexture = outline != null ? outline : throw new System.ArgumentNullException(nameof(outline));
        breakTextures = stages ?? System.Array.Empty<Texture2D>();
        generatedMesh = new Mesh { name = "Block Highlight Mesh" };
        meshFilter.sharedMesh = generatedMesh;
        SetTexture(outlineTexture);
    }

    public void SetBreakStage(int index)
    {
        if (index == currentBreakStage)
            return;

        currentBreakStage = index;

        Texture2D texture = index >= 0 && breakTextures != null && index < breakTextures.Length
            ? breakTextures[index] : null;
        SetTexture(texture != null ? texture : outlineTexture);
    }

    private void SetTexture(Texture2D texture)
    {
        if (texture == null) return;
        textureProperties.SetTexture(MainTextureId, texture);
        meshRenderer.SetPropertyBlock(textureProperties);
    }

    public void UpdateMesh()
    {
        if (generatedMesh != null)
            GenerateMesh(generatedMesh, Vector3.zero, blockId, blockState, inflateAmount);
    }

    private void OnDestroy()
    {
        if (generatedMesh != null)
            Destroy(generatedMesh);
    }

    private void GenerateMesh(Mesh mesh, Vector3 position, byte blockId, byte blockState, Vector3 inflateAmount)
    {
        if (!BlockRegistry.Types.TryGetValue((Items)blockId, out var blockType))
        {
            mesh.Clear();
            return;
        }

        List<Vector3> vertices = new();
        List<int> triangles = new();
        List<Vector2> uvs = new();
        int vertexIndex = 0;

        Vector3[] verts = blockType.Verts[0];

        if (blockType.Category == BlockCategory.Slab && blockState < blockType.Verts.Length)
        {
            verts = blockType.Verts[blockState];
        }
        else if (blockType.Category == BlockCategory.Door)
        {
            bool isOpened = blockState >= 8;
            int add = isOpened ? 1 : 0;
            verts = blockType.Verts[(blockState + add) % 4];
        }

        Vector3 center = GetCenter(verts);

        for (int face = 0; face < 6; face++)
        {
            Vector3 v0 = Inflate(verts[VoxelData.VoxelTris[face, 0]], inflateAmount, center);
            Vector3 v1 = Inflate(verts[VoxelData.VoxelTris[face, 1]], inflateAmount, center);
            Vector3 v2 = Inflate(verts[VoxelData.VoxelTris[face, 2]], inflateAmount, center);
            Vector3 v3 = Inflate(verts[VoxelData.VoxelTris[face, 3]], inflateAmount, center);

            vertices.Add(position + v0);
            vertices.Add(position + v1);
            vertices.Add(position + v2);
            vertices.Add(position + v3);

            uvs.AddRange(GetDefaultUVs());

            triangles.Add(vertexIndex);
            triangles.Add(vertexIndex + 1);
            triangles.Add(vertexIndex + 2);
            triangles.Add(vertexIndex + 2);
            triangles.Add(vertexIndex + 1);
            triangles.Add(vertexIndex + 3);

            vertexIndex += 4;
        }

        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.SetUVs(0, uvs);
        mesh.RecalculateNormals();
    }

    private Vector3 Inflate(Vector3 original, Vector3 amount, Vector3 center)
    {
        Vector3 dir = (original - center).normalized;
        return original + new Vector3(
            Mathf.Sign(dir.x) * amount.x,
            Mathf.Sign(dir.y) * amount.y,
            Mathf.Sign(dir.z) * amount.z
        );
    }

    private List<Vector2> GetDefaultUVs()
    {
        return new List<Vector2>
        {
            new Vector2(0, 0),
            new Vector2(0, 1),
            new Vector2(1, 0),
            new Vector2(1, 1)
        };
    }

    private Vector3 GetCenter(Vector3[] verts)
    {
        if (verts == null || verts.Length == 0)
            return Vector3.zero;

        Vector3 min = verts[0];
        Vector3 max = verts[0];

        foreach (var v in verts)
        {
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }

        return (min + max) * 0.5f;
    }
}
