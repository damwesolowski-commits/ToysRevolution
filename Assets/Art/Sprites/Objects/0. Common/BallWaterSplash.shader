Shader "ToysRevolution/BallWaterSplash"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _SplashProgress ("Progress", Range(0, 1)) = 0
        _SplashColor ("Water", Color) = (0.35, 0.73, 0.82, 1)
        _FoamColor ("Foam", Color) = (0.86, 0.97, 0.99, 1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            Tags { "LightMode"="Universal2D" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _SplashProgress;
                half4 _SplashColor;
                half4 _FoamColor;
            CBUFFER_END

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                return output;
            }

            float Profile(float distance, float thickness)
            {
                return 1.0 - smoothstep(thickness * 0.45, thickness, abs(distance));
            }

            float Ring(float2 p, float time, float delay)
            {
                float t = time - delay;
                float2 ellipse = p * float2(1.0, 1.68);
                float angle = atan2(ellipse.y, ellipse.x);
                float radius = 0.158 + max(t, 0.0) * 0.273;
                float wave = 0.006 * sin(angle * 7.0 + 1.7) * (1.0 - saturate(t));
                float dist = length(ellipse) - radius - wave;
                float gaps = lerp(0.48, 1.0, smoothstep(-0.28, 0.45, sin(angle * 9.0 + delay * 27.0)));
                float life = smoothstep(0.0, 0.074, t) * (1.0 - smoothstep(0.20, 0.86, t));
                return Profile(dist, 0.010 - 0.004 * saturate(t)) * gaps * life;
            }

            float Capsule(float2 p, float2 from, float2 to, float width)
            {
                float2 segment = to - from;
                float t = saturate(dot(p - from, segment) / max(0.00001, dot(segment, segment)));
                return Profile(length(p - (from + segment * t)), width);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.uv - 0.5;
                float t = _SplashProgress;
                float ripples = 0.53 * Ring(p, t, 0.035) + 0.35 * Ring(p, t, 0.174);
                float spray = 0.0, highlights = 0.0, bubbles = 0.0;

                float2 ellipse = p * float2(1.0, 1.6);
                float angle = atan2(ellipse.y, ellipse.x);
                float crestLife = smoothstep(0.01, 0.09, t) * (1.0 - smoothstep(0.13, 0.32, t));
                float crestRadius = 0.153 + 0.18 * t + 0.006 * sin(9.0 * angle + 1.4);
                float crest = Profile(length(ellipse) - crestRadius, 0.013)
                    * smoothstep(-0.54, 0.45, sin(6.0 * angle + 0.23)) * crestLife;

                [unroll] for (int j = 0; j < 14; j++)
                {
                    float variation = frac(j * 0.381966 + 0.13);
                    float a = j * 0.448799 + variation * 0.31;
                    float2 outwards = float2(cos(a), sin(a) * 0.69);
                    float local = saturate((t - variation * 0.046) / (0.40 + variation * 0.12));
                    float life = smoothstep(0.0, 0.16, local) * (1.0 - smoothstep(0.55, 1.0, local));
                    float radius = 0.141 + local * (0.125 + variation * 0.07);
                    float lift = 4.0 * local * (1.0 - local) * (0.073 + variation * 0.101);
                    float2 dropCenter = outwards * radius + float2(0.0, lift);
                    float width = (0.008 + variation * 0.009) * (1.0 - 0.54 * local);
                    float2 direction = normalize(outwards + float2(0.0, 0.68 - local * 1.36));
                    float jet = Capsule(p, dropCenter - direction * (0.025 * (1.0 - local)), dropCenter + direction * 0.004, width);
                    float glint = Capsule(p, dropCenter - direction * 0.003, dropCenter + direction * 0.005, width * 0.63);
                    spray = max(spray, jet * life);
                    highlights = max(highlights, glint * life);
                }

                [unroll] for (int i = 0; i < 6; i++)
                {
                    float v = frac(i * 0.618034 + 0.22);
                    float progress = saturate((t - 0.30 - i * 0.054) / 0.262);
                    float life = smoothstep(0.0, 0.22, progress) * (1.0 - smoothstep(0.64, 1.0, progress));
                    float2 center = float2((v - 0.5) * 0.265, -0.046 + v * 0.10 + 0.064 * progress);
                    float radius = (0.009 + 0.008 * v) * (0.68 + 0.42 * progress);
                    bubbles = max(bubbles, Profile(length(p - center) - radius, 0.0032) * life);
                }

                half3 color = lerp(_SplashColor.rgb, _FoamColor.rgb, saturate(ripples + highlights * 1.40 + bubbles * 0.87 + crest));
                half alpha = saturate(ripples + max(spray * 0.91, crest * 0.71) + bubbles * 0.67);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
