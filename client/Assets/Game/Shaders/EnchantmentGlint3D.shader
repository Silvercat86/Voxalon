Shader "VOXALON/EnchantmentGlint3D"
{
    Properties
    {
        _MaskTex ("Alpha Mask", 2D) = "white" {}
        _UseMask ("Use Alpha Mask", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest LEqual
        Offset -1, -1
        Blend SrcAlpha One
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #include "UnityCG.cginc"

            sampler2D _MaskTex;
            float _UseMask;
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 vertex : SV_POSITION; float3 objectPos : TEXCOORD0; float2 uv : TEXCOORD1; };

            v2f vert(appdata input)
            {
                v2f output;
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.objectPos = input.vertex.xyz;
                output.uv = input.uv;
                return output;
            }

            fixed4 frag(v2f input) : SV_Target
            {
                if (_UseMask > 0.5) clip(tex2D(_MaskTex, input.uv).a - 0.1);
                float diagonal = input.objectPos.x * 7.0 + input.objectPos.y * 5.0 + input.objectPos.z * 4.0;
                float streakA = pow(saturate(0.5 + 0.5 * cos(diagonal * 3.5 - _Time.y * 3.0)), 10.0);
                float streakB = pow(saturate(0.5 + 0.5 * cos(diagonal * -2.8 - _Time.y * 2.1)), 12.0);
                float strength = 0.12 + 0.35 * streakA + 0.2 * streakB;
                return fixed4(0.48, 0.32, 0.85, strength);
            }
            ENDCG
        }
    }
}
