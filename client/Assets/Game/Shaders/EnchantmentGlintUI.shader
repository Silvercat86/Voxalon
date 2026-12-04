Shader "VOXALON/EnchantmentGlintUI"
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
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }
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
        Blend SrcAlpha One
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
                float2 uv : TEXCOORD0;
                float2 layerTint : TEXCOORD1;
                float2 overlay : TEXCOORD2;
                float kind : TEXCOORD3;
                float2 localPos : TEXCOORD4;
                float4 worldPosition : TEXCOORD5;
            };

            UNITY_DECLARE_TEX2DARRAY(_BlockTex);
            UNITY_DECLARE_TEX2DARRAY(_ItemTex);
            float4 _ClipRect;

            v2f vert(appdata input)
            {
                v2f output;
                output.worldPosition = input.vertex;
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.uv = input.uv;
                output.layerTint = input.layerTint;
                output.overlay = input.overlay;
                output.kind = input.kind.x;
                output.localPos = input.vertex.xy;
                return output;
            }

            fixed4 frag(v2f input) : SV_Target
            {
                fixed4 baseColor = input.kind > 0.5
                    ? UNITY_SAMPLE_TEX2DARRAY(_ItemTex, float3(input.uv, input.layerTint.x))
                    : UNITY_SAMPLE_TEX2DARRAY(_BlockTex, float3(input.uv, input.layerTint.x));
                if (input.kind <= 0.5 && input.overlay.x > 0.5)
                {
                    fixed4 overlay = UNITY_SAMPLE_TEX2DARRAY(_BlockTex, float3(input.uv, input.overlay.x - 1.0));
                    baseColor.a = max(baseColor.a, overlay.a);
                }
                clip(baseColor.a - 0.01);
                float diagonal = input.localPos.x * 0.14 + input.localPos.y * 0.1;
                float streak = pow(saturate(0.5 + 0.5 * cos(diagonal - _Time.y * 3.5)), 12.0);
                fixed alpha = baseColor.a * (0.12 + 0.45 * streak);
                #ifdef UNITY_UI_CLIP_RECT
                alpha *= UnityGet2DClipping(input.worldPosition.xy, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(alpha - 0.001);
                #endif
                return fixed4(0.5, 0.32, 0.88, alpha);
            }
            ENDCG
        }
    }
}
