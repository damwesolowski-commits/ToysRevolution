Shader "ToysRevolution/BallRoll"
{
    Properties
    {
        [PerRendererData] _MainTex ("Stone", 2D) = "white" {}
        [PerRendererData] _StoneRotation ("Inverse orientation", Vector) = (0, 0, 0, 1)
        [PerRendererData] _StoneFxColor ("Death tint", Color) = (1, 1, 1, 1)
        [PerRendererData] _StoneWaterPlane ("Water line, depth and underwater opacity", Vector) = (0, 0, 0, 0)
        [PerRendererData] _StoneWaterTint ("Underwater tint", Color) = (1, 1, 1, 1)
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
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4 _StoneRotation;
            half4 _StoneFxColor;
            float4 _StoneWaterPlane;
            half4 _StoneWaterTint;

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
                float worldY : TEXCOORD1;
                half4 color : COLOR;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                output.worldY = TransformObjectToWorld(input.positionOS).y;
                output.color = input.color * unity_SpriteColor;
                return output;
            }

            float Lighting(float3 normal)
            {
                return 0.67 + 0.37 * saturate(dot(normal, float3(-0.44, 0.52, 0.73)));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                const float radius = 338.0 / 1024.0;
                float2 p = (input.uv - 0.5) / radius;
                float distance = length(p);
                float edge = max(fwidth(distance), 0.001);
                float alpha = saturate((1.0 - distance) / edge + 0.5);
                float3 normal = float3(p / max(1.0, distance), sqrt(saturate(1.0 - dot(p, p))));
                float3 crossTerm = 2.0 * cross(_StoneRotation.xyz, normal);
                float3 surface = normal + _StoneRotation.w * crossTerm + cross(_StoneRotation.xyz, crossTerm);
                // Reflect the front artwork across the rear hemisphere to keep the seam continuous.
                float2 sampleXY = surface.xy * 0.93;
                float3 originalNormal = float3(sampleXY, sqrt(saturate(1.0 - dot(sampleXY, sampleXY))));
                half3 stone = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, 0.5 + radius * sampleXY).rgb;
                stone *= Lighting(normal) / Lighting(originalNormal);
                float submersion = _StoneWaterPlane.y *
                    (1.0 - smoothstep(_StoneWaterPlane.x - 0.025, _StoneWaterPlane.x + 0.025, input.worldY));
                stone = lerp(stone, stone * _StoneWaterTint.rgb + _StoneWaterTint.rgb * 0.11, submersion);
                alpha *= lerp(1.0, _StoneWaterPlane.z, submersion);
                return half4(stone, alpha) * input.color * _StoneFxColor;
            }
            ENDHLSL
        }
    }
}
