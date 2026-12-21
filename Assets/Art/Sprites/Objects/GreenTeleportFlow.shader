Shader "ToysRevolution/GreenTeleportFlow"
{
    Properties
    {
        [PerRendererData] _MainTex ("Vortex", 2D) = "white" {}
        _VioletPalette ("Violet palette", Range(0, 1)) = 0
        _PinkPalette ("Pink palette", Range(0, 1)) = 0
        [PerRendererData] _Opening ("Opening", Range(0, 1)) = 1
        [PerRendererData] _FlowTime ("Flow time", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "CanUseSpriteAtlas"="False" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Tags { "LightMode"="Universal2D" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float _FlowTime;
            float _Opening;
            float _PinkPalette;
            float _VioletPalette;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                const float tau = 6.2831853;
                float2 p = (input.uv - 0.5) / max(0.08, _Opening);
                float t = _FlowTime;
                float angleOffset = t * 1.57;
                float sn = sin(angleOffset), cs = cos(angleOffset);
                p = float2(cs * p.x - sn * p.y, sn * p.x + cs * p.y);
                float radius = length(p);
                float angle = atan2(p.y, p.x);

                // Alternating radial and angular displacement bends the original arms.
                float inner = 1.0 - smoothstep(0.12, 0.46, radius);
                float bend = inner * (0.30 * sin(t * 3.5 + radius * 18.0)
                                    + 0.16 * sin(t * 2.1 + angle * 3.0));
                float sampleRadius = radius + 0.010 * sin(radius * 24.0 + t * 6.0) * smoothstep(0.05, 0.22, radius);
                float2 uv = 0.5 + sampleRadius * float2(cos(angle + bend), sin(angle + bend));
                half4 image = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);

                // Cyan bursts travel down the arms instead of flashing the whole tile.
                float ripple = pow(0.5 + 0.5 * sin(radius * 47.0 + t * 8.0 + angle * 3.0), 5.0);
                float blueHighlight = saturate((image.g - 0.22) * 1.6);
                float pulse = 0.5 + 0.5 * sin(t * 4.0);
                image.rgb *= 0.90 + 0.18 * pulse;
                image.rgb += half3(0.08, 0.30, 0.42) * ripple * blueHighlight;

                // Small staggered sparks spiral from the rim toward the dark core.
                half sparks = 0;
                [unroll]
                for (int i = 0; i < 8; ++i)
                {
                    float progress = frac(t * (0.58 + 0.04 * (i % 3)) + i * 0.137);
                    float orbit = i * 2.399963 - progress * tau * 0.72;
                    float distanceToCenter = lerp(0.43, 0.095, progress);
                    float2 sparkPosition = distanceToCenter * float2(cos(orbit), sin(orbit));
                    float2 tail = float2(-sin(orbit), cos(orbit));
                    float2 offset = p - sparkPosition;
                    float along = dot(offset, tail);
                    float across = dot(offset, float2(tail.y, -tail.x));
                    float fade = smoothstep(0.01, 0.15, progress) * (1.0 - smoothstep(0.72, 1.0, progress));
                    sparks += fade * exp(-along * along * 5600.0 - across * across * 46000.0);
                }

                float rim = 1.0 - smoothstep(0.43, 0.49, radius);
                image.rgb = lerp(image.rgb, half3(0.58, 0.93, 1.0), saturate(sparks));
                half3 green = half3(image.g * 0.84, image.b, image.r * 0.69);
                half3 pink = half3(image.b, image.r * 0.72 + image.g * 0.20, image.g * 0.83 + image.r * 0.17);
                half3 violet = half3(image.g * 0.62 + image.r * 0.25, image.g * 0.42, image.b);
                image.rgb = lerp(lerp(green, pink, _PinkPalette), violet, _VioletPalette);
                image.a = max(image.a, saturate(sparks)) * rim * _Opening;
                return image * input.color;
            }
            ENDHLSL
        }
    }
}
