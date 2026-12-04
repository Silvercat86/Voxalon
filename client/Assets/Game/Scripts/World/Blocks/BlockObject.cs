using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class BlockObject : MonoBehaviour
{
    public Items Block;
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        
    }
    static readonly Vector2[] QUAD_UV =
{
    new(0, 0),
    new(0, 1),
    new(1, 0),
    new(1, 1)
};


    public void GenerateMeshFromBlock()
    {
        List<Vector2> _uv2 = new();


        if (!BlockRegistry.Types.TryGetValue(Block, out var blockType)) { 

            Debug.LogError($"Block type {Block} not found in registry.");
            return; 
        
        }

        List<Vector3> _vertices = new();
        List<int> _triangles = new();
        List<Vector2> _uvs = new();
        List<Color> colors = new();
        int _vertexIndex = 0;

        Vector3 position = Vector3.zero;
        byte blockId = (byte)Block;
        byte blockState = 0;

        Vector3[] verts = blockType.Verts[0];

        if (blockType.Category == BlockCategory.Slab)
        {
            if (blockState < blockType.Verts.Length)
                verts = blockType.Verts[blockState];
        }
        else if (blockType.Category == BlockCategory.Door)
        {
            bool isOpened = blockState >= 8;
            int add = isOpened ? 1 : 0;
            verts = blockType.Verts[(blockState + add) % 4];
        }
        else if (blockType.Category == BlockCategory.Plant)
        {
            // Рисуем две пересечённые плоскости как траву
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

            void AddGrassQuad(Vector3[] quadVerts)
            {
                // Лицевая
                _vertices.AddRange(quadVerts);
                _uvs.AddRange(QUAD_UV);

                for (int i = 0; i < 4; i++)
                    _uv2.Add(new Vector2(blockType.FaceTextures[0][0], 0));

                for (int i = 0; i < 4; i++) colors.Add(new Color(1f, 1f, 1f, 0f));
                ;
                _triangles.AddRange(new int[] {
                _vertexIndex, _vertexIndex + 2, _vertexIndex + 1,
                _vertexIndex + 1, _vertexIndex + 2, _vertexIndex + 3
            });
                _vertexIndex += 4;

                // Обратная
                _vertices.AddRange(quadVerts);
                _uvs.AddRange(QUAD_UV);

                for (int i = 0; i < 4; i++)
                    _uv2.Add(new Vector2(blockType.FaceTextures[0][0], 0));
                for (int i = 0; i < 4; i++) colors.Add(new Color(1f, 1f, 1f, 0f));
                ;
                _triangles.AddRange(new int[] {
                _vertexIndex + 2, _vertexIndex + 0, _vertexIndex + 1,
                _vertexIndex + 2, _vertexIndex + 1, _vertexIndex + 3
            });
                _vertexIndex += 4;
            }
        }

        for (int face = 0; face < 6; face++)
        {
            Vector3 v0 = position + verts[VoxelData.VoxelTris[face, 0]] - Vector3.one * 0.5f;
            Vector3 v1 = position + verts[VoxelData.VoxelTris[face, 1]] - Vector3.one * 0.5f;
            Vector3 v2 = position + verts[VoxelData.VoxelTris[face, 2]] - Vector3.one * 0.5f;
            Vector3 v3 = position + verts[VoxelData.VoxelTris[face, 3]] - Vector3.one * 0.5f;

            _vertices.Add(v0);
            _vertices.Add(v1);
            _vertices.Add(v2);
            _vertices.Add(v3);

            int textureId = blockType.FaceTextures[0][face];
            _uvs.AddRange(QUAD_UV);

            for (int i = 0; i < 4; i++)
                _uv2.Add(new Vector2(textureId, 0));


            for (int i = 0; i < 4; i++) colors.Add(new Color(1f, 1f, 1f, 0f));
            ;

            _triangles.Add(_vertexIndex);
            _triangles.Add(_vertexIndex + 1);
            _triangles.Add(_vertexIndex + 2);
            _triangles.Add(_vertexIndex + 2);
            _triangles.Add(_vertexIndex + 1);
            _triangles.Add(_vertexIndex + 3);

            _vertexIndex += 4;
        }

        FinalizeMesh();

        void FinalizeMesh()
        {
            var meshFilter = GetComponent<MeshFilter>();
            var mesh = meshFilter.mesh;

            if (mesh == null)
            {
                mesh = new Mesh();
                meshFilter.mesh = mesh;
            }
            else
            {
                mesh.Clear();
            }

            mesh.SetVertices(_vertices);
            mesh.SetTriangles(_triangles, 0);
            mesh.SetUVs(0, _uvs);
            mesh.SetUVs(1, _uv2);
            mesh.SetColors(colors);
            mesh.RecalculateNormals();

        }

        // С учётом face и высоты — как у тебя в AddTextureFromVerts

    }



    
}
