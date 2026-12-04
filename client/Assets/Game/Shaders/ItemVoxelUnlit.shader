Shader "Minecraft/ItemVoxelUnlit"
{
    SubShader
    {
        Tags { "Queue"="AlphaTest" "IgnoreProjector"="True" "RenderType"="TransparentCutout" }
        Cull Back
        Lighting Off
        ZWrite On

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #include "UnityCG.cginc"

            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; };
            struct v2f { float4 vertex : SV_POSITION; fixed4 color : COLOR; };

            v2f vert(appdata input)
            {
                v2f output;
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.color = input.color;
                #ifndef UNITY_COLORSPACE_GAMMA
                // Texture pixels were copied into vertex colors as sRGB bytes.
                output.color.rgb = GammaToLinearSpace(output.color.rgb);
                #endif
                return output;
            }

            fixed4 frag(v2f input) : SV_Target
            {
                clip(input.color.a - 0.01);
                return input.color;
            }
            ENDCG
        }
    }
}
