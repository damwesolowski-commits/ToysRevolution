Shader "ToysRevolution/WinterBallTrail"
{
    Properties
    {
        [PerRendererData] _MainTex("Track atlas", 2D) = "white" {}
        _RoadSnowMask("Snow coverage on road tiles", 2D) = "white" {}
        [HideInInspector] _MaskTex("Light mask", 2D) = "white" {}
        [HideInInspector] _NormalMap("Normal map", 2D) = "bump" {}
        [HideInInspector] _Color("Tint", Color) = (1,1,1,1)
        [HideInInspector] _NewRect("Next source rectangle", Vector) = (0,0,1,1)
        [HideInInspector] _OldRect("Previous source rectangle", Vector) = (0,0,0,0)
        [HideInInspector] _RoadRect("Road snow rectangle", Vector) = (0,0,0,0)
        [HideInInspector] _RoadAxes("Inverse road tile rotation", Vector) = (1,0,0,1)
        [HideInInspector] _Front("Travel fronts north/east/south/west", Vector) = (-1,-1,-1,-1)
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
            #pragma vertex TrackVertex
            #pragma fragment TrackFragment
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/ShapeLightShared.hlsl"
            struct Attributes { COMMON_2D_INPUTS half4 color : COLOR; };
            struct Varyings { COMMON_2D_LIT_OUTPUTS half4 color : COLOR; };
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Lit2DCommon.hlsl"

            TEXTURE2D(_RoadSnowMask);
            SAMPLER(sampler_RoadSnowMask);

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float4 _NewRect;
                float4 _OldRect;
                float4 _RoadRect;
                float4 _RoadAxes;
                float4 _Front;
            CBUFFER_END

            Varyings TrackVertex(Attributes input)
            {
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);
                Varyings output = CommonLitVertex(input);
                output.color = input.color * _Color * unity_SpriteColor;
                return output;
            }

            half4 TrackFragment(Varyings input) : SV_Target
            {
                float2 cell = saturate((input.uv - _NewRect.xy) / _NewRect.zw);
                // Reveal the new imprint only where the ball has already rolled. A short feather stays under the ball.
                float4 ahead = float4(cell.y, cell.x, 1.0 - cell.y, 1.0 - cell.x) - _Front;
                float nearest = min(min(ahead.x, ahead.y), min(ahead.z, ahead.w));
                half reveal = 1.0 - smoothstep(-0.04, 0.08, nearest);

                half4 before = 0;
                if (_OldRect.z > 0)
                    before = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, _OldRect.xy + cell * _OldRect.zw);
                half4 after = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                half alpha = lerp(before.a, after.a, reveal);
                half3 color = lerp(before.rgb * before.a, after.rgb * after.a, reveal) / max(alpha, 0.0001);

                if (_RoadRect.z > 0)
                {
                    float2 centered = cell - 0.5;
                    float2 roadUV = saturate(float2(dot(_RoadAxes.xy, centered), dot(_RoadAxes.zw, centered)) + 0.5);
                    alpha *= SAMPLE_TEXTURE2D(_RoadSnowMask, sampler_RoadSnowMask, _RoadRect.xy + roadUV * _RoadRect.zw).r;
                }

                SurfaceData2D surface;
                InputData2D lighting;
                InitializeSurfaceData(color * input.color.rgb, alpha * input.color.a,
                                      half4(1,1,1,1), half3(0,0,1), surface);
                InitializeInputData(input.uv, input.lightingUV, lighting);
                return CombinedShapeLightShared(surface, lighting);
            }
            ENDHLSL
        }
    }
}
