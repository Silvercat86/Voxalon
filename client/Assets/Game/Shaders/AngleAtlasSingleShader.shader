Shader "Custom/AngleAtlasSinglePixel"
{
    Properties
    {
        _MainTex ("Texture Atlas", 2D) = "white" {}
        _TileCount ("Tiles Per Side", Float) = 16
        _AngleCenter ("Transition Center", Range(0, 1)) = 0.5
        _AngleBlendRange ("Blend Range", Range(0.01, 0.5)) = 0.1
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 100

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _TileCount;
            float _AngleCenter;
            float _AngleBlendRange;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv     : TEXCOORD0;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv  : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float3 worldPos : TEXCOORD2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.worldPos);
                float dotAngle = abs(dot(i.worldNormal, viewDir));

                float tileSize = 1.0 / _TileCount;
                float2 tileIndex = floor(i.uv / tileSize);
                float2 tileCenterUV = (tileIndex + 0.5) * tileSize;

                // Берём только 1 пиксель, без фильтрации и mip — чистый цвет центра тайла
                fixed4 flatColor = tex2Dlod(_MainTex, float4(tileCenterUV, 0, 0)); // mipLevel = 0

                fixed4 texColor = tex2D(_MainTex, i.uv);

                float blend = smoothstep(_AngleCenter - _AngleBlendRange, _AngleCenter + _AngleBlendRange, dotAngle);
                fixed4 result = lerp(flatColor, texColor, blend);

                return result;
            }
            ENDCG
        }
    }
}