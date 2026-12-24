// 調色盤浮游砲射出的顏料光砲：外圈是顏料本色，中間是亮白的流線。
// 網格由 PaletteOrbs 產生：xy = 單位圓，z = 0~1 尾段、1~2 砲身、2~3 圓頭；
// 實際長度／粗細由 _BeamLength／_BeamRadius 決定，所以拉長時圓頭不會變形。
Shader "PilgrimOfSin/PaintBeam"
{
    Properties
    {
        [HDR] _Color ("顏色", Color) = (1, 0.1, 0.1, 1)
        [HDR] _CoreColor ("中心流線顏色", Color) = (1.3, 1.3, 1.3, 1)
        _CoreAmount ("中心流線比例", Range(0, 1)) = 0.8
        _FlowSpeed ("流動速度（公尺／秒）", Float) = 22
        _Wobble ("砲身起伏（相對半徑）", Range(0, 0.5)) = 0.14
        _BeamLength ("長度（程式設定）", Float) = 1
        _BeamRadius ("半徑（程式設定）", Float) = 0.1
        _Dissolve ("消散（程式設定）", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "PaintBeam"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _CoreColor;
                half _CoreAmount;
                float _FlowSpeed;
                half _Wobble;
                float _BeamLength;
                float _BeamRadius;
                half _Dissolve;
            CBUFFER_END

            float Hash(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float Noise(float3 x)
            {
                float3 i = floor(x), f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash(i), Hash(i + float3(1,0,0)), f.x), lerp(Hash(i + float3(0,1,0)), Hash(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(Hash(i + float3(0,0,1)), Hash(i + float3(1,0,1)), f.x), lerp(Hash(i + float3(0,1,1)), Hash(i + float3(1,1,1)), f.x), f.y), f.z);
            }

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 viewDirWS : TEXCOORD1;
                float3 flow : TEXCOORD2;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float2 c = v.positionOS.xy;
                float k = v.positionOS.z;
                float R = _BeamRadius, L = max(_BeamLength, 0.001);
                float tail = min(R * 4.0, L * 0.4), head = min(R * 1.5, L * 0.3);
                float z, r, nz = 0;
                if (k < 1.0)      { z = k * tail; r = R * lerp(0.3, 1.0, smoothstep(0.0, 1.0, k)); nz = -0.2; }
                else if (k < 2.0) { z = lerp(tail, L - head, k - 1.0); r = R; }
                else              { float q = saturate(k - 2.0); z = L - head + q * head; r = R * sqrt(saturate(1.0 - q * q)); nz = q * 2.0; }
                float t = _Time.y * _FlowSpeed;
                r *= 1.0 + _Wobble * sin((z - t) * 7.0 + c.x * 2.0) + _Wobble * 0.5 * sin((z - t) * 17.0 + c.y * 3.0);
                VertexPositionInputs pos = GetVertexPositionInputs(float3(c * r, z));
                o.positionCS = pos.positionCS;
                o.normalWS = TransformObjectToWorldDir(float3(c, nz));
                o.viewDirWS = GetWorldSpaceViewDir(pos.positionWS);
                o.flow = float3(c * 2.2, (z - t) * 1.4);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half n = Noise(i.flow) * 0.65 + Noise(i.flow * float3(2.1, 2.1, 1.7) + 5.0) * 0.35;
                clip(n - _Dissolve * 1.05 + 0.02);
                half facing = saturate(dot(normalize(i.normalWS), normalize(i.viewDirWS)));
                // 白色流線只出現在面向鏡頭的那一面，其他都是顏料本色
                half core = smoothstep(0.54h, 0.70h, n) * smoothstep(0.35h, 0.85h, facing) * _CoreAmount;
                half3 body = _Color.rgb * lerp(0.7h, 1.25h, facing) + 0.10h * facing;
                return half4(lerp(body, _CoreColor.rgb, saturate(core)), 1);
            }
            ENDHLSL
        }
    }
}
