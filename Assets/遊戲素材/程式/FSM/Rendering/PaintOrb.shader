// 調色盤的顏料浮游砲（顏料球、噴濺的顏料滴）：濕亮的顏料質感，表面會微微晃動。
// 不透明，但排在透明佇列畫：SSAO 等全螢幕效果不會把它當成空洞。
Shader "PilgrimOfSin/PaintOrb"
{
    Properties
    {
        [HDR] _Color ("顏色", Color) = (1, 0.1, 0.1, 1)
        _Wobble ("表面晃動幅度（相對半徑）", Range(0, 0.3)) = 0.08
        _WobbleSpeed ("晃動速度", Float) = 3
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "PaintOrb"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Wobble;
                half _WobbleSpeed;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 viewDirWS : TEXCOORD1;
                half4 color : COLOR;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 p = v.positionOS.xyz;
                float t = _Time.y * _WobbleSpeed + _Color.r * 7.0 + _Color.g * 13.0;
                float w = sin(p.x * 9.0 + t) + sin(p.y * 11.0 - t * 1.3) + sin(p.z * 8.0 + t * 0.7);
                p *= 1.0 + w * 0.333 * _Wobble;
                VertexPositionInputs pos = GetVertexPositionInputs(p);
                o.positionCS = pos.positionCS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewDirWS = GetWorldSpaceViewDir(pos.positionWS);
                o.color = v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                half3 view = normalize(i.viewDirWS);
                half3 l = normalize(half3(0.35h, 0.9h, 0.2h) + view * 0.6h);
                half3 base = _Color.rgb * i.color.rgb;
                half shade = 0.6h + 0.4h * saturate(dot(n, l) * 0.5h + 0.5h);
                half spec = smoothstep(0.93h, 0.97h, dot(n, normalize(l + view)));
                half rim = pow(1.0h - saturate(dot(n, view)), 3.0h);
                half3 c = base * shade + base * rim * 0.5h + spec * 0.9h;
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
