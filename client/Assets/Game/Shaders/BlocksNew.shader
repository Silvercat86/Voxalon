Shader "Minecraft/BlocksNew"
{
    Properties
    {
        _BlockTex ("Block Texture Array", 2DArray) = "" {}
        _DynamiteFlash ("Dynamite Flash", Range(0,1)) = 0

        _Saturation ("Saturation", Range(0,2)) = 1.3
        _Contrast   ("Contrast",   Range(0,2)) = 1.1
        _Brightness ("Brightness", Range(0,2)) = 1.05

        _TopLight    ("Top Brightness",    Range(0,2)) = 1.2
        _SideLight   ("Side Brightness",   Range(0,2)) = 0.9
        _BottomLight ("Bottom Brightness", Range(0,2)) = 0.6

        _AO      ("AO Strength", Range(0,1))   = 1.0
        _AOPower ("AO Power",    Range(0.5,3)) = 1.0
    }

    SubShader
    {
        Tags { "Queue"="AlphaTest" "IgnoreProjector"="True" "RenderType"="TransparentCutout" }
        LOD 100
        Lighting Off

        Pass
        {
            Fog { Mode Exp2 }
            ZWrite On
            Cull Back

            CGPROGRAM
            #pragma vertex   vertFunction
            #pragma fragment fragFunction
            #pragma target 3.0

            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv     : TEXCOORD0;
                float2 uv2    : TEXCOORD1;   // uv2.x = textureId
                float2 uv3    : TEXCOORD2;   // overlay layer + 1, overlay tint
                float4 color  : COLOR;       // rgb = AO, a = local light
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 vertex      : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float  layer       : TEXCOORD1;
                float  tintMode    : TEXCOORD2;
                float2 overlay     : TEXCOORD3;
                float4 color       : COLOR;
                float3 worldNormal : TEXCOORD4;
            };

            UNITY_DECLARE_TEX2DARRAY(_BlockTex);

            float GlobalLightLevel;

            float _Saturation;
            float _Contrast;
            float _Brightness;
            float _TopLight;
            float _SideLight;
            float _BottomLight;

            float _AO;
            float _AOPower;
            float _DynamiteFlash;
            float4 _GrassTint;
            float4 _FoliageTint;

            v2f vertFunction (appdata v)
            {
                v2f o;
                o.vertex      = UnityObjectToClipPos(v.vertex);
                o.uv          = v.uv;
                o.layer       = v.uv2.x;
                o.tintMode    = v.uv2.y;
                o.overlay     = v.uv3;
                o.color       = v.color;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 fragFunction (v2f i) : SV_Target
            {
                fixed4 col = UNITY_SAMPLE_TEX2DARRAY(
                    _BlockTex,
                    float3(i.uv, i.layer)
                );

                float3 grassTint = _GrassTint.rgb;
                float3 foliageTint = _FoliageTint.rgb;
                if (i.tintMode > 2.5)
                    col.rgb *= foliageTint;
                else if (i.tintMode > 1.5)
                {
                    float chroma = max(col.r, max(col.g, col.b)) - min(col.r, min(col.g, col.b));
                    float mask = 1.0 - smoothstep(0.03, 0.14, chroma);
                    col.rgb *= lerp(1.0.xxx, grassTint, mask);
                }
                else if (i.tintMode > 0.5)
                    col.rgb *= grassTint;

                if (i.overlay.x > 0.5)
                {
                    fixed4 overlay = UNITY_SAMPLE_TEX2DARRAY(
                        _BlockTex,
                        float3(i.uv, i.overlay.x - 1.0)
                    );
                    if (i.overlay.y > 2.5) overlay.rgb *= foliageTint;
                    else if (i.overlay.y > 0.5) overlay.rgb *= grassTint;
                    col.rgb = lerp(col.rgb, overlay.rgb, overlay.a);
                    col.a = max(col.a, overlay.a);
                }

                float localLightLevel = clamp(GlobalLightLevel + i.color.a, 0, 1);
                clip(col.a - 0.1);
                col = lerp(col, float4(0,0,0,1), localLightLevel);

                // цветокоррекция
                col.rgb *= _Brightness;
                float gray = dot(col.rgb, float3(0.3, 0.59, 0.11));
                col.rgb = lerp(gray.xxx, col.rgb, _Saturation);
                col.rgb = (col.rgb - 0.5) * _Contrast + 0.5;

                // фейковое освещение по нормали
                float3 n = normalize(i.worldNormal);
                float lightFactor =
                    (n.y >  0.9) ? _TopLight :
                    (n.y < -0.9) ? _BottomLight :
                                   _SideLight;
                col.rgb *= lightFactor;

                // AO
                float3 ao = i.color.rgb;
                ao = lerp(1.0.xxx, ao, saturate(_AO));
                ao = pow(ao, _AOPower);
                col.rgb *= ao;

                // Only primed TNT sets this per-renderer value; terrain keeps the zero default.
                col.rgb = lerp(col.rgb, 1.0.xxx, saturate(_DynamiteFlash));

                return col;
            }
            ENDCG
        }
    }
}
