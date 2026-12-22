Shader "ToysRevolution/TimeButtonPress"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        [PerRendererData] _IdleTex ("Raised plate", 2D) = "white" {}
        [PerRendererData] _PressedTex ("Depressed plate", 2D) = "white" {}
        [PerRendererData] _UseTransition ("Use transition", Float) = 0
        [PerRendererData] _Depth ("Press depth", Range(0,1)) = 0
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

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float _UseTransition;
            TEXTURE2D(_IdleTex);
            SAMPLER(sampler_IdleTex);
            TEXTURE2D(_PressedTex);
            SAMPLER(sampler_PressedTex);
            float _Depth;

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

            // Match the edges and landmarks of the artwork before blending.
            // Coordinates are normalized from the top edge of the tile.
            float AxisOffset(float coordinate, float depth, float2 from, float2 to)
            {
                float start = lerp(from.x, from.y, depth);
                float end = lerp(to.x, to.y, depth);
                return lerp(from.y - from.x, to.y - to.x, saturate((coordinate - start) / (end - start)));
            }

            float VerticalOffset(float y, float depth)
            {
                const float2 top = float2(0.076, 0.126);
                const float2 upperChecks = float2(0.198, 0.241);
                const float2 clock = float2(0.459, 0.470);
                const float2 window = float2(0.723, 0.718);
                const float2 lowerChecks = float2(0.818, 0.807);
                const float2 bottom = float2(0.936, 0.907);
                if (y < lerp(top.x, top.y, depth)) return AxisOffset(y, depth, float2(0.060, 0.060), top);
                if (y < lerp(upperChecks.x, upperChecks.y, depth)) return AxisOffset(y, depth, top, upperChecks);
                if (y < lerp(clock.x, clock.y, depth)) return AxisOffset(y, depth, upperChecks, clock);
                if (y < lerp(window.x, window.y, depth)) return AxisOffset(y, depth, clock, window);
                if (y < lerp(lowerChecks.x, lowerChecks.y, depth)) return AxisOffset(y, depth, window, lowerChecks);
                if (y < lerp(bottom.x, bottom.y, depth)) return AxisOffset(y, depth, lowerChecks, bottom);
                return AxisOffset(y, depth, bottom, float2(0.957, 0.957));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                if (_UseTransition < 0.5)
                    return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * input.color;
                float depth = saturate(_Depth);
                float2 uv = input.uv;
                float side = min(uv.x, 1.0 - uv.x);
                float top = 1.0 - uv.y;
                float horizontal = side < lerp(0.073, 0.108, depth)
                    ? AxisOffset(side, depth, float2(0.058, 0.058), float2(0.073, 0.108))
                    : AxisOffset(side, depth, float2(0.073, 0.108), float2(0.5, 0.5));
                horizontal *= uv.x < 0.5 ? 1.0 : -1.0;

                // Taper the warp at the housing. The stationary bronze bezel
                // keeps its footprint while the colored face recedes inward.
                float2 displacement = float2(
                    horizontal * smoothstep(0.065, 0.13, min(top, 1.0 - top)),
                    -VerticalOffset(top, depth) * smoothstep(0.056, 0.105, side));
                half4 raised = SAMPLE_TEXTURE2D(_IdleTex, sampler_IdleTex, uv - depth * displacement);
                half4 recessed = SAMPLE_TEXTURE2D(_PressedTex, sampler_PressedTex, uv + (1.0 - depth) * displacement);
                return lerp(raised, recessed, depth) * input.color;
            }
            ENDHLSL
        }
    }
}
