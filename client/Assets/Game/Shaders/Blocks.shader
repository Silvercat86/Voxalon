Shader "Minecraft/Blocks"
{
    Properties
    {
        _BlockTex ("Block Texture Array", 2DArray) = "" {}
    }

    SubShader
    {
        Tags {
            "Queue"="AlphaTest"
            "IgnoreProjector"="True"
            "RenderType"="TransparentCutout"
        }

        LOD 100
        Lighting Off

        Pass
        {
            Fog { Mode Exp2 }

            CGPROGRAM
            #pragma vertex vertFunction
            #pragma fragment fragFunction
            #pragma target 3.0

            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float2 uv2 : TEXCOORD1;   // uv2.x = textureId
                float4 color : COLOR;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                float  layer : TEXCOORD1;
                float4 color : COLOR;
            };

            UNITY_DECLARE_TEX2DARRAY(_BlockTex);

            float GlobalLightLevel;

            v2f vertFunction (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.layer = v.uv2.x;
                o.color = v.color;
                return o;
            }

            fixed4 fragFunction (v2f i) : SV_Target
            {
                fixed4 col = UNITY_SAMPLE_TEX2DARRAY(
                    _BlockTex,
                    float3(i.uv, i.layer)
                );

                float localLightLevel = clamp(GlobalLightLevel + i.color.a, 0, 1);

                clip(col.a - 1);

                col = lerp(col, float4(0,0,0,1), localLightLevel);

                return col;
            }
            ENDCG
        }
    }
}
