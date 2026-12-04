Shader "Minecraft/Mobs"
{
    Properties {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Block Texture Atlas", 2D) = "white" {}
        _CharmTex ("Charm Overlay", 2D) = "white" {}
        _EnableCharmEffect ("Enable Charm Effect", Float) = 0
    }

    SubShader {
        Tags {"Queue"="AlphaTest" "IgnoreProjector"="True" "RenderType"="TransparentCutout"}
        LOD 100

        Lighting Off

        Pass {
            Fog { Mode Exp2 }

            CGPROGRAM
                #pragma vertex vertFunction
                #pragma fragment fragFunction
                #pragma target 2.0

                #include "UnityCG.cginc"

                float4 _Color;
                float _EnableCharmEffect;

                sampler2D _MainTex;
                sampler2D _CharmTex;

                struct appdata {
                    float4 vertex : POSITION;
                    float2 uv : TEXCOORD0;
                    float4 color : COLOR; // vertex color
                };

                struct v2f {
                    float4 vertex : SV_POSITION;
                    float2 uv : TEXCOORD0;
                    float4 color : COLOR; // передаем цвет в фрагмент
                };

                v2f vertFunction (appdata v) {
                    v2f o;
                    o.vertex = UnityObjectToClipPos(v.vertex);
                    o.uv = v.uv;
                    o.color = v.color; // сохран€ем vertex color
                    return o;
                }

                fixed4 fragFunction (v2f i) : SV_Target {
                    // ќсновной цвет: текстура * глобальный цвет * vertex color
                    fixed4 col = tex2D(_MainTex, i.uv) * _Color * i.color;
                    clip(col.a - 0.01); // альфа-тест

                    // Ёффект чарки, если включен
                    if (_EnableCharmEffect > 0.5) {
                        float2 uvCharm1 = i.uv + float2(_Time.y * 0.5, _Time.y * 0.3);
                        float2 uvCharm2 = i.uv + float2(-_Time.y * 0.4, _Time.y * 0.6);

                        fixed4 charm1 = tex2D(_CharmTex, uvCharm1);
                        fixed4 charm2 = tex2D(_CharmTex, uvCharm2);

                        fixed4 magicColor = float4(
                            0.5 + 0.5 * sin(_Time.y + uvCharm1.x * 10.0),
                            0.3 + 0.3 * cos(_Time.y + uvCharm1.y * 10.0),
                            1.0,
                            0.5
                        );

                        fixed4 charmCol = (charm1 + charm2) * magicColor;
                        col = lerp(col, col + charmCol, 0.2);
                    }

                    return col;
                }
            ENDCG
        }
    }
}
