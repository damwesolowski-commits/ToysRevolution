Shader "ToysRevolution/GreenButtonPress"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        [PerRendererData] _IdleTex ("Raised plate", 2D) = "white" {}
        [PerRendererData] _PressedTex ("Depressed plate", 2D) = "white" {}
        _HueShift ("Plate hue shift", Range(-0.5, 0.5)) = 0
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
            TEXTURE2D(_IdleTex);
            SAMPLER(sampler_IdleTex);
            TEXTURE2D(_PressedTex);
            SAMPLER(sampler_PressedTex);
            float _Depth;
            float _HueShift;
            float _UseTransition;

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

            // The top edge moves down further than the lower edge in this view.
            // Match the upper rim and center of the plate separately before blending.
            float PlateOffset(float y, float depth)
            {
                float top = lerp(0.936, 0.870, depth);
                float middle = lerp(0.53, 0.495, depth);
                if (y >= top)
                    return 0.066 * (1.0 - smoothstep(top, 0.976, y));
                if (y >= middle)
                    return lerp(0.035, 0.066, saturate((y - middle) / (top - middle)));
                return 0.035 * smoothstep(0.10, middle, y);
            }

            half3 Recolor(half3 rgb)
            {
                if (abs(_HueShift) < 0.001) return rgb;
                half3 display = rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                    display = LinearToSRGB(display);
                #endif
                // A green-dominance mask leaves the bronze frame untouched.
                half mask = smoothstep(0.005, 0.075, display.g - display.r)
                          * smoothstep(0.01, 0.07, display.g - display.b);
                half3 hsv = RgbToHsv(display);
                hsv.x = frac(hsv.x + _HueShift);
                half3 result = lerp(display, HsvToRgb(hsv), mask);
                #ifndef UNITY_COLORSPACE_GAMMA
                    result = SRGBToLinear(result);
                #endif
                return result;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                if (_UseTransition < 0.5)
                {
                    half4 artwork = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                    artwork.rgb = Recolor(artwork.rgb);
                    return artwork * input.color;
                }

                float depth = saturate(_Depth);
                float2 uv = input.uv;
                float inner = smoothstep(0.055, 0.09, uv.x) * (1.0 - smoothstep(0.91, 0.945, uv.x));
                float offset = PlateOffset(uv.y, depth) * inner;
                float2 raised = uv + float2(0.0, offset * depth);
                float2 lowered = uv - float2(0.0, offset * (1.0 - depth));
                half4 a = SAMPLE_TEXTURE2D(_IdleTex, sampler_IdleTex, saturate(raised));
                half4 b = SAMPLE_TEXTURE2D(_PressedTex, sampler_PressedTex, saturate(lowered));
                a.rgb = Recolor(a.rgb);
                b.rgb = Recolor(b.rgb);
                return lerp(a, b, depth) * input.color;
            }
            ENDHLSL
        }
    }
}
