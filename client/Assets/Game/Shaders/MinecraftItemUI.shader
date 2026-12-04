Shader "Minecraft/ItemUI"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _BlockTex ("Block Texture Array", 2DArray) = "" {}
        _ItemTex ("Item Texture Array", 2DArray) = "" {}
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "CanUseSpriteAtlas"="False" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 layerTint : TEXCOORD1;
                float2 overlay : TEXCOORD2;
                float2 kind : TEXCOORD3;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 layerTint : TEXCOORD1;
                float2 overlay : TEXCOORD2;
                float kind : TEXCOORD3;
                float4 worldPosition : TEXCOORD4;
            };

            UNITY_DECLARE_TEX2DARRAY(_BlockTex);
            UNITY_DECLARE_TEX2DARRAY(_ItemTex);
            float4 _GrassTint;
            float4 _FoliageTint;
            float4 _ClipRect;

            v2f vert(appdata v)
            {
                v2f o;
                o.worldPosition = v.vertex;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv;
                o.layerTint = v.layerTint;
                o.overlay = v.overlay;
                o.kind = v.kind.x;
                return o;
            }

            fixed4 ApplyTint(fixed4 color, float mode)
            {
                if (mode > 2.5) color.rgb *= _FoliageTint.rgb;
                else if (mode > 0.5) color.rgb *= _GrassTint.rgb;
                return color;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 color;
                if (i.kind > 0.5)
                {
                    color = UNITY_SAMPLE_TEX2DARRAY(_ItemTex, float3(i.uv, i.layerTint.x));
                }
                else
                {
                    color = ApplyTint(UNITY_SAMPLE_TEX2DARRAY(_BlockTex, float3(i.uv, i.layerTint.x)), i.layerTint.y);
                    if (i.overlay.x > 0.5)
                    {
                        fixed4 overlay = ApplyTint(
                            UNITY_SAMPLE_TEX2DARRAY(_BlockTex, float3(i.uv, i.overlay.x - 1.0)), i.overlay.y);
                        color.rgb = lerp(color.rgb, overlay.rgb, overlay.a);
                        color.a = max(color.a, overlay.a);
                    }
                }

                color *= i.color;
                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(i.worldPosition.xy, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001);
                #endif
                return color;
            }
            ENDCG
        }
    }
}
