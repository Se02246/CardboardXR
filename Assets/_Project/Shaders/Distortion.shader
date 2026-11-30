// Draws a Cardboard distortion mesh: vertices are already normalized device coordinates for the
// whole screen, and UVs index the eye texture. Used by StereoRig's compositor camera.
Shader "CardboardXR/Distortion"
{
    Properties
    {
        _MainTex ("Eye Texture", 2D) = "black" {}
        _FoveaTex ("Fovea Eye Texture", 2D) = "black" {}
        _FoveaRect ("Fovea UV Transform", Vector) = (0.25, 0.25, 2.0, 2.0)
        _FoveaEnabled ("Fovea Enabled", Float) = 0
        _BlurTex ("Blurred Eye Texture", 2D) = "black" {}
        _BlurAmount ("Blur Amount", Range(0, 1)) = 0
        _BlurDim ("Blur Dim", Range(0, 1)) = 0.85
        _NightLightAmount ("Night Light Warmth", Range(0, 1)) = 0
        _ChromaticAmount ("Chromatic Aberration Fix", Range(0, 1)) = 0
        _ChromaticCenter ("Optical Center UV", Vector) = (0.5, 0.5, 0, 0)
        _SrcBlend ("Src Blend", Float) = 1
        _DstBlend ("Dst Blend", Float) = 0
        _FlipY ("Flip Vertical UV", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Overlay"
        }

        Pass
        {
            Name "Distortion"
            Tags { "LightMode" = "UniversalForward" }

            Blend [_SrcBlend] [_DstBlend]
            Cull Off
            ZWrite Off
            ZTest Always

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_FoveaTex);
            SAMPLER(sampler_FoveaTex);
            TEXTURE2D(_BlurTex);
            SAMPLER(sampler_BlurTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _FoveaRect;
                float _FoveaEnabled;
                float _BlurAmount;
                float _BlurDim;
                float _NightLightAmount;
                float _ChromaticAmount;
                float4 _ChromaticCenter;
                float _FlipY;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float2 ndc = input.positionOS.xy;
                // URP renders some cameras into textures stored upside down; follow its projection.
                ndc.y *= _ProjectionParams.x;
                output.positionCS = float4(ndc, UNITY_NEAR_CLIP_VALUE, 1.0);
                output.uv = input.uv;
                return output;
            }

            half4 SampleEyeComposite(float2 sampleUv)
            {
                float2 clampedUv = saturate(sampleUv);
                half4 col = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, clampedUv);
                if (_FoveaEnabled > 0.5 && _BlurAmount <= 0.001)
                {
                    float2 foveaUv = (clampedUv - _FoveaRect.xy) * _FoveaRect.zw;
                    if (foveaUv.x >= 0.0 && foveaUv.x <= 1.0 && foveaUv.y >= 0.0 && foveaUv.y <= 1.0)
                    {
                        float radial = length(foveaUv * 2.0 - 1.0);
                        half foveaBlend = (half)(1.0 - smoothstep(0.74, 0.96, radial));
                        if (foveaBlend > 0.001h)
                        {
                            half4 foveaCol = SAMPLE_TEXTURE2D(_FoveaTex, sampler_FoveaTex, foveaUv);
                            col = lerp(col, foveaCol, foveaBlend);
                        }
                    }
                }
                return col;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = _FlipY > 0.5 ? float2(input.uv.x, 1.0 - input.uv.y) : input.uv;
                half4 col;
                if (_ChromaticAmount > 0.001)
                {
                    float2 center = _FlipY > 0.5
                        ? float2(_ChromaticCenter.x, 1.0 - _ChromaticCenter.y)
                        : _ChromaticCenter.xy;
                    float2 offset = uv - center;
                    float r2 = dot(offset, offset);
                    float radialTerm = (0.70 + 0.90 * r2) * _ChromaticAmount;
                    float2 uvR = center + offset * (1.0 - 0.015 * radialTerm);
                    float2 uvB = center + offset * (1.0 + 0.018 * radialTerm);
                    half4 colG = SampleEyeComposite(uv);
                    half r = SampleEyeComposite(uvR).r;
                    half b = SampleEyeComposite(uvB).b;
                    col = half4(r, colG.g, b, colG.a);
                }
                else
                {
                    col = SampleEyeComposite(uv);
                }
                if (_BlurAmount > 0.001)
                {
                    half3 blurred = SAMPLE_TEXTURE2D(_BlurTex, sampler_BlurTex, uv).rgb * (half)_BlurDim;
                    col.rgb = lerp(col.rgb, blurred, (half)_BlurAmount);
                }
                if (_NightLightAmount > 0.001)
                {
                    half3 warmTint = half3(1.0h, 0.82h, 0.56h);
                    col.rgb *= lerp(half3(1.0h, 1.0h, 1.0h), warmTint, (half)_NightLightAmount);
                }
                return col;
            }
            ENDHLSL
        }

        // Pass 1: Horizontal 9-tap separable Gaussian blur (invoked via CommandBuffer.Blit).
        Pass
        {
            Name "BlurHorizontal"
            Tags { "LightMode" = "CardboardBlur" }

            Cull Off
            ZWrite Off
            ZTest Always

            HLSLPROGRAM
            #pragma vertex VertBlur
            #pragma fragment FragBlurH

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float _BlurStep;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings VertBlur(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                return output;
            }

            half3 Tap(float2 uv)
            {
                return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, clamp(uv, 0.005, 0.995)).rgb;
            }

            half4 FragBlurH(Varyings input) : SV_Target
            {
                float2 delta = float2(_BlurStep, 0.0);
                half3 c = Tap(input.uv) * 0.227027h;
                c += (Tap(input.uv + delta * 1.0) + Tap(input.uv - delta * 1.0)) * 0.1945946h;
                c += (Tap(input.uv + delta * 2.0) + Tap(input.uv - delta * 2.0)) * 0.1216216h;
                c += (Tap(input.uv + delta * 3.0) + Tap(input.uv - delta * 3.0)) * 0.054054h;
                c += (Tap(input.uv + delta * 4.0) + Tap(input.uv - delta * 4.0)) * 0.016216h;
                return half4(c, 1.0h);
            }
            ENDHLSL
        }

        // Pass 2: Vertical 9-tap separable Gaussian blur (invoked via CommandBuffer.Blit).
        Pass
        {
            Name "BlurVertical"
            Tags { "LightMode" = "CardboardBlur" }

            Cull Off
            ZWrite Off
            ZTest Always

            HLSLPROGRAM
            #pragma vertex VertBlur
            #pragma fragment FragBlurV

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float _BlurStep;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings VertBlur(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                return output;
            }

            half3 Tap(float2 uv)
            {
                return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, clamp(uv, 0.005, 0.995)).rgb;
            }

            half4 FragBlurV(Varyings input) : SV_Target
            {
                float2 delta = float2(0.0, _BlurStep);
                half3 c = Tap(input.uv) * 0.227027h;
                c += (Tap(input.uv + delta * 1.0) + Tap(input.uv - delta * 1.0)) * 0.1945946h;
                c += (Tap(input.uv + delta * 2.0) + Tap(input.uv - delta * 2.0)) * 0.1216216h;
                c += (Tap(input.uv + delta * 3.0) + Tap(input.uv - delta * 3.0)) * 0.054054h;
                c += (Tap(input.uv + delta * 4.0) + Tap(input.uv - delta * 4.0)) * 0.016216h;
                return half4(c, 1.0h);
            }
            ENDHLSL
        }
    }
}
