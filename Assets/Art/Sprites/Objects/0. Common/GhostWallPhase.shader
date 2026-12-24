Shader "ToysRevolution/GhostWallPhase"
{
    Properties
    {
        [PerRendererData] _MainTex ("Ghost Sprite", 2D) = "white" {}
        [PerRendererData] _WallPhase ("Wall Phase", Range(0, 1)) = 0
        [PerRendererData] _FrameUv ("Sprite Frame UV Bounds", Vector) = (0, 0, 1, 1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "CanUseSpriteAtlas"="False" }
        Cull Off
        ZWrite Off
        Blend One OneMinusSrcAlpha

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
            float4 _MainTex_TexelSize;
            float4 _FrameUv;
            float _WallPhase;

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
                output.positionCS = TransformObjectToHClip(UnityFlipSprite(input.positionOS, unity_SpriteProps.xy));
                output.uv = input.uv;
                output.color = input.color * unity_SpriteColor;
                return output;
            }

            half4 ReadSprite(float2 uv)
            {
                float2 halfTexel = abs(_MainTex_TexelSize.xy) * 0.5;
                uv = clamp(uv, _FrameUv.xy + halfTexel, _FrameUv.zw - halfTexel);
                half4 sampleColor = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);
                return half4(sampleColor.rgb * sampleColor.a, sampleColor.a);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 ghost = ReadSprite(input.uv);
                if (_WallPhase > 0.001)
                {
                    float2 radius = (_FrameUv.zw - _FrameUv.xy) * (12.0 / 256.0) * _WallPhase;
                    float2 x = float2(radius.x, 0);
                    float2 y = float2(0, radius.y);
                    float2 d = radius * 0.70710678;
                    float2 e = float2(d.x, -d.y);

                    ghost = ghost * 0.20
                        + (ReadSprite(input.uv + x) + ReadSprite(input.uv - x)
                         + ReadSprite(input.uv + y) + ReadSprite(input.uv - y)) * 0.125
                        + (ReadSprite(input.uv + d) + ReadSprite(input.uv - d)
                         + ReadSprite(input.uv + e) + ReadSprite(input.uv - e)) * 0.075;
                }

                half opacity = input.color.a * lerp(1.0, 0.51, _WallPhase);
                return half4(ghost.rgb * input.color.rgb, ghost.a) * opacity;
            }
            ENDHLSL
        }
    }
}
