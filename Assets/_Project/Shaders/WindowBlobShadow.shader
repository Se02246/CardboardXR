// Ultra-lightweight unlit blob shadow quad placed on the fixed virtual floor underneath each window.
Shader "CardboardXR/WindowBlobShadow"
{
    Properties
    {
        [MainTexture] _MainTex ("Shadow Oval", 2D) = "white" {}
        _Color ("Shadow Tint", Color) = (0, 0, 0, 0.5)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent-1"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off
        ZTest LEqual

        Pass
        {
            Name "WindowBlobShadow"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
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
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half texA = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).a;
                half outA = texA * _Color.a;
                if (outA < 0.002h)
                    discard;
                return half4(_Color.rgb, outA);
            }
            ENDHLSL
        }
    }
}
