using UnityEngine;

public static class MinecraftSkinMesh
{
    public enum Part { Head, Body, RightArm, LeftArm, RightLeg, LeftLeg }
    private static readonly Mesh[] Cache = new Mesh[24];

    // Rect order: front, back, left, right, top, bottom. Coordinates use Minecraft's top-left origin.
    private static readonly RectInt[][] Uv =
    {
        Faces(8, 8, 8, 8, 24, 8, 8, 8, 16, 8, 8, 8, 0, 8, 8, 8, 8, 0, 8, 8, 16, 0, 8, 8),
        Faces(20, 20, 8, 12, 32, 20, 8, 12, 28, 20, 4, 12, 16, 20, 4, 12, 20, 16, 8, 4, 28, 16, 8, 4),
        Faces(44, 20, 4, 12, 52, 20, 4, 12, 48, 20, 4, 12, 40, 20, 4, 12, 44, 16, 4, 4, 48, 16, 4, 4),
        Faces(36, 52, 4, 12, 44, 52, 4, 12, 40, 52, 4, 12, 32, 52, 4, 12, 36, 48, 4, 4, 40, 48, 4, 4),
        Faces(4, 20, 4, 12, 12, 20, 4, 12, 8, 20, 4, 12, 0, 20, 4, 12, 4, 16, 4, 4, 8, 16, 4, 4),
        Faces(20, 52, 4, 12, 28, 52, 4, 12, 24, 52, 4, 12, 16, 52, 4, 12, 20, 48, 4, 4, 24, 48, 4, 4)
    };

    private static readonly RectInt[][] OverlayUv =
    {
        Faces(40,8,8,8, 56,8,8,8, 48,8,8,8, 32,8,8,8, 40,0,8,8, 48,0,8,8),
        Faces(20,36,8,12, 32,36,8,12, 28,36,4,12, 16,36,4,12, 20,32,8,4, 28,32,8,4),
        Faces(44,36,4,12, 52,36,4,12, 48,36,4,12, 40,36,4,12, 44,32,4,4, 48,32,4,4),
        Faces(52,52,4,12, 60,52,4,12, 56,52,4,12, 48,52,4,12, 52,48,4,4, 56,48,4,4),
        Faces(4,36,4,12, 12,36,4,12, 8,36,4,12, 0,36,4,12, 4,32,4,4, 8,32,4,4),
        Faces(4,52,4,12, 12,52,4,12, 8,52,4,12, 0,52,4,12, 4,48,4,4, 8,48,4,4)
    };

    public static Mesh Create(Part part, bool overlay, bool legacy)
    {
        int cacheIndex = (int)part + (overlay ? 6 : 0) + (legacy ? 12 : 0);
        if (Cache[cacheIndex] != null)
            return Cache[cacheIndex];

        Part uvPart = legacy && part == Part.LeftArm ? Part.RightArm : legacy && part == Part.LeftLeg ? Part.RightLeg : part;
        RectInt[] regions = overlay ? OverlayUv[(int)uvPart] : Uv[(int)uvPart];

        var mesh = new Mesh { name = $"MinecraftSkin_{part}" };
        Vector3[] v = {
            new(-.5f,-.5f,.5f), new(.5f,-.5f,.5f), new(.5f,.5f,.5f), new(-.5f,.5f,.5f),
            new(.5f,-.5f,-.5f), new(-.5f,-.5f,-.5f), new(-.5f,.5f,-.5f), new(.5f,.5f,-.5f),
            new(-.5f,-.5f,-.5f), new(-.5f,-.5f,.5f), new(-.5f,.5f,.5f), new(-.5f,.5f,-.5f),
            new(.5f,-.5f,.5f), new(.5f,-.5f,-.5f), new(.5f,.5f,-.5f), new(.5f,.5f,.5f),
            new(-.5f,.5f,.5f), new(.5f,.5f,.5f), new(.5f,.5f,-.5f), new(-.5f,.5f,-.5f),
            new(-.5f,-.5f,-.5f), new(.5f,-.5f,-.5f), new(.5f,-.5f,.5f), new(-.5f,-.5f,.5f)
        };
        var uv = new Vector2[24];
        bool mirror = legacy && (part == Part.LeftArm || part == Part.LeftLeg);
        for (int face = 0; face < 6; face++) SetUv(uv, face * 4, regions[face], legacy ? 32f : 64f, mirror);
        int[] triangles = new int[36];
        for (int f = 0; f < 6; f++) { int i=f*4, t=f*6; triangles[t]=i; triangles[t+1]=i+1; triangles[t+2]=i+2; triangles[t+3]=i; triangles[t+4]=i+2; triangles[t+5]=i+3; }
        mesh.vertices = v; mesh.uv = uv; mesh.triangles = triangles; mesh.RecalculateNormals(); mesh.RecalculateBounds();
        Cache[cacheIndex] = mesh;
        return mesh;
    }

    private static void SetUv(Vector2[] uv, int i, RectInt r, float textureHeight, bool mirror)
    {
        float x0=r.x/64f, x1=(r.x+r.width)/64f, y1=1f-r.y/textureHeight, y0=1f-(r.y+r.height)/textureHeight;
        if (mirror) (x0, x1) = (x1, x0);
        uv[i]=new Vector2(x0,y0); uv[i+1]=new Vector2(x1,y0); uv[i+2]=new Vector2(x1,y1); uv[i+3]=new Vector2(x0,y1);
    }

    private static RectInt[] Faces(params int[] p)
    {
        var result = new RectInt[6];
        for (int i=0;i<6;i++) result[i]=new RectInt(p[i*4],p[i*4+1],p[i*4+2],p[i*4+3]);
        return result;
    }
}
