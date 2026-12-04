using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class ProceduralBlock : MonoBehaviour
{
    public Material material;
    public TransparentScreenshot screenshoter;
    public float delay = 1.5f;

    void Start()
    {
        BlockRegistry.Init();
        StartCoroutine(RenderAllBlocks());
    }

    private IEnumerator RenderAllBlocks()
    {
        for (int id = 0; id < 256; id++)
        {
            if (!BlockRegistry.Types.TryGetValue((Items)id, out var blockType))
                continue;

            GenerateMeshFromBlock((byte)id, blockType);



            GetComponent<MeshRenderer>().material = material;
            screenshoter.TakeScreenshotFromInspector(blockType.Name);

            yield return new WaitForSeconds(delay);
        }
    }

    void GenerateMeshFromBlock(byte blockId, BlockType blockType)
    {
        List<Vector3> _vertices = new();
        List<int> _triangles = new();
        List<Vector2> _uvs = new();
        int _vertexIndex = 0;

        Vector3 position = Vector3.zero;
        byte blockState = 0;

        Vector3[] verts = blockType.Verts[0];

        if (blockType.Category == BlockCategory.Slab && blockState < blockType.Verts.Length)
        {
            verts = blockType.Verts[blockState];
        }
        else if (blockType.Category == BlockCategory.Door)
        {
            bool isOpened = blockState >= 8;
            int add = isOpened ? 1 : 0;
            verts = blockType.Verts[(blockState + add) % blockType.Verts.Length];
        }
        else if (blockType.Category == BlockCategory.Plant)
        {
            float size = 1f;
            float height = 1f;
            float half = size / 2f;
            Vector3 center = position;

            Vector3[] plane1 = {
                center + new Vector3(-half, 0, -half),
                center + new Vector3(-half, height, -half),
                center + new Vector3(half, 0, half),
                center + new Vector3(half, height, half)
            };

            Vector3[] plane2 = {
                center + new Vector3(-half, 0, half),
                center + new Vector3(-half, height, half),
                center + new Vector3(half, 0, -half),
                center + new Vector3(half, height, -half)
            };

            AddGrassQuad(plane1);
            AddGrassQuad(plane2);
            FinalizeMesh();
            return;
        }

        for (int face = 0; face < 6; face++)
        {
            Vector3 v0 = position + verts[VoxelData.VoxelTris[face, 0]] - Vector3.one * 0.5f;
            Vector3 v1 = position + verts[VoxelData.VoxelTris[face, 1]] - Vector3.one * 0.5f;
            Vector3 v2 = position + verts[VoxelData.VoxelTris[face, 2]] - Vector3.one * 0.5f;
            Vector3 v3 = position + verts[VoxelData.VoxelTris[face, 3]] - Vector3.one * 0.5f;

            _vertices.AddRange(new[] { v0, v1, v2, v3 });

            int textureId = blockType.FaceTextures[0][face];
            _uvs.AddRange(GetUVsFromVerts(textureId, new[] { v0, v1, v2, v3 }, face));

            _triangles.Add(_vertexIndex);
            _triangles.Add(_vertexIndex + 1);
            _triangles.Add(_vertexIndex + 2);
            _triangles.Add(_vertexIndex + 2);
            _triangles.Add(_vertexIndex + 1);
            _triangles.Add(_vertexIndex + 3);

            _vertexIndex += 4;
        }

        FinalizeMesh();

        void AddGrassQuad(Vector3[] quadVerts)
        {
            _vertices.AddRange(quadVerts);
            _uvs.AddRange(GetUVsForTextureId(blockType.FaceTextures[0][0]));
            _triangles.AddRange(new int[] {
                _vertexIndex, _vertexIndex + 2, _vertexIndex + 1,
                _vertexIndex + 1, _vertexIndex + 2, _vertexIndex + 3
            });
            _vertexIndex += 4;

            _vertices.AddRange(quadVerts);
            _uvs.AddRange(GetUVsForTextureId(blockType.FaceTextures[0][0]));
            _triangles.AddRange(new int[] {
                _vertexIndex + 2, _vertexIndex + 0, _vertexIndex + 1,
                _vertexIndex + 2, _vertexIndex + 1, _vertexIndex + 3
            });
            _vertexIndex += 4;
        }

        void FinalizeMesh()
        {
            Mesh mesh = new();
            mesh.SetVertices(_vertices);
            mesh.SetTriangles(_triangles, 0);
            mesh.SetUVs(0, _uvs);
            mesh.RecalculateNormals();

            GetComponent<MeshFilter>().mesh = mesh;
        }

        List<Vector2> GetUVsFromVerts(int textureId, Vector3[] verts, int faceIndex)
        {
            float tilesPerRow = VoxelData.TextureAtlasSizeInBlocks / 2f;
            float baseSize = VoxelData.NormalizedBlockTextureSize;

            float yIndex = Mathf.Floor(textureId / tilesPerRow) * 2;
            float xIndex = (textureId % tilesPerRow) * 2;

            float x = xIndex * baseSize;
            float y = yIndex * baseSize;

            float uvHeight = baseSize;

            if (faceIndex is 0 or 1 or 4 or 5)
            {
                float minY = Mathf.Min(verts[0].y, verts[1].y, verts[2].y, verts[3].y);
                float maxY = Mathf.Max(verts[0].y, verts[1].y, verts[2].y, verts[3].y);
                float height = maxY - minY;

                if (!Mathf.Approximately(height, 1f))
                {
                    uvHeight = baseSize * height;
                    if (minY < 0.5f)
                        y += baseSize / 2f;
                }
            }

            y = 1f - y - uvHeight;

            return new List<Vector2>
            {
                new(x, y),
                new(x, y + uvHeight),
                new(x + baseSize, y),
                new(x + baseSize, y + uvHeight)
            };
        }

        List<Vector2> GetUVsForTextureId(int textureId)
        {
            float tilesPerRow = VoxelData.TextureAtlasSizeInBlocks / 2f;
            float yIndex = Mathf.Floor(textureId / tilesPerRow) * 2;
            float xIndex = (textureId % tilesPerRow) * 2;

            float x = xIndex * VoxelData.NormalizedBlockTextureSize;
            float y = yIndex * VoxelData.NormalizedBlockTextureSize;
            y = 1f - y - VoxelData.NormalizedBlockTextureSize;

            float size = VoxelData.NormalizedBlockTextureSize;

            return new List<Vector2>
            {
                new(x, y),
                new(x, y + size),
                new(x + size, y),
                new(x + size, y + size)
            };
        }
    }
}
